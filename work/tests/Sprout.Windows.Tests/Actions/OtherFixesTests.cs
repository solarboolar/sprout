using System.Diagnostics;
using System.Runtime.InteropServices;
using Sprout.Core.Actions;
using Sprout.Core.Simulation;
using Sprout.Windows.Actions;
using Sprout.Windows.Sensors;
using static Sprout.Windows.Tests.Actions.ActionsTestKit;

namespace Sprout.Windows.Tests.Actions;

/// <summary>Energy saver settings, clean-up commands, the Recycle Bin and the action log.</summary>
[Collection(ActionsCollection.Name)]
public class OtherFixesTests(TestTargetApp targets)
{
    // ---- energy saver -------------------------------------------------------------------

    [Fact]
    public async Task Energy_saver_opens_the_Windows_settings_page()
    {
        var opened = new List<string>();
        var actions = NewActions();
        actions.OpenWithShell = uri =>
        {
            opened.Add(uri);
            return true;
        };

        var result = await actions.ExecuteAsync(new OpenEnergySaverFix());

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Equal(["ms-settings:batterysaver"], opened);
    }

    [Fact]
    public async Task Energy_saver_says_where_to_look_when_the_page_will_not_open()
    {
        var actions = NewActions();
        actions.OpenWithShell = static _ => false;

        var result = await actions.ExecuteAsync(new OpenEnergySaverFix());

        Assert.Equal(ActionOutcome.Failed, result.Outcome);
        Assert.Contains("Settings", result.Message);
    }

    // ---- clean-up commands --------------------------------------------------------------

    private static WindowsAppActions CleanupActions(TimeSpan? timeout = null, params string[] allowed) =>
        new(new AllowEverything(), FastOptions with
        {
            AllowedCleanupCommands = allowed,
            CleanupTimeout = timeout ?? TimeSpan.FromSeconds(30),
        });

