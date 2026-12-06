using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sprout.Core.Actions;
using Sprout.Windows.Actions;

namespace Sprout.App.Confirm;

internal enum ConfirmStage
{
    /// <summary>The question is on screen. Nothing has happened.</summary>
    Asking,

    /// <summary>The user said yes and the fix is running.</summary>
    Working,

    /// <summary>The fix ran; the dialog says what really happened.</summary>
    Finished,
}

/// <summary>
/// The one confirm flow every fix goes through (CLAUDE.md, hard rule 1): ask, and only on a
/// clear yes hand the fix to <see cref="IAppActions"/>, then say what happened. It holds no
/// window, so tests can drive it directly.
/// </summary>
/// <remarks>
/// The only call to <see cref="IAppActions.ExecuteAsync"/> in the app is in
/// <see cref="ConfirmAsync"/>, and it runs once per question: a second press while the
/// first is still running does nothing.
/// </remarks>
internal sealed class ConfirmViewModel : ObservableObject
{
    private readonly IAppActions _actions;
    private readonly WindowsAppActionsOptions? _timings;
    private readonly Action<string> _copy;
    private CancellationTokenSource? _running;

    /// <param name="copy">Puts text on the clipboard. Replaced in tests.</param>
    public ConfirmViewModel(
        FixOffer fix,
        IAppActions actions,
        string plantName = "Sprout",
        Action<string>? copy = null,
        WindowsAppActionsOptions? timings = null)
    {
        ArgumentNullException.ThrowIfNull(fix);
        ArgumentNullException.ThrowIfNull(actions);
        _actions = actions;
        _timings = timings;
        _copy = copy ?? (static _ => { });
        Caption = $"{plantName} asks first";
        Prompt = ConfirmPrompt.For(fix, timings);

        ConfirmCommand = new AsyncRelayCommand(ConfirmAsync, () => Stage == ConfirmStage.Asking);
        CancelCommand = new RelayCommand(Cancel);
        FollowUpCommand = new RelayCommand(AskFollowUp, () => Stage == ConfirmStage.Finished && Outcome?.FollowUp is not null);
        CopyCommand = new RelayCommand(Copy, () => Prompt.HasCommand);
    }

    /// <summary>Raised when the dialog should go away: cancelled, or closed after the result.</summary>
    public event Action? CloseRequested;

    /// <summary>Raised after a fix really ran, with what came of it.</summary>
    public event Action<FixOffer, ActionResult>? Completed;

    /// <summary>The small line above the question: who is asking.</summary>
    public string Caption { get; }

    public ConfirmPrompt Prompt { get; private set; }

    public ConfirmStage Stage { get; private set; }

    public ConfirmOutcome? Outcome { get; private set; }

    /// <summary>The question while asking, the fix's name while it runs, what came of it afterwards.</summary>
    public string Heading => Stage switch
    {
        ConfirmStage.Asking => Prompt.Heading,
        ConfirmStage.Working => Prompt.Fix.Title,
        _ => Outcome?.Heading ?? Prompt.Fix.Title,
    };

    public bool IsAsking => Stage == ConfirmStage.Asking;

    public bool IsWorking => Stage == ConfirmStage.Working;

    public bool IsFinished => Stage == ConfirmStage.Finished;

    /// <summary>Shown while the fix runs.</summary>
    public string WorkingText => Prompt.Fix switch
    {
        QuitAppFix quit => $"Asking {quit.DisplayName} to close…",
        ForceQuitAppFix force => $"Ending {force.DisplayName}…",
        RestartAppFix restart => $"Asking {restart.DisplayName} to close, then opening it again…",
        EmptyRecycleBinFix => "Emptying the Recycle Bin…",
        StopServerFix server => $"Stopping {server.DisplayName}…",
        OpenEnergySaverFix => "Opening Settings…",
        RunCleanupCommandFix => "Running the command. This can take a while…",
        var other => other.Title + "…",
    };

    /// <summary>Only a clean-up command runs long enough to need a way out.</summary>
    public bool CanStop => IsWorking && Prompt.Fix is RunCleanupCommandFix;

    /// <summary>The button that never does harm: Cancel, Stop or Close, depending on the stage.</summary>
    public string CancelLabel => Stage switch
    {
        ConfirmStage.Asking => "Cancel",
        ConfirmStage.Working => "Stop",
        _ => "Close",
    };

    public bool CancelVisible => !IsWorking || CanStop;

    public bool IsDestructive => Prompt.Risk == FixRisk.Destructive;

    public string CopyLabel { get; private set; } = "Copy";

    public IAsyncRelayCommand ConfirmCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public IRelayCommand FollowUpCommand { get; }

    public IRelayCommand CopyCommand { get; }

    /// <summary>True when the window may close right now (not in the middle of a fix).</summary>
    public bool CanClose => !IsWorking;

    private async Task ConfirmAsync()
    {
        if (Stage != ConfirmStage.Asking)
        {
            return;
        }

        var fix = Prompt.Fix;
        Stage = ConfirmStage.Working;
        Refresh();

        using var running = new CancellationTokenSource();
        _running = running;
        ActionResult? result = null;
        try
        {
            result = await _actions.ExecuteAsync(fix, running.Token);
            Outcome = ConfirmOutcome.For(fix, result);
        }
        catch (OperationCanceledException)
        {
            Outcome = ConfirmOutcome.Stopped(fix);
        }
        catch (Exception e)
        {
            // The actions layer reports its own failures; this is for anything it didn't foresee.
            AppLog.Write($"“{fix.Title}” failed unexpectedly", e);
            result = new ActionResult(ActionOutcome.Failed, $"“{fix.Title}” didn't work: {e.Message}");
            Outcome = ConfirmOutcome.For(fix, result);
        }
        finally
        {
            _running = null;
        }

        Stage = ConfirmStage.Finished;
        Refresh();

        if (result is not null)
        {
            Completed?.Invoke(fix, result);
        }
    }

    private void Cancel()
    {
        if (IsWorking)
        {
            if (CanStop)
            {
                try
                {
                    _running?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // It finished in this very moment.
                }
            }

            return;
        }

        CloseRequested?.Invoke();
    }

    /// <summary>
    /// The follow-up (e.g. Force quit) is a new question, not a shortcut: the dialog goes
    /// back to asking, with that fix's own wording, and nothing runs until it is confirmed.
    /// </summary>
    private void AskFollowUp()
    {
        if (Stage != ConfirmStage.Finished || Outcome?.FollowUp is not { } next)
        {
            return;
        }

        Prompt = ConfirmPrompt.For(next, _timings);
        Outcome = null;
        CopyLabel = "Copy";
        Stage = ConfirmStage.Asking;
        Refresh();
    }

    private void Copy()
    {
        if (Prompt.Command is not { } command)
        {
            return;
        }

        try
        {
            _copy(command);
            CopyLabel = "Copied";
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            // Another program is holding the clipboard. The command is still on screen to select.
            CopyLabel = "Couldn't copy";
        }

        Refresh();
    }

    /// <summary>The state changes as a whole, so every binding and button is asked to look again.</summary>
    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        ConfirmCommand.NotifyCanExecuteChanged();
        FollowUpCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
    }
}
