using System.Text.Json;
using System.Text.RegularExpressions;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;
using NoiseTrace.Hardware;
using NoiseTrace.Reporting;
using NoiseTrace.Verification.Engine;
using static NoiseTrace.Verification.Tests.Engine.Bench;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>Microphones with everything that goes wrong on real ones.</summary>
public class MicrophoneCheckTests
{
    [Theory]
    [InlineData(AudioIssue.PermissionDenied, CheckOutcome.PermissionDenied, "verify.microphone.denied")]
    [InlineData(AudioIssue.DeviceInUseExclusively, CheckOutcome.Failed, "verify.microphone.busy")]
    [InlineData(AudioIssue.FormatNotSupported, CheckOutcome.NotSupported, "verify.microphone.format")]
    [InlineData(AudioIssue.Unknown, CheckOutcome.Failed, "verify.microphone.silent")]
    public async Task A_microphone_that_refuses_is_reported_once_with_the_reason(AudioIssue issue, CheckOutcome outcome, string text)
    {
        await using var host = new FakeHost(speed: 50, microphone: false);
        host.Devices.Add(new FakeMicrophone("m") { Refuses = issue });
        var run = await RunAsync(host, "audio.capture", "audio.quality", "audio.buffer", "audio.continuous", "audio.clock", "storage.replay");
        Assert.Equal((outcome, text), (Of(run, "audio.capture").Outcome, Of(run, "audio.capture").Summary.Key));
        Assert.Equal((outcome, text), (Of(run, "audio.continuous").Outcome, Of(run, "audio.continuous").Summary.Key));
        foreach (var id in (string[])["audio.quality", "audio.buffer", "audio.clock"]) Assert.Equal((CheckOutcome.NotRun, "verify.microphone.before"), (Of(run, id).Outcome, Of(run, id).Summary.Key));
        Assert.Equal(CheckOutcome.Passed, Of(run, "storage.replay").Outcome); // with a computed recording
        Assert.Equal(2, host.Devices.Opened);
    }

    [Fact]
    public async Task A_microphone_that_delivers_nothing_is_a_failure()
    {
        await using var host = new FakeHost(speed: 50, microphone: false);
        host.Devices.Add(new FakeMicrophone("m") { Silent = true });
        var run = await RunAsync(host, "audio.capture");
        Assert.Equal((CheckOutcome.Failed, "verify.microphone.silent"), (run.Checks[0].Outcome, run.Checks[0].Summary.Key));
    }

    [Fact]
    public async Task A_microphone_unplugged_while_listening_is_not_connected()
    {
        await using var host = new FakeHost(speed: 10, microphone: false);
        var m = host.Devices.Add(new FakeMicrophone("m"));
        var run = await RunAsync(host, Only("audio.capture", "audio.quality"), progress: new Act(p => p.LevelDb > -90, () => m.Plugged = false));
        Assert.Equal((CheckOutcome.NotConnected, "verify.microphone.gone"), (run.Checks[0].Outcome, run.Checks[0].Summary.Key));
        Assert.Equal(CheckOutcome.NotConnected, run.Checks[1].Outcome); // the runner sees by then that there is none
    }

    /// <summary>Unplugged in the middle of the long recording and never back: what was measured until then stays valid.</summary>
    [Fact]
    public async Task A_microphone_lost_during_the_long_recording_fails_only_that_check()
    {
        await using var host = new FakeHost(speed: 10, microphone: false);
        var m = host.Devices.Add(new FakeMicrophone("m"));
        var (started, unplugged) = (double.NaN, double.NaN);
        var begun = host.Clock.Now;
        // Far longer than needed, so that it cannot be over before a busy test PC gets round to unplugging.
        var run = await RunAsync(host, Only("audio.continuous", "storage.exports") with { ContinuousSeconds = 90 }, progress: new Act(p =>
        {
            if (double.IsNaN(started) && p.LevelDb > -90) started = host.Clock.Now;
            return host.Clock.Now - started > 8;
        }, () =>
        {
            m.Plugged = false;
            unplugged = host.Clock.Now;
        }));
        var c = Of(run, "audio.continuous");
        Assert.True(c is { Outcome: CheckOutcome.Failed, Summary.Key: "verify.result.audio.continuous.ended" }, Describe(run));
        // Everything until then and nothing after it.
        Assert.InRange(Value(c, "recorded"), 6, unplugged - begun + 1);
        Assert.Equal((CheckOutcome.Passed, "recording"), (Of(run, "storage.exports").Outcome, Of(run, "storage.exports").Facts["test_data"]));
    }

    [Fact]
    public async Task Unplugging_and_plugging_in_again_is_noticed()
    {
        await using var host = new FakeHost(microphone: false);
        var m = host.Devices.Add(new FakeMicrophone("m"));
        var run = await RunAsync(host, Only("audio.unplug"), new FakeUser().Does("unplug", () => m.Plugged = false).Does("plugIn", () => m.Plugged = true));
        Assert.True(run.Overall == CheckOutcome.Passed, Describe(run));

        // Back in Windows, but dead.
        run = await RunAsync(host, Only("audio.unplug"), new FakeUser().Does("unplug", () => { m.StaysDead = true; m.Plugged = false; }).Does("plugIn", () => m.Plugged = true));
        Assert.Equal((CheckOutcome.Failed, "verify.result.audio.unplug.lost"), (run.Checks[0].Outcome, run.Checks[0].Summary.Key));

        // Somebody says yes without having done anything.
        m.StaysDead = false;
        run = await RunAsync(host, Only("audio.unplug"), new FakeUser { Otherwise = PromptReply.Continue });
        Assert.Equal((CheckOutcome.NotRun, "verify.result.audio.unplug.stillThere"), (run.Checks[0].Outcome, run.Checks[0].Summary.Key));
    }

