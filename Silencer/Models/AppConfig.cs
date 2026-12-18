using System.Globalization;

namespace Silencer.Models;

public enum AlertSoundPreset
{
    SoftChime,
    CrispPing,
    LowPulse,
    SystemExclamation,
    Custom
}

public enum OverlayPosition
{
    TopCenter,
    TopLeft,
    TopRight,
    MiddleLeft,
    Center,
    MiddleRight,
    BottomCenter,
    BottomLeft,
    BottomRight
}

public sealed class AppConfig
{
    public const double MinThresholdDb = -60.0;
    public const double MaxThresholdDb = 0.0;
    public const double DefaultThresholdDb = -18.0;

    public const int MinSustainMs = 100;
    public const int MaxSustainMs = 500;
    public const int DefaultSustainMs = 250;

    public const double MinCooldownSeconds = 1.0;
    public const double MaxCooldownSeconds = 5.0;
    public const double DefaultCooldownSeconds = 3.0;

    public const double MinNotificationVolume = 0.0;
    public const double MaxNotificationVolume = 1.0;
    public const double DefaultNotificationVolume = 0.7;

    public const double MinMeterOverlayWidth = 180.0;
    public const double MaxMeterOverlayWidth = 720.0;
    public const double DefaultMeterOverlayWidth = 280.0;

    public const double MinMeterOverlayHeight = 40.0;
    public const double MaxMeterOverlayHeight = 120.0;
    public const double DefaultMeterOverlayHeight = 62.0;

    public const double MinMeterOverlayOpacity = 0.2;
    public const double MaxMeterOverlayOpacity = 1.0;
    public const double DefaultMeterOverlayOpacity = 1.0;

    public const double MinMeterOverlayBackgroundOpacity = 0.0;
    public const double MaxMeterOverlayBackgroundOpacity = 1.0;
    public const double DefaultMeterOverlayBackgroundOpacity = 0.0;

    public const string DefaultOverlayGlowColor = "#E5484D";
    public const double MinOverlayGlowIntensity = 0.0;
    public const double MaxOverlayGlowIntensity = 1.0;
    public const double DefaultOverlayGlowIntensity = 1.0;

    public const int MaxOverlayTitleLength = 80;
    public const int MaxOverlaySubtitleLength = 120;

    public const string DefaultScheduleStart = "22:00";
    public const string DefaultScheduleEnd = "08:00";
    public const string DefaultLanguage = "en";

    public string? DeviceId { get; set; }
    public double ThresholdDb { get; set; } = DefaultThresholdDb;
    public int SustainDurationMs { get; set; } = DefaultSustainMs;
    public bool SoundAlertEnabled { get; set; } = true;
    public double CooldownSeconds { get; set; } = DefaultCooldownSeconds;
    public bool CloseToTray { get; set; } = true;
    public bool StartMinimizedToTray { get; set; } = true;
    public bool WindowsNotificationsEnabled { get; set; } = true;
    public bool UiAnimationsEnabled { get; set; } = true;
    public Dictionary<string, string> Hotkeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool ScheduleEnabled { get; set; }
    public string ScheduleStartTime { get; set; } = DefaultScheduleStart;
    public string ScheduleEndTime { get; set; } = DefaultScheduleEnd;
    public bool OverlayEnabled { get; set; } = true;
    public bool OverlayPulseEnabled { get; set; } = true;
    public bool KeepOverlayUntilSoundEnds { get; set; }
    public OverlayPosition OverlayPosition { get; set; } = OverlayPosition.TopCenter;
    public string OverlayGlowColor { get; set; } = DefaultOverlayGlowColor;
    public double OverlayGlowIntensity { get; set; } = DefaultOverlayGlowIntensity;
    public string? OverlayTitleText { get; set; }
    public string? OverlaySubtitleText { get; set; }
    public bool OverlayShowSubtitle { get; set; } = true;
    public bool OverlayTextInline { get; set; }
    public bool OverlayShowVisibilityShadow { get; set; } = true;
    public bool ShowMeterOverlayOnStartup { get; set; }
    public double? MeterOverlayLeft { get; set; }
    public double? MeterOverlayTop { get; set; }
    public double MeterOverlayWidth { get; set; } = DefaultMeterOverlayWidth;
    public double MeterOverlayHeight { get; set; } = DefaultMeterOverlayHeight;
    public double MeterOverlayOpacity { get; set; } = DefaultMeterOverlayOpacity;
    public double MeterOverlayBackgroundOpacity { get; set; } = DefaultMeterOverlayBackgroundOpacity;
    public AlertSoundPreset SoundPreset { get; set; } = AlertSoundPreset.SoftChime;
    public double NotificationVolume { get; set; } = DefaultNotificationVolume;
    public string? CustomSoundPath { get; set; }
    public string Language { get; set; } = DefaultLanguage;

