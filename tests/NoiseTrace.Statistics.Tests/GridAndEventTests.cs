namespace NoiseTrace.Statistics.Tests;

public class GridAlignerTests
{
    private static readonly TimeGrid Ten = new(100, 10);

    [Fact]
    public void Feature_cells_hold_the_median_and_need_half_the_usual_frames()
    {
        var times = new List<double>();
        var values = new List<double>();
        for (var cell = 0; cell < 10; cell++)
        {
            for (var k = 0; k < 12; k++)
            {
                if (cell == 3 && k >= 5) continue;                       // 5 of 12 frames recorded: missing
                times.Add(100 + cell + (k + 0.5) / 12);
                values.Add(cell == 5 && k < 5 ? 20 : cell == 7 && k < 7 ? double.NaN : cell); // a burst; an absent tone
            }
        }
        var grid = GridAligner.AlignFeature([.. times], [.. values], Ten);
        Assert.Equal([0, 1, 2, double.NaN, 4, 5, 6, double.NaN, 8, 9], grid.Values);
        Assert.Equal(0.8, grid.Coverage, 12);
    }

    [Fact]
    public void Fast_sensors_are_averaged_within_the_cell()
    {
        double[] times = [.. Enumerable.Range(0, 40).Select(i => 100.05 + i * 0.25)];
        double[] values = [.. Enumerable.Range(0, 40).Select(i => (double)(i % 4))];
        Assert.All(GridAligner.AlignSensor(times, values, Ten, SensorInterpolation.Linear).Values, v => Assert.Equal(1.5, v, 12));
    }

    [Fact]
    public void Slow_sensors_are_interpolated_at_the_cell_centre_but_not_across_gaps()
    {
        // One reading per second with jitter; seconds 104 to 106 are lost (readings at 103.3 and 107.4: 4.1 s apart).
        double[] times = [99.8, 100.9, 102.1, 102.8, 103.3, 107.4, 108.6, 109.4, 110.2];
        double[] values = [.. times.Select(t => 10 * t)]; // linear in time, so interpolation must be exact
        var grid = GridAligner.AlignSensor(times, values, Ten, SensorInterpolation.Linear).Values;
        foreach (var cell in new[] { 0, 1, 2, 7, 8, 9 }) Assert.Equal(10 * Ten.CentreOf(cell), grid[cell], 9);
        Assert.True(double.IsNaN(grid[4]) && double.IsNaN(grid[5]) && double.IsNaN(grid[6]));
        Assert.Equal(1033, grid[3], 9); // the reading inside the cell itself is used, nothing beyond it
    }

    [Fact]
    public void States_are_held_and_never_interpolated()
    {
        var grid = GridAligner.AlignSensor([100, 102.2, 109], [0, 1, 0], Ten, SensorInterpolation.Hold).Values;
        Assert.Equal([0, 0, 1, 1, 1, 1], grid[..6]);
        Assert.All(grid.Where(v => !double.IsNaN(v)), v => Assert.True(v is 0 or 1));
        Assert.Equal(0, grid[9]);
    }

    [Fact]
    public void Missing_readings_count_as_absent_and_slow_polling_is_not_a_gap()
    {
        double[] times = [.. Enumerable.Range(0, 25).Select(i => i * 5.0)];
        double[] values = [.. times.Select(t => t == 60 ? double.NaN : t)];
        var grid = GridAligner.AlignSensor(times, values, new TimeGrid(0, 120), SensorInterpolation.Linear);
        Assert.Equal(17.5, grid.Values[17], 9);                        // between the readings at 15 and 20
        Assert.True(Enumerable.Range(57, 6).All(i => double.IsNaN(grid.Values[i]))); // 10 s without a reading
        Assert.InRange(grid.Coverage, 0.9, 0.93);
        Assert.Equal(0, GridAligner.AlignSensor([1, 2], [double.NaN, double.NaN], Ten, SensorInterpolation.Linear).ValidCount);
    }

