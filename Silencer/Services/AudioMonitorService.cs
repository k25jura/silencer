using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using Silencer.Models;

namespace Silencer.Services;

public sealed class AudioLevelEventArgs : EventArgs
{
    public double RawDb { get; }
    public double SmoothedDb { get; }
    public double SustainProgress { get; }
    public bool IsAboveThreshold { get; }
    public bool IsSustainedOverThreshold { get; }

    public AudioLevelEventArgs(AudioProcessResult result)
    {
        RawDb = result.RawDb;
        SmoothedDb = result.SmoothedDb;
        SustainProgress = result.SustainProgress;
        IsAboveThreshold = result.IsAboveThreshold;
        IsSustainedOverThreshold = result.IsSustainedOverThreshold;
    }
}

public enum AudioMonitorErrorKind
{
    None,
    NoDevice,
    Disconnected,
    OpenFailed
}

public sealed class AudioMonitorErrorEventArgs : EventArgs
{
    public AudioMonitorErrorKind Kind { get; }
    public string? Detail { get; }

    public AudioMonitorErrorEventArgs(AudioMonitorErrorKind kind, string? detail = null)
    {
        Kind = kind;
        Detail = detail;
    }
}

public interface IAudioMonitorService : IDisposable
{
    bool IsMonitoring { get; }
    double ThresholdDb { get; set; }
    int SustainDurationMs { get; set; }

    event EventHandler<AudioLevelEventArgs>? LevelUpdated;
    event EventHandler? LoudThresholdSustained;
    event EventHandler? DevicesChanged;
    event EventHandler<AudioMonitorErrorEventArgs>? MonitorError;

    IReadOnlyList<AudioDeviceItem> GetCaptureDevices(
        string defaultLabel,
        Func<string, string>? defaultNamedFormatter = null);

    void Start(string? deviceId);
    void Stop();
    void SwitchDevice(string? deviceId);
}

public sealed class AudioMonitorService : IAudioMonitorService
{
    private readonly object _captureLock = new();
    private readonly AudioSignalProcessor _processor = new();
    private readonly Stopwatch _bufferClock = new();
    private readonly MMDeviceEnumerator _enumerator;
    private readonly DeviceNotificationClient _notificationClient;

    private WasapiCapture? _capture;
    private MMDevice? _activeDevice;
    private string? _requestedDeviceId;
    private TimeSpan _lastCallbackTimestamp;
    private bool _hasCallbackTimestamp;
    private bool _isMonitoring;
    private bool _disposed;

    private double _thresholdDb = AppConfig.DefaultThresholdDb;
    private int _sustainDurationMs = AppConfig.DefaultSustainMs;

    public event EventHandler<AudioLevelEventArgs>? LevelUpdated;
    public event EventHandler? LoudThresholdSustained;
    public event EventHandler? DevicesChanged;
    public event EventHandler<AudioMonitorErrorEventArgs>? MonitorError;

    public AudioMonitorService()
    {
        _enumerator = new MMDeviceEnumerator();
        _notificationClient = new DeviceNotificationClient(this);
        try
        {
            _enumerator.RegisterEndpointNotificationCallback(_notificationClient);
        }
        catch
        {
            // Device hot-plug notifications are optional; manual refresh still works.
        }
    }

    public bool IsMonitoring
    {
        get
        {
            lock (_captureLock)
            {
                return _isMonitoring;
            }
        }
    }

    public double ThresholdDb
    {
        get => Volatile.Read(ref _thresholdDb);
        set => Volatile.Write(ref _thresholdDb, Math.Clamp(value, AppConfig.MinThresholdDb, AppConfig.MaxThresholdDb));
    }

    public int SustainDurationMs
    {
        get => Volatile.Read(ref _sustainDurationMs);
        set => Volatile.Write(ref _sustainDurationMs, Math.Clamp(value, AppConfig.MinSustainMs, AppConfig.MaxSustainMs));
    }

