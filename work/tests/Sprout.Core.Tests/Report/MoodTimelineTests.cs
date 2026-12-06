using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Report;

namespace Sprout.Core.Tests.Report;

public class MoodTimelineTests
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(1);
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Test+1", Offset, "Test+1", "Test+1");

    /// <summary>Sunday 6 December 2026, 08:00 local.</summary>
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 8, 0, 0, Offset);

    private static MinuteSample Minute(DateTimeOffset at, Mood mood) => new(at, mood, 50, 12, null, 40, []);

    private static List<MinuteSample> Minutes(DateTimeOffset from, int count, Mood mood) =>
        Enumerable.Range(0, count).Select(i => Minute(from.AddMinutes(i), mood)).ToList();

    [Fact]
    public void Minutes_in_a_row_with_one_mood_become_one_run()
    {
        var runs = MoodTimeline.Runs(Minutes(T0, 30, Mood.Thriving));

        var run = Assert.Single(runs);
        Assert.Equal(T0, run.Start);
        Assert.Equal(T0.AddMinutes(30), run.End);
        Assert.Equal(TimeSpan.FromMinutes(30), run.Duration);
        Assert.Equal(Mood.Thriving, run.Mood);
    }

    [Fact]
    public void A_change_of_mood_starts_a_new_run_exactly_where_it_happened()
    {
        var samples = Minutes(T0, 10, Mood.Thriving);
        samples.AddRange(Minutes(T0.AddMinutes(10), 5, Mood.Wilted));
        samples.AddRange(Minutes(T0.AddMinutes(15), 20, Mood.Thriving));

        var runs = MoodTimeline.Runs(samples);

        Assert.Equal([Mood.Thriving, Mood.Wilted, Mood.Thriving], runs.Select(run => run.Mood));
        Assert.Equal(T0.AddMinutes(10), runs[1].Start);
        Assert.Equal(TimeSpan.FromMinutes(5), runs[1].Duration);
    }

    [Fact]
    public void A_gap_in_the_history_is_a_gap_in_the_timeline()
    {
        // Asleep from 08:10 to 09:00: nothing was recorded, so nothing is claimed.
        var samples = Minutes(T0, 10, Mood.Thriving);
        samples.AddRange(Minutes(T0.AddHours(1), 10, Mood.Thriving));

        var runs = MoodTimeline.Runs(samples);

        Assert.Equal(2, runs.Count);
        Assert.Equal(T0.AddMinutes(10), runs[0].End);
        Assert.Equal(T0.AddHours(1), runs[1].Start);
    }

    [Fact]
    public void Order_does_not_matter_and_a_minute_recorded_twice_counts_once()
    {
        var samples = Minutes(T0, 6, Mood.Scorched);
        samples.Add(Minute(T0.AddMinutes(2), Mood.Scorched));
        samples.Reverse();

        var run = Assert.Single(MoodTimeline.Runs(samples));

        Assert.Equal(TimeSpan.FromMinutes(6), run.Duration);
    }

    [Fact]
    public void No_history_gives_no_runs()
    {
        Assert.Empty(MoodTimeline.Runs([]));
    }

    [Fact]
    public void Days_are_listed_oldest_first_and_empty_days_are_still_there()
    {
        var days = MoodTimeline.Days(Minutes(T0, 60, Mood.Thriving), T0.AddHours(2), 7, Zone);

        Assert.Equal(7, days.Count);
        Assert.Equal(new DateOnly(2026, 11, 30), days[0].Day);
        Assert.Equal(new DateOnly(2026, 12, 6), days[6].Day);
        Assert.All(days.Take(6), day => Assert.Empty(day.Runs));
        Assert.Equal(TimeSpan.FromHours(1), days[6].Watched);
    }

    [Fact]
    public void A_day_runs_from_midnight_to_midnight_in_the_users_time_zone()
    {
        var today = MoodTimeline.Days([], T0, 1, Zone).Single();

        Assert.Equal(new DateTimeOffset(2026, 12, 6, 0, 0, 0, Offset), today.Start);
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 0, 0, 0, Offset), today.End);
    }

    [Fact]
    public void A_run_over_midnight_is_split_between_the_two_days()
    {
        // 23:30 on the 5th to 00:30 on the 6th.
        var from = new DateTimeOffset(2026, 12, 5, 23, 30, 0, Offset);

        var days = MoodTimeline.Days(Minutes(from, 60, Mood.RootBound), T0, 2, Zone);

        Assert.Equal(TimeSpan.FromMinutes(30), days[0].TimeIn(Mood.RootBound));
        Assert.Equal(TimeSpan.FromMinutes(30), days[1].TimeIn(Mood.RootBound));
        Assert.Equal(days[0].End, days[0].Runs[^1].End);
        Assert.Equal(days[1].Start, days[1].Runs[0].Start);
    }

    [Fact]
    public void Minutes_recorded_under_another_utc_offset_land_on_the_right_local_day()
    {
        // 23:30 UTC on the 5th is 00:30 on the 6th for this user.
        var utc = new DateTimeOffset(2026, 12, 5, 23, 30, 0, TimeSpan.Zero);

        var days = MoodTimeline.Days(Minutes(utc, 10, Mood.Thriving), T0, 2, Zone);

        Assert.Empty(days[0].Runs);
        Assert.Equal(TimeSpan.FromMinutes(10), days[1].Watched);
    }

    [Fact]
    public void History_older_than_the_days_asked_for_is_left_out()
    {
        var old = Minutes(T0.AddDays(-3), 30, Mood.Wilted);

        var days = MoodTimeline.Days(old, T0, 2, Zone);

        Assert.All(days, day => Assert.Empty(day.Runs));
    }

    [Fact]
    public void Time_in_a_mood_and_time_watched_add_up()
    {
        var samples = Minutes(T0, 40, Mood.Thriving);
        samples.AddRange(Minutes(T0.AddMinutes(40), 15, Mood.Wilted));
        samples.AddRange(Minutes(T0.AddHours(3), 5, Mood.Wilted));

        var today = MoodTimeline.Days(samples, T0.AddHours(4), 1, Zone).Single();

        Assert.Equal(TimeSpan.FromMinutes(40), today.TimeIn(Mood.Thriving));
        Assert.Equal(TimeSpan.FromMinutes(20), today.TimeIn(Mood.Wilted));
        Assert.Equal(TimeSpan.Zero, today.TimeIn(Mood.Drowsy));
        Assert.Equal(TimeSpan.FromMinutes(60), today.Watched);
    }

    [Fact]
    public void Totals_cover_every_day_and_leave_out_moods_that_never_showed()
    {
        var samples = Minutes(T0.AddDays(-1), 30, Mood.Scorched);
        samples.AddRange(Minutes(T0, 45, Mood.Thriving));
        samples.AddRange(Minutes(T0.AddMinutes(45), 10, Mood.Scorched));

        var totals = MoodTimeline.Totals(MoodTimeline.Days(samples, T0.AddHours(2), 7, Zone));

        Assert.Equal(TimeSpan.FromMinutes(40), totals[Mood.Scorched]);
        Assert.Equal(TimeSpan.FromMinutes(45), totals[Mood.Thriving]);
        Assert.False(totals.ContainsKey(Mood.Wilted));
    }

    [Fact]
    public void A_day_that_loses_an_hour_to_summer_time_is_23_hours_long()
    {
        var stockholm = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var now = new DateTimeOffset(2026, 3, 29, 12, 0, 0, TimeSpan.FromHours(2));

        var day = MoodTimeline.Days([], now, 1, stockholm).Single();

        Assert.Equal(TimeSpan.FromHours(23), day.End - day.Start);
    }

    [Fact]
    public void At_least_one_day_must_be_asked_for()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MoodTimeline.Days([], T0, 0, Zone));
    }
}
