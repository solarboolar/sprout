using System.Text.Json;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Settings;
using Sprout.Core.Sharing;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests;

// These tests pin down the shared contract that parallel threads build against.
// If one fails after your change, you changed the contract: flag it in your PR.

public class AppIdTests
{
    [Fact]
    public void Equality_ignores_case()
    {
        Assert.Equal(new AppId(@"C:\Apps\Chat\chat.exe"), new AppId(@"c:\apps\CHAT\Chat.EXE"));
    }

    [Fact]
    public void FileName_handles_windows_paths_on_any_os()
    {
        Assert.Equal("chat.exe", new AppId(@"C:\Apps\Chat\chat.exe").FileName);
    }

    [Fact]
    public void Round_trips_through_json()
    {
        var id = new AppId(@"C:\Apps\Chat\chat.exe");
        var back = JsonSerializer.Deserialize<AppId>(JsonSerializer.Serialize(id));
        Assert.Equal(id, back);
    }

    [Fact]
    public void Rejects_empty_path()
    {
        Assert.ThrowsAny<ArgumentException>(() => new AppId(" "));
    }
}

public class ReadingTests
{
    [Fact]
    public void Memory_percentages()
    {
        var m = new MemoryReading(default, 1000, 250, 2000, 1500, 0);
        Assert.Equal(25, m.AvailablePercent, 3);
        Assert.Equal(75, m.CommitPercent, 3);
    }

    [Fact]
    public void Zero_totals_do_not_divide_by_zero()
    {
        Assert.Equal(0, new MemoryReading(default, 0, 0, 0, 0, 0).AvailablePercent);
        Assert.Equal(0, new DiskReading(default, @"C:\", 0, 0).FreePercent);
    }

    [Fact]
    public void Quiet_when_any_signal_is_set()
    {
        Assert.False(QuietState.Calm(default).IsQuiet);
        Assert.True((QuietState.Calm(default) with { MicrophoneInUse = true }).IsQuiet);
    }
}

public class BusyListTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void One_hour_allowance_expires()
    {
        var list = new BusyList([new BusyAllowance(Scenarios.Renderer, BusyScope.OneHour, T0)]);
        Assert.True(list.IsAllowedBusy(Scenarios.Renderer, T0.AddMinutes(59)));
        Assert.False(list.IsAllowedBusy(Scenarios.Renderer, T0.AddMinutes(61)));
    }

    [Fact]
    public void Always_allowance_never_expires_and_only_covers_its_app()
    {
        var list = new BusyList([new BusyAllowance(Scenarios.Renderer, BusyScope.Always, T0)]);
        Assert.True(list.IsAllowedBusy(Scenarios.Renderer, T0.AddDays(300)));
        Assert.False(list.IsAllowedBusy(Scenarios.Browser, T0));
    }
}

public class ProtectionDefaultsTests
{
    [Theory]
    [InlineData("explorer")]
    [InlineData("csrss")]
    [InlineData("dwm")]
    public void System_processes_are_protected(string name) =>
        Assert.Contains(name, ProtectedProcessDefaults.System);

    [Theory]
    [InlineData("WindowsTerminal")]
    [InlineData("pwsh")]
    [InlineData("cmd")]
    public void Terminals_are_protected(string name) =>
        Assert.Contains(name, ProtectedProcessDefaults.Terminals);
}

public class FixOfferTests
{
    [Fact]
    public void Ids_are_distinct_per_kind()
    {
        FixOffer[] fixes =
        [
            new QuitAppFix(Scenarios.Chat, "ChatApp"),
            new ForceQuitAppFix(Scenarios.Chat, "ChatApp"),
            new RestartAppFix(Scenarios.Chat, "ChatApp"),
            new EmptyRecycleBinFix(1024, 3),
            new StopServerFix(3000, 1234, "node"),
            new OpenEnergySaverFix(),
            new RunCleanupCommandFix("npm cache", "npm cache clean --force", null),
        ];
        Assert.Equal(fixes.Length, fixes.Select(f => f.Id).Distinct().Count());
    }

    [Fact]
    public void Quitting_warns_about_unsaved_work()
    {
        Assert.Equal(FixRisk.MayLoseUnsavedWork, new QuitAppFix(Scenarios.Chat, "ChatApp").Risk);
        Assert.Equal(FixRisk.Destructive, new ForceQuitAppFix(Scenarios.Chat, "ChatApp").Risk);
    }
}

public class JsonContractTests
{
    [Fact]
    public void Status_document_round_trips_with_readable_enums()
    {
        var doc = new StatusDocument(
            StatusJson.CurrentSchemaVersion,
            new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero),
            "Fern",
            Mood.RootBound,
            "Disk nearly full.",
            new StatusCulprit("Downloads", @"C:\Users\me\Downloads", "38 GB"),
            [new StatusVital(Vital.Space, VitalLevel.Bad, "6 GB free")],
            [new StatusApp("ChatApp", @"C:\Apps\ChatApp\chat.exe", 600, 1.5)],
            [new StatusMoodSpan(default, default, Mood.Thriving)]);

