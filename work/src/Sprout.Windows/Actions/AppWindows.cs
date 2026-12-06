using System.Runtime.InteropServices;
using static Sprout.Windows.Actions.ActionNative;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Actions;

/// <summary>A visible top-level window belonging to one of the processes being acted on.</summary>
/// <param name="IsMain">
/// True for a window of its own (no owner): the kind that gets asked to close. Dialogs and
/// other owned windows are not asked, but they do count as "still showing".
/// </param>
internal readonly record struct AppWindow(nint Handle, int Pid, bool IsMain);

/// <summary>
/// Finds an app's windows and asks them to close. Asking means posting <c>WM_CLOSE</c>, the
/// same message the X button sends: the app may save, prompt, hide in the tray, or ignore it.
/// </summary>
/// <remarks>
/// A classic console window counts as the window of the program that opened it. So a console
/// program started on its own (not from a shell) is asked to close through its console
/// window, exactly like clicking that window's X. A program started from a shell has no
/// window of its own: the console belongs to the shell, which is protected.
/// </remarks>
internal static unsafe class AppWindows
{
    private const string FrameWindowClass = "ApplicationFrameWindow";
    private const string CoreWindowClass = "Windows.UI.Core.CoreWindow";

    [ThreadStatic]
    private static IReadOnlySet<int>? t_pids;

    [ThreadStatic]
    private static List<AppWindow>? t_found;

    /// <summary>The visible top-level windows of the given processes, tool windows excluded.</summary>
    public static List<AppWindow> Find(IReadOnlySet<int> pids)
    {
        var found = new List<AppWindow>();
        if (pids.Count == 0)
        {
            return found;
        }

        t_pids = pids;
        t_found = found;
        try
        {
            // EnumWindows calls back on this same thread before it returns.
            EnumWindows(&OnWindow, 0);
        }
        finally
        {
            t_pids = null;
            t_found = null;
        }

        return found;
    }

    /// <summary>Asks one window to close. False when Windows wouldn't deliver the request.</summary>
    public static bool RequestClose(nint window) => PostMessage(window, WM_CLOSE, 0, 0);

    [UnmanagedCallersOnly]
    private static int OnWindow(nint window, nint lParam)
    {
        var pids = t_pids;
        var found = t_found;
        if (pids is null || found is null)
        {
            return 0;
        }

        if (!IsWindowVisible(window) || (GetWindowLong(window, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0)
        {
            return 1;
        }

        if (GetWindowThreadProcessId(window, out var pid) == 0)
        {
            return 1;
        }

        if (pids.Contains((int)pid))
        {
            found.Add(new AppWindow(window, (int)pid, GetWindow(window, GW_OWNER) == 0));
            return 1;
        }

        // Store (UWP) apps draw inside a frame window that belongs to a Windows host
        // process. The frame is what gets asked to close; the app's own window is its child.
        if (IsFrameWindow(window))
        {
            var core = FindWindowEx(window, 0, CoreWindowClass, null);
            if (core != 0 && GetWindowThreadProcessId(core, out var corePid) != 0 && pids.Contains((int)corePid))
            {
                found.Add(new AppWindow(window, (int)corePid, IsMain: true));
            }
        }

        return 1;
    }

    private static bool IsFrameWindow(nint window)
    {
        const int MaxChars = 64;
        var name = stackalloc char[MaxChars];
        var length = GetClassName(window, name, MaxChars);
        return length > 0 && new ReadOnlySpan<char>(name, length).SequenceEqual(FrameWindowClass);
    }
}
