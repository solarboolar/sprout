using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sprout.App;
using Sprout.App.Confirm;
using Sprout.App.Dev;
using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.App.Plant;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Simulation;
using Sprout.Storage;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The confirm dialog drawn for real (to a picture, without a window) so a mistake in the
/// XAML fails a test, plus the pieces that connect it to the rest of the app.
/// </summary>
public class ConfirmViewAndWiringTests
{
    public static TheoryData<string, bool> ExamplesInBothThemes
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var (name, _) in ConfirmSnapshots.Examples)
            {
                data.Add(name, false);
                data.Add(name, true);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(ExamplesInBothThemes))]
    public void The_dialog_draws_for_every_fix(string name, bool dark)
    {
        OnUiThread(() =>
        {
            var fix = ConfirmSnapshots.Examples.Single(example => example.Name == name).Fix;

            var picture = ConfirmSnapshots.Render(ConfirmSnapshots.Asking(fix), dark, scale: 1);

            Assert.Equal(420, picture.PixelWidth);
            Assert.True(picture.PixelHeight > 200, $"the question has content ({picture.PixelHeight} px tall)");

            // Light and dark really differ: the corner just inside the border is the background.
            Assert.Equal(dark, PixelAt(picture, 8, 8).R < 128);
        });
    }

    [Fact]
    public void Working_and_finished_show_less_than_the_question()
    {
        OnUiThread(() =>
        {
            var (_, fix, result) = ConfirmSnapshots.Endings[0];

            var asking = ConfirmSnapshots.Render(ConfirmSnapshots.Asking(fix), dark: false, scale: 1);
            var working = ConfirmSnapshots.Render(ConfirmSnapshots.Working(fix), dark: false, scale: 1);
            var finished = ConfirmSnapshots.Render(ConfirmSnapshots.Finished(fix, result), dark: false, scale: 1);

            Assert.True(working.PixelHeight > 80 && working.PixelHeight < asking.PixelHeight);
            Assert.True(finished.PixelHeight > 80 && finished.PixelHeight < asking.PixelHeight);
        });
    }

    [Fact]
    public void Every_ending_draws()
    {
        OnUiThread(() =>
        {
            foreach (var (name, fix, result) in ConfirmSnapshots.Endings)
            {
                var picture = ConfirmSnapshots.Render(ConfirmSnapshots.Finished(fix, result), dark: true, scale: 1);

                Assert.True(picture.PixelHeight > 80, name);
            }
        });
    }

    [Fact]
    public void A_fix_that_cannot_be_undone_gets_the_warning_button_and_others_do_not()
    {
        OnUiThread(() =>
        {
            var app = new AppId(@"C:\Apps\ChatApp\chat.exe");
            var gentle = new ConfirmView { DataContext = new ConfirmViewModel(new QuitAppFix(app, "ChatApp"), new ConfirmViewModelTests.FakeActions()) };
            var harsh = new ConfirmView { DataContext = new ConfirmViewModel(new ForceQuitAppFix(app, "ChatApp"), new ConfirmViewModelTests.FakeActions()) };

            Assert.False(gentle.GoAheadLooksDestructive);
            Assert.True(harsh.GoAheadLooksDestructive);
        });
    }

    [Fact]
    public void The_button_turns_into_the_warning_one_when_the_question_becomes_force_quit()
    {
        OnUiThread(() =>
        {
            var actions = new ConfirmViewModelTests.FakeActions { Next = new(ActionOutcome.ClosedToTray, "Still running.") };
            var viewModel = new ConfirmViewModel(new QuitAppFix(new(@"C:\Apps\ChatApp\chat.exe"), "ChatApp"), actions);
            var view = new ConfirmView { DataContext = viewModel };
            Assert.False(view.GoAheadLooksDestructive);

            viewModel.ConfirmCommand.Execute(null); // the fake answers at once
            viewModel.FollowUpCommand.Execute(null);

            Assert.Equal(ConfirmStage.Asking, viewModel.Stage);
            Assert.True(view.GoAheadLooksDestructive);
        });
    }

    // ---- where the dialog goes ----------------------------------------------------------

    [Fact]
    public void The_dialog_opens_in_the_middle_a_little_above_centre()
    {
        var work = new PixelRect(0, 0, 1920, 1040);

        var (x, y) = ConfirmPlacement.Centre(work, 420, 380);

        Assert.Equal(750, x);
        Assert.Equal(264, y);
    }

    [Fact]
    public void On_a_second_screen_it_centres_on_that_screen()
    {
        var work = new PixelRect(-1920, 0, 0, 1080);

        var (x, _) = ConfirmPlacement.Centre(work, 420, 380);

        Assert.Equal(-1170, x);
    }

    [Theory]
    [InlineData(1700, 900, 1500, 660)]
    [InlineData(-50, -20, 0, 0)]
    [InlineData(300, 200, 300, 200)]
    public void A_dialog_that_grew_is_pulled_back_onto_the_screen(int x, int y, int expectedX, int expectedY)
    {
        var work = new PixelRect(0, 0, 1920, 1040);

        Assert.Equal((expectedX, expectedY), ConfirmPlacement.Clamp(work, x, y, 420, 380));
    }

    // ---- wiring -------------------------------------------------------------------------

    [Fact]
    public void Act_on_is_a_simulate_only_option()
    {
        Assert.Equal(@"C:\Tools\target.exe", AppOptions.Parse(["--simulate", "wilted", "--act-on", @"C:\Tools\target.exe"]).ActOn);
        Assert.Null(AppOptions.Parse(["--act-on", @"C:\Tools\target.exe"]).ActOn);
        Assert.Null(AppOptions.Parse(["--simulate", "--act-on", "--open"]).ActOn);
        Assert.True(AppOptions.Parse(["--simulate", "--act-on", "--open"]).OpenFlyout);
    }

    [Theory]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    public void With_act_on_the_simulated_culprit_is_the_named_program(Mood mood)
    {
        var target = new AppId(@"C:\Tools\SproutTarget-1.exe");
        using var sampler = new SimulatedSampler(mood, target);

        var (_, result) = sampler.Sample(TimeSpan.Zero);

        Assert.Equal(mood, result.Mood);
        Assert.Equal(target, result.Culprit!.App);
        Assert.Equal("SproutTarget-1", result.Culprit.DisplayName);
        Assert.All(result.Fixes, fix => Assert.Contains(target.ExecutablePath, fix.Id));
    }

    [Fact]
    public void Without_act_on_the_culprit_stays_made_up()
    {
        using var sampler = new SimulatedSampler(Mood.Wilted);

        Assert.Equal(Scenarios.Browser, sampler.Sample(TimeSpan.Zero).Result.Culprit!.App);
    }

    [Fact]
    public void A_fix_that_worked_makes_the_plant_grow()
    {
        using var grew = new ManualResetEventSlim();

        // Wilted: no growth from healthy time, so any growth here comes from the fix.
        using var monitor = new HealthMonitor(() => new SimulatedSampler(Mood.Wilted), new MemoryPlantStore(), "Fern");
        monitor.Updated += update =>
        {
            if (update.Plant.GrowthPoints > 0)
            {
                grew.Set();
            }
        };
        monitor.Start();

        monitor.RecordFix(new QuitAppFix(Scenarios.Browser, "BigBrowser"));

        Assert.True(grew.Wait(TimeSpan.FromSeconds(10)), "the fix was credited on the next reading");
    }

    [Fact]
    public void Every_fix_that_ran_is_written_to_the_history_with_its_outcome()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sprout-tests-" + Guid.NewGuid().ToString("N"));
        var database = Path.Combine(folder, "history.db");
        try
        {
            var log = new HistoryActionLog(database);
            var at = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.FromHours(1));
            var quit = new QuitAppFix(Scenarios.Chat, "ChatApp");

            log.Record(quit, new(ActionOutcome.ClosedToTray, "Still in the background."), at);
            log.Record(new ForceQuitAppFix(Scenarios.Chat, "ChatApp"), new(ActionOutcome.Done, "Ended."), at.AddSeconds(30));

            using var store = new SqliteHistoryStore(database);
            var entries = store.Actions(at.AddMinutes(-1), at.AddMinutes(1));

            Assert.Equal(2, entries.Count);
            Assert.Equal(quit.Id, entries[0].FixId);
            Assert.Equal("Quit ChatApp", entries[0].Title);
            Assert.Equal(ActionOutcome.ClosedToTray, entries[0].Outcome);
            Assert.Equal("Still in the background.", entries[0].Message);
            Assert.Equal(ActionOutcome.Done, entries[1].Outcome);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public void A_history_that_cannot_be_written_never_disturbs_the_fix()
    {
        // A folder where a file is expected: the database can't be opened.
        var folder = Path.Combine(Path.GetTempPath(), "sprout-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var log = new HistoryActionLog(folder);

            log.Record(new OpenEnergySaverFix(), new(ActionOutcome.Done, "Opened."), DateTimeOffset.Now);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static Color PixelAt(BitmapSource bitmap, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0)
            .CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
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
