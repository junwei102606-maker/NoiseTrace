using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Dsp.Synthesis;
using NoiseTrace.Verification.Engine;
using NoiseTrace.Verification.Engine.SoundChain;

namespace NoiseTrace.Verification.Tests.Sound;

/// <summary>The check with test sounds in simulated rooms whose properties are known. Nothing is played on this PC.</summary>
public sealed class SoundChainTests(ITestOutputHelper output)
{
    private const double Speed = 16;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    internal static PromptReply Agree(VerificationPrompt prompt, ref int louder) => prompt.Id switch
    {
        "chain.start" => new PromptReply { OptionId = "start" },
        "chain.preview" => new PromptReply { OptionId = louder-- > 0 ? "louder" : "ok" },
        _ => PromptReply.Continue,
    };

    private async Task<(Dictionary<string, CheckResult> Results, SimulatedRoom Room, FakeRun Run, FakeHost Host)> CheckAsync(RoomSettings settings, params string[] ids)
    {
        var clock = new FastClock(Speed);
        var room = new SimulatedRoom(settings, clock);
        var host = new FakeHost(room, room, clock);
        var louder = 3; // -28 dBFS
        var run = new FakeRun(host, new VerificationRequest { Mode = VerificationMode.SoundChain, WithTestSounds = true }, p => Agree(p, ref louder));
        var results = await run.CarryOutAsync(SoundChainChecks.All.Where(c => ids.Length == 0 || c.Info.Id == "chain.prepare" || ids.Contains(c.Info.Id)), Token);
        foreach (var r in results) output.WriteLine($"{r.Id,-16} {r.Outcome,-10} {r.Summary}  {string.Join(", ", r.Measurements.Select(m => $"{m.Id}={m.Value}{m.Unit}"))} {r.Error}");
        Assert.False(room.IsPlaying);
        Assert.Equal(0, room.OpenMicrophones);
        Assert.Equal(0, host.Borrowed);
        Assert.True(double.IsNaN(run.Reports[^1].Level)); // the display no longer says that the microphone is open
        Assert.All(room.PlayedPeaksDb, p => Assert.True(p <= ISpeakerOutput.MaxLevelDb + 0.02));
        return (results.ToDictionary(r => r.Id), room, run, host);
    }

    private static double Value(CheckResult result, string id) => result.Measurements.Single(m => m.Id == id).Value;

    /// <summary>The demo has shown it: a game starts while the test sound plays, its whine is not in the sound before, and was taken for a distortion of 170 %.</summary>
    [Fact]
    public void A_noise_that_starts_meanwhile_is_no_distortion_but_a_bent_wave_is()
    {
        const int rate = 48000;
        var played = TestSounds.Loudness.Render(rate);
        var random = new Random(4);
        float[] Recorded(Func<double, double> way, double whine)
        {
            var samples = new float[2 * rate + played.Length];
            for (var i = 0; i < samples.Length; i++)
            {
                var x = i >= rate && i < rate + played.Length ? 0.05 * played[i - rate] : 0;
                var t = i / (double)rate;
                var other = t < 1.05 ? 0 : whine * (Math.Sin(2 * Math.PI * 8013 * t) * (1 + 0.6 * Math.Sin(2 * Math.PI * 97 * t)) + 0.4 * Math.Sin(2 * Math.PI * 3100 * t) + 0.3 * (random.NextDouble() - 0.5));
                samples[i] = (float)(way(x) + other + 1e-4 * (random.NextDouble() - 0.5));
            }
            return samples;
        }
        var peak = 0.05 * played.Max(Math.Abs);
        var whining = ChainMath.Loudness(new Take(Recorded(x => x, 0.4 * peak), rate, 1));
        Assert.False(whining.DistortionPercent > 1, $"{whining.DistortionPercent}");
        var bent = ChainMath.Loudness(new Take(Recorded(x => peak * Math.Tanh(2.5 * x / peak) / 2.5, 0), rate, 1));
        Assert.True(bent.DistortionPercent > 8, $"{bent.DistortionPercent}");
        // Both at once: the bend is still found, and not blamed for the whine.
        var both = ChainMath.Loudness(new Take(Recorded(x => peak * Math.Tanh(2.5 * x / peak) / 2.5, 0.1 * peak), rate, 1));
        Assert.Equal(bent.DistortionPercent, both.DistortionPercent, 0.2 * bent.DistortionPercent);
    }

