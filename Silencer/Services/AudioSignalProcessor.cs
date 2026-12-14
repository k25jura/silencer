using System.Buffers.Binary;

namespace Silencer.Services;

public readonly record struct AudioProcessResult(
    double RawDb,
    double SmoothedDb,
    double SustainProgress,
    bool IsAboveThreshold,
    bool IsSustainedOverThreshold);

public sealed class AudioSignalProcessor
{
    public const double MinDb = -60.0;
    public const double MaxDb = 0.0;
    public const double Epsilon = 1e-6;
    public const double DefaultAttackMs = 50.0;
    public const double DefaultDecayMs = 300.0;
    public const double DefaultReleaseHysteresisDb = 1.5;

    private readonly double _attackMs;
    private readonly double _decayMs;
    private readonly double _releaseHysteresisDb;

    private double _smoothedDb = MinDb;
    private double _sustainElapsedMs;
    private bool _isAboveThreshold;

    public AudioSignalProcessor(
        double attackMs = DefaultAttackMs,
        double decayMs = DefaultDecayMs,
        double releaseHysteresisDb = DefaultReleaseHysteresisDb)
    {
        _attackMs = Math.Max(0.0, attackMs);
        _decayMs = Math.Max(0.0, decayMs);
        _releaseHysteresisDb = Math.Max(0.0, releaseHysteresisDb);
    }

    public double SmoothedDb => _smoothedDb;
    public double SustainProgress { get; private set; }
    public bool IsAboveThreshold => _isAboveThreshold;
    public bool IsSustainedOverThreshold { get; private set; }

    public void Reset()
    {
        _smoothedDb = MinDb;
        _sustainElapsedMs = 0.0;
        _isAboveThreshold = false;
        SustainProgress = 0.0;
        IsSustainedOverThreshold = false;
    }

    public static double CalculateRms(
        ReadOnlySpan<byte> buffer,
        int bytesRecorded,
        int bitsPerSample,
        bool isIeeeFloat)
    {
        if (bytesRecorded <= 0 || buffer.IsEmpty)
        {
            return 0.0;
        }

        int usableBytes = Math.Min(bytesRecorded, buffer.Length);
        int bytesPerSample = bitsPerSample / 8;
        if (bytesPerSample <= 0 || usableBytes < bytesPerSample)
        {
            return 0.0;
        }

        int sampleCount = usableBytes / bytesPerSample;
        double sumSquares = 0.0;
        int validSamples = 0;

        if (isIeeeFloat && bitsPerSample == 32)
        {
            for (int i = 0; i < sampleCount; i++)
            {
                float sample = BinaryPrimitives.ReadSingleLittleEndian(buffer.Slice(i * 4, 4));
                if (float.IsFinite(sample))
                {
                    double s = sample;
                    sumSquares += s * s;
                    validSamples++;
                }
            }
        }
        else if (!isIeeeFloat && bitsPerSample == 16)
        {
            const double scale = 1.0 / 32768.0;
            for (int i = 0; i < sampleCount; i++)
            {
                short sample = BinaryPrimitives.ReadInt16LittleEndian(buffer.Slice(i * 2, 2));
                double s = sample * scale;
                sumSquares += s * s;
                validSamples++;
            }
        }
        else if (!isIeeeFloat && bitsPerSample == 24)
        {
            const double scale = 1.0 / 8388608.0;
            for (int i = 0; i < sampleCount; i++)
            {
                int offset = i * 3;
                int raw = buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16);
                if ((raw & 0x800000) != 0)
                {
                    raw |= unchecked((int)0xFF000000);
                }

                double s = raw * scale;
                sumSquares += s * s;
                validSamples++;
            }
        }
        else if (!isIeeeFloat && bitsPerSample == 32)
        {
            const double scale = 1.0 / 2147483648.0;
            for (int i = 0; i < sampleCount; i++)
            {
                int sample = BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(i * 4, 4));
                double s = sample * scale;
                sumSquares += s * s;
                validSamples++;
            }
        }
        else
        {
            return 0.0;
        }

        if (validSamples == 0)
        {
            return 0.0;
        }

        return Math.Sqrt(sumSquares / validSamples);
    }

    public static double RmsToDbfs(double rms)
    {
        if (!double.IsFinite(rms) || rms < 0.0)
        {
            rms = 0.0;
        }

        return 20.0 * Math.Log10(rms + Epsilon);
    }

    public AudioProcessResult ProcessBuffer(
        ReadOnlySpan<byte> buffer,
        int bytesRecorded,
        int bitsPerSample,
        bool isIeeeFloat,
        double deltaSeconds,
        double thresholdDb,
        int sustainDurationMs)
    {
        double rms = CalculateRms(buffer, bytesRecorded, bitsPerSample, isIeeeFloat);
        return ProcessRms(rms, deltaSeconds, thresholdDb, sustainDurationMs);
    }

    public AudioProcessResult ProcessRms(
        double rms,
        double deltaSeconds,
        double thresholdDb,
        int sustainDurationMs)
    {
        double rawDb = RmsToDbfs(rms);
        double targetDb = Math.Clamp(rawDb, MinDb, MaxDb);
        double dt = double.IsFinite(deltaSeconds) && deltaSeconds > 0.0 ? deltaSeconds : 0.0;

        if (dt > 0.0)
        {
            double tauSeconds = (targetDb > _smoothedDb ? _attackMs : _decayMs) / 1000.0;
            double alpha = tauSeconds <= 0.0 ? 1.0 : 1.0 - Math.Exp(-dt / tauSeconds);
            _smoothedDb += (targetDb - _smoothedDb) * alpha;
            _smoothedDb = Math.Clamp(_smoothedDb, MinDb, MaxDb);
        }

        double effectiveThreshold = Math.Clamp(thresholdDb, MinDb, MaxDb);
        int effectiveSustainMs = Math.Clamp(sustainDurationMs, 1, 10_000);

        if (_isAboveThreshold)
        {
            _isAboveThreshold = _smoothedDb >= (effectiveThreshold - _releaseHysteresisDb);
        }
        else
        {
            _isAboveThreshold = _smoothedDb >= effectiveThreshold;
        }

        if (_isAboveThreshold)
        {
            _sustainElapsedMs = Math.Min(effectiveSustainMs, _sustainElapsedMs + (dt * 1000.0));
        }
        else
        {
            _sustainElapsedMs = 0.0;
        }

        SustainProgress = _sustainElapsedMs / effectiveSustainMs;
        IsSustainedOverThreshold = _isAboveThreshold && _sustainElapsedMs >= effectiveSustainMs;

        return new AudioProcessResult(
            rawDb,
            _smoothedDb,
            SustainProgress,
            _isAboveThreshold,
            IsSustainedOverThreshold);
    }
}
