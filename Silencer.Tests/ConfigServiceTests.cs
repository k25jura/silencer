using System.IO;
using Silencer.Models;
using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class ConfigServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _configPath;

    public ConfigServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SilencerTests_" + Guid.NewGuid().ToString("N"));
        _configPath = Path.Combine(_tempDir, "config.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Load_WhenFileMissing_ReturnsDefaults()
    {
        var service = new ConfigService(_configPath);

        var config = service.Load();

        Assert.Null(config.DeviceId);
        Assert.Equal(-18.0, config.ThresholdDb);
        Assert.Equal(250, config.SustainDurationMs);
        Assert.True(config.SoundAlertEnabled);
        Assert.Equal(3.0, config.CooldownSeconds);
        Assert.True(config.MinimizeToTray);
        Assert.True(config.OverlayEnabled);
        Assert.True(config.OverlayPulseEnabled);
        Assert.Equal(OverlayPosition.TopCenter, config.OverlayPosition);
        Assert.Equal(AlertSoundPreset.SoftChime, config.SoundPreset);
        Assert.Equal(0.7, config.NotificationVolume);
        Assert.False(config.KeepOverlayUntilSoundEnds);
        Assert.Null(config.CustomSoundPath);
        Assert.Equal("en", config.Language);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsValidSettings()
    {
        var service = new ConfigService(_configPath);
        var original = new AppConfig
        {
            DeviceId = "{0.0.1.00000000}.{abc-123}",
            ThresholdDb = -12.5,
            SustainDurationMs = 400,
            SoundAlertEnabled = false,
            CooldownSeconds = 4.5,
            MinimizeToTray = false,
            OverlayEnabled = false,
            OverlayPulseEnabled = false,
            OverlayPosition = OverlayPosition.BottomRight,
            SoundPreset = AlertSoundPreset.Custom,
            NotificationVolume = 0.45,
            KeepOverlayUntilSoundEnds = true,
            CustomSoundPath = @"C:\Sounds\custom.wav",
            Language = "uk"
        };

        service.Save(original);
        var loaded = service.Load();

        Assert.True(File.Exists(_configPath));
        Assert.Equal(original.DeviceId, loaded.DeviceId);
        Assert.Equal(-12.5, loaded.ThresholdDb);
        Assert.Equal(400, loaded.SustainDurationMs);
        Assert.False(loaded.SoundAlertEnabled);
        Assert.Equal(4.5, loaded.CooldownSeconds);
        Assert.False(loaded.MinimizeToTray);
        Assert.False(loaded.OverlayEnabled);
        Assert.False(loaded.OverlayPulseEnabled);
        Assert.Equal(OverlayPosition.BottomRight, loaded.OverlayPosition);
        Assert.Equal(AlertSoundPreset.Custom, loaded.SoundPreset);
        Assert.Equal(0.45, loaded.NotificationVolume);
        Assert.True(loaded.KeepOverlayUntilSoundEnds);
        Assert.Equal(@"C:\Sounds\custom.wav", loaded.CustomSoundPath);
        Assert.Equal("uk", loaded.Language);
    }

    [Fact]
    public void Load_WhenJsonCorrupted_ReturnsDefaultsWithoutThrowing()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(_configPath, "{ not valid json !!!");
        var service = new ConfigService(_configPath);

        var config = service.Load();

        Assert.Equal(-18.0, config.ThresholdDb);
        Assert.Equal(250, config.SustainDurationMs);
        Assert.Equal("en", config.Language);
    }

    [Fact]
    public void Load_ClampsOutOfRangeAndInvalidValues()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(_configPath, """
        {
          "DeviceId": "   ",
          "ThresholdDb": 42.0,
          "SustainDurationMs": 10,
          "SoundAlertEnabled": true,
          "CooldownSeconds": 99.0,
          "MinimizeToTray": true,
          "Language": "fr"
        }
        """);
        var service = new ConfigService(_configPath);

        var config = service.Load();

        Assert.Null(config.DeviceId);
        Assert.Equal(0.0, config.ThresholdDb);
        Assert.Equal(100, config.SustainDurationMs);
        Assert.Equal(5.0, config.CooldownSeconds);
        Assert.Equal("en", config.Language);
    }

    [Fact]
    public void Sanitize_HandlesNaNAndNegativeInfinity()
    {
        var config = new AppConfig
        {
            ThresholdDb = double.NaN,
            CooldownSeconds = double.PositiveInfinity,
            SustainDurationMs = 9999
        };

        var sanitized = config.Sanitize();

        Assert.Equal(-18.0, sanitized.ThresholdDb);
        Assert.Equal(3.0, sanitized.CooldownSeconds);
        Assert.Equal(500, sanitized.SustainDurationMs);
    }
}
