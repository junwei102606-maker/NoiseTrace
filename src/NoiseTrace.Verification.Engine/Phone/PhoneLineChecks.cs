using NoiseTrace.Core.Localization;
using NoiseTrace.Probe;

namespace NoiseTrace.Verification.Engine;

/// <summary>How fast and how evenly the network between phone and PC works.</summary>
/// <remarks>
/// Lost packets are not visible as such: the connection repeats them, and they arrive late. They show in the slowest answers, and a connection that
/// loses many of them breaks. That is what counts for the sound as well.
/// </remarks>
internal sealed class PhoneNetworkCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Link)
{
    /// <summary>An ordinary Wi-Fi answers in 2 to 30 ms, one with the phone in power saving in up to 100.</summary>
    private const double SlowMs = 150;
    /// <summary>
    /// One answer in twenty later than this: the live picture stumbles visibly. Nothing is lost before the ten seconds are over that the phone keeps.
    /// </summary>
    private const double SlowestMs = 400;
    /// <summary>The network must carry the sound twice over, so that it can catch up after an interruption.</summary>
    private const double Reserve = 2;
    private const int Header = 48, ChunkFrames = 2048;

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        link.Show("network", Lengths.NetworkSeconds + Lengths.TestSeconds / 2);
        var validation = link.Validation;
        var (before, from) = (link.Status, link.Clock.Now);
        ProbePing[] pings;
        try
        {
            validation?.SetPingInterval(TimeSpan.FromSeconds(Lengths.QuickPingSeconds));
            await Waiting.UntilAsync(link.Clock, Lengths.NetworkSeconds, () => !link.IsHereNow, cancellationToken, f => context.Report(0.6 * f, Doing("network"))).ConfigureAwait(false);
            var until = link.Clock.Now;
            pings = Between(from, until);
            // The last answers are still under way.
            await Waiting.UntilAsync(link.Clock, 3, () => !link.IsHereNow || Array.TrueForAll(pings = Between(from, until), p => p.IsAnswered), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            validation?.SetPingInterval(null);
        }
        if (!link.IsHereNow && !await link.ReturnsAsync(Lengths.ReturnSeconds, cancellationToken).ConfigureAwait(false)) return link.Gone(this);
        ProbeThroughput? speed = null;
        if (validation is not null && link.TakesPart)
        {
            context.Report(0.65, Doing("speed"));
            speed = await validation.MeasureThroughputAsync(Lengths.TestBytes, TimeSpan.FromSeconds(Lengths.TestSeconds), cancellationToken).ConfigureAwait(false);
        }
        var after = link.Status;
        if (!link.IsHereNow && !await link.ReturnsAsync(Lengths.ReturnSeconds, cancellationToken).ConfigureAwait(false)) return link.Gone(this);
        return Judge(context, pings, speed, after.SampleRate > 0 ? after.SampleRate : 48000, link.Status.Reconnects - before.Reconnects);

        ProbePing[] Between(double start, double end) => [.. (validation?.Pings ?? []).Where(p => p.SentAt >= start && p.SentAt <= end)];
    }