    [Fact]
    public void Averaging_window_is_compensated()
    {
        // A sensor that reports the mean of the last 4 s sees a ramp 2 s late.
        double[] times = [.. Enumerable.Range(90, 40).Select(i => (double)i)];
        double[] reported = [.. times.Select(t => t - 2)];
        var grid = GridAligner.AlignSensor(times, reported, Ten, SensorInterpolation.Linear, averagingSeconds: 4).Values;
        for (var i = 0; i < 10; i++) Assert.Equal(Ten.CentreOf(i), grid[i], 9);
    }

    [Fact]
    public void Unordered_times_are_rejected() =>
        Assert.Throws<ArgumentException>(() => GridAligner.AlignSensor([2, 1], [0, 0], Ten, SensorInterpolation.Linear));
}

public class EventTestTests(ITestOutputHelper output)
{
    [Fact]
    public void States_need_hysteresis_and_dwell()
    {
        var y = new double[200];
        for (var i = 50; i < 120; i++) y[i] = 100;
        for (var i = 80; i < 85; i++) y[i] = 0;     // 5 s dip: shorter than the dwell time
        for (var i = 130; i < 200; i += 2) y[i] = 52; // flicker around the midpoint, inside the hysteresis
        var states = StateSegmentation.Split(y);
        Assert.Equal(50, states.Threshold, 12);
        Assert.Equal([new Transition(50, 1), new Transition(120, -1)], states.Transitions);
        Assert.Empty(StateSegmentation.Split(new double[50]).Transitions);
        Assert.True(double.IsNaN(StateSegmentation.Split([double.NaN]).Threshold));
    }

    [Fact]
    public void Short_bursts_of_load_are_separated_from_the_idle_noise()
    {
        // High for 8 % of the time: the 90th percentile would still lie in the idle noise.
        var g = new Synthetic(1);
        var y = g.White(500, 1);
        for (var i = 200; i < 240; i++) y[i] += 100;
        Assert.Equal([200, 240], StateSegmentation.Split(y).Transitions.Select(t => t.Cell));
    }

    [Fact]
    public void Changes_and_consistency_by_hand()
    {
        // +4 dB at the first rise, -4 dB at the fall, no change at the second rise.
        var y = new double[240];
        for (var i = 60; i < 120; i++) y[i] = 4;
        var r = EventTest.Run(y, [new Transition(60, 1), new Transition(120, -1), new Transition(180, 1)]);
        Assert.Equal([4.0, 4.0, 0.0], r.Changes.Select(c => c.Delta));
        Assert.Equal(8 / 3.0, r.MeanDelta, 12);
        Assert.Equal(0, r.DriftDelta, 12);
        Assert.Equal((2, 1), (r.Consistent, r.Inconsistent));
        Assert.Equal(44, r.MinShift);
        Assert.Equal(240 - 88 + 1, r.Shifts);
        Assert.InRange(r.PValue, 1.0 / (r.Shifts + 1), 1);
        // Windows do not overlap, so the interval is the plain t interval: s = 4/sqrt(3), t(2) = 4.3027.
        Assert.Equal(r.NetDelta + 4.302653 * 4 / Math.Sqrt(3) / Math.Sqrt(3), r.IntervalHigh, 4);
    }

    [Fact]
    public void A_ramp_crossing_the_threshold_is_not_an_event()
    {
        double[] ramp = [.. Enumerable.Range(0, 600).Select(i => (double)i)];
        var states = StateSegmentation.Split(ramp);
        Assert.Single(states.Transitions);
        Assert.Equal(0, EventTest.Run(ramp, states.Transitions, null, ramp).Count);
        Assert.Equal(1, EventTest.Run(ramp, states.Transitions).Count); // external events are taken at their word
    }

