using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.History;
using Sprout.Core.Moods;
using Sprout.Core.Signals;

namespace Sprout.Core.Simulation;

/// <summary>
/// A made-up week of history for simulate mode, so the report can be looked at in full
/// without waiting a week and without reading anything from the real PC. The apps are the
/// ones from <see cref="Scenarios"/>. The same <c>now</c> always gives the same week.
/// </summary>
/// <remarks>
/// The story: a PC used from morning to late evening, mostly fine. The browser fills the
/// memory on a few afternoons, the video tool keeps the processor flat out now and then,
/// the drive was nearly full for one evening, and over the last five hours the chat app
/// has been growing steadily (which the leak detector should notice).
/// </remarks>
public static class SimulatedWeek
{
    public const int Days = 7;

    /// <summary>Today the PC has been on, without a break, for this long.</summary>
    public static readonly TimeSpan OnToday = TimeSpan.FromHours(6);

    /// <summary>How long the chat app has been growing, and how fast.</summary>
    public static readonly TimeSpan LeakFor = TimeSpan.FromHours(5);

    public const double LeakMegabytesPerHour = 380;

    private const long Mb = 1024L * 1024;
    private const double LeakEndsAtMegabytes = 2700;

    private static readonly AppId DevServer = new(@"C:\Apps\DevServer\devserver.exe");
    private static readonly AppId NoteSync = new(@"C:\Apps\NoteSync\notesync.exe");

    /// <summary>Earlier days: on from ten past eight until twenty to eleven, with a lunch break.</summary>
    private static readonly (int From, int To) Morning = (At(8, 10), At(12, 30));
    private static readonly (int From, int To) Afternoon = (At(13, 5), At(22, 40));

    /// <summary>Problems on earlier days: days back, from and to in minutes after midnight, and the mood.</summary>
    private static readonly (int DaysBack, int From, int To, Mood Mood)[] Episodes =
    [
        (6, At(14, 5), At(14, 50), Mood.Scorched),
        (5, At(16, 20), At(17, 10), Mood.Wilted),
        (3, At(19, 0), At(22, 40), Mood.RootBound),
        (2, At(8, 10), At(9, 30), Mood.RootBound),
        (2, At(15, 0), At(15, 25), Mood.Scorched),
        (2, At(21, 10), At(21, 50), Mood.Drowsy),
        (1, At(10, 40), At(11, 55), Mood.Wilted),
        (1, At(17, 30), At(17, 50), Mood.Scorched),
    ];

    /// <summary>Problems today, as minutes before now.</summary>
    private static readonly (int FromMinutesAgo, int ToMinutesAgo, Mood Mood)[] TodaysEpisodes =
    [
        (250, 205, Mood.Wilted),
        (110, 90, Mood.Scorched),
    ];

    /// <summary>The week's minutes, oldest first, ending just before <paramref name="now"/>.</summary>
    /// <param name="current">The mood simulate mode is showing right now. The last minutes have it too, so the timeline ends where the flyout is.</param>
    public static IReadOnlyList<MinuteSample> Minutes(DateTimeOffset now, Mood current = Mood.Thriving)
    {
        var end = MinuteAggregator.StartOfMinute(now);
        var today = new DateTimeOffset(end.Year, end.Month, end.Day, 0, 0, 0, end.Offset);
        var onSince = end - OnToday;

        var minutes = new SortedDictionary<DateTimeOffset, MinuteSample>();
        for (var daysBack = Days - 1; daysBack >= 1; daysBack--)
        {
            var day = today.AddDays(-daysBack);
            foreach (var (from, to) in new[] { Morning, Afternoon })
            {
                for (var minute = from; minute < to; minute++)
                {
                    var at = day.AddMinutes(minute);
                    if (at < onSince)
                    {
                        minutes[at] = Sample(at, EarlierMood(daysBack, minute), end);
                    }
                }
            }
        }

        for (var at = onSince; at < end; at = at.AddMinutes(1))
        {
            minutes[at] = Sample(at, TodaysMood((int)(end - at).TotalMinutes, current), end);
        }

        return [.. minutes.Values];
    }

