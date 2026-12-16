using Microsoft.Win32;

namespace Silencer.Services;

public interface IStartupRegistryStore
{
    string? GetRunValue(string valueName);
    IReadOnlyDictionary<string, string> GetAllRunValues();
    void SetRunValue(string valueName, string command);
    void DeleteRunValue(string valueName);
    byte[]? GetStartupApprovedValue(string valueName);
    void DeleteStartupApprovedValue(string valueName);
}

internal sealed class WindowsStartupRegistryStore : IStartupRegistryStore
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public string? GetRunValue(string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    public IReadOnlyDictionary<string, string> GetAllRunValues()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        if (key is null)
        {
            return result;
        }

        foreach (var name in key.GetValueNames())
        {
            if (key.GetValue(name) is string value)
            {
                result[name] = value;
            }
        }

        return result;
    }

    public void SetRunValue(string valueName, string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        key.SetValue(valueName, command, RegistryValueKind.String);
    }

    public void DeleteRunValue(string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public byte[]? GetStartupApprovedValue(string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, writable: false);
        return key?.GetValue(valueName) as byte[];
    }

    public void DeleteStartupApprovedValue(string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}

public interface IStartupService
{
    bool IsEnabled();
    void SetEnabled(bool enabled);
    void SyncExecutablePathIfEnabled();
}

public sealed class StartupService : IStartupService
{
    public const string DefaultValueName = "Silencer";
    public const string StartupArgument = "--startup";

    private readonly IStartupRegistryStore _store;
    private readonly Func<string?> _executablePathProvider;
    private readonly string _valueName;

    public StartupService(
        IStartupRegistryStore? store = null,
        Func<string?>? executablePathProvider = null,
        string valueName = DefaultValueName)
    {
        _store = store ?? new WindowsStartupRegistryStore();
        _executablePathProvider = executablePathProvider ?? (() => Environment.ProcessPath);
        _valueName = valueName;
    }

    public bool IsEnabled()
    {
        try
        {
            var runValue = _store.GetRunValue(_valueName);
            if (string.IsNullOrWhiteSpace(runValue))
            {
                return false;
            }

            // Respect Windows Task Manager / Settings "StartupApproved" disable bit (odd first byte = disabled).
            var approved = _store.GetStartupApprovedValue(_valueName);
            if (approved is { Length: > 0 } && (approved[0] & 0x01) != 0)
            {
                return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            var command = BuildQuotedCommand();
            if (command is null)
            {
                return;
            }

            CleanupDuplicateSilencerEntries();
            _store.SetRunValue(_valueName, command);
            _store.DeleteStartupApprovedValue(_valueName);
        }
        else
        {
            CleanupDuplicateSilencerEntries();
            _store.DeleteRunValue(_valueName);
            _store.DeleteStartupApprovedValue(_valueName);
        }
    }

    /// <summary>
    /// If startup is currently enabled (and not disabled via Task Manager), updates the Run entry
    /// to point to the currently running executable and cleans up any legacy duplicate Silencer entries.
    /// </summary>
    public void SyncExecutablePathIfEnabled()
    {
        try
        {
            var desiredCommand = BuildQuotedCommand();
            if (desiredCommand is null)
            {
                return;
            }

            bool hadDuplicateEnabled = false;
            foreach (var kv in _store.GetAllRunValues())
            {
                if (string.Equals(kv.Key, _valueName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (PointsToSilencerExecutable(kv.Value))
                {
                    var dupApproved = _store.GetStartupApprovedValue(kv.Key);
                    bool dupDisabled = dupApproved is { Length: > 0 } && (dupApproved[0] & 0x01) != 0;
                    if (!dupDisabled)
                    {
                        hadDuplicateEnabled = true;
                    }

                    _store.DeleteRunValue(kv.Key);
                    _store.DeleteStartupApprovedValue(kv.Key);
                }
            }

            var currentRunValue = _store.GetRunValue(_valueName);
            var approved = _store.GetStartupApprovedValue(_valueName);
            bool disabledInTaskManager = approved is { Length: > 0 } && (approved[0] & 0x01) != 0;

            if (disabledInTaskManager)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(currentRunValue))
            {
                if (hadDuplicateEnabled)
                {
                    _store.SetRunValue(_valueName, desiredCommand);
                    _store.DeleteStartupApprovedValue(_valueName);
                }

                return;
            }

            if (!string.Equals(currentRunValue.Trim(), desiredCommand, StringComparison.OrdinalIgnoreCase))
            {
                _store.SetRunValue(_valueName, desiredCommand);
            }
        }
        catch
        {
            // Never crash startup on registry access issues.
        }
    }

    private void CleanupDuplicateSilencerEntries()
    {
        foreach (var kv in _store.GetAllRunValues())
        {
            if (string.Equals(kv.Key, _valueName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (PointsToSilencerExecutable(kv.Value))
            {
                _store.DeleteRunValue(kv.Key);
                _store.DeleteStartupApprovedValue(kv.Key);
            }
        }
    }

    private string? BuildQuotedCommand()
    {
        var exePath = _executablePathProvider();
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return null;
        }

        var trimmed = exePath.Trim('\"');
        // Avoid registering generic dotnet.exe host if launched via `dotnet Silencer.dll`.
        if (trimmed.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return $"\"{trimmed}\" {StartupArgument}";
    }

    public static bool HasStartupArgument(string[]? args)
    {
        if (args is null || args.Length == 0)
        {
            return false;
        }

        foreach (var arg in args)
        {
            if (string.Equals(arg?.Trim(), StartupArgument, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool PointsToSilencerExecutable(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        var trimmed = command.Trim();
        string exePart;
        if (trimmed.StartsWith('\"'))
        {
            int closingQuote = trimmed.IndexOf('\"', 1);
            exePart = closingQuote > 1 ? trimmed[1..closingQuote] : trimmed.Trim('\"');
        }
        else
        {
            int spaceIdx = trimmed.IndexOf(' ');
            exePart = spaceIdx > 0 ? trimmed[..spaceIdx] : trimmed;
        }

        return exePart.EndsWith("Silencer.exe", StringComparison.OrdinalIgnoreCase);
    }
}
