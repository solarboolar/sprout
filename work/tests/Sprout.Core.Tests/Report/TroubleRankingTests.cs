using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Report;

public class TroubleRankingTests
{
    private const long Mb = 1024L * 1024;

    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 8, 0, 0, TimeSpan.Zero);

    private static readonly AppMinute Browser = new(Scenarios.Browser, "BigBrowser", 7200 * Mb, 9);
    private static readonly AppMinute Chat = new(Scenarios.Chat, "ChatApp", 3600 * Mb, 2);
    private static readonly AppMinute Renderer = new(Scenarios.Renderer, "VideoTool", 2100 * Mb, 78);
    private static readonly AppMinute Editor = new(Scenarios.Editor, "TextEditor", 400 * Mb, 1);

    private int _minute;

    private List<MinuteSample> Minutes(int count, Mood mood, params AppMinute[] apps)
    {
        var samples = new List<MinuteSample>(count);
        for (var i = 0; i < count; i++)
        {
            samples.Add(new MinuteSample(T0.AddMinutes(_minute++), mood, 50, 12, null, 40, apps));
        }

        return samples;
    }

    [Fact]
    public void A_fine_week_has_no_trouble_makers()
    {
        var report = TroubleRanking.Rank(Minutes(600, Mood.Thriving, Browser, Chat));

        Assert.Empty(report.Apps);
        Assert.Equal(TimeSpan.Zero, report.ProblemTime);
        Assert.Equal(TimeSpan.Zero, report.NoOneToBlame);
    }

    [Fact]
    public void A_wilted_minute_is_blamed_on_the_biggest_memory_user()
    {
        var report = TroubleRanking.Rank(Minutes(25, Mood.Wilted, Chat, Browser, Editor));

        var maker = Assert.Single(report.Apps);
        Assert.Equal(Scenarios.Browser, maker.App);
        Assert.Equal("BigBrowser", maker.DisplayName);
        Assert.Equal(TimeSpan.FromMinutes(25), maker.Total);
        Assert.Equal(TimeSpan.FromMinutes(25), maker.ByMood[Mood.Wilted]);
    }

    [Theory]
    [InlineData(Mood.Scorched)]
    [InlineData(Mood.Drowsy)]
    public void A_scorched_or_drowsy_minute_is_blamed_on_the_busiest_app(Mood mood)
    {
        // The browser is far bigger, but the video tool is the one working.
        var report = TroubleRanking.Rank(Minutes(10, mood, Browser, Renderer));

        Assert.Equal(Scenarios.Renderer, Assert.Single(report.Apps).App);
    }

    [Fact]
    public void A_full_drive_is_nobodys_fault()
    {
        var report = TroubleRanking.Rank(Minutes(90, Mood.RootBound, Browser, Chat));

        Assert.Empty(report.Apps);
        Assert.Equal(TimeSpan.FromMinutes(90), report.ProblemTime);
        Assert.Equal(TimeSpan.FromMinutes(90), report.NoOneToBlame);
    }

    [Fact]
    public void Small_apps_are_never_blamed()
    {
        // Memory is short but nothing listed is big; the processor is busy but nothing listed is.
        var samples = Minutes(10, Mood.Wilted, Editor);
        samples.AddRange(Minutes(10, Mood.Scorched, Editor, Chat));

        var report = TroubleRanking.Rank(samples);

        Assert.Empty(report.Apps);
        Assert.Equal(TimeSpan.FromMinutes(20), report.NoOneToBlame);
    }

    [Fact]
    public void Apps_are_ranked_by_all_their_time_whatever_the_mood()
    {
        var samples = Minutes(30, Mood.Wilted, Browser, Chat);
        samples.AddRange(Minutes(20, Mood.Scorched, Renderer, Editor));
        samples.AddRange(Minutes(15, Mood.Scorched, Browser with { CpuPercent = 60 }, Editor));
        samples.AddRange(Minutes(100, Mood.Thriving, Browser, Chat));

        var report = TroubleRanking.Rank(samples);

        Assert.Equal([Scenarios.Browser, Scenarios.Renderer], report.Apps.Select(maker => maker.App));
        Assert.Equal(TimeSpan.FromMinutes(45), report.Apps[0].Total);
        Assert.Equal(TimeSpan.FromMinutes(30), report.Apps[0].ByMood[Mood.Wilted]);
        Assert.Equal(TimeSpan.FromMinutes(15), report.Apps[0].ByMood[Mood.Scorched]);
        Assert.Equal(TimeSpan.FromMinutes(65), report.ProblemTime);
        Assert.Equal(TimeSpan.Zero, report.NoOneToBlame);
    }

    [Fact]
    public void Only_the_worst_few_are_listed()
    {
        var samples = new List<MinuteSample>();
        for (var i = 0; i < 8; i++)
        {
            var app = new AppMinute(new($@"C:\Apps\App{i}\app{i}.exe"), $"App{i}", 2000 * Mb, 50);
            samples.AddRange(Minutes(10 + i, Mood.Scorched, app));
        }

        var report = TroubleRanking.Rank(samples, new TroubleOptions { MaxApps = 3 });

        Assert.Equal(["App7", "App6", "App5"], report.Apps.Select(maker => maker.DisplayName));
    }

    [Fact]
    public void A_tie_is_broken_by_name_so_the_list_does_not_shuffle()
    {
        var samples = Minutes(10, Mood.Scorched, Renderer);
        samples.AddRange(Minutes(10, Mood.Wilted, Browser));

        var report = TroubleRanking.Rank(samples);

        Assert.Equal(["BigBrowser", "VideoTool"], report.Apps.Select(maker => maker.DisplayName));
    }
}
