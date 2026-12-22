using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Analysis.Tests;

/// <summary>Synthesised audio through the real feature extractor into the detectors.</summary>
internal static class Audio
{
    public const int Rate = 48000;

    public static DetectionResult Detect(float[] samples, TelemetrySeries? telemetry = null, DetectionOptions? options = null, int rate = Rate)
    {
        var collector = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(rate), samples);
        return Detect(collector, telemetry, options);
    }

    public static DetectionResult Detect(FeatureCollector collector, TelemetrySeries? telemetry = null, DetectionOptions? options = null) =>
        SoundDetector.Detect(collector.ToFeatureSeries(), collector.ToEnvelope(), telemetry, options, collector.ToSpectrogram(), TestContext.Current.CancellationToken);

    public static TelemetrySeries Fan(double seconds, Func<double, double> rpm, double lag = 1, double noise = 0.003) =>
        new SyntheticSeriesBuilder(seconds).Fan("fan", rpm, lag, 10, noise).Telemetry();

    public static TelemetrySeries Fps(double seconds, Func<double, double> fps) =>
        new SyntheticSeriesBuilder(seconds).Sensor("fps", SensorRole.FrameRate, SensorKind.FrameRate, fps, 0.5).Telemetry();

    /// <summary>The tracks within a distance of a frequency.</summary>
    public static NoiseTrace.Core.Analysis.ToneTrack[] Near(this DetectionResult result, double hz, double within = 3) =>
        [.. result.ToneTracks.Where(t => Math.Abs(t.MedianHz - hz) <= within)];
}

/// <summary>Research section 7, signal 6: nothing may be found in ten minutes of steady noise. In a class of its own because it takes longest.</summary>
public class AudioFalseAlarmTests
{
    [Theory]
    [InlineData("white", 11)]
    [InlineData("pink", 12)]
    public void Ten_minutes_of_noise_give_no_findings(string colour, long seed)
    {
        var noise = colour == "white" ? Signals.WhiteNoise(Audio.Rate, 600, -45, seed) : Signals.PinkNoise(Audio.Rate, 600, -45, seed);
        var result = Audio.Detect(noise, Audio.Fan(600, t => 1200 + 2 * t));
        Assert.Empty(result.ToneTracks);
        Assert.Empty(result.BroadbandChanges);
        Assert.Equal(0, result.Bursts.TotalCount);
        Assert.Empty(result.Repetitions.PeriodicImpulses);
        Assert.Empty(result.Repetitions.Modulations);
        Assert.Empty(result.Quality.Issues);
        Assert.False(result.Orders.Fans[0].FanLaw!.FollowsFanLaw);
    }
}

public class AudioToneTests
{
    [Theory]
    [InlineData(250, 14)]
    [InlineData(1000.7, 5)]
    [InlineData(4000.3, -4)]
    [InlineData(11987.6, -10)]
    public void A_steady_tone_in_noise_is_one_track(double hz, double ratioDb)
    {
        // White noise of -40 dBFS has -40 - 10 lg(24000 / width) dB in the critical band.
        var levelDb = ratioDb - 40 - 10 * Math.Log10(24000 / CriticalBand.WidthHz(hz));
        var result = Audio.Detect(Signals.Mix(Signals.Sine(Audio.Rate, 30, hz, levelDb), Signals.WhiteNoise(Audio.Rate, 30, -40, 3)));
        var track = Assert.Single(result.ToneTracks);

        Assert.Equal(hz, track.MedianHz, 0.15);
        Assert.Equal(levelDb, track.MedianLevelDb, 1f);
        Assert.Equal(ratioDb, track.MedianProminenceDb, 1.5);
        Assert.True(track.Coverage > 0.95, $"coverage {track.Coverage:0.00}");
        Assert.True(track.Duration > 27);
        Assert.Contains(result.DetailOf(track.Id)!.Stability, new[] { ToneStability.Locked, ToneStability.Stable });
    }

