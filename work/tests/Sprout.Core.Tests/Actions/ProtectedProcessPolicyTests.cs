using Sprout.Core.Actions;
using Sprout.Core.Settings;

namespace Sprout.Core.Tests.Actions;

public class ProtectedProcessPolicyTests
{
    private const int UserSession = 1;

    private static ProcessInfo App(
        string name = "paintbox",
        string? path = @"C:\Program Files\Paintbox\paintbox.exe",
        int pid = 4321,
        int session = UserSession,
        bool elevated = false,
        bool service = false) =>
        new(pid, name, path, session, elevated, service);

    private static void AssertProtected(ProtectionDecision decision, string reasonContains)
    {
        Assert.True(decision.IsProtected);
        Assert.NotNull(decision.Reason);
        Assert.Contains(reasonContains, decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    // ---- ordinary apps ------------------------------------------------------------------

    [Fact]
    public void An_ordinary_app_is_allowed()
    {
        var decision = new ProtectedProcessPolicy().Check(App());

        Assert.False(decision.IsProtected);
        Assert.Null(decision.Reason);
        Assert.Same(ProtectionDecision.Allowed, decision);
    }

    [Theory]
    [InlineData("notepad")]
    [InlineData("chrome")]
    [InlineData("code")]
    [InlineData("node")]
    [InlineData("python")]
    [InlineData("systemsettings")] // starts with "system" but is an ordinary app
    [InlineData("cmder")]          // starts with "cmd" but isn't cmd
    [InlineData("sproutling")]     // starts with "sprout" but isn't Sprout
    public void Names_are_matched_whole_not_by_prefix(string name)
    {
        Assert.False(new ProtectedProcessPolicy().Check(App(name, $@"C:\Apps\{name}.exe")).IsProtected);
    }

    // ---- system processes ---------------------------------------------------------------

    public static TheoryData<string> EveryBuiltInSystemName()
    {
        var data = new TheoryData<string>();
        foreach (var name in ProtectedProcessDefaults.System)
        {
            data.Add(name);
        }

        foreach (var name in ProtectedProcessPolicy.MoreSystem)
        {
            data.Add(name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryBuiltInSystemName))]
    public void Every_system_process_is_protected_even_in_the_user_session(string name)
    {
        var decision = new ProtectedProcessPolicy().Check(App(name, $@"C:\Windows\System32\{name}.exe"));

        Assert.True(decision.IsProtected);
        Assert.False(string.IsNullOrWhiteSpace(decision.Reason));
    }

    [Theory]
    [InlineData("csrss")]
    [InlineData("winlogon")]
    [InlineData("lsass")]
    [InlineData("dwm")]
    [InlineData("svchost")]
    [InlineData("sihost")]
    [InlineData("explorer")]
    public void The_processes_named_in_the_hard_rule_are_protected(string name)
    {
        AssertProtected(new ProtectedProcessPolicy().Check(App(name, null)), "part of Windows");
    }

    [Theory]
    [InlineData("Explorer")]
    [InlineData("EXPLORER")]
    [InlineData("explorer.exe")]
    [InlineData("Explorer.EXE")]
    [InlineData("  explorer  ")]
    public void Names_match_whatever_the_case_and_with_or_without_exe(string name)
    {
        Assert.True(new ProtectedProcessPolicy().Check(App(name, @"C:\Windows\explorer.exe")).IsProtected);
    }

    [Fact]
    public void A_missing_name_falls_back_to_the_file_name_in_the_path()
    {
        var policy = new ProtectedProcessPolicy();

        Assert.True(policy.Check(App("", @"C:\Windows\explorer.exe")).IsProtected);
        Assert.True(policy.Check(App("", "C:/Windows/System32/svchost.exe")).IsProtected);
        Assert.False(policy.Check(App("", @"C:\Apps\paintbox.exe")).IsProtected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void The_idle_and_kernel_process_ids_are_protected_whatever_they_are_called(int pid)
    {
        AssertProtected(new ProtectedProcessPolicy().Check(App("anything", null, pid)), "Windows itself");
    }

    // ---- session 0 and services ---------------------------------------------------------

    [Fact]
    public void Anything_in_session_zero_is_protected()
    {
        var decision = new ProtectedProcessPolicy().Check(App("backupagent", @"C:\Program Files\Backup\backupagent.exe", session: 0));

        AssertProtected(decision, "service");
        Assert.Contains("backupagent", decision.Reason);
    }

    [Fact]
    public void A_service_in_the_user_session_is_protected()
    {
        AssertProtected(new ProtectedProcessPolicy().Check(App("syncservice", service: true)), "service");
    }

    [Fact]
    public void Being_administrator_does_not_unlock_services_or_system_processes()
    {
        var policy = new ProtectedProcessPolicy(sproutIsElevated: true);

        Assert.True(policy.Check(App("backupagent", session: 0)).IsProtected);
        Assert.True(policy.Check(App("syncservice", service: true)).IsProtected);
        Assert.True(policy.Check(App("lsass", elevated: true)).IsProtected);
        Assert.True(policy.Check(App("cmd", elevated: true)).IsProtected);
    }

    // ---- terminals ----------------------------------------------------------------------

    public static TheoryData<string> EveryBuiltInTerminalName()
    {
        var data = new TheoryData<string>();
        foreach (var name in ProtectedProcessDefaults.Terminals)
        {
            data.Add(name);
        }

        foreach (var name in ProtectedProcessPolicy.MoreTerminals)
        {
            data.Add(name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryBuiltInTerminalName))]
    public void Every_terminal_and_shell_is_protected(string name)
    {
        AssertProtected(new ProtectedProcessPolicy().Check(App(name, $@"C:\Tools\{name}.exe")), "terminal");
    }

    [Theory]
    [InlineData("WindowsTerminal")]
    [InlineData("cmd")]
    [InlineData("powershell")]
    [InlineData("pwsh")]
    [InlineData("conhost")]
    [InlineData("OpenConsole")]
    public void The_terminals_named_in_the_hard_rule_are_protected(string name)
    {
        AssertProtected(new ProtectedProcessPolicy().Check(App(name, null)), "terminal");
    }

    // ---- Sprout itself ------------------------------------------------------------------

    [Theory]
    [InlineData("Sprout")]
    [InlineData("sprout.exe")]
    [InlineData("Sprout.Probe")]
    [InlineData("Sprout.Mcp")]
    public void Sprout_never_offers_to_quit_itself(string name)
    {
        AssertProtected(new ProtectedProcessPolicy().Check(App(name, $@"C:\Apps\Sprout\{name}")), "Sprout itself");
    }

    [Fact]
    public void Sprouts_own_process_id_is_protected_whatever_the_exe_is_called()
    {
        var policy = new ProtectedProcessPolicy(ownProcessId: 777);

        AssertProtected(policy.Check(App("renamed-build", pid: 777)), "Sprout itself");
        Assert.False(policy.Check(App("renamed-build", pid: 778)).IsProtected);
    }

    // ---- elevation ----------------------------------------------------------------------

    [Fact]
    public void An_elevated_app_is_protected_when_Sprout_is_not_elevated()
    {
        var decision = new ProtectedProcessPolicy(sproutIsElevated: false).Check(App(elevated: true));

        AssertProtected(decision, "administrator");
    }

    [Fact]
    public void An_elevated_app_is_allowed_when_Sprout_is_elevated_too()
    {
        Assert.False(new ProtectedProcessPolicy(sproutIsElevated: true).Check(App(elevated: true)).IsProtected);
    }

    [Fact]
    public void Sprout_is_assumed_not_elevated_by_default()
    {
        Assert.True(new ProtectedProcessPolicy().Check(App(elevated: true)).IsProtected);
    }

    // ---- the never-quit list ------------------------------------------------------------

    [Theory]
    [InlineData("paintbox.exe")]
    [InlineData("paintbox")]
    [InlineData("PAINTBOX.EXE")]
    [InlineData("  paintbox.exe  ")]
    [InlineData("\"paintbox.exe\"")]
    public void A_never_quit_name_protects_that_app(string entry)
    {
        var decision = new ProtectedProcessPolicy([entry]).Check(App());

        AssertProtected(decision, "never-quit list");
    }

    [Theory]
    [InlineData(@"C:\Program Files\Paintbox\paintbox.exe")]
    [InlineData(@"c:\program files\paintbox\PAINTBOX.EXE")]
    [InlineData("C:/Program Files/Paintbox/paintbox.exe")]
    [InlineData("\"C:\\Program Files\\Paintbox\\paintbox.exe\"")]
    public void A_never_quit_path_protects_that_exact_app(string entry)
    {
        AssertProtected(new ProtectedProcessPolicy([entry]).Check(App()), "never-quit list");
    }

    [Fact]
    public void A_never_quit_path_does_not_protect_another_copy_of_the_app()
    {
        var policy = new ProtectedProcessPolicy([@"C:\Program Files\Paintbox\paintbox.exe"]);

        Assert.False(policy.Check(App(path: @"D:\Portable\paintbox.exe")).IsProtected);
        Assert.False(policy.Check(App(path: null)).IsProtected);
    }

    [Fact]
    public void A_never_quit_name_protects_every_copy_of_the_app()
    {
        var policy = new ProtectedProcessPolicy(["paintbox.exe"]);

        Assert.True(policy.Check(App(path: @"D:\Portable\paintbox.exe")).IsProtected);
        Assert.True(policy.Check(App(path: null)).IsProtected);
    }

    [Fact]
    public void Other_apps_stay_allowed_when_the_never_quit_list_has_entries()
    {
        var policy = new ProtectedProcessPolicy(["paintbox.exe", @"C:\Apps\editor.exe"]);

        Assert.False(policy.Check(App("musicbox", @"C:\Apps\musicbox.exe")).IsProtected);
        Assert.False(policy.Check(App("paintbox2", @"C:\Apps\paintbox2.exe")).IsProtected);
    }

    [Fact]
    public void Blank_never_quit_entries_are_ignored()
    {
        var policy = new ProtectedProcessPolicy(["", "   ", "\"\"", null!]);

        Assert.False(policy.Check(App()).IsProtected);
        Assert.False(policy.Check(App("", null)).IsProtected);
    }

    [Fact]
    public void The_policy_can_be_built_from_settings()
    {
        var settings = new SproutSettings { NeverQuit = ["paintbox.exe"] };

        var policy = ProtectedProcessPolicy.FromSettings(settings, sproutIsElevated: false, ownProcessId: 99);

        Assert.True(policy.Check(App()).IsProtected);
        Assert.True(policy.Check(App("other", pid: 99)).IsProtected);
        Assert.False(policy.Check(App("other", @"C:\Apps\other.exe")).IsProtected);
    }

    // ---- which reason wins --------------------------------------------------------------

    [Fact]
    public void The_most_fundamental_reason_is_the_one_shown()
    {
        var policy = new ProtectedProcessPolicy(["explorer.exe", "cmd.exe", "paintbox.exe"]);

        // A system process that is also elevated, in session 0 and on the list: "part of Windows".
        AssertProtected(policy.Check(App("explorer", session: 0, elevated: true, service: true)), "part of Windows");

        // A terminal that is also elevated and on the list: "terminal".
        AssertProtected(policy.Check(App("cmd", elevated: true)), "terminal");

        // An elevated app that is also on the list: "administrator".
        AssertProtected(policy.Check(App("paintbox", elevated: true)), "administrator");
    }

    [Fact]
    public void Reasons_name_the_process()
    {
        var policy = new ProtectedProcessPolicy(["paintbox"]);

        Assert.Contains("explorer", policy.Check(App("explorer")).Reason);
        Assert.Contains("pwsh", policy.Check(App("pwsh")).Reason);
        Assert.Contains("paintbox", policy.Check(App()).Reason);
        Assert.Contains("Process 4321", policy.Check(App("", null, session: 0)).Reason);
    }

    // ---- checking a whole app -----------------------------------------------------------

    [Fact]
    public void An_app_is_allowed_when_all_its_processes_are()
    {
        var policy = new ProtectedProcessPolicy();

        Assert.False(policy.CheckAll([App(pid: 1001), App(pid: 1002), App(pid: 1003)]).IsProtected);
        Assert.False(policy.CheckAll([]).IsProtected);
    }

    [Fact]
    public void One_protected_process_protects_the_whole_app()
    {
        var policy = new ProtectedProcessPolicy();

        var decision = policy.CheckAll([App(pid: 1001), App(pid: 1002, elevated: true), App(pid: 1003)]);

        AssertProtected(decision, "administrator");
    }
}
