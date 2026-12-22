using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware;

/// <summary>
/// Aggregates <see cref="ITelemetryProvider"/> instances into one time-stamped stream of
/// <see cref="TelemetrySample"/> objects. Read-only by construction: it only ever calls
/// <see cref="ITelemetryProvider.Initialize"/>, <see cref="ITelemetryProvider.Poll"/> and <c>Dispose</c>.
/// </summary>
/// <remarks>
/// <para><b>Threads.</b> Every provider gets its own background thread on which all calls into it are made, one at
/// a time. One further background thread, the poll thread, schedules the ticks: it asks all healthy providers to
/// poll in parallel, waits for them (bounded by <see cref="HardwareMonitorOptions.PollTimeout"/>), stamps the sample
/// with the clock and raises <see cref="SampleAvailable"/>. Public members may be called from any thread.
/// Life-cycle methods are serialised internally and never block the caller.</para>
/// <para><b>Timing.</b> Tick <c>n</c> is due at <c>start + n * interval</c> on the injected clock, independent of how
/// long earlier polls took, so the cadence does not drift. A tick whose deadline has already passed runs at once;
/// whole intervals that were skipped (a stalled provider, a suspended machine) are counted in
/// <see cref="MissedTicks"/> and not replayed.</para>
/// <para><b>Faults.</b> A provider that throws or does not answer in time contributes NaN for all of its sensors
/// in that sample, is shown as unavailable in <see cref="Providers"/> and is retried with exponential back-off.
/// A provider stuck inside a call is left alone until the call returns; the other providers keep their cadence.</para>
/// <para><b>Events.</b> <see cref="SampleAvailable"/> runs on the poll thread, <see cref="PowerEventOccurred"/> on
/// the thread of the power-event source. Handlers must be quick; one that throws is logged and does not affect
/// other handlers. Do not block on <see cref="StartAsync"/>, <see cref="StopAsync"/> or
/// <see cref="DisposeAsync"/> from inside a handler (awaiting them is fine).</para>
/// </remarks>
public sealed class HardwareMonitor : IHardwareMonitor
{
    private readonly HardwareMonitorOptions _options;
    private readonly IClock _clock;
    private readonly IPollWaiter _waiter;
    private readonly ILogger _logger;
    private readonly ProviderRunner[] _runners;
    private readonly IPowerEventSource? _powerSource;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TaskCompletionSource _disposeCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _eventGate = new();
    private readonly long _minIntervalTicks;
    private readonly long _maxIntervalTicks;

    private Action<TelemetrySample>[] _sampleHandlers = [];
    private Action<PowerEvent>[] _powerHandlers = [];

    private volatile SensorCatalog _catalog = SensorCatalog.Empty;
    private volatile IReadOnlyList<ProviderStatus> _providers = [];
    private volatile TelemetrySample? _latest;
    private volatile MachineInfo _machine = new();
    private volatile PollLoop? _loop;
    private volatile bool _initialized;
    private volatile bool _disposed;
    private int _disposeStarted;
    private long _intervalTicks;
    private long _pollCount;
    private long _missedTicks;

    /// <summary>Creates a monitor over the given providers.</summary>
    /// <param name="providers">
    /// Providers in priority order: when two providers deliver the same role for the same device, the sensor of the
    /// earlier provider is published and the later one is suppressed. The monitor owns the providers and disposes them.
    /// </param>
    /// <param name="options">Optional configuration.</param>
    /// <param name="logger">Optional logger.</param>
    public HardwareMonitor(
        IEnumerable<ITelemetryProvider> providers,
        HardwareMonitorOptions? options = null,
        ILogger<HardwareMonitor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _options = options ?? new HardwareMonitorOptions();
        Validate(_options);
        _logger = logger ?? NullLogger<HardwareMonitor>.Instance;
        _clock = _options.Clock ?? MonotonicClock.Shared;
        _waiter = _options.Waiter ?? new ClockPollWaiter(_clock);
        _minIntervalTicks = _options.MinInterval.Ticks;
        _maxIntervalTicks = _options.MaxInterval.Ticks;
        _intervalTicks = Math.Clamp(_options.DefaultInterval.Ticks, _minIntervalTicks, _maxIntervalTicks);

        var list = new List<ProviderRunner>();
        foreach (var provider in providers)
        {
            if (provider is null) throw new ArgumentException("The provider list contains null.", nameof(providers));
            list.Add(new ProviderRunner(provider, list.Count, _logger));
        }
        _runners = [.. list];
        PublishProviderStatuses();

        _powerSource = _options.PowerEventSource;
        if (_powerSource is not null) _powerSource.PowerEventReceived += OnPowerEvent;
    }

