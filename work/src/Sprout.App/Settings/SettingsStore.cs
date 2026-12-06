using System.IO;
using System.Text.Json;
using Sprout.Core;
using Sprout.Core.Settings;

namespace Sprout.App.Settings;

/// <summary>
/// Reads and writes settings.json. The settings window (a later step) will write most of
/// it; until then the report saves the one setting it owns, the folders to search for
/// leftovers, and the rest keeps its defaults unless someone edits the file by hand.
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
    /// Changes the saved settings: reads the file as it is now, applies <paramref name="change"/>
    /// and writes it back, so a hand edit made while Sprout runs is not undone. The new file
    /// replaces the old one in a single step. Returns false when it could not be written.
    /// </summary>
    public static bool Update(Func<SproutSettings, SproutSettings> change, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(change);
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

            var temporary = path + ".tmp";
            File.WriteAllText(temporary, SettingsJson.Serialize(change(current)));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            AppLog.Write("settings.json could not be written", e);
            return false;
        }
    }
}
