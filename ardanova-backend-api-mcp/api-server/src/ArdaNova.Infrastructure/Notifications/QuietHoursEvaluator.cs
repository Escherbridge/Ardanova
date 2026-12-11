namespace ArdaNova.Infrastructure.Notifications;

using System.Globalization;

/// <summary>Evaluates notification quiet-hour windows across IANA/Windows time zones.</summary>
public static class QuietHoursEvaluator
{
    /// <summary>
    /// Returns <c>true</c> if <paramref name="utcNow"/> falls within the half-open interval
    /// <c>[quietStart, quietEnd)</c> evaluated in <paramref name="timezone"/>.
    /// </summary>
    public static bool IsWithinQuietHours(
        string? quietStart,
        string? quietEnd,
        string? timezone,
        DateTimeOffset utcNow)
    {
        if (!TryParseHourMinute(quietStart, out var start)
            || !TryParseHourMinute(quietEnd, out var end)
            || start == end)
        {
            return false;
        }

        var tz = ResolveTimeZone(timezone);
        var localNow = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);

        if (start < end)
            return localNow >= start && localNow < end;

        // Overnight window wrapping past midnight (e.g. 22:00 .. 07:00)
        return localNow >= start || localNow < end;
    }

    private static bool TryParseHourMinute(string? value, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return TimeOnly.TryParseExact(
            value.Trim(),
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out time);
    }

    private static TimeZoneInfo ResolveTimeZone(string? timezone)
    {
        if (string.IsNullOrWhiteSpace(timezone))
            return TimeZoneInfo.Utc;

        var trimmed = timezone.Trim();
        if (TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out var resolved))
            return resolved;

        return TimeZoneInfo.Utc;
    }
}
