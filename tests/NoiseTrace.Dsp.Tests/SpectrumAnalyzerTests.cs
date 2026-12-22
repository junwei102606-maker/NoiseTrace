using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Dsp.Tests;

public class SpectrumAnalyzerTests
{
    private const int Rate = 48000;

    private static void Feed(SpectrumAnalyzer analyzer, ReadOnlySpan<float> signal, int rate = Rate, int block = 480,
        double start = 100)
    {
        for (var i = 0; i < signal.Length; i += block)
            analyzer.Process(signal.Slice(i, Math.Min(block, signal.Length - i)), rate, start + i / (double)rate);
    }

    private static SpectrumFrame Latest(SpectrumAnalyzer analyzer, SpectrumFrame? peak = null)
    {
        long version = 0;
        var frame = new SpectrumFrame();
        Assert.True(analyzer.TryGetLatest(ref version, frame, peak));
        return frame;
    }

    [Theory]
    [InlineData(44100, 1024)]
    [InlineData(48000, 4096)]
    [InlineData(96000, 16384)]
    [InlineData(192000, 65536)]
    public void Sine_reads_its_level_at_its_frequency(int rate, int size)
    {
        var analyzer = new SpectrumAnalyzer(new SpectrumAnalyzerOptions { FftSize = size, Window = WindowKind.FlatTop });
        Feed(analyzer, Signals.Sine(rate, 1.0, 3000, -20), rate);
        var frame = Latest(analyzer);
        Assert.Equal(size / 2 + 1, frame.MagnitudeDb.Length);
        Assert.Equal(rate, frame.SampleRate);
        Assert.Equal(size, frame.FftSize);
        var peak = Array.IndexOf(frame.MagnitudeDb, frame.MagnitudeDb.Max());
        Assert.Equal(3000, peak * frame.BinHz, frame.BinHz * 0.51);
        Assert.Equal(-20, frame.MagnitudeDb[peak], 0.02f); // flat-top scalloping is 0.01 dB
    }

    [Fact]
    public void Publishes_at_the_requested_rate_with_window_centre_times()
    {
        var analyzer = new SpectrumAnalyzer(new SpectrumAnalyzerOptions { FftSize = 4096, UpdatesPerSecond = 25 });
        var times = new List<double>();
        analyzer.SpectrumReady += (live, _) => times.Add(live.Time);
        Feed(analyzer, Signals.WhiteNoise(Rate, 10, -30, 1), block: 441);

        // First window: samples 0..4095, centre 2048 samples after the start. Then one spectrum every 40 ms.
        Assert.Equal(100 + 2048.0 / Rate, times[0], 1e-9);
        for (var i = 1; i < times.Count; i++) Assert.Equal(0.04, times[i] - times[i - 1], 1e-9);
        Assert.Equal((10 * Rate - 4096) / 1920 + 1, times.Count);
    }

    [Fact]
    public void Short_sounds_between_updates_are_not_missed()
    {
        // 1024-point windows at 5 updates per second would skip 89 % of the audio if only one transform were taken.
        var signal = new float[Rate];
        for (var i = 0; i < 48; i++) signal[24000 + i] = 0.5f * MathF.Sin(2 * MathF.PI * 6000 * i / Rate);
        var analyzer = new SpectrumAnalyzer(new SpectrumAnalyzerOptions
        {
            FftSize = 1024, UpdatesPerSecond = 5, AveragingSeconds = 0,
        });
        var loudest = float.NegativeInfinity;
        analyzer.SpectrumReady += (live, _) => loudest = MathF.Max(loudest, live.MagnitudeDb[128]);
        Feed(analyzer, signal);
        Assert.True(loudest > -60, $"{loudest}");
    }

    [Fact]
    public void Averaging_follows_its_time_constant()
    {
        const double tau = 0.5;
        var analyzer = new SpectrumAnalyzer(new SpectrumAnalyzerOptions
        {
            FftSize = 1024, UpdatesPerSecond = 100, AveragingSeconds = tau,
        });
        var signal = Signals.Sine(Rate, 4, 6000, -10);
        signal.AsSpan(2 * Rate).Clear();
        var levels = new List<(double Time, float Level)>();
        analyzer.SpectrumReady += (live, _) => levels.Add((live.Time, live.MagnitudeDb[128]));
        Feed(analyzer, signal, start: 0);

        // After the tone stops power decays as exp(-t / tau): 4.343 dB per time constant.
        var a = levels.First(l => l.Time >= 2.2);
        var b = levels.First(l => l.Time >= 3.2);
        Assert.Equal(-10, levels.Last(l => l.Time < 1.9).Level, 0.05f);
        Assert.Equal(-4.343 * (b.Time - a.Time) / tau, b.Level - a.Level, 0.05);
    }

