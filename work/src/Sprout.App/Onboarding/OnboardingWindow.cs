using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Sprout.App.Interop;

namespace Sprout.App.Onboarding;

/// <summary>
/// The window that carries the first-run welcome. An ordinary window with a title bar and a
/// taskbar button, so it can't get lost behind something; it fits its contents and isn't
/// resizable. Closing it at any step is fine: the welcome then counts as shown.
/// </summary>
internal sealed class OnboardingWindow : Window
{
    private readonly OnboardingView _view;
    private readonly OnboardingViewModel _viewModel;
    private readonly Func<bool> _wantsDark;

    public OnboardingWindow(OnboardingViewModel viewModel, Func<bool> wantsDark, ImageSource? icon = null)
    {
        _viewModel = viewModel;
        _wantsDark = wantsDark;
        _view = new OnboardingView { DataContext = viewModel };
        _view.ApplyTheme(wantsDark());

        Title = "Welcome to Sprout";
        Content = _view;
        Background = _view.WindowBrush;
        Icon = icon;
        ResizeMode = ResizeMode.CanMinimize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FocusVisualStyle = null;

        viewModel.Finished += Close;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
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
        _view.FocusStep();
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

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Finished -= Close;
        _viewModel.Closed();
        base.OnClosed(e);
    }

    private void FollowTheme()
    {
        var dark = _wantsDark();
        if (dark != _view.IsDark)
        {
            _view.ApplyTheme(dark);
            Background = _view.WindowBrush;
            ApplyTitleBar();
        }
    }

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