    private static readonly Guid KsDataFormatSubtypeIeeeFloat =
        new("00000003-0000-0010-8000-00aa00389b71");

    public static bool IsIeeeFloatFormat(WaveFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        if (format.Encoding == WaveFormatEncoding.IeeeFloat)
        {
            return true;
        }

        if (format is WaveFormatExtensible extensible)
        {
            return extensible.SubFormat == KsDataFormatSubtypeIeeeFloat;
        }

        if (format.Encoding == WaveFormatEncoding.Extensible &&
            format is WaveFormatExtraData extra &&
            extra.ExtraSize >= 22 &&
            extra.ExtraData is { Length: >= 22 })
        {
            var subFormat = new Guid(extra.ExtraData.AsSpan(6, 16));
            return subFormat == KsDataFormatSubtypeIeeeFloat;
        }

        return false;
    }

    public IReadOnlyList<AudioDeviceItem> GetCaptureDevices(
        string defaultLabel,
        Func<string, string>? defaultNamedFormatter = null)
    {
        var items = new List<AudioDeviceItem>();

        string? defaultDeviceName = null;
        try
        {
            using var defaultDevice = TryGetDefaultCaptureDevice();
            defaultDeviceName = defaultDevice?.FriendlyName;
        }
        catch
        {
            defaultDeviceName = null;
        }

        var defaultDisplay = !string.IsNullOrWhiteSpace(defaultDeviceName) && defaultNamedFormatter is not null
            ? defaultNamedFormatter(defaultDeviceName)
            : defaultLabel;

        items.Add(new AudioDeviceItem(null, defaultDisplay, IsSystemDefault: true));

        try
        {
            var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
            foreach (var device in devices)
            {
                try
                {
                    items.Add(new AudioDeviceItem(device.ID, device.FriendlyName, IsSystemDefault: false));
                }
                finally
                {
                    device.Dispose();
                }
            }
        }
        catch
        {
            // Return system default item even if endpoint enumeration fails transiently.
        }

        return items;
    }

    public void Start(string? deviceId)
    {
        lock (_captureLock)
        {
            if (_disposed)
            {
                return;
            }

            StopCaptureCore();
            _requestedDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
            _processor.Reset();
            _hasCallbackTimestamp = false;

            MMDevice? device = null;
            try
            {
                device = ResolveDevice(_requestedDeviceId);
                if (device is null)
                {
                    _isMonitoring = false;
                    MonitorError?.Invoke(this, new AudioMonitorErrorEventArgs(AudioMonitorErrorKind.NoDevice));
                    return;
                }

                var capture = new WasapiCapture(device);
                capture.DataAvailable += OnDataAvailable;
                capture.RecordingStopped += OnRecordingStopped;

                _activeDevice = device;
                _capture = capture;
                _bufferClock.Restart();
                _isMonitoring = true;

                capture.StartRecording();
                MonitorError?.Invoke(this, new AudioMonitorErrorEventArgs(AudioMonitorErrorKind.None));
            }
            catch (Exception ex)
            {
                StopCaptureCore();
                device?.Dispose();
                _isMonitoring = false;
                MonitorError?.Invoke(this, new AudioMonitorErrorEventArgs(AudioMonitorErrorKind.OpenFailed, ex.Message));
            }
        }
    }

    public void Stop()
    {
        lock (_captureLock)
        {
            _isMonitoring = false;
            StopCaptureCore();
            _processor.Reset();
        }

        LevelUpdated?.Invoke(
            this,
            new AudioLevelEventArgs(new AudioProcessResult(AudioSignalProcessor.MinDb, AudioSignalProcessor.MinDb, 0.0, false, false)));
    }

    public void SwitchDevice(string? deviceId)
    {
        bool shouldRestart;
        lock (_captureLock)
        {
            _requestedDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
            shouldRestart = _isMonitoring || _capture is not null;
        }

        if (shouldRestart)
        {
            Start(_requestedDeviceId);
        }
    }