    public AppConfig Sanitize()
    {
        var threshold = double.IsFinite(ThresholdDb)
            ? Math.Clamp(ThresholdDb, MinThresholdDb, MaxThresholdDb)
            : DefaultThresholdDb;

        var sustain = Math.Clamp(SustainDurationMs, MinSustainMs, MaxSustainMs);

        var cooldown = double.IsFinite(CooldownSeconds)
            ? Math.Clamp(CooldownSeconds, MinCooldownSeconds, MaxCooldownSeconds)
            : DefaultCooldownSeconds;

        var volume = double.IsFinite(NotificationVolume)
            ? Math.Clamp(NotificationVolume, MinNotificationVolume, MaxNotificationVolume)
            : DefaultNotificationVolume;

        var meterLeft = MeterOverlayLeft.HasValue && double.IsFinite(MeterOverlayLeft.Value)
            ? Math.Round(MeterOverlayLeft.Value, 1)
            : (double?)null;

        var meterTop = MeterOverlayTop.HasValue && double.IsFinite(MeterOverlayTop.Value)
            ? Math.Round(MeterOverlayTop.Value, 1)
            : (double?)null;

        var meterWidth = double.IsFinite(MeterOverlayWidth)
            ? Math.Clamp(MeterOverlayWidth, MinMeterOverlayWidth, MaxMeterOverlayWidth)
            : DefaultMeterOverlayWidth;

        var meterHeight = double.IsFinite(MeterOverlayHeight)
            ? Math.Clamp(MeterOverlayHeight, MinMeterOverlayHeight, MaxMeterOverlayHeight)
            : DefaultMeterOverlayHeight;

        var meterOpacity = double.IsFinite(MeterOverlayOpacity)
            ? Math.Clamp(MeterOverlayOpacity, MinMeterOverlayOpacity, MaxMeterOverlayOpacity)
            : DefaultMeterOverlayOpacity;

        var meterBgOpacity = double.IsFinite(MeterOverlayBackgroundOpacity)
            ? Math.Clamp(MeterOverlayBackgroundOpacity, MinMeterOverlayBackgroundOpacity, MaxMeterOverlayBackgroundOpacity)
            : DefaultMeterOverlayBackgroundOpacity;

        var glowIntensity = double.IsFinite(OverlayGlowIntensity)
            ? Math.Clamp(OverlayGlowIntensity, MinOverlayGlowIntensity, MaxOverlayGlowIntensity)
            : DefaultOverlayGlowIntensity;

        var lang = NormalizeLanguage(Language);
        var deviceId = string.IsNullOrWhiteSpace(DeviceId) ? null : DeviceId.Trim();
        var customSound = string.IsNullOrWhiteSpace(CustomSoundPath) ? null : CustomSoundPath.Trim();
        var soundPreset = Enum.IsDefined(SoundPreset) ? SoundPreset : AlertSoundPreset.SoftChime;
        var overlayPos = Enum.IsDefined(OverlayPosition) ? OverlayPosition : OverlayPosition.TopCenter;
        var glowColor = NormalizeHexColor(OverlayGlowColor);
        var titleText = NormalizeOptionalText(OverlayTitleText, MaxOverlayTitleLength);
        var subtitleText = NormalizeOptionalText(OverlaySubtitleText, MaxOverlaySubtitleLength);
        var hotkeys = SanitizeHotkeys(Hotkeys);

        return new AppConfig
        {
            DeviceId = deviceId,
            ThresholdDb = Math.Round(threshold, 1),
            SustainDurationMs = sustain,
            SoundAlertEnabled = SoundAlertEnabled,
            CooldownSeconds = Math.Round(cooldown, 1),
            CloseToTray = CloseToTray,
            StartMinimizedToTray = StartMinimizedToTray,
            WindowsNotificationsEnabled = WindowsNotificationsEnabled,
            UiAnimationsEnabled = UiAnimationsEnabled,
            Hotkeys = hotkeys,
            ScheduleEnabled = ScheduleEnabled,
            ScheduleStartTime = Services.ScheduleEvaluator.NormalizeTimeString(ScheduleStartTime, DefaultScheduleStart),
            ScheduleEndTime = Services.ScheduleEvaluator.NormalizeTimeString(ScheduleEndTime, DefaultScheduleEnd),
            OverlayEnabled = OverlayEnabled,
            OverlayPulseEnabled = OverlayPulseEnabled,
            KeepOverlayUntilSoundEnds = KeepOverlayUntilSoundEnds,
            OverlayPosition = overlayPos,
            OverlayGlowColor = glowColor,
            OverlayGlowIntensity = Math.Round(glowIntensity, 2),
            OverlayTitleText = titleText,
            OverlaySubtitleText = subtitleText,
            OverlayShowSubtitle = OverlayShowSubtitle,
            OverlayTextInline = OverlayTextInline,
            OverlayShowVisibilityShadow = OverlayShowVisibilityShadow,
            ShowMeterOverlayOnStartup = ShowMeterOverlayOnStartup,
            MeterOverlayLeft = meterLeft,
            MeterOverlayTop = meterTop,
            MeterOverlayWidth = Math.Round(meterWidth, 1),
            MeterOverlayHeight = Math.Round(meterHeight, 1),
            MeterOverlayOpacity = Math.Round(meterOpacity, 2),
            MeterOverlayBackgroundOpacity = Math.Round(meterBgOpacity, 2),
            SoundPreset = soundPreset,
            NotificationVolume = Math.Round(volume, 2),
            CustomSoundPath = customSound,
            Language = lang
        };
    }

