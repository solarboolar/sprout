using Sprout.App.Health;
using Sprout.Core;
using Sprout.Core.History;
using Sprout.Storage;

namespace Sprout.App.Report;

/// <summary>
/// Writes how the PC is doing into Sprout's history database, one row a minute, so the
/// report has a week to show. Fed from the sampling thread: the readings are already
/// there, so recording costs one small write a minute and no extra measuring.
/// </summary>
/// <remarks>
/// Only real readings are recorded. Simulate mode never gets a recorder, so made-up moods
/// can't end up in the real history. The database stays in Sprout's data folder and keeps
/// seven days (CLAUDE.md, hard rule 3).
/// </remarks>
internal sealed class HistoryRecorder(string? databasePath = null) : IDisposable
{
    private const int FailuresLogged = 3;

    private readonly string _databasePath = databasePath ?? SproutPaths.HistoryDatabase;
    private readonly MinuteAggregator _minutes = new();
    private readonly Lock _gate = new();
    private SqliteHistoryStore? _store;
    private int _failures;
    private bool _disposed;

    /// <summary>Takes one reading. A finished minute is written; the rest waits for its minute to end.</summary>
    public void Add(HealthUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            Guarded(() =>
            {
                if (_minutes.Add(update.Snapshot, update.Result) is { } minute)
                {
                    Write(minute);
                }
            });
        }
    }

    /// <summary>Writes the minute in progress and closes the database.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Guarded(() =>
            {
                if (_minutes.Flush() is { } minute)
                {
                    Write(minute);
                }
            });

            _store?.Dispose();
            _store = null;
        }
    }

    private void Write(MinuteSample minute)
    {
        // Opened on the first write and kept: the store tidies old rows about once an hour,
        // and it can only keep track of that hour while it stays open.
        _store ??= new SqliteHistoryStore(_databasePath);
        _store.Append(minute);
    }

    /// <summary>A history that can't be written must never stop the readings: note it a few times, then stay quiet.</summary>
    private void Guarded(Action write)
    {
        try
        {
            write();
            _failures = 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (++_failures <= FailuresLogged)
            {
                AppLog.Write("A minute of history could not be written", e);
            }

            // Start again with a fresh connection next time.
            _store?.Dispose();
            _store = null;
        }
    }
}
