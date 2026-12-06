using System.Globalization;
using System.IO;
using Sprout.Core.Actions;
using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Signals;

namespace Sprout.App.Report;

internal enum ReportPeriod
{
    Today,
    Week,
}

/// <summary>One coloured stretch of a day's strip.</summary>
/// <param name="From">Where it starts, as a share of the day (0 = midnight, 1 = the next midnight).</param>
/// <param name="Tip">Shown when the mouse rests on it: the mood, from when to when, and how long.</param>
internal sealed record TimelineSegment(double From, double To, Mood Mood, string Tip);

/// <summary>One day of the timeline.</summary>
/// <param name="Note">The day in words, so the strip never depends on colour alone.</param>
/// <param name="NowAt">Today only: how far through the day it is. The strip marks it.</param>
internal sealed record TimelineDayState(string Label, IReadOnlyList<TimelineSegment> Segments, string Note, double? NowAt)
{
    /// <summary>What a screen reader says for the whole row.</summary>
    public string AccessibleName => $"{Label}: {Note}";
}

/// <summary>One entry of the legend: a mood (or "not recorded") and its time in the period shown.</summary>
/// <param name="Mood">Null for time nothing was recorded.</param>
internal sealed record LegendEntry(Mood? Mood, string Label, string Time)
{
    public bool IsMood => Mood is not null;
}

internal sealed record TimelineState(IReadOnlyList<TimelineDayState> Days, IReadOnlyList<LegendEntry> Legend, string Summary, bool HasHistory);

/// <summary>An app that was behind problems, with the share of the worst offender's time for its bar.</summary>
internal sealed record TroubleRowState(string Name, string Time, string Detail, double Share);

internal sealed record TroubleState(IReadOnlyList<TroubleRowState> Rows, string? Footnote, string EmptyText);

/// <summary>A row that may offer one fix. Offering is free; pressing the button only ever opens the confirm dialog.</summary>
/// <param name="Fix">Null when there is nothing to offer, or the program is protected.</param>
/// <param name="FixLabel">Short button text ending in "…": it asks first.</param>
/// <param name="LeftAlone">Why no fix is offered for a protected program, or null.</param>
/// <param name="Folder">A folder the row can open in File Explorer, or null.</param>
internal sealed record ReportRowState(
    string Name,
    string Value,
    string Detail,
    FixOffer? Fix = null,
    string? FixLabel = null,
    string? LeftAlone = null,
    string? Folder = null)
{
    public bool HasFix => Fix is not null;

    public bool IsLeftAlone => LeftAlone is not null;

    public bool HasFolder => Folder is not null;

    public bool HasValue => Value.Length > 0;

    /// <summary>The fix's full name for a screen reader, e.g. "Restart ChatApp".</summary>
    public string? FixName => ReportStates.SpokenName(Fix?.Title);

    /// <summary>What "Open folder" is called for a screen reader: which folder.</summary>
    public string OpenFolderName => ReportStates.SpokenName("Open the folder of " + Name)!;
}

internal sealed record PortsState(IReadOnlyList<ReportRowState> Rows, string? ProtectedNote);

internal sealed record LeftoversState(
    IReadOnlyList<ReportRowState> Caches,
    IReadOnlyList<ReportRowState> Projects,
    IReadOnlyList<string> ScanFolders,
    bool CanChooseFolders,
    string FoldersNote);

internal sealed record ActionRowState(string When, string Title, string Outcome, string Message, bool Good);

