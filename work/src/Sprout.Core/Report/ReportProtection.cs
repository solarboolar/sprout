using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Signals;

namespace Sprout.Core.Report;

/// <summary>
/// Decides which rows of the report get a Quit, Restart or Stop button (CLAUDE.md, hard
/// rule 2: protected processes are never offered for quitting).
/// </summary>
/// <remarks>
/// The report knows an app only by its executable, so this is the part of the protection
/// policy that can be decided from a name: Windows itself, terminals, Sprout, the user's
/// never-quit list, and programs Windows won't describe to a normal user. Whether a
/// process runs as administrator or as a service is checked by the actions layer, on fresh
/// facts, right before anything happens; a fix that gets that far is refused there.
/// </remarks>
public static class ReportProtection
{
    /// <summary>A session number that is not the services session, for a process whose session isn't known here.</summary>
    private const int SomeUserSession = 1;

    /// <summary>A process ID that is neither the idle process nor the kernel, for an app listed without one.</summary>
    private const int NoParticularProcess = -1;

    /// <summary>Whether quitting or restarting <paramref name="app"/> may be offered.</summary>
    public static ProtectionDecision ForApp(IProtectedProcessPolicy policy, AppId app) =>
        Check(policy, app, NoParticularProcess);

    /// <summary>Whether stopping the program behind <paramref name="listener"/> may be offered.</summary>
    public static ProtectionDecision ForListener(IProtectedProcessPolicy policy, ListeningPort listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        return listener.App is { } app
            ? Check(policy, app, listener.ProcessId)
            : ProtectionDecision.Protected("Windows won't say which program this is, so Sprout leaves it alone.");
    }

    private static ProtectionDecision Check(IProtectedProcessPolicy policy, AppId app, int processId)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var fileName = app.FileName;
        var name = fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && fileName.Length > 4
            ? fileName[..^4]
            : fileName;
        var hasFolder = app.ExecutablePath.AsSpan().IndexOfAny('\\', '/') >= 0;

        var decision = policy.Check(new ProcessInfo(
            processId,
            name,
            hasFolder ? app.ExecutablePath : null,
            SomeUserSession,
            IsElevated: false,
            IsService: false));
        if (decision.IsProtected)
        {
            return decision;
        }

        // The sensors fall back to the bare file name when Windows hides a program's path
        // from a normal user. Those are services and programs running as administrator.
        return hasFolder
            ? ProtectionDecision.Allowed
            : ProtectionDecision.Protected($"Windows keeps {name}'s details from Sprout, as it does for system and administrator programs. Sprout leaves it alone.");
    }
}
