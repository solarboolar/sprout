using Sprout.Core.Moods;
using Sprout.Core.Settings;
using Sprout.Core.Signals;

namespace Sprout.Core.Nudges;

/// <summary>
/// Decides when a mood is worth a notification (plan/docs/PLAN.md, Part 5). Feed it every
/// reading, in time order; it answers "send this now" or why not.
/// <list type="bullet">
/// <item>A mood must have been showing for a while (<see cref="NudgeOptions.ShowsFor"/>).</item>
/// <item>One problem (one mood) nudges at most once per
/// <see cref="NudgeSettings.MinimumGapPerProblem"/>; reminders about a problem that stays get
/// further apart each time, unless the user chose another <see cref="ReminderPace"/>.</item>
/// <item>"Not today" silences that problem until midnight.</item>
/// <item>Paused or quiet time (call, full screen, presenting, Do Not Disturb): the nudge is
/// held, and goes out afterwards only if the problem is still there.</item>
/// </list>
/// It only decides. Nothing here shows anything or runs a fix. Not thread-safe.
/// </summary>
public sealed class NudgePlanner
{
    private static readonly Mood[] ProblemMoods = [Mood.Wilted, Mood.Scorched, Mood.Drowsy, Mood.RootBound];

    private readonly NudgeOptions _options;
    private readonly TimeZoneInfo _zone;
    private string _plantName;
    private readonly Dictionary<Mood, Track> _tracks = [];

    private DateTimeOffset? _lastReading;
    private DateTimeOffset? _quietSeenAt;

    /// <param name="plantName">Used in the nudge's title.</param>
    /// <param name="zone">Decides when midnight is for "Not today". Defaults to this PC's time zone.</param>
    public NudgePlanner(string plantName = "Sprout", NudgeOptions? options = null, TimeZoneInfo? zone = null)
    {
        _plantName = string.IsNullOrWhiteSpace(plantName) ? "Sprout" : plantName;
        _options = options ?? new NudgeOptions();
        _zone = zone ?? TimeZoneInfo.Local;
        foreach (var mood in ProblemMoods)
        {
            _tracks[mood] = new Track();
        }
    }

    /// <summary>The name in a nudge's title. The plant can be renamed while Sprout runs.</summary>
    public string PlantName
    {
        get => _plantName;
        set => _plantName = string.IsNullOrWhiteSpace(value) ? "Sprout" : value;
    }

    /// <summary>
    /// Takes one reading. When the answer is a nudge, it counts as sent from this moment:
    /// the next one about the same problem waits out the gap.
    /// </summary>
    public NudgeDecision Decide(MoodResult result, QuietState quiet, NudgeSettings settings, NudgeContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(quiet);
        ArgumentNullException.ThrowIfNull(settings);
        context ??= new NudgeContext();

        var now = result.At;
        NoteTime(now);

        var quietNow = settings.QuietDuringCallsAndFullScreen && quiet.IsQuiet;
        if (quietNow)
        {
            _quietSeenAt = now;
        }

        // A mood that is no longer showing has ended: its next appearance is a new episode.
        foreach (var (mood, other) in _tracks)
        {
            if (mood != result.Mood)
            {
                other.ShownSince = null;
                other.NudgesThisEpisode = 0;
            }
        }

        if (!_tracks.TryGetValue(result.Mood, out var track))
        {
            return NudgeDecision.Wait(NudgeHold.NoProblem);
        }

        track.ShownSince ??= now;

        if (!settings.Enabled)
        {
            return NudgeDecision.Wait(NudgeHold.Disabled);
        }

        if (track.SnoozedUntil is { } until)
        {
            if (now < until)
            {
                return NudgeDecision.Wait(NudgeHold.Snoozed);
            }

            track.SnoozedUntil = null;
        }

        if (now - track.ShownSince.Value < _options.ShowsFor)
        {
            return NudgeDecision.Wait(NudgeHold.TooSoon);
        }

        if (settings.Reminders == ReminderPace.Once && track.NudgesThisEpisode >= 1)
        {
            // The user asked for one nudge per problem: this one has had its say until it goes away.
            return NudgeDecision.Wait(NudgeHold.RateLimited);
        }

        if (track.LastNudgeAt is { } last && now - last < GapAfter(track.NudgesThisEpisode, settings))
        {
            return NudgeDecision.Wait(NudgeHold.RateLimited);
        }

        if (Interruption(quietNow, context, now) is var hold and not NudgeHold.None)
        {
            return NudgeDecision.Wait(hold);
        }

        if (context.UserIsLooking)
        {
            return NudgeDecision.Wait(NudgeHold.UserIsLooking);
        }

        track.LastNudgeAt = now;
        track.NudgesThisEpisode++;
        return new NudgeDecision(NudgeHold.None, NudgeText.For(result, _plantName));
    }

