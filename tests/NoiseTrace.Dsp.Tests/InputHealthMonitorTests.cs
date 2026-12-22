using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Dsp.Tests;

public class InputHealthMonitorTests(ITestOutputHelper output)
{
    private const int Rate = 48000;

    private InputHealthReport Judge(string name, float[] signal, int rate = Rate)
    {
        var monitor = new InputHealthMonitor(double.PositiveInfinity);
        for (var i = 0; i < signal.Length; i += 480)
            monitor.Process(signal.AsSpan(i, Math.Min(480, signal.Length - i)), rate, i / (double)rate);
        var report = monitor.Evaluate();
        output.WriteLine($"{name}: " + string.Join(", ", report.Checks.Select(c => $"{c.Issue} {c.State} {c.Confidence:0.00} ({c.Value:0.####})")));
        return report;
    }

    private static void AssertClean(InputHealthReport report)
    {
        foreach (var check in report.Checks)
            Assert.False(check.IsProblem, $"{check.Issue} {check.State} {check.Confidence} {check.Value}");
    }

    /// <summary>A machine that alternates between two load states every 8 s.</summary>
    private static float[] Steps(int rate, double stepDb, int seed, double seconds = 40) => Signals.WithGain(
        Signals.PinkNoise(rate, seconds, -45, seed), rate, t => (int)(t / 8) % 2 == 1 ? stepDb : 0);

    /// <summary>Fan ramp 800 to 1600 RPM: blade-pass tones plus broadband noise rising with 50 log10 of the speed.</summary>
    private static float[] FanRamp(int seed)
    {
        static double Rpm(double t) => 800 + 800 * Math.Clamp((t - 5) / 30, 0, 1);
        return Signals.Mix(
            Signals.WithGain(Signals.PinkNoise(Rate, 40, -55, seed), Rate, t => 50 * Math.Log10(Rpm(t) / 800)),
            Signals.FromFrequency(Rate, 40, -50, t => 9 * Rpm(t) / 60),
            Signals.FromFrequency(Rate, 40, -56, t => 18 * Rpm(t) / 60));
    }

    private static float[] Claps(int seed) => Signals.Mix(
        Signals.Bursts(Rate, 40, Signals.PeriodicTimes(40, 0.4, 1), 0.06, -15, seed), Signals.PinkNoise(Rate, 40, -50, seed + 1));

    /// <summary>Gliding harmonics in syllables with pauses, in noise.</summary>
    private static float[] SpeechLike(int seed)
    {
        static double Pitch(double t) => 140 + 30 * Math.Sin(5 * t);
        var voice = Signals.Mix([.. Enumerable.Range(1, 25).Select(h =>
            Signals.FromFrequency(Rate, 40, -25 - 15 * Math.Log10(h), t => h * Pitch(t)))]);
        return Signals.Mix(
            Signals.WithGain(voice, Rate, t => t * 3 % 1 < 0.5 && (int)(t / 3) % 2 == 0 ? 0 : -80),
            Signals.PinkNoise(Rate, 40, -55, seed));
    }

