using Sprout.App.Report;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Windows.Tests.App;

/// <summary>What each section of the report says, worked out from data. No window involved.</summary>
public class ReportStateTests
{
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 3, 14, 16, 42, 0, DateTimeKind.Local));
    private static readonly ProtectedProcessPolicy Policy = new();

    private static HistoryDigest Week(Mood current = Mood.Thriving) =>
        HistoryDigest.From(SimulatedWeek.Minutes(Now, current), SimulatedWeek.Actions(Now), Now);

    private static HistoryDigest Nothing => HistoryDigest.From([], [], Now);

    // ---- timeline -----------------------------------------------------------------------

    [Fact]
    public void Today_shows_one_day_and_the_week_shows_seven_with_today_on_top()
    {
        var today = ReportStates.Timeline(Week(), ReportPeriod.Today);
        var week = ReportStates.Timeline(Week(), ReportPeriod.Week);

        Assert.Equal("Today", Assert.Single(today.Days).Label);
        Assert.Equal(7, week.Days.Count);
        Assert.Equal(["Today", "Yesterday", "Thu 12 Mar"], week.Days.Take(3).Select(day => day.Label));
    }

    [Fact]
    public void Only_today_has_a_now_marker_and_it_sits_at_the_time_of_day()
    {
        var week = ReportStates.Timeline(Week(), ReportPeriod.Week);

        Assert.Equal(((16 * 60) + 42) / 1440.0, week.Days[0].NowAt!.Value, 3);
        Assert.All(week.Days.Skip(1), day => Assert.Null(day.NowAt));
    }

    [Fact]
    public void Every_stretch_lies_inside_its_day_and_says_what_it_is()
    {
        var week = ReportStates.Timeline(Week(), ReportPeriod.Week);

        foreach (var segment in week.Days.SelectMany(day => day.Segments))
        {
            Assert.InRange(segment.From, 0, 1);
            Assert.InRange(segment.To, segment.From, 1);
            Assert.StartsWith(ReportText.Label(segment.Mood), segment.Tip);
            Assert.Matches(@"\d\d:\d\d to \d\d:\d\d", segment.Tip);
        }
    }

    [Fact]
    public void Each_day_is_described_in_words_not_only_in_colour()
    {
        var week = ReportStates.Timeline(Week(), ReportPeriod.Week);

        Assert.All(week.Days, day => Assert.False(string.IsNullOrWhiteSpace(day.Note)));
        Assert.Contains(week.Days, day => day.Note == "All fine");
        Assert.Contains(week.Days, day => day.Note.Contains("Root-bound"));
        Assert.All(week.Days, day => Assert.Contains(day.Note, day.AccessibleName));
    }

    [Fact]
    public void The_legend_names_every_mood_shown_and_the_time_nothing_was_recorded()
    {
        var week = ReportStates.Timeline(Week(), ReportPeriod.Week);

        Assert.Equal(
            ["Thriving", "Wilted", "Scorched", "Drowsy", "Root-bound", "Not recorded"],
            week.Legend.Select(entry => entry.Label));
        Assert.False(week.Legend[^1].IsMood);
        Assert.All(week.Legend, entry => Assert.NotEmpty(entry.Time));
    }

    [Fact]
    public void The_summary_gives_the_trouble_and_the_time_it_is_out_of()
    {
        var today = ReportStates.Timeline(Week(), ReportPeriod.Today);

        Assert.Matches(@"^Something was wrong for .+ of the 6 h recorded today\.$", today.Summary);
        Assert.True(today.HasHistory);
    }

    [Fact]
    public void A_day_without_trouble_is_called_thriving()
    {
        var fine = SimulatedWeek.Minutes(Now).Select(sample => sample with { Mood = Mood.Thriving }).ToArray();

        var today = ReportStates.Timeline(HistoryDigest.From(fine, [], Now), ReportPeriod.Today);

        Assert.StartsWith("Thriving for all", today.Summary);
        Assert.Equal("All fine", today.Days[0].Note);
    }

    [Fact]
    public void With_nothing_recorded_the_timeline_says_so()
    {
        var week = ReportStates.Timeline(Nothing, ReportPeriod.Week);

        Assert.False(week.HasHistory);
        Assert.StartsWith("Nothing recorded", week.Summary);
        Assert.All(week.Days, day => Assert.Equal("Not recorded", day.Note));
        Assert.All(week.Days, day => Assert.Empty(day.Segments));
    }

    // ---- who was behind the trouble ------------------------------------------------------

    [Fact]
    public void Trouble_names_the_apps_longest_first_with_a_bar_relative_to_the_worst()
    {
        var trouble = ReportStates.Trouble(Week(), ReportPeriod.Week);

        Assert.Equal(["BigBrowser", "VideoTool"], trouble.Rows.Select(row => row.Name));
        Assert.Equal(100, trouble.Rows[0].Share);
        Assert.InRange(trouble.Rows[1].Share, 1, 99);
        Assert.Contains("Wilted", trouble.Rows[0].Detail);
        Assert.Contains("no app behind it", trouble.Footnote);
    }

    [Fact]
    public void Without_trouble_nobody_is_named()
    {
        var trouble = ReportStates.Trouble(Nothing, ReportPeriod.Today);

        Assert.Empty(trouble.Rows);
        Assert.Null(trouble.Footnote);
        Assert.Equal("No trouble today, so nobody to name.", trouble.EmptyText);
    }

    // ---- growing apps -------------------------------------------------------------------

    [Fact]
    public void A_growing_app_is_offered_a_restart()
    {
        var row = Assert.Single(ReportStates.Leaks(Week(), Policy));

        Assert.Equal("ChatApp", row.Name);
        Assert.Equal(new RestartAppFix(Scenarios.Chat, "ChatApp"), row.Fix);
        Assert.Equal("Restart…", row.FixLabel);
        Assert.Contains("an hour", row.Detail);
        Assert.False(row.IsLeftAlone);
    }

    [Fact]
    public void A_growing_app_on_the_never_quit_list_is_shown_but_not_offered()
    {
        var row = Assert.Single(ReportStates.Leaks(Week(), new ProtectedProcessPolicy(neverQuit: ["chat.exe"])));

        Assert.Null(row.Fix);
        Assert.Null(row.FixLabel);
        Assert.Contains("never-quit", row.LeftAlone);
    }

    // ---- local servers ------------------------------------------------------------------

    [Fact]
    public void The_users_own_servers_can_be_stopped_and_windows_ports_are_only_counted()
    {
        var ports = ReportStates.Ports(SimulatedWeek.Ports(), Policy);

        Assert.Equal(["DevServer", "NoteSync"], ports.Rows.Select(row => row.Name));
        Assert.Equal(new StopServerFix(3000, 4242, "DevServer"), ports.Rows[0].Fix);
        Assert.Equal("Port 3000", ports.Rows[0].Value);
        Assert.Contains("135", ports.ProtectedNote);
        Assert.DoesNotContain(ports.Rows, row => row.Name.Contains("svchost", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_server_listening_twice_on_one_port_is_one_row()
    {
        var app = new AppId(@"C:\Apps\DevServer\devserver.exe");
        ListeningPort[] listeners =
        [
            new("TCP", "127.0.0.1", 3000, 4242, app, "DevServer"),
            new("TCP", "::1", 3000, 4242, app, "DevServer"),
        ];

        var row = Assert.Single(ReportStates.Ports(listeners, Policy).Rows);

        Assert.Equal("Only this PC can reach it.", row.Detail);
    }

    [Fact]
    public void A_server_open_to_the_network_says_so()
    {
        ListeningPort[] listeners = [new("TCP", "0.0.0.0", 8080, 77, new AppId(@"C:\Apps\Web\web.exe"), "Web")];

        var row = Assert.Single(ReportStates.Ports(listeners, Policy).Rows);

        Assert.Equal("Other devices on the network can reach it.", row.Detail);
    }

    [Fact]
    public void With_no_ports_there_is_no_note()
    {
        var ports = ReportStates.Ports([], Policy);

        Assert.Empty(ports.Rows);
        Assert.Null(ports.ProtectedNote);
    }

    // ---- space --------------------------------------------------------------------------

    [Fact]
    public void A_full_bin_can_be_emptied_and_folders_can_only_be_opened()
    {
        var rows = ReportStates.Space(new SpaceReport(
            new BinSize(3L * 1024 * 1024 * 1024, 128),
            new MeasuredFolder("Downloads", @"C:\Users\you\Downloads", 5L * 1024 * 1024 * 1024),
            new MeasuredFolder("Temporary files", @"C:\Users\you\Temp", 700L * 1024 * 1024)));

        Assert.Equal(["Recycle Bin", "Downloads", "Temporary files"], rows.Select(row => row.Name));
        Assert.Equal(new EmptyRecycleBinFix(3L * 1024 * 1024 * 1024, 128), rows[0].Fix);
        Assert.Equal("3 GB", rows[0].Value);

        // Sprout never deletes the user's files: Downloads and TEMP get a size and a way to look.
        Assert.All(rows.Skip(1), row => Assert.Null(row.Fix));
        Assert.All(rows.Skip(1), row => Assert.True(row.HasFolder));
    }

    [Fact]
    public void An_empty_bin_offers_nothing_and_an_unknown_one_says_so()
    {
        var folder = new MeasuredFolder("Downloads", @"C:\Users\you\Downloads", null);

        var empty = ReportStates.Space(new SpaceReport(new BinSize(0, 0), folder, folder));
        var unknown = ReportStates.Space(new SpaceReport(null, folder, folder));

        Assert.Null(empty[0].Fix);
        Assert.Equal("Empty.", empty[0].Detail);
        Assert.Null(unknown[0].Fix);
        Assert.Equal("–", unknown[0].Value);
        Assert.False(empty[1].HasFolder); // a folder that couldn't be measured isn't offered for opening
    }

    // ---- developer leftovers ------------------------------------------------------------

    [Fact]
    public void A_known_cache_is_offered_its_tools_own_command_and_nothing_else()
    {
        var npm = DevLeftoverRules.KnownCaches.First(cache => cache.Name == "npm cache");

        var leftovers = ReportStates.Leftovers(new LeftoverReport(
            [new CacheFinding(npm, @"C:\Users\you\AppData\Local\npm-cache", 850L * 1024 * 1024)], [], [], CanChooseFolders: true));

        var row = Assert.Single(leftovers.Caches);
        var fix = Assert.IsType<RunCleanupCommandFix>(row.Fix);
        Assert.True(CleanupCommands.IsKnown(fix.Command));
        Assert.Equal(850L * 1024 * 1024, fix.EstimatedBytes);
        Assert.Equal("Clean…", row.FixLabel);
    }

    [Fact]
    public void Every_known_cache_gives_a_row_and_only_allowed_commands()
    {
        var findings = DevLeftoverRules.KnownCaches
            .Select((cache, index) => new CacheFinding(cache, @"C:\Caches\" + index, (index + 1) * 100L * 1024 * 1024))
            .ToArray();

        var leftovers = ReportStates.Leftovers(new LeftoverReport(findings, [], [], CanChooseFolders: true));

        Assert.Equal(findings.Length, leftovers.Caches.Count);
        Assert.Equal(findings[^1].Cache.Name, leftovers.Caches[0].Name); // biggest first
        foreach (var row in leftovers.Caches.Where(row => row.Fix is not null))
        {
            Assert.True(CleanupCommands.IsKnown(Assert.IsType<RunCleanupCommandFix>(row.Fix).Command), row.Name);
        }

        // A virtual disk doesn't shrink when its contents are cleaned: no saving is promised.
        var image = leftovers.Caches.Single(row => row.Name.Contains("Docker"));
        Assert.Null(Assert.IsType<RunCleanupCommandFix>(image.Fix).EstimatedBytes);
        Assert.Contains("may stay this big", image.Detail);
    }

    [Fact]
    public void Project_leftovers_are_never_offered_for_deleting()
    {
        var leftovers = ReportStates.Leftovers(new LeftoverReport(
            [],
            [
                new ProjectLeftover(LeftoverKind.BuildOutput, @"C:\Code\Notes.App", [@"C:\Code\Notes.App\bin", @"C:\Code\Notes.App\obj"], 340L * 1024 * 1024),
                new ProjectLeftover(LeftoverKind.NodeModules, @"C:\Code\webshop", [@"C:\Code\webshop\node_modules"], 890L * 1024 * 1024),
            ],
            [@"C:\Code"],
            CanChooseFolders: true));

        Assert.Equal(["webshop · node_modules", "Notes.App · Build output"], leftovers.Projects.Select(row => row.Name));
        Assert.All(leftovers.Projects, row => Assert.Null(row.Fix));
        Assert.All(leftovers.Projects, row => Assert.True(row.HasFolder));
        Assert.Contains("never deletes", leftovers.FoldersNote);
    }

    [Fact]
    public void Without_chosen_folders_the_report_explains_what_adding_one_does()
    {
        var leftovers = ReportStates.Leftovers(new LeftoverReport([], [], [], CanChooseFolders: true));

        Assert.StartsWith("Add a folder", leftovers.FoldersNote);
    }

    // ---- fixes that ran -----------------------------------------------------------------

    [Fact]
    public void The_log_is_newest_first_and_words_every_outcome()
    {
        var rows = ReportStates.Actions(Week());

        Assert.Equal(4, rows.Count);
        Assert.StartsWith("Today ", rows[0].When);
        Assert.Equal("Still running in the background", rows[0].Outcome);
        Assert.False(rows[0].Good);
        Assert.Equal("Done", rows[1].Outcome);
        Assert.True(rows[1].Good);
        Assert.StartsWith("Yesterday ", rows[1].When);
    }

    [Theory]
    [InlineData(ActionOutcome.Refused, "Left alone")]
    [InlineData(ActionOutcome.Failed, "Didn't work")]
    [InlineData(ActionOutcome.StillRunning, "Still open")]
    public void Outcomes_that_did_not_work_are_worded_plainly(ActionOutcome outcome, string expected)
    {
        var digest = HistoryDigest.From([], [new ActionLogEntry(Now.AddHours(-1), "quit|x", "Quit X", outcome, "…")], Now);

        Assert.Equal(expected, Assert.Single(ReportStates.Actions(digest)).Outcome);
    }

    // ---- wording ------------------------------------------------------------------------

    [Fact]
    public void Days_and_counts_are_worded_for_people()
    {
        var today = new DateOnly(2026, 3, 14);

        Assert.Equal("Today", ReportStates.DayLabel(today, today));
        Assert.Equal("Yesterday", ReportStates.DayLabel(today.AddDays(-1), today));
        Assert.Equal("Sun 8 Mar", ReportStates.DayLabel(today.AddDays(-6), today));
        Assert.Equal("1 process", ReportStates.Processes(1));
        Assert.Equal("38 processes", ReportStates.Processes(38));
    }
}
