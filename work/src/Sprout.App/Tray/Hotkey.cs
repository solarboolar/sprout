using System.Windows.Input;
using System.Windows.Interop;
using Sprout.App.Interop;

namespace Sprout.App.Tray;

/// <summary>Modifier keys, with the values RegisterHotKey expects.</summary>
[Flags]
internal enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008,
}

/// <summary>A key combination such as Ctrl+Alt+H, as written in settings.json.</summary>
internal readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, Key Key)
{
    public uint VirtualKey => (uint)KeyInterop.VirtualKeyFromKey(Key);

    /// <summary>
    /// Reads "Ctrl+Alt+H". Needs one key and at least one of Ctrl, Alt or Win: a plain letter,
    /// or Shift plus a letter, would take that key away from typing everywhere.
    /// </summary>
    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        Key? key = null;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control":
                    modifiers |= HotkeyModifiers.Control;
                    break;
                case "alt":
                    modifiers |= HotkeyModifiers.Alt;
                    break;
                case "shift":
                    modifiers |= HotkeyModifiers.Shift;
                    break;
                case "win" or "windows":
                    modifiers |= HotkeyModifiers.Win;
                    break;
                default:
                    if (key is not null || !TryParseKey(part, out var parsed))
                    {
                        return false;
                    }

                    key = parsed;
                    break;
            }
        }

        if (key is null || (modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) == 0)
        {
            return false;
        }

        gesture = new HotkeyGesture(modifiers, key.Value);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Win))
        {
            parts.Add("Win");
        }

        parts.Add(Key is >= Key.D0 and <= Key.D9 ? ((int)Key - (int)Key.D0).ToString() : Key.ToString());
        return string.Join('+', parts);
    }

    private static bool TryParseKey(string text, out Key key)
    {
        key = Key.None;
        if (text.Length == 1 && char.IsAsciiDigit(text[0]))
        {
            key = Key.D0 + (text[0] - '0');
            return true;
        }

        // Names only ("H", "F9", "Space"): Enum.TryParse would also accept raw numbers.
        if (text.Length == 0 || !text.All(char.IsAsciiLetterOrDigit) || char.IsAsciiDigit(text[0]))
        {
            return false;
        }

        if (!Enum.TryParse(text, ignoreCase: true, out key) || key == Key.None)
        {
            return false;
        }

        // A modifier is not a key to wait for.
        return key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
            && KeyInterop.VirtualKeyFromKey(key) != 0;
    }
}

/// <summary>
/// A system-wide hotkey (RegisterHotKey). Windows gives each combination to one app only,
/// so registering can fail; the caller says so in the flyout instead of failing silently.
/// </summary>
internal sealed class GlobalHotkey : IDisposable
{
    private const int HotkeyId = 0x5350; // any number unique within this window

    private readonly HwndSource _window;
    private bool _registered;

    public GlobalHotkey()
    {
        // A message-only window: it exists just to receive WM_HOTKEY.
        var parameters = new HwndSourceParameters("Sprout.Hotkey")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        };
        _window = new HwndSource(parameters);
        _window.AddHook(OnMessage);
    }

    public event Action? Pressed;

    /// <summary>False when another app already owns this combination.</summary>
    public bool TryRegister(HotkeyGesture gesture)
    {
        Unregister();
        _registered = NativeMethods.RegisterHotKey(
            _window.Handle, HotkeyId, (uint)gesture.Modifiers | NativeMethods.MOD_NOREPEAT, gesture.VirtualKey);
        return _registered;
    }

    public void Dispose()
    {
        Unregister();
        _window.RemoveHook(OnMessage);
        _window.Dispose();
    }

    private void Unregister()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_window.Handle, HotkeyId);
            _registered = false;
        }
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == NativeMethods.WM_HOTKEY && wParam == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }

        return 0;
    }
}
