using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Sprout.App.Onboarding;

/// <summary>
/// What is inside the welcome window. A plain control with no window of its own, so each
/// step can also be drawn straight to a picture (the --snapshot option and the tests do that).
/// </summary>
internal partial class OnboardingView : UserControl
{
    private OnboardingViewModel? _viewModel;
    private int _shownStep = -1;

    public OnboardingView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    public bool IsDark { get; private set; }

    /// <summary>The background, for the window that hosts this view.</summary>
    public Brush WindowBrush => (Brush)FindResource("WindowBrush");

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

    /// <summary>Puts the keyboard where the step's question is: the name box, the first choice, or Done.</summary>
    public void FocusStep()
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        _shownStep = viewModel.Step;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (viewModel.IsNameStep)
            {
                NameBox.Focus();
                NameBox.SelectAll();
            }
            else if (viewModel.IsStartupStep)
            {
                StartYes.Focus();
            }
            else
            {
                NextButton.Focus();
            }
        });
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = e.NewValue as OnboardingViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is { } viewModel && viewModel.Step != _shownStep && IsLoaded)
        {
            FocusStep();
        }
    }
}
