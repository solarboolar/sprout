using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Sprout.App.Confirm;
using Sprout.App.Dev;
using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.App.Interop;
using Sprout.App.Nudges;
using Sprout.App.Plant;
using Sprout.App.Report;
using Sprout.App.Settings;
using Sprout.App.Sprites;
using Sprout.App.Tray;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Nudges;
using Sprout.Core.Settings;
using Sprout.Core.Time;
using Sprout.Windows.Actions;

namespace Sprout.App;

/// <summary>
/// Puts the pieces together: sensors and mood engine on a background loop, the tray icon,
/// the flyout, the hotkey. There is no main window.
/// </summary>
public partial class App : Application
{
    private static readonly TimeSpan ArtCheckInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan TrimDelay = TimeSpan.FromSeconds(20);

    private SingleInstance? _instance;
    private SpriteImages? _sprites;
    private FlyoutViewModel? _viewModel;
    private FlyoutWindow? _flyout;
    private TrayController? _tray;
    private HealthMonitor? _monitor;
    private GlobalHotkey? _hotkey;
    private FixFlow? _fixes;
    private NudgeService? _nudgeService;
    private ReportController? _report;
    private HistoryRecorder? _history;
    private ToastIdentity? _toastIdentity;
    private readonly Dictionary<(GrowthStage Stage, Mood Mood, int ArtVersion), string?> _toastPictures = [];
    private SimulatedSampler? _simulated;
    private HealthUpdate? _latest;
    private string _plantName = string.Empty;
    private DispatcherTimer? _trimTimer;
    private long _artCheckedAt;
    private bool _openWhenReady;
    private bool _openReportWhenReady;
    private bool _flyoutOpen;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // One small flyout doesn't need the graphics card. Drawing it in software keeps the
        // graphics driver out of the process, which is most of what WPF would otherwise load.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        AppLog.Enabled = true;
        DispatcherUnhandledException += (_, args) =>
        {
            // A tray companion should survive its own bugs: note it and carry on.
            AppLog.Write("Unexpected error", args.Exception);
            args.Handled = true;
        };

        var options = AppOptions.Parse(e.Args);
        var settings = SettingsStore.Load();
        var simulate = options.Simulate || settings.SimulateMode;
        _sprites = new SpriteImages(SpriteImages.BuiltInFolder);
        _sprites.RefreshIfChanged();

        if (options.SnapshotFolder is { } folder)
        {
            FlyoutSnapshots.Save(folder, settings.PlantName, options.Stage ?? GrowthStage.Sprout, _sprites);
            ConfirmSnapshots.Save(folder, settings.PlantName);
            ReportSnapshots.Save(folder, settings.PlantName, options.Stage ?? GrowthStage.Sprout, _sprites);
            Shutdown();
            return;
        }

        var scope = simulate ? "Simulate" : "Live";
        _instance = SingleInstance.TryAcquire(scope);
        if (_instance is null)
        {
            // Sprout is already running: ask it to open its flyout and leave.
            SingleInstance.SignalExisting(scope);
            Shutdown();
            return;
        }

        foreach (var problem in _sprites.Library.Problems())
        {
            AppLog.Write("Sprite pack: " + problem);
        }

        _plantName = settings.PlantName;
        var nudges = new NudgePause(SystemClock.Instance);
        _viewModel = new FlyoutViewModel(settings.PlantName, _sprites.Sprite) { IsSimulated = simulate };
        _tray = new TrayController(_sprites, nudges, settings.PlantName, simulate);
        _flyout = new FlyoutWindow(
            _viewModel,
            _tray.IconRect,
            () => WindowsTheme.WantsDark(settings.Appearance),
            options.KeepOpen);

        _monitor = CreateMonitor(options, settings, simulate);
        _monitor.Updated += update => Dispatcher.BeginInvoke(() => OnHealth(update));
        if (!simulate)
        {
            // The report needs a week to look back on. Recorded on the sampling thread, from
            // readings that are taken anyway. Simulate mode records nothing: made-up moods
            // stay out of the real history.
            _history = new HistoryRecorder();
            _monitor.Updated += _history.Add;
        }

