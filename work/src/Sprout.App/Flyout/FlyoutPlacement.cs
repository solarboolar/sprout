namespace Sprout.App.Flyout;

/// <summary>A rectangle on screen, in real pixels.</summary>
internal readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;

    public int CenterX => Left + (Width / 2);

    public int CenterY => Top + (Height / 2);
}

/// <summary>Which screen edge the taskbar sits on.</summary>
internal enum TaskbarEdge
{
    Bottom,
    Top,
    Left,
    Right,
}

/// <summary>
/// Works out where the flyout goes: next to the taskbar, lined up with the tray icon, and
/// always fully on screen. Pure arithmetic in pixels, so every taskbar position can be tested.
/// </summary>
internal static class FlyoutPlacement
{
    /// <param name="icon">The tray icon, or null when Windows can't say where it is.</param>
    /// <param name="monitor">The whole monitor.</param>
    /// <param name="workArea">The monitor minus the taskbar.</param>
    /// <param name="gap">Space to leave between the flyout and the taskbar or screen edges.</param>
    /// <returns>The flyout's top-left corner.</returns>
    public static (int X, int Y) Place(PixelRect? icon, PixelRect monitor, PixelRect workArea, int width, int height, int gap)
    {
        var edge = EdgeOf(monitor, workArea, icon);
        var inset = icon is { } known ? HiddenTaskbarInset(edge, known, monitor, workArea) : 0;

        var minX = workArea.Left + gap + (edge == TaskbarEdge.Left ? inset : 0);
        var maxX = workArea.Right - gap - width - (edge == TaskbarEdge.Right ? inset : 0);
        var minY = workArea.Top + gap + (edge == TaskbarEdge.Top ? inset : 0);
        var maxY = workArea.Bottom - gap - height - (edge == TaskbarEdge.Bottom ? inset : 0);

        // A flyout bigger than the screen keeps its top-left corner visible.
        maxX = Math.Max(minX, maxX);
        maxY = Math.Max(minY, maxY);

        // Against the taskbar on one axis; along it, centred on the icon. Without an icon,
        // the end of the taskbar where the tray is.
        var (x, y) = edge switch
        {
            TaskbarEdge.Top => (icon is { } t ? t.CenterX - (width / 2) : maxX, minY),
            TaskbarEdge.Left => (minX, icon is { } l ? l.CenterY - (height / 2) : maxY),
            TaskbarEdge.Right => (maxX, icon is { } r ? r.CenterY - (height / 2) : maxY),
            _ => (icon is { } b ? b.CenterX - (width / 2) : maxX, maxY),
        };

        return (Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
    }

    /// <summary>
    /// The taskbar is wherever the work area is smaller than the monitor. A taskbar that
    /// hides itself takes no space; then the icon tells us (it sits on the taskbar's edge),
    /// and without an icon we assume the usual place, the bottom.
    /// </summary>
    public static TaskbarEdge EdgeOf(PixelRect monitor, PixelRect workArea, PixelRect? icon = null)
    {
        if (workArea.Bottom < monitor.Bottom)
        {
            return TaskbarEdge.Bottom;
        }

        if (workArea.Top > monitor.Top)
        {
            return TaskbarEdge.Top;
        }

        if (workArea.Left > monitor.Left)
        {
            return TaskbarEdge.Left;
        }

        if (workArea.Right < monitor.Right)
        {
            return TaskbarEdge.Right;
        }

        if (icon is not { } known)
        {
            return TaskbarEdge.Bottom;
        }

        var nearest = TaskbarEdge.Bottom;
        var smallest = int.MaxValue;
        foreach (var edge in new[] { TaskbarEdge.Bottom, TaskbarEdge.Top, TaskbarEdge.Left, TaskbarEdge.Right })
        {
            var (distance, thickness) = DistanceToEdge(edge, known, monitor);
            distance = Math.Max(0, distance);
            if (distance <= 2 * thickness && distance < smallest)
            {
                nearest = edge;
                smallest = distance;
            }
        }

        return nearest;
    }

    /// <summary>
    /// A taskbar that hides itself slides over the work area when it shows. If the icon sits on
    /// it, stay clear of the taskbar: Windows reports the icon's whole slot, which is as deep
    /// as the taskbar itself. Zero for a normal taskbar (the work area already ends at it),
    /// for an icon in the overflow panel (it isn't on the taskbar), and while the taskbar is
    /// slid away (the icon is then off screen).
    /// </summary>
    private static int HiddenTaskbarInset(TaskbarEdge edge, PixelRect icon, PixelRect monitor, PixelRect workArea)
    {
        var reserved = edge switch
        {
            TaskbarEdge.Bottom => monitor.Bottom - workArea.Bottom,
            TaskbarEdge.Top => workArea.Top - monitor.Top,
            TaskbarEdge.Left => workArea.Left - monitor.Left,
            _ => monitor.Right - workArea.Right,
        };

        var (distance, thickness) = DistanceToEdge(edge, icon, monitor);
        if (reserved > 0 || distance < 0 || distance > 2 * thickness)
        {
            return 0;
        }

        return distance + thickness;
    }

    /// <summary>How far the icon is from a monitor edge, and how deep the icon is in that direction.</summary>
    private static (int Distance, int Thickness) DistanceToEdge(TaskbarEdge edge, PixelRect icon, PixelRect monitor) => edge switch
    {
        TaskbarEdge.Bottom => (monitor.Bottom - icon.Bottom, icon.Height),
        TaskbarEdge.Top => (icon.Top - monitor.Top, icon.Height),
        TaskbarEdge.Left => (icon.Left - monitor.Left, icon.Width),
        _ => (monitor.Right - icon.Right, icon.Width),
    };
}
