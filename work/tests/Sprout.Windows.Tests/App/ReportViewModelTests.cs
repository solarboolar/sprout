using Sprout.App.Dev;
using Sprout.App.Health;
using Sprout.App.Plant;
using Sprout.App.Report;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Windows.Tests.App;

/// <summary>The report's buttons and live table. No window involved.</summary>
public class ReportViewModelTests
{
    private static readonly ProtectedProcessPolicy Policy = new();

    private static ReportViewModel Filled(Mood mood = Mood.Wilted, IProtectedProcessPolicy? policy = null) =>
        ReportSnapshots.ViewModelFor(mood, ReportPeriod.Today, policy: policy);

    /// <summary>A reading with exactly these apps running.</summary>
    private static HealthUpdate UpdateWith(params AppUsage[] apps)
    {
        var update = FlyoutStateTests.UpdateFor(Mood.Thriving);
        return update with { Snapshot = update.Snapshot with { Apps = apps } };
    }

    private static AppUsage App(string path, string name, long megabytes, double cpu) =>
        new(new AppId(path), name, 1, megabytes * 1024 * 1024, megabytes * 1024 * 1024, cpu, null);

    /// <summary>Every fix the report currently has a button for.</summary>
    private static IEnumerable<FixOffer> OfferedFixes(ReportViewModel viewModel) =>
        viewModel.Apps.Select(row => row.Fix)
            .Concat(viewModel.Leaks.Select(row => row.Fix))
            .Concat(viewModel.Ports!.Rows.Select(row => row.Fix))
            .Concat(viewModel.Space.Select(row => row.Fix))
            .Concat(viewModel.Leftovers!.Caches.Select(row => row.Fix))
            .Concat(viewModel.Leftovers.Projects.Select(row => row.Fix))
            .OfType<FixOffer>();

    // ---- fixes only ever ask -----------------------------------------------------------

    [Fact]
    public void A_fix_button_only_asks_for_the_confirm_dialog()
    {
        var viewModel = Filled();
        var requested = new List<FixOffer>();
        viewModel.FixRequested += requested.Add;
        var fix = viewModel.Leaks[0].Fix!;

        viewModel.FixCommand.Execute(fix);

        Assert.Equal([fix], requested);
        Assert.False(viewModel.HasNotice);
    }

    [Fact]
    public void Every_kind_of_row_sends_its_fix_through_the_same_request()
    {
        var viewModel = Filled();
        var requested = new List<FixOffer>();
        viewModel.FixRequested += requested.Add;
        var offered = OfferedFixes(viewModel).ToArray();

        foreach (var fix in offered)
        {
            viewModel.FixCommand.Execute(fix);
        }

        Assert.Equal(offered, requested);
        Assert.Contains(offered, fix => fix is QuitAppFix);
        Assert.Contains(offered, fix => fix is RestartAppFix);
        Assert.Contains(offered, fix => fix is StopServerFix);
        Assert.Contains(offered, fix => fix is EmptyRecycleBinFix);
        Assert.Contains(offered, fix => fix is RunCleanupCommandFix);
    }

    [Fact]
    public void Without_a_confirm_dialog_to_ask_a_fix_button_changes_nothing_and_says_so()
    {
        var viewModel = Filled();

        viewModel.FixCommand.Execute(viewModel.Leaks[0].Fix);

        Assert.Contains("nothing was changed", viewModel.Notice);
    }

    [Fact]
    public void A_button_without_a_fix_does_nothing()
    {
        var viewModel = Filled();
        var requested = new List<FixOffer>();
        viewModel.FixRequested += requested.Add;

        viewModel.FixCommand.Execute(null);

        Assert.Empty(requested);
        Assert.False(viewModel.HasNotice);
    }

    [Fact]
    public void The_report_never_offers_a_force_quit()
    {
        // Force quit only ever follows a normal quit that didn't work, inside the confirm dialog.
        Assert.DoesNotContain(OfferedFixes(Filled()), fix => fix is ForceQuitAppFix);
    }

    // ---- protected programs -------------------------------------------------------------

