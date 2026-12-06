using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sprout.App;
using Sprout.App.Confirm;
using Sprout.App.Dev;
using Sprout.App.Report;
using Sprout.App.Settings;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Settings;
using Sprout.Core.Simulation;
using Sprout.Storage;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The report drawn for real (to a picture, without a window), and the pieces around it:
/// the timeline strip, folder measuring, history recording, the data sources and the
/// wiring that keeps simulated fixes away from the real PC. Everything on disk happens in a
/// temporary folder made for the test.
/// </summary>
public sealed class ReportPiecesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SproutReportTests-" + Guid.NewGuid().ToString("N"));

    public ReportPiecesTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary folder is not worth failing a test over.
        }
    }

    // ---- the view -----------------------------------------------------------------------

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void The_whole_report_draws_in_both_themes(bool week, bool dark)
    {
        OnUiThread(() =>
        {
            var period = week ? ReportPeriod.Week : ReportPeriod.Today;
            var picture = ReportSnapshots.Render(ReportSnapshots.ViewModelFor(Mood.Wilted, period), dark, scale: 1);

            Assert.Equal((int)ReportView.DesignWidth, picture.PixelWidth);
            Assert.True(picture.PixelHeight > 1500, $"every section is laid out ({picture.PixelHeight} px tall)");

            // Light and dark really differ: the corner is the window's background.
            Assert.Equal(dark, PixelAt(picture, 4, 4).R < 128);
        });
    }

    [Theory]
    [InlineData(false, 0x3E, 0xA3, 0x70, 0xD6, 0xAB, 0x00)]
    [InlineData(true, 0x4A, 0xB5, 0x83, 0xC2, 0x8B, 0x0A)]
    public void The_timeline_is_painted_in_the_themes_mood_colours(bool dark, byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
    {
        OnUiThread(() =>
        {
            var picture = ReportSnapshots.Render(ReportSnapshots.ViewModelFor(Mood.Wilted, ReportPeriod.Week), dark, scale: 1);

            // The strips sit in the first card; look there for solid stretches of two moods.
            var top = Pixels(picture, 0, 0, picture.PixelWidth, 520);
            Assert.True(Count(top, Color.FromRgb(r1, g1, b1)) > 2000, "Thriving stretches are drawn");
            Assert.True(Count(top, Color.FromRgb(r2, g2, b2)) > 100, "Wilted stretches are drawn");
        });
    }

    [Fact]
    public void The_week_is_taller_than_today_and_a_first_day_is_shorter_than_both()
    {
        OnUiThread(() =>
        {
            var today = ReportSnapshots.Render(ReportSnapshots.ViewModelFor(Mood.Wilted, ReportPeriod.Today), dark: false, scale: 1);
            var week = ReportSnapshots.Render(ReportSnapshots.ViewModelFor(Mood.Wilted, ReportPeriod.Week), dark: false, scale: 1);
            var first = ReportSnapshots.Render(ReportSnapshots.Empty(), dark: false, scale: 1);

            Assert.True(week.PixelHeight > today.PixelHeight);
            Assert.True(first.PixelHeight > 600 && first.PixelHeight < today.PixelHeight);
        });
    }

    [Fact]
    public void The_report_still_lays_out_in_a_narrow_window()
    {
        OnUiThread(() =>
        {
            var picture = ReportSnapshots.Render(ReportSnapshots.ViewModelFor(Mood.Scorched, ReportPeriod.Week), dark: false, scale: 1, width: 600);

            Assert.Equal(600, picture.PixelWidth);
            Assert.True(picture.PixelHeight > 1500);
        });
    }

    [Fact]
    public void Snapshot_mode_saves_the_report_pictures()
    {
        OnUiThread(() =>
        {
            var files = ReportSnapshots.Save(_folder, "Sprout", Sprout.Core.Growth.GrowthStage.Sprout, sprites: null);

            Assert.Equal(5, files.Count);
            Assert.All(files, file => Assert.True(new FileInfo(file).Length > 10_000, file));
        });
    }

    // ---- the timeline strip -------------------------------------------------------------

    [Fact]
    public void A_stretch_is_placed_by_its_share_of_the_day()
    {
        var (left, width) = MoodStrip.Place(new TimelineSegment(0.25, 0.5, Mood.Thriving, "tip"), 480);

        Assert.Equal(120, left);
        Assert.Equal(120, width);
    }

    [Fact]
    public void A_short_problem_is_widened_so_it_can_be_seen_and_a_short_fine_stretch_is_not()
    {
        var minute = 1 / 1440.0;

        var (_, problem) = MoodStrip.Place(new TimelineSegment(0.5, 0.5 + minute, Mood.Scorched, "tip"), 480);
        var (_, fine) = MoodStrip.Place(new TimelineSegment(0.5, 0.5 + minute, Mood.Thriving, "tip"), 480);

        Assert.Equal(2, problem);
        Assert.True(fine < 1);
    }

    [Fact]
    public void A_problem_at_the_very_end_of_the_day_stays_inside_the_strip()
    {
        var (left, width) = MoodStrip.Place(new TimelineSegment(0.9999, 1, Mood.Wilted, "tip"), 480);

        Assert.Equal(480, left + width);
    }

    [Fact]
    public void The_mouse_finds_the_stretch_under_it_and_a_short_problem_wins_over_its_neighbour()
    {
        var minute = 1 / 1440.0;
        TimelineSegment[] segments =
        [
            new(0.25, 0.5, Mood.Thriving, "fine"),
            new(0.5, 0.5 + minute, Mood.Scorched, "hot"),
            new(0.5 + minute, 0.75, Mood.Thriving, "fine again"),
        ];

        Assert.Equal("fine", MoodStrip.SegmentAt(segments, 200, 480)!.Tip);
        Assert.Equal("hot", MoodStrip.SegmentAt(segments, 241, 480)!.Tip);
        Assert.Equal("fine again", MoodStrip.SegmentAt(segments, 300, 480)!.Tip);
        Assert.Null(MoodStrip.SegmentAt(segments, 60, 480)); // nothing recorded there
        Assert.Null(MoodStrip.SegmentAt(null, 60, 480));
    }

    // ---- measuring folders --------------------------------------------------------------

    [Fact]
    public void A_folder_measures_as_the_sum_of_its_files_however_deep()
    {
        MakeFile(@"cache\a.bin", 1000);
        MakeFile(@"cache\deep\deeper\b.bin", 2500);
        MakeFile(@"cache\deep\c.bin", 0);

        Assert.Equal(3500, FolderSizes.Measure(Path.Combine(_folder, "cache"), CancellationToken.None));
    }

    [Fact]
    public void An_empty_folder_is_zero_and_a_missing_one_is_unknown()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "empty"));

        Assert.Equal(0, FolderSizes.Measure(Path.Combine(_folder, "empty"), CancellationToken.None));
        Assert.Null(FolderSizes.Measure(Path.Combine(_folder, "missing"), CancellationToken.None));
    }

    [Fact]
    public void Measuring_never_changes_or_opens_anything()
    {
        var file = MakeFile(@"cache\a.bin", 1000);
        var before = File.GetLastWriteTimeUtc(file);

        // Held open with no sharing at all: reading its contents would fail, asking its size doesn't.
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(1000, FolderSizes.Measure(Path.Combine(_folder, "cache"), CancellationToken.None));
        }

        Assert.Equal(before, File.GetLastWriteTimeUtc(file));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void A_junction_is_not_followed()
    {
        MakeFile(@"elsewhere\big.bin", 5000);
        MakeFile(@"cache\a.bin", 1000);
        var link = Path.Combine(_folder, "cache", "link");
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.Combine(_folder, "elsewhere")}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!)
        {
            mklink.WaitForExit(10_000);
        }

        Assert.True(Directory.Exists(link), "the junction was made");
        Assert.Equal(1000, FolderSizes.Measure(Path.Combine(_folder, "cache"), CancellationToken.None));
    }

    [Fact]
    public void Leftovers_are_found_grouped_per_project_and_biggest_first()
    {
        var big = FolderSizes.SmallestLeftoverBytes;
        MakeFile(@"code\webshop\package.json", 10);
        MakeFile(@"code\webshop\node_modules\lib\index.js", big * 3);
        MakeFile(@"code\Notes.App\Notes.App.csproj", 10);
        MakeFile(@"code\Notes.App\bin\Debug\app.dll", big);
        MakeFile(@"code\Notes.App\obj\project.assets.json", big);
        MakeFile(@"code\ml\.venv\Lib\site.py", big + 5);
        MakeFile(@"code\docs\bin\not-a-build.txt", big * 4); // no project file beside it
        MakeFile(@"code\tiny\node_modules\small.js", 100);   // too small to list

        var found = FolderSizes.FindLeftovers(Path.Combine(_folder, "code"), CancellationToken.None);

        Assert.Equal(
            [LeftoverKind.NodeModules, LeftoverKind.BuildOutput, LeftoverKind.PythonEnvironment],
            found.Select(leftover => leftover.Kind));
        Assert.Equal(Path.Combine(_folder, "code", "webshop"), found[0].ProjectFolder);
        Assert.Equal(big * 3, found[0].Bytes);
        Assert.Equal(2, found[1].Folders.Count); // bin and obj count as one
        Assert.Equal(big * 2, found[1].Bytes);
    }

    [Fact]
    public void A_leftover_inside_a_leftover_or_inside_version_control_is_not_listed_again()
    {
        var big = FolderSizes.SmallestLeftoverBytes;
        MakeFile(@"code\webshop\node_modules\dep\node_modules\inner.js", big * 2);
        MakeFile(@"code\repo\.git\modules\node_modules\objects.bin", big * 2);

        var found = FolderSizes.FindLeftovers(Path.Combine(_folder, "code"), CancellationToken.None);

        Assert.Equal(Path.Combine(_folder, "code", "webshop"), Assert.Single(found).ProjectFolder);
    }

    [Fact]
    public void Leftovers_too_deep_below_the_chosen_folder_are_not_searched_for()
    {
        var deep = string.Join('\\', Enumerable.Range(0, FolderSizes.SearchDepth + 2).Select(level => "level" + level));
        MakeFile($@"code\{deep}\node_modules\lib.js", FolderSizes.SmallestLeftoverBytes * 2);

        Assert.Empty(FolderSizes.FindLeftovers(Path.Combine(_folder, "code"), CancellationToken.None));
    }

    [Fact]
    public void Measuring_stops_when_the_report_is_closed()
    {
        MakeFile(@"code\webshop\node_modules\lib.js", 100);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => FolderSizes.Measure(Path.Combine(_folder, "code"), cancel.Token));
        Assert.Throws<OperationCanceledException>(() => FolderSizes.FindLeftovers(Path.Combine(_folder, "code"), cancel.Token));
    }

    // ---- recording history --------------------------------------------------------------

    [Fact]
    public void Each_finished_minute_is_written_and_closing_writes_the_one_in_progress()
    {
        var database = Path.Combine(_folder, "history.db");
        var start = MinuteAggregator.StartOfMinute(DateTimeOffset.Now.AddMinutes(-30));

        using (var recorder = new HistoryRecorder(database))
        {
            // Three minutes of readings every 20 seconds: wilted, then fine again.
            for (var second = 0; second < 180; second += 20)
            {
                recorder.Add(Reading(second < 60 ? Mood.Wilted : Mood.Thriving, start.AddSeconds(second)));
            }

            using var midway = new SqliteHistoryStore(database);
            Assert.Equal(2, midway.Range(start, start.AddMinutes(10)).Count); // the third minute isn't over
        }

        using var store = new SqliteHistoryStore(database);
        var minutes = store.Range(start, start.AddMinutes(10));
        Assert.Equal([start, start.AddMinutes(1), start.AddMinutes(2)], minutes.Select(sample => sample.Minute));
        Assert.Equal([Mood.Wilted, Mood.Thriving, Mood.Thriving], minutes.Select(sample => sample.Mood));
        Assert.Contains(minutes[0].TopApps, app => app.DisplayName == "BigBrowser");
    }

    [Fact]
    public void A_history_that_cannot_be_written_never_stops_the_readings()
    {
        // A folder where the database file should be: every write fails.
        var blocked = Path.Combine(_folder, "blocked.db");
        Directory.CreateDirectory(blocked);
        var start = MinuteAggregator.StartOfMinute(DateTimeOffset.Now.AddMinutes(-30));

        using var recorder = new HistoryRecorder(blocked);
        for (var minute = 0; minute < 6; minute++)
        {
            recorder.Add(Reading(Mood.Thriving, start.AddMinutes(minute)));
        }
    }

    [Fact]
    public void Nothing_is_recorded_after_closing()
    {
        var database = Path.Combine(_folder, "history.db");
        var start = MinuteAggregator.StartOfMinute(DateTimeOffset.Now.AddMinutes(-30));
        var recorder = new HistoryRecorder(database);
        recorder.Add(Reading(Mood.Thriving, start));
        recorder.Dispose();

        recorder.Add(Reading(Mood.Thriving, start.AddMinutes(1)));
        recorder.Add(Reading(Mood.Thriving, start.AddMinutes(2)));
        recorder.Dispose();

        using var store = new SqliteHistoryStore(database);
        Assert.Single(store.Range(start, start.AddMinutes(10)));
    }

    // ---- the data sources ---------------------------------------------------------------

    [Fact]
    public void The_live_report_reads_the_recorded_week_and_the_fixes_that_ran()
    {
        var database = Path.Combine(_folder, "history.db");
        var now = DateTimeOffset.Now;
        using (var store = new SqliteHistoryStore(database))
        {
            store.AppendRange(SimulatedWeek.Minutes(now));
            foreach (var action in SimulatedWeek.Actions(now))
            {
                store.LogAction(action);
            }
        }

        var digest = new LiveReportData([], database).History();

        Assert.False(digest.IsEmpty);
        Assert.True(digest.Today.Watched > TimeSpan.FromHours(1) || now.TimeOfDay < TimeSpan.FromHours(1.1));
        Assert.True(digest.TroubleWeek.ProblemTime > TimeSpan.FromHours(1));
        Assert.Equal(Scenarios.Chat, Assert.Single(digest.Leaks).App);
        Assert.NotEmpty(digest.Actions);
    }

    [Fact]
    public void Looking_at_the_report_before_anything_was_recorded_creates_no_database()
    {
        var database = Path.Combine(_folder, "never-written.db");

        var digest = new LiveReportData([], database).History();

        Assert.True(digest.IsEmpty);
        Assert.False(File.Exists(database));
    }

    [Fact]
    public void Known_caches_are_listed_when_they_exist_and_are_big_enough()
    {
        var home = Path.Combine(_folder, "home");
        MakeFile(@"home\npm-cache\_cacache\blob", LiveReportData.SmallestCacheBytes * 2);
        MakeFile(@"home\pip\Cache\tiny", 100); // too small to mention
        var data = new LiveReportData([], Path.Combine(_folder, "history.db"), Path.Combine(_folder, "settings.json"), _ => home);

        var leftovers = data.Leftovers(fresh: true, CancellationToken.None);

        var cache = Assert.Single(leftovers.Caches);
        Assert.Equal("npm cache", cache.Cache.Name);
        Assert.Equal(LiveReportData.SmallestCacheBytes * 2, cache.Bytes);
        Assert.Equal(Path.Combine(home, "npm-cache"), cache.Folder);
        Assert.Empty(leftovers.Projects);
        Assert.True(leftovers.CanChooseFolders);
    }

    [Fact]
    public void Only_folders_the_user_chose_are_searched_and_the_choice_is_saved()
    {
        var settings = Path.Combine(_folder, "settings.json");
        File.WriteAllText(settings, SettingsJson.Serialize(new SproutSettings { PlantName = "Fern", NeverQuit = ["mail.exe"] }));
        MakeFile(@"code\webshop\node_modules\lib.js", FolderSizes.SmallestLeftoverBytes * 2);
        var code = Path.Combine(_folder, "code");
        var data = new LiveReportData([], Path.Combine(_folder, "history.db"), settings, _ => Path.Combine(_folder, "home"));

        Assert.Empty(data.Leftovers(fresh: false, CancellationToken.None).Projects);

        data.SetScanFolders([code, code.ToUpperInvariant(), " "]);
        var leftovers = data.Leftovers(fresh: false, CancellationToken.None);

        Assert.Equal([code], leftovers.ScanFolders);
        Assert.Equal(LeftoverKind.NodeModules, Assert.Single(leftovers.Projects).Kind);

        var saved = SettingsStore.Load(settings);
        Assert.Equal([code], saved.CleanupScanFolders);
        Assert.Equal("Fern", saved.PlantName); // everything else in the file is kept
        Assert.Equal(["mail.exe"], saved.NeverQuit);
    }

    [Fact]
    public void Folder_sizes_are_remembered_until_refresh_or_a_clean_up_ran()
    {
        var home = Path.Combine(_folder, "home");
        MakeFile(@"home\npm-cache\blob", LiveReportData.SmallestCacheBytes * 2);
        var data = new LiveReportData([], Path.Combine(_folder, "history.db"), Path.Combine(_folder, "settings.json"), _ => home);
        Assert.Single(data.Leftovers(fresh: false, CancellationToken.None).Caches);

        Directory.Delete(Path.Combine(home, "npm-cache"), recursive: true);

        Assert.Single(data.Leftovers(fresh: false, CancellationToken.None).Caches); // from memory: no second walk
        data.NoteFix(new QuitAppFix(Scenarios.Chat, "ChatApp"));
        Assert.Single(data.Leftovers(fresh: false, CancellationToken.None).Caches); // quitting an app changes no folder

        data.NoteFix(CleanupCommands.Known[0].ToFix());
        Assert.Empty(data.Leftovers(fresh: false, CancellationToken.None).Caches);
    }

    [Fact]
    public void The_simulated_report_is_made_up_from_top_to_bottom()
    {
        var now = DateTimeOffset.Now;
        var data = new SimulatedReportData(() => now, () => Mood.Scorched);

        Assert.True(data.IsSimulated);
        Assert.Equal(now, data.Now);
        Assert.Equal(Mood.Scorched, data.History().Today.Runs[^1].Mood);
        Assert.Equal(3, data.Ports().Count);

        var space = data.Space(fresh: true, CancellationToken.None);
        var leftovers = data.Leftovers(fresh: true, CancellationToken.None);
        Assert.False(leftovers.CanChooseFolders);
        string[] folders =
        [
            space.Downloads.Path, space.Temp.Path,
            .. leftovers.Caches.Select(cache => cache.Folder),
            .. leftovers.Projects.Select(project => project.ProjectFolder),
        ];
        Assert.All(folders, folder => Assert.True(
            folder.StartsWith(@"C:\Users\you\", StringComparison.Ordinal) || folder.StartsWith(@"C:\Code\", StringComparison.Ordinal),
            folder));

        data.SetScanFolders([_folder]); // ignored: made-up folders stay made up
        Assert.Equal([@"C:\Code"], data.Leftovers(fresh: true, CancellationToken.None).ScanFolders);
    }

    // ---- settings -----------------------------------------------------------------------

    [Fact]
    public void Updating_settings_creates_the_file_when_there_is_none()
    {
        var path = Path.Combine(_folder, "new", "settings.json");

        Assert.True(SettingsStore.Update(settings => settings with { CleanupScanFolders = [@"C:\Code"] }, path));

        Assert.Equal([@"C:\Code"], SettingsStore.Load(path).CleanupScanFolders);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void A_settings_file_that_cannot_be_read_is_left_exactly_as_it_is()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, "{ \"plantName\": \"Fern\", oops");

        Assert.False(SettingsStore.Update(settings => settings with { CleanupScanFolders = [@"C:\Code"] }, path));

        Assert.Equal("{ \"plantName\": \"Fern\", oops", File.ReadAllText(path));
    }

    // ---- simulated fixes stay simulated -------------------------------------------------

    [Fact]
    public async Task With_act_on_only_fixes_for_the_test_program_are_real()
    {
        var target = new AppId(@"C:\Test\target.exe");
        var real = new ConfirmViewModelTests.FakeActions();
        var pretend = new ConfirmViewModelTests.FakeActions();
        var actions = new ActOnActions(target, real, pretend);

        FixOffer[] forTarget =
        [
            new QuitAppFix(target, "Target"),
            new ForceQuitAppFix(new AppId(@"c:\test\TARGET.exe"), "Target"),
            new RestartAppFix(target, "Target"),
            new OpenEnergySaverFix(),
        ];
        FixOffer[] madeUp =
        [
            new QuitAppFix(Scenarios.Browser, "BigBrowser"),
            new RestartAppFix(Scenarios.Chat, "ChatApp"),
            new StopServerFix(3000, 4242, "DevServer"),
            new EmptyRecycleBinFix(3L * 1024 * 1024 * 1024, 128),
            CleanupCommands.Known[0].ToFix(),
        ];

        foreach (var fix in forTarget.Concat(madeUp))
        {
            await actions.ExecuteAsync(fix);
        }

        Assert.Equal(forTarget, real.Executed);
        Assert.Equal(madeUp, pretend.Executed);
    }

    [Fact]
    public void The_report_can_be_opened_from_the_command_line()
    {
        Assert.True(AppOptions.Parse(["--simulate", "wilted", "--report"]).OpenReport);
        Assert.True(AppOptions.Parse(["--report"]).OpenReport);
        Assert.False(AppOptions.Parse(["--simulate"]).OpenReport);
    }

    // ---- helpers ------------------------------------------------------------------------

    /// <summary>A file of a given size, without writing that much: only its length is set.</summary>
    private string MakeFile(string relativePath, long bytes)
    {
        var path = Path.Combine(_folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.SetLength(bytes);
        return path;
    }

    private static Sprout.App.Health.HealthUpdate Reading(Mood mood, DateTimeOffset at)
    {
        var update = FlyoutStateTests.UpdateFor(mood);
        return update with { Snapshot = update.Snapshot with { At = at } };
    }

    private static byte[] Pixels(BitmapSource bitmap, int x, int y, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0)
            .CopyPixels(new Int32Rect(x, y, width, height), pixels, width * 4, 0);
        return pixels;
    }

    private static int Count(byte[] bgra, Color color)
    {
        var count = 0;
        for (var i = 0; i < bgra.Length; i += 4)
        {
            if (bgra[i] == color.B && bgra[i + 1] == color.G && bgra[i + 2] == color.R)
            {
                count++;
            }
        }

        return count;
    }

    private static Color PixelAt(BitmapSource bitmap, int x, int y)
    {
        var pixel = Pixels(bitmap, x, y, 1, 1);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    /// <summary>WPF controls need a single-threaded apartment; xUnit's own threads are not.</summary>
    private static void OnUiThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                failure = ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
