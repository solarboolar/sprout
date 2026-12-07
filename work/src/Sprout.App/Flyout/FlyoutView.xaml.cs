using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.App.Flyout;

/// <summary>
/// What is inside the flyout. A plain control with no window of its own, so it can also be
/// drawn straight to a picture (the --snapshot option and the tests do that).
/// </summary>
internal partial class FlyoutView : UserControl
{
    /// <summary>Pixel art doesn't need 60 frames a second, and fewer frames is less work.</summary>
    private const int FramesPerSecond = 24;

    private bool _idleRunning;
    private Mood? _idleMood;
    private PlantMovement _idleMovement;
    private FlyoutViewModel? _viewModel;

    public FlyoutView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    public bool IsDark { get; private set; }

    /// <summary>The flyout's background, for the window that hosts this view.</summary>
    public Brush WindowBrush => (Brush)FindResource("WindowBrush");

    /// <summary>The outline colour, for the window's own border on Windows 11.</summary>
    public Color OutlineColor => ((SolidColorBrush)FindResource("OutlineBrush")).Color;

    /// <summary>
    /// Windows 11 rounds the window and draws its border itself; then ours would be a second one.
    /// </summary>
    public bool DrawOwnBorder
    {
        get => Root.BorderThickness.Left > 0;
        set
        {
            Root.BorderThickness = new Thickness(value ? 1 : 0);
            Root.CornerRadius = new CornerRadius(value ? 8 : 0);
        }
    }

    public void ApplyTheme(bool dark)
    {
        if (dark == IsDark)
        {
            return;
        }

        IsDark = dark;
        var name = dark ? "Dark" : "Light";
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/Sprout;component/Themes/{name}.xaml", UriKind.Relative),
        };
    }

    /// <summary>Starts the character's gentle idle movement. Call when the flyout is shown.</summary>
    public void StartIdle()
    {
        _idleRunning = true;
        RunIdle();
    }

    /// <summary>Stops all movement. Call when the flyout is hidden: a hidden plant costs nothing.</summary>
    public void StopIdle()
    {
        _idleRunning = false;
        _idleMood = null;
        ClearAnimations();
    }

    /// <summary>The setting for how much the plant moves; gentle when there is nothing to ask.</summary>
    private PlantMovement Movement => _viewModel?.Movement ?? PlantMovement.Gentle;

    /// <summary>
    /// The plant stays still when the user chose that in Settings, and when Windows'
    /// own "animation effects" switch is off.
    /// </summary>
    private bool AnimationsAllowed => Movement != PlantMovement.Off && SystemParameters.ClientAreaAnimation;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = e.NewValue as FlyoutViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_idleRunning || _viewModel is null)
        {
            return;
        }

        var moodChanged = _viewModel.State.Mood != _idleMood;
        if (!moodChanged && _viewModel.Movement == _idleMovement)
        {
            return;
        }

        // The mood changed while the flyout is open: a quick fade, then the new mood's movement.
        // A change of the movement setting alone just starts the new movement.
        if (moodChanged && AnimationsAllowed)
        {
            Character.BeginAnimation(OpacityProperty, Tween(0.35, 1, 0.3, repeat: false));
        }

        RunIdle();
    }

    private void RunIdle()
    {
        ClearAnimations();
        _idleMood = _viewModel?.State.Mood;
        _idleMovement = Movement;
        if (!AnimationsAllowed || _idleMood is not { } mood)
        {
            return;
        }

        if (IdleSway.For(mood, _idleMovement) is { } sway)
        {
            Sway.BeginAnimation(SkewTransform.AngleXProperty, sway.ToAnimation(FramesPerSecond));
            return;
        }

        switch (mood)
        {
            case Mood.Scorched:
                // Panting: quick, shallow breaths.
                Breathe.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(1, 1.035, 0.55));
                break;

            case Mood.Drowsy:
                // Dozing: slow, deep breaths.
                Breathe.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(1, 1.045, 3.2));
                break;
        }
    }

    private void OnPet(object sender, RoutedEventArgs e)
    {
        if (!AnimationsAllowed)
        {
            return;
        }

        // A wiggle and a little hop, then back to idling.
        var wiggle = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(0.7), FillBehavior = FillBehavior.Stop };
        foreach (var (angle, at) in new[] { (8.0, 0.12), (-8.0, 0.28), (5.0, 0.42), (-4.0, 0.56), (0.0, 0.7) })
        {
            wiggle.KeyFrames.Add(new EasingDoubleKeyFrame(angle, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(at)), new SineEase()));
        }

        var hop = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(0.7), FillBehavior = FillBehavior.Stop };
        foreach (var (y, at) in new[] { (-8.0, 0.14), (0.0, 0.3), (-4.0, 0.44), (0.0, 0.58) })
        {
            hop.KeyFrames.Add(new EasingDoubleKeyFrame(y, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(at)), new SineEase()));
        }

        Timeline.SetDesiredFrameRate(wiggle, FramesPerSecond);
        Timeline.SetDesiredFrameRate(hop, FramesPerSecond);
        wiggle.Completed += (_, _) =>
        {
            if (_idleRunning)
            {
                RunIdle();
            }
        };

        ClearAnimations();
        Sway.BeginAnimation(SkewTransform.AngleXProperty, wiggle);
        Hop.BeginAnimation(TranslateTransform.YProperty, hop);
    }

    private void ClearAnimations()
    {
        Sway.BeginAnimation(SkewTransform.AngleXProperty, null);
        Breathe.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Hop.BeginAnimation(TranslateTransform.YProperty, null);
    }

    /// <summary>A smooth back-and-forth between two values, forever unless told otherwise.</summary>
    private static DoubleAnimation Tween(double from, double to, double seconds, bool repeat = true)
    {
        var animation = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            AutoReverse = repeat,
            RepeatBehavior = repeat ? RepeatBehavior.Forever : new RepeatBehavior(1),
            FillBehavior = repeat ? FillBehavior.HoldEnd : FillBehavior.Stop,
        };
        Timeline.SetDesiredFrameRate(animation, FramesPerSecond);
        return animation;
    }
}
