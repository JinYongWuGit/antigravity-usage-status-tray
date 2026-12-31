using System.Globalization;

namespace AntigravityUsageTray;

/// <summary>Text formatting shared by the tray icon, tooltip and card.</summary>
public static class UsageFormat
{
    /// <summary>A 0..1 fraction as a percentage without the sign: "57", or "56.9" with a decimal.</summary>
    public static string Percent(double fraction, bool withDecimal = false)
    {
        var percent = Math.Max(0, Math.Min(1, fraction)) * 100;

        // Three digits plus a decimal would not fit the tray icon, and "100.0" says nothing "100" doesn't.
        return withDecimal && percent < 99.95
            ? percent.ToString("0.0", CultureInfo.InvariantCulture)
            : Math.Round(percent, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
    }

    /// <summary>The two largest units of a duration: "6d 21h", "3h 12m", "45m", or "under 1m".</summary>
    public static string Duration(TimeSpan duration)
    {
        if (duration < TimeSpan.FromMinutes(1))
        {
            return "under 1m";
        }

        if (duration.TotalDays >= 1)
        {
            return $"{(int)duration.TotalDays}d {duration.Hours}h";
        }

        return duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours}h {duration.Minutes}m"
            : $"{duration.Minutes}m";
    }

    /// <summary>"resets in 6d 21h", or "has reset" once the window is over; null when no reset time is known.</summary>
    public static string? ResetCountdown(DateTimeOffset? resetsAt, DateTimeOffset now)
    {
        if (resetsAt is not DateTimeOffset reset)
        {
            return null;
        }

        return reset <= now ? "has reset" : $"resets in {Duration(reset - now)}";
    }

    /// <summary>A moment in the user's time zone: "Thu, Jan 7 at 08:31".</summary>
    public static string LocalMoment(DateTimeOffset moment, TimeZoneInfo? zone = null) =>
        TimeZoneInfo.ConvertTime(moment, zone ?? TimeZoneInfo.Local)
            .ToString("ddd, MMM d 'at' HH:mm", CultureInfo.InvariantCulture);
}
