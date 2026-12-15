using System.Diagnostics;
using System.IO;
using System.Media;
using System.Text;
using NAudio.Wave;
using Silencer.Models;

namespace Silencer.Services;

public interface ISoundPlayerBackend
{
    void PlayWav(byte[] wavBytes, float volume, Action? onFinished = null);
    void PlayFile(string filePath, float volume, Action? onFinished = null);
    void PlayFallback(Action? onFinished = null);
    void SetLiveVolume(float volume);
    void FadeOutAndStop();
}

internal sealed class NaudioAlertPlayerBackend : ISoundPlayerBackend, IDisposable
{
    private readonly object _playLock = new();
    private readonly List<ActivePlayback> _fadingOut = [];
    private ActivePlayback? _active;
    private bool _disposed;

    private sealed class ActivePlayback(
        WaveOutEvent output,
        AlertAudioSampleProvider fader,
        IDisposable[] disposables)
    {
        public WaveOutEvent Output { get; } = output;
        public AlertAudioSampleProvider Fader { get; } = fader;
        public IDisposable[] Disposables { get; } = disposables;
        public int CleanedUp;
    }

    public void PlayWav(byte[] wavBytes, float volume, Action? onFinished = null)
    {
        _ = Task.Run(() =>
        {
            try
            {
                var ms = new MemoryStream(wavBytes, writable: false);
                var reader = new WaveFileReader(ms);
                var sampleProvider = reader.ToSampleProvider();
                // Built-in WAVs already have a clickless cosine attack/release; pad lead-in & tail silence to prevent driver hitches.
                StartSamplePlayback(
                    sampleProvider,
                    volume,
                    fadeInMs: 0,
                    fadeOutMs: 220,
                    leadInSilenceMs: 25,
                    tailSilenceMs: 90,
                    [reader, ms],
                    onFinished);
            }
            catch
            {
                onFinished?.Invoke();
            }
        });
    }

    public void PlayFile(string filePath, float volume, Action? onFinished = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("Custom alert audio file not found.", filePath);
        }

        _ = Task.Run(() =>
        {
            try
            {
                var reader = new AudioFileReader(filePath);
                StartSamplePlayback(
                    reader,
                    volume,
                    fadeInMs: 30,
                    fadeOutMs: 240,
                    leadInSilenceMs: 25,
                    tailSilenceMs: 95,
                    [reader],
                    onFinished);
            }
            catch
            {
                onFinished?.Invoke();
            }
        });
    }

    public void PlayFallback(Action? onFinished = null)
    {
        FadeOutAndStop();
        SystemSounds.Exclamation.Play();
        if (onFinished is not null)
        {
            _ = Task.Delay(350).ContinueWith(_ => onFinished());
        }
    }

    public void SetLiveVolume(float volume)
    {
        lock (_playLock)
        {
            if (_active is not null)
            {
                _active.Fader.Volume = volume;
            }
        }
    }

    public void FadeOutAndStop()
    {
        lock (_playLock)
        {
            if (_active is not null)
            {
                _active.Fader.TriggerFadeOut();
                _fadingOut.Add(_active);
                _active = null;
            }
        }
    }

    private void StartSamplePlayback(
        ISampleProvider source,
        float volume,
        int fadeInMs,
        int fadeOutMs,
        int leadInSilenceMs,
        int tailSilenceMs,
        IDisposable[] resources,
        Action? onFinished)
    {
        var fader = new AlertAudioSampleProvider(source, volume, fadeInMs, fadeOutMs, leadInSilenceMs, tailSilenceMs);
        var output = new WaveOutEvent { DesiredLatency = 150, NumberOfBuffers = 3 };
        var playback = new ActivePlayback(output, fader, resources);

        try
        {
            output.Init(fader);
        }
        catch
        {
            output.Dispose();
            foreach (var r in resources) r.Dispose();
            throw;
        }

        output.PlaybackStopped += (_, _) =>
        {
            bool wasCurrentActive;
            lock (_playLock)
            {
                wasCurrentActive = ReferenceEquals(_active, playback);
                if (wasCurrentActive)
                {
                    _active = null;
                }

                _fadingOut.Remove(playback);
            }

            CleanupPlayback(playback);

            if (wasCurrentActive)
            {
                onFinished?.Invoke();
            }
        };

        lock (_playLock)
        {
            if (_disposed)
            {
                CleanupPlayback(playback);
                return;
            }

            // Crossfade: gracefully fade out any currently playing sound while fading in the new one.
            if (_active is not null)
            {
                _active.Fader.TriggerFadeOut();
                _fadingOut.Add(_active);
            }

            _active = playback;
        }

        output.Play();
    }

    private static void CleanupPlayback(ActivePlayback playback)
    {
        if (Interlocked.Exchange(ref playback.CleanedUp, 1) != 0)
        {
            return;
        }

        try { playback.Output.Dispose(); } catch { }
        foreach (var d in playback.Disposables)
        {
            try { d.Dispose(); } catch { }
        }
    }

    public void Dispose()
    {
        List<ActivePlayback> toDispose = [];
        lock (_playLock)
        {
            _disposed = true;
            if (_active is not null)
            {
                toDispose.Add(_active);
                _active = null;
            }

            toDispose.AddRange(_fadingOut);
            _fadingOut.Clear();
        }

        foreach (var p in toDispose)
        {
            try { p.Output.Stop(); } catch { }
            CleanupPlayback(p);
        }
    }
}

