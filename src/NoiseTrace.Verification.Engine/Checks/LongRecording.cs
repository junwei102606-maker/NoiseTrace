using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Engine;

namespace NoiseTrace.Verification.Engine;

/// <summary>What the user did, or did not do, during a recording. Times are clock seconds.</summary>
/// <param name="End">How the prompt ended.</param>
/// <param name="Asked">When the prompt appeared.</param>
/// <param name="From">Start of the stretch that counts.</param>
/// <param name="To">End of it.</param>
internal sealed record UserStep(PromptEnd End, double Asked, double From, double To)
{
    public bool Done => End is PromptEnd.Noticed or PromptEnd.Continued;
}

/// <summary>What a recording is to contain besides the sound.</summary>
[Flags]
internal enum RecordingSteps { None = 0, Work = 1, Background = 2, LoadChange = 4 }

/// <summary>
/// One recording that answers many questions: continuity, clocks, alignment with the readings, load, storing, and the steps in which the user
/// helps. It is made by the first check that needs it and contains the steps of all the others that are planned, so that nobody waits for the
/// same thing twice. Without a microphone only the readings are taken.
/// <para>The sound goes into the library for this run only, is compared and exported, and is deleted at the end.</para>
/// </summary>
internal sealed class LongRecording
{
    public const string Key = "audio.recording";

    /// <summary>
    /// A step of the user counts for twenty seconds: enough for two dozen readings and for seeing whether sound is lost. Nobody has to wait longer
    /// with a hidden window or a running game.
    /// </summary>
    private const double StepSeconds = 20;
    /// <summary>Quiet stretch before the first step, to know what the PC does without it.</summary>
    private const double QuietSeconds = 15;

    public bool HasSound => Sound is { } s && s.Timeline.Blocks > 0;
    public SoundCollector? Sound { get; private set; }
    /// <summary>Latest status before the microphone was closed.</summary>
    public AudioSourceStatus Status { get; private set; } = new();
    /// <summary>The recording ended before its time because the microphone was gone.</summary>
    public bool EndedEarly { get; private set; }
    public long Dropped { get; private set; }
    public double Wanted { get; private set; }
    public double Start { get; private set; }
    public double End { get; private set; }
    public IReadOnlyList<SensorDescriptor> Sensors { get; private set; } = [];
    public Reading[] Readings { get; private set; } = [];
    public double ReadingInterval { get; private set; } = 1;

    /// <summary>The recording in the library; null when nothing was stored.</summary>
    public SessionManifest? Manifest { get; private set; }
    public RecorderTap? Tap { get; private set; }
    /// <summary>Why storing ended early: type and code.</summary>
    public string? StorageError { get; private set; }
    public bool DiskFull { get; private set; }

    public List<(double Start, double End)> Work { get; } = [];
    public UserStep? Background { get; private set; }
    public UserStep? LoadChange { get; private set; }
    public ProcessUsage UsageAtStart { get; private set; }
    public ProcessUsage UsageAtEnd { get; private set; }

    /// <summary>
    /// Records unless a check before has done so. The second value is the result to return when the microphone does not deliver.
    /// </summary>
    /// <param name="check">The check that asks.</param>
    /// <param name="context">Its context.</param>
    /// <param name="options">Lengths.</param>
    /// <param name="services">What else is needed.</param>
    /// <param name="seconds">How long; steps of the user can make it longer.</param>
    /// <param name="own">Steps this check needs; those of checks planned for later are added.</param>
    /// <param name="needsSound">False when the readings alone are of use as well.</param>
    /// <param name="cancellationToken">Ends the recording.</param>
    public static async Task<(LongRecording? Recording, CheckResult? Trouble)> GetAsync(EngineCheck check, CheckContext context, EngineCheckOptions options, EngineServices services,
        double seconds, RecordingSteps own, bool needsSound, CancellationToken cancellationToken)
    {
        if (context.Get<LongRecording>(Key) is { } known && (known.HasSound || !needsSound) && Contains(known, own)) return (known, null);
        if (needsSound && context.Get<object>(Key + ".trouble") is not null) return (null, Microphones.NotAgain(check, context));
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var planned = context.Run.Checks.Where(c => c.Summary.Key == VerificationRunner.NotReachedKey).Select(c => c.Id).ToHashSet();
        var steps = own;
        if (planned.Contains("audio.sync")) steps |= RecordingSteps.Work;
        if (planned.Contains("performance.background")) steps |= RecordingSteps.Background;
        if (planned.Contains("load.change")) steps |= RecordingSteps.LoadChange;

        // Asks for the microphone only when that is certain to be welcome: it is there, allowed, and not in use by a recording of the user.
        var withSound = needsSound || context.Host.AudioDevices.MicrophoneAccessAllowed != Tristate.No && Microphones.Choose(context.Host.AudioDevices, context.Request.MicrophoneId) is not null
            && await context.Host.BorrowAudioAsync(cancellationToken).ConfigureAwait(false) is not null;
        if (!withSound) steps &= ~(RecordingSteps.Work | RecordingSteps.Background); // both are about the sound
        var recording = new LongRecording();
        var trouble = await recording.RecordAsync(check, context, options, services, seconds, steps, withSound, needsSound, cancellationToken).ConfigureAwait(false);
        if (trouble is not null)
        {
            context.Set(Key + ".trouble", trouble);
            return (null, trouble);
        }
        context.Set(Key, recording);
        return (recording, null);
    }

