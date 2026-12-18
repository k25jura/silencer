using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Silencer.Models;
using Silencer.Services;

namespace Silencer.ViewModels;

public enum AppPage
{
    Home,
    Settings,
    Calibration
}

public sealed record LocalizedChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record OverlayAlertOptions(
    bool PulseEnabled,
    OverlayPosition Position,
    bool HoldUntilSoundEnds,
    string GlowColor,
    double GlowIntensity,
    string? TitleText,
    string? SubtitleText,
    bool ShowSubtitle,
    bool TextInline,
    bool ShowVisibilityShadow);

public sealed record GlowColorPreset(string Label, string Hex);

public sealed class OverlayAlertEventArgs(OverlayAlertOptions options) : EventArgs
{
    public OverlayAlertOptions Options { get; } = options;
    public bool PulseEnabled => Options.PulseEnabled;
    public OverlayPosition Position => Options.Position;
    public bool HoldUntilSoundEnds => Options.HoldUntilSoundEnds;
}

public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private const double AmbientPhaseMs = 3000.0;
    private const double NormalPhaseMs = 4000.0;
    private const double LoudPhaseMs = 4000.0;
    private const int CalibrationTickMs = 50;

    private readonly IAudioMonitorService _audioMonitor;
    private readonly SoundAlertService _soundAlert;
    private readonly ConfigService _configService;
    private readonly LocalizationService _loc;
    private readonly IStartupService _startupService;
    private readonly IShortcutService? _shortcutService;
    private readonly IHotkeyService? _hotkeyService;
    private readonly ISystemAnimationMonitor? _systemAnimationMonitor;
    private readonly IUpdateCheckService _updateCheckService;
    private readonly IWindowsNotificationService? _notificationService;
    private readonly Func<TimeSpan> _timeOfDayProvider;
    private readonly Func<bool>? _isAppFocusedProvider;
    private readonly Action<Action> _uiInvoke;
    private readonly System.Threading.Timer _saveDebounceTimer;
    private readonly System.Threading.Timer _calibrationTimer;
    private readonly System.Threading.Timer _resetConfirmTimer;
    private readonly System.Threading.Timer _scheduleTimer;
    private readonly System.Threading.Timer _updateResetTimer;
    private readonly List<CalibrationSample> _calibrationSamples = [];
    private readonly Dictionary<HotkeyAction, HotkeyBinding?> _hotkeyBindings = [];
    private readonly Dictionary<HotkeyAction, HotkeySlotViewModel> _hotkeySlotMap = [];

    private AudioLevelEventArgs? _pendingLevel;
    private int _levelUiDispatchQueued;
    private int _deviceRefreshQueued;
    private bool _suppressDeviceSwitch;
    private bool _suppressChoiceUpdate;
    private bool _wasPausedBeforeCalibration;
    private bool _disposed;

    private AppPage _currentPage = AppPage.Home;
    private AppPage _calibrationReturnPage = AppPage.Home;
    private bool _isGraphExpanded;
    private bool _isResetConfirmationPending;

    private AudioDeviceItem? _selectedDevice;
    private string? _preferredDeviceId;
    private double _currentDb = AudioSignalProcessor.MinDb;
    private double _sustainProgress;
    private bool _isAboveThreshold;
    private bool _isAlertActive;
    private double _thresholdDb = AppConfig.DefaultThresholdDb;
    private int _sustainDurationMs = AppConfig.DefaultSustainMs;
    private double _cooldownSeconds = AppConfig.DefaultCooldownSeconds;
    private bool _soundAlertEnabled = true;
    private bool _isSoundPlaying;
    private AlertSoundPreset _soundPreset = AlertSoundPreset.SoftChime;
    private double _notificationVolume = AppConfig.DefaultNotificationVolume;
    private string? _customSoundPath;
    private bool _closeToTray = true;
    private bool _startMinimizedToTray = true;
    private bool _windowsNotificationsEnabled = true;
    private bool _uiAnimationsEnabled = true;
    private bool _systemAnimationsEnabled = true;
    private bool _hasDesktopShortcut;
    private bool _hasStartMenuShortcut;
    private bool _scheduleEnabled;
    private string _scheduleStartTime = AppConfig.DefaultScheduleStart;
    private string _scheduleEndTime = AppConfig.DefaultScheduleEnd;
    private bool? _lastScheduledActive;
    private bool _overlayEnabled = true;
    private bool _overlayPulseEnabled = true;
    private bool _keepOverlayUntilSoundEnds;
    private OverlayPosition _overlayPosition = OverlayPosition.TopCenter;
    private string _overlayGlowColor = AppConfig.DefaultOverlayGlowColor;
    private string _overlayGlowColorInput = AppConfig.DefaultOverlayGlowColor;
    private double _overlayGlowIntensity = AppConfig.DefaultOverlayGlowIntensity;
    private string? _overlayTitleText;
    private string? _overlaySubtitleText;
    private bool _overlayShowSubtitle = true;
    private bool _overlayTextInline;
    private bool _overlayShowVisibilityShadow = true;
    private bool _showMeterOverlayOnStartup;
    private bool _isMeterOverlayVisible;
    private bool _isMeterOverlayUnlocked;
    private double? _meterOverlayLeft;
    private double? _meterOverlayTop;
    private double _meterOverlayWidth = AppConfig.DefaultMeterOverlayWidth;
    private double _meterOverlayHeight = AppConfig.DefaultMeterOverlayHeight;
    private double _meterOverlayOpacity = AppConfig.DefaultMeterOverlayOpacity;
    private double _meterOverlayBackgroundOpacity = AppConfig.DefaultMeterOverlayBackgroundOpacity;
    private bool _startWithWindows;
    private bool _isMonitoring;
    private AudioMonitorErrorKind _errorKind = AudioMonitorErrorKind.None;
    private string? _errorDetail;
    private DateTime _lastOverlayDeactivateLockUtc = DateTime.MinValue;

    private UpdateCheckStatus _updateStatus = UpdateCheckStatus.Idle;
    private string? _latestReleaseVersion;
    private string? _notifiedUpdateVersion;
    private string _latestReleaseUrl = UpdateCheckService.ReleasesPageUrl;
    internal int MinUpdateCheckDisplayMs { get; set; } = 350;
    internal int UpdateStatusResetDelayMs { get; set; } = 3500;

    private CalibrationPhase _calibrationPhase = CalibrationPhase.Idle;
    private double _calibrationPhaseElapsedMs;
    private double _calibrationProgress;
    private CalibrationResult? _calibrationResult;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<OverlayAlertEventArgs>? AlertVisualRequested;
    public event EventHandler? SoundPlaybackFinished;
    public event EventHandler<string>? OpenReleasePageRequested;
    public event EventHandler<double>? VolumeSampleRecorded;
    public event EventHandler? StateChanged;
    public event EventHandler<bool>? MeterOverlayShowRequested;
    public event EventHandler? MeterOverlayHideRequested;
    public event EventHandler? MeterOverlayLockRequested;
    public event EventHandler? MeterOverlayAppearanceChanged;

    public MainViewModel(
        IAudioMonitorService audioMonitor,
        SoundAlertService soundAlert,
        ConfigService configService,
        LocalizationService localization,
        Action<Action> uiInvoke,
        IStartupService? startupService = null,
        IUpdateCheckService? updateCheckService = null,
        IWindowsNotificationService? notificationService = null,
        Func<TimeSpan>? timeOfDayProvider = null,
        Func<bool>? isAppFocusedProvider = null,
        IHotkeyService? hotkeyService = null,
        IShortcutService? shortcutService = null,
        ISystemAnimationMonitor? systemAnimationMonitor = null)
    {
        _audioMonitor = audioMonitor ?? throw new ArgumentNullException(nameof(audioMonitor));
        _soundAlert = soundAlert ?? throw new ArgumentNullException(nameof(soundAlert));
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _loc = localization ?? throw new ArgumentNullException(nameof(localization));
        _uiInvoke = uiInvoke ?? throw new ArgumentNullException(nameof(uiInvoke));
        _startupService = startupService ?? new StartupService();
        _shortcutService = shortcutService;
        _hotkeyService = hotkeyService;
        _systemAnimationMonitor = systemAnimationMonitor;
        _updateCheckService = updateCheckService ?? new UpdateCheckService();
        _notificationService = notificationService;
        _timeOfDayProvider = timeOfDayProvider ?? (() => DateTime.Now.TimeOfDay);
        _isAppFocusedProvider = isAppFocusedProvider;

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        AppVersion = version is null ? "v1.0.0" : $"v{version.Major}.{version.Minor}.{version.Build}";

        _saveDebounceTimer = new System.Threading.Timer(_ => SaveConfigNow(), null, Timeout.Infinite, Timeout.Infinite);
        _calibrationTimer = new System.Threading.Timer(
            _ => _uiInvoke(() => TickCalibration(CalibrationTickMs)),
            null,
            Timeout.Infinite,
            Timeout.Infinite);
        _resetConfirmTimer = new System.Threading.Timer(
            _ => _uiInvoke(() => IsResetConfirmationPending = false),
            null,
            Timeout.Infinite,
            Timeout.Infinite);
        _scheduleTimer = new System.Threading.Timer(
            _ => _uiInvoke(() => EvaluateScheduleTick()),
            null,
            TimeSpan.FromSeconds(15),
            TimeSpan.FromSeconds(15));
        _updateResetTimer = new System.Threading.Timer(
            _ => _uiInvoke(ResetTransientUpdateStatus),
            null,
            Timeout.Infinite,
            Timeout.Infinite);

        TestAlertCommand = new RelayCommand(ExecuteTestAlert);
        PreviewSoundCommand = new RelayCommand(ExecutePreviewSound);
        TogglePauseCommand = new RelayCommand(ExecuteTogglePause);
        RetryMonitoringCommand = new RelayCommand(ExecuteRetryMonitoring);
        ToggleGraphCommand = new RelayCommand(() => IsGraphExpanded = !IsGraphExpanded);
        RefreshDevicesCommand = new RelayCommand(RefreshDevices);
        SelectLanguageCommand = new RelayCommand(param =>
        {
            if (param is string code)
            {
                CurrentLanguage = code;
            }
        });

        OpenSettingsCommand = new RelayCommand(() => NavigateTo(AppPage.Settings));
        OpenHomeCommand = new RelayCommand(() => NavigateTo(AppPage.Home));
        OpenCalibrationCommand = new RelayCommand(() => NavigateTo(AppPage.Calibration));
        StartCalibrationCommand = new RelayCommand(StartCalibration);
        CancelCalibrationCommand = new RelayCommand(CancelCalibration);
        ApplyCalibrationCommand = new RelayCommand(ApplyCalibration, () => _calibrationResult is not null);
        ResetDefaultsCommand = new RelayCommand(ExecuteResetDefaults);
        CheckForUpdatesCommand = new RelayCommand(ExecuteUpdateAction);
        OpenUpdateReleaseCommand = new RelayCommand(() => OpenReleasePageRequested?.Invoke(this, _latestReleaseUrl));
        ToggleMuteNotificationCommand = new RelayCommand(ExecuteToggleMuteNotification);
        ToggleMeterOverlayCommand = new RelayCommand(ExecuteToggleMeterOverlay);
        EditMeterOverlayCommand = new RelayCommand(ExecuteEditMeterOverlay);
        SelectGlowColorPresetCommand = new RelayCommand(param =>
        {
            if (param is string hex)
            {
                OverlayGlowColor = hex;
            }
        });

        InitializeHotkeySlots();
        LoadConfig();
        _systemAnimationsEnabled = _systemAnimationMonitor?.IsSystemAnimationEnabled ?? UiMotion.SystemEnabled;
        UiMotion.SystemEnabled = _systemAnimationsEnabled;
        UiMotion.UserEnabled = _uiAnimationsEnabled;

        _startupService.SyncExecutablePathIfEnabled();
        _startWithWindows = _startupService.IsEnabled();
        _shortcutService?.SyncExistingShortcuts();
        _hasDesktopShortcut = _shortcutService?.HasDesktopShortcut() ?? false;
        _hasStartMenuShortcut = _shortcutService?.HasStartMenuShortcut() ?? false;
        RebuildLocalizedChoices();

        _audioMonitor.LevelUpdated += OnAudioLevelUpdated;
        _audioMonitor.LoudThresholdSustained += OnLoudThresholdSustained;
        _audioMonitor.DevicesChanged += OnDevicesChanged;
        _audioMonitor.MonitorError += OnMonitorError;
        _soundAlert.PlaybackFinished += OnSoundPlaybackFinished;
        _soundAlert.PlaybackStateChanged += OnSoundPlaybackStateChanged;
        _loc.LanguageChanged += OnLanguageChanged;

        if (_hotkeyService is not null)
        {
            _hotkeyService.HotkeyPressed += OnGlobalHotkeyPressed;
            ApplyHotkeysToService();
        }

        if (_systemAnimationMonitor is not null)
        {
            _systemAnimationMonitor.SystemAnimationChanged += OnSystemAnimationChanged;
        }

        RefreshDevices();
        if (_scheduleEnabled)
        {
            ApplyScheduleState(notifyUser: false);
        }
        else
        {
            StartMonitoring();
        }
    }

    public static IReadOnlyList<string> ScheduleTimeOptions { get; } = BuildScheduleTimeOptions();

    private static IReadOnlyList<string> BuildScheduleTimeOptions()
    {
        var list = new List<string>(48);
        for (int hour = 0; hour < 24; hour++)
        {
            list.Add($"{hour:00}:00");
            list.Add($"{hour:00}:30");
        }

        return list;
    }

    public LocalizationService Loc => _loc;
    public string AppVersion { get; }
    public IReadOnlyList<LanguageOption> Languages => LocalizationService.SupportedLanguages;
    public ObservableCollection<AudioDeviceItem> Devices { get; } = [];
    public ObservableCollection<LocalizedChoice<AlertSoundPreset>> SoundPresetChoices { get; } = [];
    public ObservableCollection<LocalizedChoice<OverlayPosition>> OverlayPositionChoices { get; } = [];
    public ObservableCollection<HotkeySlotViewModel> HotkeySlots { get; } = [];

    public ICommand TestAlertCommand { get; }
    public ICommand PreviewSoundCommand { get; }
    public ICommand TogglePauseCommand { get; }
    public ICommand RetryMonitoringCommand { get; }
    public ICommand ToggleGraphCommand { get; }
    public ICommand RefreshDevicesCommand { get; }
    public ICommand SelectLanguageCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand OpenHomeCommand { get; }
    public ICommand OpenCalibrationCommand { get; }
    public ICommand StartCalibrationCommand { get; }
    public ICommand CancelCalibrationCommand { get; }
    public RelayCommand ApplyCalibrationCommand { get; }
    public ICommand ResetDefaultsCommand { get; }
    public ICommand CheckForUpdatesCommand { get; }
    public ICommand OpenUpdateReleaseCommand { get; }
    public static IReadOnlyList<GlowColorPreset> GlowColorPresets { get; } =
    [
        new("Crimson", "#E5484D"),
        new("Amber", "#F59E0B"),
        new("Cyan", "#38BDF8"),
        new("Violet", "#A855F7"),
        new("Emerald", "#22C55E"),
        new("White", "#EDEDED")
    ];

    public ICommand ToggleMuteNotificationCommand { get; }
    public ICommand ToggleMeterOverlayCommand { get; }
    public ICommand EditMeterOverlayCommand { get; }
    public ICommand SelectGlowColorPresetCommand { get; }

    public AppPage CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (_currentPage == value)
            {
                return;
            }

            _currentPage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsHomePage));
            OnPropertyChanged(nameof(IsSettingsPage));
            OnPropertyChanged(nameof(IsCalibrationPage));
        }
    }

    public bool IsHomePage => _currentPage == AppPage.Home;
    public bool IsSettingsPage => _currentPage == AppPage.Settings;
    public bool IsCalibrationPage => _currentPage == AppPage.Calibration;

    public bool IsGraphExpanded
    {
        get => _isGraphExpanded;
        set
        {
            if (_isGraphExpanded == value)
            {
                return;
            }

            _isGraphExpanded = value;
            OnPropertyChanged();
        }
    }

    public string CurrentLanguage
    {
        get => _loc.CurrentLanguage;
        set
        {
            var normalized = AppConfig.NormalizeLanguage(value);
            if (string.Equals(_loc.CurrentLanguage, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _loc.SetLanguage(normalized);
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentLanguageDisplay));
            OnPropertyChanged(nameof(IsEnglish));
            OnPropertyChanged(nameof(IsUkrainian));
            ScheduleSave();
        }
    }

    public string CurrentLanguageDisplay => IsUkrainian ? "Українська" : "English";
    public bool IsEnglish => string.Equals(_loc.CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);
    public bool IsUkrainian => string.Equals(_loc.CurrentLanguage, "uk", StringComparison.OrdinalIgnoreCase);

    public AudioDeviceItem? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (Equals(_selectedDevice, value))
            {
                return;
            }

            _selectedDevice = value;
            OnPropertyChanged();

            if (!_suppressDeviceSwitch && value is not null)
            {
                _preferredDeviceId = value.Id;
                ScheduleSave();
                if (IsMonitoring)
                {
                    ClearDeviceErrorState();
                    _audioMonitor.SwitchDevice(_preferredDeviceId);
                    IsMonitoring = _audioMonitor.IsMonitoring;
                }
                else if (HasDeviceError)
                {
                    StartMonitoring();
                }
            }
        }
    }

    public double CurrentDb
    {
        get => _currentDb;
        private set
        {
            if (Math.Abs(_currentDb - value) < 0.05)
            {
                return;
            }

            _currentDb = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentDbDisplay));
        }
    }

    public string CurrentDbDisplay =>
        IsMonitoring && !HasDeviceError
            ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} {1}", _currentDb, _loc["Unit_Db"])
            : $"--.- {_loc["Unit_Db"]}";

    public double SustainProgress
    {
        get => _sustainProgress;
        private set
        {
            if (Math.Abs(_sustainProgress - value) < 0.005)
            {
                return;
            }

            _sustainProgress = value;
            OnPropertyChanged();
        }
    }

    public bool IsAboveThreshold
    {
        get => _isAboveThreshold;
        private set
        {
            if (_isAboveThreshold == value)
            {
                return;
            }

            _isAboveThreshold = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MeterHeaderTitle));
        }
    }

    public bool IsAlertActive
    {
        get => _isAlertActive;
        private set
        {
            if (_isAlertActive == value)
            {
                return;
            }

            _isAlertActive = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MeterHeaderTitle));
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public double ThresholdDb
    {
        get => _thresholdDb;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, AppConfig.MinThresholdDb, AppConfig.MaxThresholdDb), 1);
            if (Math.Abs(_thresholdDb - clamped) < 0.05)
            {
                return;
            }

            _thresholdDb = clamped;
            _audioMonitor.ThresholdDb = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThresholdDisplay));
            ScheduleSave();
        }
    }

    public string ThresholdDisplay =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.#} {1}", _thresholdDb, _loc["Unit_Db"]);

    public int SustainDurationMs
    {
        get => _sustainDurationMs;
        set
        {
            var clamped = Math.Clamp(value, AppConfig.MinSustainMs, AppConfig.MaxSustainMs);
            if (_sustainDurationMs == clamped)
            {
                return;
            }

            _sustainDurationMs = clamped;
            _audioMonitor.SustainDurationMs = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SustainDisplay));
            ScheduleSave();
        }
    }

    public string SustainDisplay => $"{_sustainDurationMs} {_loc["Unit_Ms"]}";

    public double CooldownSeconds
    {
        get => _cooldownSeconds;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, AppConfig.MinCooldownSeconds, AppConfig.MaxCooldownSeconds), 1);
            if (Math.Abs(_cooldownSeconds - clamped) < 0.05)
            {
                return;
            }

            _cooldownSeconds = clamped;
            _soundAlert.CooldownSeconds = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CooldownDisplay));
            ScheduleSave();
        }
    }

    public string CooldownDisplay =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.0} {1}", _cooldownSeconds, _loc["Unit_Sec"]);

    public bool SoundAlertEnabled
    {
        get => _soundAlertEnabled;
        set
        {
            if (_soundAlertEnabled == value)
            {
                return;
            }

            _soundAlertEnabled = value;
            _soundAlert.IsEnabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNotificationMuted));
            ScheduleSave();
        }
    }

    public int NotificationVolumePercent
    {
        get => (int)Math.Round(_notificationVolume * 100.0);
        set
        {
            int clampedPct = Math.Clamp(value, 0, 100);
            double next = clampedPct / 100.0;
            if (Math.Abs(_notificationVolume - next) < 0.005)
            {
                return;
            }

            _notificationVolume = next;
            _soundAlert.NotificationVolume = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NotificationVolumeDisplay));
            OnPropertyChanged(nameof(IsNotificationMuted));
            ScheduleSave();
        }
    }

    public string NotificationVolumeDisplay => $"{NotificationVolumePercent}%";

    public bool IsNotificationMuted => !_soundAlertEnabled || NotificationVolumePercent == 0;

    public bool IsSoundPlaying
    {
        get => _isSoundPlaying;
        private set
        {
            if (_isSoundPlaying == value)
            {
                return;
            }

            _isSoundPlaying = value;
            OnPropertyChanged();
        }
    }

    public bool KeepOverlayUntilSoundEnds
    {
        get => _keepOverlayUntilSoundEnds;
        set
        {
            if (_keepOverlayUntilSoundEnds == value)
            {
                return;
            }

            _keepOverlayUntilSoundEnds = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public UpdateCheckStatus UpdateStatus
    {
        get => _updateStatus;
        private set
        {
            if (_updateStatus == value)
            {
                return;
            }

            _updateStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsUpdateAvailable));
            OnPropertyChanged(nameof(UpdateButtonLabel));
            OnPropertyChanged(nameof(UpdateHeaderTooltip));
        }
    }

    public bool IsUpdateAvailable => _updateStatus == UpdateCheckStatus.UpdateAvailable;

    public string LatestReleaseUrl => _latestReleaseUrl;

    public string UpdateButtonLabel => _updateStatus switch
    {
        UpdateCheckStatus.Checking => _loc["About_UpdateChecking"],
        UpdateCheckStatus.UpToDate => _loc["About_UpdateUpToDate"],
        UpdateCheckStatus.UpdateAvailable => _loc.Format("About_UpdateAvailable", _latestReleaseVersion ?? string.Empty),
        UpdateCheckStatus.Failed => _loc["About_UpdateFailed"],
        _ => _loc["About_CheckUpdates"]
    };

    public string UpdateHeaderTooltip =>
        _loc.Format("Header_UpdateTooltip", _latestReleaseVersion ?? string.Empty);

    public AlertSoundPreset SoundPreset
    {
        get => _soundPreset;
        set
        {
            if (_suppressChoiceUpdate || _soundPreset == value)
            {
                return;
            }

            _soundPreset = value;
            _soundAlert.SoundPreset = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCustomSoundSelected));
            ScheduleSave();
        }
    }

    public bool IsCustomSoundSelected => _soundPreset == AlertSoundPreset.Custom;

    public string? CustomSoundPath
    {
        get => _customSoundPath;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (string.Equals(_customSoundPath, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _customSoundPath = normalized;
            _soundAlert.CustomSoundPath = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CustomSoundFileName));
            ScheduleSave();
        }
    }

    public string CustomSoundFileName =>
        string.IsNullOrWhiteSpace(_customSoundPath)
            ? _loc["Settings_SoundCustomNone"]
            : Path.GetFileName(_customSoundPath);

    public bool OverlayEnabled
    {
        get => _overlayEnabled;
        set
        {
            if (_overlayEnabled == value)
            {
                return;
            }

            _overlayEnabled = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool OverlayPulseEnabled
    {
        get => _overlayPulseEnabled;
        set
        {
            if (_overlayPulseEnabled == value)
            {
                return;
            }

            _overlayPulseEnabled = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public OverlayPosition OverlayPosition
    {
        get => _overlayPosition;
        set
        {
            if (_suppressChoiceUpdate || _overlayPosition == value)
            {
                return;
            }

            _overlayPosition = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedOverlayPositionLabel));
            ScheduleSave();
        }
    }

    public string SelectedOverlayPositionLabel => _overlayPosition switch
    {
        OverlayPosition.TopLeft => _loc["OverlayPos_TopLeft"],
        OverlayPosition.TopRight => _loc["OverlayPos_TopRight"],
        OverlayPosition.MiddleLeft => _loc["OverlayPos_MiddleLeft"],
        OverlayPosition.Center => _loc["OverlayPos_Center"],
        OverlayPosition.MiddleRight => _loc["OverlayPos_MiddleRight"],
        OverlayPosition.BottomLeft => _loc["OverlayPos_BottomLeft"],
        OverlayPosition.BottomCenter => _loc["OverlayPos_BottomCenter"],
        OverlayPosition.BottomRight => _loc["OverlayPos_BottomRight"],
        _ => _loc["OverlayPos_TopCenter"]
    };

    public string OverlayGlowColor
    {
        get => _overlayGlowColor;
        set
        {
            var normalized = AppConfig.NormalizeHexColor(value, _overlayGlowColor);
            if (string.Equals(_overlayGlowColor, normalized, StringComparison.Ordinal))
            {
                if (!string.Equals(_overlayGlowColorInput, normalized, StringComparison.Ordinal))
                {
                    _overlayGlowColorInput = normalized;
                    OnPropertyChanged(nameof(OverlayGlowColorInput));
                }

                return;
            }

            _overlayGlowColor = normalized;
            _overlayGlowColorInput = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OverlayGlowColorInput));
            ScheduleSave();
        }
    }

    public string OverlayGlowColorInput
    {
        get => _overlayGlowColorInput;
        set
        {
            var raw = value ?? string.Empty;
            if (string.Equals(_overlayGlowColorInput, raw, StringComparison.Ordinal))
            {
                return;
            }

            _overlayGlowColorInput = raw;
            OnPropertyChanged();

            var candidate = AppConfig.NormalizeHexColor(raw, string.Empty);
            if (!string.IsNullOrEmpty(candidate) && !string.Equals(_overlayGlowColor, candidate, StringComparison.Ordinal))
            {
                _overlayGlowColor = candidate;
                OnPropertyChanged(nameof(OverlayGlowColor));
                ScheduleSave();
            }
        }
    }

    public double OverlayGlowIntensity => _overlayGlowIntensity;

    public int OverlayGlowIntensityPercent
    {
        get => (int)Math.Round(_overlayGlowIntensity * 100.0);
        set
        {
            int clampedPct = Math.Clamp(value, 0, 100);
            double next = clampedPct / 100.0;
            if (Math.Abs(_overlayGlowIntensity - next) < 0.005)
            {
                return;
            }

            _overlayGlowIntensity = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OverlayGlowIntensity));
            OnPropertyChanged(nameof(OverlayGlowIntensityDisplay));
            ScheduleSave();
        }
    }

    public string OverlayGlowIntensityDisplay => $"{OverlayGlowIntensityPercent}%";

    public string OverlayTitleText
    {
        get => _overlayTitleText ?? string.Empty;
        set
        {
            var normalized = AppConfig.NormalizeOptionalText(value, AppConfig.MaxOverlayTitleLength);
            if (string.Equals(_overlayTitleText, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _overlayTitleText = normalized;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public string OverlaySubtitleText
    {
        get => _overlaySubtitleText ?? string.Empty;
        set
        {
            var normalized = AppConfig.NormalizeOptionalText(value, AppConfig.MaxOverlaySubtitleLength);
            if (string.Equals(_overlaySubtitleText, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _overlaySubtitleText = normalized;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool OverlayShowSubtitle
    {
        get => _overlayShowSubtitle;
        set
        {
            if (_overlayShowSubtitle == value)
            {
                return;
            }

            _overlayShowSubtitle = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool OverlayTextInline
    {
        get => _overlayTextInline;
        set
        {
            if (_overlayTextInline == value)
            {
                return;
            }

            _overlayTextInline = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool OverlayShowVisibilityShadow
    {
        get => _overlayShowVisibilityShadow;
        set
        {
            if (_overlayShowVisibilityShadow == value)
            {
                return;
            }

            _overlayShowVisibilityShadow = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool ShowMeterOverlayOnStartup
    {
        get => _showMeterOverlayOnStartup;
        set
        {
            if (_showMeterOverlayOnStartup == value)
            {
                return;
            }

            _showMeterOverlayOnStartup = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool IsMeterOverlayVisible
    {
        get => _isMeterOverlayVisible;
        set
        {
            if (_isMeterOverlayVisible == value)
            {
                return;
            }

            if (value)
            {
                MeterOverlayShowRequested?.Invoke(this, false);
            }
            else
            {
                MeterOverlayHideRequested?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool IsMeterOverlayUnlocked => _isMeterOverlayUnlocked;

    public bool AreMeterOverlayAppearanceControlsEnabled => _isMeterOverlayVisible || _isMeterOverlayUnlocked;

    public string EditMeterOverlayButtonLabel =>
        _isMeterOverlayUnlocked
            ? _loc["Settings_MeterOverlayLock"]
            : _loc["Settings_MeterOverlayEdit"];

    public double? MeterOverlayLeft => _meterOverlayLeft;
    public double? MeterOverlayTop => _meterOverlayTop;
    public double MeterOverlayWidth => _meterOverlayWidth;
    public double MeterOverlayHeight => _meterOverlayHeight;
    public double MeterOverlayOpacity => _meterOverlayOpacity;
    public double MeterOverlayBackgroundOpacity => _meterOverlayBackgroundOpacity;

    public int MeterOverlayOpacityPercent
    {
        get => (int)Math.Round(_meterOverlayOpacity * 100.0);
        set
        {
            int clampedPct = Math.Clamp(value, 20, 100);
            double next = clampedPct / 100.0;
            if (Math.Abs(_meterOverlayOpacity - next) < 0.005)
            {
                return;
            }

            _meterOverlayOpacity = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MeterOverlayOpacity));
            OnPropertyChanged(nameof(MeterOverlayOpacityDisplay));
            MeterOverlayAppearanceChanged?.Invoke(this, EventArgs.Empty);
            ScheduleSave();
        }
    }

    public string MeterOverlayOpacityDisplay => $"{MeterOverlayOpacityPercent}%";

    public int MeterOverlayBackgroundOpacityPercent
    {
        get => (int)Math.Round(_meterOverlayBackgroundOpacity * 100.0);
        set
        {
            int clampedPct = Math.Clamp(value, 0, 100);
            double next = clampedPct / 100.0;
            if (Math.Abs(_meterOverlayBackgroundOpacity - next) < 0.005)
            {
                return;
            }

            _meterOverlayBackgroundOpacity = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MeterOverlayBackgroundOpacity));
            OnPropertyChanged(nameof(MeterOverlayBackgroundOpacityDisplay));
            MeterOverlayAppearanceChanged?.Invoke(this, EventArgs.Empty);
            ScheduleSave();
        }
    }

    public string MeterOverlayBackgroundOpacityDisplay => $"{MeterOverlayBackgroundOpacityPercent}%";

    public bool StartMinimizedToTray
    {
        get => _startMinimizedToTray;
        set
        {
            if (_startMinimizedToTray == value)
            {
                return;
            }

            _startMinimizedToTray = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool CloseToTray
    {
        get => _closeToTray;
        set
        {
            if (_closeToTray == value)
            {
                return;
            }

            _closeToTray = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool UiAnimationsEnabled
    {
        get => _uiAnimationsEnabled && _systemAnimationsEnabled;
        set
        {
            if (!_systemAnimationsEnabled)
            {
                OnPropertyChanged();
                return;
            }

            if (_uiAnimationsEnabled == value)
            {
                return;
            }

            _uiAnimationsEnabled = value;
            UiMotion.UserEnabled = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool CanToggleUiAnimations => _systemAnimationsEnabled;
    public bool IsUiAnimationsBlockedBySystem => !_systemAnimationsEnabled;
    public string UiAnimationsHint => _systemAnimationsEnabled
        ? _loc["Settings_UiAnimationsHint"]
        : _loc["Settings_UiAnimationsSystemDisabledHint"];

    public bool HasDesktopShortcut
    {
        get => _hasDesktopShortcut;
        set
        {
            if (_hasDesktopShortcut == value)
            {
                return;
            }

            if (_shortcutService is not null)
            {
                _shortcutService.SetDesktopShortcut(value);
                _hasDesktopShortcut = _shortcutService.HasDesktopShortcut();
            }
            else
            {
                _hasDesktopShortcut = value;
            }

            OnPropertyChanged();
        }
    }

    public bool HasStartMenuShortcut
    {
        get => _hasStartMenuShortcut;
        set
        {
            if (_hasStartMenuShortcut == value)
            {
                return;
            }

            if (_shortcutService is not null)
            {
                _shortcutService.SetStartMenuShortcut(value);
                _hasStartMenuShortcut = _shortcutService.HasStartMenuShortcut();
            }
            else
            {
                _hasStartMenuShortcut = value;
            }

            OnPropertyChanged();
        }
    }

    public bool WindowsNotificationsEnabled
    {
        get => _windowsNotificationsEnabled;
        set
        {
            if (_windowsNotificationsEnabled == value)
            {
                return;
            }

            _windowsNotificationsEnabled = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    public bool ScheduleEnabled
    {
        get => _scheduleEnabled;
        set
        {
            if (_scheduleEnabled == value)
            {
                return;
            }

            _scheduleEnabled = value;
            OnPropertyChanged();
            ScheduleSave();

            if (_scheduleEnabled)
            {
                ApplyScheduleState(notifyUser: false);
            }
            else
            {
                _lastScheduledActive = null;
            }
        }
    }

    public string ScheduleStartTime
    {
        get => _scheduleStartTime;
        set
        {
            var normalized = ScheduleEvaluator.NormalizeTimeString(value, AppConfig.DefaultScheduleStart);
            if (string.Equals(_scheduleStartTime, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _scheduleStartTime = normalized;
            OnPropertyChanged();
            ScheduleSave();

            if (_scheduleEnabled)
            {
                ApplyScheduleState(notifyUser: false);
            }
        }
    }

    public string ScheduleEndTime
    {
        get => _scheduleEndTime;
        set
        {
            var normalized = ScheduleEvaluator.NormalizeTimeString(value, AppConfig.DefaultScheduleEnd);
            if (string.Equals(_scheduleEndTime, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _scheduleEndTime = normalized;
            OnPropertyChanged();
            ScheduleSave();

            if (_scheduleEnabled)
            {
                ApplyScheduleState(notifyUser: false);
            }
        }
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (_startWithWindows == value)
            {
                return;
            }

            try
            {
                _startupService.SetEnabled(value);
                _startWithWindows = _startupService.IsEnabled();
            }
            catch
            {
                _startWithWindows = _startupService.IsEnabled();
            }

            OnPropertyChanged();
        }
    }

    public bool IsResetConfirmationPending
    {
        get => _isResetConfirmationPending;
        private set
        {
            if (_isResetConfirmationPending == value)
            {
                return;
            }

            _isResetConfirmationPending = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResetButtonLabel));
        }
    }

    public string ResetButtonLabel =>
        _isResetConfirmationPending ? _loc["Settings_ResetConfirm"] : _loc["Settings_ResetButton"];

    public bool IsMonitoring
    {
        get => _isMonitoring;
        private set
        {
            if (_isMonitoring == value)
            {
                return;
            }

            _isMonitoring = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsPaused));
            OnPropertyChanged(nameof(PauseButtonLabel));
            OnPropertyChanged(nameof(MeterHeaderTitle));
            OnPropertyChanged(nameof(CurrentDbDisplay));
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsPaused => !_isMonitoring;
    public AudioMonitorErrorKind ErrorKind => _errorKind;
    public bool HasDeviceError => _errorKind != AudioMonitorErrorKind.None;
    public string PauseButtonLabel => IsMonitoring ? _loc["Action_Pause"] : _loc["Action_Resume"];

    public string DeviceErrorMessage
    {
        get
        {
            return _errorKind switch
            {
                AudioMonitorErrorKind.NoDevice => _loc["DeviceError_NoDevice"],
                AudioMonitorErrorKind.Disconnected => _loc["DeviceError_Disconnected"],
                AudioMonitorErrorKind.OpenFailed when IsUnsupportedFormatDetail(_errorDetail) => _loc["DeviceError_UnsupportedFormat"],
                AudioMonitorErrorKind.OpenFailed when !string.IsNullOrWhiteSpace(_errorDetail) =>
                    _loc.Format("DeviceError_OpenFailedDetail", _errorDetail),
                AudioMonitorErrorKind.OpenFailed => _loc["DeviceError_OpenFailed"],
                _ => string.Empty
            };
        }
    }

    public string MeterHeaderTitle
    {
        get
        {
            if (HasDeviceError)
            {
                return _errorKind == AudioMonitorErrorKind.OpenFailed
                    ? _loc["Meter_MicError"]
                    : _loc["Meter_NoSignal"];
            }

            if (!IsMonitoring)
            {
                return _loc["Meter_Paused"];
            }

            if (IsAlertActive || IsAboveThreshold)
            {
                return _loc["Meter_Loud"];
            }

            return _loc["Meter_Monitoring"];
        }
    }

    // --- Calibration state ---

    public CalibrationPhase CalibrationPhase
    {
        get => _calibrationPhase;
        private set
        {
            if (_calibrationPhase == value)
            {
                return;
            }

            _calibrationPhase = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCalibrationIdle));
            OnPropertyChanged(nameof(IsCalibrationRunning));
            OnPropertyChanged(nameof(IsCalibrationCompleted));
            OnPropertyChanged(nameof(CalibrationStepBadge));
            OnPropertyChanged(nameof(CalibrationHeading));
            OnPropertyChanged(nameof(CalibrationBody));
        }
    }

    public bool IsCalibrationIdle => _calibrationPhase == CalibrationPhase.Idle;
    public bool IsCalibrationRunning =>
        _calibrationPhase is CalibrationPhase.Ambient or CalibrationPhase.NormalSpeech or CalibrationPhase.LoudSpeech;
    public bool IsCalibrationCompleted => _calibrationPhase == CalibrationPhase.Completed;

    public double CalibrationProgress
    {
        get => _calibrationProgress;
        private set
        {
            if (Math.Abs(_calibrationProgress - value) < 0.004)
            {
                return;
            }

            _calibrationProgress = value;
            OnPropertyChanged();
        }
    }

    public CalibrationResult? CalibrationResult
    {
        get => _calibrationResult;
        private set
        {
            _calibrationResult = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CalibrationLowSignal));
            OnPropertyChanged(nameof(CalibrationNormalDisplay));
            OnPropertyChanged(nameof(CalibrationLoudDisplay));
            OnPropertyChanged(nameof(CalibrationThresholdDisplay));
            OnPropertyChanged(nameof(CalibrationSustainDisplay));
            ApplyCalibrationCommand.RaiseCanExecuteChanged();
        }
    }

    public bool CalibrationLowSignal => _calibrationResult is { HasEnoughSignal: false };

    public string CalibrationStepBadge => _calibrationPhase switch
    {
        CalibrationPhase.Ambient => _loc["Calib_Step1Badge"],
        CalibrationPhase.NormalSpeech => _loc["Calib_Step2Badge"],
        CalibrationPhase.LoudSpeech => _loc["Calib_Step3Badge"],
        _ => string.Empty
    };

    public string CalibrationHeading => _calibrationPhase switch
    {
        CalibrationPhase.Ambient => _loc["Calib_AmbientTitle"],
        CalibrationPhase.NormalSpeech => _loc["Calib_NormalTitle"],
        CalibrationPhase.LoudSpeech => _loc["Calib_LoudTitle"],
        CalibrationPhase.Completed => _loc["Calib_DoneTitle"],
        _ => _loc["Calib_IdleTitle"]
    };

    public string CalibrationBody => _calibrationPhase switch
    {
        CalibrationPhase.Ambient => _loc["Calib_AmbientBody"],
        CalibrationPhase.NormalSpeech => _loc["Calib_NormalBody"],
        CalibrationPhase.LoudSpeech => _loc["Calib_LoudBody"],
        CalibrationPhase.Completed => _loc["Calib_DoneBody"],
        _ => _loc["Calib_IdleBody"]
    };

    public string CalibrationNormalDisplay => _calibrationResult is null
        ? "--"
        : string.Format(CultureInfo.InvariantCulture, "{0:0.#} {1}", _calibrationResult.NormalSpeechDb, _loc["Unit_Db"]);

    public string CalibrationLoudDisplay => _calibrationResult is null
        ? "--"
        : string.Format(CultureInfo.InvariantCulture, "{0:0.#} {1}", _calibrationResult.LoudSpeechDb, _loc["Unit_Db"]);

    public string CalibrationThresholdDisplay => _calibrationResult is null
        ? "--"
        : string.Format(CultureInfo.InvariantCulture, "{0:0.#} {1}", _calibrationResult.RecommendedThresholdDb, _loc["Unit_Db"]);

    public string CalibrationSustainDisplay => _calibrationResult is null
        ? "--"
        : $"{_calibrationResult.RecommendedSustainMs} {_loc["Unit_Ms"]}";

    public void NavigateTo(AppPage page)
    {
        if (page == AppPage.Calibration && CurrentPage != AppPage.Calibration)
        {
            _calibrationReturnPage = CurrentPage;
            ResetCalibrationToIdle();
        }
        else if (CurrentPage == AppPage.Calibration && page != AppPage.Calibration && IsCalibrationRunning)
        {
            StopCalibrationCore(restorePause: true);
        }

        if (page != AppPage.Settings)
        {
            IsResetConfirmationPending = false;
            _resetConfirmTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        if (page == AppPage.Settings)
        {
            var actualStartup = _startupService.IsEnabled();
            if (_startWithWindows != actualStartup)
            {
                _startWithWindows = actualStartup;
                OnPropertyChanged(nameof(StartWithWindows));
            }
        }

        CurrentPage = page;
    }

    public void SetCustomSoundFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        CustomSoundPath = filePath;
        SoundPreset = AlertSoundPreset.Custom;
    }

    public void StartCalibration()
    {
        _calibrationSamples.Clear();
        CalibrationResult = null;
        _calibrationPhaseElapsedMs = 0.0;
        CalibrationProgress = 0.0;

        _wasPausedBeforeCalibration = !IsMonitoring;
        if (!IsMonitoring)
        {
            RefreshDevices();
            StartMonitoring();
        }

        CalibrationPhase = CalibrationPhase.Ambient;
        _calibrationTimer.Change(CalibrationTickMs, CalibrationTickMs);
    }

    public void CancelCalibration()
    {
        StopCalibrationCore(restorePause: true);
        ResetCalibrationToIdle();
        NavigateTo(_calibrationReturnPage);
    }

    public void ApplyCalibration()
    {
        if (_calibrationResult is null)
        {
            return;
        }

        ThresholdDb = _calibrationResult.RecommendedThresholdDb;
        SustainDurationMs = _calibrationResult.RecommendedSustainMs;
        SaveConfigNow();

        _wasPausedBeforeCalibration = false;
        ResetCalibrationToIdle();
        NavigateTo(_calibrationReturnPage);
    }

    public void ExecuteResetDefaults()
    {
        if (!IsResetConfirmationPending)
        {
            IsResetConfirmationPending = true;
            _resetConfirmTimer.Change(4000, Timeout.Infinite);
            return;
        }

        _resetConfirmTimer.Change(Timeout.Infinite, Timeout.Infinite);
        IsResetConfirmationPending = false;
        ResetToDefaultsNow();
    }

    public void ResetToDefaultsNow()
    {
        var defaults = new AppConfig { Language = CurrentLanguage }.Sanitize();

        _preferredDeviceId = defaults.DeviceId;
        ThresholdDb = defaults.ThresholdDb;
        SustainDurationMs = defaults.SustainDurationMs;
        CooldownSeconds = defaults.CooldownSeconds;
        SoundAlertEnabled = defaults.SoundAlertEnabled;
        SoundPreset = defaults.SoundPreset;
        NotificationVolumePercent = (int)Math.Round(defaults.NotificationVolume * 100.0);
        CustomSoundPath = defaults.CustomSoundPath;
        OverlayEnabled = defaults.OverlayEnabled;
        OverlayPulseEnabled = defaults.OverlayPulseEnabled;
        KeepOverlayUntilSoundEnds = defaults.KeepOverlayUntilSoundEnds;
        OverlayPosition = defaults.OverlayPosition;
        OverlayGlowColor = defaults.OverlayGlowColor;
        OverlayGlowIntensityPercent = (int)Math.Round(defaults.OverlayGlowIntensity * 100.0);
        OverlayTitleText = string.Empty;
        OverlaySubtitleText = string.Empty;
        OverlayShowSubtitle = defaults.OverlayShowSubtitle;
        OverlayTextInline = defaults.OverlayTextInline;
        OverlayShowVisibilityShadow = defaults.OverlayShowVisibilityShadow;
        ShowMeterOverlayOnStartup = defaults.ShowMeterOverlayOnStartup;
        _meterOverlayLeft = defaults.MeterOverlayLeft;
        _meterOverlayTop = defaults.MeterOverlayTop;
        _meterOverlayWidth = defaults.MeterOverlayWidth;
        _meterOverlayHeight = defaults.MeterOverlayHeight;
        MeterOverlayOpacityPercent = (int)Math.Round(defaults.MeterOverlayOpacity * 100.0);
        MeterOverlayBackgroundOpacityPercent = (int)Math.Round(defaults.MeterOverlayBackgroundOpacity * 100.0);
        MeterOverlayHideRequested?.Invoke(this, EventArgs.Empty);
        CloseToTray = defaults.CloseToTray;
        StartMinimizedToTray = defaults.StartMinimizedToTray;
        WindowsNotificationsEnabled = defaults.WindowsNotificationsEnabled;
        _uiAnimationsEnabled = defaults.UiAnimationsEnabled;
        UiMotion.UserEnabled = _uiAnimationsEnabled;
        OnPropertyChanged(nameof(UiAnimationsEnabled));
        ClearAllHotkeys();
        ScheduleEnabled = defaults.ScheduleEnabled;
        ScheduleStartTime = defaults.ScheduleStartTime;
        ScheduleEndTime = defaults.ScheduleEndTime;
        StartWithWindows = false;

        RefreshDevices();
        if (IsMonitoring)
        {
            ClearDeviceErrorState();
            _audioMonitor.SwitchDevice(_preferredDeviceId);
            IsMonitoring = _audioMonitor.IsMonitoring;
        }

        SaveConfigNow();
    }

    internal void TickCalibration(double deltaMs)
    {
        if (_disposed || !IsCalibrationRunning)
        {
            return;
        }

        _calibrationSamples.Add(new CalibrationSample(_calibrationPhase, _currentDb, deltaMs));
        _calibrationPhaseElapsedMs += deltaMs;

        double targetDurationMs = _calibrationPhase switch
        {
            CalibrationPhase.Ambient => AmbientPhaseMs,
            CalibrationPhase.NormalSpeech => NormalPhaseMs,
            CalibrationPhase.LoudSpeech => LoudPhaseMs,
            _ => AmbientPhaseMs
        };

        CalibrationProgress = Math.Clamp(_calibrationPhaseElapsedMs / targetDurationMs, 0.0, 1.0);

        if (_calibrationPhaseElapsedMs < targetDurationMs)
        {
            return;
        }

        _calibrationPhaseElapsedMs = 0.0;
        CalibrationProgress = 0.0;

        if (_calibrationPhase == CalibrationPhase.Ambient)
        {
            CalibrationPhase = CalibrationPhase.NormalSpeech;
        }
        else if (_calibrationPhase == CalibrationPhase.NormalSpeech)
        {
            CalibrationPhase = CalibrationPhase.LoudSpeech;
        }
        else if (_calibrationPhase == CalibrationPhase.LoudSpeech)
        {
            _calibrationTimer.Change(Timeout.Infinite, Timeout.Infinite);
            CalibrationResult = CalibrationAnalyzer.Analyze(_calibrationSamples);
            CalibrationProgress = 1.0;
            CalibrationPhase = CalibrationPhase.Completed;
        }
    }

    private void StopCalibrationCore(bool restorePause)
    {
        _calibrationTimer.Change(Timeout.Infinite, Timeout.Infinite);
        if (restorePause && _wasPausedBeforeCalibration && IsMonitoring)
        {
            StopMonitoring();
        }

        _wasPausedBeforeCalibration = false;
    }

    private void ResetCalibrationToIdle()
    {
        _calibrationTimer.Change(Timeout.Infinite, Timeout.Infinite);
        _calibrationSamples.Clear();
        _calibrationPhaseElapsedMs = 0.0;
        CalibrationProgress = 0.0;
        CalibrationResult = null;
        CalibrationPhase = CalibrationPhase.Idle;
    }

    public void RefreshDevices()
    {
        var list = _audioMonitor.GetCaptureDevices(
            _loc["Device_SystemDefault"],
            name => _loc.Format("Device_SystemDefaultNamed", name));

        _suppressDeviceSwitch = true;
        try
        {
            Devices.Clear();
            foreach (var item in list)
            {
                Devices.Add(item);
            }

            var match = !string.IsNullOrWhiteSpace(_preferredDeviceId)
                ? Devices.FirstOrDefault(d => string.Equals(d.Id, _preferredDeviceId, StringComparison.OrdinalIgnoreCase))
                : null;

            SelectedDevice = match ?? Devices.FirstOrDefault();
        }
        finally
        {
            _suppressDeviceSwitch = false;
        }
    }

    public void StartMonitoring()
    {
        ClearDeviceErrorState();
        _audioMonitor.ThresholdDb = _thresholdDb;
        _audioMonitor.SustainDurationMs = _sustainDurationMs;
        _audioMonitor.Start(_preferredDeviceId);
        IsMonitoring = _audioMonitor.IsMonitoring;
    }

    public void StopMonitoring()
    {
        ClearDeviceErrorState();
        _audioMonitor.Stop();
        IsMonitoring = false;
        CurrentDb = AudioSignalProcessor.MinDb;
        SustainProgress = 0.0;
        IsAboveThreshold = false;
        IsAlertActive = false;
    }

    public void ExecuteRetryMonitoring()
    {
        RefreshDevices();
        StartMonitoring();
    }

    private void ClearDeviceErrorState()
    {
        bool hadError = _errorKind != AudioMonitorErrorKind.None || _errorDetail is not null;
        _errorKind = AudioMonitorErrorKind.None;
        _errorDetail = null;
        if (hadError)
        {
            OnPropertyChanged(nameof(ErrorKind));
            OnPropertyChanged(nameof(HasDeviceError));
            OnPropertyChanged(nameof(DeviceErrorMessage));
            OnPropertyChanged(nameof(MeterHeaderTitle));
            OnPropertyChanged(nameof(CurrentDbDisplay));
        }
    }

    private static bool IsUnsupportedFormatDetail(string? detail) =>
        !string.IsNullOrWhiteSpace(detail) &&
        (detail.Contains("88890008", StringComparison.OrdinalIgnoreCase) ||
         detail.Contains("UNSUPPORTED_FORMAT", StringComparison.OrdinalIgnoreCase));

    public void ExecuteTogglePause()
    {
        if (IsMonitoring)
        {
            StopMonitoring();
            SendWindowsNotification(_loc["Notif_MonitoringPausedTitle"], _loc["Notif_MonitoringPausedBody"]);
        }
        else
        {
            RefreshDevices();
            StartMonitoring();
            if (IsMonitoring)
            {
                SendWindowsNotification(_loc["Notif_MonitoringStartedTitle"], _loc["Notif_MonitoringStartedBody"]);
            }
        }
    }

    internal void EvaluateScheduleTick()
    {
        if (_disposed || !_scheduleEnabled || IsCalibrationRunning)
        {
            return;
        }

        if (!ScheduleEvaluator.TryParseTime(_scheduleStartTime, out var start) ||
            !ScheduleEvaluator.TryParseTime(_scheduleEndTime, out var end))
        {
            return;
        }

        bool shouldBeActive = ScheduleEvaluator.IsWithinSchedule(_timeOfDayProvider(), start, end);
        if (_lastScheduledActive.HasValue && _lastScheduledActive.Value == shouldBeActive)
        {
            return;
        }

        _lastScheduledActive = shouldBeActive;

        if (shouldBeActive && !IsMonitoring)
        {
            RefreshDevices();
            StartMonitoring();
            if (IsMonitoring)
            {
                SendWindowsNotification(_loc["Notif_MonitoringStartedTitle"], _loc["Notif_MonitoringStartedScheduleBody"]);
            }
        }
        else if (!shouldBeActive && IsMonitoring)
        {
            StopMonitoring();
            SendWindowsNotification(_loc["Notif_MonitoringPausedTitle"], _loc["Notif_MonitoringPausedScheduleBody"]);
        }
    }

    private void ApplyScheduleState(bool notifyUser)
    {
        if (!ScheduleEvaluator.TryParseTime(_scheduleStartTime, out var start) ||
            !ScheduleEvaluator.TryParseTime(_scheduleEndTime, out var end))
        {
            return;
        }

        bool shouldBeActive = ScheduleEvaluator.IsWithinSchedule(_timeOfDayProvider(), start, end);
        _lastScheduledActive = shouldBeActive;

        if (shouldBeActive)
        {
            if (!IsMonitoring)
            {
                RefreshDevices();
                StartMonitoring();
                if (notifyUser && IsMonitoring)
                {
                    SendWindowsNotification(_loc["Notif_MonitoringStartedTitle"], _loc["Notif_MonitoringStartedScheduleBody"]);
                }
            }
        }
        else if (IsMonitoring)
        {
            StopMonitoring();
            if (notifyUser)
            {
                SendWindowsNotification(_loc["Notif_MonitoringPausedTitle"], _loc["Notif_MonitoringPausedScheduleBody"]);
            }
        }
    }

    private void SendWindowsNotification(string title, string body, Action? onClicked = null)
    {
        if (!_windowsNotificationsEnabled || _notificationService is null)
        {
            return;
        }

        if (_isAppFocusedProvider?.Invoke() == true)
        {
            return;
        }

        _notificationService.ShowNotification(title, body, onClicked);
    }

    public void ExecuteTestAlert()
    {
        bool playedSound = _soundAlert.TryPlayAlert(bypassCooldown: true);
        bool holdForSound = _keepOverlayUntilSoundEnds && playedSound;
        AlertVisualRequested?.Invoke(this, new OverlayAlertEventArgs(BuildAlertOptions(holdForSound)));
    }

    public void ExecuteToggleMeterOverlay()
    {
        if (_isMeterOverlayVisible)
        {
            MeterOverlayHideRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            MeterOverlayShowRequested?.Invoke(this, false);
        }
    }

    public void NotifyMeterOverlayDeactivatedLock()
    {
        _lastOverlayDeactivateLockUtc = DateTime.UtcNow;
    }

    public void ExecuteEditMeterOverlay()
    {
        if (_isMeterOverlayUnlocked)
        {
            MeterOverlayLockRequested?.Invoke(this, EventArgs.Empty);
        }
        else if ((DateTime.UtcNow - _lastOverlayDeactivateLockUtc).TotalMilliseconds < 280)
        {
            // Clicking "Lock overlay" in MainWindow activates MainWindow on MouseDown,
            // which already deactivated and locked the overlay just milliseconds before Click.
            _lastOverlayDeactivateLockUtc = DateTime.MinValue;
            MeterOverlayLockRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            MeterOverlayShowRequested?.Invoke(this, true);
        }
    }

    public void SetHotkey(HotkeyAction action, HotkeyBinding? binding)
    {
        _hotkeyBindings[action] = binding;
        if (_hotkeySlotMap.TryGetValue(action, out var slot))
        {
            slot.Binding = binding;
        }

        ApplyHotkeysToService();
        ScheduleSave();
    }

    public void SuspendHotkeys(bool suspended)
    {
        _hotkeyService?.SetSuspended(suspended);
    }

    public void ExecuteNudgeThreshold(double deltaDb)
    {
        double next = Math.Clamp(
            Math.Round((_thresholdDb + deltaDb) * 2.0) / 2.0,
            AppConfig.MinThresholdDb,
            AppConfig.MaxThresholdDb);
        ThresholdDb = next;
    }

    public void ExecuteCycleMicrophone()
    {
        RefreshDevices();
        if (Devices.Count <= 1)
        {
            return;
        }

        // Prefer cycling concrete capture devices when available so we don't repeat the physical default twice.
        var concreteDevices = Devices.Where(d => !d.IsSystemDefault).ToList();
        var cyclePool = concreteDevices.Count >= 2 ? concreteDevices : Devices.ToList();

        int currentIdx = -1;
        if (!string.IsNullOrWhiteSpace(_preferredDeviceId))
        {
            currentIdx = cyclePool.FindIndex(d =>
                string.Equals(d.Id, _preferredDeviceId, StringComparison.OrdinalIgnoreCase));
        }
        else if (SelectedDevice is { IsSystemDefault: true } defaultItem)
        {
            // Match the active default device's name against concrete devices so the first press switches away from it.
            currentIdx = cyclePool.FindIndex(d =>
                !d.IsSystemDefault &&
                defaultItem.DisplayName.Contains(d.DisplayName, StringComparison.OrdinalIgnoreCase));
        }

        var nextDevice = cyclePool[(currentIdx + 1) % cyclePool.Count];
        SelectedDevice = nextDevice;

        SendWindowsNotification(
            _loc["Notif_MicSwitchedTitle"],
            nextDevice.DisplayName);
    }

    internal void HandleHotkeyAction(HotkeyAction action)
    {
        if (_disposed)
        {
            return;
        }

        switch (action)
        {
            case HotkeyAction.TogglePause:
                ExecuteTogglePause();
                break;
            case HotkeyAction.ToggleMeterOverlay:
                ExecuteToggleMeterOverlay();
                break;
            case HotkeyAction.ToggleEditMeterOverlay:
                ExecuteEditMeterOverlay();
                break;
            case HotkeyAction.ToggleMuteAlertSound:
                ExecuteToggleMuteNotification();
                SendWindowsNotification(
                    _loc["Notif_SoundToggleTitle"],
                    SoundAlertEnabled ? _loc["Notif_SoundEnabledBody"] : _loc["Notif_SoundMutedBody"]);
                break;
            case HotkeyAction.ThresholdUp:
                ExecuteNudgeThreshold(1.0);
                break;
            case HotkeyAction.ThresholdDown:
                ExecuteNudgeThreshold(-1.0);
                break;
            case HotkeyAction.SwitchMicrophone:
                ExecuteCycleMicrophone();
                break;
        }
    }

    private void InitializeHotkeySlots()
    {
        HotkeySlots.Clear();
        _hotkeySlotMap.Clear();

        var specs = new (HotkeyAction Action, string TitleKey, string DescKey)[]
        {
            (HotkeyAction.TogglePause, "Hotkey_TogglePause", "Hotkey_TogglePauseHint"),
            (HotkeyAction.ToggleMeterOverlay, "Hotkey_ToggleOverlay", "Hotkey_ToggleOverlayHint"),
            (HotkeyAction.ToggleEditMeterOverlay, "Hotkey_EditOverlay", "Hotkey_EditOverlayHint"),
            (HotkeyAction.ToggleMuteAlertSound, "Hotkey_ToggleMute", "Hotkey_ToggleMuteHint"),
            (HotkeyAction.ThresholdUp, "Hotkey_ThresholdUp", "Hotkey_ThresholdUpHint"),
            (HotkeyAction.ThresholdDown, "Hotkey_ThresholdDown", "Hotkey_ThresholdDownHint"),
            (HotkeyAction.SwitchMicrophone, "Hotkey_SwitchMic", "Hotkey_SwitchMicHint")
        };

        foreach (var (action, titleKey, descKey) in specs)
        {
            var slot = new HotkeySlotViewModel(action, titleKey, descKey, _loc, SetHotkey);
            HotkeySlots.Add(slot);
            _hotkeySlotMap[action] = slot;
            _hotkeyBindings[action] = null;
        }
    }

    private void ClearAllHotkeys()
    {
        foreach (HotkeyAction action in Enum.GetValues<HotkeyAction>())
        {
            _hotkeyBindings[action] = null;
            if (_hotkeySlotMap.TryGetValue(action, out var slot))
            {
                slot.Binding = null;
                slot.Status = HotkeyRegistrationStatus.None;
            }
        }

        ApplyHotkeysToService();
    }

    private void ApplyHotkeysToService()
    {
        if (_hotkeyService is not null)
        {
            var statuses = _hotkeyService.ApplyBindings(_hotkeyBindings);
            foreach (var kv in _hotkeySlotMap)
            {
                kv.Value.Status = statuses.TryGetValue(kv.Key, out var status)
                    ? status
                    : HotkeyRegistrationStatus.None;
            }

            return;
        }

        // Without a live OS hotkey service (e.g. unit tests), still detect internal duplicate conflicts.
        var seen = new HashSet<HotkeyBinding>();
        foreach (var kv in _hotkeySlotMap)
        {
            var binding = _hotkeyBindings.GetValueOrDefault(kv.Key);
            if (binding is null)
            {
                kv.Value.Status = HotkeyRegistrationStatus.None;
            }
            else if (!seen.Add(binding))
            {
                kv.Value.Status = HotkeyRegistrationStatus.Conflict;
            }
            else
            {
                kv.Value.Status = HotkeyRegistrationStatus.Registered;
            }
        }
    }

    private void OnGlobalHotkeyPressed(object? sender, HotkeyAction action)
    {
        if (_disposed)
        {
            return;
        }

        _uiInvoke(() => HandleHotkeyAction(action));
    }

    private void OnSystemAnimationChanged(object? sender, bool isEnabled)
    {
        if (_disposed)
        {
            return;
        }

        _uiInvoke(() =>
        {
            if (_disposed || _systemAnimationsEnabled == isEnabled)
            {
                return;
            }

            _systemAnimationsEnabled = isEnabled;
            UiMotion.SystemEnabled = isEnabled;
            OnPropertyChanged(nameof(UiAnimationsEnabled));
            OnPropertyChanged(nameof(CanToggleUiAnimations));
            OnPropertyChanged(nameof(IsUiAnimationsBlockedBySystem));
            OnPropertyChanged(nameof(UiAnimationsHint));
        });
    }

    public void SetMeterOverlayState(bool visible, bool unlocked)
    {
        bool changedVisible = _isMeterOverlayVisible != visible;
        bool changedUnlocked = _isMeterOverlayUnlocked != unlocked;
        if (!changedVisible && !changedUnlocked)
        {
            return;
        }

        _isMeterOverlayVisible = visible;
        _isMeterOverlayUnlocked = unlocked;

        if (changedVisible)
        {
            OnPropertyChanged(nameof(IsMeterOverlayVisible));
        }

        if (changedUnlocked || changedVisible)
        {
            OnPropertyChanged(nameof(IsMeterOverlayUnlocked));
            OnPropertyChanged(nameof(AreMeterOverlayAppearanceControlsEnabled));
            OnPropertyChanged(nameof(EditMeterOverlayButtonLabel));
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateMeterOverlayBounds(double left, double top, double width, double height)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(width) || !double.IsFinite(height))
        {
            return;
        }

        double roundedLeft = Math.Round(left, 1);
        double roundedTop = Math.Round(top, 1);
        double clampedWidth = Math.Round(Math.Clamp(width, AppConfig.MinMeterOverlayWidth, AppConfig.MaxMeterOverlayWidth), 1);
        double clampedHeight = Math.Round(Math.Clamp(height, AppConfig.MinMeterOverlayHeight, AppConfig.MaxMeterOverlayHeight), 1);

        if (_meterOverlayLeft == roundedLeft &&
            _meterOverlayTop == roundedTop &&
            Math.Abs(_meterOverlayWidth - clampedWidth) < 0.05 &&
            Math.Abs(_meterOverlayHeight - clampedHeight) < 0.05)
        {
            return;
        }

        _meterOverlayLeft = roundedLeft;
        _meterOverlayTop = roundedTop;
        _meterOverlayWidth = clampedWidth;
        _meterOverlayHeight = clampedHeight;
        ScheduleSave();
    }

    private OverlayAlertOptions BuildAlertOptions(bool holdForSound) => new(
        PulseEnabled: _overlayPulseEnabled,
        Position: _overlayPosition,
        HoldUntilSoundEnds: holdForSound,
        GlowColor: _overlayGlowColor,
        GlowIntensity: _overlayGlowIntensity,
        TitleText: _overlayTitleText,
        SubtitleText: _overlaySubtitleText,
        ShowSubtitle: _overlayShowSubtitle,
        TextInline: _overlayTextInline,
        ShowVisibilityShadow: _overlayShowVisibilityShadow);

    public void ExecutePreviewSound()
    {
        if (_soundAlert.IsPlaying)
        {
            _soundAlert.StopActivePlayback();
            return;
        }

        _soundAlert.TryPlayAlert(bypassCooldown: true, forceWhenDisabled: true);
    }

    public void NotifyOverlayFadingOut()
    {
        if (!_keepOverlayUntilSoundEnds)
        {
            _soundAlert.StopActivePlayback();
        }
    }

    public async Task CheckForUpdatesAsync(bool isBackground = false, CancellationToken cancellationToken = default)
    {
        if (_disposed || _updateStatus == UpdateCheckStatus.Checking)
        {
            return;
        }

        _updateResetTimer.Change(Timeout.Infinite, Timeout.Infinite);
        var startedAt = DateTime.UtcNow;

        if (!isBackground)
        {
            _uiInvoke(() => UpdateStatus = UpdateCheckStatus.Checking);
        }

        var result = await _updateCheckService.CheckForUpdateAsync(cancellationToken).ConfigureAwait(false);
        if (_disposed)
        {
            return;
        }

        if (!isBackground && MinUpdateCheckDisplayMs > 0)
        {
            int elapsedMs = (int)(DateTime.UtcNow - startedAt).TotalMilliseconds;
            int remainingMs = MinUpdateCheckDisplayMs - elapsedMs;
            if (remainingMs > 0)
            {
                try
                {
                    await Task.Delay(remainingMs, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        if (_disposed)
        {
            return;
        }

        _uiInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            _latestReleaseVersion = result.LatestVersion;
            _latestReleaseUrl = result.ReleaseUrl;

            if (isBackground && result.Status != UpdateCheckStatus.UpdateAvailable)
            {
                return;
            }

            UpdateStatus = result.Status;
            OnPropertyChanged(nameof(LatestReleaseUrl));
            OnPropertyChanged(nameof(UpdateButtonLabel));
            OnPropertyChanged(nameof(UpdateHeaderTooltip));

            if (!isBackground && result.Status is UpdateCheckStatus.UpToDate or UpdateCheckStatus.Failed)
            {
                _updateResetTimer.Change(UpdateStatusResetDelayMs, Timeout.Infinite);
            }

            if (result.Status == UpdateCheckStatus.UpdateAvailable &&
                !string.Equals(_notifiedUpdateVersion, result.LatestVersion, StringComparison.OrdinalIgnoreCase))
            {
                _notifiedUpdateVersion = result.LatestVersion;
                string url = result.ReleaseUrl;
                SendWindowsNotification(
                    _loc["Notif_UpdateTitle"],
                    _loc.Format("Notif_UpdateBody", result.LatestVersion ?? string.Empty),
                    () => _uiInvoke(() => OpenReleasePageRequested?.Invoke(this, url)));
            }
        });
    }

    private void ResetTransientUpdateStatus()
    {
        if (_disposed)
        {
            return;
        }

        if (_updateStatus is UpdateCheckStatus.UpToDate or UpdateCheckStatus.Failed)
        {
            UpdateStatus = UpdateCheckStatus.Idle;
        }
    }

    private void ExecuteUpdateAction()
    {
        if (IsUpdateAvailable)
        {
            OpenReleasePageRequested?.Invoke(this, _latestReleaseUrl);
            return;
        }

        _ = CheckForUpdatesAsync(isBackground: false);
    }

    private void ExecuteToggleMuteNotification()
    {
        SoundAlertEnabled = !SoundAlertEnabled;
    }

    public void SaveConfigNow()
    {
        if (_disposed)
        {
            return;
        }

        var serializedHotkeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in _hotkeyBindings)
        {
            if (kv.Value is not null)
            {
                serializedHotkeys[kv.Key.ToString()] = kv.Value.ToConfigString();
            }
        }

        _configService.Save(new AppConfig
        {
            DeviceId = _preferredDeviceId,
            ThresholdDb = _thresholdDb,
            SustainDurationMs = _sustainDurationMs,
            SoundAlertEnabled = _soundAlertEnabled,
            SoundPreset = _soundPreset,
            NotificationVolume = _notificationVolume,
            CustomSoundPath = _customSoundPath,
            CooldownSeconds = _cooldownSeconds,
            CloseToTray = _closeToTray,
            StartMinimizedToTray = _startMinimizedToTray,
            WindowsNotificationsEnabled = _windowsNotificationsEnabled,
            UiAnimationsEnabled = _uiAnimationsEnabled,
            Hotkeys = serializedHotkeys,
            ScheduleEnabled = _scheduleEnabled,
            ScheduleStartTime = _scheduleStartTime,
            ScheduleEndTime = _scheduleEndTime,
            OverlayEnabled = _overlayEnabled,
            OverlayPulseEnabled = _overlayPulseEnabled,
            KeepOverlayUntilSoundEnds = _keepOverlayUntilSoundEnds,
            OverlayPosition = _overlayPosition,
            OverlayGlowColor = _overlayGlowColor,
            OverlayGlowIntensity = _overlayGlowIntensity,
            OverlayTitleText = _overlayTitleText,
            OverlaySubtitleText = _overlaySubtitleText,
            OverlayShowSubtitle = _overlayShowSubtitle,
            OverlayTextInline = _overlayTextInline,
            OverlayShowVisibilityShadow = _overlayShowVisibilityShadow,
            ShowMeterOverlayOnStartup = _showMeterOverlayOnStartup,
            MeterOverlayLeft = _meterOverlayLeft,
            MeterOverlayTop = _meterOverlayTop,
            MeterOverlayWidth = _meterOverlayWidth,
            MeterOverlayHeight = _meterOverlayHeight,
            MeterOverlayOpacity = _meterOverlayOpacity,
            MeterOverlayBackgroundOpacity = _meterOverlayBackgroundOpacity,
            Language = _loc.CurrentLanguage
        });
    }

    private void LoadConfig()
    {
        var config = _configService.Load();

        _preferredDeviceId = config.DeviceId;
        _thresholdDb = config.ThresholdDb;
        _sustainDurationMs = config.SustainDurationMs;
        _soundAlertEnabled = config.SoundAlertEnabled;
        _soundPreset = config.SoundPreset;
        _notificationVolume = config.NotificationVolume;
        _customSoundPath = config.CustomSoundPath;
        _cooldownSeconds = config.CooldownSeconds;
        _closeToTray = config.CloseToTray;
        _startMinimizedToTray = config.StartMinimizedToTray;
        _windowsNotificationsEnabled = config.WindowsNotificationsEnabled;
        _uiAnimationsEnabled = config.UiAnimationsEnabled;
        foreach (HotkeyAction action in Enum.GetValues<HotkeyAction>())
        {
            HotkeyBinding? parsed = null;
            if (config.Hotkeys.TryGetValue(action.ToString(), out var rawChord))
            {
                HotkeyBinding.TryParse(rawChord, out parsed);
            }

            _hotkeyBindings[action] = parsed;
            if (_hotkeySlotMap.TryGetValue(action, out var slot))
            {
                slot.Binding = parsed;
            }
        }
        _scheduleEnabled = config.ScheduleEnabled;
        _scheduleStartTime = config.ScheduleStartTime;
        _scheduleEndTime = config.ScheduleEndTime;
        _overlayEnabled = config.OverlayEnabled;
        _overlayPulseEnabled = config.OverlayPulseEnabled;
        _keepOverlayUntilSoundEnds = config.KeepOverlayUntilSoundEnds;
        _overlayPosition = config.OverlayPosition;
        _overlayGlowColor = config.OverlayGlowColor;
        _overlayGlowColorInput = config.OverlayGlowColor;
        _overlayGlowIntensity = config.OverlayGlowIntensity;
        _overlayTitleText = config.OverlayTitleText;
        _overlaySubtitleText = config.OverlaySubtitleText;
        _overlayShowSubtitle = config.OverlayShowSubtitle;
        _overlayTextInline = config.OverlayTextInline;
        _overlayShowVisibilityShadow = config.OverlayShowVisibilityShadow;
        _showMeterOverlayOnStartup = config.ShowMeterOverlayOnStartup;
        _meterOverlayLeft = config.MeterOverlayLeft;
        _meterOverlayTop = config.MeterOverlayTop;
        _meterOverlayWidth = config.MeterOverlayWidth;
        _meterOverlayHeight = config.MeterOverlayHeight;
        _meterOverlayOpacity = config.MeterOverlayOpacity;
        _meterOverlayBackgroundOpacity = config.MeterOverlayBackgroundOpacity;

        _audioMonitor.ThresholdDb = _thresholdDb;
        _audioMonitor.SustainDurationMs = _sustainDurationMs;
        _soundAlert.IsEnabled = _soundAlertEnabled;
        _soundAlert.SoundPreset = _soundPreset;
        _soundAlert.NotificationVolume = _notificationVolume;
        _soundAlert.CustomSoundPath = _customSoundPath;
        _soundAlert.CooldownSeconds = _cooldownSeconds;
        _loc.SetLanguage(config.Language);
    }

    private void RebuildLocalizedChoices()
    {
        _suppressChoiceUpdate = true;
        try
        {
            SoundPresetChoices.Clear();
            SoundPresetChoices.Add(new LocalizedChoice<AlertSoundPreset>(AlertSoundPreset.SoftChime, _loc["SoundPreset_SoftChime"]));
            SoundPresetChoices.Add(new LocalizedChoice<AlertSoundPreset>(AlertSoundPreset.CrispPing, _loc["SoundPreset_CrispPing"]));
            SoundPresetChoices.Add(new LocalizedChoice<AlertSoundPreset>(AlertSoundPreset.LowPulse, _loc["SoundPreset_LowPulse"]));
            SoundPresetChoices.Add(new LocalizedChoice<AlertSoundPreset>(AlertSoundPreset.SystemExclamation, _loc["SoundPreset_SystemExclamation"]));
            SoundPresetChoices.Add(new LocalizedChoice<AlertSoundPreset>(AlertSoundPreset.Custom, _loc["SoundPreset_Custom"]));

            OverlayPositionChoices.Clear();
            OverlayPositionChoices.Add(new LocalizedChoice<OverlayPosition>(OverlayPosition.TopLeft, _loc["OverlayPos_TopLeft"]));
            OverlayPositionChoices.Add(new LocalizedChoice<OverlayPosition>(OverlayPosition.TopCenter, _loc["OverlayPos_TopCenter"]));
            OverlayPositionChoices.Add(new LocalizedChoice<OverlayPosition>(OverlayPosition.TopRight, _loc["OverlayPos_TopRight"]));
            OverlayPositionChoices.Add(new LocalizedChoice<OverlayPosition>(OverlayPosition.MiddleLeft, _loc["OverlayPos_MiddleLeft"]));
            OverlayPositionChoices.Add(new LocalizedChoice<OverlayPosition>(OverlayPosition.Center, _loc["OverlayPos_Center"]));
            OverlayPositionChoices.Add(new LocalizedChoice<OverlayPosition>(OverlayPosition.MiddleRight, _loc["OverlayPos_MiddleRight"]));
            OverlayPositionChoices.Add(new LocalizedChoice<OverlayPosition>(OverlayPosition.BottomLeft, _loc["OverlayPos_BottomLeft"]));
            OverlayPositionChoices.Add(new LocalizedChoice<OverlayPosition>(OverlayPosition.BottomCenter, _loc["OverlayPos_BottomCenter"]));
            OverlayPositionChoices.Add(new LocalizedChoice<OverlayPosition>(OverlayPosition.BottomRight, _loc["OverlayPos_BottomRight"]));
        }
        finally
        {
            _suppressChoiceUpdate = false;
        }

        OnPropertyChanged(nameof(SoundPreset));
        OnPropertyChanged(nameof(OverlayPosition));
    }

    private void ScheduleSave()
    {
        if (_disposed)
        {
            return;
        }

        _saveDebounceTimer.Change(250, Timeout.Infinite);
    }

    private void OnAudioLevelUpdated(object? sender, AudioLevelEventArgs e)
    {
        Volatile.Write(ref _pendingLevel, e);
        if (Interlocked.Exchange(ref _levelUiDispatchQueued, 1) == 0)
        {
            _uiInvoke(ApplyPendingLevel);
        }
    }

    private void ApplyPendingLevel()
    {
        Interlocked.Exchange(ref _levelUiDispatchQueued, 0);
        if (_disposed)
        {
            return;
        }

        var latest = Volatile.Read(ref _pendingLevel);
        if (latest is null)
        {
            return;
        }

        CurrentDb = latest.SmoothedDb;
        SustainProgress = latest.SustainProgress;
        IsAboveThreshold = latest.IsAboveThreshold;
        IsAlertActive = latest.IsSustainedOverThreshold;
        VolumeSampleRecorded?.Invoke(this, latest.SmoothedDb);
    }

    private void OnLoudThresholdSustained(object? sender, EventArgs e)
    {
        if (_disposed || IsCalibrationRunning)
        {
            return;
        }

        bool playedSound = _soundAlert.TryPlayAlert(bypassCooldown: false);
        if (_overlayEnabled)
        {
            bool holdForSound = _keepOverlayUntilSoundEnds && (playedSound || _soundAlert.IsPlaying);
            var options = BuildAlertOptions(holdForSound);
            _uiInvoke(() =>
            {
                if (!_disposed)
                {
                    AlertVisualRequested?.Invoke(this, new OverlayAlertEventArgs(options));
                }
            });
        }
    }

    private void OnSoundPlaybackFinished(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _uiInvoke(() =>
        {
            if (!_disposed)
            {
                SoundPlaybackFinished?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    private void OnSoundPlaybackStateChanged(object? sender, bool isPlaying)
    {
        if (_disposed)
        {
            return;
        }

        _uiInvoke(() =>
        {
            if (!_disposed)
            {
                IsSoundPlaying = isPlaying;
            }
        });
    }

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (Interlocked.Exchange(ref _deviceRefreshQueued, 1) == 0)
        {
            _uiInvoke(() =>
            {
                Interlocked.Exchange(ref _deviceRefreshQueued, 0);
                if (_disposed)
                {
                    return;
                }

                bool wasActive = IsMonitoring || HasDeviceError;
                RefreshDevices();
                if (wasActive)
                {
                    StartMonitoring();
                }
            });
        }
    }

    private void OnMonitorError(object? sender, AudioMonitorErrorEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _uiInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            _errorKind = e.Kind;
            _errorDetail = e.Detail;
            if (e.Kind != AudioMonitorErrorKind.None)
            {
                IsMonitoring = _audioMonitor.IsMonitoring;
            }

            OnPropertyChanged(nameof(ErrorKind));
            OnPropertyChanged(nameof(HasDeviceError));
            OnPropertyChanged(nameof(DeviceErrorMessage));
            OnPropertyChanged(nameof(MeterHeaderTitle));
            OnPropertyChanged(nameof(CurrentDbDisplay));
        });
    }

    private void OnLanguageChanged(object? sender, string languageCode)
    {
        _uiInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            RefreshDevices();
            RebuildLocalizedChoices();
            OnPropertyChanged(nameof(CurrentLanguage));
            OnPropertyChanged(nameof(CurrentLanguageDisplay));
            OnPropertyChanged(nameof(IsEnglish));
            OnPropertyChanged(nameof(IsUkrainian));
            OnPropertyChanged(nameof(CurrentDbDisplay));
            OnPropertyChanged(nameof(ThresholdDisplay));
            OnPropertyChanged(nameof(SustainDisplay));
            OnPropertyChanged(nameof(CooldownDisplay));
            OnPropertyChanged(nameof(CustomSoundFileName));
            OnPropertyChanged(nameof(ResetButtonLabel));
            OnPropertyChanged(nameof(UpdateButtonLabel));
            OnPropertyChanged(nameof(UpdateHeaderTooltip));
            OnPropertyChanged(nameof(PauseButtonLabel));
            OnPropertyChanged(nameof(MeterHeaderTitle));
            OnPropertyChanged(nameof(DeviceErrorMessage));
            OnPropertyChanged(nameof(UiAnimationsHint));
            foreach (var slot in HotkeySlots)
            {
                slot.RefreshLocalization();
            }
            OnPropertyChanged(nameof(CalibrationStepBadge));
            OnPropertyChanged(nameof(CalibrationHeading));
            OnPropertyChanged(nameof(CalibrationBody));
            OnPropertyChanged(nameof(CalibrationNormalDisplay));
            OnPropertyChanged(nameof(CalibrationLoudDisplay));
            OnPropertyChanged(nameof(CalibrationThresholdDisplay));
            OnPropertyChanged(nameof(CalibrationSustainDisplay));
            OnPropertyChanged(nameof(SelectedOverlayPositionLabel));
            OnPropertyChanged(nameof(EditMeterOverlayButtonLabel));
        });
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        SaveConfigNow();
        _disposed = true;
        _saveDebounceTimer.Dispose();
        _calibrationTimer.Dispose();
        _resetConfirmTimer.Dispose();
        _scheduleTimer.Dispose();
        _updateResetTimer.Dispose();

        _audioMonitor.LevelUpdated -= OnAudioLevelUpdated;
        _audioMonitor.LoudThresholdSustained -= OnLoudThresholdSustained;
        _audioMonitor.DevicesChanged -= OnDevicesChanged;
        _audioMonitor.MonitorError -= OnMonitorError;
        _soundAlert.PlaybackFinished -= OnSoundPlaybackFinished;
        _soundAlert.PlaybackStateChanged -= OnSoundPlaybackStateChanged;
        _loc.LanguageChanged -= OnLanguageChanged;

        if (_hotkeyService is not null)
        {
            _hotkeyService.HotkeyPressed -= OnGlobalHotkeyPressed;
        }

        if (_systemAnimationMonitor is not null)
        {
            _systemAnimationMonitor.SystemAnimationChanged -= OnSystemAnimationChanged;
        }
    }
}
