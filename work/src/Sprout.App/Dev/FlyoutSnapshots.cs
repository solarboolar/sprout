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

        files.Add(SaveTrayIcons(folder, sprites));
        return files;
    }

    /// <summary>
    /// Every mood's tray icon on a dark and a light taskbar strip: the 32 px frame enlarged
    /// so it can be judged, with the 16 px frame at its real size beside it.
    /// </summary>
    public static string SaveTrayIcons(string folder, SpriteImages sprites)
    {
        const int Cell = 112;
        const int Strip = 96;
        var moods = Enum.GetValues<Mood>();
        var taskbars = new[] { TaskbarTheme.Dark, TaskbarTheme.Light };

        using var sheet = new System.Drawing.Bitmap(moods.Length * Cell, taskbars.Length * Strip);
        using (var graphics = System.Drawing.Graphics.FromImage(sheet))
        {
            // Pixel art: enlarge without smoothing.
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;

            for (var row = 0; row < taskbars.Length; row++)
            {
                var back = taskbars[row] == TaskbarTheme.Dark
                    ? System.Drawing.Color.FromArgb(0x1C, 0x20, 0x22)
                    : System.Drawing.Color.FromArgb(0xE8, 0xEC, 0xF0);
                using var brush = new System.Drawing.SolidBrush(back);
                graphics.FillRectangle(brush, 0, row * Strip, sheet.Width, Strip);

                for (var column = 0; column < moods.Length; column++)
                {
                    using var large = sprites.TrayIcon(moods[column], taskbars[row], 32);
                    using var small = sprites.TrayIcon(moods[column], taskbars[row], 16);
                    if (large is null || small is null)
                    {
                        continue;
                    }

                    using var largeBitmap = large.ToBitmap();
                    using var smallBitmap = small.ToBitmap();
                    graphics.DrawImage(largeBitmap, (column * Cell) + 12, (row * Strip) + 16, 64, 64);
                    graphics.DrawImage(smallBitmap, (column * Cell) + 86, (row * Strip) + 64, 16, 16);
                }
            }
        }

        var path = Path.Combine(folder, "tray-icons.png");
        sheet.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        return path;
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
