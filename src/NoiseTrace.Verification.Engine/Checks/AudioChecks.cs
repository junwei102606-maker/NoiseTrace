using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Dsp;

namespace NoiseTrace.Verification.Engine;

internal sealed class AudioDevicesCheck(CheckInfo info) : EngineCheck(info)
{
    public override Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var service = context.Host.AudioDevices;
        var all = service.GetDevices().Where(Microphones.IsMicrophone).ToList();
        var active = all.Count(d => d.IsActive);
        context.Update(r => r with { System = r.System with { Microphones = [.. all.Select(SystemFactsReader.Describe)] } });
        var measured = new Measured().Add("microphones", active).Add("microphones_inactive", all.Count - active);
        var facts = new Dictionary<string, string> { ["access"] = service.MicrophoneAccessAllowed.ToString() };
        var used = Microphones.Choose(service, context.Request.MicrophoneId);
        if (used is not null)
        {
            facts["microphone_name"] = used.Name;
            if (used.FormFactor is { } form) facts["form_factor"] = form;
            if (used.MixFormat is { } format) facts["format"] = format.ToString();
        }
        CheckResult Bad(CheckOutcome outcome, string text, params LocalizedText[] advice) => context.Result(this, outcome, Say(text), measured, advice: advice, facts: facts);
        return Task.FromResult(
            // Asked first: when Windows keeps programs from the microphone, connecting another one changes nothing.
            service.MicrophoneAccessAllowed == Tristate.No ? Bad(CheckOutcome.PermissionDenied, "denied", Do("allowMicrophone"))
            : active == 0 ? all.Count > 0 ? Bad(CheckOutcome.NotConnected, "inactive", Do("connectMicrophone"), Do("enableMicrophone")) : Bad(CheckOutcome.NotConnected, "none", Do("connectMicrophone"))
            : used is null ? Bad(CheckOutcome.NotConnected, "chosenGone", Do("connectMicrophone"))
            : context.Result(this, CheckOutcome.Passed, active == 1 ? Say("one") : Say("ok", active), measured, facts: facts));
    }
}

/// <summary>One short recording that nobody keeps: only what was measured on it stays, for the three checks that ask about it.</summary>
internal sealed class ShortTake
{
    public const string Key = "audio.short";

    public required AudioDeviceInfo Device { get; init; }
    public required AudioSourceStatus Status { get; init; }
    public required SoundCollector Sound { get; init; }
    public required InputHealthReport Health { get; init; }
    public double OpenSeconds { get; init; }
    public long Dropped { get; init; }

    /// <summary>Records unless a check before has done so. The second value is the result to return when there is no sound.</summary>
    public static async Task<(ShortTake? Take, CheckResult? Trouble)> GetAsync(EngineCheck check, CheckContext context, EngineCheckOptions options, CancellationToken cancellationToken)
    {
        if (context.Get<ShortTake>(Key) is { } known) return (known, null);
        if (context.Get<object>(Key + ".trouble") is not null) return (null, Microphones.NotAgain(check, context));
        CheckResult Bad(CheckResult result)
        {
            context.Set(Key + ".trouble", result); // the next checks do not wait for the same silence once more
            return result;
        }
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        context.Report(0.02, new LocalizedText("verify.doing.openMicrophone"));
        await using var microphone = await OpenMicrophone.OpenAsync(context, context.Request.MicrophoneId, new AudioCaptureOptions(), cancellationToken).ConfigureAwait(false);
        var sound = await microphone.WaitForSoundAsync(options.OpenSeconds, cancellationToken).ConfigureAwait(false);
        if (Microphones.Trouble(check, context, microphone.Status, sound) is { } trouble) return (null, Bad(trouble));
        var opened = microphone.Collector.FirstArrival - microphone.Opened;
        await Waiting.UntilAsync(context.Host.Clock, options.CaptureSeconds, () => microphone.Status.State != AudioSourceState.Running, cancellationToken,
            f => context.Report(0.05 + 0.95 * f, new LocalizedText("verify.doing.listen"), microphone.LevelDb)).ConfigureAwait(false);
        // Unplugged while listening: what has been heard until then is too little to judge the microphone.
        if (Microphones.Trouble(check, context, microphone.Status, sound) is { } late) return (null, Bad(late));
        var take = new ShortTake
        {
            Device = microphone.Device ?? throw new InvalidOperationException(), Status = microphone.Status, Dropped = microphone.Monitor.DroppedBlocks,
            Sound = microphone.Collector, Health = microphone.Collector.Health, OpenSeconds = opened,
        };
        context.Set(Key, take);
        return (take, null);
    }
}

