using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Sprout.App.Interop;

namespace Sprout.App.Flyout;

/// <summary>
/// The borderless window that carries the flyout. It opens next to the taskbar, lined up
/// with the tray icon, and closes as soon as it loses focus (or on Esc).
/// </summary>
internal sealed class FlyoutWindow : Window
{
    /// <summary>Space between the flyout and the taskbar or screen edge, at 100% scaling.</summary>
    private const int GapAt100Percent = 12;

    /// <summary>A click this soon after a focus-loss close is the click that closed it.</summary>
    private const int ReopenGuardMs = 300;

    private readonly FlyoutView _view;
    private readonly Func<PixelRect?> _iconRect;
    private readonly Func<bool> _wantsDark;
    private readonly bool _keepOpen;
    private long? _closedByFocusLossAt;

    /// <param name="iconRect">Where the tray icon is right now, or null when Windows can't say.</param>
    /// <param name="wantsDark">Asked each time the flyout opens, so it follows a theme change.</param>
    /// <param name="keepOpen">Simulate mode only: stay open on focus loss, for looking and screenshots.</param>
    public FlyoutWindow(FlyoutViewModel viewModel, Func<PixelRect?> iconRect, Func<bool> wantsDark, bool keepOpen)
    {
        _iconRect = iconRect;
        _wantsDark = wantsDark;
        _keepOpen = keepOpen;
        _view = new FlyoutView { DataContext = viewModel };

        Title = "Sprout";
        Content = _view;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FocusVisualStyle = null; // no dashed rectangle around the whole flyout

        // Off screen until Reposition has run, so it never flashes in the wrong place.
        Left = -32000;
        Top = -32000;

        Deactivated += (_, _) => OnFocusLeft();
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, Reposition);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Dismiss(byFocusLoss: false);
                e.Handled = true;
            }
        };
    }

    /// <summary>Raised just before the flyout shows, so its contents can be brought up to date.</summary>
    public event Action? Opening;

    /// <summary>Raised when the flyout was shown or hidden.</summary>
    public event Action<bool>? OpenChanged;

    private FlyoutViewModel ViewModel => (FlyoutViewModel)_view.DataContext;

    /// <summary>
    /// Tray-icon click. Clicking the icon while the flyout is open takes focus away first,
    /// which already closed it; that click must not open it again.
    /// </summary>
    public void Toggle()
    {
        if (IsVisible)
        {
            Dismiss(byFocusLoss: false);
            return;
        }

        if (ClosedJustNow(Environment.TickCount64, _closedByFocusLossAt))
        {
            return;
        }

        Open();
    }

    /// <summary>True when the flyout closed by losing focus so recently that this click caused it.</summary>
    internal static bool ClosedJustNow(long nowMs, long? closedByFocusLossAtMs) =>
        closedByFocusLossAtMs is { } closedAt && nowMs - closedAt < ReopenGuardMs;

    public void Open()
    {
        Opening?.Invoke();
        _view.ApplyTheme(_wantsDark());
        Background = _view.WindowBrush;
        ViewModel.ResetForOpening();

        var wasVisible = IsVisible;
        if (!wasVisible)
        {
            Show();
        }

        ApplyWindowChrome();
        UpdateLayout();
        Reposition();

        Activate();
        NativeMethods.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        _view.StartIdle();

        if (!wasVisible)
        {
            OpenChanged?.Invoke(true);
        }
    }

    /// <summary>Hides the flyout (the window itself lives as long as the app).</summary>
    public void Dismiss(bool byFocusLoss)
    {
        if (!IsVisible)
        {
            return;
        }

        if (byFocusLoss)
        {
            _closedByFocusLossAt = Environment.TickCount64;
        }

        _view.StopIdle();
        Hide();
        OpenChanged?.Invoke(false);
    }

    /// <summary>Alt+F4 hides the flyout; only quitting Sprout really closes the window.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = true;
        Dismiss(byFocusLoss: false);
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // A tool window stays out of Alt+Tab.
        var handle = new WindowInteropHelper(this).Handle;
        var style = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(handle, NativeMethods.GWL_EXSTYLE, style | NativeMethods.WS_EX_TOOLWINDOW);
    }

    private void OnFocusLeft()
    {
        if (!_keepOpen)
        {
            Dismiss(byFocusLoss: true);
        }
    }

    /// <summary>
    /// Windows 11 rounds the corners and draws the border and shadow for us. On Windows 10
    /// the call fails and the view draws its own square-cornered outline instead.
    /// </summary>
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

    private void Reposition()
    {
        if (!IsVisible)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0 || !NativeMethods.GetWindowRect(handle, out var window))
        {
            return;
        }

        var icon = _iconRect();
        var monitorHandle = icon is { } rect
            ? NativeMethods.MonitorFromRect(new RECT { Left = rect.Left, Top = rect.Top, Right = rect.Right, Bottom = rect.Bottom }, NativeMethods.MONITOR_DEFAULTTONEAREST)
            : NativeMethods.MonitorFromPoint(default, NativeMethods.MONITOR_DEFAULTTOPRIMARY);

        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitorHandle, ref info))
        {
            return;
        }

        var scale = NativeMethods.GetDpiForWindow(handle) / 96.0;
        var (x, y) = FlyoutPlacement.Place(
            icon,
            ToPixelRect(info.rcMonitor),
            ToPixelRect(info.rcWork),
            window.Right - window.Left,
            window.Bottom - window.Top,
            (int)Math.Round(GapAt100Percent * scale));

        if (x != window.Left || y != window.Top)
        {
            NativeMethods.SetWindowPos(
                handle, 0, x, y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private static PixelRect ToPixelRect(RECT rect) => new(rect.Left, rect.Top, rect.Right, rect.Bottom);
}
