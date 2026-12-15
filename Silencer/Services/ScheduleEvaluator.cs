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

    /// <summary>
    /// Formats arbitrary typed digits into an auto-filled HH:mm mask (e.g. "2230" -> "22:30", "93" -> "93" clamped on commit).
    /// </summary>
    public static string FormatDigitsAsTimeMask(string? rawInput)
    {
        if (string.IsNullOrEmpty(rawInput))
        {
            return string.Empty;
        }

        var digits = new char[4];
        int count = 0;
        foreach (char c in rawInput)
        {
            if (char.IsAsciiDigit(c) && count < 4)
            {
                digits[count++] = c;
            }
        }

        return count switch
        {
            0 => string.Empty,
            <= 2 => new string(digits, 0, count),
            _ => $"{new string(digits, 0, 2)}:{new string(digits, 2, count - 2)}"
        };
    }

    /// <summary>
    /// Commits a typed HH:mm (or partial digit) string into a valid clamped HH:mm time, or fallback if empty.
    /// </summary>
    public static string CommitTypedTime(string? rawInput, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return fallback;
        }

        if (TryParseTime(rawInput, out var exact))
        {
            return FormatTime(exact);
        }

        var digits = new string(rawInput.Where(char.IsAsciiDigit).Take(4).ToArray());
        if (digits.Length == 0)
        {
            return fallback;
        }

        int hours;
        int minutes;
        if (digits.Length <= 2)
        {
            hours = int.Parse(digits);
            minutes = 0;
        }
        else if (digits.Length == 3)
        {
            hours = int.Parse(digits[..1]);
            minutes = int.Parse(digits[1..3]);
        }
        else
        {
            hours = int.Parse(digits[..2]);
            minutes = int.Parse(digits[2..4]);
        }

        hours = Math.Clamp(hours, 0, 23);
        minutes = Math.Clamp(minutes, 0, 59);
        return $"{hours:00}:{minutes:00}";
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
