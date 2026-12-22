using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Analysis.Tests;

public class ToneTrackerTests
{
    private static ToneTrackingResult Track(SyntheticSeriesBuilder builder, ToneTrackerOptions? options = null) =>
        ToneTracker.Track(builder.Features(), options, cancellationToken: TestContext.Current.CancellationToken);

    [Fact]
    public void A_steady_tone_gives_one_track_with_all_fields()
    {
        var result = Track(new SyntheticSeriesBuilder(60).Tone(_ => 1000, t => -50 + 4 * Math.Sin(t), prominenceDb: 9, jitterHz: 0.1, dropout: 0.05));
        var track = Assert.Single(result.Tracks);
        var detail = Assert.Single(result.Details);
        Assert.Equal(1000, track.MedianHz, 0.03);
        Assert.InRange(track.StartTime, 0, 0.5);
        Assert.InRange(track.EndTime, 59, 60);
        Assert.Equal(0.95, track.Coverage, 0.02);
        // 0.1 Hz of 1000 Hz is 0.1731 cents.
        Assert.Equal(0.1731, track.SpreadCents, 0.02);
        Assert.Equal(0, track.DriftHzPerSecond, 0.001);
        Assert.Equal(-50, track.MedianLevelDb, 0.5f);
        Assert.Equal(-46, track.MaxLevelDb, 0.05f);
        Assert.Equal(9, track.MedianProminenceDb);
        Assert.InRange(track.MinHz, 999.5, 999.9);
        Assert.InRange(track.MaxHz, 1000.1, 1000.5);
        Assert.Equal(-1, track.HarmonicGroup);
        Assert.True(track.Times.Length <= 650 && track.Times.Length == track.Hz.Length && track.Hz.Length == track.LevelDb.Length);
        Assert.Equal(track.Id, detail.TrackId);
        Assert.Equal(ToneStability.Jittery, detail.Stability); // the level varies by more than 6 dB (10th to 90th percentile 7.6)
        Assert.True(detail.FrequencyLocked);
        Assert.True(detail.Prominent); // 8 dB at 1 kHz
        Assert.Equal(TonePersistence.Sustained, detail.Persistence);
        Assert.Equal(detail.DetectedFrames, detail.Times.Length);
        Assert.Equal(track.Coverage, detail.DetectedFrames / (double)detail.SpannedFrames, 1e-12);
    }

    /// <summary>
    /// Random peaks at a rate 250 times higher than the feature extractor produces in noise (at most 0.4 % of frames).
    /// Observed: no track in 60 minutes at 1 peak per frame.
    /// </summary>
    [Fact]
    public void Random_peaks_do_not_become_tracks()
    {
        var tracks = 0;
        for (var seed = 1; seed <= 6; seed++) tracks += Track(new SyntheticSeriesBuilder(600, seed).SpuriousPeaks(1)).Tracks.Count;
        Assert.Equal(0, tracks);
    }

    [Fact]
    public void Random_peaks_do_not_disturb_a_real_tone()
    {
        var result = Track(new SyntheticSeriesBuilder(120, 3).Tone(1500, dropout: 0.1).SpuriousPeaks(1.5));
        var track = Assert.Single(result.Tracks);
        Assert.Equal(1500, track.MedianHz, 0.05);
        Assert.Equal(0.9, track.Coverage, 0.04);
        Assert.Equal(ToneStability.Locked, result.Details[0].Stability);
    }

    public static TheoryData<string, ToneStability> StabilityCases => new()
    {
        { "mains", ToneStability.Locked },
        { "wander", ToneStability.Drifting },
        { "ramp", ToneStability.Drifting },
        { "jitter", ToneStability.Jittery },
        { "level", ToneStability.Jittery },
        { "slightly uneven", ToneStability.Stable },
    };

    [Theory]
    [MemberData(nameof(StabilityCases))]
    public void Stability_classes(string name, ToneStability expected)
    {
        var builder = new SyntheticSeriesBuilder(60, 5);
        _ = name switch
        {
            "mains" => builder.Tone(120, jitterHz: 0.05),
            // 9 blades at 800 RPM with 0.5 % slow wander (research section 7, signal 21).
            "wander" => builder.Tone(t => 120 * (1 + 0.005 * Math.Sin(2 * Math.PI * t / 15)), jitterHz: 0.05),
            "ramp" => builder.Tone(t => 180 + t),
            "jitter" => builder.Tone(t => 3000 * (1 + 0.007 * Math.Sin(2 * Math.PI * t / 1.5)), jitterHz: 2), // restless electronics
            "level" => builder.Tone(_ => 8200, t => (int)(t / 5) % 2 == 0 ? -50 : -65, jitterHz: 0.3),
            _ => builder.Tone(1000, jitterHz: 1.2),
        };
        var detail = Assert.Single(Track(builder).Details);
        Assert.Equal(expected, detail.Stability);
        Assert.Equal(name is "mains" or "level", detail.FrequencyLocked);
    }

