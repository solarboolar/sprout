using System.ComponentModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using ModelContextProtocol.Server;
using Sprout.Core.Moods;
using Sprout.Core.Sharing;

namespace Sprout.Mcp;

// The answers the tools give, as JSON. Field names and enum spellings follow status.json.

public sealed record StatusResponse(
    string PlantName,
    Mood Mood,
    string MoodMeaning,
    string Summary,
    StatusCulprit? Culprit,
    IReadOnlyList<StatusVital> Vitals,
    DateTimeOffset UpdatedAt,
    int AgeSeconds);

public sealed record TopAppsResponse(
    string SortedBy,
    int TotalApps,
    IReadOnlyList<StatusApp> Apps,
    DateTimeOffset UpdatedAt,
    int AgeSeconds);

public sealed record MoodHistoryResponse(
    string Summary,
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<MoodTotal> Totals,
    IReadOnlyList<MoodSpan> Spans);

public sealed record MoodTotal(Mood Mood, double Minutes, double Percent);

public sealed record MoodSpan(DateTimeOffset From, DateTimeOffset To, Mood Mood, double Minutes);

/// <summary>
/// The three tools Sprout offers to AI agents. All of them only read the status file:
/// nothing here can quit an app, delete a file or change a setting (CLAUDE.md, hard rule 1).
/// </summary>
[McpServerToolType]
public sealed class SproutTools(StatusReader reader)
{
    public const int DefaultAppLimit = 10;
    public const int MaxAppLimit = 50;
    public const int MaxHistoryHours = 24;

    /// <summary>Same shape as status.json, but leaves apostrophes and accents readable.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(StatusJson.Options)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [McpServerTool(
        Name = "get_status",
        Title = "PC health right now",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description(
        "How this Windows PC is doing right now, according to Sprout: the plant's mood " +
        "(thriving, wilted = memory low, scorched = CPU flat out or hot, drowsy = battery low, " +
        "rootBound = system drive nearly full), a one-line summary, the app most responsible if there is one, " +
        "and the four vitals (memory, heat, battery, space). Start here for questions like \"why is my PC slow?\". " +
        "Read-only.")]
    public string GetStatus()
    {
        var result = reader.Read();
        if (!result.IsAvailable)
        {
            return result.Message;
        }

        var status = result.Document;
        return Json(new StatusResponse(
            status.PlantName ?? string.Empty,
            status.Mood,
            MeaningOf(status.Mood),
            status.Summary ?? string.Empty,
            status.Culprit,
            status.Vitals ?? [],
            status.UpdatedAt,
            Seconds(result.Age)));
    }

    [McpServerTool(
        Name = "get_top_apps",
        Title = "Apps using the most memory or CPU",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description(
        "The apps using the most memory or CPU on this PC right now, as measured by Sprout " +
        "(child processes are counted with their app). Read-only: it lists apps, it cannot close them.")]
    public string GetTopApps(
        [Description("How many apps to return, 1 to 50. Default 10.")] int limit = DefaultAppLimit,
        [Description("\"memory\" (default) or \"cpu\".")] string sortBy = "memory")
    {
        var byCpu = (sortBy ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "" or "memory" or "mem" or "ram" => false,
            "cpu" or "processor" => true,
            _ => (bool?)null,
        };
        if (byCpu is null)
        {
            return $"Sorry, I can sort apps by \"memory\" or \"cpu\", but not by \"{sortBy}\".";
        }

        var result = reader.Read();
        if (!result.IsAvailable)
        {
            return result.Message;
        }

        var status = result.Document;
        var all = (status.TopApps ?? []).Where(app => app is not null).ToList();
        var sorted = byCpu.Value
            ? all.OrderByDescending(app => app.CpuPercent).ThenByDescending(app => app.MemoryMegabytes)
            : all.OrderByDescending(app => app.MemoryMegabytes).ThenByDescending(app => app.CpuPercent);

        var apps = sorted
            .ThenBy(app => app.Name, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(limit, 1, MaxAppLimit))
            .Select(app => app with
            {
                MemoryMegabytes = Math.Round(app.MemoryMegabytes, 1),
                CpuPercent = Math.Round(app.CpuPercent, 1),
            })
            .ToList();

        return Json(new TopAppsResponse(
            byCpu.Value ? "cpu" : "memory",
            all.Count,
            apps,
            status.UpdatedAt,
            Seconds(result.Age)));
    }

    [McpServerTool(
        Name = "get_mood_history",
        Title = "Moods over the last day",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description(
        "How this PC has been doing over the last hours, up to 24: each stretch of time with its mood, " +
        "and how long was spent in each mood in total. Useful for \"has it been like this all day?\". Read-only.")]
    public string GetMoodHistory(
        [Description("How many hours back to look, 1 to 24. Default 24.")] int hours = MaxHistoryHours)
    {
        var result = reader.Read();
        if (!result.IsAvailable)
        {
            return result.Message;
        }

        var status = result.Document;
        hours = Math.Clamp(hours, 1, MaxHistoryHours);
        var to = status.UpdatedAt;
        var from = to - TimeSpan.FromHours(hours);

        // Keep only the part of each span that falls inside the window.
        var spans = (status.Last24Hours ?? [])
            .Where(span => span is not null)
            .Select(span => (From: Later(span.From, from), To: Earlier(span.To, to), span.Mood))
            .Where(span => span.To > span.From)
            .OrderBy(span => span.From)
            .Select(span => new MoodSpan(span.From, span.To, span.Mood, Minutes(span.To - span.From)))
            .ToList();

        var covered = spans.Sum(span => (span.To - span.From).TotalMinutes);
        var totals = spans
            .GroupBy(span => span.Mood)
            .Select(group =>
            {
                var minutes = group.Sum(span => (span.To - span.From).TotalMinutes);
                return new MoodTotal(group.Key, Math.Round(minutes, 1), Math.Round(100 * minutes / covered, 1));
            })
            .OrderByDescending(total => total.Minutes)
            .ThenBy(total => total.Mood)
            .ToList();

        return Json(new MoodHistoryResponse(Summarize(totals, covered, hours), from, to, totals, spans));
    }

    private static string Summarize(IReadOnlyList<MoodTotal> totals, double coveredMinutes, int hours)
    {
        var window = hours == 1 ? "the last hour" : $"the last {hours} hours";
        if (totals.Count == 0)
        {
            return $"Sprout has no mood history for {window} yet.";
        }

        var parts = string.Join(", ", totals.Select(total => $"{JsonNamingPolicy.CamelCase.ConvertName(total.Mood.ToString())} {total.Percent.ToString("0.#", CultureInfo.InvariantCulture)}%"));
        var gap = hours * 60 - coveredMinutes;
        return gap < 1
            ? $"Over {window}: {parts}."
            : $"Over {window}: {parts}. Sprout wasn't watching for {StatusReader.Describe(TimeSpan.FromMinutes(gap))} of that.";
    }

    private static string MeaningOf(Mood mood) => mood switch
    {
        Mood.Thriving => "Everything is fine.",
        Mood.Wilted => "Memory is running out.",
        Mood.Scorched => "The processor has been flat out for a while, or is busy and running hot.",
        Mood.Drowsy => "On battery, running low and not charging.",
        Mood.RootBound => "The system drive is nearly full.",
        _ => "Unknown mood.",
    };

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    private static int Seconds(TimeSpan age) => (int)Math.Round(age.TotalSeconds);

    private static double Minutes(TimeSpan duration) => Math.Round(duration.TotalMinutes, 1);

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private static DateTimeOffset Earlier(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}