/// <summary>
/// The report's sections, worked out from data. Pure: no windows, no clock, no files, so
/// every line of the report can be tested without showing anything.
/// </summary>
internal static class ReportStates
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // ---- timeline -----------------------------------------------------------------------

    public static TimelineState Timeline(HistoryDigest digest, ReportPeriod period)
    {
        // Today is on top: it is what people look for first.
        var shown = period == ReportPeriod.Today ? [digest.Today] : digest.Days.Reverse().ToArray();
        var days = shown.Select(day => Day(day, digest)).ToArray();

        var totals = MoodTimeline.Totals(shown);
        var watched = shown.Aggregate(TimeSpan.Zero, (sum, day) => sum + day.Watched);
        var legend = new List<LegendEntry>();
        foreach (var mood in Enum.GetValues<Mood>())
        {
            if (totals.TryGetValue(mood, out var time) || mood == Mood.Thriving)
            {
                legend.Add(new LegendEntry(mood, ReportText.Label(mood), ReportText.Span(time)));
            }
        }

        // What had passed of these days but was not recorded: asleep, switched off, or Sprout not running.
        var passed = shown.Aggregate(TimeSpan.Zero, (sum, day) => sum + ((digest.Now < day.End ? digest.Now : day.End) - day.Start));
        if (passed - watched >= TimeSpan.FromMinutes(1))
        {
            legend.Add(new LegendEntry(null, "Not recorded", ReportText.Span(passed - watched)));
        }

        var when = period == ReportPeriod.Today ? "today" : "in the last 7 days";
        var trouble = watched - totals.GetValueOrDefault(Mood.Thriving);
        var summary = watched < TimeSpan.FromMinutes(1)
            ? $"Nothing recorded {when} yet. Sprout notes how this PC is doing once a minute while it runs."
            : trouble < TimeSpan.FromMinutes(1)
                ? $"Thriving for all {ReportText.Span(watched)} recorded {when}."
                : $"Something was wrong for {ReportText.Span(trouble)} of the {ReportText.Span(watched)} recorded {when}.";

        return new TimelineState(days, legend, summary, watched >= TimeSpan.FromMinutes(1));
    }

    private static TimelineDayState Day(DayTimeline day, HistoryDigest digest)
    {
        var length = (day.End - day.Start).TotalMinutes;
        var segments = day.Runs
            .Select(run => new TimelineSegment(
                (run.Start - day.Start).TotalMinutes / length,
                (run.End - day.Start).TotalMinutes / length,
                run.Mood,
                $"{ReportText.Label(run.Mood)} · {Clock(run.Start)} to {Clock(run.End)} · {ReportText.Span(run.Duration)}"))
            .ToArray();

        var today = ReferenceEquals(day, digest.Today);
        var trouble = day.Watched - day.TimeIn(Mood.Thriving);
        var note = day.Watched < TimeSpan.FromMinutes(1) ? "Not recorded"
            : trouble < TimeSpan.FromMinutes(1) ? "All fine"
            : string.Join(", ", Enum.GetValues<Mood>()
                .Where(mood => mood != Mood.Thriving && day.TimeIn(mood) >= TimeSpan.FromMinutes(1))
                .OrderByDescending(day.TimeIn)
                .Select(mood => $"{ReportText.Label(mood)} {ReportText.Span(day.TimeIn(mood))}"));

        return new TimelineDayState(
            DayLabel(day.Day, digest.Today.Day),
            segments,
            note,
            today ? Math.Clamp((digest.Now - day.Start).TotalMinutes / length, 0, 1) : null);
    }

    // ---- who caused trouble -------------------------------------------------------------

    public static TroubleState Trouble(HistoryDigest digest, ReportPeriod period)
    {
        var report = period == ReportPeriod.Today ? digest.TroubleToday : digest.TroubleWeek;
        var when = period == ReportPeriod.Today ? "today" : "this week";
        var worst = report.Apps.Count > 0 ? report.Apps[0].Total.TotalMinutes : 0;

        var rows = report.Apps
            .Select(maker => new TroubleRowState(
                maker.DisplayName,
                ReportText.Span(maker.Total),
                "Behind " + string.Join(" and ", maker.ByMood
                    .OrderByDescending(pair => pair.Value)
                    .Select(pair => $"{ReportText.Span(pair.Value)} of {ReportText.Label(pair.Key)}")),
                worst > 0 ? 100 * maker.Total.TotalMinutes / worst : 0))
            .ToArray();

        var footnote = report.NoOneToBlame >= TimeSpan.FromMinutes(1)
            ? $"{ReportText.Span(report.NoOneToBlame)} of trouble {when} had no app behind it: a full drive, or nothing that stood out."
            : null;

        var empty = report.ProblemTime < TimeSpan.FromMinutes(1)
            ? $"No trouble {when}, so nobody to name."
            : $"No single app stood out {when}.";
        return new TroubleState(rows, footnote, empty);
    }

    // ---- growing apps -------------------------------------------------------------------

    public static IReadOnlyList<ReportRowState> Leaks(HistoryDigest digest, IProtectedProcessPolicy policy) =>
        [.. digest.Leaks.Select(leak =>
        {
            var name = NameOr(leak.DisplayName, leak.App.FileName);
            var protection = ReportProtection.ForApp(policy, leak.App);
            return new ReportRowState(
                name,
                ReportText.Bytes(leak.ToBytes),
                $"Grew from {ReportText.Bytes(leak.FromBytes)} over {ReportText.Span(leak.Over)}, about {leak.MegabytesPerHour.ToString("0", Invariant)} MB an hour. Restarting it gives the memory back.",
                protection.IsProtected ? null : new RestartAppFix(leak.App, name),
                protection.IsProtected ? null : "Restart…",
                protection.Reason);
        })];

    // ---- local servers ------------------------------------------------------------------

    public static PortsState Ports(IReadOnlyList<ListeningPort> listeners, IProtectedProcessPolicy policy)
    {
        var rows = new List<ReportRowState>();
        var leftAlone = new SortedSet<int>();

        // A server usually listens on IPv4 and IPv6 at once: that is one row, not two.
        foreach (var group in listeners.GroupBy(listener => (listener.Port, listener.ProcessId)).OrderBy(group => group.Key.Port))
        {
            var first = group.First();
            if (ReportProtection.ForListener(policy, first).IsProtected)
            {
                leftAlone.Add(first.Port);
                continue;
            }

            var name = NameOr(first.DisplayName, first.App?.FileName ?? $"Process {first.ProcessId}");
            var reach = group.All(listener => IsLoopback(listener.LocalAddress))
                ? "Only this PC can reach it."
                : "Other devices on the network can reach it.";
            rows.Add(new ReportRowState(
                name,
                "Port " + first.Port.ToString(Invariant),
                reach,
                new StopServerFix(first.Port, first.ProcessId, name),
                "Stop…"));
        }

        var note = leftAlone.Count switch
        {
            0 => null,
            1 => $"Not listed: 1 port that belongs to Windows or a protected program ({leftAlone.Min.ToString(Invariant)}).",
            _ => $"Not listed: {leftAlone.Count.ToString(Invariant)} ports that belong to Windows or protected programs "
                + $"({string.Join(", ", leftAlone.Take(6).Select(port => port.ToString(Invariant)))}{(leftAlone.Count > 6 ? ", …" : string.Empty)}).",
        };

        return new PortsState(rows, note);
    }

    // ---- space --------------------------------------------------------------------------

    public static IReadOnlyList<ReportRowState> Space(SpaceReport space)
    {
        var bin = space.Bin is { } size
            ? new ReportRowState(
                "Recycle Bin",
                ReportText.Bytes(size.Bytes),
                size.Items == 0 ? "Empty." : $"{size.Items.ToString("N0", Invariant)} deleted {(size.Items == 1 ? "item" : "items")} on the system drive, still taking up space.",
                size.Items > 0 ? new EmptyRecycleBinFix(size.Bytes, size.Items) : null,
                size.Items > 0 ? "Empty…" : null)
            : new ReportRowState("Recycle Bin", "–", "Windows didn't say how full it is.");

        return
        [
            bin,
            Folder(space.Downloads, "Sprout only measures it. What stays is yours to decide."),
            Folder(space.Temp, "Files apps left behind. Windows can clear them: Settings, System, Storage."),
        ];
    }

    private static ReportRowState Folder(MeasuredFolder folder, string detail) => folder.Bytes is { } bytes
        ? new ReportRowState(folder.Label, ReportText.Bytes(bytes), detail, Folder: folder.Path)
        : new ReportRowState(folder.Label, "–", "Couldn't be measured.");

    // ---- developer leftovers ------------------------------------------------------------

    public static LeftoversState Leftovers(LeftoverReport report)
    {
        var caches = report.Caches
            .OrderByDescending(finding => finding.Bytes)
            .Select(finding =>
            {
                var cleanup = finding.Cache.Cleanup;
                var detail = cleanup?.Clears ?? "Sprout knows no clean-up command for this one.";
                if (cleanup is not null && !finding.Cache.SizeIsWhatCleaningFrees)
                {
                    detail += " Cleaning frees space inside the image; the file itself may stay this big.";
                }

                return new ReportRowState(
                    finding.Cache.Name,
                    ReportText.Bytes(finding.Bytes),
                    detail,
                    cleanup?.ToFix(finding.Cache.SizeIsWhatCleaningFrees ? finding.Bytes : null),
                    cleanup is null ? null : "Clean…",
                    Folder: finding.Folder);
            })
            .ToArray();

        var projects = report.Projects
            .OrderByDescending(leftover => leftover.Bytes)
            .Select(leftover => new ReportRowState(
                $"{Path.GetFileName(leftover.ProjectFolder.TrimEnd('\\', '/'))} · {DevLeftoverRules.Label(leftover.Kind)}",
                ReportText.Bytes(leftover.Bytes),
                $"{leftover.ProjectFolder}. {DevLeftoverRules.HowItComesBack(leftover.Kind)}",
                Folder: leftover.ProjectFolder))
            .ToArray();

        var note = report.ScanFolders.Count == 0
            ? "Add a folder (where your code lives, say) and Sprout lists the node_modules, build output and Python environments inside it."
            : projects.Length == 0
                ? "Nothing sizeable found in the folders below."
                : "Sprout never deletes folders. Open one to remove it yourself.";
        if (!report.CanChooseFolders)
        {
            note = "Made-up folders: simulate mode never looks at this PC's files.";
        }

        return new LeftoversState(caches, projects, report.ScanFolders, report.CanChooseFolders, note);
    }

    // ---- fixes that ran -----------------------------------------------------------------

    public static IReadOnlyList<ActionRowState> Actions(HistoryDigest digest) =>
        [.. digest.Actions.Select(action => new ActionRowState(
            $"{DayLabel(DateOnly.FromDateTime(action.At.DateTime), DateOnly.FromDateTime(digest.Now.ToOffset(action.At.Offset).DateTime))} {Clock(action.At)}",
            action.Title,
            action.Outcome switch
            {
                ActionOutcome.Done => "Done",
                ActionOutcome.ClosedToTray => "Still running in the background",
                ActionOutcome.StillRunning => "Still open",
                ActionOutcome.Refused => "Left alone",
                _ => "Didn't work",
            },
            action.Message,
            action.Outcome == ActionOutcome.Done))];

    // ---- wording ------------------------------------------------------------------------

    /// <summary>"Today", "Yesterday", "Sat 5 Dec".</summary>
    public static string DayLabel(DateOnly day, DateOnly today) =>
        day == today ? "Today"
        : day == today.AddDays(-1) ? "Yesterday"
        : day.ToString("ddd d MMM", Invariant);

    /// <summary>"16:20": the 24-hour clock reads the same everywhere.</summary>
    public static string Clock(DateTimeOffset at) => at.ToString("HH:mm", Invariant);

    /// <summary>
    /// A button's name for a screen reader. Windows reads a single underscore in a button's
    /// name as "the next letter is a shortcut" and drops it, so "node_modules" would be read
    /// as "nodemodules"; doubling it keeps the name whole.
    /// </summary>
    public static string? SpokenName(string? name) => name?.Replace("_", "__", StringComparison.Ordinal);

    public static string Processes(int count) => count == 1 ? "1 process" : count.ToString(Invariant) + " processes";

    private static string NameOr(string? name, string fallback) => string.IsNullOrWhiteSpace(name) ? fallback : name;

    private static bool IsLoopback(string address) =>
        address.StartsWith("127.", StringComparison.Ordinal) || address is "::1";
}
