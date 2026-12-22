namespace NoiseTrace.Statistics;

/// <summary>Turns the numbers of one pair into an evidence level. The thresholds are listed in README.md.</summary>
internal static class Grading
{
    /// <summary>Level of a pair without regard to other sensors.</summary>
    public static void GradeAlone(Pair pair)
    {
        if (!pair.Assessable) return;
        var r = pair.Result;
        var scale = pair.Feature.Scale;
        var candidates = new (EvidenceBasis Basis, EvidenceLevel Level)[]
        {
            (EvidenceBasis.GuidedTest, FromGuided(r, scale)),
            (EvidenceBasis.Events, FromEvents(r, scale)),
            (EvidenceBasis.Correlation, FromCorrelation(r)),
        };
        var (basis, level) = candidates.MaxBy(c => c.Level);
        if (level == EvidenceLevel.Inconclusive && ShowsProfile(r, scale))
            (basis, level) = (EvidenceBasis.Profile, EvidenceLevel.Weak);

        var reason = EvidenceReason.None;
        if (level == EvidenceLevel.Inconclusive)
        {
            basis = EvidenceBasis.None;
            if (ShowsNoRelationship(r, scale)) level = EvidenceLevel.None;
            else reason = Math.Abs(r.Correlation?.RawSpearman ?? 0) >= 0.5 ? EvidenceReason.SlowDriftOnly : EvidenceReason.NoClearPattern;
        }
        else if (level == EvidenceLevel.Weak && r.Events is { Count: 1 or 2 })
        {
            reason = EvidenceReason.SeenTooFewTimes;
        }
        pair.Result = r with { Level = level, OwnLevel = level, Basis = basis, Reason = reason };
    }

    private static EvidenceLevel FromCorrelation(PairResult r)
    {
        if (r.Correlation is not { Computed: true } c || r.SampleCount < FamilyAnalysis.MinCorrelationSamples) return EvidenceLevel.Inconclusive;
        var size = Math.Abs(c.PeakSpearman);
        var lower = c.PeakSpearman > 0 ? c.IntervalLow : -c.IntervalHigh;
        var enough = c.SurrogateCount >= AssociationTest.MinSurrogates;

        if (size >= 0.7 && lower >= 0.5 && r.CorrelationHolmP <= 0.001 && enough && c.PeakSpearman != 0
            && size > c.SurrogateMax && c.SurrogateMargin >= 4 && c.EffectiveSampleCount >= 15 && Repeats(r, 5, 10, 0.5))
            return EvidenceLevel.Strong;
        if (size >= 0.5 && lower >= 0.3 && r.CorrelationFdrP <= 0.05 && c.CircularPValue <= 0.05
            && c.EffectiveSampleCount >= 8 && Repeats(r, 3, 5, 0.3))
            return EvidenceLevel.Moderate;
        if (size >= 0.3 && c.CircularPValue <= 0.05 && c.EffectiveSamplePValue <= WeakLimit(r.Events) && c.EffectiveSampleCount >= 5)
            return EvidenceLevel.Weak;
        return EvidenceLevel.Inconclusive;
    }

    /// <summary>
    /// The relationship was seen repeatedly: at several changes of the sensor, nearly all in the same direction, or, for a
    /// sensor that varies all the time and never settles in a state, in every fifth of the recording.
    /// </summary>
    private static bool Repeats(PairResult r, int transitions, int tolerance, double sectionCorrelation)
    {
        var sign = Math.Sign(r.Correlation!.PeakSpearman);
        if (r.Events is { } e && e.Count >= transitions && e.Inconsistent <= e.Count / tolerance && Math.Sign(e.NetDelta) == sign) return true;
        // One or two lasting changes dominate the whole recording, so its parts are not repeats of each other.
        return r.Events is not { Count: 1 or 2 } && r.SectionCorrelations.Count > 0 && r.SectionCorrelations.All(s => sign * s >= sectionCorrelation);
    }

    private static EvidenceLevel FromEvents(PairResult r, EffectScale scale)
    {
        if (r.Events is not { Count: > 0, Shifts: > 0 } e) return EvidenceLevel.Inconclusive;
        var size = Math.Abs(e.NetDelta);
        var lower = e.NetDelta > 0 ? e.IntervalLow : -e.IntervalHigh;
        if (size >= scale.Strong && lower >= scale.StrongLow && r.EventHolmP <= 0.01 && e.Count >= 5 && e.Inconsistent <= e.Count / 10)
            return EvidenceLevel.Strong;
        if (size >= scale.Moderate && lower >= scale.ModerateLow && r.EventFamilyP <= 0.05 && e.Count >= 3 && e.Inconsistent <= e.Count / 5)
            return EvidenceLevel.Moderate;
        return size >= scale.Weak && e.PValue <= WeakLimit(e) ? EvidenceLevel.Weak : EvidenceLevel.Inconclusive;
    }

