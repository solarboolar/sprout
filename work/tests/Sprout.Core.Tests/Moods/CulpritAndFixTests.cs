using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Moods;

public class CulpritAndFixTests : MoodEngineTestBase
{
    private static readonly AppId Explorer = new(@"C:\Windows\explorer.exe");
    private static readonly AppId Terminal = new(@"C:\Program Files\WindowsApps\Terminal\WindowsTerminal.exe");
    private static readonly AppId Self = new(@"C:\Users\me\AppData\Local\Sprout\Sprout.exe");

    [Fact]
    public void Thriving_has_no_culprit_and_no_fixes()
    {
        var result = Update();

        Assert.Equal(Mood.Thriving, result.Mood);
        Assert.Null(result.Culprit);
        Assert.Empty(result.Fixes);
    }

    [Fact]
    public void Wilted_blames_the_app_using_the_most_memory()
    {
        var result = Enter(Mood.Wilted);

        var culprit = Assert.IsType<Culprit>(result.Culprit);
        Assert.Equal(Scenarios.Browser, culprit.App);
        Assert.Equal("BigBrowser", culprit.DisplayName);
        Assert.Contains("7 GB", culprit.Why);
        Assert.Contains("BigBrowser", result.Summary);
    }

    [Fact]
    public void Wilted_offers_to_restart_then_quit_the_culprit()
    {
        var result = Enter(Mood.Wilted);

        Assert.Equal(2, result.Fixes.Count);
        Assert.Equal(new RestartAppFix(Scenarios.Browser, "BigBrowser"), result.Fixes[0]);
        Assert.Equal(new QuitAppFix(Scenarios.Browser, "BigBrowser"), result.Fixes[1]);
    }

    [Fact]
    public void Scorched_blames_the_app_using_the_most_cpu_and_gpu_together()
    {
        SetCpu(96);
        Sensors.Apps =
        [
            App(Scenarios.Browser, "BigBrowser", cpu: 40), // most CPU
            App(Scenarios.Renderer, "VideoTool", cpu: 30, gpu: 60), // most CPU + GPU
            App(Scenarios.Chat, "ChatApp", cpu: 5, gpu: 70),
        ];

        Update();
        var result = Hold(TimeSpan.FromMinutes(5));

        Assert.Equal(Mood.Scorched, result.Mood);
        Assert.Equal(Scenarios.Renderer, result.Culprit!.App);
        Assert.Contains("30%", result.Culprit.Why);
        Assert.Contains("VideoTool", result.Summary);
    }

    [Fact]
    public void Scorched_offers_to_quit_then_restart_the_culprit()
    {
        var result = Enter(Mood.Scorched);

        Assert.Equal(2, result.Fixes.Count);
        Assert.Equal(new QuitAppFix(Scenarios.Renderer, "VideoTool"), result.Fixes[0]);
        Assert.Equal(new RestartAppFix(Scenarios.Renderer, "VideoTool"), result.Fixes[1]);
    }

    [Fact]
    public void Drowsy_blames_the_app_using_the_most_cpu_and_gpu_on_battery()
    {
        var result = Enter(Mood.Drowsy);

        Assert.Equal(Scenarios.Browser, result.Culprit!.App);
        Assert.Contains("18%", result.Culprit.Why);
    }

    [Fact]
    public void Drowsy_offers_energy_saver_first_then_quitting_the_culprit()
    {
        var result = Enter(Mood.Drowsy);

        Assert.Equal(2, result.Fixes.Count);
        Assert.Equal(new OpenEnergySaverFix(), result.Fixes[0]);
        Assert.Equal(new QuitAppFix(Scenarios.Browser, "BigBrowser"), result.Fixes[1]);
    }

    [Fact]
    public void Drowsy_does_not_offer_energy_saver_when_it_is_already_on()
    {
        Scenarios.Apply(Sensors, Mood.Drowsy);
        SetBattery(14, energySaver: true);

        var result = Update();

        Assert.Equal(Mood.Drowsy, result.Mood);
        Assert.DoesNotContain(result.Fixes, f => f is OpenEnergySaverFix);
        Assert.Contains(result.Fixes, f => f is QuitAppFix);
    }

    [Fact]
    public void Drowsy_with_nothing_busy_only_offers_energy_saver()
    {
        Scenarios.Apply(Sensors, Mood.Drowsy);
        Sensors.Apps = [App(Scenarios.Chat, "ChatApp", cpu: 3), App(Scenarios.Editor, "TextEditor", cpu: 1)];

        var result = Update();

        Assert.Null(result.Culprit);
        Assert.Equal(new OpenEnergySaverFix(), Assert.Single(result.Fixes));
    }

    [Fact]
    public void A_small_app_is_not_blamed_for_low_memory()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        Sensors.Apps = [App(Scenarios.Chat, "ChatApp", privateMb: 499), App(Scenarios.Editor, "TextEditor", privateMb: 200)];
        Update();

