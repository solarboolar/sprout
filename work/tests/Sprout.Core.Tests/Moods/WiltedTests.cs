using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

public class WiltedTests : MoodEngineTestBase
{
    private static readonly TimeSpan Sustain = Defaults.WiltedSustain;
    private static readonly TimeSpan RecoverSustain = Defaults.WiltedRecoverSustain;

    [Fact]
    public void Low_memory_only_wilts_after_the_sustain_time()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);

        Assert.Equal(Mood.Thriving, Update().Mood);
        Assert.Equal(Mood.Thriving, Hold(Sustain - Tick).Mood);
        Assert.Equal(Mood.Wilted, Hold(Tick).Mood);
    }

    [Fact]
    public void High_commit_alone_is_enough_alongside_low_free_memory()
    {
        SetMemory(availablePercent: 6, commitPercent: 94, hardFaultsPerSecond: 5);

        Update();
        Assert.Equal(Mood.Wilted, Hold(Sustain).Mood);
    }

    [Fact]
    public void Heavy_paging_alone_is_enough_alongside_low_free_memory()
    {
        SetMemory(availablePercent: 6, commitPercent: 40, hardFaultsPerSecond: 1200);

        Update();
        Assert.Equal(Mood.Wilted, Hold(Sustain).Mood);
    }

    [Fact]
    public void Low_free_memory_without_commit_pressure_or_paging_is_fine()
    {
        SetMemory(availablePercent: 6, commitPercent: 40, hardFaultsPerSecond: 5);

        Update();
        var results = HoldAll(TimeSpan.FromMinutes(10));

        Assert.All(results, r => Assert.Equal(Mood.Thriving, r.Mood));
        Assert.Equal(VitalLevel.Normal, VitalOf(results[^1], Vital.Memory).Level);
    }

    [Fact]
    public void Commit_pressure_and_paging_with_plenty_of_free_memory_is_fine()
    {
        SetMemory(availablePercent: 30, commitPercent: 94, hardFaultsPerSecond: 1200);

        Update();
        Assert.Equal(Mood.Thriving, Hold(TimeSpan.FromMinutes(10)).Mood);
    }

    [Theory]
    [InlineData(10, 94, 1200)] // free memory exactly at the limit
    [InlineData(6, 90, 500)] // commit and paging exactly at their limits
    public void Values_exactly_at_a_limit_do_not_trigger(double available, double commit, double faults)
    {
        SetMemory(available, commit, faults);

        Update();
        Assert.Equal(Mood.Thriving, Hold(TimeSpan.FromMinutes(10)).Mood);
    }

    [Fact]
    public void A_break_in_the_low_memory_restarts_the_timer()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        Update();
        Hold(TimeSpan.FromSeconds(90));

        Scenarios.Apply(Sensors, Mood.Thriving);
        Hold(Tick);

        Scenarios.Apply(Sensors, Mood.Wilted);
        Hold(Tick); // the timer starts again here
        Assert.Equal(Mood.Thriving, Hold(Sustain - Tick).Mood);
        Assert.Equal(Mood.Wilted, Hold(Tick).Mood);
    }

    [Fact]
    public void Recovers_once_memory_has_been_back_for_the_recover_time()
    {
        Enter(Mood.Wilted);

        Scenarios.Apply(Sensors, Mood.Thriving);
        Assert.Equal(Mood.Wilted, Hold(Tick).Mood); // recovery timer starts here
        Assert.Equal(Mood.Wilted, Hold(RecoverSustain - Tick).Mood);
        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void Stays_wilted_between_the_enter_and_recover_levels()
    {
        Enter(Mood.Wilted);

        // 12% free: no longer under the 10% trigger, but not over the 15% recovery level either.
        SetMemory(availablePercent: 12, commitPercent: 40, hardFaultsPerSecond: 5);
        var results = HoldAll(TimeSpan.FromMinutes(10));

        Assert.All(results, r => Assert.Equal(Mood.Wilted, r.Mood));
    }

    [Fact]
    public void Free_memory_exactly_at_the_recover_level_does_not_recover()
    {
        Enter(Mood.Wilted);

        SetMemory(availablePercent: 15, commitPercent: 40, hardFaultsPerSecond: 5);

        Assert.Equal(Mood.Wilted, Hold(TimeSpan.FromMinutes(10)).Mood);
    }

    [Fact]
    public void A_dip_during_recovery_restarts_the_recovery_timer()
    {
        Enter(Mood.Wilted);

        SetMemory(availablePercent: 50, commitPercent: 40, hardFaultsPerSecond: 5);
        Hold(TimeSpan.FromSeconds(30));

        SetMemory(availablePercent: 12, commitPercent: 40, hardFaultsPerSecond: 5);
        Hold(Tick);

        SetMemory(availablePercent: 50, commitPercent: 40, hardFaultsPerSecond: 5);
        Hold(Tick); // the recovery timer starts again here
        Assert.Equal(Mood.Wilted, Hold(RecoverSustain - Tick).Mood);
        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void Hovering_around_the_enter_level_never_wilts()
    {
        Update();
        var moods = new List<Mood>();
        for (var i = 0; i < 120; i++)
        {
            SetMemory(availablePercent: i % 2 == 0 ? 9 : 11);
            moods.Add(Hold(Tick).Mood);
        }

        Assert.All(moods, m => Assert.Equal(Mood.Thriving, m));
    }

    [Fact]
    public void Hovering_around_the_recover_level_stays_wilted()
    {
        Enter(Mood.Wilted);

        var moods = new List<Mood>();
        for (var i = 0; i < 120; i++)
        {
            SetMemory(availablePercent: i % 2 == 0 ? 16 : 14, commitPercent: 40, hardFaultsPerSecond: 5);
            moods.Add(Hold(Tick).Mood);
        }

        Assert.All(moods, m => Assert.Equal(Mood.Wilted, m));
    }

    [Fact]
    public void Uses_the_thresholds_it_was_given()
    {
        Engine = new MoodEngine(Clock, new Thresholds
        {
            WiltedAvailablePercentBelow = 30,
            WiltedCommitPercentAbove = 50,
            WiltedSustain = TimeSpan.FromSeconds(20),
        });
        SetMemory(availablePercent: 25, commitPercent: 60, hardFaultsPerSecond: 0);

        Update();
        Assert.Equal(Mood.Thriving, Hold(TimeSpan.FromSeconds(15)).Mood);
        Assert.Equal(Mood.Wilted, Hold(Tick).Mood);
    }

    [Fact]
    public void A_missing_memory_reading_is_never_a_problem()
    {
        Sensors.Memory = new(default, 0, 0, 0, 0, 0);

        Update();
        var result = Hold(TimeSpan.FromMinutes(10));

        Assert.Equal(Mood.Thriving, result.Mood);
        Assert.Equal(VitalLevel.Normal, VitalOf(result, Vital.Memory).Level);
    }
}
