using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio;

/// <summary>
/// Reusable <see cref="IAudioSource"/> base for sources whose audio is produced by code (a capture thread, a
/// simulator, a network probe, file playback). It owns everything that is the same for all of them: the
/// Start/Stop/Dispose lifecycle, status snapshots, the running sample index, discontinuity injection, glitch
/// counting and safe event raising.
///
/// <para><b>Threading model</b></para>
/// <list type="bullet">
/// <item>Lifecycle calls (<see cref="StartAsync"/>, <see cref="StopAsync"/>, <see cref="DisposeAsync"/>) may come
/// from any thread. They are executed one at a time, in call order, on the thread pool; the hooks
/// (<see cref="OnStartAsync"/>, <see cref="OnStopAsync"/>, <see cref="OnDisposeAsync"/>) therefore never run
/// concurrently and never run on the caller's thread.</item>
/// <item><see cref="Emit"/> is called by one producer thread at a time. <see cref="BlockAvailable"/> handlers run
/// synchronously on that thread; nothing is allocated per block.</item>
/// <item><see cref="StatusChanged"/> handlers run on the thread pool, one at a time and in order. Publishing a
/// status never waits for handlers, so a slow or blocked subscriber cannot stall capture or recovery.
/// <see cref="Status"/> is updated before the notification is queued.</item>
/// <item>A subscriber that throws is isolated: the exception is counted (<see cref="SubscriberFaults"/>) and the
/// remaining subscribers still run.</item>
/// <item><see cref="StopAsync"/> and <see cref="DisposeAsync"/> may be called from inside a handler of this source.
/// From a <see cref="BlockAvailable"/> handler they return an already completed task: no further block is raised
/// and the actual teardown finishes right after the handler returns.</item>
/// </list>
/// </summary>
public abstract class PushAudioSource : IAudioSource
{
    private const int MaxQueuedStatusNotifications = 64;
    private const double InlineCounterPublishIntervalSeconds = 0.25;
    private static readonly TimeSpan EmitQuiescenceTimeout = TimeSpan.FromSeconds(2);

    [ThreadStatic] private static PushAudioSource? t_emitting;

    private readonly Lock _handlerGate = new();
    private readonly Lock _statusGate = new();
    private readonly Lock _lifecycleGate = new();
    private readonly Queue<AudioSourceStatus> _statusQueue = new();
    private AudioBlockHandler[] _blockHandlers = [];
    private Action<AudioSourceStatus>[] _statusHandlers = [];
    private AudioSourceStatus _status = new() { State = AudioSourceState.Stopped };
    private AudioDeviceInfo _device;
    private Task _lifecycleTail = Task.CompletedTask;
    private Task? _disposeTask;
    private Exception? _lastSubscriberFault;
    private long _subscriberFaults;
    private long _glitches;
    private long _sampleIndex;
    private double _lastInlineCounterPublish = double.NegativeInfinity;
    private int _sampleRate;
    private int _pendingDiscontinuity; // 0 = none, 1 = flag only, 2 = flag and count as a glitch
    private int _emitInFlight;
    private volatile bool _emitEnabled;
    private volatile bool _disposed;
    private bool _statusPumpActive;
    private bool _started; // only touched by lifecycle operations (serialised)

    /// <param name="device">Description of what this source delivers. Can be replaced later with <see cref="SetDevice"/>.</param>
    /// <param name="sampleRate">Sample rate of the emitted mono blocks, or 0 when it is only known after start.</param>
    /// <param name="clock">Clock used for arrival-time estimates; defaults to <see cref="MonotonicClock.Shared"/>.</param>
    protected PushAudioSource(AudioDeviceInfo device, int sampleRate = 0, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfNegative(sampleRate);
        _device = device;
        _sampleRate = sampleRate;
        Clock = clock ?? MonotonicClock.Shared;
    }

    /// <inheritdoc />
    public AudioDeviceInfo Device => Volatile.Read(ref _device);

    /// <inheritdoc />
    public int SampleRate => Volatile.Read(ref _sampleRate);

