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

/// <summary>What is said about recordings when there are no hardware readings, or when the readings explain nothing.</summary>
public class SoundCharacterTests
{
    private const int Rate = Audio.Rate;
    private static readonly JsonLocalizer Texts = new JsonLocalizer().RegisterAssembly(typeof(Terms).Assembly).RegisterAssembly(typeof(SessionAnalyzer).Assembly);

    private static AnalysisReport Analyse(float[] sound, TelemetrySeries? telemetry = null)
    {
        var c = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(Rate), sound);
        return new SessionAnalyzer().Analyze(new SessionData
        {
            Manifest = new SessionManifest { Id = Guid.NewGuid(), Origin = DataOrigin.Simulated }, Features = c.ToFeatureSeries(), Spectrogram = c.ToSpectrogram(), Envelope = c.ToEnvelope(),
            Telemetry = telemetry ?? new TelemetrySeries(),
        }, new AnalysisOptions(), TestContext.Current.CancellationToken);
    }

    /// <summary>Syllables: noise bursts of a fifth of a second with pauses.</summary>
    private static float[] Speech(double seconds, double levelDb) =>
        Signals.WithGain(Signals.PinkNoise(Rate, seconds, levelDb, 9), Rate, t => t % 7 > 5 ? -40 : 12 * Math.Sin(2 * Math.PI * 4 * t) - 8);

    [Theory]
    [InlineData("whine", SoundTraits.HighTone)]
    [InlineData("hum", SoundTraits.Hum)]
    [InlineData("motor", SoundTraits.LowTone)]
    [InlineData("air", SoundTraits.Airflow)]
    [InlineData("ticks", SoundTraits.RegularClicks)]
    [InlineData("knocks", SoundTraits.IrregularClicks)]
    [InlineData("speech", SoundTraits.Varying)]
    public void Each_kind_of_sound_is_recognised(string kind, SoundTraits expected)
    {
        var room = Signals.PinkNoise(Rate, 40, -62, 5);
        var sound = kind switch
        {
            "whine" => Signals.Sine(Rate, 40, 7300, -45),
            "hum" => Signals.HarmonicComb(Rate, 40, 100, 5, -45, 1, false),
            "motor" => Signals.FromFrequency(Rate, 40, -45, t => 310 * (1 + 0.004 * Math.Sin(t))),
            "air" => Signals.PinkNoise(Rate, 40, -40, 6),
            "ticks" => Signals.Bursts(Rate, 40, Signals.PeriodicTimes(40, 4), 0.004, -18, 3),
            "knocks" => Signals.Bursts(Rate, 40, Signals.PoissonTimes(40, 0.5, 4), 0.02, -15, 3),
            _ => Speech(40, -35),
        };
        var report = Analyse(Signals.Mix(sound, room));
        Assert.True(report.Traits.HasFlag(expected), $"{report.Traits}");
        if (kind is "whine" or "hum" or "motor") Assert.False((report.Traits & (SoundTraits.Varying | SoundTraits.RegularClicks | SoundTraits.IrregularClicks)) != 0, $"{report.Traits}");
        Assert.Equal(FindingKind.SoundCharacter, report.Findings[0].Kind);
        Assert.StartsWith("Sounds like", Texts.Resolve(report.Headline), StringComparison.Ordinal);
        Assert.DoesNotContain(report.DataQualityNotes, n => n.Key == "analysis.quality.short.SensorAssociation"); // there is nothing to compare
    }

    [Fact]
    public void A_list_of_many_characters_is_written_out()
    {
        var all = Signals.Mix(Signals.Sine(Rate, 40, 7300, -45), Signals.Sine(Rate, 40, 330, -45), Signals.HarmonicComb(Rate, 40, 100, 3, -42, 1, false), Signals.PinkNoise(Rate, 40, -50, 5),
            Signals.Bursts(Rate, 40, Signals.PoissonTimes(40, 0.5, 4), 0.02, -15, 3));
        var report = Analyse(all);
        Assert.True(System.Numerics.BitOperations.PopCount((uint)report.Traits) >= 4, $"{report.Traits}");
        foreach (var language in new[] { "en", "zh-CN" })
        {
            var texts = new JsonLocalizer(language).RegisterAssembly(typeof(Terms).Assembly).RegisterAssembly(typeof(SessionAnalyzer).Assembly);
            Assert.DoesNotMatch(@"\{\d|@|term\.|analysis\.", texts.Resolve(report.Headline));
        }
    }

    /// <summary>In a file with digital silence around the tone, traces 86 dB below it are measurable but not audible.</summary>
    [Fact]
    public void Inaudible_traces_do_not_turn_a_tone_into_hum()
    {
        var report = Analyse(Signals.Mix(Signals.Sine(Rate, 20, 1000, -12), Signals.Sine(Rate, 20, 50, -98), Signals.Sine(Rate, 20, 100, -98)));
        Assert.Equal(SoundTraits.HighTone, report.Traits);
        Assert.DoesNotContain(report.Findings, f => f.Kind == FindingKind.MainsHum);
    }

    private static TelemetrySeries Power(double seconds) => new SyntheticSeriesBuilder(seconds)
        .Sensor("gpu", SensorRole.GpuPower, SensorKind.Power, t => t % 60 < 30 ? 20 : 220, 0.5).Sensor("cpu", SensorRole.CpuPower, SensorKind.Power, t => t % 60 < 30 ? 15 : 70, 0.5).Telemetry();

    [Fact]
    public void Voices_are_reported_as_surroundings_and_not_as_nothing()
    {
        var report = Analyse(Signals.Mix(Speech(200, -40), Signals.PinkNoise(Rate, 200, -62, 5)), Power(200));
        Assert.Equal("analysis.headline.scene", report.Headline.Key);
        Assert.DoesNotContain(report.Findings.SelectMany(f => f.PossibleSources), s => s.Source != NoiseSource.EnvironmentOrExternal && s.Support >= SupportLevel.Moderate);
    }

    [Fact]
    public void A_steady_quiet_room_stays_nothing()
    {
        var report = Analyse(Signals.PinkNoise(Rate, 200, -58, 5), Power(200));
        Assert.Equal("analysis.headline.nothing", report.Headline.Key);
    }

    [Fact]
    public void Nothing_found_in_a_cut_off_recording_is_no_all_clear()
    {
        // Like a speech codec: nothing above 4 kHz.
        var dull = Signals.ShapedNoise(Rate, 200, -45, 5, hz => hz is > 80 and < 4000 ? 1 : 1e-12);
        var report = Analyse(dull, Power(200));
        Assert.Equal("analysis.headline.nothingLimited", report.Headline.Key);
        Assert.Contains(report.DataQualityNotes, n => n.Key == "analysis.quality.bandwidth");
    }

    /// <summary>120 Hz is hum in America and the spindle of a 7200 RPM disk everywhere.</summary>
    [Fact]
    public void Multiples_of_120_hertz_may_be_hum_or_a_hard_disk()
    {
        var report = Analyse(Signals.Mix(Signals.HarmonicComb(Rate, 200, 120, 3, -45, 1, false), Signals.PinkNoise(Rate, 200, -60, 5)), Power(200));
        var hum = report.Findings.First(f => Math.Abs((f.FrequencyHz ?? 0) - 120) < 2);
        Assert.Contains(hum.PossibleSources, s => s.Source == NoiseSource.HardDisk);
        Assert.Contains(hum.PossibleSources, s => s.Source == NoiseSource.MainsHum);
        Assert.All(hum.PossibleSources, s => Assert.True(s.Support <= SupportLevel.Weak));
    }
}
