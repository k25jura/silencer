using System.Diagnostics;
using System.IO;
using System.Media;
using System.Text;
using NAudio.Wave;
using Silencer.Models;

namespace Silencer.Services;

public interface ISoundPlayerBackend
{
    void PlayWav(byte[] wavBytes);
    void PlayFile(string filePath);
    void PlayFallback();
}

internal sealed class SystemSoundPlayerBackend : ISoundPlayerBackend, IDisposable
{
    private readonly object _playLock = new();
    private SoundPlayer? _player;
    private MemoryStream? _stream;
    private byte[]? _loadedWav;
    private WaveOutEvent? _customOutput;
    private AudioFileReader? _customReader;

    public void PlayWav(byte[] wavBytes)
    {
        lock (_playLock)
        {
            if (!ReferenceEquals(_loadedWav, wavBytes) || _player is null)
            {
                _player?.Dispose();
                _stream?.Dispose();

                _stream = new MemoryStream(wavBytes, writable: false);
                _player = new SoundPlayer(_stream);
                _player.Load();
                _loadedWav = wavBytes;
            }

            _player.Play();
        }
    }

    public void PlayFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("Custom alert audio file not found.", filePath);
        }

        lock (_playLock)
        {
            StopCustomPlaybackCore();

            var reader = new AudioFileReader(filePath);
            var output = new WaveOutEvent();
            output.Init(reader);

            _customReader = reader;
            _customOutput = output;

            output.PlaybackStopped += (_, _) =>
            {
                lock (_playLock)
                {
                    if (ReferenceEquals(_customOutput, output))
                    {
                        StopCustomPlaybackCore();
                    }
                    else
                    {
                        output.Dispose();
                        reader.Dispose();
                    }
                }
            };

            output.Play();
        }
    }

    public void PlayFallback()
    {
        SystemSounds.Exclamation.Play();
    }

    private void StopCustomPlaybackCore()
    {
        if (_customOutput is not null)
        {
            try
            {
                _customOutput.Stop();
            }
            catch
            {
                // Ignore stop failures on disposed or unavailable audio endpoints.
            }

            _customOutput.Dispose();
            _customOutput = null;
        }

        _customReader?.Dispose();
        _customReader = null;
    }

    public void Dispose()
    {
        lock (_playLock)
        {
            StopCustomPlaybackCore();
            _player?.Dispose();
            _stream?.Dispose();
            _player = null;
            _stream = null;
            _loadedWav = null;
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
            _backend = new SystemSoundPlayerBackend();
            _ownsBackend = true;
        }

        _softChimeWav = GenerateSoftChimeWav();
        _crispPingWav = GenerateCrispPingWav();
        _lowPulseWav = GenerateLowPulseWav();
    }

    public bool IsEnabled { get; set; } = true;

    public AlertSoundPreset SoundPreset { get; set; } = AlertSoundPreset.SoftChime;

    public string? CustomSoundPath { get; set; }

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
        }

        PlaySelectedPreset(preset, customPath);
        return true;
    }

    private void PlaySelectedPreset(AlertSoundPreset preset, string? customPath)
    {
        try
        {
            switch (preset)
            {
                case AlertSoundPreset.CrispPing:
                    _backend.PlayWav(_crispPingWav);
                    break;
                case AlertSoundPreset.LowPulse:
                    _backend.PlayWav(_lowPulseWav);
                    break;
                case AlertSoundPreset.SystemExclamation:
                    _backend.PlayFallback();
                    break;
                case AlertSoundPreset.Custom:
                    if (!string.IsNullOrWhiteSpace(customPath))
                    {
                        _backend.PlayFile(customPath);
                    }
                    else
                    {
                        _backend.PlayWav(_softChimeWav);
                    }
                    break;
                default:
                    _backend.PlayWav(_softChimeWav);
                    break;
            }
        }
        catch
        {
            try
            {
                if (preset == AlertSoundPreset.Custom)
                {
                    _backend.PlayWav(_softChimeWav);
                }
                else
                {
                    _backend.PlayFallback();
                }
            }
            catch
            {
                // Suppress audio device errors so alerting never crashes the app.
            }
        }
    }

    public static byte[] GenerateSoftChimeWav(int sampleRate = 44100) =>
        GenerateTwoToneWav(783.99, 587.33, 0.085, 0.115, 0.18, sampleRate);

    public static byte[] GenerateCrispPingWav(int sampleRate = 44100) =>
        GenerateSingleDecayToneWav(880.0, 0.17, 0.17, sampleRate);

    public static byte[] GenerateLowPulseWav(int sampleRate = 44100) =>
        GenerateTwoToneWav(329.63, 261.63, 0.095, 0.130, 0.24, sampleRate);

    private static byte[] GenerateSingleDecayToneWav(double freq, double seconds, double amplitude, int sampleRate)
    {
        int totalSamples = (int)(sampleRate * seconds);
        var samples = new short[totalSamples];
        int attackSamples = Math.Max(1, (int)(sampleRate * 0.005));

        for (int i = 0; i < totalSamples; i++)
        {
            double t = i / (double)sampleRate;
            double attack = i < attackSamples ? 0.5 * (1.0 - Math.Cos(Math.PI * i / attackSamples)) : 1.0;
            double decay = Math.Exp(-t * 18.0);
            double wave = (Math.Sin(2.0 * Math.PI * freq * t) + 0.25 * Math.Sin(4.0 * Math.PI * freq * t)) * attack * decay;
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
