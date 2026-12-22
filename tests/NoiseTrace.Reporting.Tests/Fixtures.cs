using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Hardware;
using NoiseTrace.Simulation;

namespace NoiseTrace.Reporting.Tests;

/// <summary>
/// Sessions for the tests. Sound and telemetry come from the simulator and the real feature extraction; the analysis
/// is written by hand, with levels, frequencies and tone tracks taken from that data so that text and charts agree.
/// </summary>
internal static class Fixtures
{
    public const string Cpu = "AMD Ryzen 7 7800X3D 8-Core Processor";
    public const string Gpu = "NVIDIA GeForce RTX 4070 SUPER";
    public const string Board = "MSI MAG B650 TOMAHAWK WIFI";
    public const string Disk = "Samsung SSD 990 PRO 2TB";
    public const string Microphone = "Microphone (Blue Yeti 4471)";
    public const string Manufacturer = "Micro-Star International";
    public const string Model = "MS-7D75";
    public const string Os = "Windows 11 Pro 26100.1742";
    public const string UserName = "annalena.kovacs";
    public const string MachineName = "KOVACS-TOWER";
    public const string OtherUser = "bertram";

    public static readonly DateTimeOffset Created = new(2026, 12, 19, 19, 42, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset Generated = new(2026, 12, 20, 14, 3, 0, TimeSpan.FromHours(8));

    /// <summary>The machine the redaction tests pretend to run on.</summary>
    public static readonly RedactionEnvironment Environment = new()
    {
        UserName = UserName, MachineName = MachineName, UserProfilePath = @"C:\Users\" + UserName,
    };

    public static readonly ReportOptions Options = new() { GeneratedAt = Generated, AppVersion = "0.9.0" };

    /// <summary>A localizer with everything the application would register.</summary>
    public static JsonLocalizer Localizer(string language = "en") => new JsonLocalizer(language)
        .RegisterAssembly(typeof(Terms).Assembly)
        .RegisterAssembly(typeof(HardwareText).Assembly)
        .RegisterAssembly(typeof(ScenarioCatalog).Assembly)
        .RegisterAssembly(typeof(SessionAnalyzer).Assembly)
        .RegisterAssembly(typeof(ReportExporter).Assembly)
        .RegisterAssembly(typeof(Fixtures).Assembly);

    public static ReportExporter Exporter(string language = "en") => new(Localizer(language), Environment);

    private static readonly Lazy<SimulatedRecording> Recording =
        new(() => ScenarioRenderer.Render("gpu-coil-whine", new RenderOptions { Seconds = 84, Seed = 5 }));

    private static readonly Lazy<FeatureCollector> Collected =
        new(() => FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(Recording.Value.SampleRate), Recording.Value.Audio));

    private static readonly Lazy<SessionData> SimulatedSession = new(() => Build(simulated: true));
    private static readonly Lazy<SessionData> NamedSession = new(() => Build(simulated: false));

    /// <summary>A simulated session as Demo Mode would record it, with analysis, comparison, map and events.</summary>
    public static SessionData Simulated => SimulatedSession.Value;

    /// <summary>
    /// The same numbers with invented real-world names and <see cref="DataOrigin.Real"/>, to test what happens to
    /// names and what a report without a simulation label looks like. Never written to disk as a sample.
    /// </summary>
    public static SessionData Named => NamedSession.Value;

    public static SessionData Minimal { get; } = new()
    {
        Manifest = new SessionManifest { Id = new Guid("11111111-2222-3333-4444-555555555555"), CreatedUtc = Created, DurationSeconds = 4.2 },
    };