    [Fact]
    public void A_ramp_is_followed_and_its_slope_measured()
    {
        // 30 Hz/s is 2.6 Hz per frame; a weak tone also drops out now and then.
        var track = Assert.Single(Track(new SyntheticSeriesBuilder(40).Tone(t => 400 + 30 * t, jitterHz: 0.5, dropout: 0.1)).Tracks);
        Assert.Equal(30, track.DriftHzPerSecond, 0.1);
        Assert.InRange(track.MinHz, 395, 430);
        Assert.InRange(track.MaxHz, 1585, 1602);
    }

    [Fact]
    public void A_tone_that_jumps_gives_separate_tracks()
    {
        var result = Track(new SyntheticSeriesBuilder(30).Tone(t => t < 10 ? 4000 : t < 20 ? 6000 : 9000));
        Assert.Equal([4000, 6000, 9000], result.Tracks.Select(t => Math.Round(t.MedianHz)));
    }

    [Fact]
    public void Short_gaps_are_bridged_and_counted()
    {
        var features = new SyntheticSeriesBuilder(20).Tone(1000).Features();
        for (var i = 100; i < 103; i++) features.Tones[i] = [];
        var result = ToneTracker.Track(features, new ToneTrackerOptions { JoinInterrupted = false }, cancellationToken: TestContext.Current.CancellationToken);
        var detail = Assert.Single(result.Details);
        Assert.Equal(2, detail.Segments);
        Assert.Equal(4 / features.Config.FrameRate, detail.LongestGapSeconds, 1e-6);

        features.Tones[103] = []; // a fourth one ends the track
        result = ToneTracker.Track(features, new ToneTrackerOptions { JoinInterrupted = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, result.Tracks.Count);
    }

    [Fact]
    public void A_tone_that_comes_and_goes_is_one_intermittent_track()
    {
        var result = Track(new SyntheticSeriesBuilder(120).Tone(t => t % 30 < 15 ? 6800 : double.NaN, _ => -50));
        var track = Assert.Single(result.Tracks);
        Assert.Equal(TonePersistence.Intermittent, result.Details[0].Persistence);
        Assert.Equal(0.57, track.Coverage, 0.02); // 60 of 105 seconds
        Assert.Equal(4, result.Details[0].Segments);
        // Plots must not draw across the pauses.
        Assert.Equal(3, track.Hz.Count(float.IsNaN));
        Assert.Equal(4, Track(new SyntheticSeriesBuilder(120).Tone(t => t % 30 < 15 ? 6800 : double.NaN), new ToneTrackerOptions { JoinInterrupted = false }).Tracks.Count);
    }

    [Fact]
    public void Crossing_tones_keep_their_identity()
    {
        // Two tones closer than four bins are one peak in the real spectrum. Here that peak starts on the fixed tone and
        // ends on the fan, so following the nearest peak alone would mix the two up.
        double Fan(double t) => 100 + 5 * t;
        bool Merged(double t) => Math.Abs(Fan(t) - 200) < 12;
        double Peak(double t) => 200 + (Fan(t) - 200) * Math.Clamp((Fan(t) - 188) / 24, 0, 1) * (Fan(t) > 200 ? 1 : 0);
        var result = Track(new SyntheticSeriesBuilder(40)
            .Tone(t => Merged(t) ? Peak(t) : Fan(t))
            .Tone(t => Merged(t) ? double.NaN : 200));
        Assert.Equal(2, result.Tracks.Count);
        var ramp = result.Tracks.MaxBy(t => t.MaxHz)!;
        var steady = result.Tracks.Single(t => t != ramp);
        Assert.InRange(ramp.MinHz, 99, 104);
        Assert.InRange(ramp.MaxHz, 295, 301);
        Assert.Equal(200, steady.MedianHz, 0.2);
        Assert.InRange(steady.EndTime, 39, 40);
        Assert.InRange(steady.MaxHz - steady.MinHz, 0, 8);
    }

    [Fact]
    public void Weak_tones_need_more_evidence()
    {
        // At 1 kHz a tone stands out in a single spectrum from about -3 dB.
        Assert.Empty(Track(new SyntheticSeriesBuilder(10).Tone(t => t is > 3 and < 4.4 ? 1000 : double.NaN, prominenceDb: -7)).Tracks);
        Assert.Single(Track(new SyntheticSeriesBuilder(10).Tone(t => t is > 3 and < 4.4 ? 1000 : double.NaN, prominenceDb: 0)).Tracks);
        Assert.Single(Track(new SyntheticSeriesBuilder(10).Tone(t => t is > 3 and < 6 ? 1000 : double.NaN, prominenceDb: -7)).Tracks);
    }

    [Fact]
    public void Storage_is_thinned_but_counts_stay_exact()
    {
        var features = new SyntheticSeriesBuilder(300).Tone(t => 500 + 0.1 * t, dropout: 0.02).Features();
        var full = ToneTracker.Track(features, cancellationToken: TestContext.Current.CancellationToken);
        var thin = ToneTracker.Track(features, new ToneTrackerOptions { MaxPointsPerTrack = 500 }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(full.Details[0].HistoryDecimated);
        Assert.True(thin.Details[0].HistoryDecimated);
        Assert.True(thin.Details[0].Times.Length <= 500);
        Assert.Equal(full.Details[0].DetectedFrames, thin.Details[0].DetectedFrames);
        Assert.Equal(full.Tracks[0].Coverage, thin.Tracks[0].Coverage);
        Assert.Equal(full.Tracks[0].MaxHz, thin.Tracks[0].MaxHz);
        Assert.Equal(full.Tracks[0].MedianHz, thin.Tracks[0].MedianHz, 0.1);
        Assert.Equal(0.1, thin.Tracks[0].DriftHzPerSecond, 0.002);
    }

    [Fact]
    public void Streaming_reports_the_tones_that_sound_now()
    {
        var features = new SyntheticSeriesBuilder(60).Tone(t => t < 30 ? 1000 : double.NaN, prominenceDb: 9).Tone(t => 200 + 0.5 * t, _ => -60, prominenceDb: 13).Features();
        var tracker = new ToneTracker(features.Config);
        Assert.Empty(tracker.Active);
        var firstSeen = double.NaN;
        var ids = new HashSet<int>();
        for (var i = 0; i < features.Count; i++)
        {
            tracker.Push(features.Time[i], features.Tones[i]);
            foreach (var tone in tracker.Active) ids.Add(tone.Id);
            if (double.IsNaN(firstSeen) && tracker.Active.Count > 0) firstSeen = features.Time[i];
            if (i == 300) // 25.8 s
            {
                Assert.Equal(2, tracker.Active.Count);
                var (ramp, steady) = (tracker.Active[0], tracker.Active[1]);
                Assert.Equal(200 + 0.5 * features.Time[i], ramp.FrequencyHz, 0.2);
                Assert.Equal(0.5, ramp.DriftHzPerSecond, 0.02);
                Assert.Equal(ToneStability.Drifting, ramp.Stability);
                Assert.False(ramp.Prominent); // 8 + 8.33 lg(1000 / 212) = 13.6 dB
                Assert.Equal(ToneStability.Locked, steady.Stability);
                Assert.True(steady.Prominent); // 8 dB at 1 kHz
                Assert.False(steady.Held);
            }
        }

        Assert.Equal(features.Time[7], firstSeen, 1e-9); // eight detections
        Assert.Equal(2, ids.Count);
        Assert.Equal(200, Assert.Single(tracker.Active).FrequencyHz - 0.5 * features.Time[^1], 0.2);
        tracker.Reset();
        Assert.Empty(tracker.Active);
    }

    [Fact]
    public void Bad_input_is_ignored()
    {
        var config = AnalysisConfig.ForSampleRate(48000);
        Assert.Empty(ToneTracker.Track(new FeatureSeries { Config = config }, cancellationToken: TestContext.Current.CancellationToken).Tracks);
        var tracker = new ToneTracker(config);
        for (var i = 0; i < 20; i++)
            tracker.Push(i * 0.085, [new TonalPeak(float.NaN, -50, 10), new TonalPeak(0, -50, 10), new TonalPeak(500, float.NegativeInfinity, 10)]);
        Assert.Empty(tracker.Active);

        // Only a part of the session.
        var features = new SyntheticSeriesBuilder(30).Tone(1000).Features();
        var track = Assert.Single(ToneTracker.Track(features, null, 10, 20, TestContext.Current.CancellationToken).Tracks);
        Assert.InRange(track.StartTime, 10, 10.1);
        Assert.InRange(track.EndTime, 19.9, 20);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(96000)]
    public void Limits_scale_with_the_configuration(int sampleRate)
    {
        var builder = new SyntheticSeriesBuilder(30, 1, sampleRate).Tone(t => 400 + 30 * t, jitterHz: 0.4).Tone(5000);
        Assert.Equal(2, Track(builder).Tracks.Count);
    }

    [Fact]
    public void Cancellation_is_honoured()
    {
        var features = new SyntheticSeriesBuilder(10).Tone(1000).Features();
        Assert.ThrowsAny<OperationCanceledException>(() => ToneTracker.Track(features, cancellationToken: new CancellationToken(true)));
    }

    [Fact]
    public void Pushing_a_frame_is_cheap()
    {
        var random = new NoiseRandom(2);
        var config = AnalysisConfig.ForSampleRate(48000);
        var tracker = new ToneTracker(config);
        var tones = new TonalPeak[8];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        const int frames = 12_000; // 17 minutes
        for (var i = 0; i < frames; i++)
        {
            for (var k = 0; k < tones.Length; k++) tones[k] = new TonalPeak((float)(300 * (k + 1) + random.NextGaussian()), -60, 8 - k);
            tracker.Push(i * 0.085, tones);
        }

        Assert.Equal(8, tracker.Active.Count);
        Assert.True(watch.Elapsed.TotalMilliseconds / frames < 1, $"{watch.Elapsed.TotalMilliseconds / frames:0.000} ms per frame");
    }
}
