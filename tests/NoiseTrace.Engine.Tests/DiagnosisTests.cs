using System.Collections.Concurrent;
using System.Diagnostics;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Hardware;
using NoiseTrace.Simulation;

namespace NoiseTrace.Engine.Tests;

/// <summary>
/// The whole chain from sound to words on simulated PCs whose correct answer is known. Half of these scenarios are traps in
/// which naming a source would be wrong. Passing them shows that the logic works, not that it works in a real room.
/// </summary>
public class DiagnosisTests(ITestOutputHelper output)
{
    private static readonly ConcurrentDictionary<string, Lazy<(SessionData Session, AnalysisReport Report)>> Cache = new();
    private static readonly JsonLocalizer Texts = new JsonLocalizer().RegisterAssembly(typeof(Terms).Assembly)
        .RegisterAssembly(typeof(SessionAnalyzer).Assembly).RegisterAssembly(typeof(HardwareText).Assembly).RegisterAssembly(typeof(GuidedTestRunner).Assembly);

    internal static SessionData Record(string scenario, double seconds, long seed = 7, IReadOnlyList<SessionSegment>? segments = null, Func<double, SimulationControls>? controls = null)
    {
        var recording = ScenarioRenderer.Render(scenario, new RenderOptions { Seconds = seconds, Seed = seed, ControlsAt = controls });
        var collector = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(recording.SampleRate), recording.Audio);
        return new SessionData
        {
            Manifest = new SessionManifest { Id = Guid.NewGuid(), Name = scenario, Kind = segments is null ? SessionKind.FreeRecording : SessionKind.GuidedTest, DurationSeconds = seconds, Origin = DataOrigin.Simulated },
            Features = collector.ToFeatureSeries(), Spectrogram = collector.ToSpectrogram(), Envelope = collector.ToEnvelope(), Telemetry = recording.ToTelemetrySeries(), Segments = segments ?? [],
        };
    }

    private AnalysisReport Analyse(string scenario, double seconds = 240)
    {
        var (_, report) = Cache.GetOrAdd($"{scenario}/{seconds}", _ => new Lazy<(SessionData, AnalysisReport)>(() =>
        {
            var session = Record(scenario, seconds);
            return (session, new SessionAnalyzer().Analyze(session, new AnalysisOptions(), TestContext.Current.CancellationToken));
        })).Value;
        Print(scenario, report);
        return report;
    }

    /// <summary>Writes the report as the user would read it. Set NOISETRACE_DIAGNOSIS_LOG to collect them in a file.</summary>
    private void Print(string title, AnalysisReport report)
    {
        if (Environment.GetEnvironmentVariable("NOISETRACE_DIAGNOSIS_LOG") is { Length: > 0 } path)
        {
            var chinese = new JsonLocalizer("zh-CN").RegisterAssembly(typeof(Terms).Assembly).RegisterAssembly(typeof(SessionAnalyzer).Assembly)
                .RegisterAssembly(typeof(HardwareText).Assembly).RegisterAssembly(typeof(GuidedTestRunner).Assembly);
            var lines = new List<string> { $"=== {title}: {chinese.Resolve(report.Headline)} [{report.OverallConfidence}]" };
            foreach (var f in report.Findings)
            {
                lines.Add($"- [{f.Severity}/{f.Confidence}] {chinese.Resolve(f.Title)} | {chinese.Resolve(f.Summary)} | {(f.Interpretation is null ? "" : chinese.Resolve(f.Interpretation))}");
                lines.AddRange(f.PossibleSources.Select(s => $"    {chinese.Get(Terms.Key(s.Source))} {s.Support}: {string.Join(" ", s.Reasons.Select(chinese.Resolve))}{(s.Against.Count > 0 ? " 但是 " + string.Join(" ", s.Against.Select(chinese.Resolve)) : "")}"));
                lines.Add("    依据: " + string.Join("; ", f.Evidence.Select(e => $"{chinese.Resolve(e.Label)} {chinese.Resolve(e.Value)}")));
            }
            lines.AddRange(report.DataQualityNotes.Select(q => "    局限: " + chinese.Resolve(q)));
            lock (Cache) File.AppendAllLines(path, lines);
        }
        output.WriteLine($"=== {title}: {Texts.Resolve(report.Headline)} [{report.OverallConfidence}]");
        foreach (var f in report.Findings)
        {
            output.WriteLine($"- [{f.Kind}, {f.Confidence}] {Texts.Resolve(f.Title)}: {Texts.Resolve(f.Summary)}");
            foreach (var s in f.PossibleSources) output.WriteLine($"    {s.Source} {s.Support}: {string.Join(" | ", s.Reasons.Select(Texts.Resolve))} // {string.Join(" | ", s.Against.Select(Texts.Resolve))}");
        }
        foreach (var a in report.Associations.Where(a => a.Strength != AssociationStrength.NotAssessable))
            output.WriteLine($"    {Texts.Resolve(a.FeatureLabel)} ~ {a.Role}: {a.Strength} ({a.ConsistentTransitions}/{a.Transitions}, {a.EventDelta:0.0} dB, rho {a.LagSpearman:0.00}{(a.GroupSensorIds.Count > 0 ? ", group" : "")})");
        foreach (var q in report.DataQualityNotes) output.WriteLine($"    quality: {Texts.Resolve(q)}");
    }

    private static Finding ToneNear(AnalysisReport report, double hz, double tolerance = 0.02) =>
        Assert.Single(report.Findings, f => f.FrequencyHz is { } x && Math.Abs(x / hz - 1) < tolerance && f.Kind != FindingKind.ConditionDifference);

    private static SupportLevel SupportOf(Finding finding, NoiseSource source) => finding.PossibleSources.FirstOrDefault(s => s.Source == source)?.Support ?? SupportLevel.None;

    [Fact]
    public void Coil_whine_points_to_the_graphics_card()
    {
        var report = Analyse("gpu-coil-whine");
        var tone = ToneNear(report, 8200);
        Assert.True(SupportOf(tone, NoiseSource.GpuElectronics) >= SupportLevel.Moderate);
        Assert.Equal(NoiseSource.GpuElectronics, tone.PossibleSources[0].Source);
        Assert.True(SupportOf(tone, NoiseSource.GpuElectronics) > SupportOf(tone, NoiseSource.CpuPowerDelivery));
        Assert.Equal("analysis.headline.source", report.Headline.Key);
        Assert.Contains("whine", Texts.Resolve(tone.Interpretation!), StringComparison.Ordinal);
        Assert.Same(tone, report.Findings[0]); // it is what a listener notices first
        Assert.Equal(tone.Confidence, report.OverallConfidence);
        Assert.Contains(tone.Evidence, e => e.Label.Key == "analysis.ev.alsoAt"); // 12.35 kHz belongs to the same noise
        Assert.Equal(DataOrigin.Simulated, report.Origin);
    }

    [Fact]
    public void Charger_buzz_points_to_the_charger()
    {
        var tone = ToneNear(Analyse("laptop-charger-buzz"), 6800);
        Assert.True(SupportOf(tone, NoiseSource.ChargerOrAdapter) >= SupportLevel.Moderate);
        Assert.Equal(NoiseSource.ChargerOrAdapter, tone.PossibleSources[0].Source);
    }

    [Fact]
    public void Ramping_fan_is_identified_by_its_pitch()
    {
        var report = Analyse("fan-resonance");
        var fan = report.Findings.First(f => f.Kind == FindingKind.FanOrder);
        Assert.Equal(NoiseSource.CaseFan, fan.PossibleSources[0].Source);
        Assert.Equal(SupportLevel.Strong, fan.PossibleSources[0].Support);
        Assert.Contains(fan.Evidence, e => e.Label.Key == "analysis.ev.blades" && Texts.Resolve(e.Value) == "9");
    }

    [Fact]
    public void Ticking_fan_is_found_by_its_rhythm()
    {
        var tick = Analyse("periodic-tick").Findings.First(f => f.Kind == FindingKind.PeriodicImpulse);
        Assert.Contains(tick.PossibleSources, s => s.Source == NoiseSource.CpuFan && s.Support >= SupportLevel.Weak);
        Assert.Single(Analyse("periodic-tick").Findings, f => f.Kind == FindingKind.PeriodicImpulse); // one noise, although the rate changes
        Assert.DoesNotContain(tick.PossibleSources, s => s.Source is NoiseSource.GpuFan or NoiseSource.CaseFan && s.Support >= SupportLevel.Moderate);
    }

    [Fact]
    public void Tone_from_another_device_is_not_blamed_on_the_hardware()
    {
        var report = Analyse("unrelated-tone");
        var tone = ToneNear(report, 2400);
        Assert.Equal(SupportLevel.None, SupportOf(tone, NoiseSource.GpuElectronics));
        Assert.Equal(SupportLevel.None, SupportOf(tone, NoiseSource.CpuPowerDelivery));
        Assert.Equal(NoiseSource.EnvironmentOrExternal, tone.PossibleSources[0].Source);
        Assert.Equal("analysis.headline.unrelated", report.Headline.Key); // the loud tone, not the soft fan, is the subject
        // A pump or a disk does not follow the load either, so "not from the PC" would be too much.
        Assert.Contains(tone.PossibleSources[0].Against, a => a.Key == "analysis.against.constantSpeed");
        Assert.Contains(tone.NextSteps, s => s.Key == "analysis.next.pcOff");
    }

    [Fact]
    public void Readings_that_move_together_are_not_told_apart()
    {
        var tone = Analyse("confounded-load").Findings.First(f => f.FrequencyHz > 5000);
        Assert.All(tone.PossibleSources, s => Assert.True(s.Support <= SupportLevel.Moderate));
        // Either the group is named, or no single part is.
        Assert.True(tone.PossibleSources.Count == 0 || tone.PossibleSources.Any(s => s.Against.Any(a => a.Key == "analysis.against.group")) || tone.PossibleSources[0].Support <= SupportLevel.Weak);
        Assert.NotEqual("analysis.headline.source", Analyse("confounded-load").Headline.Key); // no single part in the headline either
    }

    [Theory]
    [InlineData("quiet-baseline")]
    [InlineData("external-noise")]
    public void Quiet_pc_is_not_blamed(string scenario)
    {
        var report = Analyse(scenario);
        // The slow fans may be recognised, but only as background that can hardly be heard.
        Assert.DoesNotContain(report.Findings, f => f.Severity >= FindingSeverity.Notice && f.PossibleSources.Any(s => s.Source != NoiseSource.EnvironmentOrExternal && s.Support >= SupportLevel.Moderate));
        Assert.NotEqual("analysis.headline.source", report.Headline.Key);
    }

    [Fact]
    public void Steady_hum_is_not_attributed_to_load()
    {
        var report = Analyse("idle-hum");
        Assert.DoesNotContain(report.Findings.SelectMany(f => f.PossibleSources), s => s.Source is NoiseSource.GpuElectronics or NoiseSource.CpuPowerDelivery && s.Support >= SupportLevel.Weak);
        // 7200 RPM is a clock, not a fan: version 0.9.0 took this tone for the processor fan.
        var disk = ToneNear(report, 120);
        Assert.Equal([NoiseSource.HardDisk], disk.PossibleSources.Select(s => s.Source));
        // The frequency alone would be a weak hint; the clicking that follows the disk activity confirms that a disk is heard.
        Assert.Equal(SupportLevel.Moderate, disk.PossibleSources[0].Support);
        Assert.Contains(disk.PossibleSources[0].Reasons, r => r.Key == "analysis.reason.diskHeard");
    }

    [Fact]
    public void Short_recording_says_what_it_cannot_answer()
    {
        var report = Analyse("gpu-coil-whine", 25);
        Assert.Contains(report.DataQualityNotes, n => n.Key.StartsWith("analysis.quality.short.", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Findings.Where(f => f.Kind != FindingKind.FanOrder).SelectMany(f => f.PossibleSources), s => s.Support >= SupportLevel.Strong);
    }

    /// <summary>Segments of a guided test with alternating conditions and a pause before each.</summary>
    private static List<SessionSegment> Rounds(string a, string b, int rounds, double seconds, double pause = 5)
    {
        var segments = new List<SessionSegment>();
        var t = 0.0;
        for (var r = 1; r <= rounds; r++)
            foreach (var condition in new[] { a, b })
            {
                t += pause;
                segments.Add(new SessionSegment { Id = $"{condition}#{r}", Start = t, End = t + seconds, Condition = condition, Repeat = r, Label = new LocalizedText("engine.condition." + condition) });
                t += seconds;
            }
        return segments;
    }

    [Fact]
    public void Guided_charger_test_compares_the_two_situations()
    {
        var segments = Rounds("ac-off", "ac-on", 3, 25);
        var session = Record("laptop-charger-buzz", 180, segments: segments,
            controls: t => new SimulationControls { ChargerConnected = segments.FirstOrDefault(s => t < s.End)?.Condition != "ac-off" });
        var report = new SessionAnalyzer().Analyze(session, new AnalysisOptions(), TestContext.Current.CancellationToken);
        Print("guided charger test", report);
        var comparison = Assert.Single(report.Comparisons);
        Assert.Equal(("ac-off", "ac-on"), (comparison.ConditionA, comparison.ConditionB));
        Assert.Equal((3, 3), (comparison.RepeatsA, comparison.RepeatsB));
        Assert.True(comparison.ConsistentAcrossRepeats);
        Assert.Contains(comparison.Tones, x => x.OnlyInB && Math.Abs(x.FrequencyHz - 6800) < 70);
        var finding = report.Findings.First(f => f.Kind == FindingKind.ConditionDifference);
        Assert.Equal(NoiseSource.ChargerOrAdapter, finding.PossibleSources.Single().Source);
        Assert.True(finding.Confidence >= ConfidenceLevel.Moderate);
    }

    [Fact]
    public void Comparing_the_same_situation_twice_finds_no_difference()
    {
        var segments = Rounds("custom-a", "custom-b", 2, 30).Select(s => s with { Label = LocalizedText.Literal(s.Condition) }).ToList();
        var report = new SessionAnalyzer().Analyze(Record("quiet-baseline", 150, segments: segments), new AnalysisOptions(), TestContext.Current.CancellationToken);
        Print("no difference", report);
        Assert.DoesNotContain(report.Findings, f => f.Kind == FindingKind.ConditionDifference);
        Assert.InRange(report.Comparisons.Single().BroadbandDeltaDb, -1, 1);
    }

    [Fact]
    public void Two_recordings_are_compared_with_their_reservations()
    {
        var quiet = Record("quiet-baseline", 30);
        var loud = Record("unrelated-tone", 30);
        var result = SessionComparer.Compare(quiet, loud);
        Assert.Contains(result.Comparison.Tones, t => t.OnlyInB && Math.Abs(t.FrequencyHz - 2400) < 30);
        Assert.True(result.Comparison.Confidence <= ConfidenceLevel.Low);
        Assert.Contains(result.Comparison.Notes, n => n.Key == "analysis.compare.simulated");
        Assert.Equal(result.Bands.Count, result.LevelsA.Length);
        Assert.Equal(result.LevelsB[10] - result.LevelsA[10], result.Comparison.Bands[10].DeltaDb, 3);
    }

    [Fact]
    public void Every_sentence_exists_in_both_languages_and_states_no_cause()
    {
        var all = new[] { "gpu-coil-whine", "laptop-charger-buzz", "fan-resonance", "periodic-tick", "unrelated-tone", "quiet-baseline", "external-noise", "idle-hum", "confounded-load" };
        foreach (var report in all.Select(s => Analyse(s)))
        foreach (var language in new[] { "en", "zh-CN" })
        foreach (var text in AllTexts(report))
            Check(text, language);

        Assert.Equal([], Texts.Keys("en").Except(Texts.Keys("zh-CN")));
        Assert.Equal([], Texts.Keys("zh-CN").Except(Texts.Keys("en")));
        var sentences = Texts.Keys("en").Where(k => k.StartsWith("analysis.", StringComparison.Ordinal)).Select(k => Texts.Get(k)).ToList();
        Assert.DoesNotContain(sentences, s => s.Contains("caused by", StringComparison.OrdinalIgnoreCase) || s.Contains('%'));

        static void Check(LocalizedText text, string language)
        {
            if (text.IsEmpty || text.IsLiteral) return;
            Assert.True(Texts.HasKey(text.Key, language), $"{language}: {text.Key}");
            foreach (var arg in text.Args)
                if (LocalizedText.ParseArgument(arg) is { } nested) Check(nested, language);
            Assert.DoesNotMatch(@"\{\d|@|—", Texts.Resolve(text));
        }
    }

    private static IEnumerable<LocalizedText> AllTexts(AnalysisReport r) =>
        r.Findings.SelectMany(f => new[] { f.Title, f.Summary, f.Interpretation ?? new LocalizedText() }
                .Concat(f.Evidence.SelectMany(e => new[] { e.Label, e.Value })).Concat(f.PossibleSources.SelectMany(s => s.Reasons.Concat(s.Against)))
                .Concat(f.NotExcluded).Concat(f.NextSteps).Concat(f.Limitations))
            .Append(r.Headline).Concat(r.DataQualityNotes).Concat(r.Limitations).Concat(r.Associations.Select(a => a.FeatureLabel)).Concat(r.Comparisons.SelectMany(c => c.Notes.Append(c.LabelA).Append(c.LabelB)));

    /// <summary>A stored report holds text keys, not texts. Removing one would leave a hole in reports of older versions.</summary>
    [Theory]
    [InlineData("0.9.0", 400)]
    [InlineData("0.10.0", 50)] // those that were new in it
    public void Reports_stored_by_older_versions_stay_readable(string version, int atLeast)
    {
        using var stream = typeof(DiagnosisTests).Assembly.GetManifestResourceStream($"stored-keys-{version}.txt")!;
        var keys = new StreamReader(stream).ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.True(keys.Length > atLeast);
        foreach (var language in new[] { "en", "zh-CN" }) Assert.Equal([], keys.Where(k => !Texts.HasKey(k, language)));
    }

    [Fact]
    public void Analysis_is_repeatable_and_quick()
    {
        var session = Record("gpu-coil-whine", 600);
        var watch = Stopwatch.StartNew();
        var first = new SessionAnalyzer().Analyze(session, new AnalysisOptions(), TestContext.Current.CancellationToken);
        output.WriteLine($"10 minutes analysed in {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.True(watch.Elapsed.TotalSeconds < 30);
        var second = new SessionAnalyzer().Analyze(session, new AnalysisOptions(), TestContext.Current.CancellationToken);
        Assert.Equal(first.Headline.ToString(), second.Headline.ToString());
        Assert.Equal(first.Associations.Select(a => (a.FeatureId, a.SensorId, a.Strength, a.PValue)), second.Associations.Select(a => (a.FeatureId, a.SensorId, a.Strength, a.PValue)));
    }

    [Fact]
    public void Empty_and_partial_sessions_do_not_fail()
    {
        var empty = new SessionData { Manifest = new SessionManifest { Id = Guid.NewGuid() } };
        var report = new SessionAnalyzer().Analyze(empty, new AnalysisOptions(), TestContext.Current.CancellationToken);
        Assert.NotEmpty(report.Findings);
        var full = Record("gpu-coil-whine", 40);
        var bare = new SessionData { Manifest = full.Manifest, Features = full.Features };
        Assert.Contains(new SessionAnalyzer().Analyze(bare, new AnalysisOptions(), TestContext.Current.CancellationToken).DataQualityNotes, n => n.Key == "analysis.quality.noTelemetry");
    }
}
