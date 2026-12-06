using Sprout.Core.Moods;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

public class DrowsyTests : MoodEngineTestBase
{
    [Fact]
    public void Low_battery_while_unplugged_is_drowsy_straight_away()
    {
        Scenarios.Apply(Sensors, Mood.Drowsy);

        Assert.Equal(Mood.Drowsy, Update().Mood);
    }

    [Fact]
    public void A_pc_without_a_battery_is_never_drowsy()
    {
        Sensors.Battery = BatteryReading.None(default);

        var result = Update();

        Assert.Equal(Mood.Thriving, result.Mood);
        Assert.Equal(VitalLevel.Normal, VitalOf(result, Vital.Battery).Level);
    }

    [Theory]
    [InlineData(true, true)] // plugged in and charging
    [InlineData(false, true)] // plugged in, held at a charge limit
    public void Low_battery_while_plugged_in_is_fine(bool charging, bool onAc)
    {
        SetBattery(14, charging, onAc);

        Assert.Equal(Mood.Thriving, Update().Mood);
    }

    [Fact]
    public void Battery_exactly_at_the_limit_is_fine()
    {
        SetBattery(20);

        Assert.Equal(Mood.Thriving, Update().Mood);
    }

    [Fact]
    public void An_unknown_charge_level_is_never_a_problem()
    {
        SetBattery(null);

        Assert.Equal(Mood.Thriving, Update().Mood);
    }

    [Fact]
    public void Recovers_as_soon_as_it_charges()
    {
        Enter(Mood.Drowsy);

        SetBattery(14, charging: true, onAc: true);

        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void Recovers_when_the_charge_is_back_over_the_recover_level()
    {
        Enter(Mood.Drowsy);

        SetBattery(26);

        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(22)]
    [InlineData(25)]
    public void Stays_drowsy_between_the_enter_and_recover_levels(double charge)
    {
        Enter(Mood.Drowsy);

        SetBattery(charge);
        var results = HoldAll(TimeSpan.FromMinutes(5));

        Assert.All(results, r => Assert.Equal(Mood.Drowsy, r.Mood));
    }

    [Fact]
    public void The_band_between_the_levels_does_not_start_drowsiness()
    {
        SetBattery(22);

        Update();
        Assert.Equal(Mood.Thriving, Hold(TimeSpan.FromMinutes(5)).Mood);
    }

    [Fact]
    public void A_charge_reading_that_wobbles_around_the_enter_level_does_not_flicker()
    {
        SetBattery(19);
        Assert.Equal(Mood.Drowsy, Update().Mood);

        var moods = new List<Mood>();
        for (var i = 0; i < 60; i++)
        {
            SetBattery(i % 2 == 0 ? 20 : 19);
            moods.Add(Hold(Tick).Mood);
        }

        Assert.All(moods, m => Assert.Equal(Mood.Drowsy, m));
    }
}