    /// <summary>A few fixes the made-up user ran this week, oldest first.</summary>
    public static IReadOnlyList<ActionLogEntry> Actions(DateTimeOffset now)
    {
        var end = MinuteAggregator.StartOfMinute(now);
        var today = new DateTimeOffset(end.Year, end.Month, end.Day, 0, 0, 0, end.Offset);
        var quit = new QuitAppFix(Scenarios.Renderer, "VideoTool");
        var restart = new RestartAppFix(Scenarios.Browser, "BigBrowser");
        var bin = new EmptyRecycleBinFix(9L * 1024 * Mb, 412);
        var again = new QuitAppFix(Scenarios.Chat, "ChatApp");
        return
        [
            new(today.AddDays(-5).AddMinutes(At(17, 9)), restart.Id, restart.Title, ActionOutcome.Done, "BigBrowser was closed and opened again."),
            new(today.AddDays(-2).AddMinutes(At(9, 29)), bin.Id, bin.Title, ActionOutcome.Done, "Emptied the Recycle Bin: 412 item(s), 9 GB freed."),
            new(today.AddDays(-1).AddMinutes(At(17, 49)), quit.Id, quit.Title, ActionOutcome.Done, "VideoTool closed."),
            new(end.AddMinutes(-204), again.Id, again.Title, ActionOutcome.ClosedToTray, "ChatApp closed its window but is still running in the background."),
        ];
    }

    /// <summary>Made-up local servers: two of the user's own and one that belongs to Windows.</summary>
    public static IReadOnlyList<ListeningPort> Ports() =>
    [
        new("TCP", "0.0.0.0", 135, 1108, new AppId("svchost.exe"), "svchost"),
        new("TCP", "127.0.0.1", 3000, 4242, DevServer, "DevServer"),
        new("TCP", "127.0.0.1", 8384, 5120, NoteSync, "NoteSync"),
    ];

    private static Mood EarlierMood(int daysBack, int minuteOfDay)
    {
        foreach (var episode in Episodes)
        {
            if (episode.DaysBack == daysBack && minuteOfDay >= episode.From && minuteOfDay < episode.To)
            {
                return episode.Mood;
            }
        }

        return Mood.Thriving;
    }

    private static Mood TodaysMood(int minutesAgo, Mood current)
    {
        // The mood showing now has lasted a little while already.
        if (current != Mood.Thriving && minutesAgo <= 12)
        {
            return current;
        }

        foreach (var episode in TodaysEpisodes)
        {
            if (minutesAgo <= episode.FromMinutesAgo && minutesAgo > episode.ToMinutesAgo)
            {
                return episode.Mood;
            }
        }

        return Mood.Thriving;
    }

    private static MinuteSample Sample(DateTimeOffset at, Mood mood, DateTimeOffset end)
    {
        // A slow wave, so the numbers aren't suspiciously flat.
        var wave = Math.Sin(at.ToUnixTimeSeconds() / 60 / 17.0);

        var browser = (mood == Mood.Wilted ? 7200 : 1800) + (wave * 120);
        var chat = ChatMegabytes(at, end) + (wave * 15);
        var apps = new List<AppMinute>
        {
            new(Scenarios.Browser, "BigBrowser", (long)(browser * Mb), mood == Mood.Drowsy ? 18 : 4 + wave),
            new(Scenarios.Chat, "ChatApp", (long)(chat * Mb), 1.5),
            new(Scenarios.Editor, "TextEditor", 400 * Mb, 2),
        };
        if (mood == Mood.Scorched)
        {
            apps.Add(new AppMinute(Scenarios.Renderer, "VideoTool", 2100 * Mb, 78 + (wave * 4)));
        }

        apps.Sort((a, b) => b.PrivateBytes.CompareTo(a.PrivateBytes));
        return new MinuteSample(
            at,
            mood,
            MemoryAvailablePercent: mood == Mood.Wilted ? 6 + wave : 50 + (wave * 4),
            CpuPercent: mood == Mood.Scorched ? 94 + (wave * 2) : 12 + (wave * 3),
            BatteryPercent: mood == Mood.Drowsy ? 14 : null,
            DiskFreePercent: mood == Mood.RootBound ? 1.2 : 40,
            apps);
    }

    /// <summary>The chat app: steady at 600 MB all week, then growing in a straight line over the last hours.</summary>
    private static double ChatMegabytes(DateTimeOffset at, DateTimeOffset end)
    {
        var hoursBeforeEnd = (end - at).TotalHours;
        return hoursBeforeEnd <= LeakFor.TotalHours
            ? LeakEndsAtMegabytes - (LeakMegabytesPerHour * hoursBeforeEnd)
            : 600;
    }

    private static int At(int hour, int minute) => (hour * 60) + minute;
}
