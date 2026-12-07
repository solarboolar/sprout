using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Sprout.App;
using Sprout.App.Dev;
using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.App.Onboarding;
using Sprout.App.Report;
using Sprout.App.Settings;
using Sprout.Core.Actions;
using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The first-run welcome, and the pieces around the settings window: the file, the startup
/// entry, the windows drawn for real (to a picture, without a window) and the hooks that
/// let a running Sprout follow a change. Files live in a temporary folder made for the
/// test; registry values live under a key made for the test, never under the real Run key.
/// </summary>
public sealed class SettingsAndWelcomeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SproutSettingsTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _registry = @"Software\SproutTests\" + Guid.NewGuid().ToString("N");

    public SettingsAndWelcomeTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp folder is harmless.
        }

        Registry.CurrentUser.DeleteSubKeyTree(_registry, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\SproutTests", writable: true);
        if (parent is { SubKeyCount: 0, ValueCount: 0 })
        {
            parent.Dispose();
            Registry.CurrentUser.DeleteSubKey(@"Software\SproutTests", throwOnMissingSubKey: false);
        }
    }

    // ---- the welcome ----------------------------------------------------------------------

    [Fact]
    public void The_welcome_walks_through_three_steps_and_saves_each_one_on_next()
    {
        var rig = new WelcomeRig();
        var finished = 0;
        rig.ViewModel.Finished += () => finished++;

        Assert.True(rig.ViewModel.IsNameStep);
        Assert.Equal("Step 1 of 3", rig.ViewModel.StepText);
        Assert.Equal("Next", rig.ViewModel.NextText);
        Assert.False(rig.ViewModel.CanGoBack);

        rig.ViewModel.PlantName = "  Fern ";
        rig.ViewModel.NextCommand.Execute(null);

        Assert.Equal("Fern", rig.OnDisk.PlantName);
        Assert.True(rig.ViewModel.IsStartupStep);
        Assert.Equal("Should Fern start with Windows?", rig.ViewModel.StartupTitle);
        Assert.True(rig.ViewModel.CanGoBack);

        rig.ViewModel.NextCommand.Execute(null);

        Assert.True(rig.OnDisk.StartWithWindows);
        Assert.True(rig.ViewModel.IsTrayStep);
        Assert.Equal("Done", rig.ViewModel.NextText);
        Assert.Equal("Keep Fern in view", rig.ViewModel.TrayTitle);
        Assert.False(rig.OnDisk.OnboardingDone);

        rig.ViewModel.NextCommand.Execute(null);

        Assert.True(rig.OnDisk.OnboardingDone);
        Assert.Equal(1, finished);
    }

    [Fact]
    public void Starting_with_windows_is_only_a_suggestion_until_next_is_pressed()
    {
        var rig = new WelcomeRig();
        Assert.True(rig.ViewModel.StartWithWindows); // suggested
        Assert.False(rig.OnDisk.StartWithWindows);   // not decided

        rig.ViewModel.NextCommand.Execute(null);
        rig.ViewModel.StartByHand = true;
        Assert.False(rig.ViewModel.StartWithWindows);
        rig.ViewModel.NextCommand.Execute(null);

        Assert.False(rig.OnDisk.StartWithWindows);
        Assert.True(rig.ViewModel.IsTrayStep);
    }

    [Fact]
    public void An_empty_name_box_keeps_the_name_the_plant_has()
    {
        var rig = new WelcomeRig();

        rig.ViewModel.PlantName = "   ";
        rig.ViewModel.NextCommand.Execute(null);

        Assert.Equal("Sprout", rig.OnDisk.PlantName);
        Assert.Equal("Sprout", rig.ViewModel.PlantName);
        Assert.True(rig.ViewModel.IsStartupStep);
    }

    [Fact]
    public void Back_returns_without_saving_the_step_that_was_on_screen()
    {
        var rig = new WelcomeRig();
        rig.ViewModel.NextCommand.Execute(null);
        var saves = rig.Saves;

        rig.ViewModel.StartByHand = true;
        rig.ViewModel.BackCommand.Execute(null);

        Assert.True(rig.ViewModel.IsNameStep);
        Assert.Equal(saves, rig.Saves);
    }

    [Fact]
    public void Closing_the_welcome_early_counts_it_as_shown_but_decides_nothing_else()
    {
        var rig = new WelcomeRig();
        rig.ViewModel.PlantName = "Fern";
        rig.ViewModel.NextCommand.Execute(null);

        // On the startup step, with "yes" suggested, the window is closed.
        rig.ViewModel.Closed();

        Assert.True(rig.OnDisk.OnboardingDone);
        Assert.Equal("Fern", rig.OnDisk.PlantName);  // left with Next: kept
        Assert.False(rig.OnDisk.StartWithWindows);   // never confirmed: not saved
    }

    [Fact]
    public void Finishing_and_then_closing_saves_nothing_twice()
    {
        var rig = new WelcomeRig();
        rig.ViewModel.NextCommand.Execute(null);
        rig.ViewModel.NextCommand.Execute(null);
        rig.ViewModel.NextCommand.Execute(null);
        var saves = rig.Saves;

        rig.ViewModel.Closed();

        Assert.Equal(saves, rig.Saves);
    }

    [Fact]
    public void A_second_look_at_the_welcome_shows_the_choices_already_made()
    {
        var rig = new WelcomeRig(new SproutSettings { PlantName = "Fern", OnboardingDone = true, StartWithWindows = false });

        Assert.Equal("Fern", rig.ViewModel.PlantName);
        Assert.False(rig.ViewModel.StartWithWindows);

        rig.ViewModel.NextCommand.Execute(null);
        rig.ViewModel.NextCommand.Execute(null);
        rig.ViewModel.NextCommand.Execute(null);

        Assert.Equal(0, rig.Saves); // nothing was changed, so nothing was written
    }

    [Fact]
    public void A_step_that_cannot_be_saved_stays_on_screen_and_says_so()
    {
        var rig = new WelcomeRig { Failing = true };
        rig.ViewModel.PlantName = "Fern";

        rig.ViewModel.NextCommand.Execute(null);

        Assert.True(rig.ViewModel.IsNameStep);
        Assert.True(rig.ViewModel.HasNotice);

        rig.Failing = false;
        rig.ViewModel.NextCommand.Execute(null);

        Assert.True(rig.ViewModel.IsStartupStep);
        Assert.False(rig.ViewModel.HasNotice);
    }

    [Fact]
    public void The_tray_step_names_the_right_windows_settings_and_the_users_own_shortcut()
    {
        var eleven = new OnboardingViewModel(new SproutSettings(), change => change(new SproutSettings()), windows11: true);
        var ten = new OnboardingViewModel(new SproutSettings { Hotkey = string.Empty }, change => change(new SproutSettings()), windows11: false);

        Assert.Contains("Other system tray icons", eleven.TraySettingsPath);
        Assert.Contains("Select which icons appear", ten.TraySettingsPath);
        Assert.Contains("Ctrl+Alt+H", eleven.OpenHowTo);
        Assert.DoesNotContain("press", ten.OpenHowTo);

        var asked = 0;
        eleven.TaskbarSettingsRequested += () => asked++;
        eleven.TaskbarSettingsCommand.Execute(null);
        Assert.Equal(1, asked);
    }

    [Theory]
    [InlineData(false, false, false, false, true)]  // first run, live: the welcome shows
    [InlineData(true, false, false, false, false)]  // shown before: not again
    [InlineData(false, true, false, false, false)]  // simulate mode reads the real settings: don't use up the first run
    [InlineData(false, true, true, false, true)]    // simulate mode with a settings file of its own: a real first run
    [InlineData(true, true, false, true, true)]     // asked for
    public void The_welcome_opens_by_itself_only_on_a_real_first_run(bool done, bool simulate, bool ownFile, bool asked, bool expected)
    {
        var settings = new SproutSettings { OnboardingDone = done };
        var options = new AppOptions(Simulate: simulate, Welcome: asked, SettingsFile: ownFile ? "test.json" : null);

        Assert.Equal(expected, Sprout.App.App.ShouldWelcome(settings, options, simulate));
    }

    // ---- command line ---------------------------------------------------------------------

    [Fact]
    public void The_settings_options_are_read_from_the_command_line()
    {
        var options = AppOptions.Parse(["--simulate", "--settings", "--welcome", "--settings-file", @"C:\Temp\test.json"]);

        Assert.True(options.OpenSettings);
        Assert.True(options.Welcome);
        Assert.Equal(@"C:\Temp\test.json", options.SettingsFile);
    }

    [Fact]
    public void A_settings_file_of_ones_own_is_for_simulate_mode_only()
    {
        Assert.Null(AppOptions.Parse(["--settings-file", @"C:\Temp\test.json"]).SettingsFile);
        Assert.Null(AppOptions.Parse(["--simulate", "--settings-file", "--welcome"]).SettingsFile);
    }

    // ---- the file -------------------------------------------------------------------------

    [Fact]
    public void A_change_is_written_to_the_file_and_handed_back()
    {
        var path = Path.Combine(_folder, "settings.json");

        Assert.True(SettingsStore.TryUpdate(settings => settings with { PlantName = "Fern", OnboardingDone = true }, out var saved, path));

        Assert.Equal("Fern", saved.PlantName);
        Assert.True(SettingsStore.TryLoad(out var read, path));
        Assert.Equal("Fern", read.PlantName);
        Assert.True(read.OnboardingDone);
        Assert.Equal(ReminderPace.LessOften, read.Nudges.Reminders);
    }

    [Fact]
    public void A_missing_or_broken_file_is_told_apart_from_saved_settings()
    {
        var missing = Path.Combine(_folder, "missing.json");
        var broken = Path.Combine(_folder, "broken.json");
        File.WriteAllText(broken, "{ this is not json");

        Assert.False(SettingsStore.TryLoad(out var first, missing));
        Assert.False(SettingsStore.TryLoad(out _, broken));
        Assert.Equal("Sprout", first.PlantName);
    }

    [Fact]
    public void An_older_settings_file_reads_as_not_yet_welcomed_with_the_usual_reminders()
    {
        var path = Path.Combine(_folder, "old.json");
        File.WriteAllText(path, """{ "plantName": "Fern", "nudges": { "enabled": false } }""");

        var settings = SettingsStore.Load(path);

        Assert.Equal("Fern", settings.PlantName);
        Assert.False(settings.OnboardingDone);
        Assert.False(settings.Nudges.Enabled);
        Assert.Equal(ReminderPace.LessOften, settings.Nudges.Reminders);
    }

    [Fact]
    public void The_windows_save_writes_the_file_first_and_tells_the_app_afterwards()
    {
        OnUiThread(() =>
        {
            var path = Path.Combine(_folder, "settings.json");
            var controller = new SettingsController(path, () => false, new PretendStartup(), simulated: true, showDeveloper: false);
            var told = new List<SproutSettings>();
            controller.Changed += told.Add;

            var saved = controller.Save(settings => settings with { PlantName = "Fern" });

            Assert.Equal("Fern", saved!.PlantName);
            Assert.Equal("Fern", SettingsStore.Load(path).PlantName);
            Assert.Empty(told); // the window shows the saved value before the app reacts

            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

            Assert.Equal("Fern", Assert.Single(told).PlantName);
            Assert.False(controller.IsOpen);
        });
    }

    [Fact]
    public void A_save_that_cannot_be_written_tells_nobody()
    {
        OnUiThread(() =>
        {
            // A folder where the file should be: nothing can be written there.
            var path = Path.Combine(_folder, "is-a-folder");
            Directory.CreateDirectory(path);
            var controller = new SettingsController(path, () => false, new PretendStartup(), simulated: true, showDeveloper: false);
            var told = 0;
            controller.Changed += _ => told++;

            Assert.Null(controller.Save(settings => settings with { PlantName = "Fern" }));

            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(0, told);
        });
    }

    // ---- start with Windows ---------------------------------------------------------------

    [Fact]
    public void Starting_with_windows_is_one_value_that_is_added_and_taken_out_again()
    {
        var startup = Startup(@"C:\Program Files\Sprout\Sprout.exe");
        Assert.Equal(StartupState.Off, startup.Read());

        Assert.True(startup.Set(true));

        Assert.Equal(StartupState.On, startup.Read());
        using (var run = Registry.CurrentUser.OpenSubKey(_registry + @"\Run"))
        {
            // Quoted, because the path has a space in it, and nothing after it.
            Assert.Equal("\"C:\\Program Files\\Sprout\\Sprout.exe\"", run!.GetValue("Sprout"));
            Assert.Equal(["Sprout"], run.GetValueNames());
        }

        Assert.True(startup.Set(false));

        Assert.Equal(StartupState.Off, startup.Read());
        using (var run = Registry.CurrentUser.OpenSubKey(_registry + @"\Run"))
        {
            Assert.Empty(run!.GetValueNames());
        }
    }

    [Fact]
    public void Taking_out_an_entry_that_is_not_there_is_fine()
    {
        Assert.True(Startup(@"C:\Sprout\Sprout.exe").Set(false));
    }

    [Fact]
    public void The_switch_in_windows_own_startup_list_is_reported_and_left_alone()
    {
        var startup = Startup(@"C:\Sprout\Sprout.exe");
        startup.Set(true);

        // What Task Manager writes when the user switches the entry off there.
        using (var approved = Registry.CurrentUser.CreateSubKey(_registry + @"\Approved"))
        {
            approved.SetValue("Sprout", new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, RegistryValueKind.Binary);
        }

        Assert.Equal(StartupState.SwitchedOffInWindows, startup.Read());

        startup.Reconcile(wanted: true);
        startup.Set(true);

        using var after = Registry.CurrentUser.OpenSubKey(_registry + @"\Approved");
        Assert.Equal(3, ((byte[])after!.GetValue("Sprout")!)[0]);
        Assert.Equal(StartupState.SwitchedOffInWindows, startup.Read());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(new byte[0], false)]
    [InlineData(new byte[] { 2, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 6, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 3, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 7, 0, 0, 0 }, true)]
    public void An_odd_first_byte_means_switched_off_in_windows(byte[]? approved, bool expected)
    {
        Assert.Equal(expected, WindowsStartupRegistration.IsSwitchedOff(approved));
    }

    [Fact]
    public void A_moved_sprout_is_pointed_at_again_and_an_unwanted_entry_is_removed()
    {
        var old = Startup(@"C:\Old\Sprout.exe");
        old.Set(true);

        var moved = Startup(@"C:\New\Sprout.exe");
        moved.Reconcile(wanted: true);

        using (var run = Registry.CurrentUser.OpenSubKey(_registry + @"\Run"))
        {
            Assert.Equal("\"C:\\New\\Sprout.exe\"", run!.GetValue("Sprout"));
        }

        moved.Reconcile(wanted: false);
        Assert.Equal(StartupState.Off, moved.Read());

        moved.Reconcile(wanted: false); // nothing there, nothing to do
        Assert.Equal(StartupState.Off, moved.Read());
    }

    [Fact]
    public void Simulate_mode_never_tells_windows()
    {
        var pretend = new PretendStartup();

        Assert.True(pretend.Set(true));
        Assert.Equal(StartupState.Off, pretend.Read());
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void Only_an_installed_sprout_tells_windows_to_start_it(bool simulate, bool devBuild, bool tellsWindows)
    {
        // A development build that wrote the entry would be started at sign-in in place of
        // the installed Sprout, and the installed one would only hand over to it.
        var startup = Sprout.App.App.CreateStartup(simulate, devBuild);

        Assert.Equal(tellsWindows, startup is WindowsStartupRegistration);
        Assert.Equal(!tellsWindows, startup is PretendStartup);
    }

    // ---- following a change while running -------------------------------------------------

    [Fact]
    public void A_change_to_the_never_quit_list_reaches_everyone_holding_the_policy()
    {
        var music = new ProcessInfo(4242, "musicplayer", @"C:\Apps\musicplayer.exe", SessionId: 1, IsElevated: false, IsService: false);
        var live = new LivePolicy(ProtectedProcessPolicy.FromSettings(new SproutSettings(), false, 1));
        IProtectedProcessPolicy held = live;
        Assert.False(held.Check(music).IsProtected);

        live.Use(ProtectedProcessPolicy.FromSettings(new SproutSettings { NeverQuit = ["musicplayer.exe"] }, false, 1));
        Assert.True(held.Check(music).IsProtected);

        // Whatever the list says, the built-in protections stay.
        live.Use(ProtectedProcessPolicy.FromSettings(new SproutSettings(), false, 1));
        var terminal = new ProcessInfo(77, "WindowsTerminal", @"C:\Apps\WindowsTerminal.exe", SessionId: 1, IsElevated: false, IsService: false);
        Assert.False(held.Check(music).IsProtected);
        Assert.True(held.Check(terminal).IsProtected);
    }

    [Fact]
    public void New_limits_judge_the_very_next_reading()
    {
        // No mood can start by these limits...
        var never = new Thresholds
        {
            WiltedAvailablePercentBelow = 0,
            WiltedCommitPercentAbove = 100_000,
            WiltedHardFaultsPerSecondAbove = double.MaxValue,
            ScorchedCpuPercentAbove = 100_000,
            ScorchedThrottlePerformancePercentBelow = 0,
            DrowsyBatteryPercentBelow = 0,
            RootBoundFreePercentBelow = 0,
            RootBoundFreeBytesBelow = 0,
        };

        // ...and by these, any drive at all counts as full.
        var always = never with { RootBoundFreePercentBelow = 101, RootBoundRecoverFreePercentAbove = 102 };

        using var sampler = new LiveSampler(new SproutSettings { Thresholds = never });
        Assert.NotEqual(Mood.RootBound, sampler.Sample(TimeSpan.Zero).Result.Mood);

        sampler.Reconfigure(new SproutSettings { Thresholds = always });

        Assert.Equal(Mood.RootBound, sampler.Sample(TimeSpan.FromSeconds(5)).Result.Mood);
    }

    [Fact]
    public void A_renamed_plant_keeps_growing_under_its_new_name()
    {
        using var renamed = new ManualResetEventSlim();
        using var monitor = new HealthMonitor(() => new SimulatedSampler(Mood.Thriving), new Sprout.App.Plant.MemoryPlantStore(), "Sprout");
        HealthUpdate? first = null;
        monitor.Updated += update =>
        {
            first ??= update;
            if (update.Plant.Name == "Fern")
            {
                renamed.Set();
            }
        };

        monitor.Start();
        monitor.Rename("Fern");
        monitor.SampleNow();

        Assert.True(renamed.Wait(TimeSpan.FromSeconds(10)), "the plant took its new name");
        Assert.NotNull(first);
        Assert.Equal(first.Plant.BornAt, monitor.Latest!.Plant.BornAt); // the same plant, not a new one
    }

    [Fact]
    public void A_new_name_shows_in_the_flyout_and_the_report_at_once()
    {
        OnUiThread(() =>
        {
            var flyout = new FlyoutViewModel("Sprout");
            flyout.Rename("Fern", latest: null);
            Assert.Equal("Fern", flyout.State.Name);

            var report = ReportSnapshots.ViewModelFor(Mood.Wilted, ReportPeriod.Today);
            report.Rename("Fern");
            Assert.Equal("Fern's report", report.Title);
        });
    }

    [Fact]
    public void Folders_chosen_in_settings_are_searched_without_writing_the_file_again()
    {
        var path = Path.Combine(_folder, "settings.json");
        var data = new LiveReportData([], Path.Combine(_folder, "history.db"), path);

        var used = data.UseScanFolders([@" C:\Code ", @"c:\code", string.Empty, @"D:\Work"]);

        Assert.Equal([@"C:\Code", @"D:\Work"], used);
        Assert.False(File.Exists(path));
        Assert.Equal(used, data.Leftovers(fresh: false, CancellationToken.None).ScanFolders);
    }

    // ---- drawn for real -------------------------------------------------------------------

    [Fact]
    public void The_settings_draw_in_both_themes_and_grow_when_the_limits_are_shown()
    {
        OnUiThread(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                var closed = SettingsSnapshots.Render(SettingsSnapshots.Settings(), dark, scale: 1);
                var open = SettingsSnapshots.Render(SettingsSnapshots.Settings(advancedOpen: true), dark, scale: 1);

                Assert.Equal((int)SettingsView.DesignWidth, closed.PixelWidth);
                Assert.True(closed.PixelHeight > 1000, "every card is laid out");
                Assert.True(open.PixelHeight > closed.PixelHeight + 150, "the limits take up room once shown");
                Assert.Equal(dark, PixelAt(closed, 4, 4).R < 128);
            }

            // Day one: empty lists and no developer card make a shorter page.
            var example = SettingsSnapshots.Render(SettingsSnapshots.Settings(), dark: false, scale: 1);
            var fresh = SettingsSnapshots.Render(SettingsSnapshots.Settings(fresh: true), dark: false, scale: 1);
            Assert.True(fresh.PixelHeight < example.PixelHeight);
        });
    }

    [Fact]
    public void Every_step_of_the_welcome_draws_in_both_themes()
    {
        OnUiThread(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                for (var step = 0; step < OnboardingViewModel.Steps; step++)
                {
                    var picture = SettingsSnapshots.Render(SettingsSnapshots.Welcome(step), dark, scale: 1);

                    Assert.Equal(480, picture.PixelWidth);
                    Assert.InRange(picture.PixelHeight, 250, 520);
                    Assert.Equal(dark, PixelAt(picture, 4, 4).R < 128);
                }
            }
        });
    }

    [Fact]
    public void The_snapshot_option_saves_the_settings_and_the_welcome()
    {
        OnUiThread(() =>
        {
            var files = SettingsSnapshots.Save(_folder, "Fern", sprite: null, trayIcon: null);

            Assert.Equal(11, files.Count);
            Assert.All(files, file => Assert.True(new FileInfo(file).Length > 1000, file));
            Assert.Contains(files, file => file.EndsWith("welcome-3-tray-dark.png", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData(ModifierKeys.Control | ModifierKeys.Alt, Key.J, "Ctrl+Alt+J")]
    [InlineData(ModifierKeys.Windows | ModifierKeys.Shift, Key.F9, "Shift+Win+F9")]
    [InlineData(ModifierKeys.Control, Key.D7, "Ctrl+7")]
    [InlineData(ModifierKeys.None, Key.J, "J")]
    public void Pressed_keys_are_written_the_way_the_settings_file_spells_shortcuts(ModifierKeys modifiers, Key key, string expected)
    {
        Assert.Equal(expected, SettingsView.ShortcutText(modifiers, key));
    }

    [Fact]
    public void Holding_a_modifier_alone_is_not_yet_a_shortcut()
    {
        Assert.True(SettingsView.IsModifier(Key.LeftCtrl));
        Assert.True(SettingsView.IsModifier(Key.RWin));
        Assert.False(SettingsView.IsModifier(Key.J));
    }

    private WindowsStartupRegistration Startup(string executable) =>
        new(executable, "Sprout", _registry + @"\Run", _registry + @"\Approved");

    private static Color PixelAt(BitmapSource bitmap, int x, int y)
    {
        var pixel = new byte[4];
        bitmap.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0);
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
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    /// <summary>A welcome whose saves land in memory, the way the settings file would hold them.</summary>
    private sealed class WelcomeRig
    {
        public WelcomeRig(SproutSettings? settings = null)
        {
            OnDisk = settings ?? new SproutSettings();
            ViewModel = new OnboardingViewModel(OnDisk, Save);
        }

        public OnboardingViewModel ViewModel { get; }

        public SproutSettings OnDisk { get; private set; }

        public int Saves { get; private set; }

        public bool Failing { get; set; }

        private SproutSettings? Save(Func<SproutSettings, SproutSettings> change)
        {
            if (Failing)
            {
                return null;
            }

            Saves++;
            return OnDisk = change(OnDisk);
        }
    }
}
