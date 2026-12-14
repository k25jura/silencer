using Silencer.Models;

namespace Silencer.Services;

public enum CalibrationPhase
{
    Idle,
    Ambient,
    NormalSpeech,
    LoudSpeech,
    Completed
}

public readonly record struct CalibrationSample(
    CalibrationPhase Phase,
    double Db,
    double DurationMs);

public sealed record CalibrationResult(
    bool HasEnoughSignal,
    double AmbientNoiseDb,
    double NormalSpeechDb,
    double LoudSpeechDb,
    double RecommendedThresholdDb,
    int RecommendedSustainMs);

public static class CalibrationAnalyzer
{
    public static CalibrationResult Analyze(IReadOnlyList<CalibrationSample> samples)
    {
        var ambient = ExtractValidDb(samples, CalibrationPhase.Ambient);
        var normal = ExtractValidDb(samples, CalibrationPhase.NormalSpeech);
        var loud = ExtractValidDb(samples, CalibrationPhase.LoudSpeech);

        double ambientDb = ambient.Count > 0 ? Percentile(ambient, 0.85) : -55.0;

        // Filter out silent gaps between words when estimating active speech loudness.
        double speechFloor = Math.Max(ambientDb + 3.0, -56.0);
        var normalActive = normal.Where(db => db > speechFloor).ToList();
        var loudActive = loud.Where(db => db > speechFloor).ToList();

        if (normalActive.Count < 4)
        {
            normalActive = normal;
        }

        if (loudActive.Count < 4)
        {
            loudActive = loud;
        }

        double normalDb = normalActive.Count > 0 ? Percentile(normalActive, 0.85) : -32.0;
        double loudDb = loudActive.Count > 0 ? Percentile(loudActive, 0.75) : -18.0;
        double loudPeak = loudActive.Count > 0 ? loudActive.Max() : -60.0;

        bool hasEnoughSignal = loudActive.Count >= 4 && loudPeak > -52.0 && (loudPeak - ambientDb) >= 6.0;

        if (!hasEnoughSignal)
        {
            return new CalibrationResult(
                HasEnoughSignal: false,
                AmbientNoiseDb: RoundHalf(ambientDb),
                NormalSpeechDb: RoundHalf(normalDb),
                LoudSpeechDb: RoundHalf(loudDb),
                RecommendedThresholdDb: AppConfig.DefaultThresholdDb,
                RecommendedSustainMs: AppConfig.DefaultSustainMs);
        }

        double rawThreshold;
        if (loudDb > normalDb + 3.0)
        {
            // Sit ~45% above normal speech toward loud speech so regular talking stays safe.
            rawThreshold = normalDb + ((loudDb - normalDb) * 0.45);
        }
        else
        {
            // Fallback when normal and loud were close: sit slightly below loud peak.
            rawThreshold = Math.Max(normalDb + 2.5, loudPeak - 3.5);
        }

        rawThreshold = Math.Max(rawThreshold, ambientDb + 8.0);
        double threshold = RoundHalf(Math.Clamp(rawThreshold, -55.0, -3.0));

        // Measure longest brief spike during ambient/normal phases vs longest sustained loud burst.
        double maxNormalSpikeMs = MeasureMaxRunAboveMs(samples, CalibrationPhase.NormalSpeech, threshold);
        double maxAmbientSpikeMs = MeasureMaxRunAboveMs(samples, CalibrationPhase.Ambient, threshold);
        double maxTransientMs = Math.Max(maxNormalSpikeMs, maxAmbientSpikeMs);
        double maxLoudBurstMs = MeasureMaxRunAboveMs(samples, CalibrationPhase.LoudSpeech, threshold);

        double recommendedSustain = maxTransientMs > 0
            ? maxTransientMs + 90.0
            : 220.0;

        if (maxLoudBurstMs >= 160.0)
        {
            double maxUsefulSustain = Math.Max(140.0, maxLoudBurstMs * 0.65);
            recommendedSustain = Math.Min(recommendedSustain, maxUsefulSustain);
        }

        int sustainMs = (int)(Math.Round(Math.Clamp(recommendedSustain, AppConfig.MinSustainMs, AppConfig.MaxSustainMs) / 10.0) * 10);

        return new CalibrationResult(
            HasEnoughSignal: true,
            AmbientNoiseDb: RoundHalf(ambientDb),
            NormalSpeechDb: RoundHalf(normalDb),
            LoudSpeechDb: RoundHalf(loudDb),
            RecommendedThresholdDb: threshold,
            RecommendedSustainMs: sustainMs);
    }

    private static List<double> ExtractValidDb(IReadOnlyList<CalibrationSample> samples, CalibrationPhase phase)
    {
        var list = new List<double>();
        for (int i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            if (s.Phase == phase && double.IsFinite(s.Db))
            {
                list.Add(Math.Clamp(s.Db, AppConfig.MinThresholdDb, AppConfig.MaxThresholdDb));
            }
        }

        return list;
    }

    private static double MeasureMaxRunAboveMs(
        IReadOnlyList<CalibrationSample> samples,
        CalibrationPhase phase,
        double thresholdDb)
    {
        double currentRun = 0.0;
        double maxRun = 0.0;

        for (int i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            if (s.Phase != phase)
            {
                currentRun = 0.0;
                continue;
            }

            if (s.Db >= thresholdDb)
            {
                currentRun += Math.Max(0.0, s.DurationMs);
                if (currentRun > maxRun)
                {
                    maxRun = currentRun;
                }
            }
            else
            {
                currentRun = 0.0;
            }
        }

        return maxRun;
    }

    private static double Percentile(List<double> values, double percentile)
    {
        if (values.Count == 0)
        {
            return AppConfig.MinThresholdDb;
        }

        values.Sort();
        double index = Math.Clamp(percentile, 0.0, 1.0) * (values.Count - 1);
        int lower = (int)Math.Floor(index);
        int upper = (int)Math.Ceiling(index);
        if (lower == upper)
        {
            return values[lower];
        }

        double fraction = index - lower;
        return values[lower] + ((values[upper] - values[lower]) * fraction);
    }

    private static double RoundHalf(double value) => Math.Round(value * 2.0, MidpointRounding.AwayFromZero) / 2.0;
}