    internal CheckResult Judge(CheckContext context, ProbePing[] pings, ProbeThroughput? speed, int sampleRate, int reconnects)
    {
        var times = pings.Where(p => p.IsAnswered).Select(p => p.Seconds * 1000).ToArray();
        var typical = Numbers.Median(times);
        var slowest = Numbers.Quantile(times, 0.95);
        var jitter = times.Length > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(b - a)).Average() : double.NaN;
        var unanswered = pings.Length - times.Length;
        // The usual sample is 32 bit; every block has a header of the protocol and one of the connection.
        var needed = sampleRate * 4.0 + Header * sampleRate / ChunkFrames;
        var speedKnown = speed is { Bytes: > 0, Seconds: > 0 };
        var measured = new Measured().Add("phone_round_trip", typical, "ms").Add("phone_round_trip_slow", slowest, "ms").Add("phone_jitter", jitter, "ms")
            .Add("phone_unanswered", pings.Length > 0 ? 100.0 * unanswered / pings.Length : null, "%").Add("phone_questions", pings.Length)
            .Add("phone_speed", speedKnown ? Mbit(speed!.BytesPerSecond) : null, "Mbit/s").Add("phone_speed_needed", Mbit(needed), "Mbit/s");
        var verdict = new Verdict();
        if (times.Length == 0)
        {
            verdict.Failed(Say("noAnswer"), Why("appHeldBack"), Do("again"));
        }
        else
        {
            // Half the resolution is the last thing the phone can do about a slow network; below that, sound has to be left out.
            if (speed is not null && (!speedKnown || speed.BytesPerSecond < needed / 2)) verdict.Failed(Say("tooSlow"), Why("weakWifi"), Do("nearRouter"));
            else if (speedKnown && speed!.BytesPerSecond < Reserve * needed) verdict.Attention(Say("tight", N(Mbit(speed.BytesPerSecond), "0.0")), Why("weakWifi"), Do("nearRouter"));
            if (reconnects > 0) verdict.Attention(Say("broke", reconnects), Why("weakWifi"), Do("nearRouter"));
            if (typical > SlowMs || slowest > SlowestMs) verdict.Attention(Say("slow", N(slowest)), Why("weakWifi"), Do("nearRouter"));
        }
        return context.Result(this, verdict.Outcome, verdict.Summary(speedKnown ? Say("ok", N(typical), N(speed!.BytesPerSecond / needed)) : Say("okNoSpeed", N(typical))), measured, verdict.Causes, verdict.Advice);
    }

    private static double Mbit(double bytesPerSecond) => bytesPerSecond * 8 / 1e6;
}

/// <summary>One quiet minute with the phone lying still. Three checks read their answers from it.</summary>
internal sealed class PhoneMinute
{
    public const string Key = "phone.minute";

    public required PhoneCount Count { get; init; }
    public required SoundCollector Sound { get; init; }
    /// <summary>Age of each block when NoiseTrace could use it, seconds.</summary>
    public required double[] Ages { get; init; }
    public required long Dropped { get; init; }
    /// <summary>How the difference between the clocks of phone and PC moved, milliseconds, and how exactly it is known.</summary>
    public required double OffsetChangeMs { get; init; }
    public required double OffsetUncertaintyMs { get; init; }
    public required bool InputLatencyKnown { get; init; }

    /// <summary>Measures unless a check before has done so. The second value is the result to return when the phone went away.</summary>
    public static async Task<(PhoneMinute? Minute, CheckResult? Trouble)> GetAsync(PhoneCheck check, CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        if (context.Get<PhoneMinute>(Key) is { } known) return (known, null);
        var length = link.Lengths.ContinuitySeconds;
        link.Show("still", length);
        context.Report(0.01, PhoneCheck.Doing("still", Clock(length)));
        var offsets = new List<double>();
        double uncertainty = double.NaN;
        await using var sound = await PhoneSound.OpenAsync(context, link.Server, cancellationToken).ConfigureAwait(false);
        var (before, from) = (link.Status, link.Clock.Now);
        try
        {
            // More questions make a better picture of the two clocks; the normal rate would need several minutes for the same.
            link.Validation?.SetPingInterval(TimeSpan.FromSeconds(link.Lengths.CalmPingSeconds));
            var lastOffset = double.NaN;
            await Waiting.UntilAsync(link.Clock, length, () => link.Status.State == ProbeState.Listening, cancellationToken, f =>
            {
                context.Report(f, PhoneCheck.Doing("still", Clock(length * (1 - f))), sound.LevelDb);
                var status = link.Status;
                if (!double.IsFinite(status.ClockOffsetSeconds) || status.ClockOffsetSeconds.Equals(lastOffset)) return;
                offsets.Add(lastOffset = status.ClockOffsetSeconds);
                uncertainty = status.ClockOffsetUncertaintyMs;
            }).ConfigureAwait(false);
        }
        finally
        {
            link.Validation?.SetPingInterval(null);
        }
        var (after, to) = (link.Status, link.Clock.Now);
        if (!link.IsHereNow && !await link.ReturnsAsync(link.Lengths.ReturnSeconds, cancellationToken).ConfigureAwait(false)) return (null, link.Gone(check));
        var minute = new PhoneMinute
        {
            Count = PhoneCount.Between(before, from, after, to), Sound = sound.Collector, Ages = sound.Ages, Dropped = sound.Monitor.DroppedBlocks,
            // The difference itself says how long phone and PC have been running, which is nobody's business; only its course is of use.
            OffsetChangeMs = offsets.Count > 1 ? 1000 * (Numbers.Median(offsets.TakeLast(5)) - Numbers.Median(offsets.Take(5))) : double.NaN,
            OffsetUncertaintyMs = uncertainty, InputLatencyKnown = link.Client is { IsNativeApp: true } or { ReportedLatencyMs: not null },
        };
        context.Set(Key, minute);
        return (minute, null);

        static string Clock(double seconds) => $"{(int)(seconds / 60)}:{(int)seconds % 60:00}";
    }
}

