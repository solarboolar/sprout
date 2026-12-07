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
using Sprout.App.Onboarding;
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
/// the flyout, the hotkey, and the settings that all of them follow. There is no main window.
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
    private SettingsController? _settingsWindow;
    private OnboardingWindow? _welcome;
    private IStartupRegistration _startup = new PretendStartup();
    private LivePolicy? _policy;
    private LiveReportData? _liveReport;
    private volatile LiveSampler? _liveSampler;
    private HealthUpdate? _latest;

    /// <summary>The settings as last saved. Replaced, never edited; read from the sampling thread too.</summary>
    private volatile SproutSettings _settings = new();

    /// <summary>The settings file, or null for Sprout's own settings.json.</summary>
    private string? _settingsPath;
    private AppOptions _options = new();
    private bool _simulate;
    private string _plantName = string.Empty;

    /// <summary>Why the hotkey isn't working, for the settings window; null when it is (or none is set).</summary>
    private string? _hotkeyProblem;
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

        var options = _options = AppOptions.Parse(e.Args);
        if (options.Quit)
        {
            // The installer, about to update or remove Sprout: close the one that is running
            // and start nothing.
            Shutdown(QuitRequest.Run() ? 0 : 1);
            return;
        }

        _settingsPath = options.SettingsFile is { } file ? Path.GetFullPath(file) : null;
        var settings = _settings = SettingsStore.Load(_settingsPath);
        var simulate = _simulate = options.Simulate || settings.SimulateMode;
        _sprites = new SpriteImages(SpriteImages.BuiltInFolder);
        _sprites.RefreshIfChanged();

        if (options.SnapshotFolder is { } folder)
        {
            FlyoutSnapshots.Save(folder, settings.PlantName, options.Stage ?? GrowthStage.Sprout, _sprites);
            ConfirmSnapshots.Save(folder, settings.PlantName);
            ReportSnapshots.Save(folder, settings.PlantName, options.Stage ?? GrowthStage.Sprout, _sprites);
            SettingsSnapshots.Save(folder, settings.PlantName, _sprites.Sprite(GrowthStage.Seed, Mood.Thriving), WindowIcon());
            Shutdown();
            return;
        }

        var scope = simulate ? SingleInstance.SimulateScope : SingleInstance.LiveScope;
        _instance = SingleInstance.TryAcquire(scope);
        if (_instance is null)
        {
            // Sprout is already running: ask it to open its flyout and leave. The one that is
            // running may be another copy (an older one, in another folder). Windows should
            // still start this one at sign-in, so the startup entry is put right before leaving.
            if (CreateStartup(simulate, BuildInfo.IsDevBuild) is WindowsStartupRegistration installed)
            {
                installed.Reconcile(settings.StartWithWindows);
            }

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
        _viewModel = new FlyoutViewModel(settings.PlantName, _sprites.Sprite) { IsSimulated = simulate, Movement = settings.PlantMovement };
        _tray = new TrayController(_sprites, nudges, settings.PlantName, simulate);
        _flyout = new FlyoutWindow(_viewModel, _tray.IconRect, WantsDark, options.KeepOpen);

        // One policy for everything that asks "may this be quit?", so a change to the
        // never-quit list reaches the actions and the report at the same moment.
        _policy = new LivePolicy(WindowsAppActions.CreatePolicy(settings));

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
        _fixes = new FixFlow(CreateActions(options, _policy, simulate), WantsDark, settings.PlantName);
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
        _tray.SettingsRequested += OpenSettings;
        _tray.QuitRequested += Shutdown;

        // Settings are saved by their window the moment they change; ApplySettings then
        // brings the running app in line. Simulate mode and development builds never tell
        // Windows to start Sprout.
        _startup = CreateStartup(simulate, BuildInfo.IsDevBuild);
        _settingsWindow = new SettingsController(
            _settingsPath,
            WantsDark,
            _startup,
            simulate,
            showDeveloper: BuildInfo.IsDevBuild || settings.SimulateMode,
            WindowIcon,
            devBuild: BuildInfo.IsDevBuild);
        _settingsWindow.Changed += ApplySettings;
        _settingsWindow.WelcomeRequested += ShowWelcome;
        _settingsWindow.OpenChanged += open => TrimMemorySoon(cancel: open);
        _viewModel.SettingsRequested += OpenSettings;

        RegisterHotkey(settings);
        _instance.Listen(
            () => Dispatcher.BeginInvoke(OpenFlyout),
            () => Dispatcher.BeginInvoke(() => Shutdown())); // the same as Quit in the tray menu

        if (_startup is WindowsStartupRegistration registration)
        {
            // Sprout.exe may have moved since the choice was made, or the entry may still
            // point at another copy.
            var wanted = settings.StartWithWindows;
            Task.Run(() => registration.Reconcile(wanted));
        }

        _openWhenReady = options.OpenFlyout;
        _openReportWhenReady = options.OpenReport;
        _monitor.Start();

        if (ShouldWelcome(settings, options, simulate))
        {
            Dispatcher.BeginInvoke(ShowWelcome, DispatcherPriority.ApplicationIdle);
        }

        if (options.OpenSettings)
        {
            Dispatcher.BeginInvoke(OpenSettings, DispatcherPriority.ApplicationIdle);
        }

        TrimMemorySoon(cancel: false);
    }

    /// <summary>
    /// Who "start with Windows" talks to. Only an installed Sprout tells Windows: simulate
    /// mode is a trial run, and a development build must never end up as the program Windows
    /// starts at sign-in, or take the entry away from the installed Sprout. Both still save
    /// the choice in the settings, and the installed Sprout follows it when it next starts.
    /// </summary>
    internal static IStartupRegistration CreateStartup(bool simulate, bool devBuild) =>
        simulate || devBuild ? new PretendStartup() : new WindowsStartupRegistration();

    /// <summary>
    /// Whether the welcome opens by itself at start: on the first run, once. Simulate mode
    /// reads the real settings.json, so there it only shows when asked for, or when a
    /// settings file of its own was named; a trial run doesn't use up the real first run.
    /// </summary>
    internal static bool ShouldWelcome(SproutSettings settings, AppOptions options, bool simulate) =>
        options.Welcome || (!settings.OnboardingDone && (!simulate || options.SettingsFile is not null));

    protected override void OnExit(ExitEventArgs e)
    {
        _nudgeService?.Dispose(); // takes Sprout's notifications down with it
        if (_simulated is not null)
        {
            // Simulate mode leaves nothing behind in the Start menu.
            _toastIdentity?.Remove();
        }

        _hotkey?.Dispose();
        _welcome?.Close();
        _settingsWindow?.Close();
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
            return new HealthMonitor(CreateLiveSampler, new FilePlantStore(), settings.PlantName);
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

    /// <summary>Called on the sampling thread. Settings changed while the sensors were starting are not lost.</summary>
    private LiveSampler CreateLiveSampler()
    {
        var used = _settings;
        var sampler = new LiveSampler(used);
        _liveSampler = sampler;
        if (_settings is { } now && !ReferenceEquals(now, used))
        {
            sampler.Reconfigure(now);
        }

        return sampler;
    }

    /// <summary>Notifications: the planner decides when, Windows shows them, and every button comes back here.</summary>
    private NudgeService CreateNudges(AppOptions options, SproutSettings settings, bool simulate, NudgePause pause)
    {
        var icon = _sprites!.Library.TrayIconFile(Mood.Thriving, TaskbarTheme.Dark);
        var identity = simulate ? ToastIdentity.Simulated(icon) : ToastIdentity.Live(icon);
        _toastIdentity = identity;

        var nudgeSettings = NudgeSettingsFor(settings);

        // For trying things out: seconds where a real day has minutes.
        var timing = options.FastNudges
            ? new NudgeOptions { ShowsFor = TimeSpan.FromSeconds(5), SettleAfterQuiet = TimeSpan.FromSeconds(5) }
            : null;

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

    /// <summary>The nudge settings as the planner gets them: the user's, plus the --fast-nudges shortcut.</summary>
    private NudgeSettings NudgeSettingsFor(SproutSettings settings) => _options.FastNudges
        ? settings.Nudges with { MinimumGapPerProblem = TimeSpan.FromMinutes(1) }
        : settings.Nudges;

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
    private static IAppActions CreateActions(AppOptions options, IProtectedProcessPolicy policy, bool simulate)
    {
        if (simulate && options.ActOn is null)
        {
            // Made-up culprits get pretended fixes: nothing on this PC changes.
            return new SimulatedAppActions();
        }

        // The real thing, with the user's never-quit list. Simulate mode keeps its trial
        // runs out of the real history, as it does with the plant.
        var real = new WindowsAppActions(policy, log: simulate ? null : new HistoryActionLog());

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
            : _liveReport = new LiveReportData(settings.CleanupScanFolders, settingsPath: _settingsPath);

        return new ReportController(data, settings.PlantName, _policy!, WantsDark, _sprites!.Sprite, WindowIcon);
    }

    /// <summary>Light or dark, by the appearance setting as it is right now.</summary>
    private bool WantsDark() => WindowsTheme.WantsDark(_settings.Appearance);

    /// <summary>The title-bar and taskbar icon of Sprout's windows: the tray's healthy plant.</summary>
    private ImageSource? WindowIcon()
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

    /// <summary>Registers the hotkey from the settings, letting go of the one before it.</summary>
    private void RegisterHotkey(SproutSettings settings)
    {
        _hotkey?.Dispose();
        _hotkey = null;
        _hotkeyProblem = null;

        if (string.IsNullOrWhiteSpace(settings.Hotkey))
        {
            // Cleared in Settings: Sprout opens from its icon only.
            _viewModel!.SetFooterNote("No hotkey set");
            return;
        }

        if (!HotkeyGesture.TryParse(settings.Hotkey, out var gesture))
        {
            _viewModel!.SetFooterNote("No hotkey set");
            _hotkeyProblem = $"Sprout doesn't understand “{settings.Hotkey}” as a shortcut, so none is set. Choose a new one.";
            AppLog.Write("The hotkey in settings.json was not understood: " + settings.Hotkey);
            return;
        }

        _hotkey = new GlobalHotkey();
        _hotkey.Pressed += OpenFlyout;
        if (_hotkey.TryRegister(gesture))
        {
            _viewModel!.SetFooterNote(gesture.ToString());
            return;
        }

        _viewModel!.SetFooterNote($"{gesture} is used by another app");
        _hotkeyProblem = $"{gesture} is already used by another app, so it won't open Sprout. Choose another one.";
    }

    /// <summary>
    /// The saved settings changed: through the settings window, the welcome, or the file
    /// itself. Brings the running app in line, touching only what depends on the part that
    /// changed, so a new name doesn't restart the mood engine and a new limit doesn't
    /// re-register the hotkey.
    /// </summary>
    private void ApplySettings(SproutSettings updated)
    {
        var changed = SettingsChanges.Between(_settings, updated);
        _settings = updated;
        if (changed == SettingsChange.None)
        {
            return;
        }

        if (changed.HasFlag(SettingsChange.PlantName))
        {
            Rename(updated.PlantName);
        }

        if (changed.HasFlag(SettingsChange.Hotkey))
        {
            RegisterHotkey(updated);
            _settingsWindow?.ShowHotkeyProblem(_hotkeyProblem);
        }

        if (changed.HasFlag(SettingsChange.PlantMovement) && _viewModel is { } flyout)
        {
            flyout.Movement = updated.PlantMovement;
        }

        if (changed.HasFlag(SettingsChange.Appearance))
        {
            // The flyout, the confirm dialog and the welcome ask each time they open or come
            // to the front. Windows that may be sitting open follow now.
            _settingsWindow?.FollowTheme();
            _report?.FollowTheme();
        }

        if (changed.HasFlag(SettingsChange.Nudges) && _nudgeService is { } nudges)
        {
            var wanted = NudgeSettingsFor(updated);
            var hadAny = nudges.Settings.Enabled || nudges.Settings.NightlyRecapAt is not null;
            nudges.Settings = wanted;
            if (!hadAny && (wanted.Enabled || wanted.NightlyRecapAt is not null) && _toastIdentity is { } identity)
            {
                // Notifications were all off at start, so Windows hasn't been introduced to Sprout yet.
                Task.Run(identity.EnsureRegistered);
            }
        }

        if (changed.HasFlag(SettingsChange.NeverQuit))
        {
            _policy?.Use(WindowsAppActions.CreatePolicy(updated));
        }

        if (changed.HasFlag(SettingsChange.MoodRules))
        {
            // Simulate mode's moods are made up and follow no limits, so there is nothing to tell there.
            _liveSampler?.Reconfigure(updated);
            _monitor?.SampleNow();
        }

        if (changed.HasFlag(SettingsChange.CleanupScanFolders))
        {
            _liveReport?.UseScanFolders(updated.CleanupScanFolders);
        }

        if ((changed & (SettingsChange.NeverQuit | SettingsChange.CleanupScanFolders)) != 0)
        {
            _report?.Reload();
        }

        if (changed.HasFlag(SettingsChange.StartWithWindows))
        {
            // The user flipped the switch (or answered the welcome): that is the confirmation.
            var done = _startup.Set(updated.StartWithWindows);
            _settingsWindow?.ShowStartupState(_startup.Read(), failed: !done);
        }

        // SimulateMode and LocalSharingEnabled count from the next start; the window says so.
    }

    /// <summary>The plant got a new name: everything that says it follows, and the plant keeps growing as it was.</summary>
    private void Rename(string name)
    {
        _plantName = name;
        _viewModel?.Rename(name, _latest);
        _tray?.Show(
            _latest?.Result.Mood ?? Mood.Thriving,
            _latest is { } latest ? FlyoutState.From(latest, name).Tooltip : name);
        if (_fixes is not null)
        {
            _fixes.PlantName = name;
        }

        if (_nudgeService is not null)
        {
            _nudgeService.PlantName = name;
        }

        _report?.Rename(name);
        _monitor?.Rename(name);
    }

    private void OpenSettings() => _settingsWindow?.Open(_hotkeyProblem);

    /// <summary>The first-run welcome. Also reachable from Settings, for a second look.</summary>
    private void ShowWelcome()
    {
        if (_welcome is { } open)
        {
            open.BringToFront();
            return;
        }

        var viewModel = new OnboardingViewModel(
            _settings,
            SaveFromWelcome,
            _sprites?.Sprite(_latest?.Stage ?? GrowthStage.Seed, Mood.Thriving),
            WindowIcon(),
            windows11: Environment.OSVersion.Version.Build >= 22000,
            simulated: _simulate);
        viewModel.TaskbarSettingsRequested += OpenTaskbarSettings;

        var window = new OnboardingWindow(viewModel, WantsDark, WindowIcon());
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_welcome, window))
            {
                _welcome = null;
            }

            TrimMemorySoon(cancel: false);
        };

        _welcome = window;
        TrimMemorySoon(cancel: true);
        window.Open();
    }

    /// <summary>A step of the welcome was left with Next: save it, then act on it like any other settings change.</summary>
    private SproutSettings? SaveFromWelcome(Func<SproutSettings, SproutSettings> change)
    {
        if (!SettingsStore.TryUpdate(change, out var saved, _settingsPath))
        {
            return null;
        }

        ApplySettings(saved);
        return saved;
    }

    /// <summary>Opens Windows' own taskbar settings, where the tray icons are chosen. Looking is all this does.</summary>
    private static void OpenTaskbarSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = "ms-settings:taskbar", UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            AppLog.Write("Windows could not open its taskbar settings", e);
        }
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
            if (_flyout?.IsVisible != true
                && _fixes?.IsOpen != true
                && _report?.IsOpen != true
                && _settingsWindow?.IsOpen != true
                && _welcome is null)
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