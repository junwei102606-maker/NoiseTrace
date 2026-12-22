using System.Collections.Concurrent;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Signal;
using NoiseTrace.Engine;
using NoiseTrace.Probe;

namespace NoiseTrace.Verification.Engine;

/// <summary>Whether the phone goes on with its screen off and behind another app. Makers restrict this in their own ways.</summary>
internal sealed class PhoneBackgroundCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Sound | PhoneNeeds.App)
{
    /// <summary>Shorter than this says nothing: Android holds nothing back in the first seconds.</summary>
    private const double Shortest = 10;
    /// <summary>From here on it is no stumbling any more: the phone has stopped the app.</summary>
    private const double Stopped = 0.5;

    /// <summary>One of the two situations, and what became of the sound meanwhile. Null when the user skipped it.</summary>
    internal sealed record Phase(PhoneCount Count, bool Seen)
    {
        public double Seconds => Count.Elapsed;
    }

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        await using var sound = await PhoneSound.OpenAsync(context, link.Server, cancellationToken).ConfigureAwait(false);
        var both = Lengths.ScreenOffSeconds + Lengths.HiddenSeconds;
        var dark = await PhaseAsync("screen-off", "screenOff", Lengths.ScreenOffSeconds, s => s.ScreenOn == Tristate.No, 0, Lengths.ScreenOffSeconds / both).ConfigureAwait(false);
        var behind = await PhaseAsync("background", "home", Lengths.HiddenSeconds, s => s is { AppVisible: Tristate.No, ScreenOn: not Tristate.No }, Lengths.ScreenOffSeconds / both, 1).ConfigureAwait(false);
        if (dark is not null || behind is not null || !link.IsHereNow)
        {
            // The next steps happen on the screen of the phone.
            link.Show("return");
            await context.AskUntilAsync(Ask("return", detects: true), () => link.TakesPart && link.Status is { AppVisible: Tristate.Yes, ScreenOn: not Tristate.No } s && PhoneLink.IsHere(s),
                Math.Min(60, Lengths.PromptSeconds), cancellationToken).ConfigureAwait(false);
        }
        await sound.ReopenAsync(cancellationToken).ConfigureAwait(false);
        return Judge(context, link.Client?.Report, dark, behind, cameBack: link.IsHereNow || await link.ReturnsAsync(Lengths.ReturnSeconds, cancellationToken).ConfigureAwait(false));

