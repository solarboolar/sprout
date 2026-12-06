using System.Windows.Input;
using Sprout.App;
using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.App.Tray;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Windows.Tests.App;

/// <summary>The small rules around the tray app: command line, hotkey text, pacing, pausing.</summary>
public class AppPiecesTests
{
    [Fact]
    public void A_normal_launch_has_no_options()
    {
        Assert.Equal(new AppOptions(), AppOptions.Parse([]));
    }

    [Fact]
    public void Simulate_can_start_in_a_mood_and_stage()
    {
        var options = AppOptions.Parse(["--simulate", "root-bound", "--stage", "bloom", "--open", "--keep-open"]);

        Assert.True(options.Simulate);
        Assert.Equal(Mood.RootBound, options.Mood);
        Assert.Equal(GrowthStage.Bloom, options.Stage);
        Assert.True(options.OpenFlyout);
        Assert.True(options.KeepOpen);
    }

    [Fact]
    public void Simulate_without_a_mood_does_not_swallow_the_next_option()
    {
        var options = AppOptions.Parse(["--simulate", "--open"]);

        Assert.True(options.Simulate);
        Assert.Null(options.Mood);
        Assert.True(options.OpenFlyout);
    }

    [Fact]
    public void Keep_open_is_for_simulate_mode_only()
    {
        Assert.False(AppOptions.Parse(["--keep-open"]).KeepOpen);
    }

    [Fact]
    public void Snapshot_implies_simulate()
    {
        var options = AppOptions.Parse(["--snapshot", "pictures"]);

        Assert.Equal("pictures", options.SnapshotFolder);
        Assert.True(options.Simulate);
    }

    [Fact]
    public void Unknown_arguments_are_ignored()
    {
        Assert.Equal(new AppOptions(), AppOptions.Parse(["--nonsense", "wilted"]));
    }

    [Theory]
    [InlineData("Ctrl+Alt+H", HotkeyModifiers.Control | HotkeyModifiers.Alt, Key.H, "Ctrl+Alt+H")]
    [InlineData("control + shift + f9", HotkeyModifiers.Control | HotkeyModifiers.Shift, Key.F9, "Ctrl+Shift+F9")]
    [InlineData("Win+Alt+7", HotkeyModifiers.Win | HotkeyModifiers.Alt, Key.D7, "Alt+Win+7")]
    [InlineData("alt+space", HotkeyModifiers.Alt, Key.Space, "Alt+Space")]
    public void Hotkey_text_is_understood(string text, object modifiers, Key key, string shown)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal((HotkeyModifiers)modifiers, gesture.Modifiers);
        Assert.Equal(key, gesture.Key);
        Assert.Equal(shown, gesture.ToString());
        Assert.NotEqual(0u, gesture.VirtualKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("H")] // a bare letter would take that key away from typing
    [InlineData("Shift+H")] // so would Shift plus a letter
    [InlineData("Ctrl+Alt")] // no key
    [InlineData("Ctrl+H+J")] // two keys
    [InlineData("Ctrl+Alt+65")] // a number is not a key name
    [InlineData("Ctrl+Alt+Banana")]
    [InlineData("Ctrl+Alt+LeftShift")]
    public void Hotkey_text_that_makes_no_sense_is_refused(string? text)
    {
        Assert.False(HotkeyGesture.TryParse(text, out _));
    }

    [Fact]
    public void The_default_hotkey_in_settings_is_understood()
    {
        Assert.True(HotkeyGesture.TryParse(new Sprout.Core.Settings.SproutSettings().Hotkey, out var gesture));
        Assert.Equal("Ctrl+Alt+H", gesture.ToString());
    }

    [Fact]
    public void Sampling_slows_down_only_when_all_is_well_and_nobody_is_looking()
    {
        var thriving = FlyoutStateTests.UpdateFor(Mood.Thriving).Result;
        var wilted = FlyoutStateTests.UpdateFor(Mood.Wilted).Result;
        var watching = thriving with
        {
            Vitals = [new VitalStatus(Vital.Heat, VitalLevel.Watch, "CPU at 90%"), .. thriving.Vitals.Where(v => v.Vital != Vital.Heat)],
        };

        Assert.Equal(SamplingCadence.Relaxed, SamplingCadence.Next(thriving, flyoutOpen: false));
        Assert.Equal(SamplingCadence.Attentive, SamplingCadence.Next(thriving, flyoutOpen: true));
        Assert.Equal(SamplingCadence.Attentive, SamplingCadence.Next(wilted, flyoutOpen: false));
        Assert.Equal(SamplingCadence.Attentive, SamplingCadence.Next(watching, flyoutOpen: false));
    }