    [Fact]
    public void Peak_hold_holds_then_decays_to_the_live_level()
    {
        var analyzer = new SpectrumAnalyzer(new SpectrumAnalyzerOptions
        {
            FftSize = 1024, UpdatesPerSecond = 50, AveragingSeconds = 0, PeakHoldSeconds = 1, PeakDecayDbPerSecond = 20,
        });
        var signal = Signals.Sine(Rate, 6, 6000, -50);
        var loud = Signals.Sine(Rate, 1, 6000, -10);
        loud.CopyTo(signal, 0);
        var trace = new List<(double Time, float Peak)>();
        analyzer.SpectrumReady += (_, peak) => trace.Add((peak.Time, peak.MagnitudeDb[128]));
        Feed(analyzer, signal, start: 0);

        Assert.Equal(-10, trace.Last(p => p.Time < 1.9).Peak, 0.05f);
        Assert.Equal(-20, trace.First(p => p.Time >= 2.5).Peak, 1.0f); // half a second of decay after the hold
        Assert.Equal(-50, trace[^1].Peak, 0.1f);
    }

    [Fact]
    public void Snapshot_reports_only_newer_data_and_reuses_buffers()
    {
        var analyzer = new SpectrumAnalyzer();
        long version = 0;
        var frame = new SpectrumFrame();
        var peak = new SpectrumFrame();
        Assert.False(analyzer.TryGetLatest(ref version, frame, peak));
        Assert.False(analyzer.HasSpectrum);

        var noise = Signals.WhiteNoise(Rate, 0.5, -30, 2);
        Feed(analyzer, noise);
        Assert.True(analyzer.TryGetLatest(ref version, frame, peak));
        Assert.False(analyzer.TryGetLatest(ref version, frame, peak));
        var buffer = frame.MagnitudeDb;

        Feed(analyzer, noise, start: 100.5);
        Assert.True(analyzer.TryGetLatest(ref version, frame, peak));
        Assert.Same(buffer, frame.MagnitudeDb);
        for (var i = 0; i < buffer.Length; i++) Assert.True(peak.MagnitudeDb[i] >= frame.MagnitudeDb[i]);

        analyzer.Reset();
        Assert.False(analyzer.HasSpectrum);
        Assert.NotEqual(version, analyzer.Version);
        Assert.False(analyzer.TryGetLatest(ref version, frame, peak));
        Feed(analyzer, noise, start: 5); // an earlier clock is fine after a reset
        Assert.True(analyzer.TryGetLatest(ref version, frame, peak));
        Assert.InRange(frame.Time, 5, 5.5);
    }

    [Fact]
    public void Options_can_change_while_running_and_times_never_go_back()
    {
        var analyzer = new SpectrumAnalyzer(new SpectrumAnalyzerOptions { FftSize = 1024 });
        var frames = new List<(double Time, int Size)>();
        analyzer.SpectrumReady += (live, _) => frames.Add((live.Time, live.FftSize));
        var sine = Signals.Sine(Rate, 2, 3000, -20);
        Feed(analyzer, sine, start: 0);
        analyzer.Options = analyzer.Options with { FftSize = 65536, Window = WindowKind.BlackmanHarris };
        Feed(analyzer, sine, start: 2);
        var firstLarge = frames.First(f => f.Size == 65536);
        Assert.True(firstLarge.Time < 2.1, $"{firstLarge.Time}"); // audio already received is reused
        for (var i = 1; i < frames.Count; i++) Assert.True(frames[i].Time > frames[i - 1].Time);
        Assert.Equal(-20, Latest(analyzer).MagnitudeDb.Max(), 0.9f);

        analyzer.Options = analyzer.Options with { FftSize = 2048, UpdatesPerSecond = 10 };
        Feed(analyzer, sine, start: 4);
        Assert.Equal(1025, Latest(analyzer).MagnitudeDb.Length);

        Feed(analyzer, Signals.Sine(44100, 1, 3000, -20), 44100, start: 6);
        Assert.Equal(44100, Latest(analyzer).SampleRate);
    }

