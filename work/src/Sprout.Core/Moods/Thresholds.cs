namespace Sprout.Core.Moods;

/// <summary>
/// Every number the mood engine uses. Starting values from plan/docs/PLAN.md (Part 2);
/// tune them from real history. Enter and recover values differ on purpose so the
/// mood doesn't flicker around a single threshold.
/// </summary>
public sealed record Thresholds
{
    // Wilted: memory running out.
    public double WiltedAvailablePercentBelow { get; init; } = 10;
    public double WiltedCommitPercentAbove { get; init; } = 90;

    /// <summary>Starting guess; tune from history.</summary>
    public double WiltedHardFaultsPerSecondAbove { get; init; } = 500;
    public TimeSpan WiltedSustain { get; init; } = TimeSpan.FromMinutes(2);
    public double WiltedRecoverAvailablePercentAbove { get; init; } = 15;
    public TimeSpan WiltedRecoverSustain { get; init; } = TimeSpan.FromMinutes(1);

    // Scorched: CPU flat out, or busy and throttling.
    public double ScorchedCpuPercentAbove { get; init; } = 85;
    public TimeSpan ScorchedCpuSustain { get; init; } = TimeSpan.FromMinutes(5);
    public double ScorchedThrottlePerformancePercentBelow { get; init; } = 70;
    public TimeSpan ScorchedThrottleSustain { get; init; } = TimeSpan.FromMinutes(2);
    public double ScorchedRecoverCpuPercentBelow { get; init; } = 60;
    public TimeSpan ScorchedRecoverSustain { get; init; } = TimeSpan.FromMinutes(1);

    // Drowsy: battery low and not charging.
    public double DrowsyBatteryPercentBelow { get; init; } = 20;
    public double DrowsyRecoverBatteryPercentAbove { get; init; } = 25;

    // Root-bound: system drive nearly full (either condition).
    public double RootBoundFreePercentBelow { get; init; } = 10;
    public long RootBoundFreeBytesBelow { get; init; } = 10L * 1024 * 1024 * 1024;
    public double RootBoundRecoverFreePercentAbove { get; init; } = 12;
    public long RootBoundRecoverFreeBytesAbove { get; init; } = 12L * 1024 * 1024 * 1024;

    /// <summary>When several moods apply, the earliest in this list wins.</summary>
    public IReadOnlyList<Mood> Priority { get; init; } =
        [Mood.Wilted, Mood.Scorched, Mood.RootBound, Mood.Drowsy];
}
