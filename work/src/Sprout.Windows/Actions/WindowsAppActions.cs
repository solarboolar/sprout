using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Settings;
using Sprout.Core.Time;
using Sprout.Windows.Sensors;
using static Sprout.Windows.Actions.ActionNative;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Actions;

/// <summary>
/// Carries out fixes on Windows. Call it only after the user confirmed (hard rule 1): this
/// class does not ask, it acts.
/// </summary>
/// <remarks>
/// <para><b>Protection.</b> Before anything touches a process, every process involved is
/// read afresh and put through the <see cref="IProtectedProcessPolicy"/>. One protected
/// process refuses the whole fix (<see cref="ActionOutcome.Refused"/>) and nothing happens.</para>
/// <para><b>Reach.</b> An app fix acts on the processes whose executable is exactly the
/// app's (<see cref="AppId"/>), never on other programs it happened to start.</para>
/// <para><b>Quit is a request.</b> Quitting posts the same message the window's X button
/// sends. The app may close, hide in the tray (<see cref="ActionOutcome.ClosedToTray"/>) or
/// stay open, for example to ask about unsaved work (<see cref="ActionOutcome.StillRunning"/>).
/// Only <see cref="ForceQuitAppFix"/> and <see cref="StopServerFix"/> end a process outright.</para>
/// <para>Nothing here needs admin. Every executed fix is passed to the <see cref="IActionLog"/>.</para>
/// </remarks>
public sealed class WindowsAppActions : IAppActions
{
    /// <summary>The Settings page with the energy saver switch (called battery saver before Windows 11 24H2).</summary>
    internal const string EnergySaverSettingsUri = "ms-settings:batterysaver";

    private readonly IProtectedProcessPolicy _policy;
    private readonly WindowsAppActionsOptions _options;
    private readonly IActionLog? _log;
    private readonly IClock _clock;

