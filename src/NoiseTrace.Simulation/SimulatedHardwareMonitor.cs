using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Simulation;

/// <summary>
/// Hardware monitor of a <see cref="SimulatedPc"/>. <see cref="Origin"/> and every sensor are
/// <see cref="DataOrigin.Simulated"/>.
/// <para>Samples and power events are raised one after the other on one background thread. Power events carry the exact
/// time of the change and are delivered at most about 60 ms later, independent of the polling interval.</para>
/// <para>The sensor list stays the same for all scenarios of one kind of PC. When a scenario with another kind is
/// selected while running, <see cref="Sensors"/>, <see cref="Unavailable"/> and <see cref="Machine"/> are replaced,
/// <see cref="SensorsChanged"/> is raised and only then the first sample with the new list follows. Do not select such
/// a scenario during a recording.</para>
/// </summary>
public sealed class SimulatedHardwareMonitor : IHardwareMonitor
{
    private const double EventCheckSeconds = 0.05;
    private static readonly TimeSpan MinInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxInterval = TimeSpan.FromSeconds(5);

    private readonly SimulatedPc _pc;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly ManualResetEventSlim _wake = new(false, 0);
    private LiveReading _current;
    private ProviderStatus[] _providers = [];
    private TelemetrySample? _latest;
    private Run? _run;
    private long _intervalTicks = TimeSpan.TicksPerSecond;
    private volatile bool _disposed;

    internal SimulatedHardwareMonitor(SimulatedPc pc)
    {
        _pc = pc;
        Adopt(pc.ReadSensors());
    }

    /// <inheritdoc />
    public DataOrigin Origin => DataOrigin.Simulated;

    /// <inheritdoc />
    public MachineInfo Machine { get; private set; } = new();

    /// <inheritdoc />
    public bool IsElevated => false;

    /// <inheritdoc />
    public bool IsRunning => Volatile.Read(ref _run) is not null;

    /// <inheritdoc />
    /// <remarks>Clamped to 250 ms to 5 s, like the real monitor.</remarks>
    public TimeSpan Interval => TimeSpan.FromTicks(Interlocked.Read(ref _intervalTicks));

    /// <inheritdoc />
    public IReadOnlyList<SensorDescriptor> Sensors { get; private set; } = [];

    /// <inheritdoc />
    public IReadOnlyList<UnavailableSensor> Unavailable { get; private set; } = [];

    /// <inheritdoc />
    public IReadOnlyList<ProviderStatus> Providers => _providers;

    /// <inheritdoc />
    public TelemetrySample? Latest => Volatile.Read(ref _latest);

    /// <summary>Exceptions thrown by event handlers (and swallowed) so far.</summary>
    public int HandlerFaults { get; private set; }

    /// <inheritdoc />
    public event Action<TelemetrySample>? SampleAvailable;

    /// <inheritdoc />
    public event Action<PowerEvent>? PowerEventOccurred;

    /// <summary>Raised on the background thread after the sensor list was replaced (another kind of PC was selected).</summary>
    public event Action? SensorsChanged;

    /// <inheritdoc />
    /// <remarks>Nothing to discover: the sensors are known from the start.</remarks>
    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    /// <remarks>The first sample follows at once. Calling this while running changes the interval.</remarks>
    public async Task StartAsync(TimeSpan interval, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Interlocked.Exchange(ref _intervalTicks, Math.Clamp(interval.Ticks, MinInterval.Ticks, MaxInterval.Ticks));
            if (_run is not null)
            {
                _wake.Set();
                return;
            }

            var run = new Run();
            run.Thread = new Thread(() => Poll(run)) { IsBackground = true, Name = "NoiseTrace simulator sensors" };
            Volatile.Write(ref _run, run);
            run.Thread.Start();
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// When it completes no handler is running or will run any more. Awaited inside a handler of this monitor it
    /// completes at once and that handler is the last one.
    /// </remarks>
    public async Task StopAsync()
    {
        // Inside a handler the poll thread cannot be waited for; the flag is enough, the loop ends after the handler.
        if (Volatile.Read(ref _run) is { } current && Thread.CurrentThread == current.Thread)
        {
            current.StopRequested = true;
            Interlocked.CompareExchange(ref _run, null, current);
            return;
        }

        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Interlocked.Exchange(ref _run, null) is not { } run) return;
            run.StopRequested = true;
            _wake.Set();
            await run.Ended.Task.ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }

    private void Poll(Run run)
    {
        try
        {
            var clock = _pc.Clock;
            var cursor = _pc.EventCount;
            var last = double.NegativeInfinity;
            while (!run.StopRequested)
            {
                while (!run.StopRequested && _pc.NextEvent(ref cursor) is { } powerEvent) Raise(PowerEventOccurred, powerEvent);

                var interval = Interval.TotalSeconds;
                var now = clock.Now;
                if (now >= last + interval && !run.StopRequested)
                {
                    // Stay on the grid of the first sample unless a whole interval was missed.
                    last = now - last < 2 * interval ? last + interval : now;
                    var reading = _pc.ReadSensors();
                    if (reading.Generation != _current.Generation)
                    {
                        var changed = !reading.Sensors.Sensors.SequenceEqual(_current.Sensors.Sensors);
                        Adopt(reading);
                        if (changed) Raise(SensorsChanged);
                    }

                    var sample = new TelemetrySample(clock.Now, reading.Values);
                    Volatile.Write(ref _latest, sample);
                    if (!run.StopRequested) Raise(SampleAvailable, sample);
                }

                var wait = Math.Min(EventCheckSeconds, last + interval - clock.Now);
                if (wait > 0 && !run.StopRequested && _wake.Wait(Math.Max(1, (int)Math.Ceiling(wait * 1000)))) _wake.Reset();
            }
        }
        finally
        {
            run.Ended.TrySetResult();
        }
    }

    /// <summary>Takes over the sensor list that belongs to a reading.</summary>
    private void Adopt(LiveReading reading)
    {
        // Scenarios of the same kind of PC have equal lists; keep the old instance then.
        if (_current.Sensors is null || !reading.Sensors.Sensors.SequenceEqual(_current.Sensors.Sensors))
        {
            Volatile.Write(ref _latest, null);
            Sensors = reading.Sensors.Sensors;
            Unavailable = reading.Sensors.Unavailable;
            Machine = reading.Machine;
            _providers = [new ProviderStatus("Simulator", true, Sensors.Count)];
        }

        _current = reading;
    }

    private void Raise(Action? handlers)
    {
        foreach (var handler in Delegate.EnumerateInvocationList(handlers)) Guard(handler, static h => h());
    }

    private void Raise<T>(Action<T>? handlers, T argument)
    {
        foreach (var handler in Delegate.EnumerateInvocationList(handlers)) Guard((handler, argument), static x => x.handler(x.argument));
    }

    private void Guard<T>(T argument, Action<T> call)
    {
        try
        {
            call(argument);
        }
        catch (Exception)
        {
            HandlerFaults++; // a faulty subscriber must not end the simulation
        }
    }

    private sealed class Run
    {
        public Thread? Thread;
        public volatile bool StopRequested;
        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
