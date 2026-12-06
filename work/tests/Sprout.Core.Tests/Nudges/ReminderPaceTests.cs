using Sprout.Core.Moods;
using Sprout.Core.Nudges;
using Sprout.Core.Settings;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Nudges;

/// <summary>
/// The user's choice of how often to be reminded about a problem that stays
/// (<see cref="ReminderPace"/>). Readings come every 5 seconds on a fake clock.
/// </summary>
public class ReminderPaceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);

    private readonly FakeClock _clock = new(Start);
    private readonly NudgePlanner _planner = new("Sprout", zone: TimeZoneInfo.Utc);
    private readonly Dictionary<Mood, MoodResult> _readings = [];

    private NudgeSettings _settings = new();
    private Mood _mood = Mood.RootBound;

    [Fact]
    public void Less_often_is_the_default_and_spreads_reminders_out()
    {
        Assert.Equal(
            [TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(8)],
            Gaps(TimeSpan.FromHours(12)).Take(3));
    }

    [Fact]
    public void Steady_reminds_at_the_same_pace_every_time()
    {
        _settings = new NudgeSettings { Reminders = ReminderPace.Steady };

        var gaps = Gaps(TimeSpan.FromHours(4));

        Assert.True(gaps.Count >= 6);
        Assert.All(gaps, gap => Assert.Equal(TimeSpan.FromMinutes(30), gap));
    }

    [Fact]
    public void Steady_follows_the_users_own_gap()
    {
        _settings = new NudgeSettings { Reminders = ReminderPace.Steady, MinimumGapPerProblem = TimeSpan.FromHours(2) };

        Assert.All(Gaps(TimeSpan.FromHours(9)), gap => Assert.Equal(TimeSpan.FromHours(2), gap));
    }

    [Fact]
    public void Once_nudges_a_single_time_while_the_problem_lasts()
    {
        _settings = new NudgeSettings { Reminders = ReminderPace.Once };

        var nudges = Run(TimeSpan.FromHours(30)).Where(decision => decision.Send).ToList();

        Assert.Single(nudges);
    }

    [Fact]
    public void Once_starts_over_when_the_problem_went_away_and_came_back()
    {
        _settings = new NudgeSettings { Reminders = ReminderPace.Once };
        Run(TimeSpan.FromHours(2));

        _mood = Mood.Thriving;
        Run(TimeSpan.FromHours(1));
        _mood = Mood.RootBound;
        var back = Run(TimeSpan.FromHours(2)).Where(decision => decision.Send).ToList();

        Assert.Single(back);
    }

    [Fact]
    public void Once_counts_a_problem_already_looked_at_as_said()
    {
        _settings = new NudgeSettings { Reminders = ReminderPace.Once };
        Run(TimeSpan.FromSeconds(30));
        _planner.Acknowledge(Mood.RootBound, _clock.Now); // the flyout was opened: the problem has been seen

        var decisions = Run(TimeSpan.FromHours(12));

        Assert.DoesNotContain(decisions, decision => decision.Send);
        Assert.Equal(NudgeHold.RateLimited, decisions[^1].Hold);
    }

    [Fact]
    public void Once_still_nudges_about_a_different_problem()
    {
        _settings = new NudgeSettings { Reminders = ReminderPace.Once };
        Run(TimeSpan.FromMinutes(10));

        _mood = Mood.Scorched;
        var other = Run(TimeSpan.FromMinutes(10)).Where(decision => decision.Send).ToList();

        Assert.Equal(Mood.Scorched, Assert.Single(other).Nudge!.Mood);
    }

    [Fact]
    public void The_pace_can_change_while_a_problem_is_showing()
    {
        Run(TimeSpan.FromMinutes(10)); // the first nudge has gone out under "less often"

        _settings = _settings with { Reminders = ReminderPace.Once };
        var afterwards = Run(TimeSpan.FromHours(12));

        Assert.DoesNotContain(afterwards, decision => decision.Send);
    }

    private List<TimeSpan> Gaps(TimeSpan duration)
    {
        var times = Run(duration).Where(decision => decision.Send).Select(decision => decision.Nudge!.At).ToList();
        return [.. times.Zip(times.Skip(1), (earlier, later) => later - earlier)];
    }

    private List<NudgeDecision> Run(TimeSpan duration)
    {
        var decisions = new List<NudgeDecision>();
        var end = _clock.Now + duration;
        while (_clock.Now < end)
        {
            _clock.Advance(Tick);
            if (!_readings.TryGetValue(_mood, out var reading))
            {
                reading = NudgePlannerTests.Reading(_mood, Start);
                _readings[_mood] = reading;
            }

            decisions.Add(_planner.Decide(reading with { At = _clock.Now }, QuietState.Calm(_clock.Now), _settings));
        }

        return decisions;
    }
}
