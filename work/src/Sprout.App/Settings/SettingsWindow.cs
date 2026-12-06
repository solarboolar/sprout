using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Sprout.App.Interop;

namespace Sprout.App.Settings;

/// <summary>
/// The window that carries the settings. An ordinary window, like the report: title bar,
/// taskbar button, resizable, and it stays until it is closed. Esc closes it.
/// </summary>
internal sealed class SettingsWindow : Window
{
    private readonly SettingsView _view;
    private readonly SettingsViewModel _viewModel;
    private readonly Func<bool> _wantsDark;
    private bool _discardField;

    /// <param name="wantsDark">Asked when the window opens, when it comes to the front and when the appearance setting changes.</param>
    public SettingsWindow(SettingsViewModel viewModel, Func<bool> wantsDark, ImageSource? icon = null)
    {
        _viewModel = viewModel;
        _wantsDark = wantsDark;
        _view = new SettingsView { DataContext = viewModel };
        _view.ApplyTheme(wantsDark());

        Title = "Sprout settings";
        Content = _view;
        Background = _view.WindowBrush;
        Icon = icon;
        MinWidth = 480;
        MinHeight = 400;
        Width = 720;
        Height = Math.Min(760, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 48));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FocusVisualStyle = null;

        PreviewKeyDown += (_, e) =>
        {
            // While a new shortcut is being pressed, Esc belongs to that, not to the window.
            if (e.Key == Key.Escape && !viewModel.IsCapturingHotkey)
            {
                _discardField = true; // Esc in the middle of typing means "never mind"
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

    /// <summary>Light or dark, as the setting (or Windows) says right now.</summary>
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

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyTitleBar();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // A name typed and then the X pressed: that was meant. The box saves on being left,
        // and closing the window doesn't count as leaving it.
        _viewModel.CancelHotkeyCapture();
        if (!_discardField)
        {
            _view.CommitFocusedField();
        }

        base.OnClosing(e);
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
