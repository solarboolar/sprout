using Sprout.Windows.Sensors;

namespace Sprout.Windows.Tests.Sensors;

/// <summary>The grouping rule is pure logic, so these use made-up process lists.</summary>
public class AppGrouperTests
{
    private const string Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string Code = @"C:\Apps\Code\Code.exe";
    private const string Node = @"C:\Program Files\nodejs\node.exe";
    private const string Explorer = @"C:\Windows\explorer.exe";

    private static GroupingProcess P(int pid, int parent, string path, long created = 0, bool window = false, int session = 1) =>
        new(pid, parent, created == 0 ? pid : created, session, System.IO.Path.GetFileName(path), path, window);

    /// <summary>Returns pid -> app key for every process.</summary>
    private static Dictionary<int, string> Group(params GroupingProcess[] processes)
    {
        var roots = new int[processes.Length];
        AppGrouper.FindRoots(processes, roots, new Dictionary<int, int>());
        return processes
            .Select((p, i) => (p.Pid, Key: AppGrouper.KeyOf(processes[roots[i]])))
            .ToDictionary(x => x.Pid, x => x.Key);
    }

    [Fact]
    public void Helper_processes_with_the_same_exe_are_one_app()
    {
        var apps = Group(
            P(100, 10, Explorer),
            P(200, 100, Chrome, window: true),
            P(201, 200, Chrome),
            P(202, 200, Chrome),
            P(203, 202, Chrome));

        Assert.All(new[] { 200, 201, 202, 203 }, pid => Assert.Equal(Chrome, apps[pid]));
        Assert.Equal(Explorer, apps[100]);
    }

    [Fact]
    public void Child_with_a_different_exe_merges_into_its_parent_app()
    {
        var apps = Group(
            P(100, 10, Explorer),
            P(300, 100, Code, window: true),
            P(301, 300, Code),
            P(302, 301, Node),
            P(303, 302, @"C:\Apps\Code\resources\rg.exe"));

        Assert.Equal(Code, apps[302]);
        Assert.Equal(Code, apps[303]);
    }

    [Fact]
    public void Explorer_does_not_swallow_the_apps_it_launches()
    {
        var apps = Group(
            P(100, 10, Explorer),
            P(400, 100, @"C:\Windows\notepad.exe"),
            P(500, 100, Chrome));

        Assert.Equal(@"C:\Windows\notepad.exe", apps[400]);
        Assert.Equal(Chrome, apps[500]);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe")]
    [InlineData(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Terminal\WindowsTerminal.exe")]
    public void Commands_started_from_a_terminal_are_their_own_apps(string shell)
    {
        var apps = Group(
            P(100, 10, Explorer),
            P(600, 100, shell),
            P(601, 600, Node),
            P(602, 601, @"C:\tools\esbuild.exe"));

        Assert.Equal(shell, apps[600]);
        Assert.Equal(Node, apps[601]);
        Assert.Equal(Node, apps[602]); // node's own helper still merges into node
    }

    [Fact]
    public void A_shell_inside_an_editor_stays_a_shell_and_does_not_hide_in_the_editor()
    {
        var pwsh = @"C:\Program Files\PowerShell\7\pwsh.exe";
        var apps = Group(
            P(300, 100, Code, window: true),
            P(310, 300, pwsh),
            P(311, 310, Node));

        Assert.Equal(pwsh, apps[310]);
        Assert.Equal(Node, apps[311]);
    }

    [Fact]
    public void Child_with_its_own_window_is_its_own_app()
    {
        // A browser opened from a link in a chat app is the chat app's child process.
        var chat = @"C:\Apps\Chat\chat.exe";
        var apps = Group(
            P(700, 100, chat, window: true),
            P(701, 700, chat),
            P(800, 701, Chrome, window: true),
            P(801, 800, Chrome));

        Assert.Equal(chat, apps[701]);
        Assert.Equal(Chrome, apps[800]);
        Assert.Equal(Chrome, apps[801]);
    }

    [Fact]
    public void A_reused_parent_pid_is_not_treated_as_the_parent()
    {
        // Process 900 says its parent is 50, but the process now called 50 started later:
        // the real parent exited and Windows handed its PID to something else.
        var apps = Group(
            P(50, 10, Chrome, created: 5000),
            P(900, 50, Node, created: 1000));

        Assert.Equal(Node, apps[900]);
    }

    [Fact]
    public void Missing_parent_makes_the_process_its_own_app()
    {
        var apps = Group(P(950, 12345, Node));
        Assert.Equal(Node, apps[950]);
    }

    [Fact]
    public void Parent_in_another_session_does_not_adopt()
    {
        var apps = Group(
            P(20, 4, @"C:\Services\agent.exe", session: 0),
            P(960, 20, @"C:\Services\ui.exe", session: 1));

        Assert.Equal(@"C:\Services\ui.exe", apps[960]);
    }

    [Fact]
    public void Processes_without_a_readable_path_group_by_image_name()
    {
        var a = new GroupingProcess(1000, 600, 1000, 0, "svchost.exe", null, false);
        var b = new GroupingProcess(1001, 600, 1001, 0, "svchost.exe", null, false);
        var apps = Group(a, b);

        Assert.Equal("svchost.exe", apps[1000]);
        Assert.Equal("svchost.exe", apps[1001]);
    }

    [Fact]
    public void System_process_is_never_merged_or_a_parent()
    {
        var system = new GroupingProcess(4, 0, 1, 0, "System", null, false);
        var child = new GroupingProcess(120, 4, 2, 0, "Registry", null, false);
        var apps = Group(system, child);

        Assert.Equal("System", apps[4]);
        Assert.Equal("Registry", apps[120]);
    }

    [Fact]
    public void Deep_chains_and_self_parents_do_not_loop()
    {
        var chain = Enumerable.Range(0, 200)
            .Select(i => P(2000 + i, i == 0 ? 2000 : 2000 + i - 1, i == 0 ? Code : Node))
            .ToArray();

        var apps = Group(chain);

        Assert.Equal(200, apps.Count);
        Assert.Equal(Code, apps[2000]);
        Assert.Equal(Code, apps[2001]);
    }

    [Fact]
    public void Boundary_names_are_case_insensitive()
    {
        Assert.True(AppGrouper.IsBoundary("EXPLORER.EXE"));
        Assert.True(AppGrouper.IsBoundary("Cmd.exe"));
        Assert.False(AppGrouper.IsBoundary("chrome.exe"));
    }
}
