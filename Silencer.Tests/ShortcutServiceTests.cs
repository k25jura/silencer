using System.IO;
using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class ShortcutServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _desktopDir;
    private readonly string _startMenuDir;

    public ShortcutServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "SilencerShortcutTests_" + Guid.NewGuid().ToString("N"));
        _desktopDir = Path.Combine(_tempRoot, "Desktop");
        _startMenuDir = Path.Combine(_tempRoot, "Programs");
        Directory.CreateDirectory(_desktopDir);
        Directory.CreateDirectory(_startMenuDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void SetShortcuts_CreatesReadsSyncsAndRemovesShellLinks()
    {
        string fakeExeV1 = Path.Combine(_tempRoot, "Silencer-v1.1.0.exe");
        string fakeExeV2 = Path.Combine(_tempRoot, "Silencer-v1.2.0.exe");
        File.WriteAllBytes(fakeExeV1, [0x4D, 0x5A]);
        File.WriteAllBytes(fakeExeV2, [0x4D, 0x5A]);

        string currentExe = fakeExeV1;
        var service = new ShortcutService(_desktopDir, _startMenuDir, () => currentExe);

        Assert.False(service.HasDesktopShortcut());
        Assert.False(service.HasStartMenuShortcut());

        Assert.True(service.SetDesktopShortcut(true));
        Assert.True(service.SetStartMenuShortcut(true));
        Assert.True(service.HasDesktopShortcut());
        Assert.True(service.HasStartMenuShortcut());
        Assert.Equal(fakeExeV1, ShortcutService.ReadShellLinkTarget(service.DesktopShortcutPath));
        Assert.Equal(fakeExeV1, ShortcutService.ReadShellLinkTarget(service.StartMenuShortcutPath));

        // Moving executable + SyncExistingShortcuts updates target cleanly
        currentExe = fakeExeV2;
        service.SyncExistingShortcuts();
        Assert.Equal(fakeExeV2, ShortcutService.ReadShellLinkTarget(service.DesktopShortcutPath));
        Assert.Equal(fakeExeV2, ShortcutService.ReadShellLinkTarget(service.StartMenuShortcutPath));

        // Remove shortcuts
        Assert.True(service.SetDesktopShortcut(false));
        Assert.True(service.SetStartMenuShortcut(false));
        Assert.False(service.HasDesktopShortcut());
        Assert.False(service.HasStartMenuShortcut());
    }

    [Fact]
    public void SetDesktopShortcut_RefusesGenericDotnetHost()
    {
        var service = new ShortcutService(_desktopDir, _startMenuDir, () => @"C:\Program Files\dotnet\dotnet.exe");
        Assert.False(service.SetDesktopShortcut(true));
        Assert.False(service.HasDesktopShortcut());
    }
}
