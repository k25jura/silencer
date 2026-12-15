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
}