    [Fact]
    public void Steady_drift_is_not_credited_to_a_single_change()
    {
        var y = new Synthetic(2).Trend(600, 60, 0.2); // 0.1 dB per second: 2.4 dB between the windows
        var r = EventTest.Run(y, [new Transition(300, 1)]);
        Assert.InRange(r.MeanDelta, 2.2, 2.6);
        Assert.InRange(r.NetDelta, -0.3, 0.3);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    public void Regular_switching_does_not_distort_the_size_of_the_change(int period)
    {
        // Shifted by half a period the pattern meets its own mirror image; the estimate must not be influenced by that.
        var g = new Synthetic(4);
        var x = g.OnOff(600, period, period);
        var r = EventTest.Run(Synthetic.Mix(6, x, 0.3, g.White(600)), StateSegmentation.Split(x).Transitions, null, x);
        Assert.InRange(r.NetDelta, 5.8, 6.2);
        Assert.True(r.IntervalLow > 5.6 && r.IntervalHigh < 6.4);
    }

    [Fact]
    public void Transitions_without_room_or_inside_gaps_are_not_used()
    {
        var y = new double[300];
        for (var i = 140; i < 170; i++) y[i] = double.NaN;
        var r = EventTest.Run(y, [new Transition(3, 1), new Transition(155, -1), new Transition(230, 1)]);
        Assert.Equal(3, r.TransitionsSeen);
        Assert.Equal([230], r.Changes.Select(c => c.Cell));
        Assert.True(double.IsNaN(r.IntervalLow));
    }

    [Theory]
    [InlineData(25, 95)]
    [InlineData(30, 30)] // neighbouring changes share their stretches completely; the naive interval misses 15 % here
    [InlineData(12, 40)]
    public void Interval_covers_the_true_change(int shortest, int longest)
    {
        const int runs = 2000;
        var miss = 0;
        Parallel.For(0, runs, i =>
        {
            var g = new Synthetic((ulong)i + 1);
            var x = g.OnOff(600, shortest, longest);
            var r = EventTest.Run(Synthetic.Mix(4, x, 1, g.Ar1(600, 0.8)), StateSegmentation.Split(x).Transitions, null, x);
            if (r.Count < 3) return;
            if (r.IntervalLow > 4 || r.IntervalHigh < 4) Interlocked.Increment(ref miss);
        });
        output.WriteLine($"states of {shortest}-{longest} s: 95 % interval misses the truth in {100.0 * miss / runs:F1} %");
        Assert.InRange(100.0 * miss / runs, 2, 8);
    }
}

public class RandomisationTestTests(ITestOutputHelper output)
{
    private static readonly TimeGrid Grid = new(0, 300);

    private static GuidedBlock[] Blocks(bool[] order) => [.. order.Select((on, i) => new GuidedBlock(30 * i, 30 * (i + 1), on))];

    private static double[] Follow(bool[] order, double size, double[] noise) => [.. noise.Select((v, i) => v + (order[i / 30] ? size : 0))];

    [Fact]
    public void Perfect_separation_reaches_the_smallest_p()
    {
        var order = RandomisationTest.ProposeOrder(10, 42);
        var r = RandomisationTest.Run(Follow(order, 5, new Synthetic(1).White(300, 0.5)), Grid, Blocks(order));
        Assert.Equal(252, r.Orders);                // C(10, 5)
        Assert.Equal(2 / 252.0, r.PValue, 12);      // this order and its mirror image
        Assert.Equal(2 / 252.0, RandomisationTest.SmallestPValue(10), 12);
        Assert.Equal(2 / 70.0, RandomisationTest.SmallestPValue(8), 12);
        Assert.InRange(r.Delta, 4.7, 5.3);
        Assert.True(r.IntervalLow > 4 && r.IntervalHigh < 6);
    }

    [Fact]
    public void Welch_interval_by_hand()
    {
        // a: mean 2, variance 1; b: mean 6, variance 4; df = 50/17. Critical value 3.21876 by numerical integration in Python.
        var (low, high, p) = RandomisationTest.Welch([1, 2, 3], [4, 6, 8]);
        Assert.Equal(4 - 4.1554, low, 3);
        Assert.Equal(4 + 4.1554, high, 3);
        Assert.Equal(Distributions.StudentTTwoSidedP(4 / Math.Sqrt(5 / 3.0), 50 / 17.0), p, 12);
    }

