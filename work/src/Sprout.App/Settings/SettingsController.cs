using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using Microsoft.Win32;
using Sprout.Core;
using Sprout.Core.Settings;

namespace Sprout.App.Settings;

/// <summary>
/// Opens the settings window and connects it to settings.json. Each change the window makes
/// is written to the file at once, and <see cref="Changed"/> tells the app what the file
/// now holds so it can act on it. While the window is closed this holds nothing.
/// </summary>
internal sealed class SettingsController
{
    private readonly string _path;
    private readonly Func<bool> _wantsDark;
    private readonly Func<ImageSource?> _icon;
    private readonly IStartupRegistration _startup;
    private readonly bool _simulated;
    private readonly bool _devBuild;
    private readonly bool _showDeveloper;
    private SettingsWindow? _window;
    private SettingsViewModel? _viewModel;

    /// <param name="path">The settings file; normally Sprout's settings.json.</param>
    /// <param name="startup">Asked what Windows has on record when the window opens. Changing it is the app's job.</param>
    /// <param name="devBuild">A development build: "start with Windows" is saved but Windows isn't told.</param>
    public SettingsController(
        string? path,
        Func<bool> wantsDark,
        IStartupRegistration startup,
        bool simulated,
        bool showDeveloper,
        Func<ImageSource?>? icon = null,
        bool devBuild = false)
    {
        _path = path ?? SproutPaths.SettingsFile;
        _wantsDark = wantsDark;
        _startup = startup;
        _simulated = simulated;
        _showDeveloper = showDeveloper;
        _devBuild = devBuild;
        _icon = icon ?? (() => null);
    }

    /// <summary>
    /// The saved settings changed: through the window, or in the file by some other hand
    /// (noticed when the window comes to the front). Carries what the file now holds.
    /// </summary>
    public event Action<SproutSettings>? Changed;

    /// <summary>"Show the welcome again" was pressed.</summary>
    public event Action? WelcomeRequested;

    public event Action<bool>? OpenChanged;

    public bool IsOpen => _window is not null;

    public nint Handle => _window?.Handle ?? 0;

    /// <summary>The view model of the open window, or null. For tests.</summary>
    internal SettingsViewModel? ViewModel => _viewModel;

    /// <summary>Opens the settings, or brings them to the front when they are already open.</summary>
    /// <param name="hotkeyProblem">Why the shortcut isn't working right now, or null when it is.</param>
    public void Open(string? hotkeyProblem = null)
    {
        if (_window is { } open)
        {
            open.BringToFront();
            return;
        }

        var viewModel = new SettingsViewModel(SettingsStore.Load(_path), Save, new SettingsEnvironment
        {
            IsSimulated = _simulated,
            IsDevBuild = _devBuild,
            ShowDeveloper = _showDeveloper,
            SettingsPath = _path,
            PickProgram = PickProgram,
            PickFolder = PickFolder,
        });
        viewModel.ShowStartupState(_startup.Read());
        viewModel.ShowHotkeyProblem(hotkeyProblem);
        viewModel.WelcomeRequested += () => WelcomeRequested?.Invoke();
        viewModel.OpenDataFolderRequested += OpenDataFolder;
        viewModel.StartupAppsRequested += () => OpenLink("ms-settings:startupapps");

        var window = new SettingsWindow(viewModel, _wantsDark, _icon());
        window.Activated += (_, _) => NoticeOutsideChanges();
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(window, _window))
            {
                _window = null;
                _viewModel = null;
                OpenChanged?.Invoke(false);
            }
        };

        _viewModel = viewModel;
        _window = window;
        window.Open();
        OpenChanged?.Invoke(true);
    }

    public void Close() => _window?.Close();

    /// <summary>The appearance setting changed: an open window follows at once.</summary>
    public void FollowTheme() => _window?.FollowTheme();

    public void ShowHotkeyProblem(string? problem) => _viewModel?.ShowHotkeyProblem(problem);

    public void ShowStartupState(StartupState state, bool failed = false) => _viewModel?.ShowStartupState(state, failed);

    /// <summary>The window's save: write the change, then tell the app.</summary>
    internal SproutSettings? Save(Func<SproutSettings, SproutSettings> change)
    {
        if (!SettingsStore.TryUpdate(change, out var saved, _path))
        {
            return null;
        }

        // Queued, not called: the window first shows what was saved, then the app acts on it
        // and may hand back a note ("that shortcut is used by another app").
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() => Changed?.Invoke(saved));
        return saved;
    }

    /// <summary>
    /// The file may have been edited by hand, or by the report, while the window was in the
    /// background. A file that can't be read right now changes nothing.
    /// </summary>
    private void NoticeOutsideChanges()
    {
        if (_viewModel is not { } viewModel || !SettingsStore.TryLoad(out var onDisk, _path))
        {
            return;
        }

        if (SettingsJson.Serialize(onDisk) != SettingsJson.Serialize(viewModel.Settings))
        {
            viewModel.Load(onDisk);
            Changed?.Invoke(onDisk);
        }
    }

    private string? PickProgram()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a program",
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
            DereferenceLinks = true,
            Multiselect = false,
        };
        return dialog.ShowDialog(_window) == true && !string.IsNullOrWhiteSpace(dialog.FileName) ? dialog.FileName : null;
    }

    private string? PickFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder to search for developer leftovers",
            Multiselect = false,
        };
        return dialog.ShowDialog(_window) == true && !string.IsNullOrWhiteSpace(dialog.FolderName) ? dialog.FolderName : null;
    }

    /// <summary>Shows the folder Sprout keeps its data in. Looking is all this does.</summary>
    private void OpenDataFolder()
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
        {
            OpenLink(folder);
        }
    }

    private static void OpenLink(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            AppLog.Write("Windows could not open " + target, e);
        }
    }
}
