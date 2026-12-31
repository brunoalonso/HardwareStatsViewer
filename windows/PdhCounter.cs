using System.Runtime.InteropServices;

namespace HardwareStatsViewer;

/// <summary>
/// A performance counter of Windows with a value for each of its instances. Not every PC has
/// every counter, so no values is a normal result.
/// </summary>
sealed class PdhCounter : IDisposable
{
    const uint AsDouble = 0x200, MoreData = 0x800007D2;
    const int ItemSize = 24, StatusOffset = 8, ValueOffset = 16; // PDH_FMT_COUNTERVALUE_ITEM on 64-bit Windows

    readonly nint query, counter;
    readonly List<(string Instance, double Value)> values = [];
    nint buffer;
    uint size;

    public PdhCounter(string path)
    {
        if (PdhOpenQuery(null, 0, out query) != 0)
            query = 0;
        else if (PdhAddEnglishCounter(query, path, 0, out counter) != 0)
            counter = 0;
    }

    /// <summary>Starts measuring from now, for counters that compare with the previous reading.</summary>
    public void Skip()
    {
        if (counter != 0)
            PdhCollectQueryData(query);
    }

    /// <summary>The current values. The list is used again for the next reading.</summary>
    public List<(string Instance, double Value)> Read()
    {
        values.Clear();
        if (counter == 0 || PdhCollectQueryData(query) != 0)
            return values;

        uint needed = size;
        uint status = PdhGetFormattedCounterArray(counter, AsDouble, ref needed, out uint count, buffer);
        if (status == MoreData)
        {
            size = needed * 2;
            buffer = Marshal.ReAllocHGlobal(buffer, (nint)size);
            needed = size;
            status = PdhGetFormattedCounterArray(counter, AsDouble, ref needed, out count, buffer);
        }
        if (status != 0)
            return values;

        for (int i = 0; i < count; i++)
        {
            nint item = buffer + i * ItemSize;
            if (Marshal.ReadInt32(item, StatusOffset) is 0 or 1) // valid or new data
                values.Add((Marshal.PtrToStringUni(Marshal.ReadIntPtr(item))!,
                    BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, ValueOffset))));
        }
        return values;
    }

    public void Dispose()
    {
        if (query != 0)
            PdhCloseQuery(query);
        Marshal.FreeHGlobal(buffer);
        buffer = 0;
    }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
    static extern uint PdhOpenQuery(string? source, nint user, out nint query);

    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    static extern uint PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);

    [DllImport("pdh.dll")]
    static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, nint buffer);

    [DllImport("pdh.dll")]
    static extern uint PdhCloseQuery(nint query);
}
