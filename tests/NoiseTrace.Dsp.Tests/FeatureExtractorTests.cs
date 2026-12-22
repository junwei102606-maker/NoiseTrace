using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Dsp.Tests;

public class FeatureExtractorTests
{
    private const int Rate = 48000;
    private static readonly AnalysisConfig Config = AnalysisConfig.ForSampleRate(Rate);

    private static FeatureCollector Analyse(float[] signal, AnalysisConfig? config = null, double start = 0) =>
        FeatureCollector.Analyse(config ?? Config, signal, start);

    private static float PowerMean(IEnumerable<float> db) => Db.FromPower(db.Average(v => Db.ToPower(v)));

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    [InlineData(192000)]
    public void Every_sample_rate_gives_the_same_readings(int rate)
    {
        var config = AnalysisConfig.ForSampleRate(rate);
        var collector = Analyse(Signals.Mix(Signals.Sine(rate, 3, 1234.5, -20), Signals.WhiteNoise(rate, 3, -70, 1)), config);
        Assert.Equal((3 * rate - config.FftSize) / config.HopSize + 1, collector.Frames.Count);
        foreach (var f in collector.Frames)
        {
            Assert.Equal(-20, f.RmsDb, 0.02f);
            Assert.Equal(-20, f.PeakDb, 0.3f);
            Assert.Equal(-1.5, f.Kurtosis, 0.01f);
            Assert.Equal(0, f.ClipFraction);
            Assert.Equal(config.Bands.Count, f.BandDb.Length);
            var tone = f.Tones[0];
            Assert.Equal(1234.5, tone.FrequencyHz, 0.02 * config.BinHz);
            Assert.Equal(-20, tone.LevelDb, 0.02f);
            Assert.True(tone.ProminenceDb > 30);
            Assert.True(f.Flatness < 0.01);
            Assert.False(f.Discontinuity);

            // White noise of -70 dBFS over N / 2 bins, times the noise bandwidth of a Hann window (1.5 bins).
            Assert.Equal(-70 - 10 * Math.Log10(config.FftSize / 2 / 1.5), f.NoiseFloorDb, 0.4);
        }
    }

    [Fact]
    public void Frame_times_are_window_centres_on_the_block_clock()
    {
        var collector = new FeatureCollector(Config);
        var extractor = new FeatureExtractor(Config, collector);
        var signal = Signals.WhiteNoise(Rate, 4, -40, 1);

        // The device clock runs 200 ppm fast and the timestamps jitter by up to 2 ms.
        var random = new NoiseRandom(3);
        for (var i = 0; i < signal.Length; i += 480)
        {
            var exact = 1000 + i / (double)Rate * 1.0002;
            extractor.Process(new AudioBlock(signal.AsMemory(i, 480), Rate, exact + 0.004 * (random.NextUniform() - 0.5), i));
        }

        for (var n = 0; n < collector.Frames.Count; n++)
        {
            var centre = (n * Config.HopSize + Config.FftSize / 2) / (double)Rate;
            Assert.Equal(1000 + centre * 1.0002, collector.Frames[n].Time, 0.0008);
        }
    }

    [Fact]
    public void Block_size_does_not_change_the_result()
    {
        var signal = Signals.Mix(
            Signals.HarmonicComb(Rate, 2, 120, 8, -40),
            Signals.PinkNoise(Rate, 2, -50, 3),
            Signals.Bursts(Rate, 2, [0.6, 1.1], 0.002, -20, 4));
        var reference = Analyse(signal, start: 5);
        foreach (var size in new[] { 1, 7, 480, 4801, 20000 })
        {
            var collector = new FeatureCollector(Config);
            var extractor = new FeatureExtractor(Config, collector);
            for (var i = 0; i < signal.Length; i += size)
                extractor.Process(signal.AsSpan(i, Math.Min(size, signal.Length - i)), 5 + i / (double)Rate);

            Assert.Equal(reference.Frames.Count, collector.Frames.Count);
            for (var n = 0; n < reference.Frames.Count; n++)
            {
                var a = reference.Frames[n];
                var b = collector.Frames[n];
                Assert.Equal(a.Time, b.Time, 1e-6);
                Assert.Equal(a.RmsDb, b.RmsDb);
                Assert.Equal(a.PeakDb, b.PeakDb);
                Assert.Equal(a.NoiseFloorDb, b.NoiseFloorDb);
                Assert.Equal(a.CentroidHz, b.CentroidHz);
                Assert.Equal(a.Flatness, b.Flatness);
                Assert.Equal(a.FluxDb, b.FluxDb);
                Assert.Equal(a.Kurtosis, b.Kurtosis);
                Assert.Equal(a.BandDb, b.BandDb);
                Assert.Equal(a.Tones, b.Tones);
            }

            Assert.Equal(reference.ToSpectrogram().Data, collector.ToSpectrogram().Data);
            Assert.Equal(reference.ToEnvelope().Broadband, collector.ToEnvelope().Broadband);
            Assert.Equal(reference.ToEnvelope().HighBand, collector.ToEnvelope().HighBand);
        }
    }

