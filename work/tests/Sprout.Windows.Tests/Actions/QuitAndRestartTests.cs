using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Windows.Actions;
using static Sprout.Windows.Tests.Actions.ActionsTestKit;

namespace Sprout.Windows.Tests.Actions;

/// <summary>Quit, force quit and restart, each tried on the test target (never on a real app).</summary>
[Collection(ActionsCollection.Name)]
public class QuitAndRestartTests(TestTargetApp targets)
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);

    // ---- quit ---------------------------------------------------------------------------

    [Fact]
    public async Task Quit_closes_an_app_that_closes_when_asked()
    {
        using var app = targets.Start("window");
        Assert.True(app.HasVisibleWindow);

        var result = await NewActions().ExecuteAsync(new QuitAppFix(app.App, "Test app"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.True(result.Succeeded);
        Assert.Contains("Test app", result.Message);
        Assert.True(app.WaitForExit(Soon));
        Assert.Equal(0, app.RunningCount);
    }

    [Fact]
    public async Task Quit_closes_every_process_of_the_app()
    {
        using var first = targets.Start("window");
        using var second = targets.StartAnother(first, "window");
        Assert.Equal(2, first.RunningCount);

        var result = await NewActions().ExecuteAsync(new QuitAppFix(first.App, "Test app"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Equal(0, first.RunningCount);
    }

    [Fact]
    public async Task Quit_reports_closed_to_tray_when_the_window_goes_but_the_process_stays()
    {
        using var app = targets.Start("tray");

        var result = await NewActions().ExecuteAsync(new QuitAppFix(app.App, "Test app"));

        Assert.Equal(ActionOutcome.ClosedToTray, result.Outcome);
        Assert.False(result.Succeeded);
        Assert.Contains("background", result.Message);
        Assert.True(app.IsRunning);
        Assert.False(app.HasVisibleWindow);
    }

    [Fact]
    public async Task Quit_reports_still_running_when_the_app_keeps_its_window_open()
    {
        using var app = targets.Start("stubborn");

        var result = await NewActions().ExecuteAsync(new QuitAppFix(app.App, "Test app"));

        Assert.Equal(ActionOutcome.StillRunning, result.Outcome);
        Assert.Contains("unsaved", result.Message);
        Assert.True(app.IsRunning);
        Assert.True(app.HasVisibleWindow);
    }

    [Fact]
    public async Task Quit_never_ends_a_process_that_does_not_close_by_itself()
    {
        using var app = targets.Start("idle");

        var result = await NewActions().ExecuteAsync(new QuitAppFix(app.App, "Test app"));

        // No window to ask: it is reported like an app sitting in the tray, and left running.
        Assert.Equal(ActionOutcome.ClosedToTray, result.Outcome);
        Assert.Contains("no open window", result.Message);
        Assert.True(app.IsRunning);
    }

    [Fact]
    public async Task Quit_only_reaches_the_app_it_was_given()
    {
        using var app = targets.Start("window");
        using var bystander = targets.Start("window");

        var result = await NewActions().ExecuteAsync(new QuitAppFix(app.App, "Test app"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.True(bystander.IsRunning);
        Assert.True(bystander.HasVisibleWindow);
    }

    [Fact]
    public async Task Quitting_an_app_that_is_not_running_is_done_already()
    {
        var gone = new AppId(Path.Combine(Path.GetTempPath(), "SproutTests", $"not-running-{Guid.NewGuid():N}.exe"));

        var result = await NewActions().ExecuteAsync(new QuitAppFix(gone, "Test app"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Contains("isn't running", result.Message);
    }

    [Fact]
    public async Task Quit_waits_about_as_long_as_it_is_told_and_no_longer()
    {
        using var app = targets.Start("stubborn");
        var started = System.Diagnostics.Stopwatch.StartNew();

        await NewActions().ExecuteAsync(new QuitAppFix(app.App, "Test app"));

        Assert.InRange(started.Elapsed, FastOptions.QuitWait - TimeSpan.FromMilliseconds(200), FastOptions.QuitWait + TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task A_cancelled_quit_stops_waiting()
    {
        using var app = targets.Start("stubborn");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => NewActions().ExecuteAsync(new QuitAppFix(app.App, "Test app"), cancel.Token));

        Assert.True(app.IsRunning);
    }

    [Fact]
    public void The_default_wait_for_a_quit_is_ten_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), new WindowsAppActionsOptions().QuitWait);
    }

    // ---- force quit ---------------------------------------------------------------------

    [Fact]
    public async Task Force_quit_ends_an_app_that_would_not_close()
    {
        using var app = targets.Start("stubborn");
        using var second = targets.StartAnother(app, "tray");

        var result = await NewActions().ExecuteAsync(new ForceQuitAppFix(app.App, "Test app"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Contains("ended", result.Message);
        Assert.True(app.WaitForExit(Soon));
        Assert.Equal(0, app.RunningCount);
    }

    [Fact]
    public async Task Force_quit_only_reaches_the_app_it_was_given()
    {
        using var app = targets.Start("idle");
        using var bystander = targets.Start("idle");

        await NewActions().ExecuteAsync(new ForceQuitAppFix(app.App, "Test app"));

        Assert.True(bystander.IsRunning);
    }

    [Fact]
    public async Task Force_quitting_an_app_that_is_not_running_is_done_already()
    {
        var gone = new AppId(Path.Combine(Path.GetTempPath(), "SproutTests", $"not-running-{Guid.NewGuid():N}.exe"));

        var result = await NewActions().ExecuteAsync(new ForceQuitAppFix(gone, "Test app"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
    }

    // ---- restart ------------------------------------------------------------------------

    [Fact]
    public async Task Restart_closes_the_app_and_starts_it_again_with_the_same_command_line()
    {
        using var app = targets.Start("window", "--note", "two words", "back\\slash", "");
        var result = await NewActions().ExecuteAsync(new RestartAppFix(app.App, "Test app"));

        if (WindowsAppActions.IsCurrentProcessElevated())
        {
            // Build agents run as administrator. Restarting from there would hand the app
            // administrator rights, so it must be refused and the app left alone.
            Assert.Equal(ActionOutcome.Refused, result.Outcome);
            Assert.True(app.IsRunning);
            return;
        }

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.True(app.WaitForExit(Soon));

        app.WaitForLaunches(2);
        var launches = app.Launches();
        Assert.Equal(2, launches.Count);
        Assert.NotEqual(launches[0].Pid, launches[1].Pid);
        Assert.Equal(launches[0].Arguments, launches[1].Arguments);
        Assert.Contains("two words", launches[1].Arguments);
        Assert.Equal(1, app.RunningCount);
        Assert.True(app.HasVisibleWindow);
    }

    [Fact]
    public async Task Restart_does_not_start_a_second_copy_when_the_app_did_not_close()
    {
        using var app = targets.Start("stubborn");

        var result = await NewActions().ExecuteAsync(new RestartAppFix(app.App, "Test app"));

        if (WindowsAppActions.IsCurrentProcessElevated())
        {
            Assert.Equal(ActionOutcome.Refused, result.Outcome);
            return;
        }

        Assert.Equal(ActionOutcome.StillRunning, result.Outcome);
        Assert.Contains("wasn't restarted", result.Message);
        Assert.True(app.IsRunning);
        Assert.Single(app.Launches());
        Assert.Equal(1, app.RunningCount);
    }

    [Fact]
    public async Task Restarting_an_app_that_is_not_running_fails_without_starting_anything()
    {
        var gone = new AppId(Path.Combine(Path.GetTempPath(), "SproutTests", $"not-running-{Guid.NewGuid():N}.exe"));

        var result = await NewActions().ExecuteAsync(new RestartAppFix(gone, "Test app"));

        Assert.Contains(result.Outcome, new[] { ActionOutcome.Failed, ActionOutcome.Refused });
        Assert.False(result.Succeeded);
    }
}
