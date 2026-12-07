using System.Windows.Media.Animation;
using Sprout.Core.Moods;

namespace Sprout.App.Flyout;

/// <summary>
/// How far and how slowly the plant sways while the flyout is open. A sway always starts
/// upright, so the plant never appears already leaning, and it stays small: a houseplant
/// in a light draught, not one in a gale.
/// </summary>
/// <param name="Degrees">The furthest lean to either side.</param>
/// <param name="SwingSeconds">How long one swing from one side across to the other takes.</param>
internal readonly record struct IdleSway(double Degrees, double SwingSeconds)
{
    /// <summary>The widest any idle sway may lean. The pat wiggle is a separate, livelier move.</summary>
    public const double WidestDegrees = 2;

    /// <summary>The sway for a mood, or null for the moods that breathe instead (Scorched, Drowsy).</summary>
    public static IdleSway? For(Mood mood) => mood switch
    {
        Mood.Thriving => new IdleSway(1.5, 3.4),
        Mood.Wilted => new IdleSway(0.8, 4.6),   // drooping: barely moves, and slowly
        Mood.RootBound => new IdleSway(0.6, 2.4), // cramped: little room to move
        _ => null,
    };

    /// <summary>
    /// The sway as one endless loop: upright, out to one side, across to the other, back to
    /// upright. Each pass ends exactly where the next begins, so the loop has no seam.
    /// </summary>
    public DoubleAnimationUsingKeyFrames ToAnimation(int framesPerSecond)
    {
        var half = SwingSeconds / 2;
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromSeconds(2 * SwingSeconds),
            RepeatBehavior = RepeatBehavior.Forever,
        };

        // Together the three eased stretches make one smooth wave that starts at upright.
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, At(0)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(Degrees, At(half), Sine(EasingMode.EaseOut)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(-Degrees, At(half + SwingSeconds), Sine(EasingMode.EaseInOut)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(0, At(2 * SwingSeconds), Sine(EasingMode.EaseIn)));

        Timeline.SetDesiredFrameRate(animation, framesPerSecond);
        return animation;
    }

    private static KeyTime At(double seconds) => KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds));

    private static SineEase Sine(EasingMode mode) => new() { EasingMode = mode };
}
