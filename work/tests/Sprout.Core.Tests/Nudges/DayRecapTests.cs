using Sprout.Core.Moods;
using Sprout.Core.Nudges;

namespace Sprout.Core.Tests.Nudges;

/// <summary>The optional nightly recap: adding up the day, when it is due, and its wording.</summary>
public class DayRecapTests
{
    private static readonly DateTimeOffset Morning = new(2026, 12, 6, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);

    private readonly DayTally _tally = new(TimeZoneInfo.Utc);
    private DateTimeOffset _now = Morning;

    [Fact]
    public void A_day_without_problems_says_so()
    {
        Spend(Mood.Thriving, TimeSpan.FromHours(6) + TimeSpan.FromMinutes(40));

        Assert.Equal("Thriving the whole time: 6 hours 40 minutes without a problem.", RecapPlanner.Line(_tally));
    }

    [Fact]
    public void Problems_are_listed_longest_first_with_the_app_behind_most_of_each()
    {
        Spend(Mood.Thriving, TimeSpan.FromHours(5));
        Spend(Mood.Scorched, TimeSpan.FromMinutes(10));
        Spend(Mood.Wilted, TimeSpan.FromMinutes(25));
        Spend(Mood.Thriving, TimeSpan.FromHours(1));

        Assert.Equal(
            "Thriving for 6 hours. Wilted for 25 minutes, mostly BigBrowser. Scorched for 10 minutes, mostly VideoTool.",
            RecapPlanner.Line(_tally));
    }

    [Fact]
    public void A_problem_no_app_is_behind_is_listed_without_one()
    {
        Spend(Mood.RootBound, TimeSpan.FromHours(1));

        Assert.Equal("Root-bound for 1 hour.", RecapPlanner.Line(_tally));
    }

    [Fact]
    public void Fixes_carried_out_are_counted()
    {
        Spend(Mood.Wilted, TimeSpan.FromMinutes(12));
        _tally.AddFix(_now);
        Spend(Mood.Thriving, TimeSpan.FromHours(2));
        Assert.EndsWith("You fixed 1 thing.", RecapPlanner.Line(_tally));

        _tally.AddFix(_now);
        Assert.EndsWith("You fixed 2 things.", RecapPlanner.Line(_tally));
    }

    [Fact]
    public void A_blip_of_trouble_under_a_minute_is_left_out()
    {
        Spend(Mood.Thriving, TimeSpan.FromHours(1));
        Spend(Mood.Drowsy, TimeSpan.FromSeconds(30));

        Assert.StartsWith("Thriving the whole time", RecapPlanner.Line(_tally));
    }

    [Fact]
    public void Sleep_is_not_counted_as_time_in_a_mood()
    {
        Spend(Mood.Thriving, TimeSpan.FromMinutes(30));
        _now += TimeSpan.FromHours(3); // asleep
        Spend(Mood.Thriving, TimeSpan.FromMinutes(30));

        Assert.Equal(TimeSpan.FromHours(1), _tally.Watched);
    }

    [Fact]
    public void A_new_day_starts_from_nothing()
    {
        Spend(Mood.Wilted, TimeSpan.FromHours(2));
        _tally.AddFix(_now);

        _now = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);
        Spend(Mood.Thriving, TimeSpan.FromMinutes(20));

        Assert.Equal(TimeSpan.Zero, _tally.TimeIn(Mood.Wilted));
        Assert.Equal(0, _tally.FixesDone);
        Assert.Equal(TimeSpan.FromMinutes(20), _tally.Watched);
    }

    [Fact]
    public void The_recap_is_off_unless_a_time_is_chosen()
    {
        Spend(Mood.Thriving, TimeSpan.FromHours(12));

        Assert.Null(new Sprout.Core.Settings.NudgeSettings().NightlyRecapAt);
        Assert.False(new RecapPlanner(TimeZoneInfo.Utc).IsDue(_now, null, _tally));
    }

    [Fact]
    public void The_recap_is_due_once_at_its_time()
    {
        var recap = new RecapPlanner(TimeZoneInfo.Utc);
        var at = new TimeOnly(21, 0);
        Spend(Mood.Thriving, TimeSpan.FromHours(12)); // 08:00 to 20:00

        Assert.False(recap.IsDue(At(20, 59), at, _tally));
        Assert.True(recap.IsDue(At(21, 0), at, _tally));

        recap.MarkSent(At(21, 0));
        Assert.False(recap.IsDue(At(21, 5), at, _tally));
        Assert.True(recap.IsDue(At(21, 0) + TimeSpan.FromDays(1), at, _tally));
    }

    [Fact]
    public void A_recap_held_back_too_long_is_skipped_for_the_day()
    {
        var recap = new RecapPlanner(TimeZoneInfo.Utc);
        var at = new TimeOnly(21, 0);
        Spend(Mood.Thriving, TimeSpan.FromHours(12));

        Assert.True(recap.IsDue(At(22, 59), at, _tally));
        Assert.False(recap.IsDue(At(23, 0), at, _tally));
    }

    [Fact]
    public void A_late_evening_recap_never_spills_into_the_next_day()
    {
        var recap = new RecapPlanner(TimeZoneInfo.Utc);
        var at = new TimeOnly(23, 30);
        Spend(Mood.Thriving, TimeSpan.FromHours(12));

        Assert.True(recap.IsDue(At(23, 45), at, _tally));
        Assert.False(recap.IsDue(At(0, 15) + TimeSpan.FromDays(1), at, _tally));
    }

    [Fact]
    public void There_is_no_recap_when_sprout_has_barely_watched_today()
    {
        var recap = new RecapPlanner(TimeZoneInfo.Utc);
        _now = At(20, 55);
        Spend(Mood.Thriving, TimeSpan.FromMinutes(5));
        Assert.False(recap.IsDue(At(21, 0), new TimeOnly(21, 0), _tally));

        Spend(Mood.Thriving, TimeSpan.FromMinutes(5));
        Assert.True(recap.IsDue(At(21, 5), new TimeOnly(21, 0), _tally));
    }

    [Fact]
    public void The_title_uses_the_plants_name()
    {
        Assert.Equal("Fern's day", RecapPlanner.Title("Fern"));
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 6, hour, minute, 0, TimeSpan.Zero);

    /// <summary>Feeds the tally readings of one mood, every 5 seconds, for this long.</summary>
    private void Spend(Mood mood, TimeSpan duration)
    {
        var template = NudgePlannerTests.Reading(mood, Morning);
        _tally.Add(template with { At = _now });
        var end = _now + duration;
        while (_now < end)
        {
            _now += Tick;
            _tally.Add(template with { At = _now });
        }
    }
}
