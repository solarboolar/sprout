using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

/// <summary>
/// Shared harness: a fake clock, fake sensors and an engine with default thresholds.
/// Time moves in 5-second ticks, like the real sampler.
/// </summary>
public abstract class MoodEngineTestBase
{
    protected const long Mb = 1024L * 1024;
    protected const long Gb = 1024 * Mb;

    protected static readonly DateTimeOffset Start = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    protected static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);
    protected static readonly Thresholds Defaults = new();

    private readonly ISnapshotSource _source;

    protected MoodEngineTestBase()
    {
        Clock = new FakeClock(Start);
        Sensors = new FakeSensors(Clock);
        Scenarios.Thriving(Sensors);
        _source = Sensors.ToSnapshotSource();
        Engine = new MoodEngine(Clock);
    }

    protected FakeClock Clock { get; }

    protected FakeSensors Sensors { get; }

    /// <summary>Replace before the first update to use other thresholds, a busy list or options.</summary>
    protected MoodEngine Engine { get; set; }

    /// <summary>Feed the engine one snapshot at the current time.</summary>
    protected MoodResult Update() => Engine.Update(_source.Capture());

    /// <summary>Keep the current readings for <paramref name="duration"/>, ticking every 5 s. Returns the last result.</summary>
    protected MoodResult Hold(TimeSpan duration) => HoldAll(duration)[^1];

    /// <summary>Like <see cref="Hold"/>, but returns the result of every tick.</summary>
    protected List<MoodResult> HoldAll(TimeSpan duration)
    {
        Assert.True(duration > TimeSpan.Zero);
        var results = new List<MoodResult>();
        var end = Clock.Now + duration;
        while (Clock.Now < end)
        {
            var step = end - Clock.Now < Tick ? end - Clock.Now : Tick;
            Clock.Advance(step);
            results.Add(Update());
        }

        return results;
    }

    /// <summary>Apply a scenario and hold it long enough for its mood to take over.</summary>
    protected MoodResult Enter(Mood mood)
    {
        Scenarios.Apply(Sensors, mood);
        Update();
        var result = Hold(TimeSpan.FromMinutes(5));
        Assert.Equal(mood, result.Mood);
        return result;
    }

    /// <summary>Memory as round percentages of a 100 GB machine, so thresholds are easy to hit exactly.</summary>
    protected void SetMemory(double availablePercent, double commitPercent = 94, double hardFaultsPerSecond = 1200) =>
        Sensors.Memory = new MemoryReading(
            default,
            100 * Gb,
            (long)(availablePercent * Gb),
            100 * Gb,
            (long)(commitPercent * Gb),
            hardFaultsPerSecond);

    protected void SetCpu(double totalPercent, double? performancePercent = 100) =>
        Sensors.Cpu = new CpuReading(default, totalPercent, performancePercent);

    protected void SetBattery(double? chargePercent, bool charging = false, bool onAc = false, bool energySaver = false) =>
        Sensors.Battery = new BatteryReading(default, true, chargePercent, charging, onAc, energySaver);

    protected void SetDisk(double totalGb, double freeGb) =>
        Sensors.Disk = new DiskReading(default, @"C:\", (long)(totalGb * Gb), (long)(freeGb * Gb));

    protected static AppUsage App(AppId id, string name, long privateMb = 300, double cpu = 1, double? gpu = null, bool packaged = false) =>
        new(id, name, 1, privateMb * Mb, privateMb * Mb, cpu, gpu, packaged);

    protected static VitalStatus VitalOf(MoodResult result, Vital vital) =>
        Assert.Single(result.Vitals, v => v.Vital == vital);
}
