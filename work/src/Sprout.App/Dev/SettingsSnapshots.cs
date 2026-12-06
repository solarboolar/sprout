using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sprout.App.Onboarding;
using Sprout.App.Settings;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Settings;

namespace Sprout.App.Dev;

/// <summary>
/// Development aid behind <c>--snapshot &lt;folder&gt;</c>: draws the settings and the three
/// steps of the welcome, light and dark, straight to PNG files. Every name, path and
/// program in them is made up here, so the pictures never show anything from the PC they
/// were made on, and nothing is read from or written to the real settings.
/// </summary>
internal static class SettingsSnapshots
{
    /// <summary>A fixed afternoon, so two runs draw the same picture.</summary>
    private static readonly DateTimeOffset Moment = new(new DateTime(2026, 3, 14, 16, 42, 0, DateTimeKind.Local));

    public static IReadOnlyList<string> Save(string folder, string plantName, ImageSource? sprite, ImageSource? trayIcon)
    {
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        foreach (var dark in new[] { false, true })
        {
            var theme = dark ? "dark" : "light";
            files.Add(SavePng(Render(Settings(plantName), dark), folder, $"settings-{theme}.png"));
            files.Add(SavePng(Render(Settings(plantName, advancedOpen: true), dark), folder, $"settings-limits-{theme}.png"));
            for (var step = 0; step < OnboardingViewModel.Steps; step++)
            {
                var name = step switch { 0 => "name", 1 => "startup", _ => "tray" };
                files.Add(SavePng(Render(Welcome(step, plantName, sprite, trayIcon), dark), folder, $"welcome-{step + 1}-{name}-{theme}.png"));
            }
        }

        files.Add(SavePng(Render(Settings(plantName, fresh: true), dark: false), folder, "settings-fresh-light.png"));
        return files;
    }

    /// <summary>Settings as someone might have them after a while, or as they are on day one.</summary>
    /// <param name="fresh">Nothing changed yet: the defaults, with every list empty.</param>
    public static SettingsViewModel Settings(string plantName = "Sprout", bool advancedOpen = false, bool fresh = false)
    {
        var settings = fresh ? new SproutSettings { PlantName = plantName } : Example(plantName);
        var viewModel = new SettingsViewModel(settings, change => change(settings), new SettingsEnvironment
        {
            ShowDeveloper = !fresh,
            SettingsPath = @"C:\Users\you\AppData\Local\Sprout\settings.json",
            FolderExists = _ => true,
            Now = () => Moment,
            Culture = CultureInfo.InvariantCulture,
        });

        if (advancedOpen)
        {
            viewModel.ToggleAdvancedCommand.Execute(null);
        }

        return viewModel;
    }

    /// <summary>The welcome at one of its steps (0, 1 or 2). Nothing it "saves" goes anywhere.</summary>
    public static OnboardingViewModel Welcome(int step, string plantName = "Sprout", ImageSource? sprite = null, ImageSource? trayIcon = null)
    {
        var settings = new SproutSettings { PlantName = plantName };
        var viewModel = new OnboardingViewModel(
            settings,
            change => settings = change(settings),
            sprite,
            trayIcon);

        for (var i = 0; i < step; i++)
        {
            viewModel.NextCommand.Execute(null);
        }

        return viewModel;
    }

    public static BitmapSource Render(SettingsViewModel viewModel, bool dark, double scale = 2, double width = SettingsView.DesignWidth)
    {
        var view = new SettingsView { DataContext = viewModel, Width = width };
        view.ApplyTheme(dark);
        return Draw(view, width, scale);
    }

    public static BitmapSource Render(OnboardingViewModel viewModel, bool dark, double scale = 2)
    {
        var view = new OnboardingView { DataContext = viewModel };
        view.ApplyTheme(dark);
        return Draw(view, double.PositiveInfinity, scale);
    }

    /// <summary>Made-up settings with something in every list.</summary>
    private static SproutSettings Example(string plantName) => new()
    {
        PlantName = plantName,
        StartWithWindows = true,
        OnboardingDone = true,
        NeverQuit = ["musicplayer.exe", @"C:\Tools\Backup\backup.exe"],
        BusyAllowances = [new BusyAllowance(new AppId(@"C:\Tools\Render\render.exe"), BusyScope.Always, Moment.AddDays(-3))],
        CleanupScanFolders = [@"C:\Users\you\Projects", @"D:\Work"],
        Nudges = new NudgeSettings { NightlyRecapAt = RecapTimes.Suggested },
    };

    /// <summary>Lays a view out without a window and draws it at <paramref name="scale"/> times its size.</summary>
    private static BitmapSource Draw(FrameworkElement view, double width, double scale)
    {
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
