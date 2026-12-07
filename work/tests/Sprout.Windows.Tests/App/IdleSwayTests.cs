using System.ComponentModel;
using System.Windows.Media.Animation;
using Sprout.App.Flyout;
using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The plant's idle sway in the flyout: it starts upright, stays small unless asked for more,
/// loops without a jump, and can be switched off.
/// </summary>
public class IdleSwayTests
{
    /// <summary>Every mood and amount of movement that makes the plant sway.</summary>
    public static TheoryData<Mood, PlantMovement> Sways
    {
        get
        {
            var data = new TheoryData<Mood, PlantMovement>();
            foreach (var movement in Enum.GetValues<PlantMovement>())
            {
                foreach (var mood in Enum.GetValues<Mood>().Where(mood => IdleSway.For(mood, movement) is not null))
                {
                    data.Add(mood, movement);
                }
            }

            return data;
        }
    }

    [Fact]
    public void The_moods_that_breathe_do_not_sway()
    {
        foreach (var movement in Enum.GetValues<PlantMovement>())
        {
            Assert.Null(IdleSway.For(Mood.Scorched, movement));
            Assert.Null(IdleSway.For(Mood.Drowsy, movement));
        }

        Assert.NotNull(IdleSway.For(Mood.Thriving));
    }

    [Fact]
    public void With_movement_off_no_mood_sways()
    {
        Assert.All(Enum.GetValues<Mood>(), mood => Assert.Null(IdleSway.For(mood, PlantMovement.Off)));
    }

    [Fact]
    public void Unless_told_otherwise_the_sway_is_the_gentle_one()
    {
        Assert.All(Enum.GetValues<Mood>(), mood => Assert.Equal(IdleSway.For(mood, PlantMovement.Gentle), IdleSway.For(mood)));
    }

    [Theory]
    [MemberData(nameof(Sways))]
    public void A_sway_starts_upright_and_comes_back_to_upright(Mood mood, PlantMovement movement)
    {
        var frames = FramesFor(mood, movement, out var animation);

        Assert.Equal(0, frames[0].Value);
        Assert.Equal(TimeSpan.Zero, frames[0].KeyTime.TimeSpan);

        // The loop ends where it starts, so repeating it never makes the plant jump.
        Assert.Equal(0, frames[^1].Value);
        Assert.Equal(animation.Duration.TimeSpan, frames[^1].KeyTime.TimeSpan);
        Assert.Equal(RepeatBehavior.Forever, animation.RepeatBehavior);
    }

    [Theory]
    [MemberData(nameof(Sways))]
    public void A_sway_leans_the_same_amount_to_each_side(Mood mood, PlantMovement movement)
    {
        var sway = IdleSway.For(mood, movement)!.Value;
        var frames = FramesFor(mood, movement, out _);

        Assert.Equal(sway.Degrees, frames.Max(frame => frame.Value));
        Assert.Equal(-sway.Degrees, frames.Min(frame => frame.Value));
        Assert.True(sway.Degrees > 0);
    }

    [Theory]
    [MemberData(nameof(Sways))]
    public void A_sway_is_unhurried(Mood mood, PlantMovement movement)
    {
        var sway = IdleSway.For(mood, movement)!.Value;
        var frames = FramesFor(mood, movement, out var animation);

        Assert.True(sway.SwingSeconds >= 1.5, "one swing across takes at least a second and a half");
        Assert.Equal(TimeSpan.FromSeconds(2 * sway.SwingSeconds), animation.Duration.TimeSpan);

        // Out to one side takes half a swing; across to the other side takes a whole one.
        Assert.Equal(TimeSpan.FromSeconds(sway.SwingSeconds / 2), frames[1].KeyTime.TimeSpan);
        Assert.Equal(TimeSpan.FromSeconds(sway.SwingSeconds), frames[2].KeyTime.TimeSpan - frames[1].KeyTime.TimeSpan);
    }

    [Theory]
    [InlineData(Mood.Thriving)]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.RootBound)]
    public void Gentle_is_small_and_lively_is_wider_and_quicker(Mood mood)
    {
        var gentle = IdleSway.For(mood, PlantMovement.Gentle)!.Value;
        var lively = IdleSway.For(mood, PlantMovement.Lively)!.Value;

        Assert.InRange(gentle.Degrees, 0.1, IdleSway.WidestGentleDegrees);
        Assert.True(lively.Degrees > gentle.Degrees);
        Assert.True(lively.SwingSeconds < gentle.SwingSeconds);
    }

    [Fact]
    public void The_flyout_moves_gently_until_told_otherwise_and_announces_a_change()
    {
        var viewModel = new FlyoutViewModel("Sprout");
        var changed = new List<string?>();
        ((INotifyPropertyChanged)viewModel).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal(PlantMovement.Gentle, viewModel.Movement);

        viewModel.Movement = PlantMovement.Off;

        Assert.Equal(PlantMovement.Off, viewModel.Movement);
        Assert.Equal([nameof(FlyoutViewModel.Movement)], changed);
    }

    private static DoubleKeyFrame[] FramesFor(Mood mood, PlantMovement movement, out DoubleAnimationUsingKeyFrames animation)
    {
        animation = IdleSway.For(mood, movement)!.Value.ToAnimation(framesPerSecond: 24);
        return [.. animation.KeyFrames.Cast<DoubleKeyFrame>()];
    }
}
