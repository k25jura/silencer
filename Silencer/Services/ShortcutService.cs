using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Silencer.Services;

public interface IShortcutService
{
    bool HasDesktopShortcut();
    bool HasStartMenuShortcut();
    bool SetDesktopShortcut(bool enabled);
    bool SetStartMenuShortcut(bool enabled);
    void SyncExistingShortcuts();
}

public sealed class ShortcutService : IShortcutService
{
    public const string ShortcutFileName = "Silencer.lnk";
    private const string ShortcutDescription = "Silencer - Microphone loudness monitor";

    private readonly string _desktopDirectory;
    private readonly string _startMenuProgramsDirectory;
    private readonly Func<string?> _executablePathProvider;

    public ShortcutService(
        string? desktopDirectory = null,
        string? startMenuProgramsDirectory = null,
        Func<string?>? executablePathProvider = null)
    {
        _desktopDirectory = !string.IsNullOrWhiteSpace(desktopDirectory)
            ? desktopDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        _startMenuProgramsDirectory = !string.IsNullOrWhiteSpace(startMenuProgramsDirectory)
            ? startMenuProgramsDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        _executablePathProvider = executablePathProvider ?? (() => Environment.ProcessPath);
    }

    public string DesktopShortcutPath => Path.Combine(_desktopDirectory, ShortcutFileName);
    public string StartMenuShortcutPath => Path.Combine(_startMenuProgramsDirectory, ShortcutFileName);

    public bool HasDesktopShortcut() => File.Exists(DesktopShortcutPath);
    public bool HasStartMenuShortcut() => File.Exists(StartMenuShortcutPath);

    public bool SetDesktopShortcut(bool enabled) => SetShortcutAtPath(DesktopShortcutPath, enabled);
    public bool SetStartMenuShortcut(bool enabled) => SetShortcutAtPath(StartMenuShortcutPath, enabled);

    public void SyncExistingShortcuts()
    {
        var target = ResolveExecutablePath();
        if (target is null)
        {
            return;
        }

        SyncIfExists(DesktopShortcutPath, target);
        SyncIfExists(StartMenuShortcutPath, target);
    }

    private bool SetShortcutAtPath(string shortcutPath, bool enabled)
    {
        try
        {
            if (enabled)
            {
                var target = ResolveExecutablePath();
                if (target is null)
                {
                    return false;
                }

                var dir = Path.GetDirectoryName(shortcutPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                CreateShellLink(shortcutPath, target, Path.GetDirectoryName(target) ?? string.Empty, ShortcutDescription);
                return File.Exists(shortcutPath);
            }
            else
            {
                if (File.Exists(shortcutPath))
                {
                    File.Delete(shortcutPath);
                }

                return !File.Exists(shortcutPath);
            }
        }
        catch
        {
            return false;
        }
    }

    private static void SyncIfExists(string shortcutPath, string desiredTarget)
    {
        try
        {
            if (!File.Exists(shortcutPath))
            {
                return;
            }

            var currentTarget = ReadShellLinkTarget(shortcutPath);
            if (!string.Equals(currentTarget, desiredTarget, StringComparison.OrdinalIgnoreCase))
            {
                CreateShellLink(shortcutPath, desiredTarget, Path.GetDirectoryName(desiredTarget) ?? string.Empty, ShortcutDescription);
            }
        }
        catch
        {
            // Never crash startup on shortcut sync issues.
        }
    }

    private string? ResolveExecutablePath()
    {
        var exePath = _executablePathProvider();
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return null;
        }

        var trimmed = exePath.Trim('\"');
        if (trimmed.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return trimmed;
    }

    internal static void CreateShellLink(string linkPath, string targetPath, string workingDirectory, string description)
    {
        var link = (IShellLinkW)new ShellLinkCom();
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(workingDirectory);
            link.SetDescription(description);
            link.SetIconLocation(targetPath, 0);

            var persistFile = (IPersistFile)link;
            persistFile.Save(linkPath, false);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    internal static string? ReadShellLinkTarget(string linkPath)
    {
        var link = (IShellLinkW)new ShellLinkCom();
        try
        {
            var persistFile = (IPersistFile)link;
            persistFile.Load(linkPath, 0);

            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            var target = sb.ToString().Trim();
            return string.IsNullOrEmpty(target) ? null : target;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCom
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
