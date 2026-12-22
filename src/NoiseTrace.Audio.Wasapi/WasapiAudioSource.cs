using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// Captures a Windows recording device as mono float blocks (<see cref="AudioSourceKind.Microphone"/>,
/// <see cref="DataOrigin.Real"/>).
/// <para>
/// Shared mode (default) runs event-driven at the Windows mix format without resampling and asks for the RAW
/// (unprocessed) stream when the endpoint supports it. Exclusive mode is opt-in through
/// <see cref="AudioCaptureOptions.ExclusiveMode"/>.
/// </para>
/// <para>
/// One supervisor task owns every open and close. When the device disappears, changes its format, stalls, or when
/// the default device changes (sources opened with a null id or with
/// <see cref="AudioCaptureOptions.FollowDefaultDevice"/>), it closes the stream completely and opens a new one:
/// the state goes Running, Recovering, Running; <see cref="AudioSourceStatus.Reconnects"/> is incremented and the first
/// block afterwards carries <see cref="AudioBlockFlags.Discontinuity"/>. <see cref="PushAudioSource.SampleRate"/>,
/// <see cref="PushAudioSource.Device"/> and <see cref="AudioSourceStatus.Format"/> may differ after a recovery.
/// </para>
/// <para>
/// <see cref="PushAudioSource.StartAsync"/> does not throw for audio problems: it completes after the first attempt to
/// open the device, and <see cref="PushAudioSource.Status"/> tells the outcome (Running; Recovering while waiting for
/// a device or for a driver that does not answer; Faulted, e.g. with <see cref="AudioIssue.PermissionDenied"/>, which is never
/// retried by itself).
/// </para>
/// </summary>
public sealed class WasapiAudioSource : PushAudioSource
{
    private const int VolumeSignal = 1 << 16; // next to the DeviceSignals bits
    private static readonly TimeSpan SupervisorStopTimeout = TimeSpan.FromSeconds(5);

    private readonly ICaptureBackend _backend;
    private readonly AudioCaptureOptions _options;
    private readonly CaptureTiming _timing;
    private readonly string? _deviceId;
    private readonly bool _followDefault;
    private volatile Run? _run;

    /// <param name="deviceId">Endpoint id from <see cref="AudioDeviceInfo.Id"/>, or null to follow the system default device.</param>
    /// <param name="options">Capture options; defaults apply when null.</param>
    public WasapiAudioSource(string? deviceId, AudioCaptureOptions? options = null)
        : this(new WasapiCaptureBackend(), deviceId, options ?? new AudioCaptureOptions(), null, CaptureTiming.Default)
    {
    }

    internal WasapiAudioSource(ICaptureBackend backend, string? deviceId, AudioCaptureOptions options, AudioDeviceInfo? known,
        CaptureTiming timing)
        : base(known ?? new AudioDeviceInfo { Id = deviceId ?? "", Name = "" }, known?.MixFormat?.SampleRate ?? 0)
    {
        _backend = backend;
        _options = options;
        _timing = timing;
        _deviceId = string.IsNullOrEmpty(deviceId) ? null : deviceId;
        _followDefault = _deviceId is null || options.FollowDefaultDevice;
        _backend.Signalled += signals => _run?.Notify((int)signals);
    }

    /// <summary>The options this source was opened with.</summary>
    public AudioCaptureOptions Options => _options;

    /// <summary>The capture thread must not allocate: the supervisor publishes the glitch counter instead.</summary>
    protected override bool PublishCountersInline => false;

