using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Engine;

/// <summary>The checks that are answered by the one long recording. Chosen alone, each makes a shorter one for itself.</summary>
internal abstract class RecordingCheck(CheckInfo info, EngineCheckOptions options, EngineServices services, RecordingSteps steps, bool needsSound) : EngineCheck(info)
{
    protected EngineCheckOptions Options => options;

    /// <summary>Length when no recording exists yet.</summary>
    protected virtual double Seconds(VerificationRequest request) => Math.Min(options.OwnRecordingSeconds, Math.Max(10, request.ContinuousSeconds));

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var (recording, trouble) = await LongRecording.GetAsync(this, context, options, services, Seconds(context.Request), steps, needsSound, cancellationToken).ConfigureAwait(false);
        return recording is null ? trouble! : Judge(context, recording);
    }

    protected abstract CheckResult Judge(CheckContext context, LongRecording r);
}

/// <summary>Sound for many minutes without a break.</summary>
internal sealed class ContinuousCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : RecordingCheck(info, options, services, RecordingSteps.None, needsSound: true), IAdjustableCheck
{
    /// <summary>Opening, and the closing of the files.</summary>
    private const double Around = 5;

    public double ExpectedSeconds(VerificationRequest request) => Seconds(request) + Around;

    protected override double Seconds(VerificationRequest request) => Math.Clamp(request.ContinuousSeconds, 5, 3600);

    protected override CheckResult Judge(CheckContext context, LongRecording r)
    {
        var time = r.Sound!.Timeline;
        var tail = Math.Max(0, r.End - time.End);
        var verdict = new Verdict();
        // A second without anything at the end is no late block any more: the microphone was gone.
        if (r.EndedEarly || tail > 1) verdict.Failed(Say("ended", N(time.Seconds)), Why("unplugged"), Do("reconnectMicrophone"));
        Continuity.Judge(verdict, time, r.Dropped);
        // The microphone went away and came back by itself. The gap is counted above; the reason is a loose plug more often than anything else.
        if (r.Status.Reconnects > 0) verdict.Attention(Say("reconnected", r.Status.Reconnects), Why("unplugged"), Do("otherPort"));
        if (time.RateChanged) verdict.Attention(Say("rateChanged"), Why("windowsFormat"), Do("leaveFormat"));
        if (r.StorageError is not null) verdict.Failed(Say("notStored"), r.DiskFull ? Why("diskFull") : Why("storage"), r.DiskFull ? Do("freeSpace") : Do("writeAccess"));
        var facts = new Dictionary<string, string>();
        if (r.Status.Format is { } format) facts["format"] = format.ToString();
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", N(time.Seconds / 60, "0.#"))),
            new Measured().Add("recorded", time.Seconds, "s").Add("lost_sound", time.LostSeconds * 1000, "ms").Add("lost_share", time.LostShare * 100, "%").Add("longest_gap", time.LongestGap * 1000, "ms")
                .Add("interruptions", time.Interruptions).Add("glitches", r.Status.Glitches).Add("blocks_dropped", r.Dropped).Add("reconnects", r.Status.Reconnects),
            verdict.Causes, verdict.Advice, facts) with { Error = r.StorageError };
    }
}

/// <summary>How fast the clock of the microphone runs compared with the clock of the PC.</summary>
internal sealed class ClockCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : RecordingCheck(info, options, services, RecordingSteps.None, needsSound: true)
{
    /// <summary>
    /// Ordinary crystals are within 100 ppm, cheap USB devices within 300. A thousandth shifts a tone of 10 kHz by 10 Hz, three bins of the
    /// analysis: a pitch would be compared with the wrong speed. One hundredth means that the sample rate is not the one the device states.
    /// Smaller differences do no harm, because every block carries its own time.
    /// </summary>
    private const double Notable = 1000, Wrong = 10000;
    /// <summary>With more uncertainty than half of what is looked for, the honest answer is that it is not known.</summary>
    private const double TooVague = Notable / 2;

    protected override CheckResult Judge(CheckContext context, LongRecording r) => Judge(context, r.Sound!.Timeline.FitClock());