    /// <summary>Signal 7, and 21: an exact mains comb against a nine-blade fan at 800 RPM.</summary>
    [Theory]
    [InlineData(100, false, 50)]
    [InlineData(120, false, 60)]
    [InlineData(60, true, 60)]
    public void Hum_in_pink_noise_is_grouped_and_assigned_to_the_grid(double fundamental, bool oddOnly, int grid)
    {
        var result = Audio.Detect(Signals.Mix(Signals.HarmonicComb(Audio.Rate, 30, fundamental, 9, -45, 1, oddOnly), Signals.PinkNoise(Audio.Rate, 30, -50, 5)));
        var family = Assert.Single(result.HarmonicFamilies);
        Assert.Equal(fundamental, family.FundamentalHz, 0.05);
        Assert.Equal(oddOnly ? HarmonicPattern.OddOnly : HarmonicPattern.Complete, family.Pattern);
        Assert.True(family.Members.Count >= 4);
        Assert.Equal((MainsEvidence.Family, grid, !oddOnly), (result.Mains.Evidence, result.Mains.GridHz, result.Mains.EvenMultiplesOnly));
        Assert.Equal(0, result.Mains.GridDeviationPercent, 0.03);
        Assert.Equal(ToneStability.Locked, result.DetailOf(result.Near(fundamental).Single().Id)!.Stability);
    }

    [Fact]
    public void A_fan_at_the_mains_frequency_wanders_and_is_not_hum()
    {
        var fan = Signals.FromFrequency(Audio.Rate, 45, -45, t => 120 * (1 + 0.005 * Math.Sin(2 * Math.PI * t / 12)));
        var result = Audio.Detect(Signals.Mix(fan, Signals.PinkNoise(Audio.Rate, 45, -55, 5)));
        Assert.Equal(ToneStability.Drifting, Assert.Single(result.ToneDetails).Stability);
        Assert.Equal(MainsEvidence.None, result.Mains.Evidence);
    }

    private static double Ramp(double t) => t < 8 ? 800 : t < 38 ? 800 + 800 * (t - 8) / 30 : 1600;

    /// <summary>Signal 8 (fan ramp) with the decoy of signal 10 (fixed 900 Hz tone) in the same recording.</summary>
    [Fact]
    public void A_fan_ramp_is_attributed_and_the_decoy_is_not()
    {
        const double seconds = 46;
        double Law(double t) => 50 * Math.Log10(Ramp(t) / 1600);
        float[] Order(int m, double db) => Signals.WithGain(Signals.FromFrequency(Audio.Rate, seconds, db, t => m * Ramp(t) / 60), Audio.Rate, Law);
        var audio = Signals.Mix(Order(1, -50), Order(9, -42), Order(18, -50), Order(27, -54), Signals.Sine(Audio.Rate, seconds, 900, -60),
            Signals.WithGain(Signals.PinkNoise(Audio.Rate, seconds, -45, 4), Audio.Rate, Law));
        var result = Audio.Detect(audio, Audio.Fan(seconds, Ramp, 1, 0.01));

        var fan = Assert.Single(result.Orders.Fans);
        Assert.Equal((9, BladeCountSource.Inferred), (fan.BladeCount, fan.BladeCountSource));
        Assert.NotNull(fan.FanLaw);
        Assert.Equal(50, fan.FanLaw.SlopeDbPerDecade, 4.0);
        Assert.True(fan.FanLaw.FollowsFanLaw);

        var decoy = Assert.Single(result.Near(900));
        Assert.Equal(RelationOutcome.NotRelated, result.Orders.Relations.Single(r => r.TrackId == decoy.Id).Outcome);
        Assert.Equal(MainsEvidence.None, result.Mains.Evidence); // 900 Hz is also 18 x 50 and 15 x 60 Hz
        var confirmed = result.Orders.Relations.Where(r => r.Outcome == RelationOutcome.Confirmed).ToArray();
        Assert.Equal([1, 9, 18, 27], confirmed.Select(r => r.NearestOrder).Distinct().Order());
        var blade = confirmed.First(r => r.NearestOrder == 9);
        Assert.Equal(9, blade.Order, 0.1);
        Assert.True(blade.RSquared > 0.95);
        var family = result.HarmonicFamilies.First(f => f.Members.Any(m => m.TrackId == blade.TrackId));
        Assert.Equal(1, family.Members.Single(m => m.TrackId == blade.TrackId).Number);
    }