    private static bool Contains(LongRecording r, RecordingSteps steps) =>
        (!steps.HasFlag(RecordingSteps.Work) || r.Work.Count > 0) && (!steps.HasFlag(RecordingSteps.Background) || r.Background is not null) && (!steps.HasFlag(RecordingSteps.LoadChange) || r.LoadChange is not null);

    private async Task<CheckResult?> RecordAsync(EngineCheck check, CheckContext context, EngineCheckOptions options, EngineServices services, double seconds, RecordingSteps steps,
        bool withSound, bool needsSound, CancellationToken cancellationToken)
    {
        var clock = context.Host.Clock;
        Wanted = seconds;
        context.Report(0.01, new LocalizedText(withSound ? "verify.doing.openMicrophone" : "verify.doing.readings"));
        await using var watch = await TelemetryWatch.StartAsync(context, cancellationToken).ConfigureAwait(false);
        ReadingInterval = context.Host.Hardware.Interval.TotalSeconds;
        OpenMicrophone? microphone = null;
        SessionRecording? session = null;
        using var stopSteps = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var user = Task.CompletedTask;
        try
        {
            if (withSound)
            {
                microphone = await OpenMicrophone.OpenAsync(context, context.Request.MicrophoneId, new AudioCaptureOptions(), cancellationToken).ConfigureAwait(false);
                var sound = await microphone.WaitForSoundAsync(options.OpenSeconds, cancellationToken).ConfigureAwait(false);
                if (Microphones.Trouble(check, context, microphone.Status, sound) is { } trouble)
                {
                    if (needsSound) return trouble;
                    await microphone.DisposeAsync().ConfigureAwait(false);
                    microphone = null;
                }
                else
                {
                    Sound = microphone.Collector;
                    session = StartSession(context, microphone, services);
                }
            }
            UsageAtStart = ProcessUsage.Read();
            Start = clock.Now;
            user = StepsAsync(context, options, services, watch, session, steps, seconds, stopSteps.Token);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var passed = clock.Now - Start;
                if (passed >= seconds && user.IsCompleted) break;
                if (microphone is not null)
                {
                    Status = Remember(Status, microphone.Status);
                    Dropped = Math.Max(Dropped, microphone.Monitor.DroppedBlocks);
                    if (microphone.Status.State is AudioSourceState.Faulted or AudioSourceState.Stopped)
                    {
                        EndedEarly = passed < seconds;
                        break;
                    }
                }
                var left = Math.Max(0, seconds - passed);
                var minutes = $"{(int)(left / 60)}:{(int)left % 60:00}";
                context.Report(Math.Min(0.98, passed / seconds), left > 0 ? new LocalizedText(microphone is null ? "verify.doing.watch" : "verify.doing.record", minutes) : new LocalizedText("verify.doing.lastStep"),
                    microphone?.LevelDb ?? double.NaN);
                await Waiting.TickAsync(cancellationToken).ConfigureAwait(false);
            }
            End = clock.Now;
            await stopSteps.CancelAsync().ConfigureAwait(false);
            await user.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            cancellationToken.ThrowIfCancellationRequested();
            if (user.IsFaulted) await user.ConfigureAwait(false); // a prompt that only ended with the recording is no error, everything else is
            UsageAtEnd = ProcessUsage.Read();
            if (session is not null) await FinishSessionAsync(session).ConfigureAwait(false);
        }
        finally
        {
            // No prompt stays, no work goes on. Then in this order: no more sound, then the recording. What it has written is deleted with the library of this run.
            await stopSteps.CancelAsync().ConfigureAwait(false);
            await user.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (microphone is not null) await microphone.DisposeAsync().ConfigureAwait(false);
            if (session is not null) await AbandonAsync(session).ConfigureAwait(false);
        }
        Sensors = watch.Sensors;
        Readings = watch.Readings;
        return null;
    }

    /// <summary>A stopped or reopened source starts counting again; the largest numbers are the ones that count.</summary>
    private static AudioSourceStatus Remember(AudioSourceStatus old, AudioSourceStatus now) =>
        now with { Glitches = Math.Max(old.Glitches, now.Glitches), Reconnects = Math.Max(old.Reconnects, now.Reconnects) };

    private SessionRecording? StartSession(CheckContext context, OpenMicrophone microphone, EngineServices services)
    {
        try
        {
            var library = TemporaryLibrary.For(context);
            var session = new SessionRecording(library, microphone.Monitor, () => context.Host.Hardware, context.Host.Clock);
            session.Start(new RecordingRequest { Name = services.SessionName, SaveAudio = true });
            Tap = library.LastTap;
            return session;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Fail(e); // the measurements of the sound go on without a file
            return null;
        }
    }

    private async Task FinishSessionAsync(SessionRecording session)
    {
        if (session.Interruption == RecordingInterruption.StorageFailed && Tap?.Fault is { } fault) Fail(fault);
        try
        {
            Manifest = await session.StopAsync().ConfigureAwait(false);
            if (Tap?.Fault is { } late) Fail(late);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Fail(e);
        }
    }

    private void Fail(Exception e)
    {
        StorageError ??= ErrorText.Of(e);
        DiskFull |= ErrorText.IsDiskFull(e);
    }

    private static async Task AbandonAsync(SessionRecording session)
    {
        try
        {
            await session.DiscardAsync().ConfigureAwait(false); // does nothing after a normal end
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The library of this run deletes it at the end.
        }
    }

    // ------------------------------------------------------------------ steps

    private async Task StepsAsync(CheckContext context, EngineCheckOptions options, EngineServices services, TelemetryWatch watch, SessionRecording? session, RecordingSteps steps, double seconds, CancellationToken cancellationToken)
    {
        if (steps == RecordingSteps.None) return;
        var clock = context.Host.Clock;
        await Waiting.UntilAsync(clock, Math.Min(QuietSeconds, seconds * 0.2), null, cancellationToken).ConfigureAwait(false);
        if (steps.HasFlag(RecordingSteps.Work))
        {
            session?.AddEvent(EventKind.LoadStarted, origin: EventOrigin.Automatic);
            for (var i = 0; i < 3; i++)
            {
                var from = clock.Now;
                await OneCoreAsync(clock, options.WorkSeconds, cancellationToken).ConfigureAwait(false);
                Work.Add((from, clock.Now));
                await Waiting.UntilAsync(clock, options.WorkSeconds * 1.5, null, cancellationToken).ConfigureAwait(false);
            }
            session?.AddEvent(EventKind.LoadStopped, origin: EventOrigin.Automatic);
            await Waiting.UntilAsync(clock, 3, null, cancellationToken).ConfigureAwait(false);
        }
        var length = Math.Min(StepSeconds, options.StepSeconds);
        if (steps.HasFlag(RecordingSteps.Background)) Background = await BackgroundStepAsync(context, services, options, length, cancellationToken).ConfigureAwait(false);
        if (steps.HasFlag(RecordingSteps.LoadChange)) LoadChange = await LoadStepAsync(context, options, watch, session, length, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A few seconds of ordinary arithmetic on one core: what opening a web page costs. No stress test.</summary>
    private static Task OneCoreAsync(IClock clock, double seconds, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var fft = new Fft(4096);
        float[] x = new float[4096], re = new float[fft.BinCount], im = new float[fft.BinCount];
        x[1] = 1;
        for (var start = clock.Now; clock.Now - start < seconds;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            fft.Forward(x, re, im);
        }
    }, cancellationToken);

    private static VerificationPrompt Prompt(string id, bool detects) =>
        new() { Id = id, Kind = PromptKind.Instruction, Title = new($"verify.prompt.{id}.title"), Text = new($"verify.prompt.{id}.text"), DetectsItself = detects };

    private static async Task<UserStep> BackgroundStepAsync(CheckContext context, EngineServices services, EngineCheckOptions options, double length, CancellationToken cancellationToken)
    {
        var clock = context.Host.Clock;
        var asked = clock.Now;
        if (services.IsMinimized is not { } minimized)
        {
            // Nothing tells whether the window is hidden, so the user says when it was: "minimise, wait, come back, continue".
            var reply = await context.AskUntilAsync(Prompt("background.wait", detects: false), null, options.PromptSeconds, cancellationToken).ConfigureAwait(false);
            return new UserStep(reply, asked, asked, clock.Now);
        }
        var end = await context.AskUntilAsync(Prompt("background", detects: true), minimized, options.PromptSeconds, cancellationToken).ConfigureAwait(false);
        var from = clock.Now;
        if (end == PromptEnd.Noticed) await Waiting.UntilAsync(clock, length, () => !minimized(), cancellationToken).ConfigureAwait(false);
        return new UserStep(end, asked, from, clock.Now);
    }

    private async Task<UserStep> LoadStepAsync(CheckContext context, EngineCheckOptions options, TelemetryWatch watch, SessionRecording? session, double length, CancellationToken cancellationToken)
    {
        var clock = context.Host.Clock;
        var asked = clock.Now;
        var before = new LoadBaseline(watch.Sensors, watch.Readings, Start, asked, Work);
        var end = await context.AskUntilAsync(Prompt("load", detects: before.CanNotice), () => before.HasRisen(watch.Readings), options.PromptSeconds, cancellationToken).ConfigureAwait(false);
        var from = clock.Now;
        if (end is PromptEnd.Noticed or PromptEnd.Continued)
        {
            session?.AddEvent(EventKind.LoadStarted, origin: EventOrigin.Automatic);
            await Waiting.UntilAsync(clock, length, null, cancellationToken).ConfigureAwait(false);
        }
        return new UserStep(end, asked, from, clock.Now);
    }
}

