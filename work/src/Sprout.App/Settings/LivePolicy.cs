using Sprout.Core.Actions;

namespace Sprout.App.Settings;

/// <summary>
/// The protection policy everything in the app asks, with the never-quit list as it is
/// right now. The actions, the report and the confirm flow each hold on to "the policy" for
/// as long as Sprout runs; this lets a change in Settings reach all of them at once, without
/// a restart and without any of them knowing that settings exist.
/// </summary>
/// <remarks>
/// It only ever passes the question on. The built-in protections (system processes,
/// terminals, Sprout itself, elevated processes) live in the policy it wraps, and every
/// replacement is built the same way, so swapping can add to the never-quit list or take
/// from it but never loosens CLAUDE.md's hard rule 2.
/// </remarks>
internal sealed class LivePolicy : IProtectedProcessPolicy
{
    private volatile IProtectedProcessPolicy _current;

    public LivePolicy(IProtectedProcessPolicy current)
    {
        ArgumentNullException.ThrowIfNull(current);
        _current = current;
    }

    /// <summary>Safe to call from any thread.</summary>
    public void Use(IProtectedProcessPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        _current = policy;
    }

    public ProtectionDecision Check(ProcessInfo process) => _current.Check(process);
}
