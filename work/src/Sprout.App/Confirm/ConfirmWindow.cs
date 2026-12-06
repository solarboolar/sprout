using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Sprout.App.Flyout;
using Sprout.App.Interop;

namespace Sprout.App.Confirm;

/// <summary>
/// The window that carries the confirm dialog. It opens in the middle of the screen the
/// fix was asked for on, stays above other windows until it is answered, and can be dragged
/// aside to look at the app in question. Esc is the same as Cancel.
/// </summary>
internal sealed class ConfirmWindow : Window
{
    private readonly ConfirmView _view;
    private readonly ConfirmViewModel _viewModel;
    private readonly nint _startMonitor;
    private bool _placed;

    /// <param name="near">The window the fix was asked for in, or 0. The dialog opens on that window's screen.</param>
    public ConfirmWindow(ConfirmViewModel viewModel, bool dark, nint near = 0)
    {
        _viewModel = viewModel;

        // Decided now: showing the dialog takes the focus, which hides the flyout it came from.
        // Without a window to go by, the mouse says which screen is in use.
        if (near != 0 && NativeMethods.IsWindowVisible(near))
        {
            _startMonitor = NativeMethods.MonitorFromWindow(near, NativeMethods.MONITOR_DEFAULTTONEAREST);
        }
        else
        {
            _startMonitor = NativeMethods.GetCursorPos(out var cursor)
                ? NativeMethods.MonitorFromPoint(cursor, NativeMethods.MONITOR_DEFAULTTONEAREST)
                : NativeMethods.MonitorFromPoint(default, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        }
        _view = new ConfirmView { DataContext = viewModel };
        _view.ApplyTheme(dark);

        Title = "Sprout";
        Content = _view;
        Background = _view.WindowBrush;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FocusVisualStyle = null;

        // Off screen until it has been measured and centred, so it never flashes in a corner.
        Left = -32000;
        Top = -32000;

        viewModel.CloseRequested += Close;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                viewModel.CancelCommand.Execute(null);
                e.Handled = true;
            }
        };
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, KeepOnScreen);
    }

    /// <summary>Shows the dialog and gives it the keyboard, parked on Cancel.</summary>
    public void Open()
    {
        Show();
        ApplyWindowChrome();
        UpdateLayout();
        Centre();
        BringToFront();
        _view.FocusSafeButton();
    }

    public void BringToFront()
    {
        Activate();
        NativeMethods.SetForegroundWindow(new WindowInteropHelper(this).Handle);
    }

    /// <summary>Alt+F4 is Cancel too. While a fix is running the dialog stays to report on it.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_viewModel.CanClose)
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.CloseRequested -= Close;
        base.OnClosed(e);
    }

    /// <summary>Rounded corners, border and shadow from Windows 11; our own outline on Windows 10.</summary>
    private void ApplyWindowChrome()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var round = NativeMethods.DWMWCP_ROUND;
        var rounded = NativeMethods.DwmSetWindowAttribute(
            handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, in round, sizeof(int)) == 0;

        if (rounded)
        {
            var outline = _view.OutlineColor;
            var colorRef = outline.R | (outline.G << 8) | (outline.B << 16);
            NativeMethods.DwmSetWindowAttribute(handle, NativeMethods.DWMWA_BORDER_COLOR, in colorRef, sizeof(int));
        }

        _view.DrawOwnBorder = !rounded;
    }

    private void Centre()
    {
        if (!TryMeasure(out var handle, out var window, out var work))
        {
            return;
        }

        var (x, y) = ConfirmPlacement.Centre(work, window.Right - window.Left, window.Bottom - window.Top);
        NativeMethods.SetWindowPos(
            handle, 0, x, y, 0, 0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        _placed = true;
    }

    /// <summary>The dialog grows and shrinks between stages; it must never end up below the screen edge.</summary>
    private void KeepOnScreen()
    {
        if (!_placed || !IsVisible || !TryMeasure(out var handle, out var window, out var work))
        {
            return;
        }

        var (x, y) = ConfirmPlacement.Clamp(work, window.Left, window.Top, window.Right - window.Left, window.Bottom - window.Top);
        if (x != window.Left || y != window.Top)
        {
            NativeMethods.SetWindowPos(
                handle, 0, x, y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private bool TryMeasure(out nint handle, out RECT window, out PixelRect work)
    {
        work = default;
        handle = new WindowInteropHelper(this).Handle;
        if (handle == 0 || !NativeMethods.GetWindowRect(handle, out window))
        {
            window = default;
            return false;
        }

        // Before it is placed the dialog is off screen, so the screen chosen at the start counts.
        var monitor = _placed
            ? NativeMethods.MonitorFromRect(window, NativeMethods.MONITOR_DEFAULTTONEAREST)
            : _startMonitor;

        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        work = new PixelRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
        return true;
    }
}

/// <summary>Where the confirm dialog goes on a screen. Pure arithmetic in pixels, so it can be tested.</summary>
internal static class ConfirmPlacement
{
    /// <summary>The middle of the work area, a little above centre, where a question is expected.</summary>
    public static (int X, int Y) Centre(PixelRect work, int width, int height)
    {
        var x = work.Left + ((work.Right - work.Left - width) / 2);
        var y = work.Top + ((work.Bottom - work.Top - height) * 2 / 5);
        return Clamp(work, x, y, width, height);
    }

    /// <summary>Moves a window just far enough to be fully inside the work area.</summary>
    public static (int X, int Y) Clamp(PixelRect work, int x, int y, int width, int height)
    {
        x = Math.Max(work.Left, Math.Min(x, work.Right - width));
        y = Math.Max(work.Top, Math.Min(y, work.Bottom - height));
        return (x, y);
    }
}
