using NoiseTrace.Analysis.Common;
using NoiseTrace.Core.Analysis;

namespace NoiseTrace.Analysis.Detection;

/// <summary>Which harmonics of a family were found.</summary>
public enum HarmonicPattern
{
    /// <summary>Every harmonic up to the highest one found, apart from a missing fundamental.</summary>
    Complete,
    /// <summary>At least three members, all with odd numbers: typical of symmetric distortion and square waves.</summary>
    OddOnly,
    /// <summary>Some harmonics in between are missing.</summary>
    Sparse,
}

/// <summary>One member of a harmonic family.</summary>
/// <param name="TrackId">Id of the tone track.</param>
/// <param name="Number">Harmonic number, 1 = fundamental.</param>
/// <param name="DeviationHz">Measured frequency minus <c>Number x fundamental</c>.</param>
public readonly record struct HarmonicMember(int TrackId, int Number, double DeviationHz);

/// <summary>Tones at integer multiples of a common fundamental, moving together.</summary>
public sealed record HarmonicFamily
{
    /// <summary>Value of <see cref="ToneTrack.HarmonicGroup"/> of the members.</summary>
    public required int GroupId { get; init; }
    /// <summary>Least-squares fundamental over all members (median over time), Hz.</summary>
    public required double FundamentalHz { get; init; }
    /// <summary>False when the fundamental itself was not found as a tone ("missing fundamental").</summary>
    public bool FundamentalPresent { get; init; }
    /// <summary>Members by ascending harmonic number.</summary>
    public required IReadOnlyList<HarmonicMember> Members { get; init; }
    /// <summary>Which numbers are present.</summary>
    public HarmonicPattern Pattern { get; init; }
    /// <summary>Track of the member with the highest level.</summary>
    public int StrongestTrackId { get; init; }
    /// <summary>
    /// Comb score: sum of the member weights (0.25 to 1 by tone-to-noise ratio) minus the penalty for absent lower
    /// harmonics, divided by the mean weight. 2 = fundamental and second harmonic, nothing missing.
    /// </summary>
    public double Score { get; init; }
    /// <summary>Every member satisfies the frequency-lock criterion.</summary>
    public bool FrequencyLocked { get; init; }
}

/// <summary>Parameters of harmonic grouping.</summary>
public sealed record HarmonicOptions
{
    /// <summary>Highest harmonic number. Origin: research section 6 ("H &lt;= 10").</summary>
    public int MaxHarmonic { get; init; } = 10;
    /// <summary>A tone is tried as harmonic 1 to this number of the fundamental. Origin: research section 3.7 ("f/2..f/5").</summary>
    public int MaxSubdivision { get; init; } = 5;
    /// <summary>First search tolerance, FFT bins. Origin: research section 6 ("max(1 bin, 0.3 %)"); members must then fit the refined fundamental within half of it.</summary>
    public double ToleranceBins { get; init; } = 1;
    /// <summary>Tolerance, percent of the harmonic frequency.</summary>
    public double TolerancePercent { get; init; } = 0.3;
    /// <summary>The tolerance never exceeds this share of the fundamental, which limits chance matches of low fundamentals.</summary>
    public double MaxToleranceOfFundamental { get; init; } = 0.1;
    /// <summary>Lowest fundamental considered, Hz.</summary>
    public double MinFundamentalHz { get; init; } = 15;
    /// <summary>Penalty per absent harmonic below the highest one found. Tuned on synthetic combs.</summary>
    public double AbsentPenalty { get; init; } = 0.35;
    /// <summary>Additional penalty when the fundamental is absent.</summary>
    public double MissingFundamentalPenalty { get; init; } = 0.25;
    /// <summary>Penalty per absent even harmonic when only odd ones were found.</summary>
    public double AbsentEvenPenalty { get; init; } = 0.1;
    /// <summary>Lowest accepted <see cref="HarmonicFamily.Score"/>. Tuned on synthetic combs.</summary>
    public double MinScore { get; init; } = 1.5;
    /// <summary>Two tones are compared only when they were present together in at least this share of the shorter one.</summary>
    public double MinOverlap { get; init; } = 0.5;
    /// <summary>Only the longest and clearest tones are grouped when there are more than this.</summary>
    public int MaxTracks { get; init; } = 150;
}

/// <summary>Tone tracks with group and harmonic number filled in, and the families behind them.</summary>
public sealed record HarmonicGroupingResult(IReadOnlyList<ToneTrack> Tracks, IReadOnlyList<HarmonicFamily> Families);

/// <summary>
/// Finds harmonic families among tone tracks with a comb score (research section 3.7). Tones are compared frame by
/// frame, so members of a family on a moving fundamental must move in proportion; two unrelated tones that only have a
/// fitting average do not match.
/// </summary>
public static class HarmonicGrouper
{
    private const int MaxCompared = 300;
    private const int MinCommonFrames = 8;

