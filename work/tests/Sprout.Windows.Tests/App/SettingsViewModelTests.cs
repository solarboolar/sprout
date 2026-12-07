using System.Globalization;
using Sprout.App.Settings;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The settings window's logic, driven without a window. "Saving" goes to a list the test
/// can read, so nothing here touches a file or the registry.
/// </summary>
public class SettingsViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 14, 16, 42, 0, TimeSpan.Zero);

    [Fact]
    public void A_new_name_is_tidied_and_saved_at_once()
    {
        var rig = new Rig();

        rig.ViewModel.PlantName = "  Fern  ";

        Assert.Equal("Fern", rig.Saved.PlantName);
        Assert.Equal("Fern", rig.ViewModel.PlantName);
        Assert.Equal(1, rig.Saves);
        Assert.Null(rig.ViewModel.NameNote);
    }

    [Fact]
    public void An_empty_name_keeps_the_old_one_and_says_so()
    {
        var rig = new Rig(new SproutSettings { PlantName = "Fern" });

        rig.ViewModel.PlantName = "   ";

        Assert.Equal(0, rig.Saves);
        Assert.Equal("Fern", rig.ViewModel.PlantName);
        Assert.NotNull(rig.ViewModel.NameNote);
    }

    [Fact]
    public void A_very_long_name_is_shortened_and_says_so()
    {
        var rig = new Rig();

        rig.ViewModel.PlantName = new string('a', PlantNames.MaxLength + 10);

        Assert.Equal(PlantNames.MaxLength, rig.Saved.PlantName.Length);
        Assert.Contains("shortened", rig.ViewModel.NameNote);
    }

    [Fact]
    public void Setting_something_to_what_it_already_is_saves_nothing()
    {
        var rig = new Rig();

        rig.ViewModel.PlantName = "Sprout";
        rig.ViewModel.StartWithWindows = false;
        rig.ViewModel.NudgesEnabled = true;
        rig.ViewModel.QuietHold = true;
        rig.ViewModel.SimulateMode = false;
        rig.ViewModel.MemoryFreePercent = "10";

        Assert.Equal(0, rig.Saves);
    }

    [Fact]
    public void A_save_changes_only_its_own_setting_in_the_file_as_it_is_then()
    {
        var rig = new Rig();

        // Someone edits the file by hand while the window is open.
        rig.OnDisk = rig.OnDisk with { Hotkey = "Ctrl+Alt+J" };
        rig.ViewModel.PlantName = "Fern";

        Assert.Equal("Fern", rig.Saved.PlantName);
        Assert.Equal("Ctrl+Alt+J", rig.Saved.Hotkey); // not put back to what the window had
        Assert.Equal("Ctrl+Alt+J", rig.ViewModel.HotkeyText);
    }

    [Fact]
    public void A_failed_save_changes_nothing_and_says_so_until_one_works()
    {
        var rig = new Rig { Failing = true };

        rig.ViewModel.PlantName = "Fern";

        Assert.Equal("Sprout", rig.ViewModel.PlantName);
        Assert.True(rig.ViewModel.HasNotice);

        rig.Failing = false;
        rig.ViewModel.PlantName = "Fern";

        Assert.Equal("Fern", rig.ViewModel.PlantName);
        Assert.False(rig.ViewModel.HasNotice);
    }

    // ---- startup --------------------------------------------------------------------------

    [Fact]
    public void Start_with_windows_is_saved_and_windows_own_switch_is_reported()
    {
        var rig = new Rig();

        rig.ViewModel.StartWithWindows = true;
        Assert.True(rig.Saved.StartWithWindows);

        rig.ViewModel.ShowStartupState(StartupState.On);
        Assert.Null(rig.ViewModel.StartupNote);
        Assert.False(rig.ViewModel.CanOpenStartupApps);

        rig.ViewModel.ShowStartupState(StartupState.SwitchedOffInWindows);
        Assert.Contains("switched off", rig.ViewModel.StartupNote);
        Assert.True(rig.ViewModel.CanOpenStartupApps);

        rig.ViewModel.ShowStartupState(StartupState.Off, failed: true);
        Assert.Contains("didn't let", rig.ViewModel.StartupNote);
        Assert.False(rig.ViewModel.CanOpenStartupApps);
    }

    [Fact]
    public void A_development_build_says_that_windows_is_not_told()
    {
        var rig = new Rig(environment: new SettingsEnvironment { IsDevBuild = true });

        rig.ViewModel.ShowStartupState(StartupState.Off);
        Assert.Null(rig.ViewModel.StartupNote);

        rig.ViewModel.StartWithWindows = true;
        rig.ViewModel.ShowStartupState(StartupState.Off);

        Assert.True(rig.Saved.StartWithWindows);
        Assert.Contains("Development build", rig.ViewModel.StartupNote);
        Assert.Contains("Windows isn't told", rig.ViewModel.StartupNote);
        Assert.False(rig.ViewModel.CanOpenStartupApps);
    }

    [Fact]
    public void Simulate_mode_says_that_windows_is_not_told()
    {
        var rig = new Rig(environment: new SettingsEnvironment { IsSimulated = true });

        rig.ViewModel.ShowStartupState(StartupState.Off);
        Assert.Null(rig.ViewModel.StartupNote);

        rig.ViewModel.StartWithWindows = true;
        rig.ViewModel.ShowStartupState(StartupState.Off);

        Assert.True(rig.Saved.StartWithWindows);
        Assert.Contains("Windows isn't told", rig.ViewModel.StartupNote);
    }

    // ---- hotkey ---------------------------------------------------------------------------

    [Fact]
    public void A_new_shortcut_is_captured_and_saved()
    {
        var rig = new Rig();

        rig.ViewModel.ChangeHotkeyCommand.Execute(null);
        Assert.True(rig.ViewModel.IsCapturingHotkey);
        Assert.Contains("Press", rig.ViewModel.HotkeyText);
        Assert.Contains("Waiting", rig.ViewModel.HotkeyHelp);

        Assert.True(rig.ViewModel.CaptureHotkey("Ctrl+Alt+J"));

        Assert.False(rig.ViewModel.IsCapturingHotkey);
        Assert.Equal("Ctrl+Alt+J", rig.Saved.Hotkey);
        Assert.Equal("Ctrl+Alt+J", rig.ViewModel.HotkeyText);
        Assert.Equal("Now Ctrl+Alt+J. Press to change it.", rig.ViewModel.HotkeyHelp);
        Assert.Null(rig.ViewModel.HotkeyNote);
    }

    [Theory]
    [InlineData("J")]
    [InlineData("Shift+J")]
    [InlineData("Ctrl+Alt")]
    public void A_combination_that_cannot_be_a_shortcut_keeps_asking(string pressed)
    {
        var rig = new Rig();
        rig.ViewModel.ChangeHotkeyCommand.Execute(null);

        Assert.False(rig.ViewModel.CaptureHotkey(pressed));

        Assert.True(rig.ViewModel.IsCapturingHotkey);
        Assert.Equal(0, rig.Saves);
        Assert.Contains("needs Ctrl, Alt or the Windows key", rig.ViewModel.HotkeyNote);
    }

    [Fact]
    public void Cancelling_a_capture_keeps_the_shortcut()
    {
        var rig = new Rig();
        rig.ViewModel.ChangeHotkeyCommand.Execute(null);

        rig.ViewModel.CancelHotkeyCapture();

        Assert.False(rig.ViewModel.IsCapturingHotkey);
        Assert.Equal("Ctrl+Alt+H", rig.ViewModel.HotkeyText);
        Assert.Equal(0, rig.Saves);
    }

    [Fact]
    public void Keys_pressed_when_no_shortcut_is_being_captured_are_ignored()
    {
        var rig = new Rig();

        Assert.False(rig.ViewModel.CaptureHotkey("Ctrl+Alt+J"));
        Assert.Equal(0, rig.Saves);
    }

    [Fact]
    public void The_shortcut_can_be_removed()
    {
        var rig = new Rig();

        rig.ViewModel.ClearHotkeyCommand.Execute(null);

        Assert.Equal(string.Empty, rig.Saved.Hotkey);
        Assert.Equal("None", rig.ViewModel.HotkeyText);
        Assert.False(rig.ViewModel.HasHotkey);
    }

    [Fact]
    public void A_shortcut_another_app_has_is_explained_but_not_while_a_new_one_is_being_pressed()
    {
        var rig = new Rig();

        rig.ViewModel.ShowHotkeyProblem("Ctrl+Alt+H is already used by another app.");
        Assert.Contains("another app", rig.ViewModel.HotkeyNote);

        rig.ViewModel.ChangeHotkeyCommand.Execute(null);
        rig.ViewModel.ShowHotkeyProblem(null);
        Assert.Contains("Esc cancels", rig.ViewModel.HotkeyNote);
    }

    // ---- appearance and nudges ------------------------------------------------------------

    [Fact]
    public void Appearance_is_one_of_three_and_saved_when_picked()
    {
        var rig = new Rig();
        Assert.Equal(["Match Windows", "Light", "Dark"], rig.ViewModel.AppearanceOptions.Select(option => option.Label));
        Assert.True(rig.ViewModel.AppearanceOptions[0].IsSelected);

        rig.ViewModel.AppearanceOptions[2].IsSelected = true;

        Assert.Equal(Appearance.Dark, rig.Saved.Appearance);
        Assert.Equal([false, false, true], rig.ViewModel.AppearanceOptions.Select(option => option.IsSelected));

        // Un-ticking a choice is only the other one being ticked: it saves nothing by itself.
        rig.ViewModel.AppearanceOptions[2].IsSelected = false;
        Assert.Equal(1, rig.Saves);
    }

    [Fact]
    public void How_much_the_plant_moves_is_one_of_three_and_saved_when_picked()
    {
        var rig = new Rig();
        Assert.Equal(["Off", "Gentle", "Lively"], rig.ViewModel.MovementOptions.Select(option => option.Label));
        Assert.Equal([false, true, false], rig.ViewModel.MovementOptions.Select(option => option.IsSelected));

        rig.ViewModel.MovementOptions[0].IsSelected = true;

        Assert.Equal(PlantMovement.Off, rig.Saved.PlantMovement);
        Assert.Equal([true, false, false], rig.ViewModel.MovementOptions.Select(option => option.IsSelected));
        Assert.Equal(Appearance.System, rig.Saved.Appearance); // nothing else was touched

        rig.ViewModel.MovementOptions[2].IsSelected = true;
        Assert.Equal(PlantMovement.Lively, rig.Saved.PlantMovement);
        Assert.Equal(2, rig.Saves);
    }

    [Fact]
    public void Nudge_switches_gap_and_pace_are_saved()
    {
        var rig = new Rig();

        rig.ViewModel.NudgesEnabled = false;
        rig.ViewModel.QuietHold = false;
        rig.ViewModel.GapOptions.Single(option => option.Label == "2 hours").IsSelected = true;
        rig.ViewModel.ReminderOptions.Single(option => option.Label == "Only once").IsSelected = true;

        Assert.False(rig.Saved.Nudges.Enabled);
        Assert.False(rig.Saved.Nudges.QuietDuringCallsAndFullScreen);
        Assert.Equal(TimeSpan.FromHours(2), rig.Saved.Nudges.MinimumGapPerProblem);
        Assert.Equal(ReminderPace.Once, rig.Saved.Nudges.Reminders);
        Assert.Contains("One nudge per problem", rig.ViewModel.ReminderDetail);
    }

    [Fact]
    public void The_reminder_pace_is_spelled_out_with_the_chosen_gap()
    {
        var rig = new Rig();
        Assert.Equal(
            "While a problem lasts, a reminder after 30 minutes, then 2 hours, then every 8 hours.",
            rig.ViewModel.ReminderDetail);

        rig.ViewModel.ReminderOptions[1].IsSelected = true;
        Assert.Equal("While a problem lasts, a reminder every 30 minutes.", rig.ViewModel.ReminderDetail);

        rig.ViewModel.ReminderOptions[0].IsSelected = true;
        rig.ViewModel.GapOptions.Single(option => option.Label == "2 hours").IsSelected = true;
        Assert.Equal("While a problem lasts, a reminder after 2 hours, then every 8 hours.", rig.ViewModel.ReminderDetail);
    }

    [Fact]
    public void A_gap_typed_into_the_file_by_hand_is_offered_as_a_choice_too()
    {
        var rig = new Rig(new SproutSettings { Nudges = new NudgeSettings { MinimumGapPerProblem = TimeSpan.FromMinutes(45) } });

        Assert.Equal(["15 minutes", "30 minutes", "45 minutes", "1 hour", "2 hours"], rig.ViewModel.GapOptions.Select(option => option.Label));
        Assert.True(rig.ViewModel.GapOptions[2].IsSelected);
    }

    [Fact]
    public void The_recap_is_off_until_ticked_and_then_starts_at_the_suggested_time()
    {
        var rig = new Rig();
        Assert.False(rig.ViewModel.RecapEnabled);

        rig.ViewModel.RecapEnabled = true;

        Assert.Equal(RecapTimes.Suggested, rig.Saved.Nudges.NightlyRecapAt);
        Assert.Equal("21:00", rig.ViewModel.RecapTimeText);
    }

    [Fact]
    public void A_recap_time_is_saved_and_remembered_while_the_recap_is_off()
    {
        var rig = new Rig();

        rig.ViewModel.RecapTimeText = "19:30";
        Assert.Equal(new TimeOnly(19, 30), rig.Saved.Nudges.NightlyRecapAt);

        rig.ViewModel.RecapEnabled = false;
        Assert.Null(rig.Saved.Nudges.NightlyRecapAt);
        Assert.Equal("19:30", rig.ViewModel.RecapTimeText);

        rig.ViewModel.RecapEnabled = true;
        Assert.Equal(new TimeOnly(19, 30), rig.Saved.Nudges.NightlyRecapAt);
    }

    [Fact]
    public void Something_that_is_not_a_time_leaves_the_recap_alone_and_says_so()
    {
        var rig = new Rig(new SproutSettings { Nudges = new NudgeSettings { NightlyRecapAt = new TimeOnly(20, 0) } });

        rig.ViewModel.RecapTimeText = "after dinner";

        Assert.Equal(0, rig.Saves);
        Assert.Equal("20:00", rig.ViewModel.RecapTimeText);
        Assert.Contains("isn't a time", rig.ViewModel.RecapNote);
    }

    // ---- lists ----------------------------------------------------------------------------

    [Fact]
    public void A_program_is_added_to_never_quit_by_name()
    {
        var rig = new Rig();

        rig.ViewModel.NewNeverQuit = "musicplayer";
        rig.ViewModel.AddNeverQuitCommand.Execute(null);

        Assert.Equal(["musicplayer.exe"], rig.Saved.NeverQuit);
        Assert.Equal(string.Empty, rig.ViewModel.NewNeverQuit);
        var row = Assert.Single(rig.ViewModel.NeverQuitRows);
        Assert.Equal("musicplayer.exe", row.Title);
        Assert.Null(row.Detail);
        Assert.Equal("Remove musicplayer.exe", row.RemoveName);
    }

    [Fact]
    public void Browsing_adds_the_program_by_its_file_name()
    {
        var rig = new Rig(environment: new SettingsEnvironment { PickProgram = () => @"C:\Tools\Backup\backup.exe" });

        rig.ViewModel.BrowseNeverQuitCommand.Execute(null);

        Assert.Equal(["backup.exe"], rig.Saved.NeverQuit);
    }

    [Fact]
    public void Cancelling_the_browse_dialog_adds_nothing()
    {
        var rig = new Rig(environment: new SettingsEnvironment { PickProgram = () => null, PickFolder = () => null });

        rig.ViewModel.BrowseNeverQuitCommand.Execute(null);
        rig.ViewModel.BrowseBusyCommand.Execute(null);
        rig.ViewModel.BrowseFolderCommand.Execute(null);

        Assert.Equal(0, rig.Saves);
    }

    [Fact]
    public void The_same_program_is_not_added_twice()
    {
        var rig = new Rig(new SproutSettings { NeverQuit = ["musicplayer.exe"] });

        rig.ViewModel.NewNeverQuit = "MusicPlayer";
        rig.ViewModel.AddNeverQuitCommand.Execute(null);

        Assert.Equal(0, rig.Saves);
        Assert.Contains("already on the list", rig.ViewModel.NeverQuitNote);
    }

    [Theory]
    [InlineData("")]
    [InlineData("what?")]
    public void Text_that_cannot_name_a_program_is_not_added(string text)
    {
        var rig = new Rig();

        rig.ViewModel.NewNeverQuit = text;
        rig.ViewModel.AddNeverQuitCommand.Execute(null);

        Assert.Equal(0, rig.Saves);
        Assert.NotNull(rig.ViewModel.NeverQuitNote);
    }

    [Fact]
    public void A_program_is_taken_off_never_quit_with_its_row()
    {
        var rig = new Rig(new SproutSettings { NeverQuit = ["musicplayer.exe", @"C:\Tools\Backup\backup.exe"] });
        Assert.Equal(@"C:\Tools\Backup\backup.exe", rig.ViewModel.NeverQuitRows[1].Detail);

        rig.ViewModel.NeverQuitRows[0].RemoveCommand.Execute(null);

        Assert.Equal([@"C:\Tools\Backup\backup.exe"], rig.Saved.NeverQuit);
        Assert.Single(rig.ViewModel.NeverQuitRows);
    }

    [Fact]
    public void The_busy_list_takes_a_full_path_and_allows_it_always()
    {
        var rig = new Rig();

        rig.ViewModel.NewBusy = @"C:\Tools\Render\render.exe";
        rig.ViewModel.AddBusyCommand.Execute(null);

        var allowance = Assert.Single(rig.Saved.BusyAllowances);
        Assert.Equal(new AppId(@"C:\Tools\Render\render.exe"), allowance.App);
        Assert.Equal(BusyScope.Always, allowance.Scope);
        Assert.Equal(Now, allowance.GrantedAt);

        var row = Assert.Single(rig.ViewModel.BusyRows);
        Assert.Equal("render.exe", row.Title);
        Assert.Contains(@"C:\Tools\Render\render.exe", row.Detail);
    }

    [Fact]
    public void The_busy_list_does_not_take_a_bare_name()
    {
        var rig = new Rig();

        rig.ViewModel.NewBusy = "render.exe";
        rig.ViewModel.AddBusyCommand.Execute(null);

        Assert.Equal(0, rig.Saves);
        Assert.Contains("full path", rig.ViewModel.BusyNote);
    }

    [Fact]
    public void Allowances_that_ran_out_are_not_shown_and_are_dropped_at_the_next_change()
    {
        var expired = new BusyAllowance(new AppId(@"C:\Tools\old.exe"), BusyScope.OneHour, Now.AddHours(-3));
        var lasting = new BusyAllowance(new AppId(@"C:\Tools\Render\render.exe"), BusyScope.Always, Now.AddDays(-2));
        var rig = new Rig(new SproutSettings { BusyAllowances = [expired, lasting] });

        Assert.Equal(["render.exe"], rig.ViewModel.BusyRows.Select(row => row.Title));

        rig.ViewModel.NewBusy = @"C:\Tools\Build\build.exe";
        rig.ViewModel.AddBusyCommand.Execute(null);

        Assert.DoesNotContain(rig.Saved.BusyAllowances, allowance => allowance.App == expired.App);
        Assert.Equal(2, rig.Saved.BusyAllowances.Count);

        rig.ViewModel.BusyRows[0].RemoveCommand.Execute(null);
        Assert.Equal([new AppId(@"C:\Tools\Build\build.exe")], rig.Saved.BusyAllowances.Select(allowance => allowance.App));
    }

    [Fact]
    public void A_project_folder_must_exist_and_is_added_once()
    {
        var rig = new Rig(environment: new SettingsEnvironment
        {
            FolderExists = folder => folder.StartsWith(@"C:\Code", StringComparison.OrdinalIgnoreCase),
            PickFolder = () => @"C:\Code\Web",
        });

        rig.ViewModel.NewFolder = @"C:\Nowhere";
        rig.ViewModel.AddFolderCommand.Execute(null);
        Assert.Equal(0, rig.Saves);
        Assert.Contains("can't find", rig.ViewModel.FolderNote);

        rig.ViewModel.NewFolder = "Code";
        rig.ViewModel.AddFolderCommand.Execute(null);
        Assert.Equal(0, rig.Saves); // not a full path

        rig.ViewModel.NewFolder = @"""C:\Code\""";
        rig.ViewModel.AddFolderCommand.Execute(null);
        Assert.Equal([@"C:\Code"], rig.Saved.CleanupScanFolders);
        Assert.Null(rig.ViewModel.FolderNote);

        rig.ViewModel.NewFolder = @"c:\code";
        rig.ViewModel.AddFolderCommand.Execute(null);
        Assert.Equal(1, rig.Saves);
        Assert.Contains("already", rig.ViewModel.FolderNote);

        rig.ViewModel.BrowseFolderCommand.Execute(null);
        Assert.Equal([@"C:\Code", @"C:\Code\Web"], rig.Saved.CleanupScanFolders);

        rig.ViewModel.FolderRows[0].RemoveCommand.Execute(null);
        Assert.Equal([@"C:\Code\Web"], rig.Saved.CleanupScanFolders);
    }

    // ---- limits ---------------------------------------------------------------------------

    [Fact]
    public void The_limits_start_closed_and_show_sprouts_own()
    {
        var rig = new Rig();

        Assert.False(rig.ViewModel.IsAdvancedOpen);
        Assert.True(rig.ViewModel.LimitsAreStandard);
        Assert.Equal("10", rig.ViewModel.MemoryFreePercent);
        Assert.Equal("85", rig.ViewModel.CpuPercent);

        rig.ViewModel.ToggleAdvancedCommand.Execute(null);
        Assert.True(rig.ViewModel.IsAdvancedOpen);
        Assert.Equal(0, rig.Saves);
    }

    [Fact]
    public void A_changed_limit_is_saved_into_the_thresholds_and_can_be_put_back()
    {
        var rig = new Rig();

        rig.ViewModel.MemoryFreePercent = "15 %";
        rig.ViewModel.CpuMinutes = "8";

        Assert.Equal(15, rig.Saved.Thresholds.WiltedAvailablePercentBelow);
        Assert.Equal(TimeSpan.FromMinutes(8), rig.Saved.Thresholds.ScorchedCpuSustain);
        Assert.False(rig.ViewModel.LimitsAreStandard);
        Assert.Null(rig.ViewModel.LimitsNote);

        rig.ViewModel.ResetLimitsCommand.Execute(null);

        Assert.Equal(SimpleLimits.Defaults, SimpleLimits.From(rig.Saved.Thresholds));
        Assert.True(rig.ViewModel.LimitsAreStandard);
    }

    [Fact]
    public void A_limit_out_of_range_goes_to_the_nearest_and_says_so()
    {
        var rig = new Rig();

        rig.ViewModel.CpuPercent = "500";

        Assert.Equal(SimpleLimits.CpuPercentRange.Max, rig.Saved.Thresholds.ScorchedCpuPercentAbove);
        Assert.Contains("between", rig.ViewModel.LimitsNote);
    }

    [Fact]
    public void Something_that_is_not_a_number_leaves_the_limit_alone()
    {
        var rig = new Rig();

        rig.ViewModel.BatteryPercent = "low";

        Assert.Equal(0, rig.Saves);
        Assert.Equal("20", rig.ViewModel.BatteryPercent);
        Assert.Contains("isn't a number", rig.ViewModel.LimitsNote);
    }

    [Fact]
    public void A_decimal_comma_is_read_where_numbers_are_written_that_way()
    {
        var rig = new Rig(environment: new SettingsEnvironment { Culture = CultureInfo.GetCultureInfo("de-DE"), Now = () => Now });

        rig.ViewModel.DiskFreeGigabytes = "12,5";

        Assert.Equal(12.5, SimpleLimits.From(rig.Saved.Thresholds).DiskFreeGigabytes);
        Assert.Equal("12,5", rig.ViewModel.DiskFreeGigabytes);
    }

    // ---- the rest -------------------------------------------------------------------------

    [Fact]
    public void Simulate_mode_is_saved_for_the_next_start()
    {
        var rig = new Rig(environment: new SettingsEnvironment { ShowDeveloper = true });
        Assert.True(rig.ViewModel.ShowDeveloper);
        Assert.Contains("next time Sprout starts", rig.ViewModel.SimulateModeNote);

        rig.ViewModel.SimulateMode = true;

        Assert.True(rig.Saved.SimulateMode);
        Assert.Contains("start it again", rig.ViewModel.SimulateModeNote);
    }

    [Fact]
    public void Settings_changed_somewhere_else_are_shown_when_loaded()
    {
        var rig = new Rig();

        rig.ViewModel.Load(new SproutSettings
        {
            PlantName = "Fern",
            NeverQuit = ["musicplayer.exe"],
            CleanupScanFolders = [@"C:\Code"],
        });

        Assert.Equal("Fern", rig.ViewModel.PlantName);
        Assert.Single(rig.ViewModel.NeverQuitRows);
        Assert.Single(rig.ViewModel.FolderRows);
        Assert.Equal(0, rig.Saves);
    }

    [Fact]
    public void The_footer_buttons_only_ask()
    {
        var rig = new Rig();
        var asked = new List<string>();
        rig.ViewModel.WelcomeRequested += () => asked.Add("welcome");
        rig.ViewModel.OpenDataFolderRequested += () => asked.Add("folder");
        rig.ViewModel.StartupAppsRequested += () => asked.Add("startup apps");

        rig.ViewModel.WelcomeCommand.Execute(null);
        rig.ViewModel.OpenDataFolderCommand.Execute(null);
        rig.ViewModel.StartupAppsCommand.Execute(null);

        Assert.Equal(["welcome", "folder", "startup apps"], asked);
        Assert.Equal(0, rig.Saves);
    }

    [Theory]
    [InlineData(15, "15 minutes")]
    [InlineData(1, "1 minute")]
    [InlineData(60, "1 hour")]
    [InlineData(90, "90 minutes")]
    [InlineData(480, "8 hours")]
    public void Durations_read_like_a_person_would_say_them(int minutes, string expected)
    {
        Assert.Equal(expected, SettingsText.Duration(TimeSpan.FromMinutes(minutes)));
    }

    /// <summary>A view model whose saves land in memory, the way the settings file would hold them.</summary>
    private sealed class Rig
    {
        public Rig(SproutSettings? settings = null, SettingsEnvironment? environment = null)
        {
            OnDisk = settings ?? new SproutSettings();
            environment ??= new SettingsEnvironment();
            ViewModel = new SettingsViewModel(OnDisk, Save, environment with
            {
                Now = () => Now,

                // The same on every PC, unless the test is about a culture.
                Culture = ReferenceEquals(environment.Culture, CultureInfo.CurrentCulture) ? CultureInfo.InvariantCulture : environment.Culture,
            });
        }

        public SettingsViewModel ViewModel { get; }

        /// <summary>What the "file" holds. A test may change it to play a hand edit.</summary>
        public SproutSettings OnDisk { get; set; }

        public SproutSettings Saved => OnDisk;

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
