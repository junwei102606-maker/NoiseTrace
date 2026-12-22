using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware.Tests;

/// <summary>
/// Virtual time for the monitor: the poll thread parks in <see cref="WaitUntil"/> until the test calls
/// <see cref="Step"/>, which moves the clock to the requested deadline. No real waiting, fully deterministic.
/// </summary>
internal sealed class VirtualTime : IClock, IPollWaiter, IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _parked = new(0);
    private readonly AutoResetEvent _advance = new(false);
    private double _now = 100;

    /// <summary>Every deadline the monitor asked for, in order.</summary>
    public List<double> Deadlines { get; } = [];

    /// <summary>How much later than the deadline the poll thread wakes up.</summary>
    public double Lateness { get; set; }

    public double Now
    {
        get { lock (_gate) return _now; }
    }

    public DateTimeOffset UtcNow => DateTimeOffset.UnixEpoch;

    public void Advance(double seconds)
    {
        lock (_gate) _now += seconds;
    }

    public bool WaitUntil(double deadlineClockSeconds, WaitHandle wake)
    {
        lock (_gate) Deadlines.Add(deadlineClockSeconds);
        _parked.Release();
        if (WaitHandle.WaitAny([wake, _advance]) == 0) return false;
        lock (_gate) _now = Math.Max(_now, deadlineClockSeconds + Lateness);
        return true;
    }

    /// <summary>Waits until the poll thread has finished its work and is parked.</summary>
    public void WaitParked() => Assert.True(_parked.Wait(Limit), "The poll thread did not park.");

    /// <summary>Lets one tick happen and waits until the poll thread is parked again. Call <see cref="WaitParked"/> once before.</summary>
    public void Step(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            _advance.Set();
            WaitParked();
        }
    }

    public void Dispose()
    {
        _parked.Dispose();
        _advance.Dispose();
    }
}

internal delegate void PollAction(Span<float> values);

internal sealed class FakeProvider(string name, params SensorDescriptor[] sensors) : ITelemetryProvider, IPollIntervalAware
{
    public string Name { get; } = name;
    public IReadOnlyList<SensorDescriptor> Sensors { get; set; } = sensors;
    public IReadOnlyList<UnavailableSensor> Unavailable { get; set; } = [];
    public Action? OnInitialize { get; set; }
    public PollAction OnPoll { get; set; } = static values =>
    {
        for (var i = 0; i < values.Length; i++) values[i] = i + 1;
    };
    public List<TimeSpan> Intervals { get; } = [];
    public int InitializeCount;
    public int PollCount;
    public int DisposeCount;
    private int _inside;
    public bool Overlapped { get; private set; }

    public ProviderStatus Initialize()
    {
        Interlocked.Increment(ref InitializeCount);
        OnInitialize?.Invoke();
        return new ProviderStatus(Name, true, Sensors.Count);
    }

    public void Poll(Span<float> values)
    {
        if (Interlocked.Increment(ref _inside) != 1) Overlapped = true;
        try
        {
            Interlocked.Increment(ref PollCount);
            OnPoll(values);
        }
        finally
        {
            Interlocked.Decrement(ref _inside);
        }
    }

    public void SetPollInterval(TimeSpan interval)
    {
        lock (Intervals) Intervals.Add(interval);
        // Behaves like a rate counter: the averaging window follows the interval.
        Sensors = [.. Sensors.Select(s => s with { AveragingWindowSeconds = interval.TotalSeconds })];
    }

    public void Dispose() => Interlocked.Increment(ref DisposeCount);
}

internal sealed class FakePowerSource : IPowerEventSource
{
    public event Action<PowerEventKind>? PowerEventReceived;
    public bool IsRunning { get; private set; }
    public bool IsDisposed { get; private set; }
    public void Start() => IsRunning = true;
    public void Stop() => IsRunning = false;
    public void Dispose() => IsDisposed = true;
    public void Raise(PowerEventKind kind) => PowerEventReceived?.Invoke(kind);
}

internal static class Make
{
    public static SensorDescriptor Sensor(
        string id, HardwareKind hardware = HardwareKind.Gpu, SensorKind kind = SensorKind.Temperature,
        SensorRole role = SensorRole.None, int index = 0, string? name = null, DataOrigin origin = DataOrigin.Real) => new()
    {
        Id = id,
        Hardware = hardware,
        HardwareIndex = index,
        HardwareName = "Test " + hardware,
        Kind = kind,
        Role = role,
        Name = name ?? id,
        Unit = SensorDescriptor.UnitFor(kind),
        Provider = "Test",
        Origin = origin,
    };
}
