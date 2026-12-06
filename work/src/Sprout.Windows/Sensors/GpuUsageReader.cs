namespace Sprout.Windows.Sensors;

/// <summary>
/// Per-process GPU use from the <c>\GPU Engine(*)\Utilization Percentage</c> counter.
/// One instance exists per process per GPU engine (3D, video decode, copy, ...), named
/// like <c>pid_1234_luid_0x0_0x1_phys_0_eng_0_engtype_3D</c>. This is the heaviest counter
/// Sprout reads, so it refreshes only every <see cref="Interval"/> and callers reuse the
/// result in between. Each value is the average since the previous refresh.
/// </summary>
internal sealed class GpuUsageReader : IDisposable
{
    private readonly PdhQuery? _query;
    private readonly nint _counter;
    private readonly PdhQuery.InstanceVisitor _visit;
    private Dictionary<int, List<EngineUse>> _byPid = [];
    private Dictionary<int, List<EngineUse>> _building = [];
    private long _lastCollectMs = long.MinValue;
    private bool _primed;

    public GpuUsageReader()
    {
        _query = PdhQuery.TryOpen();
        _counter = _query?.TryAddCounter(@"\GPU Engine(*)\Utilization Percentage") ?? 0;
        _visit = OnInstance;
    }

    /// <param name="Engine">Hash of the engine part of the instance name (adapter, engine number and type).</param>
    internal readonly record struct EngineUse(int Engine, double Percent);

    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>False when this PC has no GPU counters (some virtual machines and servers).</summary>
    public bool IsAvailable => _counter != 0;

    /// <summary>True once two samples exist, so there are real values to read.</summary>
    public bool HasData { get; private set; }

    /// <summary>Collects a new sample if <see cref="Interval"/> has passed since the last one.</summary>
    public void RefreshIfDue()
    {
        if (_query is null || _counter == 0)
        {
            return;
        }

        var nowMs = Environment.TickCount64;
        if (_lastCollectMs != long.MinValue && nowMs - _lastCollectMs < (long)Interval.TotalMilliseconds)
        {
            return;
        }

        _lastCollectMs = nowMs;
        if (!_query.Collect())
        {
            HasData = false;
            return;
        }

        if (!_primed)
        {
            _primed = true; // a rate needs two samples; values arrive on the next refresh
            return;
        }

        _building.Clear();
        HasData = _query.ReadInstances(_counter, _visit);
        if (HasData)
        {
            (_byPid, _building) = (_building, _byPid);
        }
    }

    public bool TryGet(int pid, out List<EngineUse>? engines)
    {
        engines = null;
        return HasData && _byPid.TryGetValue(pid, out engines);
    }

    private void OnInstance(ReadOnlySpan<char> instanceName, double value)
    {
        if (!TryParseInstance(instanceName, out var pid, out var engine))
        {
            return;
        }

        if (!_building.TryGetValue(pid, out var list))
        {
            list = new List<EngineUse>(4);
            _building[pid] = list;
        }

        list.Add(new EngineUse(string.GetHashCode(engine, StringComparison.Ordinal), Math.Max(0, value)));
    }

    /// <summary>Splits <c>pid_1234_luid_..._engtype_3D</c> into the PID and the engine part.</summary>
    internal static bool TryParseInstance(ReadOnlySpan<char> instanceName, out int pid, out ReadOnlySpan<char> engine)
    {
        pid = 0;
        engine = default;
        const string Prefix = "pid_";
        if (!instanceName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = instanceName[Prefix.Length..];
        var end = rest.IndexOf('_');
        if (end <= 0 || !int.TryParse(rest[..end], out pid) || pid < 0)
        {
            return false;
        }

        engine = rest[(end + 1)..];
        return engine.Length > 0;
    }

    public void Dispose() => _query?.Dispose();
}
