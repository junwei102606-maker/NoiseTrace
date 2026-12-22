using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Hardware;

namespace NoiseTrace.Verification.Engine;

/// <summary>Which readings there are, and why others are missing.</summary>
internal sealed class SensorListCheck(CheckInfo info) : EngineCheck(info)
{
    /// <summary>
    /// What tells one source of noise from another. Without any of these, a sound can only be compared with the load, and most parts of a PC
    /// react to the load at the same time.
    /// </summary>
    private static readonly SensorRole[] Telling =
    [
        SensorRole.CpuPower, SensorRole.CpuTemperature, SensorRole.CpuFanRpm, SensorRole.GpuPower, SensorRole.GpuTemperature, SensorRole.GpuHotSpotTemperature,
        SensorRole.GpuFanRpm, SensorRole.GpuFanPercent, SensorRole.CaseFanRpm, SensorRole.PumpRpm,
    ];

    private static readonly SensorRole[] Fans = [SensorRole.CpuFanRpm, SensorRole.GpuFanRpm, SensorRole.GpuFanPercent, SensorRole.CaseFanRpm, SensorRole.PumpRpm];

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var hardware = context.Host.Hardware;
        context.Report(0.1, Doing("sensors"));
        await hardware.InitializeAsync(cancellationToken).ConfigureAwait(false);
        var facts = SystemFactsReader.Sensors(hardware);
        context.Update(r => r with { System = r.System with { Sensors = facts } });

        var there = hardware.Sensors;
        var missing = facts.Where(f => f.Missing is not null && !there.Any(s => s.Role == f.Role && s.Hardware == f.Hardware)).ToList();
        var telling = there.Count(s => Telling.Contains(s.Role));
        var measured = new Measured().Add("sensors", there.Count).Add("sensors_telling", telling).Add("sensors_missing", missing.Count);
        var list = new Dictionary<string, string>
        {
            ["found"] = string.Join(", ", there.Select(s => s.Role).Where(r => r != SensorRole.None).Distinct().Select(r => r.ToString())),
            ["missing"] = string.Join(", ", missing.Select(f => $"{f.Role}: {f.Missing}")),
            ["sources"] = string.Join(", ", hardware.Providers.Select(p => $"{p.Provider}: {(p.Available ? p.SensorCount : "-")}")),
        };

        // The usual reasons first. Some readings need a driver NoiseTrace does not install, so their absence is normal and no fault.
        var causes = missing.GroupBy(f => f.Missing!.Value).OrderByDescending(g => g.Count()).Take(3).Select(g => new LocalizedText("hardware.reason." + g.Key + ".hint")).ToList();
        List<LocalizedText> advice = [];
        if (missing.Any(f => f.Missing == UnavailableReason.NeedsElevation) && !hardware.IsElevated) advice.Add(Do("administrator"));
        if (missing.Any(f => f.Missing == UnavailableReason.VendorInterfaceUnavailable)) advice.Add(Do("graphicsDriver"));

        if (there.Count == 0)
        {
            var broken = hardware.Providers.Any(p => !p.Available) && missing.All(f => f.Missing is UnavailableReason.ProviderError);
            return context.Result(this, broken ? CheckOutcome.Failed : CheckOutcome.NotSupported, Say(broken ? "broken" : "none"), measured, causes, broken ? [Do("restart")] : advice, list);
        }
        if (telling == 0) return context.Result(this, CheckOutcome.Attention, Say("loadOnly", there.Count), measured, causes, advice, list);
        return context.Result(this, CheckOutcome.Passed, there.Any(s => Fans.Contains(s.Role)) ? Say("ok", there.Count) : Say("okNoFans", there.Count), measured, facts: list);
    }
}

/// <summary>Whether readings keep coming, in time and with values that change.</summary>
internal sealed class SensorRefreshCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    /// <summary>
    /// A gap of three intervals: one late poll happens when Windows is busy and hurts nothing, because every reading carries its own time. With
    /// more than two missing in a row, the reaction of a fan or a power reading can no longer be followed.
    /// </summary>
    private const double GapIntervals = 3;

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var clock = context.Host.Clock;
        var hardware = context.Host.Hardware;
        await using var watch = await TelemetryWatch.StartAsync(context, cancellationToken).ConfigureAwait(false);
        if (watch.Sensors.Count == 0) return context.Result(this, CheckOutcome.NotSupported, Say("none"));
        var interval = hardware.Interval.TotalSeconds;
        var seconds = Math.Max(options.RefreshSeconds, 5 * interval);
        var start = clock.Now;
        await Waiting.UntilAsync(clock, seconds, null, cancellationToken, f => context.Report(f, Doing("readings"))).ConfigureAwait(false);
        var end = clock.Now;
        return Judge(context, watch.Sensors, watch.Readings, hardware.Providers, interval, start, end);
    }

    internal CheckResult Judge(CheckContext context, IReadOnlyList<SensorDescriptor> sensors, IReadOnlyList<Reading> readings, IReadOnlyList<ProviderStatus> providers, double interval, double start, double end)
    {
        if (readings.Count == 0) return context.Result(this, CheckOutcome.Failed, Say("silent"), new Measured().Add("readings", 0), [Why("readingsStuck")], [Do("restart")]);

        var steps = readings.Zip(readings.Skip(1), (a, b) => b.Time - a.Time).ToList();
        // The time before the first and after the last reading counts too: a source that stops at once has no distance between two readings.
        var longest = Math.Max(steps.Count > 0 ? steps.Max() : 0, Math.Max(readings[0].Time - start, end - readings[^1].Time));
        int alive = 0, changing = 0;
        for (var i = 0; i < sensors.Count; i++)
        {
            var values = readings.Where(r => i < r.Values.Length && float.IsFinite(r.Values[i])).Select(r => r.Values[i]).ToList();
            if (values.Count > 0) alive++;
            if (values.Distinct().Count() > 1) changing++;
        }
        var hanging = providers.Where(p => !p.Available && p.SensorCount > 0).ToList();
        var measured = new Measured().Add("readings", readings.Count).Add("reading_interval", steps.Count > 0 ? Numbers.Median(steps) : null, "s").Add("reading_gap", longest, "s")
            .Add("sensors_alive", alive).Add("sensors_changing", changing);

        var verdict = new Verdict();
        if (alive == 0) verdict.Failed(Say("empty"), Why("readingsStuck"), Do("restart"));
        if (longest > GapIntervals * interval) verdict.Attention(Say("late", N(longest, "0.0")), Why("busyPc"), Do("closePrograms"));
        if (hanging.Count > 0) verdict.Attention(Say("sourceSilent"), Why("sourceBusy"), Do("closeMonitoring"));
        // Load and clock never stand perfectly still for several seconds on a PC that is running.
        if (alive > 0 && changing == 0 && readings.Count >= 4) verdict.Attention(Say("frozen"), Why("readingsStuck"), Do("restart"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", readings.Count)), measured, verdict.Causes, verdict.Advice,
            hanging.Count > 0 ? new Dictionary<string, string> { ["silent_sources"] = string.Join(", ", hanging.Select(p => p.Provider)) } : null);
    }
}

