using Sprout.Core.Moods;
using Sprout.Core.Simulation;

// Dev tool. Real Windows sensors arrive with the "Sensors" thread (plan/docs/PROJECT.md).
// Until then Probe shows simulated readings: `dotnet run --project src/Sprout.Probe -- wilted`
var mood = args.Length > 0 && Enum.TryParse<Mood>(args[0], ignoreCase: true, out var chosen) ? chosen : Mood.Thriving;

var clock = new FakeClock(DateTimeOffset.Now);
var sensors = new FakeSensors(clock);
Scenarios.Apply(sensors, mood);

var snapshot = sensors.ToSnapshotSource().Capture();
IMoodEngine engine = new PlaceholderMoodEngine();
var result = engine.Update(snapshot);

Console.WriteLine($"Simulated scenario: {mood}");
Console.WriteLine($"Memory   {snapshot.Memory.AvailablePercent,5:0.0}% free, commit {snapshot.Memory.CommitPercent:0.0}%");
Console.WriteLine($"CPU      {snapshot.Cpu.TotalPercent,5:0.0}%, performance {snapshot.Cpu.ProcessorPerformancePercent:0}%");
Console.WriteLine($"Battery  {(snapshot.Battery.HasBattery ? $"{snapshot.Battery.ChargePercent:0}%" : "none")}");
Console.WriteLine($"Disk     {snapshot.SystemDisk.FreePercent,5:0.0}% free");
Console.WriteLine("Top apps by memory:");
foreach (var app in snapshot.Apps.OrderByDescending(a => a.PrivateBytes).Take(5))
{
    Console.WriteLine($"  {app.DisplayName,-12} {app.PrivateBytes / (1024 * 1024),6} MB  {app.CpuPercent,5:0.0}% CPU");
}

Console.WriteLine($"Mood     {result.Mood} ({result.Summary})");
