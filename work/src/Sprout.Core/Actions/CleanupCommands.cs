namespace Sprout.Core.Actions;

/// <summary>A developer cache clean-up command Sprout knows about.</summary>
/// <param name="Name">Short name for the cache, e.g. "npm cache".</param>
/// <param name="Command">The exact command line. It is shown to the user before it runs.</param>
/// <param name="Clears">What running it removes, in plain words.</param>
public sealed record CleanupCommand(string Name, string Command, string Clears)
{
    /// <summary>The fix to offer for this command.</summary>
    public RunCleanupCommandFix ToFix(long? estimatedBytes = null) => new(Name, Command, estimatedBytes);
}

/// <summary>
/// The clean-up commands Sprout is willing to run. Each one asks a tool to clear its own
/// cache; Sprout never deletes folders itself (PLAN.md, Part 4). The actions layer refuses
/// any command that isn't on its allowed list, so a stray or tampered command string can't
/// be run through a fix.
/// </summary>
public static class CleanupCommands
{
    public static readonly IReadOnlyList<CleanupCommand> Known =
    [
        new("npm cache", "npm cache clean --force", "Packages npm downloaded earlier. npm downloads them again when needed."),
        new("pnpm store", "pnpm store prune", "Packages in the pnpm store that no project uses any more."),
        new("Yarn cache", "yarn cache clean", "Packages Yarn downloaded earlier."),
        new("NuGet caches", "dotnet nuget locals all --clear", "NuGet's downloaded packages and temporary files. The next restore downloads them again."),
        new("pip cache", "pip cache purge", "Packages pip downloaded earlier."),
        new("Go build cache", "go clean -cache", "Compiled Go build results. The next build takes longer."),
        new("Docker leftovers", "docker system prune --force", "Stopped containers, unused networks, dangling images and build cache."),
    ];

    /// <summary>True when <paramref name="command"/> is one of <see cref="Known"/>, ignoring case and extra spaces.</summary>
    public static bool IsKnown(string? command) => IsAllowed(command, Known.Select(static known => known.Command));

    /// <summary>True when <paramref name="command"/> matches one of <paramref name="allowed"/>, ignoring case and extra spaces.</summary>
    public static bool IsAllowed(string? command, IEnumerable<string> allowed)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        // A line break could smuggle a second command past the comparison below.
        if (string.IsNullOrWhiteSpace(command) || command.Any(char.IsControl))
        {
            return false;
        }

        var normalized = Normalize(command);
        foreach (var candidate in allowed)
        {
            if (string.Equals(Normalize(candidate), normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string command) =>
        string.Join(' ', command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
