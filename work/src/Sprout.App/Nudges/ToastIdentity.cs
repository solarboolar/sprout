using System.IO;

namespace Sprout.App.Nudges;

/// <summary>
/// Who Sprout is to the Windows notification system: an AppUserModelID, and the Start-menu
/// shortcut that carries it. Sprout is not an installed package, so this shortcut is how
/// Windows learns its name and icon, and it is what makes banners appear at all.
/// </summary>
internal sealed class ToastIdentity
{
    private readonly string _arguments;
    private readonly string? _iconPath;
    private readonly string _target;
    private readonly object _gate = new();
    private bool _checked;

    /// <param name="shortcutFolder">Where the shortcut goes. Defaults to the user's Start menu.</param>
    /// <param name="target">The program the shortcut starts. Defaults to this Sprout.exe.</param>
    public ToastIdentity(
        string appId,
        string shortcutName,
        string arguments = "",
        string? iconPath = null,
        string? shortcutFolder = null,
        string? target = null)
    {
        AppId = appId;
        _arguments = arguments;
        _iconPath = iconPath;
        _target = target ?? Environment.ProcessPath ?? string.Empty;
        ShortcutPath = Path.Combine(
            shortcutFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            shortcutName + ".lnk");
    }

    public string AppId { get; }

    public string ShortcutPath { get; }

    /// <summary>When this Sprout wrote the shortcut, or null when it was already in place.</summary>
    public DateTimeOffset? WrittenAt { get; private set; }

    /// <summary>The real Sprout.</summary>
    public static ToastIdentity Live(string? iconPath) => new("Sprout.Tray", "Sprout", iconPath: iconPath);

    /// <summary>
    /// Simulate mode is its own app to Windows, so its made-up nudges are labelled as such
    /// and never mix with the real ones.
    /// </summary>
    public static ToastIdentity Simulated(string? iconPath) =>
        new("Sprout.Tray.Simulated", "Sprout (simulated)", "--simulate", iconPath);

    /// <summary>
    /// Makes sure the shortcut exists and points at this Sprout. True when it had to be
    /// written just now: Windows then needs a moment before it knows the app.
    /// </summary>
    public bool EnsureRegistered()
    {
        lock (_gate)
        {
            if (_checked || _target.Length == 0)
            {
                return false;
            }

            _checked = true;
            try
            {
                var wanted = new ShortcutInfo(_target, _arguments, AppId);
                if (StartMenuShortcut.Read(ShortcutPath) is { } existing && Same(existing, wanted))
                {
                    return false;
                }

                StartMenuShortcut.Write(ShortcutPath, wanted, _iconPath, "Sprout keeps an eye on this PC's health.");
                WrittenAt = DateTimeOffset.Now;
                return true;
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
            {
                // Without the shortcut, nudges still reach the notification centre, only without a banner.
                AppLog.Write("The Start-menu shortcut that notifications need could not be written", e);
                return false;
            }
        }
    }

    /// <summary>Takes the shortcut away again (simulate mode tidies up after itself).</summary>
    public void Remove()
    {
        lock (_gate)
        {
            try
            {
                File.Delete(ShortcutPath);
                _checked = false;
                WrittenAt = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Write("The Start-menu shortcut could not be removed", e);
            }
        }
    }

    private static bool Same(ShortcutInfo a, ShortcutInfo b) =>
        string.Equals(a.Target, b.Target, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Arguments.Trim(), b.Arguments.Trim(), StringComparison.Ordinal)
        && string.Equals(a.AppId, b.AppId, StringComparison.Ordinal);
}
