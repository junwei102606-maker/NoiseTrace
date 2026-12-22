using System.Runtime.InteropServices;
using static NoiseTrace.Hardware.Windows.Interop.NativeMethods;

namespace NoiseTrace.Hardware.Windows.Interop;

/// <summary>
/// One PDH query. Counters are added by their English path, so it works on every display language of Windows.
/// Not thread-safe. Reading reuses one native buffer and does not allocate on the managed heap.
/// </summary>
internal sealed unsafe class PdhQuery : IDisposable
{
    private nint _query;
    private byte* _buffer;
    private uint _capacity;

    /// <exception cref="InvalidOperationException">PDH refused to open a query.</exception>
    public PdhQuery()
    {
        var status = PdhOpenQuery(null, 0, out _query);
        if (status != 0) throw new InvalidOperationException($"PdhOpenQuery failed (0x{status:X8}).");
    }

    /// <summary>Adds a counter by English path (wildcard instances allowed). Returns 0 or a PDH status code.</summary>
    public uint Add(string englishPath, out nint counter) => PdhAddEnglishCounter(_query, englishPath, 0, out counter);

    /// <summary>Samples all counters. Returns 0 or a PDH status code.</summary>
    public uint Collect() => PdhCollectQueryData(_query);

    /// <summary>Formatted value of a single-instance counter, NaN when PDH has no valid value.</summary>
    public static double Read(nint counter)
    {
        if (counter == 0) return double.NaN;
        var status = PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, out _, out var value);
        return status == 0 && IsValid(value.CStatus) ? value.DoubleValue : double.NaN;
    }

    /// <summary>
    /// Formatted values of all current instances of a wildcard counter. The span and the instance names it points
    /// to are valid only until the next call on this query.
    /// </summary>
    public ReadOnlySpan<PDH_FMT_COUNTERVALUE_ITEM> ReadAll(nint counter)
    {
        if (counter == 0) return default;
        // The instance set can grow between the sizing call and the read (a process starts), hence the retries.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var size = _capacity;
            var status = PdhGetFormattedCounterArray(
                counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out var count, (PDH_FMT_COUNTERVALUE_ITEM*)_buffer);
            if (status == 0) return new ReadOnlySpan<PDH_FMT_COUNTERVALUE_ITEM>(_buffer, (int)count);
            if (status != PDH_MORE_DATA) return default;

            var wanted = size + size / 4 + 1024;
            NativeMemory.Free(_buffer);
            _buffer = null;
            _capacity = 0;
            _buffer = (byte*)NativeMemory.Alloc(wanted);
            _capacity = wanted;
        }
        return default;
    }

    /// <summary>Value of an item, NaN when PDH marked it invalid (for example the first sample of a rate counter).</summary>
    public static double ValueOf(in PDH_FMT_COUNTERVALUE_ITEM item) =>
        IsValid(item.Value.CStatus) ? item.Value.DoubleValue : double.NaN;

    public static ReadOnlySpan<char> NameOf(in PDH_FMT_COUNTERVALUE_ITEM item) =>
        MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name);

    public void Dispose()
    {
        if (_query != 0) _ = PdhCloseQuery(_query);
        _query = 0;
        NativeMemory.Free(_buffer);
        _buffer = null;
        _capacity = 0;
    }

    private static bool IsValid(uint status) => status is PDH_CSTATUS_VALID_DATA or PDH_CSTATUS_NEW_DATA;
}
