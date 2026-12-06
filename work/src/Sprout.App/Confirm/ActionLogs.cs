using Sprout.Core;
using Sprout.Core.Actions;
using Sprout.Core.History;
using Sprout.Storage;

namespace Sprout.App.Confirm;

/// <summary>
/// Writes every fix that ran, with its outcome, into Sprout's history database
/// (PLAN.md, Part 4: "log every action"). The report will read it back from there.
/// </summary>
/// <remarks>
/// Fixes are rare, so the database is opened for each entry and closed again: Sprout
/// doesn't keep SQLite awake just in case. A failure to write never disturbs the fix.
/// </remarks>
internal sealed class HistoryActionLog(string? databasePath = null) : IActionLog
{
    private readonly string _databasePath = databasePath ?? SproutPaths.HistoryDatabase;
    private readonly Lock _gate = new();

    public void Record(FixOffer fix, ActionResult result, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(fix);
        ArgumentNullException.ThrowIfNull(result);
        try
        {
            lock (_gate)
            {
                using var store = new SqliteHistoryStore(_databasePath);
                store.LogAction(new ActionLogEntry(at, fix.Id, fix.Title, result.Outcome, result.Message));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Write("A fix could not be written to the history", e);
        }
    }
}

/// <summary>
/// Simulate mode: the culprits are made up, so their fixes are only pretended. The whole
/// confirm flow can be tried without anything on this PC changing.
/// </summary>
internal sealed class SimulatedAppActions : IAppActions
{
    public const string Note = "Simulated: nothing on this PC was changed.";

    private static readonly TimeSpan Pretend = TimeSpan.FromMilliseconds(600);

    public async Task<ActionResult> ExecuteAsync(FixOffer fix, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fix);
        await Task.Delay(Pretend, cancellationToken);
        return new ActionResult(ActionOutcome.Done, $"{fix.Title}: done. {Note}");
    }
}
