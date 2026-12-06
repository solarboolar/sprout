using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Simulation;
using Sprout.Storage;

namespace Sprout.Core.Tests.History;

public sealed class SqliteHistoryStoreTests : IDisposable
{
    private const long Mb = 1024L * 1024;

    /// <summary>Tolerance for percentages, which the store rounds to 0.1.</summary>
    private const double Tenth = 0.0501;

    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "sprout-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly List<SqliteHistoryStore> _open = [];

    public SqliteHistoryStoreTests()
    {
        _path = Path.Combine(_directory, "history.db");
    }

    public void Dispose()
    {
        foreach (var store in _open)
        {
            store.Dispose();
        }

        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp file is not worth failing a test over.
        }
    }

    private SqliteHistoryStore Open(TimeSpan? retention = null)
    {
        var store = new SqliteHistoryStore(_path, retention);
        _open.Add(store);
        return store;
    }

    private static MinuteSample Sample(DateTimeOffset minute, Mood mood = Mood.Thriving, params AppMinute[] apps) =>
        new(minute, mood, 50, 12, null, 40, apps);

    private static AppMinute Browser(long megabytes = 1800, double cpu = 4) =>
        new(Scenarios.Browser, "BigBrowser", megabytes * Mb, cpu);

    private static AppMinute Chat(long megabytes = 600, double cpu = 1) =>
        new(Scenarios.Chat, "ChatApp", megabytes * Mb, cpu);

    [Fact]
    public void Creates_the_database_and_its_folder()
    {
        Assert.False(Directory.Exists(_directory));

        Open();

        Assert.True(File.Exists(_path));
    }

    [Fact]
    public void An_empty_store_returns_nothing()
    {
        var store = Open();

        Assert.Empty(store.Range(T0.AddDays(-7), T0.AddDays(7)));
        Assert.Empty(store.Actions(T0.AddDays(-7), T0.AddDays(7)));
    }

    [Fact]
    public void A_sample_round_trips()
    {
        var store = Open();
        var sample = new MinuteSample(T0, Mood.Wilted, 6.25, 93.4, 57.5, 1.2, [Browser(7200, 9.5), Chat(3600, 2)]);

        store.Append(sample);
        var back = Assert.Single(store.Range(T0, T0.AddMinutes(1)));

        Assert.Equal(T0, back.Minute);
        Assert.Equal(Mood.Wilted, back.Mood);
        // Percentages are kept to a tenth of a percent.
        Assert.Equal(6.25, back.MemoryAvailablePercent, Tenth);
        Assert.Equal(93.4, back.CpuPercent, Tenth);
        Assert.NotNull(back.BatteryPercent);
        Assert.Equal(57.5, back.BatteryPercent.Value, Tenth);
        Assert.Equal(1.2, back.DiskFreePercent, Tenth);
        Assert.Equal(2, back.TopApps.Count);
        Assert.Equal(new AppMinute(Scenarios.Browser, "BigBrowser", 7200 * Mb, 9.5), back.TopApps[0]);
        Assert.Equal(new AppMinute(Scenarios.Chat, "ChatApp", 3600 * Mb, 2), back.TopApps[1]);
    }

    [Fact]
    public void A_pc_without_a_battery_keeps_a_null_battery()
    {
        var store = Open();

        store.Append(Sample(T0));

        Assert.Null(Assert.Single(store.Range(T0, T0.AddMinutes(1))).BatteryPercent);
    }

    [Theory]
    [InlineData(Mood.Thriving)]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    [InlineData(Mood.RootBound)]
    public void Every_mood_round_trips(Mood mood)
    {
        var store = Open();

        store.Append(Sample(T0, mood));

        Assert.Equal(mood, Assert.Single(store.Range(T0, T0.AddMinutes(1))).Mood);
    }

    [Fact]
    public void The_local_utc_offset_survives()
    {
        var store = Open();
        var local = new DateTimeOffset(2026, 12, 6, 15, 30, 0, TimeSpan.FromHours(5.5));

        store.Append(Sample(local));
        var back = Assert.Single(store.Range(local, local.AddMinutes(1)));

        Assert.Equal(local, back.Minute);
        Assert.Equal(TimeSpan.FromHours(5.5), back.Minute.Offset);
    }

    [Fact]
    public void Range_is_in_time_order_and_excludes_the_end()
    {
        var store = Open();
        foreach (var minute in new[] { 3, 1, 4, 0, 2 })
        {
            store.Append(Sample(T0.AddMinutes(minute)));
        }

        var range = store.Range(T0.AddMinutes(1), T0.AddMinutes(4));

        Assert.Equal([T0.AddMinutes(1), T0.AddMinutes(2), T0.AddMinutes(3)], range.Select(s => s.Minute));
    }

    [Fact]
    public void A_backwards_range_is_empty()
    {
        var store = Open();
        store.Append(Sample(T0));

        Assert.Empty(store.Range(T0.AddMinutes(5), T0.AddMinutes(-5)));
    }

    [Fact]
    public void Appending_the_same_minute_again_replaces_it()
    {
        var store = Open();
        store.Append(Sample(T0, Mood.Thriving, Browser(), Chat()));

        store.Append(Sample(T0.AddSeconds(20), Mood.Scorched, Chat(700)));
        var back = Assert.Single(store.Range(T0, T0.AddMinutes(1)));

        Assert.Equal(T0, back.Minute);
        Assert.Equal(Mood.Scorched, back.Mood);
        Assert.Equal(700 * Mb, Assert.Single(back.TopApps).PrivateBytes);
    }

    [Fact]
    public void Stores_at_most_ten_apps_per_minute_in_the_order_given()
    {
        var store = Open();
        var apps = Enumerable.Range(1, 14)
            .Select(n => new AppMinute(new AppId($@"C:\Apps\App{n:00}\app.exe"), $"App {n:00}", (100 - n) * Mb, n))
            .ToArray();

        store.Append(Sample(T0, Mood.Thriving, apps));
        var back = Assert.Single(store.Range(T0, T0.AddMinutes(1)));

        Assert.Equal(SqliteHistoryStore.MaxAppsPerMinute, back.TopApps.Count);
        Assert.Equal(apps.Take(10).Select(a => a.DisplayName), back.TopApps.Select(a => a.DisplayName));
    }

    [Fact]
    public void App_paths_are_matched_ignoring_case_and_the_newest_name_wins()
    {
        var store = Open();
        var shouting = new AppId(Scenarios.Chat.ExecutablePath.ToUpperInvariant());

        store.Append(Sample(T0, Mood.Thriving, new AppMinute(Scenarios.Chat, "chat.exe", 600 * Mb, 1)));
        store.Append(Sample(T0.AddMinutes(1), Mood.Thriving, new AppMinute(shouting, "ChatApp", 650 * Mb, 1)));
        var range = store.Range(T0, T0.AddMinutes(2));

        Assert.Equal(2, range.Count);
        Assert.All(range, s =>
        {
            var app = Assert.Single(s.TopApps);
            Assert.Equal(Scenarios.Chat, app.App);
            Assert.Equal("ChatApp", app.DisplayName);
        });
    }

    [Fact]
    public void Data_survives_closing_and_reopening()
    {
        using (var first = new SqliteHistoryStore(_path))
        {
            first.Append(Sample(T0, Mood.Drowsy, Browser()));
            first.LogAction(new ActionLogEntry(T0, "quit|x", "Quit X", ActionOutcome.Done, "Closed."));
        }

        var second = Open();
        second.Append(Sample(T0.AddMinutes(1), Mood.Thriving, Browser(1900), Chat()));

        var range = second.Range(T0, T0.AddMinutes(2));
        Assert.Equal([Mood.Drowsy, Mood.Thriving], range.Select(s => s.Mood));
        Assert.Equal(Scenarios.Browser, Assert.Single(range[0].TopApps).App);
        Assert.Equal([1900 * Mb, 600 * Mb], range[1].TopApps.Select(a => a.PrivateBytes));
        Assert.Single(second.Actions(T0, T0.AddMinutes(1)));
    }

    [Fact]
    public void Actions_round_trip_in_time_order()
    {
        var store = Open();
        var quit = new QuitAppFix(Scenarios.Chat, "ChatApp");
        var later = new ActionLogEntry(T0.AddMinutes(5).AddMilliseconds(250), quit.Id, quit.Title, ActionOutcome.ClosedToTray, "The window closed but ChatApp kept running.");
        var earlier = new ActionLogEntry(new DateTimeOffset(2026, 12, 6, 12, 2, 0, TimeSpan.FromHours(2)), "emptybin", "Empty Recycle Bin", ActionOutcome.Done, "Freed 2.1 GB.");

        store.LogAction(later);
        store.LogAction(earlier);
        var actions = store.Actions(T0, T0.AddHours(1));

        Assert.Equal([earlier, later], actions);
        Assert.Equal(TimeSpan.FromHours(2), actions[0].At.Offset);
    }

    [Theory]
    [InlineData(ActionOutcome.Done)]
    [InlineData(ActionOutcome.ClosedToTray)]
    [InlineData(ActionOutcome.StillRunning)]
    [InlineData(ActionOutcome.Refused)]
    [InlineData(ActionOutcome.Failed)]
    public void Every_action_outcome_round_trips(ActionOutcome outcome)
    {
        var store = Open();

        store.LogAction(new ActionLogEntry(T0, "id", "Title", outcome, "Message"));

        Assert.Equal(outcome, Assert.Single(store.Actions(T0, T0.AddSeconds(1))).Outcome);
    }

    [Fact]
    public void Actions_range_excludes_the_end()
    {
        var store = Open();
        store.LogAction(new ActionLogEntry(T0, "a", "A", ActionOutcome.Done, ""));
        store.LogAction(new ActionLogEntry(T0.AddMinutes(1), "b", "B", ActionOutcome.Done, ""));

        Assert.Equal(["a"], store.Actions(T0, T0.AddMinutes(1)).Select(a => a.FixId));
    }

    [Fact]
    public void Prune_removes_everything_older_and_keeps_the_rest()
    {
        var store = Open();
        var other = new AppMinute(Scenarios.Editor, "TextEditor", 400 * Mb, 2);
        store.Append(Sample(T0, Mood.Wilted, Browser(), other));
        store.Append(Sample(T0.AddDays(1), Mood.Thriving, Browser()));
        store.Append(Sample(T0.AddDays(2), Mood.Thriving, Browser(), Chat()));
        store.LogAction(new ActionLogEntry(T0, "old", "Old", ActionOutcome.Done, ""));
        store.LogAction(new ActionLogEntry(T0.AddDays(2), "new", "New", ActionOutcome.Done, ""));

        store.Prune(T0.AddDays(1));

        var range = store.Range(T0.AddDays(-1), T0.AddDays(3));
        Assert.Equal([T0.AddDays(1), T0.AddDays(2)], range.Select(s => s.Minute));
        Assert.Equal(2, range[1].TopApps.Count);
        Assert.Equal(["new"], store.Actions(T0.AddDays(-1), T0.AddDays(3)).Select(a => a.FixId));
    }

    [Fact]
    public void An_app_seen_again_after_pruning_is_stored_correctly()
    {
        var store = Open();
        store.Append(Sample(T0, Mood.Thriving, Chat()));
        store.Prune(T0.AddDays(1));

        store.Append(Sample(T0.AddDays(2), Mood.Thriving, Chat(650)));

        var app = Assert.Single(Assert.Single(store.Range(T0, T0.AddDays(3))).TopApps);
        Assert.Equal(new AppMinute(Scenarios.Chat, "ChatApp", 650 * Mb, 1), app);
    }

    [Fact]
    public void Keeps_seven_days_by_default_without_being_asked()
    {
        var store = Open();
        store.Append(Sample(T0, Mood.Wilted, Browser()));
        store.Append(Sample(T0.AddDays(6), Mood.Thriving, Browser()));
        store.LogAction(new ActionLogEntry(T0, "old", "Old", ActionOutcome.Done, ""));

        store.Append(Sample(T0.AddDays(8), Mood.Thriving, Browser()));

        Assert.Equal(TimeSpan.FromDays(7), SqliteHistoryStore.DefaultRetention);
        Assert.Equal(
            [T0.AddDays(6), T0.AddDays(8)],
            store.Range(T0.AddDays(-1), T0.AddDays(9)).Select(s => s.Minute));
        Assert.Empty(store.Actions(T0.AddDays(-1), T0.AddDays(9)));
    }

    [Fact]
    public void Retention_is_configurable()
    {
        var store = Open(TimeSpan.FromHours(1));
        store.Append(Sample(T0));

        store.Append(Sample(T0.AddHours(2)));

        Assert.Equal([T0.AddHours(2)], store.Range(T0, T0.AddHours(3)).Select(s => s.Minute));
    }

    [Fact]
    public void A_full_week_stays_well_under_twenty_megabytes()
    {
        // A busy week: every minute for 7 days, 10 apps a minute drawn from 40 with long paths.
        var random = new Random(1);
        var apps = Enumerable.Range(0, 40)
            .Select(n => (Id: new AppId($@"C:\Program Files\Some Vendor {n:00}\Some Fairly Long Product Name\bin\application{n:00}.exe"), Name: $"Some Product {n:00}"))
            .ToArray();
        const int minutes = 7 * 24 * 60;
        var week = Enumerable.Range(0, minutes).Select(i => new MinuteSample(
            T0.AddMinutes(i),
            (Mood)(i / 600 % 5),
            random.NextDouble() * 100,
            random.NextDouble() * 100,
            random.NextDouble() * 100,
            random.NextDouble() * 100,
            Enumerable.Range(0, 10)
                .Select(slot => apps[(i / 90 + slot * 3) % apps.Length])
                .Select(app => new AppMinute(app.Id, app.Name, random.NextInt64(50 * Mb, 12_000 * Mb), random.NextDouble() * 100))
                .ToArray()));

        using (var store = new SqliteHistoryStore(_path))
        {
            store.AppendRange(week);
            for (var i = 0; i < 200; i++)
            {
                store.LogAction(new ActionLogEntry(T0.AddMinutes(i * 50), $"quit|{apps[i % apps.Length].Id}", $"Quit {apps[i % apps.Length].Name}", ActionOutcome.Done, "Closed normally."));
            }

            Assert.Equal(minutes, store.Range(T0, T0.AddDays(7)).Count);
        }

        var megabytes = new FileInfo(_path).Length / (double)Mb;
        Assert.True(megabytes < 20, $"history.db is {megabytes:F1} MB after 7 days");
        Assert.True(megabytes < 10, $"history.db is {megabytes:F1} MB after 7 days; expected a few MB");
    }

    [Fact]
    public void Feeds_the_leak_detector_through_a_round_trip()
    {
        var store = Open();
        store.AppendRange(Enumerable.Range(0, 181).Select(i =>
            Sample(T0.AddMinutes(i), Mood.Thriving, Browser(1000 + 400 * i / 60), Chat())));

        var suspect = Assert.Single(new LeakDetector().Detect(store.Range(T0, T0.AddHours(4))));

        Assert.Equal(Scenarios.Browser, suspect.App);
        Assert.InRange(suspect.MegabytesPerHour, 390, 410);
    }

    [Fact]
    public void Works_with_the_aggregator_end_to_end()
    {
        var clock = new FakeClock(T0);
        var sensors = new FakeSensors(clock);
        Scenarios.Apply(sensors, Mood.Wilted);
        var source = sensors.ToSnapshotSource();
        var aggregator = new MinuteAggregator();
        var store = Open();

        for (var tick = 0; tick < 12 * 3 + 1; tick++)
        {
            var snapshot = source.Capture();
            var mood = MoodResult.Thriving(snapshot.At) with { Mood = Mood.Wilted };
            if (aggregator.Add(snapshot, mood) is { } finished)
            {
                store.Append(finished);
            }

            clock.Advance(TimeSpan.FromSeconds(5));
        }

        var range = store.Range(T0, T0.AddMinutes(10));
        Assert.Equal([T0, T0.AddMinutes(1), T0.AddMinutes(2)], range.Select(s => s.Minute));
        Assert.All(range, s =>
        {
            Assert.Equal(Mood.Wilted, s.Mood);
            Assert.Equal(6.25, s.MemoryAvailablePercent, Tenth);
            Assert.Equal([Scenarios.Browser, Scenarios.Chat, Scenarios.Editor], s.TopApps.Select(a => a.App));
        });
    }

    [Fact]
    public void Can_be_used_from_several_threads()
    {
        var store = Open();

        Parallel.For(0, 200, i =>
        {
            store.Append(Sample(T0.AddMinutes(i), Mood.Thriving, Browser(1000 + i), Chat()));
            store.LogAction(new ActionLogEntry(T0.AddMinutes(i), $"fix{i}", "Fix", ActionOutcome.Done, ""));
            store.Range(T0, T0.AddMinutes(i));
        });

        Assert.Equal(200, store.Range(T0, T0.AddDays(1)).Count);
        Assert.Equal(200, store.Actions(T0, T0.AddDays(1)).Count);
    }

    [Fact]
    public void Refuses_to_work_after_dispose()
    {
        var store = new SqliteHistoryStore(_path);
        store.Dispose();
        store.Dispose();

        Assert.Throws<ObjectDisposedException>(() => store.Append(Sample(T0)));
    }
}
