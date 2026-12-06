using System.Runtime.InteropServices;
using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Time;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>Size of the Recycle Bin on one drive. Sizes only: no file is opened or read.</summary>
public sealed record RecycleBinReading(DateTimeOffset At, string DriveRoot, long Bytes, long Items);

/// <summary>
/// Free space on the system drive (<c>DriveInfo</c>), plus the Recycle Bin size
/// (<c>SHQueryRecycleBin</c>) for the "empty the Recycle Bin" fix.
/// </summary>
public sealed class WindowsDiskSensor(IClock? clock = null) : IDiskSensor
{
    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private DiskReading? _last;

    /// <summary>For example <c>C:\</c>.</summary>
    public static string SystemDriveRoot { get; } = FindSystemDriveRoot();

    public DiskReading ReadSystemDrive()
    {
        var now = _clock.Now;
        try
        {
            var drive = new DriveInfo(SystemDriveRoot);

            // AvailableFreeSpace is what this user can actually use (it respects quotas),
            // which is also what File Explorer shows.
            _last = new DiskReading(now, SystemDriveRoot, drive.TotalSize, drive.AvailableFreeSpace);
            return _last;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Never throw on a missing signal. TotalBytes = 0 means "unknown".
            return _last is null ? new DiskReading(now, SystemDriveRoot, 0, 0) : _last with { At = now };
        }
    }

    /// <summary>
    /// Recycle Bin size on the system drive, or null when Windows can't say. This can be
    /// slow with a very full bin: call it at most once a minute, off the 5-second path.
    /// </summary>
    public RecycleBinReading? ReadRecycleBin()
    {
        var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(SystemDriveRoot, ref info) == 0
            ? new RecycleBinReading(_clock.Now, SystemDriveRoot, Math.Max(0, info.i64Size), Math.Max(0, info.i64NumItems))
            : null;
    }

    private static string FindSystemDriveRoot()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var root = string.IsNullOrEmpty(system) ? null : Path.GetPathRoot(system);
        return string.IsNullOrEmpty(root) ? @"C:\" : root;
    }
}