        async Task<Phase?> PhaseAsync(string step, string prompt, double seconds, Func<ProbeStatus, bool> isSo, double start, double end)
        {
            if (!link.IsHereNow) return null;
            link.Show(step, seconds);
            context.Report(start, Doing(prompt));
            var reply = await context.AskUntilAsync(Ask(prompt, detects: link.TakesPart, N(seconds)), () => link.TakesPart && isSo(link.Status) || link.SkipReason is not null || link.Status.State == ProbeState.Listening,
                Lengths.PromptSeconds, cancellationToken).ConfigureAwait(false);
            if (reply is PromptEnd.Skipped or PromptEnd.TimedOut || link.SkipReason is not null) return null;
            var (before, from) = (link.Status, link.Clock.Now);
            // The user may take the phone back before the time is over; what has been measured until then counts.
            await Waiting.UntilAsync(link.Clock, seconds, () => link.TakesPart && link.IsHereNow && !isSo(link.Status), cancellationToken,
                f => context.Report(start + f * (end - start), Doing(prompt), sound.LevelDb)).ConfigureAwait(false);
            var phase = new Phase(PhoneCount.Between(before, from, link.Status, link.Clock.Now), reply == PromptEnd.Noticed);
            return phase.Seconds >= Math.Min(Shortest, seconds / 2) ? phase : null;
        }
    }

    internal CheckResult Judge(CheckContext context, ProbePhoneReport? phone, Phase? dark, Phase? behind, bool cameBack)
    {
        var facts = new Dictionary<string, string>();
        if (phone is not null) (facts["phone_battery"], facts["phone_power_saving"]) = (phone.Battery.ToString(), phone.PowerSaving.ToString());
        if ((dark ?? behind) is { } any) facts["phone_state"] = any.Seen ? "reported by the phone" : "said by the user";
        var measured = new Measured().Add("phone_dark_time", dark?.Seconds, "s").Add("phone_dark_lost", Lost(dark), "ms").Add("phone_hidden_time", behind?.Seconds, "s").Add("phone_hidden_lost", Lost(behind), "ms");
        if (dark is null && behind is null)
            return cameBack ? context.Result(this, CheckOutcome.NotRun, Say("skipped"), facts: facts) : context.Result(this, CheckOutcome.Failed, Say("gone"), measured, [Why("appHeldBack")], [Do("batterySettings")], facts);
        var verdict = new Verdict();
        // Energy saving switched on by the user explains more than the habits of the maker.
        var why = phone?.PowerSaving == Tristate.Yes ? Why("powerSaving") : phone?.Battery == ProbeBatteryState.Unrestricted ? Why("phoneBusy") : Why("appHeldBack");
        var todo = phone?.PowerSaving == Tristate.Yes ? Do("powerSavingOff") : Do("batterySettings");
        if (!cameBack) verdict.Failed(Say("gone"), why, todo);
        foreach (var (phase, stops, gaps) in new[] { (dark, "darkStops", "darkGaps"), (behind, "hiddenStops", "hiddenGaps") })
        {
            if (phase is null) continue;
            if (phase.Count.Share >= Stopped) verdict.Failed(Say(stops), why, todo);
            else if (phase.Count.Share > Continuity.Harmless || phase.Count.Gaps > 0) verdict.Attention(Say(gaps, N(phase.Count.Missing, "0.0")), why, todo);
        }
        var ok = dark is null ? Say("okHidden", N(behind!.Seconds)) : behind is null ? Say("okDark", N(dark.Seconds)) : Say("ok", N(dark.Seconds), N(behind.Seconds));
        return context.Result(this, verdict.Outcome, verdict.Summary(ok), measured, verdict.Causes, verdict.Outcome == CheckOutcome.Passed ? [] : [.. verdict.Advice, Do("screenOn")], facts);

        static double? Lost(Phase? phase) => phase is null ? null : Math.Max(0, phase.Count.Missing) * 1000;
    }
}

/// <summary>An interrupted connection: does the phone come back by itself, and does it send what happened meanwhile, once?</summary>
internal sealed class PhoneReconnectCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Sound)
{
    /// <summary>The phone keeps the last ten seconds (docs/PROBE_PROTOCOL.md, section 6). One more for what was under way.</summary>
    private const double Kept = 10, Tolerance = 1;

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        link.Show("reconnect");
        var way = "cut";
        if (link.Validation is not null)
        {
            var prompt = new VerificationPrompt
            {
                Id = "phone.reconnect", Kind = PromptKind.Choice, Title = new("verify.phone.prompt.reconnect.title"), Text = new("verify.phone.prompt.reconnect.text"),
                Options = [new("cut", new("verify.phone.prompt.reconnect.cut")), new("wifi", new("verify.phone.prompt.reconnect.wifi"))],
            };
            // Without an answer NoiseTrace cuts the connection itself: that needs nobody and does no harm.
            var reply = await ChooseAsync(context, prompt, Lengths.PromptSeconds, cancellationToken).ConfigureAwait(false);
            if (reply?.Skipped == true) return context.Result(this, CheckOutcome.NotRun, Say("skipped"));
            way = reply?.OptionId == "wifi" ? "wifi" : "cut";
        }
        else
        {
            way = "wifi";
        }

