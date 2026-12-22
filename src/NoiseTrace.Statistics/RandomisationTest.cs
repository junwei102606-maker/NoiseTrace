namespace NoiseTrace.Statistics;

/// <summary>One stretch of a guided test during which the app kept a load on or off. Times on the session clock.</summary>
public readonly record struct GuidedBlock(double Start, double End, bool On);

/// <summary>Every number of the guided on/off test.</summary>
public sealed record RandomisationTestResult
{
    /// <summary>Sound level per block (median after the settling time), in block order; NaN when the block lacks data.</summary>
    public IReadOnlyList<double> BlockLevels { get; init; } = [];
    public int UsableOn { get; init; }
    public int UsableOff { get; init; }
    /// <summary>Mean of the "on" blocks minus mean of the "off" blocks, in feature units. NaN when not testable.</summary>
    public double Delta { get; init; } = double.NaN;
    /// <summary>95 % Welch interval of <see cref="Delta"/>, one value per block.</summary>
    public double IntervalLow { get; init; } = double.NaN;
    /// <inheritdoc cref="IntervalLow"/>
    public double IntervalHigh { get; init; } = double.NaN;
    /// <summary>Welch t-test p-value that goes with the interval. Unlike <see cref="PValue"/> its resolution is not limited.</summary>
    public double ScatterPValue { get; init; } = double.NaN;
    /// <summary>
    /// Exact two-sided p-value: the share of all equally likely on/off orders that would show at least this difference.
    /// Valid whatever the background noise did, because the order was drawn by the app. Not a fault probability.
    /// </summary>
    public double PValue { get; init; } = double.NaN;
    /// <summary>Number of possible orders, all of which were evaluated.</summary>
    public int Orders { get; init; }
}

/// <summary>
/// The guided test: the app switches a load on and off in random order and the order itself supplies the null
/// distribution. This is the only design here whose p-value does not depend on how the background noise behaves.
/// </summary>
public static class RandomisationTest
{
    public const int MinBlocks = 6;
    public const int MaxBlocks = 20;

    /// <summary>
    /// Draws an order for a guided test: as many "on" as "off" blocks, every such order equally likely. Run the blocks
    /// exactly in this order; choosing or editing it by hand makes the p-value invalid.
    /// </summary>
    /// <param name="blocks">Even number from 6 to 20; 10 is recommended (20 to 40 s each).</param>
    /// <param name="seed">Take it from a real random source for each test and store it with the session.</param>
    public static bool[] ProposeOrder(int blocks, ulong seed)
    {
        CheckBlockCount(blocks);
        if (blocks % 2 != 0) throw new ArgumentOutOfRangeException(nameof(blocks), "The number of blocks must be even.");
        var order = new bool[blocks];
        Array.Fill(order, true, 0, blocks / 2);
        new SeededRandom(seed).Shuffle<bool>(order);
        return order;
    }

    /// <summary>
    /// Smallest p-value a balanced test can reach: 2 / C(n, n/2), because the mirrored order shows the same difference with
    /// the opposite sign. 6 blocks: 0.1, 8 blocks: 0.029, 10 blocks: 0.0079.
    /// </summary>
    public static double SmallestPValue(int blocks)
    {
        CheckBlockCount(blocks);
        return 2.0 / Orders(blocks, blocks / 2).Count;
    }

    /// <param name="feature">Sound feature on the grid.</param>
    /// <param name="grid">The grid <paramref name="feature"/> lies on.</param>
    /// <param name="blocks">The blocks as they were run, in time order.</param>
    /// <param name="settleSeconds">Time at the start of each block that is ignored while load and fans settle.</param>
    public static RandomisationTestResult Run(ReadOnlySpan<double> feature, TimeGrid grid, IReadOnlyList<GuidedBlock> blocks, double settleSeconds = 5)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        if (feature.Length != grid.Count) throw new ArgumentException("The feature must cover the grid.", nameof(feature));
        CheckBlockCount(blocks.Count);
        var levels = new double[blocks.Count];
        for (var i = 0; i < levels.Length; i++)
        {
            var from = Math.Clamp((int)Math.Ceiling((blocks[i].Start + settleSeconds - grid.Start) / grid.CellSeconds - 1e-9), 0, grid.Count);
            var to = Math.Clamp((int)Math.Floor((blocks[i].End - grid.Start) / grid.CellSeconds + 1e-9), from, grid.Count);
            var valid = Robust.SortedValid(feature[from..to]);
            levels[i] = valid.Length >= 5 && 2 * valid.Length >= to - from ? Robust.PercentileOfSorted(valid, 50) : double.NaN;
        }
        var on = levels.Where((v, i) => blocks[i].On && !double.IsNaN(v)).ToArray();
        var off = levels.Where((v, i) => !blocks[i].On && !double.IsNaN(v)).ToArray();
        var result = new RandomisationTestResult { BlockLevels = levels, UsableOn = on.Length, UsableOff = off.Length };
        if (on.Length < 2 || off.Length < 2) return result;

        var observed = on.Average() - off.Average();
        var orders = Orders(blocks.Count, blocks.Count(b => b.On));
        // The tolerance lets the observed order and its mirror image count themselves despite rounding.
        var reached = orders.Count(o => Math.Abs(Difference(levels, o)) >= Math.Abs(observed) - 1e-9 * (1 + Math.Abs(observed)));
        var (low, high, scatterP) = Welch(off, on);
        return result with
        {
            Delta = observed,
            IntervalLow = low,
            IntervalHigh = high,
            ScatterPValue = scatterP,
            PValue = reached / (double)orders.Count,
            Orders = orders.Count,
        };
    }

    /// <summary>95 % interval and two-sided p-value for mean(b) - mean(a) without assuming equal variances.</summary>
    internal static (double Low, double High, double PValue) Welch(double[] a, double[] b)
    {
        var delta = b.Average() - a.Average();
        double va = Variance(a) / a.Length, vb = Variance(b) / b.Length;
        if (!(va + vb > 0)) return (delta, delta, delta == 0 ? 1 : 0);
        var degrees = (va + vb) * (va + vb) / (va * va / (a.Length - 1) + vb * vb / (b.Length - 1));
        var error = Math.Sqrt(va + vb);
        var half = Distributions.StudentTCritical(0.05, degrees) * error;
        return (delta - half, delta + half, Distributions.StudentTTwoSidedP(delta / error, degrees));
    }
    private static double Variance(double[] values)
    {
        var mean = values.Average();
        return values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1);
    }

    private static double Difference(double[] levels, uint onMask)
    {
        double on = 0, off = 0;
        int countOn = 0, countOff = 0;
        for (var i = 0; i < levels.Length; i++)
        {
            if (double.IsNaN(levels[i])) continue;
            if ((onMask >> i & 1) == 1) { on += levels[i]; countOn++; }
            else { off += levels[i]; countOff++; }
        }
        return countOn == 0 || countOff == 0 ? 0 : on / countOn - off / countOff;
    }

    /// <summary>Every way to switch on <paramref name="on"/> of <paramref name="blocks"/> blocks, as bit masks.</summary>
    private static List<uint> Orders(int blocks, int on)
    {
        var masks = new List<uint>();
        for (var mask = 0u; mask < 1u << blocks; mask++)
            if (System.Numerics.BitOperations.PopCount(mask) == on) masks.Add(mask);
        return masks;
    }

    private static void CheckBlockCount(int blocks)
    {
        if (blocks is < MinBlocks or > MaxBlocks)
            throw new ArgumentOutOfRangeException(nameof(blocks), $"A guided test has {MinBlocks} to {MaxBlocks} blocks.");
    }
}