    /// <summary>
    /// Current status. Always up to date, including <see cref="AudioSourceStatus.Glitches"/>, even when the
    /// corresponding <see cref="StatusChanged"/> notification has not been delivered yet.
    /// </summary>
    public AudioSourceStatus Status
    {
        get
        {
            var status = Volatile.Read(ref _status);
            var glitches = Interlocked.Read(ref _glitches);
            return status.Glitches == glitches ? status : status with { Glitches = glitches };
        }
    }

    /// <summary>Samples emitted since the last start; equals the <see cref="AudioBlock.SampleIndex"/> of the next block.</summary>
    public long SamplesEmitted => Interlocked.Read(ref _sampleIndex);

    /// <summary>Number of exceptions thrown by event subscribers (and swallowed) since construction.</summary>
    public long SubscriberFaults => Interlocked.Read(ref _subscriberFaults);

    /// <summary>The most recent exception thrown by an event subscriber, for diagnostics.</summary>
    public Exception? LastSubscriberFault => Volatile.Read(ref _lastSubscriberFault);

    /// <summary>
    /// Raised synchronously on the producer (capture) thread. Handlers must be fast, must not block and must copy
    /// the samples: the memory is reused for the next block.
    /// </summary>
    public event AudioBlockHandler? BlockAvailable
    {
        add
        {
            if (value is null) return;
            lock (_handlerGate) _blockHandlers = [.. _blockHandlers, value];
        }
        remove
        {
            if (value is null) return;
            lock (_handlerGate) _blockHandlers = Without(_blockHandlers, value);
        }
    }

    /// <summary>
    /// Raised on a thread-pool thread whenever <see cref="Status"/> changes materially: state, issue, detail,
    /// format, volume, reconnects. Counter-only changes (glitches) are coalesced. Notifications are delivered in
    /// order, one at a time; the argument is the snapshot that caused the notification.
    /// </summary>
    public event Action<AudioSourceStatus>? StatusChanged
    {
        add
        {
            if (value is null) return;
            lock (_handlerGate) _statusHandlers = [.. _statusHandlers, value];
        }
        remove
        {
            if (value is null) return;
            lock (_handlerGate) _statusHandlers = Without(_statusHandlers, value);
        }
    }

    /// <summary>Clock used for arrival-time estimates.</summary>
    protected IClock Clock { get; }

    /// <summary>True once <see cref="DisposeAsync"/> has been called.</summary>
    protected bool IsDisposed => _disposed;

    /// <summary>
    /// Whether glitch-count changes are published from inside <see cref="Emit"/> (rate limited). Sources that
    /// must not allocate on their producer thread override this to false and call <see cref="RefreshStatus"/>
    /// from another thread instead.
    /// </summary>
    protected virtual bool PublishCountersInline => true;

