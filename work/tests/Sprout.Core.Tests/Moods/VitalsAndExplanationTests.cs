using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

public class VitalsAndExplanationTests : MoodEngineTestBase
{
    [Theory]
    [InlineData(Mood.Thriving)]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    [InlineData(Mood.RootBound)]
    public void Every_result_has_the_four_vitals_in_order_with_a_reason_and_a_summary(Mood mood)
    {
        var result = Enter(mood);

        Assert.Equal(4, result.Vitals.Count);
        Assert.Equal(Vital.Memory, result.Vitals[0].Vital);
        Assert.Equal(Vital.Heat, result.Vitals[1].Vital);
        Assert.Equal(Vital.Battery, result.Vitals[2].Vital);
        Assert.Equal(Vital.Space, result.Vitals[3].Vital);
        Assert.All(result.Vitals, v => Assert.False(string.IsNullOrWhiteSpace(v.Reason)));
        Assert.False(string.IsNullOrWhiteSpace(result.Summary));
        Assert.Equal(Clock.Now, result.At);
    }

    [Fact]
    public void All_vitals_are_normal_when_thriving()
    {
        var result = Update();

        Assert.All(result.Vitals, v => Assert.Equal(VitalLevel.Normal, v.Level));
        Assert.Equal("All good.", result.Summary);
        Assert.Null(result.Explanation);
    }

    [Fact]
    public void Reason_lines_show_the_numbers()
    {
        var result = Update();

        Assert.Equal("8 GB free of 16 GB", VitalOf(result, Vital.Memory).Reason);
        Assert.Equal("CPU at 12%", VitalOf(result, Vital.Heat).Reason);
        Assert.Equal("No battery", VitalOf(result, Vital.Battery).Reason);
        Assert.Equal("200 GB free of 500 GB", VitalOf(result, Vital.Space).Reason);
    }

    [Fact]
    public void Reason_lines_for_trouble()
    {
        Scenarios.Apply(Sensors, Mood.Scorched);
        SetBattery(14);
        SetDisk(500, 6.5);

        var result = Update();

        Assert.Equal("CPU at 96%, slowed to 55% speed", VitalOf(result, Vital.Heat).Reason);
        Assert.Equal("14%, on battery", VitalOf(result, Vital.Battery).Reason);
        Assert.Equal("6.5 GB free of 500 GB", VitalOf(result, Vital.Space).Reason);
    }

    [Theory]
    [InlineData(80.0, true, true, "80%, charging")]
    [InlineData(100.0, false, true, "100%, plugged in")]
    [InlineData(55.0, false, false, "55%, on battery")]
    [InlineData(null, false, false, "Charge level not available")]
    public void Battery_reason_lines(double? charge, bool charging, bool onAc, string expected)
    {
        SetBattery(charge, charging, onAc);

        Assert.Equal(expected, VitalOf(Update(), Vital.Battery).Reason);
    }

    [Fact]
    public void Missing_readings_say_so()
    {
        Sensors.Memory = new(default, 0, 0, 0, 0, 0);
        Sensors.Disk = new(default, @"C:\", 0, 0);

        var result = Update();

        Assert.Equal("Not available", VitalOf(result, Vital.Memory).Reason);
        Assert.Equal("Not available", VitalOf(result, Vital.Space).Reason);
    }

    [Fact]
    public void A_vital_is_on_watch_while_its_problem_is_too_new_to_change_the_mood()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);

        var first = Update();
        Assert.Equal(Mood.Thriving, first.Mood);
        Assert.Equal(VitalLevel.Watch, VitalOf(first, Vital.Memory).Level);
        Assert.Equal(VitalLevel.Normal, VitalOf(first, Vital.Heat).Level);
        Assert.Contains("memory", first.Summary);

        var later = Hold(Defaults.WiltedSustain - Tick);
        Assert.Equal(VitalLevel.Watch, VitalOf(later, Vital.Memory).Level);