    [Fact]
    public void Protected_programs_are_listed_without_a_button_and_with_the_reason()
    {
        var viewModel = new ReportViewModel("Sprout", new ProtectedProcessPolicy(neverQuit: ["mail.exe"]));

        viewModel.ApplyLive(UpdateWith(
            App(@"C:\Apps\BigBrowser\browser.exe", "BigBrowser", 4000, 9),
            App(@"C:\Windows\explorer.exe", "Windows Explorer", 300, 1),
            App(@"C:\Program Files\WindowsApps\Terminal\WindowsTerminal.exe", "Terminal", 250, 1),
            App(@"C:\Program Files\Sprout\Sprout.exe", "Sprout", 60, 0.2),
            App(@"C:\Apps\Mail\mail.exe", "Mail", 500, 0.5),
            App("SecretAgent.exe", "SecretAgent", 200, 0.1)));

        var offered = viewModel.Apps.Where(row => row.HasFix).ToArray();
        Assert.Equal("BigBrowser", Assert.Single(offered).Name);
        Assert.Equal(new QuitAppFix(new AppId(@"C:\Apps\BigBrowser\browser.exe"), "BigBrowser"), offered[0].Fix);

        var leftAlone = viewModel.Apps.Where(row => !row.HasFix).ToArray();
        Assert.Equal(5, leftAlone.Length);
        Assert.All(leftAlone, row => Assert.False(string.IsNullOrWhiteSpace(row.LeftAlone)));
    }

    [Fact]
    public void No_fix_in_the_simulated_report_targets_a_protected_program()
    {
        foreach (var fix in OfferedFixes(Filled()))
        {
            var app = fix switch
            {
                QuitAppFix quit => quit.App,
                RestartAppFix restart => restart.App,
                _ => (AppId?)null,
            };

            if (app is { } target)
            {
                Assert.False(ReportProtection.ForApp(Policy, target).IsProtected, fix.Title);
            }
        }
    }

    // ---- the live table -----------------------------------------------------------------

    [Fact]
    public void Apps_are_sorted_by_memory_and_can_be_sorted_by_processor()
    {
        var viewModel = new ReportViewModel("Sprout", Policy);
        viewModel.ApplyLive(UpdateWith(
            App(@"C:\Apps\A\a.exe", "Small but busy", 100, 60),
            App(@"C:\Apps\B\b.exe", "Big and idle", 4000, 1),
            App(@"C:\Apps\C\c.exe", "Middle", 900, 12)));

        Assert.Equal(["Big and idle", "Middle", "Small but busy"], viewModel.Apps.Select(row => row.Name));
        Assert.Equal("Memory ↓", viewModel.MemoryHead);

        viewModel.SortByProcessorCommand.Execute(null);

        Assert.Equal(["Small but busy", "Middle", "Big and idle"], viewModel.Apps.Select(row => row.Name));
        Assert.Equal("Processor ↓", viewModel.ProcessorHead);
        Assert.Equal("Memory", viewModel.MemoryHead);
    }

    [Fact]
    public void A_new_reading_updates_rows_in_place_instead_of_replacing_them()
    {
        var viewModel = new ReportViewModel("Sprout", Policy);
        viewModel.ApplyLive(UpdateWith(
            App(@"C:\Apps\A\a.exe", "Alpha", 3000, 5),
            App(@"C:\Apps\B\b.exe", "Beta", 2000, 5)));
        var alpha = viewModel.Apps[0];
        var beta = viewModel.Apps[1];
        var changed = 0;
        alpha.PropertyChanged += (_, _) => changed++;

        // Beta overtakes Alpha, and a third app appears.
        viewModel.ApplyLive(UpdateWith(
            App(@"C:\Apps\A\a.exe", "Alpha", 3100, 5),
            App(@"C:\Apps\B\b.exe", "Beta", 5000, 5),
            App(@"C:\Apps\C\c.exe", "Gamma", 100, 5)));

        Assert.Same(beta, viewModel.Apps[0]);
        Assert.Same(alpha, viewModel.Apps[1]);
        Assert.Equal("Gamma", viewModel.Apps[2].Name);
        Assert.Equal("3 GB", alpha.Memory);
        Assert.True(changed > 0);
    }

    [Fact]
    public void A_row_that_did_not_change_stays_quiet()
    {
        var viewModel = new ReportViewModel("Sprout", Policy);
        var update = UpdateWith(App(@"C:\Apps\A\a.exe", "Alpha", 3000, 5));
        viewModel.ApplyLive(update);
        var changed = 0;
        viewModel.Apps[0].PropertyChanged += (_, _) => changed++;

        viewModel.ApplyLive(update);

        Assert.Equal(0, changed);
    }

