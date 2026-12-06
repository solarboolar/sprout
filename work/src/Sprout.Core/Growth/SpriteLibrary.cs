using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Sprout.Core.Moods;

namespace Sprout.Core.Growth;

/// <summary>
/// The art Sprout shows: one or more <see cref="SpritePack"/> folders, asked in order. The
/// first pack that has a file wins, so a folder holding a single replacement sprite changes
/// just that sprite and everything else still comes from the packs after it.
/// <para>Swapping art needs no code change and no restart: replace files in a pack folder,
/// and the next lookup returns them. <see cref="Fingerprint"/> tells the UI when to reload.</para>
/// </summary>
public sealed class SpriteLibrary
{
    private const int MaxFingerprintFiles = 5000;

    private readonly string[] _folders;

    /// <param name="foldersFirstWins">Pack folders, most important first: the user's folder, then the built-in art.</param>
    public SpriteLibrary(params string[] foldersFirstWins)
    {
        ArgumentNullException.ThrowIfNull(foldersFirstWins);
        _folders = foldersFirstWins.Where(folder => !string.IsNullOrWhiteSpace(folder)).ToArray();
    }

    /// <summary>
    /// Where the user's own art goes: a "sprites" folder in Sprout's data folder. It doesn't need
    /// to exist. Drop files in using the built-in names, or add a pack.json for another layout.
    /// </summary>
    public static string UserFolder => Path.Combine(SproutPaths.DataDirectory, "sprites");

    public IReadOnlyList<string> Folders => _folders;

    /// <summary>The packs that can be used right now, in order. Folders that don't exist are skipped silently.</summary>
    public IReadOnlyList<SpritePack> Packs() => Open(out _);

    /// <summary>
    /// What is wrong with the pack folders, in plain words, for a settings page or a log line.
    /// A broken pack is skipped, never fatal: the packs after it still supply the art.
    /// </summary>
    public IReadOnlyList<string> Problems()
    {
        var packs = Open(out var problems);
        foreach (var pack in packs)
        {
            problems.AddRange(pack.TemplateProblems());
        }

        return problems;
    }

    public string? SpriteFile(GrowthStage stage, Mood mood) =>
        First(pack => pack.SpriteFile(stage, mood));

    public string? TrayFile(Mood mood, int size, TaskbarTheme taskbar) =>
        First(pack => pack.TrayFile(mood, size, taskbar));

    public string? TrayIconFile(Mood mood, TaskbarTheme taskbar) =>
        First(pack => pack.TrayIconFile(mood, taskbar));

    public string? CosmeticFile(string unlockId) =>
        First(pack => pack.CosmeticFile(unlockId));

    /// <summary>
    /// The best tray image for the size Windows asks for: the smallest one at least that big,
    /// else the biggest there is. Null when no pack has a tray image for this mood.
    /// </summary>
    public string? BestTrayFile(Mood mood, int wantedSize, TaskbarTheme taskbar)
    {
        var packs = Packs();
        var sizes = packs.SelectMany(pack => pack.Manifest.TraySizes).Where(size => size > 0).Distinct().Order().ToList();
        foreach (var size in sizes.Where(size => size >= wantedSize).Concat(sizes.Where(size => size < wantedSize).Reverse()))
        {
            foreach (var pack in packs)
            {
                if (pack.TrayFile(mood, size, taskbar) is { } file)
                {
                    return file;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Files no pack supplies, as "kind: detail" lines. Empty means every mood, stage, tray size
    /// and (if given) unlock has art.
    /// </summary>
    public IReadOnlyList<string> Missing(IEnumerable<string>? unlockIds = null)
    {
        var missing = new List<string>();
        var packs = Packs();
        var sizes = packs.SelectMany(pack => pack.Manifest.TraySizes).Where(size => size > 0).Distinct().Order().ToList();

        foreach (var stage in Enum.GetValues<GrowthStage>())
        {
            foreach (var mood in Enum.GetValues<Mood>())
            {
                if (packs.All(pack => pack.SpriteFile(stage, mood) is null))
                {
                    missing.Add($"sprite: {SpritePack.Token(stage)} / {SpritePack.Token(mood)}");
                }
            }
        }

        foreach (var taskbar in Enum.GetValues<TaskbarTheme>())
        {
            foreach (var mood in Enum.GetValues<Mood>())
            {
                if (packs.All(pack => pack.TrayIconFile(mood, taskbar) is null))
                {
                    missing.Add($"tray icon: {SpritePack.Token(mood)} / {SpritePack.Token(taskbar)}");
                }

                foreach (var size in sizes)
                {
                    if (packs.All(pack => pack.TrayFile(mood, size, taskbar) is null))
                    {
                        missing.Add($"tray: {SpritePack.Token(mood)} / {size} px / {SpritePack.Token(taskbar)}");
                    }
                }
            }
        }

        foreach (var unlock in unlockIds ?? [])
        {
            if (packs.All(pack => pack.CosmeticFile(unlock) is null))
            {
                missing.Add($"cosmetic: {unlock}");
            }
        }

        return missing;
    }

    /// <summary>
    /// Changes whenever a file in any pack folder is added, removed, replaced or edited.
    /// Compare it with the last value (on a slow timer, or when the flyout opens) and reload
    /// images when it differs. It looks at names, sizes and modified times only, never contents,
    /// so it is cheap enough to call once a minute.
    /// </summary>
    public string Fingerprint()
    {
        var text = new StringBuilder();
        foreach (var folder in _folders)
        {
            text.Append(folder).Append('\n');
            try
            {
                var root = new DirectoryInfo(folder);
                if (!root.Exists)
                {
                    text.Append("(none)\n");
                    continue;
                }

                var files = root.EnumerateFiles("*", SearchOption.AllDirectories)
                    .Take(MaxFingerprintFiles)
                    .Select(file => (Path: Path.GetRelativePath(root.FullName, file.FullName), file.Length, Ticks: file.LastWriteTimeUtc.Ticks))
                    .OrderBy(file => file.Path, StringComparer.Ordinal);
                foreach (var file in files)
                {
                    text.Append(file.Path).Append('|')
                        .Append(file.Length.ToString(CultureInfo.InvariantCulture)).Append('|')
                        .Append(file.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A folder that can't be listed counts as changed-to-unreadable, not as a crash.
                text.Append("(unreadable)\n");
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private List<SpritePack> Open(out List<string> problems)
    {
        var packs = new List<SpritePack>();
        problems = [];
        foreach (var folder in _folders)
        {
            if (!Directory.Exists(folder))
            {
                continue; // an optional folder that isn't there is not a problem
            }

            if (SpritePack.TryOpen(folder, out var pack, out var problem) && pack is not null)
            {
                packs.Add(pack);
            }
            else if (problem is not null)
            {
                problems.Add(problem);
            }
        }

        return packs;
    }

    private string? First(Func<SpritePack, string?> find)
    {
        foreach (var pack in Packs())
        {
            if (find(pack) is { } file)
            {
                return file;
            }
        }

        return null;
    }
}
