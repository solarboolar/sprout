using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sprout.App;
using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.App.Nudges;
using Sprout.Core.Moods;

namespace Sprout.Windows.Tests.App;

/// <summary>
/// The pieces around a notification: the shortcut that tells Windows who Sprout is, the
/// picture, and the switches that only exist for trying nudges out. Shortcuts are written to
/// a temporary folder, never to the real Start menu.
/// </summary>
public sealed class ToastIdentityTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "Sprout tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover temp folder is harmless.
        }
    }

    [Fact]
    public void A_shortcut_remembers_its_program_arguments_and_app_id()
    {
        var path = Path.Combine(_folder, "Fern.lnk");
        var info = new ShortcutInfo(Environment.ProcessPath!, "--simulate", "Sprout.Tests.RoundTrip");

        StartMenuShortcut.Write(path, info, description: "A test shortcut");

        Assert.Equal(info, StartMenuShortcut.Read(path));
    }

    [Fact]
    public void A_missing_or_broken_shortcut_reads_as_nothing()
    {
        Directory.CreateDirectory(_folder);
        var broken = Path.Combine(_folder, "Broken.lnk");
        File.WriteAllText(broken, "this is not a shortcut");

        Assert.Null(StartMenuShortcut.Read(Path.Combine(_folder, "Missing.lnk")));
        Assert.Null(StartMenuShortcut.Read(broken));
    }

    [Fact]
    public void The_shortcut_is_written_once_and_then_left_alone()
    {
        var first = Identity();
        Assert.True(first.EnsureRegistered());
        Assert.NotNull(first.WrittenAt);
        Assert.False(first.EnsureRegistered());

        var written = File.GetLastWriteTimeUtc(first.ShortcutPath);

        // The next time Sprout starts, the shortcut is already right.
        var second = Identity();
        Assert.False(second.EnsureRegistered());
        Assert.Null(second.WrittenAt);
        Assert.Equal(written, File.GetLastWriteTimeUtc(second.ShortcutPath));
    }

    [Fact]
    public void A_shortcut_pointing_somewhere_else_is_put_right()
    {
        var path = Path.Combine(_folder, "Fern.lnk");
        StartMenuShortcut.Write(path, new ShortcutInfo(Environment.ProcessPath!, "", "Some.Other.App"));

        Assert.True(Identity().EnsureRegistered());

        Assert.Equal("Sprout.Tests.Identity", StartMenuShortcut.Read(path)!.AppId);
    }

    [Fact]
    public void Removing_takes_the_shortcut_away()
    {
        var identity = Identity();
        identity.EnsureRegistered();
        Assert.True(File.Exists(identity.ShortcutPath));

        identity.Remove();

        Assert.False(File.Exists(identity.ShortcutPath));
        Assert.Null(identity.WrittenAt);
    }

    [Fact]
    public void Simulate_mode_is_a_different_app_to_windows()
    {
        var live = ToastIdentity.Live(null);
        var simulated = ToastIdentity.Simulated(null);

        Assert.NotEqual(live.AppId, simulated.AppId);
        Assert.NotEqual(live.ShortcutPath, simulated.ShortcutPath);
        Assert.EndsWith("Sprout.lnk", live.ShortcutPath);
        Assert.EndsWith("Sprout (simulated).lnk", simulated.ShortcutPath);
    }

    [Fact]
    public void The_picture_is_enlarged_pixel_for_pixel()
    {
        // 2 x 2: red, green / blue, clear.
        byte[] pixels =
        [
            0, 0, 255, 255, 0, 255, 0, 255,
            255, 0, 0, 255, 0, 0, 0, 0,
        ];
        var sprite = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, pixels, 8);

        var big = ToastArt.Enlarge(sprite);

        Assert.Equal(96, big.PixelWidth);
        Assert.Equal(96, big.PixelHeight);
        Assert.Equal(Colors.Red, PixelAt(big, 0, 0));
        Assert.Equal(Colors.Red, PixelAt(big, 47, 47));
        Assert.Equal(Colors.Lime, PixelAt(big, 48, 47));
        Assert.Equal(Colors.Blue, PixelAt(big, 47, 48));
        Assert.Equal(0, PixelAt(big, 95, 95).A);
    }

    [Fact]
    public void The_picture_is_saved_as_a_file_windows_can_read()
    {
        var sprite = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, new byte[32 * 32 * 4], 32 * 4);

        var path = ToastArt.Save(sprite, "sprout-wilted", _folder);

        Assert.Equal(Path.Combine(_folder, "sprout-wilted.png"), path);
        using var stream = File.OpenRead(path!);
        var saved = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(96, saved.PixelWidth);
    }

    [Fact]
    public void No_sprite_means_no_picture()
    {
        Assert.Null(ToastArt.Save(null, "nothing", _folder));
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void Fast_nudges_and_pretend_quiet_are_for_simulate_mode_only()
    {
        var simulated = AppOptions.Parse(["--simulate", "wilted", "--fast-nudges", "--quiet"]);
        Assert.True(simulated.FastNudges);
        Assert.True(simulated.Quiet);

        var live = AppOptions.Parse(["--fast-nudges", "--quiet"]);
        Assert.False(live.FastNudges);
        Assert.False(live.Quiet);
    }

    [Fact]
    public void Simulate_mode_can_pretend_an_app_is_full_screen()
    {
        using var sampler = new SimulatedSampler(Mood.Wilted);
        Assert.False(sampler.Sample(TimeSpan.Zero).Snapshot.Quiet.IsQuiet);

        sampler.Quiet = true;
        var (snapshot, result) = sampler.Sample(TimeSpan.Zero);

        Assert.True(snapshot.Quiet.FullScreenApp);
        Assert.True(snapshot.Quiet.IsQuiet);
        Assert.Equal(Mood.Wilted, result.Mood);
    }

    [Fact]
    public void Why_on_a_notification_opens_the_numbers_even_after_not_now()
    {
        var viewModel = new FlyoutViewModel("Sprout");
        viewModel.Apply(FlyoutStateTests.UpdateFor(Mood.Wilted));
        var notNow = 0;
        viewModel.NotNowPressed += () => notNow++;
        viewModel.NotNowCommand.Execute(null);
        Assert.Equal(1, notNow);
        Assert.False(viewModel.ProblemVisible);

        viewModel.ShowWhy();

        Assert.True(viewModel.ProblemVisible);
        Assert.True(viewModel.IsWhyOpen);
    }

    [Fact]
    public void Why_with_nothing_wrong_changes_nothing()
    {
        var viewModel = new FlyoutViewModel("Sprout");
        viewModel.Apply(FlyoutStateTests.UpdateFor(Mood.Thriving));

        viewModel.ShowWhy();

        Assert.False(viewModel.IsWhyOpen);
        Assert.False(viewModel.ProblemVisible);
    }

    private ToastIdentity Identity() =>
        new("Sprout.Tests.Identity", "Fern", "--simulate", shortcutFolder: _folder, target: Environment.ProcessPath);

    private static Color PixelAt(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        image.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }
}
