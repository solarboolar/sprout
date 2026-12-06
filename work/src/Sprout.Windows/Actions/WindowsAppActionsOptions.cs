using Sprout.Core.Actions;

namespace Sprout.Windows.Actions;

/// <summary>Timings and limits for <see cref="WindowsAppActions"/>. The defaults are what the app uses.</summary>
public sealed record WindowsAppActionsOptions
{
    /// <summary>How long an app gets to close after it was asked to.</summary>
    public TimeSpan QuitWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long to wait for processes to disappear after they were ended.</summary>
    public TimeSpan ForceQuitWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a restarted app gets to show up again.</summary>
    public TimeSpan RelaunchWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How often the waits above look again.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>A clean-up command still running after this long is stopped.</summary>
    public TimeSpan CleanupTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The only command lines a <see cref="RunCleanupCommandFix"/> may run. Anything else is
    /// refused. Defaults to <see cref="CleanupCommands.Known"/>.
    /// </summary>
    public IReadOnlyList<string> AllowedCleanupCommands { get; init; } =
        [.. CleanupCommands.Known.Select(static known => known.Command)];

    /// <summary>
    /// Which drive's Recycle Bin to empty, e.g. <c>C:\</c>. Null means the system drive: the
    /// one the disk sensor measures, so what gets deleted is what the offer showed.
    /// </summary>
    public string? RecycleBinRoot { get; init; }
}
