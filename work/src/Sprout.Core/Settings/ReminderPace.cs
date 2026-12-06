namespace Sprout.Core.Settings;

/// <summary>
/// How often Sprout reminds about one problem that doesn't go away. A problem that clears
/// up and comes back later always starts over.
/// </summary>
public enum ReminderPace
{
    /// <summary>
    /// Each reminder waits longer than the one before. With the 30-minute gap that is
    /// 30 minutes, then 2 hours, then 8 hours. The default.
    /// </summary>
    LessOften,

    /// <summary>Every reminder waits the same gap (<see cref="NudgeSettings.MinimumGapPerProblem"/>).</summary>
    Steady,

    /// <summary>One nudge per problem, and nothing more until it has gone away and come back.</summary>
    Once,
}
