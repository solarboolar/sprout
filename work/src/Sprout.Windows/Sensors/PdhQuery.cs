using System.Runtime.InteropServices;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>
/// A thin wrapper over one PDH (performance counter) query. Rate counters need two
/// <see cref="Collect"/> calls before they return a value. Nothing here throws: a counter
/// that doesn't exist on this PC simply reads as null. Not thread-safe; callers lock.
/// </summary>
internal sealed unsafe class PdhQuery : IDisposable
{
    private nint _query;
    private nint _arrayBuffer;
    private uint _arrayBufferSize;

    private PdhQuery(nint query) => _query = query;

    public static PdhQuery? TryOpen() =>
        PdhOpenQuery(null, 0, out var query) == 0 && query != 0 ? new PdhQuery(query) : null;

    /// <summary>Returns 0 when the counter isn't available.</summary>
    public nint TryAddCounter(string englishPath)
    {
        if (_query == 0)
        {
            return 0;
        }

        return PdhAddEnglishCounter(_query, englishPath, 0, out var counter) == 0 ? counter : 0;
    }

    public bool Collect()
    {
        if (_query == 0)
        {
            return false;
        }

        var status = PdhCollectQueryData(_query);
        return status is 0 or PDH_NO_DATA;
    }

    public double? ReadDouble(nint counter, bool allowOver100 = false)
    {
        if (_query == 0 || counter == 0)
        {
            return null;
        }

        var format = PDH_FMT_DOUBLE | (allowOver100 ? PDH_FMT_NOCAP100 : 0);
        if (PdhGetFormattedCounterValue(counter, format, out _, out var value) != 0 || value.CStatus > 1)
        {
            return null;
        }

        return double.IsFinite(value.DoubleValue) ? value.DoubleValue : null;
    }

    public delegate void InstanceVisitor(ReadOnlySpan<char> instanceName, double value);

    /// <summary>Visits every instance of a wildcard counter. Returns false when no data is available yet.</summary>
    public bool ReadInstances(nint counter, InstanceVisitor visit)
    {
        if (_query == 0 || counter == 0)
        {
            return false;
        }

        for (var attempt = 0; attempt < 4; attempt++)
        {
            var size = _arrayBufferSize;
            var status = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out var count, _arrayBuffer);
            if (status == PDH_MORE_DATA)
            {
                // Instances come and go between the sizing call and the real one, so leave headroom.
                Grow(size + 4096);
                continue;
            }

            if (status != 0)
            {
                return false;
            }

            var items = (PDH_FMT_COUNTERVALUE_ITEM*)_arrayBuffer;
            for (var i = 0; i < count; i++)
            {
                ref var item = ref items[i];
                if (item.Value.CStatus > 1 || item.Name is null || !double.IsFinite(item.Value.DoubleValue))
                {
                    continue;
                }

                visit(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name), item.Value.DoubleValue);
            }

            return true;
        }

        return false;
    }

    private void Grow(uint size)
    {
        if (_arrayBuffer != 0)
        {
            NativeMemory.Free((void*)_arrayBuffer);
        }

        _arrayBuffer = (nint)NativeMemory.Alloc(size);
        _arrayBufferSize = size;
    }

    public void Dispose()
    {
        if (_query != 0)
        {
            PdhCloseQuery(_query);
            _query = 0;
        }

        if (_arrayBuffer != 0)
        {
            NativeMemory.Free((void*)_arrayBuffer);
            _arrayBuffer = 0;
            _arrayBufferSize = 0;
        }
    }
}