    /// <summary>Recordings of a phone whose microphone was taken away, and damaged files: a gap that fills whole blocks.</summary>
    [Theory]
    [InlineData(4800)]
    [InlineData(12000)]
    [InlineData(200000)]
    public void A_gap_keeps_its_length_however_the_sound_is_cut_into_blocks(int block)
    {
        var sound = Signals.Mix(Signals.Sine(Rate, 6, 1000, -30), Signals.PinkNoise(Rate, 6, -60, 3));
        sound.AsSpan(2 * Rate, Rate).Fill(float.NaN);
        var collector = new FeatureCollector(AnalysisConfig.ForSampleRate(Rate));
        var extractor = new FeatureExtractor(AnalysisConfig.ForSampleRate(Rate), collector);
        for (var i = 0; i < sound.Length; i += block) extractor.Process(sound.AsSpan(i, Math.Min(block, sound.Length - i)), i / (double)Rate);
        var frames = collector.Frames;
        Assert.Single(frames, f => f.Discontinuity);
        var step = frames.Zip(frames.Skip(1), (a, b) => b.Time - a.Time).Max();
        Assert.InRange(step, 1.2, 1.5); // the gap and the window that has to fill again
        Assert.Equal(6 - 0.17, frames[^1].Time, 0.1);
        Assert.All(frames, f => Assert.InRange(f.RmsDb, -31, -29));
    }

    [Fact]
    public void Silence_gives_floors_and_no_NaN()
    {
        var collector = Analyse(new float[2 * Rate]);
        foreach (var f in collector.Frames)
        {
            Assert.Equal(Db.Floor, f.RmsDb);
            Assert.Equal(Db.Floor, f.PeakDb);
            Assert.Equal(Db.Floor, f.NoiseFloorDb);
            Assert.All(f.BandDb, v => Assert.Equal(Db.Floor, v));
            Assert.Empty(f.Tones);
            Assert.Equal(0, f.CentroidHz);
            Assert.Equal(0, f.Flatness);
            Assert.Equal(0, f.FluxDb);
            Assert.Equal(0, f.Kurtosis);
        }

        Assert.All(collector.ToSpectrogram().Data, v => Assert.Equal(0, v));
        Assert.All(collector.ToEnvelope().Broadband, v => Assert.Equal(0, v));
    }

    [Fact]
    public void Discontinuity_restarts_the_window_and_marks_the_next_frame()
    {
        // A phase jump inside a window would spread the sine over the whole spectrum.
        foreach (var useFlag in new[] { true, false })
        {
            var collector = new FeatureCollector(Config);
            var extractor = new FeatureExtractor(Config, collector);
            var first = Signals.Sine(Rate, 1, 1000, -10);
            var second = Signals.Sine(Rate, 1, 1000, -10, 2.5);
            extractor.Process(first, 10, AudioBlockFlags.Discontinuity); // nothing came before: not a loss
            var before = collector.Frames.Count;
            if (useFlag) extractor.Process(second, 11.5, AudioBlockFlags.Discontinuity);
            else extractor.Process(Signals.Mix([float.NaN, float.NaN, .. second]), 11.5 - 2.0 / Rate);

            var frames = collector.Frames;
            Assert.Equal(2 * before, frames.Count);
            Assert.Equal(11.5 + Config.FftSize / 2.0 / Rate, frames[before].Time, 1e-9);
            for (var i = 0; i < frames.Count; i++)
            {
                Assert.Equal(i == before, frames[i].Discontinuity);
                Assert.Equal(-10, frames[i].Tones[0].LevelDb, 0.02f);
                Assert.True(frames[i].BandDb[^1] < -100);
                Assert.True(frames[i].FluxDb < 1);
            }

            // The envelope keeps its time grid; the lost stretch is NaN, not zero.
            var envelope = collector.ToEnvelope();
            for (var i = 0; i < envelope.Count; i++)
            {
                var time = envelope.StartTime + i / envelope.Rate;
                if (time is > 11.004 and < 11.5) Assert.True(float.IsNaN(envelope.Broadband[i]));
                else if (time is < 10.99 or > 11.51) Assert.Equal(0.2236, envelope.Broadband[i], 0.001f);
            }
        }
    }

