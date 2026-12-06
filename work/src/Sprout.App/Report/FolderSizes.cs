using System.IO;
using System.IO.Enumeration;
using Sprout.Core.Report;

namespace Sprout.App.Report;

/// <summary>
/// Adds up how much room folders take, and finds developer leftovers inside folders the
/// user chose. It only ever asks Windows for names and sizes: no file is opened, and
/// nothing is changed or deleted (CLAUDE.md, hard rule 3).
/// </summary>
/// <remarks>
/// Walking a big folder is the heaviest thing the report does, so it is polite about it:
/// callers run it on a background thread, it stops as soon as it is cancelled, and it rests
/// briefly every few thousand files so it never hogs a disk or a core. Links and junctions
/// are not followed, which keeps it out of loops and off other drives. Files that live in
/// the cloud and only have a placeholder here are skipped for the same reason, so a synced
/// folder can read a little low.
/// </remarks>
internal static class FolderSizes
{
    /// <summary>Project leftovers smaller than this aren't worth a line.</summary>
    public const long SmallestLeftoverBytes = 20L * 1024 * 1024;

    /// <summary>How far below a chosen folder leftovers are looked for.</summary>
    public const int SearchDepth = 6;

    /// <summary>How many project leftovers are listed, biggest first.</summary>
    public const int MostLeftovers = 12;

    private const int RestEvery = 4096;

    private static readonly EnumerationOptions Everything = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        ReturnSpecialDirectories = false,
    };

    private static readonly EnumerationOptions OneLevel = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        ReturnSpecialDirectories = false,
    };

    /// <summary>The total size of the files in a folder and everything below it, or null when it can't be read.</summary>
    public static long? Measure(string folder, CancellationToken cancellation)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return null;
            }

            var sizes = new FileSystemEnumerable<long>(folder, (ref FileSystemEntry entry) => entry.Length, Everything)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,
            };

            long total = 0;
            var seen = 0;
            foreach (var size in sizes)
            {
                total += size;
                if (++seen % RestEvery == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Thread.Sleep(1);
                }
            }

            cancellation.ThrowIfCancellationRequested();
            return total;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>
    /// Looks through one folder the user chose for node_modules, build output and Python
    /// environments. A project's bin and obj are reported together. Biggest first.
    /// </summary>
    public static IReadOnlyList<ProjectLeftover> FindLeftovers(string root, CancellationToken cancellation)
    {
        var found = new Dictionary<(string Folder, LeftoverKind Kind), (List<string> Folders, long Bytes)>();
        Search(root, 0, found, cancellation);

        return [.. found
            .Where(pair => pair.Value.Bytes >= SmallestLeftoverBytes)
            .OrderByDescending(pair => pair.Value.Bytes)
            .Take(MostLeftovers)
            .Select(pair => new ProjectLeftover(pair.Key.Kind, pair.Key.Folder, pair.Value.Folders, pair.Value.Bytes))];
    }

    private static void Search(
        string folder,
        int depth,
        Dictionary<(string Folder, LeftoverKind Kind), (List<string> Folders, long Bytes)> found,
        CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();

        var files = new List<string>();
        var folders = new List<string>();
        try
        {
            var entries = new FileSystemEnumerable<(string Name, bool IsFolder)>(
                folder, (ref FileSystemEntry entry) => (entry.FileName.ToString(), entry.IsDirectory), OneLevel);
            foreach (var (name, isFolder) in entries)
            {
                (isFolder ? folders : files).Add(name);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return;
        }

        foreach (var name in folders)
        {
            var path = Path.Combine(folder, name);
            if (DevLeftoverRules.Classify(name, files) is { } kind)
            {
                // A leftover is measured, never searched: what is inside it is the leftover.
                if (Measure(path, cancellation) is { } bytes)
                {
                    var key = (folder, kind);
                    var (paths, total) = found.TryGetValue(key, out var soFar) ? soFar : ([], 0);
                    paths.Add(path);
                    found[key] = (paths, total + bytes);
                }
            }
            else if (depth < SearchDepth && !DevLeftoverRules.SkipWhenSearching(name))
            {
                Search(path, depth + 1, found, cancellation);
            }
        }
    }
}
