using Sprout.Core.Apps;
using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.History;

public class MinuteAggregatorTests
{
    private const long Mb = 1024L * 1024;

    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);

    private readonly FakeClock _clock = new(T0);
    private readonly FakeSensors _sensors;
    private readonly ISnapshotSource _source;
    private readonly MinuteAggregator _aggregator = new();

    public MinuteAggregatorTests()
    {
        _sensors = new FakeSensors(_clock);
        Scenarios.Thriving(_sensors);
        _source = _sensors.ToSnapshotSource();
    }

    private static MoodResult MoodAt(DateTimeOffset at, Mood mood) => MoodResult.Thriving(at) with { Mood = mood };

    /// <summary>Captures one snapshot at the current fake time, feeds it in, then moves the clock one tick on.</summary>
    private MinuteSample? Step(Mood mood = Mood.Thriving)
    {
        var snapshot = _source.Capture();
        var finished = _aggregator.Add(snapshot, MoodAt(snapshot.At, mood));
        _clock.Advance(Tick);
        return finished;
    }

    /// <summary>Feeds every remaining tick of the current minute, expecting no sample yet.</summary>
    private void FillMinute(Mood mood = Mood.Thriving)
    {
        var minute = MinuteAggregator.StartOfMinute(_clock.Now);
        while (MinuteAggregator.StartOfMinute(_clock.Now) == minute)
        {
            Assert.Null(Step(mood));
        }
    }

    [Fact]
    public void Returns_nothing_until_the_minute_boundary_passes()
    {
        for (var i = 0; i < 12; i++)
        {
            Assert.Null(Step());
        }

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Equal(T0, sample.Minute);
    }

    [Fact]
    public void One_sample_per_minute()
    {
        var samples = new List<MinuteSample>();
        for (var i = 0; i < 12 * 5 + 1; i++)
        {
            if (Step() is { } sample)
            {
                samples.Add(sample);
            }
        }

        Assert.Equal(
            [T0, T0.AddMinutes(1), T0.AddMinutes(2), T0.AddMinutes(3), T0.AddMinutes(4)],
            samples.Select(s => s.Minute));
    }

    [Fact]
    public void Minute_is_the_start_of_the_minute_even_when_sampling_starts_mid_minute()
    {
        _clock.Set(T0.AddSeconds(42.5));

        // 10:00:42.5, :47.5, :52.5 and :57.5 are all still in the first minute.
        for (var i = 0; i < 4; i++)
        {
            Assert.Null(Step());
        }

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Equal(T0, sample.Minute);
    }

    [Fact]
    public void Minute_keeps_the_snapshot_utc_offset()
    {
        var local = new DateTimeOffset(2026, 12, 6, 12, 30, 20, TimeSpan.FromHours(2));
        _clock.Set(local);
        Step();
        _clock.Set(local.AddMinutes(1));

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 12, 30, 0, TimeSpan.FromHours(2)), sample.Minute);
        Assert.Equal(TimeSpan.FromHours(2), sample.Minute.Offset);
    }

    [Fact]
    public void Averages_memory_cpu_and_disk_over_the_minute()
    {
        const long gb = 1024 * Mb;
        for (var i = 0; i < 12; i++)
        {
            var firstHalf = i < 6;
            _sensors.Cpu = new CpuReading(default, firstHalf ? 10 : 30, 100);
            _sensors.Memory = new MemoryReading(default, 16 * gb, (firstHalf ? 8 : 4) * gb, 32 * gb, 12 * gb, 5);
            _sensors.Disk = new DiskReading(default, @"C:\", 500 * gb, (firstHalf ? 200 : 100) * gb);
            Assert.Null(Step());
        }

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Equal(20, sample.CpuPercent, 6);
        Assert.Equal(37.5, sample.MemoryAvailablePercent, 6);
        Assert.Equal(30, sample.DiskFreePercent, 6);
    }

    [Fact]
    public void Battery_is_null_on_a_pc_without_one()
    {
        FillMinute();

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Null(sample.BatteryPercent);
    }

    [Fact]
    public void Battery_is_averaged_over_the_readings_that_had_one()
    {
        Scenarios.Drowsy(_sensors);
        for (var i = 0; i < 12; i++)
        {
            _sensors.Battery = _sensors.Battery with { ChargePercent = i < 6 ? 14 : 12 };
            Assert.Null(Step(Mood.Drowsy));
        }

        var sample = Step(Mood.Drowsy);

        Assert.NotNull(sample);
        Assert.NotNull(sample.BatteryPercent);
        Assert.Equal(13, sample.BatteryPercent.Value, 6);
    }

    [Fact]
    public void Keeps_the_top_ten_apps_by_memory_biggest_first()
    {
        _sensors.Apps = Enumerable.Range(1, 15)
            .Select(n => new AppUsage(new AppId($@"C:\Apps\App{n:00}\app{n:00}.exe"), $"App {n:00}", 1, n * 100 * Mb, n * 80 * Mb, 1, null))
            .ToArray();
        FillMinute();

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Equal(MinuteAggregator.DefaultTopApps, sample.TopApps.Count);
        Assert.Equal(
            Enumerable.Range(6, 10).Reverse().Select(n => $"App {n:00}"),
            sample.TopApps.Select(a => a.DisplayName));
        Assert.Equal(1500 * Mb, sample.TopApps[0].PrivateBytes);
    }

    [Fact]
    public void Top_app_count_is_configurable()
    {
        var aggregator = new MinuteAggregator(topApps: 2);
        var first = _source.Capture();
        aggregator.Add(first, MoodAt(first.At, Mood.Thriving));
        _clock.Advance(TimeSpan.FromMinutes(1));
        var second = _source.Capture();

        var sample = aggregator.Add(second, MoodAt(second.At, Mood.Thriving));

        Assert.NotNull(sample);
        Assert.Equal([Scenarios.Browser, Scenarios.Chat], sample.TopApps.Select(a => a.App));
    }

    [Fact]
    public void App_memory_is_averaged_while_the_app_was_running_and_cpu_over_the_whole_minute()
    {
        // The editor runs for the first 3 of 12 ticks, using 400 MB and 8% CPU, then quits.
        var withEditor = new AppUsage[]
        {
            new(Scenarios.Browser, "BigBrowser", 14, 1800 * Mb, 1500 * Mb, 4, 2),
            new(Scenarios.Editor, "TextEditor", 3, 400 * Mb, 300 * Mb, 8, null),
        };
        var withoutEditor = new AppUsage[]
        {
            new(Scenarios.Browser, "BigBrowser", 14, 2000 * Mb, 1500 * Mb, 6, 2),
        };
        for (var i = 0; i < 12; i++)
        {
            _sensors.Apps = i < 3 ? withEditor : withoutEditor;
            Assert.Null(Step());
        }

        var sample = Step();

        Assert.NotNull(sample);
        var browser = sample.TopApps.Single(a => a.App == Scenarios.Browser);
        var editor = sample.TopApps.Single(a => a.App == Scenarios.Editor);
        Assert.Equal(1950 * Mb, browser.PrivateBytes);
        Assert.Equal(5.5, browser.CpuPercent, 6);
        Assert.Equal(400 * Mb, editor.PrivateBytes);
        Assert.Equal(2, editor.CpuPercent, 6);
    }

    [Fact]
    public void An_app_listed_twice_in_one_snapshot_is_summed()
    {
        _sensors.Apps =
        [
            new(Scenarios.Chat, "ChatApp", 2, 300 * Mb, 200 * Mb, 1, null),
            new(new AppId(Scenarios.Chat.ExecutablePath.ToUpperInvariant()), "ChatApp", 1, 100 * Mb, 80 * Mb, 2, null),
        ];
        FillMinute();

        var sample = Step();

        Assert.NotNull(sample);
        var chat = Assert.Single(sample.TopApps);
        Assert.Equal(400 * Mb, chat.PrivateBytes);
        Assert.Equal(3, chat.CpuPercent, 6);
    }

    [Fact]
    public void Uses_the_latest_display_name()
    {
        _sensors.Apps = [new(Scenarios.Chat, "chat.exe", 1, 300 * Mb, 200 * Mb, 1, null)];
        Step();
        _sensors.Apps = [new(Scenarios.Chat, "ChatApp", 1, 300 * Mb, 200 * Mb, 1, null)];
        FillMinute();

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Equal("ChatApp", Assert.Single(sample.TopApps).DisplayName);
    }

    [Fact]
    public void Mood_is_the_one_held_for_most_of_the_minute()
    {
        for (var i = 0; i < 12; i++)
        {
            Assert.Null(Step(i < 4 ? Mood.Thriving : Mood.Wilted));
        }

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Equal(Mood.Wilted, sample.Mood);
    }

    [Fact]
    public void A_brief_mood_does_not_take_over_the_minute()
    {
        for (var i = 0; i < 12; i++)
        {
            Assert.Null(Step(i >= 10 ? Mood.Scorched : Mood.Thriving));
        }

        var sample = Step(Mood.Scorched);

        Assert.NotNull(sample);
        Assert.Equal(Mood.Thriving, sample.Mood);
    }

    [Theory]
    [InlineData(Mood.Thriving, Mood.RootBound)]
    [InlineData(Mood.RootBound, Mood.Thriving)]
    public void A_tied_minute_takes_the_later_mood(Mood firstHalf, Mood secondHalf)
    {
        for (var i = 0; i < 12; i++)
        {
            Assert.Null(Step(i < 6 ? firstHalf : secondHalf));
        }

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Equal(secondHalf, sample.Mood);
    }

    [Fact]
    public void A_new_minute_starts_clean()
    {
        _sensors.Cpu = new CpuReading(default, 90, 100);
        _sensors.Apps = [new(Scenarios.Renderer, "VideoTool", 2, 2100 * Mb, 1900 * Mb, 78, 90)];
        FillMinute(Mood.Scorched);
        Scenarios.Thriving(_sensors);
        Assert.Equal(Mood.Scorched, Step()!.Mood);
        FillMinute();

        var second = Step();

        Assert.NotNull(second);
        Assert.Equal(T0.AddMinutes(1), second.Minute);
        Assert.Equal(Mood.Thriving, second.Mood);
        Assert.Equal(12, second.CpuPercent, 6);
        Assert.DoesNotContain(second.TopApps, a => a.App == Scenarios.Renderer);
    }

    [Fact]
    public void A_gap_such_as_sleep_produces_no_samples_for_the_missing_minutes()
    {
        Step();
        _clock.Advance(TimeSpan.FromHours(3));

        var beforeSleep = Step();
        FillMinute();
        var afterSleep = Step();

        Assert.NotNull(beforeSleep);
        Assert.Equal(T0, beforeSleep.Minute);
        Assert.NotNull(afterSleep);
        Assert.Equal(MinuteAggregator.StartOfMinute(T0 + Tick + TimeSpan.FromHours(3)), afterSleep.Minute);
    }

    [Fact]
    public void A_clock_that_jumps_back_finishes_the_minute_instead_of_mixing_two()
    {
        _clock.Set(T0.AddMinutes(30));
        Step();
        _clock.Set(T0.AddMinutes(10));

        var sample = Step();

        Assert.NotNull(sample);
        Assert.Equal(T0.AddMinutes(30), sample.Minute);
    }

    [Fact]
    public void Flush_returns_the_unfinished_minute_once()
    {
        Assert.Null(_aggregator.Flush());
        Step();
        Step();

        var partial = _aggregator.Flush();

        Assert.NotNull(partial);
        Assert.Equal(T0, partial.Minute);
        Assert.Equal(3, partial.TopApps.Count);
        Assert.Null(_aggregator.Flush());
    }

    [Theory]
    [InlineData(Mood.Thriving)]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    [InlineData(Mood.RootBound)]
    public void Every_scenario_aggregates_to_its_own_numbers(Mood mood)
    {
        Scenarios.Apply(_sensors, mood);
        var expected = _source.Capture();
        FillMinute(mood);

        var sample = Step(mood);

        Assert.NotNull(sample);
        Assert.Equal(mood, sample.Mood);
        Assert.Equal(expected.Memory.AvailablePercent, sample.MemoryAvailablePercent, 6);
        Assert.Equal(expected.Cpu.TotalPercent, sample.CpuPercent, 6);
        Assert.Equal(expected.SystemDisk.FreePercent, sample.DiskFreePercent, 6);
        Assert.Equal(expected.Battery.ChargePercent, sample.BatteryPercent);
        Assert.Equal(
            expected.Apps.OrderByDescending(a => a.PrivateBytes).Select(a => (a.App, a.PrivateBytes)),
            sample.TopApps.Select(a => (a.App, a.PrivateBytes)));
    }
}
