using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Sprout.App.Interop;

namespace Sprout.App.Report;

/// <summary>
/// The window that carries the report. Unlike the flyout it is an ordinary window: it has a
/// title bar, shows in the taskbar, can be resized and stays until it is closed. Esc closes
/// it and F5 refreshes it.
/// </summary>
internal sealed class ReportWindow : Window
{
    private readonly ReportView _view;
    private readonly Func<bool> _wantsDark;

    /// <param name="wantsDark">Asked when the window opens and whenever it comes to the front, so it follows a theme change.</param>
    public ReportWindow(ReportViewModel viewModel, Func<bool> wantsDark, ImageSource? icon = null)
    {
        _wantsDark = wantsDark;
        _view = new ReportView { DataContext = viewModel };
        _view.ApplyTheme(wantsDark());

        Title = viewModel.Title;
        Content = _view;
        Background = _view.WindowBrush;
        Icon = icon;
        MinWidth = 600;
        MinHeight = 420;
        Width = 840;
        Height = Math.Min(780, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 48));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FocusVisualStyle = null;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.F5)
            {
                viewModel.RefreshCommand.Execute(null);
                e.Handled = true;
            }
        };
        Activated += (_, _) => FollowTheme();
    }

    public nint Handle => new WindowInteropHelper(this).Handle;

    public void Open()
    {
        Show();
        BringToFront();
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        NativeMethods.SetForegroundWindow(Handle);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyTitleBar();
    }

    /// <summary>The plant got a new name: the title bar and taskbar button follow.</summary>
    public void ShowTitle(string title) => Title = title;

    /// <summary>Checks which theme is wanted now. Called when the window comes to the front, and when the setting changes.</summary>
    public void FollowTheme()
    {
        var dark = _wantsDark();
        if (dark != _view.IsDark)
        {
            _view.ApplyTheme(dark);
            Background = _view.WindowBrush;
            ApplyTitleBar();
        }
    }

    /// <summary>Asks Windows for a dark title bar with the dark theme. Older Windows 10 says no, which is fine.</summary>
    private void ApplyTitleBar()
    {
        var handle = Handle;
        if (handle != 0)
        {
            var dark = _view.IsDark ? 1 : 0;
            NativeMethods.DwmSetWindowAttribute(handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, in dark, sizeof(int));
        }
    }
}
