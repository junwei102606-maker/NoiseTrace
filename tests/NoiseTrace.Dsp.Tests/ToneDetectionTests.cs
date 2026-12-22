using NoiseTrace.Core;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Dsp.Tests;

public class ToneDetectionTests(ITestOutputHelper output)
{
    private const int Rate = 48000;
    private const int WarmUpFrames = 16; // until the long average of the tone finder is complete
    private static readonly AnalysisConfig Config = AnalysisConfig.ForSampleRate(Rate);

    // Critical bandwidths worked out by hand from 25 + 75 (1 + 1.4 (f / 1 kHz)^2)^0.69.
    private static readonly (double Hz, double Bandwidth)[] TestTones =
        [(250, 104.47), (1000, 162.2), (4000, 685.4), (12000, 2953.4)];

    private static IReadOnlyList<FeatureFrame> Analyse(float[] signal, AnalysisConfig? config = null) =>
        FeatureCollector.Analyse(config ?? Config, signal).Frames;

    private static TonalPeak? Near(FeatureFrame frame, double hz, double tolerance = 4)
    {
        foreach (var tone in frame.Tones)
            if (Math.Abs(tone.FrequencyHz - hz) <= tolerance) return tone;
        return null;
    }

    /// <summary>A sine in white noise whose tone-to-noise ratio follows from the mixture itself.</summary>
    private static float[] ToneInNoise(double hz, double bandwidth, double toneToNoiseDb, double seconds, int seed)
    {
        const double noiseDb = -40;
        var level = noiseDb + 10 * Math.Log10(bandwidth / (Rate / 2.0)) + toneToNoiseDb;
        return Signals.Mix(Signals.Sine(Rate, seconds, hz, level), Signals.WhiteNoise(Rate, seconds, noiseDb, seed));
    }

    [Fact]
    public void Critical_band_formulas_match_the_published_values()
    {
        Assert.Equal(162.2, CriticalBand.WidthHz(1000), 0.05);
        Assert.Equal(117.3, CriticalBand.WidthHz(500), 0.05);
        var (low, high) = CriticalBand.Edges(1000);
        Assert.Equal(922.2, low, 0.05);
        Assert.Equal(1084.4, high, 0.05);
        Assert.Equal(23, CriticalBand.ProximityHz(150), 0.05);
        Assert.Equal(63.8, CriticalBand.ProximityHz(850), 0.05);
        Assert.True(double.IsInfinity(CriticalBand.ProximityHz(1000)));
        Assert.Equal(16.3, CriticalBand.ProminentToneToNoiseDb(100), 0.05);
        Assert.Equal(13.0, CriticalBand.ProminentToneToNoiseDb(250), 0.05);
        Assert.Equal(10.5, CriticalBand.ProminentToneToNoiseDb(500), 0.05);
        Assert.Equal(8, CriticalBand.ProminentToneToNoiseDb(4000));
        foreach (var (hz, bandwidth) in TestTones) Assert.Equal(bandwidth, CriticalBand.WidthHz(hz), 0.1);
    }

    [Fact]
    public void Frequency_and_level_are_interpolated_between_bins()
    {
        double worstLevel = 0, worstBins = 0;
        for (var step = 0; step < 20; step++)
        {
            var hz = 1000 + step * 0.05 * Config.BinHz;
            foreach (var frame in Analyse(Signals.Sine(Rate, 0.6, hz, -20)))
            {
                var tone = Assert.Single(frame.Tones);
                worstBins = Math.Max(worstBins, Math.Abs(tone.FrequencyHz - hz) / Config.BinHz);
                worstLevel = Math.Max(worstLevel, Math.Abs(tone.LevelDb + 20));
            }
        }

        output.WriteLine($"worst error over all sub-bin offsets: {worstBins:0.0000} bins, {worstLevel:0.0000} dB");
        Assert.True(worstBins < 0.02, $"{worstBins} bins");
        Assert.True(worstLevel < 0.05, $"{worstLevel} dB");
    }

