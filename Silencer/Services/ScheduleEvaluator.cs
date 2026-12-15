using System.Globalization;

namespace Silencer.Services;

public static class ScheduleEvaluator
{
    public static bool IsWithinSchedule(TimeSpan currentTimeOfDay, TimeSpan start, TimeSpan end)
    {
        var current = NormalizeTimeOfDay(currentTimeOfDay);
        var s = NormalizeTimeOfDay(start);
        var e = NormalizeTimeOfDay(end);

        if (s == e)
        {
            return true;
        }

        if (s < e)
        {
            return current >= s && current < e;
        }

        // Overnight range (e.g. 22:00 -> 08:00)
        return current >= s || current < e;
    }

    public static bool TryParseTime(string? value, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (TimeSpan.TryParseExact(value.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var parsed) &&
            parsed >= TimeSpan.Zero &&
            parsed < TimeSpan.FromHours(24))
        {
            result = parsed;
            return true;
        }

        return false;
    }

    public static string NormalizeTimeString(string? value, string fallback)
    {
        return TryParseTime(value, out var parsed)
            ? FormatTime(parsed)
            : fallback;
    }

    public static string FormatTime(TimeSpan time)
    {
        var norm = NormalizeTimeOfDay(time);
        return $"{norm.Hours:00}:{norm.Minutes:00}";
    }

    private static TimeSpan NormalizeTimeOfDay(TimeSpan t)
    {
        double totalMinutes = t.TotalMinutes % (24.0 * 60.0);
        if (totalMinutes < 0)
        {
            totalMinutes += 24.0 * 60.0;
        }

        return TimeSpan.FromMinutes(totalMinutes);
    }
}
