using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests;

/// <summary>Shared helpers: a fake clock drives every timestamp the tracker sees.</summary>
internal sealed class GrowthSim
{
    /// <summary>Monday 2 March 2026, 09:00 local (UTC+1).</summary>
    public static readonly DateTimeOffset Start = new(2026, 3, 2, 9, 0, 0, TimeSpan.FromHours(1));

    public static readonly FixOffer AnyFix = new QuitAppFix(new AppId(@"C:\Apps\ChatApp\chat.exe"), "ChatApp");

    public GrowthSim(GrowthRules? rules = null)
    {
        Tracker = rules is null ? new GrowthTracker() : new GrowthTracker(rules);
        Clock = new FakeClock(Start);
        State = PlantState.New("Fern", Clock.Now);
    }

    public GrowthTracker Tracker { get; }

    public FakeClock Clock { get; }

    public PlantState State { get; set; }

    public GrowthStage Stage => Tracker.StageOf(State, Clock.Now);

    public static MoodResult Result(Mood mood, DateTimeOffset at) =>
        MoodResult.Thriving(at) with { Mood = mood };

    /// <summary>The app is running in <paramref name="mood"/> for a while, ticking like the real sampler.</summary>
    public GrowthSim Live(Mood mood, TimeSpan duration, TimeSpan? tick = null)
    {
        var step = tick ?? TimeSpan.FromSeconds(5);
        var remaining = duration;
        while (remaining > TimeSpan.Zero)
        {
            var slice = remaining < step ? remaining : step;
            Clock.Advance(slice);
            State = Tracker.Advance(State, Result(mood, Clock.Now), slice);
            remaining -= slice;
        }

        return this;
    }

    /// <summary>The PC is off or asleep: time passes and the tracker isn't called.</summary>
    public GrowthSim Away(TimeSpan duration)
    {
        Clock.Advance(duration);
        return this;
    }

    /// <summary>Jump to a time of day, <paramref name="daysAhead"/> days after the current day.</summary>
    public GrowthSim GoTo(int daysAhead, int hour, int minute = 0)
    {
        var now = Clock.Now;
        var target = new DateTimeOffset(now.Year, now.Month, now.Day, hour, minute, 0, now.Offset).AddDays(daysAhead);
        Clock.Set(target);
        return this;
    }

    public GrowthSim Fix()
    {
        State = Tracker.RecordFix(State, AnyFix, Clock.Now);
        return this;
    }

    /// <summary>One ordinary day: healthy hours from 09:00, then off until 09:00 the next day.</summary>
    public GrowthSim HealthyDay(double hours)
    {
        var worked = TimeSpan.FromHours(hours);
        Live(Mood.Thriving, worked, TimeSpan.FromMinutes(1));
        return Away(TimeSpan.FromDays(1) - worked);
    }

    /// <summary>A short healthy moment today, enough to count as care.</summary>
    public GrowthSim Care() => Live(Mood.Thriving, TimeSpan.FromMinutes(1));
}

public class GrowthPointsTests
{
    [Fact]
    public void A_new_plant_starts_as_a_seed_with_nothing_earned()
    {
        var sim = new GrowthSim();

        Assert.Equal(GrowthStage.Seed, sim.Stage);
        Assert.Equal(0, sim.State.GrowthPoints);
        Assert.Equal(0, sim.State.CareStreakDays);
        Assert.Null(sim.State.LastCareDay);
        Assert.Empty(sim.State.Unlocks);
    }

    [Fact]
    public void A_healthy_hour_earns_one_point()
    {
        var sim = new GrowthSim().Live(Mood.Thriving, TimeSpan.FromHours(1));

        Assert.Equal(1.0, sim.State.GrowthPoints, 6);
    }

    [Fact]
    public void Healthy_time_adds_up_the_same_whatever_the_tick_length()
    {
        var fast = new GrowthSim().Live(Mood.Thriving, TimeSpan.FromHours(3), TimeSpan.FromSeconds(5));
        var slow = new GrowthSim().Live(Mood.Thriving, TimeSpan.FromHours(3), TimeSpan.FromSeconds(30));

        Assert.Equal(3.0, fast.State.GrowthPoints, 6);
        Assert.Equal(fast.State.GrowthPoints, slow.State.GrowthPoints, 6);
    }

