using System.Globalization;
using System.Text.Json;
using Sprout.Core.Moods;

namespace Sprout.Core.Growth;

/// <summary>
/// One folder of Sprout art. Nothing is cached: every question looks at the disk, so a file
/// that is replaced, added or removed while Sprout runs is picked up the next time it is asked for.
/// Only files inside the folder can ever be returned.
/// </summary>
public sealed class SpritePack
{
    public const string ManifestFileName = "pack.json";

    private SpritePack(string folder, SpritePackManifest manifest)
    {
        Folder = folder;
        Manifest = manifest;
    }

    /// <summary>Full path of the pack's folder.</summary>
    public string Folder { get; }

    public SpritePackManifest Manifest { get; }

    /// <summary>
    /// Opens a folder as a pack. A folder without pack.json uses the default layout, so swapping
    /// one sprite is as simple as dropping in a file with the same name.
    /// </summary>
    /// <param name="problem">Why the folder can't be used, in plain words; null on success.</param>
    public static bool TryOpen(string folder, out SpritePack? pack, out string? problem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        pack = null;
        problem = null;

        string full;
        try
        {
            full = Path.GetFullPath(folder);
            if (!Directory.Exists(full))
            {
                problem = $"{full}: the folder doesn't exist.";
                return false;
            }

            var manifestFile = Path.Combine(full, ManifestFileName);
            var manifest = SpritePackManifest.Default;
            if (File.Exists(manifestFile))
            {
                manifest = SpritePackJson.Deserialize(File.ReadAllText(manifestFile));
            }

            if (manifest.TraySizes is null)
            {
                manifest = manifest with { TraySizes = [] }; // "traySizes": null in a hand-written file
            }

            if (manifest.FormatVersion != SpritePackManifest.CurrentFormatVersion)
            {
                problem = $"{manifestFile}: formatVersion {manifest.FormatVersion} isn't supported " +
                          $"(this Sprout reads version {SpritePackManifest.CurrentFormatVersion}).";
                return false;
            }

            pack = new SpritePack(full, manifest);
            return true;
        }
        catch (JsonException e)
        {
            problem = $"{Path.Combine(folder, ManifestFileName)}: not valid JSON ({e.Message})";
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            problem = $"{folder}: can't be read ({e.Message})";
            return false;
        }
    }

    /// <summary>The character sprite for a stage and mood, or null if this pack has none.</summary>
    public string? SpriteFile(GrowthStage stage, Mood mood) =>
        Existing(SpritePath(stage, mood));

    /// <summary>The tray image for exactly this size, or null if this pack has none.</summary>
    public string? TrayFile(Mood mood, int size, TaskbarTheme taskbar) =>
        Existing(TrayPath(mood, size, taskbar));

    /// <summary>The multi-size .ico for a mood, or null if this pack has none.</summary>
    public string? TrayIconFile(Mood mood, TaskbarTheme taskbar) =>
        Existing(TrayIconPath(mood, taskbar));

    /// <summary>The preview for an unlock id such as "pot.speckled", or null if this pack has none.</summary>
    public string? CosmeticFile(string unlockId) =>
        Existing(CosmeticPath(unlockId));

