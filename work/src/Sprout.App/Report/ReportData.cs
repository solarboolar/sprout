using Sprout.Core.Actions;
using Sprout.Core.Report;
using Sprout.Core.Signals;

namespace Sprout.App.Report;

/// <summary>How much is in the Recycle Bin of the system drive.</summary>
internal sealed record BinSize(long Bytes, long Items);

/// <summary>A folder Sprout measured. Sizes only: no file is ever opened (CLAUDE.md, hard rule 3).</summary>
/// <param name="Bytes">Null when the folder is missing or couldn't be measured.</param>
internal sealed record MeasuredFolder(string Label, string Path, long? Bytes);

/// <summary>The "what takes up space" part of the report.</summary>
/// <param name="Bin">Null when Windows can't say.</param>
internal sealed record SpaceReport(BinSize? Bin, MeasuredFolder Downloads, MeasuredFolder Temp);

/// <summary>A developer tool's cache that exists on this PC, with its size.</summary>
internal sealed record CacheFinding(KnownCache Cache, string Folder, long Bytes);

/// <summary>Leftover folders of one kind inside one project (a project's bin and obj count as one).</summary>
/// <param name="ProjectFolder">The folder the leftovers sit in.</param>
/// <param name="Folders">The leftover folders themselves.</param>
internal sealed record ProjectLeftover(LeftoverKind Kind, string ProjectFolder, IReadOnlyList<string> Folders, long Bytes);

/// <summary>The "developer leftovers" part of the report.</summary>
/// <param name="ScanFolders">The folders the user chose to search. Nothing else is searched for project leftovers.</param>
/// <param name="CanChooseFolders">False in simulate mode, where the folders are made up.</param>
internal sealed record LeftoverReport(
    IReadOnlyList<CacheFinding> Caches,
    IReadOnlyList<ProjectLeftover> Projects,
    IReadOnlyList<string> ScanFolders,
    bool CanChooseFolders);

/// <summary>
/// Where the report gets everything that isn't the live reading: history, listening ports
/// and folder sizes. The real one reads this PC; simulate mode has a made-up one, so a
/// simulated report never shows (or touches) anything real.
/// </summary>
/// <remarks>
/// Every method may take a while and is called off the UI thread. Implementations cache
/// the slow ones (hard rule 4: heavy queries at most once a minute, in the background).
/// </remarks>
internal interface IReportData
{
    /// <summary>True when everything here is made up.</summary>
    bool IsSimulated { get; }

    /// <summary>The time the history is stamped with (a fake clock in simulate mode).</summary>
    DateTimeOffset Now { get; }

    /// <summary>The last seven days, worked out and ready to show.</summary>
    HistoryDigest History();

    IReadOnlyList<ListeningPort> Ports();

    /// <param name="fresh">Measure again even when a recent answer is at hand.</param>
    SpaceReport Space(bool fresh, CancellationToken cancellation);

    /// <param name="fresh">Measure again even when a recent answer is at hand.</param>
    LeftoverReport Leftovers(bool fresh, CancellationToken cancellation);

    /// <summary>
    /// A fix just ran. Whatever it may have changed (the Recycle Bin, a cache) is measured
    /// again on the next call instead of being answered from memory.
    /// </summary>
    void NoteFix(FixOffer fix);

    /// <summary>Remembers which folders to search for project leftovers. Does nothing in simulate mode.</summary>
    void SetScanFolders(IReadOnlyList<string> folders);
}
