using System.Buffers.Binary;
using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class AudioSignalProcessorTests
{
    [Fact]
    public void CalculateRms_Float32FullScaleConstant_ReturnsOneAndZeroDbfs()
    {
        byte[] buffer = new byte[4 * 4];
        for (int i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(i * 4, 4), 1.0f);
        }

        double rms = AudioSignalProcessor.CalculateRms(buffer, buffer.Length, bitsPerSample: 32, isIeeeFloat: true);
        double dbfs = AudioSignalProcessor.RmsToDbfs(rms);

        Assert.InRange(rms, 0.9999, 1.0001);
        Assert.InRange(dbfs, -0.001, 0.001);
    }

    [Fact]
    public void CalculateRms_Pcm16HalfAmplitude_ReturnsExpectedDbfs()
    {
        short sample = 16384; // 0.5 of 32768
        byte[] buffer = new byte[2 * 8];
        for (int i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(i * 2, 2), i % 2 == 0 ? sample : (short)-sample);
        }

        double rms = AudioSignalProcessor.CalculateRms(buffer, buffer.Length, bitsPerSample: 16, isIeeeFloat: false);
        double dbfs = AudioSignalProcessor.RmsToDbfs(rms);

        Assert.InRange(rms, 0.499, 0.501);
        Assert.InRange(dbfs, -6.05, -5.99);
    }

    [Fact]
    public void CalculateRms_Pcm24FullScaleNegative_ReturnsNearOne()
    {
        // -8388608 in 24-bit signed little-endian: 0x00, 0x00, 0x80
        byte[] buffer = { 0x00, 0x00, 0x80, 0x00, 0x00, 0x80 };

        double rms = AudioSignalProcessor.CalculateRms(buffer, buffer.Length, bitsPerSample: 24, isIeeeFloat: false);

        Assert.InRange(rms, 0.999, 1.001);
    }

    [Fact]
    public void CalculateRms_EmptyOddOrNaNBuffer_DoesNotThrowOrReturnNaN()
    {
        Assert.Equal(0.0, AudioSignalProcessor.CalculateRms(ReadOnlySpan<byte>.Empty, 0, 32, true));

        byte[] odd = { 0x01, 0x02, 0x03 };
        double oddRms = AudioSignalProcessor.CalculateRms(odd, odd.Length, 32, true);
        Assert.Equal(0.0, oddRms);

        byte[] nanBuf = new byte[8];
        BinaryPrimitives.WriteSingleLittleEndian(nanBuf.AsSpan(0, 4), float.NaN);
        BinaryPrimitives.WriteSingleLittleEndian(nanBuf.AsSpan(4, 4), float.PositiveInfinity);
        double nanRms = AudioSignalProcessor.CalculateRms(nanBuf, nanBuf.Length, 32, true);
        Assert.False(double.IsNaN(nanRms));
        Assert.False(double.IsInfinity(nanRms));
        Assert.Equal(0.0, nanRms);
    }

    [Fact]
    public void ProcessRms_AttackIsFasterThanDecay()
    {
        var processor = new AudioSignalProcessor(attackMs: 50.0, decayMs: 300.0);

        // Rising from -60 dB toward 0 dB over 50ms should cover ~63.2% of the gap (~37.9 dB rise)
        var afterAttack = processor.ProcessRms(rms: 1.0, deltaSeconds: 0.050, thresholdDb: -10.0, sustainDurationMs: 250);
        double riseAmount = afterAttack.SmoothedDb - (-60.0);

        // Settle near 0 dB first
        for (int i = 0; i < 40; i++)
        {
            processor.ProcessRms(rms: 1.0, deltaSeconds: 0.020, thresholdDb: -10.0, sustainDurationMs: 250);
        }
        double peak = processor.SmoothedDb;

        // Falling toward -60 dB over 50ms should cover much less (~15.3% of the gap)
        var afterDecay = processor.ProcessRms(rms: 0.0, deltaSeconds: 0.050, thresholdDb: -10.0, sustainDurationMs: 250);
        double fallAmount = peak - afterDecay.SmoothedDb;

        Assert.InRange(riseAmount, 35.0, 41.0);
        Assert.InRange(fallAmount, 7.0, 12.0);
        Assert.True(riseAmount > fallAmount * 3.0);
    }

    [Fact]
    public void ProcessRms_IgnoresShortMicBumpAndTriggersAfterSustainDuration()
    {
        var processor = new AudioSignalProcessor(attackMs: 50.0, decayMs: 300.0);
        const double threshold = -20.0;
        const int sustainMs = 200;

        // Short 100ms loud bump (5 x 20ms) should NOT trigger 200ms sustain
        bool triggeredDuringBump = false;
        for (int i = 0; i < 5; i++)
        {
            var r = processor.ProcessRms(rms: 0.5, deltaSeconds: 0.020, thresholdDb: threshold, sustainDurationMs: sustainMs);
            triggeredDuringBump |= r.IsSustainedOverThreshold;
        }
        Assert.False(triggeredDuringBump);

        // Silence drops it back down and resets sustain timer
        for (int i = 0; i < 60; i++)
        {
            processor.ProcessRms(rms: 0.0, deltaSeconds: 0.020, thresholdDb: threshold, sustainDurationMs: sustainMs);
        }
        Assert.Equal(0.0, processor.SustainProgress);

        // Sustained loud speech for 350ms MUST trigger
        bool triggeredDuringSustained = false;
        for (int i = 0; i < 18; i++)
        {
            var r = processor.ProcessRms(rms: 0.5, deltaSeconds: 0.020, thresholdDb: threshold, sustainDurationMs: sustainMs);
            triggeredDuringSustained |= r.IsSustainedOverThreshold;
        }
        Assert.True(triggeredDuringSustained);
        Assert.Equal(1.0, processor.SustainProgress);
    }

    [Fact]
    public void ProcessRms_HysteresisPreventsChatterAtThresholdBoundary()
    {
        var processor = new AudioSignalProcessor(attackMs: 1.0, decayMs: 1.0, releaseHysteresisDb: 1.5);
        const double threshold = -20.0;

        // Push above threshold (-18 dBFS -> rms = 10^(-18/20))
        double aboveRms = Math.Pow(10.0, -18.0 / 20.0);
        var r1 = processor.ProcessRms(aboveRms, deltaSeconds: 0.050, thresholdDb: threshold, sustainDurationMs: 200);
        Assert.True(r1.IsAboveThreshold);

        // Slight dip to -21.0 dBFS (within 1.5 dB hysteresis band) keeps sustain active
        double withinHysteresisRms = Math.Pow(10.0, -21.0 / 20.0);
        var r2 = processor.ProcessRms(withinHysteresisRms, deltaSeconds: 0.050, thresholdDb: threshold, sustainDurationMs: 200);
        Assert.True(r2.IsAboveThreshold);

        // Drop below -21.5 dBFS (-25 dBFS) releases threshold
        double belowHysteresisRms = Math.Pow(10.0, -25.0 / 20.0);
        var r3 = processor.ProcessRms(belowHysteresisRms, deltaSeconds: 0.050, thresholdDb: threshold, sustainDurationMs: 200);
        Assert.False(r3.IsAboveThreshold);
        Assert.Equal(0.0, r3.SustainProgress);
    }
}