    internal CheckResult Judge(CheckContext context, ClockFit? fit)
    {
        if (fit is null || fit.Uncertainty > TooVague)
            return context.Result(this, CheckOutcome.NotRun, Say("tooShort"), new Measured().Add("clock_uncertainty", fit?.Uncertainty, "ppm"), advice: [Do("longerRecording")]);
        var verdict = new Verdict();
        var sure = Math.Abs(fit.Ppm) - fit.Uncertainty;
        if (sure > Wrong) verdict.Failed(Say("wrongRate", N(Math.Abs(fit.Ppm) / 1e4, "0.#")), Why("wrongRate"), Do("otherMicrophone"));
        else if (sure > Notable) verdict.Attention(Say("off", N(Math.Abs(fit.Ppm))), Why("cheapClock"), Do("otherMicrophone"));
        // Per hour is easier to imagine: 100 ppm are a third of a second.
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", N(Math.Abs(fit.Ppm) * 3600 / 1e6, "0.00"))),
            new Measured().Add("clock_difference", fit.Ppm, "ppm").Add("clock_uncertainty", fit.Uncertainty, "ppm").Add("measured_time", fit.Seconds, "s"), verdict.Causes, verdict.Advice);
    }
}

/// <summary>Whether sound and readings that carry the same time belong to the same moment.</summary>
internal sealed class SyncCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : RecordingCheck(info, options, services, RecordingSteps.Work, needsSound: true)
{
    /// <summary>
    /// Readings come once per second and one frame of the sound analysis is 85 ms apart from the next. Time stamps that scatter by less than
    /// 20 ms cannot be told from perfect ones in any comparison of the two.
    /// </summary>
    private const double MaxJitterMs = 20;
    /// <summary>A second is one whole reading: from there on, a change in the sound is compared with the wrong reading.</summary>
    private const double WrongSeconds = 1;

    protected override CheckResult Judge(CheckContext context, LongRecording r)
    {
        var time = r.Sound!.Timeline;
        var steps = r.Readings.Zip(r.Readings.Skip(1), (a, b) => b.Time - a.Time).ToList();
        var backwards = time.Backwards + steps.Count(s => s <= 0);
        var age = Numbers.Median(r.Readings.Select(x => x.Arrived - x.Time));
        var interval = steps.Count > 0 ? Numbers.Median(steps) : double.NaN;
        var spread = Numbers.Quantile(steps.Select(s => Math.Abs(s - interval)), 0.95);

        // The first reading that shows the work of NoiseTrace itself tells how late readings are on this PC.
        (SensorRole Role, DelayEstimator.Result Result)? delay = null;
        foreach (var role in (SensorRole[])[SensorRole.CpuLoad, SensorRole.CpuPower, SensorRole.CpuClock])
            if (delay is null && DelayEstimator.Estimate(Readings.Of(r.Sensors, r.Readings, role), r.Work) is { } found) delay = (role, found);

        var verdict = new Verdict();
        if (backwards > 0) verdict.Failed(Say("backwards"), Why("programError"), Do("report"));
        else if (Math.Abs(age) > WrongSeconds || Math.Abs(r.Sound.MeanDelay) > WrongSeconds) verdict.Failed(Say("apart"), Why("busyPc"), Do("closePrograms"));
        if (time.JitterMs > MaxJitterMs) verdict.Attention(Say("scatter", N(time.JitterMs)), Why("soundDriver"), Do("otherPort"));
        if (r.Readings.Length < 2) verdict.Attention(Say("noReadings"), Why("readingsStuck"), Do("restart"));
        var facts = new Dictionary<string, string> { ["delay_seen_in"] = delay?.Role.ToString() ?? "none" };
        if (time.Estimated > 0) facts["estimated_times"] = $"{time.Estimated} / {time.Blocks}";
        var ok = delay is { } d ? Say("ok", N(d.Result.Seconds, "0.0"), N(d.Result.Uncertainty, "0.0")) : Say("okNoDelay");
        return context.Result(this, verdict.Outcome, verdict.Summary(ok),
            new Measured().Add("time_jitter", time.JitterMs, "ms").Add("sound_delay", r.Sound.MeanDelay * 1000, "ms").Add("reading_interval", interval, "s").Add("reading_jitter", spread * 1000, "ms")
                .Add("reading_delay", delay?.Result.Seconds, "s").Add("reading_delay_uncertainty", delay?.Result.Uncertainty, "s"),
            verdict.Causes, verdict.Advice, facts);
    }
}

