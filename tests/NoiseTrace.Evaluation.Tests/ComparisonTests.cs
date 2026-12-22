using NoiseTrace.Core.Analysis;

namespace NoiseTrace.Evaluation.Tests;

/// <summary>
/// The comparison of versions up to 0.11.0 counted a case to which a measure does not apply as a miss. A version that named more parts, a smaller
/// share of them wrong, was called worse. These tests keep every way in which denominators can differ apart.
/// </summary>
public class ComparisonTests
{
    private static readonly Share? Missing = null, NotApplicable = Share.NotApplicable, Hit = Share.Hit, Miss = Share.Miss;

    private static List<PairedCase> Cases(params (int Count, Share? Then, Share? Now)[] groups) =>
        [.. groups.SelectMany((g, i) => Enumerable.Range(0, g.Count).Select(k => new PairedCase($"{i}-{k}", $"{i}-{k}", g.Then, g.Now)))];

    [Fact]
    public void Same_denominator_and_different_hits_is_the_exact_sign_test()
    {
        // Of 40 cases 14 became right and 2 wrong.
        var r = PairedStatistics.Compare(Cases((14, Miss, Hit), (2, Hit, Miss), (10, Hit, Hit), (14, Miss, Miss)), good: true, dependsOnAnswer: false);
        Assert.Equal((12, 40, 24, 40), ((int)r.Then.Hits, (int)r.Then.Of, (int)r.Now.Hits, (int)r.Now.Of));
        Assert.Equal((14, 2), (r.Gained, r.Lost));
        Assert.Equal(0.3, r.Difference, 9);
        Assert.Equal(Direction.Better, r.Direction);
        // Sixteen changed cases are too many for all combinations; the drawn ones must agree with the sign test, 2 * (1 + 16 + 120) / 2^16.
        Assert.Equal(Scoring.SignTest(14, 2), r.P, 0.002);
        Assert.True(r.Low > 0 && r.High < 0.5);
    }

    [Theory]
    [InlineData(8, 0)]
    [InlineData(6, 1)]
    [InlineData(5, 5)]
    [InlineData(9, 4)]
    public void Few_changes_give_exactly_the_sign_test(int gained, int lost)
    {
        var r = PairedStatistics.Compare(Cases((gained, Miss, Hit), (lost, Hit, Miss), (12, Hit, Hit), (12, Miss, Miss)), true, false);
        Assert.Equal(gained == lost ? 1 : Scoring.SignTest(gained, lost), r.P, 12);
    }

    /// <summary>"13 % wrong among 56 names" and "10 % wrong among 73 names" have seven errors each. The old rule said: no change.</summary>
    [Fact]
    public void Different_denominators_and_the_same_number_of_hits_is_a_change_of_the_rate()
    {
        var r = PairedStatistics.Compare(Cases((6, Hit, Hit), (1, Hit, Miss), (1, NotApplicable, Hit), (49, Miss, Miss), (16, NotApplicable, Miss), (80, NotApplicable, NotApplicable)), good: false, dependsOnAnswer: true);
        Assert.Equal((7, 56, 7, 73), ((int)r.Then.Hits, (int)r.Then.Of, (int)r.Now.Hits, (int)r.Now.Of));
        Assert.Equal(Direction.Better, r.Direction);
        Assert.Equal((56, 0, 17), (r.InBoth, r.OnlyThen, r.OnlyNow));
        // The difference is small, and the statistics must not make more of it.
        Assert.Equal(Backing.Observed, r.Backing);
    }

    /// <summary>The case the owner asked about: 6 of 44 (14 %) became 7 of 60 (12 %) and was called worse.</summary>
    [Fact]
    public void A_better_rate_with_more_errors_in_number_is_better_and_says_so()
    {
        var r = PairedStatistics.Compare(Cases((6, Hit, Hit), (1, NotApplicable, Hit), (38, Miss, Miss), (15, NotApplicable, Miss)), good: false, dependsOnAnswer: true);
        Assert.Equal((6, 44, 7, 60), ((int)r.Then.Hits, (int)r.Then.Of, (int)r.Now.Hits, (int)r.Now.Of));
        Assert.Equal(Direction.Better, r.Direction);
        Assert.True(r.CountGoesTheOtherWay);
    }

