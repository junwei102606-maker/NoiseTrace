namespace NoiseTrace.Audio;

/// <summary>
/// Wake-up primitive shared by the single-producer/single-consumer containers of this assembly.
/// The producer side never blocks: it performs one interlocked read and, only when the consumer is actually
/// parked, one kernel <c>SetEvent</c>. The consumer side parks on an auto-reset event.
/// <para>
/// Lost wake-ups are prevented with the usual two-flag handshake: the consumer announces that it is about to
/// wait (full fence), re-checks the data condition and only then waits; the producer publishes data, issues a full
/// fence and then looks at the announcement.
/// </para>
/// </summary>
internal sealed class ReaderSignal : IDisposable
{
    private readonly AutoResetEvent _event = new(false);
    private int _waiting;
    private int _disposed;

    /// <summary>Producer side. Call after the data has been published. Wait-free.</summary>
    public void NotifyDataPublished()
    {
        // The caller has just done a volatile store of the write position. A store followed by a load of a
        // different location may be reordered on x86/x64, so a full fence is needed before reading the flag.
        Interlocked.MemoryBarrier();
        if (Volatile.Read(ref _waiting) == 0) return;
        if (Volatile.Read(ref _disposed) != 0) return;
        try
        {
            _event.Set();
        }
        catch (ObjectDisposedException)
        {
            // The consumer disposed the container while the producer was still running. Nothing to wake.
        }
    }

    /// <summary>Consumer side. Announces an upcoming wait; the caller must re-check its condition afterwards.</summary>
    public void BeginWait() => Interlocked.Exchange(ref _waiting, 1);

    /// <summary>Consumer side. Ends a wait announced with <see cref="BeginWait"/>.</summary>
    public void EndWait() => Volatile.Write(ref _waiting, 0);

    /// <summary>Consumer side. Blocks until notified or until the timeout elapses.</summary>
    public bool Wait(int millisecondsTimeout)
    {
        if (Volatile.Read(ref _disposed) != 0) return false;
        try
        {
            return _event.WaitOne(millisecondsTimeout);
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>Wakes a parked consumer unconditionally (used when the owner shuts down).</summary>
    public void Pulse()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        try
        {
            _event.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _event.Dispose();
    }
}
