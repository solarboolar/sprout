using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Report;

/// <summary>The made-up week behind simulate mode's report: it has to exercise every part of it.</summary>
public class SimulatedWeekTests
{
    public static TheoryData<int, int> TimesOfDay => new()
    {
        { 0, 20 },  // just after midnight
        { 9, 0 },   // early: "today" reaches back into the night
        { 16, 42 },
        { 23, 55 },
    };

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 6, hour, minute, 30, TimeSpan.FromHours(1));

    private static TimeZoneInfo Zone => TimeZoneInfo.CreateCustomTimeZone("Test+1", TimeSpan.FromHours(1), "Test+1", "Test+1");

    [Theory]
    [MemberData(nameof(TimesOfDay))]
    public void It_covers_seven_days_and_ends_just_before_now(int hour, int minute)
    {
        var now = At(hour, minute);

        var minutes = SimulatedWeek.Minutes(now);

        Assert.Equal(MinuteAggregator.StartOfMinute(now).AddMinutes(-1), minutes[^1].Minute);
        Assert.True(now - minutes[0].Minute > TimeSpan.FromDays(5.5));
        Assert.True(now - minutes[0].Minute < TimeSpan.FromDays(7));
        Assert.Equal(minutes.Count, minutes.Select(sample => sample.Minute).Distinct().Count());
        Assert.Equal(minutes.OrderBy(sample => sample.Minute).Select(sample => sample.Minute), minutes.Select(sample => sample.Minute));
    }

    [Fact]
    public void The_same_moment_always_gives_the_same_week()
    {
        var first = SimulatedWeek.Minutes(At(16, 42));
        var second = SimulatedWeek.Minutes(At(16, 42));

        Assert.Equal(first.Select(sample => (sample.Minute, sample.Mood, sample.CpuPercent)),
            second.Select(sample => (sample.Minute, sample.Mood, sample.CpuPercent)));
    }

    [Theory]
    [MemberData(nameof(TimesOfDay))]
    public void Every_mood_shows_up_and_most_of_the_week_is_fine(int hour, int minute)
    {
        var now = At(hour, minute);

        var totals = MoodTimeline.Totals(MoodTimeline.Days(SimulatedWeek.Minutes(now), now, 7, Zone));

        Assert.All(Enum.GetValues<Mood>(), mood => Assert.True(totals.ContainsKey(mood), mood.ToString()));
        var problems = totals.Where(pair => pair.Key != Mood.Thriving).Sum(pair => pair.Value.TotalMinutes);
        Assert.True(totals[Mood.Thriving].TotalMinutes > 4 * problems);
    }

    [Theory]
    [MemberData(nameof(TimesOfDay))]
    public void The_nights_are_not_recorded(int hour, int minute)
    {
        var now = At(hour, minute);

        var days = MoodTimeline.Days(SimulatedWeek.Minutes(now), now, 7, Zone);

        // Days two to five back are whole days at the PC: on for the day, off for the night.
        Assert.All(days.Skip(1).Take(4), day => Assert.InRange(day.Watched.TotalHours, 12, 16));
    }

    [Theory]
    [MemberData(nameof(TimesOfDay))]
    public void The_chat_app_is_caught_growing_and_nothing_else_is(int hour, int minute)
    {
        var suspects = new LeakDetector().Detect(SimulatedWeek.Minutes(At(hour, minute)));

        var suspect = Assert.Single(suspects);
        Assert.Equal(Scenarios.Chat, suspect.App);
        Assert.InRange(suspect.MegabytesPerHour, SimulatedWeek.LeakMegabytesPerHour * 0.9, SimulatedWeek.LeakMegabytesPerHour * 1.1);
        Assert.True(suspect.Over >= TimeSpan.FromHours(2));
    }

    [Fact]
    public void The_browser_and_the_video_tool_are_the_weeks_trouble_makers()
    {
        var report = TroubleRanking.Rank(SimulatedWeek.Minutes(At(16, 42)));

        Assert.Equal(["BigBrowser", "VideoTool"], report.Apps.Select(maker => maker.DisplayName));
        Assert.True(report.NoOneToBlame > TimeSpan.FromHours(4), "the full drive was nobody's fault");
    }

    [Theory]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.RootBound)]
    public void The_week_ends_in_the_mood_being_simulated(Mood current)
    {
        var minutes = SimulatedWeek.Minutes(At(16, 42), current);

        Assert.All(minutes.TakeLast(10), sample => Assert.Equal(current, sample.Mood));
    }

    [Fact]
    public void The_made_up_fixes_are_in_order_and_inside_the_week()
    {
        var now = At(16, 42);

        var actions = SimulatedWeek.Actions(now);

        Assert.NotEmpty(actions);
        Assert.Equal(actions.OrderBy(action => action.At).Select(action => action.At), actions.Select(action => action.At));
        Assert.All(actions, action => Assert.InRange(action.At, now.AddDays(-7), now));
    }
}
