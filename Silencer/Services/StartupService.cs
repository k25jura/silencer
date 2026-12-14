using Microsoft.Win32;

namespace Silencer.Services;

public interface IStartupRegistryStore
{
    string? GetRunValue(string valueName);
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
}

public sealed class StartupService : IStartupService
{
    public const string DefaultValueName = "Silencer";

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
            var exePath = _executablePathProvider();
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return;
            }

            var command = $"\"{exePath.Trim('\"')}\"";
            _store.SetRunValue(_valueName, command);
            _store.DeleteStartupApprovedValue(_valueName);
        }
        else
        {
            _store.DeleteRunValue(_valueName);
            _store.DeleteStartupApprovedValue(_valueName);
        }
    }
}