    [Fact]
    public async Task An_ordinary_chain_passes_and_is_measured_accurately()
    {
        var (r, _, run, _) = await CheckAsync(new RoomSettings { DelaySeconds = 0.0437 });
        Assert.Equal(8, r.Count);
        Assert.All(r.Values, x => Assert.True(x.Outcome == CheckOutcome.Passed, $"{x.Id}: {x.Outcome} {x.Summary}"));
        Assert.All(r.Values, x => Assert.Equal(DataOrigin.Simulated, x.Origin));
        Assert.True(Value(r["chain.tones"], "chain_tone_error") < 0.005); // 0.05 Hz at 1 kHz
        Assert.Equal(12, Value(r["chain.multitone"], "chain_multi_found"));
        Assert.Equal(43.7, Value(r["chain.latency"], "chain_delay"), 0.3);
        Assert.True(Value(r["chain.latency"], "chain_delay_spread") < 0.3);
        Assert.True(Value(r["chain.response"], "chain_high_limit") > 14000);
        Assert.True(Value(r["chain.response"], "chain_low_limit") < 130);
        Assert.InRange(Value(r["chain.gain"], "chain_gain_back"), -0.5, 0.5);
        Assert.InRange(Value(r["chain.response"], "chain_sweep_fade"), -1, 1);
        Assert.Equal(0, Value(r["chain.clipping"], "chain_clipped"));
        Assert.Contains(run.Reports, x => double.IsFinite(x.Level)); // the user sees that the microphone is open
        // About a minute without the user's thinking time.
        Assert.InRange(SoundChainChecks.All.Sum(c => c.Info.ExpectedSeconds), 30, 75);
    }

    [Theory]
    [InlineData(48000, 44100, 0.012)]
    [InlineData(44100, 48000, 0.210)]
    [InlineData(48000, 96000, 0.065)]
    [InlineData(96000, 16000, 0.330)]
    public async Task Other_sample_rates_and_delays_are_measured_as_accurately(int speaker, int microphone, double delay)
    {
        var (r, _, _, _) = await CheckAsync(new RoomSettings { SpeakerRate = speaker, MicrophoneRate = microphone, DelaySeconds = delay }, "chain.tones", "chain.latency", "chain.response");
        Assert.True(Value(r["chain.tones"], "chain_tone_error") < 0.005);
        Assert.Equal(delay * 1000, Value(r["chain.latency"], "chain_delay"), 0.4);
        Assert.Equal(microphone == 16000 ? CheckOutcome.Attention : CheckOutcome.Passed, r["chain.response"].Outcome);
        Assert.Equal(delay > 0.25 ? CheckOutcome.Attention : CheckOutcome.Passed, r["chain.latency"].Outcome);
    }

    [Theory]
    [InlineData(4000)]
    [InlineData(7000)]
    public async Task A_chain_that_only_carries_speech_is_recognised(double limit)
    {
        var (r, _, _, _) = await CheckAsync(new RoomSettings { LowPassHz = limit, HighPassHz = 250 }, "chain.tones", "chain.multitone", "chain.response");
        var response = r["chain.response"];
        Assert.Equal(CheckOutcome.Attention, response.Outcome);
        Assert.Equal("verify.sound.response.dull", response.Summary.Key);
        Assert.InRange(Value(response, "chain_high_limit"), limit * 0.75, limit * 1.26); // to the third of an octave
        Assert.InRange(Value(response, "chain_low_limit"), 190, 330);
        Assert.Equal("verify.sound.tones.some", r["chain.tones"].Summary.Key);
        Assert.Equal(CheckOutcome.Attention, r["chain.multitone"].Outcome);
        Assert.DoesNotContain(r.Values, x => x.Outcome == CheckOutcome.Failed); // a limit, not a fault
    }

    [Fact]
    public async Task Automatic_gain_is_recognised()
    {
        var (r, _, _, _) = await CheckAsync(new RoomSettings { Processing = Processing.AutomaticGain }, "chain.tones", "chain.gain");
        Assert.Equal("verify.sound.gain.regulated", r["chain.gain"].Summary.Key);
        Assert.InRange(Value(r["chain.gain"], "chain_gain_back"), 6, 10); // this one takes back 9 of 12 dB
        Assert.Equal(CheckOutcome.Attention, r["chain.gain"].Outcome);
    }

    [Fact]
    public async Task Noise_suppression_is_recognised_by_what_it_removes()
    {
        var (r, _, _, _) = await CheckAsync(new RoomSettings { Processing = Processing.NoiseSuppression }, "chain.response", "chain.noise", "chain.gain");
        Assert.Equal("verify.sound.response.fades", r["chain.response"].Summary.Key);
        Assert.Equal("verify.sound.noise.fades", r["chain.noise"].Summary.Key);
        Assert.Equal("verify.sound.gain.fades", r["chain.gain"].Summary.Key);
    }

