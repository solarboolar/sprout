using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sprout.App.Confirm;
using Sprout.Core.Actions;
using Sprout.Core.Simulation;

namespace Sprout.App.Dev;

/// <summary>
/// Development aid behind <c>--snapshot &lt;folder&gt;</c>: draws the confirm dialog for every
/// kind of fix, and for every way a fix can end, straight to PNG files. The apps are the
/// made-up ones from the simulated scenarios and nothing is carried out, so the pictures
/// never show or touch anything on the PC they were made on.
/// </summary>
internal static class ConfirmSnapshots
{
    /// <summary>One example of every fix Sprout can offer.</summary>
    public static IReadOnlyList<(string Name, FixOffer Fix)> Examples { get; } =
    [
        ("quit", new QuitAppFix(Scenarios.Renderer, "VideoTool")),
        ("restart", new RestartAppFix(Scenarios.Browser, "BigBrowser")),
        ("force-quit", new ForceQuitAppFix(Scenarios.Chat, "ChatApp")),
        ("empty-bin", new EmptyRecycleBinFix(3L * 1024 * 1024 * 1024, 128)),
        ("stop-server", new StopServerFix(3000, 4242, "DevServer")),
        ("energy-saver", new OpenEnergySaverFix()),
        ("cleanup", CleanupCommands.Known[0].ToFix(850L * 1024 * 1024)),
    ];

    /// <summary>The ways a fix can end, each with the fix it happened to.</summary>
    public static IReadOnlyList<(string Name, FixOffer Fix, ActionResult Result)> Endings { get; } =
    [
        ("done", new QuitAppFix(Scenarios.Renderer, "VideoTool"),
            new(ActionOutcome.Done, "VideoTool closed.")),
        ("in-tray", new QuitAppFix(Scenarios.Chat, "ChatApp"),
            new(ActionOutcome.ClosedToTray, "ChatApp closed its window but is still running in the background.")),
        ("still-open", new RestartAppFix(Scenarios.Editor, "TextEditor"),
            new(ActionOutcome.StillRunning, "TextEditor is still open. It may be asking what to do with unsaved work. It wasn't restarted.")),
        ("refused", new QuitAppFix(new(@"C:\Windows\explorer.exe"), "Windows Explorer"),
            new(ActionOutcome.Refused, "explorer is part of Windows, so Sprout never closes it.")),
        ("failed", new RunCleanupCommandFix("npm cache", "npm cache clean --force", null),
            new(ActionOutcome.Failed, "\"npm cache clean --force\" ended with error code 1. It said: 'npm' is not recognized as an internal or external command, operable program or batch file.")),
    ];

    public static IReadOnlyList<string> Save(string folder, string plantName)
    {
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        foreach (var dark in new[] { false, true })
        {
            var theme = dark ? "dark" : "light";
            foreach (var (name, fix) in Examples)
            {
                files.Add(SavePng(Render(Asking(fix, plantName), dark), folder, $"confirm-{name}-{theme}.png"));
            }

            files.Add(SavePng(Render(Working(Examples[0].Fix, plantName), dark), folder, $"confirm-working-{theme}.png"));
            foreach (var (name, fix, result) in Endings)
            {
                files.Add(SavePng(Render(Finished(fix, result, plantName), dark), folder, $"confirm-result-{name}-{theme}.png"));
            }
        }

        return files;
    }

    /// <summary>The dialog asking about a fix. Nothing has run.</summary>
    public static ConfirmViewModel Asking(FixOffer fix, string plantName = "Sprout") =>
        new(fix, new Scripted(null), plantName);

    /// <summary>The dialog while a fix is running (one that never finishes).</summary>
    public static ConfirmViewModel Working(FixOffer fix, string plantName = "Sprout")
    {
        var viewModel = new ConfirmViewModel(fix, new Scripted(null), plantName);
        viewModel.ConfirmCommand.Execute(null);
        return viewModel;
    }

    /// <summary>The dialog after a fix ended with <paramref name="result"/>.</summary>
    public static ConfirmViewModel Finished(FixOffer fix, ActionResult result, string plantName = "Sprout")
    {
        var viewModel = new ConfirmViewModel(fix, new Scripted(result), plantName);
        viewModel.ConfirmCommand.Execute(null);
        return viewModel;
    }

    /// <summary>Lays the dialog out without a window and draws it at <paramref name="scale"/> times its size.</summary>
    public static BitmapSource Render(ConfirmViewModel viewModel, bool dark, double scale = 2)
    {
        var view = new ConfirmView { DataContext = viewModel };
        view.ApplyTheme(dark);
        view.Measure(new Size(view.Width, double.PositiveInfinity));
        view.Arrange(new Rect(view.DesiredSize));

        // Let bindings and triggers settle, then lay out again with their results.
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        view.Measure(new Size(view.Width, double.PositiveInfinity));
        view.Arrange(new Rect(view.DesiredSize));
        view.UpdateLayout();

        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(view.ActualWidth * scale),
            (int)Math.Ceiling(view.ActualHeight * scale),
            96 * scale,
            96 * scale,
            PixelFormats.Pbgra32);
        bitmap.Render(view);
        bitmap.Freeze();
        return bitmap;
    }

    private static string SavePng(BitmapSource bitmap, string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }

    /// <summary>Stands in for the actions: ends at once with a given result, or never ends.</summary>
    private sealed class Scripted(ActionResult? result) : IAppActions
    {
        public Task<ActionResult> ExecuteAsync(FixOffer fix, CancellationToken cancellationToken = default) =>
            result is null ? new TaskCompletionSource<ActionResult>().Task : Task.FromResult(result);
    }
}