    [Fact]
    public void Untouched_signals_raise_no_flag()
    {
        AssertClean(Judge("white", Signals.WhiteNoise(Rate, 30, -45, 1)));
        AssertClean(Judge("pink", Signals.PinkNoise(Rate, 30, -45, 2)));
        AssertClean(Judge("brown", Signals.ShapedNoise(Rate, 30, -45, 3, f => f < 10 ? 0 : 1 / f / f)));
        AssertClean(Judge("steps", Steps(Rate, 6, 4)));
        AssertClean(Judge("large steps", Steps(Rate, 12, 5)));
        AssertClean(Judge("fan ramp", FanRamp(6)));
        AssertClean(Judge("claps", Claps(7)));
        AssertClean(Judge("speech-like", SpeechLike(8)));
        AssertClean(Judge("slow sweep", Signals.Mix(Signals.LogSweep(Rate, 40, 20, 20000, -30), Signals.PinkNoise(Rate, 40, -60, 9))));
        AssertClean(Judge("modulated tone", Signals.Mix(Signals.AmTone(Rate, 40, 3000, 3, 0.95, -30), Signals.PinkNoise(Rate, 40, -60, 9))));
        AssertClean(Judge("gated whine", Signals.Mix(Signals.GatedResonance(Rate, 40, 7500, 8, 5, 0.5, -40, 9), Signals.PinkNoise(Rate, 40, -55, 9))));
        AssertClean(Judge("harmonic hum", Signals.Mix(Signals.HarmonicComb(Rate, 20, 400, 12, -35), Signals.PinkNoise(Rate, 20, -60, 9))));
        AssertClean(Judge("ticks", Signals.Mix(Signals.Bursts(Rate, 40, Signals.PeriodicTimes(40, 20, 0, 0.01), 0.002, -20, 3), Signals.PinkNoise(Rate, 40, -55, 9))));
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    [InlineData(192000)]
    public void Gain_control_is_recognised_after_level_steps(int rate)
    {
        var report = Judge($"AGC {rate}", Effects.Compress(Steps(rate, 8, 11), rate), rate);
        var check = report[InputHealthIssue.AutomaticGain];
        Assert.True(check.IsProblem);
        Assert.True(check.Confidence >= 0.5);
        Assert.InRange(check.Value, 3, 7); // ratio 4 turns an 8 dB step into 2 dB: 6 dB of regulation
        Assert.True(report.RegulatedSteps >= 3);
        Assert.False(report[InputHealthIssue.NoiseSuppression].IsProblem);
    }

    [Fact]
    public void Gain_control_is_recognised_after_claps_and_speech()
    {
        Assert.Equal(InputHealthState.Detected, Judge("AGC claps", Effects.Compress(Claps(7), Rate))[InputHealthIssue.AutomaticGain].State);
        Assert.Equal(InputHealthState.Detected, Judge("AGC speech", Effects.Compress(SpeechLike(8), Rate))[InputHealthIssue.AutomaticGain].State);
    }

    [Fact]
    public void Without_a_level_step_gain_control_is_not_assessable()
    {
        foreach (var signal in new[] { FanRamp(6), Effects.Compress(FanRamp(6), Rate) })
        {
            var check = Judge("ramp", signal)[InputHealthIssue.AutomaticGain];
            Assert.Equal(InputHealthState.NotAssessable, check.State);
            Assert.Equal(0, check.Confidence);
            Assert.True(double.IsNaN(check.Value));
        }
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    [InlineData(192000)]
    public void Spectral_gating_is_recognised(int rate)
    {
        var check = Judge($"gate {rate}", Effects.SpectralGate(Signals.PinkNoise(rate, 30, -45, 2), rate), rate)[InputHealthIssue.NoiseSuppression];
        Assert.Equal(InputHealthState.Detected, check.State);
        Assert.True(check.Confidence >= 0.6);
    }

    [Fact]
    public void Spectral_gating_is_recognised_on_machine_noise()
    {
        Assert.True(Judge("gate fan", Effects.SpectralGate(FanRamp(6), Rate))[InputHealthIssue.NoiseSuppression].IsProblem);
        Assert.True(Judge("gate steps", Effects.SpectralGate(Steps(Rate, 6, 4), Rate))[InputHealthIssue.NoiseSuppression].IsProblem);
        Assert.True(Judge("gate speech", Effects.SpectralGate(SpeechLike(8), Rate))[InputHealthIssue.NoiseSuppression].IsProblem);
        foreach (var threshold in new[] { -2.0, 2, 7 })
        {
            var gated = Effects.SpectralGate(Signals.PinkNoise(Rate, 30, -45, 2), Rate, new() { ThresholdDb = threshold });
            Assert.True(Judge($"gate {threshold} dB", gated)[InputHealthIssue.NoiseSuppression].IsProblem);
        }
    }

    [Fact]
    public void Noise_that_fades_after_the_start_is_suspected_suppression()
    {
        // An adaptive suppressor turns steady noise down by 20 dB within the first seconds.
        var faded = Signals.WithGain(Signals.PinkNoise(Rate, 15, -45, 2), Rate, t => -20 * Math.Clamp((t - 0.5) / 3, 0, 1));
        var report = Judge("fade", faded);
        Assert.Equal(20, report.StartFadeDb, 1.0);
        Assert.Equal(InputHealthState.Suspected, report[InputHealthIssue.NoiseSuppression].State);
        Assert.Equal("dsp.health.noiseSuppression.fade", report[InputHealthIssue.NoiseSuppression].Message.Key);
    }

    [Theory]
    [InlineData(4000)]
    [InlineData(8000)]
    [InlineData(12000)]
    [InlineData(16000)]
    [InlineData(20000)]
    public void Band_limit_is_measured(double cutoff)
    {
        var limited = Effects.BrickWallLowPass(Signals.PinkNoise(Rate, 10, -45, 3), Rate, cutoff);
        var report = Judge($"low-pass {cutoff}", Signals.Mix(limited, Signals.WhiteNoise(Rate, 10, -85, 4)));
        Assert.Equal(InputHealthState.Detected, report[InputHealthIssue.BandwidthLimited].State);
        Assert.Equal(cutoff, report.EffectiveBandwidthHz, 150.0);
        Assert.True(report.BandwidthDropDb > 20);
        Assert.False(report[InputHealthIssue.NoiseSuppression].IsProblem);
    }

    [Theory]
    [InlineData(16000)]
    [InlineData(44100)]
    [InlineData(96000)]
    [InlineData(192000)]
    public void Full_band_input_reports_the_Nyquist_frequency(int rate)
    {
        var report = Judge($"pink {rate}", Signals.PinkNoise(rate, 12, -45, 3), rate);
        AssertClean(report);
        Assert.Equal(rate / 2.0, report.EffectiveBandwidthHz);
        if (rate < 44100) return;
        var limited = Judge($"8 kHz codec at {rate}", Effects.BrickWallLowPass(Signals.PinkNoise(rate, 12, -45, 3), rate, 8000), rate);
        Assert.Equal(8000, limited.EffectiveBandwidthHz, 200.0);
    }

    [Fact]
    public void Level_offset_clipping_and_silence_are_reported_with_numbers()
    {
        var quiet = Judge("quiet", Signals.PinkNoise(Rate, 10, -80, 3))[InputHealthIssue.LevelTooLow];
        Assert.Equal(InputHealthState.Detected, quiet.State);
        Assert.Equal(-80, quiet.Value, 2.0);

        var offset = Signals.PinkNoise(Rate, 10, -45, 3);
        for (var i = 0; i < offset.Length; i++) offset[i] -= 0.03f;
        var dc = Judge("offset", offset)[InputHealthIssue.DcOffset];
        Assert.Equal(InputHealthState.Detected, dc.State);
        Assert.Equal(-0.03, dc.Value, 0.0005);

        var loud = Signals.Sine(Rate, 10, 500, 3);
        var limited = Effects.HardClip(loud);
        var clipping = Judge("clipping", limited)[InputHealthIssue.Clipping];
        Assert.Equal(InputHealthState.Detected, clipping.State);
        Assert.Equal(limited.Count(v => MathF.Abs(v) >= 1) / (double)limited.Length, clipping.Value, 0.001);

        var silence = Judge("silence", new float[10 * Rate]);
        Assert.Equal(InputHealthState.Detected, silence[InputHealthIssue.NoSignal].State);
        Assert.Equal(10, silence[InputHealthIssue.NoSignal].Value, 0.01);
        Assert.Equal(InputHealthState.NotAssessable, silence[InputHealthIssue.BandwidthLimited].State);
        Assert.Equal(InputHealthState.NotAssessable, silence[InputHealthIssue.NoiseSuppression].State);
        Assert.Equal(InputHealthState.NotAssessable, silence[InputHealthIssue.AutomaticGain].State);
    }

    [Fact]
    public void Live_window_forgets_old_problems_and_reset_starts_over()
    {
        var monitor = new InputHealthMonitor(5);
        Assert.All(monitor.Latest.Checks, c => Assert.Equal(InputHealthState.NotAssessable, c.State));
        void Feed(float[] signal, double start)
        {
            for (var i = 0; i < signal.Length; i += 480) monitor.Process(signal.AsSpan(i, 480), Rate, start + i / (double)Rate);
        }

        Feed(Effects.HardClip(Signals.Sine(Rate, 2, 500, 3)), 0);
        Assert.Equal(InputHealthState.Detected, monitor.Latest[InputHealthIssue.Clipping].State);
        Assert.Equal(2, monitor.Latest.ObservedSeconds, 0.01);
        Feed(Signals.PinkNoise(Rate, 6, -40, 1), 2);
        Assert.Equal(InputHealthState.Ok, monitor.Latest[InputHealthIssue.Clipping].State);
        Assert.Equal(5, monitor.Latest.ObservedSeconds, 0.01);
        Assert.Equal(8, monitor.Latest.Time, 0.01);

        monitor.Reset();
        Assert.Equal(0, monitor.Latest.ObservedSeconds);
        Feed(Signals.PinkNoise(Rate, 1, -40, 1), 50);
        Assert.Equal(1, monitor.Latest.ObservedSeconds, 0.01);
    }

    [Fact]
    public void Lost_samples_are_not_mistaken_for_a_level_step()
    {
        var monitor = new InputHealthMonitor(double.PositiveInfinity);
        var signal = Steps(Rate, 10, 4);
        for (var second = 0; second < 40; second++)
            monitor.Process(signal.AsSpan(second * Rate, Rate), Rate, 2 * second, AudioBlockFlags.Discontinuity);
        Assert.Equal(0, monitor.Evaluate().LevelSteps);
    }

    [Fact]
    public void Messages_exist_in_both_languages_and_take_the_numbers_they_get()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(InputHealthMonitor).Assembly);
        Assert.Equal(localizer.Keys("en").Order(), localizer.Keys("zh-CN").Order());

        var reports = new List<InputHealthReport>
        {
            new InputHealthMonitor().Latest,
            Judge("clean", Steps(Rate, 6, 4, 20)),
            Judge("agc", Effects.Compress(Steps(Rate, 8, 4), Rate)),
            Judge("gate", Effects.SpectralGate(Signals.PinkNoise(Rate, 10, -85, 2), Rate)),
            Judge("codec", Effects.HardClip(Effects.BrickWallLowPass(Signals.PinkNoise(Rate, 5, -6, 2), Rate, 8000), -0.05)),
            Judge("silence", new float[2 * Rate]),
        };
        foreach (var language in new[] { "en", "zh-CN" })
        {
            localizer.SetLanguage(language);
            foreach (var check in reports.SelectMany(r => r.Checks))
            {
                Assert.True(localizer.HasKey(check.Title.Key), check.Title.Key);
                Assert.True(localizer.HasKey(check.Message.Key), check.Message.Key);
                var text = localizer.Resolve(check.Message);
                Assert.DoesNotContain("{", text);
                Assert.DoesNotContain("NaN", text);
                Assert.DoesNotContain("-0.0", text);
            }
        }
    }
}
