using Sprout.Core.Actions;

namespace Sprout.Core.Report;

/// <summary>A kind of folder a developer tool leaves inside a project and can make again.</summary>
public enum LeftoverKind
{
    /// <summary><c>node_modules</c>: packages a JavaScript project downloaded.</summary>
    NodeModules,

    /// <summary><c>bin</c> and <c>obj</c> next to a .NET project, or <c>target</c> next to a Rust one.</summary>
    BuildOutput,

    /// <summary><c>.venv</c> or <c>venv</c>: a Python project's own copy of Python and its packages.</summary>
    PythonEnvironment,
}

/// <summary>Where a known cache's path starts.</summary>
public enum CacheHome
{
    /// <summary>The user's profile folder (<c>%UserProfile%</c>).</summary>
    UserProfile,

    /// <summary><c>%LocalAppData%</c>.</summary>
    LocalAppData,
}

/// <summary>A cache a developer tool keeps for the whole PC, and the tool's own command for clearing it.</summary>
/// <param name="RelativePath">The folder, relative to <paramref name="Home"/>.</param>
/// <param name="CleanupName">The <see cref="CleanupCommand.Name"/> that clears it, or null when Sprout knows no command.</param>
/// <param name="SizeIsWhatCleaningFrees">
/// False when the command frees space <i>inside</i> the folder's files without shrinking them
/// (a virtual disk), so the folder's size must not be promised as the saving.
/// </param>
public sealed record KnownCache(
    string Name,
    CacheHome Home,
    string RelativePath,
    string? CleanupName,
    bool SizeIsWhatCleaningFrees = true)
{
    /// <summary>The command that clears this cache, or null. Always one of <see cref="CleanupCommands.Known"/>.</summary>
    public CleanupCommand? Cleanup =>
        CleanupName is null ? null : CleanupCommands.Known.FirstOrDefault(command => command.Name == CleanupName);
}

/// <summary>
/// What counts as a developer leftover. Names only: Sprout measures these folders and shows
/// the tool's own clean-up command, and never deletes a folder itself (PLAN.md, Part 4).
/// </summary>
public static class DevLeftoverRules
{
    /// <summary>The caches Sprout looks for. A cache whose folder doesn't exist is simply not listed.</summary>
    public static readonly IReadOnlyList<KnownCache> KnownCaches =
    [
        new("npm cache", CacheHome.LocalAppData, "npm-cache", "npm cache"),
        new("pnpm store", CacheHome.LocalAppData, @"pnpm\store", "pnpm store"),
        new("Yarn cache", CacheHome.LocalAppData, @"Yarn\Cache", "Yarn cache"),
        new("NuGet packages", CacheHome.UserProfile, @".nuget\packages", "NuGet caches"),
        new("pip cache", CacheHome.LocalAppData, @"pip\Cache", "pip cache"),
        new("Go build cache", CacheHome.LocalAppData, "go-build", "Go build cache"),
        new("Gradle caches", CacheHome.UserProfile, @".gradle\caches", null),
        new("Docker disk image", CacheHome.LocalAppData, @"Docker\wsl", "Docker leftovers", SizeIsWhatCleaningFrees: false),
    ];

    private static readonly string[] DotNetProjects = [".csproj", ".fsproj", ".vbproj"];

    /// <summary>
    /// The kind of leftover a folder is, or null when it is an ordinary folder.
    /// </summary>
    /// <param name="folderName">The folder's own name, e.g. "node_modules".</param>
    /// <param name="filesBesideIt">Names of the files in the same parent folder. They tell a
    /// project's <c>bin</c> from any other folder that happens to be called "bin".</param>
    public static LeftoverKind? Classify(string folderName, IEnumerable<string> filesBesideIt)
    {
        ArgumentNullException.ThrowIfNull(folderName);
        ArgumentNullException.ThrowIfNull(filesBesideIt);

        if (Is(folderName, "node_modules"))
        {
            return LeftoverKind.NodeModules;
        }

        if (Is(folderName, ".venv") || Is(folderName, "venv"))
        {
            return LeftoverKind.PythonEnvironment;
        }

        if (Is(folderName, "bin") || Is(folderName, "obj"))
        {
            return filesBesideIt.Any(file => DotNetProjects.Any(extension => file.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
                ? LeftoverKind.BuildOutput
                : null;
        }

        if (Is(folderName, "target"))
        {
            return filesBesideIt.Any(file => Is(file, "Cargo.toml")) ? LeftoverKind.BuildOutput : null;
        }

        return null;
    }

    /// <summary>
    /// Folders not worth walking into while looking for leftovers: version-control stores and
    /// Windows' own folders hold many files and never a project.
    /// </summary>
    public static bool SkipWhenSearching(string folderName)
    {
        ArgumentNullException.ThrowIfNull(folderName);
        return Is(folderName, ".git") || Is(folderName, ".hg") || Is(folderName, ".svn")
            || Is(folderName, "$RECYCLE.BIN") || Is(folderName, "System Volume Information");
    }

    public static string Label(LeftoverKind kind) => kind switch
    {
        LeftoverKind.NodeModules => "node_modules",
        LeftoverKind.BuildOutput => "Build output",
        LeftoverKind.PythonEnvironment => "Python environment",
        _ => kind.ToString(),
    };

    /// <summary>What removing it costs, in one line. Sprout only says so; removing is up to the user.</summary>
    public static string HowItComesBack(LeftoverKind kind) => kind switch
    {
        LeftoverKind.NodeModules => "\"npm install\" in the project brings it back.",
        LeftoverKind.BuildOutput => "The next build makes it again.",
        LeftoverKind.PythonEnvironment => "It has to be created again and its packages reinstalled.",
        _ => string.Empty,
    };

    private static bool Is(string name, string expected) => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);
}
