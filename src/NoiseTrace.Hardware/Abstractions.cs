using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware;

/// <summary>
/// Source of power-state notifications (AC plugged / unplugged, suspend / resume, display on / off).
/// <see cref="HardwareMonitor"/> stamps every notification with its clock on receipt and forwards it as
/// <see cref="IHardwareMonitor.PowerEventOccurred"/>.
/// </summary>
/// <remarks>
/// Implementations report <b>changes</b> only: the state that exists when <see cref="Start"/> is called is not an
/// event. <see cref="PowerEventReceived"/> may be raised on any thread, including an OS callback thread, so the
/// implementation must not hold locks while raising it.
/// </remarks>
public interface IPowerEventSource : IDisposable
{
    /// <summary>Raised when the power state changes. Handlers must return quickly and must not throw.</summary>
    event Action<PowerEventKind>? PowerEventReceived;

    /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>.</summary>
    bool IsRunning { get; }

    /// <summary>Begins delivering notifications. Idempotent. Must not throw: a source that cannot subscribe
    /// degrades (for example to polling) or stays silent.</summary>
    void Start();

    /// <summary>Stops delivering notifications. Idempotent. No event is raised after this returns, except one that
    /// was already in flight on another thread.</summary>
    void Stop();
}

/// <summary>
/// Optional capability of an <see cref="ITelemetryProvider"/> whose readings depend on how often it is polled:
/// typically rate counters, whose value is the average since the previous poll.
/// </summary>
/// <remarks>
/// <see cref="HardwareMonitor"/> calls <see cref="SetPollInterval"/> on the provider's own thread before polling
/// starts and again whenever the interval changes. After the call made before polling starts the monitor re-reads
/// <see cref="ITelemetryProvider.Sensors"/> so the provider can publish
/// <see cref="SensorDescriptor.AveragingWindowSeconds"/> for interval-averaged sensors. The number, order and ids
/// of the sensors must not change.
/// </remarks>
public interface IPollIntervalAware
{
    /// <summary>Tells the provider the interval at which <see cref="ITelemetryProvider.Poll"/> will be called.</summary>
    void SetPollInterval(TimeSpan interval);
}

/// <summary>Run-time health of one provider, for diagnostics screens and the HwProbe tool.</summary>
/// <param name="Provider">Provider name (<see cref="ITelemetryProvider.Name"/>).</param>
/// <param name="State">Where the provider is in its life cycle.</param>
/// <param name="SensorCount">Sensors the provider discovered (before duplicate suppression).</param>
/// <param name="PublishedSensorCount">Sensors of this provider that are part of <see cref="IHardwareMonitor.Sensors"/>.</param>
/// <param name="InitializeMilliseconds">Duration of the last discovery, NaN when it never completed.</param>
/// <param name="LastPollMilliseconds">Duration of the last completed poll, NaN before the first one.</param>
/// <param name="MaxPollMilliseconds">Longest completed poll since discovery, NaN before the first one.</param>
/// <param name="PollCount">Completed polls (successful or failed).</param>
/// <param name="FailureCount">Polls that threw.</param>
/// <param name="TimeoutCount">Polls that did not return within the poll timeout.</param>
/// <param name="ConsecutiveFailures">Failures and timeouts since the last successful poll.</param>
public sealed record ProviderDiagnostics(
    string Provider,
    ProviderState State,
    int SensorCount,
    int PublishedSensorCount,
    double InitializeMilliseconds,
    double LastPollMilliseconds,
    double MaxPollMilliseconds,
    long PollCount,
    long FailureCount,
    long TimeoutCount,
    int ConsecutiveFailures);

/// <summary>Life-cycle state of a provider inside <see cref="HardwareMonitor"/>.</summary>
public enum ProviderState
{
    /// <summary>Discovery has not been requested yet.</summary>
    NotInitialized,
    /// <summary>Discovery is running (possibly past its timeout).</summary>
    Initializing,
    /// <summary>Discovered and healthy.</summary>
    Ready,
    /// <summary>Discovery threw, or did not finish within the timeout.</summary>
    InitializationFailed,
    /// <summary>The last poll threw or timed out; the provider is being retried with back-off.</summary>
    Faulted,
}
