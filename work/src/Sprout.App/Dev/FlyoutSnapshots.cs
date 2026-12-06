using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.App.Sprites;
using Sprout.Core.Growth;
using Sprout.Core.Moods;

namespace Sprout.App.Dev;

/// <summary>
/// Development aid behind <c>--snapshot &lt;folder&gt;</c>: draws the flyout for every mood,
/// light and dark, straight to PNG files. The readings are the simulated scenarios, so the
/// pictures never show anything from the PC they were made on.
/// </summary>
internal static class FlyoutSnapshots
{
    public static IReadOnlyList<string> Save(string folder, string plantName, GrowthStage stage, SpriteImages sprites)
    {
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        foreach (var dark in new[] { false, true })
        {
            foreach (var mood in Enum.GetValues<Mood>())
            {
                var theme = dark ? "dark" : "light";
                var name = mood.ToString().ToLowerInvariant();
                files.Add(SavePng(Render(ViewModelFor(mood, stage, plantName, sprites), dark), folder, $"{name}-{theme}.png"));

                if (mood == Mood.Wilted)
                {
                    var why = ViewModelFor(mood, stage, plantName, sprites);
                    why.WhyCommand.Execute(null);
                    files.Add(SavePng(Render(why, dark), folder, $"{name}-why-{theme}.png"));
                }
            }
        }

        return files;
    }

    /// <summary>The flyout showing one simulated mood.</summary>
    public static FlyoutViewModel ViewModelFor(Mood mood, GrowthStage stage, string plantName, SpriteImages? sprites)
    {
        using var sampler = new SimulatedSampler(mood);
        var (snapshot, result) = sampler.Sample(TimeSpan.Zero);
        var plant = PlantState.New(plantName, sampler.Now - TimeSpan.FromDays(8));

        var viewModel = new FlyoutViewModel(plantName, sprites is null ? null : sprites.Sprite) { IsSimulated = true };
        viewModel.SetFooterNote("Ctrl+Alt+H");
        viewModel.Apply(new HealthUpdate(snapshot, result, plant, stage));
        return viewModel;
    }

    /// <summary>Lays the flyout out without a window and draws it at <paramref name="scale"/> times its size.</summary>
    public static BitmapSource Render(FlyoutViewModel viewModel, bool dark, double scale = 2)
    {
        var view = new FlyoutView { DataContext = viewModel };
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
}