    /// <summary>
    /// Every file the manifest promises, relative to the folder, whether or not it exists.
    /// Unusable templates are left out; <see cref="TemplateProblems"/> explains those.
    /// </summary>
    public IReadOnlyList<string> ExpectedFiles(IEnumerable<string>? unlockIds = null)
    {
        var files = new List<string>();
        void Add(string? relative)
        {
            if (relative is not null)
            {
                files.Add(relative.Replace(Path.DirectorySeparatorChar, '/'));
            }
        }

        foreach (var stage in Enum.GetValues<GrowthStage>())
        {
            foreach (var mood in Enum.GetValues<Mood>())
            {
                Add(SpritePath(stage, mood));
            }
        }

        foreach (var taskbar in Enum.GetValues<TaskbarTheme>())
        {
            foreach (var mood in Enum.GetValues<Mood>())
            {
                Add(TrayIconPath(mood, taskbar));
                foreach (var size in Manifest.TraySizes)
                {
                    Add(TrayPath(mood, size, taskbar));
                }
            }
        }

        foreach (var unlock in unlockIds ?? [])
        {
            Add(CosmeticPath(unlock));
        }

        return files.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The expected files that aren't on disk.</summary>
    public IReadOnlyList<string> MissingFiles(IEnumerable<string>? unlockIds = null) =>
        ExpectedFiles(unlockIds).Where(relative => !File.Exists(Path.Combine(Folder, relative))).ToList();

    /// <summary>What is wrong with the manifest's templates, in plain words. Empty when all are usable.</summary>
    public IReadOnlyList<string> TemplateProblems()
    {
        var problems = new List<string>();
        void Check(string name, string? template, string sample)
        {
            if (template is not null && Expand(template, SampleTokens(sample)) is null)
            {
                problems.Add($"{Path.Combine(Folder, ManifestFileName)}: \"{name}\" must be a path inside the pack folder " +
                             $"using only known placeholders, but is \"{template}\".");
            }
        }

        Check("sprite", Manifest.Sprite, "x");
        Check("tray", Manifest.Tray, "x");
        Check("trayIcon", Manifest.TrayIcon, "x");
        Check("cosmetic", Manifest.Cosmetic, "x");
        if (Manifest.TraySizes.Any(size => size <= 0))
        {
            problems.Add($"{Path.Combine(Folder, ManifestFileName)}: \"traySizes\" must all be above zero.");
        }

        return problems;
    }

    internal static string Token(GrowthStage stage) => stage.ToString().ToLowerInvariant();

    internal static string Token(Mood mood) => mood.ToString().ToLowerInvariant();

    internal static string Token(TaskbarTheme taskbar) => taskbar.ToString().ToLowerInvariant();

    private static Dictionary<string, string> SampleTokens(string value) => new(StringComparer.Ordinal)
    {
        ["stage"] = value, ["mood"] = value, ["taskbar"] = value, ["size"] = "16", ["unlock"] = value,
    };

    private string? SpritePath(GrowthStage stage, Mood mood) =>
        Expand(Manifest.Sprite, new() { ["stage"] = Token(stage), ["mood"] = Token(mood) });

    private string? TrayPath(Mood mood, int size, TaskbarTheme taskbar) =>
        size <= 0
            ? null
            : Expand(Manifest.Tray, new()
            {
                ["mood"] = Token(mood),
                ["taskbar"] = Token(taskbar),
                ["size"] = size.ToString(CultureInfo.InvariantCulture),
            });

    private string? TrayIconPath(Mood mood, TaskbarTheme taskbar) =>
        Expand(Manifest.TrayIcon, new() { ["mood"] = Token(mood), ["taskbar"] = Token(taskbar) });

    private string? CosmeticPath(string unlockId)
    {
        ArgumentNullException.ThrowIfNull(unlockId);

        // Unlock ids come from saved state; only plain ones may become part of a file name.
        if (unlockId.Length == 0 || !unlockId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
        {
            return null;
        }

        return Expand(Manifest.Cosmetic, new() { ["unlock"] = unlockId.Replace('.', '-') });
    }

    /// <summary>Fills in a template. Null when it is missing, has unknown placeholders or leaves the folder.</summary>
    private static string? Expand(string? template, Dictionary<string, string> tokens)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return null;
        }

        var path = template;
        foreach (var (name, value) in tokens)
        {
            path = path.Replace("{" + name + "}", value, StringComparison.Ordinal);
        }

        if (path.Contains('{') || path.Contains('}') || path.Contains(':'))
        {
            return null;
        }

        var segments = path.Split('/', '\\');
        if (segments.Any(segment => segment.Length == 0 || segment == "." || segment == ".."))
        {
            return null; // rooted ("/x"), doubled separators, or trying to climb out of the folder
        }

        return Path.Combine(segments);
    }

    private string? Existing(string? relative)
    {
        if (relative is null)
        {
            return null;
        }

        var full = Path.GetFullPath(Path.Combine(Folder, relative));
        var inside = full.StartsWith(Folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        return inside && File.Exists(full) ? full : null;
    }
}