    [Fact]
    public void The_relaxed_pace_never_makes_the_mood_engine_lose_track_of_time()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), SamplingCadence.Attentive);
        Assert.True(SamplingCadence.Relaxed < new MoodEngineOptions().MaxSampleGap);
    }

    [Fact]
    public void Not_now_hides_one_problem_for_a_while()
    {
        var pressed = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);
        var snooze = new ProblemSnooze("Wilted|browser.exe", pressed);

        Assert.True(NotNowPolicy.StillHidden(snooze, "Wilted|browser.exe", pressed));
        Assert.True(NotNowPolicy.StillHidden(snooze, "Wilted|browser.exe", pressed + NotNowPolicy.HideFor - TimeSpan.FromSeconds(1)));
        Assert.False(NotNowPolicy.StillHidden(snooze, "Wilted|browser.exe", pressed + NotNowPolicy.HideFor));
        Assert.False(NotNowPolicy.StillHidden(snooze, "Wilted|chat.exe", pressed));
        Assert.False(NotNowPolicy.StillHidden(snooze, "Scorched|browser.exe", pressed));
    }

    [Fact]
    public void The_first_tray_click_ever_opens_the_flyout()
    {
        // Never closed by focus loss: nothing to guard against, however long Windows has been up.
        Assert.False(FlyoutWindow.ClosedJustNow(nowMs: 0, closedByFocusLossAtMs: null));
        Assert.False(FlyoutWindow.ClosedJustNow(nowMs: long.MaxValue, closedByFocusLossAtMs: null));
    }

    [Fact]
    public void The_click_that_closed_the_flyout_does_not_open_it_again()
    {
        Assert.True(FlyoutWindow.ClosedJustNow(nowMs: 10_050, closedByFocusLossAtMs: 10_000));
        Assert.False(FlyoutWindow.ClosedJustNow(nowMs: 10_300, closedByFocusLossAtMs: 10_000));
        Assert.False(FlyoutWindow.ClosedJustNow(nowMs: 60_000, closedByFocusLossAtMs: 10_000));
    }

    [Fact]
    public void Pausing_nudges_lasts_an_hour_and_can_be_ended_early()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero));
        var nudges = new NudgePause(clock);
        Assert.False(nudges.IsPaused);

        nudges.Pause();
        Assert.True(nudges.IsPaused);
        Assert.Equal(clock.Now + TimeSpan.FromHours(1), nudges.Until);

        clock.Advance(TimeSpan.FromMinutes(59));
        Assert.True(nudges.IsPaused);

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(nudges.IsPaused);

        nudges.Pause();
        nudges.Resume();
        Assert.False(nudges.IsPaused);
    }

    [Theory]
    [InlineData(Mood.Thriving)]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    [InlineData(Mood.RootBound)]
    public void Simulate_mode_shows_the_chosen_mood_at_once(Mood mood)
    {
        using var sampler = new SimulatedSampler(mood);

        Assert.Equal(mood, sampler.Sample(TimeSpan.Zero).Result.Mood);
    }

    [Fact]
    public void Simulate_mode_can_switch_between_moods_including_back_to_thriving()
    {
        using var sampler = new SimulatedSampler(Mood.Scorched);
        Assert.Equal(Mood.Scorched, sampler.Sample(TimeSpan.FromSeconds(5)).Result.Mood);

        sampler.Force(Mood.Drowsy);
        Assert.Equal(Mood.Drowsy, sampler.Sample(TimeSpan.FromSeconds(5)).Result.Mood);
        Assert.Equal(Mood.Drowsy, sampler.Current);

        sampler.Force(Mood.Thriving);
        Assert.Equal(Mood.Thriving, sampler.Sample(TimeSpan.FromSeconds(5)).Result.Mood);
        Assert.Equal(Mood.Thriving, sampler.Sample(TimeSpan.FromSeconds(5)).Result.Mood);
    }

    [Fact]
    public void A_second_sprout_is_turned_away_and_can_ask_the_first_to_open()
    {
        var scope = "Test" + Guid.NewGuid().ToString("N");
        using var first = SingleInstance.TryAcquire(scope);
        Assert.NotNull(first);

        using var opened = new ManualResetEventSlim();
        first.Listen(opened.Set);

        // A mutex belongs to a thread, so the "second launch" has to come from another one.
        SingleInstance? second = null;
        var launch = new Thread(() =>
        {
            second = SingleInstance.TryAcquire(scope);
            if (second is null)
            {
                SingleInstance.SignalExisting(scope);
            }
        });
        launch.Start();
        launch.Join();

        Assert.Null(second);
        Assert.True(opened.Wait(TimeSpan.FromSeconds(5)), "the first instance was asked to open its flyout");
    }
}
