using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Analysis.Tests;

/// <summary>The rules that lead from a proven connection to a source: timing, who worked alone, which disk can be heard.</summary>
public class SourceRuleTests
{
    private const int Rate = Audio.Rate;
    private const double Seconds = 240;

    private static AnalysisReport Analyse(TelemetrySeries telemetry, params float[][] parts) => Analyse(telemetry, [], parts);

    private static AnalysisReport Analyse(TelemetrySeries telemetry, IReadOnlyList<SessionSegment> segments, float[][] parts)
    {
        var c = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(Rate), Signals.Mix([.. parts, Signals.PinkNoise(Rate, Seconds, -62, 5)]));
        return new SessionAnalyzer().Analyze(new SessionData
        {
            Manifest = new SessionManifest { Id = Guid.NewGuid(), Origin = DataOrigin.Simulated, DurationSeconds = Seconds }, Features = c.ToFeatureSeries(), Spectrogram = c.ToSpectrogram(), Envelope = c.ToEnvelope(), Telemetry = telemetry, Segments = segments,
        }, new AnalysisOptions(), TestContext.Current.CancellationToken);
    }

    /// <summary>Real work does not come at regular intervals, and regular switching proves less.</summary>
    private static bool Busy(double t) => t is (>= 19 and < 47) or (>= 66 and < 84) or (>= 101 and < 139) or (>= 154 and < 170) or (>= 189 and < 223);
    private static TelemetrySeries Gpu() => new SyntheticSeriesBuilder(Seconds).Sensor("gpu", SensorRole.GpuPower, SensorKind.Power, t => Busy(t) ? 220 : 20, 0.5).Telemetry();
    private static float[] Hiss(double low, double high, double db) => Signals.ShapedNoise(Rate, Seconds, db, 7, hz => hz > low && hz < high ? 1 : 1e-9);

    /// <summary>First-order lag, as of something that has to warm up.</summary>
    private static Func<double, double> Slow(double seconds, double quietDb)
    {
        var state = 0.0;
        var last = 0.0;
        return t =>
        {
            state += ((Busy(t) ? 1 : 0) - state) * Math.Min(1, (t - last) / seconds);
            last = t;
            return quietDb * (1 - state);
        };
    }

    private static NoiseSource? Named(AnalysisReport r) => r.Headline.Key == "analysis.headline.source" ? r.Findings.First(f => f.Severity >= FindingSeverity.Notice && f.PossibleSources.Count > 0 && f.PossibleSources[0].Support >= SupportLevel.Moderate).PossibleSources[0].Source : null;

    [Fact]
    public void High_hiss_that_jumps_with_the_load_comes_from_coils()
    {
        var report = Analyse(Gpu(), Signals.WithGain(Hiss(3500, 9000, -45), Rate, t => Busy(t) ? 0 : -30));
        Assert.Equal(NoiseSource.GpuElectronics, Named(report));
        Assert.Contains(report.Findings.SelectMany(f => f.PossibleSources).SelectMany(s => s.Reasons), r => r.Key == "analysis.reason.atOnce");
    }

    [Fact]
    public void Rushing_that_swells_after_the_load_comes_from_a_fan()
    {
        var report = Analyse(Gpu(), Signals.WithGain(Hiss(250, 2500, -40), Rate, Slow(9, -18)));
        Assert.Equal(NoiseSource.UnspecifiedFan, Named(report));
        Assert.Contains(report.Findings.SelectMany(f => f.PossibleSources).SelectMany(s => s.Reasons), r => r.Key == "analysis.reason.delayed");
    }

    private static TelemetrySeries Disks(params (Func<double, double> Activity, bool? Spins, double? Rpm)[] disks)
    {
        var b = new SyntheticSeriesBuilder(Seconds);
        for (var i = 0; i < disks.Length; i++) b.Sensor($"disk{i}", SensorRole.DiskActivity, SensorKind.Load, disks[i].Activity, 0.5);
        var t = b.Telemetry();
        return new TelemetrySeries { Time = t.Time, Values = t.Values, Sensors = [.. t.Sensors.Select((s, i) => s with { IsSpinningDisk = disks[i].Spins, SpindleRpm = disks[i].Rpm })] };
    }

    private static float[] Seeks() => Signals.WithGain(Signals.Bursts(Rate, Seconds, Signals.PoissonTimes(Seconds, 25, 4), 0.006, -22, 3), Rate, t => Busy(t) ? 0 : -60);

    [Theory]
    [InlineData(true, NoiseSource.HardDisk)]
    [InlineData(null, NoiseSource.HardDisk)]
    [InlineData(false, null)]
    public void Only_a_disk_with_platters_can_be_heard(bool? spins, NoiseSource? expected)
    {
        var report = Analyse(Disks((t => Busy(t) ? 95 : 1, spins, null)), Seeks());
        Assert.Equal(expected, Named(report));
        if (spins == false) Assert.DoesNotContain(report.Findings.SelectMany(f => f.PossibleSources), s => s.Source == NoiseSource.HardDisk);
        // As long as Windows does not know what kind of disk it is, the report says so.
        if (spins is null) Assert.Contains(report.Findings.SelectMany(f => f.PossibleSources).SelectMany(s => s.Against), a => a.Key == "analysis.against.noDisk");
    }

    /// <summary>The knocks of the heads are plainly heard, but the level is an average over time and hardly rises.</summary>
    [Theory]
    [InlineData(true, NoiseSource.HardDisk)]
    [InlineData(false, null)]
    public void Seeks_that_hardly_raise_the_level_are_still_the_disk(bool spins, NoiseSource? expected)
    {
        var report = Analyse(Disks((t => Busy(t) ? 95 : 1, spins, null)), Seeks(), Signals.PinkNoise(Rate, Seconds, -43.5, 8));
        Assert.DoesNotContain(report.Findings, f => f.Metrics.TryGetValue("range_db", out var range) && range > 5);
        Assert.Equal(expected, Named(report));
    }

    /// <summary>In most PCs disk 0 is a solid-state drive and the noisy one comes second.</summary>
    [Fact]
    public void The_disk_that_turns_is_compared_not_the_first_one()
    {
        var report = Analyse(Disks((t => t % 30 < 9 ? 100 : 0, false, null), (t => Busy(t) ? 95 : 1, true, null)), Seeks());
        Assert.Equal(NoiseSource.HardDisk, Named(report));
    }

    [Theory]
    [InlineData(5400.0, SupportLevel.Moderate)]
    [InlineData(null, SupportLevel.Weak)]
    public void A_hum_at_the_speed_of_the_disk_points_to_it(double? rpm, SupportLevel expected)
    {
        var report = Analyse(Disks((t => 3 + t % 2, rpm is null ? null : true, rpm)), Signals.Sine(Rate, Seconds, 90, -35));
        var tone = report.Findings.First(f => Math.Abs((f.FrequencyHz ?? 0) - 90) < 1);
        Assert.Equal(expected, tone.PossibleSources.Single(s => s.Source == NoiseSource.HardDisk).Support);
    }

    private static TelemetrySeries Both(Func<double, bool> gpu, Func<double, bool> cpu) => new SyntheticSeriesBuilder(Seconds)
        .Sensor("gpu", SensorRole.GpuPower, SensorKind.Power, t => gpu(t) ? 220 : 20, 0.5).Sensor("cpu", SensorRole.CpuPower, SensorKind.Power, t => cpu(t) ? 140 : 15, 0.5).Telemetry();
    private static bool G(double t) => t is (>= 14 and < 41) or (>= 75 and < 97) or (>= 118 and < 149) or (>= 197 and < 219);
    private static bool C(double t) => t is (>= 29 and < 58) or (>= 88 and < 109) or (>= 160 and < 187) or (>= 208 and < 232);

    [Theory]
    [InlineData("gpu", NoiseSource.GpuElectronics)]
    [InlineData("cpu", NoiseSource.CpuPowerDelivery)]
    [InlineData("either", NoiseSource.PowerSupplyElectronics)]
    public void Who_is_heard_while_working_alone_settles_the_question(string who, NoiseSource expected)
    {
        var tone = Signals.WithGain(Signals.FromFrequency(Rate, Seconds, -42, t => 6200 + 12 * Math.Sin(t)), Rate, t => (who == "gpu" ? G(t) : who == "cpu" ? C(t) : G(t) || C(t)) ? 0 : -45);
        Assert.Equal(expected, Named(Analyse(Both(G, C), tone)));
    }

    [Fact]
    public void Parts_that_always_work_together_stay_a_choice()
    {
        var tone = Signals.WithGain(Signals.FromFrequency(Rate, Seconds, -42, t => 6200 + 12 * Math.Sin(t)), Rate, t => Busy(t) ? 0 : -45);
        var report = Analyse(Both(Busy, Busy), tone);
        Assert.Equal("analysis.headline.sources", report.Headline.Key);
        Assert.Equal([NoiseSource.GpuElectronics, NoiseSource.CpuPowerDelivery, NoiseSource.PowerSupplyElectronics],
            report.Findings.First(f => f.FrequencyHz > 6000).PossibleSources.Where(s => s.Support >= SupportLevel.Moderate).Select(s => s.Source).Order());
    }

    /// <summary>Every fan has soft tones in its rush. Only one that stands out is worth a remark.</summary>
    [Theory]
    [InlineData(-65, false)]
    [InlineData(-52, true)]
    public void Soft_blade_tones_are_normal_clear_ones_are_not(double toneDb, bool reported)
    {
        var report = Analyse(Gpu(), Signals.Sine(Rate, Seconds, 150, toneDb));
        Assert.Equal(reported, report.Findings.Any(f => f.Severity >= FindingSeverity.Notice && f.FrequencyHz is > 145 and < 155));
        if (reported) return;
        // It is not hidden either: the report says that it can be heard.
        Assert.Equal("analysis.headline.normal", report.Headline.Key);
        Assert.Equal(SoundState.Normal, report.State);
        var nothing = report.Findings.Single(f => f.Kind == FindingKind.NothingNotable);
        Assert.Equal("analysis.nothing.usual", nothing.Summary.Key);
        Assert.Contains(nothing.Evidence, e => e.Label.Key == "analysis.ev.softTone");
    }

    [Theory]
    [InlineData(-3, false)]
    [InlineData(-12, true)]
    public void A_little_more_rush_under_load_is_normal(double quietDb, bool reported)
    {
        var report = Analyse(Gpu(), Signals.WithGain(Hiss(250, 2500, -40), Rate, Slow(9, quietDb)));
        Assert.Equal(reported, Named(report) == NoiseSource.UnspecifiedFan);
        if (!reported) Assert.StartsWith("analysis.headline.nothing", report.Headline.Key, StringComparison.Ordinal);
    }

    /// <summary>The headline used to say "0.3 dB louder" where the finding was a new tone.</summary>
    [Fact]
    public void A_guided_test_with_a_new_tone_talks_about_the_tone()
    {
        var segments = Enumerable.Range(0, 6).Select(i => new SessionSegment
        {
            Id = $"s{i}", Condition = i % 2 == 0 ? "idle" : "load", Label = LocalizedText.Literal(i % 2 == 0 ? "idle" : "load"), Start = i * 40, End = (i + 1) * 40, Repeat = i / 2,
        }).ToList();
        var tone = Signals.WithGain(Signals.Sine(Rate, Seconds, 1500, -72), Rate, t => (int)(t / 40) % 2 == 1 ? 0 : -60);
        var report = Analyse(Gpu(), segments, [tone]);
        Assert.Contains(report.Comparisons.Single().Tones, t => t.OnlyInB);
        Assert.NotEqual("analysis.headline.louder", report.Headline.Key);
        Assert.NotEqual("analysis.headline.quieter", report.Headline.Key);
    }

    /// <summary>Soft tones that come and go can be found in any PC. They are no reason to alarm anybody.</summary>
    [Fact]
    public void A_brief_soft_tone_is_nothing_to_report()
    {
        var soft = Signals.WithGain(Signals.Sine(Rate, Seconds, 760, -80), Rate, t => t is > 100 and < 109 ? 0 : -80);
        Assert.Equal("analysis.headline.nothing", Analyse(Gpu(), soft).Headline.Key);
        var clear = Signals.WithGain(Signals.Sine(Rate, Seconds, 760, -58), Rate, t => t is > 100 and < 109 ? 0 : -80);
        Assert.Equal("analysis.headline.unexplained", Analyse(Gpu(), clear).Headline.Key);
    }

    private static SoundTraits Heard(params float[][] parts)
    {
        var c = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(Rate), Signals.Mix([.. parts, Signals.PinkNoise(Rate, 40, -66, 5)]));
        return new SessionAnalyzer().Analyze(new SessionData { Manifest = new SessionManifest { Id = Guid.NewGuid() }, Features = c.ToFeatureSeries(), Spectrogram = c.ToSpectrogram(), Envelope = c.ToEnvelope() },
            new AnalysisOptions(), TestContext.Current.CancellationToken).Traits;
    }

    /// <summary>The seeks of a busy disk follow each other so quickly that no single one stands alone.</summary>
    [Fact]
    public void Dense_irregular_clicking_is_heard_and_a_buzz_is_not_mistaken_for_it()
    {
        Assert.True(Heard(Signals.Bursts(Rate, 40, Signals.PoissonTimes(40, 18, 4), 0.005, -28, 3)).HasFlag(SoundTraits.IrregularClicks));
        var buzz = Signals.WithGain(Signals.PinkNoise(Rate, 40, -38, 8), Rate, t => -14 * (1 - Math.Pow(Math.Abs(Math.Sin(Math.PI * 50 * t)), 6)));
        Assert.False(Heard(buzz).HasFlag(SoundTraits.IrregularClicks));
    }

    [Theory]
    [InlineData(58.7, 0)] // a motor turns a little slower than the grid
    [InlineData(49, 98)] // the clock of the recorder is off by two percent
    public void Hum_need_not_be_exactly_on_the_grid(double first, double second)
    {
        var tone = Signals.Sine(Rate, 40, first, -30);
        Assert.True((second > 0 ? Heard(tone, Signals.Sine(Rate, 40, second, -36)) : Heard(tone)).HasFlag(SoundTraits.Hum));
        Assert.False(Heard(Signals.Sine(Rate, 40, 77, -30)).HasFlag(SoundTraits.Hum));
    }

    /// <summary>The top of a result has to say why, what speaks against it and what to do, for a finding as well as for an all-clear.</summary>
    [Fact]
    public void Key_points_belong_to_the_headline()
    {
        var report = Analyse(Disks((t => Busy(t) ? 95 : 1, null, null)), Seeks());
        var points = KeyPoints.Of(report);
        var main = report.Findings.First(f => f.Severity >= FindingSeverity.Notice);
        Assert.Equal(main.PossibleSources[0].Reasons.Take(3), points.Why);
        Assert.Contains(points.Caution, c => c.Key == "analysis.against.noDisk");
        Assert.NotEmpty(points.Next);
        var calm = KeyPoints.Of(Analyse(Gpu()));
        Assert.StartsWith("analysis.nothing.", Assert.Single(calm.Why).Key, StringComparison.Ordinal);
        Assert.NotEmpty(calm.Next);
    }

    /// <summary>Voices change the level as well. A load that happens to come along with them says nothing about a fan.</summary>
    [Fact]
    public void Voices_during_the_load_do_not_make_a_fan()
    {
        var voices = Signals.WithGain(Signals.PinkNoise(Rate, Seconds, -38, 9), Rate, t => Busy(t) ? 12 * Math.Sin(2 * Math.PI * 4 * t) - 8 : -45);
        Assert.NotEqual("analysis.headline.source", Analyse(Gpu(), voices).Headline.Key);
    }
}