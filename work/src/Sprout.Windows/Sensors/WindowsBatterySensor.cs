using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Time;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>
/// Battery and power state from <c>GetSystemPowerStatus</c>: percent, charging, AC power
/// and whether energy saver is on. Desktops report <see cref="BatteryReading.HasBattery"/>
/// = false. Windows has no public per-app power figure, so nothing per-app comes from here.
/// </summary>
public sealed class WindowsBatterySensor(IClock? clock = null) : IBatterySensor
{
    private const byte BatteryFlagCharging = 8;
    private const byte BatteryFlagNoBattery = 128;
    private const byte Unknown = 255;

    private readonly IClock _clock = clock ?? SystemClock.Instance;

    public BatteryReading Read()
    {
        var now = _clock.Now;
        return GetSystemPowerStatus(out var status) ? FromStatus(now, status) : BatteryReading.None(now);
    }

    internal static BatteryReading FromStatus(DateTimeOffset at, SYSTEM_POWER_STATUS status)
    {
        var energySaver = (status.SystemStatusFlag & 1) != 0;
        var hasBattery = status.BatteryFlag != Unknown && (status.BatteryFlag & BatteryFlagNoBattery) == 0;
        if (!hasBattery)
        {
            // Windows 11 lets desktops turn energy saver on too, so keep that flag.
            return BatteryReading.None(at) with { EnergySaverOn = energySaver };
        }

        double? percent = status.BatteryLifePercent == Unknown ? null : Math.Min((double)status.BatteryLifePercent, 100);
        var onAc = status.ACLineStatus == 1;
        var charging = (status.BatteryFlag & BatteryFlagCharging) != 0;
        return new BatteryReading(at, true, percent, charging, onAc, energySaver);
    }
}
