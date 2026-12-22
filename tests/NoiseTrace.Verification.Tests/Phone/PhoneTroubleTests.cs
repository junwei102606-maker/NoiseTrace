using NoiseTrace.Probe;
using NoiseTrace.Probe.Tests;
using NoiseTrace.Verification.Engine;
using NoiseTrace.Verification.Tests.Engine;
using static NoiseTrace.Verification.Tests.Phone.PhoneBench;

namespace NoiseTrace.Verification.Tests.Phone;

/// <summary>Bad networks and connections that break.</summary>
public class PhoneNetworkTests
{
    [Fact]
    public async Task A_slow_and_uneven_network_is_described_and_loses_nothing()
    {
        await using var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { Delay = 0.15, Jitter = 0.1, StallEvery = 2, StallSeconds = 0.9 });
        var run = await bench.RunAsync(Short with { NetworkSeconds = 10, ContinuitySeconds = 20 }, ids: ["network", "continuity", "latency", "clock"]);
        Is(CheckOutcome.Attention, "slow", run, "network");
        Assert.InRange(Value(Of(run, "network"), "phone_round_trip"), 150, 500);
        Assert.True(Value(Of(run, "network"), "phone_round_trip_slow") > 600, Describe(run));
        Assert.True(Value(Of(run, "network"), "phone_jitter") > 20, Describe(run));
        Is(CheckOutcome.Passed, "ok", run, "continuity"); // late is not lost
        Is(CheckOutcome.Attention, "lagging", run, "latency");
        // Half of the round trip is what the time can be wrong by. That never passes for exact, whether the drift can be told or not.
        Assert.Contains(Of(run, "clock").Outcome, new[] { CheckOutcome.Attention, CheckOutcome.NotRun });
        Assert.InRange(Value(Of(run, "clock"), "phone_time_uncertainty"), 80, 200);
    }

    [Fact]
    public async Task A_network_that_is_too_narrow_for_the_sound_is_found_out()
    {
        // The sound needs 194 kB/s. Without it, there is room for the test data.
        await using var tight = new PhoneBench(pc => new ScriptedApp(pc, Speed) { BytesPerSecond = 300_000 });
        Is(CheckOutcome.Attention, "tight", await tight.RunAsync("network"), "network");
        await using var narrow = new PhoneBench(pc => new ScriptedApp(pc, Speed) { BytesPerSecond = 50_000 });
        var run = await narrow.RunAsync("network");
        Is(CheckOutcome.Failed, "tooSlow", run, "network");
        Assert.InRange(Value(Of(run, "network"), "phone_speed"), 0.2, 0.6);
    }

    [Fact]
    public async Task A_phone_that_vanishes_is_reported_once_and_not_waited_for_again()
    {
        await using var bench = new PhoneBench();
        bench.App.OnStep = step =>
        {
            if (step != "still") return;
            bench.App.StaysAway = true;
            bench.Work.Enqueue(bench.App.LoseNetworkAsync(1));
        };
        var run = await bench.RunAsync(Short with { ReturnSeconds = 3 });
        Is(CheckOutcome.Passed, "ok", run, "network");
        Is(CheckOutcome.Failed, "gone", run, "continuity");
        Assert.Equal(CheckOutcome.Failed, run.Overall);
        foreach (var id in new[] { "latency", "clock", "background", "reconnect", "recording", "positions" }) Is(CheckOutcome.NotRun, "before", run, id);
        Assert.InRange(run.Seconds, 1, 90);
    }

    /// <summary>The connection stays open, as when the system has frozen the app; only the silence gives it away.</summary>
    [Fact]
    public async Task A_phone_that_stops_answering_does_not_hold_up_the_run()
    {
        await using var bench = new PhoneBench(change: o => o with { IdleTimeout = TimeSpan.FromSeconds(6), ReconnectGracePeriod = TimeSpan.FromSeconds(8) });
        bench.App.OnStep = step => bench.App.IsFrozen |= step == "network";
        var run = await bench.RunAsync(Short with { ReturnSeconds = 3 }, ids: ["connect", "microphone", "network", "continuity"]);
        Assert.Equal(CheckOutcome.Failed, Of(run, "network").Outcome);
        Assert.True(Of(run, "continuity").Outcome is CheckOutcome.NotRun or CheckOutcome.Failed, Describe(run));
        Assert.InRange(run.Seconds, 1, 90);
    }

    [Fact]
    public async Task An_outage_longer_than_the_memory_of_the_phone_loses_what_it_has_to()
    {
        await using var bench = new PhoneBench();
        bench.User.On("phone.reconnect", new PromptReply { OptionId = "wifi" }).Does("phone.wifi", () => bench.Work.Enqueue(bench.App.LoseNetworkAsync(16)));
        var run = await bench.RunAsync("reconnect");
        Is(CheckOutcome.Passed, "okLong", run, "reconnect");
        Assert.InRange(Value(Of(run, "reconnect"), "phone_outage"), 15, 22);
        Assert.InRange(Value(Of(run, "reconnect"), "lost_sound"), 5000, 11000); // it keeps ten seconds
        Assert.Contains("Wi-Fi", Of(run, "reconnect").Facts["interruption"]);
    }

    [Fact]
    public async Task After_a_very_long_outage_the_phone_comes_back_as_a_new_one()
    {
        await using var bench = new PhoneBench(change: o => o with { ReconnectGracePeriod = TimeSpan.FromSeconds(4) });
        bench.User.On("phone.reconnect", new PromptReply { OptionId = "wifi" }).Does("phone.wifi", () => bench.Work.Enqueue(bench.App.LoseNetworkAsync(12)));
        var run = await bench.RunAsync("reconnect", "positions");
        Is(CheckOutcome.Attention, "newSession", run, "reconnect");
        Is(CheckOutcome.Passed, "ok", run, "positions"); // and everything after it goes on
        Assert.Single(bench.User.Asked, "phone.connect");
    }

    [Fact]
    public async Task A_phone_that_does_not_come_back_by_itself_fails()
    {
        await using var bench = new PhoneBench();
        bench.App.StaysAway = true;
        var run = await bench.RunAsync(Short with { ReturnSeconds = 3 }, ids: ["reconnect", "positions"]);
        Is(CheckOutcome.Failed, "notBack", run, "reconnect");
        Is(CheckOutcome.NotRun, "before", run, "positions");
        bench.User.On("phone.reconnect", PromptReply.Skip);
        await using var skipped = new PhoneBench();
        skipped.User.On("phone.reconnect", PromptReply.Skip);
        Is(CheckOutcome.NotRun, "skipped", await skipped.RunAsync("reconnect"), "reconnect");
    }

    /// <summary>What makers do to save battery: the app is stopped a moment after it has left the screen.</summary>
    [Fact]
    public async Task A_phone_that_holds_the_app_back_is_told_what_helps()
    {
        await using var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { HeldBackAfter = 1, Battery = "restricted" });
        var run = await bench.RunAsync(Short with { ScreenOffSeconds = 10, HiddenSeconds = 8 }, ids: ["background", "positions"]);
        Is(CheckOutcome.Failed, "darkStops", run, "background");
        var result = Of(run, "background");
        Assert.Equal("Restricted", result.Facts["phone_battery"]);
        Assert.Contains("verify.phone.do.batterySettings", result.Advice.Select(a => a.Key));
        Assert.True(Value(result, "phone_dark_lost") > 5000 && Value(result, "phone_hidden_lost") > 3000, Describe(run));
        Is(CheckOutcome.Passed, "ok", run, "positions"); // back on the screen it works again
    }
}

