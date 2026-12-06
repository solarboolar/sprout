using Sprout.Core.Actions;
using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Report;

/// <summary>The week of history worked out once, for the report to show.</summary>
public class HistoryDigestTests
{
    private static readonly TimeZoneInfo Zone =
        TimeZoneInfo.CreateCustomTimeZone("Test+1", TimeSpan.FromHours(1), "Test+1", "Test+1");

    private static readonly DateTimeOffset Now = new(2026, 12, 6, 16, 42, 30, TimeSpan.FromHours(1));

    [Fact]
    public void The_week_starts_at_midnight_six_days_before_today()
    {
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.FromHours(1)), HistoryDigest.StartOfWeek(Now, Zone));
    }

    [Fact]
    public void It_holds_seven_days_ending_today()
    {
        var digest = HistoryDigest.From(SimulatedWeek.Minutes(Now), SimulatedWeek.Actions(Now), Now, Zone);

        Assert.Equal(HistoryDigest.DaysShown, digest.Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 6), digest.Today.Day);
        Assert.Equal(new DateOnly(2026, 11, 30), digest.Days[0].Day);
        Assert.False(digest.IsEmpty);
    }

    [Fact]
    public void Trouble_today_is_part_of_trouble_this_week()
    {
        var digest = HistoryDigest.From(SimulatedWeek.Minutes(Now), [], Now, Zone);

        Assert.True(digest.TroubleToday.ProblemTime > TimeSpan.Zero);
        Assert.True(digest.TroubleWeek.ProblemTime > digest.TroubleToday.ProblemTime);
        Assert.Equal(
            digest.Today.Watched - digest.Today.TimeIn(Mood.Thriving),
            digest.TroubleToday.ProblemTime);
    }

    [Fact]
    public void The_growing_app_is_found()
    {
        var digest = HistoryDigest.From(SimulatedWeek.Minutes(Now), [], Now, Zone);

        Assert.Equal(Scenarios.Chat, Assert.Single(digest.Leaks).App);
    }

    [Fact]
    public void Fixes_are_newest_first_and_old_ones_are_left_out()
    {
        var old = new ActionLogEntry(Now.AddDays(-9), "quit|x", "Quit Old", ActionOutcome.Done, "Closed.");
        var actions = SimulatedWeek.Actions(Now).Append(old).ToArray();

        var digest = HistoryDigest.From([], actions, Now, Zone);

        Assert.Equal(SimulatedWeek.Actions(Now).Count, digest.Actions.Count);
        Assert.Equal(digest.Actions.OrderByDescending(action => action.At).Select(action => action.At), digest.Actions.Select(action => action.At));
        Assert.DoesNotContain(digest.Actions, action => action.Title == "Quit Old");
    }

    [Fact]
    public void Minutes_from_before_the_week_are_ignored()
    {
        var before = SimulatedWeek.Minutes(Now.AddDays(-10));

        var digest = HistoryDigest.From(before, [], Now, Zone);

        Assert.True(digest.IsEmpty);
        Assert.Empty(digest.Leaks);
        Assert.Equal(TimeSpan.Zero, digest.TroubleWeek.ProblemTime);
    }

    [Fact]
    public void Nothing_recorded_gives_seven_empty_days()
    {
        var digest = HistoryDigest.From([], [], Now, Zone);

        Assert.True(digest.IsEmpty);
        Assert.Equal(HistoryDigest.DaysShown, digest.Days.Count);
        Assert.Empty(digest.TroubleToday.Apps);
        Assert.Empty(digest.Actions);
    }
}
