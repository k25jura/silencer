using System.Diagnostics;
using System.IO;
using System.Media;
using System.Text;
using Silencer.Models;

namespace Silencer.Services;

public interface ISoundPlayerBackend
{
    void PlayWav(byte[] wavBytes);
    void PlayFallback();
}

internal sealed class SystemSoundPlayerBackend : ISoundPlayerBackend, IDisposable
{
    private readonly object _playLock = new();
    private SoundPlayer? _player;
    private MemoryStream? _stream;
    private byte[]? _loadedWav;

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

    public void PlayFallback()
    {
        SystemSounds.Exclamation.Play();
    }

    public void Dispose()
    {
        lock (_playLock)
        {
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
    private readonly byte[] _chimeWav;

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

        _chimeWav = GenerateSoftChimeWav();
    }

    public bool IsEnabled { get; set; } = true;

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

    public bool TryPlayAlert(bool bypassCooldown = false)
    {
        lock (_gateLock)
        {
            if (!IsEnabled)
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

            _lastPlayedAt = now;
            _hasPlayed = true;
        }

        try
        {
            _backend.PlayWav(_chimeWav);
        }
        catch
        {
            try
            {
                _backend.PlayFallback();
            }
            catch
            {
                // Suppress audio device errors so alerting never crashes the app.
            }
        }

        return true;
    }

    public static byte[] GenerateSoftChimeWav(int sampleRate = 44100)
    {
        // Two gentle descending sine tones (G5 -> D5), low volume, smooth envelope.
        const double tone1Seconds = 0.085;
        const double tone2Seconds = 0.115;
        const double totalSeconds = tone1Seconds + tone2Seconds;
        const double freq1 = 783.99; // G5
        const double freq2 = 587.33; // D5
        const double amplitude = 0.18;

        int totalSamples = (int)(sampleRate * totalSeconds);
        int tone1Samples = (int)(sampleRate * tone1Seconds);
        int dataBytes = totalSamples * 2;

        using var ms = new MemoryStream(44 + dataBytes);
        using var writer = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataBytes);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);               // PCM chunk size
        writer.Write((short)1);         // PCM format
        writer.Write((short)1);         // Mono
        writer.Write(sampleRate);       // Sample rate
        writer.Write(sampleRate * 2);   // Byte rate
        writer.Write((short)2);         // Block align
        writer.Write((short)16);        // Bits per sample
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataBytes);

        for (int i = 0; i < totalSamples; i++)
        {
            double sampleValue;
            if (i < tone1Samples)
            {
                double t = i / (double)sampleRate;
                double env = Envelope(i, tone1Samples, sampleRate);
                sampleValue = Math.Sin(2.0 * Math.PI * freq1 * t) * env;
            }
            else
            {
                int localIndex = i - tone1Samples;
                int tone2Samples = totalSamples - tone1Samples;
                double t = localIndex / (double)sampleRate;
                double env = Envelope(localIndex, tone2Samples, sampleRate);
                sampleValue = Math.Sin(2.0 * Math.PI * freq2 * t) * env;
            }

            short pcm = (short)Math.Clamp(Math.Round(sampleValue * amplitude * short.MaxValue), short.MinValue, short.MaxValue);
            writer.Write(pcm);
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
