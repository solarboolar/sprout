using System.Diagnostics;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Settings;
using Sprout.Windows.Actions;
using Sprout.Windows.Sensors;
using static Sprout.Windows.Tests.Actions.ActionsTestKit;

namespace Sprout.Windows.Tests.Actions;

/// <summary>
/// Protected processes must be refused before anything happens to them (hard rule 2).
/// The tests against real Windows processes only ever expect a refusal.
/// </summary>
[Collection(ActionsCollection.Name)]
public class ProtectionTests(TestTargetApp targets)
{
    // ---- the policy is asked first, for every kind of fix that touches a process --------

    public static TheoryData<string> ProcessFixKinds() => new() { "quit", "forcequit", "restart" };

    [Theory]
    [MemberData(nameof(ProcessFixKinds))]
    public async Task A_protected_app_is_refused_and_left_exactly_as_it_was(string kind)
    {
        using var app = targets.Start("window");
        var policy = new ProtectEverything();
        FixOffer fix = kind switch
        {
            "quit" => new QuitAppFix(app.App, "Test app"),
            "forcequit" => new ForceQuitAppFix(app.App, "Test app"),
            _ => new RestartAppFix(app.App, "Test app"),
        };

        var result = await NewActions(policy).ExecuteAsync(fix);

        Assert.Equal(ActionOutcome.Refused, result.Outcome);
        Assert.False(result.Succeeded);
        Assert.True(app.IsRunning);
        Assert.True(app.HasVisibleWindow);
        Assert.Single(app.Launches());

        // Restart refuses even earlier when the tests themselves run as administrator.
        if (kind != "restart" || !WindowsAppActions.IsCurrentProcessElevated())
        {
            Assert.Equal(ProtectEverything.Reason, result.Message);
            var asked = Assert.Single(policy.Checked);
            Assert.Equal(app.Pid, asked.ProcessId);
            Assert.Equal(app.Name, asked.Name);
            Assert.Equal(app.ExecutablePath, asked.ExecutablePath, ignoreCase: true);
            Assert.Equal(ProcessInspector.CurrentSessionId, asked.SessionId);
            Assert.False(asked.IsService);
        }
    }

    [Fact]
    public async Task A_protected_server_is_refused_and_keeps_listening()
    {
        using var server = targets.Start("listen");

        var result = await NewActions(new ProtectEverything()).ExecuteAsync(new StopServerFix(server.Port, server.Pid, "Test server"));

        Assert.Equal(ActionOutcome.Refused, result.Outcome);
        Assert.Equal(ProtectEverything.Reason, result.Message);
        Assert.True(server.IsRunning);
    }

    [Fact]
    public async Task One_protected_process_protects_the_whole_app()
    {
        using var first = targets.Start("window");
        using var second = targets.StartAnother(first, "window");
        var policy = new ProtectOnly(second.Pid);

        var result = await NewActions(policy).ExecuteAsync(new ForceQuitAppFix(first.App, "Test app"));

        Assert.Equal(ActionOutcome.Refused, result.Outcome);
        Assert.True(first.IsRunning);
        Assert.True(second.IsRunning);
    }

    // ---- the real policy ----------------------------------------------------------------

    [Fact]
    public async Task An_app_on_the_never_quit_list_is_refused()
    {
        using var app = targets.Start("window");
        var policy = new ProtectedProcessPolicy([app.Name + ".exe"], WindowsAppActions.IsCurrentProcessElevated(), Environment.ProcessId);

        var quit = await NewActions(policy).ExecuteAsync(new QuitAppFix(app.App, "Test app"));
        var force = await NewActions(policy).ExecuteAsync(new ForceQuitAppFix(app.App, "Test app"));

        Assert.Equal(ActionOutcome.Refused, quit.Outcome);
        Assert.Equal(ActionOutcome.Refused, force.Outcome);
        Assert.Contains("never-quit list", quit.Message);
        Assert.True(app.IsRunning);
        Assert.True(app.HasVisibleWindow);
    }

    [Fact]
    public async Task The_never_quit_list_from_settings_is_honoured()
    {
        using var app = targets.Start("window");
        var policy = WindowsAppActions.CreatePolicy(new SproutSettings { NeverQuit = [app.ExecutablePath] });

        var result = await NewActions(policy).ExecuteAsync(new ForceQuitAppFix(app.App, "Test app"));

        Assert.Equal(ActionOutcome.Refused, result.Outcome);
        Assert.True(app.IsRunning);
    }

    [Fact]
    public async Task Sprout_never_acts_on_the_process_it_runs_in()
    {
        // Even with a policy that allows everything, the process running this code is off limits.
        var self = new AppId(Environment.ProcessPath!);
        var allowAll = new AllowEverything();

        var quit = await NewActions(allowAll).ExecuteAsync(new QuitAppFix(self, "Test host"));
        var force = await NewActions(allowAll).ExecuteAsync(new ForceQuitAppFix(self, "Test host"));

        Assert.Equal(ActionOutcome.Refused, quit.Outcome);
        Assert.Equal(ActionOutcome.Refused, force.Outcome);
        Assert.Contains("Sprout itself", quit.Message);
    }

    [Fact]
    public async Task The_policy_built_for_this_process_protects_it_by_id()
    {
        var policy = WindowsAppActions.CreatePolicy(new SproutSettings());
        var me = ProcessInspector.FindProcess(Environment.ProcessId);

        Assert.NotNull(me);
        Assert.True(policy.Check(me.Info).IsProtected);

        var result = await NewActions(policy).ExecuteAsync(new ForceQuitAppFix(new AppId(Environment.ProcessPath!), "Test host"));
        Assert.Equal(ActionOutcome.Refused, result.Outcome);
    }

