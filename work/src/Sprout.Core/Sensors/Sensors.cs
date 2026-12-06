using Sprout.Core.Signals;
using Sprout.Core.Time;

namespace Sprout.Core.Sensors;

// Real implementations live in Sprout.Windows/Sensors. Fakes live in Sprout.Core/Simulation.
// Rules for implementations: no admin, no WMI in the 5-second path, never throw on a
// missing signal (return a neutral reading and let "Why?" say it's unavailable).

public interface IMemorySensor
{
    MemoryReading Read();
}

/// <summary>CPU usage since the previous call. The first call may report 0.</summary>
public interface ICpuSensor
{
    CpuReading Read();
}

public interface IBatterySensor
{
    BatteryReading Read();
}

public interface IDiskSensor
{
    DiskReading ReadSystemDrive();
}

public interface IQuietStateSensor
{
    QuietState Read();
}

/// <summary>Per-app usage since the previous call, already grouped by app.</summary>
public interface IAppUsageSource
{
    IReadOnlyList<AppUsage> Sample();
}

/// <summary>Listening ports. Called rarely (report window), not every tick.</summary>
public interface IPortSource
{
    IReadOnlyList<ListeningPort> ListListeners();
}

/// <summary>Produces one <see cref="SystemSnapshot"/> per tick.</summary>
public interface ISnapshotSource
{
    SystemSnapshot Capture();
}

/// <summary>Combines individual sensors into one snapshot.</summary>
public sealed class SnapshotSource(
    IClock clock,
    IMemorySensor memory,
    ICpuSensor cpu,
    IBatterySensor battery,
    IDiskSensor disk,
    IQuietStateSensor quiet,
    IAppUsageSource apps) : ISnapshotSource
{
    public SystemSnapshot Capture() => new(
        clock.Now,
        memory.Read(),
        cpu.Read(),
        battery.Read(),
        disk.ReadSystemDrive(),
        quiet.Read(),
        apps.Sample());
}
