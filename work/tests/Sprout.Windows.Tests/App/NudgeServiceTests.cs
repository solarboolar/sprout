using Sprout.App.Health;
using Sprout.App.Nudges;
using Sprout.App.Tray;
using Sprout.Core.Actions;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Nudges;
using Sprout.Core.Settings;
using Sprout.Core.Simulation;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// Readings in, notifications out, button presses back in. Windows is replaced by a fake
/// that remembers what it was asked to show.
/// </summary>
public class NudgeServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 3, 10, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_problem_becomes_one_notification_with_three_buttons()
    {
        var rig = new Rig();

        rig.Feed(Mood.Wilted);
        rig.Feed(Mood.Wilted, TimeSpan.FromSeconds(5));

        var toast = Assert.Single(rig.Sender.Shown);
        Assert.Equal("nudge-wilted", toast.Tag);
        Assert.Equal("Fern is wilting", toast.Title);
        Assert.Contains("BigBrowser", toast.Lines[0]);
        Assert.Equal("Fix it asks you first.", toast.Lines[1]);
        Assert.Equal(["Fix it", "Why?", "Not today"], toast.Buttons.Select(button => button.Label));
        Assert.Equal("Fern, wilted", toast.ImageDescription);
        Assert.Null(toast.Attribution);
        Assert.Equal(1, rig.SentCount);
    }

    [Fact]
    public void A_healthy_pc_never_touches_the_notification_system()
    {
        var rig = new Rig();

        rig.Feed(Mood.Thriving);
        rig.Feed(Mood.Thriving, TimeSpan.FromMinutes(1));

        Assert.Equal(0, rig.SendersCreated);
    }

    [Fact]
    public void Fix_it_only_asks_for_the_confirm_step()
    {
        var rig = new Rig();
        rig.Feed(Mood.Wilted);

        rig.Sender.Press("nudge-wilted", ToastAction.Fix);

        // The service has no way to carry a fix out: all it can do is hand the offer on.
        var fix = Assert.IsType<RestartAppFix>(Assert.Single(rig.FixesRequested));
        Assert.Equal(rig.Latest!.Result.Fixes[0].Id, fix.Id);
        Assert.Empty(rig.Opened);
    }

    [Fact]
    public void Fix_it_on_a_stale_notification_shows_how_things_stand_instead()
    {
        var rig = new Rig();
        rig.Feed(Mood.Wilted);

        // The problem went away while the notification sat in the notification centre.
        rig.Feed(Mood.Thriving, TimeSpan.FromMinutes(5));
        rig.Sender.Press("nudge-wilted", ToastAction.Fix);

        Assert.Empty(rig.FixesRequested);
        Assert.Equal(["open"], rig.Opened);
    }

    [Fact]
    public void A_fix_that_is_no_longer_offered_is_not_passed_on()
    {
        var wilted = Reading(Mood.Wilted, Start);
        var nudge = NudgeFor(wilted);
        Assert.NotNull(nudge.Fix);

        Assert.Same(wilted.Result.Fixes[0], NudgeService.FixStillOnOffer(nudge, wilted.Result));
        Assert.Null(NudgeService.FixStillOnOffer(nudge, Reading(Mood.Scorched, Start).Result));
        Assert.Null(NudgeService.FixStillOnOffer(nudge, wilted.Result with { Fixes = [] }));
        Assert.Null(NudgeService.FixStillOnOffer(nudge, null));
        Assert.Null(NudgeService.FixStillOnOffer(null, wilted.Result));
    }

    [Fact]
    public void Why_opens_the_numbers()
    {
        var rig = new Rig();
        rig.Feed(Mood.Scorched);

        rig.Sender.Press("nudge-scorched", ToastAction.Why);

        Assert.Equal(["why"], rig.Opened);
        Assert.Empty(rig.FixesRequested);
    }

    [Fact]
    public void Clicking_the_notification_opens_sprout()
    {
        var rig = new Rig();
        rig.Feed(Mood.Wilted);

        rig.Sender.Press("nudge-wilted", ToastAction.Open);

        Assert.Equal(["open"], rig.Opened);
    }

    [Fact]
    public void Not_today_means_no_more_about_that_problem_today()
    {
        var rig = new Rig();
        rig.Feed(Mood.Wilted);

        rig.Sender.Press("nudge-wilted", ToastAction.NotToday);
        for (var minutes = 1; minutes <= 9 * 60; minutes++)
        {
            rig.Feed(Mood.Wilted, TimeSpan.FromMinutes(minutes));
        }

        Assert.Single(rig.Sender.Shown);
        Assert.Empty(rig.Opened);
        Assert.Empty(rig.FixesRequested);
    }

    [Fact]
    public void Not_today_is_about_one_problem_only()
    {
        var rig = new Rig();
        rig.Feed(Mood.Wilted);
        rig.Sender.Press("nudge-wilted", ToastAction.NotToday);

        rig.Feed(Mood.Scorched, TimeSpan.FromMinutes(1));

        Assert.Equal(["nudge-wilted", "nudge-scorched"], rig.Sender.Shown.Select(toast => toast.Tag));
    }

    [Fact]
    public void A_notification_is_taken_down_when_its_problem_is_over()
    {
        var rig = new Rig();
        rig.Feed(Mood.Wilted);
        Assert.NotNull(rig.Service.Shown);

        rig.Feed(Mood.Thriving, TimeSpan.FromMinutes(2));

        Assert.Equal(["nudge-wilted"], rig.Sender.Removed);
        Assert.Null(rig.Service.Shown);
    }

    [Fact]
    public void Nothing_is_sent_while_nudges_are_paused()
    {
        var rig = new Rig();
        rig.Pause.Pause();

        rig.Feed(Mood.Wilted);
        rig.Feed(Mood.Wilted, TimeSpan.FromMinutes(1));
        Assert.Equal(0, rig.SendersCreated);

        rig.Pause.Resume();
        rig.Feed(Mood.Wilted, TimeSpan.FromMinutes(2));
        Assert.Single(rig.Sender.Shown);
    }

    [Fact]
    public void Nothing_is_sent_while_the_user_is_already_looking()
    {
        var rig = new Rig();

        rig.Feed(Mood.Wilted, userIsLooking: true);

        Assert.Equal(0, rig.SendersCreated);
    }

    [Fact]
    public void A_quiet_time_holds_the_nudge_and_it_follows_only_if_the_problem_remains()
    {
        var rig = new Rig();

        rig.Feed(Mood.Wilted, quiet: true);
        rig.Feed(Mood.Wilted, TimeSpan.FromMinutes(1), quiet: true);
        Assert.Equal(0, rig.SendersCreated);

        // Quiet ends, and the problem is still there once things have settled.
        rig.Feed(Mood.Wilted, TimeSpan.FromMinutes(2));
        rig.Feed(Mood.Wilted, TimeSpan.FromMinutes(3));
        Assert.Single(rig.Sender.Shown);
    }

    [Fact]
    public void A_problem_that_ended_during_quiet_time_is_never_mentioned()
    {
        var rig = new Rig();

        rig.Feed(Mood.Wilted, quiet: true);
        rig.Feed(Mood.Thriving, TimeSpan.FromMinutes(1), quiet: true);
        rig.Feed(Mood.Thriving, TimeSpan.FromMinutes(2));
        rig.Feed(Mood.Thriving, TimeSpan.FromMinutes(3));

        Assert.Equal(0, rig.SendersCreated);
    }

    [Fact]
    public void Seeing_the_problem_another_way_counts_as_a_nudge()
    {
        var rig = new Rig();
        rig.Feed(Mood.Wilted, userIsLooking: true);

        // The flyout was opened, so the user knows.
        rig.Service.Acknowledge();
        rig.Feed(Mood.Wilted, TimeSpan.FromMinutes(1));
        rig.Feed(Mood.Wilted, TimeSpan.FromMinutes(2));

        Assert.Equal(0, rig.SendersCreated);
    }

    [Fact]
    public void Simulated_nudges_say_so()
    {
        var rig = new Rig(simulated: true);

        rig.Feed(Mood.Wilted);

        Assert.Equal("Simulated: these readings are made up", Assert.Single(rig.Sender.Shown).Attribution);
    }

    [Fact]
    public void The_picture_is_the_plant_in_that_mood()
    {
        var rig = new Rig(artFor: (stage, mood) => $"{stage}-{mood}.png");

        rig.Feed(Mood.RootBound, stage: GrowthStage.Bloom);

        Assert.Equal("Bloom-RootBound.png", Assert.Single(rig.Sender.Shown).ImagePath);
    }

    [Fact]
    public void A_nudge_without_a_fix_has_no_fix_button()
    {
        var nudge = new Nudge(Mood.Drowsy, "Fern is getting drowsy", "The battery is low.", null, null, Start);

        Assert.Equal(["Why?", "Not today"], NudgeService.ButtonsFor(nudge).Select(button => button.Label));
    }

    [Fact]
    public void The_recap_is_one_line_with_no_buttons_and_clicking_it_opens_sprout()
    {
        var rig = new Rig();
        rig.Feed(Mood.Thriving);

        rig.Service.ShowRecapNow();

        var recap = Assert.Single(rig.Sender.Shown);
        Assert.Equal(NudgeService.RecapTag, recap.Tag);
        Assert.Equal("Fern's day", recap.Title);
        Assert.Single(recap.Lines);
        Assert.Empty(recap.Buttons);

        rig.Sender.Press(NudgeService.RecapTag, ToastAction.Open);
        Assert.Equal(["open"], rig.Opened);
    }

    [Fact]
    public void The_recap_comes_once_at_the_chosen_time()
    {
        var rig = new Rig(settings: new NudgeSettings { NightlyRecapAt = new TimeOnly(14, 30) });

        for (var minutes = 0; minutes <= 90; minutes++)
        {
            rig.Feed(Mood.Thriving, TimeSpan.FromMinutes(minutes));
        }

        Assert.Equal(NudgeService.RecapTag, Assert.Single(rig.Sender.Shown).Tag);
    }

    [Fact]
    public void The_recap_is_off_unless_a_time_is_chosen()
    {
        var rig = new Rig();

        for (var minutes = 0; minutes <= 10 * 60; minutes += 2)
        {
            rig.Feed(Mood.Thriving, TimeSpan.FromMinutes(minutes));
        }

        Assert.Equal(0, rig.SendersCreated);
    }

    [Fact]
    public void A_fix_that_worked_is_counted_for_the_recap()
    {
        var rig = new Rig();
        for (var minutes = 0; minutes <= 15; minutes++)
        {
            rig.Feed(Mood.Thriving, TimeSpan.FromMinutes(minutes));
        }

        rig.Service.RecordFix();
        rig.Service.ShowRecapNow();

        Assert.Contains("You fixed 1 thing.", Assert.Single(rig.Sender.Shown).Lines[0]);
    }

    [Fact]
    public void Closing_takes_everything_down_and_stops_listening()
    {
        var rig = new Rig();
        rig.Feed(Mood.Wilted);
        var sender = rig.Sender;

        rig.Service.Dispose();
        sender.Press("nudge-wilted", ToastAction.Fix);

        Assert.True(sender.Disposed);
        Assert.Empty(rig.FixesRequested);
        Assert.Empty(rig.Opened);
    }

    private static HealthUpdate Reading(Mood mood, DateTimeOffset at, bool quiet = false, GrowthStage stage = GrowthStage.Sprout)
    {
        var update = FlyoutStateTests.UpdateFor(mood, "Fern", stage);
        return update with
        {
            Result = update.Result with { At = at },
            Snapshot = update.Snapshot with { Quiet = update.Snapshot.Quiet with { FullScreenApp = quiet } },
        };
    }

    private static Nudge NudgeFor(HealthUpdate update)
    {
        var planner = new NudgePlanner("Fern", new NudgeOptions { ShowsFor = TimeSpan.Zero }, TimeZoneInfo.Utc);
        return planner.Decide(update.Result, update.Snapshot.Quiet, new NudgeSettings()).Nudge!;
    }

    /// <summary>A service wired to a fake Windows, with a clock the test moves.</summary>
    private sealed class Rig
    {
        private readonly FakeClock _clock = new(Start);
        private FakeToastSender? _sender;

        public Rig(bool simulated = false, NudgeSettings? settings = null, Func<GrowthStage, Mood, string?>? artFor = null)
        {
            Pause = new NudgePause(_clock);
            Service = new NudgeService(
                new NudgePlanner("Fern", new NudgeOptions { ShowsFor = TimeSpan.Zero }, TimeZoneInfo.Utc),
                settings ?? new NudgeSettings(),
                Pause,
                () =>
                {
                    SendersCreated++;
                    return _sender = new FakeToastSender();
                },
                action => action(),
                "Fern",
                simulated,
                artFor,
                TimeZoneInfo.Utc);
            Service.FixRequested += FixesRequested.Add;
            Service.WhyRequested += () => Opened.Add("why");
            Service.OpenRequested += () => Opened.Add("open");
            Service.Sent += () => SentCount++;
        }

        public NudgeService Service { get; }

        public NudgePause Pause { get; }

        public FakeToastSender Sender => _sender ?? throw new InvalidOperationException("Nothing has been sent yet.");

        public int SendersCreated { get; private set; }

        public int SentCount { get; private set; }

        public List<FixOffer> FixesRequested { get; } = [];

        public List<string> Opened { get; } = [];

        public HealthUpdate? Latest { get; private set; }

        public void Feed(Mood mood, TimeSpan after = default, bool quiet = false, bool userIsLooking = false, GrowthStage stage = GrowthStage.Sprout)
        {
            _clock.Set(Start + after);
            Latest = Reading(mood, Start + after, quiet, stage);
            Service.OnHealth(Latest, userIsLooking);
        }
    }

    private sealed class FakeToastSender : IToastSender
    {
        public event Action<string, ToastAction>? Activated;

        public List<ToastRequest> Shown { get; } = [];

        public List<string> Removed { get; } = [];

        public bool Disposed { get; private set; }

        public void Show(ToastRequest request) => Shown.Add(request);

        public void Remove(string tag) => Removed.Add(tag);

        public void RemoveAll() => Removed.Add("*");

        public void Dispose() => Disposed = true;

        public void Press(string tag, ToastAction action) => Activated?.Invoke(tag, action);
    }
}
