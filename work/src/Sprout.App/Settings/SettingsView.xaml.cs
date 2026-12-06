using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Sprout.App.Settings;

/// <summary>
/// What is inside the settings window. A plain control with no window of its own, so it can
/// also be drawn straight to a picture (the --snapshot option and the tests do that): given
/// unlimited height it lays out every card and has nothing to scroll.
/// </summary>
internal partial class SettingsView : UserControl
{
    /// <summary>The width the settings are designed for, including their margins.</summary>
    public const double DesignWidth = 688;

    public SettingsView()
    {
        InitializeComponent();
    }

    public bool IsDark { get; private set; }

    /// <summary>The background, for the window that hosts this view.</summary>
    public Brush WindowBrush => (Brush)FindResource("WindowBrush");

    private SettingsViewModel? ViewModel => DataContext as SettingsViewModel;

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
    /// Saves what is being typed in a box that saves when it is left. Closing the window
    /// doesn't count as leaving the box, so the window asks for this first.
    /// </summary>
    public void CommitFocusedField()
    {
        if (Keyboard.FocusedElement is TextBox box && IsAncestorOf(box))
        {
            BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateSource();
        }
    }

    /// <summary>The keys of a key press as text, the way a shortcut is written in settings.json ("Ctrl+Alt+J").</summary>
    internal static string ShortcutText(ModifierKeys modifiers, Key key)
    {
        var parts = new List<string>(5);
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            parts.Add("Shift");
        }

        if (modifiers.HasFlag(ModifierKeys.Windows))
        {
            parts.Add("Win");
        }

        parts.Add(key is >= Key.D0 and <= Key.D9 ? ((int)key - (int)Key.D0).ToString(CultureInfo.InvariantCulture) : key.ToString());
        return string.Join('+', parts);
    }

    internal static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.None;

    /// <summary>Enter in a box that saves when it is left saves it right away.</summary>
    private void OnFieldKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateSource();
            box.SelectAll();
            e.Handled = true;
        }
    }

    /// <summary>Enter in an "add to the list" box is the same as its Add button.</summary>
    private void OnAddKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox { Tag: ICommand add })
        {
            add.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>While a new shortcut is being captured, the next real key (with its modifiers) is the shortcut.</summary>
    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { IsCapturingHotkey: true } viewModel)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (key == Key.Tab && (modifiers & ~ModifierKeys.Shift) == ModifierKeys.None)
        {
            // Tab still moves on, so the keyboard is never trapped here. Leaving cancels the capture.
            return;
        }

        e.Handled = true;
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            viewModel.CancelHotkeyCapture();
            return;
        }

        if (IsModifier(key))
        {
            return; // still holding Ctrl or Alt: wait for the key that goes with it
        }

        viewModel.CaptureHotkey(ShortcutText(modifiers, key));
    }

    private void OnHotkeyLostFocus(object sender, KeyboardFocusChangedEventArgs e) => ViewModel?.CancelHotkeyCapture();
}

/// <summary>Hides a note while there is nothing to say.</summary>
internal sealed class HiddenWhenEmptyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