        var json = StatusJson.Serialize(doc);
        Assert.Contains("\"mood\": \"rootBound\"", json);

        var back = StatusJson.Deserialize(json)!;
        Assert.Equal(doc.Mood, back.Mood);
        Assert.Equal(doc.PlantName, back.PlantName);
        Assert.Equal(doc.Culprit, back.Culprit);
        Assert.Single(back.TopApps);
    }

    [Fact]
    public void Settings_round_trip_including_busy_allowances()
    {
        var settings = new SproutSettings
        {
            PlantName = "Fern",
            NeverQuit = ["code.exe"],
            BusyAllowances = [new BusyAllowance(Scenarios.Renderer, BusyScope.Always, default)],
            Thresholds = new Thresholds { DrowsyBatteryPercentBelow = 15 },
        };

        var back = SettingsJson.Deserialize(SettingsJson.Serialize(settings));

        Assert.Equal("Fern", back.PlantName);
        Assert.Equal(["code.exe"], back.NeverQuit);
        Assert.Equal(Scenarios.Renderer, back.BusyAllowances.Single().App);
        Assert.Equal(15, back.Thresholds.DrowsyBatteryPercentBelow);
        Assert.Equal(new Thresholds().Priority, back.Thresholds.Priority);
    }

    [Fact]
    public void Empty_settings_json_gives_defaults()
    {
        var s = SettingsJson.Deserialize("{}");
        Assert.Equal("Sprout", s.PlantName);
        Assert.Equal("Ctrl+Alt+H", s.Hotkey);
        Assert.False(s.LocalSharingEnabled);
    }
}

public class ScenarioTests
{
    private static readonly Thresholds Defaults = new();

    private static SystemSnapshot SnapshotFor(Mood mood)
    {
        var sensors = new FakeSensors(new FakeClock(DateTimeOffset.UnixEpoch));
        Scenarios.Apply(sensors, mood);
        return sensors.ToSnapshotSource().Capture();
    }

    [Fact]
    public void Thriving_crosses_no_threshold()
    {
        var s = SnapshotFor(Mood.Thriving);
        Assert.True(s.Memory.AvailablePercent > Defaults.WiltedRecoverAvailablePercentAbove);
        Assert.True(s.Cpu.TotalPercent < Defaults.ScorchedRecoverCpuPercentBelow);
        Assert.False(s.Battery.HasBattery);
        Assert.True(s.SystemDisk.FreePercent > Defaults.RootBoundRecoverFreePercentAbove);
    }

    [Fact]
    public void Wilted_scenario_meets_the_memory_trigger()
    {
        var m = SnapshotFor(Mood.Wilted).Memory;
        Assert.True(m.AvailablePercent < Defaults.WiltedAvailablePercentBelow);
        Assert.True(m.CommitPercent > Defaults.WiltedCommitPercentAbove);
        Assert.True(m.HardFaultsPerSecond > Defaults.WiltedHardFaultsPerSecondAbove);
    }

    [Fact]
    public void Scorched_scenario_meets_both_heat_triggers()
    {
        var c = SnapshotFor(Mood.Scorched).Cpu;
        Assert.True(c.TotalPercent > Defaults.ScorchedCpuPercentAbove);
        Assert.True(c.ProcessorPerformancePercent < Defaults.ScorchedThrottlePerformancePercentBelow);
    }

    [Fact]
    public void Drowsy_scenario_meets_the_battery_trigger()
    {
        var b = SnapshotFor(Mood.Drowsy).Battery;
        Assert.True(b.HasBattery && !b.IsCharging);
        Assert.True(b.ChargePercent < Defaults.DrowsyBatteryPercentBelow);
    }

    [Fact]
    public void RootBound_scenario_meets_the_disk_trigger()
    {
        var d = SnapshotFor(Mood.RootBound).SystemDisk;
        Assert.True(d.FreePercent < Defaults.RootBoundFreePercentBelow || d.FreeBytes < Defaults.RootBoundFreeBytesBelow);
    }

    [Fact]
    public void Placeholder_engine_always_thrives()
    {
        var result = new PlaceholderMoodEngine().Update(SnapshotFor(Mood.Wilted));
        Assert.Equal(Mood.Thriving, result.Mood);
        Assert.Equal(4, result.Vitals.Count);
    }
}
