using Sprout.App.Confirm;
using Sprout.App.Dev;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Windows.Actions;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// What the confirm dialog says: for every fix, exactly what will happen, to what, and
/// what could be lost (CLAUDE.md, hard rule 1), and afterwards what really happened.
/// </summary>
public class ConfirmPromptTests
{
    private static readonly AppId App = new(@"C:\Apps\TextEditor\editor.exe");

    public static TheoryData<string> ExampleNames => [.. ConfirmSnapshots.Examples.Select(static example => example.Name)];

    [Theory]
    [MemberData(nameof(ExampleNames))]
    public void Every_fix_says_what_happens_what_could_be_lost_and_names_its_button(string name)
    {
        var fix = ConfirmSnapshots.Examples.Single(example => example.Name == name).Fix;

        var prompt = ConfirmPrompt.For(fix);

        Assert.Same(fix, prompt.Fix);
        Assert.EndsWith("?", prompt.Heading);
        Assert.False(string.IsNullOrWhiteSpace(prompt.WhatHappens));
        Assert.False(string.IsNullOrWhiteSpace(prompt.CouldLose));
        Assert.False(string.IsNullOrWhiteSpace(prompt.RiskLabel));

        // The button says what it does. A bare "OK" or "Yes" would hide it.
        Assert.False(string.IsNullOrWhiteSpace(prompt.ConfirmLabel));
        Assert.DoesNotContain(prompt.ConfirmLabel, new[] { "OK", "Yes", "Confirm", "Continue" });
    }

    [Fact]
    public void There_is_an_example_of_every_kind_of_fix()
    {
        var kinds = typeof(FixOffer).Assembly.GetTypes()
            .Where(static type => type.IsSubclassOf(typeof(FixOffer)) && !type.IsAbstract)
            .ToHashSet();

        Assert.Equal(kinds, ConfirmSnapshots.Examples.Select(static example => example.Fix.GetType()).ToHashSet());
    }

    [Fact]
    public void Quit_names_the_app_its_program_and_the_wait()
    {
        var prompt = ConfirmPrompt.For(new QuitAppFix(App, "TextEditor"));

        Assert.Equal("Quit TextEditor?", prompt.Heading);
        Assert.Equal("Quit TextEditor", prompt.ConfirmLabel);
        Assert.Contains("10 seconds", prompt.WhatHappens);
        Assert.Contains("Nothing is forced", prompt.WhatHappens);
        Assert.Contains("unsaved", prompt.CouldLose);
        Assert.Equal(FixRisk.MayLoseUnsavedWork, prompt.Risk);
        Assert.Contains(prompt.Details, detail => detail.Value == App.ExecutablePath);
        Assert.False(prompt.HasCommand);
    }

    [Fact]
    public void The_wait_in_the_text_is_the_wait_the_actions_really_use()
    {
        var timings = new WindowsAppActionsOptions { QuitWait = TimeSpan.FromSeconds(1) };

        var prompt = ConfirmPrompt.For(new RestartAppFix(App, "TextEditor"), timings);

        Assert.Contains("up to 1 second,", prompt.WhatHappens);
    }

    [Fact]
    public void Force_quit_is_plain_about_losing_unsaved_work()
    {
        var prompt = ConfirmPrompt.For(new ForceQuitAppFix(App, "TextEditor"));

        Assert.Equal(FixRisk.Destructive, prompt.Risk);
        Assert.Equal("Can't be undone", prompt.RiskLabel);
        Assert.Contains("right away", prompt.WhatHappens);
        Assert.Contains("will be lost", prompt.CouldLose);
        Assert.Equal("Force quit TextEditor", prompt.ConfirmLabel);
    }

    [Fact]
    public void Restart_says_it_only_reopens_what_really_closed()
    {
        var prompt = ConfirmPrompt.For(new RestartAppFix(App, "TextEditor"));

        Assert.Contains("opens it again once it has really closed", prompt.WhatHappens);
        Assert.Contains("left as it is", prompt.WhatHappens);
    }

    [Fact]
    public void Emptying_the_bin_shows_how_much_goes_and_that_it_is_for_good()
    {
        var prompt = ConfirmPrompt.For(new EmptyRecycleBinFix(5L * 1024 * 1024, 12));

        Assert.Contains("12 items", prompt.CouldLose);
        Assert.Contains("for good", prompt.CouldLose);
        Assert.Contains(prompt.Details, detail => detail is { Label: "Size", Value: "5 MB" });
        Assert.Contains(prompt.Details, detail => detail is { Label: "Items", Value: "12" });
        Assert.Contains("system drive", prompt.WhatHappens);
    }

    [Fact]
    public void One_item_in_the_bin_reads_naturally()
    {
        Assert.StartsWith("The 1 item in it", ConfirmPrompt.For(new EmptyRecycleBinFix(10, 1)).CouldLose);
    }

    [Fact]
    public void Stopping_a_server_shows_the_port_and_the_process()
    {
        var prompt = ConfirmPrompt.For(new StopServerFix(8080, 1234, "DevServer"));

        Assert.Equal("Stop DevServer on port 8080?", prompt.Heading);
        Assert.Contains(prompt.Details, detail => detail is { Label: "Port", Value: "8080" });
        Assert.Contains(prompt.Details, detail => detail is { Label: "Process ID", Value: "1234" });
        Assert.Contains("ends it right away", prompt.WhatHappens);
    }

