using System.IO;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Sensors;
using Sprout.Core.Settings;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;
using Sprout.Core.Time;
using Sprout.Windows.Sensors;

namespace Sprout.App.Health;

/// <summary>One reading of the PC and the mood it gives. Used from the sampling thread only.</summary>
internal interface IHealthSampler : IDisposable
{
    /// <summary>The clock the readings are stamped with (a fake one in simulate mode).</summary>
    DateTimeOffset Now { get; }

    /// <param name="sinceLast">Real time since the previous call.</param>
    (SystemSnapshot Snapshot, MoodResult Result) Sample(TimeSpan sinceLast);
}

/// <summary>The real thing: Windows sensors feeding the real mood engine.</summary>
internal sealed class LiveSampler : IHealthSampler
{
    private readonly WindowsSensors _sensors;
    private readonly ISnapshotSource _source;
    private readonly IMoodEngine _engine;

    public LiveSampler(SproutSettings settings)
    {
        _sensors = new WindowsSensors(SystemClock.Instance);
        _source = _sensors.CreateSnapshotSource();
        _engine = new MoodEngine(
            SystemClock.Instance,
            settings.Thresholds,
            new BusyList(settings.BusyAllowances),
            new MoodEngineOptions { NeverQuit = settings.NeverQuit });

        // CPU figures are "since the previous sample", so the first sample only sets the baseline.
        _source.Capture();
    }

    public DateTimeOffset Now => SystemClock.Instance.Now;

    public (SystemSnapshot Snapshot, MoodResult Result) Sample(TimeSpan sinceLast)
    {
        var snapshot = _source.Capture();
        return (snapshot, _engine.Update(snapshot));
    }

    public void Dispose() => _sensors.Dispose();
}

/// <summary>
/// Simulate mode: fake sensors set to one of the <see cref="Scenarios"/>, so every mood
/// can be looked at without stressing the PC (and Drowsy without a battery).
/// </summary>
internal sealed class SimulatedSampler : IHealthSampler
{
    private static readonly TimeSpan FastForward = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan FastForwardStep = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly FakeClock _clock;
    private readonly FakeSensors _sensors;
    private readonly ISnapshotSource _source;
    private readonly AppId? _actOn;
    private IMoodEngine _engine;
    private Mood? _pending;
    private volatile bool _quiet;

    /// <param name="actOn">
    /// Development aid: the scenario's culprit becomes this program instead of a made-up
    /// one, so a fix can be tried for real on a test program the developer started.
    /// </param>
    public SimulatedSampler(Mood mood, AppId? actOn = null)
    {
        _actOn = actOn;
        _clock = new FakeClock(DateTimeOffset.Now);
        _sensors = new FakeSensors(_clock);
        _source = _sensors.ToSnapshotSource();
        _engine = new MoodEngine(_clock);
        Current = mood;
        Rebuild(mood);
    }

    /// <summary>The mood being simulated.</summary>
    public Mood Current { get; private set; }

    public DateTimeOffset Now => _clock.Now;

    /// <summary>Switches to another mood on the next sample. Safe to call from any thread.</summary>
    public void Force(Mood mood)
    {
        lock (_gate)
        {
            _pending = mood;
        }
    }

    /// <summary>
    /// Pretends an app is (or is no longer) full screen, which is quiet time for nudges.
    /// Safe to call from any thread.
    /// </summary>
    public bool Quiet
    {
        get => _quiet;
        set => _quiet = value;
    }

    public (SystemSnapshot Snapshot, MoodResult Result) Sample(TimeSpan sinceLast)
    {
        Mood? pending;
        lock (_gate)
        {
            pending = _pending;
            _pending = null;
        }

        if (pending is { } mood)
        {
            Current = mood;
            Rebuild(mood);
        }
        else if (sinceLast > TimeSpan.Zero)
        {
            _clock.Advance(sinceLast);
        }

        _sensors.Quiet = QuietState.Calm(default) with { FullScreenApp = _quiet };
        var snapshot = _source.Capture();
        return (snapshot, _engine.Update(snapshot));
    }

    public void Dispose()
    {
    }

    /// <summary>
    /// Moods need their condition to last a few minutes. A fresh engine and a fast-forwarded
    /// fake clock make the chosen mood show at once instead of after a wait.
    /// </summary>
    private void Rebuild(Mood mood)
    {
        Scenarios.Apply(_sensors, mood);
        if (_actOn is { } target && _sensors.Apps.Count > 0)
        {
            // Every scenario lists its culprit first.
            var name = Path.GetFileNameWithoutExtension(target.ExecutablePath);
            _sensors.Apps = [_sensors.Apps[0] with { App = target, DisplayName = name }, .. _sensors.Apps.Skip(1)];
        }

        _engine = new MoodEngine(_clock);
        for (var elapsed = TimeSpan.Zero; elapsed < FastForward; elapsed += FastForwardStep)
        {
            _engine.Update(_source.Capture());
            _clock.Advance(FastForwardStep);
        }
    }
}
