using Microsoft.Win32;
using Sprout.App.Interop;
using Sprout.Core.Growth;
using Sprout.Core.Settings;

namespace Sprout.App.Tray;

/// <summary>
/// Reads the light/dark choices from Windows. The taskbar and apps have separate settings:
/// the tray icon follows the taskbar, the flyout follows apps.
/// </summary>
internal static class WindowsTheme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Which tray icons to use. A light taskbar needs the dark-edged set.</summary>
    public static TaskbarTheme Taskbar() =>
        ReadFlag("SystemUsesLightTheme", fallback: false) ? TaskbarTheme.Light : TaskbarTheme.Dark;

    /// <summary>Whether the flyout should be dark, given the user's appearance setting.</summary>
    public static bool WantsDark(Appearance appearance) => appearance switch
    {
        Appearance.Light => false,
        Appearance.Dark => true,
        _ => !ReadFlag("AppsUseLightTheme", fallback: true),
    };

    /// <summary>
    /// The tray icon size Windows wants on the main taskbar: 16 px at 100% scaling, 20 at 125%,
    /// 24 at 150%, 32 at 200%.
    /// </summary>
    public static int TrayIconSize()
    {
        var taskbar = NativeMethods.FindWindow("Shell_TrayWnd", null);
        var dpi = taskbar != 0 ? NativeMethods.GetDpiForWindow(taskbar) : NativeMethods.GetDpiForSystem();
        if (dpi == 0)
        {
            dpi = 96;
        }

        var size = NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CXSMICON, dpi);
        return size > 0 ? size : 16;
    }

    private static bool ReadFlag(string name, bool fallback)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(name) is int value ? value != 0 : fallback;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return fallback;
        }
    }
}
