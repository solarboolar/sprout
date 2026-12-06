using Sprout.Core.History;
using Sprout.Core.Moods;

namespace Sprout.Core.Report;

/// <summary>A stretch of recorded minutes in a row that all had the same mood.</summary>
/// <param name="End">The end of the last minute: not part of the run.</param>
public sealed record MoodRun(DateTimeOffset Start, DateTimeOffset End, Mood Mood)
{
    public TimeSpan Duration => End - Start;
}

/// <summary>One calendar day of the timeline, midnight to midnight in the user's time zone.</summary>
/// <param name="Runs">Oldest first. Time between runs was not recorded: the PC slept or Sprout wasn't running.</param>
public sealed record DayTimeline(DateOnly Day, DateTimeOffset Start, DateTimeOffset End, IReadOnlyList<MoodRun> Runs)
{
    /// <summary>All the recorded time this day, in every mood.</summary>
    public TimeSpan Watched => Runs.Aggregate(TimeSpan.Zero, (sum, run) => sum + run.Duration);

    public TimeSpan TimeIn(Mood mood) =>
        Runs.Where(run => run.Mood == mood).Aggregate(TimeSpan.Zero, (sum, run) => sum + run.Duration);
}

/// <summary>
/// Turns minutes of history into what the report's timeline draws: runs of one mood, day by
/// day. Exact: nothing is rounded into slots, so a five-minute problem is five minutes wide.
/// Pure and stateless.
/// </summary>
public static class MoodTimeline
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Merges minutes that follow each other and share a mood. <paramref name="samples"/> may be
    /// in any order; a minute recorded twice counts once (the first one given wins).
    /// </summary>
    public static IReadOnlyList<MoodRun> Runs(IEnumerable<MinuteSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var runs = new List<MoodRun>();
        DateTimeOffset? start = null;
        var end = default(DateTimeOffset);
        var mood = Mood.Thriving;
        foreach (var sample in samples.OrderBy(sample => sample.Minute))
        {
            if (start is not null && sample.Minute < end)
            {
                continue; // the same minute again
            }

            if (start is not null && sample.Minute == end && sample.Mood == mood)
            {
                end += Minute;
                continue;
            }

            if (start is { } began)
            {
                runs.Add(new MoodRun(began, end, mood));
            }

            start = sample.Minute;
            end = sample.Minute + Minute;
            mood = sample.Mood;
        }

        if (start is { } last)
        {
            runs.Add(new MoodRun(last, end, mood));
        }

        return runs;
    }

    /// <summary>
    /// The last <paramref name="days"/> calendar days ending with the day of <paramref name="now"/>,
    /// oldest first. Days with nothing recorded are still there, with no runs.
    /// </summary>
    /// <param name="zone">Decides where a day starts. Defaults to this PC's time zone.</param>
    public static IReadOnlyList<DayTimeline> Days(
        IEnumerable<MinuteSample> samples,
        DateTimeOffset now,
        int days,
        TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
        zone ??= TimeZoneInfo.Local;

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var runs = Runs(samples);
        var result = new List<DayTimeline>(days);
        for (var back = days - 1; back >= 0; back--)
        {
            var day = today.AddDays(-back);
            var start = StartOf(day, zone);
            var end = StartOf(day.AddDays(1), zone);
            result.Add(new DayTimeline(day, start, end, Clip(runs, start, end)));
        }

        return result;
    }

    /// <summary>The recorded time in each mood, over all of <paramref name="days"/>. Moods with no time are left out.</summary>
    public static IReadOnlyDictionary<Mood, TimeSpan> Totals(IEnumerable<DayTimeline> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        var totals = new Dictionary<Mood, TimeSpan>();
        foreach (var run in days.SelectMany(day => day.Runs))
        {
            totals[run.Mood] = totals.GetValueOrDefault(run.Mood) + run.Duration;
        }

        return totals;
    }

    /// <summary>Midnight at the start of <paramref name="day"/> in <paramref name="zone"/>.</summary>
    public static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        // A few time zones move their clocks at midnight, so that 00:00 doesn't exist that day.
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30);
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    /// <summary>The parts of <paramref name="runs"/> that fall inside one day. A run over midnight is cut in two.</summary>
    private static List<MoodRun> Clip(IReadOnlyList<MoodRun> runs, DateTimeOffset start, DateTimeOffset end)
    {
        var inside = new List<MoodRun>();
        foreach (var run in runs)
        {
            if (run.End <= start || run.Start >= end)
            {
                continue;
            }

            var from = run.Start < start ? start : run.Start;
            var to = run.End > end ? end : run.End;
            inside.Add(new MoodRun(from.ToOffset(start.Offset), to.ToOffset(start.Offset), run.Mood));
        }

        return inside;
    }
}