    /// <summary>1 of 20 wrong became 0 of 27. That is better in these cases and evidence of nothing: it hangs on a single name.</summary>
    [Fact]
    public void One_error_less_is_no_evidence_however_many_names_were_added()
    {
        var r = PairedStatistics.Compare(Cases((1, Hit, NotApplicable), (19, Miss, Miss), (8, NotApplicable, Miss), (30, NotApplicable, NotApplicable)), good: false, dependsOnAnswer: true);
        Assert.Equal((1, 20, 0, 27), ((int)r.Then.Hits, (int)r.Then.Of, (int)r.Now.Hits, (int)r.Now.Of));
        Assert.Equal((Direction.Better, Backing.Observed), (r.Direction, r.Backing));
        Assert.True(r.P > 0.3);
    }

    /// <summary>A real drop is still found: 21 of 58 names were wrong, then 7 of 60.</summary>
    [Fact]
    public void A_clear_drop_of_the_rate_is_found()
    {
        var r = PairedStatistics.Compare(Cases((6, Hit, Hit), (8, Hit, Miss), (7, Hit, NotApplicable), (1, NotApplicable, Hit), (28, Miss, Miss), (9, Miss, NotApplicable), (17, NotApplicable, Miss)), good: false, dependsOnAnswer: true);
        Assert.Equal((21, 58, 7, 60), ((int)r.Then.Hits, (int)r.Then.Of, (int)r.Now.Hits, (int)r.Now.Of));
        Assert.True(r.P < 0.005 && r.High < -0.05);
    }

    [Fact]
    public void A_worse_rate_with_fewer_errors_in_number_is_worse_and_says_so()
    {
        // 10 of 80 wrong became 6 of 20 wrong: the version hardly dares to name anything any more.
        var r = PairedStatistics.Compare(Cases((6, Hit, Hit), (4, Hit, NotApplicable), (14, Miss, Miss), (56, Miss, NotApplicable)), good: false, dependsOnAnswer: true);
        Assert.Equal((10, 80, 6, 20), ((int)r.Then.Hits, (int)r.Then.Of, (int)r.Now.Hits, (int)r.Now.Of));
        Assert.Equal(Direction.Worse, r.Direction);
        Assert.True(r.CountGoesTheOtherWay);
    }

    [Fact]
    public void Versions_that_answer_different_cases_cannot_be_compared()
    {
        var r = PairedStatistics.Compare(Cases((20, Hit, NotApplicable), (20, NotApplicable, Miss)), good: true, dependsOnAnswer: true);
        Assert.Equal(Backing.NotComparable, r.Backing);
        Assert.Contains("no case in common", r.Reason);
        // The numbers themselves stay visible.
        Assert.Equal((20.0, 20.0), (r.Then.Of, r.Now.Of));
    }

    [Fact]
    public void Missing_cases_are_neither_misses_nor_part_of_the_denominator()
    {
        var r = PairedStatistics.Compare(Cases((10, Hit, Hit), (10, Miss, Miss), (30, Missing, Hit), (5, Miss, Missing)), true, false);
        Assert.Equal((20, 30, 5), (r.Common, r.MissingThen, r.MissingNow));
        Assert.Equal((10, 20, 10, 20), ((int)r.Then.Hits, (int)r.Then.Of, (int)r.Now.Hits, (int)r.Now.Of));
        Assert.Equal((Backing.Same, Direction.None), (r.Backing, r.Direction));
        Assert.Equal(Backing.NotComparable, PairedStatistics.Compare(Cases((30, Missing, Hit), (5, Miss, Missing)), true, false).Backing);
    }

    [Fact]
    public void Zero_denominators_give_no_rate_and_no_verdict()
    {
        foreach (var r in new[]
                 {
                     PairedStatistics.Compare(Cases((25, NotApplicable, NotApplicable)), true, true), PairedStatistics.Compare(Cases((25, NotApplicable, Hit)), true, true),
                     PairedStatistics.Compare(Cases((25, Hit, NotApplicable)), true, true), PairedStatistics.Compare([], true, false),
                 })
        {
            Assert.Equal(Backing.NotComparable, r.Backing);
            Assert.True(double.IsNaN(r.Difference) && double.IsNaN(r.P));
            Assert.NotNull(r.Reason);
        }
    }

    /// <summary>Whoever names nothing makes no wrong statement. That must not look like a perfect result.</summary>
    [Fact]
    public void A_version_that_refuses_every_case_is_not_better_at_naming()
    {
        var before = Outcomes(60, i => i < 40 ? Named(i, right: i < 30) : Refused(i));
        var after = Outcomes(60, Refused);
        var rows = Compared(before, after);
        Assert.Equal(Backing.NotComparable, rows["Wrong among all headlines that name something"].Backing);
        Assert.Equal(Direction.Worse, rows["Right part named"].Direction);
        Assert.Equal(Direction.Worse, rows["Refused, although the source could be named"].Direction);
        Assert.Equal(Direction.Lower, rows[ResultWriter.CandidatesName].Direction);
    }

