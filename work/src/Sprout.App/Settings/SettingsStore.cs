using System.IO;
using System.Text.Json;
using Sprout.Core;
using Sprout.Core.Settings;

namespace Sprout.App.Settings;

/// <summary>
/// Reads and writes settings.json. The settings window writes most of it; the report saves
/// the folders to search for leftovers, and anyone may edit the file by hand.
/// </summary>
internal static class SettingsStore
{
    /// <summary>The saved settings, or the defaults when the file is missing or broken.</summary>
    public static SproutSettings Load(string? path = null)
    {
        path ??= SproutPaths.SettingsFile;
        try
        {
            if (File.Exists(path))
            {
                return SettingsJson.Deserialize(File.ReadAllText(path));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            AppLog.Write("settings.json could not be read; using the defaults", e);
        }

        return new SproutSettings();
    }

    /// <summary>
    /// Reads the file for someone who must tell "these are the saved settings" from "the file
    /// is missing or can't be read right now". False in the second case.
    /// </summary>
    public static bool TryLoad(out SproutSettings settings, string? path = null)
    {
        settings = new SproutSettings();
        path ??= SproutPaths.SettingsFile;
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            settings = SettingsJson.Deserialize(File.ReadAllText(path));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Changes the saved settings: reads the file as it is now, applies <paramref name="change"/>
    /// and writes it back, so a hand edit made while Sprout runs is not undone. The new file
    /// replaces the old one in a single step. Returns false when it could not be written.
    /// </summary>
    public static bool Update(Func<SproutSettings, SproutSettings> change, string? path = null) =>
        TryUpdate(change, out _, path);

    /// <summary>
    /// <see cref="Update"/>, and hands back what the file now holds, so whoever asked can
    /// act on the change without reading the file again.
    /// </summary>
    public static bool TryUpdate(Func<SproutSettings, SproutSettings> change, out SproutSettings saved, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(change);
        saved = new SproutSettings();
        path ??= SproutPaths.SettingsFile;
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            // A file that can't be read is left alone: writing over it would throw away
            // whatever the user typed there, typo and all.
            var current = File.Exists(path) ? SettingsJson.Deserialize(File.ReadAllText(path)) : new SproutSettings();
            var changed = change(current);

            var temporary = path + ".tmp";
            File.WriteAllText(temporary, SettingsJson.Serialize(changed));
            File.Move(temporary, path, overwrite: true);
            saved = changed;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            AppLog.Write("settings.json could not be written", e);
            return false;
        }
    }
}
