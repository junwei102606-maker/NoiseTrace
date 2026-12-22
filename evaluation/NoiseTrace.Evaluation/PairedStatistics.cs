using System.Globalization;

namespace NoiseTrace.Evaluation;

/// <summary>
/// What one case contributes to a measure: hits out of chances. Most measures have one chance per case. No chance at all means that the
/// measure does not apply to the case, which is something else than a miss.
/// </summary>
internal readonly record struct Share(double Hits, double Of)
{
    public static Share NotApplicable => default;
    public static Share Hit => new(1, 1);
    public static Share Miss => new(0, 1);
    public bool Applies => Of > 0;
    public double Rate => Of > 0 ? Hits / Of : double.NaN;

    /// <summary>Cell of a measures file: empty = does not apply, 1 and 0 = hit and miss, otherwise "hits/chances".</summary>
    public override string ToString() => !Applies ? "" : Of == 1 && Hits is 0 or 1 ? Hits == 1 ? "1" : "0" : string.Create(CultureInfo.InvariantCulture, $"{Hits}/{Of}");

    public static Share Parse(string cell)
    {
        if (cell.Length == 0) return NotApplicable;
        var slash = cell.IndexOf('/');
        double Number(ReadOnlySpan<char> s) => double.Parse(s, CultureInfo.InvariantCulture);
        return slash < 0 ? new Share(Number(cell), 1) : new Share(Number(cell.AsSpan(0, slash)), Number(cell.AsSpan(slash + 1)));
    }

    public static Share operator +(Share a, Share b) => new(a.Hits + b.Hits, a.Of + b.Of);
}

/// <summary>One case in both versions. Null = the case is missing in that version, for example because it was added later.</summary>
/// <param name="Cluster">Cases with the same value were made of the same recording and count as one observation for the statistics.</param>
internal sealed record PairedCase(string Id, string Cluster, Share? Then, Share? Now);

internal enum Direction { None, Better, Worse, Higher, Lower }

/// <summary>How much a difference is worth.</summary>
internal enum Backing
{
    /// <summary>There is no difference.</summary>
    Same,
    /// <summary>A difference in these cases that chance alone produces easily.</summary>
    Observed,
    /// <summary>Unlikely by chance if this were the only comparison, but not after allowing for all the others in the table.</summary>
    Hint,
    /// <summary>Unlikely by chance, also after allowing for all the comparisons in the table.</summary>
    Supported,
    /// <summary>Fewer than ten chances in one of the versions. The numbers are shown, no conclusion is drawn.</summary>
    TooFew,
    /// <summary>The two numbers do not describe the same thing; <see cref="PairedResult.Reason"/> says why.</summary>
    NotComparable,
}

internal sealed record PairedResult
{
    public required Share Then { get; init; }
    public required Share Now { get; init; }
    /// <summary>Cases that exist in both versions.</summary>
    public int Common { get; init; }
    public int MissingThen { get; init; }
    public int MissingNow { get; init; }
    /// <summary>Common cases to which the measure applies in both, only in the older, only in the newer version.</summary>
    public int InBoth { get; init; }
    public int OnlyThen { get; init; }
    public int OnlyNow { get; init; }
    /// <summary>Of the cases with the measure in both versions: hits gained and lost.</summary>
    public int Gained { get; init; }
    public int Lost { get; init; }
    /// <summary>Independent groups among the common cases, and those whose contribution changed.</summary>
    public int Clusters { get; init; }
    public int Changed { get; init; }
    /// <summary>Difference of the rates, newer minus older (0.05 = five percentage points). NaN when there is no rate.</summary>
    public double Difference { get; init; } = double.NaN;
    /// <summary>95 % interval of the difference. NaN with fewer than ten groups.</summary>
    public double Low { get; init; } = double.NaN;
    public double High { get; init; } = double.NaN;
    public double P { get; init; } = double.NaN;
    /// <summary>P after allowing for all comparisons of the table (Benjamini and Hochberg). Set by <see cref="PairedStatistics.Correct"/>.</summary>
    public double Q { get; init; } = double.NaN;
    public Direction Direction { get; init; }
    public Backing Backing { get; init; }
    public string? Reason { get; init; }
    /// <summary>
    /// The rate of errors fell while their number grew, or the other way round. Possible as soon as the number of chances differs; a reader
    /// has to know it.
    /// </summary>
    public bool CountGoesTheOtherWay { get; init; }
}

