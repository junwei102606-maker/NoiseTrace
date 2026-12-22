using NoiseTrace.Analysis.Detection;

namespace NoiseTrace.Analysis.Tests;

public class HarmonicTests
{
    private static (HarmonicGroupingResult Groups, ToneTrackingResult Tones, double BinHz) Group(SyntheticSeriesBuilder builder)
    {
        var token = TestContext.Current.CancellationToken;
        var features = builder.Features();
        var tones = ToneTracker.Track(features, cancellationToken: token);
        return (HarmonicGrouper.Group(tones, features.Config.BinHz, cancellationToken: token), tones, features.Config.BinHz);
    }

    private static SyntheticSeriesBuilder Comb(SyntheticSeriesBuilder builder, double fundamental, params int[] numbers)
    {
        foreach (var h in numbers) builder.Tone(h * fundamental, -50 - 20 * Math.Log10(h), 14 - 3 * Math.Log2(h));
        return builder;
    }

    [Fact]
    public void A_comb_becomes_one_family()
    {
        var (groups, _, _) = Group(Comb(new SyntheticSeriesBuilder(20), 120, 1, 2, 3, 4, 5));
        var family = Assert.Single(groups.Families);
        Assert.Equal(120, family.FundamentalHz, 0.02);
        Assert.True(family.FundamentalPresent);
        Assert.Equal(HarmonicPattern.Complete, family.Pattern);
        Assert.Equal([1, 2, 3, 4, 5], family.Members.Select(m => m.Number));
        Assert.True(family.FrequencyLocked);
        Assert.Equal(5, family.Score, 1e-9); // nothing missing: the number of members
        Assert.All(groups.Tracks, t => Assert.Equal(family.GroupId, t.HarmonicGroup));
        Assert.All(groups.Tracks, t => Assert.Equal(120 * t.HarmonicNumber, t.MedianHz, 0.1));
        Assert.Equal(groups.Tracks.Single(t => t.HarmonicNumber == 1).Id, family.StrongestTrackId);
    }

    [Fact]
    public void A_missing_fundamental_is_found()
    {
        var family = Assert.Single(Group(Comb(new SyntheticSeriesBuilder(20), 150, 2, 3, 4, 5)).Groups.Families);
        Assert.Equal(150, family.FundamentalHz, 0.02);
        Assert.False(family.FundamentalPresent);
        Assert.Equal([2, 3, 4, 5], family.Members.Select(m => m.Number));
        // Four members, minus 0.35 for the absent fundamental and 0.25 because it is the fundamental.
        Assert.Equal(3.4, family.Score, 1e-9);
    }

    [Fact]
    public void An_odd_comb_is_recognised()
    {
        var family = Assert.Single(Group(Comb(new SyntheticSeriesBuilder(20), 60, 1, 3, 5, 7)).Groups.Families);
        Assert.Equal(60, family.FundamentalHz, 0.02);
        Assert.Equal(HarmonicPattern.OddOnly, family.Pattern);
        Assert.Equal([1, 3, 5, 7], family.Members.Select(m => m.Number));
    }

    [Fact]
    public void Members_move_together_on_a_ramp()
    {
        double Shaft(double t) => 15 + 10 * t / 60;
        var builder = new SyntheticSeriesBuilder(60)
            .Tone(t => 9 * Shaft(t)).Tone(t => 18 * Shaft(t), _ => -60, 8).Tone(t => 27 * Shaft(t), _ => -65, 5)
            // On average exactly twice the first one, but it does not move: not a member.
            .Tone(9 * 20 * 2 + 37, -58, 9);
        var (groups, _, _) = Group(builder);
        var family = Assert.Single(groups.Families);
        Assert.Equal([1, 2, 3], family.Members.Select(m => m.Number));
        Assert.Equal(180, family.FundamentalHz, 1);
        Assert.False(family.FrequencyLocked);
        Assert.Equal(-1, groups.Tracks.Single(t => Math.Abs(t.MedianHz - 397) < 1).HarmonicGroup);
    }

    [Fact]
    public void A_fixed_tone_at_the_average_of_a_moving_harmonic_does_not_join()
    {
        double Fan(double t) => 150 + 0.5 * t;
        var (groups, _, _) = Group(new SyntheticSeriesBuilder(60).Tone(Fan).Tone(330)); // 2 x 165 = mean of 2 x fan
        Assert.Empty(groups.Families);
    }

