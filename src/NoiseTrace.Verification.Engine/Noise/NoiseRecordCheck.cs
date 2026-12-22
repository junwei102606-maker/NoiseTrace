using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Dsp;
using NoiseTrace.Engine;

namespace NoiseTrace.Verification.Engine.Noise;

/// <summary>Lengths of the noise test, seconds of the host's clock. Tests shorten them.</summary>
public sealed record NoiseTestOptions
{
    public double EnvironmentSeconds { get; init; } = 20;
    public double IdleSeconds { get; init; } = 30;
    public double ActiveSeconds { get; init; } = 45;
    public double RecoverySeconds { get; init; } = 30;
    /// <summary>Between the end of a step of the user and the measurement: the click and the way back to the chair are not measured.</summary>
    public double SettleSeconds { get; init; } = 3;
    /// <summary>How long a load must last before the test goes on by itself.</summary>
    public double DetectSeconds { get; init; } = 8;
    /// <summary>A prompt nobody answers ends the test; the microphone must not stay open for a whole night.</summary>
    public double PatienceSeconds { get; init; } = 1200;

    public const int MaxRounds = 10;

    /// <summary>Measuring time without the time the user needs.</summary>
    public double TotalSeconds(int rounds) =>
        EnvironmentSeconds + IdleSeconds + Math.Clamp(rounds, 1, MaxRounds) * (ActiveSeconds + RecoverySeconds) + (2 + 2 * Math.Clamp(rounds, 1, MaxRounds)) * SettleSeconds;
}

/// <summary>
/// The guided recording: the room, the PC at rest, the PC doing what makes the noise appear, and rest again, the last two as often as asked.
/// What the user suspects decides only the instructions on the screen. The recording gets the same names, labels and ids whatever it is.
/// </summary>
internal sealed class NoiseRecordCheck(ILocalizer localizer, NoiseTestOptions options) : IAdjustableCheck
{
    /// <summary>The same for every noise test, so that not even this says what the user expects.</summary>
    internal const string TestId = "validation";

    public CheckInfo Info { get; } = new()
    {
        Id = "noise.record", Group = CheckGroup.Noise, ExpectedSeconds = options.TotalSeconds(2), Needs = CheckNeeds.Microphone | CheckNeeds.User, Modes = [VerificationMode.Noise],
    };

    /// <summary>With the number of rounds that was asked for.</summary>
    public double ExpectedSeconds(VerificationRequest request) => options.TotalSeconds(request.Rounds);

    public async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        var devices = context.Host.AudioDevices;
        if (devices.MicrophoneAccessAllowed == Tristate.No)
            return context.Result(this, CheckOutcome.PermissionDenied, new("verify.noise.denied"), advice: [new("verify.noise.do.allow")]);
        if (Microphones.Choose(devices, request.MicrophoneId) is not { } microphone)
            return context.Result(this, CheckOutcome.NotConnected, new("verify.noise.noMicrophone"), advice: [new("verify.noise.do.connect")]);

        // Kept apart from the recording from the first moment on.
        context.Update(r => r with { Noise = new NoiseObservation { Suspicion = request.Suspicion, CustomText = request.Suspicion == NoiseSuspicion.Custom ? request.CustomSuspicion : "" } });
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        await using var borrowed = await context.Host.BorrowAudioAsync(cancellationToken).ConfigureAwait(false);
        if (borrowed is null) return context.Result(this, CheckOutcome.NotRun, new("verify.noise.busy"), advice: [new("verify.noise.do.finishRecording")]);

        await using var test = new NoiseRecording(context, options, microphone.Id, localizer.Get("verify.noise.sessionName"));
        context.Set(RunKeys.Monitor, test.Monitor);
        var end = await test.RunAsync(cancellationToken).ConfigureAwait(false);
        if (test.Manifest is { } manifest) context.Update(r => r with { Noise = (r.Noise ?? new NoiseObservation()) with { SessionId = manifest.Id } });