    /// <summary>One or two changes of the sensor speak only through their timing, so the timing has to be striking.</summary>
    private static double WeakLimit(EventTestResult? events) => events is { Count: 1 or 2 } ? 0.02 : 0.05;

    private static EvidenceLevel FromGuided(PairResult r, EffectScale scale)
    {
        if (r.Guided is not { Orders: > 0 } g) return EvidenceLevel.Inconclusive;
        var size = Math.Abs(g.Delta);
        var lower = g.Delta > 0 ? g.IntervalLow : -g.IntervalHigh;
        if (size >= scale.Strong && lower >= scale.StrongLow && r.GuidedFamilyP <= 0.01) return EvidenceLevel.Strong;
        if (size >= scale.Moderate && lower >= scale.ModerateLow && r.GuidedFamilyP <= 0.05) return EvidenceLevel.Moderate;
        return size >= scale.Weak && g.PValue <= 0.05 ? EvidenceLevel.Weak : EvidenceLevel.Inconclusive;
    }

    private static bool ShowsProfile(PairResult r, EffectScale scale) =>
        r.Profile is { } p && p.PValue <= 0.05 && p.EtaSquared >= 0.09 && p.PeakRise >= scale.Weak;

    /// <summary>Absence of a relationship is only claimed when one of moderate size would have shown.</summary>
    private static bool ShowsNoRelationship(PairResult r, EffectScale scale)
    {
        var settled = r.Events is { } e && (e.Count == 0 ? e.TransitionsSeen == 0 : ShowsNoEffect(e, scale));
        if (r.Correlation is not { } c) return settled; // the sound did not vary at all
        return settled && c.Computed && c.EffectiveSampleCount >= 30 && c.IntervalLow > -0.3 && c.IntervalHigh < 0.3;
    }

    /// <summary>At least five changes of the sensor, and the interval of the sound change lies within one unit (1 dB).</summary>
    public static bool ShowsNoEffect(EventTestResult e, EffectScale scale) =>
        e.Count >= 5 && e.IntervalLow > -scale.Weak && e.IntervalHigh < scale.Weak;
}

/// <summary>How closely the sensors of a recording moved together.</summary>
internal sealed class SensorRelations
{
    private readonly Dictionary<(string, string), Relation> _relations = [];

    /// <param name="Correlation">Largest |rank correlation| after drift removal within the settling time.</param>
    /// <param name="SwitchedAlong">Share of the first sensor's changes at which the second changed too.</param>
    /// <param name="SameSwitching">At least 80 % of the changes of either sensor coincide with one of the other.</param>
    internal readonly record struct Relation(double Correlation, double SwitchedAlong, bool SameSwitching)
    {
        /// <summary>Practically one sensor as far as this recording goes.</summary>
        public bool SameCluster => SameSwitching || Correlation >= 0.8;
        /// <summary>Related enough for one to pass as the other.</summary>
        public bool Overlaps => SameCluster || Correlation >= 0.4 || SwitchedAlong >= 0.5;
    }

    public Relation this[Sensor a, Sensor b] => _relations[(a.Id, b.Id)];

    public static SensorRelations Between(Sensor[] sensors)
    {
        var result = new SensorRelations();
        foreach (var a in sensors)
        {
            foreach (var b in sensors)
            {
                if (a == b || !a.Varied || !b.Varied) continue;
                var tolerance = Math.Max(a.Profile.Guard, b.Profile.Guard);
                var correlation = 0.0;
                for (var lag = -tolerance; lag <= tolerance; lag++)
                {
                    var c = RankedSeries.AtShift(a.Prepared.Ranked, b.Prepared.Ranked, lag, 60);
                    if (Math.Abs(c) > correlation) correlation = Math.Abs(c);
                }
                var along = SwitchedAlong(a, b, tolerance);
                result._relations[(a.Id, b.Id)] = new Relation(correlation, along, Math.Min(along, SwitchedAlong(b, a, tolerance)) >= 0.8);
            }
        }
        return result;
    }