    [Fact]
    public void Unrelated_tones_stay_single()
    {
        var builder = new SyntheticSeriesBuilder(20);
        foreach (var hz in (double[])[137, 411.9 + 9, 733, 1021, 2399, 5077]) builder.Tone(hz);
        Assert.Empty(Group(builder).Groups.Families);
    }

    [Fact]
    public void Two_families_are_separated()
    {
        var (groups, _, _) = Group(Comb(Comb(new SyntheticSeriesBuilder(20), 100, 1, 2, 3), 270, 1, 2));
        Assert.Equal(2, groups.Families.Count);
        Assert.Equal([100, 270], groups.Families.Select(f => Math.Round(f.FundamentalHz)).Order());
        Assert.Equal(5, groups.Tracks.Select(t => (t.HarmonicGroup, t.HarmonicNumber)).Distinct().Count());
    }

    [Theory]
    [InlineData(50, new[] { 2, 4, 6 }, true)]
    [InlineData(60, new[] { 2, 4, 6 }, true)]
    [InlineData(50, new[] { 1, 2, 3, 5 }, false)]
    [InlineData(60, new[] { 1, 3, 5 }, false)]
    public void The_mains_grid_is_identified(int grid, int[] multiples, bool evenOnly)
    {
        // The real grid is off by up to about 0.05 %.
        var (_, tones, bin) = Group(Comb(new SyntheticSeriesBuilder(20), grid * 1.0004, multiples));
        var mains = MainsAnalyzer.Analyze(tones, bin);
        Assert.Equal(MainsEvidence.Family, mains.Evidence);
        Assert.Equal(grid, mains.GridHz);
        Assert.Equal(evenOnly, mains.EvenMultiplesOnly);
        Assert.Equal(multiples, mains.Lines.Select(l => l.Multiple));
        Assert.Equal(0.04, mains.GridDeviationPercent, 0.01);
        Assert.False(mains.Ambiguous);
    }

    [Fact]
    public void A_wandering_fan_at_800_rpm_is_not_mains()
    {
        var (_, tones, bin) = Group(new SyntheticSeriesBuilder(60).Tone(t => 120 * (1 + 0.005 * Math.Sin(2 * Math.PI * t / 15))));
        Assert.Equal(MainsEvidence.None, MainsAnalyzer.Analyze(tones, bin).Evidence);
    }

    [Fact]
    public void A_single_line_is_weaker_evidence_and_a_known_grid_excludes_the_other()
    {
        var (_, tones, bin) = Group(new SyntheticSeriesBuilder(20).Tone(120)); // could be a 7200 RPM disk
        Assert.Equal((MainsEvidence.SingleLine, 60), (MainsAnalyzer.Analyze(tones, bin).Evidence, MainsAnalyzer.Analyze(tones, bin).GridHz));
        var known = MainsAnalyzer.Analyze(tones, bin, 50);
        Assert.Equal(MainsEvidence.None, known.Evidence);
        Assert.True(known.GridGiven);
        Assert.Null(known.GridHz);
    }

    [Fact]
    public void Lines_on_both_grids_are_ambiguous()
    {
        var (_, tones, bin) = Group(new SyntheticSeriesBuilder(20).Tone(100).Tone(120));
        Assert.True(MainsAnalyzer.Analyze(tones, bin).Ambiguous);
    }

    [Theory]
    [InlineData(300)]
    [InlineData(900)]
    [InlineData(950)]
    public void A_lone_tone_on_a_high_multiple_is_no_evidence(double hz)
    {
        var (_, tones, bin) = Group(new SyntheticSeriesBuilder(20).Tone(hz));
        Assert.Equal(MainsEvidence.None, MainsAnalyzer.Analyze(tones, bin).Evidence);
    }

    [Fact]
    public void No_tones_no_families()
    {
        Assert.Empty(HarmonicGrouper.Group(ToneTrackingResult.Empty, 2.93, cancellationToken: TestContext.Current.CancellationToken).Families);
        Assert.Equal(MainsEvidence.None, MainsAnalyzer.Analyze(ToneTrackingResult.Empty, 2.93).Evidence);
    }
}
