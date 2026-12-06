using System.Net;
using System.Net.Sockets;
using Sprout.Core.Actions;
using Sprout.Windows.Sensors;
using static Sprout.Windows.Tests.Actions.ActionsTestKit;

namespace Sprout.Windows.Tests.Actions;

/// <summary>Stopping a local server by port, tried on the test target listening on a loopback port.</summary>
[Collection(ActionsCollection.Name)]
public class StopServerTests(TestTargetApp targets)
{
    private static bool IsListening(int port, int pid) =>
        new WindowsPortSource().ListListeners().Any(listener => listener.Port == port && listener.ProcessId == pid);

    [Fact]
    public async Task A_server_without_a_window_is_stopped_and_its_port_freed()
    {
        using var server = targets.Start("listen");
        var port = server.Port;
        Assert.True(IsListening(port, server.Pid));

        var result = await NewActions().ExecuteAsync(new StopServerFix(port, server.Pid, "Test server"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Contains($"{port}", result.Message);
        Assert.True(server.WaitForExit(TimeSpan.FromSeconds(5)));
        Assert.False(IsListening(port, server.Pid));

        // The port really is free: something else can listen on it now.
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
    }

    [Fact]
    public async Task A_server_with_a_window_is_asked_to_close_instead()
    {
        using var server = targets.Start("listen-window");
        var port = server.Port;

        var result = await NewActions().ExecuteAsync(new StopServerFix(port, server.Pid, "Test server"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Contains("closed", result.Message);
        Assert.True(server.WaitForExit(TimeSpan.FromSeconds(5)));
        Assert.False(IsListening(port, server.Pid));
    }

    [Fact]
    public async Task Only_the_listening_process_is_stopped_not_the_rest_of_its_app()
    {
        using var server = targets.Start("listen");
        using var sibling = targets.StartAnother(server, "idle");

        var result = await NewActions().ExecuteAsync(new StopServerFix(server.Port, server.Pid, "Test server"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.True(sibling.IsRunning);
    }

    [Fact]
    public async Task A_port_that_changed_hands_is_refused()
    {
        using var server = targets.Start("listen");
        using var other = targets.Start("idle");

        // The offer named "other" as the owner, but the port belongs to "server".
        var result = await NewActions().ExecuteAsync(new StopServerFix(server.Port, other.Pid, "Test server"));

        Assert.Equal(ActionOutcome.Refused, result.Outcome);
        Assert.Contains("different program", result.Message);
        Assert.True(server.IsRunning);
        Assert.True(other.IsRunning);
        Assert.True(IsListening(server.Port, server.Pid));
    }

    [Fact]
    public async Task A_port_nobody_listens_on_is_done_already()
    {
        using var bystander = targets.Start("idle");

        // Find a free port by borrowing one for a moment.
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var freePort = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var result = await NewActions().ExecuteAsync(new StopServerFix(freePort, bystander.Pid, "Test server"));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Contains("Nothing is listening", result.Message);
        Assert.True(bystander.IsRunning);
    }
}