public sealed class SoundAlertService : IDisposable
{
    private readonly object _gateLock = new();
    private readonly Func<TimeSpan> _clock;
    private readonly ISoundPlayerBackend _backend;
    private readonly bool _ownsBackend;
    private readonly byte[] _softChimeWav;
    private readonly byte[] _crispPingWav;
    private readonly byte[] _lowPulseWav;

    private bool _hasPlayed;
    private TimeSpan _lastPlayedAt;
    private double _cooldownSeconds = AppConfig.DefaultCooldownSeconds;
    private double _notificationVolume = AppConfig.DefaultNotificationVolume;
    private int _isPlaying;

    public event EventHandler? PlaybackFinished;

    public SoundAlertService(Func<TimeSpan>? clock = null, ISoundPlayerBackend? backend = null)
    {
        if (clock is not null)
        {
            _clock = clock;
        }
        else
        {
            var stopwatch = Stopwatch.StartNew();
            _clock = () => stopwatch.Elapsed;
        }

        if (backend is not null)
        {
            _backend = backend;
            _ownsBackend = false;
        }
        else
        {
            _backend = new NaudioAlertPlayerBackend();
            _ownsBackend = true;
        }

        _softChimeWav = GenerateSoftChimeWav();
        _crispPingWav = GenerateCrispPingWav();
        _lowPulseWav = GenerateLowPulseWav();
    }

    public bool IsEnabled { get; set; } = true;
    public AlertSoundPreset SoundPreset { get; set; } = AlertSoundPreset.SoftChime;
    public string? CustomSoundPath { get; set; }
    public bool IsPlaying => Volatile.Read(ref _isPlaying) != 0;

    public double NotificationVolume
    {
        get => _notificationVolume;
        set
        {
            double clamped = double.IsFinite(value)
                ? Math.Clamp(value, AppConfig.MinNotificationVolume, AppConfig.MaxNotificationVolume)
                : AppConfig.DefaultNotificationVolume;
            _notificationVolume = clamped;
            _backend.SetLiveVolume((float)clamped);
        }
    }

    public double CooldownSeconds
    {
        get => _cooldownSeconds;
        set => _cooldownSeconds = double.IsFinite(value)
            ? Math.Clamp(value, AppConfig.MinCooldownSeconds, AppConfig.MaxCooldownSeconds)
            : AppConfig.DefaultCooldownSeconds;
    }

    public TimeSpan RemainingCooldown
    {
        get
        {
            lock (_gateLock)
            {
                if (!_hasPlayed)
                {
                    return TimeSpan.Zero;
                }

                var elapsed = _clock() - _lastPlayedAt;
                var remaining = TimeSpan.FromSeconds(_cooldownSeconds) - elapsed;
                return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
            }
        }
    }

    public bool TryPlayAlert(bool bypassCooldown = false, bool forceWhenDisabled = false)
    {
        AlertSoundPreset preset;
        string? customPath;
        float volume;

        lock (_gateLock)
        {
            if (!IsEnabled && !forceWhenDisabled)
            {
                return false;
            }

            var now = _clock();
            if (!bypassCooldown &&
                _hasPlayed &&
                (now - _lastPlayedAt) < TimeSpan.FromSeconds(_cooldownSeconds))
            {
                return false;
            }

            if (!forceWhenDisabled)
            {
                _lastPlayedAt = now;
                _hasPlayed = true;
            }

            preset = SoundPreset;
            customPath = CustomSoundPath;
            volume = (float)_notificationVolume;
        }

        if (volume <= 0.001f && preset != AlertSoundPreset.SystemExclamation)
        {
            return false;
        }

        PlaySelectedPreset(preset, customPath, volume);
        return true;
    }

    public void FadeOutActivePlayback()
    {
        Volatile.Write(ref _isPlaying, 0);
        _backend.FadeOutAndStop();
    }

