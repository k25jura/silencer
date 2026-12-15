using NAudio.Wave;
using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class AlertAudioSampleProviderTests
{
    private sealed class ConstantSampleProvider(float value, int totalSamples, int sampleRate = 1000) : ISampleProvider
    {
        private int _remaining = totalSamples;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            int toRead = Math.Min(count, _remaining);
            for (int i = 0; i < toRead; i++)
            {
                buffer[offset + i] = value;
            }

            _remaining -= toRead;
            return toRead;
        }
    }

    [Fact]
    public void Read_AppliesSmoothFadeInAndScalesByVolume()
    {
        var source = new ConstantSampleProvider(1.0f, totalSamples: 500, sampleRate: 1000);
        // 50ms fade-in = 50 samples at 1000 Hz
        var fader = new AlertAudioSampleProvider(source, volume: 0.5f, fadeInMs: 50, fadeOutMs: 100);

        var buffer = new float[100];
        int read = fader.Read(buffer, 0, buffer.Length);

        Assert.Equal(100, read);
        Assert.InRange(buffer[0], 0.0f, 0.05f);
        Assert.InRange(buffer[25], 0.20f, 0.30f);
        Assert.InRange(buffer[60], 0.49f, 0.51f);
    }

    [Fact]
    public void TriggerFadeOut_RampsSmoothlyToZeroAndEndsStream()
    {
        var source = new ConstantSampleProvider(1.0f, totalSamples: 2000, sampleRate: 1000);
        var fader = new AlertAudioSampleProvider(source, volume: 0.8f, fadeInMs: 0, fadeOutMs: 100);

        var warmup = new float[50];
        Assert.Equal(50, fader.Read(warmup, 0, warmup.Length));
        Assert.InRange(warmup[49], 0.79f, 0.81f);

        fader.TriggerFadeOut();

        var tail = new float[150];
        int read = fader.Read(tail, 0, tail.Length);

        Assert.Equal(100, read);
        Assert.True(tail[0] > tail[50]);
        Assert.True(tail[50] > tail[99]);
        Assert.InRange(tail[99], 0.0f, 0.03f);

        // Subsequent reads signal natural end of stream (0 samples)
        Assert.Equal(0, fader.Read(tail, 0, tail.Length));
    }

    [Fact]
    public void VolumeChange_AppliesLiveDuringPlayback()
    {
        var source = new ConstantSampleProvider(1.0f, totalSamples: 2000, sampleRate: 1000);
        var fader = new AlertAudioSampleProvider(source, volume: 1.0f, fadeInMs: 0, fadeOutMs: 50);

        var buf = new float[100];
        fader.Read(buf, 0, buf.Length);
        Assert.InRange(buf[50], 0.99f, 1.01f);

        fader.Volume = 0.25f;
        // Read enough frames for smooth anti-zipper volume ramp to converge cleanly.
        var ramp = new float[1200];
        fader.Read(ramp, 0, ramp.Length);
        Assert.InRange(ramp[1199], 0.24f, 0.26f);
    }

    [Fact]
    public void Read_EmitsLeadInAndTailSilencePaddingAroundAudio()
    {
        var source = new ConstantSampleProvider(1.0f, totalSamples: 50, sampleRate: 1000);
        var fader = new AlertAudioSampleProvider(
            source,
            volume: 1.0f,
            fadeInMs: 0,
            fadeOutMs: 50,
            leadInSilenceMs: 20,
            tailSilenceMs: 30);

        var output = new List<float>();
        var chunk = new float[40];
        int read;
        while ((read = fader.Read(chunk, 0, chunk.Length)) > 0)
        {
            for (int i = 0; i < read; i++) output.Add(chunk[i]);
        }

        Assert.Equal(100, output.Count); // 20 lead + 50 audio + 30 tail
        Assert.All(output.Take(20), s => Assert.Equal(0.0f, s));
        Assert.All(output.Skip(20).Take(50), s => Assert.InRange(s, 0.99f, 1.01f));
        Assert.All(output.Skip(70).Take(30), s => Assert.Equal(0.0f, s));
    }
}
