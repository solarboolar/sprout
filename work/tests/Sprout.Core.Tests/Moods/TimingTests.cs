using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

/// <summary>What happens when time doesn't flow in neat 5-second ticks.</summary>
public class TimingTests : MoodEngineTestBase
{
    [Fact]
    public void Time_asleep_does_not_count_towards_a_sustain_time()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        Update();
        Hold(TimeSpan.FromMinutes(1));

        Clock.Advance(TimeSpan.FromHours(8)); // lid closed
        Assert.Equal(Mood.Thriving, Update().Mood); // the timer starts again here

        Assert.Equal(Mood.Thriving, Hold(Defaults.WiltedSustain - Tick).Mood);
        Assert.Equal(Mood.Wilted, Hold(Tick).Mood);
    }

    [Fact]
    public void Time_asleep_does_not_count_towards_recovery_either()
    {
        Enter(Mood.Wilted);
        Scenarios.Apply(Sensors, Mood.Thriving);
        Hold(TimeSpan.FromSeconds(30));

        Clock.Advance(TimeSpan.FromHours(8));
        Assert.Equal(Mood.Wilted, Update().Mood); // the recovery timer starts again here

        Assert.Equal(Mood.Wilted, Hold(Defaults.WiltedRecoverSustain - Tick).Mood);
        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void A_mood_survives_sleep_but_its_duration_starts_over()
    {
        Enter(Mood.Wilted);

        Clock.Advance(TimeSpan.FromHours(8));
        var result = Update();

        Assert.Equal(Mood.Wilted, result.Mood);
        Assert.Equal(TimeSpan.Zero, result.Explanation!.SustainedFor);
        Assert.Equal(TimeSpan.FromMinutes(1), Hold(TimeSpan.FromMinutes(1)).Explanation!.SustainedFor);
    }

    [Fact]
    public void A_gap_up_to_the_allowed_size_is_treated_as_continuous()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        Update();

        Clock.Advance(new MoodEngineOptions().MaxSampleGap);

        Assert.Equal(Mood.Wilted, Update().Mood);
    }

    [Fact]
    public void The_allowed_gap_can_be_changed()
    {
        Engine = new MoodEngine(Clock, options: new MoodEngineOptions { MaxSampleGap = TimeSpan.FromSeconds(10) });
        Scenarios.Apply(Sensors, Mood.Wilted);
        Update();
        Hold(TimeSpan.FromMinutes(1));

        Clock.Advance(TimeSpan.FromSeconds(15));
        Update(); // too long a gap: the timer starts again here

        Assert.Equal(Mood.Thriving, Hold(Defaults.WiltedSustain - Tick).Mood);
        Assert.Equal(Mood.Wilted, Hold(Tick).Mood);
    }

    [Fact]
    public void A_clock_set_backwards_restarts_the_timers_instead_of_confusing_them()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        Update();
        Hold(TimeSpan.FromMinutes(1));

        Clock.Set(Start - TimeSpan.FromHours(1));
        Assert.Equal(Mood.Thriving, Update().Mood);

        Assert.Equal(Mood.Thriving, Hold(Defaults.WiltedSustain - Tick).Mood);
        Assert.Equal(Mood.Wilted, Hold(Tick).Mood);
    }

    [Fact]
    public void A_clock_set_backwards_never_gives_a_negative_duration()
    {
        Enter(Mood.Wilted);

        Clock.Set(Start - TimeSpan.FromHours(1));
        var result = Update();

        Assert.Equal(Mood.Wilted, result.Mood);
        Assert.Equal(TimeSpan.Zero, result.Explanation!.SustainedFor);
    }

    [Fact]
    public void Slower_sampling_still_honours_the_sustain_time()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        Update();

        Clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(Mood.Thriving, Update().Mood);

        Clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(Mood.Wilted, Update().Mood);
    }

    [Fact]
    public void A_zero_sustain_time_acts_on_the_first_reading()
    {
        Engine = new MoodEngine(Clock, new Thresholds { WiltedSustain = TimeSpan.Zero });
        Scenarios.Apply(Sensors, Mood.Wilted);

        Assert.Equal(Mood.Wilted, Update().Mood);
    }

    [Fact]
    public void Rejects_a_missing_snapshot_or_clock()
    {
        Assert.Throws<ArgumentNullException>(() => Engine.Update(null!));
        Assert.Throws<ArgumentNullException>(() => new MoodEngine(null!));
    }
}