    /// <summary>Signal 9.</summary>
    [Fact]
    public void Constant_speed_stays_unconfirmed()
    {
        var audio = Signals.Mix(Signals.Sine(Audio.Rate, 40, 181.8, -45), Signals.PinkNoise(Audio.Rate, 40, -55, 2));
        var relation = Assert.Single(Audio.Detect(audio, Audio.Fan(40, _ => 1200)).Orders.Relations);
        Assert.Equal(RelationOutcome.ConsistentUnconfirmed, relation.Outcome);
        Assert.InRange(relation.CoincidenceProbability, 0.1, 0.2);
    }

    /// <summary>The blade tone of a fan running up passes a fixed tone of similar level.</summary>
    [Fact]
    public void Crossing_tones_are_followed_through_the_crossing()
    {
        var audio = Signals.Mix(Signals.FromFrequency(Audio.Rate, 40, -45, t => 120 + 4 * t), Signals.Sine(Audio.Rate, 40, 200, -47),
            Signals.PinkNoise(Audio.Rate, 40, -60, 8));
        var result = Audio.Detect(audio);
        Assert.Equal(2, result.ToneTracks.Count);
        var ramp = result.ToneTracks.MaxBy(t => t.MaxHz)!;
        var steady = result.ToneTracks.Single(t => t != ramp);
        Assert.InRange(ramp.MinHz, 118, 125);
        Assert.InRange(ramp.MaxHz, 273, 282);
        Assert.Equal(4, ramp.DriftHzPerSecond, 0.1);
        Assert.Equal(200, steady.MedianHz, 0.3);
        Assert.True(steady.Duration > 37);
    }

    /// <summary>Signal 13: a converter whose frequency follows a stepped load.</summary>
    [Fact]
    public void A_stepped_tone_is_followed_step_by_step()
    {
        double[] steps = [3100, 5700, 8600, 11400, 15900, 6900];
        var audio = Signals.Mix(Signals.FromFrequency(Audio.Rate, 36, -50, t => steps[Math.Min(5, (int)(t / 6))]), Signals.PinkNoise(Audio.Rate, 36, -50, 8));
        var tracks = Audio.Detect(audio).ToneTracks.Where(t => t.Duration > 3).ToArray();
        Assert.Equal(steps, tracks.Select(t => Math.Round(t.MedianHz / 10) * 10));
        Assert.All(tracks, (t, i) => Assert.Equal(i * 6, t.StartTime, 0.6));
    }

