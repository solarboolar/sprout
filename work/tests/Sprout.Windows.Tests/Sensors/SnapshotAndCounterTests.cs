using Sprout.Core.Simulation;
using Sprout.Windows.Sensors;

namespace Sprout.Windows.Tests.Sensors;

public class SnapshotAndCounterTests
{
    [Fact]
    public void All_sensors_combine_into_one_snapshot()
    {
        var stamp = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        using var sensors = new WindowsSensors(new FakeClock(stamp));
        var source = sensors.CreateSnapshotSource();

        source.Capture();
        Thread.Sleep(600);
        var snapshot = source.Capture();

        Assert.Equal(stamp, snapshot.At);
        Assert.True(snapshot.Memory.TotalPhysicalBytes > 0);
        Assert.InRange(snapshot.Cpu.TotalPercent, 0.0, 100.0);
        Assert.True(snapshot.SystemDisk.TotalBytes > 0);
        Assert.NotEmpty(snapshot.Apps);

        // App CPU shares can't add up to more than the whole machine.
        Assert.InRange(snapshot.Apps.Sum(a => a.CpuPercent), 0.0, 101.0);
    }

    [Fact]
    public void Missing_counter_reads_as_null_instead_of_throwing()
    {
        using var query = PdhQuery.TryOpen();
        Assert.NotNull(query);

        var counter = query.TryAddCounter(@"\No Such Object\No Such Counter");
        Assert.Equal(0, counter);
        Assert.Null(query.ReadDouble(counter));
        Assert.False(query.ReadInstances(counter, (_, _) => { }));
    }

    [Fact]
    public void Rate_counter_needs_two_samples_then_reads()
    {
        using var query = PdhQuery.TryOpen();
        Assert.NotNull(query);
        var counter = query.TryAddCounter(@"\Memory\Pages Input/sec");
        if (counter == 0)
        {
            return; // counter set not installed on this machine
        }

        Assert.True(query.Collect());
        Thread.Sleep(600);
        Assert.True(query.Collect());

        var value = query.ReadDouble(counter, allowOver100: true);
        Assert.NotNull(value);
        Assert.True(value >= 0);
    }

    [Fact]
    public void Disposed_query_is_inert()
    {
        var query = PdhQuery.TryOpen()!;
        var counter = query.TryAddCounter(@"\Memory\Pages Input/sec");
        query.Dispose();
        query.Dispose();

        Assert.False(query.Collect());
        Assert.Null(query.ReadDouble(counter));
    }
}
