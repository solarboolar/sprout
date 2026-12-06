using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Signals;

namespace Sprout.Core.Moods;

/// <summary>The plant's mood. Exactly one at a time; the worst current problem wins.</summary>
public enum Mood
{
    /// <summary>Everything is fine.</summary>
    Thriving,

    /// <summary>Memory is running out.</summary>
    Wilted,

    /// <summary>CPU flat out for a while, or busy and throttling (heat).</summary>
    Scorched,

    /// <summary>On battery, low and not charging.</summary>
    Drowsy,

    /// <summary>System drive nearly full.</summary>
    RootBound,
}

/// <summary>The four gauges shown in the flyout.</summary>
public enum Vital
{
    Memory,
    Heat,
    Battery,
    Space,
}

public enum VitalLevel
{
    Normal,

    /// <summary>Over a threshold but not for long enough to change the mood yet.</summary>
    Watch,

    /// <summary>Over a threshold for long enough: this vital is driving a bad mood.</summary>
    Bad,
}

/// <param name="Reason">One line for the gauge, e.g. "1.2 GB free of 16 GB".</param>
public sealed record VitalStatus(Vital Vital, VitalLevel Level, string Reason);

/// <summary>One number behind a mood, for the "Why?" view.</summary>
/// <param name="Threshold">The limit it is compared against, if any, e.g. "below 10%".</param>
public sealed record ExplanationFact(string Label, string Value, string? Threshold = null);

/// <summary>Why the current mood was chosen: the numbers, the thresholds and how long it has lasted.</summary>
public sealed record Explanation(
    Vital Vital,
    string Summary,
    IReadOnlyList<ExplanationFact> Facts,
    TimeSpan SustainedFor);

/// <summary>The app most responsible for the current mood.</summary>
public sealed record Culprit(AppId App, string DisplayName, string Why);

/// <summary>The mood engine's output for one tick.</summary>
/// <param name="Summary">One line for the tooltip and flyout header.</param>
/// <param name="Fixes">Fixes on offer, best first. Never executed without user confirmation.</param>
public sealed record MoodResult(
    DateTimeOffset At,
    Mood Mood,
    string Summary,
    IReadOnlyList<VitalStatus> Vitals,
    Culprit? Culprit,
    Explanation? Explanation,
    IReadOnlyList<FixOffer> Fixes)
{
    public static MoodResult Thriving(DateTimeOffset at, string summary = "All good.") => new(
        at,
        Mood.Thriving,
        summary,
        [
            new VitalStatus(Vital.Memory, VitalLevel.Normal, "Normal"),
            new VitalStatus(Vital.Heat, VitalLevel.Normal, "Normal"),
            new VitalStatus(Vital.Battery, VitalLevel.Normal, "Normal"),
            new VitalStatus(Vital.Space, VitalLevel.Normal, "Normal"),
        ],
        null,
        null,
        []);
}

/// <summary>
/// Turns snapshots into moods. Stateful: it tracks how long each condition has lasted,
/// so call <see cref="Update"/> once per tick, in time order.
/// </summary>
public interface IMoodEngine
{
    MoodResult Update(SystemSnapshot snapshot);
}
