using System.Numerics;
using System.Runtime.InteropServices;

namespace NoiseTrace.Audio;

/// <summary>
/// Bounded single-producer/single-consumer ring of float samples, used to hand audio from a capture thread to an
/// analysis thread without locks.
/// <para>
/// Threading contract: exactly one thread calls the producer members (<see cref="Write"/>) and exactly one thread
/// calls the consumer members (<see cref="Read"/>, <see cref="Skip"/>, <see cref="Clear"/>,
/// <see cref="WaitForData"/>, <see cref="TakeDroppedSamples"/>). The two may be different threads. The counters
/// (<see cref="Available"/>, <see cref="DroppedSamples"/> ...) may be read from any thread.
/// </para>
/// <para>
/// <see cref="Write"/> is wait-free: it never blocks, never allocates and never waits for the consumer. When the
/// ring is full the samples that do not fit are dropped and counted; data is never overwritten or stretched.
/// </para>
/// </summary>
public sealed class AudioRingBuffer : IDisposable
{
    /// <summary>Largest capacity that can be requested (2^30 samples, 4 GiB of floats).</summary>
    public const int MaxCapacity = 1 << 30;

    private readonly float[] _buffer;
    private readonly int _mask;
    private readonly ReaderSignal? _signal;
    private PaddedPositions _pos;
    private long _droppedSeenByReader;
    private int _wakeRequested;

