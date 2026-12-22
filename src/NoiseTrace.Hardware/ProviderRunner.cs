using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware;

/// <summary>
/// Owns one <see cref="ITelemetryProvider"/> and the dedicated thread on which every call into it is made
/// (Initialize, Poll, SetPollInterval, Dispose). This gives the provider thread affinity and lets the monitor walk
/// away from a call that hangs: the monitor waits on <see cref="WaitDone(TimeSpan)"/> with a timeout and simply
/// does not issue another command until the stuck call returns.
/// </summary>
/// <remarks>
/// Threading contract. "Controller" members (everything public except the worker loop) must be called by one thread
/// at a time; the monitor guarantees this with its life-cycle lock and its single poll thread. The command slot and
/// the result fields are handed over through <c>_wake</c> / <c>_done</c>, which also provide the memory barriers.
/// A poll performs no allocation on either side.
/// </remarks>
internal sealed class ProviderRunner
{
    private enum Command
    {
        None,
        Initialize,
        Poll,
        SetInterval,
    }

    private readonly ITelemetryProvider _provider;
    private readonly ILogger _logger;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly ManualResetEventSlim _done = new(true);
    private volatile bool _exitRequested;
    private volatile bool _exited;

    // Command slot: written by the controller before _wake.Set(), read by the worker after _wake.WaitOne().
    private Command _command;
    private TimeSpan _commandInterval;

    // Results: written by the worker before _done.Set(), read by the controller after it observed _done.
    private Exception? _error;
    private ProviderStatus? _reportedStatus;
    private SensorDescriptor?[] _sensors = [];
    private UnavailableSensor[] _unavailable = [];
    private float[] _values = [];
    private long _durationTicks;

