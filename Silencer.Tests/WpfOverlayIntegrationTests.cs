using System.IO;
using System.IO.Packaging;
using System.Windows;
using System.Windows.Interop;
using Silencer.Models;
using Silencer.Native;
using Silencer.Services;
using Silencer.ViewModels;
using Silencer.Views;
using Xunit;

namespace Silencer.Tests;

public sealed class WpfOverlayIntegrationTests
{
    private sealed class DummyMonitor : IAudioMonitorService
    {
        public bool IsMonitoring { get; private set; }
        public double ThresholdDb { get; set; }
        public int SustainDurationMs { get; set; }
        public event EventHandler<AudioLevelEventArgs>? LevelUpdated { add { } remove { } }
        public event EventHandler? LoudThresholdSustained { add { } remove { } }
        public event EventHandler? DevicesChanged { add { } remove { } }
        public event EventHandler<AudioMonitorErrorEventArgs>? MonitorError { add { } remove { } }
        public IReadOnlyList<AudioDeviceItem> GetCaptureDevices(string defaultLabel, Func<string, string>? defaultNamedFormatter = null) =>
            [new AudioDeviceItem(null, defaultLabel, true)];
        public void Start(string? deviceId) => IsMonitoring = true;
        public void Stop() => IsMonitoring = false;
        public void SwitchDevice(string? deviceId) { }
        public void Dispose() { }
    }

    private sealed class SilentSoundBackend : ISoundPlayerBackend
    {
        public void PlayWav(byte[] wavBytes, float volume, Action? onFinished = null) => onFinished?.Invoke();
        public void PlayFile(string filePath, float volume, Action? onFinished = null) => onFinished?.Invoke();
        public void PlayFallback(Action? onFinished = null) => onFinished?.Invoke();
        public void SetLiveVolume(float volume) { }
        public void StopPlayback() { }
    }

    private sealed class NullStartupStore : IStartupRegistryStore
    {
        public string? GetRunValue(string valueName) => null;
        public IReadOnlyDictionary<string, string> GetAllRunValues() => new Dictionary<string, string>();
        public void SetRunValue(string valueName, string command) { }
        public void DeleteRunValue(string valueName) { }
        public byte[]? GetStartupApprovedValue(string valueName) => null;
        public void DeleteStartupApprovedValue(string valueName) { }
    }

    [Fact]
    public void OverlayWindow_AppliesAllRequiredWin32ClickThroughExtendedStyles()
    {
        Exception? threadException = null;
        long observedExStyle = 0;
        bool allowsTransparency = false;
        WindowStyle windowStyle = WindowStyle.SingleBorderWindow;
        bool topmost = false;
        bool showInTaskbar = true;

        var thread = new Thread(() =>
        {
            try
            {
                var loc = new LocalizationService("en");
                var overlay = new OverlayWindow(loc);
                var helper = new WindowInteropHelper(overlay);
                IntPtr hwnd = helper.EnsureHandle();

                allowsTransparency = overlay.AllowsTransparency;
                windowStyle = overlay.WindowStyle;
                topmost = overlay.Topmost;
                showInTaskbar = overlay.ShowInTaskbar;
                observedExStyle = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);

                overlay.Close();
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(10));

        Assert.Null(threadException);
        Assert.True(allowsTransparency);
        Assert.Equal(WindowStyle.None, windowStyle);
        Assert.True(topmost);
        Assert.False(showInTaskbar);

        Assert.NotEqual(0, observedExStyle & Win32.WS_EX_TRANSPARENT);
        Assert.NotEqual(0, observedExStyle & Win32.WS_EX_LAYERED);
        Assert.NotEqual(0, observedExStyle & Win32.WS_EX_NOACTIVATE);
        Assert.NotEqual(0, observedExStyle & Win32.WS_EX_TOOLWINDOW);
    }

    [Fact]
    public void DarkThemeAndMainWindow_InstantiateCleanlyOnStaThread()
    {
        Exception? threadException = null;
        string tempConfig = Path.Combine(Path.GetTempPath(), $"silencer_ui_test_{Guid.NewGuid():N}.json");

        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null)
                {
                    _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                }

                var theme = new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Silencer;component/Themes/DarkTheme.xaml", UriKind.Absolute)
                };

                Assert.True(theme.Contains("AppFontFamily"));
                Assert.True(theme.Contains("WindowBgBrush"));
                Assert.True(theme.Contains("PrimaryButtonStyle"));
                Assert.True(theme.Contains("DangerButtonStyle"));
                Assert.True(theme.Contains("MonochromeSliderStyle"));
                Assert.True(theme.Contains("MonochromeComboBoxStyle"));
                Assert.True(theme.Contains("MonochromeToggleStyle"));

                Application.Current!.Resources.MergedDictionaries.Add(theme);

                var monitor = new DummyMonitor();
                using var sound = new SoundAlertService(() => TimeSpan.Zero, new SilentSoundBackend());
                var config = new ConfigService(tempConfig);
                var loc = new LocalizationService("en");
                using var vm = new MainViewModel(monitor, sound, config, loc, a => a(), new StartupService(new NullStartupStore()));

                var window = new MainWindow(vm);
                var helper = new WindowInteropHelper(window);
                IntPtr hwnd = helper.EnsureHandle();
                Assert.NotEqual(IntPtr.Zero, hwnd);

                // Force full WPF template instantiation & layout pass across all pages
                window.Measure(new Size(600, 800));
                window.Arrange(new Rect(0, 0, 600, 800));
                window.UpdateLayout();

                // Exercise all three pages, language switch preserving choices, and graph toggle
                vm.OpenSettingsCommand.Execute(null);
                Assert.True(vm.IsSettingsPage);
                window.Measure(new Size(600, 800));
                window.Arrange(new Rect(0, 0, 600, 800));
                window.UpdateLayout();

                vm.SoundPreset = AlertSoundPreset.LowPulse;
                vm.OverlayPosition = OverlayPosition.BottomRight;
                vm.SelectLanguageCommand.Execute("uk");
                Assert.Equal("uk", vm.CurrentLanguage);
                Assert.Equal(AlertSoundPreset.LowPulse, vm.SoundPreset);
                Assert.Equal(OverlayPosition.BottomRight, vm.OverlayPosition);

                // Verify embedded Manrope font resolves cleanly with Ukrainian glyphs
                var fontFamily = (System.Windows.Media.FontFamily)theme["AppFontFamily"];
                var typeface = new System.Windows.Media.Typeface(fontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
                Assert.True(typeface.TryGetGlyphTypeface(out var glyph));
                Assert.True(glyph.CharacterToGlyphMap.ContainsKey('Ї'));

                vm.OpenCalibrationCommand.Execute(null);
                Assert.True(vm.IsCalibrationPage);

                vm.CancelCalibrationCommand.Execute(null);
                Assert.True(vm.IsSettingsPage);

                vm.OpenHomeCommand.Execute(null);
                Assert.True(vm.IsHomePage);
                Assert.False(vm.IsGraphExpanded);

                vm.ToggleGraphCommand.Execute(null);
                Assert.True(vm.IsGraphExpanded);

                window.Close();
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
            finally
            {
                if (File.Exists(tempConfig))
                {
                    File.Delete(tempConfig);
                }
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(10));

        Assert.Null(threadException);
    }
}
