using System.Diagnostics;
using System.Runtime.InteropServices;
using static Sprout.Windows.Actions.ActionNative;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Actions;

/// <summary>
/// Handles to the processes an action is working on. A handle pins the process's identity:
/// while it is open, Windows can't hand the same ID to a new process, so waiting on it or
/// ending it can never hit a stranger.
/// </summary>
internal sealed class OpenProcesses : IDisposable
{
    private readonly List<(nint Handle, int Pid)> _open = [];

    private OpenProcesses()
    {
    }

    /// <summary>How many processes were opened.</summary>
    public int Count => _open.Count;

    /// <summary>How many processes exist but refused the handle. An action should stop when this isn't 0.</summary>
    public int Denied { get; private set; }

    /// <summary>IDs of the opened processes.</summary>
    public HashSet<int> Pids
    {
        get
        {
            var pids = new HashSet<int>(_open.Count);
            foreach (var (_, pid) in _open)
            {
                pids.Add(pid);
            }

            return pids;
        }
    }

    /// <summary>
    /// Opens each target with <paramref name="access"/>. Targets that have exited, or whose
    /// ID now belongs to a different process, are skipped silently.
    /// </summary>
    public static OpenProcesses Open(IEnumerable<TargetProcess> targets, uint access)
    {
        var result = new OpenProcesses();
        foreach (var target in targets)
        {
            var handle = OpenProcess(access | PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)target.Pid);
            if (handle == 0)
            {
                // "Invalid parameter" is how Windows says there is no such process.
                if (Marshal.GetLastPInvokeError() != ERROR_INVALID_PARAMETER)
                {
                    result.Denied++;
                }

                continue;
            }

            if (!GetProcessTimes(handle, out var created, out _, out _, out _) || created != target.CreateTime)
            {
                CloseHandle(handle); // same ID, different process: not ours to touch
                continue;
            }

            result._open.Add((handle, target.Pid));
        }

        return result;
    }

    /// <summary>IDs of the opened processes that are still running.</summary>
    public HashSet<int> AlivePids()
    {
        var alive = new HashSet<int>();
        foreach (var (handle, pid) in _open)
        {
            if (WaitForSingleObject(handle, 0) != WAIT_OBJECT_0)
            {
                alive.Add(pid);
            }
        }

        return alive;
    }

    /// <summary>Ends every opened process that is still running. Needs <c>PROCESS_TERMINATE</c>. Returns how many it ended.</summary>
    public int TerminateAll()
    {
        var ended = 0;
        foreach (var (handle, _) in _open)
        {
            if (WaitForSingleObject(handle, 0) != WAIT_OBJECT_0 && TerminateProcess(handle, 1))
            {
                ended++;
            }
        }

        return ended;
    }

    /// <summary>Waits until every opened process has exited or <paramref name="wait"/> has passed.</summary>
    public async Task WaitForExitAsync(TimeSpan wait, TimeSpan poll, CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        while (AlivePids().Count > 0 && waited.Elapsed < wait)
        {
            await Task.Delay(poll, cancellationToken).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        foreach (var (handle, _) in _open)
        {
            CloseHandle(handle);
        }

        _open.Clear();
    }
}