    private MMDevice? ResolveDevice(string? deviceId)
    {
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            try
            {
                var specific = _enumerator.GetDevice(deviceId);
                if (specific.State == DeviceState.Active && specific.DataFlow == DataFlow.Capture)
                {
                    return specific;
                }

                specific.Dispose();
            }
            catch
            {
                // Requested device unavailable; fall back to default capture endpoint.
            }
        }

        return TryGetDefaultCaptureDevice();
    }

    private MMDevice? TryGetDefaultCaptureDevice()
    {
        try
        {
            return _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
        }
        catch
        {
            try
            {
                return _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            }
            catch
            {
                return null;
            }
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (sender is not WasapiCapture capture || e.BytesRecorded <= 0)
        {
            return;
        }

        var format = capture.WaveFormat;
        bool isFloat = IsIeeeFloatFormat(format);

        double dtSeconds;
        var now = _bufferClock.Elapsed;
        if (_hasCallbackTimestamp)
        {
            dtSeconds = (now - _lastCallbackTimestamp).TotalSeconds;
        }
        else if (format.AverageBytesPerSecond > 0)
        {
            dtSeconds = e.BytesRecorded / (double)format.AverageBytesPerSecond;
        }
        else
        {
            dtSeconds = 0.020;
        }

        _lastCallbackTimestamp = now;
        _hasCallbackTimestamp = true;

        // Guard against OS sleep spikes or near-zero burst intervals.
        if (dtSeconds <= 0.001 && format.AverageBytesPerSecond > 0)
        {
            dtSeconds = e.BytesRecorded / (double)format.AverageBytesPerSecond;
        }

        dtSeconds = Math.Clamp(dtSeconds, 0.001, 0.250);

        AudioProcessResult result;
        lock (_captureLock)
        {
            if (!_isMonitoring)
            {
                return;
            }

            result = _processor.ProcessBuffer(
                e.Buffer,
                e.BytesRecorded,
                format.BitsPerSample,
                isFloat,
                dtSeconds,
                ThresholdDb,
                SustainDurationMs);
        }

        LevelUpdated?.Invoke(this, new AudioLevelEventArgs(result));

        if (result.IsSustainedOverThreshold)
        {
            LoudThresholdSustained?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        bool unexpectedStop;
        lock (_captureLock)
        {
            unexpectedStop = _isMonitoring && ReferenceEquals(sender, _capture) && !_disposed;
        }

        if (unexpectedStop)
        {
            MonitorError?.Invoke(
                this,
                new AudioMonitorErrorEventArgs(AudioMonitorErrorKind.Disconnected, e.Exception?.Message));
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnEndpointTopologyChanged()
    {
        if (_disposed)
        {
            return;
        }

        DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void StopCaptureCore()
    {
        if (_capture is not null)
        {
            _capture.DataAvailable -= OnDataAvailable;
            _capture.RecordingStopped -= OnRecordingStopped;
            try
            {
                _capture.StopRecording();
            }
            catch
            {
                // Ignore stop errors if the endpoint was already unplugged.
            }

            _capture.Dispose();
            _capture = null;
        }

        if (_activeDevice is not null)
        {
            _activeDevice.Dispose();
            _activeDevice = null;
        }
    }

    public void Dispose()
    {
        lock (_captureLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isMonitoring = false;
            StopCaptureCore();
        }

        try
        {
            _enumerator.UnregisterEndpointNotificationCallback(_notificationClient);
        }
        catch
        {
            // Ignore unregister errors on shutdown.
        }

        _enumerator.Dispose();
    }

    private sealed class DeviceNotificationClient(AudioMonitorService owner) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => owner.OnEndpointTopologyChanged();
        public void OnDeviceAdded(string pwstrDeviceId) => owner.OnEndpointTopologyChanged();
        public void OnDeviceRemoved(string deviceId) => owner.OnEndpointTopologyChanged();

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Capture)
            {
                owner.OnEndpointTopologyChanged();
            }
        }

        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
        {
            // Property metadata updates do not require restarting capture.
        }
    }
}
