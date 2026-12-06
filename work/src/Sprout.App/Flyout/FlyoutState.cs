using Sprout.App.Health;
using Sprout.Core.Actions;
using Sprout.Core.Growth;
using Sprout.Core.Moods;

namespace Sprout.App.Flyout;

/// <summary>One of the four gauges.</summary>
/// <param name="Percent">How full the bar is, 0 to 100.</param>
/// <param name="HasValue">False when there is nothing to measure (no battery, reading unavailable).</param>
/// <param name="LevelText">The level in words, so it never depends on colour alone.</param>
/// <param name="Reason">The engine's one-line reason, e.g. "1 GB free of 16 GB".</param>
internal sealed record GaugeState(
    Vital Vital,
    string Label,
    double Percent,
    bool HasValue,
    VitalLevel Level,
    string LevelText,
    string Reason)
{
    /// <summary>What a screen reader says for the whole row.</summary>
    public string AccessibleName =>
        LevelText == FlyoutState.NothingToMeasure ? $"{Label}: {Reason}" : $"{Label}: {LevelText}. {Reason}";
}

/// <summary>What is wrong right now and what Sprout offers to do about it.</summary>
/// <param name="Key">Identifies this problem (mood and culprit), so "Not now" hides only this one.</param>
/// <param name="Headline">The culprit's name, or the problem in a few words when no app is to blame.</param>
/// <param name="Fix">The best fix on offer. Offering is free; running it always asks first.</param>
internal sealed record ProblemState(string Key, string Headline, string Detail, FixOffer? Fix)
{
    public bool HasFix => Fix is not null;

    public string? FixLabel => Fix?.Title;
}

/// <summary>The numbers behind the mood, for "Why?" (CLAUDE.md, hard rule 7).</summary>
internal sealed record WhyState(string Summary, IReadOnlyList<ExplanationFact> Facts);

/// <summary>
/// Everything the flyout shows, worked out from one reading. Pure: no windows, no clock,
/// no files, so it can be tested without showing anything.
/// </summary>
internal sealed record FlyoutState(
    DateTimeOffset At,
    Mood Mood,
    string MoodLabel,
    GrowthStage Stage,
    string Name,
    string StageLine,
    string Summary,
    IReadOnlyList<GaugeState> Gauges,
    ProblemState? Problem,
    WhyState? Why)
{
    /// <summary>Shown instead of "Fine" when a gauge has nothing to measure, e.g. a PC with no battery.</summary>
    public const string NothingToMeasure = "–";

    /// <summary>The longest tooltip Windows shows for a tray icon.</summary>
    private const int MaxTooltipLength = 127;

    /// <summary>Tray tooltip: name and one-line status.</summary>
    public string Tooltip
    {
        get
        {
            var text = $"{Name}: {Summary}";
            return text.Length <= MaxTooltipLength ? text : text[..(MaxTooltipLength - 1)] + "…";
        }
    }

    /// <summary>Shown for the moment between launch and the first reading.</summary>
    public static FlyoutState Starting(string plantName) => new(
        default,
        Mood.Thriving,
        Label(Mood.Thriving),
        GrowthStage.Seed,
        plantName,
        string.Empty,
        "Taking a first look at this PC…",
        [],
        null,
        null);

    public static FlyoutState From(HealthUpdate update, string plantName)
    {
        var result = update.Result;
        return new FlyoutState(
            result.At,
            result.Mood,
            Label(result.Mood),
            update.Stage,
            plantName,
            StageLineFor(update),
            result.Summary,
            [
                GaugeFor(update, Vital.Memory),
                GaugeFor(update, Vital.Heat),
                GaugeFor(update, Vital.Battery),
                GaugeFor(update, Vital.Space),
            ],
            ProblemFor(result),
            result.Explanation is { } explanation ? new WhyState(explanation.Summary, explanation.Facts) : null);
    }

    public static string Label(Mood mood) => mood switch
    {
        Mood.Thriving => "Thriving",
        Mood.Wilted => "Wilted",
        Mood.Scorched => "Scorched",
        Mood.Drowsy => "Drowsy",
        Mood.RootBound => "Root-bound",
        _ => mood.ToString(),
    };

    public static string Label(GrowthStage stage) => stage switch
    {
        GrowthStage.Seed => "Seed",
        GrowthStage.Sprout => "Sprout",
        GrowthStage.Sapling => "Sapling",
        GrowthStage.Bloom => "Bloom",
        _ => stage.ToString(),
    };

    public static string Label(Vital vital) => vital switch
    {
        Vital.Memory => "Memory",
        Vital.Heat => "Heat",
        Vital.Battery => "Battery",
        Vital.Space => "Space",
        _ => vital.ToString(),
    };

    public static string Label(VitalLevel level) => level switch
    {
        VitalLevel.Normal => "Fine",
        VitalLevel.Watch => "Watch",
        VitalLevel.Bad => "Needs care",
        _ => level.ToString(),
    };

    private static string StageLineFor(HealthUpdate update)
    {
        var age = update.Result.At - update.Plant.BornAt;
        var day = Math.Max(1, (int)Math.Floor(age.TotalDays) + 1);
        // "Sprout stage", not just "Sprout": the plant itself is often called Sprout too.
        return $"{Label(update.Stage)} stage · day {day}";
    }

    private static GaugeState GaugeFor(HealthUpdate update, Vital vital)
    {
        var snapshot = update.Snapshot;
        double? percent = vital switch
        {
            // Memory and Space fill up as they run out; Heat is how hard the processor works
            // (Windows gives no temperature without admin); Battery is the charge left.
            Vital.Memory => snapshot.Memory.TotalPhysicalBytes > 0 ? 100 - snapshot.Memory.AvailablePercent : null,
            Vital.Heat => snapshot.Cpu.TotalPercent,
            Vital.Battery => snapshot.Battery.HasBattery ? snapshot.Battery.ChargePercent : null,
            Vital.Space => snapshot.SystemDisk.TotalBytes > 0 ? 100 - snapshot.SystemDisk.FreePercent : null,
            _ => null,
        };

        var status = update.Result.Vitals.FirstOrDefault(v => v.Vital == vital)
            ?? new VitalStatus(vital, VitalLevel.Normal, "Not available");

        return new GaugeState(
            vital,
            Label(vital),
            Math.Clamp(percent ?? 0, 0, 100),
            percent is not null,
            status.Level,
            percent is null && status.Level == VitalLevel.Normal ? NothingToMeasure : Label(status.Level),
            status.Reason);
    }

    private static ProblemState? ProblemFor(MoodResult result)
    {
        if (result.Mood == Mood.Thriving)
        {
            return null;
        }

        var fix = result.Fixes.Count > 0 ? result.Fixes[0] : null;
        if (result.Culprit is { } culprit)
        {
            return new ProblemState($"{result.Mood}|{culprit.App.ExecutablePath}", culprit.DisplayName, culprit.Why, fix);
        }

        var headline = result.Mood switch
        {
            Mood.Wilted => "Memory is nearly full",
            Mood.Scorched => "The processor is flat out",
            Mood.Drowsy => "The battery is running low",
            Mood.RootBound => "The system drive is nearly full",
            _ => Label(result.Mood),
        };

        var detail = result.Mood == Mood.RootBound
            ? "No single app is to blame. The report will list what can be cleaned up."
            : "No single app stands out.";
        return new ProblemState($"{result.Mood}|", headline, detail, fix);
    }
}
