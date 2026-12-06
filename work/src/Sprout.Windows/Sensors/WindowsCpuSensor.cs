using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Time;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>
/// Whole-machine CPU. Usage is the busy share of all cores between two reads, from
/// <c>GetSystemTimes</c>. Processor performance comes from
/// <c>\Processor Information(_Total)\% Processor Performance</c>: Windows has no
/// temperature API for normal users, so "busy while performance drops" is the heat proxy.
/// The first read reports 0% and a null performance value.
/// </summary>
/// <remarks>
/// This is time-based usage ("% Processor Time"). Task Manager on Windows 11 shows
/// "% Processor Utility", which also scales with clock speed, so it can read a little
/// higher than this while turbo is active.
/// </remarks>
public sealed class WindowsCpuSensor : ICpuSensor, IDisposable
{
    private readonly IClock _clock;
    private readonly Lock _gate = new();
    private readonly PdhQuery? _query;
    private readonly nint _performance;
    private bool _hasPrevious;
    private ulong _previousIdle;
    private ulong _previousTotal;
    private double _lastPercent;
    private double? _lastPerformance;
    private long _lastCollectMs;

    public WindowsCpuSensor(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
        _query = PdhQuery.TryOpen();
        _performance = _query?.TryAddCounter(@"\Processor Information(_Total)\% Processor Performance") ?? 0;
        _query?.Collect();
        _lastCollectMs = Environment.TickCount64;
    }

    /// <summary>False when the performance counter isn't available (some virtual machines).</summary>
    public bool PerformanceAvailable => _performance != 0;

    public CpuReading Read()
    {
        lock (_gate)
        {
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                var total = kernel + user; // kernel time already includes idle time
                if (_hasPrevious && total > _previousTotal)
                {
                    var totalDelta = (double)(total - _previousTotal);
                    var idleDelta = (double)(idle - Math.Min(idle, _previousIdle));
                    _lastPercent = Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
                }

                if (!_hasPrevious || total > _previousTotal)
                {
                    _previousIdle = idle;
                    _previousTotal = total;
                    _hasPrevious = true;
                }
            }

            return new CpuReading(_clock.Now, _lastPercent, ReadPerformance());
        }
    }

    private double? ReadPerformance()
    {
        if (_query is null || _performance == 0)
        {
            return null;
        }

        var nowMs = Environment.TickCount64;
        if (nowMs - _lastCollectMs < 500)
        {
            return _lastPerformance;
        }

        _lastCollectMs = nowMs;
        if (_query.Collect() && _query.ReadDouble(_performance, allowOver100: true) is { } value && value is > 0 and < 1000)
        {
            _lastPerformance = value;
        }

        return _lastPerformance;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _query?.Dispose();
        }
    }
}
