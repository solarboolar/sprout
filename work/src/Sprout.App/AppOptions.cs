using Sprout.Core.Growth;
using Sprout.Core.Moods;

namespace Sprout.App;

/// <summary>
/// What the command line asked for. Everything here is for development: a normal launch
/// has no arguments.
/// <code>
/// Sprout.exe --simulate            fake sensors, moods picked from the tray menu
/// Sprout.exe --simulate wilted     start in a mood: thriving wilted scorched drowsy rootbound
/// Sprout.exe --simulate --stage bloom --open --keep-open
/// Sprout.exe --snapshot folder     save pictures of the flyout, the confirm dialog, the report,
///                                  the settings and the welcome, then exit
/// Sprout.exe --simulate --report   open the report (made-up week) as soon as there is a reading
/// Sprout.exe --simulate wilted --act-on C:\path\test.exe
///                                  the culprit is that program, and its fixes really run on it
///                                  (every other fix, such as emptying the bin, is still pretended)
/// Sprout.exe --simulate wilted --fast-nudges
///                                  notifications after seconds instead of minutes
/// Sprout.exe --simulate wilted --quiet
///                                  start as if an app were full screen (nudges are held)
/// Sprout.exe --simulate --settings open the settings window at once
/// Sprout.exe --simulate --welcome  show the first-run welcome, even when it was shown before
/// Sprout.exe --simulate --settings-file C:\path\test.json
///                                  read and save the settings in that file instead of the real
///                                  settings.json, so trying things out changes nothing of yours
/// </code>
/// One option is for the installer, not for development:
/// <code>
/// Sprout.exe --quit                close the Sprout that is running, wait until it has gone, exit
/// </code>
/// </summary>
/// <param name="Simulate">Use fake sensors instead of this PC's.</param>
/// <param name="Mood">The simulated mood to start in.</param>
/// <param name="Stage">The simulated growth stage to show.</param>
/// <param name="OpenFlyout">Open the flyout as soon as there is something to show.</param>
/// <param name="KeepOpen">Simulate mode only: the flyout stays open when it loses focus.</param>
/// <param name="SnapshotFolder">Save flyout pictures here and exit.</param>
/// <param name="ActOn">
/// Simulate mode only: the simulated culprit is this program, and confirmed fixes really act
/// on it. Without it, simulate mode only pretends to carry fixes out. For trying the whole
/// flow on a test program; the protected-process rules apply as always.
/// </param>
/// <param name="FastNudges">Simulate mode only: notification waits are seconds instead of minutes.</param>
/// <param name="Quiet">Simulate mode only: start as if an app were full screen.</param>
/// <param name="OpenReport">Open the report as soon as there is something to show.</param>
/// <param name="OpenSettings">Open the settings window at start.</param>
/// <param name="Welcome">Show the first-run welcome at start, whether or not it was shown before.</param>
/// <param name="SettingsFile">Simulate mode only: the settings file to use instead of the real one.</param>
/// <param name="Quit">Start nothing: ask the running Sprout to quit. The installer does this before it updates or removes Sprout.</param>
internal sealed record AppOptions(
    bool Simulate = false,
    Mood? Mood = null,
    GrowthStage? Stage = null,
    bool OpenFlyout = false,
    bool KeepOpen = false,
    string? SnapshotFolder = null,
    string? ActOn = null,
    bool FastNudges = false,
    bool Quiet = false,
    bool OpenReport = false,
    bool OpenSettings = false,
    bool Welcome = false,
    string? SettingsFile = null,
    bool Quit = false)
{
    public static AppOptions Parse(IReadOnlyList<string> args)
    {
        var options = new AppOptions();
        for (var i = 0; i < args.Count; i++)
        {
            var next = i + 1 < args.Count ? args[i + 1] : null;
            switch (args[i].ToLowerInvariant())
            {
                case "--simulate":
                    options = options with { Simulate = true };
                    if (TryParseMood(next, out var mood))
                    {
                        options = options with { Mood = mood };
                        i++;
                    }

                    break;

                case "--stage":
                    if (TryParseStage(next, out var stage))
                    {
                        options = options with { Stage = stage };
                        i++;
                    }

                    break;

                case "--open":
                    options = options with { OpenFlyout = true };
                    break;

                case "--report":
                    options = options with { OpenReport = true };
                    break;

                case "--keep-open":
                    options = options with { KeepOpen = true };
                    break;

                case "--snapshot":
                    if (!string.IsNullOrWhiteSpace(next) && !next.StartsWith("--", StringComparison.Ordinal))
                    {
                        options = options with { SnapshotFolder = next, Simulate = true };
                        i++;
                    }

                    break;

                case "--act-on":
                    if (!string.IsNullOrWhiteSpace(next) && !next.StartsWith("--", StringComparison.Ordinal))
                    {
                        options = options with { ActOn = next };
                        i++;
                    }

                    break;

                case "--fast-nudges":
                    options = options with { FastNudges = true };
                    break;

                case "--quiet":
                    options = options with { Quiet = true };
                    break;

                case "--settings":
                    options = options with { OpenSettings = true };
                    break;

                case "--welcome":
                    options = options with { Welcome = true };
                    break;

                case "--settings-file":
                    if (!string.IsNullOrWhiteSpace(next) && !next.StartsWith("--", StringComparison.Ordinal))
                    {
                        options = options with { SettingsFile = next };
                        i++;
                    }

                    break;

                case "--quit":
                    options = options with { Quit = true };
                    break;

                // Anything else is ignored: a tray app has nowhere useful to complain at startup.
            }
        }

        // Keeping the flyout open, naming a program to act on, the notification aids and a
        // settings file of one's own are only for simulate mode.
        return options.Simulate
            ? options
            : options with { KeepOpen = false, ActOn = null, FastNudges = false, Quiet = false, SettingsFile = null };
    }

    public static bool TryParseMood(string? text, out Mood mood)
    {
        mood = default;
        var token = Normalize(text);
        foreach (var candidate in Enum.GetValues<Mood>())
        {
            if (string.Equals(candidate.ToString(), token, StringComparison.OrdinalIgnoreCase))
            {
                mood = candidate;
                return true;
            }
        }

        return false;
    }

    public static bool TryParseStage(string? text, out GrowthStage stage)
    {
        stage = default;
        var token = Normalize(text);
        foreach (var candidate in Enum.GetValues<GrowthStage>())
        {
            if (string.Equals(candidate.ToString(), token, StringComparison.OrdinalIgnoreCase))
            {
                stage = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>"root-bound" and "Root_Bound" both mean RootBound.</summary>
    private static string Normalize(string? text) =>
        (text ?? string.Empty).Replace("-", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal).Trim();
}
