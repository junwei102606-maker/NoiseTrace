using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Engine;
using NoiseTrace.Simulation;

namespace NoiseTrace.Engine.Tests;

/// <summary>Moves the simulated microphone over the built-in layouts and checks the ranking against the simulator's truth.</summary>
public class MapAnalyzerTests
{
    private const double Stay = 8;

    private static readonly AnalysisConfig Config = AnalysisConfig.ForSampleRate(48000);

    /// <summary>One long steady-load recording, with the probe at one position after the other.</summary>
    private static (IReadOnlyList<MapMeasurement> Measurements, SimulatedRecording Recording) Walk(string scenario, IReadOnlyList<MapPosition> stops, Workload workload)
    {
        const double lead = 30; // fans and power settle first
        var recording = ScenarioRenderer.Render(scenario, new RenderOptions
        {
            Seconds = lead + stops.Count * Stay, Seed = 3,
            ControlsAt = t =>
            {
                var stop = stops[Math.Clamp((int)((t - lead) / Stay), 0, stops.Count - 1)];
                return new SimulationControls { Workload = workload, FrameCap = false, Probe = new ProbePosition(stop.X, stop.Y) };
            },
        });
        var collector = FeatureCollector.Analyse(Config, recording.Audio);
        var features = collector.ToFeatureSeries();
        var spectrogram = collector.ToSpectrogram();
        var data = new SessionData
        {
            Manifest = new SessionManifest { Id = Guid.NewGuid(), Kind = SessionKind.AcousticMap, DurationSeconds = lead + stops.Count * Stay },
            Features = features, Spectrogram = spectrogram, Telemetry = recording.ToTelemetrySeries(),
            Map = new AcousticMapInfo { LayoutId = "tower", Positions = [.. stops.DistinctBy(s => s.Id)] },
            Segments =
            [
                .. stops.Select((s, i) => new SessionSegment
                {
                    Id = $"{s.Id}#{i}", Start = lead + i * Stay + 0.5, End = lead + (i + 1) * Stay - 0.3, Condition = "pos:" + s.Id, Label = s.Label, PositionId = s.Id,
                }),
            ],
        };
        return (MapAnalyzer.Measure(data), recording);
    }

    [Fact]
    public void Whine_is_loudest_next_to_the_simulated_graphics_card()
    {
        var layout = MapLayout.Get("tower");
        var (measurements, recording) = Walk("gpu-coil-whine", layout.Positions, Workload.Game);
        Assert.Equal(layout.Positions.Count, measurements.Count);
        Assert.Contains(MapAnalyzer.SuggestTargets(measurements), hz => Math.Abs(hz - 8200) < 20);

        var result = MapAnalyzer.Analyze("tower", layout.Positions, measurements, Config, new MapTarget(8200));
        Assert.Equal("gpu", result.Points[0].PositionId);
        Assert.Equal(Enumerable.Range(1, 7), result.Points.Select(p => p.Rank));
        Assert.True(result.SpreadDb > MapAnalyzer.ClearSpreadDb);

        // The simulator knows the level at every moment; the map must reproduce the differences between positions.
        var truth = recording.Truth.Sources.SelectMany(s => s.Tones.Select(t => (Source: s, Tone: t))).First(x => x.Tone.FrequencyHz.Any(f => Math.Abs(f - 8200) < 1)).Tone;
        double TruthAt(int i)
        {
            var values = new List<float>();
            for (var k = 0; k < recording.Truth.Time.Length; k++)
                if (recording.Truth.Time[k] > 30 + i * Stay + 1 && recording.Truth.Time[k] < 30 + (i + 1) * Stay - 1 && float.IsFinite(truth.LevelDb[k])) values.Add(truth.LevelDb[k]);
            values.Sort();
            return values[values.Count / 2];
        }
        for (var i = 1; i < layout.Positions.Count; i++)
        {
            var expected = TruthAt(i) - TruthAt(0);
            var actual = result.Points.Single(p => p.PositionId == layout.Positions[i].Id).TargetLevelDb - result.Points.Single(p => p.PositionId == layout.Positions[0].Id).TargetLevelDb;
            Assert.Equal(expected, actual, 1.5); // the tone is gated at the frame rate, so medians wobble a little
        }
    }

