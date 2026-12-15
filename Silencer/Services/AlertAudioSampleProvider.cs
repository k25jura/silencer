using NAudio.Wave;

namespace Silencer.Services;

public sealed class AlertAudioSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly int _leadInSilenceFrames;
    private readonly int _fadeInFrames;
    private readonly int _fadeOutFrames;
    private readonly int _tailSilenceFrames;

    private float _targetVolume;
    private float _smoothedVolume;
    private int _leadInElapsedFrames;
    private int _playedFrames;
    private int _fadeOutTriggered;
    private int _fadeOutElapsedFrames;
    private float _fadeOutStartGain = 1.0f;
    private bool _sourceEnded;
    private int _tailElapsedFrames;

    public AlertAudioSampleProvider(
        ISampleProvider source,
        float volume = 1.0f,
        int fadeInMs = 30,
        int fadeOutMs = 240,
        int leadInSilenceMs = 0,
        int tailSilenceMs = 0)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _channels = Math.Max(1, source.WaveFormat.Channels);
        float clampedVol = float.IsFinite(volume) ? Math.Clamp(volume, 0.0f, 1.0f) : 0.7f;
        _targetVolume = clampedVol;
        _smoothedVolume = clampedVol;

        int rate = source.WaveFormat.SampleRate;
        _leadInSilenceFrames = Math.Max(0, (int)(rate * (Math.Max(0, leadInSilenceMs) / 1000.0)));
        _fadeInFrames = Math.Max(0, (int)(rate * (Math.Max(0, fadeInMs) / 1000.0)));
        _fadeOutFrames = Math.Max(1, (int)(rate * (Math.Max(1, fadeOutMs) / 1000.0)));
        _tailSilenceFrames = Math.Max(0, (int)(rate * (Math.Max(0, tailSilenceMs) / 1000.0)));
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public float Volume
    {
        get => Volatile.Read(ref _targetVolume);
        set => Volatile.Write(ref _targetVolume, float.IsFinite(value) ? Math.Clamp(value, 0.0f, 1.0f) : 0.7f);
    }

    public void TriggerFadeOut()
    {
        Interlocked.CompareExchange(ref _fadeOutTriggered, 1, 0);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int totalFramesRequested = count / _channels;
        if (totalFramesRequested <= 0)
        {
            return 0;
        }

        int writtenFrames = 0;

        // 1. Lead-in silence frames so the audio driver / DAC settles before the first non-zero sample.
        if (_leadInElapsedFrames < _leadInSilenceFrames)
        {
            int leadFrames = Math.Min(totalFramesRequested, _leadInSilenceFrames - _leadInElapsedFrames);
            Array.Clear(buffer, offset, leadFrames * _channels);
            _leadInElapsedFrames += leadFrames;
            writtenFrames += leadFrames;
            if (writtenFrames >= totalFramesRequested)
            {
                return writtenFrames * _channels;
            }
        }

        // 2. Active source playback with smooth cosine fade-in, smooth live volume, and smooth cosine fade-out.
        if (!_sourceEnded)
        {
            int remainingFrames = totalFramesRequested - writtenFrames;
            int readSamples = _source.Read(buffer, offset + (writtenFrames * _channels), remainingFrames * _channels);
            if (readSamples <= 0)
            {
                _sourceEnded = true;
            }
            else
            {
                int readFrames = readSamples / _channels;
                int processedFrames = 0;
                float targetVol = Volume;

                for (int frame = 0; frame < readFrames; frame++)
                {
                    // Smooth volume adjustments to prevent zipper clicks.
                    _smoothedVolume += (targetVol - _smoothedVolume) * 0.008f;
                    if (Math.Abs(targetVol - _smoothedVolume) < 0.0005f)
                    {
                        _smoothedVolume = targetVol;
                    }

                    bool fadingOut = Volatile.Read(ref _fadeOutTriggered) != 0;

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
                            _sourceEnded = true;
                            break;
                        }

                        double progress = _fadeOutElapsedFrames / (double)_fadeOutFrames;
                        float fadeOutGain = (float)(0.5 * (1.0 + Math.Cos(Math.PI * progress)));
                        gain = _fadeOutStartGain * fadeOutGain * _smoothedVolume;
                        _fadeOutElapsedFrames++;
                    }
                    else
                    {
                        gain = fadeInGain * _smoothedVolume;
                    }

                    int baseIndex = offset + ((writtenFrames + frame) * _channels);
                    for (int ch = 0; ch < _channels; ch++)
                    {
                        buffer[baseIndex + ch] *= gain;
                    }

                    _playedFrames++;
                    processedFrames++;
                }

                writtenFrames += processedFrames;
                if (!_sourceEnded && readFrames < remainingFrames)
                {
                    _sourceEnded = true;
                }
            }
        }

        // 3. Tail silence frames so hardware buffers drain cleanly before PlaybackStopped closes the device.
        if (_sourceEnded && writtenFrames < totalFramesRequested && _tailElapsedFrames < _tailSilenceFrames)
        {
            int tailFrames = Math.Min(totalFramesRequested - writtenFrames, _tailSilenceFrames - _tailElapsedFrames);
            Array.Clear(buffer, offset + (writtenFrames * _channels), tailFrames * _channels);
            _tailElapsedFrames += tailFrames;
            writtenFrames += tailFrames;
        }

        return writtenFrames * _channels;
    }
}