/// <summary>What processor and graphics card did during the recording, and how much of it was NoiseTrace.</summary>
internal sealed class LoadCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : RecordingCheck(info, options, services, RecordingSteps.None, needsSound: false)
{
    /// <summary>
    /// Half a core. NoiseTrace is to watch the PC, not to warm it: more would raise the speed of fans on a small laptop and change what is measured.
    /// </summary>
    private const double MuchOwn = 50;
    /// <summary>In five minutes nothing collects that would need this much; it would be gigabytes after a night.</summary>
    private const double MuchGrowth = 150;

    protected override CheckResult Judge(CheckContext context, LongRecording r)
    {
        double[] Of(SensorRole role) => [.. Readings.Of(r.Sensors, r.Readings, role).Select(v => v.Value)];
        double[] cpu = Of(SensorRole.CpuLoad), gpu = Of(SensorRole.GpuLoad);
        // The work NoiseTrace did on purpose to measure the delay is not its normal use.
        var work = r.Work.Sum(w => w.End - w.Start);
        var span = r.End - r.Start;
        var own = r.UsageAtEnd.CpuPercentSince(r.UsageAtStart) - (span > 0 ? 100 * work / span : 0);
        return Judge(context, cpu, gpu, Math.Max(0, own), r.UsageAtEnd.MemoryMegabytes, r.UsageAtEnd.MemoryMegabytes - r.UsageAtStart.MemoryMegabytes, span);
    }

    internal CheckResult Judge(CheckContext context, double[] cpu, double[] gpu, double own, double memory, double growth, double seconds)
    {
        var measured = new Measured().Add("cpu_load_mean", cpu.Length > 0 ? cpu.Average() : null, "%").Add("cpu_load_max", Numbers.Max(cpu), "%").Add("gpu_load_mean", gpu.Length > 0 ? gpu.Average() : null, "%")
            .Add("gpu_load_max", Numbers.Max(gpu), "%").Add("cpu_own", own, "%").Add("memory_own", memory, "MB").Add("memory_growth", growth, "MB").Add("measured_time", seconds, "s");
        var verdict = new Verdict();
        if (own > MuchOwn) verdict.Attention(Say("ownLoad", N(own)), Why("slowPc"), Do("lowResource"));
        if (growth > MuchGrowth) verdict.Attention(Say("growth", N(growth)), Why("longSession"), Do("restartSometimes"));
        if (cpu.Length == 0 && gpu.Length == 0) verdict.Attention(Say("noReadings"), Why("readingsStuck"), Do("restart"));
        return context.Result(this, verdict.Outcome, verdict.Summary(cpu.Length == 0 ? Say("okOwn", N(own)) : Say("ok", N(own), N(cpu.Average()))), measured, verdict.Causes, verdict.Advice);
    }
}

/// <summary>Whether everything goes on while the window is hidden.</summary>
internal sealed class BackgroundCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : RecordingCheck(info, options, services, RecordingSteps.Background, needsSound: true)
{
    /// <summary>Shorter than this, Windows has hardly begun to treat the program as a hidden one.</summary>
    private const double ShortestSeconds = 5;

