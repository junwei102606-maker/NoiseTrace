using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Probe;
using NoiseTrace.Probe.Tests;
using NoiseTrace.Verification.Engine;
using NoiseTrace.Verification.Tests.Engine;
using static NoiseTrace.Verification.Tests.Phone.PhoneBench;

namespace NoiseTrace.Verification.Tests.Phone;

/// <summary>Whole runs with a phone that behaves, and with the kinds of phones that can do less.</summary>
public class PhoneRunTests(ITestOutputHelper output)
{
    [Fact]
    public async Task A_good_phone_passes_everything_and_is_told_what_is_going_on()
    {
        await using var bench = new PhoneBench();
        var run = await bench.RunAsync();
        output.WriteLine(Describe(run));
        foreach (var c in run.Checks) Assert.True(c.Outcome == CheckOutcome.Passed, Describe(run));
        Assert.Equal(11, run.Checks.Count);
        Assert.Equal(DataOrigin.Real, run.Origin);

        Assert.Equal("Pixel 9", Of(run, "device").Facts["phone_model"]);
        Assert.Equal(("Google", "17", "37", "0.12.0", "no"), (Of(run, "device").Facts["phone_maker"], Of(run, "device").Facts["phone_android"], Of(run, "device").Facts["phone_api"], Of(run, "device").Facts["phone_app"], Of(run, "device").Facts["emulator"]));
        Assert.Equal("unprocessed 44100/48000; voice-recognition 48000", Of(run, "device").Facts["phone_paths"]);
        Assert.InRange(Value(Of(run, "microphone"), "phone_real_rate"), 47000, 49000);
        Assert.True(Value(Of(run, "network"), "phone_speed") > 10);
        Assert.Equal(0, Value(Of(run, "continuity"), "lost_sound"));
        Assert.Equal(2, Value(Of(run, "reconnect"), "phone_interruptions"));
        Assert.Equal(0, Value(Of(run, "reconnect"), "lost_sound"));
        Assert.Equal(4, Value(Of(run, "recording"), "recorded"), 0.3);
        Assert.Equal(3, Value(Of(run, "positions"), "phone_places"));

        // The phone was guided from the first step to the end, in this order.
        Assert.Equal(["connect", "device", "microphone", "listen", "network", "still", "screen-off", "background", "return", "reconnect", "recording", "positions"], bench.App.Steps.Distinct());
        await Eventually.TrueAsync(() => bench.App.EndedBecause is not null, "the goodbye");
        var last = bench.App.Checks.Last();
        Assert.Equal(("done", 11, 0), (last.GetProperty("state").GetString(), last.GetProperty("passed").GetInt32(), last.GetProperty("failed").GetInt32()));
        var numbers = bench.App.Checks.Where(c => c.TryGetProperty("number", out _)).Select(c => c.GetProperty("number").GetInt32()).ToList();
        Assert.Equal(numbers.Order(), numbers);
        Assert.All(bench.App.Checks.Where(c => c.TryGetProperty("count", out _)), c => Assert.Equal(11, c.GetProperty("count").GetInt32()));

        // Switched on for this run only.
        Assert.Equal(ProbeState.Off, bench.Pc.Server.Status.State);
        Assert.Equal("server-stopping", bench.App.EndedBecause);
        Assert.Equal(["phone.connect", "phone.microphone", "phone.screenOff", "phone.home", "phone.return", "phone.reconnect", "phone.place", "phone.place", "phone.place"], bench.User.Asked);
    }

    [Fact]
    public async Task A_connection_of_the_user_is_used_and_left_alone()
    {
        await using var bench = new PhoneBench();
        await bench.Pc.Server.StartAsync(bench.Pc.Options, TestContext.Current.CancellationToken);
        await bench.App.ScanAsync();
        bench.App.StartMicrophone();
        await Eventually.TrueAsync(() => bench.Pc.Server.Status.State == ProbeState.Streaming, "sound");
        var run = await bench.RunAsync("connect", "network", "positions");
        Assert.True(run.Checks.All(c => c.Outcome == CheckOutcome.Passed), Describe(run));
        Assert.DoesNotContain("phone.connect", bench.User.Asked);
        Assert.Equal(ProbeState.Streaming, bench.Pc.Server.Status.State);
        Assert.Null(bench.App.EndedBecause);
        Assert.Equal("done", bench.App.Checks.Last().GetProperty("state").GetString());
        Assert.Equal(0, bench.App.Map!.Value.GetProperty("positions").GetArrayLength()); // those of the acoustic map are back
    }

