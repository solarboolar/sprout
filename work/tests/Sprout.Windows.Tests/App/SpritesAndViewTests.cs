using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sprout.App.Dev;
using Sprout.App.Sprites;
using Sprout.Core.Growth;
using Sprout.Core.Moods;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The art the app ships with, loaded the way the app loads it, and the flyout drawn for
/// real (to a picture, without a window) so a mistake in the XAML fails a test.
/// </summary>
public class SpritesAndViewTests
{
    [Fact]
    public void The_built_in_pack_is_copied_next_to_the_app_and_is_complete()
    {
        var sprites = new SpriteImages(SpriteImages.BuiltInFolder, userFolder: NoSuchFolder());

        Assert.True(Directory.Exists(SpriteImages.BuiltInFolder), "sprites folder next to the app");
        Assert.Empty(sprites.Library.Problems());
        Assert.Empty(sprites.Library.Missing());
    }

    [Fact]
    public void Every_stage_and_mood_has_a_sprite_that_loads()
    {
        var sprites = new SpriteImages(SpriteImages.BuiltInFolder, userFolder: NoSuchFolder());

        foreach (var stage in Enum.GetValues<GrowthStage>())
        {
            foreach (var mood in Enum.GetValues<Mood>())
            {
                var sprite = sprites.Sprite(stage, mood);

                Assert.NotNull(sprite);
                Assert.Equal(32, sprite.PixelWidth);
                Assert.Equal(32, sprite.PixelHeight);
                Assert.True(sprite.IsFrozen, "frozen images can be used from any thread");
            }
        }
    }

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void Every_mood_has_a_tray_icon_for_both_taskbars_at_each_scale(int size)
    {
        var sprites = new SpriteImages(SpriteImages.BuiltInFolder, userFolder: NoSuchFolder());

        foreach (var taskbar in Enum.GetValues<TaskbarTheme>())
        {
            foreach (var mood in Enum.GetValues<Mood>())
            {
                using var icon = sprites.TrayIcon(mood, taskbar, size);

                Assert.NotNull(icon);
                Assert.Equal(size, icon.Width);
                Assert.Equal(size, icon.Height);

                // Windows must be able to draw it too: a real handle, and not an empty picture.
                Assert.NotEqual(0, icon.Handle);
                using var drawn = icon.ToBitmap();
                Assert.True(HasVisiblePixels(drawn), $"{mood} on a {taskbar} taskbar at {size} px draws nothing");
            }
        }
    }

    [Fact]
    public void Art_dropped_in_the_users_folder_is_picked_up_without_a_restart()
    {
        var user = NoSuchFolder();
        try
        {
            var sprites = new SpriteImages(SpriteImages.BuiltInFolder, user);
            sprites.RefreshIfChanged();
            var builtIn = sprites.Sprite(GrowthStage.Seed, Mood.Thriving);
            Assert.Equal(0, sprites.Version);

            // The user swaps one sprite: here, the wilted bloom stands in for the thriving seed.
            Directory.CreateDirectory(Path.Combine(user, "seed"));
            File.Copy(
                Path.Combine(SpriteImages.BuiltInFolder, "bloom", "wilted.png"),
                Path.Combine(user, "seed", "thriving.png"));

            Assert.True(sprites.RefreshIfChanged());
            Assert.Equal(1, sprites.Version);
            Assert.False(sprites.RefreshIfChanged(), "nothing changed since the last look");

            var swapped = sprites.Sprite(GrowthStage.Seed, Mood.Thriving);
            Assert.NotNull(swapped);
            Assert.NotEqual(Pixels(builtIn!), Pixels(swapped));
            Assert.Equal(Pixels(sprites.Sprite(GrowthStage.Bloom, Mood.Wilted)!), Pixels(swapped));

            // The file is not held open, so it can be replaced or removed while Sprout runs.
            File.Delete(Path.Combine(user, "seed", "thriving.png"));
            Assert.True(sprites.RefreshIfChanged());
            Assert.Equal(Pixels(builtIn!), Pixels(sprites.Sprite(GrowthStage.Seed, Mood.Thriving)!));
        }
        finally
        {
            if (Directory.Exists(user))
            {
                Directory.Delete(user, recursive: true);
            }
        }
    }

    [Fact]
    public void A_broken_file_in_the_users_folder_falls_back_to_the_built_in_art()
    {
        var user = NoSuchFolder();
        try
        {
            Directory.CreateDirectory(Path.Combine(user, "seed"));
            File.WriteAllText(Path.Combine(user, "seed", "thriving.png"), "not a picture");
            var sprites = new SpriteImages(SpriteImages.BuiltInFolder, user);

            var sprite = sprites.Sprite(GrowthStage.Seed, Mood.Thriving);

            Assert.NotNull(sprite);
            Assert.Equal(32, sprite.PixelWidth);
        }
        finally
        {
            Directory.Delete(user, recursive: true);
        }
    }

    [Theory]
    [InlineData(Mood.Thriving, false)]
    [InlineData(Mood.Wilted, false)]
    [InlineData(Mood.Scorched, false)]
    [InlineData(Mood.Drowsy, false)]
    [InlineData(Mood.RootBound, false)]
    [InlineData(Mood.Thriving, true)]
    [InlineData(Mood.Wilted, true)]
    public void The_flyout_draws_for_every_mood(Mood mood, bool dark)
    {
        OnUiThread(() =>
        {
            var sprites = new SpriteImages(SpriteImages.BuiltInFolder, userFolder: NoSuchFolder());
            var viewModel = FlyoutSnapshots.ViewModelFor(mood, GrowthStage.Sapling, "Sprout", sprites);
            if (viewModel.HasWhy)
            {
                viewModel.WhyCommand.Execute(null);
            }

            var picture = FlyoutSnapshots.Render(viewModel, dark, scale: 1);

            Assert.Equal(352, picture.PixelWidth);
            Assert.True(picture.PixelHeight > 250, $"the flyout has content ({picture.PixelHeight} px tall)");
            if (mood != Mood.Thriving)
            {
                var thriving = FlyoutSnapshots.Render(
                    FlyoutSnapshots.ViewModelFor(Mood.Thriving, GrowthStage.Sapling, "Sprout", sprites), dark, scale: 1);
                Assert.True(picture.PixelHeight > thriving.PixelHeight, "a problem adds the card and its details");
            }

            // Light and dark really differ: the corner just inside the border is the background.
            var background = PixelAt(picture, 8, 8);
            Assert.Equal(dark, background.R < 128);
        });
    }

    private static string NoSuchFolder() =>
        Path.Combine(Path.GetTempPath(), "sprout-tests-" + Guid.NewGuid().ToString("N"));

    private static bool HasVisiblePixels(System.Drawing.Bitmap bitmap)
    {
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).A > 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static byte[] Pixels(BitmapSource bitmap)
    {
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
        return pixels;
    }

    private static Color PixelAt(BitmapSource bitmap, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0)
            .CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    /// <summary>WPF controls need a single-threaded apartment; xUnit's own threads are not.</summary>
    private static void OnUiThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                failure = ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
