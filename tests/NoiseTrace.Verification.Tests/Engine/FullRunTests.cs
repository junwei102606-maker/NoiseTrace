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
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting;
using NoiseTrace.Simulation;
using NoiseTrace.Verification.Engine;
using static NoiseTrace.Verification.Tests.Engine.Bench;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>The full programme with and without a microphone. Apart from the others, so that both can run at the same time.</summary>
public class FullRunTests
{
    [Fact]
    public async Task Without_a_microphone_everything_else_still_runs()
    {
        await using var host = new FakeHost(microphone: false);
        var user = new FakeUser().Does("load", () => host.Hardware_.Load = 0.7f);
        var run = await RunAsync(host, new VerificationRequest { Mode = VerificationMode.Full, ContinuousSeconds = 14 }, user);

        foreach (var c in run.Checks.Where(c => c.Id.StartsWith("audio.") || c.Id is "performance.background" or "performance.memory")) Assert.True(c.Outcome == CheckOutcome.NotConnected, Describe(run));
        foreach (var id in (string[])["system.hardware", "sensors.list", "sensors.refresh", "sensors.failure", "signal.spectrum", "load.change", "storage.replay", "storage.exports"]) Assert.True(Of(run, id).Outcome == CheckOutcome.Passed, Describe(run));
        Assert.Equal("computed", Of(run, "storage.replay").Facts["test_data"]);
        Assert.Equal("verify.result.storage.replay.okComputed", Of(run, "storage.replay").Summary.Key);
        Assert.Equal(["load"], user.Asked); // nobody is asked to unplug what is not there
        Assert.Equal(0, host.Devices.Opened);
    }

    /// <summary>The whole programme with a user who does everything: one long recording has to answer all questions about it.</summary>
    [Fact]
    public async Task The_full_mode_passes_with_a_user_who_helps()
    {
        await using var host = new FakeHost();
        var microphone = host.Devices.Add(new FakeMicrophone("mic-2") { IsDefault = false });
        microphone.Plugged = false;
        var hidden = false;
        FakeMicrophone first = null!;
        first = new FakeMicrophone("mic-3") { DriftPpm = 120 };
        host.Devices.Add(first);
        var user = new FakeUser().On("exclusive", PromptReply.Continue)
            .Does("load", () => host.Hardware_.Load = 0.8f)
            .Does("background", () => hidden = true)
            .Does("unplug", () => first.Plugged = false).Does("plugIn", () => first.Plugged = true);
        var run = await RunAsync(host, new VerificationRequest { Mode = VerificationMode.Full, ContinuousSeconds = 14, MicrophoneId = "mic-3" }, user, minimized: () => hidden);

        // Memory and speed of a test PC that runs other tests at the same time say nothing.
        Same(CheckOutcome.Passed, run, "performance.basic", "performance.load", "performance.memory", "system.windows", "storage.session", "storage.disk", "audio.sync");
        Assert.Equal(["exclusive", "background", "load", "unplug", "plugIn"], user.Asked);
        Assert.Equal("recording", Of(run, "storage.replay").Facts["test_data"]);
        Assert.Equal(0, Value(Of(run, "storage.replay"), "stretches_different"));
        Assert.True(Value(Of(run, "storage.replay"), "samples_compared") > 14 * 32000);
        Assert.Equal(9, Value(Of(run, "storage.exports"), "exports_ok"));
        Assert.Equal(120, Value(Of(run, "audio.clock"), "clock_difference"), 5.0);
        Assert.Contains("GpuPower", Of(run, "load.change").Facts["reacted"]);
        Assert.Equal("seen", Of(run, "performance.background").Facts["window_hidden"]);
        Assert.Equal(DataOrigin.Simulated, Of(run, "sensors.failure").Origin);
        Assert.Contains(Of(run, "audio.sync").Outcome, new[] { CheckOutcome.Passed, CheckOutcome.Attention });
        // Exclusive use only for the check that has asked for it.
        Assert.Equal([48000], host.Devices.Options.Where(o => o.ExclusiveMode).Select(o => o.SampleRate!.Value));
        Assert.NotEmpty(run.Performance);
    }
}
