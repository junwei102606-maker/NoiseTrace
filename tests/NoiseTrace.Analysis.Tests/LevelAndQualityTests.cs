using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Tests;

public class LevelAndQualityTests
{
    /// <summary>Research section 7, signal 16.</summary>
    [Fact]
    public void A_broadband_step_is_located_and_profiled()
    {
        var features = new SyntheticSeriesBuilder(60).Bands((t, hz) => -70 + (t >= 30 && hz is > 100 and < 8000 ? 6 : 0)).Features();
        var change = Assert.Single(BroadbandChangeDetector.Detect(features));
        Assert.Equal(30, change.Time, 0.75);
        Assert.False(change.Gradual);
        Assert.Equal(6, change.DeltaDb, 0.3);
        var bands = features.Config.Bands;
        for (var b = 0; b < bands.Count; b++)
        {
            var inside = bands[b].CenterHz is > 100.5 and < 7999;
            Assert.Equal(inside, change.Affected[b]);
            Assert.Equal(-70, change.BeforeDb[b], 0.5f);
            Assert.Equal(inside ? -64 : -70, change.AfterDb[b], 0.5f);
        }

        Assert.Equal(change.Affected.Count(a => a) / (double)bands.Count, change.AffectedShare, 1e-9);
        Assert.InRange(change.SustainedSeconds, 28, 30);
        Assert.Equal(bands.First(b => b.CenterHz > 100.5).LowHz, change.LowHz, 1e-6);
        // 18 of 30 bands rise by a factor of 4: 10 lg((12 + 18 x 3.98) / 30).
        var affected = change.Affected.Count(a => a);
        Assert.Equal(10 * Math.Log10((bands.Count - affected + affected * 3.981) / bands.Count), change.OverallDeltaDb, 0.3);
    }

    [Fact]
    public void Up_and_down_are_two_changes_and_tones_are_named()
    {
        var builder = new SyntheticSeriesBuilder(60).Tone(t => t is > 20 and < 40 ? 1000 : double.NaN)
            .Bands((t, _) => t is > 20 and < 40 ? -60 : -66);
        var tones = ToneTracker.Track(builder.Features(), cancellationToken: TestContext.Current.CancellationToken).Tracks;
        var changes = BroadbandChangeDetector.Detect(builder.Features(), tones);
        Assert.Equal(2, changes.Count);
        Assert.Equal([6, -6], changes.Select(c => Math.Round(c.DeltaDb)));
        Assert.Equal(20, changes[0].SustainedSeconds, 1.5);
        Assert.Equal([tones[0].Id], changes[0].ToneTracksStarted);
        Assert.Equal([tones[0].Id], changes[1].ToneTracksEnded);
    }

    [Fact]
    public void A_slow_rise_is_reported_as_gradual()
    {
        var features = new SyntheticSeriesBuilder(80).Bands((t, _) => -70 + Math.Clamp((t - 25) / 2, 0, 14)).Features(); // 0.5 dB/s for 28 s
        var change = Assert.Single(BroadbandChangeDetector.Detect(features));
        Assert.True(change.Gradual);
        Assert.Equal(39, change.Time, 2.0);
        Assert.Equal(14, change.DeltaDb, 1.5);
        Assert.InRange(change.TransitionEnd - change.TransitionStart, 10, 18);
    }

    [Fact]
    public void Small_short_and_narrow_changes_are_ignored()
    {
        Assert.Empty(Detect((t, _) => t > 30 ? -68 : -70));                          // 2 dB
        Assert.Empty(Detect((t, _) => t is > 30 and < 31 ? -60 : -70));              // one second
        Assert.Empty(Detect((t, hz) => t > 30 && hz is > 900 and < 2100 ? -60 : -70)); // four bands
        for (var seed = 1; seed <= 3; seed++) // strong fluctuation without any trend
            Assert.Empty(BroadbandChangeDetector.Detect(new SyntheticSeriesBuilder(600, seed).Bands((_, _) => -70, 3).Features()));

        static IReadOnlyList<BroadbandChange> Detect(Func<double, double, double> level) =>
            BroadbandChangeDetector.Detect(new SyntheticSeriesBuilder(60).Bands(level).Features());
    }

    [Fact]
    public void A_clean_recording_has_no_issues()
    {
        var quality = RecordingQualityAnalyzer.Analyze(new SyntheticSeriesBuilder(90).Features());
        Assert.Empty(quality.Issues);
        Assert.Equal(90, quality.DurationSeconds, 0.2);
        Assert.Equal(24000, quality.EffectiveBandwidthHz);
        Assert.Equal((0, 0), (quality.GapCount, quality.GainStepsExamined));
    }

