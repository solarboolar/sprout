using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Settings;
using Sprout.Windows.Actions;

namespace Sprout.Windows.Tests.Actions;

/// <summary>
/// Tests that start, close or end processes share this collection, so they run one at a
/// time and share one build of the test target.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ActionsCollection : ICollectionFixture<TestTargetApp>
{
    public const string Name = "Actions";
}

/// <summary>
/// Builds <see cref="TestTargetProgram"/> into a standalone exe once per test run (the
/// result is cached in the temp folder) and starts copies of it for tests to act on.
/// Every started copy has its own exe name, so a test can only ever reach its own target.
/// </summary>
public sealed class TestTargetApp : IDisposable
{
    private const string ProjectFile = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>WinExe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <AssemblyName>SproutTestTarget</AssemblyName>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <SatelliteResourceLanguages>en</SatelliteResourceLanguages>
          </PropertyGroup>
        </Project>
        """;

    private const string EntryPoint = "return Sprout.Windows.Tests.Actions.TestTargetProgram.Run(args);\n";

    private readonly string _outputFolder;
    private readonly List<RunningTarget> _started = [];

    public TestTargetApp()
    {
        var source = File.ReadAllText(FindSource());
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source + ProjectFile + EntryPoint)))[..16];
        var root = Path.Combine(Path.GetTempPath(), "SproutTests", "target-" + hash);
        _outputFolder = Path.Combine(root, "out");

        // One build at a time, even if two test runs start together.
        using var gate = new Mutex(false, "SproutTests-target-" + hash);
        try
        {
            gate.WaitOne(TimeSpan.FromMinutes(5));
        }
        catch (AbandonedMutexException)
        {
            // The previous holder crashed; the lock is ours now.
        }

        try
        {
            if (!File.Exists(Path.Combine(root, "built.ok")))
            {
                Build(root, source);
            }
        }
        finally
        {
            gate.ReleaseMutex();
        }
    }

    /// <summary>Starts the test target in <paramref name="role"/> and waits until it is up.</summary>
    public RunningTarget Start(string role, params string[] extraArguments) => StartCopy(null, role, extraArguments);

    /// <summary>Starts one more process of the same exe as <paramref name="sibling"/>: a second process of the same app.</summary>
    public RunningTarget StartAnother(RunningTarget sibling, string role, params string[] extraArguments) =>
        StartCopy(sibling.ExecutablePath, role, extraArguments);

    private RunningTarget StartCopy(string? existingCopy, string role, string[] extraArguments)
    {
        var exe = existingCopy;
        if (exe is null)
        {
            exe = Path.Combine(_outputFolder, $"SproutTarget-{Guid.NewGuid():N}"[..^20] + ".exe");
            File.Copy(Path.Combine(_outputFolder, "SproutTestTarget.exe"), exe);
        }

        var readyFile = Path.Combine(_outputFolder, Path.GetFileNameWithoutExtension(exe) + $"-{Guid.NewGuid():N}.ready");
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(role);
        start.ArgumentList.Add("--ready");
        start.ArgumentList.Add(readyFile);
        foreach (var argument in extraArguments)
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("The test target didn't start.");
        var target = new RunningTarget(process, exe, readyFile, ownsExe: existingCopy is null);
        lock (_started)
        {
            _started.Add(target);
        }

        target.WaitForLaunches(1);
        return target;
    }

    public void Dispose()
    {
        lock (_started)
        {
            foreach (var target in _started)
            {
                target.Dispose();
            }

            _started.Clear();
        }
    }

    private void Build(string root, string source)
    {
        var project = Path.Combine(root, "src");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "SproutTestTarget.csproj"), ProjectFile);
        File.WriteAllText(Path.Combine(project, "Program.cs"), EntryPoint);
        File.WriteAllText(Path.Combine(project, "TestTargetProgram.cs"), source);

        // Empty files stop MSBuild from picking up settings from folders above the temp folder.
        File.WriteAllText(Path.Combine(project, "Directory.Build.props"), "<Project />");
        File.WriteAllText(Path.Combine(project, "Directory.Build.targets"), "<Project />");

        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = project,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in (string[])["build", "SproutTestTarget.csproj", "-c", "Release", "-o", _outputFolder, "--nologo", "-v", "q", "-nodeReuse:false", "-p:UseSharedCompilation=false"])
        {
            start.ArgumentList.Add(argument);
        }

        // "dotnet test" passes its own MSBuild settings down through the environment; a
        // separate build must not inherit them.
        foreach (var name in start.Environment.Keys.Where(static key => key.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(name);
        }

        using var build = Process.Start(start) ?? throw new InvalidOperationException("dotnet build didn't start.");
        var output = build.StandardOutput.ReadToEndAsync();
        var errors = build.StandardError.ReadToEndAsync();
        if (!build.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            build.Kill(entireProcessTree: true);
            throw new InvalidOperationException("Building the test target took longer than 5 minutes.");
        }

        if (build.ExitCode != 0 || !File.Exists(Path.Combine(_outputFolder, "SproutTestTarget.exe")))
        {
            throw new InvalidOperationException($"Building the test target failed ({build.ExitCode}):\n{output.Result}\n{errors.Result}");
        }

        File.WriteAllText(Path.Combine(root, "built.ok"), DateTimeOffset.Now.ToString("O"));
    }

    /// <summary>Finds TestTargetProgram.cs: next to this file, or by walking up from the test binaries.</summary>
    private static string FindSource([CallerFilePath] string thisFile = "")
    {
        const string FileName = "TestTargetProgram.cs";
        var beside = Path.Combine(Path.GetDirectoryName(thisFile) ?? string.Empty, FileName);
        if (File.Exists(beside))
        {
            return beside;
        }

        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "Actions", FileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException($"{FileName} wasn't found. The action tests need the source tree they were built from.");
    }
}

/// <summary>One started copy of the test target. Disposing it ends every process of that copy.</summary>
public sealed class RunningTarget : IDisposable
{
    private readonly Process _process;
    private readonly string _readyFile;
    private readonly bool _ownsExe;

    internal RunningTarget(Process process, string executablePath, string readyFile, bool ownsExe)
    {
        _process = process;
        _readyFile = readyFile;
        _ownsExe = ownsExe;
        ExecutablePath = executablePath;
    }

    public string ExecutablePath { get; }

    public AppId App => new(ExecutablePath);

    public string Name => Path.GetFileNameWithoutExtension(ExecutablePath);

    public int Pid => _process.Id;

    /// <summary>The TCP port a <c>listen</c> target reported.</summary>
    public int Port => Launches()[0].Port;

    public bool IsRunning => !_process.HasExited;

    /// <summary>How many processes of this copy's exe are running right now.</summary>
    public int RunningCount => ProcessInspector.FindApp(App).Count;

    public bool HasVisibleWindow =>
        AppWindows.Find(ProcessInspector.FindApp(App).Select(static target => target.Pid).ToHashSet()).Count > 0;

    /// <summary>Every time a process using this copy's ready file came up: its ID, port and arguments.</summary>
    public IReadOnlyList<(int Pid, int Port, string[] Arguments)> Launches()
    {
        if (!File.Exists(_readyFile))
        {
            return [];
        }

        var launches = new List<(int, int, string[])>();
        foreach (var line in ReadSharedLines(_readyFile))
        {
            var parts = line.Split('|', 3);
            if (parts.Length == 3)
            {
                launches.Add((int.Parse(parts[0]), int.Parse(parts[1]), parts[2].Split(TestTargetProgram.ArgumentSeparator)));
            }
        }

        return launches;
    }

    public void WaitForLaunches(int count)
    {
        var waited = Stopwatch.StartNew();
        while (Launches().Count < count)
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(30))
            {
                throw new TimeoutException($"The test target came up {Launches().Count} time(s), expected {count}.");
            }

            Thread.Sleep(50);
        }
    }

    public bool WaitForExit(TimeSpan wait) => _process.WaitForExit(wait);

    public void Dispose()
    {
        // By exe name, not by process ID: a restart test leaves a process this object never started.
        foreach (var process in Process.GetProcessesByName(Name))
        {
            try
            {
                process.Kill();
                process.WaitForExit(TimeSpan.FromSeconds(5));
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Already gone.
            }
            finally
            {
                process.Dispose();
            }
        }

        _process.Dispose();
        TryDelete(_readyFile);
        if (_ownsExe)
        {
            TryDelete(ExecutablePath);
        }
    }

    private static string[] ReadSharedLines(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left for the temp folder clean-up.
        }
    }
}

/// <summary>Policies and helpers shared by the action tests.</summary>
internal static class ActionsTestKit
{
    /// <summary>Short waits so the "didn't close" cases don't take 10 seconds each.</summary>
    public static readonly WindowsAppActionsOptions FastOptions = new()
    {
        QuitWait = TimeSpan.FromSeconds(2),
        ForceQuitWait = TimeSpan.FromSeconds(5),
        RelaunchWait = TimeSpan.FromSeconds(20),
        PollInterval = TimeSpan.FromMilliseconds(50),
    };

    /// <summary>
    /// The real policy, as the app builds it. On a build agent that runs tests as a service
    /// (session 0) everything would be refused, so there the mechanics are tested with a
    /// policy that allows the test target.
    /// </summary>
    public static IProtectedProcessPolicy Policy() =>
        ProcessInspector.CurrentSessionId == 0 ? new AllowEverything() : WindowsAppActions.CreatePolicy(new SproutSettings());

    public static WindowsAppActions NewActions(IProtectedProcessPolicy? policy = null, IActionLog? log = null) =>
        new(policy ?? Policy(), FastOptions, log);

    public sealed class AllowEverything : IProtectedProcessPolicy
    {
        public ProtectionDecision Check(ProcessInfo process) => ProtectionDecision.Allowed;
    }

    public sealed class ProtectEverything : IProtectedProcessPolicy
    {
        public const string Reason = "Protected by the test.";

        public List<ProcessInfo> Checked { get; } = [];

        public ProtectionDecision Check(ProcessInfo process)
        {
            Checked.Add(process);
            return ProtectionDecision.Protected(Reason);
        }
    }

    public sealed class RecordingLog : IActionLog
    {
        public List<(FixOffer Fix, ActionResult Result, DateTimeOffset At)> Entries { get; } = [];

        public void Record(FixOffer fix, ActionResult result, DateTimeOffset at) => Entries.Add((fix, result, at));
    }
}