    /// <summary>A charger on 10 s, off 10 s: a 6.8 kHz tone modulated at 100 Hz, with hum.</summary>
    [Fact]
    public void An_intermittent_buzz_is_one_tone_with_its_modulation()
    {
        var on = Signals.WithGain(Signals.Mix(Signals.AmTone(Audio.Rate, 60, 6800, 100, 0.8, -50), Signals.Sine(Audio.Rate, 60, 100, -55)), Audio.Rate,
            t => t % 20 < 10 ? 0 : -200);
        var result = Audio.Detect(Signals.Mix(on, Signals.PinkNoise(Audio.Rate, 60, -62, 8)));
        var carrier = Assert.Single(result.Near(6800));
        Assert.Equal(TonePersistence.Intermittent, result.DetailOf(carrier.Id)!.Persistence);
        Assert.Equal(0.6, carrier.Coverage, 0.04); // 30 of 50 seconds
        Assert.All(result.Repetitions.Modulations, m =>
        {
            Assert.Equal(100, m.RateHz, 0.05);
            Assert.Equal(RepetitionReference.TwiceMains, Assert.Single(m.Matches).Reference);
        });
        Assert.Equal(3, result.Repetitions.Modulations.Count);
        Assert.Empty(result.Repetitions.PeriodicImpulses);
        Assert.Equal(50, result.Mains.GridHz);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(96000)]
    public void Other_sample_rates_work_the_same(int rate)
    {
        var audio = Signals.Mix(Signals.HarmonicComb(rate, 30, 120, 4, -45), Signals.Sine(rate, 30, 7000, -55), Signals.PinkNoise(rate, 30, -50, 5),
            Signals.Bursts(rate, 30, Signals.PeriodicTimes(30, 15), 0.002, -25, 4));
        var result = Audio.Detect(audio, rate: rate);
        Assert.Equal(60, result.Mains.GridHz);
        Assert.Single(result.Near(7000));
        Assert.Equal(15, Assert.Single(result.Repetitions.PeriodicImpulses).RateHz, 0.02);
    }
}

public class AudioEventTests
{
    private static float[] Room(double seconds, long seed = 9) => Signals.PinkNoise(Audio.Rate, seconds, -55, seed);

    /// <summary>Signal 15.</summary>
    [Fact]
    public void Regular_ticks_are_matched_to_the_shaft()
    {
        var times = Signals.PeriodicTimes(40, 20, 0.1, 0.01, 6);
        var result = Audio.Detect(Signals.Mix(Signals.Bursts(Audio.Rate, 40, times, 0.002, -35, 6), Room(40)), Audio.Fan(40, _ => 1200));
        var train = Assert.Single(result.Repetitions.PeriodicImpulses);
        Assert.Equal(20, train.RateHz, 0.05);
        Assert.True(train.Harmonics >= 3);
        Assert.True(train.Kurtosis > 2);
        Assert.Equal(RepetitionReference.ShaftRate, Assert.Single(train.Matches).Reference);
        Assert.Empty(result.Repetitions.Modulations);
        Assert.Equal(times.Length, result.Bursts.TotalCount, times.Length * 0.03);
        Assert.True(result.Bursts.IsolatedCount <= 0.02 * times.Length, $"{result.Bursts.IsolatedCount} isolated of {result.Bursts.TotalCount}");
    }

    /// <summary>Signal 14.</summary>
    [Fact]
    public void Random_clicks_are_counted_and_not_periodic()
    {
        var times = Signals.PoissonTimes(59, 0.4, 21);
        var result = Audio.Detect(Signals.Mix(Signals.Bursts(Audio.Rate, 60, times, 0.002, -30, 6), Room(60)));
        Assert.Equal(times.Length, result.Bursts.TotalCount, 1.0);
        Assert.Equal(result.Bursts.TotalCount, result.Bursts.IsolatedCount);
        Assert.All(result.Bursts.Events, e => Assert.Contains(times, t => Math.Abs(t - e.Time) < 0.012));
        Assert.Empty(result.Repetitions.PeriodicImpulses.Concat(result.Repetitions.Modulations));
        Assert.Empty(result.BroadbandChanges);

        // Many clicks per second.
        var dense = Audio.Detect(Signals.Mix(Signals.Bursts(Audio.Rate, 60, Signals.PoissonTimes(60, 15, 22), 0.002, -30, 6), Room(60)));
        Assert.Empty(dense.Repetitions.PeriodicImpulses.Concat(dense.Repetitions.Modulations));
        Assert.True(dense.Bursts.TotalCount > 600);
        Assert.True(dense.Bursts.IsolatedCount > 0.95 * dense.Bursts.TotalCount, $"{dense.Bursts.IsolatedCount} of {dense.Bursts.TotalCount}");
    }

