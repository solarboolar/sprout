using System.Reflection;
using System.Text.Json;
using ModelContextProtocol.Server;
using Sprout.Core.Simulation;
using Sprout.Mcp;

namespace Sprout.Core.Tests.Mcp;

public sealed class SproutToolsTests : IDisposable
{
    private readonly SampleStatusFiles _files = new();
    private readonly FakeClock _clock = new(SampleStatusFiles.WrittenAt + TimeSpan.FromSeconds(20));

    public void Dispose() => _files.Dispose();

    private SproutTools Tools() => new(new StatusReader(_files.StatusFile, _clock));

    private static JsonElement Parse(string toolOutput)
    {
        using var document = JsonDocument.Parse(toolOutput);
        return document.RootElement.Clone();
    }

    private static string[] Names(JsonElement apps) =>
        [.. apps.EnumerateArray().Select(app => app.GetProperty("name").GetString()!)];

    // ---- get_status ----

    [Fact]
    public void Status_reports_mood_summary_culprit_and_vitals()
    {
        _files.Write(SampleStatusFiles.Wilted);

        var status = Parse(Tools().GetStatus());

        Assert.Equal("Fern", status.GetProperty("plantName").GetString());
        Assert.Equal("wilted", status.GetProperty("mood").GetString());
        Assert.Equal("Memory is running out.", status.GetProperty("moodMeaning").GetString());
        Assert.Equal(
            "Memory is nearly full. Pixel Studio is using the most.",
            status.GetProperty("summary").GetString());
        Assert.Equal(20, status.GetProperty("ageSeconds").GetInt32());
        Assert.Equal(SampleStatusFiles.WrittenAt, status.GetProperty("updatedAt").GetDateTimeOffset());

        var culprit = status.GetProperty("culprit");
        Assert.Equal("Pixel Studio", culprit.GetProperty("name").GetString());
        Assert.Equal(@"C:\Program Files\Pixel Studio\pixelstudio.exe", culprit.GetProperty("executablePath").GetString());
        Assert.Equal("Using 9.8 GB of memory", culprit.GetProperty("why").GetString());

        var vitals = status.GetProperty("vitals").EnumerateArray().ToList();
        Assert.Equal(["memory", "heat", "battery", "space"], vitals.Select(v => v.GetProperty("vital").GetString()));
        Assert.Equal(["bad", "watch", "normal", "normal"], vitals.Select(v => v.GetProperty("level").GetString()));
        Assert.Equal("0.9 GB free of 16 GB", vitals[0].GetProperty("reason").GetString());
    }

