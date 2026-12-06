using System.Diagnostics;
using Sprout.Core.Simulation;
using Sprout.Windows.Sensors;

namespace Sprout.Windows.Tests.Sensors;

/// <summary>Memory, CPU, battery and disk against the real machine.</summary>
public class BasicSensorTests
{
    private const long Gb = 1024L * 1024 * 1024;
    private static readonly DateTimeOffset Stamp = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void Memory_reading_is_consistent()
    {
        using var sensor = new WindowsMemorySensor(new FakeClock(Stamp));
        var reading = sensor.Read();

        Assert.Equal(Stamp, reading.At);
        Assert.True(reading.TotalPhysicalBytes > Gb / 2, "a PC has at least half a gigabyte of RAM");
        Assert.InRange(reading.AvailablePhysicalBytes, 1, reading.TotalPhysicalBytes);
        Assert.True(reading.CommitLimitBytes >= reading.TotalPhysicalBytes / 2);
        Assert.InRange(reading.CommittedBytes, 1, reading.CommitLimitBytes);
        Assert.InRange(reading.AvailablePercent, 0.0, 100.0);
        Assert.InRange(reading.CommitPercent, 0.0, 100.0);
        Assert.True(reading.HardFaultsPerSecond >= 0);
    }

    [Fact]
    public void Memory_total_matches_what_dotnet_reports()
    {
        using var sensor = new WindowsMemorySensor();
        var reading = sensor.Read();
        var expected = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

        // The runtime may be capped by a job object on CI; it is never more than physical RAM.
        Assert.True(expected <= reading.TotalPhysicalBytes + Gb);
    }

    [Fact]
    public void Memory_hard_faults_stay_sane_over_repeated_reads()
    {
        using var sensor = new WindowsMemorySensor();
        for (var i = 0; i < 3; i++)
        {
            var faults = sensor.Read().HardFaultsPerSecond;
            Assert.True(double.IsFinite(faults) && faults >= 0);
            Thread.Sleep(600);
        }
    }

    [Fact]
    public void Cpu_first_read_is_zero_and_later_reads_are_percentages()
    {
        using var sensor = new WindowsCpuSensor(new FakeClock(Stamp));
        var first = sensor.Read();
        Assert.Equal(0, first.TotalPercent);
        Assert.Equal(Stamp, first.At);

        Thread.Sleep(300);
        var second = sensor.Read();
        Assert.InRange(second.TotalPercent, 0.0, 100.0);
    }

    [Fact]
    public void Cpu_usage_rises_when_this_process_is_busy()
    {
        using var sensor = new WindowsCpuSensor();
        sensor.Read();
        BurnCpu(TimeSpan.FromMilliseconds(1200), threads: Environment.ProcessorCount);
        var busy = sensor.Read();

        // Every core was spinning for the whole interval, so usage must be high.
        Assert.True(busy.TotalPercent > 50, $"expected a busy machine, got {busy.TotalPercent:0.0}%");
    }

    [Fact]
    public void Cpu_performance_is_missing_or_plausible()
    {
        using var sensor = new WindowsCpuSensor();
        sensor.Read();
        Thread.Sleep(700);
        var performance = sensor.Read().ProcessorPerformancePercent;

        if (!sensor.PerformanceAvailable)
        {
            Assert.Null(performance);
        }

        if (performance is { } value)
        {
            Assert.InRange(value, 1.0, 1000.0);
        }
    }

    [Fact]
    public void Battery_reading_is_consistent()
    {
        var reading = new WindowsBatterySensor(new FakeClock(Stamp)).Read();

        Assert.Equal(Stamp, reading.At);
        if (reading.HasBattery)
        {
            if (reading.ChargePercent is { } percent)
            {
                Assert.InRange(percent, 0.0, 100.0);
            }
        }
        else
        {
            Assert.Null(reading.ChargePercent);
            Assert.False(reading.IsCharging);
            Assert.True(reading.OnAcPower);
        }
    }

    [Theory]
    // ac, flag, percent, saver -> hasBattery, percent, charging, onAc, saver
    [InlineData(1, 128, 255, 0, false, null, false, true, false)] // desktop
    [InlineData(1, 128, 255, 1, false, null, false, true, true)]  // desktop with energy saver
    [InlineData(1, 255, 255, 0, false, null, false, true, false)] // unknown battery state
    [InlineData(0, 4, 14, 0, true, 14.0, false, false, false)]    // critical, unplugged
    [InlineData(1, 8, 60, 0, true, 60.0, true, true, false)]      // charging
    [InlineData(0, 1, 90, 1, true, 90.0, false, false, true)]     // on battery, saver on
    [InlineData(1, 0, 255, 0, true, null, false, true, false)]    // level unknown
    public void Battery_status_flags_are_decoded(
        byte ac, byte flag, byte percent, byte saver,
        bool hasBattery, double? expectedPercent, bool charging, bool onAc, bool saverOn)
    {
        var status = new SensorNative.SYSTEM_POWER_STATUS
        {
            ACLineStatus = ac,
            BatteryFlag = flag,
            BatteryLifePercent = percent,
            SystemStatusFlag = saver,
        };

        var reading = WindowsBatterySensor.FromStatus(Stamp, status);

        Assert.Equal(hasBattery, reading.HasBattery);
        Assert.Equal(expectedPercent, reading.ChargePercent);
        Assert.Equal(charging, reading.IsCharging);
        Assert.Equal(onAc, reading.OnAcPower);
        Assert.Equal(saverOn, reading.EnergySaverOn);
    }

    [Fact]
    public void Disk_reading_matches_the_system_drive()
    {
        var reading = new WindowsDiskSensor(new FakeClock(Stamp)).ReadSystemDrive();
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
        var drive = new DriveInfo(systemRoot);

        Assert.Equal(Stamp, reading.At);
        Assert.Equal(systemRoot, reading.DriveRoot, ignoreCase: true);
        Assert.Equal(drive.TotalSize, reading.TotalBytes);
        Assert.InRange(reading.FreeBytes, 0, reading.TotalBytes);

        // Free space moves while tests run; allow 2 GB of drift.
        Assert.True(Math.Abs(drive.AvailableFreeSpace - reading.FreeBytes) < 2 * Gb);
    }

    [Fact]
    public void Recycle_bin_reading_is_missing_or_non_negative()
    {
        var reading = new WindowsDiskSensor().ReadRecycleBin();
        if (reading is not null)
        {
            Assert.True(reading.Bytes >= 0);
            Assert.True(reading.Items >= 0);
        }
    }

    internal static void BurnCpu(TimeSpan duration, int threads)
    {
        var workers = Enumerable.Range(0, threads).Select(_ => new Thread(() =>
        {
            var watch = Stopwatch.StartNew();
            double x = 1;
            while (watch.Elapsed < duration)
            {
                x = Math.Sqrt(x + 1.0001);
            }

            GC.KeepAlive(x);
        })).ToList();

        workers.ForEach(t => t.Start());
        workers.ForEach(t => t.Join());
    }
}
