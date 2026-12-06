using Sprout.Core.Moods;
using Sprout.Core.Time;

namespace Sprout.Probe;

/// <summary>
/// Picks the mood engine for the probe: the real <see cref="MoodEngine"/> with default
/// thresholds, an empty busy list and default options. The name is printed beside the
/// mood so it is obvious which engine produced it.
/// </summary>
internal static class MoodEngines
{
    public static (IMoodEngine Engine, string Name) Create(IClock clock) =>
        (new MoodEngine(clock), nameof(MoodEngine));
}
