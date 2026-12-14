using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Silencer.Models;
using Silencer.Services;

namespace Silencer.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly IAudioMonitorService _audioMonitor;
    private readonly SoundAlertService _soundAlert;
    private readonly ConfigService _configService;
    private readonly LocalizationService _loc;
    private readonly Action<Action> _uiInvoke;
    private readonly System.Threading.Timer _saveDebounceTimer;

    private AudioLevelEventArgs? _pendingLevel;
    private int _levelUiDispatchQueued;
    private int _deviceRefreshQueued;
    private bool _suppressDeviceSwitch;
    private bool _disposed;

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
    private bool _minimizeToTray = true;
    private bool _isMonitoring;
    private AudioMonitorErrorKind _errorKind = AudioMonitorErrorKind.None;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? AlertVisualRequested;
    public event EventHandler? StateChanged;

    public MainViewModel(
        IAudioMonitorService audioMonitor,
        SoundAlertService soundAlert,
        ConfigService configService,
        LocalizationService localization,
        Action<Action> uiInvoke)
    {
        _audioMonitor = audioMonitor ?? throw new ArgumentNullException(nameof(audioMonitor));
        _soundAlert = soundAlert ?? throw new ArgumentNullException(nameof(soundAlert));
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _loc = localization ?? throw new ArgumentNullException(nameof(localization));
        _uiInvoke = uiInvoke ?? throw new ArgumentNullException(nameof(uiInvoke));

        _saveDebounceTimer = new System.Threading.Timer(_ => SaveConfigNow(), null, Timeout.Infinite, Timeout.Infinite);

        TestAlertCommand = new RelayCommand(ExecuteTestAlert);
        TogglePauseCommand = new RelayCommand(ExecuteTogglePause);
        RefreshDevicesCommand = new RelayCommand(RefreshDevices);
        SelectLanguageCommand = new RelayCommand(param =>
        {
            if (param is string code)
            {
                CurrentLanguage = code;
            }
        });

        LoadConfig();

        _audioMonitor.LevelUpdated += OnAudioLevelUpdated;
        _audioMonitor.LoudThresholdSustained += OnLoudThresholdSustained;
        _audioMonitor.DevicesChanged += OnDevicesChanged;
        _audioMonitor.MonitorError += OnMonitorError;
        _loc.LanguageChanged += OnLanguageChanged;

        RefreshDevices();
        StartMonitoring();
    }

    public LocalizationService Loc => _loc;
    public IReadOnlyList<LanguageOption> Languages => LocalizationService.SupportedLanguages;
    public ObservableCollection<AudioDeviceItem> Devices { get; } = [];

    public ICommand TestAlertCommand { get; }
    public ICommand TogglePauseCommand { get; }
    public ICommand RefreshDevicesCommand { get; }
    public ICommand SelectLanguageCommand { get; }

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
            OnPropertyChanged(nameof(IsEnglish));
            OnPropertyChanged(nameof(IsUkrainian));
            ScheduleSave();
        }
    }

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
                    _audioMonitor.SwitchDevice(_preferredDeviceId);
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
            OnPropertyChanged(nameof(MeterStateLabel));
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
            OnPropertyChanged(nameof(MeterStateLabel));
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
            ScheduleSave();
        }
    }

    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set
        {
            if (_minimizeToTray == value)
            {
                return;
            }

            _minimizeToTray = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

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
            OnPropertyChanged(nameof(MeterStateLabel));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(CurrentDbDisplay));
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsPaused => !_isMonitoring;

    public bool HasDeviceError => _errorKind != AudioMonitorErrorKind.None;

    public string PauseButtonLabel => IsMonitoring ? _loc["Action_Pause"] : _loc["Action_Resume"];

    public string MeterStateLabel
    {
        get
        {
            if (!IsMonitoring)
            {
                return _loc["Meter_Paused"];
            }

            if (HasDeviceError)
            {
                return _loc["Meter_NoSignal"];
            }

            if (IsAlertActive || IsAboveThreshold)
            {
                return _loc["Meter_Loud"];
            }

            return _loc["Meter_LiveInput"];
        }
    }

    public string StatusText
    {
        get
        {
            if (!IsMonitoring)
            {
                return _loc["Status_Paused"];
            }

            return _errorKind switch
            {
                AudioMonitorErrorKind.NoDevice => _loc["Device_NoneAvailable"],
                AudioMonitorErrorKind.Disconnected => _loc["Status_DeviceDisconnected"],
                AudioMonitorErrorKind.OpenFailed => _loc["Status_DeviceError"],
                _ => _loc["Status_Monitoring"]
            };
        }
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
        _errorKind = AudioMonitorErrorKind.None;
        OnPropertyChanged(nameof(HasDeviceError));
        _audioMonitor.ThresholdDb = _thresholdDb;
        _audioMonitor.SustainDurationMs = _sustainDurationMs;
        _audioMonitor.Start(_preferredDeviceId);
        IsMonitoring = _audioMonitor.IsMonitoring;
    }

    public void StopMonitoring()
    {
        _audioMonitor.Stop();
        IsMonitoring = false;
        CurrentDb = AudioSignalProcessor.MinDb;
        SustainProgress = 0.0;
        IsAboveThreshold = false;
        IsAlertActive = false;
    }

    public void ExecuteTogglePause()
    {
        if (IsMonitoring)
        {
            StopMonitoring();
        }
        else
        {
            RefreshDevices();
            StartMonitoring();
        }
    }

    public void ExecuteTestAlert()
    {
        AlertVisualRequested?.Invoke(this, EventArgs.Empty);
        _soundAlert.TryPlayAlert(bypassCooldown: true);
    }

    public void SaveConfigNow()
    {
        if (_disposed)
        {
            return;
        }

        _configService.Save(new AppConfig
        {
            DeviceId = _preferredDeviceId,
            ThresholdDb = _thresholdDb,
            SustainDurationMs = _sustainDurationMs,
            SoundAlertEnabled = _soundAlertEnabled,
            CooldownSeconds = _cooldownSeconds,
            MinimizeToTray = _minimizeToTray,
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
        _cooldownSeconds = config.CooldownSeconds;
        _minimizeToTray = config.MinimizeToTray;

        _audioMonitor.ThresholdDb = _thresholdDb;
        _audioMonitor.SustainDurationMs = _sustainDurationMs;
        _soundAlert.IsEnabled = _soundAlertEnabled;
        _soundAlert.CooldownSeconds = _cooldownSeconds;
        _loc.SetLanguage(config.Language);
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
    }

    private void OnLoudThresholdSustained(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _soundAlert.TryPlayAlert(bypassCooldown: false);
        _uiInvoke(() =>
        {
            if (!_disposed)
            {
                AlertVisualRequested?.Invoke(this, EventArgs.Empty);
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
            OnPropertyChanged(nameof(HasDeviceError));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(MeterStateLabel));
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
            OnPropertyChanged(nameof(CurrentLanguage));
            OnPropertyChanged(nameof(IsEnglish));
            OnPropertyChanged(nameof(IsUkrainian));
            OnPropertyChanged(nameof(CurrentDbDisplay));
            OnPropertyChanged(nameof(ThresholdDisplay));
            OnPropertyChanged(nameof(SustainDisplay));
            OnPropertyChanged(nameof(CooldownDisplay));
            OnPropertyChanged(nameof(PauseButtonLabel));
            OnPropertyChanged(nameof(MeterStateLabel));
            OnPropertyChanged(nameof(StatusText));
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

        _audioMonitor.LevelUpdated -= OnAudioLevelUpdated;
        _audioMonitor.LoudThresholdSustained -= OnLoudThresholdSustained;
        _audioMonitor.DevicesChanged -= OnDevicesChanged;
        _audioMonitor.MonitorError -= OnMonitorError;
        _loc.LanguageChanged -= OnLanguageChanged;
    }
}