/// <summary>Phones and users that do not do what is expected of them. Nothing the phone says may decide anything on its own.</summary>
public class PhoneMistrustTests
{
    [Fact]
    public async Task Sound_that_is_missing_or_too_much_is_counted_here()
    {
        await using (var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { LostFrames = 1000, LossEvery = 4 }))
        {
            var run = await bench.RunAsync("continuity");
            Is(CheckOutcome.Attention, "lostSome", run, "continuity");
            Assert.InRange(Value(Of(run, "continuity"), "lost_sound"), 20, 120);
            Assert.InRange(Value(Of(run, "continuity"), "interruptions"), 2, 5);
        }
        await using (var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { LostFrames = 9600, LossEvery = 2 })) Is(CheckOutcome.Failed, "lostMuch", await bench.RunAsync("continuity"), "continuity");

        // It says 48000 and delivers 44100 without a word: every pitch would be wrong by nine percent.
        await using var lie = new PhoneBench(pc => new ScriptedApp(pc, Speed) { RealRate = 44100 });
        var lied = await lie.RunAsync("microphone", "continuity");
        Is(CheckOutcome.Failed, "wrongRate", lied, "microphone");
        Assert.InRange(Value(Of(lied, "microphone"), "phone_real_rate"), 43000, 45200);
        Assert.Equal(CheckOutcome.Failed, Of(lied, "continuity").Outcome);
        await using var fast = new PhoneBench(pc => new ScriptedApp(pc, Speed) { RealRate = 52000 });
        Is(CheckOutcome.Failed, "tooMany", await fast.RunAsync("continuity"), "continuity");
    }

    [Fact]
    public async Task Silence_clipping_and_processing_are_noticed()
    {
        await using (var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { Sound = new float[48000] })) Is(CheckOutcome.Failed, "mute", await bench.RunAsync("microphone"), "microphone");
        var loud = new float[48000];
        for (var i = 0; i < loud.Length; i++) loud[i] = (float)Math.Clamp(3 * Math.Sin(2 * Math.PI * 400 * i / 48000), -1, 1);
        await using (var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { Sound = loud })) Is(CheckOutcome.Attention, "clipping", await bench.RunAsync("microphone"), "microphone");
        await using (var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { ProcessesSound = true, Source = "mic" }))
        {
            var run = await bench.RunAsync("microphone");
            Is(CheckOutcome.Attention, "processed", run, "microphone");
            Assert.Equal("mic", Of(run, "microphone").Facts["capture_source"]);
        }
    }

    [Fact]
    public async Task Refusals_on_the_phone_are_no_failures()
    {
        await using (var bench = new PhoneBench())
        {
            bench.User.Does("phone.microphone", () => bench.App.Skip("microphone", "denied"));
            var run = await bench.RunAsync("microphone", "continuity", "network");
            Is(CheckOutcome.PermissionDenied, "denied", run, "microphone");
            Is(CheckOutcome.NotRun, "silent", run, "continuity");
            Is(CheckOutcome.Passed, "ok", run, "network");
            Assert.Single(bench.User.Asked, "phone.microphone");
        }
        await using var other = new PhoneBench();
        // Skipped on the phone; for the recording its memory is full.
        other.App.OnStep = step => { if (step is "screen-off" or "background" or "positions") other.App.Skip(step); };
        foreach (var prompt in new[] { "phone.screenOff", "phone.home", "phone.place" }) other.User.Does(prompt, () => { });
        var skipped = await other.RunAsync("background", "positions");
        Is(CheckOutcome.NotRun, "skipped", skipped, "background");
        Is(CheckOutcome.NotRun, "skipped", skipped, "positions");
    }

    [Fact]
    public async Task Recordings_that_are_not_what_was_asked_for_do_not_pass()
    {
        await using (var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { SendsRubbishAsFile = true })) Is(CheckOutcome.Failed, "unreadable", await bench.RunAsync("recording"), "recording");
        await using (var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { RecordingFactor = 0.4 })) Is(CheckOutcome.Failed, "wrongLength", await bench.RunAsync("recording"), "recording");
        await using (var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { Sound = new float[48000] })) Is(CheckOutcome.Failed, "mute", await bench.RunAsync("recording"), "recording");
        await using var full = new PhoneBench();
        full.App.OnStep = step => { if (step == "recording") full.App.Skip(step, "storage"); };
        Is(CheckOutcome.Failed, "storage", await full.RunAsync("recording"), "recording");
    }

    /// <summary>The server ends the session of a phone that floods it; the run goes on without it.</summary>
    [Fact]
    public async Task A_flood_ends_the_connection_and_not_the_run()
    {
        await using var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed)
        {
            Report = new { type = "device", check = 1, maker = "Ivy's own phone", model = "C:\\Users\\Ivy", android = "192.168.1.5; x", app = "https://evil", inputs = new[] { "Ivy's headset" } },
        });
        bench.App.OnStep = step =>
        {
            if (step == "still")
                for (var i = 0; i < 500; i++) bench.App.Say(new { type = "status", state = "capturing" });
        };
        var run = await bench.RunAsync(Short with { ReturnSeconds = 2 }, ids: ["device", "continuity", "positions"]);
        Is(CheckOutcome.Attention, "incomplete", run, "device");
        var facts = Of(run, "device").Facts;
        Assert.Equal("other", facts["phone_maker"]);
        Assert.DoesNotContain(facts, f => f.Key != "phone_model" && f.Value.Contains("Ivy", StringComparison.Ordinal));
        Assert.Equal((false, false), (facts.ContainsKey("phone_android"), facts.ContainsKey("phone_app")));
        Is(CheckOutcome.Failed, "gone", run, "continuity");
        Is(CheckOutcome.NotRun, "before", run, "positions");
    }
}