    [Fact]
    public void Opening_settings_still_asks_and_says_nothing_is_lost()
    {
        var prompt = ConfirmPrompt.For(new OpenEnergySaverFix());

        Assert.Equal(FixRisk.Safe, prompt.Risk);
        Assert.Equal("Nothing is lost", prompt.RiskLabel);
        Assert.StartsWith("Nothing.", prompt.CouldLose);
        Assert.Empty(prompt.Details);
    }

    [Fact]
    public void A_clean_up_command_is_shown_in_full_with_what_it_clears()
    {
        var known = CleanupCommands.Known.Single(static command => command.Name == "NuGet caches");

        var prompt = ConfirmPrompt.For(known.ToFix());

        Assert.Equal(known.Command, prompt.Command);
        Assert.True(prompt.HasCommand);
        Assert.Contains(known.Clears, prompt.CouldLose);
        Assert.Contains("can't be undone", prompt.CouldLose);
        Assert.Contains("copy it and run it yourself", prompt.WhatHappens);
        Assert.Contains("10 minutes", prompt.WhatHappens);
        Assert.Empty(prompt.Details);
    }

    [Fact]
    public void An_unknown_clean_up_command_is_still_shown_in_full()
    {
        var prompt = ConfirmPrompt.For(new RunCleanupCommandFix("Mystery", "mystery --purge", 2048));

        Assert.Equal("mystery --purge", prompt.Command);
        Assert.Contains("can't be undone", prompt.CouldLose);
        Assert.Contains(prompt.Details, detail => detail is { Label: "Frees about", Value: "2 KB" });
    }

    [Fact]
    public void A_fix_type_added_later_still_gets_an_honest_dialog()
    {
        var prompt = ConfirmPrompt.For(new FutureFix());

        Assert.Equal("Tidy the shelf?", prompt.Heading);
        Assert.Equal("Moves things about.", prompt.WhatHappens);
        Assert.Equal("This can't be undone.", prompt.CouldLose);
        Assert.Equal("Tidy the shelf", prompt.ConfirmLabel);
    }

    // ---- afterwards -----------------------------------------------------------------------

    [Fact]
    public void A_fix_that_worked_says_so_and_offers_nothing_more()
    {
        var outcome = ConfirmOutcome.For(new QuitAppFix(App, "TextEditor"), new(ActionOutcome.Done, "TextEditor closed."));

        Assert.True(outcome.Good);
        Assert.Equal("TextEditor closed.", outcome.Message);
        Assert.False(outcome.HasFollowUp);
    }

    [Theory]
    [InlineData(ActionOutcome.ClosedToTray)]
    [InlineData(ActionOutcome.StillRunning)]
    public void An_app_that_did_not_go_can_be_force_quit_as_a_new_question(ActionOutcome how)
    {
        var outcome = ConfirmOutcome.For(new QuitAppFix(App, "TextEditor"), new(how, "TextEditor is still there."));

        Assert.False(outcome.Good);
        var next = Assert.IsType<ForceQuitAppFix>(outcome.FollowUp);
        Assert.Equal(App, next.App);
        Assert.Equal("Force quit TextEditor…", outcome.FollowUpLabel);
    }

    [Fact]
    public void A_restart_that_did_not_close_offers_force_quit_too()
    {
        var outcome = ConfirmOutcome.For(
            new RestartAppFix(App, "TextEditor"),
            new(ActionOutcome.ClosedToTray, "TextEditor closed its window but is still running. It wasn't restarted."));

        Assert.IsType<ForceQuitAppFix>(outcome.FollowUp);
    }

    [Fact]
    public void An_app_with_a_question_open_is_pointed_out_before_force_quit()
    {
        var outcome = ConfirmOutcome.For(new QuitAppFix(App, "TextEditor"), new(ActionOutcome.StillRunning, "TextEditor is still open."));

        Assert.Contains("Have a look at it first", outcome.Message);
    }

    [Theory]
    [InlineData(ActionOutcome.Refused)]
    [InlineData(ActionOutcome.Failed)]
    public void A_refusal_or_failure_gives_the_reason_and_no_way_around_it(ActionOutcome how)
    {
        var outcome = ConfirmOutcome.For(new QuitAppFix(App, "TextEditor"), new(how, "The reason."));

        Assert.False(outcome.Good);
        Assert.Equal("The reason.", outcome.Message);
        Assert.Null(outcome.FollowUp);
    }

    [Fact]
    public void Only_apps_get_a_force_quit_follow_up()
    {
        var outcome = ConfirmOutcome.For(new StopServerFix(8080, 1, "DevServer"), new(ActionOutcome.StillRunning, "Still listening."));

        Assert.Null(outcome.FollowUp);
        Assert.Equal("Still listening.", outcome.Message);
    }

    private sealed record FutureFix() : FixOffer("Tidy the shelf", "Moves things about.", FixRisk.Destructive)
    {
        public override string Id => "future";
    }
}
