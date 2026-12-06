using System.Collections.Concurrent;
using System.Diagnostics;
using Sprout.App.Plant;
using Sprout.Core.Actions;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Signals;

namespace Sprout.App.Health;

/// <summary>Everything the tray and flyout show for one reading.</summary>
internal sealed record HealthUpdate(SystemSnapshot Snapshot, MoodResult Result, PlantState Plant, GrowthStage Stage);

/// <summary>
/// The sampling loop. Runs on a background thread so the UI thread never waits on a sensor:
/// read the PC, ask the mood engine, let the plant grow, tell whoever is listening.
/// </summary>
internal sealed class HealthMonitor : IDisposable
{
    private static readonly TimeSpan PlantSaveInterval = TimeSpan.FromMinutes(5);

    private readonly Func<IHealthSampler> _createSampler;
    private readonly IPlantStore _plants;
    private volatile string _plantName;
    private readonly GrowthTracker _tracker = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly ConcurrentQueue<FixOffer> _fixes = new();
    private Task? _loop;
    private volatile bool _flyoutOpen;

    /// <param name="createSampler">Called once, on the sampling thread (creating sensors takes a moment).</param>
    public HealthMonitor(Func<IHealthSampler> createSampler, IPlantStore plants, string plantName)
    {
        _createSampler = createSampler;
        _plants = plants;
        _plantName = plantName;
    }

    /// <summary>Raised on the sampling thread after every reading.</summary>
    public event Action<HealthUpdate>? Updated;

    /// <summary>The most recent reading, or null before the first one.</summary>
    public HealthUpdate? Latest { get; private set; }

    /// <summary>Simulate mode: show this growth stage instead of the plant's real one.</summary>
    public GrowthStage? StageOverride { get; set; }

    public void Start() => _loop ??= Task.Run(() => RunAsync(_stop.Token));

    /// <summary>While the flyout is open the gauges should feel live.</summary>
    public void SetFlyoutOpen(bool open)
    {
        _flyoutOpen = open;
        if (open)
        {
            SampleNow();
        }
    }

    /// <summary>
    /// A fix did its job: the plant grows a little for it, and the next reading is taken
    /// right away so the gauges show the difference. Safe to call from any thread.
    /// </summary>
    public void RecordFix(FixOffer fix)
    {
        ArgumentNullException.ThrowIfNull(fix);
        _fixes.Enqueue(fix);
        SampleNow();
    }

    /// <summary>
    /// The plant got a new name in Settings. Its saved state takes the name at the next
    /// reading; nothing else about the plant changes. Safe to call from any thread.
    /// </summary>
    public void Rename(string plantName)
    {
        if (!string.IsNullOrWhiteSpace(plantName))
        {
            _plantName = plantName;
        }
    }

    /// <summary>Takes the next reading right away instead of waiting for the timer.</summary>
    public void SampleNow()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // A reading is already on its way.
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
            // The loop logs its own failures.
        }

        _stop.Dispose();
        _wake.Dispose();
    }

    private async Task RunAsync(CancellationToken stop)
    {
        IHealthSampler? sampler = null;
        var plant = _plants.Load(_plantName, DateTimeOffset.Now);
        var savedPlant = plant;
        var lastSave = Stopwatch.GetTimestamp();
        try
        {
            sampler = _createSampler();
            if (sampler is LiveSampler)
            {
                // Give the "since the previous sample" CPU figures something to measure.
                await Task.Delay(TimeSpan.FromSeconds(1), stop).ConfigureAwait(false);
            }

            var last = Stopwatch.GetTimestamp();
            var failures = 0;
            while (!stop.IsCancellationRequested)
            {
                var delay = SamplingCadence.Attentive;
                try
                {
                    var elapsed = Stopwatch.GetElapsedTime(last);
                    last = Stopwatch.GetTimestamp();

                    var (snapshot, result) = sampler.Sample(elapsed);
                    while (_fixes.TryDequeue(out var fix))
                    {
                        plant = _tracker.RecordFix(plant, fix, sampler.Now);
                    }

                    if (_plantName is { } name && plant.Name != name)
                    {
                        plant = plant with { Name = name };
                    }

                    plant = _tracker.Advance(plant, result, elapsed);
                    var stage = StageOverride ?? _tracker.StageOf(plant, sampler.Now);

                    var update = new HealthUpdate(snapshot, result, plant, stage);
                    Latest = update;
                    Updated?.Invoke(update);

                    if (!ReferenceEquals(plant, savedPlant) && Stopwatch.GetElapsedTime(lastSave) >= PlantSaveInterval)
                    {
                        _plants.Save(plant);
                        savedPlant = plant;
                        lastSave = Stopwatch.GetTimestamp();
                    }

                    delay = SamplingCadence.Next(result, _flyoutOpen);
                    failures = 0;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // One bad reading must not stop the plant. Log the first few, then stay quiet.
                    if (++failures <= 3)
                    {
                        AppLog.Write("A reading failed", e);
                    }
                }

                await _wake.WaitAsync(delay, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Sprout is closing.
        }
        catch (Exception e)
        {
            AppLog.Write("The sampling loop stopped", e);
        }
        finally
        {
            if (!ReferenceEquals(plant, savedPlant))
            {
                _plants.Save(plant);
            }

            sampler?.Dispose();
        }
    }
}