    private static double SwitchedAlong(Sensor a, Sensor b, int tolerance)
    {
        if (a.States.Transitions.Count == 0) return 0;
        int same = 0, opposite = 0;
        foreach (var t in a.States.Transitions)
        {
            if (b.States.Transitions.Any(u => Math.Abs(u.Cell - t.Cell) <= tolerance && u.Direction == t.Direction)) same++;
            if (b.States.Transitions.Any(u => Math.Abs(u.Cell - t.Cell) <= tolerance && u.Direction == -t.Direction)) opposite++;
        }
        return Math.Max(same, opposite) / (double)a.States.Transitions.Count;
    }
}

/// <summary>Decides which sensor may be named when several of them moved along with the same sound.</summary>
internal static class Confounding
{
    private const int MaxShifts = 400;

    public static void Resolve(Feature feature, Span<Pair> pairs, SensorRelations relations, List<SensorGroup> groups)
    {
        var related = new List<Pair>();
        foreach (var p in pairs)
            if (p.Result.OwnLevel >= EvidenceLevel.Weak) related.Add(p);
        // A short recording is too little to take sensors apart that moved together, and which of them just reaches the limit is chance. All of them stay possible.
        var tooShort = feature.Raw.Length < FamilyAnalysis.MinCorrelationSamples;
        if (tooShort && related.Count > 0)
            foreach (var p in pairs)
                if (p.Assessable && p.Sensor.Varied && !related.Contains(p) && related.Any(q => q.Result.OwnLevel >= EvidenceLevel.Weak && (relations[p.Sensor, q.Sensor].Overlaps || relations[q.Sensor, p.Sensor].Overlaps))) related.Add(p);
        if (related.Count < 2) return;

        // Two sensors that go with the same sound compete for it, however little they resemble each other: a game that starts
        // once raises both, and what they do later need not agree.
        var partners = related.ToDictionary(p => p, p => related.Where(q => q != p).ToList());
        var separable = new HashSet<Pair>();
        foreach (var p in related)
        {
            if (partners[p].Count == 0 || IsSeparable(feature, p, partners[p], relations) && !tooShort) separable.Add(p);
        }

        // Both can explain a share that the other does not and still differ widely in how much. When one is left with next to
        // nothing once the other is known, it only came along.
        foreach (var p in separable.ToList())
        {
            var stronger = partners[p].Where(q => separable.Contains(q) && Partial(q) >= 0.5 && Partial(q) >= 3 * Partial(p)).MaxBy(Partial);
            if (stronger is null) continue;
            separable.Remove(p);
        }

        // With many related sensors each is nearly a combination of the others, which hides even a clear winner: the one that
        // keeps its connection when all others are taken into account, while they lose theirs.
        if (separable.Count == 0 && !tooShort && related.MaxBy(Partial) is { } winner && Partial(winner) >= 0.6 && winner.Result.UniquePValue <= 0.05 && winner.Result.UniqueR2 >= 0.05
            && related.All(q => q == winner || Partial(q) <= Partial(winner) / 3 && !relations[winner.Sensor, q.Sensor].SameSwitching))
            separable.Add(winner);

        static double Partial(Pair p) => double.IsNaN(p.Result.PartialSpearman) ? 0 : Math.Abs(p.Result.PartialSpearman);

        var open = related.Where(p => !separable.Contains(p)).ToList();
        foreach (var p in open)
        {
            var explanation = partners[p].Where(separable.Contains).MaxBy(q => q.Result.OwnLevel);
            if (explanation is null) continue;
            // That the sound follows the load was shown with this sensor as well, only that the other one is the reason. So the
            // evidence for "it follows" counts for the other one, too, if that one leaves no doubt of its own.
            if (p.Result.OwnLevel > explanation.Result.Level && Partial(explanation) >= 0.5)
                explanation.Result = explanation.Result with { Level = (EvidenceLevel)Math.Min((int)p.Result.OwnLevel, (int)EvidenceLevel.Moderate), Reason = EvidenceReason.None };
            p.Result = p.Result with
            {
                Level = EvidenceLevel.Inconclusive,
                Reason = EvidenceReason.ExplainedByOtherSensor,
                Basis = EvidenceBasis.None,
                ExplainedBySensorId = explanation.Sensor.Id,
            };
        }
        open.RemoveAll(p => p.Result.ExplainedBySensorId is not null);

        // What is left moved together and cannot be told apart: connected sensors form one group.
        while (open.Count > 0)
        {
            var members = new List<Pair> { open[0] };
            open.RemoveAt(0);
            for (var i = 0; i < members.Count; i++)
            {
                var linked = open.Where(q => partners[members[i]].Contains(q)).ToList();
                members.AddRange(linked);
                open.RemoveAll(linked.Contains);
            }
            if (members.Count < 2) continue;
            var best = members.MaxBy(m => m.Result.OwnLevel)!;
            string[] ids = [.. pairs.ToArray().Where(members.Contains).Select(m => m.Sensor.Id)];
            groups.Add(new SensorGroup(feature.Id, ids, best.Result.OwnLevel, best.Result.Basis));
            foreach (var m in members)
            {
                m.Result = m.Result with
                {
                    Level = EvidenceLevel.Inconclusive,
                    Reason = EvidenceReason.CannotSeparate,
                    Basis = EvidenceBasis.None,
                    GroupSensorIds = [.. ids.Where(id => id != m.Sensor.Id)],
                };
            }
        }
    }