    [Fact]
    public void Orders_are_balanced_repeatable_and_equally_likely()
    {
        Assert.Equal(RandomisationTest.ProposeOrder(10, 5), RandomisationTest.ProposeOrder(10, 5));
        var counts = new Dictionary<string, int>();
        for (var seed = 0UL; seed < 20000; seed++)
        {
            var order = RandomisationTest.ProposeOrder(6, seed);
            Assert.Equal(3, order.Count(on => on));
            var key = string.Concat(order.Select(on => on ? '1' : '0'));
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        Assert.Equal(20, counts.Count);
        Assert.All(counts.Values, c => Assert.InRange(c, 850, 1150)); // 1000 +- 4.8 standard deviations
        Assert.Throws<ArgumentOutOfRangeException>(() => RandomisationTest.ProposeOrder(7, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => RandomisationTest.ProposeOrder(22, 1));
    }

    [Fact]
    public void P_value_is_valid_under_arbitrary_drift()
    {
        const int runs = 4000;
        int five = 0, one = 0;
        Parallel.For(0, runs, i =>
        {
            var order = RandomisationTest.ProposeOrder(10, (ulong)i);
            var r = RandomisationTest.Run(new Synthetic((ulong)i + 77).RandomWalk(300), Grid, Blocks(order));
            if (r.PValue <= 0.05) Interlocked.Increment(ref five);
            if (r.PValue <= 0.01) Interlocked.Increment(ref one);
        });
        output.WriteLine($"random-walk background: p <= 0.05 in {100.0 * five / runs:F1} %, p <= 0.01 in {100.0 * one / runs:F1} %");
        Assert.InRange(100.0 * five / runs, 3, 6.2);
        Assert.InRange(100.0 * one / runs, 0.2, 1.5);
    }

    [Fact]
    public void Blocks_without_data_are_left_out()
    {
        var order = RandomisationTest.ProposeOrder(8, 3);
        var y = Follow([.. order, true, true], 5, new Synthetic(1).White(300, 0.5));
        Array.Fill(y, double.NaN, 30, 30);
        var r = RandomisationTest.Run(y, Grid, Blocks(order));
        Assert.Equal(7, r.UsableOn + r.UsableOff);
        Assert.True(double.IsNaN(r.BlockLevels[1]));
        Assert.True(r.PValue < 0.1);
    }
}

public class ChangePointTests(ITestOutputHelper output)
{
    [Fact]
    public void Finds_steps_where_they_are()
    {
        var y = new Synthetic(1).White(600, 0.5);
        for (var i = 200; i < 600; i++) y[i] += 3;
        for (var i = 410; i < 600; i++) y[i] -= 5;
        for (var i = 300; i < 320; i++) y[i] = double.NaN;
        var changes = ChangePoints.Detect(y);
        Assert.Equal(2, changes.Count);
        Assert.InRange(changes[0].Cell, 198, 202);
        Assert.InRange(changes[0].Delta, 2.8, 3.2);
        Assert.InRange(changes[1].Cell, 408, 412);
        Assert.InRange(changes[1].Delta, -5.2, -4.8);
    }

    [Fact]
    public void Reports_nothing_for_constant_short_empty_or_tiny_changes()
    {
        Assert.Empty(ChangePoints.Detect([]));
        Assert.Empty(ChangePoints.Detect(new double[15]));
        Assert.Empty(ChangePoints.Detect(new double[300]));
        Assert.Empty(ChangePoints.Detect([.. Enumerable.Repeat(double.NaN, 100)]));
        Assert.Empty(ChangePoints.Detect([.. Enumerable.Range(0, 300).Select(i => i < 150 ? 0 : 0.5)])); // below 1 dB
    }

    [Theory]
    [InlineData(0.0, 2)]
    [InlineData(0.5, 2)]
    [InlineData(0.8, 4)]
    public void Correlated_noise_is_not_reported_as_changes(double phi, double limitPercent)
    {
        const int runs = 400;
        int alarms = 0, found = 0;
        Parallel.For(0, runs, i =>
        {
            var g = new Synthetic((ulong)i + 500);
            if (ChangePoints.Detect(g.Ar1(600, phi)).Count > 0) Interlocked.Increment(ref alarms);
            var step = g.Ar1(600, phi);
            for (var t = 250; t < 600; t++) step[t] += 3;
            if (ChangePoints.Detect(step).Any(c => Math.Abs(c.Cell - 250) <= 3)) Interlocked.Increment(ref found);
        });
        output.WriteLine($"AR({phi}): false alarm in {100.0 * alarms / runs:F1} % of recordings; 3 dB step (3 sd) found within 3 s in {100.0 * found / runs:F1} %");
        Assert.True(100.0 * alarms / runs <= limitPercent);
        Assert.True(found >= 0.85 * runs);
    }
}
