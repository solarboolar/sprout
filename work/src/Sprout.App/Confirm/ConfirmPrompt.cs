using System.Globalization;
using Sprout.Core.Actions;
using Sprout.Windows.Actions;

namespace Sprout.App.Confirm;

/// <summary>One line of "which app, which port, how much", shown under the explanation.</summary>
internal sealed record ConfirmDetail(string Label, string Value);

/// <summary>
/// What the confirm dialog says before a fix runs: what will happen, to what, and what
/// could be lost (CLAUDE.md, hard rule 1). Pure text worked out from the offer, so every
/// fix's wording can be tested without showing a window.
/// </summary>
/// <param name="Heading">The question, e.g. "Quit BigBrowser?".</param>
/// <param name="WhatHappens">Exactly what Sprout will do, in plain words.</param>
/// <param name="CouldLose">What the user could lose. Never empty: "Nothing" is said out loud too.</param>
/// <param name="RiskLabel">The risk in a few words, so it never depends on colour alone.</param>
/// <param name="ConfirmLabel">The button that goes ahead. It names the action; it never just says "OK".</param>
/// <param name="Command">A clean-up command to show in full, with a Copy button. Null for other fixes.</param>
internal sealed record ConfirmPrompt(
    FixOffer Fix,
    string Heading,
    string WhatHappens,
    string CouldLose,
    string RiskLabel,
    IReadOnlyList<ConfirmDetail> Details,
    string ConfirmLabel,
    string? Command = null)
{
    public FixRisk Risk => Fix.Risk;

    public bool HasCommand => Command is not null;

    public bool HasDetails => Details.Count > 0;

    /// <param name="timings">The waits the actions layer really uses, so the text matches what happens.</param>
    public static ConfirmPrompt For(FixOffer fix, WindowsAppActionsOptions? timings = null)
    {
        ArgumentNullException.ThrowIfNull(fix);
        timings ??= new WindowsAppActionsOptions();
        var wait = Duration(timings.QuitWait);

        return fix switch
        {
            QuitAppFix quit => new ConfirmPrompt(
                fix,
                $"Quit {quit.DisplayName}?",
                $"Sprout asks {quit.DisplayName} to close, the same as clicking the X on its windows, then waits up to {wait}. Nothing is forced.",
                $"{quit.DisplayName} may ask about unsaved work. If it closes without asking, anything you haven't saved in it is gone.",
                RiskText(fix.Risk),
                AppDetails(quit.DisplayName, quit.App.ExecutablePath),
                $"Quit {quit.DisplayName}"),

            ForceQuitAppFix force => new ConfirmPrompt(
                fix,
                $"Force quit {force.DisplayName}?",
                $"Sprout ends {force.DisplayName} right away, without asking it to close first.",
                $"Anything you haven't saved in {force.DisplayName} will be lost. It gets no chance to save or to ask you.",
                RiskText(fix.Risk),
                AppDetails(force.DisplayName, force.App.ExecutablePath),
                $"Force quit {force.DisplayName}"),

            RestartAppFix restart => new ConfirmPrompt(
                fix,
                $"Restart {restart.DisplayName}?",
                $"Sprout asks {restart.DisplayName} to close normally, waits up to {wait}, and opens it again once it has really closed. If it doesn't close, it is left as it is.",
                $"{restart.DisplayName} may ask about unsaved work. It may not bring back the same windows, tabs or files.",
                RiskText(fix.Risk),
                AppDetails(restart.DisplayName, restart.App.ExecutablePath),
                $"Restart {restart.DisplayName}"),

            EmptyRecycleBinFix bin => new ConfirmPrompt(
                fix,
                "Empty the Recycle Bin?",
                "Sprout empties the Recycle Bin of the system drive. Other drives are left alone.",
                $"{Items(bin.Items)} in it will be deleted for good. They can't be restored afterwards.",
                RiskText(fix.Risk),
                [new("Items", bin.Items.ToString("N0", CultureInfo.CurrentCulture)), new("Size", WindowsSize(bin.Bytes))],
                "Empty the Recycle Bin"),

            StopServerFix server => new ConfirmPrompt(
                fix,
                $"Stop {server.DisplayName} on port {server.Port}?",
                $"If {server.DisplayName} has a window, Sprout asks it to close. If it has none, Sprout ends it right away.",
                $"Anything connected to port {server.Port} is cut off, and work {server.DisplayName} hasn't saved is lost.",
                RiskText(fix.Risk),
                [
                    new("Program", server.DisplayName),
                    new("Port", server.Port.ToString(CultureInfo.InvariantCulture)),
                    new("Process ID", server.ProcessId.ToString(CultureInfo.InvariantCulture)),
                ],
                $"Stop {server.DisplayName}"),

            OpenEnergySaverFix => new ConfirmPrompt(
                fix,
                "Open energy saver settings?",
                "Sprout opens the Windows Settings page for energy saver. You switch it on there yourself; apps can't do that for you.",
                "Nothing. This only opens a settings page.",
                RiskText(fix.Risk),
                [],
                "Open settings"),

            RunCleanupCommandFix cleanup => new ConfirmPrompt(
                fix,
                $"Clean {cleanup.Name}?",
                $"Sprout runs the command below for you, out of sight, and stops it if it is still going after {Duration(timings.CleanupTimeout)}. You can also copy it and run it yourself.",
                CleanupLoss(cleanup),
                RiskText(fix.Risk),
                cleanup.EstimatedBytes is { } bytes ? [new("Frees about", WindowsSize(bytes))] : [],
                "Run command",
                cleanup.Command),

            // A fix type added later still gets an honest dialog, built from its own description.
            _ => new ConfirmPrompt(
                fix,
                fix.Title + "?",
                fix.Description,
                fix.Risk switch
                {
                    FixRisk.Safe => "Nothing.",
                    FixRisk.MayLoseUnsavedWork => "Unsaved work in the app could be lost.",
                    _ => "This can't be undone.",
                },
                RiskText(fix.Risk),
                [],
                fix.Title),
        };
    }

    public static string RiskText(FixRisk risk) => risk switch
    {
        FixRisk.Safe => "Nothing is lost",
        FixRisk.MayLoseUnsavedWork => "Unsaved work at risk",
        FixRisk.Destructive => "Can't be undone",
        _ => risk.ToString(),
    };

    private static IReadOnlyList<ConfirmDetail> AppDetails(string name, string executablePath) =>
        [new("App", name), new("Program", executablePath)];

    private static string CleanupLoss(RunCleanupCommandFix cleanup)
    {
        foreach (var known in CleanupCommands.Known)
        {
            if (CleanupCommands.IsAllowed(cleanup.Command, [known.Command]))
            {
                return known.Clears + " This can't be undone.";
            }
        }

        return "Whatever this command clears is deleted. This can't be undone.";
    }

    private static string Items(long count) =>
        count == 1 ? "The 1 item" : $"All {count.ToString("N0", CultureInfo.CurrentCulture)} items";

    private static string Duration(TimeSpan time) =>
        time.TotalMinutes >= 1
            ? Plural(time.TotalMinutes, "minute")
            : Plural(time.TotalSeconds, "second");

    private static string Plural(double amount, string unit)
    {
        var text = amount.ToString("0.#", CultureInfo.CurrentCulture);
        return Math.Abs(amount - 1) < 0.05 ? $"{text} {unit}" : $"{text} {unit}s";
    }

    /// <summary>A size the way Windows shows it (1 GB = 1024 MB).</summary>
    internal static string WindowsSize(long bytes)
    {
        const double Kb = 1024, Mb = Kb * 1024, Gb = Mb * 1024;
        var culture = CultureInfo.CurrentCulture;
        return bytes >= Gb ? (bytes / Gb).ToString("0.#", culture) + " GB"
            : bytes >= Mb ? (bytes / Mb).ToString("0", culture) + " MB"
            : bytes >= Kb ? (bytes / Kb).ToString("0", culture) + " KB"
            : bytes.ToString("N0", culture) + " bytes";
    }
}