    [Theory]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    [InlineData(Mood.RootBound)]
    public void Unhealthy_hours_earn_nothing_and_cost_nothing(Mood mood)
    {
        var sim = new GrowthSim().Live(Mood.Thriving, TimeSpan.FromHours(2));
        var before = sim.State.GrowthPoints;

        sim.Live(mood, TimeSpan.FromHours(6));

        Assert.Equal(before, sim.State.GrowthPoints);
    }

    [Fact]
    public void Points_never_go_down_whatever_happens()
    {
        var sim = new GrowthSim();
        var moods = new[] { Mood.Thriving, Mood.Wilted, Mood.Scorched, Mood.Thriving, Mood.RootBound, Mood.Drowsy, Mood.Thriving };
        var last = 0.0;

        for (var day = 0; day < 40; day++)
        {
            sim.Live(moods[day % moods.Length], TimeSpan.FromHours(3), TimeSpan.FromMinutes(1));
            Assert.True(sim.State.GrowthPoints >= last);
            last = sim.State.GrowthPoints;
            sim.Away(TimeSpan.FromHours(day % 5 == 0 ? 120 : 21));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-30)]
    public void Zero_or_negative_elapsed_time_earns_nothing(int seconds)
    {
        var sim = new GrowthSim();

        var after = sim.Tracker.Advance(sim.State, GrowthSim.Result(Mood.Thriving, sim.Clock.Now), TimeSpan.FromSeconds(seconds));

        Assert.Equal(0, after.GrowthPoints);
        Assert.Null(after.LastCareDay);
    }

    [Fact]
    public void A_long_gap_such_as_sleep_is_not_counted_as_healthy_hours()
    {
        var sim = new GrowthSim().Away(TimeSpan.FromHours(8));

        var after = sim.Tracker.Advance(sim.State, GrowthSim.Result(Mood.Thriving, sim.Clock.Now), TimeSpan.FromHours(8));

        // Credited as the 5-minute cap, not 8 hours.
        Assert.Equal(5.0 / 60.0, after.GrowthPoints, 6);
    }

    [Fact]
    public void A_fixed_problem_earns_two_points()
    {
        var sim = new GrowthSim().Fix();

        Assert.Equal(2.0, sim.State.GrowthPoints, 6);
    }

    [Fact]
    public void Every_kind_of_fix_counts()
    {
        var tracker = new GrowthTracker();
        var state = PlantState.New("Fern", GrowthSim.Start);
        FixOffer[] fixes =
        [
            new QuitAppFix(new AppId(@"C:\Apps\ChatApp\chat.exe"), "ChatApp"),
            new RestartAppFix(new AppId(@"C:\Apps\ChatApp\chat.exe"), "ChatApp"),
            new EmptyRecycleBinFix(1024, 3),
            new OpenEnergySaverFix(),
        ];

        foreach (var fix in fixes)
        {
            state = tracker.RecordFix(state, fix, GrowthSim.Start);
        }

        Assert.Equal(8.0, state.GrowthPoints, 6);
    }

    [Fact]
    public void Custom_rules_are_respected()
    {
        var rules = GrowthRules.Default with { PointsPerHealthyHour = 3, PointsPerFix = 10 };
        var sim = new GrowthSim(rules).Live(Mood.Thriving, TimeSpan.FromHours(1)).Fix();

        Assert.Equal(13.0, sim.State.GrowthPoints, 6);
    }
}

public class GrowthPurityTests
{
    [Fact]
    public void Advance_returns_a_new_state_and_leaves_the_old_one_alone()
    {
        var tracker = new GrowthTracker();
        var before = PlantState.New("Fern", GrowthSim.Start);

        var after = tracker.Advance(before, GrowthSim.Result(Mood.Thriving, GrowthSim.Start.AddSeconds(5)), TimeSpan.FromSeconds(5));

        Assert.NotSame(before, after);
        Assert.Equal(0, before.GrowthPoints);
        Assert.Equal(0, before.CareStreakDays);
        Assert.Null(before.LastCareDay);
        Assert.True(after.GrowthPoints > 0);
    }

