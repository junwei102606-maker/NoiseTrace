using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Simulation;

namespace NoiseTrace.Engine.Tests;

/// <summary>
/// Guards against answers that leak from the simulator into the diagnosis, and against conclusions that rest on anything but
/// the sound and the readings: names, order and loudness must not matter, and readings of another moment must explain nothing.
/// </summary>
public class DiagnosisIndependenceTests(ITestOutputHelper output)
{
    private static AnalysisReport Analyse(SessionData session) => new SessionAnalyzer().Analyze(session, new AnalysisOptions(), TestContext.Current.CancellationToken);

    /// <summary>Everything the user learns about sources: headline, and per finding the sources with their support.</summary>
    private static string Conclusions(AnalysisReport r) =>
        r.Headline.Key + "\n" + string.Join('\n', r.Findings.Where(f => f.Severity >= FindingSeverity.Notice).Select(f => $"{f.Kind} {f.FrequencyHz:0} " + string.Join(", ", f.PossibleSources.Select(s => $"{s.Source}:{s.Support}"))));

    private static SessionData With(SessionData s, TelemetrySeries telemetry, string name = "x") => new()
    {
        Manifest = s.Manifest with { Name = name }, Features = s.Features, Spectrogram = s.Spectrogram, Envelope = s.Envelope, Telemetry = telemetry, Segments = s.Segments,
    };

    [Fact]
    public void The_diagnosis_knows_nothing_of_the_simulator()
    {
        foreach (var assembly in new[] { typeof(SessionAnalyzer).Assembly, typeof(Statistics.FamilyAnalysis).Assembly, typeof(FeatureCollector).Assembly })
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), a => a.Name!.Contains("Simulation", StringComparison.Ordinal) || a.Name.Contains("Evaluation", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("gpu-coil-whine")]
    [InlineData("fan-resonance")]
    [InlineData("periodic-tick")]
    [InlineData("unrelated-tone")]
    public void Names_and_order_of_the_sensors_do_not_matter(string scenario)
    {
        var session = DiagnosisTests.Record(scenario, 180);
        var t = session.Telemetry;
        var order = Enumerable.Range(0, t.Sensors.Count).Reverse().ToArray();
        // Ids decide the random numbers of the surrogate tests, so they stay; everything a person could read is replaced.
        var anonymous = new TelemetrySeries
        {
            Time = t.Time, Values = [.. order.Select(i => t.Values[i])],
            Sensors = [.. order.Select(i => t.Sensors[i] with { Name = "reading", HardwareName = "part", Provider = "p", Origin = DataOrigin.Real })],
        };
        Assert.Equal(Conclusions(Analyse(session)), Conclusions(Analyse(With(session, anonymous, "renamed"))));
    }

    [Fact]
    public void Readings_of_another_moment_explain_nothing()
    {
        // The sound of one session with the readings of another one, which had the same kind of load at other times.
        var named = 0;
        var tested = 0;
        foreach (var seed in new long[] { 11, 12, 13, 14 })
        {
            var sound = DiagnosisTests.Record("gpu-coil-whine", 180, seed);
            var readings = DiagnosisTests.Record("unrelated-tone", 180, seed + 100).Telemetry;
            var report = Analyse(With(sound, readings));
            foreach (var f in report.Findings)
                foreach (var s in f.PossibleSources.Where(s => s.Support >= SupportLevel.Moderate && s.Source is not (NoiseSource.EnvironmentOrExternal or NoiseSource.MainsHum)))
                {
                    output.WriteLine($"{seed}: {f.Title.Args.FirstOrDefault()} {s.Source} {s.Support}: {string.Join(" | ", s.Reasons.Select(r => r.ToString()))}");
                    named++;
                }
            tested++;
        }
        Assert.Equal(4, tested);
        Assert.Equal(0, named);
    }

    [Theory]
    [InlineData("gpu-coil-whine", 12)]
    [InlineData("gpu-coil-whine", -12)]
    [InlineData("unrelated-tone", 12)]
    public void Loudness_does_not_change_the_conclusion(string scenario, double gainDb)
    {
        var recording = ScenarioRenderer.Render(scenario, new RenderOptions { Seconds = 180, Seed = 7 }, TestContext.Current.CancellationToken);
        SessionData Session(double gain)
        {
            var c = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(recording.SampleRate), Array.ConvertAll(recording.Audio, x => (float)(x * gain)));
            return new SessionData
            {
                Manifest = new SessionManifest { Id = Guid.NewGuid(), Origin = DataOrigin.Simulated },
                Features = c.ToFeatureSeries(), Spectrogram = c.ToSpectrogram(), Envelope = c.ToEnvelope(), Telemetry = recording.ToTelemetrySeries(),
            };
        }
        string First(AnalysisReport r) => r.Headline.Key + " " + string.Join(", ", r.Findings.First(f => f.Severity == FindingSeverity.Attention).PossibleSources.Select(s => s.Source));
        Assert.Equal(First(Analyse(Session(1))), First(Analyse(Session(Db.ToAmplitude(gainDb)))));
    }

    [Theory]
    [InlineData("gpu-coil-whine")]
    [InlineData("periodic-tick")]
    [InlineData("idle-hum")]
    public void Without_readings_no_part_is_named(string scenario)
    {
        var report = Analyse(With(DiagnosisTests.Record(scenario, 60), new TelemetrySeries()));
        output.WriteLine(report.Traits.ToString());
        Assert.NotEqual(SoundTraits.None, report.Traits);
        Assert.Equal(FindingKind.SoundCharacter, report.Findings[0].Kind);
        Assert.DoesNotContain(report.Findings.SelectMany(f => f.PossibleSources), s => s.Support >= SupportLevel.Moderate && s.Source is not (NoiseSource.MainsHum or NoiseSource.EnvironmentOrExternal));
        Assert.Contains(report.DataQualityNotes, n => n.Key == "analysis.quality.noTelemetry");
    }
}
