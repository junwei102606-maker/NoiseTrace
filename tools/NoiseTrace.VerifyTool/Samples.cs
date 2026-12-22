using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Verification.Packages;

namespace NoiseTrace.VerifyTool;

/// <summary>
/// Example packages, the same every time. Nothing in them was measured: the origin, the names of the devices, the note and the name of the file all say so.
/// </summary>
internal static class Samples
{
    private const string Mark = " (simulated)", Note = "Example made by the developers of NoiseTrace. Simulated, not measured on a real PC.";
    private const string Version = "0.12.0", OtherVersion = "0.13.0-sample";
    private const string Format = "48000 Hz / 32-bit float / 2 ch";

    /// <summary>The date of the packages and of the report made from them.</summary>
    public static DateTimeOffset Date { get; } = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    public static async Task WriteAsync(string folder, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(folder);
        // Without the names of this PC: the packages must not depend on who makes them, and there is nothing in them that could be private.
        var packages = new VerificationPackages(() => new PrivateNames(), english: Words.Load("en"));
        var contents = new List<(StoredFile, PackageContent)>();
        foreach (var (name, run) in All())
        {
            var path = Path.Combine(folder, name + VerificationPackages.Extension);
            await packages.ExportAsync(run, new PackageOptions(), path, cancellationToken).ConfigureAwait(false);
            contents.Add((new StoredFile(Path.GetFileName(path), new FileInfo(path).Length, false, null), await packages.ReadAsync(path, cancellationToken).ConfigureAwait(false)));
        }
        var statistics = Statistics.Of(PackageLibrary.Combine(contents), includeSimulated: true);
        foreach (var language in new[] { "en", "zh-CN" }) Reports.Write(Path.Combine(folder, "report-" + language), statistics, Words.Load(language), Date);
    }

    public static IReadOnlyList<(string Name, VerificationRun Run)> All() =>
    [
        ("simulated-desktop-everything-passed", Full(Version, 0, Desktop)),
        ("simulated-laptop-without-microphone", WithoutMicrophone()),
        ("simulated-pc-microphone-refused", Refused()),
        ("simulated-noise-source-confirmed", Noise(3, Desktop, NoiseSuspicion.GpuWhine, Whine, new UserFeedback
        {
            Verdict = FeedbackVerdict.Correct, ActualSource = NoiseSource.GpuElectronics, Evidence = SourceEvidence.ComparisonTest, EvidenceText = "Example text: with another graphics card the whine was gone.",
        })),
        ("simulated-noise-only-a-guess", Noise(4, Laptop, NoiseSuspicion.Fan, Rushing, new UserFeedback { Verdict = FeedbackVerdict.Wrong, ActualSource = NoiseSource.CpuFan, ActualText = "Example text: sounds like the fan to me.", Evidence = SourceEvidence.Guess })),
        ("simulated-other-version", OneProblem()),
    ];

    // ------------------------------------------------------------------ devices

    private static SystemFacts Desktop { get; } = new()
    {
        OsVersion = "Windows 11 26100", Architecture = "X64", Runtime = ".NET 10.0.1", CpuName = "AMD Ryzen 7 7700X" + Mark, GpuNames = ["NVIDIA GeForce RTX 4070" + Mark], LogicalProcessors = 16, MemoryMegabytes = 32 * 1024,
        Microphones = [new MicrophoneFacts { FormFactor = "Microphone", IsDefault = true, IsActive = true, MixFormat = Format, SampleRates = [44100, 48000, 96000], Raw = Tristate.Yes, Effects = Tristate.No, Origin = DataOrigin.Simulated }],
        Sensors =
        [
            new(SensorRole.CpuLoad, HardwareKind.Cpu, 1, "Windows", null), new(SensorRole.CpuTemperature, HardwareKind.Cpu, 1, "LibreHardwareMonitor", null), new(SensorRole.CpuPower, HardwareKind.Cpu, 1, "LibreHardwareMonitor", null),
            new(SensorRole.CpuFanRpm, HardwareKind.Cooling, 1, "LibreHardwareMonitor", null), new(SensorRole.CaseFanRpm, HardwareKind.Cooling, 2, "LibreHardwareMonitor", null), new(SensorRole.GpuLoad, HardwareKind.Gpu, 1, "NVML", null),
            new(SensorRole.GpuTemperature, HardwareKind.Gpu, 1, "NVML", null), new(SensorRole.GpuPower, HardwareKind.Gpu, 1, "NVML", null), new(SensorRole.GpuFanPercent, HardwareKind.Gpu, 1, "NVML", null),
            new(SensorRole.PumpRpm, HardwareKind.Cooling, 0, null, UnavailableReason.NotPresent),
        ],
    };