    /// <summary>
    /// Whether anything other than a problem's own timing forbids interrupting the user now:
    /// paused, quiet time, or quiet time that only just ended. Used for the nightly recap.
    /// Counts as a reading for the quiet-time clock.
    /// </summary>
    public NudgeHold InterruptionHold(DateTimeOffset now, QuietState quiet, NudgeSettings settings, NudgeContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(quiet);
        ArgumentNullException.ThrowIfNull(settings);

        var quietNow = settings.QuietDuringCallsAndFullScreen && quiet.IsQuiet;
        if (quietNow)
        {
            _quietSeenAt = now;
        }

        return Interruption(quietNow, context ?? new NudgeContext(), now);
    }

    /// <summary>"Not today": nothing more about this problem until the next local midnight.</summary>
    public void NotToday(Mood mood, DateTimeOffset now)
    {
        if (_tracks.TryGetValue(mood, out var track))
        {
            track.SnoozedUntil = NextMidnight(now);
        }
    }

    /// <summary>
    /// The user has just dealt with this problem some other way (looked at it in the flyout,
    /// pressed "Not now" there, answered the confirm dialog). It counts like a nudge they saw:
    /// the next one waits out the gap.
    /// </summary>
    public void Acknowledge(Mood mood, DateTimeOffset now)
    {
        if (_tracks.TryGetValue(mood, out var track))
        {
            track.LastNudgeAt = now;
            track.NudgesThisEpisode = Math.Max(1, track.NudgesThisEpisode);
        }
    }

    /// <summary>Until when this problem is silenced by "Not today", or null.</summary>
    public DateTimeOffset? SnoozedUntil(Mood mood, DateTimeOffset now) =>
        _tracks.TryGetValue(mood, out var track) && track.SnoozedUntil is { } until && now < until ? until : null;

    /// <summary>The wait after the n-th nudge of one unbroken problem: the gap, then longer each time.</summary>
    private TimeSpan GapAfter(int nudgesThisEpisode, NudgeSettings settings)
    {
        var minimumGap = settings.MinimumGapPerProblem;
        if (minimumGap < TimeSpan.Zero)
        {
            minimumGap = TimeSpan.Zero;
        }

        // "Steady" is the user's choice to be reminded at the same pace every time.
        var backoff = settings.Reminders == ReminderPace.Steady ? 1 : _options.ReminderBackoff;
        if (nudgesThisEpisode <= 1 || backoff <= 1)
        {
            return minimumGap;
        }

        var factor = Math.Pow(backoff, nudgesThisEpisode - 1);
        var longest = _options.LongestReminderGap > minimumGap ? _options.LongestReminderGap : minimumGap;
        var wanted = minimumGap.TotalSeconds * factor;
        return wanted >= longest.TotalSeconds ? longest : TimeSpan.FromSeconds(wanted);
    }

    private NudgeHold Interruption(bool quietNow, NudgeContext context, DateTimeOffset now)
    {
        if (context.Paused)
        {
            return NudgeHold.Paused;
        }

        if (quietNow)
        {
            return NudgeHold.Quiet;
        }

        if (_quietSeenAt is { } seen && now >= seen && now - seen < _options.SettleAfterQuiet)
        {
            return NudgeHold.QuietJustEnded;
        }

        return NudgeHold.None;
    }

    /// <summary>
    /// After sleep, or when the clock went backwards, "has been showing for a minute" can't be
    /// trusted, so every problem starts its wait again. What the user said (Not today) and when
    /// they were last nudged still stand.
    /// </summary>
    private void NoteTime(DateTimeOffset now)
    {
        if (_lastReading is { } last && (now < last || now - last > _options.MaxSampleGap))
        {
            foreach (var track in _tracks.Values)
            {
                track.ShownSince = null;
            }

            _quietSeenAt = null;
        }

        _lastReading = now;
    }

    private DateTimeOffset NextMidnight(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, _zone);
        var nextDay = DateTime.SpecifyKind(local.Date.AddDays(1), DateTimeKind.Unspecified);

        // Where clocks change at midnight that hour may not exist; the first valid moment after it will do.
        while (_zone.IsInvalidTime(nextDay))
        {
            nextDay = nextDay.AddMinutes(30);
        }

        return new DateTimeOffset(nextDay, _zone.GetUtcOffset(nextDay));
    }

    private sealed class Track
    {
        /// <summary>Since when this mood has been showing without a break, or null when it isn't.</summary>
        public DateTimeOffset? ShownSince { get; set; }

        public DateTimeOffset? LastNudgeAt { get; set; }

        /// <summary>Nudges (and acknowledgements) since this mood last started showing.</summary>
        public int NudgesThisEpisode { get; set; }

        public DateTimeOffset? SnoozedUntil { get; set; }
    }
}
