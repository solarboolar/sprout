using System.Net;
using System.Net.Sockets;
using Sprout.Windows.Sensors;

namespace Sprout.Windows.Tests.Sensors;

public class PortSourceTests
{
    [Fact]
    public void Finds_an_ipv4_listener_opened_by_this_process()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var found = new WindowsPortSource().ListListeners().Single(p => p.Port == port && p.LocalAddress == "127.0.0.1");

            Assert.Equal("TCP", found.Protocol);
            Assert.Equal(Environment.ProcessId, found.ProcessId);
            Assert.Equal(Environment.ProcessPath, found.App?.ExecutablePath, ignoreCase: true);
            Assert.False(string.IsNullOrWhiteSpace(found.DisplayName));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void Finds_an_ipv6_listener_opened_by_this_process()
    {
        if (!Socket.OSSupportsIPv6)
        {
            return;
        }

        var listener = new TcpListener(IPAddress.IPv6Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var found = new WindowsPortSource().ListListeners().Single(p => p.Port == port && p.LocalAddress == "::1");

            Assert.Equal(Environment.ProcessId, found.ProcessId);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void Closed_listener_disappears()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        Assert.DoesNotContain(new WindowsPortSource().ListListeners(), p => p.Port == port && p.ProcessId == Environment.ProcessId);
    }

    [Fact]
    public void Ports_are_valid_and_sorted()
    {
        var ports = new WindowsPortSource().ListListeners();

        Assert.All(ports, p =>
        {
            Assert.InRange(p.Port, 1, 65535);
            Assert.True(IPAddress.TryParse(p.LocalAddress, out _), p.LocalAddress);
            Assert.False(string.IsNullOrWhiteSpace(p.DisplayName));
        });
        Assert.Equal(ports.OrderBy(p => p.Port).Select(p => p.Port), ports.Select(p => p.Port));
    }
}
