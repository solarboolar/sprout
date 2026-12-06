using Sprout.Core.Apps;
using Sprout.Windows.Actions;

namespace Sprout.Windows.Tests.Actions;

/// <summary>The read-only pieces under the actions: command lines, process facts, windows.</summary>
[Collection(ActionsCollection.Name)]
public class InspectionTests(TestTargetApp targets)
{
    // ---- taking a command line apart ----------------------------------------------------

    [Theory]
    [InlineData(@"C:\Apps\tool.exe", "")]
    [InlineData(@"C:\Apps\tool.exe --fast", "--fast")]
    [InlineData(@"""C:\Program Files\Tool\tool.exe""", "")]
    [InlineData(@"""C:\Program Files\Tool\tool.exe"" --fast ""two words""", @"--fast ""two words""")]
    [InlineData(@"""C:\Program Files\Tool\tool.exe""   --keep   spacing  ", "--keep   spacing")]
    [InlineData(@"""C:\Program Files\Tool\tool.exe""--glued", "--glued")]
    [InlineData("tool.exe\t--tabbed", "--tabbed")]
    [InlineData(@"tool.exe ""C:\path with\trailing slash\\"" next", @"""C:\path with\trailing slash\\"" next")]
    [InlineData(@"""unterminated name", "")]
    [InlineData("   ", "")]
    [InlineData("", "")]
    public void Arguments_are_everything_after_the_program_name_untouched(string commandLine, string expected)
    {
        Assert.Equal(expected, LaunchCommand.ArgumentsOf(commandLine));
    }

    // ---- facts about processes ----------------------------------------------------------

    [Fact]
    public void An_app_is_found_by_its_exact_executable_path()
    {
        using var app = targets.Start("idle");
        using var second = targets.StartAnother(app, "idle");
        using var other = targets.Start("idle");

        var found = ProcessInspector.FindApp(app.App);

        Assert.Equal(new[] { app.Pid, second.Pid }.Order(), found.Select(static target => target.Pid).Order());
        Assert.All(found, target =>
        {
            Assert.Equal(app.Name, target.Info.Name);
            Assert.Equal(app.ExecutablePath, target.Info.ExecutablePath, ignoreCase: true);
            Assert.Equal(ProcessInspector.CurrentSessionId, target.Info.SessionId);
            Assert.False(target.Info.IsService);
            Assert.Equal(WindowsAppActions.IsCurrentProcessElevated(), target.Info.IsElevated);
            Assert.True(target.CreateTime > 0);
        });
    }

    [Fact]
    public void The_path_is_matched_whatever_its_case()
    {
        using var app = targets.Start("idle");

        Assert.Single(ProcessInspector.FindApp(new AppId(app.ExecutablePath.ToUpperInvariant())));
        Assert.Single(ProcessInspector.FindApp(new AppId(app.ExecutablePath.ToLowerInvariant())));
    }

    [Fact]
    public void A_same_named_exe_in_another_folder_is_a_different_app()
    {
        using var app = targets.Start("idle");
        var elsewhere = new AppId(Path.Combine(Path.GetTempPath(), "SproutTests", "elsewhere", Path.GetFileName(app.ExecutablePath)));

        Assert.Empty(ProcessInspector.FindApp(elsewhere));
    }

    [Fact]
    public void The_command_line_of_a_process_can_be_read_back()
    {
        using var app = targets.Start("idle", "--note", "two words");

        var commandLine = ProcessInspector.CommandLine(app.Pid);

        Assert.NotNull(commandLine);
        Assert.Contains(Path.GetFileName(app.ExecutablePath), commandLine, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("--note \"two words\"", commandLine);
    }

    [Fact]
    public void An_ordinary_program_has_no_Store_app_identity()
    {
        using var app = targets.Start("idle");

        Assert.Null(ProcessInspector.AppUserModelId(app.Pid));
    }

    [Fact]
    public void A_process_that_has_gone_is_not_found()
    {
        using var app = targets.Start("window");
        var pid = app.Pid;
        Assert.NotNull(ProcessInspector.FindProcess(pid));

        app.Dispose();

        Assert.Null(ProcessInspector.CommandLine(pid));
        Assert.Empty(ProcessInspector.FindApp(app.App));
    }

    // ---- windows ------------------------------------------------------------------------

    [Fact]
    public void An_apps_window_is_found_and_counts_as_its_main_window()
    {
        using var app = targets.Start("window");
        using var windowless = targets.Start("idle");

        var windows = AppWindows.Find(new HashSet<int> { app.Pid, windowless.Pid });

        var window = Assert.Single(windows);
        Assert.Equal(app.Pid, window.Pid);
        Assert.True(window.IsMain);
        Assert.NotEqual(0, window.Handle);
    }

    [Fact]
    public void No_processes_means_no_windows()
    {
        Assert.Empty(AppWindows.Find(new HashSet<int>()));
    }

    // ---- a process ID that was reused ---------------------------------------------------

    [Fact]
    public void A_process_whose_start_time_does_not_match_is_never_opened()
    {
        using var app = targets.Start("idle");
        var real = Assert.Single(ProcessInspector.FindApp(app.App));
        var impostor = real with { CreateTime = real.CreateTime - 1 };

        using var open = OpenProcesses.Open([impostor], ActionNative.PROCESS_TERMINATE | ActionNative.SYNCHRONIZE);

        Assert.Equal(0, open.Count);
        Assert.Equal(0, open.Denied);
        Assert.Equal(0, open.TerminateAll());
        Assert.True(app.IsRunning);
    }
}