/// <summary>Opening the microphone: does sound arrive, in which format, and does Windows leave it as it is?</summary>
internal sealed class CaptureCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var (take, trouble) = await ShortTake.GetAsync(this, context, options, cancellationToken).ConfigureAwait(false);
        if (take is null) return trouble!;
        var s = take.Status;
        var time = take.Sound.Timeline;
        var facts = new Dictionary<string, string>
        {
            ["format"] = s.Format?.ToString() ?? "", ["raw_mode"] = s.RawModeActive.ToString(), ["effects"] = s.SystemEffectsEnabled.ToString(), ["microphone_name"] = take.Device.Name,
        };
        if (take.Device.FormFactor is { } form) facts["form_factor"] = form;
        var verdict = new Verdict();
        if (s.EndpointMuted == true) verdict.Failed(Say("muted"), Why("muted"), Do("unmute"));
        // Programs for calls take steady sounds for a disturbance and remove them. That is exactly the kind of sound NoiseTrace looks for.
        else if (s.RawModeActive != Tristate.Yes && s.SystemEffectsEnabled == Tristate.Yes) verdict.Attention(Say("processed"), Why("effects"), Do("switchOffEffects"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok")),
            new Measured().Add("open_time", take.OpenSeconds * 1000, "ms").Add("sample_rate", time.SampleRate, "Hz").Add("recorded", time.Samples / (double)time.SampleRate, "s")
                .Add("latency", s.LatencyMs, "ms").Add("input_volume", s.EndpointVolume * 100, "%"),
            verdict.Causes, verdict.Advice, facts);
    }
}

/// <summary>Whether the sound is good enough to find a quiet noise in it.</summary>
internal sealed class QualityCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    /// <summary>
    /// A single step can be a real event or chance. From three in twenty seconds on, a listener hears crackling and the search for clicks
    /// (hard disks, relays) reports sounds that were never there.
    /// </summary>
    private const int ManyJumps = 3;
    /// <summary>
    /// The electronic noises people complain about lie between 2 and 14 kHz; above that, most adults hear nothing. A limit further up, as many
    /// good devices have, costs nothing.
    /// </summary>
    private const double NeededHz = 14000;

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var (take, trouble) = await ShortTake.GetAsync(this, context, options, cancellationToken).ConfigureAwait(false);
        return take is null ? trouble! : Judge(context, take.Health, take.Sound);
    }

    internal CheckResult Judge(CheckContext context, InputHealthReport health, SoundCollector sound)
    {
        var jumps = sound.Jumps;
        var verdict = new Verdict();
        bool Is(InputHealthIssue issue, bool sure = false) => health[issue].State == InputHealthState.Detected || !sure && health[issue].State == InputHealthState.Suspected;
        // The limits themselves are those of the live display (InputHealthMonitor), so that both always say the same.
        if (Is(InputHealthIssue.NoSignal))
        {
            verdict.Failed(Say("nothing"), Why("muted"), Do("unmute"));
        }
        else
        {
            if (Is(InputHealthIssue.Clipping, sure: true)) verdict.Attention(Say("clipping"), Why("tooLoud"), Do("lowerInput"));
            if (jumps >= ManyJumps) verdict.Attention(Say("jumps", jumps), Why("lostSamples"), Do("otherPort"));
            if (Is(InputHealthIssue.LevelTooLow)) verdict.Attention(Say("quiet"), Why("inputLow"), Do("raiseInput"));
            if (Is(InputHealthIssue.NoiseSuppression)) verdict.Attention(Say("suppressed"), Why("effects"), Do("switchOffEffects"));
            if (Is(InputHealthIssue.AutomaticGain, sure: true)) verdict.Attention(Say("regulated"), Why("automaticGain"), Do("switchOffEffects"));
            if (health.EffectiveBandwidthHz < NeededHz) verdict.Attention(Say("narrow", N(health.EffectiveBandwidthHz / 1000, "0.#")), Why("bluetooth"), Do("cableMicrophone"));
            if (Is(InputHealthIssue.DcOffset)) verdict.Attention(Say("offset"), Why("cheapInput"), Do("otherMicrophone"));
        }
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok")),
            new Measured().Add("level", sound.Level(0.5), "dBFS").Add("noise_floor", sound.Level(0.1), "dBFS").Add("peak", health.PeakDb, "dBFS")
                .Add("clipped", health[InputHealthIssue.Clipping].Value * 100, "%").Add("offset", health[InputHealthIssue.DcOffset].Value * 100, "%")
                .Add("bandwidth", health.EffectiveBandwidthHz, "Hz").Add("jumps", jumps),
            verdict.Causes, verdict.Advice);
    }
}

