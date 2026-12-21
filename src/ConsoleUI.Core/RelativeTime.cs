using System.Globalization;

namespace ConsoleUI.Core;

public static class RelativeTime
{
    /// <summary>"Played 2 hours ago", "Opened yesterday"... Both times in UTC; a clock set back counts as "just now".</summary>
    public static string Ago(DateTime thenUtc, DateTime nowUtc, string verb)
    {
        var span = nowUtc - thenUtc;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        static string Plural(int n, string unit) => n == 1 ? $"1 {unit} ago" : $"{n} {unit}s ago";

        if (span < TimeSpan.FromMinutes(1)) return $"{verb} just now";
        if (span < TimeSpan.FromHours(1)) return $"{verb} {Plural((int)span.TotalMinutes, "minute")}";
        if (span < TimeSpan.FromDays(1)) return $"{verb} {Plural((int)span.TotalHours, "hour")}";
        if (span < TimeSpan.FromDays(7)) return $"{verb} {Plural((int)span.TotalDays, "day")}";
        if (span < TimeSpan.FromDays(28)) return $"{verb} {Plural((int)(span.TotalDays / 7), "week")}";
        return $"{verb} on {thenUtc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
    }
}