/// <summary>The clocks of the phone run differently from the one of the PC; the true values are known here.</summary>
public class PhoneClockTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(180, -40, 0.03)]
    [InlineData(-350, 60, 0.15)]
    public async Task The_difference_of_the_clocks_is_found_within_the_uncertainty_that_is_given(double drift, double skew, double jitter)
    {
        await using var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { DriftPpm = drift, SkewPpm = skew, Jitter = jitter });
        var run = await bench.RunAsync(Short with { ContinuitySeconds = 80 }, ids: ["continuity", "clock"]);
        output.WriteLine(Describe(run));
        // Nothing is lost. On a busy test PC the uneven answers may move the estimated time, which is said and is no failure.
        var continuity = Of(run, "continuity");
        Assert.True((continuity.Outcome, continuity.Summary.Key) is (CheckOutcome.Passed, "verify.result.phone.continuity.ok") or (CheckOutcome.Attention, "verify.result.phone.continuity.corrected"), Describe(run));
        Assert.Equal(0, Value(continuity, "lost_sound"));
        var result = Of(run, "clock");
        // On a busy test PC the simulated network is worse than it was told to be. Then the honest answer is that it is not known.
        if (result.Outcome == CheckOutcome.NotRun) return;
        Assert.True(result.Outcome == CheckOutcome.Passed, Describe(run));
        var (found, uncertainty) = (Value(result, "clock_difference"), Value(result, "clock_uncertainty"));
        // The rate of the samples is what counts, whatever the other clock of the phone does.
        Assert.True(Math.Abs(found - drift) < uncertainty && uncertainty < 1000, Describe(run));
    }
}