    [Theory]
    [InlineData(WindowKind.Hamming)]
    [InlineData(WindowKind.Blackman)]
    [InlineData(WindowKind.BlackmanHarris)]
    [InlineData(WindowKind.FlatTop)]
    public void Other_windows_give_the_same_tone(WindowKind window)
    {
        foreach (var offset in new[] { 0, 0.3, 0.5, 0.8 })
        {
            var hz = 1000 + offset * Config.BinHz;
            foreach (var frame in Analyse(Signals.Sine(Rate, 0.6, hz, -20), Config with { Window = window }))
            {
                // The flat-top peak is too flat to interpolate well; the others are far better than this.
                Assert.Equal(hz, frame.Tones[0].FrequencyHz, (window == WindowKind.FlatTop ? 0.15 : 0.06) * Config.BinHz);
                Assert.Equal(-20, frame.Tones[0].LevelDb, 0.1f);
            }
        }
    }

    [Fact]
    public void A_weak_tone_next_to_a_strong_one_is_found()
    {
        var signal = Signals.MultiTone(Rate, 2, new ToneSpec(1000, -6), new ToneSpec(1200, -70));
        foreach (var frame in Analyse(signal))
        {
            Assert.Equal(2, frame.Tones.Length);
            Assert.Equal(-6, Near(frame, 1000, 0.1)!.Value.LevelDb, 0.02f);
            Assert.Equal(-70, Near(frame, 1200, 0.1)!.Value.LevelDb, 0.1f);
        }
    }

    [Theory]
    [InlineData(250, 104.47)]
    [InlineData(1000, 162.2)]
    [InlineData(4000, 685.4)]
    [InlineData(12000, 2953.4)]
    public void Tone_to_noise_ratio_is_accurate(double hz, double bandwidth)
    {
        foreach (var expected in new[] { 0.0, 4, 8, 12 })
        {
            var frames = Analyse(ToneInNoise(hz * 1.0003, bandwidth, expected, 25, 31)).Skip(WarmUpFrames).ToList();
            var tones = frames.Select(f => Near(f, hz * 1.0003)).ToList();
            Assert.DoesNotContain(tones, t => t is null);
            var mean = tones.Average(t => t!.Value.ProminenceDb);
            output.WriteLine($"{hz} Hz: set {expected} dB, measured {mean:0.00} dB");
            Assert.Equal(expected, mean, 1.0);

            // "Prominent" per ECMA-418-1 flips at 13 dB for 250 Hz and at 8 dB from 1 kHz.
            var criterion = CriticalBand.ProminentToneToNoiseDb(hz);
            if (Math.Abs(expected - criterion) > 2) Assert.Equal(expected > criterion, mean > criterion);
        }
    }

    [Fact]
    public void Close_tones_are_combined_and_distant_ones_are_not()
    {
        // 150 Hz: proximity limit 23 Hz, critical band 100.8 Hz wide. Noise density -80 dBFS per Hz.
        const double noise = -80 + 20.04; // in the critical band
        var white = Signals.WhiteNoise(Rate, 25, -80 + 10 * 4.38021, 12);
        double MeanAt150(double otherHz)
        {
            var signal = Signals.Mix(Signals.MultiTone(Rate, 25, new ToneSpec(150, -45), new ToneSpec(otherHz, -46)), white);
            var frames = Analyse(signal).Skip(WarmUpFrames).ToList();
            Assert.All(frames, f => Assert.Equal(-46, Near(f, otherHz, 2)!.Value.LevelDb, 1.5f));
            return frames.Average(f => Near(f, 150, 2)!.Value.ProminenceDb);
        }

        var combined = 10 * Math.Log10(Math.Pow(10, -4.5) + Math.Pow(10, -4.6));
        Assert.Equal(combined - noise, MeanAt150(165), 0.7); // 15 Hz apart: one percept
        Assert.Equal(-45 - noise, MeanAt150(185), 0.7);      // 35 Hz apart: excluded from the noise, not added
    }

    [Fact]
    public void Mixture_of_tones_is_resolved()
    {
        ToneSpec[] tones = [new(63, -40), new(180, -45), new(440, -50), new(1250, -55), new(3150, -60), new(7300, -50), new(15800, -62)];
        var signal = Signals.Mix(Signals.MultiTone(Rate, 4, tones), Signals.PinkNoise(Rate, 4, -55, 4));
        foreach (var frame in Analyse(signal).Skip(WarmUpFrames))
            foreach (var tone in tones)
                Assert.Equal(tone.LevelDb, Near(frame, tone.Hz)!.Value.LevelDb, 1.5);
    }