    [Fact]
    public async Task Changing_the_microphone_works_and_needs_a_second_one()
    {
        await using var host = new FakeHost();
        var run = await RunAsync(host, Only("audio.switch"), new FakeUser { Otherwise = PromptReply.Continue });
        Assert.Equal(CheckOutcome.NotConnected, run.Overall);
        var user = new FakeUser().Does("secondMicrophone", () => host.Devices.Add(new FakeMicrophone("mic-2") { IsDefault = false }));
        run = await RunAsync(host, Only("audio.switch"), user);
        Assert.True(run.Overall == CheckOutcome.Passed, Describe(run));
        Assert.Equal(3, host.Devices.Opened);
    }

    [Fact]
    public async Task Sample_rates_the_driver_refuses_are_named()
    {
        await using var host = new FakeHost(microphone: false);
        host.Devices.Add(new FakeMicrophone("m") { SupportedRates = [32000, 24000, 48000], BrokenRates = [48000] });
        var run = await RunAsync(host, Only("audio.samplerates"), new FakeUser { Otherwise = PromptReply.Continue });
        Assert.Equal(CheckOutcome.Attention, run.Overall);
        Assert.Equal(("24000", "48000"), (run.Checks[0].Facts["rates_working"], run.Checks[0].Facts["rates_failing"]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Lost_sound_is_found_whether_windows_reports_it_or_not(bool announced)
    {
        await using var host = new FakeHost(microphone: false);
        host.Devices.Add(new FakeMicrophone("m") { LossSeconds = 0.15, LossEvery = 3, LossAnnounced = announced });
        var run = await RunAsync(host, "audio.continuous");
        var c = run.Checks[0];
        Assert.True(c is { Outcome: CheckOutcome.Failed, Summary.Key: "verify.sound.lostMuch" }, Describe(run));
        Assert.Equal(150, Value(c, "longest_gap"), 5.0);
        Assert.InRange(Value(c, "lost_share"), 3, 6);
        // One every three seconds. How long the recording gets beyond what was asked for depends on how busy the test PC is.
        Assert.Equal(Value(c, "recorded") / 3, Value(c, "interruptions"), 1.01);
    }

    [Fact]
    public async Task A_bad_sound_is_described()
    {
        async Task<CheckResult> With(Func<int, float[]> sound, int sampleRate = 32000)
        {
            await using var host = new FakeHost(speed: 25, microphone: false);
            host.Devices.Add(new FakeMicrophone("m") { Sound = sound, SampleRate = sampleRate });
            return (await RunAsync(host, "audio.quality")).Checks[0];
        }
        var results = await Task.WhenAll(
            With(rate => new float[rate]),
            With(rate => [.. Signals.Sine(rate, 1, 200, 6).Select(x => Math.Clamp(x, -1, 1))]),
            With(rate => Signals.WhiteNoise(rate, 1, -90, 1)),
            // Forty samples are left out, once a second.
            With(rate => { var s = Signals.Sine(rate + 40, 1, 50, -10); s = [.. s[..(rate / 2 + 20)], .. s[(rate / 2 + 60)..]]; return s[..rate]; }),
            With(rate => Signals.WhiteNoise(rate, 1, -40, 1), sampleRate: 16000)); // a telephone headset
        Assert.Equal((CheckOutcome.Failed, "verify.result.audio.quality.nothing"), (results[0].Outcome, results[0].Summary.Key));
        Assert.Equal((CheckOutcome.Attention, "verify.result.audio.quality.clipping"), (results[1].Outcome, results[1].Summary.Key));
        Assert.Equal((CheckOutcome.Attention, "verify.result.audio.quality.quiet"), (results[2].Outcome, results[2].Summary.Key));
        Assert.Equal((CheckOutcome.Attention, "verify.result.audio.quality.jumps"), (results[3].Outcome, results[3].Summary.Key));
        Assert.Equal((CheckOutcome.Attention, "verify.result.audio.quality.narrow"), (results[4].Outcome, results[4].Summary.Key));
    }

    [Fact]
    public async Task Sound_that_windows_changes_and_a_muted_microphone_are_noticed()
    {
        await using var host = new FakeHost(speed: 25, microphone: false);
        host.Devices.Add(new FakeMicrophone("a") { RawActive = Tristate.No, Effects = Tristate.Yes });
        host.Devices.Add(new FakeMicrophone("b") { Muted = true });
        Assert.Equal("verify.result.audio.capture.processed", (await RunAsync(host, Only("audio.capture") with { MicrophoneId = "a" })).Checks[0].Summary.Key);
        Assert.Equal((CheckOutcome.Failed, "verify.result.audio.capture.muted"), ((await RunAsync(host, Only("audio.capture") with { MicrophoneId = "b" })).Checks[0] is var c ? c.Outcome : default, c.Summary.Key));
    }
}
