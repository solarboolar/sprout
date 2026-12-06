using Sprout.Core.Sensors;
using Sprout.Core.Time;

namespace Sprout.Windows.Sensors;

/// <summary>
/// All the real Windows sensors, created together and sharing one name cache. Dispose it
/// when the app exits to release the performance counter handles.
/// </summary>
/// <example>
/// <code>
/// using var sensors = new WindowsSensors();
/// ISnapshotSource source = sensors.CreateSnapshotSource();
/// var snapshot = source.Capture(); // call every ~5 s
/// </code>
/// </example>
public sealed class WindowsSensors : IDisposable
{
    private readonly IClock _clock;

    public WindowsSensors(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
        var names = new AppNames();
        Memory = new WindowsMemorySensor(_clock);
        Cpu = new WindowsCpuSensor(_clock);
        Battery = new WindowsBatterySensor(_clock);
        Disk = new WindowsDiskSensor(_clock);
        Quiet = new WindowsQuietStateSensor(_clock);
        Apps = new WindowsAppUsageSource(names);
        Ports = new WindowsPortSource(names);
    }

    public WindowsMemorySensor Memory { get; }

    public WindowsCpuSensor Cpu { get; }

    public WindowsBatterySensor Battery { get; }

    public WindowsDiskSensor Disk { get; }

    public WindowsQuietStateSensor Quiet { get; }

    public WindowsAppUsageSource Apps { get; }

    public WindowsPortSource Ports { get; }

    /// <summary>One snapshot per call, built from all the sensors above.</summary>
    public ISnapshotSource CreateSnapshotSource() =>
        new SnapshotSource(_clock, Memory, Cpu, Battery, Disk, Quiet, Apps);

    public void Dispose()
    {
        Memory.Dispose();
        Cpu.Dispose();
        Quiet.Dispose();
        Apps.Dispose();
    }
}
