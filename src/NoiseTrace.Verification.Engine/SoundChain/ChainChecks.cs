using System.Globalization;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Engine.SoundChain;

/// <summary>The checks with soft test sounds. All of them need <c>chain.prepare</c> in the same run: without the user's agreement nothing is played.</summary>
public static class SoundChainChecks
{
    public static IReadOnlyList<ICheck> All { get; } =
    [
        new PrepareCheck(), new TonesCheck(), new MultiToneCheck(), new LatencyCheck(), new ResponseCheck(), new RoomNoiseCheck(), new GainCheck(), new ClippingCheck(),
    ];
}

/// <summary>What the user agreed to and what the checks have learned about the chain so far. Lives as long as the run.</summary>
internal sealed class ChainState
{
    public const string Key = "chain.state";
    public required double LevelDb { get; init; }
    public required int SpeakerRate { get; init; }
    /// <summary>The same microphone for all checks, also when Windows changes its default in the middle.</summary>
    public required string MicrophoneId { get; init; }
    public bool Headphones { get; init; }
    /// <summary>The microphone picked up the test sound at all.</summary>
    public bool Heard { get; set; }
    /// <summary>The frequencies arrive shifted: everything that compares times and frequencies would be wrong.</summary>
    public bool WrongRate { get; set; }
    public bool FadesSteadySound { get; set; }
    public long ClippedSamples { get; set; }
    public double PeakDb { get; set; } = Db.Floor;
}

/// <summary>What all checks of the chain have in common: opening, playing, listening, closing, and the texts for what can go wrong on the way.</summary>
internal abstract class ChainCheck(string id, double seconds) : ICheck
{
    /// <summary>Some microphones need a moment, and automatic gain has to settle; the room is measured in the same second.</summary>
    private const double Before = 1.2;
    private const double After = ChainMath.LongestDelay + 0.1;

    public CheckInfo Info { get; } = new()
    {
        Id = id, Group = CheckGroup.SoundChain, ExpectedSeconds = seconds, Needs = CheckNeeds.Microphone | CheckNeeds.Speaker | (id == "chain.prepare" ? CheckNeeds.User : 0),
        Modes = [VerificationMode.SoundChain, VerificationMode.Full],
    };