    [Fact]
    public void Invalid_options_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpectrumAnalyzer(new() { FftSize = 1000 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpectrumAnalyzer(new() { FftSize = 512 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpectrumAnalyzer(new() { AveragingSeconds = double.NaN }));
        var analyzer = new SpectrumAnalyzer();
        Assert.Throws<ArgumentOutOfRangeException>(() => analyzer.Options = new() { UpdatesPerSecond = 0 });
        Assert.Equal(30, analyzer.Options.UpdatesPerSecond);
    }

    [Fact]
    public void Windows_do_not_span_a_discontinuity_or_unusable_samples()
    {
        // The same sine with a phase jump: a window across the jump would show broadband leakage.
        foreach (var useFlag in new[] { true, false })
        {
            var analyzer = new SpectrumAnalyzer(new() { FftSize = 4096, AveragingSeconds = 0 });
            var worst = float.NegativeInfinity;
            analyzer.SpectrumReady += (live, _) =>
            {
                for (var i = 600; i < live.MagnitudeDb.Length; i++) worst = MathF.Max(worst, live.MagnitudeDb[i]);
            };
            var first = Signals.Sine(Rate, 1, 3000, -6);
            var second = Signals.Sine(Rate, 1, 3000, -6, Math.PI * 0.9);
            if (useFlag)
            {
                analyzer.Process(first, Rate, 0);
                analyzer.Process(second, Rate, 1.5, AudioBlockFlags.Discontinuity);
            }
            else
            {
                analyzer.Process(Signals.Mix([.. first, float.NaN, .. second]), Rate, 0);
            }

            Assert.True(worst < -110, $"{worst}");
            Assert.True(analyzer.HasSpectrum);
        }
    }

    [Fact]
    public void Silence_reads_the_floor_without_NaN()
    {
        var analyzer = new SpectrumAnalyzer();
        Feed(analyzer, new float[Rate]);
        Assert.All(Latest(analyzer).MagnitudeDb, v => Assert.Equal(Db.Floor, v));
    }

    [Fact]
    public void Steady_state_does_not_allocate()
    {
        var analyzer = new SpectrumAnalyzer();
        var noise = Signals.WhiteNoise(Rate, 1, -30, 2);
        var frame = new SpectrumFrame();
        var peak = new SpectrumFrame();
        long version = 0;
        Feed(analyzer, noise);
        analyzer.TryGetLatest(ref version, frame, peak);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Feed(analyzer, noise, start: 101);
        analyzer.TryGetLatest(ref version, frame, peak);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public async Task Snapshots_are_consistent_under_concurrent_use()
    {
        // The producer publishes spectra of a sine whose level is constant; any torn copy would mix sizes or values.
        var analyzer = new SpectrumAnalyzer(new() { FftSize = 1024, UpdatesPerSecond = 200, AveragingSeconds = 0 });
        var sine = Signals.Sine(Rate, 1, 6000, -20);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var producer = Task.Run(() =>
        {
            for (var t = 0; !stop.IsCancellationRequested; t++) Feed(analyzer, sine, start: t);
        }, TestContext.Current.CancellationToken);
        var consumer = Task.Run(() =>
        {
            var frame = new SpectrumFrame();
            var peak = new SpectrumFrame();
            long version = 0;
            var reads = 0;
            for (var i = 0; !stop.IsCancellationRequested; i++)
            {
                if (i % 5000 == 4999)
                    analyzer.Options = analyzer.Options with { FftSize = analyzer.Options.FftSize == 1024 ? 2048 : 1024 };
                if (i % 7001 == 7000) analyzer.Reset();
                if (!analyzer.TryGetLatest(ref version, frame, peak)) continue;
                reads++;
                Assert.Equal(frame.FftSize / 2 + 1, frame.MagnitudeDb.Length);
                Assert.Equal(frame.FftSize / 2 + 1, peak.MagnitudeDb.Length);
                Assert.Equal(-20, frame.MagnitudeDb[frame.FftSize / 8], 0.05f);
            }

            return reads;
        }, TestContext.Current.CancellationToken);
        await producer;
        Assert.True(await consumer > 0);
    }
}