    /// <summary>Creates a ring that can hold at least <paramref name="minimumCapacity"/> samples.</summary>
    /// <param name="minimumCapacity">Requested capacity in samples; rounded up to the next power of two.</param>
    /// <param name="signalReader">
    /// When true the ring owns a wake-up event so that the consumer can park in <see cref="WaitForData"/> instead
    /// of polling. The producer only touches the event while the consumer is actually parked.
    /// </param>
    public AudioRingBuffer(int minimumCapacity, bool signalReader = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minimumCapacity, MaxCapacity);
        var capacity = (int)BitOperations.RoundUpToPowerOf2((uint)minimumCapacity);
        _buffer = new float[capacity];
        _mask = capacity - 1;
        _signal = signalReader ? new ReaderSignal() : null;
    }

    /// <summary>Capacity in samples (a power of two).</summary>
    public int Capacity => _buffer.Length;

    /// <summary>
    /// Samples currently stored and readable. Exact for the consumer thread (it can only grow under it) and a
    /// conservative snapshot for any other thread.
    /// </summary>
    public int Available
    {
        get
        {
            // Tail first: a concurrent write between the two reads can then only make the result too large,
            // never negative; the clamp keeps observers on a third thread inside the valid range.
            var tail = Volatile.Read(ref _pos.Tail);
            var head = Volatile.Read(ref _pos.Head);
            return (int)Math.Clamp(head - tail, 0, _buffer.Length);
        }
    }

    /// <summary>Samples that can currently be written without loss.</summary>
    public int FreeSpace => Capacity - Available;

    /// <summary>Total samples accepted since construction (or the last <see cref="Reset"/>).</summary>
    public long TotalWritten => Volatile.Read(ref _pos.Head);

    /// <summary>Total samples consumed (read, skipped or cleared).</summary>
    public long TotalRead => Volatile.Read(ref _pos.Tail);

    /// <summary>Total samples rejected because the ring was full.</summary>
    public long DroppedSamples => Volatile.Read(ref _pos.Dropped);

    /// <summary>Number of <see cref="Write"/> calls that lost at least one sample.</summary>
    public long OverflowCount => Volatile.Read(ref _pos.Overflows);

    /// <summary>
    /// Producer side. Copies as many samples as fit and returns that number. Samples that do not fit are dropped
    /// (the tail of <paramref name="samples"/>) and added to <see cref="DroppedSamples"/>.
    /// </summary>
    public int Write(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty) return 0;
        var head = _pos.Head; // only this thread writes Head
        var free = _buffer.Length - (int)(head - Volatile.Read(ref _pos.Tail));
        var count = Math.Min(free, samples.Length);
        if (count > 0)
        {
            var offset = (int)(head & _mask);
            var first = Math.Min(count, _buffer.Length - offset);
            samples[..first].CopyTo(_buffer.AsSpan(offset, first));
            if (first < count) samples[first..count].CopyTo(_buffer);
            Volatile.Write(ref _pos.Head, head + count);
        }

        if (count < samples.Length)
        {
            Volatile.Write(ref _pos.Dropped, _pos.Dropped + (samples.Length - count));
            Volatile.Write(ref _pos.Overflows, _pos.Overflows + 1);
        }

        if (count > 0) _signal?.NotifyDataPublished();
        return count;
    }

    /// <summary>Consumer side. Copies up to <paramref name="destination"/>.Length samples; returns 0 when empty.</summary>
    public int Read(Span<float> destination)
    {
        var count = Peek(destination);
        if (count > 0) Volatile.Write(ref _pos.Tail, _pos.Tail + count);
        return count;
    }

    /// <summary>
    /// Consumer side. Like <see cref="Read"/> but leaves the samples in the ring, which allows overlapping analysis
    /// windows: peek a whole window, then <see cref="Skip"/> one hop.
    /// </summary>
    public int Peek(Span<float> destination)
    {
        if (destination.IsEmpty) return 0;
        var tail = _pos.Tail; // only this thread writes Tail
        var available = (int)(Volatile.Read(ref _pos.Head) - tail);
        var count = Math.Min(available, destination.Length);
        if (count <= 0) return 0;
        var offset = (int)(tail & _mask);
        var first = Math.Min(count, _buffer.Length - offset);
        _buffer.AsSpan(offset, first).CopyTo(destination);
        if (first < count) _buffer.AsSpan(0, count - first).CopyTo(destination[first..]);
        return count;
    }

    /// <summary>Consumer side. Discards up to <paramref name="count"/> samples and returns how many were discarded.</summary>
    public int Skip(int count)
    {
        if (count <= 0) return 0;
        var tail = _pos.Tail;
        var n = Math.Min(count, (int)(Volatile.Read(ref _pos.Head) - tail));
        if (n > 0) Volatile.Write(ref _pos.Tail, tail + n);
        return n;
    }

    /// <summary>Consumer side. Discards everything currently stored and returns the number of discarded samples.</summary>
    public int Clear() => Skip(int.MaxValue);

    /// <summary>
    /// Consumer side. Returns how many samples were dropped since the previous call (0 when none). A consumer that
    /// gets a non-zero value must treat the audio it reads next as discontinuous
    /// (<see cref="NoiseTrace.Core.Audio.AudioBlockFlags.Discontinuity"/>).
    /// </summary>
    public long TakeDroppedSamples()
    {
        var dropped = Volatile.Read(ref _pos.Dropped);
        var delta = dropped - _droppedSeenByReader;
        _droppedSeenByReader = dropped;
        return delta;
    }

    /// <summary>
    /// Consumer side. Blocks until at least <paramref name="minimumSamples"/> samples are available or the timeout
    /// elapses. Requires <c>signalReader: true</c> at construction; without a signal it only reports the current
    /// state. Returns whether the requested amount is available.
    /// </summary>
    /// <param name="millisecondsTimeout">Maximum time to wait; <see cref="Timeout.Infinite"/> waits indefinitely.</param>
    /// <param name="minimumSamples">Amount to wait for (clamped to the capacity).</param>
    public bool WaitForData(int millisecondsTimeout, int minimumSamples = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeout, Timeout.Infinite);
        minimumSamples = Math.Clamp(minimumSamples, 1, Capacity);
        if (Available >= minimumSamples) return true;
        if (_signal is null || millisecondsTimeout == 0) return false;

        var deadline = millisecondsTimeout == Timeout.Infinite ? long.MaxValue : Environment.TickCount64 + millisecondsTimeout;
        while (true)
        {
            _signal.BeginWait();
            try
            {
                if (Available >= minimumSamples) return true;
                if (Interlocked.Exchange(ref _wakeRequested, 0) != 0) return false;
                var remaining = deadline == long.MaxValue ? Timeout.Infinite : (int)Math.Max(0, deadline - Environment.TickCount64);
                if (remaining == 0) return false;
                // False means the timeout elapsed or the ring was disposed: either way stop waiting.
                if (!_signal.Wait(remaining)) return Available >= minimumSamples;
            }
            finally
            {
                _signal.EndWait();
            }
        }
    }

    /// <summary>
    /// Makes a consumer parked in <see cref="WaitForData"/> return early (with its normal result, usually false)
    /// without writing data. Intended for shutdown. Safe from any thread.
    /// </summary>
    public void WakeReader()
    {
        if (_signal is null) return;
        Volatile.Write(ref _wakeRequested, 1);
        _signal.Pulse();
    }

    /// <summary>
    /// Empties the ring and zeroes every counter. Not thread-safe: call only while neither the producer nor the
    /// consumer is active.
    /// </summary>
    public void Reset()
    {
        _pos = default;
        _droppedSeenByReader = 0;
        _wakeRequested = 0;
    }

    /// <summary>Releases the wake-up event (if any). The ring itself holds no other resources.</summary>
    public void Dispose() => _signal?.Dispose();

    /// <summary>
    /// Producer- and consumer-owned positions, kept on separate cache lines so the two threads do not invalidate
    /// each other's line on every block.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 320)]
    private struct PaddedPositions
    {
        /// <summary>Total samples written. Written by the producer only.</summary>
        [FieldOffset(64)] public long Head;
        /// <summary>Total samples dropped. Written by the producer only.</summary>
        [FieldOffset(72)] public long Dropped;
        /// <summary>Number of lossy writes. Written by the producer only.</summary>
        [FieldOffset(80)] public long Overflows;
        /// <summary>Total samples consumed. Written by the consumer only.</summary>
        [FieldOffset(192)] public long Tail;
    }
}