    public ProviderRunner(ITelemetryProvider provider, int ordinal, ILogger logger)
    {
        _provider = provider;
        _logger = logger;
        Name = ReadName(provider, ordinal);
        _thread = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "NoiseTrace.Hw." + Name,
        };
        _thread.Start();
    }

    /// <summary>Provider name, captured once (a provider whose Name getter throws gets a positional name).</summary>
    public string Name { get; }

    // ---- controller-side bookkeeping (owned by the monitor) ----

    public ProviderState State { get; set; } = ProviderState.NotInitialized;

    /// <summary>True while an Initialize command is outstanding (possibly past its timeout).</summary>
    public bool InitializePending { get; set; }

    /// <summary>True while a Poll or SetInterval command that timed out is still outstanding (or was, until the
    /// poll thread notices that it has returned).</summary>
    public bool TimedOutPending { get; set; }

    /// <summary>Set by the poll thread for the runners it dispatched in the current tick.</summary>
    public bool Dispatched { get; set; }

    public int ConsecutiveFailures { get; set; }

    /// <summary>Clock time before which a faulted provider is not polled again.</summary>
    public double RetryAt { get; set; }

    /// <summary>Detail code describing the current fault, null when healthy.</summary>
    public string? FaultDetail { get; set; }

    public double InitializeMilliseconds { get; set; } = double.NaN;
    public double LastPollMilliseconds { get; set; } = double.NaN;
    public double MaxPollMilliseconds { get; set; } = double.NaN;
    public long PollCount;
    public long FailureCount;
    public long TimeoutCount;

    // ---- results of the last completed command (valid only while !IsBusy) ----

    public bool IsBusy => !_done.IsSet;

    public bool HasExited => _exited;

    public Exception? Error => _error;

    public ProviderStatus? ReportedStatus => _reportedStatus;

    public SensorDescriptor?[] Sensors => _sensors;

    public UnavailableSensor[] Unavailable => _unavailable;

    public ReadOnlySpan<float> Values => _values;

    public double LastDurationMilliseconds => _durationTicks * 1000.0 / Stopwatch.Frequency;

    public bool SupportsPollInterval => _provider is IPollIntervalAware;

    // ---- commands ----

    public void BeginInitialize() => Begin(Command.Initialize, default);

    public void BeginPoll() => Begin(Command.Poll, default);

    public void BeginSetInterval(TimeSpan interval) => Begin(Command.SetInterval, interval);

    public bool WaitDone(TimeSpan timeout) => _done.Wait(timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout);

    public bool WaitDone(TimeSpan timeout, CancellationToken cancellationToken) =>
        _done.Wait(timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout, cancellationToken);

    /// <summary>
    /// Asks the worker to dispose the provider and end. If a call is stuck, the request takes effect when it returns.
    /// </summary>
    public void RequestExit()
    {
        _exitRequested = true;
        _wake.Set();
    }

    /// <summary>Waits for the worker thread to end. Returns false when it is still stuck inside the provider.</summary>
    public bool Join(TimeSpan timeout)
    {
        if (!_thread.Join(timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout)) return false;
        _wake.Dispose();
        _done.Dispose();
        return true;
    }

    private void Begin(Command command, TimeSpan interval)
    {
        Debug.Assert(_done.IsSet, "A command was issued while the previous one is still running.");
        _done.Reset();
        _command = command;
        _commandInterval = interval;
        _wake.Set();
    }

    private void WorkerLoop()
    {
        try
        {
            while (true)
            {
                _wake.WaitOne();
                if (_exitRequested) break;

                var command = _command;
                _command = Command.None;
                if (command == Command.None) continue;

                var started = Stopwatch.GetTimestamp();
                try
                {
                    Execute(command);
                    _error = null;
                }
                catch (Exception ex)
                {
                    _error = ex;
                }
                _durationTicks = Stopwatch.GetTimestamp() - started;
                _done.Set();
                if (_exitRequested) break;
            }
        }
        finally
        {
            try
            {
                _provider.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Hardware provider {Provider} threw while being disposed.", Name);
            }
            _exited = true;
            // Unblock a controller that is still waiting. The events are disposed by Join, which only does so after
            // this thread has ended, so they are still alive here.
            _done.Set();
        }
    }

    private void Execute(Command command)
    {
        switch (command)
        {
            case Command.Initialize:
                _reportedStatus = _provider.Initialize();
                Snapshot(allowResize: true);
                break;

            case Command.Poll:
                var values = _values;
                // NaN first: whatever the provider does not fill in is "no reading", never a stale or zero value.
                Array.Fill(values, float.NaN);
                _provider.Poll(values);
                break;

            case Command.SetInterval:
                ((IPollIntervalAware)_provider).SetPollInterval(_commandInterval);
                Snapshot(allowResize: false);
                break;
        }
    }

    private void Snapshot(bool allowResize)
    {
        var source = _provider.Sensors;
        var count = source?.Count ?? 0;
        if (!allowResize && count != _sensors.Length)
        {
            // The contract forbids changing the sensor set after discovery; keep the list the samples are aligned with.
            _logger.LogError(
                "Hardware provider {Provider} changed its sensor count from {Old} to {New} after discovery; the change is ignored.",
                Name, _sensors.Length, count);
            return;
        }

        var sensors = new SensorDescriptor?[count];
        for (var i = 0; i < count; i++) sensors[i] = source![i];

        if (allowResize)
        {
            var unavailableSource = _provider.Unavailable;
            var unavailable = new UnavailableSensor[unavailableSource?.Count ?? 0];
            for (var i = 0; i < unavailable.Length; i++) unavailable[i] = unavailableSource![i];
            _unavailable = unavailable;
            if (_values.Length != count) _values = new float[count];
        }
        _sensors = sensors;
    }

    private static string ReadName(ITelemetryProvider provider, int ordinal)
    {
        try
        {
            var name = provider.Name;
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        catch (Exception)
        {
            // Fall through to the positional name: a broken provider must not prevent the monitor from starting.
        }
        return "Provider " + (ordinal + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
