using System.Diagnostics;
using Sprout.Core.Signals;
using Sprout.Windows.Sensors;

namespace Sprout.Windows.Tests.Sensors;

/// <summary>Per-app usage against the real process list. Child processes used here are harmless (ping to localhost).</summary>
public class AppUsageSourceTests
{
    private static AppUsage Mine(WindowsAppUsageSource source, IReadOnlyList<AppUsage> apps)
    {
        var mine = source.LastAppByPid[Environment.ProcessId];
        return apps.Single(a => a.App == mine);
    }

    private static Process StartHarmlessChild() => Process.Start(new ProcessStartInfo
    {
        FileName = Path.Combine(Environment.SystemDirectory, "PING.EXE"),
        Arguments = "-n 30 127.0.0.1",
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
    })!;

    [Fact]
    public void Sample_lists_apps_with_sane_numbers()
    {
        using var source = new WindowsAppUsageSource();
        var apps = source.Sample();

        Assert.NotEmpty(apps);
        Assert.All(apps, app =>
        {
            Assert.False(string.IsNullOrWhiteSpace(app.DisplayName));
            Assert.True(app.ProcessCount >= 1);
            Assert.True(app.PrivateBytes >= 0);
            Assert.True(app.WorkingSetBytes >= 0);
            Assert.Equal(0, app.CpuPercent); // first sample has nothing to compare with
        });

        // Each app appears once, and the list is ordered by memory.
        Assert.Equal(apps.Count, apps.Select(a => a.App).Distinct().Count());
        Assert.Equal(apps.OrderByDescending(a => a.PrivateBytes).Select(a => a.PrivateBytes), apps.Select(a => a.PrivateBytes));
    }

    [Fact]
    public void Every_process_is_counted_exactly_once()
    {
        using var source = new WindowsAppUsageSource { TrackPids = true };
        var apps = source.Sample();

        Assert.Equal(source.LastAppByPid.Count, apps.Sum(a => a.ProcessCount));
        Assert.DoesNotContain(0, source.LastAppByPid.Keys); // the idle process isn't an app

        // Processes start and stop while we look, so allow a little drift.
        var expected = Process.GetProcesses().Length - 1;
        Assert.InRange(source.LastAppByPid.Count, expected - 25, expected + 25);
    }

    [Fact]
    public void This_process_is_found_with_a_real_path_and_matching_memory()
    {
        using var source = new WindowsAppUsageSource { TrackPids = true };
        var mine = Mine(source, source.Sample());

        // Our group is the test host or whatever launched it; either way a real exe on disk.
        Assert.True(File.Exists(mine.App.ExecutablePath), mine.App.ExecutablePath);

        using var self = Process.GetCurrentProcess();
        Assert.True(mine.PrivateBytes >= self.PrivateMemorySize64 / 2, "group memory includes this process");
        Assert.True(mine.WorkingSetBytes > 0);
    }

    [Fact]
    public void Cpu_used_by_this_process_shows_up_in_its_app()
    {
        using var source = new WindowsAppUsageSource { TrackPids = true };
        source.Sample();
        BasicSensorTests.BurnCpu(TimeSpan.FromMilliseconds(1500), threads: 1);
        var apps = source.Sample();
        var mine = Mine(source, apps);

        // One spinning thread is one core's worth: 100 / cores percent of the machine.
        var oneCore = 100.0 / Environment.ProcessorCount;
        Assert.True(mine.CpuPercent > oneCore * 0.4, $"expected about {oneCore:0.0}%, got {mine.CpuPercent:0.00}%");
        Assert.InRange(apps.Sum(a => a.CpuPercent), 0.0, 101.0);
    }