/// <summary>Whether NoiseTrace takes the sound off Windows in time.</summary>
internal sealed class BufferCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var (take, trouble) = await ShortTake.GetAsync(this, context, options, cancellationToken).ConfigureAwait(false);
        if (take is null) return trouble!;
        var time = take.Sound.Timeline;
        var verdict = new Verdict();
        if (Continuity.Judge(verdict, time, take.Dropped)) { }
        // The queue holds at least 2.7 seconds. Being more than half of that behind means that the next hiccup loses sound.
        else if (take.Sound.MaxDelay > options.MaxDelaySeconds) verdict.Attention(Say("late", N(take.Sound.MaxDelay, "0.0")), Why("busyPc"), Do("closePrograms"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok")),
            new Measured().Add("blocks", time.Blocks).Add("blocks_dropped", take.Dropped).Add("interruptions", time.Interruptions).Add("lost_sound", time.LostSeconds * 1000, "ms")
                .Add("delay_mean", take.Sound.MeanDelay * 1000, "ms").Add("delay_max", take.Sound.MaxDelay * 1000, "ms"),
            verdict.Causes, verdict.Advice);
    }
}

/// <summary>Judges lost sound the same way for a short and a long recording.</summary>
internal static class Continuity
{
    /// <summary>
    /// One window of the analysis lasts a third of a second and is thrown away when sound is missing in it. Up to a ten-thousandth of lost sound
    /// (30 ms in five minutes) costs a window or two, which nobody notices in the result.
    /// </summary>
    public const double Harmless = 1e-4;
    /// <summary>A gap as long as this makes its own click and hides a real one; also when it is the only one.</summary>
    public const double LongGapSeconds = 0.1;
    /// <summary>From one hundredth on, hardly any stretch between two gaps is long enough for the statistics of the analysis.</summary>
    public const double TooMuch = 0.01;

    /// <summary>True when something was wrong.</summary>
    public static bool Judge(Verdict verdict, BlockTimeline time, long dropped)
    {
        var share = time.LostShare;
        if (share <= Harmless && time.LongestGap < LongGapSeconds && dropped == 0) return false;
        // Blocks that NoiseTrace itself dropped point to a PC that is too busy, gaps of the device to its driver or its connection.
        var (why, todo) = dropped > 0 ? ("busyPc", "closePrograms") : ("lostSamples", "otherPort");
        var percent = (share * 100).ToString(share >= 0.001 ? "0.0" : "0.000", System.Globalization.CultureInfo.InvariantCulture);
        if (share >= TooMuch) verdict.Failed(new("verify.sound.lostMuch", percent), new("verify.why." + why), new("verify.do." + todo));
        else verdict.Attention(new("verify.sound.lostSome", percent), new("verify.why." + why), new("verify.do." + todo));
        return true;
    }
}
