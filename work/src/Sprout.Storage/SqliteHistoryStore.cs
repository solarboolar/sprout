using System.Globalization;
using Microsoft.Data.Sqlite;
using Sprout.Core;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.History;
using Sprout.Core.Moods;

namespace Sprout.Storage;

/// <summary>
/// History in one small SQLite file (normally <see cref="SproutPaths.HistoryDatabase"/>).
/// <para>
/// One row per minute, up to <see cref="MaxAppsPerMinute"/> app rows per minute, and a log of
/// the fixes the user ran. To stay small (a few MB for a week) numbers are stored as compact
/// integers: percentages in tenths of a percent, memory in KB, time as whole minutes. Values
/// read back are rounded accordingly. App paths and names are stored once, not per minute.
/// </para>
/// <para>
/// Ranges are half-open: <c>from</c> is included, <c>to</c> is not. Data older than the
/// retention (7 days by default) is removed automatically about once an hour as samples are
/// appended; <see cref="Prune"/> does it on demand. Thread-safe. Nothing leaves this file.
/// </para>
/// </summary>
public sealed class SqliteHistoryStore : IHistoryStore, IDisposable
{
    /// <summary>App rows kept per minute; extra apps in a sample are dropped.</summary>
    public const int MaxAppsPerMinute = 10;

    public static readonly TimeSpan DefaultRetention = TimeSpan.FromDays(7);

    private const int SchemaVersion = 1;
    private const long MillisecondsPerMinute = 60_000;
    private const long AutoPruneEveryMinutes = 60;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS minutes (
            minute      INTEGER PRIMARY KEY,   -- whole minutes since the Unix epoch (UTC)
            offset_min  INTEGER NOT NULL,      -- local UTC offset, to show local times again
            mood        INTEGER NOT NULL,
            mem_avail   INTEGER NOT NULL,      -- tenths of a percent
            cpu         INTEGER NOT NULL,      -- tenths of a percent
            battery     INTEGER,               -- tenths of a percent; NULL without a battery
            disk_free   INTEGER NOT NULL       -- tenths of a percent
        );