    /// <summary>Groups the tones. Every tone belongs to at most one family.</summary>
    public static HarmonicGroupingResult Group(ToneTrackingResult tones, double binHz, HarmonicOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tones);
        options ??= new HarmonicOptions();
        var tracks = tones.Tracks;
        var order = Enumerable.Range(0, tracks.Count)
            .OrderByDescending(i => Weight(tracks[i]) * Math.Sqrt(tones.Details[i].DetectedFrames))
            .Take(options.MaxTracks).Order().ToArray();
        var ratios = CompareAll(order, tones, options, cancellationToken);
        var free = new bool[order.Length];
        Array.Fill(free, true);

        var families = new List<HarmonicFamily>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Candidate? best = null;
            for (var reference = 0; reference < order.Length; reference++)
            {
                if (!free[reference]) continue;
                for (var number = 1; number <= options.MaxSubdivision; number++)
                {
                    var candidate = Evaluate(reference, number, order, tracks, ratios, free, binHz, options);
                    if (candidate is null) continue;
                    // Equal scores: the higher fundamental explains the same tones with fewer assumptions.
                    if (best is null || candidate.Total > best.Total + 1e-9 ||
                        (candidate.Total > best.Total - 1e-9 && candidate.FundamentalHz > best.FundamentalHz)) best = candidate;
                }
            }