/// <summary>Whether every bit of sound arrives, once and at a time that can be trusted, for more than a minute.</summary>
internal sealed class PhoneContinuityCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Sound)
{
    /// <summary>Over a minute, the number of samples against the clock of the PC is good to a few thousandths.</summary>
    private const double WrongRate = 0.02;

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        var (minute, trouble) = await PhoneMinute.GetAsync(this, context, link, cancellationToken).ConfigureAwait(false);
        return minute is null ? trouble! : Judge(context, minute);
    }

    internal CheckResult Judge(CheckContext context, PhoneMinute m)
    {
        var c = m.Count;
        var time = m.Sound.Timeline;
        var measured = new Measured().Add("recorded", c.Received, "s").Add("lost_sound", Math.Max(0, c.Missing) * 1000, "ms").Add("lost_share", c.Share * 100, "%").Add("longest_gap", time.LongestGap * 1000, "ms")
            .Add("interruptions", c.Gaps).Add("phone_resent", c.Resent * 1000, "ms").Add("reconnects", c.Reconnects).Add("blocks_dropped", m.Dropped);
        var verdict = new Verdict();
        var tooMuch = c.Elapsed > 2 ? (c.Received + c.Lost - c.Elapsed) / c.Elapsed : 0;
        if (c.Received <= 0) verdict.Failed(Say("stopped"), Why("appHeldBack"), Do("batterySettings"));
        // The same limits as for a microphone at the PC.
        else if (c.Share >= Continuity.TooMuch) verdict.Failed(Say("lostMuch", N(c.Share * 100, "0.0")), c.Reconnects > 0 ? Why("weakWifi") : Why("phoneBusy"), c.Reconnects > 0 ? Do("nearRouter") : Do("closeApps"));
        else if (c.Share > Continuity.Harmless || c.Gaps > 0) verdict.Attention(Say("lostSome", c.Gaps, N(c.Lost * 1000)), Why("phoneBusy"), Do("closeApps"));
        // More sound than time has passed: the phone counts wrongly or invents samples.
        if (tooMuch > WrongRate) verdict.Failed(Say("tooMany"), Why("strangeApp"), Do("updateApp"));
        if (m.Dropped > 0) verdict.Attention(Say("dropped"), new("verify.why.busyPc"), new("verify.do.closePrograms"));
        // The sound itself always comes in order. What goes back is its time, which is estimated over the network: uneven answers have moved the estimate by more than a tenth of a second.
        if (time.Backwards > 0) verdict.Attention(Say("corrected", time.Backwards), Why("weakWifi"), Do("nearRouter"));
        if (verdict.Outcome == CheckOutcome.Passed && c.Reconnects > 0) verdict.Attention(Say("reconnected", c.Reconnects), Why("weakWifi"), Do("nearRouter"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", N(c.Elapsed))), measured, verdict.Causes, verdict.Advice);
    }
}

/// <summary>How old the sound is when it arrives.</summary>
internal sealed class PhoneLatencyCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Sound)
{
    /// <summary>
    /// The delay is known and taken off, so nothing is measured wrongly because of it. From half a second on, the live picture no longer fits to what
    /// one hears; after three seconds the phone is a third of the way to throwing sound away.
    /// </summary>
    private const double Lagging = 0.5, FarBehind = 3;

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        var (minute, trouble) = await PhoneMinute.GetAsync(this, context, link, cancellationToken).ConfigureAwait(false);
        return minute is null ? trouble! : Judge(context, minute);
    }

    internal CheckResult Judge(CheckContext context, PhoneMinute m)
    {
        if (m.Ages.Length == 0) return context.Result(this, CheckOutcome.NotRun, Say("noSound"));
        var typical = Numbers.Median(m.Ages);
        var slowest = Numbers.Quantile(m.Ages, 0.95);
        var verdict = new Verdict();
        if (typical > FarBehind) verdict.Failed(Say("farBehind", N(typical, "0.0")), Why("weakWifi"), Do("nearRouter"));
        else if (typical > Lagging || slowest > 2 * Lagging) verdict.Attention(Say("lagging", N(Math.Max(typical, slowest), "0.0")), Why("weakWifi"), Do("nearRouter"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", N(typical * 1000))),
            new Measured().Add("phone_delay", typical * 1000, "ms").Add("phone_delay_slow", slowest * 1000, "ms").Add("phone_delay_max", Numbers.Max(m.Ages) * 1000, "ms").Add("phone_time_uncertainty", m.OffsetUncertaintyMs, "ms"),
            verdict.Causes, verdict.Advice, new Dictionary<string, string> { ["phone_input_delay"] = m.InputLatencyKnown ? "included" : "not reported by the browser" });
    }
}