    public virtual async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        if (context.Get<ChainState>(ChainState.Key) is not { } state) return context.Result(this, CheckOutcome.NotRun, new("verify.sound.notPrepared"));
        if (!state.Heard) return context.Result(this, CheckOutcome.NotRun, new("verify.sound.notHeardBefore"));
        if (state.WrongRate) return context.Result(this, CheckOutcome.NotRun, new("verify.sound.rateWrongBefore"));
        return await GuardedAsync(context, () => MeasureAsync(context, state, cancellationToken)).ConfigureAwait(false);
    }

    protected abstract Task<CheckResult> MeasureAsync(CheckContext context, ChainState state, CancellationToken cancellationToken);

    /// <summary>Turns what can go wrong with the devices into an answer the user can do something with.</summary>
    protected async Task<CheckResult> GuardedAsync(CheckContext context, Func<Task<CheckResult>> work)
    {
        try
        {
            var result = await work().ConfigureAwait(false);
            // Whoever reads that something is not as it should be also has to read what that does not mean.
            return result.Outcome is CheckOutcome.Attention or CheckOutcome.Failed ? result with { Causes = [.. result.Causes, new("verify.sound.note")] } : result;
        }
        catch (MicrophoneException e)
        {
            return e.Issue switch
            {
                AudioIssue.PermissionDenied => context.Result(this, CheckOutcome.PermissionDenied, new("verify.sound.microphoneDenied"), advice: [new("verify.sound.do.allowMicrophone")]),
                AudioIssue.DeviceNotFound => context.Result(this, CheckOutcome.NotConnected, new("verify.sound.noMicrophone"), advice: [new("verify.sound.do.connectMicrophone")]),
                AudioIssue.DeviceUnplugged => context.Result(this, CheckOutcome.NotConnected, new("verify.sound.microphoneGone"), advice: [new("verify.sound.do.connectMicrophone")]),
                AudioIssue.DeviceInUseExclusively => context.Result(this, CheckOutcome.Failed, new("verify.sound.microphoneBusy"), advice: [new("verify.sound.do.closeOthers")]),
                _ => context.Result(this, CheckOutcome.Failed, new("verify.sound.microphoneFailed"), advice: [new("verify.sound.do.replugMicrophone")]) with { Error = $"AudioIssue {e.Issue}" },
            };
        }
        catch (IOException e)
        {
            const int NotFound = unchecked((int)0x80070490), InUse = unchecked((int)0x8889000A);
            var error = ErrorText.Of(e);
            return e.HResult switch
            {
                NotFound => context.Result(this, CheckOutcome.NotConnected, new("verify.sound.noSpeaker"), advice: [new("verify.sound.do.connectSpeaker")]) with { Error = error },
                InUse => context.Result(this, CheckOutcome.Failed, new("verify.sound.speakerBusy"), advice: [new("verify.sound.do.closeOthers")]) with { Error = error },
                _ => context.Result(this, CheckOutcome.Failed, new("verify.sound.speakerFailed"), advice: [new("verify.sound.do.connectSpeaker")]) with { Error = error },
            };
        }
    }

    /// <summary>
    /// Plays one sound with the microphone open. Whatever happens, the sound has ended and the microphone is closed when this returns or throws.
    /// Null when the user has a recording running, which must not be disturbed.
    /// </summary>
    protected static async Task<Take?> PlayAsync(CheckContext context, TestSound sound, double levelDb, int speakerRate, LocalizedText activity, CancellationToken cancellationToken)
    {
        try
        {
            return await PlayAndListenAsync(context, sound, levelDb, speakerRate, activity, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            context.Report(double.NaN); // the level disappears from the display: nobody listens any more
        }
    }

    private static async Task<Take?> PlayAndListenAsync(CheckContext context, TestSound sound, double levelDb, int speakerRate, LocalizedText activity, CancellationToken cancellationToken)
    {
        var speaker = context.Host.Speaker ?? throw new IOException("There are no loudspeakers.", unchecked((int)0x80070490));
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        await using var borrowed = await context.Host.BorrowAudioAsync(cancellationToken).ConfigureAwait(false);
        if (borrowed is null) return null;
        await using var ear = await Ear.OpenAsync(context.Host.AudioDevices, context.Get<ChainState>(ChainState.Key)?.MicrophoneId ?? context.Request.MicrophoneId, cancellationToken).ConfigureAwait(false);
        var total = Before + sound.Seconds + After;
        void Tick() => context.Report(Math.Min(0.99, ear.Seconds / total), activity, ear.LevelDb);
        await ear.ListenAsync(Before, Tick, cancellationToken).ConfigureAwait(false);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var playing = speaker.PlayAsync(sound.At(speakerRate, levelDb), speakerRate, stop.Token);
        double startedAt;
        try
        {
            while (!playing.IsCompleted)
            {
                await Task.WhenAny(playing, Task.Delay(100, CancellationToken.None)).ConfigureAwait(false);
                if (ear.Status.State is AudioSourceState.Faulted) throw new MicrophoneException(ear.Status.Issue);
                Tick();
            }
        }
        finally
        {
            // Silence is guaranteed: nobody leaves before the loudspeakers have reported the end.
            await stop.CancelAsync().ConfigureAwait(false);
            startedAt = await playing.ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        await ear.ListenAsync(After, Tick, cancellationToken).ConfigureAwait(false);
        var take = ear.TakeSince(startedAt);
        if (context.Get<ChainState>(ChainState.Key) is { } state)
        {
            var clip = new Dsp.ClipDetector(take.Rate);
            state.ClippedSamples += clip.Process(take.Samples);
            foreach (var x in take.Samples) state.PeakDb = Math.Max(state.PeakDb, Db.FromAmplitude(Math.Abs(x)));
        }
        return take;
    }

    protected CheckResult Busy(CheckContext context) => context.Result(this, CheckOutcome.NotRun, new("verify.sound.recordingRunning"), advice: [new("verify.sound.do.finishRecording")]);

    /// <summary>The sound did arrive before, but not this time.</summary>
    protected CheckResult Lost(CheckContext context, ChainState state) => context.Result(this, CheckOutcome.Attention, new("verify.sound.lost"),
        causes: [.. state.FadesSteadySound ? (LocalizedText[])[new("verify.sound.why.suppression")] : [], new("verify.sound.why.tooSoft"), new("verify.sound.why.suppression")],
        advice: [new("verify.sound.do.closer")]);

    protected static string F(double value, string format = "0") => value.ToString(format, CultureInfo.InvariantCulture);
    protected static string Hz(double hz) => Core.Signal.FrequencyBand.FormatHz(hz);

    /// <summary>Only what was measured: a number that is missing is left out, never written as zero.</summary>
    protected static IReadOnlyList<Measurement> Numbers(params ReadOnlySpan<(string Id, double Value, string Unit)> values)
    {
        var result = new List<Measurement>();
        foreach (var (id, value, unit) in values)
            if (double.IsFinite(value)) result.Add(new Measurement(id, Math.Round(value, Math.Abs(value) < 1 ? 4 : 2), unit));
        return result;
    }
}

/// <summary>
/// Asks before the first sound, lets the user find a level that can be heard and is not unpleasant, and listens whether the microphone hears it
/// too. NoiseTrace only ever changes how loud its own sound is, never the volume of the PC.
/// </summary>
internal sealed class PrepareCheck() : ChainCheck("chain.prepare", 8)
{
    public const double FirstLevelDb = -40, StepDb = 4;

    protected override Task<CheckResult> MeasureAsync(CheckContext context, ChainState state, CancellationToken cancellationToken) => throw new NotSupportedException();

    public override Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken) => GuardedAsync(context, async () =>
    {
        if (context.Host.Speaker is not { } output || output.GetDefault() is not { } speaker)
            return context.Result(this, CheckOutcome.NotConnected, new("verify.sound.noSpeaker"), advice: [new("verify.sound.do.connectSpeaker")]);
        var devices = context.Host.AudioDevices;
        if (devices.MicrophoneAccessAllowed == Tristate.No)
            return context.Result(this, CheckOutcome.PermissionDenied, new("verify.sound.microphoneDenied"), advice: [new("verify.sound.do.allowMicrophone")]);
        if (Microphones.Choose(devices, context.Request.MicrophoneId) is not { } microphone)
            return context.Result(this, CheckOutcome.NotConnected, new("verify.sound.noMicrophone"), advice: [new("verify.sound.do.connectMicrophone")]);

        var headphones = speaker.IsHeadphones == Tristate.Yes;
        var agreed = await context.AskAsync(new VerificationPrompt
        {
            Id = "chain.start", Kind = PromptKind.Choice, Title = new("verify.sound.start.title"), Text = new(headphones ? "verify.sound.start.headphones" : "verify.sound.start.text"),
            Options = [new PromptOption("start", new("verify.sound.start.yes")), new PromptOption("stop", new("verify.sound.start.no"))],
        }, cancellationToken).ConfigureAwait(false);
        if (agreed.Skipped || agreed.OptionId != "start") return context.Result(this, CheckOutcome.NotRun, new("verify.sound.declined"));

        if (IsSilent(speaker))
        {
            speaker = await WaitForVolumeAsync(context, output, speaker, cancellationToken).ConfigureAwait(false);
            if (IsSilent(speaker)) return context.Result(this, CheckOutcome.NotRun, new("verify.sound.muted"), advice: [new("verify.sound.do.unmute")]);
        }

        var rate = speaker.SampleRate is 44100 or 48000 or 88200 or 96000 ? speaker.SampleRate : 48000;
        var level = FirstLevelDb;
        while (true)
        {
            context.Report(0.2, new("verify.sound.activity.preview"));
            await output.PlayAsync(TestSounds.Preview.At(rate, level), rate, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var louder = level + StepDb <= ISpeakerOutput.MaxLevelDb;
            var answer = await context.AskAsync(new VerificationPrompt
            {
                Id = "chain.preview", Kind = PromptKind.Choice, Title = new("verify.sound.preview.title"), Text = new(louder ? "verify.sound.preview.text" : "verify.sound.preview.loudest"),
                Options =
                [
                    new PromptOption("ok", new("verify.sound.preview.ok")), new PromptOption("again", new("verify.sound.preview.again")),
                    .. louder ? (PromptOption[])[new PromptOption("louder", new("verify.sound.preview.louder"))] : [],
                    new PromptOption("stop", new("verify.sound.preview.stop")),
                ],
            }, cancellationToken).ConfigureAwait(false);
            if (answer.Skipped || answer.OptionId is "stop" or null) return context.Result(this, CheckOutcome.NotRun, new("verify.sound.stopped"));
            if (answer.OptionId == "ok") break;
            if (answer.OptionId == "louder" && louder) level += StepDb;
        }

        var state = new ChainState { LevelDb = level, SpeakerRate = rate, MicrophoneId = microphone.Id, Headphones = headphones };
        context.Set(ChainState.Key, state);
        if (await PlayAsync(context, TestSounds.Hearing, level, rate, new("verify.sound.activity.hearing"), cancellationToken).ConfigureAwait(false) is not { } take) return Busy(context);
        // By its chirp or, where noise suppression swallows that or the rate is wrong, by anything that stands out from the room.
        var clear = ChainMath.HeardDb(take);
        state.Heard = ChainMath.Body(take) is var body && !double.IsNaN(body) || clear > 10;
        IReadOnlyDictionary<string, string> facts = new Dictionary<string, string>
        {
            ["microphone_name"] = microphone.Name, ["speaker_name"] = speaker.Name, ["microphone_format"] = microphone.MixFormat?.ToString() ?? "unknown",
            ["headphones"] = speaker.IsHeadphones.ToString(), ["speaker_rate"] = F(speaker.SampleRate) + " Hz",
        };
        var numbers = Numbers(("chain_level", level, "dBFS"), ("chain_volume", speaker.Volume is { } v ? v * 100 : double.NaN, "%"), ("chain_heard", clear, "dB"));
        if (state.Heard)
            return ChainMath.IsDigitallySilent(take)
                ? context.Result(this, CheckOutcome.Attention, new("verify.sound.tooPerfect"), numbers, causes: [new("verify.sound.why.ownSound"), new("verify.sound.why.suppression")], advice: [new("verify.sound.do.realMicrophone")], facts: facts)
                : context.Result(this, CheckOutcome.Passed, new("verify.sound.ready"), numbers, facts: facts);
        return headphones
            ? context.Result(this, CheckOutcome.Attention, new("verify.sound.headphonesNotHeard"), numbers, advice: [new("verify.sound.do.headphones")], facts: facts)
            : context.Result(this, CheckOutcome.Failed, new("verify.sound.notHeard"), numbers,
                causes: [new("verify.sound.why.mutedMicrophone"), new("verify.sound.why.otherSpeaker"), new("verify.sound.why.tooSoft")],
                advice: [new("verify.sound.do.microphoneLevel"), new("verify.sound.do.closer")], facts: facts);
    });

    private static bool IsSilent(SpeakerInfo speaker) => speaker.Muted == true || speaker.Volume is < 0.01f;

    /// <summary>Muted loudspeakers are the user's decision. NoiseTrace asks and notices by itself when they are on again.</summary>
    private static async Task<SpeakerInfo> WaitForVolumeAsync(CheckContext context, ISpeakerOutput output, SpeakerInfo speaker, CancellationToken cancellationToken)
    {
        using var noticed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var asking = context.AskAsync(new VerificationPrompt
        {
            Id = "chain.unmute", Kind = PromptKind.Instruction, Title = new("verify.sound.unmute.title"), Text = new("verify.sound.unmute.text"), DetectsItself = true,
        }, noticed.Token);
        while (!asking.IsCompleted)
        {
            await Task.WhenAny(asking, Task.Delay(500, cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (output.GetDefault() is not { } now) continue;
            speaker = now;
            if (!IsSilent(now)) break;
        }
        await noticed.CancelAsync().ConfigureAwait(false);
        try
        {
            await asking.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The prompt has gone because the step was done.
        }
        return output.GetDefault() ?? speaker;
    }
}

/// <summary>Do the frequencies NoiseTrace shows agree with the ones that were played?</summary>
internal sealed class TonesCheck() : ChainCheck("chain.tones", 8)
{
    protected override async Task<CheckResult> MeasureAsync(CheckContext context, ChainState state, CancellationToken cancellationToken)
    {
        if (await PlayAsync(context, TestSounds.Tones, state.LevelDb, state.SpeakerRate, new("verify.sound.activity.tones"), cancellationToken).ConfigureAwait(false) is not { } take) return Busy(context);
        var result = await Task.Run(() => ChainMath.Tones(take), cancellationToken).ConfigureAwait(false);
        var heard = result.Heard.Count();
        if (heard == 0) return Lost(context, state);
        var numbers = Numbers(("chain_tones_heard", heard, ""), ("chain_tones_played", result.Tones.Count, ""), ("chain_tone_error_hz", result.WorstErrorHz, "Hz"), ("chain_tone_error", result.WorstErrorPercent, "%"));
        if (heard >= 2 && result.WorstErrorPercent > 0.5)
        {
            state.WrongRate = true;
            return context.Result(this, CheckOutcome.Failed, new("verify.sound.tones.wrong", F(result.WorstErrorPercent, "0.0")), numbers,
                causes: [new("verify.sound.why.sampleRate")], advice: [new("verify.sound.do.sampleRate"), new("verify.sound.do.replugMicrophone")]);
        }
        var error = result.WorstErrorPercent < 0.01 ? "< 0.01" : F(result.WorstErrorPercent, "0.00");
        return heard == result.Tones.Count
            ? context.Result(this, CheckOutcome.Passed, new("verify.sound.tones.good", heard, error), numbers)
            : context.Result(this, CheckOutcome.Attention, new("verify.sound.tones.some", heard, result.Tones.Count, error), numbers,
                causes: [new("verify.sound.why.range"), new("verify.sound.why.tooSoft"), new("verify.sound.why.suppression")], advice: [new("verify.sound.do.closer")]);
    }
}

/// <summary>Can several tones be told apart, and does the chain add any of its own?</summary>
internal sealed class MultiToneCheck() : ChainCheck("chain.multitone", 4)
{
    protected override async Task<CheckResult> MeasureAsync(CheckContext context, ChainState state, CancellationToken cancellationToken)
    {
        if (await PlayAsync(context, TestSounds.Multi, state.LevelDb, state.SpeakerRate, new("verify.sound.activity.multi"), cancellationToken).ConfigureAwait(false) is not { } take) return Busy(context);
        var result = await Task.Run(() => ChainMath.Multi(take), cancellationToken).ConfigureAwait(false);
        if (result.Found == 0) return Lost(context, state);
        var numbers = Numbers(("chain_multi_found", result.Found, ""), ("chain_multi_played", result.Expected, ""), ("chain_multi_extra", result.ExtraPercent, "%"));
        if (result.ExtraPercent > 15)
            return context.Result(this, CheckOutcome.Attention, new("verify.sound.multi.extra", F(result.ExtraPercent)), numbers, causes: [new("verify.sound.why.distortion"), new("verify.sound.why.otherSounds")], advice: [new("verify.sound.do.quieter")]);
        return result.Found >= result.Expected - 1
            ? context.Result(this, CheckOutcome.Passed, new("verify.sound.multi.good", result.Found, result.Expected), numbers)
            : context.Result(this, CheckOutcome.Attention, new("verify.sound.multi.some", result.Found, result.Expected), numbers,
                causes: [new("verify.sound.why.range"), new("verify.sound.why.tooSoft"), new("verify.sound.why.suppression")], advice: [new("verify.sound.do.closer")]);
    }
}

/// <summary>How long a sound is on its way from the program through loudspeaker, room and microphone back into the program.</summary>
internal sealed class LatencyCheck() : ChainCheck("chain.latency", 5)
{
    protected override async Task<CheckResult> MeasureAsync(CheckContext context, ChainState state, CancellationToken cancellationToken)
    {
        if (await PlayAsync(context, TestSounds.Chirps, state.LevelDb, state.SpeakerRate, new("verify.sound.activity.latency"), cancellationToken).ConfigureAwait(false) is not { } take) return Busy(context);
        var result = await Task.Run(() => ChainMath.Latency(take), cancellationToken).ConfigureAwait(false);
        if (result.Found < 3) return Lost(context, state);
        var (delay, jitter) = (result.Seconds * 1000, result.JitterSeconds * 1000);
        var numbers = Numbers(("chain_delay", delay, "ms"), ("chain_delay_spread", jitter, "ms"), ("chain_chirps_found", result.Found, ""));
        // Sound and readings are compared second by second; a fifth of a second does not matter for that.
        if (jitter > 20) return context.Result(this, CheckOutcome.Attention, new("verify.sound.latency.unsteady", F(delay), F(jitter)), numbers, causes: [new("verify.sound.why.wireless"), new("verify.sound.why.load")], advice: [new("verify.sound.do.wired")]);
        return delay is > 250 or < -5
            ? context.Result(this, CheckOutcome.Attention, new("verify.sound.latency.long", F(delay)), numbers, causes: [new("verify.sound.why.wireless")], advice: [new("verify.sound.do.wired")])
            : context.Result(this, CheckOutcome.Passed, new("verify.sound.latency.good", F(Math.Max(0, delay))), numbers);
    }
}

/// <summary>Which frequencies get through, and whether something in the chain takes steady sounds away.</summary>
internal sealed class ResponseCheck() : ChainCheck("chain.response", 12)
{
    private const double NeededHz = 10000;

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, ChainState state, CancellationToken cancellationToken)
    {
        if (await PlayAsync(context, TestSounds.Sweep, state.LevelDb, state.SpeakerRate, new("verify.sound.activity.sweep"), cancellationToken).ConfigureAwait(false) is not { } take) return Busy(context);
        var r = await Task.Run(() => ChainMath.Response(take), cancellationToken).ConfigureAwait(false);
        if (double.IsNaN(r.HighHz) || r.MiddleSignalToNoiseDb < 6) return Lost(context, state);
        var numbers = Numbers(("chain_low_limit", r.LowHz, "Hz"), ("chain_high_limit", r.HighHz, "Hz"), ("chain_low_loss", r.LowLossDb, "dB"), ("chain_high_loss", r.HighLossDb, "dB"), ("chain_sweep_fade", r.FadeDb, "dB"));
        // A fade of the held tones cannot come from the loudspeaker or the room.
        if (r.FadeDb > 6)
        {
            state.FadesSteadySound = true;
            return context.Result(this, CheckOutcome.Attention, new("verify.sound.response.fades", F(r.FadeDb)), numbers, causes: [new("verify.sound.why.suppression")], advice: [new("verify.sound.do.effectsOff")]);
        }
        if (r.HighHz < NeededHz && r.HighIsMasked)
            return context.Result(this, CheckOutcome.Attention, new("verify.sound.response.masked", Hz(r.HighHz)), numbers, causes: [new("verify.sound.why.loudRoom"), new("verify.sound.why.tooSoft")], advice: [new("verify.sound.do.quietRoom"), new("verify.sound.do.closer")]);
        return r.HighHz < NeededHz
            ? context.Result(this, CheckOutcome.Attention, new("verify.sound.response.dull", Hz(r.HighHz)), numbers,
                causes: [new("verify.sound.why.headset"), new("verify.sound.why.smallParts"), new("verify.sound.why.suppression")], advice: [new("verify.sound.do.otherMicrophone")])
            : context.Result(this, CheckOutcome.Passed, new("verify.sound.response.good", Hz(r.LowHz), Hz(r.HighHz)), numbers);
    }
}

/// <summary>How far a soft sound stands out from the room.</summary>
internal sealed class RoomNoiseCheck() : ChainCheck("chain.noise", 7)
{
    protected override async Task<CheckResult> MeasureAsync(CheckContext context, ChainState state, CancellationToken cancellationToken)
    {
        if (await PlayAsync(context, TestSounds.Noise, state.LevelDb, state.SpeakerRate, new("verify.sound.activity.noise"), cancellationToken).ConfigureAwait(false) is not { } take) return Busy(context);
        var r = await Task.Run(() => ChainMath.Noise(take), cancellationToken).ConfigureAwait(false);
        if (double.IsNaN(r.SignalToNoiseDb)) return Lost(context, state);
        var numbers = Numbers(("chain_snr", r.SignalToNoiseDb, "dB"), ("chain_room", r.RoomDb, "dBFS"), ("chain_noise_fade", r.FadeDb, "dB"));
        if (r.FadeDb > 6)
        {
            state.FadesSteadySound = true;
            return context.Result(this, CheckOutcome.Attention, new("verify.sound.noise.fades", F(r.FadeDb)), numbers, causes: [new("verify.sound.why.suppression")], advice: [new("verify.sound.do.effectsOff")]);
        }
        return r.SignalToNoiseDb < 10
            ? context.Result(this, CheckOutcome.Attention, new("verify.sound.noise.weak", F(Math.Max(0, r.SignalToNoiseDb))), numbers, causes: [new("verify.sound.why.loudRoom"), new("verify.sound.why.tooSoft")], advice: [new("verify.sound.do.quietRoom"), new("verify.sound.do.closer")])
            : context.Result(this, CheckOutcome.Passed, new("verify.sound.noise.good", F(r.SignalToNoiseDb)), numbers);
    }
}

/// <summary>Does something turn loud sounds down and soft ones up?</summary>
internal sealed class GainCheck() : ChainCheck("chain.gain", 9)
{
    protected override async Task<CheckResult> MeasureAsync(CheckContext context, ChainState state, CancellationToken cancellationToken)
    {
        if (await PlayAsync(context, TestSounds.Step, state.LevelDb, state.SpeakerRate, new("verify.sound.activity.step"), cancellationToken).ConfigureAwait(false) is not { } take) return Busy(context);
        var r = await Task.Run(() => ChainMath.Gain(take), cancellationToken).ConfigureAwait(false);
        if (double.IsNaN(r.PulledBackDb)) return Lost(context, state);
        var numbers = Numbers(("chain_gain_back", r.PulledBackDb, "dB"), ("chain_gain_fade", r.FadeDb, "dB"));
        if (r.FadeDb > 6)
        {
            state.FadesSteadySound = true;
            return context.Result(this, CheckOutcome.Attention, new("verify.sound.gain.fades"), numbers, causes: [new("verify.sound.why.suppression")], advice: [new("verify.sound.do.effectsOff")]);
        }
        if (r.PulledBackDb > 3)
            // Too close to the room, the soft part would only seem louder than it is.
            return r.SignalToNoiseDb < 8
                ? context.Result(this, CheckOutcome.Attention, new("verify.sound.gain.unclear"), numbers, causes: [new("verify.sound.why.tooSoft")], advice: [new("verify.sound.do.closer")])
                : context.Result(this, CheckOutcome.Attention, new("verify.sound.gain.regulated", F(r.PulledBackDb), F(TestSounds.StepDb)), numbers, causes: [new("verify.sound.why.gain"), new("verify.sound.why.loudness")], advice: [new("verify.sound.do.effectsOff")]);
        return context.Result(this, CheckOutcome.Passed, new("verify.sound.gain.good"), numbers);
    }
}

/// <summary>Is anything overloaded? Looks at every recording of the chain, not only at its own.</summary>
internal sealed class ClippingCheck() : ChainCheck("chain.clipping", 4)
{
    protected override async Task<CheckResult> MeasureAsync(CheckContext context, ChainState state, CancellationToken cancellationToken)
    {
        if (await PlayAsync(context, TestSounds.Loudness, state.LevelDb, state.SpeakerRate, new("verify.sound.activity.loudness"), cancellationToken).ConfigureAwait(false) is not { } take) return Busy(context);
        var r = await Task.Run(() => ChainMath.Loudness(take), cancellationToken).ConfigureAwait(false);
        var numbers = Numbers(("chain_clipped", state.ClippedSamples, ""), ("chain_peak", state.PeakDb, "dBFS"), ("chain_distortion", r.DistortionPercent, "%"), ("chain_missing", r.MissingDb, "dB"));
        if (state.ClippedSamples > 0)
            return context.Result(this, CheckOutcome.Attention, new("verify.sound.clip.clipped"), numbers, causes: [new("verify.sound.why.inputTooHigh")], advice: [new("verify.sound.do.lowerInput")]);
        if (double.IsNaN(r.MissingDb)) return Lost(context, state);
        return r.DistortionPercent > 15 && r.SignalToNoiseDb > 6
            ? context.Result(this, CheckOutcome.Attention, new("verify.sound.clip.distorted", F(r.DistortionPercent)), numbers, causes: [new("verify.sound.why.distortion")], advice: [new("verify.sound.do.quieter")])
            : context.Result(this, CheckOutcome.Passed, new("verify.sound.clip.good"), numbers);
    }
}
