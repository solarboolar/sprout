using System.IO;
using System.Text.Json;
using Sprout.Core;
using Sprout.Core.Settings;

namespace Sprout.App.Settings;

/// <summary>
/// Reads settings.json. The settings window (a later step) will write it; until then the
/// defaults apply unless someone edits the file by hand.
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
}
