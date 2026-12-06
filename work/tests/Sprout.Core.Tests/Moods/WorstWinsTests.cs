using Sprout.Core.Moods;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

public class WorstWinsTests : MoodEngineTestBase
{
    /// <summary>Every problem at once: low memory, hot CPU, low battery and a full drive.</summary>
    private void ApplyEverything()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        SetCpu(96, performancePercent: 55);
        SetBattery(14);
        SetDisk(500, 6);
    }

    [Fact]
    public void Wilted_beats_everything_by_default()
    {
        ApplyEverything();
        Update();

        var result = Hold(TimeSpan.FromMinutes(5));

        Assert.Equal(Mood.Wilted, result.Mood);
        Assert.Equal(Vital.Memory, result.Explanation!.Vital);
    }

    [Fact]
    public void The_next_worst_takes_over_as_each_problem_clears()
    {
        ApplyEverything();
        Update();
        Assert.Equal(Mood.Wilted, Hold(TimeSpan.FromMinutes(5)).Mood);

        SetMemory(availablePercent: 50, commitPercent: 40, hardFaultsPerSecond: 5);
        Assert.Equal(Mood.Scorched, Hold(TimeSpan.FromMinutes(2)).Mood);

        SetCpu(12);
        Assert.Equal(Mood.RootBound, Hold(TimeSpan.FromMinutes(2)).Mood);

        SetDisk(500, 200);
        Assert.Equal(Mood.Drowsy, Hold(Tick).Mood);

        Sensors.Battery = BatteryReading.None(default);
        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void A_sustained_mood_does_not_wait_behind_a_worse_one_that_is_still_pending()
    {
        // The drive is full now; memory has only just become low.
        ApplyEverything();
        Sensors.Battery = BatteryReading.None(default);
        SetCpu(12);

        Assert.Equal(Mood.RootBound, Update().Mood);
        Assert.Equal(Mood.RootBound, Hold(Defaults.WiltedSustain - Tick).Mood);
        Assert.Equal(Mood.Wilted, Hold(Tick).Mood);
    }

    [Fact]
    public void Priority_can_be_changed()
    {
        Engine = new MoodEngine(Clock, new Thresholds
        {
            Priority = [Mood.Drowsy, Mood.RootBound, Mood.Scorched, Mood.Wilted],
        });
        ApplyEverything();
        Update();

        Assert.Equal(Mood.Drowsy, Hold(TimeSpan.FromMinutes(5)).Mood);

        SetBattery(80, charging: true, onAc: true);
        Assert.Equal(Mood.RootBound, Hold(Tick).Mood);
    }

    [Fact]
    public void A_mood_left_out_of_the_priority_list_still_shows_after_the_listed_ones()
    {
        Engine = new MoodEngine(Clock, new Thresholds { Priority = [Mood.Scorched] });
        ApplyEverything();
        Update();

        Assert.Equal(Mood.Scorched, Hold(TimeSpan.FromMinutes(5)).Mood);

        SetCpu(12);
        var next = Hold(TimeSpan.FromMinutes(2)).Mood;
        Assert.NotEqual(Mood.Thriving, next);
        Assert.NotEqual(Mood.Scorched, next);
    }

    [Fact]
    public void Every_troubled_vital_reads_bad_even_when_another_mood_wins()
    {
        ApplyEverything();
        Update();

        var result = Hold(TimeSpan.FromMinutes(5));

        Assert.All(result.Vitals, v => Assert.Equal(VitalLevel.Bad, v.Level));
    }

    [Fact]
    public void Culprit_and_fixes_belong_to_the_winning_mood()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        SetCpu(96, performancePercent: 55);
        Sensors.Apps =
        [
            App(Scenarios.Browser, "BigBrowser", privateMb: 7200, cpu: 9),
            App(Scenarios.Renderer, "VideoTool", privateMb: 900, cpu: 78, gpu: 90),
        ];
        Update();

        var wilted = Hold(TimeSpan.FromMinutes(5));
        Assert.Equal(Mood.Wilted, wilted.Mood);
        Assert.Equal(Scenarios.Browser, wilted.Culprit!.App);

        SetMemory(availablePercent: 50, commitPercent: 40, hardFaultsPerSecond: 5);
        var scorched = Hold(TimeSpan.FromMinutes(2));
        Assert.Equal(Mood.Scorched, scorched.Mood);
        Assert.Equal(Scenarios.Renderer, scorched.Culprit!.App);
    }
}
