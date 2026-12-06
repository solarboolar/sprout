using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

public class BusyListExclusionTests : MoodEngineTestBase
{
    private sealed class SwitchableBusyList : IBusyList
    {
        public HashSet<AppId> Apps { get; } = [];

        public bool IsAllowedBusy(AppId app, DateTimeOffset now) => Apps.Contains(app);
    }

    private static BusyList Always(params AppId[] apps) =>
        new(apps.Select(a => new BusyAllowance(a, BusyScope.Always, Start)));

    [Fact]
    public void An_app_allowed_to_be_busy_does_not_count_towards_cpu()
    {
        // 96% total, 78% of it from the renderer: only 18% counts.
        Engine = new MoodEngine(Clock, busyList: Always(Scenarios.Renderer));
        Scenarios.Apply(Sensors, Mood.Scorched);

        Update();
        var results = HoldAll(TimeSpan.FromMinutes(10));

        Assert.All(results, r => Assert.Equal(Mood.Thriving, r.Mood));
        Assert.Equal(VitalLevel.Normal, VitalOf(results[^1], Vital.Heat).Level);
    }

    [Fact]
    public void Without_the_allowance_the_same_load_scorches_and_blames_the_app()
    {
        Scenarios.Apply(Sensors, Mood.Scorched);

        Update();
        var result = Hold(TimeSpan.FromMinutes(5));

        Assert.Equal(Mood.Scorched, result.Mood);
        Assert.Equal(Scenarios.Renderer, result.Culprit!.App);
    }

    [Fact]
    public void Scorched_culprit_skips_apps_allowed_to_be_busy()
    {
        Engine = new MoodEngine(Clock, busyList: Always(Scenarios.Renderer));
        SetCpu(99);
        Sensors.Apps =
        [
            App(Scenarios.Renderer, "VideoTool", cpu: 10, gpu: 95), // the busiest, but allowed
            App(Scenarios.Browser, "BigBrowser", cpu: 60, gpu: 5),
            App(Scenarios.Chat, "ChatApp", cpu: 20),
        ];

        Update();
        var result = Hold(TimeSpan.FromMinutes(5));

        Assert.Equal(Mood.Scorched, result.Mood); // 89% still counts
        Assert.Equal(Scenarios.Browser, result.Culprit!.App);
        Assert.DoesNotContain(result.Fixes, f => f.Id.Contains("render.exe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Wilted_culprit_skips_apps_allowed_to_be_busy()
    {
        Engine = new MoodEngine(Clock, busyList: Always(Scenarios.Browser));

        var result = Enter(Mood.Wilted); // memory is still low, whoever is using it

        Assert.Equal(Scenarios.Chat, result.Culprit!.App);
    }

    [Fact]
    public void Drowsy_culprit_skips_apps_allowed_to_be_busy()
    {
        Engine = new MoodEngine(Clock, busyList: Always(Scenarios.Browser));
        Scenarios.Apply(Sensors, Mood.Drowsy);
        Sensors.Apps =
        [
            App(Scenarios.Browser, "BigBrowser", cpu: 18, gpu: 22),
            App(Scenarios.Chat, "ChatApp", cpu: 12),
        ];

        var result = Update();

        Assert.Equal(Mood.Drowsy, result.Mood);
        Assert.Equal(Scenarios.Chat, result.Culprit!.App);
    }

    [Fact]
    public void No_culprit_when_every_candidate_is_allowed_to_be_busy()
    {
        Engine = new MoodEngine(Clock, busyList: Always(Scenarios.Browser, Scenarios.Chat, Scenarios.Editor));

        var result = Enter(Mood.Wilted);

        Assert.Null(result.Culprit);
        Assert.Empty(result.Fixes);
    }

    [Fact]
    public void A_one_hour_allowance_runs_out()
    {
        Engine = new MoodEngine(Clock, busyList: new BusyList([new BusyAllowance(Scenarios.Renderer, BusyScope.OneHour, Start)]));
        Scenarios.Apply(Sensors, Mood.Scorched);

        Update();
        Assert.Equal(Mood.Thriving, Hold(TimeSpan.FromMinutes(60) - Tick).Mood);

        Hold(Tick); // one hour in: the allowance has ended and the timer starts
        Assert.Equal(Mood.Thriving, Hold(Defaults.ScorchedThrottleSustain - Tick).Mood);

        var result = Hold(Tick);
        Assert.Equal(Mood.Scorched, result.Mood);
        Assert.Equal(Scenarios.Renderer, result.Culprit!.App);
    }

    [Fact]
    public void Marking_the_culprit_as_busy_lets_the_mood_recover()
    {
        var busy = new SwitchableBusyList();
        Engine = new MoodEngine(Clock, busyList: busy);
        Enter(Mood.Scorched);

        busy.Apps.Add(Scenarios.Renderer);

        var first = Hold(Tick); // recovery timer starts here
        Assert.Equal(Mood.Scorched, first.Mood);
        Assert.NotEqual(Scenarios.Renderer, first.Culprit?.App);
        Assert.Equal(Mood.Scorched, Hold(Defaults.ScorchedRecoverSustain - Tick).Mood);
        Assert.Equal(Mood.Thriving, Hold(Tick).Mood);
    }

    [Fact]
    public void The_heat_gauge_says_when_busy_apps_are_left_out()
    {
        Engine = new MoodEngine(Clock, busyList: Always(Scenarios.Renderer));
        Scenarios.Apply(Sensors, Mood.Scorched);

        var reason = VitalOf(Update(), Vital.Heat).Reason;

        Assert.Contains("18%", reason);
        Assert.Contains("busy", reason);
    }
}