    [Fact]
    public void Reset_behaves_like_a_new_extractor()
    {
        var collector = new FeatureCollector(Config);
        var extractor = new FeatureExtractor(Config, collector);
        var signal = Signals.Mix(Signals.Sine(Rate, 1, 440, -30), Signals.PinkNoise(Rate, 1, -50, 2));
        extractor.Process(signal, 0);
        var count = collector.Frames.Count;
        extractor.Reset();
        extractor.Process(signal, 100);
        Assert.Equal(2 * count, collector.Frames.Count);
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(collector.Frames[i].Tones, collector.Frames[count + i].Tones);
            Assert.Equal(collector.Frames[i].BandDb, collector.Frames[count + i].BandDb);
            Assert.False(collector.Frames[count + i].Discontinuity);
        }
    }

    [Fact]
    public void Wrong_sample_rate_and_invalid_configurations_are_rejected()
    {
        var sink = new FeatureCollector(Config);
        var extractor = new FeatureExtractor(Config, sink);
        Assert.Throws<ArgumentException>(() => extractor.Process(new AudioBlock(new float[10], 44100, 0, 0)));
        Assert.Throws<ArgumentException>(() => new FeatureExtractor(Config with { HopSize = 0 }, sink));
        Assert.Throws<ArgumentException>(() => new FeatureExtractor(Config with { FftSize = 5000 }, sink));
        Assert.Throws<ArgumentException>(() => new FeatureExtractor(Config with { SpectrogramMinHz = 0 }, sink));
    }

    [Theory]
    [InlineData(48000)]
    [InlineData(96000)]
    public void Pink_noise_is_flat_in_third_octave_bands(int rate)
    {
        var config = AnalysisConfig.ForSampleRate(rate);
        var frames = Analyse(Signals.PinkNoise(rate, 150, -30, 21), config).Frames;

        // Expected: total power spread evenly over ln(f) from 10 Hz to Nyquist; a band covers ln(10) / 10.
        var expected = -30 + 10 * Math.Log10(Math.Log(10) / 10 / Math.Log(rate / 2.0 / 10));
        for (var b = 0; b < config.Bands.Count; b++)
        {
            var band = config.Bands[b];
            if (band.HighHz >= rate / 2.0) continue;
            var level = PowerMean(frames.Select(f => f.BandDb[b]));
            var correction = -10 * Math.Log10(1 + Math.Pow(DcBlocker.DefaultCornerHz / band.CenterHz, 2));
            Assert.True(Math.Abs(level - expected - correction) < 0.5, $"{band.Label}: {level} instead of {expected}");
        }
    }

    [Theory]
    [InlineData(250)]
    [InlineData(1000)]
    [InlineData(10000)]
    public void Sine_reads_its_own_level_in_its_band_only(double hz)
    {
        var frame = Analyse(Signals.Sine(Rate, 1, hz, -20)).Frames[3];
        for (var b = 0; b < Config.Bands.Count; b++)
        {
            if (Config.Bands[b].Contains(hz)) Assert.Equal(-20, frame.BandDb[b], 0.02f);
            else Assert.True(frame.BandDb[b] < -50);
        }
    }

    [Fact]
    public void Sine_on_a_band_edge_is_shared_by_both_bands()
    {
        var edge = 1000 * Math.Pow(10, 0.05); // 1122 Hz
        var frame = Analyse(Signals.Sine(Rate, 1, edge, -20)).Frames[3];
        var lower = Config.Bands.ToList().FindIndex(b => Math.Abs(b.HighHz - edge) < 0.01);
        Assert.Equal(-23, frame.BandDb[lower], 0.6f);
        Assert.Equal(-23, frame.BandDb[lower + 1], 0.6f);
        Assert.Equal(-20, 10 * Math.Log10(Db.ToPower(frame.BandDb[lower]) + Db.ToPower(frame.BandDb[lower + 1])), 0.01);
    }

    [Fact]
    public void Noise_descriptors_have_their_documented_values()
    {
        var white = Analyse(Signals.WhiteNoise(Rate, 10, -40, 5)).Frames;
        Assert.Equal(12000, white.Average(f => f.CentroidHz), 100.0);
        Assert.InRange(white.Average(f => f.Flatness), 0.85, 1.0);
        Assert.Equal(0, white.Average(f => f.Kurtosis), 0.05);
        Assert.InRange(white.Skip(1).Max(f => f.FluxDb), 0, 1.2);

        var pink = Analyse(Signals.PinkNoise(Rate, 10, -40, 5)).Frames;
        // Mean frequency of a 1/f spectrum from 20 Hz to Nyquist: (f2 - f1) / ln(f2 / f1).
        Assert.Equal((24000 - 20) / Math.Log(24000 / 20.0), pink.Average(f => f.CentroidHz), 250.0);
        Assert.InRange(pink.Average(f => f.Flatness), 0.4, 0.65);
    }

    [Fact]
    public void Broadband_step_shows_in_all_bands_without_creating_tones()
    {
        var signal = Signals.WithGain(Signals.PinkNoise(Rate, 60, -50, 8), Rate, t => t < 30 ? 0 : 6);
        var frames = Analyse(signal).Frames;
        for (var b = 0; b < Config.Bands.Count; b++)
        {
            var before = PowerMean(frames.Where(f => f.Time < 29.5).Select(f => f.BandDb[b]));
            var after = PowerMean(frames.Where(f => f.Time > 30.5).Select(f => f.BandDb[b]));
            Assert.Equal(6, after - before, b < 6 ? 2 : 0.6); // the lowest bands hold only a few bins
        }

        Assert.InRange(frames.Where(f => f.Time is > 29 and < 31).Sum(f => f.Tones.Length), 0, 3);
    }

    [Fact]
    public void Periodic_clicks_show_in_the_envelope_and_in_the_kurtosis()
    {
        var signal = Signals.Mix(
            Signals.Bursts(Rate, 10, Signals.PeriodicTimes(10, 8, 0.05), 0.002, -20, 5),
            Signals.PinkNoise(Rate, 10, -50, 6));
        var collector = Analyse(signal);
        // Kurtosis describes one hop (85 ms), and 8 clicks per second fall into 68 % of the hops.
        var withClick = collector.Frames.Count(f => f.Kurtosis > 5) / (double)collector.Frames.Count;
        Assert.Equal(8 * Config.HopSize / (double)Rate, withClick, 0.05);
        Assert.True(Analyse(Signals.PinkNoise(Rate, 10, -50, 6)).Frames.All(f => f.Kurtosis < 1));

        var envelope = collector.ToEnvelope();
        Assert.Equal(250, envelope.Rate);
        Assert.Equal(10 * 250 - 1, envelope.Count); // the first block settles the high-pass and is left out
        Assert.Equal(1.5 / 250, envelope.StartTime, 1e-9);
        foreach (var values in new[] { envelope.Broadband, envelope.HighBand })
        {
            // Strength of a periodicity: magnitude of one Fourier component relative to the mean.
            double At(double hz)
            {
                double re = 0, im = 0, mean = 0;
                for (var i = 0; i < values.Length; i++)
                {
                    var (sin, cos) = Math.SinCos(2 * Math.PI * hz * i / 250);
                    re += values[i] * cos;
                    im += values[i] * sin;
                    mean += values[i];
                }

                return Math.Sqrt(re * re + im * im) / mean;
            }

            Assert.True(At(8) > 0.25, $"{At(8)}");
            Assert.True(At(16) > 0.25);
            Assert.True(At(11.3) < 0.1);
        }
    }

    [Fact]
    public void Envelope_is_the_RMS_of_consecutive_blocks_and_the_high_band_rejects_low_tones()
    {
        foreach (var rate in new[] { 44100, 48000 })
        {
            var config = AnalysisConfig.ForSampleRate(rate);
            var low = Analyse(Signals.Sine(rate, 4, 250, -20), config).ToEnvelope();
            Assert.Equal(0.1 / Math.Sqrt(2), Math.Sqrt(low.Broadband.Average(v => (double)v * v)), 0.0002);
            Assert.True(low.HighBand.Max() < 1e-4); // 72 dB below: fourth order at three octaves
            var high = Analyse(Signals.Sine(rate, 4, 8000, -20), config).ToEnvelope();
            Assert.Equal(0.1 / Math.Sqrt(2), high.HighBand.Average(), 0.0005);
            Assert.Equal(4 * 250 - 1, high.Count); // the rate is exact even where 250 Hz does not divide the sample rate
            Assert.DoesNotContain(high.Broadband, float.IsNaN);
        }
    }

    [Fact]
    public void Bursts_raise_the_flux_at_their_time()
    {
        var signal = Signals.Mix(
            Signals.Bursts(Rate, 6, [2.0, 4.0], 0.01, -20, 5),
            Signals.PinkNoise(Rate, 6, -55, 6));
        var frames = Analyse(signal).Frames;
        foreach (var time in new[] { 2.0, 4.0 })
            Assert.True(frames.Where(f => Math.Abs(f.Time - time) < 0.2).Max(f => f.FluxDb) > 5);
        Assert.True(frames.Where(f => Math.Abs(f.Time - 2) > 0.35 && Math.Abs(f.Time - 4) > 0.35).Max(f => f.FluxDb) < 1.5);

        // Level statistics belong to the hop around the frame time.
        var loudest = frames.MaxBy(f => f.PeakDb)!;
        Assert.True(Math.Min(Math.Abs(loudest.Time - 2), Math.Abs(loudest.Time - 4)) < 0.06);
    }

    [Fact]
    public void Clip_fraction_is_the_share_of_samples_at_the_limit()
    {
        var signal = Effects.HardClip(Signals.Sine(Rate, 2, 997, 6));
        // |sin| >= 0.98855 / 1.99526: share 1 - 2/pi asin(0.49545).
        var expected = 1 - 2 / Math.PI * Math.Asin(0.98855309 / Db.ToAmplitude(6));
        foreach (var f in Analyse(signal).Frames)
        {
            Assert.Equal(expected, f.ClipFraction, 0.002);
            Assert.Equal(0, f.PeakDb, 0.001f);
        }
    }

    [Fact]
    public void Offset_is_removed_before_analysis()
    {
        var signal = Signals.Sine(Rate, 2, 1000, -40);
        for (var i = 0; i < signal.Length; i++) signal[i] += 0.1f;
        foreach (var f in Analyse(signal).Frames)
        {
            Assert.Equal(-40, f.RmsDb, 0.01f);
            Assert.True(f.BandDb[0] < -100);
            Assert.Equal(-1.5, f.Kurtosis, 0.01f);
            Assert.Equal(-19.17, f.PeakDb, 0.02f); // the sample peak is the raw one
        }
    }

    [Fact]
    public void Spectrogram_shows_a_tone_in_its_row()
    {
        var collector = Analyse(Signals.Mix(Signals.Sine(Rate, 2, 3000, -30), Signals.WhiteNoise(Rate, 2, -60, 3)));
        var spectrogram = collector.ToSpectrogram();
        Assert.Equal(collector.Frames.Count, spectrogram.Columns);
        Assert.Equal(spectrogram.Columns * 256, spectrogram.Data.Length);
        for (var c = 0; c < spectrogram.Columns; c++)
        {
            var column = spectrogram.Data.AsSpan(c * 256, 256).ToArray();
            var row = Array.IndexOf(column, column.Max());
            Assert.Equal(spectrogram.HzToRow(3000), row, 0.7);
            Assert.Equal(-30, spectrogram.ByteToDb(column[row]), 0.6f);
        }
    }

    [Fact]
    public void Only_the_emitted_frames_are_allocated()
    {
        var extractor = new FeatureExtractor(Config, new CountingSink());
        var signal = Signals.Mix(Signals.Sine(Rate, 2, 1000, -30), Signals.PinkNoise(Rate, 2, -50, 1));
        extractor.Process(signal, 0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        extractor.Process(signal, 2);
        var perSecond = (GC.GetAllocatedBytesForCurrentThread() - before) / 2.0;
        Assert.True(perSecond < 10_000, $"{perSecond} bytes per second");
    }

    private sealed class CountingSink : IFeatureSink
    {
        public void OnFrame(FeatureFrame frame, ReadOnlySpan<float> spectrogramDb) { }

        public void OnEnvelope(double time, float broadband, float highBand) { }
    }
}
