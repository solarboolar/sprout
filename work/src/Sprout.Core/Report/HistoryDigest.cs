using Sprout.Core.History;

namespace Sprout.Core.Report;

/// <summary>
/// Everything the report works out from a week of history, in one go: the timeline, who
/// caused trouble, which apps keep growing, and the fixes that were run. Building it reads
/// thousands of minutes, so it is done once, off the UI thread, and then only shown.
/// </summary>
/// <param name="Now">The moment the digest describes. Today is the day of this moment.</param>
/// <param name="Days">The last seven days, oldest first; the last one is today.</param>
/// <param name="Actions">Fixes that ran this week, newest first.</param>
public sealed record HistoryDigest(
    DateTimeOffset Now,
    IReadOnlyList<DayTimeline> Days,
    TroubleReport TroubleToday,
    TroubleReport TroubleWeek,
    IReadOnlyList<LeakSuspect> Leaks,
    IReadOnlyList<ActionLogEntry> Actions)
{
    /// <summary>How far back the report looks. The history store keeps the same seven days.</summary>
    public const int DaysShown = 7;

    public DayTimeline Today => Days[^1];

    /// <summary>True when nothing at all was recorded in the seven days.</summary>
    public bool IsEmpty => Days.All(day => day.Runs.Count == 0);

    /// <summary>The first moment the report looks at: midnight, six days before today.</summary>
    public static DateTimeOffset StartOfWeek(DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        return MoodTimeline.StartOf(today.AddDays(1 - DaysShown), zone);
    }

    /// <param name="week">The minutes since <see cref="StartOfWeek"/>, in any order. Older ones are ignored.</param>
    /// <param name="zone">Decides where a day starts. Defaults to this PC's time zone.</param>
    /// <param name="leakDetector">Defaults to <see cref="LeakDetector"/> with the plan's limits.</param>
    public static HistoryDigest From(
        IReadOnlyList<MinuteSample> week,
        IReadOnlyList<ActionLogEntry> actions,
        DateTimeOffset now,
        TimeZoneInfo? zone = null,
        ILeakDetector? leakDetector = null)
    {
        ArgumentNullException.ThrowIfNull(week);
        ArgumentNullException.ThrowIfNull(actions);
        zone ??= TimeZoneInfo.Local;

        var days = MoodTimeline.Days(week, now, DaysShown, zone);
        var weekStart = days[0].Start;
        var todayStart = days[^1].Start;
        var inWeek = week.Where(sample => sample.Minute >= weekStart).ToArray();

        return new HistoryDigest(
            now,
            days,
            TroubleRanking.Rank(inWeek.Where(sample => sample.Minute >= todayStart)),
            TroubleRanking.Rank(inWeek),
            (leakDetector ?? new LeakDetector()).Detect(inWeek),
            [.. actions.Where(action => action.At >= weekStart).OrderByDescending(action => action.At)]);
    }
}