    /// <summary>Signal 12: resonant noise switched at the frame rate.</summary>
    [Theory]
    [InlineData(60, 0.3)]
    [InlineData(60, 0.7)]
    [InlineData(144, 0.5)]
    public void Coil_whine_gated_at_the_frame_rate_is_recognised(double fps, double duty)
    {
        var audio = Signals.Mix(Signals.GatedResonance(Audio.Rate, 40, 8000, 10, fps, duty, -45, 3), Room(40));
        var result = Audio.Detect(audio, Audio.Fps(40, _ => fps));
        var train = Assert.Single(result.Repetitions.Modulations.Concat(result.Repetitions.PeriodicImpulses));
        Assert.Equal(fps > 125 ? 250 - fps : fps, train.RateHz, 0.05);
        Assert.Contains(train.Matches, m => m is { Reference: RepetitionReference.FrameRate, Outcome: RelationOutcome.ConsistentUnconfirmed });
        Assert.Equal(RelationOutcome.ConsistentUnconfirmed, Assert.Single(result.Repetitions.FrameRates).Outcome);
    }

    [Fact]
    public void A_wandering_frame_rate_is_followed()
    {
        // 70 to 100 fps within 10 s and back, as in a game without a frame cap.
        double Fps(double t) => 85 + 15 * Math.Sin(2 * Math.PI * t / 20);
        double turns = 0;
        var noise = Signals.GatedResonance(Audio.Rate, 60, 8000, 10, 1, 1, -45, 3);
        for (var i = 0; i < noise.Length; i++)
        {
            turns += Fps(i / (double)Audio.Rate) / Audio.Rate;
            if (turns - Math.Floor(turns) > 0.4) noise[i] *= 0.1f;
        }

        var confirmed = Audio.Detect(Signals.Mix(noise, Room(60)), Audio.Fps(60, Fps));
        Assert.Equal(RelationOutcome.Confirmed, Assert.Single(confirmed.Repetitions.FrameRates).Outcome);
        var unrelated = Audio.Detect(Signals.Mix(Signals.GatedResonance(Audio.Rate, 60, 8000, 10, 1, 1, -45, 3), Room(60)), Audio.Fps(60, Fps));
        Assert.Equal(RelationOutcome.NotRelated, Assert.Single(unrelated.Repetitions.FrameRates).Outcome);
    }

    /// <summary>Signal 11: two nine-blade fans at 1200 and 1215 RPM. The extractor cannot separate tones 2.25 Hz apart; the beat shows up in the envelope.</summary>
    [Fact]
    public void Two_fans_at_almost_the_same_speed_beat()
    {
        var audio = Signals.Mix(Signals.Sine(Audio.Rate, 60, 180, -40), Signals.Sine(Audio.Rate, 60, 182.25, -42), Room(60));
        var result = Audio.Detect(audio);
        Assert.All(result.ToneTracks, t => Assert.InRange(t.MedianHz, 179, 183.5));
        var beat = Assert.Single(result.Repetitions.Modulations);
        Assert.Equal(2.25, beat.RateHz, 0.02);
        Assert.Equal(EnvelopeBand.Broad, beat.Band);
        Assert.Empty(result.Repetitions.PeriodicImpulses);
    }

    [Fact]
    public void Low_tones_in_the_envelope_are_explained_by_their_tracks()
    {
        // 100 and 120 Hz are separate tones; their envelope beats at 20 Hz.
        var audio = Signals.Mix(Signals.Sine(Audio.Rate, 40, 100, -40), Signals.Sine(Audio.Rate, 40, 120, -40), Room(40));
        var result = Audio.Detect(audio);
        Assert.Equal(2, result.ToneTracks.Count);
        Assert.All(result.Repetitions.Modulations, m => Assert.NotEmpty(m.ExplainedByTrackIds));
        Assert.Empty(result.Repetitions.PeriodicImpulses);
    }

