using System.IO;
using Silencer.Models;
using Silencer.Services;
using Silencer.ViewModels;
using Xunit;

namespace Silencer.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _configPath;

    public MainViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SilencerVmTests_" + Guid.NewGuid().ToString("N"));
        _configPath = Path.Combine(_tempDir, "config.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class FakeAudioMonitor : IAudioMonitorService
    {
        public bool IsMonitoring { get; private set; }
        public double ThresholdDb { get; set; }
        public int SustainDurationMs { get; set; }
        public string? LastStartedDeviceId { get; private set; }
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }

        public List<AudioDeviceItem> Devices { get; } =
        [
            new AudioDeviceItem(null, "System Default (Mic A)", IsSystemDefault: true),
            new AudioDeviceItem("mic-a", "Mic A"),
            new AudioDeviceItem("mic-b", "Mic B")
        ];

        public event EventHandler<AudioLevelEventArgs>? LevelUpdated;
        public event EventHandler? LoudThresholdSustained;
        public event EventHandler? DevicesChanged;
        public event EventHandler<AudioMonitorErrorEventArgs>? MonitorError;

        public IReadOnlyList<AudioDeviceItem> GetCaptureDevices(
            string defaultLabel,
            Func<string, string>? defaultNamedFormatter = null)
        {
            var defaultDisplay = defaultNamedFormatter is not null
                ? defaultNamedFormatter("Mic A")
                : defaultLabel;
            return
            [
                new AudioDeviceItem(null, defaultDisplay, IsSystemDefault: true),
                new AudioDeviceItem("mic-a", "Mic A"),
                new AudioDeviceItem("mic-b", "Mic B")
            ];
        }

        public void Start(string? deviceId)
        {
            IsMonitoring = true;
            LastStartedDeviceId = deviceId;
            StartCalls++;
        }

        public void Stop()
        {
            IsMonitoring = false;
            StopCalls++;
        }

        public void SwitchDevice(string? deviceId)
        {
            LastStartedDeviceId = deviceId;
            if (IsMonitoring)
            {
                StartCalls++;
            }
        }

        public void EmitLevel(double db, double sustainProgress, bool above, bool sustained)
        {
            LevelUpdated?.Invoke(this, new AudioLevelEventArgs(new AudioProcessResult(db, db, sustainProgress, above, sustained)));
            if (sustained)
            {
                LoudThresholdSustained?.Invoke(this, EventArgs.Empty);
            }
        }

        public void EmitError(AudioMonitorErrorKind kind)
        {
            MonitorError?.Invoke(this, new AudioMonitorErrorEventArgs(kind));
        }

        public void EmitDevicesChanged() => DevicesChanged?.Invoke(this, EventArgs.Empty);

        public void Dispose() { }
    }

    private sealed class CountingSoundBackend : ISoundPlayerBackend
    {
        public int Plays { get; private set; }
        public int FadeOuts { get; private set; }
        public float LastVolume { get; private set; }
        public void PlayWav(byte[] wavBytes, float volume, Action? onFinished = null) { Plays++; LastVolume = volume; onFinished?.Invoke(); }
        public void PlayFile(string filePath, float volume, Action? onFinished = null) { Plays++; LastVolume = volume; onFinished?.Invoke(); }
        public void PlayFallback(Action? onFinished = null) { Plays++; onFinished?.Invoke(); }
        public void SetLiveVolume(float volume) => LastVolume = volume;
        public void StopPlayback() => FadeOuts++;
    }

    private sealed class StubUpdateChecker(UpdateCheckResult result) : IUpdateCheckService
    {
        public Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }

    private sealed class RecordingNotificationService : IWindowsNotificationService
    {
        public List<(string Title, string Message, Action? OnClicked)> Sent { get; } = [];
        public void ShowNotification(string title, string message, Action? onClicked = null) =>
            Sent.Add((title, message, onClicked));
    }

    private sealed class FakeStartupService : IStartupService
    {
        public bool Enabled { get; set; }
        public bool IsEnabled() => Enabled;
        public void SetEnabled(bool enabled) => Enabled = enabled;
        public void SyncExecutablePathIfEnabled() { }
    }

    [Fact]
    public void Initialization_LoadsSavedConfigAndStartsMonitoring()
    {
        var configService = new ConfigService(_configPath);
        configService.Save(new AppConfig
        {
            DeviceId = "mic-b",
            ThresholdDb = -14.0,
            SustainDurationMs = 350,
            CooldownSeconds = 4.0,
            SoundAlertEnabled = false,
            MinimizeToTray = false,
            Language = "uk"
        });

        var monitor = new FakeAudioMonitor();
        var soundBackend = new CountingSoundBackend();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, soundBackend);
        var loc = new LocalizationService();

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService());

        Assert.Equal("uk", vm.CurrentLanguage);
        Assert.Equal(-14.0, vm.ThresholdDb);
        Assert.Equal(350, vm.SustainDurationMs);
        Assert.Equal(4.0, vm.CooldownSeconds);
        Assert.False(vm.SoundAlertEnabled);
        Assert.False(vm.MinimizeToTray);
        Assert.Equal("mic-b", vm.SelectedDevice?.Id);
        Assert.True(vm.IsMonitoring);
        Assert.Equal("mic-b", monitor.LastStartedDeviceId);
    }

    [Fact]
    public void SelectLanguageCommand_SwitchesLanguageAndPersistsConfig()
    {
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, new CountingSoundBackend());
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService());

        vm.SelectLanguageCommand.Execute("uk");
        vm.SaveConfigNow();

        Assert.Equal("uk", vm.CurrentLanguage);
        Assert.Equal("uk", loc.CurrentLanguage);
        Assert.Contains("За замовчуванням", vm.Devices[0].DisplayName);
        Assert.Equal("uk", configService.Load().Language);
    }

    [Fact]
    public void TestAlertCommand_TriggersOverlayAndSoundBypassingCooldown()
    {
        var now = TimeSpan.FromSeconds(1);
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        var backend = new CountingSoundBackend();
        using var sound = new SoundAlertService(() => now, backend);
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService());

        int visualTriggers = 0;
        bool? lastPulseFlag = null;
        vm.AlertVisualRequested += (_, e) =>
        {
            visualTriggers++;
            lastPulseFlag = e.PulseEnabled;
        };

        vm.OverlayPulseEnabled = false;
        vm.TestAlertCommand.Execute(null);
        vm.TestAlertCommand.Execute(null);

        Assert.Equal(2, visualTriggers);
        Assert.Equal(2, backend.Plays);
        Assert.False(lastPulseFlag);
    }

    [Fact]
    public void SustainedLoudSignal_TriggersOverlayAndRespectsCooldown()
    {
        var now = TimeSpan.FromSeconds(10);
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        var backend = new CountingSoundBackend();
        using var sound = new SoundAlertService(() => now, backend);
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService());
        int visualTriggers = 0;
        vm.AlertVisualRequested += (_, _) => visualTriggers++;

        monitor.EmitLevel(-5.0, 1.0, above: true, sustained: true);
        Assert.Equal(1, visualTriggers);
        Assert.Equal(1, backend.Plays);

        // Within cooldown: sound must NOT spam again
        now += TimeSpan.FromSeconds(1.0);
        monitor.EmitLevel(-5.0, 1.0, above: true, sustained: true);
        Assert.Equal(1, backend.Plays);

        // After cooldown: sound triggers again
        now += TimeSpan.FromSeconds(2.5);
        monitor.EmitLevel(-5.0, 1.0, above: true, sustained: true);
        Assert.Equal(2, backend.Plays);
    }

    [Fact]
    public void TogglePauseCommand_StopsAndRestartsMonitoring()
    {
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, new CountingSoundBackend());
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService());
        Assert.True(vm.IsMonitoring);

        vm.TogglePauseCommand.Execute(null);
        Assert.False(vm.IsMonitoring);
        Assert.Equal(1, monitor.StopCalls);

        vm.TogglePauseCommand.Execute(null);
        Assert.True(vm.IsMonitoring);
        Assert.Equal(2, monitor.StartCalls);
    }

    [Fact]
    public void NavigationAndStartupToggle_UpdateStateCleanly()
    {
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        var startup = new FakeStartupService();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, new CountingSoundBackend());
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), startup);
        Assert.True(vm.IsHomePage);

        vm.OpenSettingsCommand.Execute(null);
        Assert.True(vm.IsSettingsPage);
        Assert.False(vm.StartWithWindows);

        vm.StartWithWindows = true;
        Assert.True(startup.Enabled);
        Assert.True(vm.StartWithWindows);

        vm.OpenHomeCommand.Execute(null);
        Assert.True(vm.IsHomePage);
    }

    [Fact]
    public void CalibrationFlow_SuppressesAlertsAndAppliesRecommendedThresholdAndSustain()
    {
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        var backend = new CountingSoundBackend();
        using var sound = new SoundAlertService(() => TimeSpan.FromSeconds(10), backend);
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService());
        int alertsDuringCalibration = 0;
        vm.AlertVisualRequested += (_, _) => alertsDuringCalibration++;

        vm.OpenCalibrationCommand.Execute(null);
        Assert.True(vm.IsCalibrationPage);
        Assert.True(vm.IsCalibrationIdle);

        vm.StartCalibrationCommand.Execute(null);
        Assert.Equal(CalibrationPhase.Ambient, vm.CalibrationPhase);

        // Ambient 3000ms @ -52 dBFS
        monitor.EmitLevel(-52.0, 0.0, false, false);
        for (int i = 0; i < 60; i++) vm.TickCalibration(50);
        Assert.Equal(CalibrationPhase.NormalSpeech, vm.CalibrationPhase);

        // Normal speech 4000ms @ -26 dBFS
        monitor.EmitLevel(-26.0, 0.0, false, false);
        for (int i = 0; i < 80; i++) vm.TickCalibration(50);
        Assert.Equal(CalibrationPhase.LoudSpeech, vm.CalibrationPhase);

        // Loud speech 4000ms @ -9 dBFS (triggers sustained event, MUST be suppressed during calibration!)
        monitor.EmitLevel(-9.0, 1.0, true, true);
        for (int i = 0; i < 80; i++) vm.TickCalibration(50);

        Assert.Equal(CalibrationPhase.Completed, vm.CalibrationPhase);
        Assert.Equal(0, alertsDuringCalibration);
        Assert.Equal(0, backend.Plays);
        Assert.NotNull(vm.CalibrationResult);
        Assert.True(vm.CalibrationResult!.HasEnoughSignal);

        double expectedThreshold = vm.CalibrationResult.RecommendedThresholdDb;
        int expectedSustain = vm.CalibrationResult.RecommendedSustainMs;

        vm.ApplyCalibrationCommand.Execute(null);

        Assert.True(vm.IsHomePage);
        Assert.Equal(expectedThreshold, vm.ThresholdDb);
        Assert.Equal(expectedSustain, vm.SustainDurationMs);
    }

    [Fact]
    public void CalibrationCancel_ReturnsToPreviousSettingsPageWhenOpenedFromSettings()
    {
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, new CountingSoundBackend());
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService());

        vm.OpenSettingsCommand.Execute(null);
        Assert.True(vm.IsSettingsPage);

        vm.OpenCalibrationCommand.Execute(null);
        Assert.True(vm.IsCalibrationPage);

        vm.CancelCalibrationCommand.Execute(null);
        Assert.True(vm.IsSettingsPage);
    }

    [Fact]
    public void ResetDefaultsCommand_RequiresTwoClickConfirmationAndRestoresDefaults()
    {
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        var startup = new FakeStartupService { Enabled = true };
        using var sound = new SoundAlertService(() => TimeSpan.Zero, new CountingSoundBackend());
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), startup);
        vm.CurrentLanguage = "uk";
        vm.ThresholdDb = -8.0;
        vm.SustainDurationMs = 450;
        vm.OverlayPosition = OverlayPosition.BottomLeft;
        vm.SoundPreset = AlertSoundPreset.LowPulse;
        vm.StartWithWindows = true;

        // First click only arms confirmation
        vm.ResetDefaultsCommand.Execute(null);
        Assert.True(vm.IsResetConfirmationPending);
        Assert.Equal(-8.0, vm.ThresholdDb);

        // Second click executes reset while preserving language
        vm.ResetDefaultsCommand.Execute(null);
        Assert.False(vm.IsResetConfirmationPending);
        Assert.Equal(AppConfig.DefaultThresholdDb, vm.ThresholdDb);
        Assert.Equal(AppConfig.DefaultSustainMs, vm.SustainDurationMs);
        Assert.Equal(OverlayPosition.TopCenter, vm.OverlayPosition);
        Assert.Equal(AlertSoundPreset.SoftChime, vm.SoundPreset);
        Assert.False(vm.StartWithWindows);
        Assert.Equal("uk", vm.CurrentLanguage);
    }

    [Fact]
    public void NotifyOverlayFadingOut_FadesOutLongAudioUnlessKeepOverlayUntilSoundEndsIsOn()
    {
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        var backend = new CountingSoundBackend();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, backend);
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService());

        vm.KeepOverlayUntilSoundEnds = false;
        vm.NotifyOverlayFadingOut();
        Assert.Equal(1, backend.FadeOuts);

        vm.KeepOverlayUntilSoundEnds = true;
        vm.NotifyOverlayFadingOut();
        Assert.Equal(1, backend.FadeOuts);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_DetectsNewReleaseAndOpensReleasesUrl()
    {
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, new CountingSoundBackend());
        var loc = new LocalizationService("en");
        var checker = new StubUpdateChecker(new UpdateCheckResult(
            UpdateCheckStatus.UpdateAvailable,
            "v1.2.0",
            "https://github.com/k25jura/silencer/releases/tag/v1.2.0"));

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService(), checker);

        await vm.CheckForUpdatesAsync(isBackground: true);

        Assert.True(vm.IsUpdateAvailable);
        Assert.Contains("v1.2.0", vm.UpdateButtonLabel);

        string? openedUrl = null;
        vm.OpenReleasePageRequested += (_, url) => openedUrl = url;
        vm.CheckForUpdatesCommand.Execute(null);

        Assert.Equal("https://github.com/k25jura/silencer/releases/tag/v1.2.0", openedUrl);
    }

    [Fact]
    public async Task WindowsNotifications_NotifyOnToggleScheduleAndUpdate_AndRespectToggleOff()
    {
        var currentTime = new TimeSpan(21, 55, 0);
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        var notifications = new RecordingNotificationService();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, new CountingSoundBackend());
        var loc = new LocalizationService("en");
        var checker = new StubUpdateChecker(new UpdateCheckResult(
            UpdateCheckStatus.UpdateAvailable,
            "v1.3.0",
            "https://github.com/k25jura/silencer/releases/tag/v1.3.0"));

        using var vm = new MainViewModel(
            monitor,
            sound,
            configService,
            loc,
            a => a(),
            new FakeStartupService(),
            checker,
            notifications,
            () => currentTime);

        // Manual pause/resume triggers Windows notifications
        vm.TogglePauseCommand.Execute(null);
        Assert.Single(notifications.Sent);
        Assert.Contains("paused", notifications.Sent[0].Title, StringComparison.OrdinalIgnoreCase);

        // Schedule enabled at 21:55 for 22:00-08:00 stays paused until 22:00
        vm.ScheduleStartTime = "22:00";
        vm.ScheduleEndTime = "08:00";
        vm.ScheduleEnabled = true;
        Assert.False(vm.IsMonitoring);

        // Cross into 22:00 -> schedule auto-enables monitoring & sends notification
        currentTime = new TimeSpan(22, 0, 0);
        vm.EvaluateScheduleTick();
        Assert.True(vm.IsMonitoring);
        Assert.Equal(2, notifications.Sent.Count);

        // Update available triggers clickable notification pointing to releases
        string? openedUrl = null;
        vm.OpenReleasePageRequested += (_, url) => openedUrl = url;
        await vm.CheckForUpdatesAsync(isBackground: true);
        Assert.Equal(3, notifications.Sent.Count);
        notifications.Sent[2].OnClicked?.Invoke();
        Assert.Equal("https://github.com/k25jura/silencer/releases/tag/v1.3.0", openedUrl);

        // Disabling Windows notifications suppresses subsequent notifications
        vm.WindowsNotificationsEnabled = false;
        vm.TogglePauseCommand.Execute(null);
        Assert.Equal(3, notifications.Sent.Count);
    }

    [Fact]
    public void WindowsNotifications_SuppressedWhenAppWindowIsFocused()
    {
        bool focused = true;
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        var notifications = new RecordingNotificationService();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, new CountingSoundBackend());
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(
            monitor,
            sound,
            configService,
            loc,
            a => a(),
            new FakeStartupService(),
            notificationService: notifications,
            isAppFocusedProvider: () => focused);

        // Focused -> no notification
        vm.TogglePauseCommand.Execute(null);
        Assert.Empty(notifications.Sent);

        // Unfocused / minimized -> notification appears
        focused = false;
        vm.TogglePauseCommand.Execute(null);
        Assert.Single(notifications.Sent);
    }

    [Fact]
    public void AlertCustomizationAndMeterOverlayCommands_EmitOptionsAndPersist()
    {
        var configService = new ConfigService(_configPath);
        var monitor = new FakeAudioMonitor();
        using var sound = new SoundAlertService(() => TimeSpan.Zero, new CountingSoundBackend());
        var loc = new LocalizationService("en");

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a(), new FakeStartupService());

        OverlayAlertOptions? captured = null;
        vm.AlertVisualRequested += (_, e) => captured = e.Options;

        vm.OverlayPosition = OverlayPosition.MiddleLeft;
        vm.OverlayGlowColorInput = "#38bdf8";
        vm.OverlayGlowIntensityPercent = 65;
        vm.OverlayTitleText = "Chill";
        vm.OverlaySubtitleText = "Too loud";
        vm.OverlayShowSubtitle = false;
        vm.OverlayTextInline = true;
        vm.OverlayShowVisibilityShadow = false;
        vm.TestAlertCommand.Execute(null);

        Assert.NotNull(captured);
        Assert.Equal(OverlayPosition.MiddleLeft, captured!.Position);
        Assert.Equal("#38BDF8", captured.GlowColor);
        Assert.Equal(0.65, captured.GlowIntensity);
        Assert.Equal("Chill", captured.TitleText);
        Assert.Equal("Too loud", captured.SubtitleText);
        Assert.False(captured.ShowSubtitle);
        Assert.True(captured.TextInline);
        Assert.False(captured.ShowVisibilityShadow);

        // Meter overlay toggle / edit / bounds persistence
        var showRequests = new List<bool>();
        int hideRequests = 0;
        int lockRequests = 0;
        vm.MeterOverlayShowRequested += (_, forceUnlock) =>
        {
            showRequests.Add(forceUnlock);
            vm.SetMeterOverlayState(visible: true, unlocked: forceUnlock);
        };
        vm.MeterOverlayHideRequested += (_, _) =>
        {
            hideRequests++;
            vm.SetMeterOverlayState(visible: false, unlocked: false);
        };
        vm.MeterOverlayLockRequested += (_, _) =>
        {
            lockRequests++;
            vm.SetMeterOverlayState(visible: true, unlocked: false);
        };

        vm.ToggleMeterOverlayCommand.Execute(null);
        Assert.Equal([false], showRequests);
        Assert.True(vm.IsMeterOverlayVisible);

        vm.EditMeterOverlayCommand.Execute(null);
        Assert.Equal([false, true], showRequests);
        Assert.True(vm.IsMeterOverlayUnlocked);

        vm.EditMeterOverlayCommand.Execute(null);
        Assert.Equal(1, lockRequests);
        Assert.False(vm.IsMeterOverlayUnlocked);

        vm.UpdateMeterOverlayBounds(150.0, 220.0, 360.0, 74.0);
        vm.MeterOverlayOpacityPercent = 80;
        vm.MeterOverlayBackgroundOpacityPercent = 45;
        vm.ShowMeterOverlayOnStartup = true;
        vm.StartMinimizedToTray = false;
        vm.SaveConfigNow();

        var persisted = configService.Load();
        Assert.Equal(150.0, persisted.MeterOverlayLeft);
        Assert.Equal(220.0, persisted.MeterOverlayTop);
        Assert.Equal(360.0, persisted.MeterOverlayWidth);
        Assert.Equal(74.0, persisted.MeterOverlayHeight);
        Assert.Equal(0.8, persisted.MeterOverlayOpacity);
        Assert.Equal(0.45, persisted.MeterOverlayBackgroundOpacity);
        Assert.True(persisted.ShowMeterOverlayOnStartup);
        Assert.False(persisted.StartMinimizedToTray);

        // Reset restores v1.1 fields too
        vm.ResetToDefaultsNow();
        Assert.Equal(1, hideRequests);
        Assert.Equal(AppConfig.DefaultOverlayGlowColor, vm.OverlayGlowColor);
        Assert.Equal(100, vm.OverlayGlowIntensityPercent);
        Assert.Equal(string.Empty, vm.OverlayTitleText);
        Assert.True(vm.OverlayShowSubtitle);
        Assert.False(vm.OverlayTextInline);
        Assert.True(vm.OverlayShowVisibilityShadow);
        Assert.False(vm.ShowMeterOverlayOnStartup);
        Assert.Equal(100, vm.MeterOverlayOpacityPercent);
        Assert.Equal(0, vm.MeterOverlayBackgroundOpacityPercent);
        Assert.True(vm.StartMinimizedToTray);
    }
}