            if (best is null) break;
            foreach (var (index, _, _) in best.Members) free[index] = false;
            families.Add(Describe(families.Count + 1, best, order, tones));
        }

        var numbers = families.SelectMany(f => f.Members.Select(m => (m.TrackId, f.GroupId, m.Number)))
            .ToDictionary(m => m.TrackId, m => (m.GroupId, m.Number));
        var updated = tracks.Select(t => numbers.TryGetValue(t.Id, out var m) ? WithHarmonic(t, m.GroupId, m.Number) : t).ToArray();
        return new HarmonicGroupingResult(updated, families);
    }

    private sealed record Candidate(double FundamentalHz, double Total, double Normalised, List<(int Index, int Number, double DeviationHz)> Members);

    /// <param name="Value">Median of other frequency / reference frequency over common frames; NaN when not comparable.</param>
    /// <param name="Spread">Robust standard deviation of that ratio.</param>
    private readonly record struct Ratio(double Value, double Spread);

    private static double Weight(ToneTrack track) => Math.Clamp((track.MedianProminenceDb + 12) / 24, 0.25, 1);

    private static Candidate? Evaluate(int reference, int number, int[] order, IReadOnlyList<ToneTrack> tracks,
        Ratio[,] ratios, bool[] free, double binHz, HarmonicOptions options)
    {
        var referenceHz = tracks[order[reference]].MedianHz;
        var fundamental = referenceHz / number;
        if (fundamental < options.MinFundamentalHz) return null;

        var found = new (int Index, double Hz, double Spread)[options.MaxHarmonic + 1];
        Array.Fill(found, (-1, 0, 0));
        found[number] = (reference, referenceHz, 0);
        for (var i = 0; i < order.Length; i++)
        {
            if (i == reference || !free[i] || double.IsNaN(ratios[reference, i].Value)) continue;
            var hz = ratios[reference, i].Value * referenceHz;
            var h = (int)Math.Round(hz / fundamental);
            if (h < 1 || h > options.MaxHarmonic || h == number) continue;
            var deviation = Math.Abs(hz - h * fundamental);
            var tolerance = Tolerance(h, 1);
            if (deviation > tolerance || ratios[reference, i].Spread * referenceHz > tolerance) continue;
            if (found[h].Index >= 0 && Math.Abs(found[h].Hz - h * fundamental) <= deviation) continue;
            found[h] = (i, hz, ratios[reference, i].Spread * referenceHz);
        }

        // Refine the fundamental with all members and keep those that fit it closely. Repeat once, because removing a
        // misfit changes the fit.
        for (var pass = 0; pass < 2; pass++)
        {
            double sum = 0, squares = 0;
            for (var h = 1; h <= options.MaxHarmonic; h++)
            {
                if (found[h].Index < 0) continue;
                sum += h * found[h].Hz;
                squares += h * h;
            }

            if (squares == 0) return null;
            fundamental = sum / squares;
            for (var h = 1; h <= options.MaxHarmonic; h++)
                if (found[h].Index >= 0 && Math.Abs(found[h].Hz - h * fundamental) > Tolerance(h, 0.5)) found[h].Index = -1;
        }

        double total = 0;
        int count = 0, highest = 0, even = 0;
        for (var h = 1; h <= options.MaxHarmonic; h++)
        {
            if (found[h].Index < 0) continue;
            total += Weight(tracks[order[found[h].Index]]);
            count++;
            highest = h;
            if (h % 2 == 0) even++;
        }

        var hasFundamental = found[1].Index >= 0;
        if (count < (hasFundamental ? 2 : 3)) return null;
        var mean = total / count;
        var penalty = hasFundamental ? 0 : options.MissingFundamentalPenalty;
        for (var h = 1; h < highest; h++)
            if (found[h].Index < 0) penalty += even == 0 && h % 2 == 0 ? options.AbsentEvenPenalty : options.AbsentPenalty;
        var score = total - mean * penalty;
        if (score < options.MinScore * mean) return null;
        var members = new List<(int, int, double)>();
        for (var h = 1; h <= options.MaxHarmonic; h++)
            if (found[h].Index >= 0) members.Add((found[h].Index, h, found[h].Hz - h * fundamental));
        return new Candidate(fundamental, score, score / mean, members);

        double Tolerance(int h, double scale) => Math.Min(options.MaxToleranceOfFundamental * fundamental,
            Math.Max(scale * options.ToleranceBins * binHz, options.TolerancePercent / 100 * h * fundamental));
    }

    private static HarmonicFamily Describe(int id, Candidate candidate, int[] order, ToneTrackingResult tones)
    {
        var members = candidate.Members.Select(m => new HarmonicMember(tones.Tracks[order[m.Index]].Id, m.Number, m.DeviationHz)).ToArray();
        var numbers = members.Select(m => m.Number).ToHashSet();
        var highest = numbers.Max();
        var missing = Enumerable.Range(2, Math.Max(0, highest - 1)).Count(h => !numbers.Contains(h));
        return new HarmonicFamily
        {
            GroupId = id,
            FundamentalHz = candidate.FundamentalHz,
            FundamentalPresent = numbers.Contains(1),
            Members = members,
            Pattern = missing == 0 ? HarmonicPattern.Complete
                : members.Length >= 3 && numbers.All(h => h % 2 == 1) ? HarmonicPattern.OddOnly : HarmonicPattern.Sparse,
            StrongestTrackId = candidate.Members.Select(m => tones.Tracks[order[m.Index]]).MaxBy(t => t.MedianLevelDb)!.Id,
            Score = candidate.Normalised,
            FrequencyLocked = candidate.Members.All(m => tones.Details[order[m.Index]].FrequencyLocked),
        };
    }

    private static Ratio[,] CompareAll(int[] order, ToneTrackingResult tones, HarmonicOptions options, CancellationToken cancellationToken)
    {
        var ratios = new Ratio[order.Length, order.Length];
        for (var i = 0; i < order.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ratios[i, i] = new Ratio(1, 0);
            for (var j = i + 1; j < order.Length; j++)
            {
                var ratio = Compare(tones.Details[order[i]], tones.Details[order[j]], options.MinOverlap);
                ratios[i, j] = ratio;
                ratios[j, i] = new Ratio(1 / ratio.Value, ratio.Spread / (ratio.Value * ratio.Value));
            }
        }

        return ratios;
    }

    /// <summary>Frequency ratio b / a over the frames in which both tones were detected.</summary>
    private static Ratio Compare(ToneTrackDetail a, ToneTrackDetail b, double minOverlap)
    {
        var none = new Ratio(double.NaN, double.NaN);
        if (a.Times.Length == 0 || b.Times.Length == 0 || a.Times[0] > b.Times[^1] || b.Times[0] > a.Times[^1]) return none;
        var common = new List<double>();
        int i = 0, j = 0;
        while (i < a.Times.Length && j < b.Times.Length)
        {
            var difference = a.Times[i] - b.Times[j];
            if (Math.Abs(difference) < 1e-6) common.Add(b.Hz[j++] / (double)a.Hz[i++]);
            else if (difference < 0) i++;
            else j++;
        }

        if (common.Count < MinCommonFrames || common.Count < minOverlap * Math.Min(a.Times.Length, b.Times.Length)) return none;
        double[] values;
        if (common.Count <= MaxCompared)
        {
            values = [.. common];
        }
        else
        {
            values = new double[MaxCompared];
            for (var k = 0; k < values.Length; k++) values[k] = common[(int)((long)k * common.Count / values.Length)];
        }

        var median = RobustStats.Median(values);
        return new Ratio(median, RobustStats.MadToSigma * RobustStats.Mad(values, median));
    }

    private static ToneTrack WithHarmonic(ToneTrack t, int group, int number) => new()
    {
        Id = t.Id,
        StartTime = t.StartTime,
        EndTime = t.EndTime,
        MedianHz = t.MedianHz,
        MinHz = t.MinHz,
        MaxHz = t.MaxHz,
        SpreadCents = t.SpreadCents,
        DriftHzPerSecond = t.DriftHzPerSecond,
        MedianLevelDb = t.MedianLevelDb,
        MaxLevelDb = t.MaxLevelDb,
        MedianProminenceDb = t.MedianProminenceDb,
        Coverage = t.Coverage,
        HarmonicGroup = group,
        HarmonicNumber = number,
        Times = t.Times,
        Hz = t.Hz,
        LevelDb = t.LevelDb,
    };
}
