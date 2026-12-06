namespace Sprout.Core.Actions;

/// <summary>What the protection policy needs to know about a process.</summary>
/// <param name="Name">Process name without ".exe", e.g. "explorer".</param>
/// <param name="SessionId">0 means a service/system session.</param>
public sealed record ProcessInfo(
    int ProcessId,
    string Name,
    string? ExecutablePath,
    int SessionId,
    bool IsElevated,
    bool IsService);

public sealed record ProtectionDecision(bool IsProtected, string? Reason)
{
    public static readonly ProtectionDecision Allowed = new(false, null);

    public static ProtectionDecision Protected(string reason) => new(true, reason);
}

/// <summary>
/// Decides which processes Sprout must never offer to quit (CLAUDE.md, hard rule 2).
/// Enforced in Core so the UI and the actions layer can't disagree.
/// </summary>
public interface IProtectedProcessPolicy
{
    ProtectionDecision Check(ProcessInfo process);
}

/// <summary>Built-in protected names (lower case, no ".exe"). Users can add more via the never-quit list.</summary>
public static class ProtectedProcessDefaults
{
    public static readonly IReadOnlySet<string> System = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "system", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
        "svchost", "dwm", "sihost", "fontdrvhost", "ctfmon", "explorer", "memory compression",
        "secure system", "audiodg", "spoolsv", "taskhostw", "runtimebroker",
    };

    public static readonly IReadOnlySet<string> Terminals = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "windowsterminal", "wt", "openconsole", "conhost", "cmd", "powershell", "pwsh",
    };

    /// <summary>Sprout's own process names.</summary>
    public static readonly IReadOnlySet<string> Self = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "sprout", "sprout.probe", "sprout.mcp",
    };
}