    [Fact]
    public void An_app_that_quit_leaves_the_table()
    {
        var viewModel = new ReportViewModel("Sprout", Policy);
        viewModel.ApplyLive(UpdateWith(
            App(@"C:\Apps\A\a.exe", "Alpha", 3000, 5),
            App(@"C:\Apps\B\b.exe", "Beta", 2000, 5)));

        viewModel.ApplyLive(UpdateWith(App(@"C:\Apps\B\b.exe", "Beta", 2000, 5)));

        Assert.Equal("Beta", Assert.Single(viewModel.Apps).Name);
    }

    [Fact]
    public void Only_the_biggest_apps_show_until_show_all_is_pressed()
    {
        var viewModel = new ReportViewModel("Sprout", Policy);
        var apps = Enumerable.Range(1, 12)
            .Select(i => App($@"C:\Apps\App{i}\app{i}.exe", $"App {i}", i * 100, 1))
            .ToArray();
        viewModel.ApplyLive(UpdateWith(apps));

        Assert.Equal(ReportViewModel.AppsShownAtFirst, viewModel.Apps.Count);
        Assert.Equal("App 12", viewModel.Apps[0].Name);
        Assert.True(viewModel.CanShowMoreApps);
        Assert.Equal("Show all 12", viewModel.ShowAllAppsText);

        viewModel.ShowAllAppsCommand.Execute(null);

        Assert.Equal(12, viewModel.Apps.Count);
        Assert.Equal("Show fewer", viewModel.ShowAllAppsText);

        viewModel.ShowAllAppsCommand.Execute(null);

        Assert.Equal(ReportViewModel.AppsShownAtFirst, viewModel.Apps.Count);
    }

    // ---- header and period --------------------------------------------------------------

    [Fact]
    public void The_header_follows_the_live_reading()
    {
        var viewModel = new ReportViewModel("Fern", Policy);

        viewModel.ApplyLive(FlyoutStateTests.UpdateFor(Mood.Scorched, "Fern"));

        Assert.Equal("Fern's report", viewModel.Title);
        Assert.Equal(Mood.Scorched, viewModel.Mood);
        Assert.Equal("Scorched", viewModel.MoodLabel);
        Assert.Contains("VideoTool", viewModel.Summary);
    }

    [Fact]
    public void Switching_to_seven_days_changes_the_timeline_and_the_trouble_list()
    {
        var viewModel = Filled();
        Assert.True(viewModel.IsToday);
        Assert.Single(viewModel.Timeline!.Days);
        var today = viewModel.Trouble!.Rows[0].Time;

        viewModel.WeekCommand.Execute(null);

        Assert.True(viewModel.IsWeek);
        Assert.Equal(7, viewModel.Timeline!.Days.Count);
        Assert.Equal("this week", viewModel.PeriodWords);
        Assert.NotEqual(today, viewModel.Trouble!.Rows[0].Time);

        viewModel.TodayCommand.Execute(null);

        Assert.Single(viewModel.Timeline!.Days);
    }

    [Fact]
    public void Before_anything_has_loaded_each_section_says_it_is_on_its_way()
    {
        var viewModel = new ReportViewModel("Sprout", Policy);

        Assert.True(viewModel.IsReadingHistory);
        Assert.False(viewModel.HasTimeline);
        Assert.StartsWith("Reading", viewModel.TroubleEmptyText);
        Assert.StartsWith("Reading", viewModel.LeaksEmptyText);
        Assert.Equal("Looking…", viewModel.PortsEmptyText);
        Assert.False(viewModel.HasSpace);
        Assert.Equal("Measuring…", viewModel.CachesEmptyText);
        Assert.False(viewModel.HasLeftovers);
        Assert.Equal(string.Empty, viewModel.FooterLine);
    }

    [Fact]
    public void A_first_day_report_is_calm_and_offers_nothing()
    {
        var viewModel = ReportSnapshots.Empty();

        Assert.False(viewModel.Timeline!.HasHistory);
        Assert.False(viewModel.HasTroubleRows);
        Assert.False(viewModel.HasLeaks);
        Assert.False(viewModel.HasPortRows);
        Assert.False(viewModel.HasCaches);
        Assert.False(viewModel.HasActions);
        Assert.Contains("only ever runs one after you say yes", viewModel.ActionsEmptyText);
        Assert.Empty(OfferedFixes(viewModel).Where(fix => fix is not QuitAppFix));
    }

