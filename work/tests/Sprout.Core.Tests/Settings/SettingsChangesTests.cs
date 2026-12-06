using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.Core.Tests.Settings;

/// <summary>
/// The additions to the settings file made with the settings window, and telling which
/// part of the settings a save changed.
/// </summary>
public class SettingsChangesTests
{
    [Fact]
    public void A_fresh_install_has_not_been_welcomed_and_reminds_less_often_each_time()
    {
        var settings = new SproutSettings();

        Assert.False(settings.OnboardingDone);
        Assert.Equal(ReminderPace.LessOften, settings.Nudges.Reminders);
        Assert.Null(settings.Nudges.NightlyRecapAt); // the recap stays off until someone switches it on
    }

    [Fact]
    public void A_settings_file_from_before_the_settings_window_still_reads()
    {
        const string Older = """
            {
              "schemaVersion": 1,
              "plantName": "Fern",
              "nudges": { "enabled": true, "minimumGapPerProblem": "00:30:00", "nightlyRecapAt": null },
              "cleanupScanFolders": [ "C:\\Code" ]
            }
            """;

        var settings = SettingsJson.Deserialize(Older);

        Assert.Equal("Fern", settings.PlantName);
        Assert.Equal(ReminderPace.LessOften, settings.Nudges.Reminders);
        Assert.False(settings.OnboardingDone);
        Assert.Equal([@"C:\Code"], settings.CleanupScanFolders);
    }

    [Fact]
    public void The_new_choices_survive_a_round_trip()
    {
        var settings = new SproutSettings
        {
            OnboardingDone = true,
            Nudges = new NudgeSettings { Reminders = ReminderPace.Once, NightlyRecapAt = new TimeOnly(21, 30) },
        };

        var json = SettingsJson.Serialize(settings);
        var back = SettingsJson.Deserialize(json);

        Assert.Contains("\"reminders\": \"once\"", json);
        Assert.True(back.OnboardingDone);
        Assert.Equal(ReminderPace.Once, back.Nudges.Reminders);
        Assert.Equal(new TimeOnly(21, 30), back.Nudges.NightlyRecapAt);
    }

    [Fact]
    public void Reading_the_same_file_twice_is_no_change()
    {
        var json = SettingsJson.Serialize(new SproutSettings
        {
            NeverQuit = ["code.exe"],
            BusyAllowances = [new BusyAllowance(new AppId(@"C:\Apps\render.exe"), BusyScope.Always, default)],
            CleanupScanFolders = [@"C:\Code"],
        });

        // Two reads make two sets of lists; what they say is the same.
        Assert.Equal(SettingsChange.None, SettingsChanges.Between(SettingsJson.Deserialize(json), SettingsJson.Deserialize(json)));
    }

    [Fact]
    public void Each_simple_setting_is_told_apart()
    {
        var before = new SproutSettings();

        Assert.Equal(SettingsChange.PlantName, SettingsChanges.Between(before, before with { PlantName = "Fern" }));
        Assert.Equal(SettingsChange.StartWithWindows, SettingsChanges.Between(before, before with { StartWithWindows = true }));
        Assert.Equal(SettingsChange.Hotkey, SettingsChanges.Between(before, before with { Hotkey = "Ctrl+Alt+J" }));
        Assert.Equal(SettingsChange.Appearance, SettingsChanges.Between(before, before with { Appearance = Appearance.Dark }));
        Assert.Equal(SettingsChange.SimulateMode, SettingsChanges.Between(before, before with { SimulateMode = true }));
        Assert.Equal(SettingsChange.LocalSharing, SettingsChanges.Between(before, before with { LocalSharingEnabled = true }));
        Assert.Equal(SettingsChange.CleanupScanFolders, SettingsChanges.Between(before, before with { CleanupScanFolders = [@"C:\Code"] }));
        Assert.Equal(SettingsChange.None, SettingsChanges.Between(before, before with { OnboardingDone = true }));
    }

    [Fact]
    public void Any_nudge_choice_counts_as_a_nudge_change()
    {
        var before = new SproutSettings();

        foreach (var nudges in new[]
        {
            before.Nudges with { Enabled = false },
            before.Nudges with { QuietDuringCallsAndFullScreen = false },
            before.Nudges with { MinimumGapPerProblem = TimeSpan.FromHours(1) },
            before.Nudges with { NightlyRecapAt = new TimeOnly(21, 0) },
            before.Nudges with { Reminders = ReminderPace.Steady },
        })
        {
            Assert.Equal(SettingsChange.Nudges, SettingsChanges.Between(before, before with { Nudges = nudges }));
        }
    }

    [Fact]
    public void What_the_mood_engine_is_built_from_is_one_kind_of_change()
    {
        var before = new SproutSettings();
        var allowance = new BusyAllowance(new AppId(@"C:\Apps\render.exe"), BusyScope.Always, default);

        Assert.Equal(
            SettingsChange.MoodRules,
            SettingsChanges.Between(before, before with { Thresholds = new Thresholds { ScorchedCpuPercentAbove = 90 } }));
        Assert.Equal(
            SettingsChange.MoodRules,
            SettingsChanges.Between(before, before with { BusyAllowances = [allowance] }));

        // The never-quit list changes the engine's offers and what the actions may touch.
        Assert.Equal(
            SettingsChange.MoodRules | SettingsChange.NeverQuit,
            SettingsChanges.Between(before, before with { NeverQuit = ["code.exe"] }));
    }

    [Fact]
    public void Several_changes_at_once_are_all_reported()
    {
        var before = new SproutSettings();
        var after = before with { PlantName = "Fern", StartWithWindows = true, Appearance = Appearance.Light };

        Assert.Equal(
            SettingsChange.PlantName | SettingsChange.StartWithWindows | SettingsChange.Appearance,
            SettingsChanges.Between(before, after));
    }
}
