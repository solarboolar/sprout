namespace Sprout.Core.Growth;

/// <summary>What a growth stage needs: enough days since the plant was born and enough growth points.</summary>
/// <param name="MinAge">Time since <see cref="PlantState.BornAt"/>.</param>
/// <param name="MinPoints">Growth points, earned from healthy hours and fixed problems.</param>
public sealed record StageRequirement(GrowthStage Stage, TimeSpan MinAge, double MinPoints);

/// <summary>A cosmetic that unlocks the first time the care streak reaches a number of days.</summary>
/// <param name="Id">Stored in <see cref="PlantState.Unlocks"/>, e.g. "pot.speckled".</param>
/// <param name="DisplayName">Shown to the user, e.g. "Speckled pot".</param>
public sealed record StreakUnlock(int StreakDays, string Id, string DisplayName);

/// <summary>
/// The numbers behind growth. All tunable; the defaults are Sprout's own starting values.
/// Nothing here can take growth away: the plant never dies and never shrinks.
/// </summary>
public sealed record GrowthRules
{
    public static GrowthRules Default { get; } = new();

    /// <summary>Growth points earned per hour spent Thriving.</summary>
    public double PointsPerHealthyHour { get; init; } = 1.0;

    /// <summary>Growth points earned each time the user fixes a problem.</summary>
    public double PointsPerFix { get; init; } = 2.0;

    /// <summary>
    /// The most time one <see cref="IGrowthTracker.Advance"/> call can earn. Longer gaps
    /// (sleep, hibernate, a stalled timer) are credited as this much, not as healthy hours.
    /// </summary>
    public TimeSpan MaxCreditedGap { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Days that can pass without care before the streak starts again. Two forgives a
    /// weekend away: care on Friday and again on Monday keeps the streak going.
    /// </summary>
    public int StreakGraceDays { get; init; } = 2;

    /// <summary>
    /// Stage requirements. The points are about four healthy hours a day, so a PC in regular
    /// use reaches each stage on its day and a rarely used one simply takes longer.
    /// </summary>
    public IReadOnlyList<StageRequirement> Stages { get; init; } =
    [
        new(GrowthStage.Seed, TimeSpan.Zero, 0),
        new(GrowthStage.Sprout, TimeSpan.FromDays(1), 4),
        new(GrowthStage.Sapling, TimeSpan.FromDays(7), 28),
        new(GrowthStage.Bloom, TimeSpan.FromDays(30), 120),
    ];

    /// <summary>Cosmetics tied to the care streak. Once unlocked they are kept for good.</summary>
    public IReadOnlyList<StreakUnlock> Unlocks { get; init; } =
    [
        new(3, "pot.speckled", "Speckled pot"),
        new(7, "leaf.mint", "Mint leaves"),
        new(14, "pot.striped", "Striped pot"),
        new(21, "leaf.amber", "Amber leaves"),
        new(30, "flower.daisy", "Daisy"),
    ];
}
