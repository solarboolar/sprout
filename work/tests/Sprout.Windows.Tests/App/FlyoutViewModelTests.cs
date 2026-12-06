using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.Core.Actions;
using Sprout.Core.Moods;

namespace Sprout.Windows.Tests.App;

/// <summary>The flyout's buttons: Fix, Why?, Not now, Report and Settings.</summary>
public class FlyoutViewModelTests
{
    [Fact]
    public void Before_the_first_reading_it_says_it_is_looking()
    {
        var viewModel = new FlyoutViewModel("Fern");

        Assert.Equal("Fern", viewModel.State.Name);
        Assert.Empty(viewModel.State.Gauges);
        Assert.False(viewModel.ProblemVisible);
    }

    [Fact]
    public void Fix_only_asks_and_never_acts_on_its_own()
    {
        var viewModel = Showing(Mood.Wilted);

        viewModel.FixCommand.Execute(null);

        // Nothing is wired to carry a fix out yet, so all that happens is a line of text.
        Assert.True(viewModel.HasNotice);
        Assert.Contains("nothing was changed", viewModel.Notice);
    }

    [Fact]
    public void Fix_hands_the_offer_to_whoever_runs_the_confirm_step()
    {
        var viewModel = Showing(Mood.Wilted);
        FixOffer? requested = null;
        viewModel.FixRequested += fix => requested = fix;

        viewModel.FixCommand.Execute(null);

        Assert.IsType<RestartAppFix>(requested);
        Assert.False(viewModel.HasNotice);
    }

    [Fact]
    public void Why_opens_and_closes_the_numbers()
    {
        var viewModel = Showing(Mood.Scorched);
        Assert.False(viewModel.IsWhyOpen);
        Assert.Equal("Why?", viewModel.WhyButtonText);

        viewModel.WhyCommand.Execute(null);
        Assert.True(viewModel.IsWhyOpen);
        Assert.Equal("Hide details", viewModel.WhyButtonText);

        viewModel.WhyCommand.Execute(null);
        Assert.False(viewModel.IsWhyOpen);
    }

    [Fact]
    public void Opening_the_flyout_starts_tidy()
    {
        var viewModel = Showing(Mood.Scorched);
        viewModel.WhyCommand.Execute(null);
        viewModel.ReportCommand.Execute(null);

        viewModel.ResetForOpening();

        Assert.False(viewModel.IsWhyOpen);
        Assert.False(viewModel.HasNotice);
    }

    [Fact]
    public void Not_now_hides_the_card_but_not_the_mood()
    {
        var viewModel = Showing(Mood.Wilted);
        Assert.True(viewModel.ProblemVisible);

        viewModel.NotNowCommand.Execute(null);

        Assert.False(viewModel.ProblemVisible);
        Assert.Equal(Mood.Wilted, viewModel.State.Mood);
        Assert.Equal(VitalLevel.Bad, viewModel.State.Gauges.Single(g => g.Vital == Vital.Memory).Level);
    }

    [Fact]
    public void Not_now_keeps_the_same_problem_hidden_on_the_next_reading()
    {
        var update = FlyoutStateTests.UpdateFor(Mood.Wilted);
        var viewModel = new FlyoutViewModel("Sprout");
        viewModel.Apply(update);
        viewModel.NotNowCommand.Execute(null);

        viewModel.Apply(Later(update, TimeSpan.FromMinutes(5)));

        Assert.False(viewModel.ProblemVisible);
    }

    [Fact]
    public void Not_now_wears_off()
    {
        var update = FlyoutStateTests.UpdateFor(Mood.Wilted);
        var viewModel = new FlyoutViewModel("Sprout");
        viewModel.Apply(update);
        viewModel.NotNowCommand.Execute(null);

        viewModel.Apply(Later(update, NotNowPolicy.HideFor + TimeSpan.FromSeconds(1)));

        Assert.True(viewModel.ProblemVisible);
    }

    [Fact]
    public void Not_now_does_not_hide_a_different_problem()
    {
        var viewModel = Showing(Mood.Wilted);
        viewModel.NotNowCommand.Execute(null);

        viewModel.Apply(FlyoutStateTests.UpdateFor(Mood.Scorched));

        Assert.True(viewModel.ProblemVisible);
        Assert.Equal("VideoTool", viewModel.State.Problem!.Headline);
    }

    [Fact]
    public void Report_and_settings_say_so_when_there_is_nothing_to_open()
    {
        var viewModel = Showing(Mood.Thriving);

        viewModel.ReportCommand.Execute(null);
        Assert.Contains("report", viewModel.Notice, StringComparison.OrdinalIgnoreCase);

        viewModel.SettingsCommand.Execute(null);
        Assert.Contains("Settings", viewModel.Notice);
    }

    [Fact]
    public void Report_and_settings_go_to_their_windows_once_those_exist()
    {
        var viewModel = Showing(Mood.Thriving);
        var opened = new List<string>();
        viewModel.ReportRequested += () => opened.Add("report");
        viewModel.SettingsRequested += () => opened.Add("settings");

        viewModel.ReportCommand.Execute(null);
        viewModel.SettingsCommand.Execute(null);

        Assert.Equal(["report", "settings"], opened);
        Assert.False(viewModel.HasNotice);
    }

    [Fact]
    public void Recovering_closes_the_details()
    {
        var viewModel = Showing(Mood.Wilted);
        viewModel.WhyCommand.Execute(null);

        viewModel.Apply(FlyoutStateTests.UpdateFor(Mood.Thriving));

        Assert.False(viewModel.IsWhyOpen);
        Assert.False(viewModel.ProblemVisible);
    }

    [Fact]
    public void Every_change_tells_the_view_to_look_again()
    {
        var viewModel = new FlyoutViewModel("Sprout");
        var changes = 0;
        viewModel.PropertyChanged += (_, _) => changes++;

        viewModel.Apply(FlyoutStateTests.UpdateFor(Mood.Drowsy));
        viewModel.WhyCommand.Execute(null);
        viewModel.NotNowCommand.Execute(null);

        Assert.Equal(3, changes);
    }

    private static FlyoutViewModel Showing(Mood mood)
    {
        var viewModel = new FlyoutViewModel("Sprout");
        viewModel.Apply(FlyoutStateTests.UpdateFor(mood));
        return viewModel;
    }

    /// <summary>The same reading, as if it had been taken later.</summary>
    private static HealthUpdate Later(HealthUpdate update, TimeSpan by) =>
        update with { Result = update.Result with { At = update.Result.At + by } };
}