        var result = Hold(TimeSpan.FromMinutes(5));

        Assert.Equal(Mood.Wilted, result.Mood);
        Assert.Null(result.Culprit);
        Assert.Empty(result.Fixes);
    }

    [Fact]
    public void A_nearly_idle_app_is_not_blamed_for_heat()
    {
        SetCpu(96);
        Sensors.Apps = [App(Scenarios.Chat, "ChatApp", cpu: 6, gpu: 3), App(Scenarios.Editor, "TextEditor", cpu: 2)];
        Update();

        var result = Hold(TimeSpan.FromMinutes(5));

        Assert.Equal(Mood.Scorched, result.Mood);
        Assert.Null(result.Culprit);
        Assert.Empty(result.Fixes);
    }

    [Fact]
    public void The_blame_floors_can_be_changed()
    {
        Engine = new MoodEngine(Clock, options: new MoodEngineOptions { CulpritMinPrivateBytes = 100 * Mb });
        Scenarios.Apply(Sensors, Mood.Wilted);
        Sensors.Apps = [App(Scenarios.Chat, "ChatApp", privateMb: 499)];
        Update();

        Assert.Equal(Scenarios.Chat, Hold(TimeSpan.FromMinutes(5)).Culprit!.App);
    }

    [Fact]
    public void No_apps_at_all_is_handled()
    {
        Scenarios.Apply(Sensors, Mood.Wilted);
        Sensors.Apps = [];
        Update();

        var result = Hold(TimeSpan.FromMinutes(5));

        Assert.Equal(Mood.Wilted, result.Mood);
        Assert.Null(result.Culprit);
        Assert.Empty(result.Fixes);
    }

    [Theory]
    [InlineData(Mood.Wilted)]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    [InlineData(Mood.RootBound)]
    public void Force_quit_is_never_offered_up_front(Mood mood)
    {
        var result = Enter(mood);

        Assert.DoesNotContain(result.Fixes, f => f is ForceQuitAppFix);
        Assert.DoesNotContain(result.Fixes, f => f.Risk == FixRisk.Destructive);
    }

    [Fact]
    public void A_protected_culprit_is_named_but_never_offered_for_quitting()
    {
        foreach (var (app, name) in new[] { (Explorer, "Windows Explorer"), (Terminal, "Terminal"), (Self, "Sprout") })
        {
            Engine = new MoodEngine(Clock);
            Scenarios.Apply(Sensors, Mood.Wilted);
            Sensors.Apps = [App(app, name, privateMb: 9000), App(Scenarios.Chat, "ChatApp", privateMb: 3600)];
            Update();

            var result = Hold(TimeSpan.FromMinutes(5));

            Assert.Equal(Mood.Wilted, result.Mood);
            Assert.Equal(app, result.Culprit!.App);
            Assert.Empty(result.Fixes);
        }
    }

    [Fact]
    public void A_protected_culprit_on_battery_leaves_only_energy_saver()
    {
        Scenarios.Apply(Sensors, Mood.Drowsy);
        Sensors.Apps = [App(Terminal, "Terminal", cpu: 40)];

        var result = Update();

        Assert.Equal(Terminal, result.Culprit!.App);
        Assert.Equal(new OpenEnergySaverFix(), Assert.Single(result.Fixes));
    }

    [Theory]
    [InlineData("browser.exe")]
    [InlineData("BROWSER.EXE")]
    [InlineData("browser")]
    [InlineData(@"c:\apps\bigbrowser\browser.exe")]
    public void Apps_on_the_never_quit_list_are_not_offered_for_quitting(string entry)
    {
        Engine = new MoodEngine(Clock, options: new MoodEngineOptions { NeverQuit = [entry] });

        var result = Enter(Mood.Wilted);

        Assert.Equal(Scenarios.Browser, result.Culprit!.App);
        Assert.Empty(result.Fixes);
    }

    [Fact]
    public void The_never_quit_list_only_covers_the_apps_on_it()
    {
        Engine = new MoodEngine(Clock, options: new MoodEngineOptions { NeverQuit = ["chat.exe", " "] });

        var result = Enter(Mood.Wilted);

        Assert.Equal(Scenarios.Browser, result.Culprit!.App);
        Assert.Equal(2, result.Fixes.Count);
    }

    [Fact]
    public void Fix_ids_are_unique_within_a_result()
    {
        foreach (var mood in new[] { Mood.Wilted, Mood.Scorched, Mood.Drowsy })
        {
            Engine = new MoodEngine(Clock);
            var fixes = Enter(mood).Fixes;

            Assert.NotEmpty(fixes);
            Assert.Equal(fixes.Count, fixes.Select(f => f.Id).Distinct().Count());
        }
    }
}
