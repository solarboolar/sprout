using Sprout.Core.Moods;
using Sprout.Core.Signals;
using Sprout.Windows.Sensors;

namespace Sprout.Probe;

/// <summary>The probe's own cost, so we can check it stays light (hard rule 4).</summary>
/// <param name="AveragePercent">Share of all cores since the probe started.</param>
/// <param name="LastPercent">Share of all cores since the previous table.</param>
internal readonly record struct SelfUsage(double AveragePercent, double LastPercent, long WorkingSetBytes);

/// <summary>Measures this process's CPU the way Task Manager does: as a share of all cores.</summary>
internal sealed class SelfMeter
{
    private readonly long _startedAt = Environment.TickCount64;
    private readonly TimeSpan _startCpu = Environment.CpuUsage.TotalTime;
    private long _lastAt;
    private TimeSpan _lastCpu;

    public SelfMeter()
    {
        _lastAt = _startedAt;
        _lastCpu = _startCpu;
    }

    public SelfUsage Measure()
    {
        var now = Environment.TickCount64;
        var cpu = Environment.CpuUsage.TotalTime;
        var average = Percent(cpu - _startCpu, now - _startedAt);
        var last = Percent(cpu - _lastCpu, now - _lastAt);
        _lastAt = now;
        _lastCpu = cpu;
        return new SelfUsage(average, last, Environment.WorkingSet);
    }

    private static double Percent(TimeSpan cpu, long wallMs) =>
        wallMs > 0 ? 100.0 * cpu.TotalMilliseconds / (wallMs * Environment.ProcessorCount) : 0;
}

internal sealed record TableInput(
    string Source,
    int Tick,
    SystemSnapshot Snapshot,
    MoodResult Result,
    string EngineName,
    int Top,
    RecycleBinReading? RecycleBin,
    IReadOnlyList<ListeningPort>? Ports,
    IReadOnlyList<string> Notes,
    SelfUsage Self,
    TimeSpan SampleTime);

/// <summary>Formats one table. Plain appended text, so it also reads well when piped to a file.</summary>
internal static class Table
{
    private const double Mb = 1024.0 * 1024;
    private const double Gb = 1024.0 * Mb;

    public static void Print(TextWriter output, TableInput input)
    {
        var s = input.Snapshot;
        var memory = s.Memory;
        var w = new StringWriter();

        w.WriteLine($"=== Sprout.Probe  {s.At:HH:mm:ss}  table {input.Tick}  ({input.Source}) ===");

        var usedPercent = memory.TotalPhysicalBytes > 0 ? 100 - memory.AvailablePercent : 0;
        w.WriteLine(
            $"Memory   {usedPercent,5:0.0}% in use   {memory.AvailablePhysicalBytes / Gb:0.0} GB available of {memory.TotalPhysicalBytes / Gb:0.0} GB" +
            $"   committed {memory.CommittedBytes / Gb:0.0} / {memory.CommitLimitBytes / Gb:0.0} GB ({memory.CommitPercent:0}%)" +
            $"   hard faults {memory.HardFaultsPerSecond:0}/s");

        var performance = s.Cpu.ProcessorPerformancePercent is { } p ? $"{p:0}%" : "n/a";
        w.WriteLine($"CPU      {s.Cpu.TotalPercent,5:0.0}% in use   processor performance {performance}");

        var battery = s.Battery;
        var batteryText = battery.HasBattery
            ? $"{(battery.ChargePercent is { } c ? $"{c:0}%" : "level unknown")}, {(battery.IsCharging ? "charging" : "not charging")}, {(battery.OnAcPower ? "plugged in" : "on battery")}"
            : "none (desktop)";
        w.WriteLine($"Battery  {batteryText}, energy saver {OnOff(battery.EnergySaverOn)}");

        var disk = s.SystemDisk;
        var bin = input.RecycleBin is { } b ? $"   Recycle Bin {FormatBytes(b.Bytes)}, {b.Items} item(s)" : string.Empty;
        w.WriteLine(
            $"Disk     {disk.DriveRoot}  {disk.FreeBytes / Gb:0.0} GB free of {disk.TotalBytes / Gb:0.0} GB ({disk.FreePercent:0.0}% free){bin}");

        var quiet = s.Quiet;
        w.WriteLine(
            $"Quiet    {(quiet.IsQuiet ? "YES" : "no")}  (camera {OnOff(quiet.CameraInUse)}, microphone {OnOff(quiet.MicrophoneInUse)}, " +
            $"full screen {OnOff(quiet.FullScreenApp)}, presenting {OnOff(quiet.PresentationMode)}, do not disturb {OnOff(quiet.DoNotDisturb)})");

        w.WriteLine($"Mood     {input.Result.Mood}: {input.Result.Summary}  [{input.EngineName}]");
        if (input.Result.Culprit is { } culprit)
        {
            w.WriteLine($"         culprit: {culprit.DisplayName} ({culprit.Why})");
        }

        if (input.Result.Explanation is { } why)
        {
            w.WriteLine($"         why: {why.Summary} (for {why.SustainedFor:hh\\:mm\\:ss})");
        }

        w.WriteLine();
        w.WriteLine($"Apps: {s.Apps.Count} groups, {s.Apps.Sum(a => a.ProcessCount)} processes");
        PrintApps(w, $"Top {input.Top} by memory", s.Apps.OrderByDescending(a => a.WorkingSetBytes).Take(input.Top));
        PrintApps(w, $"Top {input.Top} by CPU", s.Apps.OrderByDescending(a => a.CpuPercent).ThenByDescending(a => a.WorkingSetBytes).Take(input.Top));

        if (input.Ports is { } ports)
        {
            w.WriteLine();
            w.WriteLine($"Listening TCP ports: {ports.Count}");
            foreach (var port in ports)
            {
                w.WriteLine($"  {port.Port,5}  {port.LocalAddress,-22} pid {port.ProcessId,-6} {port.DisplayName ?? "(unknown)"}");
            }
        }

        w.WriteLine();
        w.WriteLine(
            $"Probe    {input.Self.AveragePercent:0.00}% CPU average, {input.Self.LastPercent:0.00}% since last table, " +
            $"{input.Self.WorkingSetBytes / Mb:0} MB working set, sample took {input.SampleTime.TotalMilliseconds:0.0} ms");
        foreach (var note in input.Notes)
        {
            w.WriteLine($"Note     {note}");
        }

        w.WriteLine();
        output.Write(w.ToString());
        output.Flush();
    }

    private static void PrintApps(TextWriter w, string title, IEnumerable<AppUsage> apps)
    {
        w.WriteLine($"{title,-38} {"procs",5} {"memory",10} {"commit",10} {"CPU",7} {"GPU",6}");
        foreach (var app in apps)
        {
            var name = app.DisplayName.Length > 36 ? app.DisplayName[..35] + "…" : app.DisplayName;
            var gpu = app.GpuPercent is { } g ? $"{g:0.0}%" : "-";
            w.WriteLine(
                $"  {name,-36} {app.ProcessCount,5} {app.WorkingSetBytes / Mb,7:#,0} MB {app.PrivateBytes / Mb,7:#,0} MB {app.CpuPercent,6:0.0}% {gpu,6}" +
                (app.IsPackaged ? "  (Store app)" : string.Empty));
        }
    }

    private static string OnOff(bool value) => value ? "on" : "off";

    private static string FormatBytes(long bytes) =>
        bytes >= Gb ? $"{bytes / Gb:0.0} GB" : $"{bytes / Mb:0} MB";
}