    /// <summary>Listing everything that could make a noise "covers" the source without knowing anything.</summary>
    [Fact]
    public void Many_more_candidates_are_named_as_the_reason_for_a_better_coverage()
    {
        NoiseSource[] everything = [NoiseSource.GpuFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.Pump, NoiseSource.HardDisk];
        var before = Outcomes(40, i => Named(i, right: i < 20));
        var after = Outcomes(40, i => Named(i, right: i < 20) with { Offered = everything });
        var rows = Compared(before, after);
        Assert.Equal(Direction.Better, rows[ResultWriter.CoverageName].Direction);
        Assert.Contains("candidates per report", rows[ResultWriter.CoverageName].Reason);
        Assert.Equal(Direction.Worse, rows["Fitting ones among all candidates"].Direction);
        Assert.Equal(5, rows[ResultWriter.CandidatesName].Now.Rate, 9);
    }

    [Fact]
    public void Very_small_samples_give_numbers_but_no_conclusion()
    {
        var r = PairedStatistics.Compare(Cases((4, Miss, Hit), (1, Hit, Hit)), true, false);
        Assert.Equal((Backing.TooFew, Direction.Better), (r.Backing, r.Direction));
        Assert.True(double.IsNaN(r.Low));
        // Five changed cases can never fall below 0.05, however they turn out.
        Assert.Equal(Backing.Observed, PairedStatistics.Compare(Cases((5, Miss, Hit), (40, Hit, Hit)), true, false).Backing);
        Assert.Equal(Backing.Hint, PairedStatistics.Compare(Cases((6, Miss, Hit), (40, Hit, Hit)), true, false).Backing);
    }

    /// <summary>Nine cases made of the same recording are one observation, not nine.</summary>
    [Fact]
    public void Cases_of_the_same_recording_count_once()
    {
        List<PairedCase> Same(bool grouped) => [.. Enumerable.Range(0, 30).Select(i => new PairedCase($"c{i}", grouped && i < 9 ? "recording" : $"c{i}", i < 9 ? Miss : Hit, Hit))];
        var alone = PairedStatistics.Compare(Same(false), true, false);
        var grouped = PairedStatistics.Compare(Same(true), true, false);
        Assert.Equal(alone.Difference, grouped.Difference, 9);
        Assert.Equal((Backing.Hint, Backing.Observed), (alone.Backing, grouped.Backing));
        Assert.Equal((22, 1), (grouped.Clusters, grouped.Changed));
        Assert.Equal(1, grouped.P);

        var (lowAlone, highAlone) = PairedStatistics.Interval([.. Same(false).Select(c => (c.Cluster, c.Then!.Value))]);
        var (low, high) = PairedStatistics.Interval([.. Same(true).Select(c => (c.Cluster, c.Then!.Value))]);
        Assert.True(high - low > 1.2 * (highAlone - lowAlone));
        var (wilsonLow, wilsonHigh) = Scoring.Wilson(21, 30);
        Assert.Equal((wilsonLow, wilsonHigh), (100 * lowAlone, 100 * highAlone));
    }

    /// <summary>Under equal versions the test must not find differences more often than it says, also when the answers decide which cases count.</summary>
    [Fact]
    public void Equal_versions_are_rarely_called_different()
    {
        var random = new Random(4);
        Share? Draw() => random.NextDouble() < 0.55 ? random.NextDouble() < 0.2 ? Hit : Miss : NotApplicable;
        const int trials = 300;
        var found = Enumerable.Range(0, trials).Count(_ => PairedStatistics.Compare([.. Enumerable.Range(0, 24).Select(i => new PairedCase($"{i}", $"{i}", Draw(), Draw()))], false, true).P < 0.05);
        Assert.InRange(found, 0, trials * 0.08);
    }

    [Fact]
    public void Many_comparisons_at_once_need_more_than_one_lucky_row()
    {
        var hint = PairedStatistics.Compare(Cases((6, Miss, Hit), (40, Hit, Hit)), true, false);
        var nothing = PairedStatistics.Compare(Cases((5, Miss, Hit), (4, Hit, Miss), (40, Hit, Hit)), true, false);
        var clear = PairedStatistics.Compare(Cases((14, Miss, Hit), (40, Hit, Hit)), true, false);
        var table = PairedStatistics.Correct([hint, clear, .. Enumerable.Repeat(nothing, 20)]);
        Assert.Equal((Backing.Hint, Backing.Supported), (table[0].Backing, table[1].Backing));
        Assert.Equal(Backing.Supported, PairedStatistics.Correct([hint])[0].Backing);
    }

