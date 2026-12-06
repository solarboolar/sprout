using Sprout.Core.Actions;
using Sprout.Core.Moods;
using Sprout.Core.Nudges;
using Sprout.Core.Settings;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Nudges;

/// <summary>
/// When a mood becomes a notification (plan/docs/PLAN.md, Part 5). Readings come every
/// 5 seconds on a fake clock, like the real sampler; the moods are the simulated scenarios.
/// </summary>
public class NudgePlannerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Gap = new NudgeSettings().MinimumGapPerProblem;

    private readonly FakeClock _clock = new(Start);
    private readonly NudgePlanner _planner = new("Sprout", zone: TimeZoneInfo.Utc);

    private NudgeSettings _settings = new();
    private NudgeContext _context = new();
    private QuietState _quiet = QuietState.Calm(default);
    private Mood _mood = Mood.Thriving;

    [Fact]
    public void A_thriving_pc_never_nudges()
    {
        var decisions = Run(TimeSpan.FromHours(3));

        Assert.All(decisions, d => Assert.Equal(NudgeHold.NoProblem, d.Hold));
    }

    [Theory]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    [InlineData(Mood.RootBound)]
    public void A_mood_nudges_once_it_has_been_showing_for_a_minute(Mood mood)
    {
        _mood = mood;
        var began = _clock.Now + Tick; // the first reading that shows the mood

        var nudge = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.Equal(mood, nudge.Mood);
        Assert.Equal(began + new NudgeOptions().ShowsFor, nudge.At);
    }

    [Fact]
    public void A_mood_that_clears_up_within_the_minute_never_nudges()
    {
        _mood = Mood.Scorched;
        var early = Run(TimeSpan.FromSeconds(55));
        _mood = Mood.Thriving;
        var after = Run(TimeSpan.FromMinutes(10));

        Assert.All(early, d => Assert.Equal(NudgeHold.TooSoon, d.Hold));
        Assert.DoesNotContain(after, d => d.Send);
    }

    [Fact]
    public void The_nudge_says_what_is_wrong_and_that_fix_it_asks_first()
    {
        _mood = Mood.Wilted;

        var nudge = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.Equal("Sprout is wilting", nudge.Title);
        Assert.Equal("Memory is nearly full. BigBrowser is using the most.", nudge.Body);
        var fix = Assert.IsType<RestartAppFix>(nudge.Fix);
        Assert.Equal(Scenarios.Browser, fix.App);
        Assert.Equal("Fix it asks you first.", nudge.FixHint);
        Assert.Equal("nudge-wilted", nudge.Tag);
    }

    [Fact]
    public void The_line_about_fix_it_fits_on_one_line_whatever_the_app_is_called()
    {
        // Windows cuts a notification off after four lines, so this line never grows with the app's name.
        Assert.True(NudgeText.AsksFirst.Length <= 30);
        Assert.StartsWith(NudgeText.FixButton, NudgeText.AsksFirst);
    }

    [Fact]
    public void A_problem_with_no_fix_to_offer_nudges_without_one()
    {
        _mood = Mood.RootBound;

        var nudge = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.Equal("Sprout is root-bound", nudge.Title);
        Assert.Null(nudge.Fix);
        Assert.Null(nudge.FixHint);
    }

    [Fact]
    public void The_plant_s_own_name_is_in_the_title()
    {
        var planner = new NudgePlanner("Fern", zone: TimeZoneInfo.Utc);
        var result = Reading(Mood.Drowsy, Start);
        planner.Decide(result, _quiet, _settings);

        var decision = planner.Decide(result with { At = Start + TimeSpan.FromMinutes(1) }, _quiet, _settings);

        Assert.Equal("Fern is getting drowsy", decision.Nudge!.Title);
    }

    [Fact]
    public void One_problem_nudges_at_most_once_in_thirty_minutes()
    {
        _mood = Mood.Wilted;
        var first = WaitForNudge(TimeSpan.FromMinutes(5));

        var quietStretch = Run(Gap - Tick);
        var second = WaitForNudge(TimeSpan.FromMinutes(1));

        Assert.All(quietStretch, d => Assert.Equal(NudgeHold.RateLimited, d.Hold));
        Assert.Equal(first.At + Gap, second.At);
    }

    [Fact]
    public void Reminders_about_a_problem_that_stays_get_further_apart()
    {
        _mood = Mood.RootBound;

        var times = new List<DateTimeOffset>();
        foreach (var decision in Run(TimeSpan.FromHours(30)))
        {
            if (decision.Nudge is { } nudge)
            {
                times.Add(nudge.At);
            }
        }

        var gaps = times.Zip(times.Skip(1), (a, b) => b - a).ToList();
        Assert.Equal(
            [TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(8), TimeSpan.FromHours(8)],
            gaps.Take(4));
    }

    [Fact]
    public void The_users_own_gap_setting_is_used()
    {
        _settings = new NudgeSettings { MinimumGapPerProblem = TimeSpan.FromMinutes(10) };
        _mood = Mood.Scorched;
        var first = WaitForNudge(TimeSpan.FromMinutes(5));

        var second = WaitForNudge(TimeSpan.FromMinutes(30));

        Assert.Equal(first.At + TimeSpan.FromMinutes(10), second.At);
    }

    [Fact]
    public void A_problem_that_comes_back_within_the_gap_stays_quiet_until_the_gap_is_over()
    {
        _mood = Mood.Scorched;
        var first = WaitForNudge(TimeSpan.FromMinutes(5));

        _mood = Mood.Thriving;
        Run(TimeSpan.FromMinutes(5));
        _mood = Mood.Scorched;
        var second = WaitForNudge(TimeSpan.FromHours(1));

        Assert.Equal(first.At + Gap, second.At);
    }

    [Fact]
    public void A_problem_that_comes_back_later_starts_over_with_the_short_gap()
    {
        _mood = Mood.RootBound;
        Run(TimeSpan.FromHours(3)); // nudged three times by now; the next reminder would be 8 hours off

        _mood = Mood.Thriving;
        Run(TimeSpan.FromHours(1));
        _mood = Mood.RootBound;
        var back = _clock.Now + Tick;
        var again = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.Equal(back + new NudgeOptions().ShowsFor, again.At);
    }

    [Fact]
    public void A_different_problem_is_not_held_back_by_the_first_one()
    {
        _mood = Mood.Wilted;
        var wilted = WaitForNudge(TimeSpan.FromMinutes(5));

        _mood = Mood.Scorched;
        var scorched = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.True(scorched.At - wilted.At < Gap);
        Assert.Equal(Mood.Scorched, scorched.Mood);
    }

    [Fact]
    public void Not_today_silences_that_problem_until_midnight()
    {
        _mood = Mood.Wilted;
        var first = WaitForNudge(TimeSpan.FromMinutes(5));
        _planner.NotToday(Mood.Wilted, first.At);
        var midnight = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(midnight, _planner.SnoozedUntil(Mood.Wilted, first.At));

        var restOfTheDay = Run(midnight - _clock.Now - Tick);
        var tomorrow = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.All(restOfTheDay, d => Assert.Equal(NudgeHold.Snoozed, d.Hold));
        Assert.Equal(midnight, tomorrow.At);
        Assert.Null(_planner.SnoozedUntil(Mood.Wilted, tomorrow.At));
    }

    [Fact]
    public void Not_today_is_about_one_problem_only()
    {
        _mood = Mood.Wilted;
        var first = WaitForNudge(TimeSpan.FromMinutes(5));
        _planner.NotToday(Mood.Wilted, first.At);

        _mood = Mood.Scorched;
        var other = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.Equal(Mood.Scorched, other.Mood);
    }

    [Fact]
    public void Midnight_is_the_users_midnight_not_utc()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test+3", TimeSpan.FromHours(3), "Test+3", "Test+3");
        var planner = new NudgePlanner("Sprout", zone: zone);
        var now = new DateTimeOffset(2026, 12, 6, 20, 30, 0, TimeSpan.Zero); // 23:30 there

        planner.NotToday(Mood.Drowsy, now);

        Assert.Equal(now + TimeSpan.FromMinutes(30), planner.SnoozedUntil(Mood.Drowsy, now));
    }

    [Theory]
    [InlineData("camera")]
    [InlineData("microphone")]
    [InlineData("fullscreen")]
    [InlineData("presenting")]
    [InlineData("donotdisturb")]
    public void Nudges_are_held_during_quiet_time_and_sent_afterwards_if_the_problem_is_still_there(string reason)
    {
        _quiet = Quiet(reason);
        _mood = Mood.Wilted;

        var during = Run(TimeSpan.FromMinutes(20));
        _quiet = QuietState.Calm(default);
        var lastQuietReading = _clock.Now;
        var afterwards = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.DoesNotContain(during, d => d.Send);
        Assert.Equal(NudgeHold.Quiet, during[^1].Hold);
        Assert.Equal(lastQuietReading + new NudgeOptions().SettleAfterQuiet, afterwards.At);
    }

    [Fact]
    public void A_nudge_held_for_quiet_time_is_dropped_when_the_problem_went_away_meanwhile()
    {
        _quiet = Quiet("fullscreen");
        _mood = Mood.Scorched;
        Run(TimeSpan.FromMinutes(20));

        _mood = Mood.Thriving;
        Run(TimeSpan.FromMinutes(1));
        _quiet = QuietState.Calm(default);
        var afterwards = Run(TimeSpan.FromMinutes(30));

        Assert.DoesNotContain(afterwards, d => d.Send);
    }

    [Fact]
    public void Quiet_time_can_be_switched_off_in_settings()
    {
        _settings = new NudgeSettings { QuietDuringCallsAndFullScreen = false };
        _quiet = Quiet("fullscreen");
        _mood = Mood.Wilted;

        var nudge = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.Equal(Mood.Wilted, nudge.Mood);
    }

    [Fact]
    public void Pausing_holds_nudges_and_the_problem_is_raised_when_the_pause_ends()
    {
        _context = new NudgeContext(Paused: true);
        _mood = Mood.RootBound;
        var paused = Run(TimeSpan.FromHours(1));

        _context = new NudgeContext();
        var resumed = _clock.Now + Tick;
        var nudge = WaitForNudge(TimeSpan.FromMinutes(1));

        Assert.DoesNotContain(paused, d => d.Send);
        Assert.Equal(NudgeHold.Paused, paused[^1].Hold);
        Assert.Equal(resumed, nudge.At);
    }

    [Fact]
    public void Switched_off_means_no_nudges_at_all()
    {
        _settings = new NudgeSettings { Enabled = false };
        _mood = Mood.Wilted;

        var decisions = Run(TimeSpan.FromHours(2));

        Assert.All(decisions, d => Assert.Equal(NudgeHold.Disabled, d.Hold));
    }

    [Fact]
    public void Nothing_pops_up_while_the_user_is_already_looking_at_it()
    {
        _context = new NudgeContext(UserIsLooking: true);
        _mood = Mood.Wilted;

        var decisions = Run(TimeSpan.FromMinutes(5));

        Assert.DoesNotContain(decisions, d => d.Send);
        Assert.Equal(NudgeHold.UserIsLooking, decisions[^1].Hold);
    }

    [Fact]
    public void Dealing_with_a_problem_elsewhere_counts_like_a_nudge()
    {
        _mood = Mood.Wilted;
        Run(TimeSpan.FromSeconds(30));
        var seenAt = _clock.Now;
        _planner.Acknowledge(Mood.Wilted, seenAt); // e.g. the user opened the flyout and saw it

        var nudge = WaitForNudge(TimeSpan.FromHours(1));

        Assert.Equal(seenAt + Gap, nudge.At);
    }

    [Fact]
    public void After_sleep_a_mood_has_to_show_for_a_minute_again()
    {
        _mood = Mood.Scorched;
        Run(TimeSpan.FromSeconds(50));

        _clock.Advance(TimeSpan.FromHours(7)); // the lid was closed
        var woke = _clock.Now + Tick;
        var nudge = WaitForNudge(TimeSpan.FromMinutes(5));

        Assert.Equal(woke + new NudgeOptions().ShowsFor, nudge.At);
    }

    [Fact]
    public void The_recap_can_ask_whether_now_is_a_bad_moment()
    {
        var calm = QuietState.Calm(default);
        var settings = new NudgeSettings();

        Assert.Equal(NudgeHold.None, _planner.InterruptionHold(Start, calm, settings));
        Assert.Equal(NudgeHold.Paused, _planner.InterruptionHold(Start, calm, settings, new NudgeContext(Paused: true)));
        Assert.Equal(NudgeHold.Quiet, _planner.InterruptionHold(Start, Quiet("camera"), settings));
        Assert.Equal(NudgeHold.QuietJustEnded, _planner.InterruptionHold(Start + TimeSpan.FromSeconds(10), calm, settings));
        Assert.Equal(NudgeHold.None, _planner.InterruptionHold(Start + TimeSpan.FromSeconds(30), calm, settings));
    }

    /// <summary>A reading that shows <paramref name="mood"/>, as the real engine words it for the simulated scenario.</summary>
    internal static MoodResult Reading(Mood mood, DateTimeOffset at)
    {
        var clock = new FakeClock(at - TimeSpan.FromMinutes(10));
        var sensors = new FakeSensors(clock);
        Scenarios.Apply(sensors, mood);
        var source = sensors.ToSnapshotSource();
        var engine = new MoodEngine(clock);
        var result = engine.Update(source.Capture());
        while (clock.Now < at)
        {
            clock.Advance(Tick);
            result = engine.Update(source.Capture());
        }

        Assert.Equal(mood, result.Mood);
        return result with { At = at };
    }

    private static QuietState Quiet(string reason) => new(
        default,
        CameraInUse: reason == "camera",
        MicrophoneInUse: reason == "microphone",
        FullScreenApp: reason == "fullscreen",
        PresentationMode: reason == "presenting",
        DoNotDisturb: reason == "donotdisturb");

    private readonly Dictionary<Mood, MoodResult> _templates = [];

    /// <summary>Moves the clock one tick and gives the planner the reading for the current mood.</summary>
    private NudgeDecision Step()
    {
        _clock.Advance(Tick);
        if (!_templates.TryGetValue(_mood, out var template))
        {
            template = Reading(_mood, Start);
            _templates[_mood] = template;
        }

        return _planner.Decide(template with { At = _clock.Now }, _quiet with { At = _clock.Now }, _settings, _context);
    }

    private List<NudgeDecision> Run(TimeSpan duration)
    {
        var decisions = new List<NudgeDecision>();
        var end = _clock.Now + duration;
        while (_clock.Now < end)
        {
            decisions.Add(Step());
        }

        return decisions;
    }

    private Nudge WaitForNudge(TimeSpan atMost)
    {
        var end = _clock.Now + atMost;
        while (_clock.Now < end)
        {
            if (Step().Nudge is { } nudge)
            {
                return nudge;
            }
        }

        Assert.Fail($"No nudge within {atMost}.");
        return null!;
    }
}
