using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Time;

namespace Sprout.Core.Simulation;

/// <summary>A clock tests (and simulate mode) move by hand.</summary>
public sealed class FakeClock(DateTimeOffset start) : IClock
{
    public DateTimeOffset Now { get; private set; } = start;

    public void Advance(TimeSpan by) => Now += by;

    public void Set(DateTimeOffset now) => Now = now;
}

/// <summary>
/// One object implementing every sensor, with settable readings. Readings are stamped with
/// the clock's current time when read. Use <see cref="Scenarios"/> for ready-made moods.
/// </summary>
public sealed class FakeSensors(IClock clock)
    : IMemorySensor, ICpuSensor, IBatterySensor, IDiskSensor, IQuietStateSensor, IAppUsageSource, IPortSource
{
    private const long Gb = 1024L * 1024 * 1024;

    public MemoryReading Memory { get; set; } =
        new(default, 16 * Gb, 8 * Gb, 32 * Gb, 12 * Gb, 5);

    public CpuReading Cpu { get; set; } = new(default, 12, 100);

    public BatteryReading Battery { get; set; } = BatteryReading.None(default);

    public DiskReading Disk { get; set; } = new(default, @"C:\", 500 * Gb, 200 * Gb);

    public QuietState Quiet { get; set; } = QuietState.Calm(default);

    public IReadOnlyList<AppUsage> Apps { get; set; } = [];

    public IReadOnlyList<ListeningPort> Ports { get; set; } = [];

    MemoryReading IMemorySensor.Read() => Memory with { At = clock.Now };

    CpuReading ICpuSensor.Read() => Cpu with { At = clock.Now };

    BatteryReading IBatterySensor.Read() => Battery with { At = clock.Now };

    DiskReading IDiskSensor.ReadSystemDrive() => Disk with { At = clock.Now };

    QuietState IQuietStateSensor.Read() => Quiet with { At = clock.Now };

    IReadOnlyList<AppUsage> IAppUsageSource.Sample() => Apps;

    IReadOnlyList<ListeningPort> IPortSource.ListListeners() => Ports;

    /// <summary>A snapshot source backed by these fakes.</summary>
    public ISnapshotSource ToSnapshotSource() => new SnapshotSource(clock, this, this, this, this, this, this);
}
