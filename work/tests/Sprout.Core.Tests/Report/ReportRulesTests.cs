using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;

namespace Sprout.Core.Tests.Report;

/// <summary>Which report rows may offer a fix, what counts as a developer leftover, and the report's wording.</summary>
public class ReportRulesTests
{
    private static readonly ProtectedProcessPolicy Policy = new(neverQuit: ["chat.exe"]);

    // ---- protection ---------------------------------------------------------------------

    [Fact]
    public void An_ordinary_app_may_be_offered_for_quitting()
    {
        Assert.False(ReportProtection.ForApp(Policy, Scenarios.Browser).IsProtected);
    }

    [Theory]
    [InlineData(@"C:\Windows\explorer.exe", "part of Windows")]
    [InlineData(@"C:\Windows\System32\svchost.exe", "part of Windows")]
    [InlineData(@"C:\Program Files\WindowsApps\Terminal\WindowsTerminal.exe", "terminal")]
    [InlineData(@"C:\Windows\System32\cmd.exe", "terminal")]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe", "terminal")]
    [InlineData(@"C:\Program Files\Sprout\Sprout.exe", "Sprout itself")]
    [InlineData(@"C:\Apps\ChatApp\chat.exe", "never-quit list")]
    public void Protected_programs_are_never_offered_and_the_reason_is_given(string path, string reason)
    {
        var decision = ReportProtection.ForApp(Policy, new AppId(path));

        Assert.True(decision.IsProtected);
        Assert.Contains(reason, decision.Reason);
    }

    [Fact]
    public void A_program_windows_will_not_describe_is_left_alone()
    {
        // The sensors know such a program only by its file name: no folder.
        var decision = ReportProtection.ForApp(Policy, new AppId("SecretAgent.exe"));

        Assert.True(decision.IsProtected);
        Assert.Contains("SecretAgent", decision.Reason);
    }

    [Fact]
    public void A_local_server_of_the_users_own_may_be_offered_for_stopping()
    {
        var listener = new ListeningPort("TCP", "127.0.0.1", 3000, 4242, new AppId(@"C:\Apps\DevServer\devserver.exe"), "DevServer");

        Assert.False(ReportProtection.ForListener(Policy, listener).IsProtected);
    }

    [Fact]
    public void A_listener_that_belongs_to_windows_is_never_offered_for_stopping()
    {
        var service = new ListeningPort("TCP", "0.0.0.0", 135, 1108, new AppId("svchost.exe"), "svchost");
        var kernel = new ListeningPort("TCP", "0.0.0.0", 445, 4, new AppId("System"), "System");
        var unknown = new ListeningPort("TCP", "0.0.0.0", 5040, 999, null, null);

        Assert.True(ReportProtection.ForListener(Policy, service).IsProtected);
        Assert.True(ReportProtection.ForListener(Policy, kernel).IsProtected);
        Assert.True(ReportProtection.ForListener(Policy, unknown).IsProtected);
    }

    [Fact]
    public void Every_made_up_server_but_the_windows_one_can_be_stopped()
    {
        var open = SimulatedWeek.Ports().Where(port => !ReportProtection.ForListener(Policy, port).IsProtected);

        Assert.Equal([3000, 8384], open.Select(port => port.Port));
    }

    // ---- developer leftovers ------------------------------------------------------------

    [Theory]
    [InlineData("node_modules", LeftoverKind.NodeModules)]
    [InlineData("Node_Modules", LeftoverKind.NodeModules)]
    [InlineData(".venv", LeftoverKind.PythonEnvironment)]
    [InlineData("venv", LeftoverKind.PythonEnvironment)]
    public void Some_folders_are_leftovers_by_name_alone(string name, LeftoverKind kind)
    {
        Assert.Equal(kind, DevLeftoverRules.Classify(name, []));
    }