    [Fact]
    public void All_harmonics_of_a_comb_are_present()
    {
        var signal = Signals.Mix(Signals.HarmonicComb(Rate, 6, 120, 10, -40), Signals.PinkNoise(Rate, 6, -55, 5));
        var frames = Analyse(signal, Config with { MaxTones = 20 }).Skip(WarmUpFrames).ToList();
        for (var h = 1; h <= 10; h++)
        {
            var found = frames.Select(f => Near(f, 120 * h, 1.5)).Where(t => t is not null).ToList();
            Assert.True(found.Count >= 0.97 * frames.Count, $"harmonic {h}: {found.Count} of {frames.Count}");
            Assert.Equal(-40 - 20 * Math.Log10(h), found.Average(t => t!.Value.LevelDb), 0.7);
        }

        Assert.All(Analyse(signal), f => Assert.True(f.Tones.Length <= 8));
        Assert.All(frames, f => Assert.Equal(f.Tones.OrderByDescending(t => t.ProminenceDb), f.Tones));
    }

    [Fact]
    public void A_faint_whine_is_found_although_the_level_does_not_show_it()
    {
        var noise = Signals.PinkNoise(Rate, 20, -45, 6);
        var whine = Signals.Mix(noise, Signals.Sine(Rate, 20, 14200, -77));
        var with = Analyse(whine);
        Assert.Equal(Analyse(noise).Average(f => f.RmsDb), with.Average(f => f.RmsDb), 0.005);
        var found = with.Skip(WarmUpFrames).Select(f => Near(f, 14200)).ToList();
        Assert.True(found.Count(t => t is not null) >= 0.98 * found.Count);
        Assert.Equal(-77, found.Where(t => t is not null).Average(t => t!.Value.LevelDb), 0.8);
    }

    [Fact]
    public void Onset_and_end_of_a_tone_create_no_false_neighbours()
    {
        var tone = new float[4 * Rate];
        Signals.Sine(Rate, 2, 3000, -25).CopyTo(tone, Rate + 1234);
        var frames = Analyse(Signals.Mix(tone, Signals.WhiteNoise(Rate, 4, -60, 5)));
        var start = 1 + 1234.0 / Rate;
        var half = Config.FftSize / 2.0 / Rate;
        foreach (var frame in frames)
        {
            Assert.True(frame.Tones.Length <= 1, $"{frame.Time}: {string.Join(", ", frame.Tones)}");
            if (frame.Time > start + half && frame.Time < start + 2 - half)
                Assert.Equal(-25, Near(frame, 3000, 0.1)!.Value.LevelDb, 0.05f); // full level in the first full window
            if (frame.Time < start - half || frame.Time > start + 2 + half) Assert.Empty(frame.Tones);
        }
    }

    [Fact]
    public void A_drifting_tone_is_followed_without_delay()
    {
        // 25 Hz per second at 1 kHz: a fan speeding up by 2.5 % per second.
        var signal = Signals.Mix(Signals.LinearSweep(Rate, 10, 1000, 1250, -45), Signals.PinkNoise(Rate, 10, -50, 2));
        foreach (var frame in Analyse(signal))
        {
            Assert.Equal(1000 + 25 * frame.Time, frame.Tones[0].FrequencyHz, 1.0);
            Assert.Equal(-45, frame.Tones[0].LevelDb, 1.2f);
        }
    }

    [Fact]
    public void A_logarithmic_sweep_gives_a_monotonic_frequency_track()
    {
        const double seconds = 150; // up to 920 Hz per second; faster sweeps smear too much to count as a tone
        var signal = Signals.Mix(Signals.LogSweep(Rate, seconds, 20, 20000, -20), Signals.WhiteNoise(Rate, seconds, -70, 2));
        var previous = 0f;
        var missing = 0;
        var frames = Analyse(signal).Where(f => f.Time > 5).ToList(); // above 30 Hz
        foreach (var frame in frames)
        {
            var expected = 20 * Math.Pow(1000, frame.Time / seconds);
            if (frame.Tones.Length == 0)
            {
                missing++;
                continue;
            }

            Assert.Equal(expected, frame.Tones[0].FrequencyHz, Math.Max(1, 0.006 * expected));
            Assert.True(frame.Tones[0].FrequencyHz > previous);
            previous = frame.Tones[0].FrequencyHz;
        }

        Assert.True(missing == 0, $"{missing} of {frames.Count}");
    }

    [Fact]
    public void Broad_resonances_are_not_tones()
    {
        var signal = Signals.Mix(Signals.GatedResonance(Rate, 20, 7500, 8, 144, 0.5, -45, 4), Signals.PinkNoise(Rate, 20, -50, 5));
        var frames = Analyse(signal);
        Assert.InRange(frames.Count(f => f.Tones.Length > 0), 0, 0.05 * frames.Count);
    }

