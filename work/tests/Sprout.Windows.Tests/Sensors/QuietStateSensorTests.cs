using Microsoft.Win32;
using Sprout.Core.Simulation;
using Sprout.Windows.Sensors;

namespace Sprout.Windows.Tests.Sensors;

/// <summary>
/// Camera, microphone and Do Not Disturb are read from the registry. These tests build a
/// throwaway copy of that layout under HKCU\Software\Sprout.Tests so nothing real is
/// touched and no camera has to be switched on.
/// </summary>
public sealed class QuietStateSensorTests : IDisposable
{
    private const string TestsRoot = @"Software\Sprout.Tests";
    private readonly string _root = $@"{TestsRoot}\{Guid.NewGuid():N}";
    private readonly long _boot = DateTime.UtcNow.AddHours(-3).ToFileTimeUtc();
    private readonly long _sinceBoot = DateTime.UtcNow.AddMinutes(-5).ToFileTimeUtc();
    private readonly long _beforeBoot = DateTime.UtcNow.AddDays(-2).ToFileTimeUtc();

    private string ConsentPath => _root + @"\ConsentStore";

    private string NotificationsPath => _root + @"\Notifications";

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
        try
        {
            // Removes the shared parent only when no other test is still using it.
            Registry.CurrentUser.DeleteSubKey(TestsRoot, throwOnMissingSubKey: false);
        }
        catch (InvalidOperationException)
        {
            // Another test class instance still has a key under it.
        }
    }

    private void AddApp(string capability, string app, long start, long stop, bool packaged = false)
    {
        var path = packaged ? $@"{ConsentPath}\{capability}\{app}" : $@"{ConsentPath}\{capability}\NonPackaged\{app}";
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue("LastUsedTimeStart", start, RegistryValueKind.QWord);
        key.SetValue("LastUsedTimeStop", stop, RegistryValueKind.QWord);
    }

    private bool InUse(string capability)
    {
        using var store = Registry.CurrentUser.CreateSubKey(ConsentPath);
        return WindowsQuietStateSensor.IsCapabilityInUse(store, capability, _boot);
    }

    [Fact]
    public void Nothing_recorded_means_not_in_use()
    {
        Assert.False(InUse("webcam"));
        Assert.False(InUse("microphone"));
    }

    [Fact]
    public void Desktop_app_with_no_stop_time_is_using_the_camera()
    {
        AddApp("webcam", "C:#Apps#Meet#meet.exe", _sinceBoot, 0);

        Assert.True(InUse("webcam"));
        Assert.False(InUse("microphone"));
    }

    [Fact]
    public void Store_app_with_no_stop_time_is_using_the_microphone()
    {
        AddApp("microphone", "Contoso.Recorder_abc123", _sinceBoot, 0, packaged: true);

        Assert.True(InUse("microphone"));
        Assert.False(InUse("webcam"));
    }

    [Fact]
    public void Finished_sessions_are_not_in_use()
    {
        AddApp("webcam", "C:#Apps#Meet#meet.exe", _sinceBoot, _sinceBoot + 1000);
        AddApp("webcam", "Contoso.Camera_abc123", _sinceBoot, _sinceBoot + 1000, packaged: true);

        Assert.False(InUse("webcam"));
    }

    [Fact]
    public void Stale_entry_from_before_the_last_boot_is_ignored()
    {
        // An app that crashed mid-call can leave its stop time at 0 for ever.
        AddApp("microphone", "C:#Apps#Crashed#app.exe", _beforeBoot, 0);

        Assert.False(InUse("microphone"));
    }

    [Fact]
    public void Do_not_disturb_follows_the_notification_setting()
    {
        Assert.False(WindowsQuietStateSensor.IsDoNotDisturbOn(NotificationsPath));

        using (var key = Registry.CurrentUser.CreateSubKey(NotificationsPath))
        {
            key.SetValue(WindowsQuietStateSensor.DoNotDisturbValue, 0, RegistryValueKind.DWord);
        }

        Assert.True(WindowsQuietStateSensor.IsDoNotDisturbOn(NotificationsPath));

        using (var key = Registry.CurrentUser.CreateSubKey(NotificationsPath))
        {
            key.SetValue(WindowsQuietStateSensor.DoNotDisturbValue, 1, RegistryValueKind.DWord);
        }

        Assert.False(WindowsQuietStateSensor.IsDoNotDisturbOn(NotificationsPath));
    }

    [Fact]
    public void Sensor_reads_camera_and_microphone_from_the_store_it_is_given()
    {
        // "Started just now" is after the real boot time, which is what the sensor compares with.
        AddApp("webcam", "C:#Apps#Meet#meet.exe", DateTime.UtcNow.ToFileTimeUtc(), 0);

        var stamp = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        using var sensor = new WindowsQuietStateSensor(new FakeClock(stamp), ConsentPath, NotificationsPath);
        var state = sensor.Read();

        Assert.Equal(stamp, state.At);
        Assert.True(state.CameraInUse);
        Assert.False(state.MicrophoneInUse);
        Assert.True(state.IsQuiet);
    }

    [Fact]
    public void Sensor_rereads_the_store_only_when_it_changes()
    {
        AddApp("webcam", "C:#Apps#Meet#meet.exe", _sinceBoot, _sinceBoot + 1000);
        using var sensor = new WindowsQuietStateSensor(null, ConsentPath, NotificationsPath);

        for (var i = 0; i < 5; i++)
        {
            Assert.False(sensor.Read().CameraInUse);
        }

        Assert.Equal(1, sensor.ScanCount); // four of those five reads cost nothing

        // The camera turns on: Windows sets the stop time to 0.
        AddApp("webcam", "C:#Apps#Meet#meet.exe", DateTime.UtcNow.ToFileTimeUtc(), 0);
        Assert.True(WaitFor(() => sensor.Read().CameraInUse), "camera start was noticed");

        // And off again.
        AddApp("webcam", "C:#Apps#Meet#meet.exe", _sinceBoot, DateTime.UtcNow.ToFileTimeUtc());
        Assert.True(WaitFor(() => !sensor.Read().CameraInUse), "camera stop was noticed");

        // A brand-new app key (first ever microphone use) is noticed too.
        AddApp("microphone", "Contoso.Recorder_abc123", DateTime.UtcNow.ToFileTimeUtc(), 0, packaged: true);
        Assert.True(WaitFor(() => sensor.Read().MicrophoneInUse), "new microphone app was noticed");

        // Writing a key is several registry changes, so let the last of them be picked up
        // first; after that, reads are free again.
        sensor.Read();
        var scans = sensor.ScanCount;
        sensor.Read();
        sensor.Read();
        Assert.Equal(scans, sensor.ScanCount);
    }

    private static bool WaitFor(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 3000;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return condition();
    }

    [Fact]
    public void Real_sensor_reads_without_throwing()
    {
        using var sensor = new WindowsQuietStateSensor();
        var state = sensor.Read();
        Assert.Equal(
            state.CameraInUse || state.MicrophoneInUse || state.FullScreenApp || state.PresentationMode || state.DoNotDisturb,
            state.IsQuiet);
    }

    [Fact]
    public void Missing_registry_keys_read_as_calm()
    {
        using var sensor = new WindowsQuietStateSensor(null, _root + @"\Nope", _root + @"\AlsoNope");
        var state = sensor.Read();
        Assert.False(state.CameraInUse);
        Assert.False(state.MicrophoneInUse);

        // The store appearing later is picked up without recreating the sensor.
        using var later = new WindowsQuietStateSensor(null, ConsentPath, NotificationsPath);
        Assert.False(later.Read().MicrophoneInUse);
        AddApp("microphone", "C:#Apps#Call#call.exe", DateTime.UtcNow.ToFileTimeUtc(), 0);
        Assert.True(WaitFor(() => later.Read().MicrophoneInUse));
    }
}
