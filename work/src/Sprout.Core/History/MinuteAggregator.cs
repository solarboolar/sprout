using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Signals;

namespace Sprout.Core.History;

/// <summary>
/// Turns ~5 s snapshots into one <see cref="MinuteSample"/> per clock minute.
/// <list type="bullet">
/// <item>Memory, CPU, battery and disk are the average of the minute's readings.</item>
/// <item>The mood is the one held for most of the minute; on a tie, the later one.</item>
/// <item>Each app's memory is its average while it was running; its CPU is averaged over the
/// whole minute, so an app that ran for 15 s at 8% counts as 2%.</item>
/// <item>Only the biggest apps by memory are kept (10 by default), biggest first.</item>
/// </list>
/// Minutes with no snapshots (sleep, Sprout not running) produce no sample. Not thread-safe:
/// feed it from the one sampling loop.
/// </summary>
public sealed class MinuteAggregator : IMinuteAggregator
{
    public const int DefaultTopApps = 10;

    private readonly int _topApps;
    private readonly Dictionary<AppId, AppTotals> _apps = [];
    private readonly Dictionary<Mood, MoodTally> _moods = [];

    private DateTimeOffset _minute;
    private int _count;
    private double _memorySum;
    private double _cpuSum;
    private double _diskSum;
    private double _batterySum;
    private int _batteryCount;
    private Mood _lastMood;

    /// <param name="topApps">How many apps to keep per minute, by memory.</param>
    public MinuteAggregator(int topApps = DefaultTopApps)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(topApps);
        _topApps = topApps;
    }

    /// <summary>The start of the clock minute containing <paramref name="at"/>, in the same UTC offset.</summary>
    public static DateTimeOffset StartOfMinute(DateTimeOffset at) =>
        new(at.Ticks - (at.Ticks % TimeSpan.TicksPerMinute), at.Offset);

    /// <inheritdoc />
    /// <remarks>
    /// The finished sample is for the minute before <paramref name="snapshot"/>'s. A snapshot from
    /// any other minute than the one being collected finishes it, including after a gap or a clock
    /// that moved backwards.
    /// </remarks>
    public MinuteSample? Add(SystemSnapshot snapshot, MoodResult mood)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(mood);

        var minute = StartOfMinute(snapshot.At);
        MinuteSample? finished = null;
        if (_count > 0 && minute != _minute)
        {
            finished = Build();
            Reset();
        }

        if (_count == 0)
        {
            _minute = minute;
        }

        Accumulate(snapshot, mood);
        return finished;
    }

    /// <summary>
    /// Returns the minute collected so far, even though it isn't over, and starts afresh. Call it
    /// when Sprout exits so the last partial minute isn't lost. Null when nothing was collected.
    /// </summary>
    public MinuteSample? Flush()
    {
        if (_count == 0)
        {
            return null;
        }

        var sample = Build();
        Reset();
        return sample;
    }

    private void Accumulate(SystemSnapshot snapshot, MoodResult mood)
    {
        _count++;
        _memorySum += snapshot.Memory.AvailablePercent;
        _cpuSum += snapshot.Cpu.TotalPercent;
        _diskSum += snapshot.SystemDisk.FreePercent;
        if (snapshot.Battery is { HasBattery: true, ChargePercent: { } charge })
        {
            _batterySum += charge;
            _batteryCount++;
        }

        _moods[mood.Mood] = new MoodTally(_moods.GetValueOrDefault(mood.Mood).Count + 1, _count);
        _lastMood = mood.Mood;

        foreach (var app in snapshot.Apps)
        {
            if (!_apps.TryGetValue(app.App, out var totals))
            {
                totals = new AppTotals();
                _apps.Add(app.App, totals);
            }

            // An app listed twice in one snapshot is summed, but still counts as one sighting.
            if (totals.LastSeenIn != _count)
            {
                totals.LastSeenIn = _count;
                totals.SeenIn++;
            }

            totals.DisplayName = app.DisplayName;
            totals.BytesSum += app.PrivateBytes;
            totals.CpuSum += app.CpuPercent;
        }
    }

    private MinuteSample Build()
    {
        var top = _apps
            .Select(pair => new AppMinute(
                pair.Key,
                pair.Value.DisplayName,
                pair.Value.BytesSum / pair.Value.SeenIn,
                pair.Value.CpuSum / _count))
            .OrderByDescending(app => app.PrivateBytes)
            .ThenBy(app => app.App.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .Take(_topApps)
            .ToArray();

        return new MinuteSample(
            _minute,
            DominantMood(),
            _memorySum / _count,
            _cpuSum / _count,
            _batteryCount > 0 ? _batterySum / _batteryCount : (double?)null,
            _diskSum / _count,
            top);
    }

    private Mood DominantMood()
    {
        var best = _lastMood;
        var bestTally = default(MoodTally);
        foreach (var (mood, tally) in _moods)
        {
            if (tally.Count > bestTally.Count ||
                (tally.Count == bestTally.Count && tally.LastSeenIn > bestTally.LastSeenIn))
            {
                best = mood;
                bestTally = tally;
            }
        }

        return best;
    }

    private void Reset()
    {
        _apps.Clear();
        _moods.Clear();
        _count = 0;
        _memorySum = 0;
        _cpuSum = 0;
        _diskSum = 0;
        _batterySum = 0;
        _batteryCount = 0;
    }

    private readonly record struct MoodTally(int Count, int LastSeenIn);

    private sealed class AppTotals
    {
        public string DisplayName { get; set; } = string.Empty;

        public long BytesSum { get; set; }

        public double CpuSum { get; set; }

        /// <summary>Number of snapshots this minute that listed the app.</summary>
        public int SeenIn { get; set; }

        /// <summary>Which snapshot (1-based count within the minute) last listed the app.</summary>
        public int LastSeenIn { get; set; }
    }
}