        await using var sound = await PhoneSound.OpenAsync(context, link.Server, cancellationToken).ConfigureAwait(false);
        var (before, from) = (link.Status, link.Clock.Now);
        var outages = new List<double>();
        for (var i = 0; i < (way == "cut" ? Math.Max(1, Lengths.Cuts) : 1); i++)
        {
            var lastSound = link.Status.LastAudioAt;
            var reconnects = link.Status.Reconnects;
            if (way == "cut")
            {
                context.Report(0.1 + 0.4 * i, Doing("cut"));
                if (link.Validation?.Interrupt() != true) return link.Gone(this);
                await Waiting.UntilAsync(link.Clock, 3, () => link.Status is var s && (s.State == ProbeState.Reconnecting || s.Reconnects > reconnects), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                link.Show("wifi");
                var end = await context.AskUntilAsync(Ask("wifi", detects: true), () => link.Clock.Now - link.Status.LastAudioAt > 1.5 || link.SkipReason is not null, Lengths.PromptSeconds, cancellationToken).ConfigureAwait(false);
                if (end != PromptEnd.Noticed || link.SkipReason is not null) return context.Result(this, CheckOutcome.NotRun, Say("skipped"));
                lastSound = link.Status.LastAudioAt;
            }
            context.Report(0.2 + 0.4 * i, Doing("return"));
            var back = await Waiting.UntilAsync(link.Clock, way == "cut" ? Lengths.ReturnSeconds : Lengths.OutageSeconds, () => link.Streams && link.Status.LastAudioAt > lastSound, cancellationToken).ConfigureAwait(false);
            if (!back)
            {
                link.IsGivenUp = !await link.ReturnsAsync(2, cancellationToken).ConfigureAwait(false);
                return Judge(context, way, outages, null);
            }
            outages.Add(Math.Max(0, link.Status.LastAudioAt - lastSound));
            // What was kept arrives in one go; a slow network needs a moment for it.
            await Waiting.UntilAsync(link.Clock, 15, () => PhoneCount.Between(before, from, link.Status, link.Clock.Now) is var c && c.Elapsed - c.Received - c.Lost < 0.3, cancellationToken).ConfigureAwait(false);
            await Waiting.UntilAsync(link.Clock, 2, null, cancellationToken, _ => context.Report(0.4 + 0.4 * i, Doing("after"), sound.LevelDb)).ConfigureAwait(false);
        }
        return Judge(context, way, outages, PhoneCount.Between(before, from, link.Status, link.Clock.Now));
    }

    /// <param name="context">Its context.</param>
    /// <param name="way">"cut" by NoiseTrace, or "wifi" switched by the user.</param>
    /// <param name="outages">Seconds without sound, one per interruption.</param>
    /// <param name="count">What arrived from before the first interruption until after the last; null when the phone did not come back.</param>
    internal CheckResult Judge(CheckContext context, string way, IReadOnlyList<double> outages, PhoneCount? count)
    {
        var facts = new Dictionary<string, string> { ["interruption"] = way == "cut" ? "cut by NoiseTrace" : "Wi-Fi switched off by the user" };
        var longest = outages.Count > 0 ? outages.Max() : double.NaN;
        var measured = new Measured().Add("phone_interruptions", outages.Count).Add("phone_outage", longest, "s");
        if (count is null) return context.Result(this, CheckOutcome.Failed, Say("notBack"), measured, [Why("appHeldBack"), Why("otherNetwork")], [Do("reopenApp"), Do("batterySettings")], facts);
        measured.Add("lost_sound", count.Lost * 1000, "ms").Add("phone_resent", count.Resent * 1000, "ms");
        var verdict = new Verdict();
        if (count.SameSession)
        {
            // Only what is older than the phone's memory may be missing, and it has to say so.
            var allowed = outages.Sum(o => Math.Max(0, o - Kept + Tolerance));
            var unannounced = count.Elapsed - count.Received - count.Lost;
            if (unannounced > Tolerance) verdict.Failed(Say("unannounced", N(unannounced, "0.0")), new("verify.why.programError"), new("verify.do.report"));
            // More sound than time has passed: only what was sent again can have been counted twice. Otherwise a phone that had just come back from the background caught up.
            else if (unannounced < -Tolerance && count.Resent > 0) verdict.Failed(Say("twice"), new("verify.why.programError"), new("verify.do.report"));
            else if (count.Lost > allowed + 0.1) verdict.Attention(Say("lost", N(count.Lost, "0.0")), Why("phoneBusy"), Do("nearRouter"));
        }
        // After more than a minute the PC no longer waits; the phone comes back as if for the first time, and what was in between is gone.
        else verdict.Attention(Say("newSession", N(longest)), Why("longOutage"), Do("nothing"));
        var ok = count.Lost > 0.1 ? Say("okLong", N(longest), N(count.Lost, "0.0")) : way == "cut" ? Say("okCut", outages.Count) : Say("ok", N(longest));
        return context.Result(this, verdict.Outcome, verdict.Summary(ok), measured, verdict.Causes, verdict.Advice, facts);
    }

