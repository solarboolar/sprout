using Sprout.Core.Actions;
using Sprout.Core.Moods;

namespace Sprout.Core.Nudges;

/// <summary>
/// A notification about a mood that has lasted: what is wrong, and the fix on offer.
/// A nudge only ever <em>offers</em>: its Fix button opens the confirm flow, which is the
/// one place a fix can be agreed to (CLAUDE.md, hard rule 1).
/// </summary>
/// <param name="Mood">The problem. Nudges count one mood as one problem, whichever app is behind it.</param>
/// <param name="Title">E.g. "Sprout is wilting".</param>
/// <param name="Body">The mood's one-line summary, e.g. "Memory is nearly full. BigBrowser is using the most."</param>
/// <param name="FixHint">What the Fix button would do, in words; null when there is no fix to offer.</param>
/// <param name="Fix">The best fix on offer when the nudge was made, or null.</param>
/// <param name="At">When the nudge was decided on.</param>
public sealed record Nudge(Mood Mood, string Title, string Body, string? FixHint, FixOffer? Fix, DateTimeOffset At)
{
    /// <summary>Identifies the nudge on screen: a newer nudge about the same mood replaces the older one.</summary>
    public string Tag => TagFor(Mood);

    public static string TagFor(Mood mood) => "nudge-" + mood.ToString().ToLowerInvariant();
}

/// <summary>Why no nudge is being sent right now. <see cref="None"/> means one is.</summary>
public enum NudgeHold
{
    /// <summary>Nothing is holding it back: send it.</summary>
    None,

    /// <summary>The mood is Thriving.</summary>
    NoProblem,

    /// <summary>Nudges are switched off in settings.</summary>
    Disabled,

    /// <summary>The user said "Not today" to this problem.</summary>
    Snoozed,

    /// <summary>The mood has not been showing for long enough yet.</summary>
    TooSoon,

    /// <summary>A nudge about this problem went out too recently.</summary>
    RateLimited,

    /// <summary>"Pause nudges" is on.</summary>
    Paused,

    /// <summary>Camera or microphone in use, an app is full screen, presenting, or Do Not Disturb.</summary>
    Quiet,

    /// <summary>Quiet time ended a moment ago; give the user a breath first.</summary>
    QuietJustEnded,

    /// <summary>The flyout or the confirm dialog is open: the user is already looking at it.</summary>
    UserIsLooking,
}

/// <summary>The planner's answer for one reading.</summary>
/// <param name="Hold">Why nothing is sent, or <see cref="NudgeHold.None"/>.</param>
/// <param name="Nudge">The nudge to show now; null unless <paramref name="Hold"/> is <see cref="NudgeHold.None"/>.</param>
public sealed record NudgeDecision(NudgeHold Hold, Nudge? Nudge)
{
    public bool Send => Nudge is not null;

    public static NudgeDecision Wait(NudgeHold hold) => new(hold, null);
}

/// <summary>What only the app knows at the moment of a reading.</summary>
/// <param name="Paused">"Pause nudges for 1 hour" is on.</param>
/// <param name="UserIsLooking">The flyout or the confirm dialog is open.</param>
public sealed record NudgeContext(bool Paused = false, bool UserIsLooking = false);

/// <summary>
/// The timings behind nudges that are not user settings. The user's own choices (on/off,
/// quiet mode, the 30-minute gap, the recap time) are in <see cref="Settings.NudgeSettings"/>.
/// </summary>
public sealed record NudgeOptions
{
    /// <summary>
    /// A mood must have been showing this long before the first nudge about it. One minute is
    /// as long as a mood takes to recover, so anything that clears up by itself never nudges.
    /// </summary>
    public TimeSpan ShowsFor { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>After quiet time ends, wait this long before sending what was held.</summary>
    public TimeSpan SettleAfterQuiet { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// While one problem lasts, each reminder waits this many times longer than the one
    /// before it: with a 30-minute gap that is 30 minutes, then 2 hours, then 8 hours.
    /// </summary>
    public double ReminderBackoff { get; init; } = 4;

    /// <summary>Reminders about a problem that never goes away are never further apart than this.</summary>
    public TimeSpan LongestReminderGap { get; init; } = TimeSpan.FromHours(8);

    /// <summary>A pause between readings longer than this (sleep, hibernate) starts the timing afresh.</summary>
    public TimeSpan MaxSampleGap { get; init; } = TimeSpan.FromMinutes(2);
}
