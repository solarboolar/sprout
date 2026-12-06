using System.Globalization;
using System.Windows.Controls;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Sprout.App.Flyout;
using Sprout.App.Interop;
using Sprout.App.Sprites;
using Sprout.Core.Growth;
using Sprout.Core.Moods;

namespace Sprout.App.Tray;

/// <summary>
/// The tray icon: Sprout's face on the taskbar. Left click (or Enter) opens the flyout,
/// right click opens the menu, and the tooltip is the name plus a one-line status.
/// </summary>
internal sealed class TrayController : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly SpriteImages _sprites;
    private readonly NudgePause _nudges;
    private readonly MenuItem _pauseItem;
    private readonly List<(MenuItem Item, Mood Mood)> _moodItems = [];
    private readonly List<(MenuItem Item, GrowthStage Stage)> _stageItems = [];
    private MenuItem? _quietItem;
    private System.Drawing.Icon? _current;
    private (Mood Mood, TaskbarTheme Taskbar, int Size, int ArtVersion)? _shown;
    private string? _tooltip;

    /// <param name="simulate">Adds a Simulate submenu for picking moods and growth stages.</param>
    public TrayController(SpriteImages sprites, NudgePause nudges, string plantName, bool simulate)
    {
        _sprites = sprites;
        _nudges = nudges;

        _pauseItem = new MenuItem();
        _pauseItem.Click += (_, _) => TogglePause();

        var menu = new ContextMenu();
        menu.Items.Add(Item("Open", () => OpenRequested?.Invoke()));
        menu.Items.Add(Item("Report", () => ReportRequested?.Invoke()));
        menu.Items.Add(_pauseItem);
        menu.Items.Add(Item("Settings", () => SettingsRequested?.Invoke()));
        if (simulate)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(SimulateMenu());
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Quit", () => QuitRequested?.Invoke()));
        menu.Opened += (_, _) => RefreshMenu();

        _icon = new TaskbarIcon
        {
            ToolTipText = plantName,
            ContextMenu = menu,
            MenuActivation = PopupActivationMode.RightClick,
            NoLeftClickDelay = true,
        };
        _icon.TrayLeftMouseUp += (_, _) => ToggleRequested?.Invoke();
        _icon.TrayKeyboardSelect += (_, _) => OpenRequested?.Invoke();
        _icon.TrayKeyboardKeySelect += (_, _) => OpenRequested?.Invoke();

        Show(Mood.Thriving, plantName);
        _icon.ForceCreate(enablesEfficiencyMode: false);
    }

    /// <summary>The icon was clicked: open the flyout, or close it if it is open.</summary>
    public event Action? ToggleRequested;

    public event Action? OpenRequested;

    public event Action? ReportRequested;

    public event Action? SettingsRequested;

    public event Action? QuitRequested;

    public event Action<Mood>? SimulateMoodRequested;

    public event Action<GrowthStage>? SimulateStageRequested;

    /// <summary>Simulate mode: pretend an app went full screen (true) or left it (false).</summary>
    public event Action<bool>? SimulateQuietRequested;

    public event Action? SimulateRecapRequested;

    /// <summary>Simulate mode: which mood and stage the menu ticks.</summary>
    public Mood SimulatedMood { get; set; }

    public GrowthStage SimulatedStage { get; set; }

    public bool SimulatedQuiet { get; set; }

    /// <summary>
    /// Shows this mood's icon and tooltip. Does nothing when neither changed, which is the
    /// usual case: Windows is only told when there is something new to draw.
    /// </summary>
    public void Show(Mood mood, string tooltip)
    {
        var wanted = (mood, WindowsTheme.Taskbar(), WindowsTheme.TrayIconSize(), _sprites.Version);
        if (_shown != wanted)
        {
            var icon = _sprites.TrayIcon(mood, wanted.Item2, wanted.Item3);
            if (icon is not null)
            {
                _icon.Icon = icon;
                _current?.Dispose();
                _current = icon;
                _shown = wanted;
            }
        }

        if (_tooltip != tooltip)
        {
            _icon.ToolTipText = tooltip;
            _tooltip = tooltip;
        }
    }

    /// <summary>Where the icon is on screen, in pixels, or null when Windows can't say.</summary>
    public PixelRect? IconRect()
    {
        var identifier = new NOTIFYICONIDENTIFIER
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            guidItem = _icon.Id,
        };

        if (NativeMethods.Shell_NotifyIconGetRect(in identifier, out var rect) != 0
            || rect.Right <= rect.Left
            || rect.Bottom <= rect.Top)
        {
            return null;
        }

        return new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    public void Dispose()
    {
        _icon.Dispose();
        _current?.Dispose();
    }

    private static MenuItem Item(string header, Action onClick)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => onClick();
        return item;
    }

    private MenuItem SimulateMenu()
    {
        var simulate = new MenuItem { Header = "Simulate" };
        foreach (var mood in Enum.GetValues<Mood>())
        {
            var item = Item(FlyoutState.Label(mood), () => SimulateMoodRequested?.Invoke(mood));
            item.IsCheckable = true;
            _moodItems.Add((item, mood));
            simulate.Items.Add(item);
        }

        simulate.Items.Add(new Separator());
        foreach (var stage in Enum.GetValues<GrowthStage>())
        {
            var item = Item(FlyoutState.Label(stage), () => SimulateStageRequested?.Invoke(stage));
            item.IsCheckable = true;
            _stageItems.Add((item, stage));
            simulate.Items.Add(item);
        }

        // For trying notifications: quiet time holds them, and the recap normally waits for evening.
        simulate.Items.Add(new Separator());
        _quietItem = Item("Pretend an app is full screen", () =>
        {
            SimulatedQuiet = !SimulatedQuiet;
            SimulateQuietRequested?.Invoke(SimulatedQuiet);
        });
        _quietItem.IsCheckable = true;
        simulate.Items.Add(_quietItem);
        simulate.Items.Add(Item("Show the daily recap now", () => SimulateRecapRequested?.Invoke()));

        return simulate;
    }

    private void TogglePause()
    {
        if (_nudges.IsPaused)
        {
            _nudges.Resume();
        }
        else
        {
            _nudges.Pause();
        }
    }

    private void RefreshMenu()
    {
        _pauseItem.Header = _nudges.Until is { } until
            ? $"Resume nudges (paused until {until.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)})"
            : "Pause nudges for 1 hour";

        foreach (var (item, mood) in _moodItems)
        {
            item.IsChecked = mood == SimulatedMood;
        }

        foreach (var (item, stage) in _stageItems)
        {
            item.IsChecked = stage == SimulatedStage;
        }

        if (_quietItem is not null)
        {
            _quietItem.IsChecked = SimulatedQuiet;
        }
    }
}
