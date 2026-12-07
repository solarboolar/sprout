using System.Text.Json;
using System.Text.Json.Serialization;
using Sprout.Core.Moods;

namespace Sprout.Core.Settings;

public enum Appearance
{
    System,
    Light,
    Dark,
}

public sealed record NudgeSettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>Hold nudges while camera/mic is on, an app is full screen, or Do Not Disturb is on.</summary>
    public bool QuietDuringCallsAndFullScreen { get; init; } = true;

    /// <summary>At most one nudge per problem in this window.</summary>
    public TimeSpan MinimumGapPerProblem { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Nightly one-line recap time, or null for off.</summary>
    public TimeOnly? NightlyRecapAt { get; init; }

    /// <summary>How reminders about a problem that stays are paced.</summary>
    public ReminderPace Reminders { get; init; } = ReminderPace.LessOften;
}

/// <summary>Everything the user can change. Stored as JSON in <see cref="SproutPaths.SettingsFile"/>.</summary>
public sealed record SproutSettings
{
    public int SchemaVersion { get; init; } = 1;

    public string PlantName { get; init; } = "Sprout";

    public bool StartWithWindows { get; init; }

    public string Hotkey { get; init; } = "Ctrl+Alt+H";

    /// <summary>Executable names (e.g. "code.exe") or full paths Sprout must never offer to quit.</summary>
    public IReadOnlyList<string> NeverQuit { get; init; } = [];

    public IReadOnlyList<BusyAllowance> BusyAllowances { get; init; } = [];

    public NudgeSettings Nudges { get; init; } = new();

    /// <summary>Write status.json for local AI agents. Off by default.</summary>
    public bool LocalSharingEnabled { get; init; }

    public Appearance Appearance { get; init; } = Appearance.System;

    /// <summary>How much the plant moves while it is on screen, or not at all.</summary>
    public PlantMovement PlantMovement { get; init; } = PlantMovement.Gentle;

    public Thresholds Thresholds { get; init; } = new();

    /// <summary>Folders the user chose to scan for developer leftovers (node_modules, bin/obj, .venv).</summary>
    public IReadOnlyList<string> CleanupScanFolders { get; init; } = [];

    /// <summary>Dev builds only: force moods without stressing the PC.</summary>
    public bool SimulateMode { get; init; }

    /// <summary>The first-run welcome has been shown (finished or closed). False on a fresh install.</summary>
    public bool OnboardingDone { get; init; }
}

public static class SettingsJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Serialize(SproutSettings settings) => JsonSerializer.Serialize(settings, Options);

    public static SproutSettings Deserialize(string json) =>
        JsonSerializer.Deserialize<SproutSettings>(json, Options) ?? new SproutSettings();
}