    [Fact]
    public void Repeats_at_every_position_raise_the_confidence_and_one_visit_does_not()
    {
        var stops = MapLayout.Get("tower").Positions.Where(p => p.Id is "front" or "gpu" or "rear").ToList();
        var (once, _) = Walk("gpu-coil-whine", stops, Workload.Game);
        Assert.Equal(ConfidenceLevel.Low, MapAnalyzer.Analyze("tower", stops, once, Config, new MapTarget(8200)).Confidence);
        var (twice, _) = Walk("gpu-coil-whine", [.. stops, .. stops], Workload.Game);
        var result = MapAnalyzer.Analyze("tower", stops, twice, Config, new MapTarget(8200));
        Assert.Equal(ConfidenceLevel.Moderate, result.Confidence);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Same_level_everywhere_is_not_ranked_as_a_finding()
    {
        var stops = MapLayout.Get("tower").Positions.Where(p => p.Id is "front" or "top" or "rear" or "side").ToList();
        var (measurements, _) = Walk("unrelated-tone", stops, Workload.Idle); // the tone comes from elsewhere in the room
        var result = MapAnalyzer.Analyze("tower", stops, measurements, Config, new MapTarget(2400));
        Assert.Equal(ConfidenceLevel.Insufficient, result.Confidence);
        Assert.Contains(result.Warnings, w => w.Key == "analysis.map.warning.smallSpread");
    }

    [Fact]
    public void Changed_load_and_bad_measurements_are_pointed_out()
    {
        MapPosition[] positions = [new() { Id = "a", Label = new LocalizedText("a") }, new() { Id = "b", Label = new LocalizedText("b") }, new() { Id = "c", Label = new LocalizedText("c") }];
        MapMeasurement M(string id, float level, double seconds = 8, double clipped = 0) => new()
        {
            PositionId = id, Seconds = seconds, RmsDb = level, SpectrumDb = [.. Enumerable.Repeat(level - 20, Config.SpectrogramBins)],
            BandDb = [.. Enumerable.Repeat(level - 10, Config.Bands.Count)], ClippedFrames = clipped,
        };
        var result = MapAnalyzer.Analyze("custom", positions, [M("a", -40), M("b", -50, seconds: 2), M("c", -48, clipped: 0.5)], Config, MapTarget.Overall, [60, 200, 70]);
        Assert.Contains(result.Warnings, w => w.Key == "analysis.map.warning.load");
        Assert.Contains(result.Warnings, w => w.Key == "analysis.map.warning.pointNotes");
        Assert.Equal("analysis.map.note.short", result.Points.Single(p => p.PositionId == "b").Notes.Single().Key);
        Assert.Equal("analysis.map.note.clipped", result.Points.Single(p => p.PositionId == "c").Notes.Single().Key);
        Assert.Equal(10, result.Points[0].RelativeDb, 3);

        Assert.Equal(ConfidenceLevel.Insufficient, MapAnalyzer.Analyze("custom", positions, [M("a", -40)], Config, MapTarget.Overall).Confidence);
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(MapAnalyzer).Assembly);
        Assert.Equal(localizer.Keys("en").Order(), localizer.Keys("zh-CN").Order());
        Assert.All(result.Warnings, w => Assert.True(localizer.HasKey(w.Key, "zh-CN")));
    }

    [Fact]
    public void Layouts_are_complete()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(MapLayout).Assembly);
        foreach (var layout in MapLayout.BuiltIn)
        {
            Assert.True(localizer.HasKey(layout.Name.Key, "zh-CN"));
            Assert.All(layout.Positions, p =>
            {
                Assert.InRange(p.X, 0, 1);
                Assert.InRange(p.Y, 0, 1);
                Assert.True(localizer.HasKey(p.Label.Key, "zh-CN"), p.Label.Key);
            });
            Assert.Equal(layout.Positions.Count, layout.Positions.DistinctBy(p => p.Id).Count());
        }
    }
}