    private void PlaySelectedPreset(AlertSoundPreset preset, string? customPath, float volume)
    {
        Volatile.Write(ref _isPlaying, 1);

        void OnFinished()
        {
            Volatile.Write(ref _isPlaying, 0);
            PlaybackFinished?.Invoke(this, EventArgs.Empty);
        }

        try
        {
            switch (preset)
            {
                case AlertSoundPreset.CrispPing:
                    _backend.PlayWav(_crispPingWav, volume, OnFinished);
                    break;
                case AlertSoundPreset.LowPulse:
                    _backend.PlayWav(_lowPulseWav, volume, OnFinished);
                    break;
                case AlertSoundPreset.SystemExclamation:
                    _backend.PlayFallback(OnFinished);
                    break;
                case AlertSoundPreset.Custom:
                    if (!string.IsNullOrWhiteSpace(customPath))
                    {
                        _backend.PlayFile(customPath, volume, OnFinished);
                    }
                    else
                    {
                        _backend.PlayWav(_softChimeWav, volume, OnFinished);
                    }
                    break;
                default:
                    _backend.PlayWav(_softChimeWav, volume, OnFinished);
                    break;
            }
        }
        catch
        {
            try
            {
                if (preset == AlertSoundPreset.Custom)
                {
                    _backend.PlayWav(_softChimeWav, volume, OnFinished);
                }
                else
                {
                    _backend.PlayFallback(OnFinished);
                }
            }
            catch
            {
                OnFinished();
            }
        }
    }

    // Mastered around ~0.74-0.78 peak amplitude so built-in presets match typical imported audio volume.
    public static byte[] GenerateSoftChimeWav(int sampleRate = 44100) =>
        GenerateTwoToneWav(783.99, 587.33, 0.085, 0.125, 0.74, sampleRate);

    public static byte[] GenerateCrispPingWav(int sampleRate = 44100) =>
        GenerateSingleDecayToneWav(880.0, 0.19, 0.72, sampleRate);

    public static byte[] GenerateLowPulseWav(int sampleRate = 44100) =>
        GenerateTwoToneWav(329.63, 261.63, 0.095, 0.140, 0.78, sampleRate);

    private static byte[] GenerateSingleDecayToneWav(double freq, double seconds, double amplitude, int sampleRate)
    {
        int totalSamples = (int)(sampleRate * seconds);
        var samples = new short[totalSamples];
        int attackSamples = Math.Max(1, (int)(sampleRate * 0.005));

        for (int i = 0; i < totalSamples; i++)
        {
            double t = i / (double)sampleRate;
            double attack = i < attackSamples ? 0.5 * (1.0 - Math.Cos(Math.PI * i / attackSamples)) : 1.0;
            double decay = Math.Exp(-t * 16.0);
            double wave = (0.8 * Math.Sin(2.0 * Math.PI * freq * t) + 0.2 * Math.Sin(4.0 * Math.PI * freq * t)) * attack * decay;
            samples[i] = (short)Math.Clamp(Math.Round(wave * amplitude * short.MaxValue), short.MinValue, short.MaxValue);
        }

        return EncodePcm16MonoWav(samples, sampleRate);
    }

    private static byte[] GenerateTwoToneWav(
        double freq1,
        double freq2,
        double tone1Seconds,
        double tone2Seconds,
        double amplitude,
        int sampleRate)
    {
        int tone1Samples = (int)(sampleRate * tone1Seconds);
        int tone2Samples = (int)(sampleRate * tone2Seconds);
        int totalSamples = tone1Samples + tone2Samples;
        var samples = new short[totalSamples];

        for (int i = 0; i < totalSamples; i++)
        {
            double sampleValue;
            if (i < tone1Samples)
            {
                double t = i / (double)sampleRate;
                sampleValue = Math.Sin(2.0 * Math.PI * freq1 * t) * Envelope(i, tone1Samples, sampleRate);
            }
            else
            {
                int localIndex = i - tone1Samples;
                double t = localIndex / (double)sampleRate;
                sampleValue = Math.Sin(2.0 * Math.PI * freq2 * t) * Envelope(localIndex, tone2Samples, sampleRate);
            }

            samples[i] = (short)Math.Clamp(Math.Round(sampleValue * amplitude * short.MaxValue), short.MinValue, short.MaxValue);
        }

        return EncodePcm16MonoWav(samples, sampleRate);
    }

    private static byte[] EncodePcm16MonoWav(short[] samples, int sampleRate)
    {
        int dataBytes = samples.Length * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var writer = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataBytes);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataBytes);

        for (int i = 0; i < samples.Length; i++)
        {
            writer.Write(samples[i]);
        }

        writer.Flush();
        return ms.ToArray();
    }

    private static double Envelope(int index, int length, int sampleRate)
    {
        int attackSamples = Math.Max(1, (int)(sampleRate * 0.008));
        int releaseSamples = Math.Max(1, (int)(sampleRate * 0.045));

        double attack = index < attackSamples
            ? 0.5 * (1.0 - Math.Cos(Math.PI * index / attackSamples))
            : 1.0;

        int remaining = length - 1 - index;
        double release = remaining < releaseSamples
            ? 0.5 * (1.0 - Math.Cos(Math.PI * remaining / releaseSamples))
            : 1.0;

        return attack * release;
    }

    public void Dispose()
    {
        if (_ownsBackend && _backend is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
