using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

public class ScorchedTests : MoodEngineTestBase
{
    private static readonly TimeSpan CpuSustain = Defaults.ScorchedCpuSustain;
    private static readonly TimeSpan ThrottleSustain = Defaults.ScorchedThrottleSustain;
    private static readonly TimeSpan RecoverSustain = Defaults.ScorchedRecoverSustain;

    [Fact]
    public void Flat_out_cpu_scorches_after_five_minutes()
    {
        SetCpu(96, performancePercent: 100);

        Assert.Equal(Mood.Thriving, Update().Mood);
        Assert.Equal(Mood.Thriving, Hold(CpuSustain - Tick).Mood);
        Assert.Equal(Mood.Scorched, Hold(Tick).Mood);
    }

    [Fact]
    public void Busy_and_throttled_scorches_after_two_minutes()
    {
        Scenarios.Apply(Sensors, Mood.Scorched); // 96% CPU, running at 55% speed

        Assert.Equal(Mood.Thriving, Update().Mood);
        Assert.Equal(Mood.Thriving, Hold(ThrottleSustain - Tick).Mood);
        Assert.Equal(Mood.Scorched, Hold(Tick).Mood);
    }

    [Fact]
    public void Busy_below_the_cpu_limit_scorches_only_when_throttled()
    {
        SetCpu(70, performancePercent: 100);
        Update();
        Assert.Equal(Mood.Thriving, Hold(TimeSpan.FromMinutes(10)).Mood);

        SetCpu(70, performancePercent: 55);
        Hold(Tick); // the throttle timer starts here
        Assert.Equal(Mood.Thriving, Hold(ThrottleSustain - Tick).Mood);
        Assert.Equal(Mood.Scorched, Hold(Tick).Mood);
    }

    [Fact]
    public void A_slow_processor_on_an_idle_pc_is_just_power_saving()
    {
        SetCpu(12, performancePercent: 40);

        Update();
        var result = Hold(TimeSpan.FromMinutes(10));

        Assert.Equal(Mood.Thriving, result.Mood);
        Assert.Equal(VitalLevel.Normal, VitalOf(result, Vital.Heat).Level);
    }

    [Fact]
    public void Unknown_processor_speed_never_counts_as_throttling()
    {
        SetCpu(70, performancePercent: null);

        Update();
        Assert.Equal(Mood.Thriving, Hold(TimeSpan.FromMinutes(10)).Mood);
    }

    [Theory]
    [InlineData(85, 100)] // CPU exactly at the limit
    [InlineData(70, 70)] // speed exactly at the limit
    public void Values_exactly_at_a_limit_do_not_trigger(double cpu, double performance)
    {
        SetCpu(cpu, performance);

        Update();
        Assert.Equal(Mood.Thriving, Hold(TimeSpan.FromMinutes(10)).Mood);
    }

    [Fact]
    public void A_short_drop_restarts_the_cpu_timer()
    {
        SetCpu(96);
        Update();
        Hold(TimeSpan.FromMinutes(4));

        SetCpu(50);
        Hold(Tick);

        SetCpu(96);
        Hold(Tick); // the timer starts again here
        Assert.Equal(Mood.Thriving, Hold(CpuSustain - Tick).Mood);
        Assert.Equal(Mood.Scorched, Hold(Tick).Mood);
    }

    [Fact]
    public void Spiky_cpu_never_scorches()
    {
        Update();
        var moods = new List<Mood>();
        for (var i = 0; i < 240; i++)
        {
            SetCpu(i % 2 == 0 ? 96 : 50, performancePercent: i % 2 == 0 ? 55 : 100);
            moods.Add(Hold(Tick).Mood);
        }

        Assert.All(moods, m => Assert.Equal(Mood.Thriving, m));
    }

    [Fact]
    public void Recovers_once_cpu_has_been_calm_for_a_minute()
    {
        Enter(Mood.Scorched);

        SetCpu(40);
        Assert.Equal(Mood.Scorched, Hold(Tick).Mood); // recovery timer starts here
        Assert.Equal(Mood.Scorched, Hold(RecoverSustain - Tick).Mood);
        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void Stays_scorched_between_the_recover_and_enter_levels()
    {
        Enter(Mood.Scorched);

        // 70% and no longer throttled: under the 85% trigger but not under the 60% recovery level.
        SetCpu(70, performancePercent: 100);
        var results = HoldAll(TimeSpan.FromMinutes(10));

        Assert.All(results, r => Assert.Equal(Mood.Scorched, r.Mood));
    }

    [Fact]
    public void Cpu_exactly_at_the_recover_level_does_not_recover()
    {
        Enter(Mood.Scorched);

        SetCpu(60);

        Assert.Equal(Mood.Scorched, Hold(TimeSpan.FromMinutes(10)).Mood);
    }

    [Fact]
    public void A_bump_during_recovery_restarts_the_recovery_timer()
    {
        Enter(Mood.Scorched);

        SetCpu(40);
        Hold(TimeSpan.FromSeconds(30));

        SetCpu(70);
        Hold(Tick);

        SetCpu(40);
        Hold(Tick); // the recovery timer starts again here
        Assert.Equal(Mood.Scorched, Hold(RecoverSustain - Tick).Mood);
        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void Hovering_around_the_recover_level_stays_scorched()
    {
        Enter(Mood.Scorched);

        var moods = new List<Mood>();
        for (var i = 0; i < 120; i++)
        {
            SetCpu(i % 2 == 0 ? 55 : 65);
            moods.Add(Hold(Tick).Mood);
        }

        Assert.All(moods, m => Assert.Equal(Mood.Scorched, m));
    }

    [Fact]
    public void Scorching_again_after_recovery_needs_the_full_time_again()
    {
        Enter(Mood.Scorched);
        SetCpu(40);
        Assert.Equal(Mood.Thriving, Hold(TimeSpan.FromMinutes(2)).Mood);

        SetCpu(96);
        Hold(Tick); // the timer starts here
        Assert.Equal(Mood.Thriving, Hold(CpuSustain - Tick).Mood);
        Assert.Equal(Mood.Scorched, Hold(Tick).Mood);
    }
}
