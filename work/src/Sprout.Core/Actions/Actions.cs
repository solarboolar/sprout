namespace Sprout.Core.Actions;

public enum ActionOutcome
{
    Done,

    /// <summary>The window closed but the process kept running (it hid in the tray).</summary>
    ClosedToTray,

    /// <summary>Asked to close but still open after the wait (maybe an unsaved-work prompt).</summary>
    StillRunning,

    /// <summary>Not allowed, e.g. a protected process.</summary>
    Refused,

    Failed,
}

public sealed record ActionResult(ActionOutcome Outcome, string Message)
{
    public bool Succeeded => Outcome == ActionOutcome.Done;
}

/// <summary>
/// Executes fixes. Called only after the user confirmed. Implementations must check
/// <see cref="IProtectedProcessPolicy"/> again and refuse protected targets.
/// </summary>
public interface IAppActions
{
    Task<ActionResult> ExecuteAsync(FixOffer fix, CancellationToken cancellationToken = default);
}

/// <summary>Records actions (e.g. into history). Every executed fix is logged.</summary>
public interface IActionLog
{
    void Record(FixOffer fix, ActionResult result, DateTimeOffset at);
}