/// <summary>
/// Compares a rate of two versions on the same cases.
/// <para>
/// Some measures have the same cases below the line in both versions ("of the ordinary PCs"). Others count among the answers ("of all headlines
/// that name a part"), so the versions have different denominators and a case can count in one of them only. Counting such a case as a miss
/// in the other version, as was done before 0.12.0, turns "names more parts, a smaller share of them wrong" into a setback. Both kinds are treated
/// alike here: the rates are compared as they are, and chance is judged by swapping the two versions case by case (paired randomisation test).
/// If the versions were equally good, it would not matter which of the two answers of a case is called the newer one. For measures with a fixed
/// denominator this is the exact sign test.
/// </para>
/// <para>
/// Where the denominators differ, that alone is not enough: when a version names nine parts more and the only wrong one of the older version is gone, nearly every swap
/// makes the difference smaller, although it hangs on a single case. There the cases are also drawn anew (bootstrap), and the larger of the two values counts.
/// </para>
/// </summary>
internal static class PairedStatistics
{
    public const int FewestChances = 10;
    private const int ExactUpTo = 14, Swaps = 20000, Resamples = 4000, FewestClusters = 10;

    /// <param name="cases">All cases of either version.</param>
    /// <param name="good">True when more is better, false when less is better, null when neither is.</param>
    /// <param name="dependsOnAnswer">Whether the answers decide which cases count.</param>
    public static PairedResult Compare(IReadOnlyList<PairedCase> cases, bool? good, bool dependsOnAnswer)
    {
        var common = cases.Where(c => c.Then is not null && c.Now is not null).Select(c => (c.Cluster, Then: c.Then!.Value, Now: c.Now!.Value)).ToList();
        // With a fixed denominator both versions see the same cases. Where they do not, the labels have been changed in between.
        var relabelled = dependsOnAnswer ? 0 : common.RemoveAll(c => c.Then.Applies != c.Now.Applies);
        var both = common.Where(c => c.Then.Applies && c.Now.Applies).ToList();
        var (then, now) = (Sum(common.Select(c => c.Then)), Sum(common.Select(c => c.Now)));
        var groups = common.Where(c => c.Then.Applies || c.Now.Applies).GroupBy(c => c.Cluster, StringComparer.Ordinal).Select(g => (Then: Sum(g.Select(c => c.Then)), Now: Sum(g.Select(c => c.Now)))).ToArray();
        var changed = Array.FindAll(groups, g => g.Then != g.Now);
        var result = new PairedResult
        {
            Then = then, Now = now, Common = common.Count + relabelled, MissingThen = cases.Count(c => c.Then is null && c.Now is not null), MissingNow = cases.Count(c => c.Now is null && c.Then is not null),
            InBoth = both.Count, OnlyThen = common.Count(c => c.Then.Applies && !c.Now.Applies), OnlyNow = common.Count(c => !c.Then.Applies && c.Now.Applies),
            Gained = both.Count(c => c.Now.Rate > c.Then.Rate), Lost = both.Count(c => c.Now.Rate < c.Then.Rate), Clusters = groups.Length, Changed = changed.Length,
        };
        PairedResult No(string reason) => result with { Backing = Backing.NotComparable, Reason = reason };
        if (common.Count == 0) return No("no case was run with both versions");
        if (!then.Applies && !now.Applies) return No("applies to no case");
        if (!then.Applies || !now.Applies) return No(then.Applies ? "applies to no case of the newer version" : "applies to no case of the older version");
        if (both.Count == 0) return No("the versions have no case in common here");

        var difference = now.Rate - then.Rate;
        var direction = Math.Abs(difference) < 1e-12 ? Direction.None : good switch { null => difference > 0 ? Direction.Higher : Direction.Lower, _ => difference > 0 == good ? Direction.Better : Direction.Worse };
        // Errors in numbers: the hits where less is better, the misses where more is better.
        var errors = good == false ? now.Hits - then.Hits : now.Of - now.Hits - (then.Of - then.Hits);
        result = result with
        {
            Difference = difference, Direction = direction, P = Randomisation(groups, changed, difference),
            CountGoesTheOtherWay = good is not null && (direction == Direction.Better && errors > 0 || direction == Direction.Worse && errors < 0),
            Reason = relabelled > 0 ? $"{relabelled} cases with changed labels left out" : null,
        };
        result = Interval(result, groups, dependsOnAnswer);
        return result with
        {
            Backing = Math.Min(then.Of, now.Of) < FewestChances ? Backing.TooFew : direction == Direction.None ? Backing.Same : result.P < 0.05 ? Backing.Hint : Backing.Observed,
        };
    }

    /// <summary>
    /// Of forty comparisons two fall below 0.05 by chance alone. Only what still stands when the share of such false finds is held below
    /// 5 % is called supported.
    /// </summary>
    public static IReadOnlyList<PairedResult> Correct(IReadOnlyList<PairedResult> table)
    {
        var order = Enumerable.Range(0, table.Count).Where(i => table[i].Backing is Backing.Hint or Backing.Observed or Backing.Same && double.IsFinite(table[i].P)).OrderBy(i => table[i].P).ToArray();
        var q = new double[table.Count];
        Array.Fill(q, double.NaN);
        var least = 1.0;
        for (var rank = order.Length; rank > 0; rank--) q[order[rank - 1]] = least = Math.Min(least, table[order[rank - 1]].P * order.Length / rank);
        return [.. table.Select((r, i) => r with { Q = q[i], Backing = r.Backing == Backing.Hint && q[i] < 0.05 ? Backing.Supported : r.Backing })];
    }

