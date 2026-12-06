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
    /// Says what the Fix button stands for, and that it asks first: "Fix it would restart
    /// BigBrowser, after asking you." Fix titles start with a verb ("Restart BigBrowser").
    /// </summary>
    public static string? FixHint(FixOffer? fix)
    {
        if (fix is null || string.IsNullOrWhiteSpace(fix.Title))
        {
            return null;
        }

        var title = fix.Title.Trim();
        return $"{FixButton} would {char.ToLowerInvariant(title[0])}{title[1..]}, after asking you.";
    }

    /// <summary>The nudge for a problem mood's reading.</summary>
    public static Nudge For(MoodResult result, string plantName)
    {
        ArgumentNullException.ThrowIfNull(result);
        var fix = result.Fixes.Count > 0 ? result.Fixes[0] : null;
        return new Nudge(result.Mood, Title(result.Mood, plantName), result.Summary, FixHint(fix), fix, result.At);
    }
}
