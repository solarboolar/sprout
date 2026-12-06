using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sprout.App.Health;
using Sprout.App.Report;
using Sprout.App.Sprites;
using Sprout.Core.Actions;
using Sprout.Core.Growth;
using Sprout.Core.Moods;

namespace Sprout.App.Dev;

/// <summary>
/// Development aid behind <c>--snapshot &lt;folder&gt;</c>: draws the whole report, light and
/// dark, for today and for seven days, straight to PNG files. Everything in it is the
/// made-up week of simulate mode, so the pictures never show anything from the PC they were
/// made on.
/// </summary>
internal static class ReportSnapshots
{
    /// <summary>A fixed afternoon, so two runs draw the same picture.</summary>
    public static DateTimeOffset Moment { get; } = new(new DateTime(2026, 3, 14, 16, 42, 0, DateTimeKind.Local));

    public static IReadOnlyList<string> Save(string folder, string plantName, GrowthStage stage, SpriteImages? sprites)
    {
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        foreach (var dark in new[] { false, true })
        {
            var theme = dark ? "dark" : "light";
            files.Add(SavePng(Render(ViewModelFor(Mood.Wilted, ReportPeriod.Today, stage, plantName, sprites), dark), folder, $"report-today-{theme}.png"));
            files.Add(SavePng(Render(ViewModelFor(Mood.Wilted, ReportPeriod.Week, stage, plantName, sprites), dark), folder, $"report-week-{theme}.png"));
        }

        files.Add(SavePng(Render(Empty(plantName, sprites), dark: false), folder, "report-first-day-light.png"));
        return files;
    }

    /// <summary>The report as simulate mode fills it: the made-up week, ending in <paramref name="mood"/>.</summary>
    public static ReportViewModel ViewModelFor(
        Mood mood,
        ReportPeriod period,
        GrowthStage stage = GrowthStage.Sprout,
        string plantName = "Sprout",
        SpriteImages? sprites = null,
        IProtectedProcessPolicy? policy = null)
    {
        using var sampler = new SimulatedSampler(mood);
        var (snapshot, result) = sampler.Sample(TimeSpan.Zero);
        var plant = PlantState.New(plantName, sampler.Now - TimeSpan.FromDays(8));

        var data = new SimulatedReportData(() => Moment, () => mood);
        var viewModel = new ReportViewModel(plantName, policy ?? new ProtectedProcessPolicy(), sprites is null ? null : sprites.Sprite)
        {
            IsSimulated = true,
        };
        viewModel.ApplyLive(new HealthUpdate(snapshot, result, plant, stage));
        viewModel.ShowHistory(data.History());
        viewModel.ShowPorts(data.Ports());
        viewModel.ShowSpace(data.Space(fresh: false, CancellationToken.None));
        viewModel.ShowLeftovers(data.Leftovers(fresh: false, CancellationToken.None));
        if (period == ReportPeriod.Week)
        {
            viewModel.WeekCommand.Execute(null);
        }

        return viewModel;
    }

    /// <summary>The report on a PC where Sprout has only just been started: nothing recorded, nothing found.</summary>
    public static ReportViewModel Empty(string plantName = "Sprout", SpriteImages? sprites = null)
    {
        using var sampler = new SimulatedSampler(Mood.Thriving);
        var (snapshot, result) = sampler.Sample(TimeSpan.Zero);
        var plant = PlantState.New(plantName, sampler.Now);

        var viewModel = new ReportViewModel(plantName, new ProtectedProcessPolicy(), sprites is null ? null : sprites.Sprite)
        {
            IsSimulated = true,
        };
        viewModel.ApplyLive(new HealthUpdate(snapshot, result, plant, GrowthStage.Seed));
        viewModel.ShowHistory(Core.Report.HistoryDigest.From([], [], Moment));
        viewModel.ShowPorts([]);
        viewModel.ShowSpace(new SpaceReport(
            new BinSize(0, 0),
            new MeasuredFolder("Downloads", @"C:\Users\you\Downloads", 0),
            new MeasuredFolder("Temporary files", @"C:\Users\you\AppData\Local\Temp", 0)));
        viewModel.ShowLeftovers(new LeftoverReport([], [], [], CanChooseFolders: true));
        return viewModel;
    }

    /// <summary>Lays the whole report out without a window and draws it at <paramref name="scale"/> times its size.</summary>
    public static BitmapSource Render(ReportViewModel viewModel, bool dark, double scale = 2, double width = ReportView.DesignWidth)
    {
        var view = new ReportView { DataContext = viewModel, Width = width };
        view.ApplyTheme(dark);
        view.Measure(new Size(width, double.PositiveInfinity));
        view.Arrange(new Rect(view.DesiredSize));

        // Let bindings and triggers settle, then lay out again with their results.
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        view.Measure(new Size(width, double.PositiveInfinity));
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
}