    [Fact]
    public void RecordFix_leaves_the_old_state_and_its_unlock_list_alone()
    {
        var tracker = new GrowthTracker();
        var unlocks = new List<string>();
        var before = PlantState.New("Fern", GrowthSim.Start) with
        {
            CareStreakDays = 2,
            LastCareDay = DateOnly.FromDateTime(GrowthSim.Start.DateTime).AddDays(-1),
            Unlocks = unlocks,
        };

        var after = tracker.RecordFix(before, GrowthSim.AnyFix, GrowthSim.Start);

        Assert.Equal(3, after.CareStreakDays);
        Assert.Contains("pot.speckled", after.Unlocks);
        Assert.Empty(unlocks);
        Assert.Equal(2, before.CareStreakDays);
        Assert.Equal(0, before.GrowthPoints);
    }

    [Fact]
    public void Name_and_birth_time_are_never_touched()
    {
        var sim = new GrowthSim();
        for (var day = 0; day < 10; day++)
        {
            sim.HealthyDay(5).Fix();
        }

        Assert.Equal("Fern", sim.State.Name);
        Assert.Equal(GrowthSim.Start, sim.State.BornAt);
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        var tracker = new GrowthTracker();
        var state = PlantState.New("Fern", GrowthSim.Start);

        Assert.Throws<ArgumentNullException>(() => tracker.Advance(null!, MoodResult.Thriving(GrowthSim.Start), TimeSpan.FromSeconds(5)));
        Assert.Throws<ArgumentNullException>(() => tracker.Advance(state, null!, TimeSpan.FromSeconds(5)));
        Assert.Throws<ArgumentNullException>(() => tracker.RecordFix(null!, GrowthSim.AnyFix, GrowthSim.Start));
        Assert.Throws<ArgumentNullException>(() => tracker.RecordFix(state, null!, GrowthSim.Start));
        Assert.Throws<ArgumentNullException>(() => tracker.StageOf(null!, GrowthSim.Start));
        Assert.Throws<ArgumentNullException>(() => new GrowthTracker(null!));
    }
}

public class GrowthStageTests
{
    [Fact]
    public void Default_stages_are_at_day_0_1_7_and_30()
    {
        var stages = GrowthRules.Default.Stages;

        Assert.Equal(
            [GrowthStage.Seed, GrowthStage.Sprout, GrowthStage.Sapling, GrowthStage.Bloom],
            stages.Select(s => s.Stage));
        Assert.Equal([0.0, 1.0, 7.0, 30.0], stages.Select(s => s.MinAge.TotalDays));
    }

    [Fact]
    public void With_regular_use_each_stage_arrives_on_its_day()
    {
        var sim = new GrowthSim();
        var reachedOnDay = new Dictionary<GrowthStage, int>();

        // Day N starts at 09:00, N days after the plant was born. 8 healthy hours a day.
        for (var day = 0; day <= 31; day++)
        {
            reachedOnDay.TryAdd(sim.Stage, day);
            sim.HealthyDay(8);
        }

        Assert.Equal(0, reachedOnDay[GrowthStage.Seed]);
        Assert.Equal(1, reachedOnDay[GrowthStage.Sprout]);
        Assert.Equal(7, reachedOnDay[GrowthStage.Sapling]);
        Assert.Equal(30, reachedOnDay[GrowthStage.Bloom]);
    }

    [Fact]
    public void Stays_a_seed_on_day_0_however_many_points_it_has()
    {
        var sim = new GrowthSim();
        for (var i = 0; i < 100; i++)
        {
            sim.Fix();
        }

        sim.Away(TimeSpan.FromHours(23));

        Assert.Equal(200.0, sim.State.GrowthPoints, 6);
        Assert.Equal(GrowthStage.Seed, sim.Stage);
    }

