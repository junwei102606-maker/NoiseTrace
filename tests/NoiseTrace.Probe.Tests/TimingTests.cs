using NoiseTrace.Core;

namespace NoiseTrace.Probe.Tests;

/// <summary>Clock estimators against simulated clocks with known offset, skew, drift and network delay.</summary>
public class TimingTests(ITestOutputHelper output)
{
    private static double Exponential(Random random, double mean) => -mean * Math.Log(1 - random.NextDouble());

    [Theory]
    [InlineData(1, 0.001, 0)]
    [InlineData(2, 0.005, 40e-6)]
    [InlineData(3, 0.020, -60e-6)]
    public void Offset_error_stays_within_the_reported_bound(int seed, double meanJitter, double skew)
    {
        var random = new Random(seed);
        var estimator = new ClockOffsetEstimator();
        double Phone(double pc) => 777.25 + pc * (1 + skew);

        double pc = 10, worst = 0, worstLate = 0;
        for (var i = 0; i < 600; i++)
        {
            var t1 = pc;
            var up = t1 + 0.001 + Exponential(random, meanJitter);
            var replied = up + 0.0005;
            var t4 = replied + 0.001 + Exponential(random, meanJitter);
            // Browser timers are coarse: 0.1 ms.
            estimator.AddSample(t1, Math.Round(Phone(up), 4), Math.Round(Phone(replied), 4), t4);
            pc += i < 10 ? 0.2 : 2.0;
            if (i < 10) continue;
            var error = Math.Abs(estimator.OffsetAt(pc) - (Phone(pc) - pc));
            worst = Math.Max(worst, error);
            if (i > 100) worstLate = Math.Max(worstLate, error);
            Assert.True(error <= estimator.BestDelay / 2 + 0.0015, $"exchange {i}: error {error * 1000:0.00} ms, bound {estimator.BestDelay * 500:0.00} ms");
        }
        output.WriteLine($"mean one-way jitter {meanJitter * 1000} ms, skew {skew * 1e6} ppm: worst error {worst * 1000:0.00} ms after the burst, " +
                         $"{worstLate * 1000:0.00} ms after 3 min; estimated skew {estimator.SkewPpm:0.0} ppm");
        Assert.True(worst < 0.5 * meanJitter + 0.002);
        Assert.Equal(skew * 1e6, estimator.SkewPpm, 10.0);
    }

    [Fact]
    public void A_clock_that_jumps_is_noticed()
    {
        var estimator = new ClockOffsetEstimator();
        for (var i = 0; i < 12; i++) estimator.AddSample(i, i + 100.001, i + 100.001, i + 0.002);
        Assert.Equal(100, estimator.OffsetAt(12), 0.001);
        for (var i = 12; i < 15; i++) estimator.AddSample(i, i + 90.001, i + 90.001, i + 0.002); // the phone slept for 10 s
        Assert.Equal(90, estimator.OffsetAt(15), 0.001);
        Assert.False(estimator.AddSample(20, 5, 4, 20.01));            // processing time cannot be negative
        Assert.False(estimator.AddSample(20, double.NaN, 4, 20.01));
    }