    [Fact]
    public async Task An_allowed_cleanup_command_is_run()
    {
        var marker = Path.Combine(Path.GetTempPath(), "SproutTests", $"cleanup-{Guid.NewGuid():N}.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        var command = $"echo cleaned> \"{marker}\"";
        try
        {
            var result = await CleanupActions(null, command).ExecuteAsync(new RunCleanupCommandFix("test cache", command, null));

            Assert.Equal(ActionOutcome.Done, result.Outcome);
            Assert.Contains(command, result.Message);
            Assert.Equal("cleaned", File.ReadAllText(marker).Trim());
        }
        finally
        {
            File.Delete(marker);
        }
    }

    [Fact]
    public async Task A_command_that_is_not_on_the_allowed_list_is_refused_and_never_runs()
    {
        var marker = Path.Combine(Path.GetTempPath(), "SproutTests", $"cleanup-{Guid.NewGuid():N}.txt");
        var command = $"echo cleaned> \"{marker}\"";

        var withOtherList = await CleanupActions(null, "echo something else").ExecuteAsync(new RunCleanupCommandFix("test cache", command, null));
        var withDefaults = await NewActions().ExecuteAsync(new RunCleanupCommandFix("test cache", command, null));
        var smuggled = await NewActions().ExecuteAsync(new RunCleanupCommandFix("npm cache", $"npm cache clean --force & {command}", null));

        Assert.Equal(ActionOutcome.Refused, withOtherList.Outcome);
        Assert.Equal(ActionOutcome.Refused, withDefaults.Outcome);
        Assert.Equal(ActionOutcome.Refused, smuggled.Outcome);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void The_default_allowed_list_is_the_known_cleanup_commands()
    {
        Assert.Equal(CleanupCommands.Known.Select(static known => known.Command), new WindowsAppActionsOptions().AllowedCleanupCommands);
    }

    [Fact]
    public async Task A_cleanup_command_that_fails_reports_its_error_code_and_last_words()
    {
        const string Command = "echo something went wrong& exit 7";

        var result = await CleanupActions(null, Command).ExecuteAsync(new RunCleanupCommandFix("test cache", Command, null));

        Assert.Equal(ActionOutcome.Failed, result.Outcome);
        Assert.Contains("7", result.Message);
        Assert.Contains("something went wrong", result.Message);
    }

    [Fact]
    public async Task A_tool_that_is_not_installed_is_a_failure_not_a_crash()
    {
        const string Command = "sprout-no-such-tool-4f1c cache clean";

        var result = await CleanupActions(null, Command).ExecuteAsync(new RunCleanupCommandFix("test cache", Command, null));

        Assert.Equal(ActionOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task A_cleanup_command_that_waits_for_an_answer_gets_none()
    {
        // "set /p" asks a question. With no input it gives up at once instead of hanging.
        const string Command = "set /p answer=Really?";
        var started = Stopwatch.StartNew();

        var result = await CleanupActions(TimeSpan.FromSeconds(20), Command).ExecuteAsync(new RunCleanupCommandFix("test cache", Command, null));

        Assert.NotEqual(ActionOutcome.Done, result.Outcome);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(10), "The command should not have waited for input.");
    }

    [Fact]
    public async Task A_cleanup_command_that_takes_too_long_is_stopped()
    {
        const string Command = "ping -n 60 127.0.0.1";
        var started = Stopwatch.StartNew();

        var result = await CleanupActions(TimeSpan.FromSeconds(1), Command).ExecuteAsync(new RunCleanupCommandFix("test cache", Command, null));

        Assert.Equal(ActionOutcome.Failed, result.Outcome);
        Assert.Contains("stopped", result.Message);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task A_cancelled_cleanup_command_is_stopped()
    {
        const string Command = "ping -n 60 127.0.0.1";
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CleanupActions(null, Command).ExecuteAsync(new RunCleanupCommandFix("test cache", Command, null), cancel.Token));
    }

    // ---- Recycle Bin --------------------------------------------------------------------

    private static (long Items, long Bytes)? RecycleBin(string root)
    {
        var info = new SensorNative.SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SensorNative.SHQUERYRBINFO>() };
        return SensorNative.SHQueryRecycleBin(root, ref info) == 0 ? (info.i64NumItems, info.i64Size) : null;
    }

    /// <summary>
    /// A folder on a drive whose Recycle Bin is empty, or null. Emptying is permanent, so the
    /// tests below never run against a bin that holds anything of anyone's.
    /// </summary>
    private static string? FolderOnADriveWithAnEmptyBin()
    {
        foreach (var candidate in (string[])[Path.GetTempPath(), AppContext.BaseDirectory])
        {
            if (Path.GetPathRoot(Path.GetFullPath(candidate)) is { } root && RecycleBin(root) is { Items: 0 })
            {
                return Path.Combine(candidate, $"SproutBinTest-{Guid.NewGuid():N}");
            }
        }

        return null;
    }

    [Fact]
    public async Task Emptying_the_Recycle_Bin_deletes_what_is_in_it()
    {
        // Puts three files of its own in an empty bin and empties exactly those.
        if (FolderOnADriveWithAnEmptyBin() is not { } folder)
        {
            return;
        }

        var root = Path.GetPathRoot(folder)!;
        Directory.CreateDirectory(folder);
        try
        {
            for (var i = 1; i <= 3; i++)
            {
                var file = Path.Combine(folder, $"sprout-test-{i}.txt");
                File.WriteAllText(file, new string('x', 4096 * i));
                if (!MoveToRecycleBin(file))
                {
                    return; // no Recycle Bin for this drive or session
                }
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        if (RecycleBin(root) is not { Items: 3 } filled)
        {
            return; // the files didn't land in the bin, or something else did in the meantime
        }

        var actions = new WindowsAppActions(new AllowEverything(), FastOptions with { RecycleBinRoot = root });
        var result = await actions.ExecuteAsync(new EmptyRecycleBinFix(filled.Bytes, filled.Items));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Contains("3 item", result.Message);
        Assert.Equal(0, RecycleBin(root)?.Items);
    }

    [Fact]
    public async Task Emptying_an_empty_Recycle_Bin_is_done_already()
    {
        if (FolderOnADriveWithAnEmptyBin() is not { } folder)
        {
            return;
        }

        var actions = new WindowsAppActions(new AllowEverything(), FastOptions with { RecycleBinRoot = Path.GetPathRoot(folder) });
        var result = await actions.ExecuteAsync(new EmptyRecycleBinFix(0, 0));

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Contains("already empty", result.Message);
    }

    /// <summary>Recycles one file the way Explorer's Delete does, with every dialog turned off.</summary>
    private static bool MoveToRecycleBin(string path)
    {
        const uint FO_DELETE = 3;
        const ushort FOF_SILENT = 0x0004, FOF_NOCONFIRMATION = 0x0010, FOF_ALLOWUNDO = 0x0040, FOF_NOERRORUI = 0x0400;
        var operation = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = path + "\0\0", // a list of paths, ended by an empty one
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };
        return SHFileOperation(ref operation) == 0 && !operation.fAnyOperationsAborted;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public nint hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public nint hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT operation);

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(900, "900 bytes")]
    [InlineData(4096, "4 KB")]
    [InlineData(5 * 1024 * 1024, "5 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3 GB")]
    public void Sizes_are_written_for_people(long bytes, string expected)
    {
        Assert.Equal(expected, WindowsAppActions.FormatSize(bytes));
    }

    // ---- the action log -----------------------------------------------------------------

    [Fact]
    public async Task Every_executed_fix_is_logged_with_its_result_and_time()
    {
        var at = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var log = new RecordingLog();
        using var app = targets.Start("window");

        var refusing = new WindowsAppActions(new ProtectEverything(), FastOptions, log, new FakeClock(at));
        var allowing = new WindowsAppActions(Policy(), FastOptions, log, new FakeClock(at.AddMinutes(1)));
        var refusedFix = new ForceQuitAppFix(app.App, "Test app");
        var doneFix = new QuitAppFix(app.App, "Test app");

        var refused = await refusing.ExecuteAsync(refusedFix);
        var done = await allowing.ExecuteAsync(doneFix);

        Assert.Equal(2, log.Entries.Count);
        Assert.Same(refusedFix, log.Entries[0].Fix);
        Assert.Same(refused, log.Entries[0].Result);
        Assert.Equal(at, log.Entries[0].At);
        Assert.Same(doneFix, log.Entries[1].Fix);
        Assert.Same(done, log.Entries[1].Result);
        Assert.Equal(at.AddMinutes(1), log.Entries[1].At);
        Assert.Equal(ActionOutcome.Refused, refused.Outcome);
        Assert.Equal(ActionOutcome.Done, done.Outcome);
    }

    [Fact]
    public async Task A_fix_type_the_actions_do_not_know_fails_politely()
    {
        var result = await NewActions().ExecuteAsync(new UnknownFix());

        Assert.Equal(ActionOutcome.Failed, result.Outcome);
        Assert.Contains("Do something new", result.Message);
    }

    [Fact]
    public async Task A_missing_fix_is_a_programming_error()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => NewActions().ExecuteAsync(null!));
    }

    private sealed record UnknownFix() : FixOffer("Do something new", "Not a real fix.", FixRisk.Safe)
    {
        public override string Id => "unknown";
    }
}
