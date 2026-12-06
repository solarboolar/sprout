namespace Sprout.App.Flyout;

/// <summary>The user pressed "Not now" on a problem.</summary>
/// <param name="ProblemKey">Which problem (<see cref="ProblemState.Key"/>: the mood and the culprit).</param>
/// <param name="At">When they pressed it.</param>
internal sealed record ProblemSnooze(string ProblemKey, DateTimeOffset At);

/// <summary>
/// What "Not now" means in the flyout. It only hides the problem card: the mood, the
/// gauges and the tray icon keep telling the truth.
/// </summary>
internal static class NotNowPolicy
{
    /// <summary>How long one "Not now" lasts.</summary>
    public static readonly TimeSpan HideFor = TimeSpan.FromMinutes(30);

    /// <summary>
    /// True while the card should stay hidden. A different problem (another mood, or another
    /// app taking over as the culprit) is news, so it shows straight away.
    /// </summary>
    public static bool StillHidden(ProblemSnooze snooze, string currentProblemKey, DateTimeOffset now)
    {
        // For now the same problem stays hidden for 30 minutes. This is a product decision to
        // come back to once the conditions are mapped out. Other reasonable answers: until the
        // mood changes, until midnight, or longer each time it is pressed.
        return snooze.ProblemKey == currentProblemKey
            && now >= snooze.At
            && now - snooze.At < HideFor;
    }
}
