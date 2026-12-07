using System.Text.Json;

namespace Sprout.Core.Settings;

/// <summary>Which parts of the settings differ between two versions.</summary>
[Flags]
public enum SettingsChange
{
    None = 0,
    PlantName = 1 << 0,
    StartWithWindows = 1 << 1,
    Hotkey = 1 << 2,
    Appearance = 1 << 3,
    Nudges = 1 << 4,

    /// <summary>What the mood engine is built from: thresholds, the busy list and the never-quit list.</summary>
    MoodRules = 1 << 5,

    /// <summary>The never-quit list on its own: it also decides which fixes may run.</summary>
    NeverQuit = 1 << 6,
    CleanupScanFolders = 1 << 7,
    LocalSharing = 1 << 8,
    SimulateMode = 1 << 9,
    PlantMovement = 1 << 10,
}

/// <summary>
/// Compares two versions of the settings, so a saved change restarts only what depends on
/// it: a new name doesn't reset the mood engine, and a new limit doesn't touch the hotkey.
/// </summary>
public static class SettingsChanges
{
    public static SettingsChange Between(SproutSettings before, SproutSettings after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var change = SettingsChange.None;
        Note(ref change, SettingsChange.PlantName, before.PlantName != after.PlantName);
        Note(ref change, SettingsChange.StartWithWindows, before.StartWithWindows != after.StartWithWindows);
        Note(ref change, SettingsChange.Hotkey, before.Hotkey != after.Hotkey);
        Note(ref change, SettingsChange.Appearance, before.Appearance != after.Appearance);
        Note(ref change, SettingsChange.PlantMovement, before.PlantMovement != after.PlantMovement);
        Note(ref change, SettingsChange.Nudges, before.Nudges != after.Nudges);
        Note(ref change, SettingsChange.LocalSharing, before.LocalSharingEnabled != after.LocalSharingEnabled);
        Note(ref change, SettingsChange.SimulateMode, before.SimulateMode != after.SimulateMode);

        // Lists and nested records are compared by what they say, not by which object they
        // are: every read of settings.json makes new lists, equal or not.
        var neverQuit = Differ(before.NeverQuit, after.NeverQuit);
        Note(ref change, SettingsChange.NeverQuit, neverQuit);
        Note(ref change, SettingsChange.CleanupScanFolders, Differ(before.CleanupScanFolders, after.CleanupScanFolders));
        Note(
            ref change,
            SettingsChange.MoodRules,
            neverQuit || Differ(before.Thresholds, after.Thresholds) || Differ(before.BusyAllowances, after.BusyAllowances));

        return change;
    }

    private static void Note(ref SettingsChange change, SettingsChange flag, bool differs)
    {
        if (differs)
        {
            change |= flag;
        }
    }

    private static bool Differ<T>(T before, T after) =>
        JsonSerializer.Serialize(before, SettingsJson.Options) != JsonSerializer.Serialize(after, SettingsJson.Options);
}
