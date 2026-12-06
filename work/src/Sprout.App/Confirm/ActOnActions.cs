using Sprout.Core.Actions;
using Sprout.Core.Apps;

namespace Sprout.App.Confirm;

/// <summary>
/// Simulate mode with <c>--act-on</c>: fixes aimed at the named test program really run, so
/// the whole flow can be tried end to end. Every other fix is only pretended. A simulated
/// screen shows made-up servers, a made-up Recycle Bin and made-up caches, and a yes to one
/// of those must never reach the real ones.
/// </summary>
internal sealed class ActOnActions(AppId target, IAppActions real, IAppActions pretend) : IAppActions
{
    public Task<ActionResult> ExecuteAsync(FixOffer fix, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fix);
        return (IsForTarget(fix) ? real : pretend).ExecuteAsync(fix, cancellationToken);
    }

    /// <summary>True for quitting, force quitting or restarting the test program, and for opening a settings page (which changes nothing).</summary>
    internal bool IsForTarget(FixOffer fix) => fix switch
    {
        QuitAppFix quit => quit.App == target,
        ForceQuitAppFix force => force.App == target,
        RestartAppFix restart => restart.App == target,
        OpenEnergySaverFix => true,
        _ => false,
    };
}
