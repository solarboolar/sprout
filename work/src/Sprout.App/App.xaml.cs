using System.Windows;
using Sprout.App.Dev;
using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.App.Plant;
using Sprout.App.Settings;
using Sprout.App.Sprites;
using Sprout.App.Tray;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Settings;
using Sprout.Core.Time;

namespace Sprout.App;

/// <summary>
/// Puts the pieces together: sensors and mood engine on a background loop, the tray icon,
/// the flyout, the hotkey. There is no main window.
/// </summary>
public partial class App : Application
{
    private static readonly TimeSpan ArtCheckInterval = TimeSpan.FromMinutes(1);

    private SingleInstance? _instance;
    private SpriteImages? _sprites;
    private FlyoutViewModel? _viewModel;
    private FlyoutWindow? _flyout;
    private TrayController? _tray;
    private HealthMonitor? _monitor;
    private GlobalHotkey? _hotkey;
    private SimulatedSampler? _simulated;
    private long _artCheckedAt;
    private bool _openWhenReady;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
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
        _flyout.OpenChanged += open => _monitor.SetFlyoutOpen(open);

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

        var simulated = new SimulatedSampler(options.Mood ?? Mood.Thriving);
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

    private void OpenFlyout()
    {
        if (_flyout is null || _viewModel is null || _sprites is null)
        {
            return;
        }

        // Opening is a good moment to notice swapped art.
        if (_sprites.RefreshIfChanged())
        {
            _viewModel.ReloadSprite();
            _tray?.Show(_viewModel.State.Mood, _viewModel.State.Tooltip);
        }

        _artCheckedAt = Environment.TickCount64;
        _flyout.Open();
    }

    private void OnHealth(HealthUpdate update)
    {
        if (_viewModel is null || _tray is null || _sprites is null)
        {
            return;
        }

        if (Environment.TickCount64 - _artCheckedAt >= ArtCheckInterval.TotalMilliseconds)
        {
            _artCheckedAt = Environment.TickCount64;
            _sprites.RefreshIfChanged();
        }

        _viewModel.Apply(update);
        _tray.Show(update.Result.Mood, _viewModel.State.Tooltip);

        if (_openWhenReady)
        {
            _openWhenReady = false;
            OpenFlyout();
        }
    }
}
