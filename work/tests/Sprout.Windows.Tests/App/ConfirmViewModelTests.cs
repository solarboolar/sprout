using Sprout.App.Confirm;
using Sprout.Core.Actions;
using Sprout.Core.Apps;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The confirm flow itself: nothing runs before a clear yes, a yes runs the fix exactly
/// once, and whatever comes next is asked about again.
/// </summary>
public class ConfirmViewModelTests
{
    private static readonly AppId App = new(@"C:\Apps\ChatApp\chat.exe");
    private static readonly QuitAppFix Quit = new(App, "ChatApp");

    [Fact]
    public void Opening_the_dialog_runs_nothing()
    {
        var actions = new FakeActions();

        var viewModel = new ConfirmViewModel(Quit, actions);

        Assert.Empty(actions.Executed);
        Assert.Equal(ConfirmStage.Asking, viewModel.Stage);
        Assert.Equal("Quit ChatApp?", viewModel.Heading);
        Assert.Equal("Cancel", viewModel.CancelLabel);
        Assert.True(viewModel.CanClose);
    }

    [Fact]
    public void Cancel_closes_the_dialog_and_runs_nothing()
    {
        var actions = new FakeActions();
        var viewModel = new ConfirmViewModel(Quit, actions);
        var closed = 0;
        var completed = 0;
        viewModel.CloseRequested += () => closed++;
        viewModel.Completed += (_, _) => completed++;

        viewModel.CancelCommand.Execute(null);

        Assert.Equal(1, closed);
        Assert.Equal(0, completed);
        Assert.Empty(actions.Executed);
    }

    [Fact]
    public async Task Confirm_runs_exactly_the_fix_that_was_shown_and_reports_it()
    {
        var actions = new FakeActions { Next = new(ActionOutcome.Done, "ChatApp closed.") };
        var viewModel = new ConfirmViewModel(Quit, actions);
        (FixOffer Fix, ActionResult Result)? completed = null;
        viewModel.Completed += (fix, result) => completed = (fix, result);

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Same(Quit, Assert.Single(actions.Executed));
        Assert.Equal(ConfirmStage.Finished, viewModel.Stage);
        Assert.Equal("Done", viewModel.Heading);
        Assert.Equal("ChatApp closed.", viewModel.Outcome!.Message);
        Assert.Equal("Close", viewModel.CancelLabel);
        Assert.Same(Quit, completed!.Value.Fix);
        Assert.True(completed.Value.Result.Succeeded);
    }

    [Fact]
    public async Task While_the_fix_runs_the_dialog_stays_and_a_second_yes_does_nothing()
    {
        var actions = new FakeActions { Hold = new TaskCompletionSource<ActionResult>() };
        var viewModel = new ConfirmViewModel(Quit, actions);
        var closed = 0;
        viewModel.CloseRequested += () => closed++;

        var running = viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(ConfirmStage.Working, viewModel.Stage);
        Assert.Equal("Quit ChatApp", viewModel.Heading);
        Assert.Equal("Asking ChatApp to close…", viewModel.WorkingText);
        Assert.False(viewModel.CanClose);
        Assert.False(viewModel.ConfirmCommand.CanExecute(null));
        Assert.False(viewModel.CancelVisible, "a quit has nothing to stop: it is a request with a short wait");

        viewModel.ConfirmCommand.Execute(null);
        viewModel.CancelCommand.Execute(null);
        Assert.Single(actions.Executed);
        Assert.Equal(0, closed);

        actions.Hold.SetResult(new(ActionOutcome.Done, "ChatApp closed."));
        await running;

        Assert.Equal(ConfirmStage.Finished, viewModel.Stage);
        Assert.Single(actions.Executed);
    }