    /// <summary>
    /// Starts the source. Completes when the start attempt has concluded; inspect <see cref="Status"/> for the
    /// outcome. Calling it while already started is a no-op; calling it on a faulted or completed source restarts it.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The source was disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled before the start completed.</exception>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
        return EnqueueLifecycle(() => StartCoreAsync(cancellationToken));
    }

    /// <summary>
    /// Stops the source. Idempotent. When the returned task completes no <see cref="BlockAvailable"/> handler is
    /// running or will run again, with one exception: when called from inside a <see cref="BlockAvailable"/>
    /// handler of this source the task is already complete and the teardown finishes after that handler returns.
    /// </summary>
    public Task StopAsync()
    {
        if (ReferenceEquals(t_emitting, this))
        {
            _emitEnabled = false;
            Observe(EnqueueLifecycle(StopCoreAsync));
            return Task.CompletedTask;
        }

        return EnqueueLifecycle(StopCoreAsync);
    }

    /// <summary>Stops the source and releases its resources. Idempotent; safe from inside handlers (see <see cref="StopAsync"/>).</summary>
    public ValueTask DisposeAsync()
    {
        Task task;
        lock (_lifecycleGate)
        {
            if (_disposeTask is null)
            {
                _disposed = true;
                _emitEnabled = false;
                _disposeTask = EnqueueLifecycleLocked(DisposeCoreAsync);
            }

            task = _disposeTask;
        }

        GC.SuppressFinalize(this);
        if (ReferenceEquals(t_emitting, this))
        {
            Observe(task);
            return ValueTask.CompletedTask;
        }

        return new ValueTask(task);
    }

    /// <summary>
    /// Opens the underlying device / starts the producer. Called on a thread-pool thread, never concurrently with
    /// the other hooks. The base sets <see cref="AudioSourceState.Starting"/> before the call and, if the state is
    /// still Starting when the hook returns, <see cref="AudioSourceState.Running"/> afterwards. A hook that
    /// throws leaves the source Faulted (or Stopped for cancellation) and the exception reaches the caller of
    /// <see cref="StartAsync"/>.
    /// </summary>
    protected virtual Task OnStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Stops the producer. Called once for every successful or failed <see cref="OnStartAsync"/>. Must not return
    /// before the producer has stopped calling <see cref="Emit"/>, unless the producer is the thread that
    /// requested the stop.
    /// </summary>
    protected virtual Task OnStopAsync() => Task.CompletedTask;

    /// <summary>Releases resources for good. Called once, after the final <see cref="OnStopAsync"/>.</summary>
    protected virtual ValueTask OnDisposeAsync() => ValueTask.CompletedTask;

    /// <summary>Called (on the raising thread) when an event subscriber threw. The exception is already recorded.</summary>
    protected virtual void OnSubscriberFault(Exception exception)
    {
    }

    /// <summary>Replaces the device description, for sources that move between devices.</summary>
    protected void SetDevice(AudioDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        Volatile.Write(ref _device, device);
    }

    /// <summary>Sets the sample rate of the blocks emitted from now on.</summary>
    protected void SetSampleRate(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        Volatile.Write(ref _sampleRate, sampleRate);
    }

    /// <summary>True when the calling thread is currently inside a <see cref="BlockAvailable"/> handler of this source.</summary>
    protected bool IsInsideOwnBlockHandler => ReferenceEquals(t_emitting, this);

    /// <summary>
    /// Raises <see cref="BlockAvailable"/> for one block of mono samples. Producer thread only (one at a time).
    /// Allocation-free. The running sample index is assigned here and a pending discontinuity
    /// (<see cref="MarkDiscontinuity"/>) is merged into <paramref name="flags"/>.
    /// </summary>
    /// <param name="samples">Mono samples; only read during the call.</param>
    /// <param name="timestamp">Time of the first sample on the application clock, in seconds.</param>
    /// <param name="flags">Flags reported by the producer for this block.</param>
    /// <param name="countDiscontinuity">
    /// Whether a <see cref="AudioBlockFlags.Discontinuity"/> in <paramref name="flags"/> counts towards
    /// <see cref="AudioSourceStatus.Glitches"/>. Pass false for intentional breaks (loop seams, reconnects).
    /// </param>
    /// <returns>False when the block was not delivered because the source is not started (or is stopping).</returns>
    protected bool Emit(ReadOnlyMemory<float> samples, double timestamp, AudioBlockFlags flags = AudioBlockFlags.None,
        bool countDiscontinuity = true)
    {
        Interlocked.Increment(ref _emitInFlight);
        try
        {
            if (!_emitEnabled) return false;
            if (samples.IsEmpty) return true;

            var counted = countDiscontinuity && (flags & AudioBlockFlags.Discontinuity) != 0;
            var pending = Interlocked.Exchange(ref _pendingDiscontinuity, 0);
            if (pending != 0)
            {
                flags |= AudioBlockFlags.Discontinuity;
                counted |= pending == 2;
            }

            if (counted) Interlocked.Increment(ref _glitches);

            var index = _sampleIndex;
            Interlocked.Exchange(ref _sampleIndex, index + samples.Length);
            var block = new AudioBlock(samples, Volatile.Read(ref _sampleRate), timestamp, index, flags);

            var handlers = Volatile.Read(ref _blockHandlers);
            var outer = t_emitting;
            t_emitting = this;
            try
            {
                for (var i = 0; i < handlers.Length; i++)
                {
                    try
                    {
                        handlers[i](in block);
                    }
                    catch (Exception ex)
                    {
                        RecordSubscriberFault(ex);
                    }
                }
            }
            finally
            {
                t_emitting = outer;
            }

            if (counted && PublishCountersInline)
            {
                var now = Clock.Now;
                if (now - _lastInlineCounterPublish >= InlineCounterPublishIntervalSeconds)
                {
                    _lastInlineCounterPublish = now;
                    RefreshStatus();
                }
            }

            return true;
        }
        finally
        {
            Interlocked.Decrement(ref _emitInFlight);
        }
    }

    /// <summary>
    /// Makes the next emitted block carry <see cref="AudioBlockFlags.Discontinuity"/>. Safe from any thread.
    /// </summary>
    /// <param name="countAsGlitch">Whether the break counts towards <see cref="AudioSourceStatus.Glitches"/>.</param>
    protected void MarkDiscontinuity(bool countAsGlitch = true)
    {
        var value = countAsGlitch ? 2 : 1;
        int current;
        do
        {
            current = Volatile.Read(ref _pendingDiscontinuity);
            if (current >= value) return;
        } while (Interlocked.CompareExchange(ref _pendingDiscontinuity, value, current) != current);
    }

    /// <summary>
    /// Timestamp estimate for a block of <paramref name="sampleCount"/> samples that has just arrived: now minus
    /// the block duration. Blocks stamped this way must carry <see cref="AudioBlockFlags.TimestampEstimated"/>.
    /// </summary>
    protected double EstimateTimestampFromArrival(int sampleCount)
    {
        var rate = Volatile.Read(ref _sampleRate);
        return rate > 0 ? Clock.Now - sampleCount / (double)rate : Clock.Now;
    }

    /// <summary>
    /// Atomically replaces the status with <paramref name="change"/>(current) and queues a
    /// <see cref="StatusChanged"/> notification when the result differs. Safe from any thread; never blocks on
    /// subscribers. The glitch counter is merged in automatically.
    /// </summary>
    /// <returns>True when the status changed.</returns>
    protected bool UpdateStatus(Func<AudioSourceStatus, AudioSourceStatus> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_statusGate)
        {
            var current = _status;
            var next = change(current) ?? current;
            var glitches = Interlocked.Read(ref _glitches);
            if (next.Glitches != glitches) next = next with { Glitches = glitches };
            if (next.Equals(current)) return false;
            Volatile.Write(ref _status, next);
            if (_statusQueue.Count >= MaxQueuedStatusNotifications) _statusQueue.Dequeue(); // subscriber is stuck: keep the newest
            _statusQueue.Enqueue(next);
            if (_statusPumpActive) return true;
            _statusPumpActive = true;
        }

        ThreadPool.UnsafeQueueUserWorkItem(static source => source.DrainStatusQueue(), this, preferLocal: false);
        return true;
    }

    /// <summary>Publishes counter changes (glitches) that have accumulated since the last status notification.</summary>
    protected bool RefreshStatus() => UpdateStatus(static status => status);

    /// <summary>
    /// For producers that reach a natural end (end of file): no further blocks are accepted and the state becomes
    /// <see cref="AudioSourceState.Stopped"/>. Safe to call from the producer thread.
    /// </summary>
    protected void Complete()
    {
        _emitEnabled = false;
        UpdateStatus(static status => status with { State = AudioSourceState.Stopped, Issue = AudioIssue.None, Detail = null });
    }

    /// <summary>
    /// For producers that cannot continue: no further blocks are accepted and the state becomes
    /// <see cref="AudioSourceState.Faulted"/> with the given reason. Safe to call from the producer thread.
    /// </summary>
    protected void Fault(AudioIssue issue, string? detail)
    {
        _emitEnabled = false;
        UpdateStatus(status => status with
        {
            State = AudioSourceState.Faulted,
            Issue = issue == AudioIssue.None ? AudioIssue.Unknown : issue,
            Detail = detail,
        });
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_started)
        {
            if (Status.State is AudioSourceState.Starting or AudioSourceState.Running or AudioSourceState.Recovering) return;
            await StopCoreAsync().ConfigureAwait(false); // faulted, or completed on its own: restart cleanly
        }

        Interlocked.Exchange(ref _glitches, 0);
        Interlocked.Exchange(ref _sampleIndex, 0);
        Interlocked.Exchange(ref _pendingDiscontinuity, 0);
        _lastInlineCounterPublish = double.NegativeInfinity;
        _started = true;
        UpdateStatus(static _ => new AudioSourceStatus { State = AudioSourceState.Starting });
        _emitEnabled = true;
        try
        {
            await OnStartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _emitEnabled = false;
            try
            {
                await OnStopAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The start failure is the error worth reporting.
            }

            _started = false;
            if (ex is OperationCanceledException)
                UpdateStatus(static s => s with { State = AudioSourceState.Stopped, Issue = AudioIssue.None, Detail = null });
            else
                UpdateStatus(s => s with
                {
                    State = AudioSourceState.Faulted,
                    Issue = s.Issue == AudioIssue.None ? AudioIssue.Unknown : s.Issue,
                    Detail = s.Detail ?? ex.Message,
                });
            throw;
        }

        UpdateStatus(static s => s.State == AudioSourceState.Starting ? s with { State = AudioSourceState.Running } : s);
    }

    private async Task StopCoreAsync()
    {
        if (!_started) return;
        _emitEnabled = false;
        string? detail = null;
        try
        {
            await OnStopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            detail = ex.Message;
        }

        _started = false;
        WaitForEmitQuiescence();
        UpdateStatus(s => s with { State = AudioSourceState.Stopped, Issue = AudioIssue.None, Detail = detail });
    }

    private async Task DisposeCoreAsync()
    {
        await StopCoreAsync().ConfigureAwait(false);
        await OnDisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Waits until no <see cref="Emit"/> call is in flight, so that a completed stop really means "no handler is
    /// running". Bounded: a handler that is itself blocked on this stop must not deadlock it.
    /// </summary>
    private void WaitForEmitQuiescence()
    {
        Interlocked.MemoryBarrier(); // pairs with the interlocked increment at the top of Emit
        if (Volatile.Read(ref _emitInFlight) == 0) return;
        var deadline = Environment.TickCount64 + (long)EmitQuiescenceTimeout.TotalMilliseconds;
        var spin = new SpinWait();
        while (Volatile.Read(ref _emitInFlight) != 0 && Environment.TickCount64 < deadline) spin.SpinOnce();
    }

    private Task EnqueueLifecycle(Func<Task> operation)
    {
        lock (_lifecycleGate) return EnqueueLifecycleLocked(operation);
    }

    private Task EnqueueLifecycleLocked(Func<Task> operation)
    {
        // Runs after everything queued before it, whatever the outcome of the previous operation, on the thread pool.
        var next = _lifecycleTail.ContinueWith(static (_, state) => ((Func<Task>)state!)(), operation, CancellationToken.None,
            TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default).Unwrap();
        _lifecycleTail = next;
        return next;
    }

    private void DrainStatusQueue()
    {
        while (true)
        {
            AudioSourceStatus status;
            lock (_statusGate)
            {
                if (_statusQueue.Count == 0)
                {
                    _statusPumpActive = false;
                    return;
                }

                status = _statusQueue.Dequeue();
            }

            var handlers = Volatile.Read(ref _statusHandlers);
            for (var i = 0; i < handlers.Length; i++)
            {
                try
                {
                    handlers[i](status);
                }
                catch (Exception ex)
                {
                    RecordSubscriberFault(ex);
                }
            }
        }
    }

    private void RecordSubscriberFault(Exception exception)
    {
        Interlocked.Increment(ref _subscriberFaults);
        Volatile.Write(ref _lastSubscriberFault, exception);
        try
        {
            OnSubscriberFault(exception);
        }
        catch (Exception)
        {
            // A faulty diagnostics hook must not take the producer down either.
        }
    }

    private static void Observe(Task task) =>
        task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private static T[] Without<T>(T[] handlers, T handler) where T : Delegate
    {
        var index = Array.LastIndexOf(handlers, handler);
        if (index < 0) return handlers;
        if (handlers.Length == 1) return [];
        var result = new T[handlers.Length - 1];
        Array.Copy(handlers, 0, result, 0, index);
        Array.Copy(handlers, index + 1, result, index, handlers.Length - index - 1);
        return result;
    }
}
