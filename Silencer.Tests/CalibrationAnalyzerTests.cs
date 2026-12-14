using Silencer.Models;
using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class CalibrationAnalyzerTests
{
    [Fact]
    public void Analyze_ClearSeparationBetweenAmbientNormalAndLoud_PicksBalancedThresholdAndSustain()
    {
        var samples = new List<CalibrationSample>();

        // Ambient ~ -52 dBFS (3 seconds @ 50ms)
        for (int i = 0; i < 60; i++)
        {
            samples.Add(new CalibrationSample(CalibrationPhase.Ambient, -52.0, 50));
        }

        // Normal speech ~ -28 to -24 dBFS with one brief 100ms plosive spike to -14 dBFS
        for (int i = 0; i < 80; i++)
        {
            double db = (i == 30 || i == 31) ? -14.0 : -26.0 + (i % 3);
            samples.Add(new CalibrationSample(CalibrationPhase.NormalSpeech, db, 50));
        }

        // Loud voice ~ -11 to -9 dBFS sustained for ~1.5s
        for (int i = 0; i < 80; i++)
        {
            double db = (i >= 20 && i < 50) ? -10.0 : -35.0;
            samples.Add(new CalibrationSample(CalibrationPhase.LoudSpeech, db, 50));
        }

        var result = CalibrationAnalyzer.Analyze(samples);

        Assert.True(result.HasEnoughSignal);
        Assert.InRange(result.RecommendedThresholdDb, -21.0, -14.0);
        Assert.InRange(result.RecommendedSustainMs, 160, 400);
        Assert.True(result.RecommendedThresholdDb > result.NormalSpeechDb);
        Assert.True(result.RecommendedThresholdDb < result.LoudSpeechDb);
    }

    [Fact]
    public void Analyze_WhenSilenceOnly_FallsBackSafelyToDefaultsAndFlagsLowSignal()
    {
        var samples = Enumerable.Range(0, 40)
            .Select(_ => new CalibrationSample(CalibrationPhase.LoudSpeech, -60.0, 50))
            .ToList();

        var result = CalibrationAnalyzer.Analyze(samples);

        Assert.False(result.HasEnoughSignal);
        Assert.InRange(result.RecommendedThresholdDb, AppConfig.MinThresholdDb, AppConfig.MaxThresholdDb);
        Assert.InRange(result.RecommendedSustainMs, AppConfig.MinSustainMs, AppConfig.MaxSustainMs);
    }

    [Fact]
    public void Analyze_SnapsThresholdToHalfDbAndSustainToTenMsWithinConfigBounds()
    {
        var samples = new List<CalibrationSample>();
        for (int i = 0; i < 40; i++) samples.Add(new CalibrationSample(CalibrationPhase.Ambient, -55.0, 50));
        for (int i = 0; i < 60; i++) samples.Add(new CalibrationSample(CalibrationPhase.NormalSpeech, -23.3, 50));
        for (int i = 0; i < 60; i++) samples.Add(new CalibrationSample(CalibrationPhase.LoudSpeech, -7.7, 50));

        var result = CalibrationAnalyzer.Analyze(samples);

        Assert.Equal(0.0, Math.Abs(result.RecommendedThresholdDb * 2.0 - Math.Round(result.RecommendedThresholdDb * 2.0)), 6);
        Assert.Equal(0, result.RecommendedSustainMs % 10);
        Assert.InRange(result.RecommendedThresholdDb, AppConfig.MinThresholdDb, AppConfig.MaxThresholdDb);
        Assert.InRange(result.RecommendedSustainMs, AppConfig.MinSustainMs, AppConfig.MaxSustainMs);
    }
}