    /// <summary>Signal 16.</summary>
    [Fact]
    public void A_louder_stretch_is_a_broadband_change_without_a_tone()
    {
        var result = Audio.Detect(Signals.WithGain(Room(60), Audio.Rate, t => t is > 25 and < 45 ? 6 : 0));
        Assert.Empty(result.ToneTracks);
        Assert.Equal(0, result.Bursts.TotalCount);
        Assert.Equal(2, result.BroadbandChanges.Count);
        Assert.Equal([25, 45], result.BroadbandChanges.Select(c => Math.Round(c.Time / 1.0)));
        Assert.Equal(6, result.BroadbandChanges[0].DeltaDb, 0.5);
        Assert.Equal(-6, result.BroadbandChanges[1].OverallDeltaDb, 0.5);
        Assert.All(result.BroadbandChanges, c => Assert.True(c.AffectedShare > 0.8 && !c.Gradual));
    }

    /// <summary>Signal 17: the step goes through a compressor that acts as an automatic gain control.</summary>
    [Fact]
    public void Gain_control_is_recognised_and_the_plain_signal_is_not_accused()
    {
        var source = Signals.WithGain(Signals.PinkNoise(Audio.Rate, 60, -30, 3), Audio.Rate, t => t % 12 < 4 ? 0 : -20);
        var plain = Audio.Detect(source).Quality;
        Assert.Null(plain[QualityIssueKind.AutomaticGainControl]);
        Assert.True(plain.GainStepsExamined >= 8);
        var regulated = Audio.Detect(Effects.Compress(source, Audio.Rate)).Quality;
        Assert.NotNull(regulated[QualityIssueKind.AutomaticGainControl]);
    }

    /// <summary>Signal 18.</summary>
    [Theory]
    [InlineData(4000)]
    [InlineData(8000)]
    public void A_band_limit_is_measured(double cutoff)
    {
        var quality = Audio.Detect(Signals.Mix(Effects.BrickWallLowPass(Signals.WhiteNoise(Audio.Rate, 20, -45, 3), Audio.Rate, cutoff),
            Signals.WhiteNoise(Audio.Rate, 20, -100, 4))).Quality;
        Assert.NotNull(quality[QualityIssueKind.LimitedBandwidth]);
        Assert.Equal(cutoff, quality.EffectiveBandwidthHz, 0.05 * cutoff);
    }

    [Fact]
    public void Clipping_is_reported()
    {
        var quality = Audio.Detect(Effects.HardClip(Signals.PinkNoise(Audio.Rate, 10, -8, 3))).Quality;
        Assert.Equal(QualitySeverity.Critical, quality[QualityIssueKind.Clipping]!.Severity);
    }

    [Fact]
    public void Lost_audio_leaves_the_rest_intact()
    {
        // Five seconds missing; a tone and ticks go on as if nothing had happened.
        var audio = Signals.Mix(Signals.Sine(Audio.Rate, 60, 1000, -50), Signals.Bursts(Audio.Rate, 60, Signals.PeriodicTimes(60, 10), 0.002, -35, 6), Room(60));
        var collector = new FeatureCollector(AnalysisConfig.ForSampleRate(Audio.Rate));
        var extractor = new FeatureExtractor(AnalysisConfig.ForSampleRate(Audio.Rate), collector);
        extractor.Process(audio.AsSpan(0, 25 * Audio.Rate), 0);
        extractor.Process(audio.AsSpan(30 * Audio.Rate), 30, AudioBlockFlags.Discontinuity);
        var result = Audio.Detect(collector);

        Assert.Single(result.Near(1000));
        Assert.Equal((1, 5.0), (result.Quality.GapCount, Math.Round(result.Quality.LostSeconds)));
        Assert.All(result.Repetitions.PeriodicImpulses, t => Assert.Equal(10, t.RateHz, 0.02));
        Assert.Equal(2, result.Repetitions.PeriodicImpulses.Count);
        Assert.Equal(0, result.Bursts.IsolatedCount);
        Assert.Empty(result.BroadbandChanges);
    }
}