        // Fix never acts from the flyout: it opens the confirm dialog, and only a yes there
        // reaches the actions (CLAUDE.md, hard rule 1).
        _fixes = new FixFlow(
            CreateActions(options, settings, simulate),
            () => WindowsTheme.WantsDark(settings.Appearance),
            settings.PlantName);
        _fixes.Completed += OnFixCompleted;
        _fixes.Closed += () => TrimMemorySoon(cancel: false);
        _viewModel.FixRequested += fix => _fixes.Request(fix, near: new WindowInteropHelper(_flyout).Handle);

        // The report offers fixes too, and they go through that same dialog.
        _report = CreateReport(settings, simulate);
        _report.FixRequested += (fix, window) => _fixes.Request(fix, near: window);
        _report.OpenChanged += open =>
        {
            UpdateAttention();
            TrimMemorySoon(cancel: open);
        };
        _viewModel.ReportRequested += OpenReport;

        // Notifications offer the same fixes through the same door: "Fix it" on a nudge
        // opens the confirm dialog and nothing else.
        _nudgeService = CreateNudges(options, settings, simulate, nudges);
        _fixes.Closed += () => _nudgeService.Acknowledge();
        _viewModel.NotNowPressed += () => _nudgeService.Acknowledge();
        _flyout.Opening += OnFlyoutOpening;
        _flyout.OpenChanged += open =>
        {
            _flyoutOpen = open;
            UpdateAttention();
        };
        _flyout.OpenChanged += open => TrimMemorySoon(cancel: open);

        _tray.ToggleRequested += () => _flyout.Toggle();
        _tray.OpenRequested += OpenFlyout;
        _tray.ReportRequested += OpenReport;
        _tray.SettingsRequested += () =>
        {
            OpenFlyout();
            _viewModel.SettingsCommand.Execute(null);
        };
        _tray.QuitRequested += Shutdown;

        RegisterHotkey(settings);
        _instance.Listen(() => Dispatcher.BeginInvoke(OpenFlyout));

