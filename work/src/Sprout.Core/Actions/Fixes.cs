using Sprout.Core.Apps;

namespace Sprout.Core.Actions;

public enum FixRisk
{
    /// <summary>Nothing can be lost (e.g. opening a settings page).</summary>
    Safe,

    /// <summary>The app is asked to close normally; it may prompt about or lose unsaved work.</summary>
    MayLoseUnsavedWork,

    /// <summary>Data is removed or a process is killed (empty Recycle Bin, force quit, cleanup command).</summary>
    Destructive,
}

/// <summary>
/// A fix Sprout can offer. Offering is free; executing always goes through the single
/// confirm flow first (CLAUDE.md, hard rule 1).
/// </summary>
public abstract record FixOffer(string Title, string Description, FixRisk Risk)
{
    /// <summary>Stable id, also used by notification buttons ("fix:&lt;Id&gt;").</summary>
    public abstract string Id { get; }
}

/// <summary>Ask the app's windows to close normally, then wait.</summary>
public sealed record QuitAppFix(AppId App, string DisplayName)
    : FixOffer($"Quit {DisplayName}", $"Ask {DisplayName} to close normally.", FixRisk.MayLoseUnsavedWork)
{
    public override string Id => $"quit|{App.ExecutablePath}";
}

/// <summary>Kill the app's processes. Only offered after a normal quit didn't work.</summary>
public sealed record ForceQuitAppFix(AppId App, string DisplayName)
    : FixOffer($"Force quit {DisplayName}", $"End {DisplayName} immediately. Unsaved work will be lost.", FixRisk.Destructive)
{
    public override string Id => $"forcequit|{App.ExecutablePath}";
}

/// <summary>Quit normally, then relaunch with the same command line (packaged apps via their AUMID).</summary>
public sealed record RestartAppFix(AppId App, string DisplayName)
    : FixOffer($"Restart {DisplayName}", $"Close {DisplayName} normally and open it again.", FixRisk.MayLoseUnsavedWork)
{
    public override string Id => $"restart|{App.ExecutablePath}";
}

public sealed record EmptyRecycleBinFix(long Bytes, long Items)
    : FixOffer("Empty the Recycle Bin", $"Permanently delete {Items} item(s) in the Recycle Bin.", FixRisk.Destructive)
{
    public override string Id => "emptybin";
}

/// <summary>Stop a local server listening on a port.</summary>
public sealed record StopServerFix(int Port, int ProcessId, string DisplayName)
    : FixOffer($"Stop {DisplayName} on port {Port}", $"Stop {DisplayName}, which is listening on port {Port}.", FixRisk.Destructive)
{
    public override string Id => $"stopserver|{Port}|{ProcessId}";
}

/// <summary>Apps can't toggle energy saver; this opens the Windows settings page for it.</summary>
public sealed record OpenEnergySaverFix()
    : FixOffer("Open energy saver settings", "Open the Windows page where energy saver can be turned on.", FixRisk.Safe)
{
    public override string Id => "energysaver";
}

/// <summary>A developer cache clean-up command. Shown with Copy; run only after a second confirm.</summary>
public sealed record RunCleanupCommandFix(string Name, string Command, long? EstimatedBytes)
    : FixOffer($"Clean {Name}", $"Run: {Command}", FixRisk.Destructive)
{
    public override string Id => $"cleanup|{Name}";
}
