using NoiseTrace.Analysis.Detection;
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

/// <summary>Whether a sound is unusual, whatever its source is and however sure that is; and rhythms in clicks.</summary>
public class NormalityTests
{
    private const int Rate = Audio.Rate;
    private const double Seconds = 200;

    private static AnalysisReport Analyse(TelemetrySeries telemetry, float[][] parts, IReadOnlyList<SessionSegment>? segments = null)
    {
        var c = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(Rate), Signals.Mix(parts));
        return new SessionAnalyzer().Analyze(new SessionData
        {
            Manifest = new SessionManifest { Id = Guid.NewGuid(), Origin = DataOrigin.Simulated, DurationSeconds = Seconds }, Features = c.ToFeatureSeries(), Spectrogram = c.ToSpectrogram(),
            Envelope = c.ToEnvelope(), Telemetry = telemetry, Segments = segments ?? [],
        }, new AnalysisOptions(), TestContext.Current.CancellationToken);
    }

    private static bool Busy(double t) => t is (>= 19 and < 47) or (>= 66 and < 84) or (>= 101 and < 129) or (>= 144 and < 160) or (>= 176 and < 192);
    private static double Rpm(double t) => 900 + 700 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 67));
    private static float[] Room(double db = -62) => Signals.PinkNoise(Rate, Seconds, db, 5);
    private static float[] Hiss(double low, double high, double db) => Signals.ShapedNoise(Rate, Seconds, db, 7, hz => hz > low && hz < high ? 1 : 1e-9);
    private static TelemetrySeries Pc(bool? spins = true) => Tell(new SyntheticSeriesBuilder(Seconds)
        .Sensor("gpu", SensorRole.GpuPower, SensorKind.Power, _ => 25, 0.5).Sensor("fan", SensorRole.CpuFanRpm, SensorKind.FanRpm, t => Math.Round(Rpm(t)), 0).Sensor("disk", SensorRole.DiskActivity, SensorKind.Load, t => Busy(t) ? 95 : 1, 0.5).Telemetry(), spins);
    private static TelemetrySeries Tell(TelemetrySeries t, bool? spins) => new() { Time = t.Time, Values = t.Values, Sensors = [.. t.Sensors.Select(s => s.Role == SensorRole.DiskActivity ? s with { IsSpinningDisk = spins } : s)] };

    /// <summary>Fans get louder with their speed: by the fan law 50 dB per decade. Nothing is wrong with that, and the report must say so and say what it is.</summary>
    [Fact]
    public void A_healthy_fan_is_named_and_called_normal()
    {
        var rush = Signals.WithGain(Hiss(200, 3000, -45), Rate, t => 50 * Math.Log10(Rpm(t) / 1600) * 0.6);
        var report = Analyse(Pc(false), [rush, Room(-66)]);
        Assert.Equal(SoundState.Normal, report.State);
        Assert.Equal("analysis.headline.normal", report.Headline.Key);
        Assert.All(report.Findings, f => Assert.Equal(FindingSeverity.Info, f.Severity));
        var main = report.Findings.Single(f => f.Id == report.MainFindingId);
        Assert.Equal((FindingKind.NothingNotable, NoiseSource.CpuFan), (main.Kind, main.PossibleSources[0].Source));
        Assert.Equal("analysis.state.normal.fans", report.StateReason!.Key);
    }

    /// <summary>The same fan with something that touches it once per turn is not normal, although the speed never stays the same.</summary>
    /// <param name="another">A second fan of the same kind that changes more and is therefore the one that is compared with the level. This used to end with an exception.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ticking_that_follows_a_changing_fan_is_found_and_unusual(bool another)
    {
        // One tick per turn at the reported speed.
        var times = new List<double>();
        for (double t = 0.5, phase = 0; t < Seconds; t += 1.0 / 2000)
        {
            phase += Rpm(t) / 60 / 2000;
            if (phase >= 1) { phase -= 1; times.Add(t); }
        }
        var ticks = Signals.Bursts(Rate, Seconds, [.. times], 0.004, -26, 3);
        var pc = Pc(false);
        if (another)
        {
            var busier = new SyntheticSeriesBuilder(Seconds).Sensor("fan 2", SensorRole.CpuFanRpm, SensorKind.FanRpm, t => Math.Round(1500 + 1100 * Math.Sin(2 * Math.PI * t / 41)), 0).Telemetry();
            pc = new TelemetrySeries { Time = pc.Time, Sensors = [busier.Sensors[0], .. pc.Sensors], Values = [busier.Values[0], .. pc.Values] };
        }
        var report = Analyse(pc, [ticks, Hiss(200, 3000, -52), Room()]);
        var finding = report.Findings.First(f => f.Kind == FindingKind.PeriodicImpulse);
        Assert.Equal((NoiseSource.CpuFan, SupportLevel.Strong), (finding.PossibleSources[0].Source, finding.PossibleSources[0].Support));
        Assert.Equal(SoundState.Unusual, report.State);
        Assert.True(report.Traits.HasFlag(SoundTraits.RegularClicks));
    }

    [Theory]
    [InlineData(-41, SoundState.Normal)]
    [InlineData(-17, SoundState.WorthWatching)]
    public void The_seeks_of_a_disk_are_normal_until_they_are_loud(double db, SoundState expected)
    {
        var seeks = Signals.WithGain(Signals.Bursts(Rate, Seconds, Signals.PoissonTimes(Seconds, 14, 4), 0.006, db, 3), Rate, t => Busy(t) ? 0 : -60);
        var report = Analyse(Pc(), [seeks, Room(-55)]);
        Assert.True(expected == report.State, string.Join(" | ", report.Findings.Select(f => $"{f.Id} {f.State} {f.Severity} {string.Join(",", f.Metrics.Select(m => $"{m.Key}={m.Value:0.0}"))}")) + " || " + string.Join(" | ", report.Associations.Where(a => a.Role == SensorRole.DiskActivity).Select(a => $"{a.FeatureId} {a.Strength} {a.EventDelta:0.0}")));
        // Known either way: that it is normal does not make the source less certain.
        Assert.Contains(report.Findings, f => f.PossibleSources.Count > 0 && f.PossibleSources[0] is { Source: NoiseSource.HardDisk, Support: >= SupportLevel.Moderate });
    }

    /// <summary>Loud clicks that go on while the disk rests are not the disk, however well some of them fit.</summary>
    [Fact]
    public void Clicks_that_do_not_stop_with_the_disk_are_not_the_disk()
    {
        var pipe = Signals.Bursts(Rate, Seconds, Signals.PoissonTimes(Seconds, 0.6, 9), 0.006, -18, 3);
        var report = Analyse(Pc(), [pipe, Room(-60)]);
        Assert.DoesNotContain(report.Findings.Where(f => f.Kind is FindingKind.Burst or FindingKind.PeriodicImpulse).SelectMany(f => f.PossibleSources), s => s is { Source: NoiseSource.HardDisk, Support: >= SupportLevel.Moderate });
        Assert.NotEqual(SoundState.Unusual, report.State);
    }

    /// <summary>A tone that is as loud three metres away as next to the PC does not come from it, even when it seems to follow a reading.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_room_away_from_the_pc_is_a_background(bool alsoAway)
    {
        const double away = 40;
        SessionSegment Segment(int i, string condition, double start, double end) => new() { Id = $"s{i}", Condition = condition, Label = LocalizedText.Literal(condition), Start = start, End = end };
        var segments = new[] { Segment(0, SessionConditions.Environment, 0, away), Segment(1, SessionConditions.Idle, 42, 95), Segment(2, SessionConditions.Active, 97, 150), Segment(3, SessionConditions.Recovery, 152, 199) };
        var tone = Signals.WithGain(Signals.Sine(Rate, Seconds, 1240, -48), Rate, t => t < away && !alsoAway ? -40 : 0);
        var report = Analyse(Pc(false), [tone, Room()], segments);
        var finding = report.Findings.FirstOrDefault(f => f.FrequencyHz is > 1230 and < 1250);
        if (alsoAway)
        {
            Assert.DoesNotContain(report.Findings, f => f.Severity >= FindingSeverity.Notice && f.FrequencyHz is > 1230 and < 1250);
            Assert.True(finding is null || finding.PossibleSources[0].Source == NoiseSource.EnvironmentOrExternal);
        }
        else Assert.True(finding!.State >= SoundState.WorthWatching);
        // The room is never one of the situations that are compared, and rest after the noise counts as rest.
        Assert.All(report.Comparisons, c => Assert.Equal((SessionConditions.Idle, SessionConditions.Active), (c.ConditionA, c.ConditionB)));
        Assert.Equal(2, report.Comparisons.Single().RepeatsA);
        Assert.InRange(report.AnalysedStart, away - 0.1, away + 0.1);
    }

    /// <summary>A game starts: load and sound begin together. When the PC itself was playing, the electronics must not be blamed for it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sound_the_pc_plays_itself_is_not_blamed_on_a_part(bool playing)
    {
        var telemetry = new SyntheticSeriesBuilder(Seconds).Sensor("gpu", SensorRole.GpuPower, SensorKind.Power, t => Busy(t) ? 220 : 20, 0.5).Sensor("out", SensorRole.PlaybackLevel, SensorKind.Level, t => playing && Busy(t) ? 35 : 0, 0.5).Telemetry();
        var report = Analyse(telemetry, [Signals.WithGain(Hiss(3500, 9000, -45), Rate, t => Busy(t) ? 0 : -30), Room()]);
        Assert.Equal(playing ? "analysis.headline.sources" : "analysis.headline.source", report.Headline.Key);
        Assert.Equal(playing, report.Findings.SelectMany(f => f.PossibleSources).Any(s => s.Reasons.Any(r => r.Key == "analysis.reason.playback")));
    }

    /// <summary>Processor graphics that do nothing stand before the graphics card in the list of most laptops and many desktop PCs.</summary>
    [Fact]
    public void The_graphics_card_that_works_is_the_one_that_is_compared()
    {
        var telemetry = new SyntheticSeriesBuilder(Seconds).Sensor("integrated", SensorRole.GpuPower, SensorKind.Power, _ => 4, 0.1)
            .Sensor("card", SensorRole.GpuPower, SensorKind.Power, t => Busy(t) ? 220 : 20, 0.5).Telemetry();
        var report = Analyse(telemetry, [Signals.WithGain(Signals.Sine(Rate, Seconds, 7300, -42), Rate, t => Busy(t) ? 0 : -40), Room()]);
        Assert.Equal(NoiseSource.GpuElectronics, report.Findings.First(f => f.Id == report.MainFindingId).PossibleSources[0].Source);
        Assert.Contains(report.Associations, a => a is { SensorId: "card", Strength: >= AssociationStrength.Moderate });
    }

    [Fact]
    public void Without_readings_nothing_is_called_normal_or_unusual()
    {
        var report = Analyse(new TelemetrySeries(), [Signals.Sine(Rate, Seconds, 3000, -40), Room()]);
        Assert.Equal(SoundState.SoundFound, report.State);
        Assert.Equal("analysis.state.found.soundOnly", report.StateReason!.Key);
    }

    [Fact]
    public void States_say_nothing_about_the_source_and_the_other_way_round()
    {
        // The same tone is as unusual with a source as without one.
        Assert.Equal(SoundState.Unusual, Normality.OfTone(4000, 12, true));
        Assert.Equal(SoundState.WorthWatching, Normality.OfTone(4000, 4, true));
        Assert.Equal(SoundState.Normal, Normality.OfTone(4000, 12, false));
        // Low tones have to stand out more, as in the standard.
        Assert.Equal(SoundState.WorthWatching, Normality.OfTone(150, 12, true));
        Assert.Equal(SoundState.Normal, Normality.OfLevel(NoiseSource.GpuFan, 7, 0));
        Assert.Equal(SoundState.Normal, Normality.OfLevel(null, 7, 0));
        Assert.Equal(SoundState.Unusual, Normality.OfLevel(NoiseSource.GpuElectronics, 7, 0));
    }

    // ------------------------------------------------------------------ rhythm

    private static double[] Clock(double period, int count, double jitter, long seed)
    {
        var random = new Random((int)seed);
        return [.. Enumerable.Range(0, count).Select(i => 3 + i * period + (random.NextDouble() - 0.5) * 2 * jitter * period)];
    }

    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(0.6, 0.03)]
    [InlineData(0.31, 0.025)]
    public void Even_clicks_have_a_rhythm(double period, double jitter)
    {
        var rhythm = ClickRhythm.Find(Clock(period, 40, jitter, 3));
        Assert.Equal(period, rhythm!.Value.PeriodSeconds, 0.02 * period);
        Assert.True(rhythm.Value.Share > 0.9);
    }

    /// <summary>A dying disk knocks a few times, gives up and tries again. The spectrum of the envelope shows nothing, everybody hears it.</summary>
    [Fact]
    public void Pauses_and_a_few_other_clicks_do_not_hide_a_rhythm()
    {
        double[] series = [.. Enumerable.Range(0, 7).SelectMany(s => Clock(0.29, 8, 0.03, s).Select(t => t + s * 9.7 + 0.13 * s * s))];
        double[] others = [.. Signals.PoissonTimes(66, 0.25, 8)];
        var rhythm = ClickRhythm.Find([.. series, .. others]);
        Assert.Equal(0.29, rhythm!.Value.PeriodSeconds, 0.01);
    }

    [Fact]
    public void Random_and_clustered_clicks_have_none()
    {
        var found = 0;
        for (var seed = 0; seed < 60; seed++)
        {
            if (ClickRhythm.Find(Signals.PoissonTimes(120, 1.2, seed)) is not null) found++;
            // Typing and seeks: bursts of a dozen clicks with random short distances.
            var random = new Random(seed);
            var typing = Enumerable.Range(0, 14).SelectMany(b => { var t = 8 * b + 3 * random.NextDouble(); return Enumerable.Range(0, 12).Select(_ => t += 0.09 + 0.25 * random.NextDouble()).ToArray(); }).ToArray();
            if (ClickRhythm.Find(typing) is not null) found++;
        }
        Assert.InRange(found, 0, 1);
    }
}