    [Fact]
    public async Task An_overloaded_microphone_is_recognised()
    {
        var (r, _, _, _) = await CheckAsync(new RoomSettings { InputGainDb = 52 }, "chain.multitone", "chain.clipping");
        Assert.Equal("verify.sound.clip.clipped", r["chain.clipping"].Summary.Key);
        Assert.True(Value(r["chain.clipping"], "chain_clipped") > 100);
        Assert.Equal(0, Value(r["chain.clipping"], "chain_peak"), 0.1);
        Assert.True(Value(r["chain.clipping"], "chain_distortion") > 10);
    }

    [Theory]
    [InlineData(48000, 44100)]
    [InlineData(44100, 48000)]
    [InlineData(48000, 96000)]
    public async Task A_wrong_sample_rate_fails_and_stops_the_checks_that_would_mislead(int claimed, int real)
    {
        var (r, _, _, _) = await CheckAsync(new RoomSettings { MicrophoneRate = claimed, RealRate = real }, "chain.tones", "chain.latency");
        Assert.Equal(CheckOutcome.Failed, r["chain.tones"].Outcome);
        Assert.Equal(Math.Abs((double)claimed / real - 1) * 100, Value(r["chain.tones"], "chain_tone_error"), 0.05);
        Assert.Equal(CheckOutcome.NotRun, r["chain.latency"].Outcome);
    }

    [Fact]
    public async Task Headphones_are_announced_and_nothing_is_called_broken()
    {
        var (r, _, run, _) = await CheckAsync(new RoomSettings { Headphones = true });
        Assert.Equal("verify.sound.start.headphones", run.Asked[0].Text.Key);
        Assert.Equal(CheckOutcome.Attention, r["chain.prepare"].Outcome);
        Assert.Equal("verify.sound.headphonesNotHeard", r["chain.prepare"].Summary.Key);
        Assert.All(r.Values.Where(x => x.Id != "chain.prepare"), x => Assert.Equal(CheckOutcome.NotRun, x.Outcome));
    }

    /// <summary>An input such as "Stereo Mix" hears everything perfectly without any microphone. That must not look like a success.</summary>
    [Fact]
    public async Task An_input_that_records_the_pc_itself_is_not_taken_for_a_microphone()
    {
        var (r, _, _, _) = await CheckAsync(new RoomSettings { RoomNoiseDb = -400, Reverberation = 0, DelaySeconds = 0.01, PathGainDb = 0 }, "chain.tones");
        Assert.Equal((CheckOutcome.Attention, "verify.sound.tooPerfect"), (r["chain.prepare"].Outcome, r["chain.prepare"].Summary.Key));
    }

    [Fact]
    public async Task A_loud_room_gives_right_numbers_or_none()
    {
        var (r, _, _, _) = await CheckAsync(new RoomSettings { RoomNoiseDb = -36 }, "chain.tones", "chain.latency", "chain.response", "chain.noise", "chain.gain");
        Assert.DoesNotContain(r.Values, x => x.Outcome == CheckOutcome.Passed && x.Id is "chain.noise");
        if (r["chain.tones"].Measurements.FirstOrDefault(m => m.Id == "chain_tone_error") is { } error) Assert.True(error.Value < 0.1);
        if (r["chain.latency"].Measurements.FirstOrDefault(m => m.Id == "chain_delay") is { } delay) Assert.Equal(30, delay.Value, 0.5);
        Assert.NotEqual("verify.sound.gain.regulated", r["chain.gain"].Summary.Key);
        Assert.Contains(r["chain.response"].Summary.Key, new[] { "verify.sound.response.masked", "verify.sound.response.good" }); // the noise may hide the high sounds, but nobody took them away
    }

}

/// <summary>What the user decides, when something is stopped, and when a device fails.</summary>
public sealed class SoundChainUserTests
{
    private const double Speed = 16;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static PromptReply Agree(VerificationPrompt prompt, ref int louder) => SoundChainTests.Agree(prompt, ref louder);

    [Fact]
    public async Task Without_an_answer_nothing_is_played()
    {
        foreach (var reply in new[] { PromptReply.Skip, new PromptReply { OptionId = "stop" }, PromptReply.Continue })
        {
            var clock = new FastClock(Speed);
            var room = new SimulatedRoom(new RoomSettings(), clock);
            var results = await new FakeRun(new FakeHost(room, room, clock), new VerificationRequest { Mode = VerificationMode.SoundChain }, _ => reply).CarryOutAsync(SoundChainChecks.All, Token);
            Assert.Empty(room.PlayedPeaksDb);
            Assert.Empty(room.Sources); // the microphone stays closed as well
            Assert.All(results, r => Assert.Equal(CheckOutcome.NotRun, r.Outcome));
        }
    }

