using System.Globalization;
using Sprout.Core.Moods;

namespace Sprout.Core.Report;

/// <summary>
/// Wording for the report's numbers. Always invariant culture, like the mood engine's own
/// lines, so the same history reads the same on every PC (and in tests).
/// </summary>
public static class ReportText
{
    private const double Mb = 1024d * 1024d;

    /// <summary>"under 1 MB", "512 MB", "6.5 GB", "3.9 TB".</summary>
    public static string Bytes(long bytes) => bytes < Mb ? "under 1 MB" : MoodText.Bytes(bytes);

    /// <summary>"4%", "12.5%". Small values keep one decimal; nothing is shown as a bare "0%" unless it is.</summary>
    public static string Percent(double value) =>
        MoodText.Number(Math.Max(0, value), value is > 0 and < 10 ? "0.#" : "0") + "%";

    /// <summary>
    /// A length of time for a table: "under a minute", "25 min", "3 h 10 min", "2 d 4 h".
    /// Rounded down, with the two biggest units only.
    /// </summary>
    public static string Span(TimeSpan time)
    {
        if (time < TimeSpan.FromMinutes(1))
        {
            return "under a minute";
        }

        var days = (long)Math.Floor(time.TotalDays);
        if (days > 0)
        {
            return time.Hours > 0 ? $"{Number(days)} d {Number(time.Hours)} h" : $"{Number(days)} d";
        }

        var hours = (long)Math.Floor(time.TotalHours);
        if (hours > 0)
        {
            return time.Minutes > 0 ? $"{Number(hours)} h {Number(time.Minutes)} min" : $"{Number(hours)} h";
        }

        return $"{Number(time.Minutes)} min";
    }

    /// <summary>The mood's name as the user reads it everywhere else.</summary>
    public static string Label(Mood mood) => mood switch
    {
        Mood.Thriving => "Thriving",
        Mood.Wilted => "Wilted",
        Mood.Scorched => "Scorched",
        Mood.Drowsy => "Drowsy",
        Mood.RootBound => "Root-bound",
        _ => mood.ToString(),
    };

    /// <summary>"1 app", "3 apps".</summary>
    public static string Count(long count, string unit) => Number(count) + " " + unit + (count == 1 ? string.Empty : "s");

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
