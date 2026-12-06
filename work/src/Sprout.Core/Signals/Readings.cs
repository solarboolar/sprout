using Sprout.Core.Apps;

namespace Sprout.Core.Signals;

/// <summary>Whole-machine memory state.</summary>
/// <param name="CommitLimitBytes">Physical memory plus page file: the most memory Windows can promise.</param>
/// <param name="HardFaultsPerSecond">Pages read from disk per second. Sustained high values mean real memory pressure.</param>
public sealed record MemoryReading(
    DateTimeOffset At,
    long TotalPhysicalBytes,
    long AvailablePhysicalBytes,
    long CommitLimitBytes,
    long CommittedBytes,
    double HardFaultsPerSecond)
{
    public double AvailablePercent =>
        TotalPhysicalBytes > 0 ? 100.0 * AvailablePhysicalBytes / TotalPhysicalBytes : 0;

    public double CommitPercent =>
        CommitLimitBytes > 0 ? 100.0 * CommittedBytes / CommitLimitBytes : 0;
}

/// <summary>Whole-machine CPU state.</summary>
/// <param name="TotalPercent">0–100 across all cores.</param>
/// <param name="ProcessorPerformancePercent">
/// Current performance relative to nominal frequency (can exceed 100 with turbo).
/// A drop while busy suggests thermal throttling. Null when unavailable.
/// </param>
public sealed record CpuReading(DateTimeOffset At, double TotalPercent, double? ProcessorPerformancePercent);

/// <summary>Battery and power state. Desktops report <see cref="HasBattery"/> = false.</summary>
public sealed record BatteryReading(
    DateTimeOffset At,
    bool HasBattery,
    double? ChargePercent,
    bool IsCharging,
    bool OnAcPower,
    bool EnergySaverOn)
{
    public static BatteryReading None(DateTimeOffset at) => new(at, false, null, false, true, false);
}

/// <summary>Free space on one drive (normally the system drive).</summary>
public sealed record DiskReading(DateTimeOffset At, string DriveRoot, long TotalBytes, long FreeBytes)
{
    public double FreePercent => TotalBytes > 0 ? 100.0 * FreeBytes / TotalBytes : 0;
}

/// <summary>Whether now is a bad moment to interrupt the user.</summary>
public sealed record QuietState(
    DateTimeOffset At,
    bool CameraInUse,
    bool MicrophoneInUse,
    bool FullScreenApp,
    bool PresentationMode,
    bool DoNotDisturb)
{
    public bool IsQuiet => CameraInUse || MicrophoneInUse || FullScreenApp || PresentationMode || DoNotDisturb;

    public static QuietState Calm(DateTimeOffset at) => new(at, false, false, false, false, false);
}

/// <summary>One app's usage, summed over all its processes.</summary>
/// <param name="CpuPercent">Share of total machine CPU, 0–100 across all cores.</param>
/// <param name="GpuPercent">Highest GPU engine utilisation, 0–100. Null when not sampled this tick.</param>
/// <param name="IsPackaged">True for Store/MSIX apps (they relaunch through their AUMID).</param>
public sealed record AppUsage(
    AppId App,
    string DisplayName,
    int ProcessCount,
    long PrivateBytes,
    long WorkingSetBytes,
    double CpuPercent,
    double? GpuPercent,
    bool IsPackaged = false);

/// <summary>A TCP/UDP port something is listening on, with the owning process.</summary>
public sealed record ListeningPort(
    string Protocol,
    string LocalAddress,
    int Port,
    int ProcessId,
    AppId? App,
    string? DisplayName);

/// <summary>Everything the mood engine needs for one tick (sampled every ~5 s).</summary>
public sealed record SystemSnapshot(
    DateTimeOffset At,
    MemoryReading Memory,
    CpuReading Cpu,
    BatteryReading Battery,
    DiskReading SystemDisk,
    QuietState Quiet,
    IReadOnlyList<AppUsage> Apps);