    [Fact]
    public void Clipping_is_graded()
    {
        Assert.Equal(QualitySeverity.Minor, Clipped(3));
        Assert.Equal(QualitySeverity.Major, Clipped(30));
        Assert.Equal(QualitySeverity.Critical, Clipped(500));

        static QualitySeverity Clipped(int frames)
        {
            var builder = new SyntheticSeriesBuilder(90);
            for (var i = 0; i < frames; i++) builder.Frames[i * 2].ClipFraction = 0.01f;
            var quality = RecordingQualityAnalyzer.Analyze(builder.Features());
            Assert.Equal(frames / (double)builder.Frames.Length, quality.ClippedFrameShare, 1e-9);
            return quality[QualityIssueKind.Clipping]!.Severity;
        }
    }

    [Fact]
    public void Low_level_and_silence_are_told_apart()
    {
        var quiet = RecordingQualityAnalyzer.Analyze(new SyntheticSeriesBuilder(90).Bands((_, _) => -100).Features());
        Assert.Equal(-85, quiet[QualityIssueKind.LevelTooLow]!.Value, 1.0); // 30 bands of -100 dB
        var muted = RecordingQualityAnalyzer.Analyze(new SyntheticSeriesBuilder(90).EachFrame(f => { if (f.Time > 60) f.RmsDb = -160; }).Features());
        Assert.Equal(1 / 3.0, muted[QualityIssueKind.DigitalSilence]!.Value, 0.01);
        Assert.Equal(QualitySeverity.Major, muted[QualityIssueKind.DigitalSilence]!.Severity);
        Assert.Null(muted[QualityIssueKind.LevelTooLow]);
    }

    [Theory]
    [InlineData(4000, QualitySeverity.Major)]
    [InlineData(8000, QualitySeverity.Major)]
    [InlineData(11300, QualitySeverity.Minor)]
    [InlineData(18000, null)] // normal for a microphone
    public void A_bandwidth_limit_is_reported(double cutoff, QualitySeverity? severity)
    {
        var quality = RecordingQualityAnalyzer.Analyze(new SyntheticSeriesBuilder(90)
            .Bands((_, hz) => hz * Math.Pow(10, 0.05) <= cutoff * 1.01 ? -65 - 5 * Math.Log10(hz / 100) : -125).Features());
        Assert.Equal(severity, quality[QualityIssueKind.LimitedBandwidth]?.Severity);
        if (severity is not null) Assert.InRange(quality.EffectiveBandwidthHz, 0.78 * cutoff, 1.02 * cutoff); // one band wide
    }

    [Fact]
    public void Natural_spectra_have_no_bandwidth_limit()
    {
        // Brown noise: the density falls by 20 dB per decade, 2 dB per third-octave; and a band with a loud tone.
        var quality = RecordingQualityAnalyzer.Analyze(new SyntheticSeriesBuilder(90).Tone(8200, -30, 40)
            .Bands((_, hz) => hz is > 7000 and < 9000 ? -30 : -60 - 10 * Math.Log10(hz / 100)).Features());
        Assert.Null(quality[QualityIssueKind.LimitedBandwidth]);
    }

    [Fact]
    public void Gain_control_is_recognised_by_its_recovery()
    {
        // A loud sound for 5 s out of 15; the gain falls by 12 dB and recovers with a time constant of 1 s.
        static double Gain(double t)
        {
            var phase = t % 15;
            return phase < 5 ? -12 * (1 - Math.Exp(-phase / 0.1)) : -12 * Math.Exp(-(phase - 5) / 1.0);
        }

        static double Source(double t) => t % 15 < 5 ? -45 : -70;
        var regulated = RecordingQualityAnalyzer.Analyze(new SyntheticSeriesBuilder(90).Bands((t, _) => Source(t) + Gain(t)).Features());
        var issue = regulated[QualityIssueKind.AutomaticGainControl];
        Assert.NotNull(issue);
        Assert.InRange(issue.Confidence, 0.8, 1);
        Assert.InRange(issue.Value, 3, 12);

        var honest = RecordingQualityAnalyzer.Analyze(new SyntheticSeriesBuilder(90).Bands((t, _) => Source(t)).Features());
        Assert.Null(honest[QualityIssueKind.AutomaticGainControl]);
        Assert.True(honest.GainStepsExamined >= 10);
        Assert.Equal(0, honest.GainStepsRegulated);
    }

    [Fact]
    public void Gaps_are_counted_and_timed()
    {
        var builder = new SyntheticSeriesBuilder(90);
        var window = builder.Config.FftSize / 48000.0;
        for (var i = 500; i < builder.Frames.Length; i++) builder.Frames[i].Time += 10 + window;
        builder.Frames[500].Discontinuity = true;
        builder.Frames[800].Discontinuity = true;
        var quality = RecordingQualityAnalyzer.Analyze(builder.Features());
        Assert.Equal(2, quality.GapCount);
        Assert.Equal(10, quality.LostSeconds, 0.1);
        Assert.Equal(QualitySeverity.Major, quality[QualityIssueKind.DataGaps]!.Severity);
    }

