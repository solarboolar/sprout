namespace Sprout.Core.Growth;

/// <summary>
/// Where the plant is and what the next step needs, so the UI can explain growth with
/// real numbers ("Sapling in 3 more days and 5 more healthy hours").
/// </summary>
/// <param name="NextStage">Null once the plant is at its last stage.</param>
/// <param name="PointsStillNeeded">Growth points missing for <paramref name="NextStage"/>; 0 when none.</param>
/// <param name="TimeStillNeeded">Age missing for <paramref name="NextStage"/>; zero when none.</param>
/// <param name="NextUnlock">The next cosmetic the care streak will unlock; null when all are unlocked.</param>
public sealed record GrowthProgress(
    GrowthStage Stage,
    GrowthStage? NextStage,
    double PointsStillNeeded,
    TimeSpan TimeStillNeeded,
    StreakUnlock? NextUnlock);