    /// <summary>
    /// Twelve minutes of audio from a phone whose sample clock and monotonic clock both run off, over a jittery link
    /// with bursts. The block time is compared with the true capture time of its first frame.
    /// </summary>
    [Theory]
    [InlineData(11, 50, 0, 0.004)]
    [InlineData(12, -80, 30, 0.004)]
    [InlineData(13, 150, -40, 0.015)]
    public async Task Block_timestamps_follow_the_true_capture_time(int seed, double drift, double skew, double jitter)
    {
        const int rate = 48000, chunk = 2048;
        const double offset = 98765.4, minutes = 12;
        var random = new Random(seed);
        var hub = new ProbeSourceHub();
        await using var source = new ProbeAudioSource(hub, MonotonicClock.Shared);
        double stamp = 0;
        var flags = 0;
        source.BlockAvailable += (in Core.Audio.AudioBlock b) =>
        {
            stamp = b.Timestamp;
            if (b.Flags.HasFlag(Core.Audio.AudioBlockFlags.Discontinuity)) flags++;
        };
        await source.StartAsync(TestContext.Current.CancellationToken);
        var processor = new ProbeStreamProcessor(hub);

        // skew: phone monotonic clock against the PC; drift: sample clock against the PC.
        double Phone(double pc) => offset + pc * (1 + skew * 1e-6);
        double Captured(long frame) => 100 + frame / (rate * (1 + drift * 1e-6));
        var silence = new float[chunk];
        double nextPing = 99, worstEarly = 0, worstLate = 0, previous = 0, sumLate = 0;
        long late = 0;
        var pings = 0;
        var frames = (long)(minutes * 60 * rate / chunk) * chunk;
        for (long first = 0; first < frames; first += chunk)
        {
            // Available on the phone when the last frame is captured, plus scheduling delay; now and then a 150 ms stall.
            var ready = Captured(first + chunk) + 0.0005 + Exponential(random, 0.002) + (random.Next(400) == 0 ? 0.15 : 0);
            var arrival = ready + 0.001 + Exponential(random, jitter);
            while (nextPing < ready)
            {
                var up = nextPing + 0.001 + Exponential(random, jitter);
                var down = up + 0.0002 + 0.001 + Exponential(random, jitter);
                processor.AddTimeSample(nextPing, Phone(up), Phone(up + 0.0002), down);
                nextPing += ++pings < 10 ? 0.1 : 2;
            }
            var message = TestPhone.Chunk(silence, first, rate, Phone(ready) * 1000, ProbeSampleFormat.Float32, 1, 0);
            Assert.Equal(ChunkOutcome.Accepted, processor.Process(message, arrival, out _));

            var error = Math.Abs(stamp - Captured(first));
            Assert.True(stamp > previous, "timestamps must increase");
            previous = stamp;
            if (first < 30L * rate)
            {
                worstEarly = Math.Max(worstEarly, error);
            }
            else
            {
                worstLate = Math.Max(worstLate, error);
                sumLate += error;
                late++;
            }
        }

        var snapshot = processor.Snapshot(Captured(frames));
        output.WriteLine($"drift {drift} ppm, skew {skew} ppm, jitter {jitter * 1000} ms: worst error {worstEarly * 1000:0.00} ms in the first 30 s, " +
                         $"later worst {worstLate * 1000:0.00} ms, mean {sumLate / late * 1000:0.00} ms; estimated drift {snapshot.DriftPpm:0.0} ppm");
        Assert.True(worstEarly < 0.025, $"{worstEarly * 1000:0.0} ms");
        Assert.True(worstLate < 0.010, $"{worstLate * 1000:0.0} ms");
        Assert.Equal(drift, snapshot.DriftPpm, 15.0);
        Assert.Equal(0, flags);
        Assert.Equal(0, snapshot.Gaps);
    }

    [Fact]
    public void A_late_burst_is_not_a_break_but_a_stall_is()
    {
        const int rate = 48000, chunk = 2048;
        var model = new SampleClockModel();
        model.Reset(rate);
        const double duration = chunk / (double)rate;
        var frame = 0L;
        var time = 0.0;
        for (var i = 0; i < 200; i++) Assert.False(model.Add(frame += chunk, time += duration));

        // Delivery hangs for 1 s, then everything arrives at once: the capture itself never stopped.
        var released = time + 1;
        for (var i = 0; i < 23; i++) Assert.False(model.Add(frame += chunk, released));
        time += 23 * duration;
        for (var i = 0; i < 100; i++) Assert.False(model.Add(frame += chunk, Math.Max(released, time += duration)));
        Assert.Equal(time, model.TimeOfFrame(frame), 0.002);

        // Capture stops for 1 s without the counter moving: the line has to move.
        time += 1;
        var broke = false;
        for (var i = 0; i < 30; i++) broke |= model.Add(frame += chunk, time += duration);
        Assert.True(broke);
        Assert.Equal(time, model.TimeOfFrame(frame), 0.002);
    }
}