    /// <summary>
    /// Regresses the sound on this sensor and the ones that moved along, each at its own lag. The sensor may be named if
    /// it explains at least 5 % that no other explains, if that is more than a shifted copy would (p at most 0.05), and if
    /// it is not a near copy of the others. Sensors that always switched together are never separable: what is left then
    /// is the difference in their measurement noise.
    /// </summary>
    private static bool IsSeparable(Feature feature, Pair pair, List<Pair> partners, SensorRelations relations)
    {
        var y = feature.Prepared.Detrended;
        var own = AtOwnLag(pair);
        var others = partners.Select(AtOwnLag).ToList();
        var soundLeft = Regression.Residuals(y, others);
        var sensorLeft = Regression.Residuals(own, others);
        var unique = Math.Max(0, Regression.RSquared(y, [own, .. others]) - Regression.RSquared(y, others));
        var inflation = Regression.VarianceInflation([own, .. others], 0);

        var observed = ShiftedCorrelation(sensorLeft, soundLeft, 0);
        int reached = 0, shifts = 0;
        var n = y.Length;
        var minShift = Math.Min(60, n / 8);
        var step = Math.Max(1, (n - 2 * minShift) / MaxShifts);
        for (var s = minShift; s <= n - minShift; s += step)
        {
            var c = ShiftedCorrelation(sensorLeft, soundLeft, s);
            if (double.IsNaN(c)) continue;
            shifts++;
            if (Math.Abs(c) >= Math.Abs(observed)) reached++;
        }
        var p = double.IsNaN(observed) ? 1 : (1.0 + reached) / (1 + shifts);
        pair.Result = pair.Result with
        {
            UniqueR2 = unique,
            UniquePValue = p,
            VarianceInflation = inflation,
            PartialSpearman = Correlation.Spearman(sensorLeft, soundLeft),
        };
        return unique >= 0.05 && p <= 0.05 && inflation < 5 && !partners.Any(q => relations[pair.Sensor, q.Sensor].SameSwitching);
    }

    /// <summary>The detrended sensor moved by its lag so that it lines up with the sound it goes with.</summary>
    private static double[] AtOwnLag(Pair pair)
    {
        var lag = pair.Result.Correlation is { Computed: true } c ? c.Lag : 0;
        var source = pair.Sensor.Prepared.Detrended;
        var moved = new double[source.Length];
        for (var i = 0; i < moved.Length; i++)
            moved[i] = i - lag >= 0 && i - lag < source.Length ? source[i - lag] : double.NaN;
        return moved;
    }

    /// <summary>Pearson correlation of two residual series, one of them moved circularly.</summary>
    private static double ShiftedCorrelation(double[] a, double[] b, int shift)
    {
        double n = 0, sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var j = i + shift;
            if (j >= b.Length) j -= b.Length;
            if (double.IsNaN(a[i]) || double.IsNaN(b[j])) continue;
            n++;
            sa += a[i];
            sb += b[j];
            saa += a[i] * a[i];
            sbb += b[j] * b[j];
            sab += a[i] * b[j];
        }
        var va = n * saa - sa * sa;
        var vb = n * sbb - sb * sb;
        return va > 1e-12 * n * saa && vb > 1e-12 * n * sbb ? (n * sab - sa * sb) / Math.Sqrt(va) / Math.Sqrt(vb) : double.NaN;
    }
}