        _openWhenReady = options.OpenFlyout;
        _openReportWhenReady = options.OpenReport;
        _monitor.Start();
        TrimMemorySoon(cancel: false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _nudgeService?.Dispose(); // takes Sprout's notifications down with it
        if (_simulated is not null)
        {
            // Simulate mode leaves nothing behind in the Start menu.
            _toastIdentity?.Remove();
        }

        _hotkey?.Dispose();
        _report?.Close();
        _monitor?.Dispose(); // saves the plant
        _history?.Dispose(); // after the monitor: writes the minute in progress
        _tray?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private HealthMonitor CreateMonitor(AppOptions options, SproutSettings settings, bool simulate)
    {
        if (!simulate)
        {
            // The real engine with the user's thresholds, busy list and never-quit list.
            return new HealthMonitor(() => new LiveSampler(settings), new FilePlantStore(), settings.PlantName);
        }

        var simulated = new SimulatedSampler(
            options.Mood ?? Mood.Thriving,
            options.ActOn is { } target ? new AppId(Path.GetFullPath(target)) : null);
        _simulated = simulated;
        var monitor = new HealthMonitor(() => simulated, new MemoryPlantStore(), settings.PlantName)
        {
            StageOverride = options.Stage ?? GrowthStage.Sprout,
        };

        _tray!.SimulatedMood = simulated.Current;
        _tray.SimulatedStage = monitor.StageOverride.Value;
        _tray.SimulateMoodRequested += mood =>
        {
            simulated.Force(mood);
            _tray.SimulatedMood = mood;
            monitor.SampleNow();
        };
        _tray.SimulateStageRequested += stage =>
        {
            monitor.StageOverride = stage;
            _tray.SimulatedStage = stage;
            monitor.SampleNow();
        };

        simulated.Quiet = options.Quiet;
        _tray.SimulatedQuiet = options.Quiet;
        _tray.SimulateQuietRequested += quiet =>
        {
            simulated.Quiet = quiet;
            monitor.SampleNow();
        };
        _tray.SimulateRecapRequested += () => _nudgeService?.ShowRecapNow();
        return monitor;
    }

    /// <summary>Notifications: the planner decides when, Windows shows them, and every button comes back here.</summary>
    private NudgeService CreateNudges(AppOptions options, SproutSettings settings, bool simulate, NudgePause pause)
    {
        var icon = _sprites!.Library.TrayIconFile(Mood.Thriving, TaskbarTheme.Dark);
        var identity = simulate ? ToastIdentity.Simulated(icon) : ToastIdentity.Live(icon);
        _toastIdentity = identity;

        var nudgeSettings = settings.Nudges;
        NudgeOptions? timing = null;
        if (options.FastNudges)
        {
            // For trying things out: seconds where a real day has minutes.
            timing = new NudgeOptions { ShowsFor = TimeSpan.FromSeconds(5), SettleAfterQuiet = TimeSpan.FromSeconds(5) };
            nudgeSettings = nudgeSettings with { MinimumGapPerProblem = TimeSpan.FromMinutes(1) };
        }

        if (nudgeSettings.Enabled || nudgeSettings.NightlyRecapAt is not null)
        {
            // Windows only shows banners from an app it knows from the Start menu, and it takes
            // a moment to notice a new shortcut. So write it now, well before the first nudge.
            Task.Run(identity.EnsureRegistered);
        }

        var service = new NudgeService(
            new NudgePlanner(settings.PlantName, timing),
            nudgeSettings,
            pause,
            () => new WindowsToastSender(identity),
            action => Dispatcher.BeginInvoke(action),
            settings.PlantName,
            simulate,
            ToastPicture);

        service.FixRequested += fix => _fixes!.Request(fix);
        service.WhyRequested += () =>
        {
            OpenFlyout();
            _viewModel!.ShowWhy();
        };
        service.OpenRequested += OpenFlyout;
        service.Sent += () => TrimMemorySoon(cancel: false);
        return service;
    }

    /// <summary>The character's picture for a notification, saved once per stage, mood and art version.</summary>
    private string? ToastPicture(GrowthStage stage, Mood mood)
    {
        if (_sprites is null)
        {
            return null;
        }

        var key = (stage, mood, _sprites.Version);
        if (!_toastPictures.TryGetValue(key, out var path) || (path is not null && !File.Exists(path)))
        {
            path = ToastArt.Save(_sprites.Sprite(stage, mood), $"{stage}-{mood}".ToLowerInvariant());
            _toastPictures[key] = path;
        }

        return path;
    }

    /// <summary>What carries a confirmed fix out.</summary>
    private static IAppActions CreateActions(AppOptions options, SproutSettings settings, bool simulate)
    {
        if (simulate && options.ActOn is null)
        {
            // Made-up culprits get pretended fixes: nothing on this PC changes.
            return new SimulatedAppActions();
        }

        // The real thing, with the user's never-quit list. Simulate mode keeps its trial
        // runs out of the real history, as it does with the plant.
        var real = new WindowsAppActions(
            WindowsAppActions.CreatePolicy(settings),
            log: simulate ? null : new HistoryActionLog());

        // Trying fixes on a test program: only fixes aimed at that program are real. The rest
        // of a simulated screen (servers, the bin, caches) is made up and stays pretended.
        return simulate && options.ActOn is { } target
            ? new ActOnActions(new AppId(Path.GetFullPath(target)), real, new SimulatedAppActions())
            : real;
    }

    /// <summary>The report: this PC's history and folders, or simulate mode's made-up week.</summary>
    private ReportController CreateReport(SproutSettings settings, bool simulate)
    {
        IReportData data = _simulated is { } simulated
            ? new SimulatedReportData(() => simulated.Now, () => simulated.Current)
            : new LiveReportData(settings.CleanupScanFolders);

        return new ReportController(
            data,
            settings.PlantName,
            WindowsAppActions.CreatePolicy(settings),
            () => WindowsTheme.WantsDark(settings.Appearance),
            _sprites!.Sprite,
            ReportIcon);
    }

    /// <summary>The report's title-bar and taskbar icon: the tray's healthy plant.</summary>
    private ImageSource? ReportIcon()
    {
        try
        {
            return _sprites?.Library.TrayIconFile(Mood.Thriving, TaskbarTheme.Dark) is { } file
                ? System.Windows.Media.Imaging.BitmapFrame.Create(
                    new Uri(file),
                    System.Windows.Media.Imaging.BitmapCreateOptions.None,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad)
                : null;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException or ArgumentException)
        {
            return null;
        }
    }

    private void OnFixCompleted(FixOffer fix, ActionResult result)
    {
        if (result.Succeeded)
        {
            _monitor?.RecordFix(fix); // the plant grows a little, and the gauges catch up
            _nudgeService?.RecordFix();
        }
        else
        {
            _monitor?.SampleNow();
        }

        _report?.AfterFix(fix); // a server gone, an emptier bin, a new line under "Fixes you ran"
    }

    private void RegisterHotkey(SproutSettings settings)
    {
        if (!HotkeyGesture.TryParse(settings.Hotkey, out var gesture))
        {
            _viewModel!.SetFooterNote("No hotkey set");
            AppLog.Write("The hotkey in settings.json was not understood: " + settings.Hotkey);
            return;
        }

        _hotkey = new GlobalHotkey();
        _hotkey.Pressed += OpenFlyout;
        _viewModel!.SetFooterNote(_hotkey.TryRegister(gesture)
            ? gesture.ToString()
            : $"{gesture} is used by another app");
    }

    /// <summary>
    /// Starting up and drawing the flyout or the confirm dialog touch far more memory than
    /// sitting in the tray needs. A little while after each, hand the unused part back to Windows.
    /// </summary>
    private void TrimMemorySoon(bool cancel)
    {
        _trimTimer ??= new DispatcherTimer(TrimDelay, DispatcherPriority.Background, (_, _) =>
        {
            _trimTimer!.Stop();
            if (_flyout?.IsVisible != true && _fixes?.IsOpen != true && _report?.IsOpen != true)
            {
                using var process = Process.GetCurrentProcess();
                NativeMethods.SetProcessWorkingSetSize(process.Handle, -1, -1);
            }
        }, Dispatcher);

        _trimTimer.Stop();
        if (!cancel)
        {
            _trimTimer.Start();
        }
    }

    private void OpenFlyout() => _flyout?.Open();

    private void OpenReport()
    {
        // Whoever opens the report sees the problem there: no need to nudge about it as well.
        _nudgeService?.Acknowledge();
        _report?.Open(_latest);
    }

    /// <summary>While the flyout or the report is on screen the readings should feel live.</summary>
    private void UpdateAttention() =>
        _monitor?.SetFlyoutOpen(_flyoutOpen || _report?.IsOpen == true);

    /// <summary>Just before the flyout shows: bring it up to date.</summary>
    private void OnFlyoutOpening()
    {
        if (_viewModel is null || _sprites is null)
        {
            return;
        }

        // Opening is a good moment to notice swapped art.
        _sprites.RefreshIfChanged();
        _artCheckedAt = Environment.TickCount64;

        // Whoever opens the flyout sees the problem there: no need to nudge about it as well.
        _nudgeService?.Acknowledge();

        if (_latest is { } latest)
        {
            _viewModel.Apply(latest);
            _tray?.Show(latest.Result.Mood, _viewModel.State.Tooltip);
        }
    }

    private void OnHealth(HealthUpdate update)
    {
        if (_viewModel is null || _tray is null || _sprites is null || _flyout is null)
        {
            return;
        }

        _latest = update;
        if (Environment.TickCount64 - _artCheckedAt >= ArtCheckInterval.TotalMilliseconds)
        {
            _artCheckedAt = Environment.TickCount64;
            _sprites.RefreshIfChanged();
        }

        // The flyout only needs feeding while someone can see it. The tray always does.
        if (_flyout.IsVisible)
        {
            _viewModel.Apply(update);
        }

        _tray.Show(update.Result.Mood, FlyoutState.From(update, _plantName).Tooltip);
        _report?.OnHealth(update);
        _nudgeService?.OnHealth(
            update,
            userIsLooking: _flyout.IsVisible || _fixes?.IsOpen == true || _report?.IsActive == true);

        if (_openWhenReady)
        {
            _openWhenReady = false;
            OpenFlyout();
        }

        if (_openReportWhenReady)
        {
            _openReportWhenReady = false;
            OpenReport();
        }
    }
}