    [Fact]
    public async Task Cancelling_in_the_middle_ends_everything_and_tells_the_phone()
    {
        await using var bench = new PhoneBench();
        using var cancel = new CancellationTokenSource();
        bench.App.OnStep = step => { if (step == "still") cancel.CancelAfter(300); };
        var run = await bench.RunAsync(cancellation: cancel.Token);
        Assert.True(run.Cancelled);
        Is(CheckOutcome.Passed, "ok", run, "network");
        Assert.All(new[] { "continuity", "clock", "recording", "positions" }, id => Assert.Equal(CheckOutcome.NotRun, Of(run, id).Outcome));
        Assert.Equal(ProbeState.Off, bench.Pc.Server.Status.State);
        await Eventually.TrueAsync(() => bench.App.EndedBecause is not null, "the goodbye");
        Assert.Equal("cancelled", bench.App.Checks.Last().GetProperty("state").GetString());
    }

    [Fact]
    public async Task Nobody_waits_twice_for_a_phone_that_never_comes()
    {
        await using var bench = new PhoneBench();
        bench.User.Does("phone.connect", () => { });
        var run = await bench.RunAsync(Short with { ConnectSeconds = 3 });
        Is(CheckOutcome.NotConnected, "nobodyCame", run, "connect");
        Assert.All(run.Checks.Skip(1), c => Assert.Equal((CheckOutcome.NotRun, "verify.phone.tell.before"), (c.Outcome, c.Summary.Key)));
        Assert.Equal(CheckOutcome.NotConnected, run.Overall); // nothing of it counts as passed
        Assert.Single(bench.User.Asked);
        Assert.Equal(ProbeState.Off, bench.Pc.Server.Status.State);

        bench.User.On("phone.connect", PromptReply.Skip);
        run = await bench.RunAsync();
        Is(CheckOutcome.NotRun, "skippedConnect", run, "connect");
        Assert.Equal(CheckOutcome.NotRun, run.Overall);

        bench.Host.UserIsRecording = true;
        run = await bench.RunAsync();
        Is(CheckOutcome.NotRun, "recording", run, "connect");
        Assert.Equal(2, bench.User.Asked.Count); // and nobody was asked for a phone
    }

    /// <summary>The user presses "Continue" although no phone is there, then lets the code run out: the question stays, and a new code appears.</summary>
    [Fact]
    public async Task Pairing_goes_on_until_the_phone_is_there()
    {
        await using var bench = new PhoneBench(change: o => o with { PairingTokenLifetime = TimeSpan.FromSeconds(2) });
        var (tries, first) = (0, "");
        bench.User.On("phone.connect", async token =>
        {
            if (++tries == 1)
            {
                first = bench.Pc.Server.Pairing!.Url;
                return PromptReply.Continue;
            }
            await Eventually.TrueAsync(() => bench.Pc.Server.Pairing is { } p && p.Url != first, "a new code");
            bench.Work.Enqueue(bench.App.ScanAsync());
            await Task.Delay(Timeout.Infinite, token);
            return PromptReply.Continue;
        });
        var run = await bench.RunAsync("connect", "device");
        Assert.True(run.Checks.All(c => c.Outcome == CheckOutcome.Passed), Describe(run));
        Assert.Equal(2, tries);
    }