    [Fact]
    public void The_footer_says_when_it_was_read_and_when_folders_are_being_measured()
    {
        var viewModel = Filled();
        Assert.Equal("Updated 16:42", viewModel.FooterLine);

        viewModel.SetMeasuring(true);

        Assert.Equal("Updated 16:42 · measuring folders…", viewModel.FooterLine);
    }

    // ---- buttons that aren't fixes ------------------------------------------------------

    [Fact]
    public void Refresh_folders_and_opening_are_requests_too()
    {
        var viewModel = Filled();
        var seen = new List<string>();
        viewModel.RefreshRequested += () => seen.Add("refresh");
        viewModel.AddFolderRequested += () => seen.Add("add");
        viewModel.RemoveFolderRequested += folder => seen.Add("remove " + folder);
        viewModel.OpenFolderRequested += folder => seen.Add("open " + folder);

        viewModel.RefreshCommand.Execute(null);
        viewModel.AddFolderCommand.Execute(null);
        viewModel.RemoveFolderCommand.Execute(@"C:\Code");
        viewModel.OpenFolderCommand.Execute(@"C:\Code\webshop");
        viewModel.OpenFolderCommand.Execute(null);

        Assert.Equal(["refresh", "add", @"remove C:\Code", @"open C:\Code\webshop"], seen);
    }

    [Fact]
    public void In_simulate_mode_folders_cannot_be_chosen()
    {
        var viewModel = Filled();

        Assert.True(viewModel.IsSimulated);
        Assert.False(viewModel.CanChooseFolders);
        Assert.Contains("Made-up", viewModel.Leftovers!.FoldersNote);
    }

    // ---- reading again ------------------------------------------------------------------

    [Fact]
    public void Reading_the_same_things_again_leaves_every_list_as_it_is()
    {
        var viewModel = Filled();
        var data = new SimulatedReportData(() => ReportSnapshots.Moment, () => Mood.Wilted);
        var (leaks, actions, ports, space) = (viewModel.Leaks, viewModel.Actions, viewModel.Ports, viewModel.Space);
        var (caches, projects) = (viewModel.Leftovers!.Caches, viewModel.Leftovers.Projects);

        viewModel.ShowHistory(data.History());
        viewModel.ShowPorts(data.Ports());
        viewModel.ShowSpace(data.Space(fresh: true, CancellationToken.None));
        viewModel.ShowLeftovers(data.Leftovers(fresh: true, CancellationToken.None));

        // The same objects, not equal copies: the window keeps its rows, and with them the keyboard focus.
        Assert.Same(leaks, viewModel.Leaks);
        Assert.Same(actions, viewModel.Actions);
        Assert.Same(ports, viewModel.Ports);
        Assert.Same(space, viewModel.Space);
        Assert.Same(caches, viewModel.Leftovers!.Caches);
        Assert.Same(projects, viewModel.Leftovers.Projects);
    }

    [Fact]
    public void What_did_change_is_shown()
    {
        var viewModel = Filled();

        viewModel.ShowPorts([]);
        viewModel.ShowSpace(new SpaceReport(
            new BinSize(0, 0),
            new MeasuredFolder("Downloads", @"C:\Users\you\Downloads", 1),
            new MeasuredFolder("Temporary files", @"C:\Users\you\Temp", 1)));
        viewModel.ShowLeftovers(new LeftoverReport([], [], [], CanChooseFolders: true));

        Assert.False(viewModel.HasPortRows);
        Assert.Null(viewModel.Space[0].Fix);
        Assert.False(viewModel.HasCaches);
        Assert.False(viewModel.HasProjects);
        Assert.True(viewModel.CanChooseFolders);
    }

    [Fact]
    public void Button_names_keep_their_underscores_for_screen_readers()
    {
        var viewModel = Filled();
        var modules = viewModel.Leftovers!.Projects.Single(row => row.Name.Contains("node_modules"));

        // A button's name loses single underscores (they mark shortcut letters); doubled ones survive.
        Assert.Equal("Open the folder of webshop · node__modules", modules.OpenFolderName);
        Assert.Equal("Quit my__app", ReportStates.SpokenName(new QuitAppFix(new AppId(@"C:\Apps\my_app.exe"), "my_app").Title));
        Assert.Null(ReportStates.SpokenName(null));
    }
}
