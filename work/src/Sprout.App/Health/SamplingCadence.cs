using Sprout.Core.Moods;

namespace Sprout.App.Health;

/// <summary>
/// How long to wait before the next reading. Every 5 seconds while something needs watching
/// or someone is looking; slower when all is well (CLAUDE.md, hard rule 4).
/// </summary>
internal static class SamplingCadence
{
    public static readonly TimeSpan Attentive = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Well inside <c>MoodEngineOptions.MaxSampleGap</c>, so the engine's timers keep running.
    /// </summary>
    public static readonly TimeSpan Relaxed = TimeSpan.FromSeconds(10);

    public static TimeSpan Next(MoodResult result, bool flyoutOpen)
    {
        if (flyoutOpen || result.Mood != Mood.Thriving)
        {
            return Attentive;
        }

        return result.Vitals.Any(vital => vital.Level != VitalLevel.Normal) ? Attentive : Relaxed;
    }
}
