using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

public class RootBoundTests : MoodEngineTestBase
{
    [Fact]
    public void A_nearly_full_system_drive_is_root_bound_straight_away()
    {
        Scenarios.Apply(Sensors, Mood.RootBound);

        Assert.Equal(Mood.RootBound, Update().Mood);
    }

    [Fact]
    public void A_low_percentage_alone_triggers_on_a_big_drive()
    {
        SetDisk(totalGb: 4000, freeGb: 200); // 5% free, but 200 GB

        Assert.Equal(Mood.RootBound, Update().Mood);
    }

    [Fact]
    public void Few_gigabytes_alone_triggers_on_a_small_drive()
    {
        SetDisk(totalGb: 64, freeGb: 9); // 14% free, but only 9 GB

        Assert.Equal(Mood.RootBound, Update().Mood);
    }

    [Theory]
    [InlineData(100, 10)] // exactly 10% and exactly 10 GB
    [InlineData(500, 50)] // exactly 10%
    [InlineData(64, 10)] // exactly 10 GB
    public void Free_space_exactly_at_a_limit_is_fine(double totalGb, double freeGb)
    {
        SetDisk(totalGb, freeGb);

        Assert.Equal(Mood.Thriving, Update().Mood);
    }

    [Fact]
    public void Recovery_on_a_small_drive_needs_enough_gigabytes()
    {
        SetDisk(64, 9);
        Assert.Equal(Mood.RootBound, Update().Mood);

        SetDisk(64, 11); // 17% free, but still under 12 GB
        Assert.Equal(Mood.RootBound, Hold(TimeSpan.FromMinutes(5)).Mood);

        SetDisk(64, 12.5);
        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void Recovery_on_a_big_drive_needs_enough_percent()
    {
        SetDisk(4000, 200);
        Assert.Equal(Mood.RootBound, Update().Mood);

        SetDisk(4000, 440); // 440 GB free, but still only 11%
        Assert.Equal(Mood.RootBound, Hold(TimeSpan.FromMinutes(5)).Mood);

        SetDisk(4000, 500); // 12.5%
        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void Free_space_exactly_at_the_recover_levels_does_not_recover()
    {
        SetDisk(100, 5);
        Assert.Equal(Mood.RootBound, Update().Mood);

        SetDisk(100, 12); // exactly 12% and exactly 12 GB
        Assert.Equal(Mood.RootBound, Hold(TimeSpan.FromMinutes(5)).Mood);
    }

    [Fact]
    public void Free_space_wobbling_around_the_enter_level_does_not_flicker()
    {
        SetDisk(500, 9.9);
        Assert.Equal(Mood.RootBound, Update().Mood);

        var moods = new List<Mood>();
        for (var i = 0; i < 60; i++)
        {
            SetDisk(500, i % 2 == 0 ? 10.1 : 9.9);
            moods.Add(Hold(Tick).Mood);
        }

        Assert.All(moods, m => Assert.Equal(Mood.RootBound, m));
    }

    [Fact]
    public void Has_no_app_culprit_and_offers_no_fixes()
    {
        var result = Enter(Mood.RootBound);

        Assert.Null(result.Culprit);
        Assert.Empty(result.Fixes);
    }

    [Fact]
    public void A_missing_disk_reading_is_never_a_problem()
    {
        Sensors.Disk = new(default, @"C:\", 0, 0);

        var result = Update();

        Assert.Equal(Mood.Thriving, result.Mood);
        Assert.Equal(VitalLevel.Normal, VitalOf(result, Vital.Space).Level);
    }
}
