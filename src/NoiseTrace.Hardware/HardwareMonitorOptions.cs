using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware;

/// <summary>Configuration of a <see cref="HardwareMonitor"/>. All members are optional.</summary>
public sealed record HardwareMonitorOptions
{
    /// <summary>Default polling interval (1000 ms).</summary>
    public static readonly TimeSpan StandardInterval = TimeSpan.FromMilliseconds(1000);

    /// <summary>Shortest polling interval the product allows (250 ms).</summary>
    public static readonly TimeSpan StandardMinInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Longest polling interval the product allows (5000 ms).</summary>
    public static readonly TimeSpan StandardMaxInterval = TimeSpan.FromMilliseconds(5000);

    /// <summary>Clock used for sample and power-event timestamps. Default: <see cref="MonotonicClock.Shared"/>.</summary>
    public IClock? Clock { get; init; }

    /// <summary>How the poll thread waits for the next deadline. Default: a <see cref="ClockPollWaiter"/> on the clock.</summary>
    public IPollWaiter? Waiter { get; init; }

    /// <summary>Value of <see cref="IHardwareMonitor.Interval"/> before the first start.</summary>
    public TimeSpan DefaultInterval { get; init; } = StandardInterval;

    /// <summary>Requested intervals below this are raised to it.</summary>
    public TimeSpan MinInterval { get; init; } = StandardMinInterval;

    /// <summary>Requested intervals above this are lowered to it.</summary>
    public TimeSpan MaxInterval { get; init; } = StandardMaxInterval;

    /// <summary>
    /// How long discovery waits for the providers (they are discovered in parallel, so this bounds the whole
    /// discovery). A provider that is not done by then is reported as failed and contributes no sensors.
    /// </summary>
    public TimeSpan InitializeTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long one poll waits for the providers, in real time. A provider that has not answered by then yields NaN,
    /// is marked faulted and is not asked again until its call returns.
    /// </summary>
    public TimeSpan PollTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long disposal waits for the provider threads before abandoning a hung provider.</summary>
    public TimeSpan DisposeTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Delay before the first retry of a faulted provider; doubled after every further failure.</summary>
    public TimeSpan RetryBackoffBase { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Upper bound of the retry delay.</summary>
    public TimeSpan RetryBackoffMax { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Origin reported by the monitor. When null it is derived after discovery: <see cref="DataOrigin.Simulated"/>
    /// if any sensor is simulated, otherwise <see cref="DataOrigin.Real"/>.
    /// </summary>
    public DataOrigin? Origin { get; init; }

    /// <summary>Whether the process runs with administrator rights (reported as <see cref="IHardwareMonitor.IsElevated"/>).</summary>
    public bool IsElevated { get; init; }

    /// <summary>Reads the machine identity. Called once per discovery on a background thread; may be slow and may throw.</summary>
    public Func<MachineInfo>? MachineInfoFactory { get; init; }

    /// <summary>Optional source of AC / suspend / resume notifications. Owned (started, stopped, disposed) by the monitor.</summary>
    public IPowerEventSource? PowerEventSource { get; init; }
}
