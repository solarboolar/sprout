using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.Core.Actions;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Signals;

namespace Sprout.Windows.Tests.App;

/// <summary>What the flyout shows for each mood, worked out from the simulated scenarios.</summary>
public class FlyoutStateTests
{
    [Theory]
    [InlineData(Mood.Thriving)]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    [InlineData(Mood.RootBound)]
    public void Every_mood_shows_four_gauges_with_a_reason_each(Mood mood)
    {
        var state = StateFor(mood);

        Assert.Equal(mood, state.Mood);
        Assert.Equal([Vital.Memory, Vital.Heat, Vital.Battery, Vital.Space], state.Gauges.Select(g => g.Vital));
        Assert.All(state.Gauges, gauge =>
        {
            Assert.False(string.IsNullOrWhiteSpace(gauge.Reason));
            Assert.False(string.IsNullOrWhiteSpace(gauge.LevelText));
            Assert.InRange(gauge.Percent, 0, 100);
        });
        Assert.False(string.IsNullOrWhiteSpace(state.Summary));
    }

    [Fact]
    public void Thriving_has_no_problem_card_and_nothing_to_explain()
    {
        var state = StateFor(Mood.Thriving);

        Assert.Null(state.Problem);
        Assert.Null(state.Why);
        Assert.All(state.Gauges, gauge => Assert.Equal(VitalLevel.Normal, gauge.Level));
    }

    [Fact]
    public void Wilted_names_the_app_using_the_most_memory_and_offers_a_restart()
    {
        var state = StateFor(Mood.Wilted);

        Assert.Equal("BigBrowser", state.Problem!.Headline);
        Assert.IsType<RestartAppFix>(state.Problem.Fix);
        Assert.Equal("Restart BigBrowser", state.Problem.FixLabel);
        Assert.Equal(VitalLevel.Bad, state.Gauges.Single(g => g.Vital == Vital.Memory).Level);
        Assert.Equal("Needs care", state.Gauges.Single(g => g.Vital == Vital.Memory).LevelText);
    }

    [Fact]
    public void Scorched_names_the_busiest_app_and_offers_to_quit_it()
    {
        var state = StateFor(Mood.Scorched);

        Assert.Equal("VideoTool", state.Problem!.Headline);
        Assert.IsType<QuitAppFix>(state.Problem.Fix);
        Assert.Equal(VitalLevel.Bad, state.Gauges.Single(g => g.Vital == Vital.Heat).Level);
        Assert.Equal(96, state.Gauges.Single(g => g.Vital == Vital.Heat).Percent, 3);
    }

    [Fact]
    public void Drowsy_shows_the_charge_and_points_at_energy_saver()
    {
        var state = StateFor(Mood.Drowsy);
        var battery = state.Gauges.Single(g => g.Vital == Vital.Battery);

        Assert.True(battery.HasValue);
        Assert.Equal(14, battery.Percent, 3);
        Assert.Equal(VitalLevel.Bad, battery.Level);
        Assert.IsType<OpenEnergySaverFix>(state.Problem!.Fix);
    }

    [Fact]
    public void Root_bound_blames_no_app_and_offers_no_fix()
    {
        var state = StateFor(Mood.RootBound);

        Assert.Equal("The system drive is nearly full", state.Problem!.Headline);
        Assert.False(state.Problem.HasFix);
        Assert.NotNull(state.Why);
        Assert.True(state.Gauges.Single(g => g.Vital == Vital.Space).Percent > 95);
    }

    [Theory]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    [InlineData(Mood.RootBound)]
    public void Every_bad_mood_can_explain_itself_with_numbers(Mood mood)
    {
        var state = StateFor(mood);

        Assert.NotNull(state.Why);
        Assert.False(string.IsNullOrWhiteSpace(state.Why.Summary));
        Assert.NotEmpty(state.Why.Facts);
        Assert.Contains(state.Why.Facts, fact => fact.Threshold is not null);
    }

    [Fact]
    public void A_pc_without_a_battery_shows_an_empty_battery_gauge_not_a_verdict()
    {
        var battery = StateFor(Mood.Thriving).Gauges.Single(g => g.Vital == Vital.Battery);

        Assert.False(battery.HasValue);
        Assert.Equal(0, battery.Percent);
        Assert.Equal(FlyoutState.NothingToMeasure, battery.LevelText);
        Assert.DoesNotContain("Fine", battery.AccessibleName);
    }

    [Fact]
    public void The_stage_line_counts_days_from_one()
    {
        using var sampler = new SimulatedSampler(Mood.Thriving);
        var (snapshot, result) = sampler.Sample(TimeSpan.Zero);

        var bornToday = FlyoutState.From(new HealthUpdate(snapshot, result, PlantState.New("Fern", result.At), GrowthStage.Seed), "Fern");
        var bornLastWeek = FlyoutState.From(new HealthUpdate(snapshot, result, PlantState.New("Fern", result.At.AddDays(-7.5)), GrowthStage.Sapling), "Fern");

        Assert.Equal("Seed stage · day 1", bornToday.StageLine);
        Assert.Equal("Sapling stage · day 8", bornLastWeek.StageLine);
    }

    [Fact]
    public void The_tooltip_is_the_name_and_the_summary()
    {
        var state = StateFor(Mood.Thriving, "Fern");

        Assert.Equal("Fern: " + state.Summary, state.Tooltip);
    }

    [Fact]
    public void A_long_tooltip_is_cut_to_what_windows_can_show()
    {
        var state = StateFor(Mood.Thriving) with { Summary = new string('x', 300) };

        Assert.Equal(127, state.Tooltip.Length);
        Assert.EndsWith("…", state.Tooltip);
    }

    [Fact]
    public void A_missing_reading_shows_an_empty_gauge()
    {
        using var sampler = new SimulatedSampler(Mood.Thriving);
        var (snapshot, result) = sampler.Sample(TimeSpan.Zero);
        var blind = snapshot with
        {
            Memory = snapshot.Memory with { TotalPhysicalBytes = 0, AvailablePhysicalBytes = 0 },
            SystemDisk = new DiskReading(snapshot.At, @"C:\", 0, 0),
        };

        var state = FlyoutState.From(new HealthUpdate(blind, result, PlantState.New("Fern", result.At), GrowthStage.Seed), "Fern");

        Assert.False(state.Gauges.Single(g => g.Vital == Vital.Memory).HasValue);
        Assert.False(state.Gauges.Single(g => g.Vital == Vital.Space).HasValue);
    }

    internal static FlyoutState StateFor(Mood mood, string name = "Sprout") => FlyoutState.From(UpdateFor(mood, name), name);

    internal static HealthUpdate UpdateFor(Mood mood, string name = "Sprout", GrowthStage stage = GrowthStage.Sprout)
    {
        using var sampler = new SimulatedSampler(mood);
        var (snapshot, result) = sampler.Sample(TimeSpan.Zero);
        return new HealthUpdate(snapshot, result, PlantState.New(name, result.At), stage);
    }
}
