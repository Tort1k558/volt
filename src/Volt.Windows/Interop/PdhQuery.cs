using System.Runtime.InteropServices;

namespace Volt.Windows.Interop;

/// <summary>
/// Thin wrapper over a PDH query. Counter paths are always English, so it works on any Windows language.
/// </summary>
internal sealed class PdhQuery : IDisposable
{
    private IntPtr _query;

    public PdhQuery()
    {
        if (Native.PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) _query = IntPtr.Zero;
    }

    public bool IsOpen => _query != IntPtr.Zero;

    /// <summary>Returns a counter handle, or zero when the counter does not exist on this machine.</summary>
    public IntPtr Add(string englishPath)
    {
        if (!IsOpen) return IntPtr.Zero;
        return Native.PdhAddEnglishCounterW(_query, englishPath, IntPtr.Zero, out var counter) == 0 ? counter : IntPtr.Zero;
    }

    public bool Collect() => IsOpen && Native.PdhCollectQueryData(_query) == 0;

    /// <summary>Reads one value; null when the counter has no valid data yet (rate counters need two collections).</summary>
    public static double? Read(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return null;
        uint rc = Native.PdhGetFormattedCounterValue(counter, Native.PDH_FMT_DOUBLE | Native.PDH_FMT_NOCAP100, IntPtr.Zero, out var value);
        if (rc != 0 || value.CStatus > 1 || !double.IsFinite(value.DoubleValue)) return null;
        return value.DoubleValue;
    }

    /// <summary>Reads every instance of a wildcard counter as (instance name, value).</summary>
    public static List<(string Instance, double Value)> ReadArray(IntPtr counter)
    {
        var result = new List<(string, double)>();
        if (counter == IntPtr.Zero) return result;
        uint size = 0;
        uint rc = Native.PdhGetFormattedCounterArrayW(counter, Native.PDH_FMT_DOUBLE | Native.PDH_FMT_NOCAP100, ref size, out _, IntPtr.Zero);
        if (rc != Native.PDH_MORE_DATA || size == 0) return result;

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            rc = Native.PdhGetFormattedCounterArrayW(counter, Native.PDH_FMT_DOUBLE | Native.PDH_FMT_NOCAP100, ref size, out uint count, buffer);
            if (rc != 0) return result;
            int itemSize = Marshal.SizeOf<Native.PDH_FMT_COUNTERVALUE_ITEM>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<Native.PDH_FMT_COUNTERVALUE_ITEM>(buffer + i * itemSize);
                if (item.Value.CStatus > 1 || !double.IsFinite(item.Value.DoubleValue)) continue;
                string name = Marshal.PtrToStringUni(item.Name) ?? "";
                result.Add((name, item.Value.DoubleValue));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return result;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) Native.PdhCloseQuery(_query);
        _query = IntPtr.Zero;
    }
}