/// <summary>
/// What the dialog says once a fix has run: what really happened, and the one thing that
/// may sensibly come next. A follow-up is only an offer; it is asked about like any fix.
/// </summary>
/// <param name="Good">True when the fix did what was asked. Decides only the wording and tint.</param>
/// <param name="FollowUp">A next fix to offer, e.g. Force quit after an app hid in the tray.</param>
internal sealed record ConfirmOutcome(string Heading, string Message, bool Good, FixOffer? FollowUp = null)
{
    public bool HasFollowUp => FollowUp is not null;

    /// <summary>The trailing "…" says: this asks again before anything happens.</summary>
    public string? FollowUpLabel => FollowUp is null ? null : FollowUp.Title + "…";

    public static ConfirmOutcome For(FixOffer fix, ActionResult result)
    {
        ArgumentNullException.ThrowIfNull(fix);
        ArgumentNullException.ThrowIfNull(result);

        return result.Outcome switch
        {
            ActionOutcome.Done => new ConfirmOutcome("Done", result.Message, Good: true),

            ActionOutcome.ClosedToTray => new ConfirmOutcome(
                "Still running in the background",
                result.Message,
                Good: false,
                ForceQuitAfter(fix)),

            ActionOutcome.StillRunning => new ConfirmOutcome(
                "Still open",
                ForceQuitAfter(fix) is null
                    ? result.Message
                    : result.Message + " Have a look at it first: it may be waiting for your answer.",
                Good: false,
                ForceQuitAfter(fix)),

            ActionOutcome.Refused => new ConfirmOutcome("Sprout left it alone", result.Message, Good: false),

            _ => new ConfirmOutcome("That didn't work", result.Message, Good: false),
        };
    }

    public static ConfirmOutcome Stopped(FixOffer fix) =>
        new("Stopped", $"“{fix.Title}” was stopped before it finished. Part of it may already have happened.", Good: false);

    /// <summary>Only an app that was asked nicely and didn't go can be offered a force quit.</summary>
    private static ForceQuitAppFix? ForceQuitAfter(FixOffer fix) => fix switch
    {
        QuitAppFix quit => new ForceQuitAppFix(quit.App, quit.DisplayName),
        RestartAppFix restart => new ForceQuitAppFix(restart.App, restart.DisplayName),
        _ => null,
    };
}