        CREATE TABLE IF NOT EXISTS apps (
            id    INTEGER PRIMARY KEY,
            path  TEXT NOT NULL UNIQUE COLLATE NOCASE,
            name  TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS minute_apps (
            minute      INTEGER NOT NULL,
            slot        INTEGER NOT NULL,      -- 0 = biggest app that minute
            app_id      INTEGER NOT NULL,
            private_kb  INTEGER NOT NULL,
            cpu         INTEGER NOT NULL,      -- tenths of a percent
            PRIMARY KEY (minute, slot)
        ) WITHOUT ROWID;

        CREATE INDEX IF NOT EXISTS ix_minute_apps_app ON minute_apps (app_id, minute);

        CREATE TABLE IF NOT EXISTS actions (
            id          INTEGER PRIMARY KEY,
            at_ms       INTEGER NOT NULL,      -- milliseconds since the Unix epoch (UTC)
            offset_min  INTEGER NOT NULL,
            fix_id      TEXT NOT NULL,
            title       TEXT NOT NULL,
            outcome     TEXT NOT NULL,
            message     TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS ix_actions_at ON actions (at_ms);
        """;

    private readonly object _gate = new();
    private readonly SqliteConnection _connection;
    private readonly TimeSpan _retention;
    private readonly Dictionary<AppId, KnownApp> _knownApps = [];
    private long? _lastAutoPruneMinute;
    private bool _disposed;

    /// <param name="databasePath">The database file. It and its folder are created if missing.</param>
    /// <param name="retention">How long to keep history. Defaults to 7 days.</param>
    public SqliteHistoryStore(string databasePath, TimeSpan? retention = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _retention = retention ?? DefaultRetention;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_retention, TimeSpan.Zero, nameof(retention));

        var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // No pooling: closing the store must really close the file.
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());

        try
        {
            _connection.Open();
            CreateSchema();
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    /// <summary>Opens the history database in Sprout's data folder.</summary>
    public static SqliteHistoryStore OpenDefault() => new(SproutPaths.HistoryDatabase);

    /// <summary>Stores one minute. A second sample for the same minute replaces the first.</summary>
    public void Append(MinuteSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        AppendRange([sample]);
    }

    /// <summary>Stores many minutes in one transaction (much faster than one at a time).</summary>
    public void AppendRange(IEnumerable<MinuteSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        lock (_gate)
        {
            ThrowIfDisposed();
            long? newest = null;
            try
            {
                using var transaction = _connection.BeginTransaction();
                using var writer = new SampleWriter(this, transaction);
                foreach (var sample in samples)
                {
                    var minute = writer.Write(sample);
                    newest = newest is { } seen ? Math.Max(seen, minute) : minute;
                }

                transaction.Commit();
            }
            catch
            {
                // A rolled-back transaction may have taken new app rows with it.
                _knownApps.Clear();
                throw;
            }

            if (newest is { } latest &&
                (_lastAutoPruneMinute is not { } last || Math.Abs(latest - last) >= AutoPruneEveryMinutes))
            {
                _lastAutoPruneMinute = latest;
                var cutoff = latest - (long)Math.Ceiling(_retention.TotalMinutes);
                PruneCore(cutoff, cutoff * MillisecondsPerMinute);
            }
        }
    }

    /// <summary>Minutes starting at or after <paramref name="from"/> and before <paramref name="to"/>, oldest first.</summary>
    public IReadOnlyList<MinuteSample> Range(DateTimeOffset from, DateTimeOffset to)
    {
        var lower = FirstMinuteAtOrAfter(from);
        var upper = FirstMinuteAtOrAfter(to);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (upper <= lower)
            {
                return [];
            }

            var apps = new Dictionary<long, (AppId Id, string Name)>();
            using (var command = _connection.CreateCommand())
            {
                command.CommandText = "SELECT id, path, name FROM apps;";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    apps[reader.GetInt64(0)] = (new AppId(reader.GetString(1)), reader.GetString(2));
                }
            }

            var topApps = new Dictionary<long, List<AppMinute>>();
            using (var command = _connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT minute, app_id, private_kb, cpu
                    FROM minute_apps
                    WHERE minute >= $from AND minute < $to
                    ORDER BY minute, slot;
                    """;
                command.Parameters.AddWithValue("$from", lower);
                command.Parameters.AddWithValue("$to", upper);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (!apps.TryGetValue(reader.GetInt64(1), out var app))
                    {
                        continue;
                    }

                    var minute = reader.GetInt64(0);
                    if (!topApps.TryGetValue(minute, out var list))
                    {
                        list = new List<AppMinute>(MaxAppsPerMinute);
                        topApps.Add(minute, list);
                    }

                    list.Add(new AppMinute(app.Id, app.Name, reader.GetInt64(2) * 1024, FromTenths(reader.GetInt64(3))));
                }
            }