    [Fact]
    public void Detection_limits_are_as_documented()
    {
        // Lowest tone-to-noise ratio at which a steady tone is reported in at least 95 % of all frames.
        (double Hz, double Limit)[] documented = [(250, -4), (1000, -6), (4000, -12), (12000, -20)];
        output.WriteLine("tone      -22   -20   -18   -16   -14   -12   -10    -8    -6    -4    -2     0   limit (95 %)");
        Parallel.ForEach(documented, item =>
        {
            var bandwidth = TestTones.First(t => t.Hz == item.Hz).Bandwidth;
            var line = $"{item.Hz,5} Hz";
            var limit = double.PositiveInfinity;
            for (var ratio = -22.0; ratio <= 0; ratio += 2)
            {
                var frames = Analyse(ToneInNoise(item.Hz, bandwidth, ratio, 30, 50 + (int)ratio)).Skip(WarmUpFrames).ToList();
                var share = frames.Count(f => Near(f, item.Hz) is not null) / (double)frames.Count;
                line += $"{share * 100,6:0}";
                if (share < 0.95) limit = double.PositiveInfinity;
                else if (double.IsPositiveInfinity(limit)) limit = ratio;
            }

            lock (output) output.WriteLine($"{line}   {limit} dB");
            Assert.True(limit <= item.Limit, $"{item.Hz} Hz: {limit} dB");
        });
    }
}

/// <summary>Noise without tones must not produce tone tracks. One class per signal so that they run in parallel.</summary>
public abstract class FalseAlarmTests(ITestOutputHelper output)
{
    /// <summary>
    /// Counts runs a tone tracker would report: the same frequency (within 1.5 bins or 0.5 %) in at least 8 frames with
    /// gaps of at most 3 (research section 6).
    /// </summary>
    protected void Check(string name, float[] noise, int rate)
    {
        var config = AnalysisConfig.ForSampleRate(rate);
        var frames = FeatureCollector.Analyse(config, noise).Frames;
        var active = new List<(double Hz, int Last, int Hits)>();
        var tracks = 0;
        for (var n = 0; n < frames.Count; n++)
        {
            foreach (var tone in frames[n].Tones)
            {
                var tolerance = Math.Max(1.5 * config.BinHz, 0.005 * tone.FrequencyHz);
                var match = active.FindIndex(a => Math.Abs(a.Hz - tone.FrequencyHz) <= tolerance && a.Last < n);
                var hits = match >= 0 ? active[match].Hits + 1 : 1;
                if (match >= 0) active.RemoveAt(match);
                active.Add((tone.FrequencyHz, n, hits));
                if (hits == 8) tracks++;
            }

            active.RemoveAll(a => n - a.Last > 3);
        }

        var falseFrames = frames.Count(f => f.Tones.Length > 0);
        output.WriteLine($"{name}: {noise.Length / (double)rate:0} s, {falseFrames} of {frames.Count} frames with a " +
            $"false peak ({100.0 * falseFrames / frames.Count:0.00} %), {tracks} tracks");
        Assert.True(tracks <= 1, $"{tracks} false tracks");
        Assert.True(falseFrames < 0.005 * frames.Count, $"{falseFrames} of {frames.Count}");
    }
}

public sealed class WhiteNoiseFalseAlarmTests(ITestOutputHelper output) : FalseAlarmTests(output)
{
    [Fact]
    public void Ten_minutes_of_white_noise_contain_no_tone_track() =>
        Check("white", Signals.WhiteNoise(48000, 600, -40, 77), 48000);
}

public sealed class PinkNoiseFalseAlarmTests(ITestOutputHelper output) : FalseAlarmTests(output)
{
    [Fact]
    public void Ten_minutes_of_pink_noise_contain_no_tone_track() =>
        Check("pink", Signals.PinkNoise(48000, 600, -40, 78), 48000);
}

public sealed class BrownNoiseFalseAlarmTests(ITestOutputHelper output) : FalseAlarmTests(output)
{
    [Fact]
    public void Five_minutes_of_steep_noise_at_96_kHz_contain_no_tone_track() => Check("brown, 96 kHz",
        Signals.ShapedNoise(96000, 300, -40, 79, hz => hz < 10 ? 0 : 1 / (hz * hz)), 96000);
}