    [Fact]
    public async Task The_level_rises_in_small_steps_and_never_beyond_the_limit()
    {
        var clock = new FastClock(40);
        var room = new SimulatedRoom(new RoomSettings { Headphones = true }, clock);
        var asked = 0;
        var run = new FakeRun(new FakeHost(room, room, clock), new VerificationRequest { Mode = VerificationMode.SoundChain }, p =>
        {
            if (p.Id == "chain.start") return new PromptReply { OptionId = "start" };
            if (++asked > 9) return new PromptReply { OptionId = "stop" };
            // Also when the button is no longer offered.
            Assert.Equal(room.PlayedPeaksDb[^1] < ISpeakerOutput.MaxLevelDb - 1, p.Options.Any(o => o.Id == "louder"));
            return new PromptReply { OptionId = "louder" };
        });
        var result = Assert.Single(await run.CarryOutAsync(SoundChainChecks.All.Take(1), Token));
        Assert.Equal(CheckOutcome.NotRun, result.Outcome);
        Assert.Equal(PrepareCheck.FirstLevelDb, room.PlayedPeaksDb[0], 0.1);
        Assert.Equal(ISpeakerOutput.MaxLevelDb, room.PlayedPeaksDb[^1], 0.1);
        Assert.All(room.PlayedPeaksDb.Zip(room.PlayedPeaksDb.Skip(1)), p => Assert.InRange(p.Second - p.First, -0.01, PrepareCheck.StepDb + 0.01));
    }

    [Fact]
    public async Task Muted_loudspeakers_are_the_users_decision_and_noticed_when_they_are_on()
    {
        var clock = new FastClock(Speed);
        var room = new SimulatedRoom(new RoomSettings { Muted = true }, clock);
        var run = new FakeRun(new FakeHost(room, room, clock), new VerificationRequest { Mode = VerificationMode.SoundChain }, async (p, token) =>
        {
            if (p.Id != "chain.unmute") return new PromptReply { OptionId = p.Id == "chain.start" ? "start" : "ok" };
            Assert.True(p.DetectsItself);
            Assert.Empty(room.PlayedPeaksDb);
            room.MutedNow = false; // the user turns the sound on and does not click anything
            await Task.Delay(Timeout.Infinite, token);
            return PromptReply.Continue;
        });
        Assert.Equal(CheckOutcome.Passed, Assert.Single(await run.CarryOutAsync(SoundChainChecks.All.Take(1), Token)).Outcome);

        var still = new SimulatedRoom(new RoomSettings { Muted = true }, clock);
        var ignored = new FakeRun(new FakeHost(still, still, clock), new VerificationRequest { Mode = VerificationMode.SoundChain }, p => new PromptReply { OptionId = p.Id == "chain.start" ? "start" : "ok" });
        var result = Assert.Single(await ignored.CarryOutAsync(SoundChainChecks.All.Take(1), Token));
        Assert.Equal("verify.sound.muted", result.Summary.Key);
        Assert.Empty(still.PlayedPeaksDb);
    }