    /// <summary>Null when nobody answers in time.</summary>
    private static async Task<PromptReply?> ChooseAsync(CheckContext context, VerificationPrompt prompt, double seconds, CancellationToken cancellationToken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var ask = context.AskAsync(prompt, end.Token);
        if (await Waiting.UntilAsync(context.Host.Clock, seconds, () => ask.IsCompleted, cancellationToken).ConfigureAwait(false)) return await ask.ConfigureAwait(false);
        await end.CancelAsync().ConfigureAwait(false);
        await ((Task)ask).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return null;
    }
}

/// <summary>A short recording that the phone makes on its own and sends as a file, as it does with recordings made without a PC.</summary>
internal sealed class PhoneRecordingCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Sound | PhoneNeeds.App | PhoneNeeds.PartInCheck)
{
    /// <summary>Making the file, its check sum, and a slow network.</summary>
    private const double SendSeconds = 30;
    /// <summary>The phone counts in blocks of a twentieth of a second and begins a moment after it was asked.</summary>
    private const double Tolerance = 0.5;

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        var validation = link.Validation!;
        var folder = Path.Combine(context.Host.TemporaryDirectory, "phone");
        var arrived = new ConcurrentQueue<ProbeRecording>();
        validation.CheckRecordingReceived += arrived.Enqueue;
        try
        {
            validation.SetCheckRecordings(folder);
            link.Show("recording", Lengths.RecordingSeconds);
            var whole = Lengths.RecordingSeconds + SendSeconds;
            await Waiting.UntilAsync(link.Clock, whole, () => !arrived.IsEmpty || link.SkipReason is not null || link.Status.State == ProbeState.Listening, cancellationToken,
                f => context.Report(Math.Min(0.95, f * whole / (Lengths.RecordingSeconds + 2)), Doing(f * whole < Lengths.RecordingSeconds ? "record" : "send"))).ConfigureAwait(false);
            if (arrived.TryDequeue(out var recording))
            {
                var (rate, samples) = Read(recording.Path);
                return Judge(context, recording, rate, samples);
            }
            if (link.SkipReason is { } reason)
                return reason == "storage" ? context.Result(this, CheckOutcome.Failed, Say("storage"), advice: [Do("phoneSpace")]) : context.Result(this, CheckOutcome.NotRun, Say("skipped"), advice: [Do("startMicrophone")]);
            return !link.IsHereNow && !await link.ReturnsAsync(Lengths.ReturnSeconds, cancellationToken).ConfigureAwait(false)
                ? link.Gone(this)
                : context.Result(this, CheckOutcome.Failed, Say("notArrived"), causes: [Why("weakWifi"), Why("strangeApp")], advice: [Do("again"), Do("updateApp")]);
        }
        finally
        {
            validation.SetCheckRecordings(null);
            validation.CheckRecordingReceived -= arrived.Enqueue;
            // The folder belongs to this run and is removed at its end; the sound is not kept longer than needed all the same.
            foreach (var left in arrived) TryDelete(left.Path);
            TryDelete(folder);
        }
    }

    /// <summary>Null for a file that is no readable sound; the check sum only proves that it is the one the phone has sent.</summary>
    private static (int Rate, float[]? Samples) Read(string path)
    {
        try
        {
            using var reader = new WavReader(path);
            return (reader.SampleRate, reader.ReadToEnd(0));
        }
        catch (InvalidDataException)
        {
            return (0, null);
        }
        finally
        {
            TryDelete(path);
        }
    }

    internal CheckResult Judge(CheckContext context, ProbeRecording recording, int rate, float[]? samples)
    {
        if (samples is null || rate <= 0) return context.Result(this, CheckOutcome.Failed, Say("unreadable"), causes: [Why("strangeApp")], advice: [Do("updateApp")]);
        var seconds = samples.Length / (double)rate;
        var gaps = recording.Gaps.Where(g => double.IsFinite(g.Duration) && g.Duration > 0).Sum(g => g.Duration);
        var peak = samples.Length > 0 ? samples.Max(Math.Abs) : 0;
        var measured = new Measured().Add("recorded", seconds, "s").Add("sample_rate", rate, "Hz").Add("session_size", recording.Bytes / 1e6, "MB").Add("lost_sound", gaps * 1000, "ms").Add("peak", Db.FromPower((double)peak * peak), "dBFS");
        var verdict = new Verdict();
        // The length in the description, in the file and the one that was asked for have to agree.
        if (Math.Abs(seconds - Lengths.RecordingSeconds) > Tolerance + 0.05 * Lengths.RecordingSeconds || Math.Abs(seconds - recording.DurationSeconds) > 0.1)
            verdict.Failed(Say("wrongLength", N(seconds, "0.0"), N(Lengths.RecordingSeconds, "0.#")), Why("strangeApp"), Do("again"));
        if (peak == 0) verdict.Failed(Say("mute"), Why("microphoneSwitch"), Do("microphoneSwitch"));
        else if (gaps > 0) verdict.Attention(Say("gaps", N(gaps * 1000)), Why("microphoneTaken"), Do("closeApps"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", N(seconds, "0.#"))), measured, verdict.Causes, verdict.Advice);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The runner removes the whole folder at the end of the run.
        }
    }
}