    [Fact]
    public async Task A_terminal_is_refused()
    {
        // Our own hidden cmd.exe, so there is certain to be one. It must survive.
        var cmdPath = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        using var cmd = Process.Start(new ProcessStartInfo(cmdPath, "/d /k")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;

        try
        {
            var policy = WindowsAppActions.CreatePolicy(new SproutSettings());
            var actions = NewActions(policy);

            var quit = await actions.ExecuteAsync(new QuitAppFix(new AppId(cmdPath), "Command Prompt"));
            var force = await actions.ExecuteAsync(new ForceQuitAppFix(new AppId(cmdPath), "Command Prompt"));
            var restart = await actions.ExecuteAsync(new RestartAppFix(new AppId(cmdPath), "Command Prompt"));

            Assert.Equal(ActionOutcome.Refused, quit.Outcome);
            Assert.Equal(ActionOutcome.Refused, force.Outcome);
            Assert.Equal(ActionOutcome.Refused, restart.Outcome);
            Assert.False(cmd.HasExited);
            if (ProcessInspector.CurrentSessionId != 0)
            {
                Assert.Contains("terminal", quit.Message);
            }
        }
        finally
        {
            cmd.Kill();
        }
    }

    [Fact]
    public async Task Windows_own_processes_are_refused()
    {
        var policy = WindowsAppActions.CreatePolicy(new SproutSettings());
        var actions = NewActions(policy);
        var system32 = Environment.SystemDirectory;

        // svchost and csrss run on every Windows PC, in the services session.
        foreach (var name in (string[])["svchost.exe", "csrss.exe", "lsass.exe", "winlogon.exe", "services.exe"])
        {
            var app = new AppId(Path.Combine(system32, name));
            var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name)).Length > 0;

            var quit = await actions.ExecuteAsync(new QuitAppFix(app, name));
            var force = await actions.ExecuteAsync(new ForceQuitAppFix(app, name));
            var restart = await actions.ExecuteAsync(new RestartAppFix(app, name));

            Assert.True(running, $"{name} should be running on any Windows PC.");
            Assert.Equal(ActionOutcome.Refused, quit.Outcome);
            Assert.Equal(ActionOutcome.Refused, force.Outcome);
            Assert.Equal(ActionOutcome.Refused, restart.Outcome);
            Assert.False(string.IsNullOrWhiteSpace(quit.Message));
            Assert.True(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name)).Length > 0);
        }
    }

    [Fact]
    public async Task Explorer_is_refused()
    {
        var explorers = Process.GetProcessesByName("explorer");
        if (explorers.Length == 0)
        {
            return; // no desktop shell here (a build agent without a signed-in desktop)
        }

        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var actions = NewActions(WindowsAppActions.CreatePolicy(new SproutSettings()));

        var quit = await actions.ExecuteAsync(new QuitAppFix(new AppId(path), "Explorer"));
        var force = await actions.ExecuteAsync(new ForceQuitAppFix(new AppId(path), "Explorer"));
        var restart = await actions.ExecuteAsync(new RestartAppFix(new AppId(path), "Explorer"));

        Assert.Equal(ActionOutcome.Refused, quit.Outcome);
        Assert.Equal(ActionOutcome.Refused, force.Outcome);
        Assert.Equal(ActionOutcome.Refused, restart.Outcome);
        Assert.Subset(
            Process.GetProcessesByName("explorer").Select(static p => p.Id).ToHashSet(),
            explorers.Select(static p => p.Id).ToHashSet());
    }

    [Fact]
    public async Task A_port_owned_by_a_Windows_service_is_never_stopped()
    {
        var policy = WindowsAppActions.CreatePolicy(new SproutSettings());
        var listeners = new WindowsPortSource().ListListeners();

        // Every listener that lives in the services session (the RPC endpoint mapper on
        // port 135 is always one) must be refused.
        var checkedAny = false;
        foreach (var listener in listeners)
        {
            var owner = ProcessInspector.FindProcess(listener.ProcessId);
            if (owner is null || (owner.Info.SessionId != 0 && !owner.Info.IsService && owner.Pid != 4))
            {
                continue;
            }

            var result = await NewActions(policy).ExecuteAsync(new StopServerFix(listener.Port, listener.ProcessId, listener.DisplayName ?? "A service"));

            Assert.Equal(ActionOutcome.Refused, result.Outcome);
            Assert.NotNull(ProcessInspector.FindProcess(listener.ProcessId));
            checkedAny = true;
        }

        Assert.True(checkedAny, "Expected at least one TCP listener owned by a Windows service.");
    }

    // ---- the facts handed to the policy -------------------------------------------------

    [Fact]
    public void Windows_services_are_recognised()
    {
        var services = ProcessInspector.ServiceProcessIds();

        Assert.NotEmpty(services);
        Assert.DoesNotContain(Environment.ProcessId, services);
    }

    [Fact]
    public void A_process_that_cannot_be_inspected_counts_as_elevated()
    {
        // The kernel's process (ID 4) refuses a handle to everyone.
        Assert.True(ProcessInspector.IsElevated(4));
    }

    [Fact]
    public void This_process_reports_the_same_elevation_both_ways()
    {
        Assert.Equal(WindowsAppActions.IsCurrentProcessElevated(), ProcessInspector.IsElevated(Environment.ProcessId));
    }

    private sealed class ProtectOnly(int pid) : IProtectedProcessPolicy
    {
        public ProtectionDecision Check(ProcessInfo process) =>
            process.ProcessId == pid ? ProtectionDecision.Protected("That one is protected.") : ProtectionDecision.Allowed;
    }
}