    public static SessionData With(SessionData source, Func<SessionManifest, SessionManifest>? manifest = null,
        Func<AnalysisReport?, AnalysisReport?>? analysis = null, IReadOnlyList<TimelineEvent>? events = null, bool features = true,
        bool spectrogram = true, TelemetrySeries? telemetry = null) => new()
    {
        Manifest = manifest?.Invoke(source.Manifest) ?? source.Manifest,
        Features = features ? source.Features : null,
        Spectrogram = spectrogram ? source.Spectrogram : null,
        Envelope = source.Envelope,
        Telemetry = telemetry ?? source.Telemetry,
        Events = events ?? source.Events,
        Segments = source.Segments,
        Map = source.Map,
        Analysis = analysis is null ? source.Analysis : analysis(source.Analysis),
        AudioPath = source.AudioPath,
    };

    /// <summary>Adds one finding for every <see cref="FindingKind"/>.</summary>
    public static SessionData EveryKind(SessionData source) => With(source, analysis: report => report! with
    {
        Findings =
        [
            .. report.Findings,
            .. Enum.GetValues<FindingKind>().Select((kind, i) => new Finding
            {
                Id = "kind-" + kind,
                Kind = kind,
                Severity = (FindingSeverity)(i % 4),
                Confidence = (ConfidenceLevel)(i % 4),
                Title = new LocalizedText("sample.generic.title", Terms.Text(kind)),
                Summary = new LocalizedText("sample.generic.summary"),
                PossibleSources = [new SourceHypothesis { Source = (NoiseSource)i, Support = (SupportLevel)(i % 4) }],
                Metrics = new Dictionary<string, double> { ["index"] = i },
            }),
        ],
    });

    private static SessionData Build(bool simulated)
    {
        var r = Recording.Value;
        var features = Collected.Value.ToFeatureSeries();
        var telemetry = Telemetry(r, simulated);
        var gpuPower = telemetry.IndicesWithRole(SensorRole.GpuPower).First();
        var tone = LoudestTone(features, 6000, 11000);
        var track = Track(features, tone, 1);
        var events = new List<TimelineEvent>
        {
            new() { Time = 6.1, Kind = EventKind.GameStarted },
            new() { Time = 12.4, Kind = EventKind.NoiseStarted },
            new() { Time = 26.2, Kind = EventKind.GameClosed },
            new() { Time = 34.0, Kind = EventKind.GameStarted },
            new() { Time = 48.0, Kind = EventKind.FrameLimitOn },
            new() { Time = 62.0, Kind = EventKind.FrameLimitOff },
            new() { Time = 72.0, Kind = EventKind.GameClosed, Origin = EventOrigin.Automatic },
            new()
            {
                Time = 77.5, Kind = EventKind.Custom,
                Label = simulated ? "Moved the microphone, \"closer\" to the case" : $"{UserName} moved the {Gpu}, notes in C:\\Users\\{OtherUser}\\noise.txt",
            },
        };
        var segments = r.Phases.Select((p, i) => new SessionSegment
        {
            Id = "s" + i, Start = p.Start, End = p.End, Condition = Condition(p), Label = new LocalizedText("sample.condition." + Condition(p)),
            Repeat = r.Phases.Take(i).Count(q => Condition(q) == Condition(p)) + 1,
        }).ToList();

        return new SessionData
        {
            Manifest = new SessionManifest
            {
                Id = new Guid("8c2f6f0e-4a57-4d0a-9d5c-0f6f2f0b7a11"),
                Name = simulated ? "Coil whine, demo" : $"Whine on {MachineName}",
                Notes = simulated ? "" : $"Recorded by {UserName} next to the {Model}. Audio: C:\\Users\\{UserName}\\Music\\whine.wav",
                CreatedUtc = Created,
                DurationSeconds = r.Seconds,
                State = SessionState.Complete,
                Origin = simulated ? DataOrigin.Simulated : DataOrigin.Real,
                AppVersion = "0.9.0",
                Audio = new AudioCaptureSummary
                {
                    DeviceName = simulated ? "Demo microphone (simulated)" : Microphone,
                    Kind = simulated ? AudioSourceKind.Simulator : AudioSourceKind.Microphone,
                    SampleRate = r.SampleRate,
                    Format = new AudioFormat(r.SampleRate, 1, 32, true).ToString(),
                    RawMode = simulated ? Tristate.Unknown : Tristate.Yes,
                    SystemEffects = simulated ? Tristate.Unknown : Tristate.No,
                },
                Machine = simulated
                    ? r.Machine
                    : new MachineInfo
                    {
                        CpuName = Cpu, GpuNames = [Gpu], MotherboardName = Board, SystemManufacturer = Manufacturer, SystemModel = Model,
                        OsDescription = Os, TotalMemoryMegabytes = 32768,
                    },
                TelemetryIntervalSeconds = 1,
                SensorCount = telemetry.Sensors.Count,
                AverageLevelDb = (float)Db.FromPower(features.RmsDb.Average(v => Db.ToPower(v))),
                PeakLevelDb = features.PeakDb.Max(),
                Tags = simulated ? [] : ["for " + UserName],
            },
            Features = features,
            Spectrogram = Collected.Value.ToSpectrogram(),
            Envelope = Collected.Value.ToEnvelope(),
            Telemetry = telemetry,
            Events = events,
            Segments = segments,
            Map = new AcousticMapInfo { LayoutId = "tower", DistanceNote = "10 cm", Positions = [] },
            Analysis = Report(r, features, telemetry, gpuPower, tone, track, simulated),
            AudioPath = simulated ? null : $"C:\\Users\\{UserName}\\AppData\\Local\\NoiseTrace\\audio.wav",
        };
    }