    [Theory]
    [InlineData(1, 3.9, GrowthStage.Seed)]
    [InlineData(1, 4.0, GrowthStage.Sprout)]
    [InlineData(6.9, 500, GrowthStage.Sprout)]
    [InlineData(7, 27.9, GrowthStage.Sprout)]
    [InlineData(7, 28, GrowthStage.Sapling)]
    [InlineData(29.9, 500, GrowthStage.Sapling)]
    [InlineData(30, 119.9, GrowthStage.Sapling)]
    [InlineData(30, 120, GrowthStage.Bloom)]
    [InlineData(400, 5000, GrowthStage.Bloom)]
    public void A_stage_needs_both_enough_days_and_enough_points(double ageDays, double points, GrowthStage expected)
    {
        var tracker = new GrowthTracker();
        var state = PlantState.New("Fern", GrowthSim.Start) with { GrowthPoints = points };

        Assert.Equal(expected, tracker.StageOf(state, GrowthSim.Start.AddDays(ageDays)));
    }

    [Fact]
    public void Points_earned_in_small_ticks_still_reach_the_threshold_exactly()
    {
        // 4 healthy hours in 5-second ticks is 2,880 additions; rounding must not leave it at 3.9999.
        var sim = new GrowthSim().Live(Mood.Thriving, TimeSpan.FromHours(4)).Away(TimeSpan.FromHours(20));

        Assert.Equal(GrowthStage.Sprout, sim.Stage);
    }

    [Fact]
    public void A_lightly_used_pc_grows_too_just_later()
    {
        var sim = new GrowthSim();
        var reachedOnDay = new Dictionary<GrowthStage, int>();

        for (var day = 0; day <= 70; day++)
        {
            reachedOnDay.TryAdd(sim.Stage, day);
            sim.HealthyDay(2);
        }

        Assert.Equal(2, reachedOnDay[GrowthStage.Sprout]);
        Assert.Equal(14, reachedOnDay[GrowthStage.Sapling]);
        Assert.Equal(60, reachedOnDay[GrowthStage.Bloom]);
    }

    [Fact]
    public void Fixing_problems_helps_a_struggling_pc_grow()
    {
        // Never Thriving, but the user fixes two problems a day.
        var sim = new GrowthSim();
        for (var day = 0; day < 7; day++)
        {
            sim.Live(Mood.Wilted, TimeSpan.FromHours(4), TimeSpan.FromMinutes(1)).Fix().Fix();
            sim.Away(TimeSpan.FromHours(20));
        }

        Assert.Equal(28.0, sim.State.GrowthPoints, 6);
        Assert.Equal(GrowthStage.Sapling, sim.Stage);
    }

    [Fact]
    public void A_stage_is_never_lost_in_bad_times()
    {
        var sim = new GrowthSim();
        for (var day = 0; day < 30; day++)
        {
            sim.HealthyDay(8);
        }

        Assert.Equal(GrowthStage.Bloom, sim.Stage);

        // Two rough weeks, then two months switched off.
        for (var day = 0; day < 14; day++)
        {
            sim.Live(Mood.Scorched, TimeSpan.FromHours(10), TimeSpan.FromMinutes(1)).Away(TimeSpan.FromHours(14));
            Assert.Equal(GrowthStage.Bloom, sim.Stage);
        }

        sim.Away(TimeSpan.FromDays(60));
        sim.Live(Mood.RootBound, TimeSpan.FromHours(1), TimeSpan.FromMinutes(1));

        Assert.Equal(GrowthStage.Bloom, sim.Stage);
    }

    [Fact]
    public void A_clock_set_before_the_birth_time_reads_as_a_seed_without_failing()
    {
        var tracker = new GrowthTracker();
        var state = PlantState.New("Fern", GrowthSim.Start) with { GrowthPoints = 500 };

        Assert.Equal(GrowthStage.Seed, tracker.StageOf(state, GrowthSim.Start.AddDays(-3)));
    }
}

public class CareStreakTests
{
    [Fact]
    public void The_first_healthy_moment_starts_a_streak_of_one()
    {
        var sim = new GrowthSim().Care();

        Assert.Equal(1, sim.State.CareStreakDays);
        Assert.Equal(new DateOnly(2026, 3, 2), sim.State.LastCareDay);
    }

    [Fact]
    public void A_day_counts_once_however_much_care_it_gets()
    {
        var sim = new GrowthSim().Live(Mood.Thriving, TimeSpan.FromHours(8)).Fix().Fix();

        Assert.Equal(1, sim.State.CareStreakDays);
    }