    [Fact]
    public async Task An_app_from_before_validations_does_what_it_can()
    {
        await using var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { TakesPart = false, Version = "0.11.0" });
        // It cannot tell when its screen goes off, so the user has to say it.
        foreach (var prompt in new[] { "phone.screenOff", "phone.home", "phone.return" }) bench.User.On(prompt, PromptReply.Continue);
        var run = await bench.RunAsync();
        Is(CheckOutcome.Attention, "old", run, "device");
        Is(CheckOutcome.NotSupported, "oldApp", run, "recording");
        Is(CheckOutcome.Passed, "okNoSpeed", run, "network");
        Is(CheckOutcome.Passed, "ok", run, "background");
        Assert.Equal("said by the user", Of(run, "background").Facts["phone_state"]);
        foreach (var id in new[] { "connect", "microphone", "continuity", "latency", "clock", "reconnect", "positions" }) Assert.True(Of(run, id).Outcome == CheckOutcome.Passed, Describe(run));
        Assert.Equal("Pixel 9", Of(run, "device").Facts["phone_model"]);
        Assert.Empty(bench.App.Checks);
        Assert.Equal(CheckOutcome.Attention, run.Overall);
    }

    [Fact]
    public async Task The_browser_page_is_checked_as_far_as_it_goes()
    {
        await using var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { IsPage = true });
        var run = await bench.RunAsync();
        output.WriteLine(Describe(run));
        Is(CheckOutcome.Passed, "page", run, "connect");
        Assert.Equal(("browser", "Chrome 159"), (Of(run, "connect").Facts["phone_client"], Of(run, "connect").Facts["phone_browser"]));
        Is(CheckOutcome.Passed, "okPage", run, "microphone");
        Is(CheckOutcome.Passed, "okNoSpeed", run, "network");
        foreach (var id in new[] { "device", "background", "recording" }) Is(CheckOutcome.NotSupported, "browser", run, id);
        foreach (var id in new[] { "continuity", "latency", "clock", "reconnect", "positions" }) Assert.True(Of(run, id).Outcome == CheckOutcome.Passed, Describe(run));
        Assert.DoesNotContain("phone.screenOff", bench.User.Asked);
    }

    /// <summary>Whatever an emulator or a test signal delivers, nobody may take it for a phone that was checked.</summary>
    [Fact]
    public async Task Emulators_and_test_signals_never_pass_for_a_real_phone()
    {
        await using (var bench = new PhoneBench(pc => new ScriptedApp(pc, Speed) { IsEmulator = true, Source = "test-signal", Model = "sdk_gphone64_x86_64" }))
        {
            var run = await bench.RunAsync();
            Assert.DoesNotContain(run.Checks, c => c.Outcome == CheckOutcome.Passed);
            Assert.All(run.Checks, c => Assert.Equal("yes", c.Facts["emulator"]));
            Is(CheckOutcome.Attention, "emulator", run, "network");
            Assert.Contains("emulator", Texts.Resolve(Of(run, "network").Summary));
            Is(CheckOutcome.Attention, "testSignal", run, "microphone");
            Assert.Equal((DataOrigin.Simulated, DataOrigin.Simulated, DataOrigin.Real), (run.Origin, Of(run, "continuity").Origin, Of(run, "connect").Origin));
            Assert.Equal("test-signal", Of(run, "continuity").Facts["capture_source"]);
            Assert.Equal(CheckOutcome.Attention, run.Overall);
        }

        // An older app does not say it, but its name does.
        await using var old = new PhoneBench(pc => new ScriptedApp(pc, Speed) { TakesPart = false, Version = "0.11.0", Model = "Google sdk_gphone64_x86_64" });
        var again = await old.RunAsync("connect", "network");
        Assert.DoesNotContain(again.Checks, c => c.Outcome == CheckOutcome.Passed);
        Assert.Equal("yes", Of(again, "network").Facts["emulator"]);

        // A real phone with the test signal of a debug build: the line is checked, the microphone is not.
        await using var debug = new PhoneBench(pc => new ScriptedApp(pc, Speed) { Source = "test-signal" });
        var signal = await debug.RunAsync("microphone", "recording");
        Is(CheckOutcome.Attention, "testSignal", signal, "microphone");
        Is(CheckOutcome.Passed, "ok", signal, "recording");
        Assert.All(signal.Checks, c => Assert.Equal((DataOrigin.Simulated, "no"), (c.Origin, c.Facts["emulator"])));
        Assert.Equal(DataOrigin.Simulated, signal.Origin);
    }

    [Fact]
    public void Every_check_belongs_to_the_modes_phone_and_full_and_needs_the_consent()
    {
        var runner = new VerificationRunner(PhoneChecks.Create(new ProbeServer(), () => null!, Texts), () => null!, null!);
        Assert.Equal(11, runner.Plan(new VerificationRequest { Mode = VerificationMode.Phone }).Count);
        Assert.Empty(runner.Plan(new VerificationRequest { Mode = VerificationMode.Quick }));
        Assert.Equal(0, runner.Plan(new VerificationRequest { Mode = VerificationMode.Full }).Sum(c => c.ExpectedSeconds));
        Assert.InRange(runner.Plan(new VerificationRequest { Mode = VerificationMode.Full, WithPhone = true }).Sum(c => c.ExpectedSeconds), 180, 480);
        Assert.All(runner.Checks, c => Assert.Equal((CheckGroup.Phone, true), (c.Group, c.Needs.HasFlag(CheckNeeds.Phone))));
    }
}
