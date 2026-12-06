using System.Runtime.InteropServices;
using Sprout.Core.Sensors;
using Sprout.Core.Signals;
using Sprout.Core.Time;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>
/// Whole-machine memory. Physical totals come from <c>GlobalMemoryStatusEx</c>, commit
/// charge and limit from <c>GetPerformanceInfo</c> (the same numbers Task Manager shows as
/// "Committed"), and hard faults from the <c>\Memory\Pages Input/sec</c> counter.
/// The first read reports 0 hard faults because a rate needs two samples.
/// </summary>
public sealed class WindowsMemorySensor : IMemorySensor, IDisposable
{
    private static readonly long MinRateInterval = TimeSpan.FromMilliseconds(500).Ticks;

    private readonly IClock _clock;
    private readonly Lock _gate = new();
    private readonly PdhQuery? _query;
    private readonly nint _pagesInput;
    private long _lastCollectTicks;
    private double _lastFaults;
    private MemoryReading? _last;

    public WindowsMemorySensor(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
        _query = PdhQuery.TryOpen();
        _pagesInput = _query?.TryAddCounter(@"\Memory\Pages Input/sec") ?? 0;
        _query?.Collect();
        _lastCollectTicks = Environment.TickCount64 * TimeSpan.TicksPerMillisecond;
    }

    /// <summary>False when the hard-fault counter isn't available on this PC.</summary>
    public bool HardFaultsAvailable => _pagesInput != 0;

    public MemoryReading Read()
    {
        lock (_gate)
        {
            var now = _clock.Now;
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref status))
            {
                // Never throw on a missing signal: repeat the last good reading if there is one.
                return _last is null ? new MemoryReading(now, 0, 0, 0, 0, 0) : _last with { At = now };
            }

            var total = (long)status.ullTotalPhys;
            var available = (long)status.ullAvailPhys;

            long commitLimit;
            long committed;
            var info = new PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>() };
            if (GetPerformanceInfo(ref info, info.cb) && info.PageSize > 0)
            {
                commitLimit = (long)((ulong)info.CommitLimit * info.PageSize);
                committed = (long)((ulong)info.CommitTotal * info.PageSize);
            }
            else
            {
                commitLimit = (long)status.ullTotalPageFile;
                committed = (long)(status.ullTotalPageFile - Math.Min(status.ullTotalPageFile, status.ullAvailPageFile));
            }

            _last = new MemoryReading(now, total, available, commitLimit, committed, ReadHardFaults());
            return _last;
        }
    }

    private double ReadHardFaults()
    {
        if (_query is null || _pagesInput == 0)
        {
            return 0;
        }

        // Two reads in quick succession would turn a rate into noise; reuse the last value.
        var ticks = Environment.TickCount64 * TimeSpan.TicksPerMillisecond;
        if (ticks - _lastCollectTicks < MinRateInterval)
        {
            return _lastFaults;
        }

        _lastCollectTicks = ticks;
        if (_query.Collect() && _query.ReadDouble(_pagesInput, allowOver100: true) is { } value && value >= 0)
        {
            _lastFaults = value;
        }

        return _lastFaults;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _query?.Dispose();
        }
    }
}