/// <summary>What the load was before the user started something, and whether it has risen since.</summary>
internal sealed class LoadBaseline
{
    /// <summary>
    /// Fifteen points above before: updates, a browser or an indexer rarely take more than ten for several seconds, while hardly any program a
    /// user starts on purpose stays below fifteen on processor or graphics card.
    /// </summary>
    private const double Rise = 15;
    /// <summary>Three readings in a row, so that a short peak while a window opens is not taken for the program.</summary>
    private const int Lasting = 3;

    private static readonly SensorRole[] Roles = [SensorRole.CpuLoad, SensorRole.GpuLoad];
    private readonly IReadOnlyList<SensorDescriptor> _sensors;
    private readonly double _asked;
    private readonly Dictionary<SensorRole, double> _before = [];

    public LoadBaseline(IReadOnlyList<SensorDescriptor> sensors, IReadOnlyList<Reading> readings, double start, double asked, IReadOnlyList<(double Start, double End)> work)
    {
        _sensors = sensors;
        _asked = asked;
        foreach (var role in Roles)
        {
            var values = Readings.Of(sensors, readings, role).Where(v => v.Time >= start && v.Time <= asked && !work.Any(w => v.Time >= w.Start && v.Time <= w.End + 2)).Select(v => v.Value);
            var median = Numbers.Median(values);
            if (double.IsFinite(median)) _before[role] = median;
        }
    }

    public bool CanNotice => _before.Count > 0;

    public bool HasRisen(IReadOnlyList<Reading> readings) => _before.Any(b =>
    {
        var last = Readings.Of(_sensors, readings, b.Key).Where(v => v.Time > _asked).TakeLast(Lasting).ToList();
        return last.Count == Lasting && last.All(v => v.Value >= b.Value + Rise);
    });
}