/// <summary>
/// What happens when a source of readings fails and comes back. Seen for real during the long recording if possible. Otherwise with two stand-ins
/// in place of the hardware, one of which throws and hangs on purpose: the result is then marked as simulated and its sentence says so.
/// </summary>
internal sealed class SensorFailureCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        if (context.Get<LongRecording>(LongRecording.Key) is { } seen && Readings.Recovered(seen.Sensors, seen.Readings) is > 0 and var count)
            return context.Result(this, CheckOutcome.Passed, Say("observed", count), new Measured().Add("sensors_recovered", count));

        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var length = options.StandInSeconds;
        var steady = new StandIn("steady", (_, _) => { });
        // First third fine, then two errors and one call that does not return in time, then fine again.
        var failing = new StandIn("failing", (time, n) =>
        {
            if (time < length / 3 || time > length * 2 / 3) return;
            if (n % 2 == 0) throw new IOException("stand-in");
            Thread.Sleep(400);
        });
        var monitorOptions = new HardwareMonitorOptions
        {
            MinInterval = TimeSpan.FromMilliseconds(50), DefaultInterval = TimeSpan.FromMilliseconds(100), PollTimeout = TimeSpan.FromMilliseconds(150),
            RetryBackoffBase = TimeSpan.FromMilliseconds(100), RetryBackoffMax = TimeSpan.FromMilliseconds(200), Origin = DataOrigin.Simulated,
        };
        var samples = new List<TelemetrySample>();
        IReadOnlyList<SensorDescriptor> order;
        await using (var monitor = new HardwareMonitor([steady, failing], monitorOptions))
        {
            monitor.SampleAvailable += s => { lock (samples) samples.Add(s); };
            await monitor.StartAsync(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            // The stand-ins and this monitor use the clock of the PC, whatever the host has.
            await Waiting.UntilAsync(MonotonicClock.Shared, length + 1, null, cancellationToken, f => context.Report(f, Doing("standIn"))).ConfigureAwait(false);
            order = monitor.Sensors;
        }
        // The monitor sorts sensors for the display.
        var first = order[0].Name == steady.Sensors[0].Name;
        return Judge(context, [.. samples.Select(s => first ? s : new TelemetrySample(s.Time, [s.Values[1], s.Values[0]]))]) with { Origin = DataOrigin.Simulated };
    }

    /// <summary>Column 0 is the source that works, column 1 the one that fails for a while. Neither ever reads zero.</summary>
    internal CheckResult Judge(CheckContext context, IReadOnlyList<TelemetrySample> samples)
    {
        var lost = samples.Count(s => float.IsNaN(s.Values[1]));
        var measured = new Measured().Add("readings", samples.Count).Add("readings_lost", lost);
        var facts = new Dictionary<string, string> { ["source"] = "stand-in" };
        CheckResult Bad(string text) => context.Result(this, CheckOutcome.Failed, Say(text), measured, [Why("programError")], [Do("report")], facts);
        if (samples.Count == 0 || samples.Any(s => float.IsNaN(s.Values[0]))) return Bad("othersAffected");
        if (samples.Any(s => s.Values.Any(v => v == 0))) return Bad("zero");
        if (lost == 0) return Bad("unnoticed");
        if (float.IsNaN(samples[^1].Values[1])) return Bad("noRecovery");
        return context.Result(this, CheckOutcome.Passed, Say("standIn"), measured, facts: facts);
    }

    private sealed class StandIn(string name, Action<double, int> trouble) : ITelemetryProvider
    {
        private double _start = double.NaN;
        private int _polls;

        public string Name => "stand-in " + name;
        public IReadOnlyList<SensorDescriptor> Sensors { get; } =
        [
            new()
            {
                Id = "stand-in/" + name, Name = name, Hardware = HardwareKind.System, HardwareName = "stand-in", Kind = SensorKind.Other, Unit = "", Provider = "stand-in " + name,
                Origin = DataOrigin.Simulated,
            },
        ];
        public IReadOnlyList<UnavailableSensor> Unavailable => [];
        public ProviderStatus Initialize() => new(Name, true, 1);

        public void Poll(Span<float> values)
        {
            var now = MonotonicClock.Shared.Now;
            if (double.IsNaN(_start)) _start = now;
            _polls++;
            trouble(now - _start, _polls);
            values[0] = _polls;
        }

        public void Dispose() { }
    }
}