/// <summary>Two or three places of the acoustic map, started from the phone as in ordinary use.</summary>
internal sealed class PhonePositionsCheck(CheckInfo info, PhoneServices services) : PhoneCheck(info, services, PhoneNeeds.Sound)
{
    /// <summary>One place is no map: there is nothing to compare it with.</summary>
    private const int Least = 2;

    internal sealed record Place(string Id, double LevelDb, double Lost);

    protected override async Task<CheckResult> MeasureAsync(CheckContext context, PhoneLink link, CancellationToken cancellationToken)
    {
        if (link.Validation is not { } validation) return context.Result(this, CheckOutcome.NotSupported, Tell("oldApp"), advice: [Do("updateApp")]);
        // A battery means a laptop. For everything else the places of a tower fit well enough to try them.
        var layout = MapLayout.Get(context.Run.System.HasBattery ? "laptop" : "tower");
        string[] ids = context.Run.System.HasBattery ? ["keyboard", "left", "right"] : ["front", "side", "rear"];
        var positions = ids.Take(Math.Max(Least, Lengths.Positions)).Select(id => layout.Positions.First(p => p.Id == id)).ToList();
        var done = new List<Place>();
        var requests = new ConcurrentQueue<ProbeMeasurementRequest>();
        validation.CheckMeasurementRequested += requests.Enqueue;
        await using var sound = await PhoneSound.OpenAsync(context, link.Server, cancellationToken).ConfigureAwait(false);
        try
        {
            link.Show("positions");
            foreach (var place in positions)
            {
                Share(ProbeMeasurementState.Ready, place.Id);
                requests.Clear();
                context.Report((double)done.Count / positions.Count, Doing("place"));
                var end = await context.AskUntilAsync(Ask("place", detects: true, place.Label), () => requests.Any(r => r.Start) || link.SkipReason is not null || link.Status.State == ProbeState.Listening,
                    Lengths.PromptSeconds, cancellationToken).ConfigureAwait(false);
                if (link.SkipReason is not null || end is PromptEnd.Skipped or PromptEnd.TimedOut || !requests.Any(r => r.Start) && end != PromptEnd.Continued) break;
                // The user may measure another place than the one that was asked for; "Continue" at the PC means the one that was.
                var id = requests.FirstOrDefault(r => r.Start)?.PositionId ?? place.Id;
                Share(ProbeMeasurementState.Settling, place.Id, id, Lengths.SettleSeconds);
                await Waiting.UntilAsync(link.Clock, Lengths.SettleSeconds, null, cancellationToken).ConfigureAwait(false);
                Share(ProbeMeasurementState.Measuring, place.Id, id, Lengths.PositionSeconds);
                var (before, from) = (link.Status, link.Clock.Now);
                await Waiting.UntilAsync(link.Clock, Lengths.PositionSeconds, () => link.Status.State == ProbeState.Listening, cancellationToken,
                    f => context.Report((done.Count + f) / positions.Count, Doing("place"), sound.LevelDb)).ConfigureAwait(false);
                var to = link.Clock.Now;
                var count = PhoneCount.Between(before, from, link.Status, to);
                var level = sound.Collector.Level(0.5, from, to);
                if (double.IsFinite(level) && done.TrueForAll(d => d.Id != id)) done.Add(new Place(id, level, Math.Max(0, count.Missing)));
            }
        }
        finally
        {
            validation.SetCheckMap(null);
            validation.CheckMeasurementRequested -= requests.Enqueue;
        }
        if (!link.IsHereNow && !await link.ReturnsAsync(Lengths.ReturnSeconds, cancellationToken).ConfigureAwait(false)) return link.Gone(this);
        return Judge(context, done, positions.Count);

        void Share(ProbeMeasurementState state, string wanted, string? measured = null, double seconds = 0) => validation.SetCheckMap(new ProbeMap
        {
            LayoutId = layout.Id, WantedPositionId = wanted, Measurement = state, MeasuredPositionId = measured, PhaseSeconds = seconds,
            Positions = [.. positions.Select(p => new ProbePosition(p.Id, Services.Localizer.Resolve(p.Label)) { X = p.X, Y = p.Y, IsMeasured = done.Exists(d => d.Id == p.Id) })],
        });
    }

    internal CheckResult Judge(CheckContext context, IReadOnlyList<Place> done, int wanted)
    {
        var measured = new Measured().Add("phone_places", done.Count);
        if (done.Count > 1) measured.Add("phone_place_spread", done.Max(d => d.LevelDb) - done.Min(d => d.LevelDb), "dB");
        if (done.Count < Least) return context.Result(this, CheckOutcome.NotRun, Say("skipped"), measured, advice: [Do("measureHere")]);
        var verdict = new Verdict();
        var lost = done.Sum(d => d.Lost);
        if (lost > Continuity.LongGapSeconds) verdict.Attention(Say("gaps", N(lost * 1000)), Why("weakWifi"), Do("nearRouter"));
        if (done.Any(d => d.LevelDb <= Db.Floor)) verdict.Attention(Say("mute"), Why("microphoneSwitch"), Do("microphoneSwitch"));
        return context.Result(this, verdict.Outcome, verdict.Summary(done.Count < wanted ? Say("some", done.Count, wanted) : Say("ok", done.Count)), measured, verdict.Causes, verdict.Advice);
    }
}
