using Sprout.Core.Settings;

namespace Sprout.Core.Actions;

/// <summary>
/// The real protection policy (CLAUDE.md, hard rule 2). A process is protected when it is:
/// part of Windows, in the services session or a service, a terminal or shell, Sprout itself,
/// running as administrator while Sprout is not, or on the user's never-quit list.
/// </summary>
/// <remarks>
/// Pure logic: the caller supplies the facts in <see cref="ProcessInfo"/>. The Windows layer
/// reads those facts and must treat anything it can't inspect as elevated.
/// Rules are checked from the most to the least fundamental, so the reason shown is the
/// strongest one ("part of Windows" rather than "on your never-quit list").
/// </remarks>
public sealed class ProtectedProcessPolicy : IProtectedProcessPolicy
{
    /// <summary>
    /// Windows shell and host processes beyond <see cref="ProtectedProcessDefaults.System"/>.
    /// Ending one takes other apps' windows, the Start menu or the sign-in screen with it.
    /// </summary>
    public static readonly IReadOnlySet<string> MoreSystem = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "system idle process", "idle", "lsaiso", "userinit", "logonui", "lockapp", "dllhost",
        "applicationframehost", "startmenuexperiencehost", "shellexperiencehost", "shellhost",
        "searchhost", "textinputhost", "wmiprvse", "wudfhost", "dashost", "securityhealthservice",
        "msmpeng", "nissrv", "mpdefendercoreservice", "vmmem", "vmmemwsl",
    };

    /// <summary>
    /// Shells beyond <see cref="ProtectedProcessDefaults.Terminals"/>. Closing a shell ends
    /// whatever is running inside it, exactly like closing the terminal window.
    /// </summary>
    public static readonly IReadOnlySet<string> MoreTerminals = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "bash", "sh", "zsh", "fish", "nu", "mintty", "wsl", "wslhost",
    };

    private readonly HashSet<string> _neverQuitNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _neverQuitPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _sproutIsElevated;
    private readonly int? _ownProcessId;

    /// <param name="neverQuit">
    /// The user's never-quit list: executable names ("code.exe" or "code") or full paths.
    /// </param>
    /// <param name="sproutIsElevated">
    /// Whether Sprout itself runs as administrator. It normally doesn't (hard rule 5), and
    /// then every elevated process is protected.
    /// </param>
    /// <param name="ownProcessId">Sprout's own process ID, protected whatever its name is.</param>
    public ProtectedProcessPolicy(IEnumerable<string>? neverQuit = null, bool sproutIsElevated = false, int? ownProcessId = null)
    {
        _sproutIsElevated = sproutIsElevated;
        _ownProcessId = ownProcessId;

        foreach (var raw in neverQuit ?? [])
        {
            var entry = raw?.Trim().Trim('"').Trim();
            if (string.IsNullOrEmpty(entry))
            {
                continue;
            }

            if (IsPath(entry))
            {
                _neverQuitPaths.Add(NormalizePath(entry));
            }
            else
            {
                _neverQuitNames.Add(StripExe(entry));
            }
        }
    }

    /// <summary>Builds the policy from the user's settings (<see cref="SproutSettings.NeverQuit"/>).</summary>
    public static ProtectedProcessPolicy FromSettings(SproutSettings settings, bool sproutIsElevated = false, int? ownProcessId = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new ProtectedProcessPolicy(settings.NeverQuit, sproutIsElevated, ownProcessId);
    }

    public ProtectionDecision Check(ProcessInfo process)
    {
        ArgumentNullException.ThrowIfNull(process);

        var name = NameOf(process);
        var shown = name.Length > 0 ? name : $"Process {process.ProcessId}";

        // PID 0 is the idle "process" and PID 4 is the Windows kernel.
        if (process.ProcessId is 0 or 4)
        {
            return ProtectionDecision.Protected($"{shown} is Windows itself.");
        }

        if (process.ProcessId == _ownProcessId || ProtectedProcessDefaults.Self.Contains(name))
        {
            return ProtectionDecision.Protected("That's Sprout itself. Use Quit in Sprout's own menu instead.");
        }

        if (ProtectedProcessDefaults.System.Contains(name) || MoreSystem.Contains(name))
        {
            return ProtectionDecision.Protected($"{shown} is part of Windows. Closing it could freeze or sign out the PC.");
        }

        if (process.SessionId == 0 || process.IsService)
        {
            return ProtectionDecision.Protected($"{shown} runs as a Windows service. Sprout never touches services.");
        }

        if (ProtectedProcessDefaults.Terminals.Contains(name) || MoreTerminals.Contains(name))
        {
            return ProtectionDecision.Protected($"{shown} is a terminal. Closing it would end whatever is running inside it.");
        }

        if (process.IsElevated && !_sproutIsElevated)
        {
            return ProtectionDecision.Protected($"{shown} runs as administrator and Sprout doesn't, so Sprout leaves it alone.");
        }

        if (_neverQuitNames.Contains(name) ||
            (process.ExecutablePath is { Length: > 0 } path && _neverQuitPaths.Contains(NormalizePath(path))))
        {
            return ProtectionDecision.Protected($"{shown} is on your never-quit list.");
        }

        return ProtectionDecision.Allowed;
    }

    /// <summary>The process name without ".exe", taken from the path when the name is missing.</summary>
    private static string NameOf(ProcessInfo process)
    {
        var name = process.Name?.Trim() ?? string.Empty;
        if (name.Length == 0 && process.ExecutablePath is { Length: > 0 } path)
        {
            name = FileNameOf(path);
        }

        return StripExe(name);
    }

    private static bool IsPath(string entry) => entry.Contains('\\') || entry.Contains('/');

    private static string NormalizePath(string path) => path.Trim().Replace('/', '\\');

    private static string FileNameOf(string path)
    {
        var cut = path.LastIndexOfAny(['\\', '/']);
        return cut >= 0 ? path[(cut + 1)..] : path;
    }

    private static string StripExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.Length > 4 ? name[..^4] : name;
}

public static class ProtectedProcessPolicyExtensions
{
    /// <summary>
    /// Checks every process of an app. One protected process protects the whole app: Sprout
    /// never acts on part of an app it may not act on fully.
    /// </summary>
    /// <returns>The first protected decision, or <see cref="ProtectionDecision.Allowed"/>.</returns>
    public static ProtectionDecision CheckAll(this IProtectedProcessPolicy policy, IEnumerable<ProcessInfo> processes)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(processes);

        foreach (var process in processes)
        {
            var decision = policy.Check(process);
            if (decision.IsProtected)
            {
                return decision;
            }
        }

        return ProtectionDecision.Allowed;
    }
}
