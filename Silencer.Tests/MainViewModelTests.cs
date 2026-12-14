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
        public void PlayWav(byte[] wavBytes) => Plays++;
        public void PlayFallback() => Plays++;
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

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a());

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

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a());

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

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a());

        int visualTriggers = 0;
        vm.AlertVisualRequested += (_, _) => visualTriggers++;

        vm.TestAlertCommand.Execute(null);
        vm.TestAlertCommand.Execute(null);

        Assert.Equal(2, visualTriggers);
        Assert.Equal(2, backend.Plays);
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

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a());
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

        using var vm = new MainViewModel(monitor, sound, configService, loc, a => a());
        Assert.True(vm.IsMonitoring);

        vm.TogglePauseCommand.Execute(null);
        Assert.False(vm.IsMonitoring);
        Assert.Equal(1, monitor.StopCalls);

        vm.TogglePauseCommand.Execute(null);
        Assert.True(vm.IsMonitoring);
        Assert.Equal(2, monitor.StartCalls);
    }
}
