using System.Diagnostics;
using System.Globalization;
using Sprout.Core.Moods;
using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;
using Sprout.Core.Time;
using Sprout.Probe;
using Sprout.Windows.Sensors;

// Dev tool: prints what the sensors see, every few seconds, with the mood they produce.
//
//   dotnet run --project src/Sprout.Probe                       real Windows sensors
//   dotnet run --project src/Sprout.Probe -- --simulate wilted  a scenario from Sprout.Core
//   dotnet run --project src/Sprout.Probe -- --help

var options = ProbeOptions.Parse(args);
if (options.Error is not null)
{
    Console.Error.WriteLine(options.Error);
    Console.Error.WriteLine();
    Console.Error.WriteLine(ProbeOptions.Usage);
    return 2;
}

if (options.ShowHelp)
{
    Console.WriteLine(ProbeOptions.Usage);
    return 0;
}

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

return options.Simulate is { } mood ? RunSimulated(mood) : RunReal();

int RunReal()
{
    using var sensors = new WindowsSensors();
    var timed = options.ShowTimings ? new TimedSnapshotSource(sensors, SystemClock.Instance) : null;
    var source = timed ?? sensors.CreateSnapshotSource();
    var (engine, engineName) = MoodEngines.Create(SystemClock.Instance);
    var self = new SelfMeter();

    // CPU figures are "since the previous sample", so take one sample and wait a moment.
    source.Capture();
    if (stop.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(1)))
    {
        return 0;
    }

    RecycleBinReading? bin = null;
    var binReadAt = long.MinValue;

    for (var tick = 1; !stop.IsCancellationRequested; tick++)
    {
        var started = Stopwatch.GetTimestamp();
        var snapshot = source.Capture();
        var sampleTime = Stopwatch.GetElapsedTime(started);
        var result = engine.Update(snapshot);

        // The Recycle Bin can be slow to measure: at most once a minute.
        if (binReadAt == long.MinValue || Environment.TickCount64 - binReadAt >= 60_000)
        {
            bin = sensors.Disk.ReadRecycleBin();
            binReadAt = Environment.TickCount64;
        }

        var ports = options.ShowPorts ? sensors.Ports.ListListeners() : null;
        var notes = new List<string>();
        if (!sensors.Memory.HardFaultsAvailable)
        {
            notes.Add("hard-fault counter unavailable");
        }

        if (!sensors.Cpu.PerformanceAvailable)
        {
            notes.Add("processor performance counter unavailable");
        }

        if (!sensors.Apps.GpuAvailable)
        {
            notes.Add("GPU counters unavailable");
        }

        if (timed is not null)
        {
            notes.Add("sensor timings: " + timed.LastTimings);
        }

        Table.Print(Console.Out, new TableInput(
            "real Windows sensors", tick, snapshot, result, engineName, options.Top, bin, ports, notes,
            self.Measure(), sampleTime));

        if (options.Count > 0 && tick >= options.Count)
        {
            break;
        }

        if (stop.Token.WaitHandle.WaitOne(options.Interval))
        {
            break;
        }
    }

    return 0;
}

int RunSimulated(Mood mood)
{
    var clock = new FakeClock(DateTimeOffset.Now);
    var sensors = new FakeSensors(clock);
    Scenarios.Apply(sensors, mood);
    ISnapshotSource source = sensors.ToSnapshotSource();
    var (engine, engineName) = MoodEngines.Create(clock);

    // Moods need their condition to last a few minutes. Fast-forward the fake clock so
    // the first table already shows the mood instead of making you wait.
    var step = TimeSpan.FromSeconds(5);
    for (var elapsed = TimeSpan.Zero; elapsed < TimeSpan.FromMinutes(10); elapsed += step)
    {
        engine.Update(source.Capture());
        clock.Advance(step);
    }

    var self = new SelfMeter();
    for (var tick = 1; !stop.IsCancellationRequested; tick++)
    {
        var started = Stopwatch.GetTimestamp();
        var snapshot = source.Capture();
        var sampleTime = Stopwatch.GetElapsedTime(started);
        var result = engine.Update(snapshot);
        IReadOnlyList<ListeningPort>? ports = options.ShowPorts ? ((IPortSource)sensors).ListListeners() : null;

        Table.Print(Console.Out, new TableInput(
            $"simulated: {mood}", tick, snapshot, result, engineName, options.Top, null, ports,
            ["fake clock, fast-forwarded 10 minutes before the first table"], self.Measure(), sampleTime));

        if (options.Count > 0 && tick >= options.Count)
        {
            break;
        }

        if (stop.Token.WaitHandle.WaitOne(options.Interval))
        {
            break;
        }

        clock.Advance(options.Interval);
    }

    return 0;
}
