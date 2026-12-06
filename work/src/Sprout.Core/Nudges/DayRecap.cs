using System.Globalization;
using Sprout.Core.Moods;

namespace Sprout.Core.Nudges;

/// <summary>
/// Adds up today's moods as the readings come in, for the nightly recap. Kept in memory
/// only: it knows the day since Sprout started (or since midnight), nothing older.
/// Not thread-safe.
/// </summary>
public sealed class DayTally
{
    /// <summary>A gap between readings longer than this is sleep, not time spent in a mood.</summary>
    private static readonly TimeSpan MaxSampleGap = TimeSpan.FromMinutes(2);

    private readonly TimeZoneInfo _zone;
    private readonly Dictionary<Mood, TimeSpan> _time = [];
    private readonly Dictionary<(Mood Mood, string Culprit), TimeSpan> _culprits = [];
    private DateTimeOffset? _last;
    private DateOnly? _day;

    /// <param name="zone">Decides when a day starts. Defaults to this PC's time zone.</param>
    public DayTally(TimeZoneInfo? zone = null) => _zone = zone ?? TimeZoneInfo.Local;

    /// <summary>How many fixes were carried out today.</summary>
    public int FixesDone { get; private set; }

    /// <summary>All the time counted today, in every mood.</summary>
    public TimeSpan Watched => _time.Values.Aggregate(TimeSpan.Zero, (sum, t) => sum + t);

    /// <summary>Counts the time since the previous reading towards this reading's mood.</summary>
    public void Add(MoodResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var now = result.At;
        StartNewDayIfNeeded(now);

        if (_last is { } last && now > last && now - last <= MaxSampleGap)
        {
            var elapsed = now - last;
            _time[result.Mood] = TimeIn(result.Mood) + elapsed;
            if (result.Culprit is { } culprit && !string.IsNullOrWhiteSpace(culprit.DisplayName))
            {
                var key = (result.Mood, culprit.DisplayName);
                _culprits[key] = _culprits.GetValueOrDefault(key) + elapsed;
            }
        }

        _last = now;
    }

    /// <summary>A confirmed fix did its job.</summary>
    public void AddFix(DateTimeOffset now)
    {
        StartNewDayIfNeeded(now);
        FixesDone++;
    }

    public TimeSpan TimeIn(Mood mood) => _time.GetValueOrDefault(mood);

    /// <summary>The app blamed for the longest part of this mood today, or null.</summary>
    public string? MainCulprit(Mood mood) => _culprits
        .Where(entry => entry.Key.Mood == mood)
        .OrderByDescending(entry => entry.Value)
        .Select(entry => entry.Key.Culprit)
        .FirstOrDefault();

    private void StartNewDayIfNeeded(DateTimeOffset now)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _zone).DateTime);
        if (_day == day)
        {
            return;
        }

        _day = day;
        _time.Clear();
        _culprits.Clear();
        FixesDone = 0;
    }
}

/// <summary>The optional nightly recap: when it is due, and what it says.</summary>
public sealed class RecapPlanner
{
    /// <summary>The recap goes out at its time or up to this long after (held for quiet time, say). Later than that it is skipped.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(2);

    /// <summary>With less than this watched today there is nothing worth telling.</summary>
    public static readonly TimeSpan WorthTelling = TimeSpan.FromMinutes(10);

    private readonly TimeZoneInfo _zone;
    private DateOnly? _sentFor;

    /// <param name="zone">The time zone the recap time is in. Defaults to this PC's time zone.</param>
    public RecapPlanner(TimeZoneInfo? zone = null) => _zone = zone ?? TimeZoneInfo.Local;

    /// <summary>True when today's recap should go out now. Null <paramref name="recapAt"/> means the recap is off.</summary>
    public bool IsDue(DateTimeOffset now, TimeOnly? recapAt, DayTally tally)
    {
        ArgumentNullException.ThrowIfNull(tally);
        if (recapAt is not { } at)
        {
            return false;
        }

        var local = TimeZoneInfo.ConvertTime(now, _zone).DateTime;
        if (_sentFor == DateOnly.FromDateTime(local))
        {
            return false;
        }

        // Counted within the day, so a recap set for late evening never spills into tomorrow.
        var late = local.TimeOfDay - at.ToTimeSpan();
        return late >= TimeSpan.Zero && late < Window && tally.Watched >= WorthTelling;
    }

    /// <summary>Today's recap went out (or was passed over): don't offer it again today.</summary>
    public void MarkSent(DateTimeOffset now) =>
        _sentFor = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _zone).DateTime);

    public static string Title(string plantName) => $"{plantName}'s day";

    /// <summary>
    /// The day in a line or two: "Thriving for 6 hours 40 minutes. Wilted for 25 minutes,
    /// mostly BigBrowser. You fixed 1 thing."
    /// </summary>
    public static string Line(DayTally tally)
    {
        ArgumentNullException.ThrowIfNull(tally);
        var troubles = Enum.GetValues<Mood>()
            .Where(mood => mood != Mood.Thriving && tally.TimeIn(mood) >= TimeSpan.FromMinutes(1))
            .OrderByDescending(tally.TimeIn)
            .ToList();

        var parts = new List<string>();
        if (troubles.Count == 0)
        {
            parts.Add($"Thriving the whole time: {Duration(tally.Watched)} without a problem.");
        }
        else
        {
            var thriving = tally.TimeIn(Mood.Thriving);
            if (thriving >= TimeSpan.FromMinutes(1))
            {
                parts.Add($"Thriving for {Duration(thriving)}.");
            }

            foreach (var mood in troubles)
            {
                var culprit = tally.MainCulprit(mood);
                parts.Add($"{Label(mood)} for {Duration(tally.TimeIn(mood))}" + (culprit is null ? "." : $", mostly {culprit}."));
            }
        }

        if (tally.FixesDone > 0)
        {
            parts.Add(tally.FixesDone == 1 ? "You fixed 1 thing." : $"You fixed {tally.FixesDone.ToString(CultureInfo.InvariantCulture)} things.");
        }

        return string.Join(' ', parts);
    }

    private static string Label(Mood mood) => mood switch
    {
        Mood.Wilted => "Wilted",
        Mood.Scorched => "Scorched",
        Mood.Drowsy => "Drowsy",
        Mood.RootBound => "Root-bound",
        _ => "Thriving",
    };

    /// <summary>"25 minutes", "6 hours 40 minutes", "1 hour". Whole minutes, rounded down.</summary>
    private static string Duration(TimeSpan duration)
    {
        var hours = (long)Math.Floor(duration.TotalHours);
        var minutes = duration.Minutes;
        if (hours == 0)
        {
            return minutes < 1 ? "under a minute" : Count(minutes, "minute");
        }

        return minutes == 0 ? Count(hours, "hour") : $"{Count(hours, "hour")} {Count(minutes, "minute")}";
    }

    private static string Count(long count, string unit) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + unit + (count == 1 ? string.Empty : "s");
}
