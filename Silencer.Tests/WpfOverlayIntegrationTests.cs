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

                // Verify native Win32 caption + minimize styles are preserved for Windows DWM animations
                long style = Win32.GetWindowLongPtr(hwnd, Win32.GWL_STYLE);
                Assert.NotEqual(0, style & Win32.WS_CAPTION);
                Assert.NotEqual(0, style & Win32.WS_MINIMIZEBOX);
                Assert.NotEqual(0, style & Win32.WS_SYSMENU);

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
                vm.OverlayPosition = OverlayPosition.MiddleLeft;
                vm.OverlayGlowColorInput = "#38BDF8";
                vm.SelectLanguageCommand.Execute("uk");
                Assert.Equal("uk", vm.CurrentLanguage);
                Assert.Equal(AlertSoundPreset.LowPulse, vm.SoundPreset);
                Assert.Equal(OverlayPosition.MiddleLeft, vm.OverlayPosition);
                Assert.Equal("#38BDF8", vm.OverlayGlowColor);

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

                window.AllowCloseForShutdown();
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

    [Fact]
    public void MeterOverlayWindow_TogglesClickThroughWin32StylesAndClampsOffscreenBounds()
    {
        Exception? threadException = null;
        long unlockedExStyle = 0;
        long lockedExStyle = 0;
        Rect clamped = default;
        string tempConfig = Path.Combine(Path.GetTempPath(), $"silencer_meter_test_{Guid.NewGuid():N}.json");

        var thread = new Thread(() =>
        {
            try
            {
                var monitor = new DummyMonitor();
                using var sound = new SoundAlertService(() => TimeSpan.Zero, new SilentSoundBackend());
                var config = new ConfigService(tempConfig);
                var loc = new LocalizationService("en");
                using var vm = new MainViewModel(monitor, sound, config, loc, a => a(), new StartupService(new NullStartupStore()));

                var meterOverlay = new MeterOverlayWindow(vm);
                var helper = new WindowInteropHelper(meterOverlay);
                IntPtr hwnd = helper.EnsureHandle();

                meterOverlay.SetUnlocked(true);
                unlockedExStyle = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);

                meterOverlay.SetUnlocked(false);
                lockedExStyle = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);

                // Verify off-screen persisted bounds clamp cleanly onto active work area
                var screens = new[] { new Rect(0, 0, 1920, 1040) };
                clamped = MeterOverlayWindow.ClampCardBoundsToScreens(new Rect(3500, -400, 300, 62), screens);

                // Verify card bounds <-> window bounds round-trip preserves exact card position (within 1 DIP Win32 DPI rounding)
                meterOverlay.ApplyCardBounds(new Rect(100, 200, 320, 68));
                var readBack = meterOverlay.GetCurrentCardBounds();
                Assert.InRange(readBack.Left, 99.0, 101.0);
                Assert.InRange(readBack.Top, 199.0, 201.0);
                Assert.InRange(readBack.Width, 319.0, 321.0);
                Assert.InRange(readBack.Height, 67.0, 69.0);

                // Verify pause indicator appears on desktop overlay at both minimized (40px) and maximized (88px) heights
                var meterControl = (Silencer.Controls.LevelMeterControl)meterOverlay.FindName("OverlayLevelMeter");
                Assert.NotNull(meterControl);
                meterOverlay.ShowOverlay(startUnlocked: false);
                meterOverlay.UpdateLayout();
                Assert.False(meterControl.IsPauseBadgeVisible);

                vm.StopMonitoring();
                meterOverlay.ApplyCardBounds(new Rect(100, 200, 200, 40));
                meterOverlay.UpdateLayout();
                Assert.True(meterControl.IsPauseBadgeVisible);

                meterOverlay.ApplyCardBounds(new Rect(100, 200, 360, 88));
                meterOverlay.UpdateLayout();
                Assert.True(meterControl.IsPauseBadgeVisible);

                meterOverlay.Shutdown();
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

        // Unlocked: layered tool window, NOT click-through
        Assert.Equal(0, unlockedExStyle & Win32.WS_EX_TRANSPARENT);
        Assert.Equal(0, unlockedExStyle & Win32.WS_EX_NOACTIVATE);
        Assert.NotEqual(0, unlockedExStyle & Win32.WS_EX_LAYERED);
        Assert.NotEqual(0, unlockedExStyle & Win32.WS_EX_TOOLWINDOW);

        // Locked: click-through + no-activate restored
        Assert.NotEqual(0, lockedExStyle & Win32.WS_EX_TRANSPARENT);
        Assert.NotEqual(0, lockedExStyle & Win32.WS_EX_NOACTIVATE);
        Assert.NotEqual(0, lockedExStyle & Win32.WS_EX_LAYERED);
        Assert.NotEqual(0, lockedExStyle & Win32.WS_EX_TOOLWINDOW);

        // Offscreen coords clamped inside primary work area with top chrome clearance
        Assert.InRange(clamped.Left, 0, 1920 - 300);
        Assert.InRange(clamped.Top, MeterOverlayWindow.ChromeTop, 1040 - 62);
    }

    [Fact]
    public void OverlayWindow_AppliesNinePositionsGlowColorIntensityAndTextCustomization()
    {
        Exception? threadException = null;

        var thread = new Thread(() =>
        {
            try
            {
                var loc = new LocalizationService("en");
                var overlay = new OverlayWindow(loc);
                _ = new WindowInteropHelper(overlay).EnsureHandle();

                var customOptions = new OverlayAlertOptions(
                    PulseEnabled: true,
                    Position: OverlayPosition.MiddleRight,
                    HoldUntilSoundEnds: false,
                    GlowColor: "#38bdf8",
                    GlowIntensity: 0.0,
                    TitleText: "Quiet down",
                    SubtitleText: "Mic peaking",
                    ShowSubtitle: true,
                    TextInline: true,
                    ShowVisibilityShadow: false);

                overlay.ApplyAlertCustomization(customOptions);
                overlay.ApplyBannerPosition(OverlayPosition.MiddleRight, 44, 44, 44, 44);

                Assert.Equal("#38BDF8", overlay.ActiveGlowColor);
                Assert.Equal(0.0, overlay.ActiveGlowIntensity);
                Assert.Equal("Quiet down", overlay.DisplayedTitle);
                Assert.Equal("Mic peaking", overlay.DisplayedSubtitle);
                Assert.True(overlay.IsInlineLayout);
                Assert.False(overlay.IsVisibilityShadowVisible);
                Assert.Equal(OverlayPosition.MiddleRight, overlay.LastAppliedPosition);

                // Blank title/subtitle fall back to localized defaults and hiding subtitle clears displayed subtitle
                var defaultTextOptions = customOptions with
                {
                    Position = OverlayPosition.MiddleLeft,
                    TitleText = null,
                    SubtitleText = null,
                    ShowSubtitle = false,
                    TextInline = false,
                    ShowVisibilityShadow = true,
                    GlowIntensity = 0.75
                };

                overlay.ApplyAlertCustomization(defaultTextOptions);
                overlay.ApplyBannerPosition(OverlayPosition.MiddleLeft, 44, 44, 44, 44);

                Assert.Equal(loc["Overlay_KeepItDown"], overlay.DisplayedTitle);
                Assert.Equal(string.Empty, overlay.DisplayedSubtitle);
                Assert.False(overlay.IsInlineLayout);
                Assert.True(overlay.IsVisibilityShadowVisible);
                Assert.Equal(0.75, overlay.ActiveGlowIntensity);
                Assert.Equal(OverlayPosition.MiddleLeft, overlay.LastAppliedPosition);

                overlay.Shutdown();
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
    }
}