    [Theory]
    [InlineData(1, new[] { AnalysisTask.ToneTracking, AnalysisTask.BroadbandChanges, AnalysisTask.Repetition, AnalysisTask.SlowRepetition, AnalysisTask.SensorAssociation, AnalysisTask.SpeedRelation })]
    [InlineData(20, new[] { AnalysisTask.SlowRepetition, AnalysisTask.SensorAssociation })]
    [InlineData(61, new AnalysisTask[0])]
    public void Short_recordings_name_what_is_impossible(double seconds, AnalysisTask[] expected)
    {
        var builder = new SyntheticSeriesBuilder(seconds).Fan("fan", _ => 1200);
        var quality = RecordingQualityAnalyzer.Analyze(builder.Features(), telemetry: builder.Telemetry());
        Assert.Equal(expected.Order(), quality.Issues.Where(i => i.Kind == QualityIssueKind.TooShort).Select(i => i.Analysis!.Value).Order());
    }

    // ------------------------------------------------------------------ entry point

    private static DetectionResult Detect(SyntheticSeriesBuilder b, DetectionOptions? options = null) =>
        SoundDetector.Detect(b.Features(), b.Envelope(), b.Telemetry(), options, cancellationToken: TestContext.Current.CancellationToken);

    [Fact]
    public void Empty_and_partial_sessions_do_not_fail()
    {
        var token = TestContext.Current.CancellationToken;
        var nothing = SoundDetector.Detect(null, null, null, cancellationToken: token);
        Assert.Equal((0, 0), (nothing.FrameCount, nothing.ToneTracks.Count));
        Assert.False(nothing.Repetitions.Assessed);
        Assert.False(nothing.Bursts.Assessed);
        Assert.Equal(0, SoundDetector.Detect(new FeatureSeries { Config = AnalysisConfig.ForSampleRate(48000) }, new EnvelopeSeries { Rate = 250 }, new TelemetrySeries(), cancellationToken: token).FrameCount);

        var single = new SyntheticSeriesBuilder(0.4).Tone(1000);
        Assert.Single(single.Frames);
        var one = Detect(single);
        Assert.Equal(1, one.FrameCount);
        Assert.Empty(one.ToneTracks);

        var full = new SyntheticSeriesBuilder(30).Tone(1000).Fan("fan", _ => 1200, missing: 1);
        Assert.Single(SoundDetector.Detect(full.Features(), null, full.Telemetry(), cancellationToken: token).ToneTracks);
        Assert.True(SoundDetector.Detect(null, full.Envelope(), full.Telemetry(), cancellationToken: token).Repetitions.Assessed);
        Assert.Empty(Detect(full).Orders.Fans);

        var session = new SessionData { Manifest = new SessionManifest { Id = Guid.NewGuid() } };
        Assert.Equal(0, SoundDetector.Detect(session, cancellationToken: token).FrameCount);
    }

    [Fact]
    public void Options_reach_the_detectors()
    {
        var builder = new SyntheticSeriesBuilder(60).Tone(t => t < 30 ? 1000 : 3000).Tone(120).Tone(240, -60, 8)
            .Impulses(Signals20()).Fan("fan", _ => 1200, noise: 0);
        var all = Detect(builder);
        Assert.Equal(4, all.ToneTracks.Count);
        Assert.Equal(60, all.Mains.GridHz);
        Assert.Single(all.HarmonicFamilies);
        Assert.Equal(1, all.ToneTracks.Single(t => Math.Abs(t.MedianHz - 120) < 1).HarmonicNumber);
        Assert.Equal(all.ToneTracks.Select(t => t.Id), all.ToneDetails.Select(d => d.TrackId));
        Assert.NotNull(all.DetailOf(all.ToneTracks[0].Id));
        Assert.Equal(0, all.Bursts.IsolatedCount);

        var part = Detect(builder, DetectionOptions.From(new AnalysisOptions
        {
            StartTime = 32, EndTime = 55, MainsFrequencyHz = 50, DefaultFanBladeCount = 6, FanBladeCounts = new Dictionary<string, int> { ["other"] = 3 },
        }));
        Assert.DoesNotContain(part.ToneTracks, t => Math.Abs(t.MedianHz - 1000) < 5);
        Assert.InRange(part.StartTime, 32, 32.1);
        Assert.InRange(part.EndTime, 54.9, 55);
        Assert.All(part.Repetitions.PeriodicImpulses, t => Assert.InRange(t.StartTime, 31.99, 55));
        Assert.Equal(MainsEvidence.None, part.Mains.Evidence);
        Assert.Equal(6, part.Orders.Fans[0].BladeCount);
        Assert.Equal(6, part.Orders.Relations.Single(r => part.ToneTracks.Single(t => t.Id == r.TrackId).MedianHz is > 119 and < 121).NearestOrder);

        static double[] Signals20() => NoiseTrace.Dsp.Synthesis.Signals.PeriodicTimes(60, 20);
    }

    [Fact]
    public void Cancellation_stops_the_entry_point()
    {
        var builder = new SyntheticSeriesBuilder(20).Tone(1000);
        Assert.ThrowsAny<OperationCanceledException>(() => SoundDetector.Detect(builder.Features(), builder.Envelope(), null, cancellationToken: new CancellationToken(true)));
    }
}
