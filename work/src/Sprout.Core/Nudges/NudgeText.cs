using Sprout.Core.Actions;
using Sprout.Core.Moods;

namespace Sprout.Core.Nudges;

/// <summary>The words on a nudge. Plain text only; the app decides how to draw it.</summary>
public static class NudgeText
{
    /// <summary>Button labels, in the order they are shown.</summary>
    public const string FixButton = "Fix it";

    public const string WhyButton = "Why?";

    public const string NotTodayButton = "Not today";

    public static string Title(Mood mood, string plantName) => mood switch
    {
        Mood.Wilted => $"{plantName} is wilting",
        Mood.Scorched => $"{plantName} is scorched",
        Mood.Drowsy => $"{plantName} is getting drowsy",
        Mood.RootBound => $"{plantName} is root-bound",
        _ => $"{plantName} is thriving",
    };

    /// <summary>
    /// The promise under a nudge that has a Fix button. Kept this short on purpose: Windows
    /// shows only four lines under the title and cuts the rest off mid-sentence, and the
    /// explanation above it can take three. What the fix would do is spelled out by the
    /// confirm dialog that "Fix it" opens.
    /// </summary>
    public const string AsksFirst = FixButton + " asks you first.";

    /// <summary>The line about the Fix button; null when there is no fix to offer.</summary>
    public static string? FixHint(FixOffer? fix) => fix is null ? null : AsksFirst;

    /// <summary>The nudge for a problem mood's reading.</summary>
    public static Nudge For(MoodResult result, string plantName)
    {
        ArgumentNullException.ThrowIfNull(result);
        var fix = result.Fixes.Count > 0 ? result.Fixes[0] : null;
        return new Nudge(result.Mood, Title(result.Mood, plantName), result.Summary, FixHint(fix), fix, result.At);
    }
}
