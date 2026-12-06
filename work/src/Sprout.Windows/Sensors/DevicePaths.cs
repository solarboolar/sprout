using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>
/// Finds a process's executable path from its PID alone, for processes that refuse a
/// handle to a normal user (services, antivirus, <c>csrss</c>). Windows answers with a
/// device path such as <c>\Device\HarddiskVolume3\Windows\System32\svchost.exe</c>, which
/// is turned back into <c>C:\Windows\System32\svchost.exe</c> using the drive letter map.
/// Used once per process lifetime, never on every tick.
/// </summary>
internal static unsafe class DevicePaths
{
    private static readonly Lock Gate = new();
    private static KeyValuePair<string, string>[] s_drives = [];
    private static long? s_drivesReadAt;

    public static string? TryGetExecutablePath(int pid)
    {
        var devicePath = TryGetDevicePath(pid);
        return devicePath is null ? null : ToDrivePath(devicePath);
    }

    internal static string? TryGetDevicePath(int pid)
    {
        const int MaxChars = 1024;
        var buffer = stackalloc char[MaxChars];
        var info = new SYSTEM_PROCESS_ID_INFORMATION
        {
            ProcessId = pid,
            ImageName = new UNICODE_STRING { Length = 0, MaximumLength = MaxChars * sizeof(char), Buffer = (nint)buffer },
        };

        var status = NtQuerySystemInformation(
            SystemProcessIdInformation, (nint)(&info), (uint)sizeof(SYSTEM_PROCESS_ID_INFORMATION), out _);
        return status == 0 && info.ImageName.Length > 0
            ? new string(buffer, 0, info.ImageName.Length / sizeof(char))
            : null;
    }

    /// <summary>Returns null when the path isn't on a lettered drive (a network share, say).</summary>
    internal static string? ToDrivePath(string devicePath)
    {
        lock (Gate)
        {
            var path = Translate(devicePath);
            if (path is null && (s_drivesReadAt is not { } readAt || Environment.TickCount64 - readAt > 60_000))
            {
                // A drive may have been plugged in since we last looked; re-read at most once a minute.
                ReadDrives();
                path = Translate(devicePath);
            }

            return path;
        }
    }

    private static string? Translate(string devicePath)
    {
        foreach (var (device, drive) in s_drives)
        {
            if (devicePath.Length > device.Length &&
                devicePath[device.Length] == '\\' &&
                devicePath.StartsWith(device, StringComparison.OrdinalIgnoreCase))
            {
                return string.Concat(drive, devicePath.AsSpan(device.Length));
            }
        }

        return null;
    }

    private static void ReadDrives()
    {
        s_drivesReadAt = Environment.TickCount64;
        var found = new List<KeyValuePair<string, string>>();
        const int MaxChars = 512;
        var buffer = stackalloc char[MaxChars];
        foreach (var root in Environment.GetLogicalDrives())
        {
            var drive = root.TrimEnd('\\'); // "C:"
            var length = QueryDosDevice(drive, buffer, MaxChars);
            if (length > 0)
            {
                // The result is a list of null-terminated strings; the first is the current mapping.
                var device = new string(buffer);
                if (device.Length > 0)
                {
                    found.Add(new(device, drive));
                }
            }
        }

        s_drives = [.. found];
    }
}