    private static SystemFacts Laptop { get; } = new()
    {
        OsVersion = "Windows 11 22631", Architecture = "X64", Runtime = ".NET 10.0.1", CpuName = "Intel Core i7-1260P" + Mark, GpuNames = ["Intel Iris Xe Graphics" + Mark], LogicalProcessors = 16, MemoryMegabytes = 16 * 1024, HasBattery = true,
        Microphones = [new MicrophoneFacts { FormFactor = "Microphone", IsDefault = true, IsActive = true, MixFormat = "48000 Hz / 32-bit float / 4 ch", SampleRates = [48000], Raw = Tristate.No, Effects = Tristate.Yes, Origin = DataOrigin.Simulated }],
        Sensors =
        [
            new(SensorRole.CpuLoad, HardwareKind.Cpu, 1, "Windows", null), new(SensorRole.BatteryLevel, HardwareKind.Battery, 1, "Windows", null), new(SensorRole.AcOnline, HardwareKind.Battery, 1, "Windows", null),
            new(SensorRole.CpuTemperature, HardwareKind.Cpu, 0, null, UnavailableReason.NeedsDriver), new(SensorRole.CpuFanRpm, HardwareKind.Cooling, 0, null, UnavailableReason.NotExposedByFirmware), new(SensorRole.GpuPower, HardwareKind.Gpu, 0, null, UnavailableReason.VendorInterfaceUnavailable),
        ],
    };

    private static SystemFacts Office { get; } = new()
    {
        OsVersion = "Windows 10 19045", Architecture = "X64", Runtime = ".NET 10.0.1", CpuName = "Intel Core i5-9500" + Mark, GpuNames = ["AMD Radeon RX 6600" + Mark], LogicalProcessors = 6, MemoryMegabytes = 16 * 1024,
        Microphones = [new MicrophoneFacts { FormFactor = "Headset", IsDefault = true, IsActive = true, MixFormat = "16000 Hz / 16-bit / 1 ch", SampleRates = [16000], Raw = Tristate.Unknown, Effects = Tristate.Unknown, Origin = DataOrigin.Simulated }],
        Sensors = [new(SensorRole.CpuLoad, HardwareKind.Cpu, 1, "Windows", null), new(SensorRole.CpuTemperature, HardwareKind.Cpu, 0, null, UnavailableReason.NeedsElevation), new(SensorRole.GpuPower, HardwareKind.Gpu, 1, "ADLX", null), new(SensorRole.GpuFanRpm, HardwareKind.Gpu, 1, "ADLX", null)],
    };

    // ------------------------------------------------------------------ runs

    private static VerificationRun Run(VerificationMode mode, string version, int number, SystemFacts system, double seconds, IReadOnlyList<CheckResult> checks) => new()
    {
        Id = new Guid(number + 1, 0, 0, new byte[8]), Mode = mode, StartedUtc = Date.AddHours(-20 + 3 * number), Seconds = seconds, AppVersion = version, Origin = DataOrigin.Simulated, System = system, Checks = checks, Notes = Note,
        // Made up as well: a curve that rises at the beginning and stays.
        Performance = [.. Enumerable.Range(0, 60).Select(i => new PerformancePoint(Math.Round(seconds * i / 59, 1), Math.Round(4 + number + 3 * Math.Sin(i * 0.7 + number), 1), Math.Round(210 + 8 * number + 30 * (1 - Math.Exp(-i / 6.0)), 1), 0, 0))],
    };

    private static CheckResult Check(string id, CheckGroup group, CheckOutcome outcome, LocalizedText summary, params IReadOnlyList<Measurement> measurements) =>
        new() { Id = id, Group = group, Outcome = outcome, Summary = summary, Measurements = measurements, Origin = DataOrigin.Simulated, Seconds = 2 };

    private static CheckResult Ok(string id, CheckGroup group, LocalizedText? summary = null, params IReadOnlyList<Measurement> measurements) => Check(id, group, CheckOutcome.Passed, summary ?? new($"verify.result.{id}.ok"), measurements);

