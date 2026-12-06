using System.Globalization;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.Core.Tests.Settings;

/// <summary>The small rules behind the settings window's text boxes and lists.</summary>
public class SettingsEditsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 14, 0, 0, TimeSpan.Zero);

    // ---- the plant's name ---------------------------------------------------------------

    [Theory]
    [InlineData("Fern", "Fern")]
    [InlineData("  Fern  ", "Fern")]
    [InlineData("Little\r\n  green   one", "Little green one")]
    [InlineData("Olle\tBolle", "Olle Bolle")]
    public void A_typed_name_is_tidied(string typed, string expected)
    {
        Assert.Equal(expected, PlantNames.Clean(typed));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    public void An_empty_name_is_no_name(string? typed)
    {
        Assert.Null(PlantNames.Clean(typed));
    }

    [Fact]
    public void A_long_name_is_cut_to_what_fits_a_tooltip()
    {
        var name = PlantNames.Clean(new string('a', 23) + " bcdef");

        Assert.Equal(new string('a', 23), name); // cut at 24 characters, and the space left at the end goes too
        Assert.Equal(PlantNames.MaxLength, PlantNames.Clean(new string('x', 60))!.Length);
    }

    [Fact]
    public void An_emoji_is_never_cut_in_half()
    {
        var name = PlantNames.Clean(new string('a', 23) + "🌱🌱");

        Assert.Equal(new string('a', 23) + "🌱", name);
    }

    // ---- the never-quit list ------------------------------------------------------------

    [Theory]
    [InlineData("code", "code.exe")]
    [InlineData("code.exe", "code.exe")]
    [InlineData("  \"Code.exe\"  ", "Code.exe")]
    [InlineData("my.tool", "my.tool")]
    [InlineData(@"C:\Apps\Editor\editor.exe", @"C:\Apps\Editor\editor.exe")]
    [InlineData("C:/Apps/Editor/editor.exe", @"C:\Apps\Editor\editor.exe")]
    [InlineData(@"\\server\share\tool.exe", @"\\server\share\tool.exe")]
    public void A_program_can_be_named_or_given_by_its_full_path(string typed, string expected)
    {
        Assert.True(NeverQuitEntries.TryClean(typed, out var entry));
        Assert.Equal(expected, entry);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    [InlineData("what?")]
    [InlineData("a|b")]
    [InlineData("...")]
    [InlineData(@"Apps\editor.exe")] // a path has to be a full one
    [InlineData(@"C:\Apps\")] // a folder is not a program
    [InlineData(@"C:\Apps\ed*tor.exe")]
    public void Text_that_cannot_name_a_program_is_turned_down(string? typed)
    {
        Assert.False(NeverQuitEntries.TryClean(typed, out _));
    }

    [Fact]
    public void The_same_program_is_only_listed_once_however_it_is_written()
    {
        IReadOnlyList<string> list = ["code.exe"];

        Assert.Same(list, NeverQuitEntries.Add(list, "CODE"));
        Assert.Same(list, NeverQuitEntries.Add(list, "Code.exe"));
        Assert.Equal(["code.exe", "slack.exe"], NeverQuitEntries.Add(list, "slack.exe"));
        Assert.Equal(["code.exe", @"C:\Apps\code.exe"], NeverQuitEntries.Add(list, @"C:\Apps\code.exe")); // a path is its own entry
    }

    [Fact]
    public void Removing_finds_the_entry_however_it_is_written()
    {
        IReadOnlyList<string> list = ["code", @"C:\Apps\Editor\editor.exe", "slack.exe"];

        Assert.Equal([@"C:\Apps\Editor\editor.exe", "slack.exe"], NeverQuitEntries.Remove(list, "Code.EXE"));
        Assert.Equal(["code", "slack.exe"], NeverQuitEntries.Remove(list, "c:/apps/editor/EDITOR.exe"));
    }

    [Fact]
    public void A_tidied_entry_is_one_the_protection_policy_understands()
    {
        Assert.True(NeverQuitEntries.TryClean("Code", out var byName));
        Assert.True(NeverQuitEntries.TryClean("C:/Apps/Editor/editor.exe", out var byPath));
        var policy = new Sprout.Core.Actions.ProtectedProcessPolicy([byName, byPath]);

        Assert.True(policy.Check(Process("code.exe", @"C:\Tools\code.exe")).IsProtected);
        Assert.True(policy.Check(Process("editor.exe", @"C:\Apps\Editor\editor.exe")).IsProtected);
        Assert.False(policy.Check(Process("editor.exe", @"C:\Elsewhere\editor.exe")).IsProtected);
    }

    [Fact]
    public void The_file_name_is_the_last_part_of_a_windows_path()
    {
        Assert.Equal("code.exe", NeverQuitEntries.FileNameOf(@"C:\Apps\Code\code.exe"));
        Assert.Equal("code.exe", NeverQuitEntries.FileNameOf("code.exe"));
    }

    // ---- allowed to be busy -------------------------------------------------------------

    [Fact]
    public void Allowances_that_ran_out_are_dropped()
    {
        var renderer = new AppId(@"C:\Apps\render.exe");
        var compiler = new AppId(@"C:\Apps\build.exe");
        var game = new AppId(@"C:\Apps\game.exe");
        IReadOnlyList<BusyAllowance> list =
        [
            new(renderer, BusyScope.Always, Now.AddDays(-30)),
            new(compiler, BusyScope.OneHour, Now.AddMinutes(-90)),
            new(game, BusyScope.OneHour, Now.AddMinutes(-10)),
        ];

        var active = BusyAllowanceEdits.StillActive(list, Now);

        Assert.Equal([renderer, game], active.Select(allowance => allowance.App));
        Assert.Same(active, BusyAllowanceEdits.StillActive(active, Now)); // nothing to drop: the same list
    }

    [Fact]
    public void Allowing_always_replaces_a_shorter_allowance_for_the_same_app()
    {
        var renderer = new AppId(@"C:\Apps\render.exe");
        IReadOnlyList<BusyAllowance> list = [new(renderer, BusyScope.OneHour, Now.AddMinutes(-5))];

        var allowed = BusyAllowanceEdits.AllowAlways(list, new AppId(@"c:\apps\RENDER.exe"), Now);

        var only = Assert.Single(allowed);
        Assert.Equal(BusyScope.Always, only.Scope);
        Assert.Equal(Now, only.GrantedAt);
        Assert.Empty(BusyAllowanceEdits.Remove(allowed, renderer));
    }

    [Fact]
    public void An_allowance_says_how_long_it_lasts()
    {
        var app = new AppId(@"C:\Apps\render.exe");
        var granted = new DateTimeOffset(2026, 12, 6, 14, 40, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 6, 14, 40, 0)));

        Assert.Equal("Always", BusyAllowanceEdits.Describe(new BusyAllowance(app, BusyScope.Always, granted)));
        Assert.Equal("Today", BusyAllowanceEdits.Describe(new BusyAllowance(app, BusyScope.Today, granted)));
        Assert.Equal(
            "Until 15:40",
            BusyAllowanceEdits.Describe(new BusyAllowance(app, BusyScope.OneHour, granted), CultureInfo.GetCultureInfo("de-DE")));
    }

    // ---- the recap time -----------------------------------------------------------------

    [Theory]
    [InlineData("21:00", 21, 0)]
    [InlineData("21.30", 21, 30)]
    [InlineData(" 7:05 ", 7, 5)]
    [InlineData("21", 21, 0)]
    [InlineData("7", 7, 0)]
    [InlineData("2130", 21, 30)]
    [InlineData("930", 9, 30)]
    [InlineData("9 pm", 21, 0)]
    [InlineData("9:15 PM", 21, 15)]
    [InlineData("21:00:45", 21, 0)]
    public void A_time_of_day_can_be_typed_the_way_people_write_it(string typed, int hour, int minute)
    {
        Assert.True(RecapTimes.TryParse(typed, CultureInfo.GetCultureInfo("en-US"), out var time));
        Assert.Equal(new TimeOnly(hour, minute), time);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("25")]
    [InlineData("2460")]
    [InlineData("12345")]
    [InlineData("21:75")]
    public void Something_that_is_not_a_time_is_turned_down(string? typed)
    {
        Assert.False(RecapTimes.TryParse(typed, CultureInfo.GetCultureInfo("en-US"), out _));
    }

    [Fact]
    public void A_time_reads_the_same_in_a_24_hour_culture()
    {
        Assert.True(RecapTimes.TryParse("21:30", CultureInfo.GetCultureInfo("de-DE"), out var time));
        Assert.Equal(new TimeOnly(21, 30), time);
        Assert.Equal("21:30", RecapTimes.Format(time, CultureInfo.GetCultureInfo("de-DE")));
    }

    private static Sprout.Core.Actions.ProcessInfo Process(string name, string path) =>
        new(ProcessId: 4321, Name: name, ExecutablePath: path, SessionId: 1, IsElevated: false, IsService: false);
}
