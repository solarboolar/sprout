using Sprout.App.Flyout;

namespace Sprout.Windows.Tests.App;

/// <summary>Where the flyout lands for each taskbar position. Numbers are pixels on a 1920x1080 monitor.</summary>
public class FlyoutPlacementTests
{
    private const int Width = 352;
    private const int Height = 480;
    private const int Gap = 12;
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);

    [Fact]
    public void Bottom_taskbar_puts_the_flyout_just_above_it_centred_on_the_icon()
    {
        var work = new PixelRect(0, 0, 1920, 1032);
        var icon = new PixelRect(1500, 1032, 1532, 1080);

        var (x, y) = FlyoutPlacement.Place(icon, Monitor, work, Width, Height, Gap);

        Assert.Equal(1516 - (Width / 2), x);
        Assert.Equal(1032 - Gap - Height, y);
    }

    [Fact]
    public void An_icon_near_the_screen_edge_keeps_the_flyout_on_screen()
    {
        var work = new PixelRect(0, 0, 1920, 1032);
        var icon = new PixelRect(1880, 1032, 1912, 1080);

        var (x, _) = FlyoutPlacement.Place(icon, Monitor, work, Width, Height, Gap);

        Assert.Equal(1920 - Gap - Width, x);
    }

    [Fact]
    public void Without_an_icon_the_flyout_goes_to_the_tray_corner()
    {
        var work = new PixelRect(0, 0, 1920, 1032);

        var (x, y) = FlyoutPlacement.Place(null, Monitor, work, Width, Height, Gap);

        Assert.Equal(1920 - Gap - Width, x);
        Assert.Equal(1032 - Gap - Height, y);
    }

    [Fact]
    public void Top_taskbar_puts_the_flyout_just_below_it()
    {
        var work = new PixelRect(0, 48, 1920, 1080);
        var icon = new PixelRect(1500, 0, 1532, 48);

        var (x, y) = FlyoutPlacement.Place(icon, Monitor, work, Width, Height, Gap);

        Assert.Equal(1516 - (Width / 2), x);
        Assert.Equal(48 + Gap, y);
    }

    [Fact]
    public void Left_taskbar_puts_the_flyout_beside_it_level_with_the_icon()
    {
        var work = new PixelRect(62, 0, 1920, 1080);
        var icon = new PixelRect(0, 900, 62, 940);

        var (x, y) = FlyoutPlacement.Place(icon, Monitor, work, Width, Height, Gap);

        Assert.Equal(62 + Gap, x);
        Assert.Equal(1080 - Gap - Height, y); // centred on the icon would run off the bottom
    }

    [Fact]
    public void Right_taskbar_puts_the_flyout_beside_it_level_with_the_icon()
    {
        var work = new PixelRect(0, 0, 1858, 1080);
        var icon = new PixelRect(1858, 500, 1920, 540);

        var (x, y) = FlyoutPlacement.Place(icon, Monitor, work, Width, Height, Gap);

        Assert.Equal(1858 - Gap - Width, x);
        Assert.Equal(520 - (Height / 2), y);
    }

    [Fact]
    public void A_second_monitor_uses_its_own_coordinates()
    {
        var monitor = new PixelRect(1920, 8, 3840, 1088);
        var work = new PixelRect(1920, 8, 3840, 1040);
        var icon = new PixelRect(3500, 1040, 3532, 1088);

        var (x, y) = FlyoutPlacement.Place(icon, monitor, work, Width, Height, Gap);

        Assert.Equal(3516 - (Width / 2), x);
        Assert.Equal(1040 - Gap - Height, y);
    }

    [Fact]
    public void A_self_hiding_taskbar_that_is_showing_is_not_covered()
    {
        // The taskbar takes no space of its own, but it is on screen right now: the icon says so.
        var icon = new PixelRect(1662, 1032, 1694, 1080);

        var (x, y) = FlyoutPlacement.Place(icon, Monitor, Monitor, Width, Height, Gap);

        Assert.Equal(1678 - (Width / 2), x);
        Assert.Equal(1032 - Gap - Height, y);
    }

    [Fact]
    public void A_self_hiding_taskbar_that_is_hidden_leaves_the_whole_screen()
    {
        // Slid away: the icon is below the bottom edge. This is what the hotkey sees.
        var icon = new PixelRect(1662, 1078, 1694, 1126);

        var (x, y) = FlyoutPlacement.Place(icon, Monitor, Monitor, Width, Height, Gap);

        Assert.Equal(1678 - (Width / 2), x);
        Assert.Equal(1080 - Gap - Height, y);
    }

    [Fact]
    public void A_self_hiding_taskbar_at_the_top_is_found_from_the_icon()
    {
        var icon = new PixelRect(1662, 0, 1694, 48);

        Assert.Equal(TaskbarEdge.Top, FlyoutPlacement.EdgeOf(Monitor, Monitor, icon));
        var (_, y) = FlyoutPlacement.Place(icon, Monitor, Monitor, Width, Height, Gap);
        Assert.Equal(48 + Gap, y);
    }

    [Fact]
    public void An_icon_in_the_overflow_panel_does_not_push_the_flyout_up()
    {
        // The overflow panel floats above the taskbar; its icons are not on the taskbar.
        var work = new PixelRect(0, 0, 1920, 1032);
        var icon = new PixelRect(1700, 940, 1740, 980);

        var (x, y) = FlyoutPlacement.Place(icon, Monitor, work, Width, Height, Gap);

        Assert.Equal(1720 - (Width / 2), x);
        Assert.Equal(1032 - Gap - Height, y);
    }

    [Fact]
    public void A_flyout_taller_than_the_screen_keeps_its_top_visible()
    {
        var work = new PixelRect(0, 0, 1920, 1032);

        var (_, y) = FlyoutPlacement.Place(null, Monitor, work, Width, 2000, Gap);

        Assert.Equal(Gap, y);
    }

    [Theory]
    [InlineData(0, 0, 1920, 1032, TaskbarEdge.Bottom)]
    [InlineData(0, 48, 1920, 1080, TaskbarEdge.Top)]
    [InlineData(62, 0, 1920, 1080, TaskbarEdge.Left)]
    [InlineData(0, 0, 1858, 1080, TaskbarEdge.Right)]
    [InlineData(0, 0, 1920, 1080, TaskbarEdge.Bottom)]
    public void The_taskbar_edge_is_read_from_the_work_area(int left, int top, int right, int bottom, object expected)
    {
        Assert.Equal((TaskbarEdge)expected, FlyoutPlacement.EdgeOf(Monitor, new PixelRect(left, top, right, bottom)));
    }
}