    [Fact]
    public void Each_day_in_a_row_adds_one()
    {
        var sim = new GrowthSim();
        for (var day = 1; day <= 10; day++)
        {
            sim.Care();
            Assert.Equal(day, sim.State.CareStreakDays);
            sim.GoTo(daysAhead: 1, hour: 9);
        }
    }

    [Fact]
    public void A_fix_counts_as_care_on_a_day_with_no_healthy_time()
    {
        var sim = new GrowthSim().Care().GoTo(1, 9);

        sim.Live(Mood.Wilted, TimeSpan.FromHours(3), TimeSpan.FromMinutes(1));
        Assert.Equal(1, sim.State.CareStreakDays);

        sim.Fix();
        Assert.Equal(2, sim.State.CareStreakDays);
        Assert.Equal(new DateOnly(2026, 3, 3), sim.State.LastCareDay);
    }

    [Fact]
    public void A_bad_day_in_the_middle_does_not_break_the_streak()
    {
        var sim = new GrowthSim().Care().GoTo(1, 9).Care().GoTo(1, 9);
        Assert.Equal(2, sim.State.CareStreakDays);

        // Wednesday: Scorched all day, nothing fixed.
        sim.Live(Mood.Scorched, TimeSpan.FromHours(8), TimeSpan.FromMinutes(1));
        Assert.Equal(2, sim.State.CareStreakDays);

        sim.GoTo(1, 9).Care();
        Assert.Equal(3, sim.State.CareStreakDays);
    }

    [Fact]
    public void A_weekend_away_is_forgiven()
    {
        // Monday to Friday, then nothing on Saturday and Sunday.
        var sim = new GrowthSim();
        for (var day = 0; day < 5; day++)
        {
            sim.Care().GoTo(1, 9);
        }

        Assert.Equal(5, sim.State.CareStreakDays);
        Assert.Equal(new DateOnly(2026, 3, 6), sim.State.LastCareDay);

        sim.GoTo(2, 9).Care();

        Assert.Equal(new DateOnly(2026, 3, 9), sim.State.LastCareDay);
        Assert.Equal(6, sim.State.CareStreakDays);
    }

    [Fact]
    public void A_longer_break_starts_a_new_streak_at_one()
    {
        var sim = new GrowthSim();
        for (var day = 0; day < 5; day++)
        {
            sim.Care().GoTo(1, 9);
        }

        // Last care was Friday; the next is Tuesday (three days missed).
        sim.GoTo(3, 9).Care();

        Assert.Equal(1, sim.State.CareStreakDays);
    }

    [Fact]
    public void After_a_long_break_the_streak_reads_zero_until_the_next_care_day()
    {
        var sim = new GrowthSim();
        for (var day = 0; day < 5; day++)
        {
            sim.Care().GoTo(1, 9);
        }

        sim.GoTo(10, 9).Live(Mood.Wilted, TimeSpan.FromMinutes(10));
        Assert.Equal(0, sim.State.CareStreakDays);

        sim.Live(Mood.Thriving, TimeSpan.FromMinutes(10));
        Assert.Equal(1, sim.State.CareStreakDays);
    }

    [Fact]
    public void A_break_costs_no_points_and_no_stage()
    {
        var sim = new GrowthSim();
        for (var day = 0; day < 8; day++)
        {
            sim.HealthyDay(6);
        }

        var points = sim.State.GrowthPoints;
        Assert.Equal(GrowthStage.Sapling, sim.Stage);

        sim.Away(TimeSpan.FromDays(20)).Care();

        Assert.Equal(1, sim.State.CareStreakDays);
        Assert.True(sim.State.GrowthPoints >= points);
        Assert.Equal(GrowthStage.Sapling, sim.Stage);
    }

    [Fact]
    public void Days_follow_the_local_calendar_of_the_timestamps()
    {
        var sim = new GrowthSim().GoTo(0, 23, 30).Care();
        Assert.Equal(1, sim.State.CareStreakDays);

        // Half an hour later it is tomorrow.
        sim.GoTo(1, 0, 15).Care();

        Assert.Equal(2, sim.State.CareStreakDays);
        Assert.Equal(new DateOnly(2026, 3, 3), sim.State.LastCareDay);
    }