    /// <inheritdoc />
    protected override async Task OnStartAsync(CancellationToken cancellationToken)
    {
        var run = new Run();
        _run = run;
        run.Supervisor = Task.Run(() => SuperviseAsync(run), CancellationToken.None);
        try
        {
            await run.FirstAttempt.Task.WaitAsync(_timing.OpenTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Windows has not returned from the call yet (a wedged driver). The user has to be able to stop or to choose another
            // microphone meanwhile; when the device answers after all, the supervisor carries on.
            UpdateStatus(s => s.State != AudioSourceState.Starting ? s
                : s with { State = AudioSourceState.Recovering, Issue = AudioIssue.Unknown, Detail = $"The device has not answered for {_timing.OpenTimeout.TotalSeconds:0.#} s." });
        }
    }

    /// <inheritdoc />
    protected override async Task OnStopAsync()
    {
        var run = _run;
        if (run is null) return;
        _run = null;
        run.Cancellation.Cancel();
        try
        {
            await run.Supervisor.WaitAsync(SupervisorStopTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Windows is blocking an open call. The abandoned supervisor sees the cancellation when the call returns,
            // closes what it opened and never delivers a block.
        }
    }

    /// <inheritdoc />
    protected override ValueTask OnDisposeAsync()
    {
        _backend.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task SuperviseAsync(Run run)
    {
        var cancellation = run.Cancellation.Token;
        try
        {
            await SuperviseCoreAsync(run, cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!cancellation.IsCancellationRequested) Fault(AudioIssue.Unknown, $"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            run.FirstAttempt.TrySetResult();
        }
    }

    private async Task SuperviseCoreAsync(Run run, CancellationToken cancellation)
    {
        var target = _deviceId;
        string? previousDeviceId = null; // set once a stream has been running
        var attempt = 0;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            CaptureFailure failure;
            ICaptureStream? stream = null;
            run.TakeSignals(); // Open looks at the current state; what changes from here on must be examined by MonitorAsync
            try
            {
                stream = _backend.Open(target, _options);
                failure = default;
            }
            catch (Exception ex)
            {
                failure = CaptureFailure.FromException(ex, _options.ExclusiveMode, whileRunning: previousDeviceId is not null);
            }

            if (stream is not null)
            {
                using (stream)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Announce(stream, previousDeviceId);
                    previousDeviceId = stream.Device.Id;
                    (failure, var wasStable) = await MonitorAsync(run, stream, cancellation).ConfigureAwait(false);
                    if (wasStable) attempt = 0;
                }
            }

            if (_followDefault && target is not null && failure.Action is (FailureAction.Reopen or FailureAction.WaitForDevice))
            {
                target = null; // the device that was asked for is gone or no longer the default: follow the default from now on
                if (failure.Action == FailureAction.WaitForDevice) continue;
            }

            if (failure.Action is FailureAction.RetryBounded or FailureAction.RetryIndefinitely) attempt++;
            if (failure.Action == FailureAction.Halt ||
                (failure.Action == FailureAction.RetryBounded && attempt > _timing.MaxAttempts))
            {
                cancellation.ThrowIfCancellationRequested();
                Fault(failure.Issue, failure.Detail);
                return;
            }

            var issue = failure.Issue == AudioIssue.DeviceNotFound && previousDeviceId is not null ? AudioIssue.DeviceUnplugged : failure.Issue;
            UpdateStatus(s => s with { State = AudioSourceState.Recovering, Issue = issue, Detail = failure.Detail, LatencyMs = null });
            run.FirstAttempt.TrySetResult();

            switch (failure.Action)
            {
                case FailureAction.Reopen:
                    break;
                case FailureAction.WaitForDevice:
                    attempt = 0;
                    // The slow check covers notifications that were lost because the audio service restarted.
                    if (await run.WaitAsync(_timing.DeviceRecheck, cancellation).ConfigureAwait(false))
                        await Task.Delay(_timing.DeviceSettle, cancellation).ConfigureAwait(false);
                    else
                        _backend.Renew();
                    break;
                default:
                    await Task.Delay(_timing.Backoff(attempt), cancellation).ConfigureAwait(false);
                    if (attempt > 1) _backend.Renew();
                    break;
            }
        }
    }

    /// <summary>Publishes a freshly opened stream and lets it deliver.</summary>
    private void Announce(ICaptureStream stream, string? previousDeviceId)
    {
        var reopened = previousDeviceId is not null;
        var moved = reopened && previousDeviceId != stream.Device.Id;
        var volume = stream.ReadVolume();
        SetDevice(stream.Device);
        SetSampleRate(stream.Format.SampleRate);
        if (reopened) MarkDiscontinuity(countAsGlitch: false);
        UpdateStatus(s => s with
        {
            State = AudioSourceState.Running,
            Issue = moved ? AudioIssue.DefaultDeviceChanged : AudioIssue.None,
            Detail = stream.Note,
            Format = stream.Format,
            RawModeActive = stream.RawModeActive,
            SystemEffectsEnabled = stream.SystemEffectsEnabled,
            EndpointVolume = volume.Scalar,
            EndpointVolumeDb = volume.Decibels,
            EndpointMuted = volume.Muted,
            LatencyMs = stream.LatencyMs,
            Reconnects = s.Reconnects + (reopened ? 1 : 0),
        });
    }

    /// <summary>Watches a running stream until it has to be closed and returns why.</summary>
    private async Task<(CaptureFailure Reason, bool WasStable)> MonitorAsync(Run run, ICaptureStream stream, CancellationToken cancellation)
    {
        void OnVolumeChanged() => run.Notify(VolumeSignal);

        var opened = MonotonicClock.Shared.Now;
        var nextRefresh = opened + _timing.StatusRefresh.TotalSeconds;
        double? defaultCheckDue = null;
        stream.VolumeChanged += OnVolumeChanged;
        try
        {
            _ = stream.Ended.ContinueWith(_ => run.Notify(0), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            stream.Begin(Deliver);
            run.FirstAttempt.TrySetResult();
            while (true)
            {
                await run.WaitAsync(_timing.MonitorTick, cancellation).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                var now = MonotonicClock.Shared.Now;
                var stable = now - opened >= _timing.StableAfter.TotalSeconds;
                var signals = run.TakeSignals();

                if (stream.Ended.IsCompleted)
                {
                    var error = await stream.Ended.ConfigureAwait(false);
                    return (error is null
                        ? new CaptureFailure(FailureAction.RetryBounded, AudioIssue.Unknown, "The capture thread ended unexpectedly.")
                        : CaptureFailure.FromException(error, _options.ExclusiveMode, whileRunning: true), stable);
                }

                if ((signals & VolumeSignal) != 0) PublishVolume(stream);

                if ((signals & (int)DeviceSignals.EndpointsChanged) != 0 && !IsStillActive(stream.Device.Id))
                    return (new CaptureFailure(FailureAction.RetryBounded, AudioIssue.DeviceUnplugged, "The device was disconnected or disabled."), stable);

                if (_followDefault && (signals & (int)DeviceSignals.DefaultChanged) != 0)
                    defaultCheckDue = now + _timing.DefaultDeviceDebounce.TotalSeconds;
                if (defaultCheckDue is { } due && now >= due)
                {
                    defaultCheckDue = null;
                    if (DefaultDeviceId() is { } current && current != stream.Device.Id)
                        return (new CaptureFailure(FailureAction.Reopen, AudioIssue.DefaultDeviceChanged, "The default capture device changed."), stable);
                }

                if (stream.SecondsSinceLastPacket > _timing.StallTimeout.TotalSeconds)
                    return (new CaptureFailure(FailureAction.RetryBounded, AudioIssue.Unknown,
                        $"The device delivered no audio for {_timing.StallTimeout.TotalSeconds:0.#} s."), false);

                if (now >= nextRefresh)
                {
                    nextRefresh = now + _timing.StatusRefresh.TotalSeconds;
                    Refresh(stream);
                }
            }
        }
        finally
        {
            stream.VolumeChanged -= OnVolumeChanged;
        }
    }

    private void Deliver(ReadOnlyMemory<float> samples, double timestamp, AudioBlockFlags flags) => Emit(samples, timestamp, flags);

    private void PublishVolume(ICaptureStream stream)
    {
        var volume = stream.ReadVolume();
        UpdateStatus(s => s with { EndpointVolume = volume.Scalar, EndpointVolumeDb = volume.Decibels, EndpointMuted = volume.Muted });
    }

    /// <summary>Publishes the glitch counter, and the measured latency when it moved noticeably.</summary>
    private void Refresh(ICaptureStream stream)
    {
        var latency = stream.LatencyMs;
        UpdateStatus(s => s.LatencyMs is { } shown && Math.Abs(latency - shown) <= Math.Max(2.0, 0.25 * shown) ? s : s with { LatencyMs = latency });
    }

    private bool IsStillActive(string deviceId)
    {
        try
        {
            return _backend.IsActive(deviceId);
        }
        catch (Exception)
        {
            return true; // cannot tell; if the device is really gone the stream itself will say so
        }
    }

    private string? DefaultDeviceId()
    {
        try
        {
            return _backend.GetDefaultDeviceId();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>State of one Start..Stop cycle. Signals are bits, so the mailbox cannot grow.</summary>
    private sealed class Run
    {
        private readonly SemaphoreSlim _wake = new(0, 1);
        private int _signals;
        private int _wakePending;

        public CancellationTokenSource Cancellation { get; } = new();
        public TaskCompletionSource FirstAttempt { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Supervisor { get; set; } = Task.CompletedTask;

        /// <summary>Never blocks; safe from audio-service callbacks.</summary>
        public void Notify(int signals)
        {
            Interlocked.Or(ref _signals, signals);
            if (Interlocked.Exchange(ref _wakePending, 1) == 0) _wake.Release();
        }

        public int TakeSignals() => Interlocked.Exchange(ref _signals, 0);

        /// <summary>Waits for the next notification; false when the time ran out.</summary>
        public async Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellation)
        {
            if (!await _wake.WaitAsync(timeout, cancellation).ConfigureAwait(false)) return false;
            Volatile.Write(ref _wakePending, 0);
            return true;
        }
    }
}

/// <summary>Time constants of the capture supervisor (shortened in tests).</summary>
internal sealed record CaptureTiming
{
    public static CaptureTiming Default { get; } = new();

    /// <summary>How long a start waits for Windows to open the device.</summary>
    public TimeSpan OpenTimeout { get; init; } = TimeSpan.FromSeconds(8);
    public TimeSpan MonitorTick { get; init; } = TimeSpan.FromMilliseconds(250);
    public TimeSpan StatusRefresh { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>No packet for this long while running means the stream is dead.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>A stream that lasted this long clears the count of failed attempts.</summary>
    public TimeSpan StableAfter { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan DefaultDeviceDebounce { get; init; } = TimeSpan.FromMilliseconds(300);
    /// <summary>Pause between "a device arrived" and opening it.</summary>
    public TimeSpan DeviceSettle { get; init; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan DeviceRecheck { get; init; } = TimeSpan.FromSeconds(10);
    public IReadOnlyList<TimeSpan> BackoffSteps { get; init; } =
    [
        TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
    ];
    public int MaxAttempts { get; init; } = 10;

    /// <summary>Pause before retry number <paramref name="attempt"/> (1-based).</summary>
    public TimeSpan Backoff(int attempt) => BackoffSteps[Math.Clamp(attempt - 1, 0, BackoffSteps.Count - 1)];
}