    [Theory]
    [InlineData("bin", "Notes.csproj")]
    [InlineData("obj", "Notes.csproj")]
    [InlineData("OBJ", "Maths.fsproj")]
    [InlineData("target", "Cargo.toml")]
    public void Build_output_counts_only_next_to_its_project_file(string name, string projectFile)
    {
        Assert.Equal(LeftoverKind.BuildOutput, DevLeftoverRules.Classify(name, ["readme.md", projectFile]));
        Assert.Null(DevLeftoverRules.Classify(name, ["readme.md"]));
    }

    [Theory]
    [InlineData("src")]
    [InlineData("Documents")]
    [InlineData("modules")]
    public void Ordinary_folders_are_not_leftovers(string name)
    {
        Assert.Null(DevLeftoverRules.Classify(name, ["Notes.csproj", "Cargo.toml", "package.json"]));
    }

    [Theory]
    [InlineData(".git", true)]
    [InlineData("$RECYCLE.BIN", true)]
    [InlineData("src", false)]
    public void Version_control_and_windows_folders_are_not_searched(string name, bool skipped)
    {
        Assert.Equal(skipped, DevLeftoverRules.SkipWhenSearching(name));
    }

    [Fact]
    public void Every_cleaning_command_a_cache_names_is_one_sprout_is_allowed_to_run()
    {
        foreach (var cache in DevLeftoverRules.KnownCaches)
        {
            if (cache.CleanupName is null)
            {
                Assert.Null(cache.Cleanup);
                continue;
            }

            Assert.NotNull(cache.Cleanup);
            Assert.True(CleanupCommands.IsKnown(cache.Cleanup.Command), cache.Name);
        }
    }

    [Fact]
    public void Known_caches_have_distinct_names_and_relative_folders()
    {
        var caches = DevLeftoverRules.KnownCaches;

        Assert.Equal(caches.Count, caches.Select(cache => cache.Name).Distinct().Count());
        Assert.All(caches, cache => Assert.False(Path.IsPathRooted(cache.RelativePath.Replace('\\', '/')), cache.Name));
    }

    [Fact]
    public void Every_kind_of_leftover_has_a_name_and_says_how_it_comes_back()
    {
        foreach (var kind in Enum.GetValues<LeftoverKind>())
        {
            Assert.NotEmpty(DevLeftoverRules.Label(kind));
            Assert.NotEmpty(DevLeftoverRules.HowItComesBack(kind));
        }
    }

    // ---- wording ------------------------------------------------------------------------

    [Theory]
    [InlineData(0, "under a minute")]
    [InlineData(59, "under a minute")]
    [InlineData(60, "1 min")]
    [InlineData(25 * 60, "25 min")]
    [InlineData(3600, "1 h")]
    [InlineData((3 * 3600) + (10 * 60) + 59, "3 h 10 min")]
    [InlineData(24 * 3600, "1 d")]
    [InlineData((2 * 24 * 3600) + (4 * 3600) + 1800, "2 d 4 h")]
    public void Lengths_of_time_are_short_and_rounded_down(int seconds, string expected)
    {
        Assert.Equal(expected, ReportText.Span(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(0L, "under 1 MB")]
    [InlineData(500_000L, "under 1 MB")]
    [InlineData(512L * 1024 * 1024, "512 MB")]
    [InlineData(6656L * 1024 * 1024, "6.5 GB")]
    public void Sizes_read_like_the_rest_of_sprout(long bytes, string expected)
    {
        Assert.Equal(expected, ReportText.Bytes(bytes));
    }

    [Theory]
    [InlineData(0, "0%")]
    [InlineData(0.44, "0.4%")]
    [InlineData(4, "4%")]
    [InlineData(12.4, "12%")]
    [InlineData(78.4, "78%")]
    public void Percentages_keep_a_decimal_only_while_small(double value, string expected)
    {
        Assert.Equal(expected, ReportText.Percent(value));
    }

    [Fact]
    public void Moods_and_counts_are_worded_for_people()
    {
        Assert.Equal("Root-bound", ReportText.Label(Mood.RootBound));
        Assert.Equal("1 app", ReportText.Count(1, "app"));
        Assert.Equal("3 apps", ReportText.Count(3, "app"));
    }
}
