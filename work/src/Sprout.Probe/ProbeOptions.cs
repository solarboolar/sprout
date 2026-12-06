using System.Globalization;
using Sprout.Core.Moods;

namespace Sprout.Probe;

/// <summary>Command-line options for the probe.</summary>
internal sealed record ProbeOptions
{
    public const string Usage = """
        Sprout.Probe: prints live PC-health readings and the mood they produce.

        Usage: Sprout.Probe [options]

          (no options)          Read the real Windows sensors, print a table every 5 s.
          --simulate <mood>     Use a built-in scenario instead of real sensors:
                                thriving, wilted, scorched, drowsy or rootbound.
          --interval <seconds>  Seconds between tables (default 5, minimum 0.5).
          --count <n>           Print n tables, then exit (default: run until Ctrl+C).
          --top <n>             Apps to list per ranking (default 5).
          --ports               Also list listening TCP ports.
          --timings             Also show how long each sensor took.
          --help                Show this help.
        """;

    public Mood? Simulate { get; init; }

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    public int Count { get; init; }

    public int Top { get; init; } = 5;

    public bool ShowPorts { get; init; }

    public bool ShowTimings { get; init; }

    public bool ShowHelp { get; init; }

    public string? Error { get; init; }

    public static ProbeOptions Parse(string[] args)
    {
        var options = new ProbeOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--help" or "-h" or "/?":
                    options = options with { ShowHelp = true };
                    break;

                case "--ports":
                    options = options with { ShowPorts = true };
                    break;

                case "--timings":
                    options = options with { ShowTimings = true };
                    break;

                case "--simulate":
                    if (!TryNext(args, ref i, out var name) || !TryParseMood(name, out var mood))
                    {
                        return Fail("--simulate needs a mood: thriving, wilted, scorched, drowsy or rootbound.");
                    }

                    options = options with { Simulate = mood };
                    break;

                case "--interval":
                    if (!TryNext(args, ref i, out var seconds) ||
                        !double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ||
                        s is < 0.5 or > 3600)
                    {
                        return Fail("--interval needs a number of seconds between 0.5 and 3600.");
                    }

                    options = options with { Interval = TimeSpan.FromSeconds(s) };
                    break;

                case "--count":
                    if (!TryNext(args, ref i, out var count) || !int.TryParse(count, out var n) || n < 1)
                    {
                        return Fail("--count needs a whole number of 1 or more.");
                    }

                    options = options with { Count = n };
                    break;

                case "--top":
                    if (!TryNext(args, ref i, out var top) || !int.TryParse(top, out var t) || t is < 1 or > 100)
                    {
                        return Fail("--top needs a whole number between 1 and 100.");
                    }

                    options = options with { Top = t };
                    break;

                default:
                    // The first version of the probe took a bare mood name; keep that working.
                    if (TryParseMood(arg, out var bare))
                    {
                        options = options with { Simulate = bare };
                        break;
                    }

                    return Fail($"Unknown option: {arg}");
            }
        }

        return options;
    }

    private static ProbeOptions Fail(string message) => new() { Error = message };

    private static bool TryNext(string[] args, ref int i, out string value)
    {
        if (i + 1 < args.Length)
        {
            value = args[++i];
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryParseMood(string text, out Mood mood) =>
        Enum.TryParse(text, ignoreCase: true, out mood) && Enum.IsDefined(mood) && !int.TryParse(text, out _);
}