        var numbers = new List<Measurement> { new("noise_seconds", Math.Round(test.Manifest?.DurationSeconds ?? 0, 1), "s"), new("noise_steps", test.StepsDone), new("noise_marks", test.Marks) };
        if (test.Manifest is not null) numbers.AddRange([new("noise_sensors", test.Manifest.SensorCount), new("noise_gaps", test.Gaps)]);
        CheckResult Say(CheckOutcome outcome, string key, string? advice = null) => context.Result(this, outcome, new(key), numbers, advice: advice is null ? [] : [new(advice)]);
        return end switch
        {
            RecordingEnd.Denied => Say(CheckOutcome.PermissionDenied, "verify.noise.denied", "verify.noise.do.allow"),
            RecordingEnd.NoMicrophone => Say(CheckOutcome.NotConnected, test.Manifest is null ? "verify.noise.microphoneGone" : "verify.noise.microphoneGoneKept", "verify.noise.do.connect"),
            RecordingEnd.MicrophoneBusy => Say(CheckOutcome.Failed, "verify.noise.microphoneBusy", "verify.noise.do.closeOthers"),
            RecordingEnd.MicrophoneFailed => Say(CheckOutcome.Failed, "verify.noise.microphoneFailed", "verify.noise.do.replug"),
            RecordingEnd.StorageFailed => Say(CheckOutcome.Failed, test.Manifest is null ? "verify.noise.diskFull" : "verify.noise.diskFullKept", "verify.noise.do.freeSpace"),
            RecordingEnd.TooLittle => Say(CheckOutcome.NotRun, "verify.noise.tooLittle", "verify.noise.do.again"),
            _ when test.IsSilent => Say(CheckOutcome.Attention, "verify.noise.silent", "verify.noise.do.microphoneLevel"),
            _ when test.Gaps > 0 => Say(CheckOutcome.Attention, "verify.noise.gaps", "verify.noise.do.closeOthers"),
            _ => context.Result(this, CheckOutcome.Passed, new(request.KeepAudio ? "verify.noise.recordedWithSound" : "verify.noise.recorded"), numbers),
        };
    }
}

internal enum RecordingEnd { Complete, TooLittle, Denied, NoMicrophone, MicrophoneBusy, MicrophoneFailed, StorageFailed }

/// <summary>
/// One guided recording from opening the microphone to the finished session. Disposing it closes everything; a recording that was not finished
/// by then is deleted.
/// </summary>
internal sealed class NoiseRecording : IAsyncDisposable
{
    private readonly CheckContext _context;
    private readonly NoiseTestOptions _options;
    private readonly string _microphoneId, _name;
    private readonly IHardwareMonitor _hardware;
    private readonly SessionRecording _recording;
    private readonly StepWatch _watch;
    private readonly int _rounds;
    private readonly double _total;
    private double _done;           // measuring time that lies behind
    private double _quietSince = double.NaN;
    private bool _startedHardware;
    private LocalizedText? _activity;

    public NoiseRecording(CheckContext context, NoiseTestOptions options, string microphoneId, string name)
    {
        (_context, _options, _microphoneId, _name) = (context, options, microphoneId, name);
        _hardware = context.Host.Hardware;
        _recording = new SessionRecording(context.Host.Sessions, Monitor, () => _hardware, context.Host.Clock);
        _watch = new StepWatch(_hardware, context.Host.Clock, options.DetectSeconds);
        _rounds = Math.Clamp(context.Request.Rounds, 1, NoiseTestOptions.MaxRounds);
        _total = options.TotalSeconds(_rounds);
    }

    public AudioMonitor Monitor { get; } = new();
    /// <summary>The finished session, or null when there was too little for one.</summary>
    public SessionManifest? Manifest { get; private set; }
    public int StepsDone { get; private set; }
    public int Marks { get; private set; }
    public long Gaps { get; private set; }
    public bool IsSilent { get; private set; }

    private IClock Clock => _context.Host.Clock;
    private NoiseSuspicion Suspicion => _context.Request.Suspicion;