    // ---- sessions with a report of the real analysis ----

    /// <summary>A free recording in Demo Mode: a game starts and stops, the graphics card whines.</summary>
    public static SessionData AnalysedRecording(double seconds) =>
        Analysed(ScenarioRenderer.Render("gpu-coil-whine", new RenderOptions { Seconds = seconds, Seed = 3 }), "Demo: coil whine", SessionKind.FreeRecording, [], null);

    /// <summary>The charger test: unplugged and plugged in by turns.</summary>
    public static SessionData AnalysedChargerTest()
    {
        var r = ScenarioRenderer.Render("laptop-charger-buzz", new RenderOptions { Seconds = 120, Seed = 4 });
        var segments = r.Phases.Select((p, i) =>
        {
            var condition = p.Phase.ChargerConnected == false ? "ac-off" : "ac-on";
            return new SessionSegment
            {
                Id = "s" + i, Start = p.Start + 1, End = p.End, Condition = condition, Repeat = i / 2 + 1,
                Label = new LocalizedText(condition == "ac-on" ? "sample.condition.acOn" : "sample.condition.acOff"),
            };
        }).ToList();
        return Analysed(r, "Demo: charger test", SessionKind.GuidedTest, segments, null);
    }

    /// <summary>An acoustic map: the probe moves to six places while the graphics card is busy.</summary>
    public static SessionData AnalysedMap()
    {
        (string Id, double X, double Y)[] places = [("front", 0.02, 0.45), ("top", 0.5, 0.03), ("rear", 0.97, 0.25), ("gpu", 0.6, 0.58), ("psu", 0.85, 0.92), ("floor", 0.3, 0.97)];
        const double settle = 20, each = 10;
        var r = ScenarioRenderer.Render("gpu-coil-whine", new RenderOptions
        {
            Seconds = settle + places.Length * each, Seed = 6,
            ControlsAt = t =>
            {
                var place = places[Math.Clamp((int)((t - settle) / each), 0, places.Length - 1)];
                return new SimulationControls { Workload = Workload.FullLoad, Probe = new ProbePosition(place.X, place.Y) };
            },
        });
        var positions = places.Select(p => new MapPosition { Id = p.Id, Label = new LocalizedText("sample.position." + p.Id), X = p.X, Y = p.Y }).ToList();
        var segments = positions.Select((p, i) => new SessionSegment
        {
            Id = "p" + i, PositionId = p.Id, Condition = "pos:" + p.Id, Label = p.Label, Start = settle + i * each + 1, End = settle + (i + 1) * each,
        }).ToList();
        return Analysed(r, "Demo: acoustic map", SessionKind.AcousticMap, segments, new AcousticMapInfo { LayoutId = "tower", Positions = positions });
    }

