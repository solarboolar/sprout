using System.Globalization;

namespace Sprout.Core.Moods;

/// <summary>
/// Number formatting for the engine's user-facing lines. Always invariant culture,
/// so the same readings give the same text on every PC (and in tests).
/// </summary>
internal static class MoodText
{
    private const double Kb = 1024;
    private const double Mb = Kb * 1024;
    private const double Gb = Mb * 1024;
    private const double Tb = Gb * 1024;

    /// <summary>"6.3%", "96%".</summary>
    public static string Percent(double value) => Number(value, "0.#") + "%";

    /// <summary>"512 MB", "6.5 GB", "500 GB", "3.9 TB".</summary>
    public static string Bytes(long bytes)
    {
        double value = Math.Max(0, bytes);
        if (value >= Tb)
        {
            return Number(value / Tb, "0.#") + " TB";
        }

        if (value >= 100 * Gb)
        {
            return Number(value / Gb, "0") + " GB";
        }

        if (value >= Gb)
        {
            return Number(value / Gb, "0.#") + " GB";
        }

        return Number(value / Mb, "0") + " MB";
    }

    public static string Number(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>Exact duration for quoting a threshold: "2 minutes", "1 minute 30 seconds".</summary>
    public static string Duration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }

        var parts = new List<string>(3);
        var hours = (long)Math.Floor(duration.TotalHours);
        if (hours > 0)
        {
            parts.Add(Count(hours, "hour"));
        }

        if (duration.Minutes > 0)
        {
            parts.Add(Count(duration.Minutes, "minute"));
        }

        if (duration.Seconds > 0 || parts.Count == 0)
        {
            parts.Add(Count(duration.Seconds, "second"));
        }

        return string.Join(' ', parts);
    }

    /// <summary>Rounded-down duration for "how long so far": "45 seconds", "7 minutes", "3 hours".</summary>
    public static string Elapsed(TimeSpan elapsed)
    {
        if (elapsed >= TimeSpan.FromHours(1))
        {
            return Count((long)Math.Floor(elapsed.TotalHours), "hour");
        }

        if (elapsed >= TimeSpan.FromMinutes(1))
        {
            return Count(elapsed.Minutes, "minute");
        }

        return Count(Math.Max(0, elapsed.Seconds), "second");
    }

    /// <summary>" for 2 minutes", or nothing when there is no wait.</summary>
    public static string For(TimeSpan sustain) => sustain > TimeSpan.Zero ? " for " + Duration(sustain) : string.Empty;

    private static string Count(long count, string unit) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + unit + (count == 1 ? string.Empty : "s");
}