    [Fact]
    public void Status_of_a_healthy_pc_has_no_culprit()
    {
        _files.Write(SampleStatusFiles.Thriving);

        var status = Parse(Tools().GetStatus());

        Assert.Equal("thriving", status.GetProperty("mood").GetString());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("culprit").ValueKind);
    }

    [Fact]
    public void Status_keeps_apostrophes_readable()
    {
        _files.Write(SampleStatusFiles.Thriving.Replace("All good.", "Fern's fine."));

        Assert.Contains("Fern's fine.", Tools().GetStatus());
    }

    [Fact]
    public void Every_tool_copes_with_a_sparse_file()
    {
        _files.Write(SampleStatusFiles.Sparse);

        var status = Parse(Tools().GetStatus());
        Assert.Equal("thriving", status.GetProperty("mood").GetString());
        Assert.Equal(0, status.GetProperty("vitals").GetArrayLength());

        Assert.Equal(0, Parse(Tools().GetTopApps()).GetProperty("apps").GetArrayLength());

        var history = Parse(Tools().GetMoodHistory());
        Assert.Equal(0, history.GetProperty("spans").GetArrayLength());
        Assert.Equal("Sprout has no mood history for the last 24 hours yet.", history.GetProperty("summary").GetString());
    }

    // ---- get_top_apps ----

    [Fact]
    public void Top_apps_are_sorted_by_memory_by_default()
    {
        _files.Write(SampleStatusFiles.Wilted);

        var result = Parse(Tools().GetTopApps());

        Assert.Equal("memory", result.GetProperty("sortedBy").GetString());
        Assert.Equal(5, result.GetProperty("totalApps").GetInt32());
        Assert.Equal(
            ["Pixel Studio", "Web Browser", "Code Editor", "Chat", "Music"],
            Names(result.GetProperty("apps")));

        var top = result.GetProperty("apps")[0];
        Assert.Equal(10035.3, top.GetProperty("memoryMegabytes").GetDouble());
        Assert.Equal(12.5, top.GetProperty("cpuPercent").GetDouble());
        Assert.Equal(@"C:\Program Files\Pixel Studio\pixelstudio.exe", top.GetProperty("executablePath").GetString());
    }

    [Theory]
    [InlineData("cpu")]
    [InlineData(" CPU ")]
    [InlineData("processor")]
    public void Top_apps_can_be_sorted_by_cpu(string sortBy)
    {
        _files.Write(SampleStatusFiles.Wilted);

        var result = Parse(Tools().GetTopApps(sortBy: sortBy));

        Assert.Equal("cpu", result.GetProperty("sortedBy").GetString());
        Assert.Equal(
            ["Web Browser", "Pixel Studio", "Code Editor", "Music", "Chat"],
            Names(result.GetProperty("apps")));
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(1, 1)]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(500, 5)]
    public void Top_apps_limit_is_kept_within_bounds(int limit, int expected)
    {
        _files.Write(SampleStatusFiles.Wilted);

        var result = Parse(Tools().GetTopApps(limit));

        Assert.Equal(expected, result.GetProperty("apps").GetArrayLength());
        Assert.Equal(5, result.GetProperty("totalApps").GetInt32());
    }

    [Fact]
    public void Top_apps_declines_an_unknown_sort_politely()
    {
        _files.Write(SampleStatusFiles.Wilted);

        var answer = Tools().GetTopApps(sortBy: "disk");

        Assert.Equal("Sorry, I can sort apps by \"memory\" or \"cpu\", but not by \"disk\".", answer);
    }

    // ---- get_mood_history ----

    [Fact]
    public void Mood_history_lists_spans_and_totals_for_the_day()
    {
        _files.Write(SampleStatusFiles.Wilted);

        var history = Parse(Tools().GetMoodHistory());

        Assert.Equal(SampleStatusFiles.WrittenAt - TimeSpan.FromHours(24), history.GetProperty("from").GetDateTimeOffset());
        Assert.Equal(SampleStatusFiles.WrittenAt, history.GetProperty("to").GetDateTimeOffset());

        var spans = history.GetProperty("spans").EnumerateArray().ToList();
        Assert.Equal(["thriving", "scorched", "thriving", "wilted"], spans.Select(s => s.GetProperty("mood").GetString()));
        Assert.Equal([1350, 30, 30, 30], spans.Select(s => s.GetProperty("minutes").GetDouble()));

        var totals = history.GetProperty("totals").EnumerateArray().ToList();
        Assert.Equal(["thriving", "wilted", "scorched"], totals.Select(t => t.GetProperty("mood").GetString()));
        Assert.Equal([1380, 30, 30], totals.Select(t => t.GetProperty("minutes").GetDouble()));
        Assert.Equal([95.8, 2.1, 2.1], totals.Select(t => t.GetProperty("percent").GetDouble()));

        Assert.Equal(
            "Over the last 24 hours: thriving 95.8%, wilted 2.1%, scorched 2.1%.",
            history.GetProperty("summary").GetString());
    }

    [Fact]
    public void Mood_history_can_look_at_just_the_last_few_hours()
    {
        _files.Write(SampleStatusFiles.Wilted);

        var history = Parse(Tools().GetMoodHistory(hours: 2));

        // 08:15-10:15: the long thriving span is cut down to its last half hour.
        var spans = history.GetProperty("spans").EnumerateArray().ToList();
        Assert.Equal(SampleStatusFiles.WrittenAt - TimeSpan.FromHours(2), spans[0].GetProperty("from").GetDateTimeOffset());
        Assert.Equal([30, 30, 30, 30], spans.Select(s => s.GetProperty("minutes").GetDouble()));

        var totals = history.GetProperty("totals").EnumerateArray().ToList();
        Assert.Equal(["thriving", "wilted", "scorched"], totals.Select(t => t.GetProperty("mood").GetString()));
        Assert.Equal([50, 25, 25], totals.Select(t => t.GetProperty("percent").GetDouble()));
        Assert.Equal(
            "Over the last 2 hours: thriving 50%, wilted 25%, scorched 25%.",
            history.GetProperty("summary").GetString());
    }

    [Fact]
    public void Mood_history_for_one_hour_drops_older_spans()
    {
        _files.Write(SampleStatusFiles.Wilted);

        var history = Parse(Tools().GetMoodHistory(hours: 1));

        var spans = history.GetProperty("spans").EnumerateArray().ToList();
        Assert.Equal(["thriving", "wilted"], spans.Select(s => s.GetProperty("mood").GetString()));
        Assert.StartsWith("Over the last hour:", history.GetProperty("summary").GetString());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(1000, 24)]
    public void Mood_history_hours_are_kept_within_bounds(int hours, int expectedHours)
    {
        _files.Write(SampleStatusFiles.Wilted);

        var history = Parse(Tools().GetMoodHistory(hours));

        Assert.Equal(
            SampleStatusFiles.WrittenAt - TimeSpan.FromHours(expectedHours),
            history.GetProperty("from").GetDateTimeOffset());
    }

    [Fact]
    public void Mood_history_says_when_sprout_was_not_watching()
    {
        // Only two hours of history in a 24-hour window.
        _files.Write(SampleStatusFiles.Thriving);

        var history = Parse(Tools().GetMoodHistory());

        Assert.Equal(
            "Over the last 24 hours: thriving 100%. Sprout wasn't watching for 22 hours of that.",
            history.GetProperty("summary").GetString());
    }

    // ---- when there is nothing to read ----

    [Fact]
    public void Every_tool_answers_politely_when_the_file_is_missing()
    {
        var tools = Tools();

        foreach (var answer in new[] { tools.GetStatus(), tools.GetTopApps(), tools.GetMoodHistory() })
        {
            Assert.StartsWith("Sprout isn't running or sharing is off.", answer);
        }
    }

    [Fact]
    public void Every_tool_answers_politely_when_the_file_is_stale()
    {
        _files.Write(SampleStatusFiles.Wilted);
        _clock.Advance(TimeSpan.FromHours(3));
        var tools = Tools();

        foreach (var answer in new[] { tools.GetStatus(), tools.GetTopApps(), tools.GetMoodHistory() })
        {
            Assert.StartsWith("Sprout isn't running or sharing is off.", answer);
            Assert.Contains("3 hours ago", answer);
            Assert.DoesNotContain("Pixel Studio", answer); // no old readings passed off as current
        }
    }

    [Fact]
    public void Every_tool_answers_politely_when_the_file_is_damaged()
    {
        _files.Write("{ this is not json");
        var tools = Tools();

        foreach (var answer in new[] { tools.GetStatus(), tools.GetTopApps(), tools.GetMoodHistory() })
        {
            Assert.StartsWith("Sorry, Sprout's status file", answer);
        }
    }

    // ---- no actions through MCP ----

    [Fact]
    public void Server_offers_exactly_three_tools_and_all_are_read_only()
    {
        var tools = typeof(SproutTools).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>())
            .OfType<McpServerToolAttribute>()
            .ToList();

        Assert.Equal(
            ["get_mood_history", "get_status", "get_top_apps"],
            tools.Select(tool => tool.Name).Order());
        Assert.All(tools, tool =>
        {
            Assert.True(tool.ReadOnly, $"{tool.Name} must be read-only");
            Assert.False(tool.Destructive, $"{tool.Name} must not be destructive");
        });
    }
}
