namespace Sprout.Windows.Sensors;

/// <summary>What the grouping rule needs to know about one process.</summary>
/// <param name="HasOwnWindow">True once the process has shown a real top-level window of its own.</param>
internal readonly record struct GroupingProcess(
    int Pid,
    int ParentPid,
    long CreateTime,
    int SessionId,
    string ImageName,
    string? ExecutablePath,
    bool HasOwnWindow);

/// <summary>
/// Decides which app each process belongs to. Pure logic: no Windows calls, so it is
/// tested with made-up process lists.
/// </summary>
/// <remarks>
/// <para>An app is identified by an executable path. Every process is filed under its
/// "root": walk up the parent chain until something stops the walk. Processes whose roots
/// share a path are one app, so a browser's forty helper processes become one line.</para>
/// <para>The walk stops (the process is its own app) when:</para>
/// <list type="bullet">
/// <item>the process is a shell, terminal or system host (see <see cref="Boundaries"/>);</item>
/// <item>its parent is one of those. Explorer starts every app and a terminal starts
/// every command, and neither should swallow what it launches;</item>
/// <item>the process has its own window. A browser opened from a link in a chat app is
/// the chat app's child, but it is clearly its own app;</item>
/// <item>the parent is gone, lives in another session, or is not really the parent
/// (Windows reuses process IDs, so a "parent" that started after its child is a stranger).</item>
/// </list>
/// <para>Everything else merges into its parent's app: an editor's language servers, a
/// chat app's embedded web view, a launcher's helpers.</para>
/// </remarks>
internal static class AppGrouper
{
    private const int MaxDepth = 64;

    /// <summary>Image names that never adopt children and never merge into a parent.</summary>
    public static readonly IReadOnlySet<string> Boundaries = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Windows hosts and launchers
        "explorer.exe", "services.exe", "svchost.exe", "wininit.exe", "winlogon.exe", "userinit.exe",
        "sihost.exe", "smss.exe", "csrss.exe", "lsass.exe", "taskhostw.exe", "RuntimeBroker.exe",
        "dllhost.exe", "StartMenuExperienceHost.exe", "SearchHost.exe", "ShellExperienceHost.exe",
        "ApplicationFrameHost.exe", "WmiPrvSE.exe", "Taskmgr.exe",

        // Terminals and shells
        "WindowsTerminal.exe", "wt.exe", "OpenConsole.exe", "conhost.exe", "cmd.exe", "powershell.exe",
        "pwsh.exe", "bash.exe", "sh.exe", "zsh.exe", "fish.exe", "nu.exe", "mintty.exe", "wsl.exe",
        "wslhost.exe",
    };

    public static bool IsBoundary(string imageName) => Boundaries.Contains(imageName);

    /// <summary>The app key for a root process: its path, or its image name when the path is hidden.</summary>
    public static string KeyOf(in GroupingProcess root) => root.ExecutablePath ?? root.ImageName;

    /// <summary>
    /// For each process, finds the index of its root in <paramref name="processes"/>.
    /// </summary>
    /// <param name="roots">Receives one root index per process; must be at least as long as the list.</param>
    /// <param name="indexByPid">Scratch space, cleared and refilled here.</param>
    public static void FindRoots(IReadOnlyList<GroupingProcess> processes, Span<int> roots, Dictionary<int, int> indexByPid)
    {
        var count = processes.Count;
        indexByPid.Clear();
        for (var i = 0; i < count; i++)
        {
            indexByPid[processes[i].Pid] = i;
            roots[i] = -1;
        }

        Span<int> chain = stackalloc int[MaxDepth];
        for (var i = 0; i < count; i++)
        {
            if (roots[i] >= 0)
            {
                continue;
            }

            var depth = 0;
            var current = i;
            int root;
            while (true)
            {
                if (roots[current] >= 0)
                {
                    root = roots[current];
                    break;
                }

                var parent = IsOwnApp(processes[current]) ? -1 : ParentIndex(processes, indexByPid, current);
                if (parent < 0 || depth == MaxDepth)
                {
                    root = current;
                    break;
                }

                chain[depth++] = current;
                current = parent;
            }

            roots[current] = root;
            for (var d = 0; d < depth; d++)
            {
                roots[chain[d]] = root;
            }
        }
    }

    private static bool IsOwnApp(in GroupingProcess process) =>
        process.Pid <= 4 || process.HasOwnWindow || IsBoundary(process.ImageName);

    private static int ParentIndex(IReadOnlyList<GroupingProcess> processes, Dictionary<int, int> indexByPid, int child)
    {
        var process = processes[child];
        if (process.ParentPid <= 4 || process.ParentPid == process.Pid ||
            !indexByPid.TryGetValue(process.ParentPid, out var parentIndex))
        {
            return -1;
        }

        var parent = processes[parentIndex];
        var isRealParent = parent.CreateTime <= process.CreateTime && parent.SessionId == process.SessionId;
        return isRealParent && !IsBoundary(parent.ImageName) ? parentIndex : -1;
    }
}