            var samples = new List<MinuteSample>();
            using (var command = _connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT minute, offset_min, mood, mem_avail, cpu, battery, disk_free
                    FROM minutes
                    WHERE minute >= $from AND minute < $to
                    ORDER BY minute;
                    """;
                command.Parameters.AddWithValue("$from", lower);
                command.Parameters.AddWithValue("$to", upper);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var minute = reader.GetInt64(0);
                    IReadOnlyList<AppMinute> top = Array.Empty<AppMinute>();
                    if (topApps.TryGetValue(minute, out var found))
                    {
                        top = found;
                    }

                    samples.Add(new MinuteSample(
                        ToTime(minute * MillisecondsPerMinute, reader.GetInt64(1)),
                        MoodFromCode(reader.GetInt64(2)),
                        FromTenths(reader.GetInt64(3)),
                        FromTenths(reader.GetInt64(4)),
                        reader.IsDBNull(5) ? (double?)null : FromTenths(reader.GetInt64(5)),
                        FromTenths(reader.GetInt64(6)),
                        top));
                }
            }

            return samples;
        }
    }

    /// <summary>Records a fix the user ran. Times are kept to the millisecond.</summary>
    public void LogAction(ActionLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO actions (at_ms, offset_min, fix_id, title, outcome, message)
                VALUES ($at, $offset, $fix, $title, $outcome, $message);
                """;
            command.Parameters.AddWithValue("$at", entry.At.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$offset", OffsetMinutes(entry.At));
            command.Parameters.AddWithValue("$fix", entry.FixId ?? string.Empty);
            command.Parameters.AddWithValue("$title", entry.Title ?? string.Empty);
            command.Parameters.AddWithValue("$outcome", entry.Outcome.ToString());
            command.Parameters.AddWithValue("$message", entry.Message ?? string.Empty);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Actions at or after <paramref name="from"/> and before <paramref name="to"/>, oldest first.</summary>
    public IReadOnlyList<ActionLogEntry> Actions(DateTimeOffset from, DateTimeOffset to)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT at_ms, offset_min, fix_id, title, outcome, message
                FROM actions
                WHERE at_ms >= $from AND at_ms < $to
                ORDER BY at_ms, id;
                """;
            command.Parameters.AddWithValue("$from", from.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$to", to.ToUnixTimeMilliseconds());

            var entries = new List<ActionLogEntry>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                entries.Add(new ActionLogEntry(
                    ToTime(reader.GetInt64(0), reader.GetInt64(1)),
                    reader.GetString(2),
                    reader.GetString(3),
                    Enum.TryParse<ActionOutcome>(reader.GetString(4), out var outcome) ? outcome : ActionOutcome.Failed,
                    reader.GetString(5)));
            }

            return entries;
        }
    }

    /// <summary>Removes minutes and actions from before <paramref name="olderThan"/>, and apps no longer referenced.</summary>
    public void Prune(DateTimeOffset olderThan)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            PruneCore(FirstMinuteAtOrAfter(olderThan), olderThan.ToUnixTimeMilliseconds());
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _connection.Dispose();
        }
    }

    private void CreateSchema()
    {
        // WAL + NORMAL: one small write a minute without forcing the disk to flush every time.
        Execute("PRAGMA journal_mode = WAL;");
        Execute("PRAGMA synchronous = NORMAL;");

        using var transaction = _connection.BeginTransaction();
        Execute(Schema, transaction);
        transaction.Commit();

        using var version = _connection.CreateCommand();
        version.CommandText = "PRAGMA user_version;";
        if (Convert.ToInt64(version.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
        {
            Execute($"PRAGMA user_version = {SchemaVersion.ToString(CultureInfo.InvariantCulture)};");
        }
    }

    private void PruneCore(long beforeMinute, long beforeMilliseconds)
    {
        using var transaction = _connection.BeginTransaction();
        using (var command = _connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                DELETE FROM minute_apps WHERE minute < $minute;
                DELETE FROM minutes WHERE minute < $minute;
                DELETE FROM actions WHERE at_ms < $ms;
                DELETE FROM apps WHERE id NOT IN (SELECT app_id FROM minute_apps);
                """;
            command.Parameters.AddWithValue("$minute", beforeMinute);
            command.Parameters.AddWithValue("$ms", beforeMilliseconds);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        _knownApps.Clear();
    }

    private void Execute(string sql, SqliteTransaction? transaction = null)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static long FirstMinuteAtOrAfter(DateTimeOffset at) =>
        (long)Math.Ceiling(at.ToUnixTimeMilliseconds() / (double)MillisecondsPerMinute);

    private static long MinuteOf(DateTimeOffset at) =>
        (long)Math.Floor(at.ToUnixTimeMilliseconds() / (double)MillisecondsPerMinute);

    private static long OffsetMinutes(DateTimeOffset at) => (long)at.Offset.TotalMinutes;

    private static DateTimeOffset ToTime(long unixMilliseconds, long offsetMinutes) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds).ToOffset(TimeSpan.FromMinutes(offsetMinutes));

    private static long ToTenths(double percent) =>
        double.IsFinite(percent) ? (long)Math.Round(Math.Clamp(percent, 0, 1000) * 10, MidpointRounding.AwayFromZero) : 0;

    private static double FromTenths(long tenths) => tenths / 10.0;

    // Moods are stored by fixed numbers, so reordering the enum can't rewrite history.
    private static long MoodCode(Mood mood) => mood switch
    {
        Mood.Thriving => 0,
        Mood.Wilted => 1,
        Mood.Scorched => 2,
        Mood.Drowsy => 3,
        Mood.RootBound => 4,
        _ => 100 + (long)mood,
    };

    private static Mood MoodFromCode(long code) => code switch
    {
        0 => Mood.Thriving,
        1 => Mood.Wilted,
        2 => Mood.Scorched,
        3 => Mood.Drowsy,
        4 => Mood.RootBound,
        >= 100 => (Mood)(int)(code - 100),
        _ => Mood.Thriving,
    };

    private readonly record struct KnownApp(long Id, string Name);

