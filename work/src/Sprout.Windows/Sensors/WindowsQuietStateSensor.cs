using Microsoft.Win32;
using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Time;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>
/// Whether now is a bad moment to interrupt: a full-screen app, presentation mode,
/// Do Not Disturb, or the camera or microphone in use.
/// </summary>
/// <remarks>
/// <para>Full screen and presentation mode come from <c>SHQueryUserNotificationState</c>.</para>
/// <para>Camera and microphone come from the per-user consent store in the registry: an
/// app is using the device while its <c>LastUsedTimeStop</c> is 0. Only timestamps are
/// read. Entries left at 0 from before the last boot (an app that crashed) are ignored.
/// The store has one key per app that ever asked for the camera or microphone, hundreds
/// on some PCs, so it is re-read only when Windows says it changed (and once a minute as
/// a safety net).</para>
/// <para>Do Not Disturb has no documented API. This reads the legacy quiet-time state and
/// the per-user notification setting Windows 11 writes; treat it as best effort.</para>
/// </remarks>
public sealed class WindowsQuietStateSensor : IQuietStateSensor, IDisposable
{
    internal const string ConsentStorePath = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    internal const string NotificationSettingsPath = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    internal const string DoNotDisturbValue = "NOC_GLOBAL_SETTING_TOASTS_ENABLED";
    private const long SafetyRescanMs = 60_000;

    private readonly IClock _clock;
    private readonly Lock _gate = new();
    private readonly string _consentStorePath;
    private readonly string _notificationSettingsPath;
    private readonly AutoResetEvent _changed = new(false);
    private RegistryKey? _store;
    private bool _watching;
    private bool _camera;
    private bool _microphone;
    private long? _scannedAtMs;

    public WindowsQuietStateSensor(IClock? clock = null)
        : this(clock, ConsentStorePath, NotificationSettingsPath)
    {
    }

    /// <summary>For tests: point the sensor at throwaway registry keys under HKCU.</summary>
    internal WindowsQuietStateSensor(IClock? clock, string consentStorePath, string notificationSettingsPath)
    {
        _clock = clock ?? SystemClock.Instance;
        _consentStorePath = consentStorePath;
        _notificationSettingsPath = notificationSettingsPath;
    }

    /// <summary>For tests: how many times the consent store has been read in full.</summary>
    internal int ScanCount { get; private set; }

    public QuietState Read()
    {
        lock (_gate)
        {
            var now = _clock.Now;
            var fullScreen = false;
            var presenting = false;
            var doNotDisturb = false;

            if (SHQueryUserNotificationState(out var state) == 0)
            {
                fullScreen = state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN;
                presenting = state == QUNS_PRESENTATION_MODE;
                doNotDisturb = state == QUNS_QUIET_TIME;
            }

            try
            {
                RefreshCameraAndMicrophone();
                doNotDisturb |= IsDoNotDisturbOn(_notificationSettingsPath);
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException or ObjectDisposedException)
            {
                // A missing or locked key just means "not known to be in use".
            }

            return new QuietState(now, _camera, _microphone, fullScreen, presenting, doNotDisturb);
        }
    }

    private void RefreshCameraAndMicrophone()
    {
        _store ??= Registry.CurrentUser.OpenSubKey(_consentStorePath);
        if (_store is null)
        {
            _camera = false;
            _microphone = false;
            return;
        }

        var nowMs = Environment.TickCount64;
        var due = _scannedAtMs is not { } scannedAt || nowMs - scannedAt >= SafetyRescanMs;
        var changed = _watching && _changed.WaitOne(0);
        if (_watching && !changed && !due)
        {
            return; // nothing changed since the last full read
        }

        // Ask for the next change before reading, so a change that lands mid-read isn't lost.
        if (!_watching || changed)
        {
            _watching = RegNotifyChangeKeyValue(
                _store.Handle.DangerousGetHandle(),
                watchSubtree: true,
                REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_THREAD_AGNOSTIC,
                _changed.SafeWaitHandle.DangerousGetHandle(),
                asynchronous: true) == 0;
        }

        var bootFileTime = DateTime.UtcNow.AddMilliseconds(-nowMs).ToFileTimeUtc();
        _camera = IsCapabilityInUse(_store, "webcam", bootFileTime);
        _microphone = IsCapabilityInUse(_store, "microphone", bootFileTime);
        _scannedAtMs = nowMs;
        ScanCount++;
    }

    /// <summary>
    /// True when any app under <paramref name="capability"/> ("webcam" or "microphone")
    /// started using the device since boot and hasn't stopped.
    /// </summary>
    internal static bool IsCapabilityInUse(RegistryKey consentStore, string capability, long bootFileTimeUtc)
    {
        using var root = consentStore.OpenSubKey(capability);
        if (root is null)
        {
            return false;
        }

        // Packaged apps sit directly under the capability; desktop apps under NonPackaged.
        if (AnyAppInUse(root, bootFileTimeUtc))
        {
            return true;
        }

        using var nonPackaged = root.OpenSubKey("NonPackaged");
        return nonPackaged is not null && AnyAppInUse(nonPackaged, bootFileTimeUtc);
    }

    private static bool AnyAppInUse(RegistryKey parent, long bootFileTimeUtc)
    {
        foreach (var name in parent.GetSubKeyNames())
        {
            using var app = parent.OpenSubKey(name);
            if (app is null)
            {
                continue;
            }

            if (app.GetValue("LastUsedTimeStop") is long stop && stop == 0 &&
                app.GetValue("LastUsedTimeStart") is long start && start > bootFileTimeUtc)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsDoNotDisturbOn(string notificationSettingsPath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(notificationSettingsPath);
        return key?.GetValue(DoNotDisturbValue) is int enabled && enabled == 0;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            // Closing the key cancels the pending change notification.
            _store?.Dispose();
            _store = null;
            _watching = false;
            _changed.Dispose();
        }
    }
}