    /// <inheritdoc />
    public DataOrigin Origin => _options.Origin ?? _catalog.DerivedOrigin;

    /// <inheritdoc />
    /// <remarks>Empty until <see cref="InitializeAsync"/> has completed.</remarks>
    public MachineInfo Machine => _machine;

    /// <inheritdoc />
    public bool IsElevated => _options.IsElevated;

    /// <summary>True once discovery has completed.</summary>
    public bool IsInitialized => _initialized;

    /// <inheritdoc />
    public bool IsRunning => _loop is { HasExited: false };

    /// <inheritdoc />
    /// <remarks>The effective interval: requests outside the allowed range are clamped.</remarks>
    public TimeSpan Interval => TimeSpan.FromTicks(Interlocked.Read(ref _intervalTicks));

    /// <inheritdoc />
    /// <remarks>
    /// In display order (<see cref="SensorOrdering"/>). Ids and order are fixed by <see cref="InitializeAsync"/>;
    /// starting and changing the interval may replace descriptor instances to fill in
    /// <see cref="SensorDescriptor.AveragingWindowSeconds"/> for interval-averaged sensors, so read the list after
    /// <see cref="StartAsync"/> when recording.
    /// </remarks>
    public IReadOnlyList<SensorDescriptor> Sensors => _catalog.Sensors;

    /// <inheritdoc />
    public IReadOnlyList<UnavailableSensor> Unavailable => _catalog.Unavailable;

    /// <inheritdoc />
    /// <remarks>One entry per provider, in priority order. Replaced (never mutated) when a provider's health changes.</remarks>
    public IReadOnlyList<ProviderStatus> Providers => _providers;

    /// <inheritdoc />
    public TelemetrySample? Latest => _latest;

    /// <summary>Samples published since the monitor was created.</summary>
    public long PollCount => Interlocked.Read(ref _pollCount);

    /// <summary>Whole intervals that were skipped because polling fell behind (never replayed).</summary>
    public long MissedTicks => Interlocked.Read(ref _missedTicks);

    /// <inheritdoc />
    public event Action<TelemetrySample>? SampleAvailable
    {
        add
        {
            if (value is null) return;
            lock (_eventGate) _sampleHandlers = [.. _sampleHandlers, value];
        }
        remove
        {
            if (value is null) return;
            lock (_eventGate) _sampleHandlers = Without(_sampleHandlers, value);
        }
    }

    /// <inheritdoc />
    public event Action<PowerEvent>? PowerEventOccurred
    {
        add
        {
            if (value is null) return;
            lock (_eventGate) _powerHandlers = [.. _powerHandlers, value];
        }
        remove
        {
            if (value is null) return;
            lock (_eventGate) _powerHandlers = Without(_powerHandlers, value);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Runs discovery of all providers in parallel on their own threads. Completes when every provider has answered
    /// or <see cref="HardwareMonitorOptions.InitializeTimeout"/> has elapsed; a provider that failed or timed out is
    /// listed in <see cref="Providers"/> with the reason. Further calls return immediately.
    /// </remarks>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_initialized) return;
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_initialized) return;
            await RunDiscoveryAsync(rediscover: false, cancellationToken).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// Repeats discovery, for example after the user installed a driver or started a companion application.
    /// Only allowed while stopped, because the sensor list must not change during a monitoring run.
    /// Providers are asked to <see cref="ITelemetryProvider.Initialize"/> again and must release what they held.
    /// </summary>
    /// <exception cref="InvalidOperationException">The monitor is running.</exception>
    public async Task RediscoverAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loop is not null) throw new InvalidOperationException("Stop monitoring before rediscovering sensors.");
            await RunDiscoveryAsync(rediscover: _initialized, cancellationToken).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Initialises first if necessary. The first poll happens immediately, the following ones every
    /// <paramref name="interval"/> (clamped to the allowed range). Calling this while running changes the interval:
    /// the next poll is due one new interval after the previous one.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="interval"/> is zero or negative.</exception>
    public async Task StartAsync(TimeSpan interval, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        var effectiveTicks = Math.Clamp(interval.Ticks, _minIntervalTicks, _maxIntervalTicks);
        if (effectiveTicks != interval.Ticks)
        {
            _logger.LogInformation(
                "Requested telemetry interval {Requested} ms is outside the allowed range; using {Effective} ms.",
                interval.TotalMilliseconds, TimeSpan.FromTicks(effectiveTicks).TotalMilliseconds);
        }

        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_initialized)
            {
                await RunDiscoveryAsync(rediscover: false, cancellationToken).ConfigureAwait(false);
                _initialized = true;
            }

