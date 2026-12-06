using System.Diagnostics;
using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Time;
using Sprout.Windows.Sensors;

namespace Sprout.Probe;

/// <summary>
/// Builds the same snapshot as <see cref="SnapshotSource"/> but times each sensor, for the
/// probe's <c>--timings</c> option. This is how we check which sensor is spending the
/// 5-second budget.
/// </summary>
internal sealed class TimedSnapshotSource(WindowsSensors sensors, IClock clock) : ISnapshotSource
{
    public string LastTimings { get; private set; } = string.Empty;

    public SystemSnapshot Capture()
    {
        var memory = Time(() => ((IMemorySensor)sensors.Memory).Read(), out var memoryMs);
        var cpu = Time(() => ((ICpuSensor)sensors.Cpu).Read(), out var cpuMs);
        var battery = Time(() => ((IBatterySensor)sensors.Battery).Read(), out var batteryMs);
        var disk = Time(() => ((IDiskSensor)sensors.Disk).ReadSystemDrive(), out var diskMs);
        var quiet = Time(() => ((IQuietStateSensor)sensors.Quiet).Read(), out var quietMs);
        var apps = Time(() => ((IAppUsageSource)sensors.Apps).Sample(), out var appsMs);

        LastTimings =
            $"memory {memoryMs:0.00} ms, cpu {cpuMs:0.00} ms, battery {batteryMs:0.00} ms, disk {diskMs:0.00} ms, " +
            $"quiet {quietMs:0.00} ms, apps {appsMs:0.00} ms";
        return new SystemSnapshot(clock.Now, memory, cpu, battery, disk, quiet, apps);
    }

    private static T Time<T>(Func<T> read, out double milliseconds)
    {
        var started = Stopwatch.GetTimestamp();
        var value = read();
        milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return value;
    }
}