    private static SessionData Analysed(SimulatedRecording r, string name, SessionKind kind, IReadOnlyList<SessionSegment> segments, AcousticMapInfo? map)
    {
        var sound = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(r.SampleRate), r.Audio);
        var features = sound.ToFeatureSeries();
        SessionData Session(AnalysisReport? report) => new()
        {
            Manifest = new SessionManifest
            {
                Id = new Guid("5d0f5c2a-7a0e-4b52-9d5f-3a2f1a7c9e10"), Name = name, Kind = kind, CreatedUtc = Created, DurationSeconds = r.Seconds, State = SessionState.Complete,
                Origin = r.Origin, AppVersion = "0.9.0", Machine = r.Machine, TelemetryIntervalSeconds = 1, SensorCount = r.Sensors.Count,
                Audio = new AudioCaptureSummary { DeviceName = "Demo microphone (simulated)", Kind = AudioSourceKind.Simulator, SampleRate = r.SampleRate, Format = new AudioFormat(r.SampleRate, 1, 32, true).ToString() },
                AverageLevelDb = Db.FromPower(features.RmsDb.Average(v => Db.ToPower(v))), PeakLevelDb = features.PeakDb.Max(),
            },
            Features = features, Spectrogram = sound.ToSpectrogram(), Envelope = sound.ToEnvelope(), Telemetry = r.ToTelemetrySeries(), Segments = segments, Map = map,
            Events =
            [
                .. r.PowerEvents.Select(e => new TimelineEvent { Time = e.Time, Kind = e.Kind == PowerEventKind.AcConnected ? EventKind.ChargerPlugged : EventKind.ChargerUnplugged, Origin = EventOrigin.Automatic }),
                .. kind != SessionKind.FreeRecording ? [] : r.Phases.Skip(1).Select((p, i) => (Phase: p, Before: r.Phases[i])).Where(p => p.Phase.Phase.Workload != p.Before.Phase.Workload)
                    .Select(p => new TimelineEvent { Time = p.Phase.Start, Kind = p.Phase.Phase.Workload == Workload.Game ? EventKind.GameStarted : EventKind.GameClosed }),
            ],
            Analysis = report,
        };
        return Session(new SessionAnalyzer().Analyze(Session(null), new AnalysisOptions()) with { GeneratedUtc = Created });
    }

    private static string Condition(RenderedPhase phase) => phase.Phase.Workload == Workload.Idle ? "idle" : phase.Phase.FrameCap ? "cap" : "game";

    private static TelemetrySeries Telemetry(SimulatedRecording r, bool simulated)
    {
        var series = r.ToTelemetrySeries();
        // A sensor that drops out for a while and one that never delivers: both must stay empty, not zero.
        var values = series.Values.Select(v => (float[])v.Clone()).ToArray();
        var fan = series.IndicesWithRole(SensorRole.CaseFanRpm).First();
        for (var i = 40; i < 47; i++) values[fan][i] = float.NaN;
        Array.Fill(values[series.IndicesWithRole(SensorRole.PumpRpm).First()], float.NaN);
        if (simulated) return new TelemetrySeries { Sensors = series.Sensors, Time = series.Time, Values = values };

        var names = new Dictionary<HardwareKind, string> { [HardwareKind.Cpu] = Cpu, [HardwareKind.Gpu] = Gpu, [HardwareKind.Motherboard] = Board, [HardwareKind.Storage] = Disk };
        return new TelemetrySeries
        {
            Sensors =
            [
                .. series.Sensors.Select(s => s with
                {
                    Origin = DataOrigin.Real,
                    Provider = "Windows",
                    Id = s.Id.Replace("sim/", "nvidia-rtx4070/"),
                    HardwareName = names.GetValueOrDefault(s.Hardware, s.Hardware.ToString()),
                }),
            ],
            Time = series.Time,
            Values = values,
        };
    }

    /// <summary>Median frequency of the strongest peaks between two frequencies.</summary>
    private static double LoudestTone(FeatureSeries f, double low, double high)
    {
        var peaks = f.Tones.SelectMany(t => t).Where(p => p.FrequencyHz > low && p.FrequencyHz < high).OrderByDescending(p => p.LevelDb).Take(60).ToList();
        return peaks.Select(p => (double)p.FrequencyHz).Order().ElementAt(peaks.Count / 2);
    }

    private static ToneTrack Track(FeatureSeries f, double hz, int id)
    {
        var points = new List<(double Time, TonalPeak Peak)>();
        for (var i = 0; i < f.Count; i++)
            foreach (var peak in f.Tones[i])
                if (Math.Abs(peak.FrequencyHz / hz - 1) < 0.01)
                {
                    points.Add((f.Time[i], peak));
                    break;
                }
        var sorted = points.Select(p => p.Peak.FrequencyHz).Order().ToList();
        return new ToneTrack
        {
            Id = id, StartTime = points[0].Time, EndTime = points[^1].Time, MedianHz = sorted[sorted.Count / 2], MinHz = sorted[0], MaxHz = sorted[^1],
            SpreadCents = 1200 * Math.Log2(sorted[sorted.Count * 3 / 4] / sorted[sorted.Count / 4]),
            MedianLevelDb = points.Select(p => p.Peak.LevelDb).Order().ElementAt(points.Count / 2),
            MaxLevelDb = points.Max(p => p.Peak.LevelDb),
            MedianProminenceDb = points.Select(p => p.Peak.ProminenceDb).Order().ElementAt(points.Count / 2),
            Coverage = points.Count / (double)f.Count,
            Times = [.. points.Select(p => p.Time)], Hz = [.. points.Select(p => p.Peak.FrequencyHz)], LevelDb = [.. points.Select(p => p.Peak.LevelDb)],
        };
    }

    private static string Hz(double hz) => FrequencyBand.FormatHz(hz);
    private static string One(double value) => value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    private static AnalysisReport Report(SimulatedRecording r, FeatureSeries f, TelemetrySeries telemetry, int gpuPower, double tone, ToneTrack track, bool simulated)
    {
        var comparison = Compare(r, f, tone);
        var power = telemetry.Sensors[gpuPower];
        var roles = telemetry.Sensors.ToDictionary(s => s.Role);
        var toneLabel = new LocalizedText("sample.feature.tone", Hz(tone));
        var toneBand = f.Config.Bands.First(b => b.Contains(tone));
        var airLabel = new LocalizedText("sample.feature.band", "400 Hz \u2013 1.6 kHz");
        Charts.SessionCharts.TryFeatureSeries(new SessionData { Manifest = Minimal.Manifest, Features = f }, "band:400-1600", out _, out var air, out _);
        var airDelta = air.Where((_, i) => f.Time[i] is > 20 and < 26).Average() - air.Where((_, i) => f.Time[i] < 5).Average();
        var literalNote = LocalizedText.Literal(simulated ? "Recorded in Demo Mode." : $"Compared with the last test of {Gpu} by {UserName}.");

        var associations = new List<AssociationResult>
        {
            new()
            {
                FeatureId = $"tone:{tone:0}", FeatureLabel = toneLabel, SensorId = power.Id, Role = power.Role, SensorName = power.Name, SensorUnit = "W",
                Strength = AssociationStrength.Strong, SampleCount = 84, EffectiveSampleCount = 21.4, LagSeconds = -0.5,
                Spearman = Correlate(track.Times, track.LevelDb, gpuPower, 0), LagSpearman = Correlate(track.Times, track.LevelDb, gpuPower, -0.5),
                SpearmanLow = 0.71, SpearmanHigh = 0.95, PValue = 0.0004, AdjustedPValue = 0.0031, Significant = true, SensorRange = 190, FeatureRange = 14,
                Transitions = 4, ConsistentTransitions = 4, EventDelta = 11.8, EventDeltaLow = 9.6, EventDeltaHigh = 13.9, EventPValue = 0.01, EventThreshold = 110,
            },
            Moderate("band:400-1600", airLabel, roles[SensorRole.GpuFanRpm]) with
            {
                LagSeconds = 1.0, LagSpearman = Correlate(f.Time, air, Index(SensorRole.GpuFanRpm), 1), SpearmanLow = 0.52, SpearmanHigh = 0.93, GroupSensorIds = [roles[SensorRole.CaseFanRpm].Id, roles[SensorRole.CpuFanRpm].Id], Transitions = 3, ConsistentTransitions = 3, EventDelta = airDelta,
            },
            Moderate("level", new LocalizedText("sample.feature.level"), roles[SensorRole.GpuTemperature]) with
            {
                Strength = AssociationStrength.Weak, LagSpearman = Correlate(f.Time, f.RmsDb, Index(SensorRole.GpuTemperature), 0), SpearmanLow = 0.05, SpearmanHigh = 0.58, AdjustedPValue = 0.048, SlowDriftOnly = true,
            },
            Moderate("level", new LocalizedText("sample.feature.level"), roles[SensorRole.CpuClock]) with
            {
                Strength = AssociationStrength.Inconclusive, LagSpearman = 0.22, SpearmanLow = -0.31, SpearmanHigh = 0.61, AdjustedPValue = 0.41,
            },
            Moderate($"tone:{tone:0}", toneLabel, roles[SensorRole.DiskActivity]) with
            {
                Strength = AssociationStrength.None, LagSpearman = -0.06, SpearmanLow = -0.29, SpearmanHigh = 0.18, AdjustedPValue = 0.83, LagSeconds = -1,
            },
            new() { FeatureId = "level", FeatureLabel = new LocalizedText("sample.feature.level"), SensorId = roles[SensorRole.MemoryLoad].Id, SensorName = "Memory load", Reason = NotAssessableReason.SensorDidNotVary },
            new() { FeatureId = "level", FeatureLabel = new LocalizedText("sample.feature.level"), SensorId = roles[SensorRole.PumpRpm].Id, SensorName = "Pump", Reason = NotAssessableReason.TooMuchMissingData },
        };

        return new AnalysisReport
        {
            GeneratedUtc = Created.AddMinutes(3),
            AppVersion = "0.9.0",
            Origin = simulated ? DataOrigin.Simulated : DataOrigin.Real,
            AnalysedEnd = r.Seconds,
            Headline = new LocalizedText("sample.headline", Hz(tone)),
            OverallConfidence = ConfidenceLevel.Moderate,
            ToneTracks = [track],
            Associations = associations,
            Comparisons = [comparison],
            Map = Map(tone),
            DataQualityNotes = [new LocalizedText("sample.quality.short", "1:24"), literalNote],
            Limitations = [new LocalizedText("sample.limitation.room")],
            Findings =
            [
                new Finding
                {
                    Id = "tone-1", Kind = FindingKind.SteadyTone, Severity = FindingSeverity.Attention, Confidence = ConfidenceLevel.Moderate,
                    Title = new LocalizedText("sample.whine.title", Hz(tone)),
                    Summary = new LocalizedText("sample.whine.summary", Hz(tone), (int)Math.Round(track.Coverage * 100), One(track.MedianProminenceDb), "11.8"),
                    Interpretation = new LocalizedText("sample.whine.interpretation"),
                    FrequencyHz = tone, StartTime = track.StartTime, DurationSeconds = track.Duration, ToneTrackIds = [1],
                    Evidence =
                    [
                        new EvidenceItem { Label = new LocalizedText("sample.evidence.frequency"), Value = LocalizedText.Literal(Hz(tone)) },
                        new EvidenceItem { Label = new LocalizedText("sample.evidence.prominence"), Value = LocalizedText.Literal(One(track.MedianProminenceDb) + " dB"), Support = SupportLevel.Strong },
                        new EvidenceItem { Label = new LocalizedText("sample.evidence.stability"), Value = new LocalizedText("sample.evidence.stability.value", One(track.SpreadCents)), Support = SupportLevel.Moderate },
                        new EvidenceItem { Label = new LocalizedText("sample.evidence.gpuPower"), Value = new LocalizedText("sample.evidence.gpuPower.value", 4, 4), Support = SupportLevel.Strong },
                    ],
                    PossibleSources =
                    [
                        new SourceHypothesis { Source = NoiseSource.GpuElectronics, Support = SupportLevel.Strong, Reasons = [new LocalizedText("sample.reason.power"), new LocalizedText("sample.reason.frequency")] },
                        new SourceHypothesis { Source = NoiseSource.PowerSupplyElectronics, Support = SupportLevel.Weak, Reasons = [new LocalizedText("sample.reason.power")] },
                        new SourceHypothesis { Source = NoiseSource.CpuPowerDelivery, Support = SupportLevel.None, Reasons = [new LocalizedText("sample.reason.load")], Against = [new LocalizedText("sample.reason.separate")] },
                    ],
                    NotExcluded = [new LocalizedText("sample.notExcluded.psu")],
                    NextSteps = [new LocalizedText("sample.next.frameLimit"), new LocalizedText("sample.next.map"), new LocalizedText("sample.next.tube")],
                    Limitations = [new LocalizedText("sample.limitation.short")],
                    Metrics = new Dictionary<string, double> { ["frequency_hz"] = tone, ["prominence_db"] = track.MedianProminenceDb, ["not_measured"] = double.NaN },
                },
                new Finding
                {
                    Id = "broadband-1", Kind = FindingKind.BroadbandChange, Severity = FindingSeverity.Notice, Confidence = ConfidenceLevel.High,
                    Title = new LocalizedText("sample.fan.title"),
                    Summary = new LocalizedText("sample.fan.summary", One(airDelta)),
                    Interpretation = new LocalizedText("sample.fan.interpretation"),
                    Evidence = [new EvidenceItem { Label = new LocalizedText("sample.evidence.delay"), Value = LocalizedText.Literal("3 s"), Support = SupportLevel.Moderate }],
                    PossibleSources =
                    [
                        new SourceHypothesis { Source = NoiseSource.GpuFan, Support = SupportLevel.Moderate, Reasons = [new LocalizedText("sample.reason.fans")] },
                        new SourceHypothesis { Source = NoiseSource.CaseFan, Support = SupportLevel.Moderate, Reasons = [new LocalizedText("sample.reason.fans")] },
                    ],
                },
            ],
        };

        int Index(SensorRole role) => telemetry.IndicesWithRole(role).First();

        double Correlate(double[] time, float[] values, int sensor, double lag)
        {
            var pairs = new List<(double X, double Y)>();
            for (var i = 0; i < telemetry.Count; i++)
            {
                var near = values.Where((v, k) => float.IsFinite(v) && Math.Abs(time[k] - telemetry.Time[i] - lag) <= 0.5).ToList();
                if (near.Count > 0 && float.IsFinite(telemetry.Values[sensor][i])) pairs.Add((telemetry.Values[sensor][i], near.Average()));
            }
            return Spearman(pairs);
        }

        AssociationResult Moderate(string feature, LocalizedText label, SensorDescriptor sensor) => new()
        {
            FeatureId = feature, FeatureLabel = label, SensorId = sensor.Id, Role = sensor.Role, SensorName = sensor.Name, SensorUnit = sensor.Unit,
            Strength = AssociationStrength.Moderate, SampleCount = 77, EffectiveSampleCount = 12.7, Spearman = 0.5, LagSpearman = 0.63,
            SpearmanLow = 0.38, SpearmanHigh = 0.81, PValue = 0.004, AdjustedPValue = 0.018,
        };
    }

    private static double Spearman(List<(double X, double Y)> pairs)
    {
        static double[] Ranks(double[] values) => [.. values.Select(v => values.Count(o => o < v) + (values.Count(o => o == v) + 1) / 2.0)];
        var (x, y) = (Ranks([.. pairs.Select(p => p.X)]), Ranks([.. pairs.Select(p => p.Y)]));
        var (mx, my) = (x.Average(), y.Average());
        return x.Zip(y, (a, b) => (a - mx) * (b - my)).Sum() / Math.Sqrt(x.Sum(a => (a - mx) * (a - mx)) * y.Sum(b => (b - my) * (b - my)));
    }

    /// <summary>Idle against game, computed from the rendered sound.</summary>
    private static ConditionComparison Compare(SimulatedRecording r, FeatureSeries f, double tone)
    {
        bool In(int frame, string condition) => r.Phases.Any(p => Condition(p) == condition && f.Time[frame] >= p.Start + 1 && f.Time[frame] < p.End - 1);
        var idle = Enumerable.Range(0, f.Count).Where(i => In(i, "idle")).ToArray();
        var game = Enumerable.Range(0, f.Count).Where(i => In(i, "game")).ToArray();
        float Mean(float[] values, int[] frames) => Db.FromPower(frames.Average(i => Db.ToPower(values[i])));

        var bands = f.Config.Bands.Select((band, b) =>
        {
            var (low, high) = (Mean(f.BandDb[b], idle), Mean(f.BandDb[b], game));
            return new BandDifference(band.CenterHz, low, high, high - low, Math.Abs(high - low) >= 4);
        }).ToList();
        var delta = Mean(f.RmsDb, game) - Mean(f.RmsDb, idle);
        var toneLevel = game.SelectMany(i => f.Tones[i]).Where(p => Math.Abs(p.FrequencyHz / tone - 1) < 0.01).Select(p => p.LevelDb).DefaultIfEmpty(float.NaN).Average();
        return new ConditionComparison
        {
            ConditionA = "idle", ConditionB = "game", LabelA = new LocalizedText("sample.condition.idle"), LabelB = new LocalizedText("sample.condition.game"),
            RepeatsA = 3, RepeatsB = 3, SecondsA = 20, SecondsB = 38, BroadbandDeltaDb = delta, BroadbandDeltaLowDb = delta - 0.9, BroadbandDeltaHighDb = delta + 1.1,
            Bands = bands, ConsistentAcrossRepeats = true, Confidence = ConfidenceLevel.Moderate, Notes = [new LocalizedText("sample.compare.note")],
            Tones = [new ToneDifference { FrequencyHz = tone, LevelBDb = toneLevel, OnlyInB = true }],
        };
    }

    private static MapResult Map(double tone)
    {
        (string Id, double X, double Y, float Level, float Overall)[] points =
        [
            ("gpu", 0.95, 0.55, -51.2f, -44.0f), ("psu", 0.8, 0.95, -58.9f, -45.1f), ("rear", 0.98, 0.2, -59.4f, -42.7f),
            ("front", 0.02, 0.45, -63.8f, -46.3f), ("top", 0.5, 0.02, -62.1f, -44.9f), ("floor", 0.3, 0.98, -66.0f, -47.5f),
        ];
        var quietest = points.Min(p => p.Level);
        var ranked = points.OrderByDescending(p => p.Level).Select(p => p.Id).ToList();
        return new MapResult
        {
            LayoutId = "tower", TargetHz = tone, SpreadDb = points.Max(p => p.Level) - quietest, Confidence = ConfidenceLevel.Moderate,
            Warnings = [new LocalizedText("sample.map.warning")],
            Points =
            [
                .. points.Select(p => new MapPointResult
                {
                    PositionId = p.Id, Label = new LocalizedText("sample.position." + p.Id), X = p.X, Y = p.Y, TargetLevelDb = p.Level, BroadbandDb = p.Overall,
                    RelativeDb = p.Level - quietest, Rank = ranked.IndexOf(p.Id) + 1, Seconds = 8,
                    Notes = p.Id == "front" ? [new LocalizedText("sample.map.note")] : [],
                }),
            ],
        };
    }
}