    /// <summary>Whenever the user stops: the loudspeakers are silent, the microphone is closed, and the rest of the app has its audio back.</summary>
    [Theory]
    [InlineData(0.05)]
    [InlineData(0.3)]
    [InlineData(0.9)]
    [InlineData(1.7)]
    public async Task Cancelling_at_any_moment_leaves_silence(double realSeconds)
    {
        var clock = new FastClock(4);
        var room = new SimulatedRoom(new RoomSettings(), clock);
        var host = new FakeHost(room, room, clock);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var louder = 0;
        var run = new FakeRun(host, new VerificationRequest { Mode = VerificationMode.SoundChain }, p => Agree(p, ref louder));
        cancel.CancelAfter(TimeSpan.FromSeconds(realSeconds));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.CarryOutAsync(SoundChainChecks.All, cancel.Token));
        Assert.False(room.IsPlaying);
        Assert.Equal(0, room.OpenMicrophones);
        Assert.Equal(0, host.Borrowed);
        var played = room.PlayedPeaksDb.Count;
        await Task.Delay(150, Token);
        Assert.Equal(played, room.PlayedPeaksDb.Count);
    }

    [Fact]
    public async Task Trouble_with_the_devices_is_named_and_leaves_nothing_open()
    {
        async Task<CheckResult> Prepare(Action<SimulatedRoom, FakeHost> trouble)
        {
            var clock = new FastClock(Speed);
            var room = new SimulatedRoom(new RoomSettings(), clock);
            var host = new FakeHost(room, room, clock);
            trouble(room, host);
            var louder = 0;
            var run = new FakeRun(host, new VerificationRequest { Mode = VerificationMode.SoundChain }, p => Agree(p, ref louder));
            var result = Assert.Single(await run.CarryOutAsync(SoundChainChecks.All.Take(1), Token));
            Assert.Equal((false, 0, 0), (room.IsPlaying, room.OpenMicrophones, host.Borrowed));
            return result;
        }

        Assert.Equal((CheckOutcome.NotConnected, "verify.sound.noMicrophone"), Key(await Prepare((r, _) => r.HasMicrophone = false)));
        Assert.Equal((CheckOutcome.PermissionDenied, "verify.sound.microphoneDenied"), Key(await Prepare((r, _) => r.MicrophoneAccessAllowed = Tristate.No)));
        Assert.Equal((CheckOutcome.PermissionDenied, "verify.sound.microphoneDenied"), Key(await Prepare((r, _) => r.Problem = AudioIssue.PermissionDenied)));
        Assert.Equal((CheckOutcome.Failed, "verify.sound.microphoneBusy"), Key(await Prepare((r, _) => r.Problem = AudioIssue.DeviceInUseExclusively)));
        Assert.Equal((CheckOutcome.NotConnected, "verify.sound.microphoneGone"), Key(await Prepare((r, _) => r.UnpluggedAt = 503.5)));
        Assert.Equal((CheckOutcome.NotRun, "verify.sound.recordingRunning"), Key(await Prepare((_, h) => h.RecordingRuns = true)));
        Assert.Equal((CheckOutcome.Failed, "verify.sound.speakerBusy"), Key(await Prepare((r, _) => r.SpeakerProblem = new IOException("x", unchecked((int)0x8889000A)))));
        var lost = await Prepare((r, _) => r.SpeakerProblem = new IOException(@"C:\Users\somebody", unchecked((int)0x88890004)));
        Assert.Equal((CheckOutcome.Failed, "verify.sound.speakerFailed"), Key(lost));
        Assert.Equal("IOException 0x88890004", lost.Error);

        static (CheckOutcome, string) Key(CheckResult r) => (r.Outcome, r.Summary.Key);
    }
}

public sealed class TestSoundTests
{
    [Fact]
    public void No_test_sound_is_loud_sudden_or_very_high()
    {
        foreach (var rate in new[] { 44100, 48000, 96000 })
        foreach (var sound in TestSounds.All)
        {
            var samples = sound.At(rate, ISpeakerOutput.MaxLevelDb);
            var peak = samples.Max(Math.Abs);
            Assert.InRange(Db.FromAmplitude(peak), ISpeakerOutput.MaxLevelDb - 1.5, ISpeakerOutput.MaxLevelDb + 0.001);
            Assert.True(Math.Abs(samples[0]) < 0.001 && Math.Abs(samples[^1]) < 0.001);
            // The first and the last 3 ms are at least 20 dB softer than the sound.
            Assert.True(samples.Take(rate * 3 / 1000).Concat(samples.TakeLast(rate * 3 / 1000)).Max(Math.Abs) < 0.1 * peak);
            var above = Effects.BrickWallLowPass(samples, rate, 16300);
            var rest = samples.Zip(above, (a, b) => (double)(a - b) * (a - b)).Sum() / samples.Sum(x => (double)x * x);
            Assert.True(10 * Math.Log10(rest + 1e-20) < -50, $"{10 * Math.Log10(rest):0} dB above 16 kHz");
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => TestSounds.Preview.At(48000, -19));
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(3.7, 0)]
    [InlineData(-6.2, 1)]
    public void Frequencies_are_measured_to_a_few_thousandths_of_a_hertz(double shift, int seed)
    {
        const int rate = 48000;
        var sound = Signals.Mix(Signals.Sine(rate, 0.7, 2503 + shift, -40, seed), Signals.WhiteNoise(rate, 0.7, -60, seed + 3));
        Assert.Equal(2503 + shift, ChainMath.PhaseFrequency(sound, rate, 2503), 0.01);
    }

    [Fact]
    public void Every_text_of_the_check_exists_in_both_languages()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(VerificationEngine).Assembly);
        Assert.Equal(localizer.Keys("en").Order(), localizer.Keys("zh-CN").Order());
        foreach (var check in SoundChainChecks.All)
        foreach (var language in new[] { "en", "zh-CN" })
        {
            Assert.True(localizer.HasKey(check.Info.Title.Key, language), check.Info.Title.Key);
            Assert.True(localizer.HasKey(check.Info.Description.Key, language), check.Info.Description.Key);
        }
    }
}
