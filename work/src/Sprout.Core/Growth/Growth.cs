using Sprout.Core.Actions;
using Sprout.Core.Moods;

namespace Sprout.Core.Growth;

public enum GrowthStage
{
    Seed,
    Sprout,
    Sapling,
    Bloom,
}

/// <summary>The plant's persistent state. It never dies.</summary>
/// <param name="GrowthPoints">Earned from healthy hours and fixed problems.</param>
/// <param name="LastCareDay">The last day that counted towards the streak.</param>
/// <param name="Unlocks">Ids of unlocked cosmetics, e.g. "pot.terracotta", "flower.daisy".</param>
public sealed record PlantState(
    string Name,
    DateTimeOffset BornAt,
    double GrowthPoints,
    int CareStreakDays,
    DateOnly? LastCareDay,
    IReadOnlyList<string> Unlocks)
{
    public static PlantState New(string name, DateTimeOffset now) => new(name, now, 0, 0, null, []);
}

/// <summary>Growth rules. Pure: returns new state, never mutates.</summary>
public interface IGrowthTracker
{
    /// <summary>Called periodically with the current mood and the time since the last call.</summary>
    PlantState Advance(PlantState state, MoodResult mood, TimeSpan elapsed);

    /// <summary>Called when the user fixed a problem.</summary>
    PlantState RecordFix(PlantState state, FixOffer fix, DateTimeOffset at);

    GrowthStage StageOf(PlantState state, DateTimeOffset now);
}
