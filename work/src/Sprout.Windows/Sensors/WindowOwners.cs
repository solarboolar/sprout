using System.Runtime.InteropServices;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>
/// Finds which processes own a real app window: visible, top-level, with a title, and not
/// a tool window. About a thousand cheap calls; no message is ever sent to another app,
/// so a frozen app can't stall the sensor.
/// </summary>
internal static unsafe class WindowOwners
{
    [ThreadStatic]
    private static HashSet<int>? t_target;

    /// <summary>Fills <paramref name="pids"/> (cleared first) with the owning process IDs.</summary>
    public static void Collect(HashSet<int> pids)
    {
        pids.Clear();
        t_target = pids;
        try
        {
            // EnumWindows calls back on this same thread before it returns.
            EnumWindows(&OnWindow, 0);
        }
        finally
        {
            t_target = null;
        }
    }

    [UnmanagedCallersOnly]
    private static int OnWindow(nint window, nint lParam)
    {
        var target = t_target;
        if (target is null)
        {
            return 0;
        }

        if (!IsWindowVisible(window) ||
            GetWindow(window, GW_OWNER) != 0 ||
            (GetWindowLong(window, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0)
        {
            return 1;
        }

        var title = stackalloc char[2];
        if (InternalGetWindowText(window, title, 2) <= 0)
        {
            return 1;
        }

        if (GetWindowThreadProcessId(window, out var pid) != 0 && pid != 0)
        {
            target.Add((int)pid);
        }

        return 1;
    }
}
