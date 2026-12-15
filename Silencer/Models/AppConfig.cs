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
    Center,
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

    public const string DefaultScheduleStart = "22:00";
    public const string DefaultScheduleEnd = "08:00";
    public const string DefaultLanguage = "en";

    public string? DeviceId { get; set; }
    public double ThresholdDb { get; set; } = DefaultThresholdDb;
    public int SustainDurationMs { get; set; } = DefaultSustainMs;
    public bool SoundAlertEnabled { get; set; } = true;
    public double CooldownSeconds { get; set; } = DefaultCooldownSeconds;
    public bool MinimizeToTray { get; set; } = true;
    public bool WindowsNotificationsEnabled { get; set; } = true;
    public bool ScheduleEnabled { get; set; }
    public string ScheduleStartTime { get; set; } = DefaultScheduleStart;
    public string ScheduleEndTime { get; set; } = DefaultScheduleEnd;
    public bool OverlayEnabled { get; set; } = true;
    public bool OverlayPulseEnabled { get; set; } = true;
    public bool KeepOverlayUntilSoundEnds { get; set; }
    public OverlayPosition OverlayPosition { get; set; } = OverlayPosition.TopCenter;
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

        var lang = NormalizeLanguage(Language);
        var deviceId = string.IsNullOrWhiteSpace(DeviceId) ? null : DeviceId.Trim();
        var customSound = string.IsNullOrWhiteSpace(CustomSoundPath) ? null : CustomSoundPath.Trim();
        var soundPreset = Enum.IsDefined(SoundPreset) ? SoundPreset : AlertSoundPreset.SoftChime;
        var overlayPos = Enum.IsDefined(OverlayPosition) ? OverlayPosition : OverlayPosition.TopCenter;

        return new AppConfig
        {
            DeviceId = deviceId,
            ThresholdDb = Math.Round(threshold, 1),
            SustainDurationMs = sustain,
            SoundAlertEnabled = SoundAlertEnabled,
            CooldownSeconds = Math.Round(cooldown, 1),
            MinimizeToTray = MinimizeToTray,
            WindowsNotificationsEnabled = WindowsNotificationsEnabled,
            ScheduleEnabled = ScheduleEnabled,
            ScheduleStartTime = Services.ScheduleEvaluator.NormalizeTimeString(ScheduleStartTime, DefaultScheduleStart),
            ScheduleEndTime = Services.ScheduleEvaluator.NormalizeTimeString(ScheduleEndTime, DefaultScheduleEnd),
            OverlayEnabled = OverlayEnabled,
            OverlayPulseEnabled = OverlayPulseEnabled,
            KeepOverlayUntilSoundEnds = KeepOverlayUntilSoundEnds,
            OverlayPosition = overlayPos,
            SoundPreset = soundPreset,
            NotificationVolume = Math.Round(volume, 2),
            CustomSoundPath = customSound,
            Language = lang
        };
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
}