        var wilted = Hold(Tick);
        Assert.Equal(VitalLevel.Bad, VitalOf(wilted, Vital.Memory).Level);
    }

    [Fact]
    public void Heat_is_on_watch_while_either_timer_is_running()
    {
        SetCpu(96);
        Assert.Equal(VitalLevel.Watch, VitalOf(Update(), Vital.Heat).Level);

        SetCpu(70, performancePercent: 55);
        Assert.Equal(VitalLevel.Watch, VitalOf(Hold(Tick), Vital.Heat).Level);

        SetCpu(70, performancePercent: 100);
        Assert.Equal(VitalLevel.Normal, VitalOf(Hold(Tick), Vital.Heat).Level);
    }

    [Fact]
    public void A_vital_stays_bad_until_the_mood_has_actually_recovered()
    {
        Enter(Mood.Wilted);
        Scenarios.Apply(Sensors, Mood.Thriving);

        var recovering = Hold(Defaults.WiltedRecoverSustain);
        Assert.Equal(VitalLevel.Bad, VitalOf(recovering, Vital.Memory).Level);

        var recovered = Hold(Tick);
        Assert.Equal(VitalLevel.Normal, VitalOf(recovered, Vital.Memory).Level);
    }

    [Fact]
    public void Wilted_explains_the_numbers_the_limits_and_how_long()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        Update();
        var result = Hold(Defaults.WiltedSustain);

        var why = Assert.IsType<Explanation>(result.Explanation);
        Assert.Equal(Vital.Memory, why.Vital);
        Assert.Equal(Defaults.WiltedSustain, why.SustainedFor);
        Assert.False(string.IsNullOrWhiteSpace(why.Summary));

        var free = Assert.Single(why.Facts, f => f.Label == "Free memory");
        Assert.Equal("1 GB of 16 GB (6.3%)", free.Value);
        Assert.Equal("below 10% for 2 minutes", free.Threshold);

        var commit = Assert.Single(why.Facts, f => f.Label == "Memory promised to apps");
        Assert.Equal("93.8% of the limit", commit.Value);
        Assert.Equal("above 90%", commit.Threshold);

        var paging = Assert.Single(why.Facts, f => f.Label == "Reads from the page file");
        Assert.Equal("1200 per second", paging.Value);
        Assert.Equal("above 500 per second", paging.Threshold);

        var recovery = Assert.Single(why.Facts, f => f.Label == "Recovers when");
        Assert.Equal("free memory stays above 15% for 1 minute", recovery.Value);

        Assert.Contains(why.Facts, f => f.Value.Contains("BigBrowser"));
    }

    [Fact]
    public void The_duration_keeps_counting_while_the_mood_lasts()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        Update();
        Hold(Defaults.WiltedSustain);

        var result = Hold(TimeSpan.FromMinutes(3));

        Assert.Equal(TimeSpan.FromMinutes(5), result.Explanation!.SustainedFor);
    }

    [Fact]
    public void Scorched_by_cpu_explains_itself()
    {
        SetCpu(96);
        Update();
        var result = Hold(Defaults.ScorchedCpuSustain);

        var why = Assert.IsType<Explanation>(result.Explanation);
        Assert.Equal(Vital.Heat, why.Vital);
        Assert.Equal(Defaults.ScorchedCpuSustain, why.SustainedFor);

        var cpu = Assert.Single(why.Facts, f => f.Label == "Processor use");
        Assert.Equal("96%", cpu.Value);
        Assert.Equal("above 85% for 5 minutes", cpu.Threshold);

        var recovery = Assert.Single(why.Facts, f => f.Label == "Recovers when");
        Assert.Equal("processor use stays below 60% for 1 minute", recovery.Value);
    }

    [Fact]
    public void Scorched_by_throttling_explains_itself()
    {
        Scenarios.Apply(Sensors, Mood.Scorched);
        Update();
        var result = Hold(Defaults.ScorchedThrottleSustain);

        var why = Assert.IsType<Explanation>(result.Explanation);
        Assert.Equal(Defaults.ScorchedThrottleSustain, why.SustainedFor);

        var speed = Assert.Single(why.Facts, f => f.Label == "Processor speed");
        Assert.Equal("55% of normal", speed.Value);
        Assert.Equal("below 70% while busy, for 2 minutes", speed.Threshold);
        Assert.Contains(why.Facts, f => f.Value.Contains("VideoTool"));
    }

    [Fact]
    public void Scorched_says_which_trigger_started_it()
    {
        SetCpu(96);
        Update();
        var byCpu = Hold(Defaults.ScorchedCpuSustain);

        Engine = new MoodEngine(Clock);
        SetCpu(70, performancePercent: 55);
        Update();
        var byThrottle = Hold(Defaults.ScorchedThrottleSustain);

        Assert.Equal(Mood.Scorched, byCpu.Mood);
        Assert.Equal(Mood.Scorched, byThrottle.Mood);
        Assert.NotEqual(byCpu.Explanation!.Summary, byThrottle.Explanation!.Summary);
    }

    [Fact]
    public void Drowsy_explains_itself()
    {
        Scenarios.Apply(Sensors, Mood.Drowsy);
        var first = Update();
        var result = Hold(TimeSpan.FromMinutes(3));

        Assert.Equal(TimeSpan.Zero, first.Explanation!.SustainedFor);
        var why = Assert.IsType<Explanation>(result.Explanation);
        Assert.Equal(Vital.Battery, why.Vital);
        Assert.Equal(TimeSpan.FromMinutes(3), why.SustainedFor);

        var charge = Assert.Single(why.Facts, f => f.Label == "Battery charge");
        Assert.Equal("14%", charge.Value);
        Assert.Equal("below 20% while not plugged in", charge.Threshold);

        var recovery = Assert.Single(why.Facts, f => f.Label == "Recovers when");
        Assert.Equal("it's plugged in, or the charge is above 25%", recovery.Value);
        Assert.Contains("14%", result.Summary);
    }

    [Fact]
    public void Root_bound_explains_itself()
    {
        Scenarios.Apply(Sensors, Mood.RootBound);
        Update();
        var result = Hold(TimeSpan.FromMinutes(3));

        var why = Assert.IsType<Explanation>(result.Explanation);
        Assert.Equal(Vital.Space, why.Vital);
        Assert.Equal(TimeSpan.FromMinutes(3), why.SustainedFor);

        var free = Assert.Single(why.Facts, f => f.Label == "Free space on C:");
        Assert.Equal("6 GB of 500 GB (1.2%)", free.Value);
        Assert.Equal("below 10% or below 10 GB", free.Threshold);

        var recovery = Assert.Single(why.Facts, f => f.Label == "Recovers when");
        Assert.Equal("free space is above 12% and above 12 GB", recovery.Value);
        Assert.Contains("C:", result.Summary);
    }

    [Fact]
    public void Explanations_quote_the_thresholds_in_use()
    {
        Engine = new MoodEngine(Clock, new Thresholds
        {
            DrowsyBatteryPercentBelow = 30,
            DrowsyRecoverBatteryPercentAbove = 40,
        });
        SetBattery(28);

        var why = Update().Explanation!;

        Assert.Contains(why.Facts, f => f.Threshold == "below 30% while not plugged in");
        Assert.Contains(why.Facts, f => f.Value.Contains("40%"));
    }
}
