using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Signals;

namespace Sprout.Core.Simulation;

/// <summary>
/// Ready-made sensor states. Each one meets its mood's trigger under default
/// <see cref="Thresholds"/> once held for the mood's sustain time.
/// </summary>
public static class Scenarios
{
    private const long Mb = 1024L * 1024;
    private const long Gb = 1024 * Mb;

    public static readonly AppId Browser = new(@"C:\Apps\BigBrowser\browser.exe");
    public static readonly AppId Chat = new(@"C:\Apps\ChatApp\chat.exe");
    public static readonly AppId Renderer = new(@"C:\Apps\VideoTool\render.exe");
    public static readonly AppId Editor = new(@"C:\Apps\TextEditor\editor.exe");

    public static void Apply(FakeSensors sensors, Mood mood)
    {
        Thriving(sensors);
        switch (mood)
        {
            case Mood.Wilted: Wilted(sensors); break;
            case Mood.Scorched: Scorched(sensors); break;
            case Mood.Drowsy: Drowsy(sensors); break;
            case Mood.RootBound: RootBound(sensors); break;
        }
    }

    public static void Thriving(FakeSensors s)
    {
        s.Memory = new(default, 16 * Gb, 8 * Gb, 32 * Gb, 12 * Gb, 5);
        s.Cpu = new(default, 12, 100);
        s.Battery = BatteryReading.None(default);
        s.Disk = new(default, @"C:\", 500 * Gb, 200 * Gb);
        s.Quiet = QuietState.Calm(default);
        s.Apps =
        [
            new(Browser, "BigBrowser", 14, 1800 * Mb, 1500 * Mb, 4, 2),
            new(Chat, "ChatApp", 5, 600 * Mb, 450 * Mb, 1, null),
            new(Editor, "TextEditor", 3, 400 * Mb, 300 * Mb, 2, null),
        ];
    }

    /// <summary>6% RAM free, commit at 94%, heavy paging; the browser is the biggest user.</summary>
    public static void Wilted(FakeSensors s)
    {
        s.Memory = new(default, 16 * Gb, 1 * Gb, 32 * Gb, 30 * Gb, 1200);
        s.Apps =
        [
            new(Browser, "BigBrowser", 38, 7200 * Mb, 5100 * Mb, 9, 4),
            new(Chat, "ChatApp", 6, 3600 * Mb, 2200 * Mb, 2, null),
            new(Editor, "TextEditor", 3, 400 * Mb, 300 * Mb, 1, null),
        ];
    }

    /// <summary>CPU at 96% with performance down to 55%; the renderer is busy.</summary>
    public static void Scorched(FakeSensors s)
    {
        s.Cpu = new(default, 96, 55);
        s.Apps =
        [
            new(Renderer, "VideoTool", 2, 2100 * Mb, 1900 * Mb, 78, 90),
            new(Browser, "BigBrowser", 14, 1800 * Mb, 1500 * Mb, 11, 3),
            new(Chat, "ChatApp", 5, 600 * Mb, 450 * Mb, 2, null),
        ];
    }

    /// <summary>On battery at 14%, not charging; the browser uses the most CPU+GPU.</summary>
    public static void Drowsy(FakeSensors s)
    {
        s.Battery = new(default, HasBattery: true, ChargePercent: 14, IsCharging: false, OnAcPower: false, EnergySaverOn: false);
        s.Apps =
        [
            new(Browser, "BigBrowser", 14, 1800 * Mb, 1500 * Mb, 18, 22),
            new(Chat, "ChatApp", 5, 600 * Mb, 450 * Mb, 3, null),
        ];
    }

    /// <summary>System drive with 6 GB free of 500 GB.</summary>
    public static void RootBound(FakeSensors s)
    {
        s.Disk = new(default, @"C:\", 500 * Gb, 6 * Gb);
    }
}
