using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class ScheduleEvaluatorTests
{
    [Theory]
    [InlineData("09:00", "09:00", "17:00", true)]
    [InlineData("12:30", "09:00", "17:00", true)]
    [InlineData("17:00", "09:00", "17:00", false)]
    [InlineData("08:59", "09:00", "17:00", false)]
    public void IsWithinSchedule_DaytimeWindow_EvaluatesInclusiveStartExclusiveEnd(
        string now, string start, string end, bool expected)
    {
        Assert.Equal(expected, ScheduleEvaluator.IsWithinSchedule(
            TimeSpan.Parse(now), TimeSpan.Parse(start), TimeSpan.Parse(end)));
    }

    [Theory]
    [InlineData("22:00", "22:00", "08:00", true)]
    [InlineData("23:45", "22:00", "08:00", true)]
    [InlineData("02:15", "22:00", "08:00", true)]
    [InlineData("07:59", "22:00", "08:00", true)]
    [InlineData("08:00", "22:00", "08:00", false)]
    [InlineData("15:00", "22:00", "08:00", false)]
    public void IsWithinSchedule_OvernightWindow_WrapsAcrossMidnight(
        string now, string start, string end, bool expected)
    {
        Assert.Equal(expected, ScheduleEvaluator.IsWithinSchedule(
            TimeSpan.Parse(now), TimeSpan.Parse(start), TimeSpan.Parse(end)));
    }

    [Fact]
    public void NormalizeTimeString_SanitizesInvalidInputToFallback()
    {
        Assert.Equal("22:00", ScheduleEvaluator.NormalizeTimeString("99:99", "22:00"));
        Assert.Equal("22:00", ScheduleEvaluator.NormalizeTimeString("not-a-time", "22:00"));
        Assert.Equal("07:30", ScheduleEvaluator.NormalizeTimeString("07:30", "22:00"));
    }

    [Theory]
    [InlineData("2230", "22:30")]
    [InlineData("22:3", "22:3")]
    [InlineData("08", "08")]
    [InlineData("ab12cd34", "12:34")]
    public void FormatDigitsAsTimeMask_AutoFormatsColon(string input, string expected)
    {
        Assert.Equal(expected, ScheduleEvaluator.FormatDigitsAsTimeMask(input));
    }

    [Theory]
    [InlineData("2230", "22:00", "22:30")]
    [InlineData("9", "22:00", "09:00")]
    [InlineData("930", "22:00", "09:30")]
    [InlineData("29:99", "22:00", "23:59")]
    [InlineData("", "22:00", "22:00")]
    public void CommitTypedTime_ValidatesAndClamps(string input, string fallback, string expected)
    {
        Assert.Equal(expected, ScheduleEvaluator.CommitTypedTime(input, fallback));
    }
}