    /// <summary>
    /// 95 % interval of a single rate (Wilson). Cases that share a recording carry less information than independent ones; the interval is widened by
    /// the design effect, estimated from the scatter between the groups and never below the one of equal weights.
    /// </summary>
    public static (double Low, double High) Interval(IReadOnlyList<(string Cluster, Share Share)> cases)
    {
        var groups = cases.Where(c => c.Share.Applies).GroupBy(c => c.Cluster, StringComparer.Ordinal).Select(g => Sum(g.Select(c => c.Share))).ToArray();
        var all = Sum(groups);
        if (!all.Applies) return (double.NaN, double.NaN);
        var p = all.Rate;
        var effect = 1.0;
        if (groups.Length < all.Of)
        {
            var weights = groups.Sum(g => g.Of * g.Of) / all.Of; // all cases of a group alike
            var scatter = groups.Length > 1 && p is > 0 and < 1 ? groups.Sum(g => Math.Pow(g.Hits - p * g.Of, 2)) * groups.Length / (groups.Length - 1) / (p * (1 - p) * all.Of) : weights;
            effect = Math.Clamp(scatter, 1, Math.Max(1, weights));
        }
        const double z = 1.96;
        var n = all.Of / effect;
        var centre = p + z * z / (2 * n);
        var half = z * Math.Sqrt(p * (1 - p) / n + z * z / (4 * n * n));
        return (Math.Max(0, (centre - half) / (1 + z * z / n)), Math.Min(1, (centre + half) / (1 + z * z / n)));
    }

    private static double Randomisation((Share Then, Share Now)[] groups, (Share Then, Share Now)[] changed, double observed)
    {
        if (changed.Length == 0) return 1;
        // What never changes stays; only the groups in which the versions differ are swapped.
        var fixedPart = Sum(groups.Where(g => g.Then == g.Now).Select(g => g.Then));
        bool Extreme(Func<int, bool> swap)
        {
            var (a, b) = (fixedPart, fixedPart);
            for (var i = 0; i < changed.Length; i++)
            {
                var (x, y) = swap(i) ? (changed[i].Now, changed[i].Then) : changed[i];
                a += x;
                b += y;
            }
            // Without a single chance on one side there is no rate; counting it as extreme errs on the careful side.
            return !a.Applies || !b.Applies || Math.Abs(b.Rate - a.Rate) >= Math.Abs(observed) - 1e-9;
        }
        if (changed.Length <= ExactUpTo)
        {
            var hits = 0;
            var all = 1 << changed.Length;
            for (var mask = 0; mask < all; mask++) if (Extreme(i => (mask >> i & 1) == 1)) hits++;
            return hits / (double)all;
        }
        var random = new Random(20261221);
        var bits = new bool[changed.Length];
        var extreme = 0;
        for (var s = 0; s < Swaps; s++)
        {
            for (var i = 0; i < bits.Length; i++) bits[i] = random.Next(2) == 1;
            if (Extreme(i => bits[i])) extreme++;
        }
        return (extreme + 1.0) / (Swaps + 1.0);
    }

    private static PairedResult Interval(PairedResult result, (Share Then, Share Now)[] groups, bool dependsOnAnswer)
    {
        var random = new Random(20261222);
        var differences = new List<double>(Resamples);
        for (var s = 0; s < Resamples; s++)
        {
            var (a, b) = (default(Share), default(Share));
            for (var i = 0; i < groups.Length; i++)
            {
                var g = groups[random.Next(groups.Length)];
                a += g.Then;
                b += g.Now;
            }
            if (a.Applies && b.Applies) differences.Add(b.Rate - a.Rate);
        }
        if (differences.Count < Resamples / 2) return result;
        // No difference counts for both sides.
        var (notUp, notDown) = (differences.Count(d => d <= 1e-12) / (double)differences.Count, differences.Count(d => d >= -1e-12) / (double)differences.Count);
        if (dependsOnAnswer) result = result with { P = Math.Min(1, Math.Max(result.P, 2 * Math.Min(notUp, notDown))) };
        if (groups.Length < FewestClusters) return result;
        differences.Sort();
        return result with { Low = differences[(int)(0.025 * differences.Count)], High = differences[(int)(0.975 * (differences.Count - 1))] };
    }

    private static Share Sum(IEnumerable<Share> shares) => shares.Aggregate(default(Share), (a, b) => a + b);
}
