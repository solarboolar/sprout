using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.Core.Tests.Settings;

/// <summary>The few limits offered under "Advanced", and how they map onto the engine's thresholds.</summary>
public class SimpleLimitsTests
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    [Fact]
    public void The_defaults_are_the_engines_own_starting_values()
    {
        Assert.Equal(new SimpleLimits(10, 2, 85, 5, 20, 10, 10), SimpleLimits.Defaults);
    }

    [Fact]
    public void Writing_the_defaults_back_changes_nothing()
    {
        var before = new Thresholds();

        var after = SimpleLimits.From(before).ApplyTo(before);

        Assert.Equal(SettingsJson.Serialize(new SproutSettings { Thresholds = before }), SettingsJson.Serialize(new SproutSettings { Thresholds = after }));
    }

    [Fact]
    public void Each_limit_lands_on_its_threshold()
    {
        var limits = new SimpleLimits(
            MemoryFreePercent: 8,
            MemoryMinutes: 3,
            CpuPercent: 90,
            CpuMinutes: 10,
            BatteryPercent: 30,
            DiskFreePercent: 5,
            DiskFreeGigabytes: 20);

        var thresholds = limits.ApplyTo(new Thresholds());

        Assert.Equal(8, thresholds.WiltedAvailablePercentBelow);
        Assert.Equal(TimeSpan.FromMinutes(3), thresholds.WiltedSustain);
        Assert.Equal(90, thresholds.ScorchedCpuPercentAbove);
        Assert.Equal(TimeSpan.FromMinutes(10), thresholds.ScorchedCpuSustain);
        Assert.Equal(30, thresholds.DrowsyBatteryPercentBelow);
        Assert.Equal(5, thresholds.RootBoundFreePercentBelow);
        Assert.Equal(20 * Gigabyte, thresholds.RootBoundFreeBytesBelow);
        Assert.Equal(limits, SimpleLimits.From(thresholds));
    }

    [Fact]
    public void Recovery_values_move_along_so_a_mood_can_always_end()
    {
        var thresholds = new SimpleLimits(25, 2, 60, 5, 40, 20, 50).ApplyTo(new Thresholds());

        // The same distances as Sprout's own values: 5, 25, 5, 2 points and 2 GB.
        Assert.Equal(30, thresholds.WiltedRecoverAvailablePercentAbove);
        Assert.Equal(35, thresholds.ScorchedRecoverCpuPercentBelow);
        Assert.Equal(45, thresholds.DrowsyRecoverBatteryPercentAbove);
        Assert.Equal(22, thresholds.RootBoundRecoverFreePercentAbove);
        Assert.Equal(52 * Gigabyte, thresholds.RootBoundRecoverFreeBytesAbove);
    }

    [Fact]
    public void A_distance_the_user_set_by_hand_is_kept()
    {
        var byHand = new Thresholds { WiltedAvailablePercentBelow = 10, WiltedRecoverAvailablePercentAbove = 20 };

        var thresholds = (SimpleLimits.From(byHand) with { MemoryFreePercent = 12 }).ApplyTo(byHand);

        Assert.Equal(22, thresholds.WiltedRecoverAvailablePercentAbove);
    }

    [Fact]
    public void A_recovery_value_on_the_wrong_side_is_put_right()
    {
        // Typed into settings.json by hand: Scorched would start at 85% and "recover" below 95%.
        var broken = new Thresholds { ScorchedRecoverCpuPercentBelow = 95 };

        var thresholds = SimpleLimits.From(broken).ApplyTo(broken);

        Assert.Equal(60, thresholds.ScorchedRecoverCpuPercentBelow);
    }

    [Fact]
    public void Values_outside_their_range_are_brought_inside()
    {
        var wild = new SimpleLimits(
            MemoryFreePercent: 99,
            MemoryMinutes: 0,
            CpuPercent: 100,
            CpuMinutes: 9000,
            BatteryPercent: -4,
            DiskFreePercent: double.NaN,
            DiskFreeGigabytes: 0);

        Assert.Equal(new SimpleLimits(50, 0.5, 99, 60, 5, 0, 1), wild.Clamped());

        var thresholds = wild.ApplyTo(new Thresholds());
        Assert.Equal(99, thresholds.ScorchedCpuPercentAbove); // "above 100%" could never happen
        Assert.True(thresholds.WiltedRecoverAvailablePercentAbove > thresholds.WiltedAvailablePercentBelow);
        Assert.True(thresholds.ScorchedRecoverCpuPercentBelow < thresholds.ScorchedCpuPercentAbove);
    }

    [Fact]
    public void A_free_space_percentage_of_zero_leaves_only_the_gigabyte_rule()
    {
        var thresholds = (SimpleLimits.Defaults with { DiskFreePercent = 0 }).ApplyTo(new Thresholds());

        Assert.Equal(0, thresholds.RootBoundFreePercentBelow); // no drive is ever less than 0% free
        Assert.Equal(10 * Gigabyte, thresholds.RootBoundFreeBytesBelow);
    }

    [Fact]
    public void Thresholds_the_window_does_not_show_are_left_alone()
    {
        var before = new Thresholds
        {
            WiltedCommitPercentAbove = 95,
            WiltedHardFaultsPerSecondAbove = 800,
            ScorchedThrottlePerformancePercentBelow = 60,
            Priority = [Mood.Scorched, Mood.Wilted, Mood.RootBound, Mood.Drowsy],
        };

        var after = new SimpleLimits(12, 4, 80, 3, 15, 8, 16).ApplyTo(before);

        Assert.Equal(95, after.WiltedCommitPercentAbove);
        Assert.Equal(800, after.WiltedHardFaultsPerSecondAbove);
        Assert.Equal(60, after.ScorchedThrottlePerformancePercentBelow);
        Assert.Equal(before.Priority, after.Priority);
        Assert.Equal(before.WiltedRecoverSustain, after.WiltedRecoverSustain);
    }
}