    [Fact]
    public void A_session_running_past_midnight_counts_for_both_days()
    {
        var sim = new GrowthSim().GoTo(0, 22).Live(Mood.Thriving, TimeSpan.FromHours(4));

        Assert.Equal(2, sim.State.CareStreakDays);
        Assert.Equal(4.0, sim.State.GrowthPoints, 6);
    }

    [Fact]
    public void A_clock_stepping_back_changes_nothing()
    {
        var sim = new GrowthSim();
        for (var day = 0; day < 4; day++)
        {
            sim.Care().GoTo(1, 9);
        }

        var lastCare = sim.State.LastCareDay;
        sim.GoTo(-3, 9).Care();

        Assert.Equal(4, sim.State.CareStreakDays);
        Assert.Equal(lastCare, sim.State.LastCareDay);
    }
}

public class StreakUnlockTests
{
    private static GrowthSim AfterStreakOf(int days)
    {
        var sim = new GrowthSim();
        for (var day = 0; day < days; day++)
        {
            if (day > 0)
            {
                sim.GoTo(1, 9);
            }

            sim.Care();
        }

        return sim;
    }

    [Fact]
    public void The_default_unlocks_are_pots_leaf_colours_and_a_flower()
    {
        var unlocks = GrowthRules.Default.Unlocks;

        Assert.Equal(unlocks.Count, unlocks.Select(u => u.Id).Distinct().Count());
        Assert.Contains(unlocks, u => u.Id.StartsWith("pot.", StringComparison.Ordinal));
        Assert.Contains(unlocks, u => u.Id.StartsWith("leaf.", StringComparison.Ordinal));
        Assert.Single(unlocks, u => u.Id.StartsWith("flower.", StringComparison.Ordinal));
        Assert.All(unlocks, u => Assert.True(u.StreakDays > 1));
        Assert.All(unlocks, u => Assert.False(string.IsNullOrWhiteSpace(u.DisplayName)));
    }

    [Fact]
    public void Nothing_unlocks_before_the_first_milestone()
    {
        Assert.Empty(AfterStreakOf(2).State.Unlocks);
    }

    [Theory]
    [InlineData(3, new[] { "pot.speckled" })]
    [InlineData(6, new[] { "pot.speckled" })]
    [InlineData(7, new[] { "pot.speckled", "leaf.mint" })]
    [InlineData(14, new[] { "pot.speckled", "leaf.mint", "pot.striped" })]
    [InlineData(21, new[] { "pot.speckled", "leaf.mint", "pot.striped", "leaf.amber" })]
    [InlineData(30, new[] { "pot.speckled", "leaf.mint", "pot.striped", "leaf.amber", "flower.daisy" })]
    [InlineData(45, new[] { "pot.speckled", "leaf.mint", "pot.striped", "leaf.amber", "flower.daisy" })]
    public void Unlocks_arrive_as_the_streak_reaches_each_milestone(int streakDays, string[] expected)
    {
        var sim = AfterStreakOf(streakDays);

        Assert.Equal(streakDays, sim.State.CareStreakDays);
        Assert.Equal(expected, sim.State.Unlocks);
    }

    [Fact]
    public void Unlocks_are_kept_when_the_streak_ends()
    {
        var sim = AfterStreakOf(7);

        sim.GoTo(15, 9).Live(Mood.Wilted, TimeSpan.FromMinutes(5));
        Assert.Equal(0, sim.State.CareStreakDays);
        Assert.Equal(["pot.speckled", "leaf.mint"], sim.State.Unlocks);

        sim.Care();
        Assert.Equal(["pot.speckled", "leaf.mint"], sim.State.Unlocks);
    }

    [Fact]
    public void Reaching_a_milestone_again_does_not_unlock_it_twice()
    {
        var sim = AfterStreakOf(4);
        sim.GoTo(10, 9);
        for (var day = 0; day < 8; day++)
        {
            sim.Care().GoTo(1, 9);
        }

        Assert.Equal(8, sim.State.CareStreakDays);
        Assert.Equal(["pot.speckled", "leaf.mint"], sim.State.Unlocks);
    }

