using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Sprout.App.Report;

/// <summary>
/// What is inside the report window. A plain control with no window of its own, so it can
/// also be drawn straight to a picture (the --snapshot option and the tests do that): given
/// unlimited height it lays out every section and has nothing to scroll.
/// </summary>
internal partial class ReportView : UserControl
{
    /// <summary>The width the report is designed for, including its margins.</summary>
    public const double DesignWidth = 808;

    public ReportView()
    {
        InitializeComponent();
    }

    public bool IsDark { get; private set; }

    /// <summary>The report's background, for the window that hosts this view.</summary>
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

    /// <summary>Back to the top, as when the window opens.</summary>
    public void ScrollToTop() => Scroller.ScrollToTop();
}

/// <summary>Shows an "empty" line only while its list has nothing in it.</summary>
internal sealed class HiddenWhenTrueConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
