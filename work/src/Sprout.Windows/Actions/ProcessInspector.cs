using System.Runtime.InteropServices;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Windows.Sensors;
using static Sprout.Windows.Actions.ActionNative;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Actions;

/// <summary>A process an action is about to act on, with the facts the protection policy needs.</summary>
/// <param name="CreateTime">FILETIME. Checked again when the process is opened, so a reused ID is never acted on.</param>
internal sealed record TargetProcess(int Pid, long CreateTime, int ParentPid, ProcessInfo Info);

/// <summary>
/// Reads facts about running processes for the actions: which processes belong to an app,
/// whether one is elevated or hosts a service, how it was started. Read-only and usable
/// by a normal user. Whatever can't be read is reported in the cautious direction.
/// </summary>
internal static unsafe class ProcessInspector
{
    /// <summary>The Windows session Sprout runs in (the signed-in user's desktop).</summary>
    public static int CurrentSessionId { get; } =
        ProcessIdToSessionId((uint)Environment.ProcessId, out var session) ? (int)session : -1;

    /// <summary>Lists every process right now.</summary>
    public static List<ProcessRow> ListProcesses()
    {
        var rows = new List<ProcessRow>(512);
        using var table = new ProcessTable();
        table.Read(rows);
        return rows;
    }

    /// <summary>
    /// The processes whose executable is exactly <paramref name="app"/>: the app's own
    /// processes. Helper programs with a different executable are not included, so an
    /// action never reaches further than the app the user confirmed.
    /// </summary>
    public static List<TargetProcess> FindApp(AppId app)
    {
        var result = new List<TargetProcess>();
        var fileName = app.FileName;
        var hasFolder = app.ExecutablePath.AsSpan().IndexOfAny('\\', '/') >= 0;
        HashSet<int>? services = null;

        foreach (var row in ListProcesses())
        {
            if (!string.Equals(row.ImageName, fileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // The sensors identify an app by its path, or by its image name alone when
            // Windows hides the path. Match the same way.
            var path = ProcessImage.Query(row.Pid).ExecutablePath;
            var matches = hasFolder
                ? path is not null && string.Equals(path, app.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                : path is null;
            if (matches)
            {
                services ??= ServiceProcessIds();
                result.Add(Describe(row, path, services));
            }
        }

        result.Sort(static (a, b) => a.CreateTime.CompareTo(b.CreateTime));
        return result;
    }

    /// <summary>One process by ID, or null when it is gone.</summary>
    public static TargetProcess? FindProcess(int pid)
    {
        foreach (var row in ListProcesses())
        {
            if (row.Pid == pid)
            {
                return Describe(row, ProcessImage.Query(pid).ExecutablePath, ServiceProcessIds());
            }
        }

        return null;
    }

    private static TargetProcess Describe(in ProcessRow row, string? path, HashSet<int> services) =>
        new(row.Pid, row.CreateTime, row.ParentPid, new ProcessInfo(
            row.Pid,
            AppNames.ForImageName(row.ImageName),
            path,
            row.SessionId,
            IsElevated(row.Pid),
            services.Contains(row.Pid)));

    /// <summary>
    /// Whether a process runs as administrator. Answers <b>true when it can't tell</b>: a
    /// process that won't even say is not one Sprout should touch.
    /// </summary>
    public static bool IsElevated(int pid)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (process == 0)
        {
            return true;
        }

        try
        {
            return IsElevatedHandle(process) ?? true;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Whether Sprout itself runs as administrator. It shouldn't (hard rule 5).</summary>
    public static bool IsCurrentProcessElevated() => IsElevatedHandle(GetCurrentProcess()) ?? false;

    private static bool? IsElevatedHandle(nint process)
    {
        if (!OpenProcessToken(process, TOKEN_QUERY, out var token))
        {
            return null;
        }

        try
        {
            uint elevated = 0;
            return GetTokenInformation(token, TokenElevation, &elevated, sizeof(uint), out _) ? elevated != 0 : null;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    /// <summary>
    /// IDs of the processes that host a running Windows service, including the per-user
    /// services that live in the user's own session. Empty when Windows won't list them;
    /// services in session 0 are protected by their session either way.
    /// </summary>
    public static HashSet<int> ServiceProcessIds()
    {
        var result = new HashSet<int>();
        var manager = OpenSCManager(null, null, SC_MANAGER_CONNECT | SC_MANAGER_ENUMERATE_SERVICE);
        if (manager == 0)
        {
            return result;
        }

        try
        {
            uint resume = 0;
            EnumServicesStatusEx(manager, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, SERVICE_ACTIVE, null, 0, out var needed, out _, ref resume, null);

            for (var attempt = 0; attempt < 4 && needed > 0; attempt++)
            {
                var size = needed + 4096; // services start between the sizing call and the real one
                var buffer = (byte*)NativeMemory.Alloc(size);
                try
                {
                    resume = 0;
                    if (EnumServicesStatusEx(manager, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, SERVICE_ACTIVE, buffer, size, out needed, out var count, ref resume, null))
                    {
                        var entries = (ENUM_SERVICE_STATUS_PROCESS*)buffer;
                        for (var i = 0; i < count; i++)
                        {
                            if (entries[i].ProcessId != 0)
                            {
                                result.Add((int)entries[i].ProcessId);
                            }
                        }

                        return result;
                    }

                    if (Marshal.GetLastPInvokeError() != ERROR_MORE_DATA)
                    {
                        return result;
                    }

                    needed += size;
                }
                finally
                {
                    NativeMemory.Free(buffer);
                }
            }

            return result;
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    /// <summary>The full command line a process was started with, or null when it can't be read.</summary>
    public static string? CommandLine(int pid)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (process == 0)
        {
            return null;
        }

        try
        {
            NtQueryInformationProcess(process, ProcessCommandLineInformation, null, 0, out var needed);
            if (needed == 0 || needed > 256 * 1024)
            {
                return null;
            }

            var buffer = (byte*)NativeMemory.Alloc(needed);
            try
            {
                if (NtQueryInformationProcess(process, ProcessCommandLineInformation, buffer, needed, out _) != 0)
                {
                    return null;
                }

                // The answer is a UNICODE_STRING whose text follows it in the same buffer.
                var text = (UNICODE_STRING*)buffer;
                return text->Buffer == 0 ? null : new string((char*)text->Buffer, 0, text->Length / sizeof(char));
            }
            finally
            {
                NativeMemory.Free(buffer);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>
    /// The Application User Model ID of a Store/MSIX app ("Publisher.App_id!App"), used to
    /// start it again the way the Start menu does. Null for ordinary programs.
    /// </summary>
    public static string? AppUserModelId(int pid)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (process == 0)
        {
            return null;
        }

        try
        {
            const int MaxChars = 512;
            var buffer = stackalloc char[MaxChars];
            var length = (uint)MaxChars;
            return GetApplicationUserModelId(process, ref length, buffer) == 0 && length > 1
                ? new string(buffer, 0, (int)length - 1)
                : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }
}