/// <summary>Whether the clocks of phone and PC run evenly enough to put the sound next to the readings.</summary>
internal sealed class PhoneClockCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Sound)
{
    /// <summary>The same limits as for a microphone at the PC (see <see cref="ClockCheck"/>).</summary>
    private const double Notable = 1000, Wrong = 10000, TooVague = Notable / 2;
    /// <summary>One frame of the sound analysis is 85 ms apart from the next, one reading of the hardware a second.</summary>
    private const double VagueMs = 85;

    /// <summary>
    /// 95 % range of the difference either way, millionths. The scatter around the line is one part. The other: every time from the phone is only known to within half the round trip,
    /// and an error that changes slowly tilts the line without any scatter. For two independent errors of that size, one at either end, 95 % of the differences are below 1.55 times.
    /// </summary>
    internal static double Uncertainty(ClockFit fit, double uncertaintyMs) => Math.Sqrt(fit.Uncertainty * fit.Uncertainty + Math.Pow(1.55 * uncertaintyMs * 1000 / fit.Seconds, 2));

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        var (minute, trouble) = await PhoneMinute.GetAsync(this, context, link, cancellationToken).ConfigureAwait(false);
        return minute is null ? trouble! : Judge(context, minute.Sound.Timeline.FitClock(), minute.OffsetUncertaintyMs, minute.OffsetChangeMs);
    }

    internal CheckResult Judge(CheckContext context, ClockFit? fit, double uncertaintyMs, double changeMs)
    {
        var measured = new Measured().Add("phone_time_uncertainty", uncertaintyMs, "ms").Add("phone_offset_change", changeMs, "ms");
        if (fit is null || fit.Uncertainty > TooVague || !double.IsFinite(uncertaintyMs))
            return context.Result(this, CheckOutcome.NotRun, Say("tooShort"), measured.Add("clock_uncertainty", fit?.Uncertainty, "ppm"), causes: [Why("weakWifi")], advice: [Do("nearRouter")]);
        var verdict = new Verdict();
        var uncertainty = Uncertainty(fit, uncertaintyMs);
        var sure = Math.Abs(fit.Ppm) - uncertainty;
        // Neither clearly off nor clearly in order.
        if (sure <= Notable && uncertaintyMs <= VagueMs && Math.Abs(fit.Ppm) + uncertainty > Notable)
            return context.Result(this, CheckOutcome.NotRun, Say("tooShort"), measured.Add("clock_uncertainty", uncertainty, "ppm"), causes: [Why("weakWifi")], advice: [Do("nearRouter")]);
        if (sure > Wrong) verdict.Failed(Say("wrongRate", N(Math.Abs(fit.Ppm) / 1e4, "0.#")), Why("strangeApp"), Do("updateApp"));
        else if (sure > Notable) verdict.Attention(Say("off", N(Math.Abs(fit.Ppm))), Why("phoneClock"), Do("nothing"));
        if (uncertaintyMs > VagueMs) verdict.Attention(Say("vague", N(uncertaintyMs)), Why("weakWifi"), Do("nearRouter"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", N(Math.Max(1, uncertaintyMs)), N(Math.Abs(fit.Ppm) * 3600 / 1e6, "0.00"))),
            measured.Add("clock_difference", fit.Ppm, "ppm").Add("clock_uncertainty", uncertainty, "ppm").Add("measured_time", fit.Seconds, "s"), verdict.Causes, verdict.Advice);
    }
}