    /// <summary>Every measure has to say rightly whether the answers decide which cases count: a wrong flag brings the old mistake back.</summary>
    [Fact]
    public void Measures_know_whether_their_denominator_depends_on_the_answers()
    {
        // The same cases, once answered as confidently as possible and once not at all.
        var (bold, silent) = (AllKinds(i => Named(i, right: true)), AllKinds(Refused));
        foreach (var m in ResultWriter.AllMeasures())
        {
            var differs = bold.Zip(silent).Any(p => m.Of(p.First).Applies != m.Of(p.Second).Applies);
            Assert.True(differs == m.DependsOnAnswer, m.Name);
        }
        List<Outcome> AllKinds(Func<int, Outcome> answer) => [.. Enum.GetValues<ExpectedAnswer>().SelectMany(e => Outcomes(3, answer).Select(o => o with { Case = o.Case with { Expected = e } }))];
    }

    [Theory]
    [InlineData("", 0, 0)]
    [InlineData("1", 1, 1)]
    [InlineData("0", 0, 1)]
    [InlineData("2/3", 2, 3)]
    [InlineData("4/1", 4, 1)]
    public void Cells_keep_not_applicable_and_miss_apart(string cell, double hits, double of)
    {
        Assert.Equal(new Share(hits, of), Share.Parse(cell));
        Assert.Equal(cell, new Share(hits, of).ToString());
    }

    [Fact]
    public void Cases_that_share_a_recording_or_differ_by_seed_only_belong_together()
    {
        EvaluationCase Case(string id, params string[] recordings) => Example(0) with { Id = id, Kind = recordings.Length > 0 ? EvidenceKind.Hybrid : EvidenceKind.Simulated, Recordings = recordings };
        var groups = Clusters.Of([Case("a", "x"), Case("b", "y"), Case("c", "x", "y"), Case("d", "z"), Case("tick/late/1"), Case("tick/late/2"), Case("tick/noisy/1"), Case("alone"),
            Example(0) with { Id = "old", Kind = EvidenceKind.Hybrid, Description = "Something. [z]" }], id => id == "q" ? "z" : null);
        Assert.True(groups[0] == groups[1] && groups[1] == groups[2]);
        Assert.Equal(groups[3], groups[8]);
        Assert.Equal(groups[4], groups[5]);
        Assert.Equal(5, groups.Distinct().Count());
        // Two recordings by the same person are not independent either.
        Assert.Single(Clusters.Of([Case("a", "x"), Case("b", "y")], _ => "one person").Distinct());
    }

    // ------------------------------------------------------------------ made-up results

    private static EvaluationCase Example(int i) => new()
    {
        Id = $"case-{i}", Group = CaseGroup.SingleSource, Kind = EvidenceKind.Simulated, Split = DataSplit.Development, Description = "Made up.", Expected = ExpectedAnswer.Source,
        TrueSources = [NoiseSource.GpuFan], AcceptableSources = [NoiseSource.GpuFan], Character = SoundCharacter.LowTone, Render = () => throw new NotSupportedException(),
    };

    private static List<Outcome> Outcomes(int n, Func<int, Outcome> answer) => [.. Enumerable.Range(0, n).Select(answer)];
    private static Outcome Refused(int i) => new() { Case = Example(i), Answer = Answer.Undetermined, Verdict = Verdict.Missed, Headline = "", Heard = SoundCharacter.LowTone };
    private static Outcome Named(int i, bool right)
    {
        var source = right ? NoiseSource.GpuFan : NoiseSource.HardDisk;
        return new() { Case = Example(i), Answer = Answer.Source, Named = [source], Offered = [source], Verdict = right ? Verdict.RightPart : Verdict.WrongSource, Headline = "", Heard = SoundCharacter.LowTone };
    }

    private static Dictionary<string, PairedResult> Compared(List<Outcome> before, List<Outcome> after)
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-comparison").FullName;
        try
        {
            string Write(string name, List<Outcome> outcomes)
            {
                var path = Path.Combine(folder, name);
                File.WriteAllText(path, ResultWriter.Paired(outcomes));
                return path;
            }
            var tables = Comparison.Compare(Comparison.Table.Read(Write("a.csv", before)), Comparison.Table.Read(Write("b.csv", after)));
            return Assert.Single(tables).Rows.ToDictionary(r => r.Measure.Name, r => r.Result);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