    protected override CheckResult Judge(CheckContext context, LongRecording r)
    {
        if (r.Background is not { Done: true } step) return context.Result(this, CheckOutcome.NotRun, Say("skipped"));
        var seconds = step.To - step.From;
        var facts = new Dictionary<string, string> { ["window_hidden"] = step.End == PromptEnd.Noticed ? "seen" : "said by the user" };
        if (seconds < Math.Min(ShortestSeconds, Options.StepSeconds / 2)) return context.Result(this, CheckOutcome.NotRun, Say("tooShort"), facts: facts);
        var gaps = r.Sound!.Timeline.Gaps.Where(g => g.Time >= step.From && g.Time <= step.To).ToList();
        var lost = gaps.Sum(g => g.Seconds);
        var readings = r.Readings.Where(x => x.Time >= step.From && x.Time <= step.To).Select(x => x.Time).ToList();
        double[] points = [step.From, .. readings, step.To];
        var longest = points.Zip(points.Skip(1), (a, b) => b - a).Max();
        var verdict = new Verdict();
        // The same limits as for the whole recording: a hidden window is no excuse, long recordings next to a game are what it is for.
        if (lost / seconds > Continuity.TooMuch) verdict.Failed(Say("lost"), Why("powerSaving"), Do("energySettings"));
        else if (gaps.Count > 0) verdict.Attention(Say("gaps"), Why("powerSaving"), Do("energySettings"));
        if (r.Readings.Length > 0 && longest > 3 * r.ReadingInterval) verdict.Attention(Say("readingsLate"), Why("powerSaving"), Do("energySettings"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", N(seconds))),
            new Measured().Add("hidden_time", seconds, "s").Add("lost_sound", lost * 1000, "ms").Add("reading_gap", longest, "s"), verdict.Causes, verdict.Advice, facts);
    }
}

/// <summary>The user starts a game or another program; the readings have to show it.</summary>
internal sealed class LoadChangeCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : RecordingCheck(info, options, services, RecordingSteps.LoadChange, needsSound: false)
{
    /// <summary>A change counts from here on: well above what each reading does by itself on an idle PC.</summary>
    private static readonly (SensorRole Role, double Least)[] Reacting =
    [
        (SensorRole.CpuLoad, 10), (SensorRole.GpuLoad, 10), (SensorRole.CpuPower, 8), (SensorRole.GpuPower, 10), (SensorRole.CpuTemperature, 4), (SensorRole.GpuTemperature, 3),
        (SensorRole.GpuFanRpm, 150), (SensorRole.CpuFanRpm, 150), (SensorRole.CaseFanRpm, 100),
    ];

    protected override CheckResult Judge(CheckContext context, LongRecording r)
    {
        if (r.LoadChange is not { Done: true } step) return context.Result(this, CheckOutcome.NotRun, Say("skipped"));
        var measured = new Measured();
        var reacted = new List<SensorRole>();
        foreach (var (role, least) in Reacting)
        {
            var all = Readings.Of(r.Sensors, r.Readings, role);
            var before = Numbers.Median(all.Between(r.Start, step.Asked));
            // The second half of the stretch: temperatures and fans need a while.
            var after = Numbers.Median(all.Between((step.From + step.To) / 2, step.To));
            if (!double.IsFinite(before) || !double.IsFinite(after)) continue;
            var unit = SensorDescriptor.UnitFor(r.Sensors.First(s => s.Role == role).Kind);
            var id = MeasureId(role);
            measured.Add(id + "_before", before, unit).Add(id + "_after", after, unit);
            if (Math.Abs(after - before) >= least) reacted.Add(role);
        }
        if (r.Sound is { } sound)
            measured.Add("level_before", sound.Level(0.5, r.Start, step.Asked), "dBFS").Add("level_after", sound.Level(0.5, step.From, step.To), "dBFS");
        var facts = new Dictionary<string, string> { ["reacted"] = string.Join(", ", reacted), ["noticed"] = step.End == PromptEnd.Noticed ? "by itself" : "said by the user" };
        if (reacted.Count == 0 && measured.Count == 0) return context.Result(this, CheckOutcome.NotSupported, Say("noReadings"), facts: facts);
        return reacted.Count > 0
            ? context.Result(this, CheckOutcome.Passed, Say("ok", reacted.Count), measured, facts: facts)
            : context.Result(this, CheckOutcome.Attention, Say("noReaction"), measured, [Why("lightProgram"), Why("readingsStuck")], [Do("heavierProgram")], facts);
    }

    private static string MeasureId(SensorRole role) => role switch
    {
        SensorRole.CpuLoad => "cpu_load", SensorRole.GpuLoad => "gpu_load", SensorRole.CpuPower => "cpu_power", SensorRole.GpuPower => "gpu_power", SensorRole.CpuTemperature => "cpu_temperature",
        SensorRole.GpuTemperature => "gpu_temperature", SensorRole.GpuFanRpm => "gpu_fan", SensorRole.CpuFanRpm => "cpu_fan", _ => "case_fan",
    };
}