    public async Task<RecordingEnd> RunAsync(CancellationToken cancellationToken)
    {
        var end = RecordingEnd.Complete;
        try
        {
            await _hardware.InitializeAsync(cancellationToken).ConfigureAwait(false);
            if (!_hardware.IsRunning)
            {
                _startedHardware = true;
                await _hardware.StartAsync(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
            await OpenAsync(resumed: false, cancellationToken).ConfigureAwait(false);
            _recording.Start(new RecordingRequest { Kind = SessionKind.GuidedTest, GuidedTestId = NoiseRecordCheck.TestId, Name = _name, SaveAudio = _context.Request.KeepAudio });
            await FollowStepsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (RecordingEndedException e)
        {
            end = e.End;
        }
        catch
        {
            await _recording.DiscardAsync().ConfigureAwait(false); // cancelled, or something unexpected: nothing stays behind
            throw;
        }

        // Without both situations there is nothing to compare, and half a recording in the library helps nobody.
        if (!_measured.Contains(SessionConditions.Idle) || !_measured.Contains(SessionConditions.Active))
        {
            await _recording.DiscardAsync().ConfigureAwait(false);
            return end == RecordingEnd.Complete ? RecordingEnd.TooLittle : end;
        }
        CountGaps();
        _recording.CancelSegment(); // a step that was cut off is not a measurement of its situation
        try
        {
            Manifest = await _recording.StopAsync(_name).ConfigureAwait(false);
        }
        catch (IOException)
        {
            return RecordingEnd.StorageFailed; // what had been written is completed at the next start
        }
        return end;
    }

    private readonly HashSet<string> _measured = [];

    /// <summary>The counters start anew with every opening of the microphone.</summary>
    private void CountGaps() => Gaps += Monitor.DroppedBlocks + Monitor.Status.Glitches;

    private async Task FollowStepsAsync(CancellationToken cancellationToken)
    {
        var charger = Suspicion == NoiseSuspicion.Charger;
        if (await StepAsync(SessionConditions.Environment, "environment", _options.EnvironmentSeconds, canSkip: true, null, null, cancellationToken).ConfigureAwait(false) == StepEnd.GaveUp) return;
        var idle = await StepAsync(SessionConditions.Idle, charger ? "idle.Charger" : _measured.Count > 0 ? "idle" : "idle.first", _options.IdleSeconds, canSkip: false,
            charger ? () => _watch.Charger == false : null, charger ? () => _watch.Charger != true : null, cancellationToken).ConfigureAwait(false);
        if (idle != StepEnd.Measured) return;
        for (var round = 1; round <= _rounds; round++)
        {
            _watch.Remember();
            var again = round > 1 ? ".again" : "";
            var active = await StepAsync(SessionConditions.Active, "active." + Suspicion + again, _options.ActiveSeconds, canSkip: round > 1,
                Suspicion is NoiseSuspicion.Unknown or NoiseSuspicion.Custom or NoiseSuspicion.NormalPc ? null : () => _watch.HasBegun(Suspicion),
                charger ? () => _watch.Charger != false : null, cancellationToken).ConfigureAwait(false);
            if (active != StepEnd.Measured) return;
            var recovery = await StepAsync(SessionConditions.Recovery, charger ? "recovery.Charger" : "recovery", _options.RecoverySeconds, canSkip: true,
                charger ? () => _watch.Charger == false : null, charger ? () => _watch.Charger != true : null, cancellationToken).ConfigureAwait(false);
            if (recovery != StepEnd.Measured) return;
        }
    }

    private enum StepEnd { Measured, Skipped, GaveUp }

    /// <summary>One situation: tell the user what to do, wait until it is done, let it settle, and measure.</summary>
    /// <param name="condition">Name in the recording.</param>
    /// <param name="text">Which instruction is shown. Never stored.</param>
    /// <param name="seconds">Measuring time.</param>
    /// <param name="canSkip">Whether the test makes sense without it.</param>
    /// <param name="noticed">Tells that the step has been done, where the readings can show it.</param>
    /// <param name="holds">Tells that the situation still lasts; when it ends too early, the step is repeated.</param>
    /// <param name="cancellationToken">Ends everything.</param>
    private async Task<StepEnd> StepAsync(string condition, string text, double seconds, bool canSkip, Func<bool>? noticed, Func<bool>? holds, CancellationToken cancellationToken)
    {
        var label = new LocalizedText("verify.noise.condition." + condition);
        while (true)
        {
            _activity = new("verify.noise.activity.waiting");
            var detects = noticed is not null && _watch.CanNotice(Suspicion);
            var answer = await AskAsync(new VerificationPrompt
            {
                Id = "noise." + condition, Kind = PromptKind.Instruction, Title = new($"verify.noise.step.{text}.title"), Text = new($"verify.noise.step.{text}.text"), CanSkip = canSkip, DetectsItself = detects,
            }, detects ? noticed : null, _options.PatienceSeconds, cancellationToken).ConfigureAwait(false);
            if (answer is null) return StepEnd.GaveUp;
            if (answer.Skipped) return StepEnd.Skipped;

            _activity = new("verify.noise.activity.settling");
            await PassAsync(_options.SettleSeconds, null, cancellationToken).ConfigureAwait(false);
            while (!_recording.BeginSegment(condition, label)) await PassAsync(0.1, null, cancellationToken).ConfigureAwait(false); // no sound has arrived yet
            _activity = new("verify.noise.activity.measuring", label);
            if (await MeasureAsync(condition, label, seconds, holds, cancellationToken).ConfigureAwait(false))
            {
                _recording.EndSegment();
                IsSilent |= Monitor.Meter.Latest.Presence == SignalPresence.None;
                _measured.Add(condition);
                StepsDone++;
                _done += seconds + _options.SettleSeconds;
                return StepEnd.Measured;
            }
            _recording.CancelSegment(); // two situations in one measurement would say nothing about either
        }
    }

    /// <summary>Measures while the user can say "I hear it now" as often as he likes. False when the situation ended too early.</summary>
    private async Task<bool> MeasureAsync(string condition, LocalizedText label, double seconds, Func<bool>? holds, CancellationToken cancellationToken)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var started = _recording.Elapsed;
        var marking = condition == SessionConditions.Environment ? Task.CompletedTask : MarkAsync(condition, label, started + seconds, over.Token);
        var kept = await PassAsync(seconds, holds, cancellationToken).ConfigureAwait(false);
        await over.CancelAsync().ConfigureAwait(false);
        await marking.ConfigureAwait(false);
        return kept;
    }

    private async Task MarkAsync(string condition, LocalizedText label, double end, CancellationToken over)
    {
        try
        {
            while (true)
            {
                var reply = await _context.AskAsync(new VerificationPrompt
                {
                    Id = $"noise.{condition}.mark", Kind = PromptKind.Choice, Title = new("verify.noise.mark.title", label), Text = new("verify.noise.mark.text"),
                    Options = [new PromptOption("heard", new("verify.noise.mark.heard"))], CanSkip = false, Seconds = Math.Max(0, end - _recording.Elapsed),
                }, over).ConfigureAwait(false);
                if (reply.OptionId != "heard") return;
                if (_recording.AddEvent(EventKind.NoiseStarted)) Marks++;
            }
        }
        catch (OperationCanceledException)
        {
            // The measurement has ended, and the prompt with it.
        }
    }

    // ------------------------------------------------------------------ waiting, always with an eye on the microphone

    /// <summary>Null when nobody answered for a long time.</summary>
    private async Task<PromptReply?> AskAsync(VerificationPrompt prompt, Func<bool>? noticed, double patience, CancellationToken cancellationToken)
    {
        using var done = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var asking = _context.AskAsync(prompt, done.Token);
        var since = Clock.Now;
        PromptReply? early = null;
        var gaveUp = false;
        try
        {
            while (!asking.IsCompleted && early is null && !gaveUp)
            {
                await LookAsync(mayPause: true, asking, cancellationToken).ConfigureAwait(false);
                if (noticed?.Invoke() == true) early = PromptReply.Continue;
                gaveUp = Clock.Now - since > patience;
            }
        }
        finally
        {
            await done.CancelAsync().ConfigureAwait(false);
        }
        try
        {
            var reply = await asking.ConfigureAwait(false);
            return reply;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return early; // the prompt has gone because the step was done, or because nobody is there
        }
    }

    /// <summary>Lets time pass while sound is recorded. False as soon as the situation no longer holds.</summary>
    private async Task<bool> PassAsync(double seconds, Func<bool>? holds, CancellationToken cancellationToken)
    {
        var start = Clock.Now;
        while (Clock.Now - start < seconds)
        {
            await LookAsync(mayPause: false, Task.Delay(50, cancellationToken), cancellationToken, holds is null && seconds > 1 ? Clock.Now - start : 0).ConfigureAwait(false);
            if (holds is not null && !holds()) return false;
        }
        return true;
    }

    /// <summary>One look at everything that can go wrong, several times per second.</summary>
    private async Task LookAsync(bool mayPause, Task wake, CancellationToken cancellationToken, double ahead = 0)
    {
        await Task.WhenAny(wake, Task.Delay(100, cancellationToken)).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (mayPause && _context.WaitWhilePausedAsync(cancellationToken) is { IsCompletedSuccessfully: false } pause)
        {
            // While the test is paused, the microphone is really closed. The recording goes on afterwards with a gap that is marked as such.
            CountGaps();
            await Monitor.StopAsync().ConfigureAwait(false);
            _context.Report(_done / _total, _activity);
            await pause.ConfigureAwait(false);
            await OpenAsync(resumed: true, cancellationToken).ConfigureAwait(false);
        }
        _context.Report(Math.Min(0.99, (_done + ahead) / _total), _activity, Monitor.Meter.Latest.FastRmsDb);
        switch (_recording.Interruption)
        {
            case RecordingInterruption.StorageFailed: throw new RecordingEndedException(RecordingEnd.StorageFailed);
            case RecordingInterruption.SampleRateChanged: throw new RecordingEndedException(RecordingEnd.NoMicrophone);
        }
        // A microphone that is plugged in again within a few seconds goes on by itself.
        var status = Monitor.Status;
        if (status.State == AudioSourceState.Running) _quietSince = double.NaN;
        else if (double.IsNaN(_quietSince)) _quietSince = Clock.Now;
        else if (status.State is AudioSourceState.Faulted or AudioSourceState.Stopped || Clock.Now - _quietSince > 15) throw new RecordingEndedException(EndOf(status.Issue));
    }

    private async Task OpenAsync(bool resumed, CancellationToken cancellationToken)
    {
        await Monitor.StartAsync(() =>
        {
            var source = _context.Host.AudioDevices.Open(_microphoneId, new AudioCaptureOptions());
            return resumed ? new ResumedSource(source) : source;
        }, cancellationToken).ConfigureAwait(false);
        if (Monitor.Status is { State: not AudioSourceState.Running } status) throw new RecordingEndedException(EndOf(status.Issue));
    }

    private static RecordingEnd EndOf(AudioIssue issue) => issue switch
    {
        AudioIssue.PermissionDenied => RecordingEnd.Denied,
        AudioIssue.DeviceInUseExclusively => RecordingEnd.MicrophoneBusy,
        AudioIssue.FormatNotSupported or AudioIssue.Unknown => RecordingEnd.MicrophoneFailed,
        _ => RecordingEnd.NoMicrophone,
    };

    public async ValueTask DisposeAsync()
    {
        _watch.Dispose();
        await _recording.DiscardAsync().ConfigureAwait(false); // nothing when it was finished
        await Monitor.DisposeAsync().ConfigureAwait(false);
        _context.Report(double.NaN); // the level disappears from the display: nobody listens any more
        if (_startedHardware) await _hardware.StopAsync().ConfigureAwait(false);
    }

    private sealed class RecordingEndedException(RecordingEnd end) : Exception
    {
        public RecordingEnd End { get; } = end;
    }

    /// <summary>
    /// A microphone that was opened again in the middle of a recording. Its first block is marked as coming after a gap; otherwise the time in
    /// between would seem not to have passed.
    /// </summary>
    private sealed class ResumedSource(IAudioSource inner) : IAudioSource
    {
        private AudioBlockHandler? _handlers;
        private bool _passed;

        public AudioDeviceInfo Device => inner.Device;
        public int SampleRate => inner.SampleRate;
        public AudioSourceStatus Status => inner.Status;
        public event Action<AudioSourceStatus>? StatusChanged { add => inner.StatusChanged += value; remove => inner.StatusChanged -= value; }
        public event AudioBlockHandler? BlockAvailable
        {
            add
            {
                if (_handlers is null) inner.BlockAvailable += Pass;
                _handlers += value;
            }
            remove
            {
                _handlers -= value;
                if (_handlers is null) inner.BlockAvailable -= Pass;
            }
        }
        public Task StartAsync(CancellationToken cancellationToken = default) => inner.StartAsync(cancellationToken);
        public Task StopAsync() => inner.StopAsync();
        public ValueTask DisposeAsync() => inner.DisposeAsync();

        private void Pass(in AudioBlock block)
        {
            var flags = _passed ? block.Flags : block.Flags | AudioBlockFlags.Discontinuity;
            _passed = true;
            _handlers?.Invoke(new AudioBlock(block.Samples, block.SampleRate, block.Timestamp, block.SampleIndex, flags));
        }
    }
}

/// <summary>
/// Notices from the readings that a step has been done: the charger, a load, a busy disk. A sensor that is missing notices nothing; then the
/// user says so. What is noticed only moves the test on; it is not stored, because the readings themselves are.
/// </summary>
internal sealed class StepWatch : IDisposable
{
    private const double LoadRise = 25, DiskRise = 20;
    private readonly IHardwareMonitor _hardware;
    private readonly IClock _clock;
    private readonly double _hold;
    private readonly Lock _gate = new();
    private readonly List<TelemetrySample> _samples = [];
    private readonly Dictionary<SensorRole, double> _rest = [];

    public StepWatch(IHardwareMonitor hardware, IClock clock, double hold)
    {
        (_hardware, _clock, _hold) = (hardware, clock, hold);
        hardware.SampleAvailable += OnSample;
    }

    /// <summary>Whether external power is connected; null on a PC without a battery, where the value says nothing.</summary>
    public bool? Charger => double.IsNaN(Latest(SensorRole.BatteryLevel)) || Latest(SensorRole.AcOnline) is var ac && double.IsNaN(ac) ? null : ac >= 0.5;

    /// <summary>Takes the present state as the one at rest, unless the PC has been quieter before: after the first round it may still be busy.</summary>
    public void Remember()
    {
        foreach (var role in new[] { SensorRole.CpuLoad, SensorRole.GpuLoad, SensorRole.DiskActivity })
            if (Median(role, 15) is var now && !(_rest.TryGetValue(role, out var before) && before <= now)) _rest[role] = now;
    }

    public bool CanNotice(NoiseSuspicion suspicion) => suspicion == NoiseSuspicion.Charger ? Charger is not null : RolesOf(suspicion).Any(r => !double.IsNaN(Latest(r)));

    /// <summary>Whether what makes the noise appear has begun and has lasted for some seconds.</summary>
    public bool HasBegun(NoiseSuspicion suspicion) =>
        suspicion == NoiseSuspicion.Charger ? Charger == true
        : RolesOf(suspicion).Any(role => _rest.TryGetValue(role, out var rest) && !double.IsNaN(rest) && Lasts(role, rest + (role == SensorRole.DiskActivity ? DiskRise : LoadRise)));

    public void Dispose() => _hardware.SampleAvailable -= OnSample;

    private static SensorRole[] RolesOf(NoiseSuspicion suspicion) => suspicion switch
    {
        NoiseSuspicion.GpuWhine => [SensorRole.GpuLoad],
        NoiseSuspicion.PowerSupply or NoiseSuspicion.Fan or NoiseSuspicion.Pump => [SensorRole.GpuLoad, SensorRole.CpuLoad],
        NoiseSuspicion.HardDisk => [SensorRole.DiskActivity],
        _ => [],
    };

    private void OnSample(TelemetrySample sample)
    {
        lock (_gate)
        {
            _samples.Add(sample);
            _samples.RemoveAll(s => s.Time < sample.Time - 60);
        }
    }

    /// <summary>The highest value of all sensors with a role, so that a second graphics card at rest does not hide the busy one.</summary>
    private double Value(TelemetrySample sample, SensorRole role)
    {
        var best = double.NaN;
        var sensors = _hardware.Sensors;
        for (var i = 0; i < sensors.Count && i < sample.Values.Length; i++)
            if (sensors[i].Role == role && float.IsFinite(sample.Values[i]) && !(sample.Values[i] <= best)) best = sample.Values[i];
        return best;
    }

    private double Latest(SensorRole role)
    {
        lock (_gate) return _samples.Count == 0 ? double.NaN : Value(_samples[^1], role);
    }

    private double Median(SensorRole role, double seconds)
    {
        lock (_gate)
        {
            var values = _samples.Where(s => s.Time > _clock.Now - seconds).Select(s => Value(s, role)).Where(double.IsFinite).Order().ToArray();
            return values.Length == 0 ? double.NaN : values[values.Length / 2];
        }
    }

    private bool Lasts(SensorRole role, double above)
    {
        lock (_gate)
        {
            var from = _clock.Now - _hold;
            var recent = _samples.Where(s => s.Time > from).ToList();
            return recent.Count >= 3 && recent[^1].Time - recent[0].Time > 0.6 * _hold && recent.All(s => Value(s, role) > above);
        }
    }
}
