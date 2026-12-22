using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace NoiseTrace.Storage.Recording;

/// <summary>
/// Bounded hand-over buffer for fixed-width records between appending threads and the writer thread.
/// <para>Producers encode straight into a pre-allocated "front" array while holding <see cref="Gate"/>; the
/// writer swaps front and back under the same lock and then works on the back array alone. The lock is therefore
/// only ever held for a bounded copy of one record or for the swap: never during I/O, allocation or waiting.
/// When the front array is full the record is refused and counted.</para>
/// </summary>
internal sealed class RecordQueue
{
    private byte[] _front;
    private byte[] _back;
    private int _used;
    private long _dropped;

    public RecordQueue(int recordSize, int capacityRecords)
    {
        RecordSize = recordSize;
        var bytes = checked(recordSize * Math.Max(capacityRecords, 1));
        _front = new byte[bytes];
        _back = new byte[bytes];
    }

    public Lock Gate { get; } = new();

    public int RecordSize { get; }

    public long Dropped => Volatile.Read(ref _dropped);

    public double Fill => Volatile.Read(ref _used) / (double)_front.Length;

    /// <summary>
    /// Caller must hold <see cref="Gate"/>. Returns the slot for one record, or an empty span when the queue is
    /// full (the loss is counted). <paramref name="wake"/> tells the caller to nudge the writer after unlocking.
    /// </summary>
    public Span<byte> ReserveLocked(out bool wake)
    {
        var used = _used;
        if (used + RecordSize > _front.Length)
        {
            Interlocked.Increment(ref _dropped);
            wake = true;
            return default;
        }
        var half = _front.Length / 2;
        wake = used < half && used + RecordSize >= half;
        _used = used + RecordSize;
        return _front.AsSpan(used, RecordSize);
    }

    /// <summary>Counts records refused for a reason other than a full queue (writer failed, malformed input).</summary>
    public void CountDropped(long records) => Interlocked.Add(ref _dropped, records);

    /// <summary>Writer thread only: takes everything queued so far. The span stays valid until the next call.</summary>
    public Span<byte> Swap()
    {
        lock (Gate)
        {
            var used = _used;
            if (used == 0) return default;
            (_front, _back) = (_back, _front);
            _used = 0;
            return _back.AsSpan(0, used);
        }
    }
}

/// <summary>
/// Bounded hand-over buffer for envelope values. Each append is stored as a segment
/// <c>[start time f64][count i32][count x broadband f32][count x high-band f32]</c> (native byte order, memory only).
/// A block that does not fit entirely is cut; the values that did not fit are counted as lost.
/// </summary>
internal sealed class EnvelopeQueue
{
    public const int SegmentHeaderSize = 12;
    private const int BytesPerValue = 8;

    private readonly Lock _gate = new();
    private byte[] _front;
    private byte[] _back;
    private int _used;
    private long _dropped;

    public EnvelopeQueue(int capacityValues)
    {
        var bytes = checked(Math.Max(capacityValues, 64) * BytesPerValue + 64 * SegmentHeaderSize);
        _front = new byte[bytes];
        _back = new byte[bytes];
    }

    public long Dropped => Volatile.Read(ref _dropped);

    public double Fill => Volatile.Read(ref _used) / (double)_front.Length;

    public void CountDropped(long values) => Interlocked.Add(ref _dropped, values);

    /// <summary>Returns true when the writer should be woken (half full or something was refused).</summary>
    public bool Append(double startTime, ReadOnlySpan<float> broadband, ReadOnlySpan<float> highBand)
    {
        var count = broadband.Length;
        lock (_gate)
        {
            var used = _used;
            var room = Math.Max(0, (_front.Length - used - SegmentHeaderSize) / BytesPerValue);
            var take = Math.Min(count, room);
            if (take > 0)
            {
                var segment = _front.AsSpan(used, SegmentHeaderSize + take * BytesPerValue);
                BinaryPrimitives.WriteDoubleLittleEndian(segment, startTime);
                BinaryPrimitives.WriteInt32LittleEndian(segment[8..], take);
                MemoryMarshal.AsBytes(broadband[..take]).CopyTo(segment[SegmentHeaderSize..]);
                MemoryMarshal.AsBytes(highBand[..take]).CopyTo(segment[(SegmentHeaderSize + take * 4)..]);
                _used = used + segment.Length;
            }
            if (take < count) Interlocked.Add(ref _dropped, count - take);
            var half = _front.Length / 2;
            return take < count || (used < half && _used >= half);
        }
    }

    /// <summary>Writer thread only: takes all queued segments. The span stays valid until the next call.</summary>
    public ReadOnlySpan<byte> Swap()
    {
        lock (_gate)
        {
            var used = _used;
            if (used == 0) return default;
            (_front, _back) = (_back, _front);
            _used = 0;
            return _back.AsSpan(0, used);
        }
    }
}

/// <summary>
/// Bounded hand-over buffer for audio samples. Once it overflows it stays "overflowed" until the writer has
/// taken its content, so that the samples it holds are followed by exactly one gap of known length; the writer
/// then pads the WAV with that much silence to keep the file aligned with the session clock.
/// Intended silence is kept as a length and a place, so it needs no room.
/// </summary>
internal sealed class AudioQueue
{
    private readonly Lock _gate = new();
    private float[] _front;
    private float[] _back;
    private List<(int At, long Count)> _frontSilence = [];
    private List<(int At, long Count)> _backSilence = [];
    private int _used;
    private long _gap;
    private long _dropped;

    public AudioQueue(int capacitySamples)
    {
        _front = new float[Math.Max(capacitySamples, 4096)];
        _back = new float[_front.Length];
    }

    public long Dropped => Volatile.Read(ref _dropped);

    public double Fill => Volatile.Read(ref _used) / (double)_front.Length;

    public void CountDropped(long samples) => Interlocked.Add(ref _dropped, samples);

    /// <summary>Returns true when the writer should be woken.</summary>
    public bool Append(ReadOnlySpan<float> samples)
    {
        lock (_gate)
        {
            var used = _used;
            var take = _gap > 0 ? 0 : Math.Min(samples.Length, _front.Length - used);
            if (take > 0)
            {
                samples[..take].CopyTo(_front.AsSpan(used));
                _used = used + take;
            }
            var lost = samples.Length - take;
            if (lost > 0)
            {
                _gap += lost;
                Interlocked.Add(ref _dropped, lost);
                return true;
            }
            var half = _front.Length / 2;
            return used < half && _used >= half;
        }
    }

    public void AppendSilence(long samples)
    {
        lock (_gate)
        {
            if (_gap > 0) _gap += samples; // behind the gap already, which is silent as well
            else if (_frontSilence is [.., var last] && last.At == _used) _frontSilence[^1] = (last.At, last.Count + samples);
            else _frontSilence.Add((_used, samples));
        }
    }

    /// <summary>
    /// Writer thread only: takes the queued samples, the silences to insert before the given positions in them (in order)
    /// and the length of the gap that follows them. Span and list stay valid until the next call.
    /// </summary>
    public ReadOnlySpan<float> Swap(out IReadOnlyList<(int At, long Count)> silences, out long gapSamples)
    {
        lock (_gate)
        {
            var used = _used;
            gapSamples = _gap;
            _gap = 0;
            _used = 0;
            (_front, _back) = (_back, _front);
            (_frontSilence, _backSilence) = (_backSilence, _frontSilence);
            _frontSilence.Clear();
            silences = _backSilence;
            return _back.AsSpan(0, used);
        }
    }
}
