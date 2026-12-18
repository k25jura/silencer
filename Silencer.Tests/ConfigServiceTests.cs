using System.Globalization;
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
        var service = new ConfigService(_configPath, () => new CultureInfo("en-US"));

        var config = service.Load();

        Assert.Null(config.DeviceId);
        Assert.Equal(-18.0, config.ThresholdDb);
        Assert.Equal(250, config.SustainDurationMs);
        Assert.True(config.SoundAlertEnabled);
        Assert.Equal(3.0, config.CooldownSeconds);
        Assert.True(config.CloseToTray);
        Assert.True(config.UiAnimationsEnabled);
        Assert.Empty(config.Hotkeys);
        Assert.True(config.OverlayEnabled);
        Assert.True(config.OverlayPulseEnabled);
        Assert.Equal(OverlayPosition.TopCenter, config.OverlayPosition);
        Assert.Equal(AlertSoundPreset.SoftChime, config.SoundPreset);
        Assert.Equal(0.7, config.NotificationVolume);
        Assert.False(config.KeepOverlayUntilSoundEnds);
        Assert.Null(config.CustomSoundPath);
        Assert.Equal("en", config.Language);

        // v1.1 defaults
        Assert.True(config.StartMinimizedToTray);
        Assert.False(config.ShowMeterOverlayOnStartup);
        Assert.Null(config.MeterOverlayLeft);
        Assert.Null(config.MeterOverlayTop);
        Assert.Equal(AppConfig.DefaultMeterOverlayWidth, config.MeterOverlayWidth);
        Assert.Equal(AppConfig.DefaultMeterOverlayHeight, config.MeterOverlayHeight);
        Assert.Equal(AppConfig.DefaultMeterOverlayOpacity, config.MeterOverlayOpacity);
        Assert.Equal(AppConfig.DefaultMeterOverlayBackgroundOpacity, config.MeterOverlayBackgroundOpacity);
        Assert.Equal(AppConfig.DefaultOverlayGlowColor, config.OverlayGlowColor);
        Assert.Equal(AppConfig.DefaultOverlayGlowIntensity, config.OverlayGlowIntensity);
        Assert.Null(config.OverlayTitleText);
        Assert.Null(config.OverlaySubtitleText);
        Assert.True(config.OverlayShowSubtitle);
        Assert.False(config.OverlayTextInline);
        Assert.True(config.OverlayShowVisibilityShadow);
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
            CloseToTray = false,
            UiAnimationsEnabled = false,
            Hotkeys = new Dictionary<string, string>
            {
                ["TogglePause"] = "Ctrl+Shift+M",
                ["ThresholdUp"] = "Ctrl+Up"
            },
            OverlayEnabled = false,
            OverlayPulseEnabled = false,
            OverlayPosition = OverlayPosition.BottomRight,
            SoundPreset = AlertSoundPreset.Custom,
            NotificationVolume = 0.45,
            KeepOverlayUntilSoundEnds = true,
            CustomSoundPath = @"C:\Sounds\custom.wav",
            Language = "uk",
            StartMinimizedToTray = false,
            ShowMeterOverlayOnStartup = true,
            MeterOverlayLeft = 120.5,
            MeterOverlayTop = 440.0,
            MeterOverlayWidth = 340.0,
            MeterOverlayHeight = 76.0,
            MeterOverlayOpacity = 0.85,
            MeterOverlayBackgroundOpacity = 0.65,
            OverlayGlowColor = "#38bdf8",
            OverlayGlowIntensity = 0.55,
            OverlayTitleText = "Lower your voice",
            OverlaySubtitleText = "Too loud right now",
            OverlayShowSubtitle = false,
            OverlayTextInline = true,
            OverlayShowVisibilityShadow = false
        };

        service.Save(original);
        var loaded = service.Load();

        Assert.True(File.Exists(_configPath));
        Assert.Equal(original.DeviceId, loaded.DeviceId);
        Assert.Equal(-12.5, loaded.ThresholdDb);
        Assert.Equal(400, loaded.SustainDurationMs);
        Assert.False(loaded.SoundAlertEnabled);
        Assert.Equal(4.5, loaded.CooldownSeconds);
        Assert.False(loaded.CloseToTray);
        Assert.False(loaded.UiAnimationsEnabled);
        Assert.Equal("Ctrl+Shift+M", loaded.Hotkeys["TogglePause"]);
        Assert.Equal("Ctrl+Up", loaded.Hotkeys["ThresholdUp"]);
        Assert.False(loaded.OverlayEnabled);
        Assert.False(loaded.OverlayPulseEnabled);
        Assert.Equal(OverlayPosition.BottomRight, loaded.OverlayPosition);
        Assert.Equal(AlertSoundPreset.Custom, loaded.SoundPreset);
        Assert.Equal(0.45, loaded.NotificationVolume);
        Assert.True(loaded.KeepOverlayUntilSoundEnds);
        Assert.Equal(@"C:\Sounds\custom.wav", loaded.CustomSoundPath);
        Assert.Equal("uk", loaded.Language);
        Assert.False(loaded.StartMinimizedToTray);
        Assert.True(loaded.ShowMeterOverlayOnStartup);
        Assert.Equal(120.5, loaded.MeterOverlayLeft);
        Assert.Equal(440.0, loaded.MeterOverlayTop);
        Assert.Equal(340.0, loaded.MeterOverlayWidth);
        Assert.Equal(76.0, loaded.MeterOverlayHeight);
        Assert.Equal(0.85, loaded.MeterOverlayOpacity);
        Assert.Equal(0.65, loaded.MeterOverlayBackgroundOpacity);
        Assert.Equal("#38BDF8", loaded.OverlayGlowColor);
        Assert.Equal(0.55, loaded.OverlayGlowIntensity);
        Assert.Equal("Lower your voice", loaded.OverlayTitleText);
        Assert.Equal("Too loud right now", loaded.OverlaySubtitleText);
        Assert.False(loaded.OverlayShowSubtitle);
        Assert.True(loaded.OverlayTextInline);
        Assert.False(loaded.OverlayShowVisibilityShadow);
    }

    [Fact]
    public void Load_WhenJsonCorrupted_ReturnsDefaultsWithoutThrowing()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(_configPath, "{ not valid json !!!");
        var service = new ConfigService(_configPath, () => new CultureInfo("en-US"));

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

    [Fact]
    public void Sanitize_ClampsV11MeterAndAlertFieldsAndNormalizesHexColor()
    {
        var config = new AppConfig
        {
            OverlayPosition = OverlayPosition.MiddleLeft,
            MeterOverlayLeft = double.NaN,
            MeterOverlayTop = double.PositiveInfinity,
            MeterOverlayWidth = 50.0,
            MeterOverlayHeight = 999.0,
            MeterOverlayOpacity = 0.05,
            MeterOverlayBackgroundOpacity = 2.5,
            OverlayGlowColor = "not-a-color",
            OverlayGlowIntensity = -0.4,
            OverlayTitleText = "   " + new string('A', 120) + "   ",
            OverlaySubtitleText = "   "
        };

        var sanitized = config.Sanitize();

        Assert.Equal(OverlayPosition.MiddleLeft, sanitized.OverlayPosition);
        Assert.Null(sanitized.MeterOverlayLeft);
        Assert.Null(sanitized.MeterOverlayTop);
        Assert.Equal(AppConfig.MinMeterOverlayWidth, sanitized.MeterOverlayWidth);
        Assert.Equal(AppConfig.MaxMeterOverlayHeight, sanitized.MeterOverlayHeight);
        Assert.Equal(AppConfig.MinMeterOverlayOpacity, sanitized.MeterOverlayOpacity);
        Assert.Equal(AppConfig.MaxMeterOverlayBackgroundOpacity, sanitized.MeterOverlayBackgroundOpacity);
        Assert.Equal(AppConfig.DefaultOverlayGlowColor, sanitized.OverlayGlowColor);
        Assert.Equal(0.0, sanitized.OverlayGlowIntensity);
        Assert.Equal(AppConfig.MaxOverlayTitleLength, sanitized.OverlayTitleText!.Length);
        Assert.Null(sanitized.OverlaySubtitleText);
        Assert.Equal("#38BDF8", AppConfig.NormalizeHexColor("38bdf8"));
        Assert.Equal(AppConfig.DefaultOverlayGlowColor, AppConfig.NormalizeHexColor("#12345"));
    }

    [Fact]
    public void Load_MigratesLegacyMinimizeToTrayAndSanitizesHotkeys()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(_configPath, """
        {
          "MinimizeToTray": false,
          "Hotkeys": {
            "TogglePause": "ctrl+alt+p",
            "UnknownAction": "Ctrl+Q",
            "SwitchMicrophone": "Shift+A"
          }
        }
        """);
        var service = new ConfigService(_configPath);

        var config = service.Load();

        Assert.False(config.CloseToTray);
        Assert.Single(config.Hotkeys);
        Assert.Equal("Ctrl+Alt+P", config.Hotkeys["TogglePause"]);
    }

    [Theory]
    [InlineData("uk-UA", "uk")]
    [InlineData("en-US", "en")]
    [InlineData("de-DE", "en")]
    public void Load_OnFirstLaunch_AutoDetectsLanguageFromSystemCulture(string cultureName, string expectedLanguage)
    {
        var service = new ConfigService(_configPath, () => new CultureInfo(cultureName));

        var config = service.Load();

        Assert.Equal(expectedLanguage, config.Language);
    }
}