    [Fact]
    public async Task After_the_result_close_closes_and_confirm_is_spent()
    {
        var actions = new FakeActions();
        var viewModel = new ConfirmViewModel(Quit, actions);
        var closed = 0;
        viewModel.CloseRequested += () => closed++;
        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.False(viewModel.ConfirmCommand.CanExecute(null));
        await viewModel.ConfirmCommand.ExecuteAsync(null);
        viewModel.CancelCommand.Execute(null);

        Assert.Single(actions.Executed);
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task An_app_that_hid_in_the_tray_can_be_force_quit_only_through_a_second_question()
    {
        var actions = new FakeActions { Next = new(ActionOutcome.ClosedToTray, "ChatApp is still running in the background.") };
        var viewModel = new ConfirmViewModel(Quit, actions);
        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.True(viewModel.FollowUpCommand.CanExecute(null));
        Assert.Equal("Force quit ChatApp…", viewModel.Outcome!.FollowUpLabel);

        // Pressing the follow-up asks. It does not act.
        viewModel.FollowUpCommand.Execute(null);

        Assert.Single(actions.Executed);
        Assert.Equal(ConfirmStage.Asking, viewModel.Stage);
        Assert.Equal("Force quit ChatApp?", viewModel.Heading);
        Assert.True(viewModel.IsDestructive);
        Assert.Contains("will be lost", viewModel.Prompt.CouldLose);
        Assert.Null(viewModel.Outcome);

        // Only the second yes ends the app.
        actions.Next = new(ActionOutcome.Done, "ChatApp was ended.");
        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(2, actions.Executed.Count);
        var forced = Assert.IsType<ForceQuitAppFix>(actions.Executed[1]);
        Assert.Equal(App, forced.App);
        Assert.Equal("Done", viewModel.Heading);
        Assert.False(viewModel.FollowUpCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_second_question_can_be_cancelled_too()
    {
        var actions = new FakeActions { Next = new(ActionOutcome.StillRunning, "ChatApp is still open.") };
        var viewModel = new ConfirmViewModel(Quit, actions);
        var closed = 0;
        viewModel.CloseRequested += () => closed++;
        await viewModel.ConfirmCommand.ExecuteAsync(null);
        viewModel.FollowUpCommand.Execute(null);

        viewModel.CancelCommand.Execute(null);

        Assert.Single(actions.Executed);
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task A_refusal_is_shown_with_its_reason_and_nothing_else_is_offered()
    {
        var actions = new FakeActions { Next = new(ActionOutcome.Refused, "explorer is part of Windows.") };
        var viewModel = new ConfirmViewModel(new QuitAppFix(new(@"C:\Windows\explorer.exe"), "Explorer"), actions);

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal("Sprout left it alone", viewModel.Heading);
        Assert.Equal("explorer is part of Windows.", viewModel.Outcome!.Message);
        Assert.False(viewModel.FollowUpCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_failure_nobody_foresaw_is_reported_and_does_not_break_the_dialog()
    {
        var actions = new FakeActions { Throw = new NotSupportedException("Something odd.") };
        var viewModel = new ConfirmViewModel(Quit, actions);
        ActionResult? completed = null;
        viewModel.Completed += (_, result) => completed = result;

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(ConfirmStage.Finished, viewModel.Stage);
        Assert.Equal("That didn't work", viewModel.Heading);
        Assert.Contains("Something odd.", viewModel.Outcome!.Message);
        Assert.Equal(ActionOutcome.Failed, completed!.Outcome);
    }

    [Fact]
    public async Task A_long_clean_up_command_can_be_stopped()
    {
        var actions = new FakeActions { Hold = new TaskCompletionSource<ActionResult>() };
        var fix = CleanupCommands.Known[0].ToFix();
        var viewModel = new ConfirmViewModel(fix, actions);
        var completed = 0;
        viewModel.Completed += (_, _) => completed++;

        var running = viewModel.ConfirmCommand.ExecuteAsync(null);
        Assert.True(viewModel.CanStop);
        Assert.True(viewModel.CancelVisible);
        Assert.Equal("Stop", viewModel.CancelLabel);

        viewModel.CancelCommand.Execute(null);
        await running;

        Assert.True(actions.LastToken.IsCancellationRequested);
        Assert.Equal(ConfirmStage.Finished, viewModel.Stage);
        Assert.Equal("Stopped", viewModel.Heading);
        Assert.Equal(0, completed);
    }

    [Fact]
    public void Copy_puts_exactly_the_command_on_the_clipboard_and_runs_nothing()
    {
        var actions = new FakeActions();
        var copied = new List<string>();
        var fix = new RunCleanupCommandFix("NuGet caches", "dotnet nuget locals all --clear", null);
        var viewModel = new ConfirmViewModel(fix, actions, copy: copied.Add);

        Assert.Equal("Copy", viewModel.CopyLabel);
        viewModel.CopyCommand.Execute(null);

        Assert.Equal(["dotnet nuget locals all --clear"], copied);
        Assert.Equal("Copied", viewModel.CopyLabel);
        Assert.Empty(actions.Executed);
        Assert.Equal(ConfirmStage.Asking, viewModel.Stage);
    }

    [Fact]
    public void A_busy_clipboard_is_not_an_error()
    {
        var fix = CleanupCommands.Known[0].ToFix();
        var viewModel = new ConfirmViewModel(
            fix,
            new FakeActions(),
            copy: static _ => throw new System.Runtime.InteropServices.COMException("Clipboard is in use."));

        viewModel.CopyCommand.Execute(null);

        Assert.Equal("Couldn't copy", viewModel.CopyLabel);
    }

    [Fact]
    public void Only_a_clean_up_command_has_something_to_copy()
    {
        Assert.False(new ConfirmViewModel(Quit, new FakeActions()).CopyCommand.CanExecute(null));
    }

    [Fact]
    public void The_caption_carries_the_plants_name()
    {
        Assert.Equal("Fern asks first", new ConfirmViewModel(Quit, new FakeActions(), "Fern").Caption);
    }

    [Fact]
    public async Task Every_stage_tells_the_view_to_look_again()
    {
        var viewModel = new ConfirmViewModel(Quit, new FakeActions());
        var changes = 0;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName))
            {
                changes++;
            }
        };

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(2, changes); // working, then finished
    }

    [Fact]
    public async Task Simulate_mode_only_pretends()
    {
        var viewModel = new ConfirmViewModel(Quit, new SimulatedAppActions());

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal("Done", viewModel.Heading);
        Assert.Contains(SimulatedAppActions.Note, viewModel.Outcome!.Message);
    }

    /// <summary>Stands in for the Windows actions and remembers what it was asked to do.</summary>
    internal sealed class FakeActions : IAppActions
    {
        public List<FixOffer> Executed { get; } = [];

        public ActionResult Next { get; set; } = new(ActionOutcome.Done, "Done.");

        /// <summary>When set, the fix keeps running until this is completed (or cancelled).</summary>
        public TaskCompletionSource<ActionResult>? Hold { get; init; }

        public Exception? Throw { get; init; }

        public CancellationToken LastToken { get; private set; }

        public async Task<ActionResult> ExecuteAsync(FixOffer fix, CancellationToken cancellationToken = default)
        {
            Executed.Add(fix);
            LastToken = cancellationToken;
            if (Throw is not null)
            {
                throw Throw;
            }

            if (Hold is null)
            {
                return Next;
            }

            using var registration = cancellationToken.Register(() => Hold.TrySetCanceled(cancellationToken));
            return await Hold.Task;
        }
    }
}