    /// <summary>The checks that work without a microphone and without a person, as the quick validation runs them.</summary>
    private static List<CheckResult> Machine(SystemFacts pc) =>
    [
        Ok("system.windows", CheckGroup.System, new("verify.result.system.windows.ok", pc.OsVersion)),
        Ok("system.hardware", CheckGroup.System, null, new Measurement("logical_processors", pc.LogicalProcessors), new Measurement("graphics_cards", pc.GpuNames.Count), new Measurement("memory_total", pc.MemoryMegabytes!.Value / 1024.0, "GB")),
        Ok("sensors.list", CheckGroup.Sensors, new(Devices.ReadingsOf(pc) switch { "fans" => "verify.result.sensors.list.ok", "temperature" => "verify.result.sensors.list.okNoFans", _ => "verify.result.sensors.list.loadOnly" }, pc.Sensors.Sum(s => s.Count))) with
            { Outcome = Devices.ReadingsOf(pc) == "load" ? CheckOutcome.Attention : CheckOutcome.Passed },
        Ok("sensors.refresh", CheckGroup.Sensors, new("verify.result.sensors.refresh.ok", 10), new Measurement("reading_interval", 1.0, "s")),
        Ok("signal.spectrum", CheckGroup.Signal, new("verify.result.signal.spectrum.ok", 24), new Measurement("frequency_error", 0.02, "%")),
        Ok("performance.basic", CheckGroup.Performance, new("verify.result.performance.basic.ok", pc.LogicalProcessors * 9), new Measurement("speed", pc.LogicalProcessors * 9, "x"), new Measurement("memory_own", 230, "MB")),
        Ok("storage.session", CheckGroup.Storage, null, new Measurement("store_time", 41, "ms"), new Measurement("report_time", 320, "ms")),
    ];

    private static List<CheckResult> Listening(SystemFacts pc)
    {
        var facts = new Dictionary<string, string> { ["form_factor"] = pc.Microphones[0].FormFactor!, ["format"] = pc.Microphones[0].MixFormat! };
        return
        [
            Ok("audio.devices", CheckGroup.Audio, new("verify.result.audio.devices.one"), new Measurement("microphones", 1)) with { Facts = facts },
            Ok("audio.capture", CheckGroup.Audio, null, new Measurement("open_time", 180, "ms"), new Measurement("latency", 10, "ms")) with { Facts = facts },
            Ok("audio.quality", CheckGroup.Audio, null, new Measurement("level", -52, "dBFS"), new Measurement("noise_floor", -61, "dBFS"), new Measurement("bandwidth", 20500, "Hz")),
            Ok("audio.buffer", CheckGroup.Audio, null, new Measurement("delay_max", 24, "ms"), new Measurement("blocks_dropped", 0)),
        ];
    }

    private static VerificationRun Full(string version, int number, SystemFacts pc) => Run(VerificationMode.Full, version, number, pc, 905,
    [
        .. Machine(pc), .. Listening(pc),
        Ok("audio.samplerates", CheckGroup.Audio, new("verify.result.audio.samplerates.ok", 2), new Measurement("rates_tested", 2), new Measurement("rates_working", 2)),
        Ok("audio.continuous", CheckGroup.Audio, new("verify.result.audio.continuous.ok", 10), new Measurement("recorded", 600, "s"), new Measurement("lost_share", 0, "%")),
        Ok("audio.clock", CheckGroup.Audio, new("verify.result.audio.clock.ok", "0.07"), new Measurement("clock_difference", 19, "ppm"), new Measurement("clock_uncertainty", 3, "ppm")),
        Ok("audio.sync", CheckGroup.Audio, new("verify.result.audio.sync.ok", "0.6", "0.3"), new Measurement("reading_delay", 0.6, "s")),
        Ok("load.change", CheckGroup.Sensors, new("verify.result.load.change.ok", 6)),
        Ok("performance.load", CheckGroup.Performance, new("verify.result.performance.load.ok", 5, 34), new Measurement("cpu_own", 5, "%"), new Measurement("memory_growth", 3, "MB")),
        Ok("performance.background", CheckGroup.Performance, new("verify.result.performance.background.ok", 15)),
        Ok("sensors.failure", CheckGroup.Sensors, new("verify.result.sensors.failure.standIn")),
        Ok("storage.replay", CheckGroup.Storage),
        Ok("storage.disk", CheckGroup.Storage, new("verify.result.storage.disk.ok", 21, 366), new Measurement("disk_speed", 850, "MB/s")),
        Ok("storage.exports", CheckGroup.Storage, new("verify.result.storage.exports.ok", 8)),
        Ok("audio.switch", CheckGroup.Audio), Ok("audio.unplug", CheckGroup.Audio),
        Ok("performance.memory", CheckGroup.Performance, new("verify.result.performance.memory.ok", 25), new Measurement("memory_growth", 1, "MB")),
    ]);

    private static readonly string[] NeedMicrophone = ["audio.capture", "audio.quality", "audio.buffer"];

    private static VerificationRun WithoutMicrophone()
    {
        var pc = Laptop with { Microphones = [] };
        return Run(VerificationMode.Quick, Version, 1, pc, 38,
        [
            .. Machine(pc), Check("audio.devices", CheckGroup.Audio, CheckOutcome.NotConnected, new("verify.result.audio.devices.none"), new Measurement("microphones", 0)) with { Advice = [new("verify.do.connectMicrophone")] },
            .. NeedMicrophone.Select(id => Check(id, CheckGroup.Audio, CheckOutcome.NotConnected, new("verify.run.noMicrophone")) with { Advice = [new("verify.do.connectMicrophone")] }),
        ]);
    }

