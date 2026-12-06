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
using Sprout.App.Plant;
using Sprout.App.Settings;
using Sprout.App.Sprites;
using Sprout.App.Tray;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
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
    private SimulatedSampler? _simulated;
    private HealthUpdate? _latest;
    private string _plantName = string.Empty;
    private DispatcherTimer? _trimTimer;
    private long _artCheckedAt;
    private bool _openWhenReady;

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

        // Fix never acts from the flyout: it opens the confirm dialog, and only a yes there
        // reaches the actions (CLAUDE.md, hard rule 1).
        _fixes = new FixFlow(
            CreateActions(options, settings, simulate),
            () => WindowsTheme.WantsDark(settings.Appearance),
            settings.PlantName);
        _fixes.Completed += OnFixCompleted;
        _fixes.Closed += () => TrimMemorySoon(cancel: false);
        _viewModel.FixRequested += fix => _fixes.Request(fix, near: new WindowInteropHelper(_flyout).Handle);
        _flyout.Opening += OnFlyoutOpening;
        _flyout.OpenChanged += open => _monitor.SetFlyoutOpen(open);
        _flyout.OpenChanged += open => TrimMemorySoon(cancel: open);

        _tray.ToggleRequested += () => _flyout.Toggle();
        _tray.OpenRequested += OpenFlyout;
        _tray.ReportRequested += () =>
        {
            OpenFlyout();
            _viewModel.ReportCommand.Execute(null);
        };
        _tray.SettingsRequested += () =>
        {
            OpenFlyout();
            _viewModel.SettingsCommand.Execute(null);
        };
        _tray.QuitRequested += Shutdown;

        RegisterHotkey(settings);
        _instance.Listen(() => Dispatcher.BeginInvoke(OpenFlyout));

        _openWhenReady = options.OpenFlyout;
        _monitor.Start();
        TrimMemorySoon(cancel: false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _monitor?.Dispose(); // saves the plant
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
        return monitor;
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
        return new WindowsAppActions(
            WindowsAppActions.CreatePolicy(settings),
            log: simulate ? null : new HistoryActionLog());
    }

    private void OnFixCompleted(FixOffer fix, ActionResult result)
    {
        if (result.Succeeded)
        {
            _monitor?.RecordFix(fix); // the plant grows a little, and the gauges catch up
        }
        else
        {
            _monitor?.SampleNow();
        }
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
            if (_flyout?.IsVisible != true && _fixes?.IsOpen != true)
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

        if (_openWhenReady)
        {
            _openWhenReady = false;
            OpenFlyout();
        }
    }
}