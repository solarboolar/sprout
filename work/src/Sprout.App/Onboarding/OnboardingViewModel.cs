using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sprout.App.Tray;
using Sprout.Core.Settings;

namespace Sprout.App.Onboarding;

/// <summary>
/// The first-run welcome: name the plant, choose whether Sprout starts with Windows, and
/// how to keep its icon in view. Three small steps; each one is saved when it is left with
/// Next, so nothing is decided for the user and nothing they confirmed is lost by closing
/// the window early. It holds no window, so tests can drive it directly.
/// </summary>
internal sealed class OnboardingViewModel : ObservableObject
{
    public const int Steps = 3;

    /// <summary>The space the character gets, in device-independent pixels.</summary>
    private const double SpriteBox = 96;

    private readonly Func<Func<SproutSettings, SproutSettings>, SproutSettings?> _save;
    private readonly bool _windows11;
    private SproutSettings _settings;
    private string _typedName;
    private bool _finished;

    /// <param name="save">Applies a change to the saved settings and returns what is now saved, or null when saving failed.</param>
    /// <param name="sprite">The character's picture for the first step, or null.</param>
    /// <param name="trayIcon">Sprout's tray icon, for the picture in the last step, or null.</param>
    /// <param name="windows11">Windows 11 and Windows 10 keep their tray settings in different places.</param>
    public OnboardingViewModel(
        SproutSettings settings,
        Func<Func<SproutSettings, SproutSettings>, SproutSettings?> save,
        ImageSource? sprite = null,
        ImageSource? trayIcon = null,
        bool windows11 = true,
        bool simulated = false)
    {
        _settings = settings;
        _save = save;
        _windows11 = windows11;
        _typedName = settings.PlantName;
        IsSimulated = simulated;
        Sprite = sprite;
        TrayIcon = trayIcon;

        // Asked, never assumed: "yes" is only the suggestion until Next is pressed. Someone
        // looking at the welcome again sees the choice they made.
        StartWithWindows = !settings.OnboardingDone || settings.StartWithWindows;

        if (sprite is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } bitmap)
        {
            // Pixel art stays sharp only at whole-number scales.
            var largest = Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            var scale = largest <= SpriteBox ? Math.Floor(SpriteBox / largest) : SpriteBox / largest;
            SpriteWidth = bitmap.PixelWidth * scale;
            SpriteHeight = bitmap.PixelHeight * scale;
        }

        NextCommand = new RelayCommand(Next);
        BackCommand = new RelayCommand(Back);
        TaskbarSettingsCommand = new RelayCommand(() => TaskbarSettingsRequested?.Invoke());
    }

    /// <summary>The last step was finished: close the window.</summary>
    public event Action? Finished;

    /// <summary>The user wants Windows' own taskbar settings opened.</summary>
    public event Action? TaskbarSettingsRequested;

    /// <summary>The settings as last saved by the welcome.</summary>
    public SproutSettings Settings => _settings;

    public bool IsSimulated { get; }

    public ImageSource? Sprite { get; }

    public double SpriteWidth { get; } = SpriteBox;

    public double SpriteHeight { get; } = SpriteBox;

    public ImageSource? TrayIcon { get; }

    public bool HasTrayIcon => TrayIcon is not null;

    /// <summary>0, 1 or 2.</summary>
    public int Step { get; private set; }

    public string StepText => $"Step {Step + 1} of {Steps}";

    public bool IsNameStep => Step == 0;

    public bool IsStartupStep => Step == 1;

    public bool IsTrayStep => Step == 2;

    public bool CanGoBack => Step > 0;

    public string NextText => Step == Steps - 1 ? "Done" : "Next";

    /// <summary>What is in the name box. Tidied and saved when the step is left with Next.</summary>
    public string PlantName
    {
        get => _typedName;
        set
        {
            _typedName = value ?? string.Empty;
            OnPropertyChanged();
        }
    }

    /// <summary>The name as it will be used from here on.</summary>
    public string Name => _settings.PlantName;

    public bool StartWithWindows { get; set; }

    public bool StartByHand
    {
        get => !StartWithWindows;
        set => StartWithWindows = !value;
    }

    public string StartupTitle => $"Should {Name} start with Windows?";

    public string TrayTitle => $"Keep {Name} in view";

    public string TrayHowTo => _windows11
        ? $"Windows tucks new icons away behind the ^ arrow next to the clock. Click the arrow, then drag {Name}'s icon down onto the taskbar."
        : $"Windows may tuck new icons away behind the ^ arrow next to the clock. Click the arrow, then drag {Name}'s icon down onto the taskbar.";

    public string TraySettingsPath => _windows11
        ? "Or switch it on in Settings, under Personalization, Taskbar, Other system tray icons."
        : "Or switch it on in Settings, under Personalization, Taskbar, Select which icons appear on the taskbar.";

    /// <summary>How to open Sprout, with the user's own shortcut when there is one.</summary>
    public string OpenHowTo => HotkeyGesture.TryParse(_settings.Hotkey, out var gesture)
        ? $"Click the icon to see how the PC is doing, or press {gesture} from anywhere. Right-click it for the report, settings and Quit."
        : "Click the icon to see how the PC is doing. Right-click it for the report, settings and Quit.";

    /// <summary>Set when a step could not be saved.</summary>
    public string? Notice { get; private set; }

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public IRelayCommand NextCommand { get; }

    public IRelayCommand BackCommand { get; }

    public IRelayCommand TaskbarSettingsCommand { get; }

    /// <summary>
    /// The window is going away. If the welcome wasn't finished, it still counts as shown:
    /// it doesn't come back at every start. Steps already left with Next were saved then;
    /// the step that was on screen is not, because nobody confirmed it.
    /// </summary>
    public void Closed()
    {
        if (!_finished && !_settings.OnboardingDone)
        {
            Save(settings => settings with { OnboardingDone = true });
        }
    }

    private void Next()
    {
        switch (Step)
        {
            case 0:
                // An empty box keeps the name the plant already has.
                var name = PlantNames.Clean(_typedName) ?? _settings.PlantName;
                _typedName = name;
                if (name != _settings.PlantName && !Save(settings => settings with { PlantName = name }))
                {
                    break;
                }

                Step = 1;
                break;

            case 1:
                var start = StartWithWindows;
                if (start != _settings.StartWithWindows && !Save(settings => settings with { StartWithWindows = start }))
                {
                    break;
                }

                Step = 2;
                break;

            default:
                if (!_settings.OnboardingDone && !Save(settings => settings with { OnboardingDone = true }))
                {
                    break;
                }

                _finished = true;
                Refresh();
                Finished?.Invoke();
                return;
        }

        Refresh();
    }

    private void Back()
    {
        if (Step > 0)
        {
            Step--;
            Notice = null;
            Refresh();
        }
    }

    private bool Save(Func<SproutSettings, SproutSettings> change)
    {
        if (_save(change) is not { } saved)
        {
            Notice = "Sprout couldn't save that. settings.json may be open in another program.";
            return false;
        }

        Notice = null;
        _settings = saved;
        return true;
    }

    private void Refresh() => OnPropertyChanged(string.Empty);
}
