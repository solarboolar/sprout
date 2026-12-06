using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Signals;

namespace Sprout.App.Report;

internal enum AppSort
{
    Memory,
    Processor,
}

/// <summary>
/// One app in the "right now" table. The table is fed every few seconds, so rows are kept
/// and updated in place: a button under the mouse or the keyboard stays where it is.
/// </summary>
internal sealed class AppRow(AppId app) : ObservableObject
{
    public AppId App { get; } = app;

    public string Name { get; private set; } = string.Empty;

    public string Processes { get; private set; } = string.Empty;

    public string Memory { get; private set; } = string.Empty;

    public string Processor { get; private set; } = string.Empty;

    /// <summary>Null when the app is protected: then there is no button at all.</summary>
    public FixOffer? Fix { get; private set; }

    /// <summary>Why a protected app has no button.</summary>
    public string? LeftAlone { get; private set; }

    public bool HasFix => Fix is not null;

    public bool IsLeftAlone => LeftAlone is not null;

    public string? FixName => ReportStates.SpokenName(Fix?.Title);

    public string AccessibleName => $"{Name}: {Memory} of memory, {Processor} of the processor";

    public void Update(AppUsage usage, ProtectionDecision protection)
    {
        var name = string.IsNullOrWhiteSpace(usage.DisplayName) ? usage.App.FileName : usage.DisplayName;
        FixOffer? fix = protection.IsProtected ? null : new QuitAppFix(usage.App, name);
        var memory = ReportText.Bytes(usage.PrivateBytes);
        var processor = ReportText.Percent(usage.CpuPercent);
        var processes = ReportStates.Processes(usage.ProcessCount);

        if (name == Name && memory == Memory && processor == Processor && processes == Processes
            && Equals(fix, Fix) && protection.Reason == LeftAlone)
        {
            return;
        }

        Name = name;
        Memory = memory;
        Processor = processor;
        Processes = processes;
        Fix = fix;
        LeftAlone = protection.Reason;
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>
/// The report's state and buttons. It holds no window, reads no files and runs nothing:
/// data is handed to it, and every fix button only raises <see cref="FixRequested"/> so the
/// confirm dialog can ask (CLAUDE.md, hard rule 1).
/// </summary>
internal sealed class ReportViewModel : ObservableObject
{
    /// <summary>How many apps the "right now" table shows before "Show all".</summary>
    public const int AppsShownAtFirst = 8;

    private const double SpriteBox = 64;

    private string _plantName;
    private readonly IProtectedProcessPolicy _policy;
    private readonly Func<GrowthStage, Mood, ImageSource?> _spriteFor;
    private HistoryDigest? _digest;
    private IReadOnlyList<AppUsage> _apps = [];

    /// <param name="policy">Decides which rows get no fix button (hard rule 2). The actions layer checks again.</param>
    /// <param name="spriteFor">Finds the character's picture; null in tests that don't care about art.</param>
    public ReportViewModel(
        string plantName,
        IProtectedProcessPolicy policy,
        Func<GrowthStage, Mood, ImageSource?>? spriteFor = null)
    {
        _plantName = plantName;
        _policy = policy;
        _spriteFor = spriteFor ?? ((_, _) => null);

        FixCommand = new RelayCommand<FixOffer?>(Fix);
        OpenFolderCommand = new RelayCommand<string?>(folder =>
        {
            if (!string.IsNullOrEmpty(folder))
            {
                OpenFolderRequested?.Invoke(folder);
            }
        });
        TodayCommand = new RelayCommand(() => Show(ReportPeriod.Today));
        WeekCommand = new RelayCommand(() => Show(ReportPeriod.Week));
        SortByMemoryCommand = new RelayCommand(() => SortBy(AppSort.Memory));
        SortByProcessorCommand = new RelayCommand(() => SortBy(AppSort.Processor));
        ShowAllAppsCommand = new RelayCommand(() =>
        {
            ShowAllApps = !ShowAllApps;
            FillApps();
            Refresh();
        });
        RefreshCommand = new RelayCommand(() => RefreshRequested?.Invoke());
        AddFolderCommand = new RelayCommand(() => AddFolderRequested?.Invoke());
        RemoveFolderCommand = new RelayCommand<string?>(folder =>
        {
            if (!string.IsNullOrEmpty(folder))
            {
                RemoveFolderRequested?.Invoke(folder);
            }
        });
    }

    /// <summary>
    /// Raised when a fix button is pressed. The confirm flow subscribes here; nothing is
    /// ever run from the report itself.
    /// </summary>
    public event Action<FixOffer>? FixRequested;

    /// <summary>Asks for a folder to be shown in File Explorer. Sprout opens folders; it never deletes them.</summary>
    public event Action<string>? OpenFolderRequested;

    public event Action? RefreshRequested;

    public event Action? AddFolderRequested;

    public event Action<string>? RemoveFolderRequested;

    // ---- header -------------------------------------------------------------------------

    public string Title => $"{_plantName}'s report";

    public string MoodLabel { get; private set; } = FlyoutState.Label(Mood.Thriving);

    public string Summary { get; private set; } = "Taking the first reading…";

    public Mood Mood { get; private set; } = Mood.Thriving;

    public ImageSource? Sprite { get; private set; }

    public double SpriteWidth { get; private set; } = SpriteBox;

    public double SpriteHeight { get; private set; } = SpriteBox;

    /// <summary>Simulate mode: everything shown is made up, and the report says so.</summary>
    public bool IsSimulated { get; init; }

    public ReportPeriod Period { get; private set; } = ReportPeriod.Today;

    public bool IsToday => Period == ReportPeriod.Today;

    public bool IsWeek => Period == ReportPeriod.Week;

    /// <summary>"today" or "this week", for the headings that follow the period.</summary>
    public string PeriodWords => IsToday ? "today" : "this week";

    // ---- sections -----------------------------------------------------------------------

    /// <summary>Null until the history has been read.</summary>
    public TimelineState? Timeline { get; private set; }

    public bool HasTimeline => Timeline is not null;

    public bool IsReadingHistory => Timeline is null;

    public TroubleState? Trouble { get; private set; }

    public bool HasTroubleRows => Trouble is { Rows.Count: > 0 };

    public bool HasTroubleFootnote => Trouble?.Footnote is not null;

    public string TroubleEmptyText => Trouble is null ? "Reading the last 7 days…" : Trouble.EmptyText;

    public IReadOnlyList<ReportRowState> Leaks { get; private set; } = [];

    public bool HasLeaks => Leaks.Count > 0;

    public string LeaksEmptyText => _digest is null
        ? "Reading the last 7 days…"
        : "No app has kept growing for two hours or more. That is how it should be.";

    public ObservableCollection<AppRow> Apps { get; } = [];

    public AppSort Sort { get; private set; } = AppSort.Memory;

    public bool SortedByMemory => Sort == AppSort.Memory;

    public bool SortedByProcessor => Sort == AppSort.Processor;

    /// <summary>The column headings double as sort buttons; the arrow marks the one in use.</summary>
    public string MemoryHead => SortedByMemory ? "Memory ↓" : "Memory";

    public string ProcessorHead => SortedByProcessor ? "Processor ↓" : "Processor";

    public bool ShowAllApps { get; private set; }

    public bool CanShowMoreApps => _apps.Count > AppsShownAtFirst;

    public string ShowAllAppsText => ShowAllApps ? "Show fewer" : $"Show all {_apps.Count}";

    public bool HasApps => Apps.Count > 0;

    /// <summary>Null until the ports have been read.</summary>
    public PortsState? Ports { get; private set; }

    public bool HasPortRows => Ports is { Rows.Count: > 0 };

    public bool HasPortsNote => Ports?.ProtectedNote is not null;

    public string PortsEmptyText => Ports is null ? "Looking…" : "Nothing of yours is waiting for connections.";

    public IReadOnlyList<ReportRowState> Space { get; private set; } = [];

    public bool HasSpace => Space.Count > 0;

    public LeftoversState? Leftovers { get; private set; }

    public bool HasLeftovers => Leftovers is not null;

    public bool HasCaches => Leftovers is { Caches.Count: > 0 };

    public bool HasProjects => Leftovers is { Projects.Count: > 0 };

    public bool HasScanFolders => Leftovers is { ScanFolders.Count: > 0 };

    public bool CanChooseFolders => Leftovers?.CanChooseFolders == true;

    public string CachesEmptyText => Leftovers is null ? "Measuring…" : "No developer caches found on this PC.";

    public IReadOnlyList<ActionRowState> Actions { get; private set; } = [];

    public bool HasActions => Actions.Count > 0;

    public string ActionsEmptyText => _digest is null
        ? "Reading the last 7 days…"
        : "No fixes in the last 7 days. Sprout only ever runs one after you say yes.";

    /// <summary>"Updated 16:42", or empty before anything has loaded.</summary>
    public string UpdatedLine { get; private set; } = string.Empty;

    /// <summary>The bottom line: when the report was read, and whether folders are still being measured.</summary>
    public string FooterLine => IsMeasuring
        ? (UpdatedLine.Length > 0 ? UpdatedLine + " · measuring folders…" : "Measuring folders…")
        : UpdatedLine;

    /// <summary>True while folders are being measured again after Refresh.</summary>
    public bool IsMeasuring { get; private set; }

    /// <summary>A short line after a button press that could not do anything.</summary>
    public string? Notice { get; private set; }

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    // ---- commands -----------------------------------------------------------------------

    public IRelayCommand<FixOffer?> FixCommand { get; }

    public IRelayCommand<string?> OpenFolderCommand { get; }

    public IRelayCommand TodayCommand { get; }

    public IRelayCommand WeekCommand { get; }

    public IRelayCommand SortByMemoryCommand { get; }

    public IRelayCommand SortByProcessorCommand { get; }

    public IRelayCommand ShowAllAppsCommand { get; }

    public IRelayCommand RefreshCommand { get; }

    public IRelayCommand AddFolderCommand { get; }

    public IRelayCommand<string?> RemoveFolderCommand { get; }

    // ---- feeding ------------------------------------------------------------------------

    /// <summary>The plant got a new name in Settings: the heading follows.</summary>
    public void Rename(string plantName)
    {
        _plantName = plantName;
        Refresh();
    }

    /// <summary>Shows a new live reading: the header and the "right now" table.</summary>
    public void ApplyLive(HealthUpdate update)
    {
        var state = FlyoutState.From(update, _plantName);
        Mood = state.Mood;
        MoodLabel = state.MoodLabel;
        Summary = state.Summary;
        LoadSprite(update.Stage);

        _apps = update.Snapshot.Apps;
        FillApps();
        Refresh();
    }

    public void ShowHistory(HistoryDigest digest)
    {
        _digest = digest;
        Leaks = Unchanged(Leaks, ReportStates.Leaks(digest, _policy));
        Actions = Unchanged(Actions, ReportStates.Actions(digest));
        UpdatedLine = "Updated " + ReportStates.Clock(digest.Now);
        BuildPeriod();
        Refresh();
    }

    public void ShowPorts(IReadOnlyList<ListeningPort> listeners)
    {
        var ports = ReportStates.Ports(listeners, _policy);
        if (Ports is null || Ports.ProtectedNote != ports.ProtectedNote || !Ports.Rows.SequenceEqual(ports.Rows))
        {
            Ports = ports;
        }

        Refresh();
    }

    public void ShowSpace(SpaceReport space)
    {
        Space = Unchanged(Space, ReportStates.Space(space));
        Refresh();
    }

    public void ShowLeftovers(LeftoverReport leftovers)
    {
        var state = ReportStates.Leftovers(leftovers);
        Leftovers = Leftovers is { } shown
            ? state with
            {
                Caches = Unchanged(shown.Caches, state.Caches),
                Projects = Unchanged(shown.Projects, state.Projects),
                ScanFolders = Unchanged(shown.ScanFolders, state.ScanFolders),
            }
            : state;
        Refresh();
    }

    public void SetMeasuring(bool measuring)
    {
        IsMeasuring = measuring;
        Refresh();
    }

    public void ShowNotice(string text)
    {
        Notice = text;
        Refresh();
    }

    /// <summary>
    /// The report is read again every minute, and mostly nothing has changed. Handing the
    /// window the list it already has keeps its rows as they are, so a button that has the
    /// keyboard keeps it and a screen reader isn't told the list is new.
    /// </summary>
    private static IReadOnlyList<T> Unchanged<T>(IReadOnlyList<T> shown, IReadOnlyList<T> read) =>
        shown.SequenceEqual(read) ? shown : read;

    private void Fix(FixOffer? fix)
    {
        if (fix is null)
        {
            return;
        }

        if (FixRequested is { } handler)
        {
            Notice = null;
            handler(fix);
            return;
        }

        // Only when nothing is listening, which the app never lets happen: say so rather than act.
        ShowNotice($"“{fix.Title}” has to ask you first, and that isn't available right now, so nothing was changed.");
    }

    private void Show(ReportPeriod period)
    {
        if (Period == period)
        {
            return;
        }

        Period = period;
        BuildPeriod();
        Refresh();
    }

    private void SortBy(AppSort sort)
    {
        if (Sort == sort)
        {
            return;
        }

        Sort = sort;
        FillApps();
        Refresh();
    }

    private void BuildPeriod()
    {
        if (_digest is null)
        {
            return;
        }

        Timeline = ReportStates.Timeline(_digest, Period);
        Trouble = ReportStates.Trouble(_digest, Period);
    }

    /// <summary>Brings the table in line with the latest reading without replacing rows that stay.</summary>
    private void FillApps()
    {
        var wanted = (Sort == AppSort.Memory
                ? _apps.OrderByDescending(app => app.PrivateBytes)
                : _apps.OrderByDescending(app => app.CpuPercent).ThenByDescending(app => app.PrivateBytes))
            .Take(ShowAllApps ? int.MaxValue : AppsShownAtFirst)
            .ToArray();

        for (var i = 0; i < wanted.Length; i++)
        {
            var usage = wanted[i];
            var at = -1;
            for (var j = i; j < Apps.Count; j++)
            {
                if (Apps[j].App == usage.App)
                {
                    at = j;
                    break;
                }
            }

            if (at < 0)
            {
                Apps.Insert(i, new AppRow(usage.App));
            }
            else if (at != i)
            {
                Apps.Move(at, i);
            }

            Apps[i].Update(usage, ReportProtection.ForApp(_policy, usage.App));
        }

        while (Apps.Count > wanted.Length)
        {
            Apps.RemoveAt(Apps.Count - 1);
        }
    }

    private void LoadSprite(GrowthStage stage)
    {
        Sprite = _spriteFor(stage, Mood);
        if (Sprite is System.Windows.Media.Imaging.BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } bitmap)
        {
            // Pixel art stays sharp only at whole-number scales.
            var largest = Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            var scale = largest <= SpriteBox ? Math.Floor(SpriteBox / largest) : SpriteBox / largest;
            SpriteWidth = bitmap.PixelWidth * scale;
            SpriteHeight = bitmap.PixelHeight * scale;
        }
    }

    /// <summary>Sections are replaced as a whole, so every binding is asked to look again.</summary>
    private void Refresh() => OnPropertyChanged(string.Empty);
}
