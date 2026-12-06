using Sprout.App.Confirm;
using Sprout.App.Health;
using Sprout.Core.Actions;
using Sprout.Core.Moods;
using Sprout.Windows.Actions;
using Sprout.Windows.Tests.Actions;
using static Sprout.Windows.Tests.Actions.ActionsTestKit;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The whole path on real Windows: a fix offered by the mood engine goes through the
/// confirm flow into the real actions, on the test target only (never on a real app).
/// </summary>
[Collection(ActionsCollection.Name)]
public class ConfirmFlowOnWindowsTests(TestTargetApp targets)
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Nothing_happens_to_the_app_until_the_question_is_answered_with_yes()
    {
        using var app = targets.Start("window");
        var log = new RecordingLog();
        var viewModel = new ConfirmViewModel(new QuitAppFix(app.App, "Test app"), NewActions(log: log), timings: FastOptions);

        // The dialog is up. Give a wrongly eager implementation time to do damage.
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        Assert.True(app.IsRunning);
        Assert.True(app.HasVisibleWindow);

        viewModel.CancelCommand.Execute(null);
        await Task.Delay(TimeSpan.FromMilliseconds(500));

        Assert.True(app.IsRunning);
        Assert.True(app.HasVisibleWindow);
        Assert.Empty(log.Entries);
    }

    [Fact]
    public async Task Yes_quits_the_app_and_the_fix_is_logged()
    {
        using var app = targets.Start("window");
        var log = new RecordingLog();
        var fix = new QuitAppFix(app.App, "Test app");
        var viewModel = new ConfirmViewModel(fix, NewActions(log: log), timings: FastOptions);
        ActionResult? completed = null;
        viewModel.Completed += (_, result) => completed = result;

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal("Done", viewModel.Heading);
        Assert.True(app.WaitForExit(Soon));
        Assert.Equal(0, app.RunningCount);
        Assert.True(completed!.Succeeded);
        var entry = Assert.Single(log.Entries);
        Assert.Same(fix, entry.Fix);
        Assert.Equal(ActionOutcome.Done, entry.Result.Outcome);
    }

    [Fact]
    public async Task An_app_that_hides_in_the_tray_is_only_ended_after_a_second_yes()
    {
        using var app = targets.Start("tray");
        var log = new RecordingLog();
        var viewModel = new ConfirmViewModel(new QuitAppFix(app.App, "Test app"), NewActions(log: log), timings: FastOptions);

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal("Still running in the background", viewModel.Heading);
        Assert.True(app.IsRunning);
        Assert.False(app.HasVisibleWindow);

        // Offering force quit, and even opening its question, ends nothing.
        viewModel.FollowUpCommand.Execute(null);
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        Assert.Equal("Force quit Test app?", viewModel.Heading);
        Assert.True(app.IsRunning);
        Assert.Single(log.Entries);

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal("Done", viewModel.Heading);
        Assert.True(app.WaitForExit(Soon));
        Assert.Equal(0, app.RunningCount);
        Assert.Equal([ActionOutcome.ClosedToTray, ActionOutcome.Done], log.Entries.Select(static entry => entry.Result.Outcome));
        Assert.IsType<ForceQuitAppFix>(log.Entries[1].Fix);
    }

    [Fact]
    public async Task An_app_that_keeps_its_window_open_is_reported_and_left_running()
    {
        using var app = targets.Start("stubborn");
        var viewModel = new ConfirmViewModel(new QuitAppFix(app.App, "Test app"), NewActions(), timings: FastOptions);

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal("Still open", viewModel.Heading);
        Assert.Contains("Have a look at it first", viewModel.Outcome!.Message);
        Assert.True(viewModel.Outcome.HasFollowUp);
        Assert.True(app.IsRunning);
        Assert.True(app.HasVisibleWindow);
    }

    [Fact]
    public async Task A_protected_app_is_left_alone_even_after_yes()
    {
        using var app = targets.Start("window");
        var viewModel = new ConfirmViewModel(
            new ForceQuitAppFix(app.App, "Test app"),
            NewActions(new ProtectEverything()),
            timings: FastOptions);

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal("Sprout left it alone", viewModel.Heading);
        Assert.Equal(ProtectEverything.Reason, viewModel.Outcome!.Message);
        Assert.False(viewModel.Outcome.HasFollowUp);
        Assert.True(app.IsRunning);
    }

    [Fact]
    public async Task The_fix_the_mood_engine_offers_for_a_named_program_really_restarts_it()
    {
        using var app = targets.Start("window");
        using var sampler = new SimulatedSampler(Mood.Wilted, app.App);
        var offered = sampler.Sample(TimeSpan.Zero).Result.Fixes[0];
        Assert.IsType<RestartAppFix>(offered);

        var viewModel = new ConfirmViewModel(offered, NewActions(), timings: FastOptions);
        Assert.Contains(app.ExecutablePath, viewModel.Prompt.Details.Select(static detail => detail.Value));

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        if (WindowsAppActions.IsCurrentProcessElevated())
        {
            // Build agents run as administrator. Restarting from there would hand the app
            // administrator rights, so the dialog has to say it was refused, and the app
            // has to be exactly as it was.
            Assert.Equal("Sprout left it alone", viewModel.Heading);
            Assert.False(viewModel.Outcome!.HasFollowUp);
            Assert.True(app.IsRunning);
            Assert.Single(app.Launches());
            return;
        }

        Assert.Equal("Done", viewModel.Heading);
        app.WaitForLaunches(2);
        Assert.NotEqual(app.Pid, app.Launches()[1].Pid);
        Assert.Equal(1, app.RunningCount);
    }
}