    /// <summary>Prepared statements for writing samples inside one transaction.</summary>
    private sealed class SampleWriter : IDisposable
    {
        private readonly SqliteHistoryStore _store;
        private readonly SqliteCommand _minute;
        private readonly SqliteCommand _clearApps;
        private readonly SqliteCommand _app;
        private readonly SqliteCommand _upsertKnownApp;
        private readonly SqliteCommand _findKnownApp;

        public SampleWriter(SqliteHistoryStore store, SqliteTransaction transaction)
        {
            _store = store;
            _minute = Command(transaction, """
                INSERT OR REPLACE INTO minutes (minute, offset_min, mood, mem_avail, cpu, battery, disk_free)
                VALUES ($minute, $offset, $mood, $mem, $cpu, $battery, $disk);
                """, "$minute", "$offset", "$mood", "$mem", "$cpu", "$battery", "$disk");
            _clearApps = Command(transaction, "DELETE FROM minute_apps WHERE minute = $minute;", "$minute");
            _app = Command(transaction, """
                INSERT INTO minute_apps (minute, slot, app_id, private_kb, cpu)
                VALUES ($minute, $slot, $app, $kb, $cpu);
                """, "$minute", "$slot", "$app", "$kb", "$cpu");
            _upsertKnownApp = Command(transaction, """
                INSERT INTO apps (path, name) VALUES ($path, $name)
                ON CONFLICT (path) DO UPDATE SET name = excluded.name;
                """, "$path", "$name");
            _findKnownApp = Command(transaction, "SELECT id FROM apps WHERE path = $path;", "$path");
        }

        /// <summary>Writes one sample and returns its minute number.</summary>
        public long Write(MinuteSample sample)
        {
            ArgumentNullException.ThrowIfNull(sample);
            var minute = MinuteOf(sample.Minute);

            Set(_minute, "$minute", minute);
            Set(_minute, "$offset", OffsetMinutes(sample.Minute));
            Set(_minute, "$mood", MoodCode(sample.Mood));
            Set(_minute, "$mem", ToTenths(sample.MemoryAvailablePercent));
            Set(_minute, "$cpu", ToTenths(sample.CpuPercent));
            Set(_minute, "$battery", sample.BatteryPercent is { } battery ? ToTenths(battery) : DBNull.Value);
            Set(_minute, "$disk", ToTenths(sample.DiskFreePercent));
            _minute.ExecuteNonQuery();

            Set(_clearApps, "$minute", minute);
            _clearApps.ExecuteNonQuery();

            var slot = 0;
            foreach (var app in sample.TopApps)
            {
                if (slot >= MaxAppsPerMinute)
                {
                    break;
                }

                if (string.IsNullOrWhiteSpace(app.App.ExecutablePath))
                {
                    continue;
                }

                Set(_app, "$minute", minute);
                Set(_app, "$slot", slot);
                Set(_app, "$app", AppRowFor(app.App, app.DisplayName ?? string.Empty));
                Set(_app, "$kb", Math.Max(0, app.PrivateBytes) / 1024);
                Set(_app, "$cpu", ToTenths(app.CpuPercent));
                _app.ExecuteNonQuery();
                slot++;
            }

            return minute;
        }

        public void Dispose()
        {
            _minute.Dispose();
            _clearApps.Dispose();
            _app.Dispose();
            _upsertKnownApp.Dispose();
            _findKnownApp.Dispose();
        }

        private long AppRowFor(AppId app, string name)
        {
            if (_store._knownApps.TryGetValue(app, out var known) && known.Name == name)
            {
                return known.Id;
            }

            Set(_upsertKnownApp, "$path", app.ExecutablePath);
            Set(_upsertKnownApp, "$name", name);
            _upsertKnownApp.ExecuteNonQuery();

            Set(_findKnownApp, "$path", app.ExecutablePath);
            var id = Convert.ToInt64(_findKnownApp.ExecuteScalar(), CultureInfo.InvariantCulture);
            _store._knownApps[app] = new KnownApp(id, name);
            return id;
        }

        private SqliteCommand Command(SqliteTransaction transaction, string sql, params string[] parameters)
        {
            var command = _store._connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            foreach (var name in parameters)
            {
                command.Parameters.Add(new SqliteParameter { ParameterName = name });
            }

            return command;
        }

        private static void Set(SqliteCommand command, string name, object value) =>
            command.Parameters[name].Value = value;
    }
}
