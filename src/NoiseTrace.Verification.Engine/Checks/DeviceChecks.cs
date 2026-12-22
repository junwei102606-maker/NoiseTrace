using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Engine;

/// <summary>Other sample rates than the one set in Windows. They need the microphone for NoiseTrace alone, which the user has to allow.</summary>
internal sealed class SampleRatesCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var device = Microphones.Choose(context.Host.AudioDevices, context.Request.MicrophoneId)!;
        var facts = new Dictionary<string, string> { ["sample_rates"] = string.Join(", ", device.SupportedSampleRates) };
        var own = device.MixFormat?.SampleRate;
        var others = device.SupportedSampleRates.Where(r => r != own).Order().ToList();
        if (others.Count == 0) return context.Result(this, CheckOutcome.NotSupported, Say("onlyOne"), new Measured().Add("sample_rate", own, "Hz"), facts: facts);

        var answer = await context.AskUntilAsync(Prompt("exclusive"), null, options.PromptSeconds, cancellationToken).ConfigureAwait(false);
        if (answer != PromptEnd.Continued) return context.Result(this, CheckOutcome.NotRun, Say("skipped"), facts: facts);

        List<int> good = [], bad = [];
        CheckResult? trouble = null;
        for (var i = 0; i < others.Count; i++)
        {
            await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
            context.Report(i / (double)others.Count, Doing("rate", others[i]));
            // Closed before the next one is opened, and in every other case too: until then no other program has a microphone.
            await using var microphone = await OpenMicrophone.OpenAsync(context, device.Id, new AudioCaptureOptions { ExclusiveMode = true, SampleRate = others[i] }, cancellationToken).ConfigureAwait(false);
            var sound = await microphone.WaitForSoundAsync(options.OpenSeconds, cancellationToken).ConfigureAwait(false);
            if (sound) await Waiting.UntilAsync(context.Host.Clock, options.RateSeconds, null, cancellationToken).ConfigureAwait(false);
            var time = microphone.Collector.Timeline;
            var problem = Microphones.Trouble(this, context, microphone.Status, sound);
            // Counting for a second and a half is enough to tell 44100 from 48000: that is 9 %, the start of the stream blurs about 2 %.
            var counted = time.Seconds > 0 ? time.Samples / time.Seconds : 0;
            if (problem is null && microphone.Monitor.Source?.SampleRate == others[i] && Math.Abs(counted / others[i] - 1) < 0.05) good.Add(others[i]);
            else bad.Add(others[i]);
            if (problem?.Outcome is CheckOutcome.PermissionDenied or CheckOutcome.NotConnected)
            {
                trouble = problem;
                break;
            }
        }
        if (trouble is not null) return trouble;
        facts["rates_working"] = string.Join(", ", good);
        if (bad.Count > 0) facts["rates_failing"] = string.Join(", ", bad);
        var measured = new Measured().Add("rates_tested", good.Count + bad.Count).Add("rates_working", good.Count);
        // The rate of Windows still works, and it is the one that is normally used. So this limits a choice in the settings and nothing else.
        return bad.Count == 0
            ? context.Result(this, CheckOutcome.Passed, Say("ok", good.Count), measured, facts: facts)
            : context.Result(this, CheckOutcome.Attention, good.Count == 0 ? Say("noneWork") : Say("someFail", bad.Count), measured, [Why("exclusiveOff")], [Do("useWindowsRate")], facts);
    }
}

/// <summary>Changing from one microphone to another and back, as when a headset is plugged in.</summary>
internal sealed class SwitchCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    /// <summary>Opening a USB microphone takes up to two seconds. After five, a user believes that nothing happens and presses again.</summary>
    private const double Slow = 5;

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var service = context.Host.AudioDevices;
        if (Microphones.Active(service).Count < 2)
        {
            var end = await context.AskUntilAsync(Prompt("secondMicrophone", detects: true), () => Microphones.Active(service).Count >= 2, options.PromptSeconds, cancellationToken).ConfigureAwait(false);
            if (end is PromptEnd.Skipped or PromptEnd.TimedOut) return context.Result(this, CheckOutcome.NotRun, Say("skipped"));
            if (Microphones.Active(service).Count < 2) return context.Result(this, CheckOutcome.NotConnected, Say("onlyOne"), advice: [Do("connectMicrophone")]);
        }
        var first = Microphones.Choose(service, context.Request.MicrophoneId) ?? Microphones.Active(service)[0];
        var second = Microphones.Active(service).First(d => d.Id != first.Id);
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        context.Report(0.1, Doing("switch"));
        await using var microphone = await OpenMicrophone.OpenAsync(context, first.Id, new AudioCaptureOptions(), cancellationToken).ConfigureAwait(false);
        var slowest = 0.0;
        AudioDeviceInfo[] order = [first, second, first];
        for (var i = 0; i < order.Length; i++)
        {
            if (i > 0) await microphone.SwitchAsync(order[i].Id, new AudioCaptureOptions(), cancellationToken).ConfigureAwait(false);
            var sound = await microphone.WaitForSoundAsync(options.OpenSeconds, cancellationToken).ConfigureAwait(false);
            if (Microphones.Trouble(this, context, microphone.Status, sound) is { } trouble) return trouble;
            slowest = Math.Max(slowest, microphone.Collector.FirstArrival - microphone.Opened);
            await Waiting.UntilAsync(context.Host.Clock, options.SwitchSeconds, null, cancellationToken, f => context.Report((i + f) / order.Length, null, microphone.LevelDb)).ConfigureAwait(false);
            if (microphone.Device?.Id != order[i].Id) return context.Result(this, CheckOutcome.Failed, Say("wrong"), causes: [Why("soundDriver")], advice: [Do("restart")]);
        }
        var measured = new Measured().Add("switch_time", slowest * 1000, "ms").Add("microphones", Microphones.Active(service).Count);
        return slowest > Slow
            ? context.Result(this, CheckOutcome.Attention, Say("slow", N(slowest)), measured, [Why("soundDriver")], [Do("otherPort")])
            : context.Result(this, CheckOutcome.Passed, Say("ok"), measured);
    }
}

