using Sprout.Core.Moods;

namespace Sprout.Core.Settings;

/// <summary>
/// The handful of limits the settings window offers under "Advanced", out of everything in
/// <see cref="Thresholds"/>: one "when does this mood start" number per signal, plus how
/// long memory and processor trouble must last. The matching "when is it over" values move
/// along by themselves, so a mood can always recover and never flickers on its own limit.
/// </summary>
/// <param name="MemoryFreePercent">Wilted: free memory stays below this percentage.</param>
/// <param name="MemoryMinutes">Wilted: for this many minutes.</param>
/// <param name="CpuPercent">Scorched: processor use stays above this percentage.</param>
/// <param name="CpuMinutes">Scorched: for this many minutes.</param>
/// <param name="BatteryPercent">Drowsy: the battery is below this percentage and not charging.</param>
/// <param name="DiskFreePercent">Root-bound: less than this percentage of the system drive is free.</param>
/// <param name="DiskFreeGigabytes">Root-bound: or less than this many gigabytes are free.</param>
public sealed record SimpleLimits(
    double MemoryFreePercent,
    double MemoryMinutes,
    double CpuPercent,
    double CpuMinutes,
    double BatteryPercent,
    double DiskFreePercent,
    double DiskFreeGigabytes)
{
    private const double Gigabyte = 1024d * 1024 * 1024;

    /// <summary>The smallest and largest value each limit may have.</summary>
    public static readonly (double Min, double Max) MemoryFreePercentRange = (1, 50);
    public static readonly (double Min, double Max) MemoryMinutesRange = (0.5, 60);
    public static readonly (double Min, double Max) CpuPercentRange = (30, 99);
    public static readonly (double Min, double Max) CpuMinutesRange = (0.5, 60);
    public static readonly (double Min, double Max) BatteryPercentRange = (5, 80);
    public static readonly (double Min, double Max) DiskFreePercentRange = (0, 50);
    public static readonly (double Min, double Max) DiskFreeGigabytesRange = (1, 500);

    /// <summary>Sprout's own starting values.</summary>
    public static SimpleLimits Defaults { get; } = From(new Thresholds());

    public static SimpleLimits From(Thresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        return new SimpleLimits(
            thresholds.WiltedAvailablePercentBelow,
            thresholds.WiltedSustain.TotalMinutes,
            thresholds.ScorchedCpuPercentAbove,
            thresholds.ScorchedCpuSustain.TotalMinutes,
            thresholds.DrowsyBatteryPercentBelow,
            thresholds.RootBoundFreePercentBelow,
            thresholds.RootBoundFreeBytesBelow / Gigabyte);
    }

    /// <summary>The same limits with every value brought inside its range.</summary>
    public SimpleLimits Clamped() => new(
        Clamp(MemoryFreePercent, MemoryFreePercentRange),
        Clamp(MemoryMinutes, MemoryMinutesRange),
        Clamp(CpuPercent, CpuPercentRange),
        Clamp(CpuMinutes, CpuMinutesRange),
        Clamp(BatteryPercent, BatteryPercentRange),
        Clamp(DiskFreePercent, DiskFreePercentRange),
        Clamp(DiskFreeGigabytes, DiskFreeGigabytesRange));

    /// <summary>
    /// <paramref name="thresholds"/> with these limits written in (clamped first). Each
    /// recovery value keeps the distance it had from its limit; when that distance was
    /// missing or the wrong way round, Sprout's own is used. Everything this record doesn't
    /// cover is left as it was.
    /// </summary>
    public Thresholds ApplyTo(Thresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        var limits = Clamped();
        var standard = new Thresholds();

        var memoryMargin = Margin(
            thresholds.WiltedRecoverAvailablePercentAbove - thresholds.WiltedAvailablePercentBelow,
            standard.WiltedRecoverAvailablePercentAbove - standard.WiltedAvailablePercentBelow);
        var cpuMargin = Margin(
            thresholds.ScorchedCpuPercentAbove - thresholds.ScorchedRecoverCpuPercentBelow,
            standard.ScorchedCpuPercentAbove - standard.ScorchedRecoverCpuPercentBelow);
        var batteryMargin = Margin(
            thresholds.DrowsyRecoverBatteryPercentAbove - thresholds.DrowsyBatteryPercentBelow,
            standard.DrowsyRecoverBatteryPercentAbove - standard.DrowsyBatteryPercentBelow);
        var diskPercentMargin = Margin(
            thresholds.RootBoundRecoverFreePercentAbove - thresholds.RootBoundFreePercentBelow,
            standard.RootBoundRecoverFreePercentAbove - standard.RootBoundFreePercentBelow);
        var diskBytesMargin = Margin(
            thresholds.RootBoundRecoverFreeBytesAbove - thresholds.RootBoundFreeBytesBelow,
            standard.RootBoundRecoverFreeBytesAbove - standard.RootBoundFreeBytesBelow);

        var diskBytes = (long)Math.Round(limits.DiskFreeGigabytes * Gigabyte);
        return thresholds with
        {
            WiltedAvailablePercentBelow = limits.MemoryFreePercent,
            WiltedRecoverAvailablePercentAbove = Math.Min(95, limits.MemoryFreePercent + memoryMargin),
            WiltedSustain = TimeSpan.FromMinutes(limits.MemoryMinutes),

            ScorchedCpuPercentAbove = limits.CpuPercent,
            ScorchedRecoverCpuPercentBelow = Math.Max(5, limits.CpuPercent - cpuMargin),
            ScorchedCpuSustain = TimeSpan.FromMinutes(limits.CpuMinutes),

            DrowsyBatteryPercentBelow = limits.BatteryPercent,
            DrowsyRecoverBatteryPercentAbove = Math.Min(95, limits.BatteryPercent + batteryMargin),

            RootBoundFreePercentBelow = limits.DiskFreePercent,
            RootBoundRecoverFreePercentAbove = Math.Min(95, limits.DiskFreePercent + diskPercentMargin),
            RootBoundFreeBytesBelow = diskBytes,
            RootBoundRecoverFreeBytesAbove = diskBytes + (long)diskBytesMargin,
        };
    }

    private static double Clamp(double value, (double Min, double Max) range) =>
        double.IsNaN(value) ? range.Min : Math.Clamp(value, range.Min, range.Max);

    private static double Margin(double current, double standard) => current > 0 ? current : standard;
}
