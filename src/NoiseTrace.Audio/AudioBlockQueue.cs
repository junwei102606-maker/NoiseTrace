using System.Numerics;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio;

/// <summary>
/// Bounded single-producer/single-consumer queue of <see cref="AudioBlock"/>s: an <see cref="AudioRingBuffer"/> for
/// the samples plus a parallel ring of block headers, so timestamps, sample indices and flags survive the hop from
/// the capture thread to an analysis thread.
/// <para>
/// Producer (<see cref="TryEnqueue"/>): wait-free, allocation-free, copies the samples. A block that does not fit
/// is dropped as a whole, counted, and the next block that is accepted carries
/// <see cref="AudioBlockFlags.Discontinuity"/>, so the consumer sees exactly where audio is missing.
/// </para>
/// <para>
/// Consumer (<see cref="TryDequeue"/>): non-blocking; the returned block points into a buffer owned by the queue
/// that stays valid until the next <see cref="TryDequeue"/> call.
/// </para>
/// </summary>
public sealed class AudioBlockQueue : IDisposable
{
    private readonly AudioRingBuffer _samples;
    private readonly Header[] _headers;
    private readonly int _headerMask;
    private readonly ReaderSignal? _signal;
    private float[] _readBuffer;
    private long _headerHead;   // written by the producer
    private long _headerTail;   // written by the consumer
    private long _droppedBlocks;
    private long _droppedSamples;
    private bool _lossPending;  // producer-local
    private int _wakeRequested;

    /// <param name="sampleCapacity">Minimum number of samples to buffer (rounded up to a power of two).</param>
    /// <param name="maxBlocks">Minimum number of blocks to buffer (rounded up to a power of two).</param>
    /// <param name="signalReader">Create a wake-up event so the consumer can park in <see cref="WaitForData"/>.</param>
    public AudioBlockQueue(int sampleCapacity, int maxBlocks = 1024, bool signalReader = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBlocks, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxBlocks, 1 << 24);
        _samples = new AudioRingBuffer(sampleCapacity);
        var headerCount = (int)BitOperations.RoundUpToPowerOf2((uint)maxBlocks);
        _headers = new Header[headerCount];
        _headerMask = headerCount - 1;
        _readBuffer = new float[Math.Min(_samples.Capacity, 4096)];
        _signal = signalReader ? new ReaderSignal() : null;
    }

    /// <summary>Sample capacity (a power of two). A single block larger than this can never be queued.</summary>
    public int SampleCapacity => _samples.Capacity;

    /// <summary>Block capacity (a power of two).</summary>
    public int BlockCapacity => _headers.Length;

    /// <summary>Blocks currently waiting for the consumer.</summary>
    public int PendingBlocks
    {
        get
        {
            var tail = Volatile.Read(ref _headerTail);
            var head = Volatile.Read(ref _headerHead);
            return (int)Math.Clamp(head - tail, 0, _headers.Length);
        }
    }

    /// <summary>Samples currently waiting for the consumer.</summary>
    public int PendingSamples => _samples.Available;

    /// <summary>Blocks rejected because the queue was full.</summary>
    public long DroppedBlocks => Volatile.Read(ref _droppedBlocks);

    /// <summary>Samples contained in the rejected blocks.</summary>
    public long DroppedSamples => Volatile.Read(ref _droppedSamples);

    /// <summary>
    /// Producer side. Copies the block into the queue. Returns false when it did not fit; the block is then counted
    /// as dropped and the next accepted block is flagged <see cref="AudioBlockFlags.Discontinuity"/>.
    /// </summary>
    public bool TryEnqueue(in AudioBlock block)
    {
        var count = block.Count;
        if (count == 0) return true;
        var head = _headerHead;
        var headersInUse = (int)(head - Volatile.Read(ref _headerTail));
        if (headersInUse >= _headers.Length || _samples.FreeSpace < count)
        {
            _lossPending = true;
            Volatile.Write(ref _droppedBlocks, _droppedBlocks + 1);
            Volatile.Write(ref _droppedSamples, _droppedSamples + count);
            return false;
        }

        // Single producer: free space can only grow between the check above and this write, so all samples fit.
        _samples.Write(block.Samples.Span);
        var flags = block.Flags;
        if (_lossPending)
        {
            flags |= AudioBlockFlags.Discontinuity;
            _lossPending = false;
        }

        _headers[(int)(head & _headerMask)] = new Header(block.Timestamp, block.SampleIndex, count, block.SampleRate, flags);
        Volatile.Write(ref _headerHead, head + 1); // publishes samples and header together
        _signal?.NotifyDataPublished();
        return true;
    }

    /// <summary>
    /// Consumer side. Removes the oldest block. The samples of the returned block live in a buffer owned by the
    /// queue and are overwritten by the next call.
    /// </summary>
    public bool TryDequeue(out AudioBlock block)
    {
        var tail = _headerTail;
        if (tail == Volatile.Read(ref _headerHead))
        {
            block = default;
            return false;
        }

        var header = _headers[(int)(tail & _headerMask)];
        if (_readBuffer.Length < header.Count)
            _readBuffer = new float[Math.Min(_samples.Capacity, (int)BitOperations.RoundUpToPowerOf2((uint)header.Count))];
        var read = _samples.Read(_readBuffer.AsSpan(0, header.Count));
        Volatile.Write(ref _headerTail, tail + 1);
        // The samples were written before the header was published, so the read is always complete.
        block = new AudioBlock(new ReadOnlyMemory<float>(_readBuffer, 0, read), header.SampleRate, header.Timestamp,
            header.SampleIndex, header.Flags);
        return true;
    }

    /// <summary>
    /// Consumer side. Blocks until a block is available or the timeout elapses. Requires <c>signalReader: true</c>;
    /// without a signal it only reports the current state.
    /// </summary>
    public bool WaitForData(int millisecondsTimeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeout, Timeout.Infinite);
        if (PendingBlocks > 0) return true;
        if (_signal is null || millisecondsTimeout == 0) return false;
        var deadline = millisecondsTimeout == Timeout.Infinite ? long.MaxValue : Environment.TickCount64 + millisecondsTimeout;
        while (true)
        {
            _signal.BeginWait();
            try
            {
                if (PendingBlocks > 0) return true;
                if (Interlocked.Exchange(ref _wakeRequested, 0) != 0) return false;
                var remaining = deadline == long.MaxValue ? Timeout.Infinite : (int)Math.Max(0, deadline - Environment.TickCount64);
                if (remaining == 0) return false;
                if (!_signal.Wait(remaining)) return PendingBlocks > 0;
            }
            finally
            {
                _signal.EndWait();
            }
        }
    }

    /// <summary>Makes a consumer parked in <see cref="WaitForData"/> return early. Safe from any thread.</summary>
    public void WakeReader()
    {
        if (_signal is null) return;
        Volatile.Write(ref _wakeRequested, 1);
        _signal.Pulse();
    }

    /// <summary>Consumer side. Discards every queued block and returns how many were discarded.</summary>
    public int Clear()
    {
        var n = 0;
        while (TryDequeue(out _)) n++;
        return n;
    }

    /// <summary>Releases the wake-up event (if any).</summary>
    public void Dispose()
    {
        _signal?.Dispose();
        _samples.Dispose();
    }

    private readonly record struct Header(double Timestamp, long SampleIndex, int Count, int SampleRate, AudioBlockFlags Flags);
}
