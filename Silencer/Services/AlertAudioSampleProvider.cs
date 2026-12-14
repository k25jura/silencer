using NAudio.Wave;

namespace Silencer.Services;

public sealed class AlertAudioSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly int _fadeInFrames;
    private readonly int _fadeOutFrames;

    private float _volume;
    private int _playedFrames;
    private int _fadeOutTriggered;
    private int _fadeOutElapsedFrames;
    private float _fadeOutStartGain = 1.0f;

    public AlertAudioSampleProvider(
        ISampleProvider source,
        float volume = 1.0f,
        int fadeInMs = 35,
        int fadeOutMs = 260)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _channels = Math.Max(1, source.WaveFormat.Channels);
        _volume = Math.Clamp(volume, 0.0f, 1.0f);
        _fadeInFrames = Math.Max(0, (int)(source.WaveFormat.SampleRate * (Math.Max(0, fadeInMs) / 1000.0)));
        _fadeOutFrames = Math.Max(1, (int)(source.WaveFormat.SampleRate * (Math.Max(1, fadeOutMs) / 1000.0)));
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public float Volume
    {
        get => Volatile.Read(ref _volume);
        set => Volatile.Write(ref _volume, float.IsFinite(value) ? Math.Clamp(value, 0.0f, 1.0f) : 0.7f);
    }

    public void TriggerFadeOut()
    {
        Interlocked.CompareExchange(ref _fadeOutTriggered, 1, 0);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        bool fadingOut = Volatile.Read(ref _fadeOutTriggered) != 0;
        if (fadingOut && _fadeOutElapsedFrames >= _fadeOutFrames)
        {
            return 0;
        }

        int read = _source.Read(buffer, offset, count);
        if (read <= 0)
        {
            return 0;
        }

        float vol = Volume;
        int frames = read / _channels;
        int writtenFrames = 0;

        for (int frame = 0; frame < frames; frame++)
        {
            fadingOut = Volatile.Read(ref _fadeOutTriggered) != 0;

            float fadeInGain = _fadeInFrames > 0 && _playedFrames < _fadeInFrames
                ? (float)(0.5 * (1.0 - Math.Cos(Math.PI * _playedFrames / _fadeInFrames)))
                : 1.0f;

            float gain;
            if (fadingOut)
            {
                if (_fadeOutElapsedFrames == 0)
                {
                    _fadeOutStartGain = fadeInGain;
                }

                if (_fadeOutElapsedFrames >= _fadeOutFrames)
                {
                    break;
                }

                double progress = _fadeOutElapsedFrames / (double)_fadeOutFrames;
                float fadeOutGain = (float)(0.5 * (1.0 + Math.Cos(Math.PI * progress)));
                gain = _fadeOutStartGain * fadeOutGain * vol;
                _fadeOutElapsedFrames++;
            }
            else
            {
                gain = fadeInGain * vol;
            }

            int baseIndex = offset + (frame * _channels);
            for (int ch = 0; ch < _channels; ch++)
            {
                buffer[baseIndex + ch] *= gain;
            }

            _playedFrames++;
            writtenFrames++;
        }

        return writtenFrames * _channels;
    }
}
