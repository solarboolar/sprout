namespace Sprout.Core;

/// <summary>Where Sprout keeps its data. Everything stays on this PC (CLAUDE.md, hard rule 3).</summary>
public static class SproutPaths
{
    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sprout");

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public static string HistoryDatabase => Path.Combine(DataDirectory, "history.db");

    public static string StatusFile => Path.Combine(DataDirectory, "status.json");

    public static string PlantFile => Path.Combine(DataDirectory, "plant.json");
}
