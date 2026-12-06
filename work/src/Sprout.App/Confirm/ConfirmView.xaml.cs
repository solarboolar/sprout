using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Sprout.App.Confirm;

/// <summary>
/// What is inside the confirm dialog. A plain control with no window of its own, so it can
/// also be drawn straight to a picture (the --snapshot option and the tests do that).
/// </summary>
internal partial class ConfirmView : UserControl
{
    private ConfirmViewModel? _viewModel;
    private ConfirmStage _focusedFor = ConfirmStage.Asking;

    public ConfirmView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    public bool IsDark { get; private set; }

    /// <summary>The dialog's background, for the window that hosts this view.</summary>
    public Brush WindowBrush => (Brush)FindResource("WindowBrush");

    /// <summary>The outline colour, for the window's own border on Windows 11.</summary>
    public Color OutlineColor => ((SolidColorBrush)FindResource("OutlineBrush")).Color;

    /// <summary>
    /// Windows 11 rounds the window and draws its border itself; then ours would be a second one.
    /// </summary>
    public bool DrawOwnBorder
    {
        get => Root.BorderThickness.Left > 0;
        set
        {
            Root.BorderThickness = new Thickness(value ? 1 : 0);
            Root.CornerRadius = new CornerRadius(value ? 8 : 0);
        }
    }

    /// <summary>True when the warning-coloured confirm button is showing.</summary>
    internal bool GoAheadLooksDestructive => ReferenceEquals(GoAhead.Style, FindResource("DangerButton"));

    public void ApplyTheme(bool dark)
    {
        if (dark == IsDark)
        {
            return;
        }

        IsDark = dark;
        var name = dark ? "Dark" : "Light";
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/Sprout;component/Themes/{name}.xaml", UriKind.Relative),
        };
    }

    /// <summary>
    /// Puts the keyboard on the button that does no harm (Cancel, then Close), so a stray
    /// Enter or Space typed as the dialog appears can never confirm anything.
    /// </summary>
    public void FocusSafeButton()
    {
        if (Safe.IsVisible && Safe.IsEnabled)
        {
            Safe.Focus();
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = e.NewValue as ConfirmViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
        }

        ApplyGoAheadLook();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        ApplyGoAheadLook();

        // A new stage shows different buttons; once they are laid out, park the keyboard again.
        if (_viewModel is { } viewModel && viewModel.Stage != _focusedFor)
        {
            _focusedFor = viewModel.Stage;
            Dispatcher.BeginInvoke(FocusSafeButton, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void ApplyGoAheadLook()
    {
        var wanted = (Style)FindResource(_viewModel?.IsDestructive == true ? "DangerButton" : "PrimaryButton");
        if (!ReferenceEquals(GoAhead.Style, wanted))
        {
            GoAhead.Style = wanted;
        }
    }
}
