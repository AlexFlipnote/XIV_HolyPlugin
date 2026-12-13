using System;
using System.Globalization;

namespace HoliestFluffiness;

// Number, size and time formatting for UI text
internal static class TextFormat
{
    private static readonly string[] ShortenNumberSuffixes = ["", "K", "M", "B", "T"];

    // 100000 -> "100K", 1200000 -> "1.2M"; a trailing ".0" is dropped
    internal static string ShortenNumber(long num)
    {
        var sign = num < 0 ? "-" : "";
        double value = Math.Abs(num);
        var    tier  = 0;

        while (value >= 1000 && tier < ShortenNumberSuffixes.Length - 1)
        {
            value /= 1000;
            tier++;
        }

        if (tier == 0) return num.ToString("N0");

        value = Math.Round(value, 1, MidpointRounding.AwayFromZero);
        if (value >= 1000 && tier < ShortenNumberSuffixes.Length - 1)
        {
            value = Math.Round(value / 1000, 1, MidpointRounding.AwayFromZero);
            tier++;
        }

        var formatted = value % 1 == 0 ? $"{(long)value}" : $"{value:0.0}";
        return $"{sign}{formatted}{ShortenNumberSuffixes[tier]}";
    }

    // Full digits, or ShortenNumber when the user turned short numbers on
    internal static string Number(long num, bool shorten) =>
        shorten ? ShortenNumber(num) : num.ToString("N0", CultureInfo.InvariantCulture);

    private static readonly string[] ByteUnits = ["B", "KB", "MB", "GB", "TB"];

    // 1536 -> "1.5 KB"; plain bytes have no decimal
    internal static string Bytes(long bytes)
    {
        double v = bytes;
        var i = 0;
        while (Math.Abs(v) >= 1024 && i < ByteUnits.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{v:F0} {ByteUnits[i]}" : $"{v:F1} {ByteUnits[i]}";
    }

    // Track position style: "3:07", or "1:02:07" past an hour
    internal static string Clock(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    // "just now", "5m ago", "3h ago", "2d ago"
    internal static string Ago(TimeSpan span) =>
          span.TotalMinutes < 1 ? "just now"
        : span.TotalHours   < 1 ? $"{(int)span.TotalMinutes}m ago"
        : span.TotalDays    < 1 ? $"{(int)span.TotalHours}h ago"
        : $"{(int)span.TotalDays}d ago";

    // Whole calendar-free days since a UTC time, never negative
    internal static int DaysSince(DateTime utc) => Math.Max(0, (int)Math.Floor((DateTime.UtcNow - utc).TotalDays));

    // "1 day", "3 days"
    internal static string Plural(int count, string unit) => count == 1 ? $"1 {unit}" : $"{count} {unit}s";
}