    private static VerificationRun Refused() => Run(VerificationMode.Quick, Version, 2, Office, 36,
    [
        .. Machine(Office), Check("audio.devices", CheckGroup.Audio, CheckOutcome.PermissionDenied, new("verify.result.audio.devices.denied"), new Measurement("microphones", 1)) with { Advice = [new("verify.do.allowMicrophone")] },
        .. NeedMicrophone.Select(id => Check(id, CheckGroup.Audio, CheckOutcome.PermissionDenied, new("verify.run.micDenied")) with { Advice = [new("verify.do.allowMicrophone")] }),
    ]);

    /// <summary>The same PC as in the first sample with an invented later version, so that there is something to compare.</summary>
    private static VerificationRun OneProblem()
    {
        var run = Full(OtherVersion, 5, Desktop);
        return run with
        {
            Checks = [.. run.Checks.Select(c => c.Id switch
            {
                "audio.quality" => c with { Outcome = CheckOutcome.Attention, Summary = new("verify.result.audio.quality.quiet") },
                "storage.exports" => c with { Outcome = CheckOutcome.Failed, Summary = new("verify.result.storage.exports.failed", 1, 8), Error = "IOException 0x80070070" },
                "audio.unplug" or "audio.switch" => c with { Outcome = CheckOutcome.NotRun, Summary = new($"verify.result.{c.Id}.skipped") },
                _ => c,
            })],
        };
    }

    // ------------------------------------------------------------------ noise tests

    private static VerificationRun Noise(int number, SystemFacts pc, NoiseSuspicion suspicion, DiagnosisFacts diagnosis, UserFeedback feedback)
    {
        var known = feedback.Evidence != SourceEvidence.Guess;
        var run = Run(VerificationMode.Noise, Version, number, pc, 290,
        [
            Ok("noise.record", CheckGroup.Noise, new("verify.noise.recorded"), new Measurement("noise_seconds", 150, "s"), new Measurement("noise_steps", 6)),
            Ok("noise.analysis", CheckGroup.Noise, new("verify.noise.analysed"), new Measurement("noise_tones", diagnosis.Tones.Count)),
            Check("noise.feedback", CheckGroup.Noise, known ? CheckOutcome.Passed : CheckOutcome.NeedsConfirmation, new(known ? "verify.noise.feedback.confirmed" : "verify.noise.feedback.disagreed")),
        ]);
        return run with { Noise = new NoiseObservation { Suspicion = suspicion, Diagnosis = diagnosis, DiagnosedUtc = run.StartedUtc.AddHours(1), Feedback = feedback with { GivenUtc = run.StartedUtc.AddHours(1) } } };
    }

    private static readonly double[] Bands = [100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 16000];

    /// <summary>A falling background with a hump at one place, as an equation would draw it and no room.</summary>
    private static float[] Curve(double offset, double humpHz, double humpDb) =>
        [.. Bands.Select(hz => (float)Math.Round(-48 - 7 * Math.Log10(hz / 100) + offset + humpDb * Math.Exp(-Math.Pow(Math.Log2(hz / humpHz) / 0.25, 2)), 1))];

    private static DiagnosisFacts Whine { get; } = new()
    {
        Headline = new("analysis.headline.source", new LocalizedText("term.FindingKind.SteadyTone"), new LocalizedText("term.NoiseSource.GpuElectronics")), State = SoundState.WorthWatching, Confidence = ConfidenceLevel.Moderate, Traits = SoundTraits.HighTone,
        Sources = [new(NoiseSource.GpuElectronics, SupportLevel.Strong), new(NoiseSource.PowerSupplyElectronics, SupportLevel.Weak)], Tones = [new(8210, -46.5, 14.2, 0.62)], BandCentersHz = Bands,
        BandLevels = new Dictionary<string, float[]> { ["environment"] = Curve(-6, 8000, 0), ["idle"] = Curve(-2, 8000, 1), ["active"] = Curve(1, 8000, 22), ["recovery"] = Curve(-2, 8000, 1) },
    };

    private static DiagnosisFacts Rushing { get; } = new()
    {
        Headline = new("analysis.headline.normal"), State = SoundState.Normal, Confidence = ConfidenceLevel.Low, Traits = SoundTraits.Airflow, Sources = [new(NoiseSource.Airflow, SupportLevel.Weak)], BandCentersHz = Bands,
        BandLevels = new Dictionary<string, float[]> { ["idle"] = Curve(-3, 500, 1), ["active"] = Curve(3, 500, 4) },
    };
}