/// <summary>The user pulls the plug of the microphone and puts it back; NoiseTrace has to go on by itself.</summary>
internal sealed class UnplugCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    /// <summary>Windows needs a few seconds to set a USB device up again. After twenty it is not going to happen any more.</summary>
    private const double RecoverySeconds = 20;
    private const double Slow = 10;

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var service = context.Host.AudioDevices;
        var clock = context.Host.Clock;
        var device = Microphones.Choose(service, context.Request.MicrophoneId)!;
        // Opened by its id: following the default device of Windows, NoiseTrace would simply move to another microphone.
        await using var microphone = await OpenMicrophone.OpenAsync(context, device.Id, new AudioCaptureOptions(), cancellationToken).ConfigureAwait(false);
        var sound = await microphone.WaitForSoundAsync(options.OpenSeconds, cancellationToken).ConfigureAwait(false);
        if (Microphones.Trouble(this, context, microphone.Status, sound) is { } trouble) return trouble;
        bool Gone() => microphone.Status.State is AudioSourceState.Recovering or AudioSourceState.Faulted || !Microphones.Active(service).Any(d => d.Id == device.Id);

        context.Report(0.1, Doing("unplug"), microphone.LevelDb);
        var pulled = await context.AskUntilAsync(Prompt("unplug", detects: true), Gone, options.PromptSeconds, cancellationToken).ConfigureAwait(false);
        if (pulled is PromptEnd.Skipped or PromptEnd.TimedOut) return context.Result(this, CheckOutcome.NotRun, Say("skipped"));
        if (pulled == PromptEnd.Continued && !await Waiting.UntilAsync(clock, 5, Gone, cancellationToken).ConfigureAwait(false))
            return context.Result(this, CheckOutcome.NotRun, Say("stillThere"));

        context.Report(0.5, Doing("plugIn"));
        // The list of Windows is often faster than the stream. Only after that has ended as well does sound mean that recording goes on again.
        await Waiting.UntilAsync(clock, 5, () => microphone.Status.State != AudioSourceState.Running, cancellationToken).ConfigureAwait(false);
        var present = double.NaN; // when Windows had the device again
        bool Present()
        {
            if (double.IsNaN(present) && Microphones.Active(service).Any(d => d.Id == device.Id)) present = clock.Now;
            return !double.IsNaN(present);
        }
        var returned = await context.AskUntilAsync(Prompt("plugIn", detects: true), Present, options.PromptSeconds, cancellationToken).ConfigureAwait(false);
        if (returned is PromptEnd.Skipped or PromptEnd.TimedOut) return context.Result(this, CheckOutcome.NotRun, Say("notBack"), advice: [Do("connectMicrophone")]);
        if (returned == PromptEnd.Continued && !await Waiting.UntilAsync(clock, RecoverySeconds, Present, cancellationToken).ConfigureAwait(false))
            return context.Result(this, CheckOutcome.NotConnected, Say("notBack"), advice: [Do("connectMicrophone")]);

        context.Report(0.8, Doing("recover"));
        var blocks = microphone.Collector.Read(c => c.Timeline.Blocks);
        var works = await Waiting.UntilAsync(clock, RecoverySeconds, () => microphone.Status.State == AudioSourceState.Running && microphone.Collector.Read(c => c.Timeline.Blocks) > blocks, cancellationToken).ConfigureAwait(false);
        var seconds = clock.Now - present;
        if (!works) return context.Result(this, CheckOutcome.Failed, Say("lost"), causes: [Why("soundDriver")], advice: [Do("restart")], facts: new Dictionary<string, string> { ["microphone_state"] = $"{microphone.Status.State} {microphone.Status.Issue}" });
        var measured = new Measured().Add("recovery_time", seconds, "s").Add("lost_sound", microphone.Collector.Timeline.LostSeconds * 1000, "ms");
        return seconds > Slow
            ? context.Result(this, CheckOutcome.Attention, Say("slow", N(seconds)), measured, [Why("soundDriver")], [Do("otherPort")])
            : context.Result(this, CheckOutcome.Passed, Say("ok"), measured);
    }
}
