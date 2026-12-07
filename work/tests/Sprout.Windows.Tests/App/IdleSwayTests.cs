using System.Windows.Media.Animation;
using Sprout.App.Flyout;
using Sprout.Core.Moods;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The plant's idle sway in the flyout: it starts upright, stays small, and loops without a jump.
/// </summary>
public class IdleSwayTests
{
    public static TheoryData<Mood> SwayingMoods =>
        new(Enum.GetValues<Mood>().Where(mood => IdleSway.For(mood) is not null));

    [Fact]
    public void The_moods_that_breathe_do_not_sway()
    {
        Assert.Null(IdleSway.For(Mood.Scorched));
        Assert.Null(IdleSway.For(Mood.Drowsy));
        Assert.NotNull(IdleSway.For(Mood.Thriving));
    }

    [Theory]
    [MemberData(nameof(SwayingMoods))]
    public void A_sway_starts_upright_and_comes_back_to_upright(Mood mood)
    {
        var frames = FramesFor(mood, out var animation);

        Assert.Equal(0, frames[0].Value);
        Assert.Equal(TimeSpan.Zero, frames[0].KeyTime.TimeSpan);

        // The loop ends where it starts, so repeating it never makes the plant jump.
        Assert.Equal(0, frames[^1].Value);
        Assert.Equal(animation.Duration.TimeSpan, frames[^1].KeyTime.TimeSpan);
        Assert.Equal(RepeatBehavior.Forever, animation.RepeatBehavior);
    }

    [Theory]
    [MemberData(nameof(SwayingMoods))]
    public void A_sway_leans_the_same_small_amount_to_each_side(Mood mood)
    {
        var sway = IdleSway.For(mood)!.Value;
        var frames = FramesFor(mood, out _);

        Assert.Equal(sway.Degrees, frames.Max(frame => frame.Value));
        Assert.Equal(-sway.Degrees, frames.Min(frame => frame.Value));
        Assert.InRange(sway.Degrees, 0.1, IdleSway.WidestDegrees);
    }

    [Theory]
    [MemberData(nameof(SwayingMoods))]
    public void A_sway_is_unhurried(Mood mood)
    {
        var sway = IdleSway.For(mood)!.Value;
        var frames = FramesFor(mood, out var animation);

        Assert.True(sway.SwingSeconds >= 2, "one swing across takes at least two seconds");
        Assert.Equal(TimeSpan.FromSeconds(2 * sway.SwingSeconds), animation.Duration.TimeSpan);

        // Out to one side takes half a swing; across to the other side takes a whole one.
        Assert.Equal(TimeSpan.FromSeconds(sway.SwingSeconds / 2), frames[1].KeyTime.TimeSpan);
        Assert.Equal(TimeSpan.FromSeconds(sway.SwingSeconds), frames[2].KeyTime.TimeSpan - frames[1].KeyTime.TimeSpan);
    }

    private static DoubleKeyFrame[] FramesFor(Mood mood, out DoubleAnimationUsingKeyFrames animation)
    {
        animation = IdleSway.For(mood)!.Value.ToAnimation(framesPerSecond: 24);
        return [.. animation.KeyFrames.Cast<DoubleKeyFrame>()];
    }
}