            if (_loop is { HasExited: false } running)
            {
                Interlocked.Exchange(ref _intervalTicks, effectiveTicks);
                running.RequestInterval(effectiveTicks);
                return;
            }

            _loop = null;
            Interlocked.Exchange(ref _intervalTicks, effectiveTicks);
            var effective = TimeSpan.FromTicks(effectiveTicks);
            await Task.Run(() =>
            {
                if (!SendInterval(effective)) return;
                // Providers may have refreshed their descriptors (averaging windows); a sample of an earlier run
                // must not be read against the new list.
                _latest = null;
                RebuildCatalog();
            }, CancellationToken.None).ConfigureAwait(false);

            var loop = new PollLoop(effectiveTicks);
            var thread = new Thread(() => RunPollLoop(loop))
            {
                IsBackground = true,
                Name = "NoiseTrace.HwPoll",
            };
            _loop = loop;
            thread.Start();
            await loop.Started.Task.ConfigureAwait(false);

            if (_powerSource is not null)
            {
                try
                {
                    _powerSource.Start();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "The power event source could not be started; power events will be missing.");
                }
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Changes the polling interval; equivalent to calling <see cref="StartAsync"/> while running.</summary>
    /// <exception cref="InvalidOperationException">The monitor is not running.</exception>
    public Task ChangeIntervalAsync(TimeSpan interval, CancellationToken cancellationToken = default)
    {
        if (!IsRunning) throw new InvalidOperationException("The monitor is not running.");
        return StartAsync(interval, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>Completes when the poll thread has ended. No sample is raised after that. Safe to call when stopped.</remarks>
    public async Task StopAsync()
    {
        if (_disposed) return;
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// Stops polling, disposes the power-event source and every provider (each on its own thread). A provider that
    /// is stuck inside a call is abandoned after <see cref="HardwareMonitorOptions.DisposeTimeout"/>.
    /// Safe to call more than once and concurrently with any other member.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
        {
            await _disposeCompleted.Task.ConfigureAwait(false);
            return;
        }

        _disposed = true;
        _shutdown.Cancel();
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);

            if (_powerSource is not null)
            {
                _powerSource.PowerEventReceived -= OnPowerEvent;
                try
                {
                    _powerSource.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "The power event source threw while being disposed.");
                }
            }

            await Task.Run(DisposeRunners).ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
            _disposeCompleted.TrySetResult();
        }
    }

    /// <summary>Health and timing of every provider, in priority order. A snapshot; cheap enough for a UI refresh.</summary>
    public IReadOnlyList<ProviderDiagnostics> GetDiagnostics()
    {
        var catalog = _catalog;
        var result = new ProviderDiagnostics[_runners.Length];
        for (var i = 0; i < _runners.Length; i++)
        {
            var runner = _runners[i];
            var discovered = i < catalog.Targets.Length ? catalog.Targets[i].Length : 0;
            var published = i < catalog.Targets.Length ? catalog.PublishedCount(i) : 0;
            result[i] = new ProviderDiagnostics(
                runner.Name,
                runner.State,
                discovered,
                published,
                runner.InitializeMilliseconds,
                runner.LastPollMilliseconds,
                runner.MaxPollMilliseconds,
                Interlocked.Read(ref runner.PollCount),
                Interlocked.Read(ref runner.FailureCount),
                Interlocked.Read(ref runner.TimeoutCount),
                runner.ConsecutiveFailures);
        }
        return result;
    }

    // ------------------------------------------------------------------ discovery

    private async Task RunDiscoveryAsync(bool rediscover, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        try
        {
            await Task.Run(() => Discover(rediscover, linked.Token), CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            throw new ObjectDisposedException(nameof(HardwareMonitor), "The monitor was disposed during discovery.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Hardware discovery was cancelled.", cancellationToken);
        }
    }

    /// <summary>Runs on a thread-pool thread while the life-cycle lock is held.</summary>
    private void Discover(bool rediscover, CancellationToken cancellationToken)
    {
        var timeout = _options.InitializeTimeout;
        var deadline = Stopwatch.GetTimestamp() + ToStopwatchTicks(timeout);

        Task<MachineInfo>? machineTask = null;
        if (_options.MachineInfoFactory is { } factory)
        {
            machineTask = Task.Run(factory, CancellationToken.None);
            // Observe a late failure so it never surfaces as an unobserved task exception.
            _ = machineTask.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        foreach (var runner in _runners)
        {
            if (runner.IsBusy || runner.InitializePending) continue;
            if (runner.State != ProviderState.NotInitialized && !rediscover) continue;
            runner.TimedOutPending = false;
            runner.InitializePending = true;
            runner.State = ProviderState.Initializing;
            runner.FaultDetail = null;
            runner.BeginInitialize();
        }

        foreach (var runner in _runners)
        {
            if (!runner.InitializePending) continue;
            var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
            if (runner.WaitDone(remaining, cancellationToken))
            {
                HarvestInitialize(runner);
            }
            else
            {
                runner.State = ProviderState.InitializationFailed;
                runner.FaultDetail = DetailCode.Create(HardwareText.InitializeTimedOut, timeout.TotalSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                _logger.LogWarning(
                    "Hardware provider {Provider} did not finish discovery within {Timeout} s; it is skipped.",
                    runner.Name, timeout.TotalSeconds);
            }
        }

        if (machineTask is not null)
        {
            try
            {
                var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
                if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
                if (machineTask.Wait((int)Math.Min(remaining.TotalMilliseconds, int.MaxValue), cancellationToken))
                    _machine = machineTask.Result ?? new MachineInfo();
                else
                    _logger.LogWarning("Reading the machine description took longer than {Timeout} s; it is left empty.", timeout.TotalSeconds);
            }
            catch (AggregateException ex)
            {
                _logger.LogWarning(ex.GetBaseException(), "Reading the machine description failed; it is left empty.");
            }
        }

        _latest = null;
        RebuildCatalog();
    }

    private void HarvestInitialize(ProviderRunner runner)
    {
        runner.InitializePending = false;
        runner.ConsecutiveFailures = 0;
        runner.RetryAt = 0;
        runner.LastPollMilliseconds = double.NaN;
        runner.MaxPollMilliseconds = double.NaN;

        if (runner.HasExited)
        {
            runner.State = ProviderState.InitializationFailed;
            return;
        }

        runner.InitializeMilliseconds = runner.LastDurationMilliseconds;
        if (runner.Error is { } error)
        {
            runner.State = ProviderState.InitializationFailed;
            runner.FaultDetail = DetailCode.Create(HardwareText.InitializeFailed, error.Message);
            _logger.LogWarning(error, "Hardware provider {Provider} failed during discovery.", runner.Name);
            return;
        }

        runner.State = ProviderState.Ready;
        runner.FaultDetail = null;
        _logger.LogInformation(
            "Hardware provider {Provider}: {Count} sensors, discovery took {Milliseconds:0} ms.",
            runner.Name, runner.Sensors.Length, runner.InitializeMilliseconds);
    }

    /// <summary>Merges the sensor lists of all usable providers and publishes the result.</summary>
    private void RebuildCatalog()
    {
        var lists = new IReadOnlyList<SensorDescriptor?>[_runners.Length];
        var unavailable = new List<UnavailableSensor>();
        for (var i = 0; i < _runners.Length; i++)
        {
            var runner = _runners[i];
            var usable = runner.State is ProviderState.Ready or ProviderState.Faulted;
            lists[i] = usable ? runner.Sensors : [];
            if (usable) unavailable.AddRange(runner.Unavailable);
        }

        var catalog = SensorCatalog.Build(lists, unavailable);
        if (catalog.RenamedCount > 0)
            _logger.LogWarning("{Count} hardware sensors had duplicate ids and were renamed.", catalog.RenamedCount);
        if (catalog.SuppressedCount > 0)
            _logger.LogDebug("{Count} fallback sensors are suppressed because an earlier provider delivers the same reading.", catalog.SuppressedCount);

        _catalog = catalog;
        PublishProviderStatuses();
    }

    private void PublishProviderStatuses()
    {
        var catalog = _catalog;
        var statuses = new ProviderStatus[_runners.Length];
        for (var i = 0; i < _runners.Length; i++)
        {
            var runner = _runners[i];
            var published = i < catalog.Targets.Length ? catalog.PublishedCount(i) : 0;
            statuses[i] = runner.State switch
            {
                ProviderState.Ready => runner.ReportedStatus is { } reported
                    ? new ProviderStatus(runner.Name, reported.Available, published, reported.Detail)
                    : new ProviderStatus(runner.Name, published > 0, published, HardwareText.NoStatus),
                ProviderState.Faulted => new ProviderStatus(runner.Name, false, published, runner.FaultDetail),
                _ => new ProviderStatus(runner.Name, false, 0, runner.FaultDetail),
            };
        }
        _providers = statuses;
    }

    // ------------------------------------------------------------------ polling

    private sealed class PollLoop(long intervalTicks)
    {
        private long _requestedIntervalTicks;
        private volatile bool _stopRequested;
        private volatile bool _exited;

        public long InitialIntervalTicks { get; } = intervalTicks;
        public ManualResetEvent Wake { get; } = new(false);
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Exited { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool StopRequested => _stopRequested;
        public bool HasExited => _exited;

        public void RequestStop()
        {
            _stopRequested = true;
            Wake.Set();
        }

        public void RequestInterval(long ticks)
        {
            Interlocked.Exchange(ref _requestedIntervalTicks, ticks);
            Wake.Set();
        }

        public long TakeRequestedInterval() => Interlocked.Exchange(ref _requestedIntervalTicks, 0);

        public void MarkExited()
        {
            _exited = true;
            Started.TrySetResult();
            Exited.TrySetResult();
        }
    }

    private void RunPollLoop(PollLoop loop)
    {
        try
        {
            var catalog = _catalog;
            var interval = TimeSpan.FromTicks(loop.InitialIntervalTicks).TotalSeconds;
            var anchor = _clock.Now;
            long tick = 0;
            loop.Started.TrySetResult();

            while (!loop.StopRequested)
            {
                PollOnce(catalog);
                if (!WaitForNextTick(loop, ref anchor, ref tick, ref interval)) break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The hardware poll thread ended unexpectedly.");
        }
        finally
        {
            loop.MarkExited();
        }
    }

    /// <summary>
    /// Parks the poll thread until tick <c>tick + 1</c> is due. Returns false when the loop must end.
    /// <paramref name="anchor"/> is the clock time of tick 0; deadlines are always <c>anchor + n * interval</c>.
    /// </summary>
    private bool WaitForNextTick(PollLoop loop, ref double anchor, ref long tick, ref double interval)
    {
        while (true)
        {
            if (loop.StopRequested) return false;

            var requestedTicks = loop.TakeRequestedInterval();
            if (requestedTicks > 0)
            {
                var requested = TimeSpan.FromTicks(requestedTicks).TotalSeconds;
                if (requested != interval)
                {
                    // Re-anchor on the scheduled time of the tick that was just polled.
                    anchor += tick * interval;
                    tick = 0;
                    interval = requested;
                    // Same sensors in the same order; only the averaging windows in the descriptors change.
                    if (SendInterval(TimeSpan.FromTicks(requestedTicks))) RebuildCatalog();
                    if (_clock.Now >= anchor + interval)
                    {
                        // The new interval has already elapsed since the last poll: poll now and start a new grid.
                        anchor = _clock.Now;
                        return true;
                    }
                }
            }

            var next = anchor + (tick + 1) * interval;
            var now = _clock.Now;
            if (now >= next)
            {
                var latest = (long)Math.Floor((now - anchor) / interval);
                if (latest > tick + 1) Interlocked.Add(ref _missedTicks, latest - (tick + 1));
                tick = Math.Max(latest, tick + 1);
                return true;
            }

            if (_waiter.WaitUntil(next, loop.Wake))
            {
                tick++;
                return true;
            }

            // Woken early. Reset first, then re-read the requests: a request made after the reset keeps the event set.
            loop.Wake.Reset();
        }
    }

    private void PollOnce(SensorCatalog catalog)
    {
        var values = new float[catalog.Sensors.Length];
        Array.Fill(values, float.NaN);
        var now = _clock.Now;
        var statusChanged = false;

        for (var i = 0; i < _runners.Length; i++)
        {
            var runner = _runners[i];
            runner.Dispatched = false;
            if (runner.State is not (ProviderState.Ready or ProviderState.Faulted)) continue;
            if (i >= catalog.Targets.Length || catalog.Targets[i].Length == 0) continue;

            if (runner.TimedOutPending)
            {
                if (runner.IsBusy) continue;
                // The stuck call has returned. Whatever it produced is stale, so it is discarded and the provider
                // is asked again after the back-off.
                runner.TimedOutPending = false;
                runner.RetryAt = now + BackoffSeconds(runner.ConsecutiveFailures);
            }

            if (runner.ConsecutiveFailures > 0 && now < runner.RetryAt) continue;
            runner.BeginPoll();
            runner.Dispatched = true;
        }

        var deadline = Stopwatch.GetTimestamp() + ToStopwatchTicks(_options.PollTimeout);
        for (var i = 0; i < _runners.Length; i++)
        {
            var runner = _runners[i];
            if (!runner.Dispatched) continue;
            runner.Dispatched = false;

            if (!runner.WaitDone(Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline)))
            {
                runner.TimedOutPending = true;
                Interlocked.Increment(ref runner.TimeoutCount);
                RegisterFault(runner, DetailCode.Create(HardwareText.PollTimedOut,
                    _options.PollTimeout.TotalMilliseconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)), null);
                statusChanged = true;
                continue;
            }

            Interlocked.Increment(ref runner.PollCount);
            var duration = runner.LastDurationMilliseconds;
            runner.LastPollMilliseconds = duration;
            if (!(runner.MaxPollMilliseconds >= duration)) runner.MaxPollMilliseconds = duration;

            if (runner.Error is { } error)
            {
                Interlocked.Increment(ref runner.FailureCount);
                RegisterFault(runner, DetailCode.Create(HardwareText.PollFailed, error.Message), error);
                statusChanged = true;
                continue;
            }

            var source = runner.Values;
            var targets = catalog.Targets[i];
            var count = Math.Min(source.Length, targets.Length);
            for (var j = 0; j < count; j++)
            {
                var target = targets[j];
                if (target < 0) continue;
                var value = source[j];
                values[target] = float.IsFinite(value) ? value : float.NaN;
            }

            if (runner.State == ProviderState.Faulted)
            {
                _logger.LogInformation("Hardware provider {Provider} recovered after {Failures} failed polls.", runner.Name, runner.ConsecutiveFailures);
                runner.State = ProviderState.Ready;
                runner.ConsecutiveFailures = 0;
                runner.FaultDetail = null;
                statusChanged = true;
            }
        }

        var sample = new TelemetrySample(_clock.Now, values);
        _latest = sample;
        Interlocked.Increment(ref _pollCount);
        if (statusChanged) PublishProviderStatuses();

        foreach (var handler in Volatile.Read(ref _sampleHandlers))
        {
            try
            {
                handler(sample);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "A SampleAvailable handler threw.");
            }
        }
    }

    private void RegisterFault(ProviderRunner runner, string detail, Exception? error)
    {
        runner.ConsecutiveFailures++;
        runner.RetryAt = _clock.Now + BackoffSeconds(runner.ConsecutiveFailures);
        runner.FaultDetail = detail;
        var first = runner.State != ProviderState.Faulted;
        runner.State = ProviderState.Faulted;
        var level = first ? LogLevel.Warning : LogLevel.Debug;
        if (error is null)
            _logger.Log(level, "Hardware provider {Provider} did not answer a poll in time (failure {Count} in a row).", runner.Name, runner.ConsecutiveFailures);
        else
            _logger.Log(level, error, "Hardware provider {Provider} failed a poll (failure {Count} in a row).", runner.Name, runner.ConsecutiveFailures);
    }

    private double BackoffSeconds(int consecutiveFailures)
    {
        var exponent = Math.Clamp(consecutiveFailures - 1, 0, 30);
        var delay = _options.RetryBackoffBase.TotalSeconds * Math.Pow(2, exponent);
        return Math.Min(delay, _options.RetryBackoffMax.TotalSeconds);
    }

    /// <summary>
    /// Tells interval-aware providers the polling interval. Runs on whichever thread currently owns the runners
    /// (a life-cycle task while stopped, the poll thread while running). Returns true when any provider was told.
    /// </summary>
    private bool SendInterval(TimeSpan interval)
    {
        var any = false;
        foreach (var runner in _runners)
        {
            runner.Dispatched = false;
            if (runner.State is not (ProviderState.Ready or ProviderState.Faulted)) continue;
            if (!runner.SupportsPollInterval || runner.IsBusy) continue;
            runner.BeginSetInterval(interval);
            runner.Dispatched = true;
            any = true;
        }
        if (!any) return false;

        var deadline = Stopwatch.GetTimestamp() + ToStopwatchTicks(_options.PollTimeout);
        foreach (var runner in _runners)
        {
            if (!runner.Dispatched) continue;
            runner.Dispatched = false;
            if (!runner.WaitDone(Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline)))
            {
                runner.TimedOutPending = true;
                _logger.LogWarning("Hardware provider {Provider} did not accept the new polling interval in time.", runner.Name);
            }
            else if (runner.Error is { } error)
            {
                _logger.LogWarning(error, "Hardware provider {Provider} rejected the polling interval.", runner.Name);
            }
        }
        return true;
    }

    // ------------------------------------------------------------------ shutdown

    private async Task StopCoreAsync()
    {
        var loop = _loop;
        if (loop is null) return;

        loop.RequestStop();
        if (_powerSource is not null)
        {
            try
            {
                _powerSource.Stop();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The power event source threw while stopping.");
            }
        }

        // The poll thread ends after the poll in progress (bounded by the poll timeout) and its handlers.
        var limit = _options.PollTimeout + _options.PollTimeout + TimeSpan.FromSeconds(5);
        try
        {
            await loop.Exited.Task.WaitAsync(limit).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogError("The hardware poll thread did not stop within {Seconds:0.#} s; a SampleAvailable handler is probably blocking it.", limit.TotalSeconds);
        }
        // Only a thread that has really ended can no longer touch its wake handle.
        if (loop.HasExited) loop.Wake.Dispose();
        _loop = null;
    }

    private void DisposeRunners()
    {
        foreach (var runner in _runners) runner.RequestExit();
        var deadline = Stopwatch.GetTimestamp() + ToStopwatchTicks(_options.DisposeTimeout);
        foreach (var runner in _runners)
        {
            if (!runner.Join(Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline)))
            {
                _logger.LogWarning(
                    "Hardware provider {Provider} is stuck inside a call and could not be disposed; its thread is abandoned.",
                    runner.Name);
            }
        }
    }

    private void OnPowerEvent(PowerEventKind kind)
    {
        if (_disposed) return;
        var powerEvent = new PowerEvent(_clock.Now, kind);
        foreach (var handler in Volatile.Read(ref _powerHandlers))
        {
            try
            {
                handler(powerEvent);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "A PowerEventOccurred handler threw.");
            }
        }
    }

    private static T[] Without<T>(T[] handlers, T handler) where T : Delegate
    {
        var index = Array.LastIndexOf(handlers, handler);
        if (index < 0) return handlers;
        var result = new T[handlers.Length - 1];
        Array.Copy(handlers, 0, result, 0, index);
        Array.Copy(handlers, index + 1, result, index, handlers.Length - index - 1);
        return result;
    }

    private static long ToStopwatchTicks(TimeSpan time) => (long)(time.TotalSeconds * Stopwatch.Frequency);

    private static void Validate(HardwareMonitorOptions options)
    {
        if (options.MinInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "MinInterval must be positive.");
        if (options.MaxInterval < options.MinInterval)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxInterval must not be smaller than MinInterval.");
        if (options.InitializeTimeout <= TimeSpan.Zero || options.PollTimeout <= TimeSpan.Zero || options.DisposeTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "Timeouts must be positive.");
        if (options.RetryBackoffBase < TimeSpan.Zero || options.RetryBackoffMax < options.RetryBackoffBase)
            throw new ArgumentOutOfRangeException(nameof(options), "The retry back-off range is invalid.");
    }
}