    [Fact]
    public void Unlocks_already_owned_from_elsewhere_are_kept_and_not_repeated()
    {
        var tracker = new GrowthTracker();
        var state = PlantState.New("Fern", GrowthSim.Start) with
        {
            CareStreakDays = 6,
            LastCareDay = new DateOnly(2026, 3, 1),
            Unlocks = ["gift.ribbon", "leaf.mint"],
        };

        var after = tracker.RecordFix(state, GrowthSim.AnyFix, GrowthSim.Start);

        Assert.Equal(7, after.CareStreakDays);
        Assert.Equal(["gift.ribbon", "leaf.mint", "pot.speckled"], after.Unlocks);
    }

    [Fact]
    public void A_fix_can_be_what_reaches_a_milestone()
    {
        var sim = AfterStreakOf(2);

        sim.GoTo(1, 9).Live(Mood.RootBound, TimeSpan.FromMinutes(5)).Fix();

        Assert.Equal(3, sim.State.CareStreakDays);
        Assert.Equal(["pot.speckled"], sim.State.Unlocks);
    }
}

public class GrowthProgressTests
{
    [Fact]
    public void A_new_plant_knows_what_the_first_step_needs()
    {
        var sim = new GrowthSim();

        var progress = sim.Tracker.ProgressOf(sim.State, sim.Clock.Now);

        Assert.Equal(GrowthStage.Seed, progress.Stage);
        Assert.Equal(GrowthStage.Sprout, progress.NextStage);
        Assert.Equal(4.0, progress.PointsStillNeeded, 6);
        Assert.Equal(TimeSpan.FromDays(1), progress.TimeStillNeeded);
        Assert.Equal("pot.speckled", progress.NextUnlock?.Id);
        Assert.Equal(3, progress.NextUnlock?.StreakDays);
    }

    [Fact]
    public void Shows_only_what_is_still_missing()
    {
        // Three days old with 10 points: a Sprout that has the days for nothing more yet.
        var sim = new GrowthSim();
        sim.State = sim.State with { GrowthPoints = 10, Unlocks = ["pot.speckled"] };
        sim.Away(TimeSpan.FromDays(3));

        var progress = sim.Tracker.ProgressOf(sim.State, sim.Clock.Now);

        Assert.Equal(GrowthStage.Sprout, progress.Stage);
        Assert.Equal(GrowthStage.Sapling, progress.NextStage);
        Assert.Equal(18.0, progress.PointsStillNeeded, 6);
        Assert.Equal(TimeSpan.FromDays(4), progress.TimeStillNeeded);
        Assert.Equal("leaf.mint", progress.NextUnlock?.Id);
    }

    [Fact]
    public void Old_enough_but_short_of_points_needs_only_points()
    {
        var sim = new GrowthSim();
        sim.State = sim.State with { GrowthPoints = 100 };
        sim.Away(TimeSpan.FromDays(45));

        var progress = sim.Tracker.ProgressOf(sim.State, sim.Clock.Now);

        Assert.Equal(GrowthStage.Sapling, progress.Stage);
        Assert.Equal(GrowthStage.Bloom, progress.NextStage);
        Assert.Equal(20.0, progress.PointsStillNeeded, 6);
        Assert.Equal(TimeSpan.Zero, progress.TimeStillNeeded);
    }

    [Fact]
    public void A_plant_in_bloom_with_everything_unlocked_has_nothing_left_to_reach()
    {
        var sim = new GrowthSim();
        sim.State = sim.State with
        {
            GrowthPoints = 400,
            Unlocks = GrowthRules.Default.Unlocks.Select(u => u.Id).ToList(),
        };
        sim.Away(TimeSpan.FromDays(90));

        var progress = sim.Tracker.ProgressOf(sim.State, sim.Clock.Now);

        Assert.Equal(GrowthStage.Bloom, progress.Stage);
        Assert.Null(progress.NextStage);
        Assert.Equal(0, progress.PointsStillNeeded);
        Assert.Equal(TimeSpan.Zero, progress.TimeStillNeeded);
        Assert.Null(progress.NextUnlock);
    }
}