    [Fact]
    public void Child_process_is_merged_into_the_app_that_started_it()
    {
        using var child = StartHarmlessChild();
        try
        {
            using var source = new WindowsAppUsageSource { TrackPids = true };
            source.Sample();

            var mine = source.LastAppByPid[Environment.ProcessId];
            Assert.True(source.LastAppByPid.TryGetValue(child.Id, out var childApp), "child process was listed");
            Assert.Equal(mine, childApp);
            Assert.False(string.Equals("PING.EXE", childApp.FileName, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            child.Kill();
            child.WaitForExit(5000);
        }
    }

    [Fact]
    public void Exited_processes_are_forgotten()
    {
        using var source = new WindowsAppUsageSource { TrackPids = true };
        int childId;
        using (var child = StartHarmlessChild())
        {
            childId = child.Id;
            source.Sample();
            Assert.Contains(childId, source.LastAppByPid.Keys);
            child.Kill();
            child.WaitForExit(5000);
        }

        source.Sample();
        Assert.DoesNotContain(childId, source.LastAppByPid.Keys);
    }

    [Fact]
    public void Display_names_come_from_version_info()
    {
        var names = new AppNames();
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        var name = names.ForPath(explorer);
        var expected = FileVersionInfo.GetVersionInfo(explorer).FileDescription;

        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.Equal(expected, name);
        Assert.Same(name, names.ForPath(explorer.ToUpperInvariant())); // cached, case-insensitive
    }

    [Fact]
    public void Display_name_falls_back_to_the_file_name()
    {
        Assert.Equal("ghost", new AppNames().ForPath(@"C:\does\not\exist\ghost.exe"));
        Assert.Equal("svchost", AppNames.ForImageName("svchost.exe"));
        Assert.Equal("System", AppNames.ForImageName("System"));
    }

    [Fact]
    public void Process_image_is_found_for_this_process_and_hidden_for_system()
    {
        var mine = ProcessImage.Query(Environment.ProcessId);
        Assert.Equal(Environment.ProcessPath, mine.ExecutablePath, ignoreCase: true);
        Assert.False(mine.IsPackaged);

        Assert.Null(ProcessImage.Query(4).ExecutablePath);
        Assert.Null(ProcessImage.Query(0).ExecutablePath);
    }

    [Fact]
    public void Protected_system_process_path_is_found_without_a_handle()
    {
        // csrss refuses a handle even to administrators, so this exercises the by-PID lookup.
        using var table = new ProcessTable();
        var rows = new List<ProcessRow>();
        Assert.True(table.Read(rows));
        var csrss = rows.First(r => r.ImageName.Equals("csrss.exe", StringComparison.OrdinalIgnoreCase));

        var expected = Path.Combine(Environment.SystemDirectory, "csrss.exe");
        Assert.Equal(expected, ProcessImage.Query(csrss.Pid).ExecutablePath, ignoreCase: true);
        Assert.Equal(expected, DevicePaths.TryGetExecutablePath(csrss.Pid), ignoreCase: true);
    }

    [Fact]
    public void Device_paths_translate_to_drive_letters()
    {
        var mine = DevicePaths.TryGetDevicePath(Environment.ProcessId);
        Assert.NotNull(mine);
        Assert.StartsWith(@"\Device\", mine);
        Assert.Equal(Environment.ProcessPath, DevicePaths.ToDrivePath(mine), ignoreCase: true);

        Assert.Null(DevicePaths.ToDrivePath(@"\Device\NoSuchVolume99\app.exe"));
        Assert.Null(DevicePaths.TryGetExecutablePath(0));
    }

    [Fact]
    public void Process_table_matches_this_process()
    {
        using var table = new ProcessTable();
        var rows = new List<ProcessRow>();
        Assert.True(table.Read(rows));

        using var self = Process.GetCurrentProcess();
        var mine = rows.Single(r => r.Pid == Environment.ProcessId);

        Assert.Equal(self.StartTime.ToFileTimeUtc(), mine.CreateTime);
        Assert.Equal(self.SessionId, mine.SessionId);
        Assert.Equal(Path.GetFileName(Environment.ProcessPath), mine.ImageName, ignoreCase: true);
        Assert.InRange(mine.PrivateBytes, self.PrivateMemorySize64 / 2, self.PrivateMemorySize64 * 2);
        Assert.InRange(mine.PrivateWorkingSetBytes, 1, mine.WorkingSetBytes);
        Assert.InRange(mine.CpuTime, 1, TimeSpan.FromHours(1).Ticks);
        Assert.Contains(rows, r => r.Pid == 4 && r.ImageName == "System");
    }

    [Fact]
    public void Gpu_values_are_missing_or_percentages()
    {
        using var source = new WindowsAppUsageSource { GpuInterval = TimeSpan.FromMilliseconds(300) };
        source.Sample();
        Thread.Sleep(500);
        source.Sample();
        Thread.Sleep(500);
        var apps = source.Sample();

        Assert.All(apps, app =>
        {
            if (app.GpuPercent is { } gpu)
            {
                Assert.InRange(gpu, 0.0, 100.0);
            }
        });

        if (!source.GpuAvailable)
        {
            Assert.All(apps, app => Assert.Null(app.GpuPercent));
        }
    }

    [Fact]
    public void Repeated_sampling_is_cheap()
    {
        using var source = new WindowsAppUsageSource();
        source.Sample(); // first call pays for path and name lookups

        var watch = Stopwatch.StartNew();
        const int Rounds = 10;
        for (var i = 0; i < Rounds; i++)
        {
            source.Sample();
        }

        var perSample = watch.Elapsed.TotalMilliseconds / Rounds;

        // Budget: sampled every 5 s, so 100 ms would already be 2% of one core. Typical is ~5 ms.
        Assert.True(perSample < 100, $"sampling took {perSample:0.0} ms");
    }
}
