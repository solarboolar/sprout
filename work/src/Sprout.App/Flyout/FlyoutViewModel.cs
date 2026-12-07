using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sprout.App.Health;
using Sprout.Core.Actions;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.App.Flyout;

/// <summary>
/// The flyout's state and buttons. It holds no window and needs no UI thread of its own,
/// so tests can drive it directly.
/// </summary>
internal sealed class FlyoutViewModel : ObservableObject
{
    /// <summary>The space the character gets, in device-independent pixels.</summary>
    private const double SpriteBox = 96;

    private string _plantName;
    private readonly Func<GrowthStage, Mood, ImageSource?> _spriteFor;
    private ProblemSnooze? _snooze;
    private bool _problemHidden;
    private PlantMovement _movement = PlantMovement.Gentle;

    /// <param name="spriteFor">Finds the character's picture; null in tests that don't care about art.</param>
    public FlyoutViewModel(string plantName, Func<GrowthStage, Mood, ImageSource?>? spriteFor = null)
    {
        _plantName = plantName;
        _spriteFor = spriteFor ?? ((_, _) => null);
        State = FlyoutState.Starting(plantName);

        FixCommand = new RelayCommand(Fix);
        WhyCommand = new RelayCommand(ToggleWhy);
        NotNowCommand = new RelayCommand(NotNow);
        ReportCommand = new RelayCommand(OpenReport);
        SettingsCommand = new RelayCommand(OpenSettings);
    }

    /// <summary>
    /// Raised when the user presses Fix. The confirm flow subscribes here; nothing is ever
    /// run from the flyout itself (CLAUDE.md, hard rule 1).
    /// </summary>
    public event Action<FixOffer>? FixRequested;

    /// <summary>Raised when the user presses "Not now" on the problem card.</summary>
    public event Action? NotNowPressed;

    public event Action? ReportRequested;

    public event Action? SettingsRequested;

    public FlyoutState State { get; private set; }

    public ImageSource? Sprite { get; private set; }

    public double SpriteWidth { get; private set; } = SpriteBox;

    public double SpriteHeight { get; private set; } = SpriteBox;

    /// <summary>Simulate mode: the readings are made up, and the flyout says so.</summary>
    public bool IsSimulated { get; init; }

    /// <summary>How much the character moves (the setting). The view follows a change at once.</summary>
    public PlantMovement Movement
    {
        get => _movement;
        set => SetProperty(ref _movement, value);
    }

    /// <summary>Bottom-right corner: the hotkey, or why it isn't working.</summary>
    public string FooterNote { get; private set; } = string.Empty;

    /// <summary>A short line under the card, e.g. when something couldn't be opened.</summary>
    public string? Notice { get; private set; }

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool IsWhyOpen { get; private set; }

    public string WhyButtonText => IsWhyOpen ? "Hide details" : "Why?";

    public bool HasWhy => State.Why is not null;

    /// <summary>The problem card shows unless there is no problem or the user said "Not now".</summary>
    public bool ProblemVisible => State.Problem is not null && !_problemHidden;

    public bool HasFix => State.Problem?.HasFix == true;

    public IRelayCommand FixCommand { get; }

    public IRelayCommand WhyCommand { get; }

    public IRelayCommand NotNowCommand { get; }

    public IRelayCommand ReportCommand { get; }

    public IRelayCommand SettingsCommand { get; }

    /// <summary>Shows a new reading.</summary>
    public void Apply(HealthUpdate update)
    {
        State = FlyoutState.From(update, _plantName);
        _problemHidden = State.Problem is { } problem
            && _snooze is not null
            && NotNowPolicy.StillHidden(_snooze, problem.Key, State.At);

        if (!ProblemVisible || !HasWhy)
        {
            IsWhyOpen = false;
        }

        LoadSprite();
        Refresh();
    }

    /// <summary>The plant got a new name in Settings.</summary>
    /// <param name="latest">The most recent reading, or null before the first one.</param>
    public void Rename(string plantName, HealthUpdate? latest)
    {
        _plantName = plantName;
        if (latest is not null)
        {
            Apply(latest);
            return;
        }

        State = FlyoutState.Starting(plantName);
        Refresh();
    }

    /// <summary>Call after the art on disk changed.</summary>
    public void ReloadSprite()
    {
        LoadSprite();
        Refresh();
    }

    /// <summary>Each time the flyout opens it starts tidy: details closed, old notices gone.</summary>
    public void ResetForOpening()
    {
        IsWhyOpen = false;
        Notice = null;
        Refresh();
    }

    /// <summary>
    /// Opens the numbers behind the mood, as "Why?" on a notification asks for. The user
    /// asked to see this problem, so an earlier "Not now" no longer hides it.
    /// </summary>
    public void ShowWhy()
    {
        if (State.Problem is null || !HasWhy)
        {
            return;
        }

        _snooze = null;
        _problemHidden = false;
        IsWhyOpen = true;
        Refresh();
    }

    public void ShowNotice(string text)
    {
        Notice = text;
        Refresh();
    }

    public void SetFooterNote(string text)
    {
        FooterNote = text;
        Refresh();
    }

    private void Fix()
    {
        if (State.Problem?.Fix is not { } fix)
        {
            return;
        }

        if (FixRequested is { } handler)
        {
            handler(fix);
            return;
        }

        // Only when nothing is listening, which the app never lets happen: say so rather than act.
        ShowNotice($"“{fix.Title}” has to ask you first, and that isn't available right now, so nothing was changed.");
    }

    private void ToggleWhy()
    {
        if (!HasWhy)
        {
            return;
        }

        IsWhyOpen = !IsWhyOpen;
        Refresh();
    }

    private void NotNow()
    {
        if (State.Problem is not { } problem)
        {
            return;
        }

        _snooze = new ProblemSnooze(problem.Key, State.At);
        _problemHidden = true;
        IsWhyOpen = false;
        Notice = null;
        Refresh();
        NotNowPressed?.Invoke();
    }

    private void OpenReport()
    {
        if (ReportRequested is { } handler)
        {
            handler();
            return;
        }

        ShowNotice("The report can't be opened right now.");
    }

    private void OpenSettings()
    {
        if (SettingsRequested is { } handler)
        {
            handler();
            return;
        }

        ShowNotice("Settings can't be opened right now.");
    }

    private void LoadSprite()
    {
        Sprite = _spriteFor(State.Stage, State.Mood);
        if (Sprite is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } bitmap)
        {
            // Pixel art stays sharp only at whole-number scales: 32 px art is shown at 3x.
            var largest = Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            var scale = largest <= SpriteBox ? Math.Floor(SpriteBox / largest) : SpriteBox / largest;
            SpriteWidth = bitmap.PixelWidth * scale;
            SpriteHeight = bitmap.PixelHeight * scale;
        }
    }

    /// <summary>The state is replaced as a whole, so every binding is asked to look again.</summary>
    private void Refresh() => OnPropertyChanged(string.Empty);
}
