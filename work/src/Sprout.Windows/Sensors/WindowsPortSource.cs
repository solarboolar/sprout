using System.Buffers.Binary;
using System.Net;
using System.Runtime.InteropServices;
using Sprout.Core.Apps;
using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>
/// TCP ports something is listening on (IPv4 and IPv6), with the owning process, from
/// <c>GetExtendedTcpTable</c>. For the report's "local servers running" list: call it
/// when the report opens, not every tick.
/// </summary>
public sealed class WindowsPortSource : IPortSource
{
    private readonly AppNames _names;

    public WindowsPortSource()
        : this(new AppNames())
    {
    }

    internal WindowsPortSource(AppNames names) => _names = names;

    public IReadOnlyList<ListeningPort> ListListeners()
    {
        var found = new List<(string Address, int Port, int Pid)>();
        ReadTable(AF_INET, found);
        ReadTable(AF_INET6, found);

        // System services won't give a normal user their path, but the process list still
        // has their image name ("svchost.exe"), which beats showing nothing.
        var imageNames = new Dictionary<int, string>();
        using (var table = new ProcessTable())
        {
            var rows = new List<ProcessRow>(512);
            if (table.Read(rows))
            {
                foreach (var row in rows)
                {
                    imageNames[row.Pid] = row.ImageName;
                }
            }
        }

        var images = new Dictionary<int, ProcessImage>();
        var result = new List<ListeningPort>(found.Count);
        foreach (var (address, port, pid) in found)
        {
            if (!images.TryGetValue(pid, out var image))
            {
                image = ProcessImage.Query(pid);
                images[pid] = image;
            }

            // Same identity the app usage source uses: the path, or the image name when the path is hidden.
            imageNames.TryGetValue(pid, out var imageName);
            AppId? app = image.ExecutablePath is { } path ? new AppId(path)
                : imageName is not null ? new AppId(imageName)
                : null;
            var name = image.ExecutablePath is { } p ? _names.ForPath(p)
                : imageName is not null ? AppNames.ForImageName(imageName)
                : $"Process {pid}";
            result.Add(new ListeningPort("TCP", address, port, pid, app, name));
        }

        result.Sort(static (a, b) =>
        {
            var byPort = a.Port.CompareTo(b.Port);
            return byPort != 0 ? byPort : string.CompareOrdinal(a.LocalAddress, b.LocalAddress);
        });
        return result;
    }

    private static unsafe void ReadTable(uint family, List<(string Address, int Port, int Pid)> into)
    {
        uint size = 0;
        GetExtendedTcpTable(0, ref size, false, family, TCP_TABLE_OWNER_PID_LISTENER, 0);

        for (var attempt = 0; attempt < 4 && size > 0; attempt++)
        {
            size += 1024; // the table can grow between the sizing call and the real one
            var buffer = (nint)NativeMemory.Alloc(size);
            try
            {
                var status = GetExtendedTcpTable(buffer, ref size, false, family, TCP_TABLE_OWNER_PID_LISTENER, 0);
                if (status == ERROR_INSUFFICIENT_BUFFER)
                {
                    continue;
                }

                if (status != 0)
                {
                    return;
                }

                var count = *(uint*)buffer;
                var first = (byte*)buffer + sizeof(uint);
                if (family == AF_INET)
                {
                    var rows = (MIB_TCPROW_OWNER_PID*)first;
                    for (var i = 0; i < count; i++)
                    {
                        // The address is already in network byte order, which is what IPAddress(long) expects.
                        into.Add((new IPAddress(rows[i].LocalAddr).ToString(), PortOf(rows[i].LocalPort), (int)rows[i].OwningPid));
                    }
                }
                else
                {
                    var rows = (MIB_TCP6ROW_OWNER_PID*)first;
                    for (var i = 0; i < count; i++)
                    {
                        var address = new IPAddress(new ReadOnlySpan<byte>(rows[i].LocalAddr, 16), rows[i].LocalScopeId);
                        into.Add((address.ToString(), PortOf(rows[i].LocalPort), (int)rows[i].OwningPid));
                    }
                }

                return;
            }
            finally
            {
                NativeMemory.Free((void*)buffer);
            }
        }
    }

    /// <summary>The port sits in the low 16 bits in network byte order.</summary>
    private static int PortOf(uint raw) => BinaryPrimitives.ReverseEndianness((ushort)raw);
}
