using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Signals;

namespace Sprout.Core.History;

public sealed record AppMinute(AppId App, string DisplayName, long PrivateBytes, double CpuPercent);

/// <summary>One aggregated minute of history (snapshots are every ~5 s; history keeps minutes).</summary>
public sealed record MinuteSample(
    DateTimeOffset Minute,
    Mood Mood,
    double MemoryAvailablePercent,
    double CpuPercent,
    double? BatteryPercent,
    double DiskFreePercent,
    IReadOnlyList<AppMinute> TopApps);

public sealed record ActionLogEntry(DateTimeOffset At, string FixId, string Title, ActionOutcome Outcome, string Message);

/// <summary>Turns ~5 s snapshots into minute samples.</summary>
public interface IMinuteAggregator
{
    /// <summary>Returns a finished sample when a minute boundary passes, otherwise null.</summary>
    MinuteSample? Add(SystemSnapshot snapshot, MoodResult mood);
}

/// <summary>Persistent history. Implemented with SQLite in Sprout.Storage. Keep 7 days.</summary>
public interface IHistoryStore
{
    void Append(MinuteSample sample);

    IReadOnlyList<MinuteSample> Range(DateTimeOffset from, DateTimeOffset to);

    void LogAction(ActionLogEntry entry);

    IReadOnlyList<ActionLogEntry> Actions(DateTimeOffset from, DateTimeOffset to);

    void Prune(DateTimeOffset olderThan);
}

/// <summary>An app whose memory keeps growing (likely leak).</summary>
public sealed record LeakSuspect(
    AppId App,
    string DisplayName,
    long FromBytes,
    long ToBytes,
    TimeSpan Over,
    double MegabytesPerHour);

public interface ILeakDetector
{
    IReadOnlyList<LeakSuspect> Detect(IReadOnlyList<MinuteSample> history);
}