    public WindowsAppActions(
        IProtectedProcessPolicy policy,
        WindowsAppActionsOptions? options = null,
        IActionLog? log = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        _policy = policy;
        _options = options ?? new WindowsAppActionsOptions();
        _log = log;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Opens a settings page or a Store app through the Windows shell. Replaced in tests.</summary>
    internal Func<string, bool> OpenWithShell { get; set; } = ShellOpen;

    /// <summary>Whether Sprout itself runs as administrator. The protection policy needs to know.</summary>
    public static bool IsCurrentProcessElevated() => ProcessInspector.IsCurrentProcessElevated();

    /// <summary>The protection policy for this process: the user's never-quit list plus what Windows says about Sprout itself.</summary>
    public static ProtectedProcessPolicy CreatePolicy(SproutSettings settings) =>
        ProtectedProcessPolicy.FromSettings(settings, IsCurrentProcessElevated(), Environment.ProcessId);

    public async Task<ActionResult> ExecuteAsync(FixOffer fix, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fix);
        cancellationToken.ThrowIfCancellationRequested();

        ActionResult result;
        try
        {
            // Off the caller's thread: the UI stays responsive while Windows is asked things.
            result = await Task.Run(() => RunAsync(fix, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            result = Failed($"\"{fix.Title}\" didn't work: {e.Message}");
        }

        _log?.Record(fix, result, _clock.Now);
        return result;
    }

    private Task<ActionResult> RunAsync(FixOffer fix, CancellationToken cancellationToken) => fix switch
    {
        QuitAppFix quit => QuitAsync(quit.App, quit.DisplayName, cancellationToken),
        ForceQuitAppFix force => ForceQuitAsync(force.App, force.DisplayName, cancellationToken),
        RestartAppFix restart => RestartAsync(restart.App, restart.DisplayName, cancellationToken),
        StopServerFix stop => StopServerAsync(stop, cancellationToken),
        EmptyRecycleBinFix => Task.FromResult(EmptyRecycleBin()),
        OpenEnergySaverFix => Task.FromResult(OpenEnergySaver()),
        RunCleanupCommandFix cleanup => RunCleanupAsync(cleanup, cancellationToken),
        _ => Task.FromResult(Failed($"Sprout doesn't know how to do \"{fix.Title}\" yet.")),
    };

    // ---- quit ---------------------------------------------------------------------------

    private async Task<ActionResult> QuitAsync(AppId app, string name, CancellationToken cancellationToken)
    {
        var targets = ProcessInspector.FindApp(app);
        if (targets.Count == 0)
        {
            return Done($"{name} isn't running any more.");
        }

        return Refusal(targets) ?? await CloseAndWaitAsync(app, name, targets, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asks the app's own windows to close, then watches what it does about it.</summary>
    private async Task<ActionResult> CloseAndWaitAsync(AppId? app, string name, List<TargetProcess> targets, CancellationToken cancellationToken)
    {
        using var open = OpenProcesses.Open(targets, SYNCHRONIZE);
        if (open.Denied > 0)
        {
            return Failed($"Windows didn't let Sprout watch {name}, so it was left alone.");
        }

        if (open.Count == 0)
        {
            return Done($"{name} isn't running any more.");
        }

        var windows = AppWindows.Find(open.Pids).FindAll(static window => window.IsMain);
        if (windows.Count == 0)
        {
            return new ActionResult(
                ActionOutcome.ClosedToTray,
                $"{name} has no open window to close, but it is still running in the background.");
        }

        var asked = 0;
        foreach (var window in windows)
        {
            if (AppWindows.RequestClose(window.Handle))
            {
                asked++;
            }
        }

        if (asked == 0)
        {
            return Failed($"Windows didn't pass the close request on to {name}.");
        }

        await open.WaitForExitAsync(_options.QuitWait, _options.PollInterval, cancellationToken).ConfigureAwait(false);

        var alive = open.AlivePids();
        if (alive.Count == 0)
        {
            // Some apps hand over to a fresh copy of themselves while closing.
            return app is { } id && ProcessInspector.FindApp(id).Count > 0
                ? new ActionResult(ActionOutcome.StillRunning, $"{name} closed, but started again by itself.")
                : Done($"{name} closed.");
        }

        return AppWindows.Find(alive).Count > 0
            ? new ActionResult(
                ActionOutcome.StillRunning,
                $"{name} is still open. It may be asking what to do with unsaved work.")
            : new ActionResult(
                ActionOutcome.ClosedToTray,
                $"{name} closed its window but is still running in the background.");
    }

    // ---- force quit ---------------------------------------------------------------------

    private async Task<ActionResult> ForceQuitAsync(AppId app, string name, CancellationToken cancellationToken)
    {
        var ended = 0;

        // An app can start a helper in the instant it is being ended, so look twice.
        for (var round = 0; round < 2; round++)
        {
            var targets = ProcessInspector.FindApp(app);
            if (targets.Count == 0)
            {
                break;
            }

            if (Refusal(targets) is { } refusal)
            {
                return refusal;
            }

            using var open = OpenProcesses.Open(targets, PROCESS_TERMINATE | SYNCHRONIZE);
            if (open.Denied > 0)
            {
                return Failed($"Windows didn't let Sprout end {name}. Nothing was ended.");
            }

            ended += open.TerminateAll();
            await open.WaitForExitAsync(_options.ForceQuitWait, _options.PollInterval, cancellationToken).ConfigureAwait(false);
        }

        var left = ProcessInspector.FindApp(app).Count;
        if (left > 0)
        {
            return Failed($"{left} of {name}'s processes are still running after being ended.");
        }

        return ended == 0 ? Done($"{name} isn't running any more.") : Done($"{name} was ended.");
    }

    // ---- restart ------------------------------------------------------------------------

    private async Task<ActionResult> RestartAsync(AppId app, string name, CancellationToken cancellationToken)
    {
        // An app started by an elevated Sprout would itself run as administrator.
        if (IsCurrentProcessElevated())
        {
            return Refused($"Sprout is running as administrator, so {name} would come back as administrator too. Restart it yourself.");
        }

        var targets = ProcessInspector.FindApp(app);
        if (targets.Count == 0)
        {
            return Failed($"{name} isn't running any more, so there is nothing to restart.");
        }

        if (Refusal(targets) is { } refusal)
        {
            return refusal;
        }

        // Learn how to start it again before closing it; afterwards it's too late to ask.
        var main = MainProcessOf(targets);
        var storeAppId = ProcessInspector.AppUserModelId(main.Pid);
        var commandLine = ProcessInspector.CommandLine(main.Pid);
        if (storeAppId is null && commandLine is null)
        {
            return Failed($"Sprout couldn't read how {name} was started, so it left it running.");
        }

        var closed = await CloseAndWaitAsync(app, name, targets, cancellationToken).ConfigureAwait(false);
        if (!closed.Succeeded)
        {
            return closed with { Message = closed.Message + " It wasn't restarted." };
        }

        try
        {
            if (storeAppId is not null)
            {
                // Store/MSIX apps are started through their Start menu identity, not their exe.
                if (!OpenWithShell(@"shell:AppsFolder\" + storeAppId))
                {
                    return Failed($"{name} closed, but Windows wouldn't open it again. Open it yourself.");
                }
            }
            else
            {
                using var started = Process.Start(new ProcessStartInfo
                {
                    FileName = app.ExecutablePath,
                    Arguments = LaunchCommand.ArgumentsOf(commandLine!),
                    WorkingDirectory = Path.GetDirectoryName(app.ExecutablePath) ?? string.Empty,
                    UseShellExecute = false, // never elevates, unlike a shell "open"
                });
            }
        }
        catch (Win32Exception e)
        {
            return Failed($"{name} closed, but couldn't be opened again ({e.Message}). Open it yourself.");
        }

        var waited = Stopwatch.StartNew();
        while (ProcessInspector.FindApp(app).Count == 0)
        {
            if (waited.Elapsed >= _options.RelaunchWait)
            {
                return Failed($"{name} closed, but didn't come back. Open it yourself.");
            }

            await Task.Delay(_options.PollInterval, cancellationToken).ConfigureAwait(false);
        }

        return Done($"{name} was closed and opened again.");
    }

    /// <summary>
    /// The process that was started first and by something else: the one whose command line
    /// starts the whole app. Helper processes are children of it with their own arguments.
    /// </summary>
    private static TargetProcess MainProcessOf(List<TargetProcess> targets)
    {
        var pids = new HashSet<int>(targets.Count);
        foreach (var target in targets)
        {
            pids.Add(target.Pid);
        }

        var withWindow = new HashSet<int>();
        foreach (var window in AppWindows.Find(pids))
        {
            if (window.IsMain)
            {
                withWindow.Add(window.Pid);
            }
        }

        TargetProcess? firstRoot = null;
        foreach (var target in targets) // oldest first
        {
            if (pids.Contains(target.ParentPid))
            {
                continue;
            }

            if (withWindow.Contains(target.Pid))
            {
                return target;
            }

            firstRoot ??= target;
        }

        return firstRoot ?? targets[0];
    }

    // ---- stop a local server ------------------------------------------------------------

    private async Task<ActionResult> StopServerAsync(StopServerFix fix, CancellationToken cancellationToken)
    {
        var name = fix.DisplayName;
        var port = fix.Port;

        // The port may have changed hands since the offer was made. Only the process the
        // user confirmed is ever stopped.
        var owners = ListenersOn(port);
        if (owners.Count == 0)
        {
            return Done($"Nothing is listening on port {port} any more.");
        }

        if (!owners.Contains(fix.ProcessId))
        {
            return Refused($"Port {port} now belongs to a different program than the one you confirmed. Nothing was stopped.");
        }

        var target = ProcessInspector.FindProcess(fix.ProcessId);
        if (target is null)
        {
            return Done($"Nothing is listening on port {port} any more.");
        }

        List<TargetProcess> targets = [target];
        if (Refusal(targets) is { } refusal)
        {
            return refusal;
        }

        // A server with a window gets asked nicely, like any app.
        if (AppWindows.Find(new HashSet<int> { target.Pid }).Exists(static window => window.IsMain))
        {
            var closed = await CloseAndWaitAsync(null, name, targets, cancellationToken).ConfigureAwait(false);
            return closed.Succeeded
                ? Done($"{name} closed. Port {port} is free.")
                : closed with { Message = $"{closed.Message} It is still listening on port {port}." };
        }

        using var open = OpenProcesses.Open(targets, PROCESS_TERMINATE | SYNCHRONIZE);
        if (open.Denied > 0)
        {
            return Failed($"Windows didn't let Sprout stop {name}. It is still listening on port {port}.");
        }

        open.TerminateAll();
        await open.WaitForExitAsync(_options.ForceQuitWait, _options.PollInterval, cancellationToken).ConfigureAwait(false);

        return open.AlivePids().Count == 0
            ? Done($"{name} was stopped. Port {port} is free.")
            : Failed($"{name} is still running and listening on port {port}.");
    }

    private static HashSet<int> ListenersOn(int port)
    {
        var owners = new HashSet<int>();
        foreach (var listener in new WindowsPortSource().ListListeners())
        {
            if (listener.Port == port)
            {
                owners.Add(listener.ProcessId);
            }
        }

        return owners;
    }

    // ---- Recycle Bin --------------------------------------------------------------------

    private ActionResult EmptyRecycleBin()
    {
        var root = _options.RecycleBinRoot;
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.GetPathRoot(Environment.SystemDirectory);
        }

        var before = QueryRecycleBin(root);
        if (before is { Items: 0 })
        {
            return Done("The Recycle Bin is already empty.");
        }

        var status = SHEmptyRecycleBin(0, root, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        var after = QueryRecycleBin(root);

        if (after is { Items: 0 })
        {
            return before is { } was
                ? Done($"Emptied the Recycle Bin: {was.Items} item(s), {FormatSize(was.Bytes)} freed.")
                : Done("Emptied the Recycle Bin.");
        }

        if (status == 0 && after is null)
        {
            return Done("Emptied the Recycle Bin.");
        }

        return after is { } left
            ? Failed($"Windows couldn't empty the Recycle Bin completely. {left.Items} item(s) are still in it.")
            : Failed($"Windows couldn't empty the Recycle Bin (error 0x{status:X8}).");
    }

    private static (long Items, long Bytes)? QueryRecycleBin(string? root)
    {
        var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(root, ref info) == 0
            ? (Math.Max(0, info.i64NumItems), Math.Max(0, info.i64Size))
            : null;
    }

    // ---- energy saver -------------------------------------------------------------------

    private ActionResult OpenEnergySaver() =>
        OpenWithShell(EnergySaverSettingsUri)
            ? Done("Opened the energy saver settings.")
            : Failed("Windows wouldn't open the energy saver settings. Look under Settings > System > Power.");

    // ---- developer cache clean-up -------------------------------------------------------

    private async Task<ActionResult> RunCleanupAsync(RunCleanupCommandFix fix, CancellationToken cancellationToken)
    {
        if (!CleanupCommands.IsAllowed(fix.Command, _options.AllowedCleanupCommands))
        {
            return Refused($"\"{fix.Command}\" isn't a clean-up command Sprout knows, so it wasn't run.");
        }

        var command = fix.Command.Trim();
        var lastLine = new LastLine();
        Process? process;
        try
        {
            process = Process.Start(new ProcessStartInfo
            {
                // Tools such as npm are batch files, which need the command interpreter.
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = $"/d /s /c \"{command}\"",
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
        }
        catch (Win32Exception e)
        {
            return Failed($"\"{command}\" couldn't be started: {e.Message}");
        }

        if (process is null)
        {
            return Failed($"\"{command}\" couldn't be started.");
        }

        using (process)
        {
            // No input: a tool that stops to ask a question gets "no answer" instead of waiting forever.
            process.StandardInput.Close();
            process.OutputDataReceived += (_, e) => lastLine.Offer(e.Data);
            process.ErrorDataReceived += (_, e) => lastLine.Offer(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(_options.CleanupTimeout);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // This is our own command, so ending it and what it started is safe.
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                {
                    // It ended on its own in the meantime.
                }

                cancellationToken.ThrowIfCancellationRequested();
                return Failed($"\"{command}\" was still running after {FormatDuration(_options.CleanupTimeout)} and was stopped.");
            }

            if (process.ExitCode == 0)
            {
                return Done($"Ran \"{command}\". It finished without errors.");
            }

            var said = lastLine.Value is { } line ? $" It said: {line}" : string.Empty;
            return Failed($"\"{command}\" ended with error code {process.ExitCode}.{said}");
        }
    }

    // ---- shared pieces ------------------------------------------------------------------

    /// <summary>
    /// The protection check, run on freshly read facts right before acting. Null means go ahead.
    /// </summary>
    private ActionResult? Refusal(List<TargetProcess> targets)
    {
        foreach (var target in targets)
        {
            // Whatever the policy was told, Sprout never acts on the process it runs in.
            if (target.Pid == Environment.ProcessId)
            {
                return Refused("That's Sprout itself. Use Quit in Sprout's own menu instead.");
            }

            var decision = _policy.Check(target.Info);
            if (decision.IsProtected)
            {
                return Refused(decision.Reason ?? $"{target.Info.Name} is protected.");
            }
        }

        foreach (var target in targets)
        {
            if (target.Info.SessionId != ProcessInspector.CurrentSessionId)
            {
                return Refused($"{target.Info.Name} is also running for another user of this PC, so Sprout leaves it alone.");
            }
        }

        return null;
    }

    private static bool ShellOpen(string target)
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static ActionResult Done(string message) => new(ActionOutcome.Done, message);

    private static ActionResult Refused(string message) => new(ActionOutcome.Refused, message);

    private static ActionResult Failed(string message) => new(ActionOutcome.Failed, message);

    internal static string FormatSize(long bytes)
    {
        const double Kb = 1024, Mb = Kb * 1024, Gb = Mb * 1024;
        return bytes >= Gb ? $"{bytes / Gb:0.#} GB"
            : bytes >= Mb ? $"{bytes / Mb:0} MB"
            : bytes >= Kb ? $"{bytes / Kb:0} KB"
            : $"{bytes} bytes";
    }

    private static string FormatDuration(TimeSpan time) =>
        time.TotalMinutes >= 1 ? $"{time.TotalMinutes:0.#} minute(s)" : $"{time.TotalSeconds:0.#} second(s)";

    /// <summary>
    /// Remembers the last two lines a command printed, for the failure message. Two, because
    /// the command interpreter's own "not recognized" error spans two lines.
    /// </summary>
    private sealed class LastLine
    {
        private const int MaxLength = 300;
        private readonly Lock _gate = new();
        private string? _previous;
        private string? _last;

        public string? Value
        {
            get
            {
                lock (_gate)
                {
                    var text = _previous is null ? _last : $"{_previous} {_last}";
                    return text is { Length: > MaxLength } ? text[..MaxLength] + "..." : text;
                }
            }
        }

        public void Offer(string? line)
        {
            var text = line?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            lock (_gate)
            {
                _previous = _last;
                _last = text;
            }
        }
    }
}
