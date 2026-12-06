using Sprout.Core.Apps;
using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.History;

public class LeakDetectorTests
{
    private const long Mb = 1024L * 1024;

    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 8, 0, 0, TimeSpan.Zero);

    private readonly LeakDetector _detector = new();

    /// <summary>
    /// Builds one sample per minute. <paramref name="megabytes"/> gives the browser's size at each
    /// minute, or null when it isn't in that minute's top apps. A small steady chat app is always there.
    /// </summary>
    private static List<MinuteSample> History(int minutes, Func<int, double?> megabytes, DateTimeOffset? start = null)
    {
        var from = start ?? T0;
        var history = new List<MinuteSample>(minutes);
        for (var i = 0; i < minutes; i++)
        {
            var apps = new List<AppMinute> { new(Scenarios.Chat, "ChatApp", 600 * Mb, 1) };
            if (megabytes(i) is { } mb)
            {
                apps.Insert(0, new AppMinute(Scenarios.Browser, "BigBrowser", (long)(mb * Mb), 4));
            }

            history.Add(new MinuteSample(from.AddMinutes(i), Mood.Thriving, 50, 12, null, 40, apps));
        }

        return history;
    }

    private static double Line(int minute, double startMb, double mbPerHour) => startMb + mbPerHour * minute / 60.0;

    [Fact]
    public void Empty_history_has_no_suspects()
    {
        Assert.Empty(_detector.Detect([]));
    }

    [Fact]
    public void Flags_steady_growth_and_reports_the_real_numbers()
    {
        // 1.0 GB growing 400 MB/hour for 3 hours.
        var history = History(181, i => Line(i, 1000, 400));

        var suspect = Assert.Single(_detector.Detect(history));

        Assert.Equal(Scenarios.Browser, suspect.App);
        Assert.Equal("BigBrowser", suspect.DisplayName);
        Assert.InRange(suspect.MegabytesPerHour, 395, 405);
        Assert.Equal(TimeSpan.FromHours(3), suspect.Over);
        Assert.InRange(suspect.FromBytes, 1000 * Mb, 1030 * Mb);
        Assert.InRange(suspect.ToBytes, 2170 * Mb, 2200 * Mb);
    }

    [Fact]
    public void Steady_apps_are_left_alone()
    {
        var noise = new Random(7);
        var history = History(300, _ => 3000 + noise.Next(-40, 41));

        Assert.Empty(_detector.Detect(history));
    }

    [Fact]
    public void Growth_slower_than_the_limit_is_not_flagged()
    {
        // 100 MB/hour for 6 hours at over 2 GB: big, growing, but not fast.
        var history = History(361, i => Line(i, 2000, 100));

        Assert.Empty(_detector.Detect(history));
    }

    [Fact]
    public void Fast_growth_in_a_small_app_is_not_flagged()
    {
        // 350 MB/hour for 3 hours, but it only reaches about 1.15 GB.
        var history = History(181, i => Line(i, 100, 350));

        Assert.Empty(_detector.Detect(history));
    }

    [Fact]
    public void Growth_must_have_lasted_two_hours()
    {
        // 500 MB/hour from 1 GB: well over 1.5 GB after 118 minutes, but not yet 2 hours.
        Assert.Empty(_detector.Detect(History(119, i => Line(i, 1000, 500))));

        Assert.Single(_detector.Detect(History(121, i => Line(i, 1000, 500))));
    }

    [Fact]
    public void One_big_jump_is_not_a_leak_even_though_first_and_last_differ()
    {
        // 1 GB for two hours, then 2.5 GB for two hours: first-vs-last says 375 MB/hour.
        var history = History(241, i => i < 120 ? 1000 : 2500);

        Assert.Empty(_detector.Detect(history));
    }

    [Fact]
    public void A_spike_at_the_end_is_not_a_leak()
    {
        // Flat at 2 GB for four hours with the last three minutes at 4 GB.
        var history = History(241, i => i >= 238 ? 4000 : 2000);

        Assert.Empty(_detector.Detect(history));
    }

    [Fact]
    public void Growth_that_has_stopped_is_not_flagged_as_still_leaking()
    {
        // Grew 600 MB/hour for two hours, then sat flat at 2.2 GB for the last three.
        var history = History(301, i => i < 120 ? Line(i, 1000, 600) : 2200);

        Assert.Empty(_detector.Detect(history));
    }

    [Fact]
    public void Noise_and_outliers_do_not_hide_or_distort_a_real_leak()
    {
        var noise = new Random(42);
        var history = History(241, i =>
        {
            var value = Line(i, 1200, 400) + noise.Next(-30, 31);
            if (i % 37 == 5)
            {
                value *= 1.3; // a short spike
            }
            else if (i % 53 == 11)
            {
                value *= 0.8; // a short dip
            }

            return value;
        });

        var suspect = Assert.Single(_detector.Detect(history));

        Assert.InRange(suspect.MegabytesPerHour, 370, 430);
        Assert.Equal(TimeSpan.FromHours(4), suspect.Over);
    }

    [Fact]
    public void Sawtooth_growth_is_measured_by_its_trend()
    {
        // Climbs 600 MB/hour but frees 100 MB every half hour: 400 MB/hour overall.
        var history = History(241, i => 1200 + 10.0 * i - 100 * (i / 30));

        var suspect = Assert.Single(_detector.Detect(history));

        Assert.InRange(suspect.MegabytesPerHour, 350, 450);
    }

    [Fact]
    public void Reports_only_the_stretch_that_is_actually_growing()
    {
        // Flat at 600 MB for three hours, then 450 MB/hour for four hours.
        var history = History(421, i => i < 180 ? 600 : Line(i - 180, 600, 450));

        var suspect = Assert.Single(_detector.Detect(history));

        Assert.InRange(suspect.MegabytesPerHour, 430, 470);
        Assert.InRange(suspect.Over, TimeSpan.FromHours(2), TimeSpan.FromHours(4));
        Assert.True(suspect.FromBytes >= 600 * Mb);
        Assert.InRange(suspect.ToBytes, 2350 * Mb, 2400 * Mb);
    }

    [Fact]
    public void A_restart_resets_the_evidence()
    {
        // Leaked to 2.8 GB over three hours, restarted, and has grown for only one hour since.
        var history = History(241, i => i <= 180 ? Line(i, 1000, 600) : Line(i - 181, 300, 600));

        Assert.Empty(_detector.Detect(history));
    }

    [Fact]
    public void An_app_that_has_quit_is_not_flagged()
    {
        // A clear leak for three hours, then gone from the top apps for the last 20 minutes.
        var history = History(201, i => i <= 180 ? Line(i, 1000, 400) : null);

        Assert.Empty(_detector.Detect(history));
    }

    [Fact]
    public void A_few_missing_minutes_do_not_break_the_run()
    {
        var history = History(181, i => i is >= 60 and <= 62 ? null : Line(i, 1000, 400));

        var suspect = Assert.Single(_detector.Detect(history));

        Assert.InRange(suspect.MegabytesPerHour, 395, 405);
        Assert.Equal(TimeSpan.FromHours(3), suspect.Over);
    }

    [Fact]
    public void A_long_absence_starts_a_new_run()
    {
        // Leaking, then out of the top apps for 30 minutes, then back for just one more hour.
        var history = History(271, i => i is > 180 and <= 210 ? null : Line(i, 1000, 400));

        Assert.Empty(_detector.Detect(history));
    }

    [Fact]
    public void Sleep_in_the_middle_does_not_break_the_run()
    {
        // Three hours of leaking, the PC sleeps for 45 minutes (no samples), then three more hours.
        var before = History(181, i => Line(i, 1000, 400));
        var wakeAt = T0.AddMinutes(180 + 45);
        var after = History(181, i => Line(i, 2200, 400), wakeAt);

        var suspect = Assert.Single(_detector.Detect([.. before, .. after]));

        Assert.InRange(suspect.MegabytesPerHour, 300, 420);
        Assert.True(suspect.Over >= TimeSpan.FromHours(2));
    }

    [Fact]
    public void History_order_does_not_matter()
    {
        var history = History(181, i => Line(i, 1000, 400));
        var expected = Assert.Single(_detector.Detect(history));
        history.Reverse();

        var suspect = Assert.Single(_detector.Detect(history));

        Assert.Equal(expected, suspect);
    }

    [Fact]
    public void Several_suspects_come_fastest_first()
    {
        var history = new List<MinuteSample>();
        for (var i = 0; i <= 180; i++)
        {
            history.Add(new MinuteSample(T0.AddMinutes(i), Mood.Thriving, 50, 12, null, 40,
            [
                new AppMinute(Scenarios.Browser, "BigBrowser", (long)(Line(i, 1500, 350) * Mb), 4),
                new AppMinute(Scenarios.Renderer, "VideoTool", (long)(Line(i, 1000, 900) * Mb), 30),
                new AppMinute(Scenarios.Chat, "ChatApp", 2000 * Mb, 1),
            ]));
        }

        var suspects = _detector.Detect(history);

        Assert.Equal([Scenarios.Renderer, Scenarios.Browser], suspects.Select(s => s.App));
    }

    [Fact]
    public void App_paths_are_matched_ignoring_case()
    {
        var upper = new AppId(Scenarios.Browser.ExecutablePath.ToUpperInvariant());
        var history = new List<MinuteSample>();
        for (var i = 0; i <= 180; i++)
        {
            var id = i % 2 == 0 ? Scenarios.Browser : upper;
            history.Add(new MinuteSample(T0.AddMinutes(i), Mood.Thriving, 50, 12, null, 40,
                [new AppMinute(id, "BigBrowser", (long)(Line(i, 1000, 400) * Mb), 4)]));
        }

        Assert.Single(_detector.Detect(history));
    }

    [Fact]
    public void Limits_are_configurable()
    {
        // 120 MB/hour for 90 minutes, ending near 580 MB: far below the defaults.
        var history = History(91, i => Line(i, 400, 120));
        var sensitive = new LeakDetector(new LeakDetectorOptions
        {
            MinMegabytesPerHour = 100,
            MinDuration = TimeSpan.FromHours(1),
            MinCurrentBytes = 500 * Mb,
        });

        Assert.Empty(_detector.Detect(history));
        var suspect = Assert.Single(sensitive.Detect(history));
        Assert.InRange(suspect.MegabytesPerHour, 115, 125);
    }

    [Fact]
    public void Defaults_match_the_plan()
    {
        var options = new LeakDetectorOptions();

        Assert.Equal(300, options.MinMegabytesPerHour);
        Assert.Equal(TimeSpan.FromHours(2), options.MinDuration);
        Assert.Equal(1536 * Mb, options.MinCurrentBytes);
    }

    [Fact]
    public void Rejects_limits_that_make_no_sense()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LeakDetector(new LeakDetectorOptions { MinDuration = TimeSpan.Zero }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LeakDetector(new LeakDetectorOptions { MinMegabytesPerHour = 0 }));
    }
}