    public static string NormalizeHexColor(string? hex, string fallback = DefaultOverlayGlowColor)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        var trimmed = hex.Trim();
        if (trimmed.StartsWith('#'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.Length != 6)
        {
            return fallback;
        }

        for (int i = 0; i < 6; i++)
        {
            if (!Uri.IsHexDigit(trimmed[i]))
            {
                return fallback;
            }
        }

        return "#" + trimmed.ToUpperInvariant();
    }

    public static string? NormalizeOptionalText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    public static string NormalizeLanguage(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return DefaultLanguage;
        }

        return code.Trim().ToLowerInvariant() switch
        {
            "uk" => "uk",
            _ => "en"
        };
    }

    public static string DetectSystemLanguage(CultureInfo? uiCulture = null)
    {
        var culture = uiCulture ?? CultureInfo.CurrentUICulture;
        return NormalizeLanguage(culture.TwoLetterISOLanguageName);
    }

    public static Dictionary<string, string> SanitizeHotkeys(Dictionary<string, string>? raw)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (raw is null || raw.Count == 0)
        {
            return result;
        }

        foreach (var kv in raw)
        {
            if (!Enum.TryParse<HotkeyAction>(kv.Key, ignoreCase: true, out var action))
            {
                continue;
            }

            if (HotkeyBinding.TryParse(kv.Value, out var binding) && binding is not null)
            {
                result[action.ToString()] = binding.ToConfigString();
            }
        }

        return result;
    }
}
