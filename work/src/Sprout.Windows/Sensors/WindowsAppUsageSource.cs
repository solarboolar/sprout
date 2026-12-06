using System.Runtime.InteropServices;
using Sprout.Core.Apps;
using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>
/// Per-app memory, CPU and GPU, with all of an app's processes merged into one line
/// (see <see cref="AppGrouper"/> for the rule).
/// </summary>
/// <remarks>
/// <para><b>Cost.</b> One system call lists every process with its CPU time and memory.
/// A process handle is opened only once per process lifetime, to learn its path; version
/// info is read once per executable. GPU counters refresh every 15 s.</para>
/// <para><b>Numbers.</b> <see cref="AppUsage.PrivateBytes"/> is committed private memory
/// (Task Manager: "Commit size"). <see cref="AppUsage.WorkingSetBytes"/> is the
/// <i>private</i> working set, the figure Task Manager shows in its "Memory" column, so
/// shared pages aren't counted once per helper process. <see cref="AppUsage.CpuPercent"/>
/// is the share of all cores since the previous call (the first call reports 0).
/// <see cref="AppUsage.GpuPercent"/> is the app's busiest GPU engine, averaged over the
/// last GPU refresh; it is null until GPU data exists or when the app has no GPU work.</para>
/// <para>Processes whose path a normal user can't read (system and protected ones) are
/// grouped by image name instead, e.g. <c>svchost.exe</c>.</para>
/// </remarks>
public sealed class WindowsAppUsageSource : IAppUsageSource, IDisposable
{
    private readonly Lock _gate = new();
    private readonly ProcessTable _table = new();
    private readonly AppNames _names;
    private readonly GpuUsageReader _gpu = new();
    private readonly List<ProcessRow> _rows = new(512);
    private readonly List<GroupingProcess> _grouping = new(512);
    private readonly List<long> _cpuDeltas = new(512);
    private readonly Dictionary<int, Tracked> _tracked = new(512);
    private readonly Dictionary<int, int> _indexByPid = new(512);
    private readonly Dictionary<string, Group> _groups = new(256, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _windowOwners = [];
    private readonly List<int> _stale = [];
    private int[] _roots = new int[512];
    private ulong _previousSystemTotal;
    private long _previousSampleFileTime;
    private bool _hasPrevious;
    private int _generation;

    public WindowsAppUsageSource()
        : this(new AppNames())
    {
    }

    internal WindowsAppUsageSource(AppNames names) => _names = names;

    /// <summary>How often GPU counters are re-read. Default 15 s.</summary>
    public TimeSpan GpuInterval
    {
        get => _gpu.Interval;
        set => _gpu.Interval = value;
    }

    /// <summary>False when this PC exposes no GPU counters; <see cref="AppUsage.GpuPercent"/> is then always null.</summary>
    public bool GpuAvailable => _gpu.IsAvailable;

    /// <summary>For tests: when set, <see cref="LastAppByPid"/> is filled on every sample.</summary>
    internal bool TrackPids { get; set; }

    /// <summary>For tests: which app each process was filed under in the last sample.</summary>
    internal Dictionary<int, AppId> LastAppByPid { get; } = [];

    public IReadOnlyList<AppUsage> Sample()
    {
        lock (_gate)
        {
            if (!GetSystemTimes(out _, out var kernel, out var user) || !_table.Read(_rows))
            {
                return [];
            }

            // Kernel time includes idle time, so this is "all the CPU time there was".
            var systemTotal = kernel + user;
            var systemDelta = _hasPrevious && systemTotal > _previousSystemTotal ? systemTotal - _previousSystemTotal : 0;
            var sampleFileTime = DateTime.UtcNow.ToFileTimeUtc();

            WindowOwners.Collect(_windowOwners);
            _gpu.RefreshIfDue();
            _generation++;

            TrackProcesses();

            if (_roots.Length < _grouping.Count)
            {
                _roots = new int[Math.Max(_grouping.Count, _roots.Length * 2)];
            }

            var roots = _roots.AsSpan(0, _grouping.Count);
            AppGrouper.FindRoots(_grouping, roots, _indexByPid);

            var result = BuildGroups(roots, systemDelta);

            _previousSystemTotal = systemTotal;
            _previousSampleFileTime = sampleFileTime;
            _hasPrevious = true;
            return result;
        }
    }

    /// <summary>Matches this sample's processes with what we already know and works out CPU time used since last time.</summary>
    private void TrackProcesses()
    {
        _grouping.Clear();
        _cpuDeltas.Clear();
        foreach (var row in _rows)
        {
            if (row.Pid == 0)
            {
                continue; // the idle "process" is just unused CPU time
            }

            long cpuDelta;
            ref var tracked = ref CollectionsMarshal.GetValueRefOrAddDefault(_tracked, row.Pid, out var known);
            if (!known || tracked!.CreateTime != row.CreateTime)
            {
                // A new process (or a reused PID). If it started after the last sample, all of
                // its CPU time belongs to this interval; otherwise we can't tell, so count none.
                tracked = new Tracked { CreateTime = row.CreateTime, Image = ProcessImage.Query(row.Pid) };
                cpuDelta = _hasPrevious && row.CreateTime > _previousSampleFileTime ? row.CpuTime : 0;
            }
            else
            {
                cpuDelta = Math.Max(0, row.CpuTime - tracked.CpuTime);
            }

            tracked.CpuTime = row.CpuTime;
            tracked.Generation = _generation;
            tracked.HadWindow |= _windowOwners.Contains(row.Pid); // sticky: minimising to the tray doesn't re-parent an app

            _grouping.Add(new GroupingProcess(
                row.Pid, row.ParentPid, row.CreateTime, row.SessionId, row.ImageName, tracked.Image.ExecutablePath, tracked.HadWindow));
            _cpuDeltas.Add(cpuDelta);
        }

        // Forget processes that have exited.
        if (_tracked.Count > _grouping.Count)
        {
            _stale.Clear();
            foreach (var (pid, tracked) in _tracked)
            {
                if (tracked.Generation != _generation)
                {
                    _stale.Add(pid);
                }
            }

            foreach (var pid in _stale)
            {
                _tracked.Remove(pid);
            }
        }
    }

    private List<AppUsage> BuildGroups(ReadOnlySpan<int> roots, ulong systemDelta)
    {
        _groups.Clear();
        if (TrackPids)
        {
            LastAppByPid.Clear();
        }

        // _rows still holds the idle process at index 0 or elsewhere; _grouping skips it, so
        // walk _rows with a separate cursor to pick up the memory figures.
        var index = 0;
        foreach (var row in _rows)
        {
            if (row.Pid == 0)
            {
                continue;
            }

            var root = _grouping[roots[index]];
            var key = AppGrouper.KeyOf(root);
            if (!_groups.TryGetValue(key, out var group))
            {
                group = new Group { Key = key, Root = root, IsPackaged = _tracked[root.Pid].Image.IsPackaged };
                _groups[key] = group;
            }

            group.ProcessCount++;
            group.PrivateBytes += row.PrivateBytes;
            group.PrivateWorkingSetBytes += row.PrivateWorkingSetBytes;
            group.CpuTime += _cpuDeltas[index];

            if (_gpu.TryGet(row.Pid, out var engines))
            {
                group.Gpu ??= new Dictionary<int, double>(4);
                foreach (var use in engines!)
                {
                    ref var total = ref CollectionsMarshal.GetValueRefOrAddDefault(group.Gpu, use.Engine, out _);
                    total += use.Percent;
                }
            }

            if (TrackPids)
            {
                LastAppByPid[row.Pid] = new AppId(key);
            }

            index++;
        }

        var result = new List<AppUsage>(_groups.Count);
        foreach (var group in _groups.Values)
        {
            var cpuPercent = systemDelta > 0 ? Math.Clamp(100.0 * group.CpuTime / systemDelta, 0, 100) : 0;

            double? gpuPercent = null;
            if (group.Gpu is not null)
            {
                var busiest = 0.0;
                foreach (var value in group.Gpu.Values)
                {
                    busiest = Math.Max(busiest, value);
                }

                gpuPercent = Math.Min(busiest, 100);
            }

            var displayName = group.Root.ExecutablePath is { } path
                ? _names.ForPath(path)
                : AppNames.ForImageName(group.Root.ImageName);

            result.Add(new AppUsage(
                new AppId(group.Key),
                displayName,
                group.ProcessCount,
                group.PrivateBytes,
                group.PrivateWorkingSetBytes,
                cpuPercent,
                gpuPercent,
                group.IsPackaged));
        }

        result.Sort(static (a, b) => b.PrivateBytes.CompareTo(a.PrivateBytes));
        return result;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _table.Dispose();
            _gpu.Dispose();
        }
    }

    private sealed class Tracked
    {
        public long CreateTime;
        public long CpuTime;
        public int Generation;
        public bool HadWindow;
        public ProcessImage Image;
    }

    private sealed class Group
    {
        public required string Key;
        public required GroupingProcess Root;
        public bool IsPackaged;
        public int ProcessCount;
        public long PrivateBytes;
        public long PrivateWorkingSetBytes;
        public long CpuTime;
        public Dictionary<int, double>? Gpu;
    }
}
