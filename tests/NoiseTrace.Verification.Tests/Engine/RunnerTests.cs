using System.Text.Json;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Engine;
using NoiseTrace.Verification.Engine;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>The runner with checks made for the purpose: order, pause, cancellation, errors, and that nothing is left behind.</summary>
public class RunnerTests
{
    /// <summary>A check that does what the test says.</summary>
    private sealed class Step(string id, Func<CheckContext, CancellationToken, Task> work, CheckNeeds needs = CheckNeeds.Nothing, CheckOutcome outcome = CheckOutcome.Passed, double seconds = 1) : ICheck
    {
        public int Runs;
        public CheckInfo Info { get; } = new() { Id = id, Group = CheckGroup.System, ExpectedSeconds = seconds, Needs = needs, Modes = [VerificationMode.Quick, VerificationMode.Full, VerificationMode.Phone] };

        public async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Runs);
            await work(context, cancellationToken);
            return context.Result(this, outcome, new LocalizedText("x"));
        }
    }

    private static Step Fine(string id, CheckNeeds needs = CheckNeeds.Nothing) => new(id, (_, _) => Task.CompletedTask, needs);

    private sealed class Collect : IProgress<VerificationProgress>
    {
        public readonly List<VerificationProgress> All = [];
        public void Report(VerificationProgress value) { lock (All) All.Add(value); }
        public bool Any(Func<VerificationProgress, bool> test) { lock (All) return All.Any(test); }
    }

    private static readonly VerificationRequest Quick = new() { Mode = VerificationMode.Quick };

    private static VerificationRunner Runner(FakeHost host, IVerificationStore store, RunnerOptions? options, params ICheck[] checks) => new(checks, () => host, store, host.Clock, options: options);

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 1000, "did not happen in time");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Runs_the_plan_in_order_and_stores_after_every_check()
    {
        await using var host = new FakeHost();
        var store = new VerificationStore(host.RunFolder);
        var seen = new List<string>();
        Step Watching(string id) => new(id, (c, _) =>
        {
            // What an earlier check has found is on the disk already.
            var stored = new VerificationStore(host.RunFolder).List().Single();
            seen.Add($"{id}: {stored.Count(CheckOutcome.Passed)} of {stored.Checks.Count}");
            Assert.StartsWith(host.TemporaryDirectory, c.Host.TemporaryDirectory);
            File.WriteAllText(Path.Combine(c.Host.TemporaryDirectory, id + ".txt"), "x");
            return Task.CompletedTask;
        });
        var progress = new Collect();
        var runner = Runner(host, store, null, Watching("a"), Watching("b"), Watching("c"));

        var run = await runner.RunAsync(Quick, new FakeUser(), progress, TestContext.Current.CancellationToken);

        Assert.Equal(["a: 0 of 3", "b: 1 of 3", "c: 2 of 3"], seen);
        Assert.Equal(["a", "b", "c"], run.Checks.Select(c => c.Id));
        Assert.Equal(CheckOutcome.Passed, run.Overall);
        Assert.False(run.Cancelled || run.Interrupted);
        Assert.True(run.Seconds > 0);
        Assert.Equal(DataOrigin.Simulated, run.Origin);
        Assert.All(run.Checks, c => Assert.Equal(DataOrigin.Simulated, c.Origin));
        Assert.Equal(run.Id, store.List().Single().Id);
        Assert.False(runner.IsRunning);
        Assert.NotEmpty(run.Performance);
        Assert.True(run.Performance[^1].MemoryMegabytes > 1);
        Assert.Equal(1, progress.All[^1].Fraction);
        Assert.Equal(3, progress.All[^1].Finished.Count);
        Assert.True(progress.All.Zip(progress.All.Skip(1)).All(p => p.First.Fraction <= p.Second.Fraction), "progress went back");
        Assert.Empty(host.Left);
    }

    [Fact]
    public async Task An_error_or_a_hanging_check_does_not_end_the_run_and_its_message_is_not_kept()
    {
        await using var host = new FakeHost(speed: 100);
        var store = new VerificationStore(host.RunFolder);
        var stuck = new TaskCompletionSource();
        ICheck[] checks =
        [
            new Step("throws", (_, _) => throw new InvalidOperationException("C:\\Users\\Somebody")),
            new Step("full", (_, _) => throw new InvalidOperationException("x", FakeLibrary.DiskFull)),
            new Step("hangs", async (c, _) => { await c.AskAsync(new VerificationPrompt { Id = "p", Kind = PromptKind.Instruction, Title = new("a"), Text = new("b") }, default); await stuck.Task; }),
            Fine("after"),
        ];
        var runner = Runner(host, store, new RunnerOptions { HangSeconds = 20, HangFactor = 0, StopTime = TimeSpan.FromMilliseconds(100) }, checks);

        var run = await runner.RunAsync(Quick, new FakeUser(), cancellationToken: TestContext.Current.CancellationToken);
        stuck.SetResult();

        Assert.Equal([CheckOutcome.Failed, CheckOutcome.Failed, CheckOutcome.Failed, CheckOutcome.Passed], run.Checks.Select(c => c.Outcome));
        Assert.Equal("InvalidOperationException 0x80131509", run.Checks[0].Error);
        Assert.Equal("verify.why.diskFull", run.Checks[1].Causes.Single().Key);
        Assert.Equal("verify.run.hung", run.Checks[2].Summary.Key);
        Assert.StartsWith("TimeoutException", run.Checks[2].Error);
        Assert.DoesNotContain("Somebody", JsonSerializer.Serialize(run));
        Assert.Empty(host.Left);
    }

    /// <summary>Waiting for the user is no hanging, however long it takes.</summary>
    [Fact]
    public async Task Waiting_for_an_answer_is_not_taken_for_a_hang()
    {
        await using var host = new FakeHost(speed: 100);
        var check = new Step("asks", async (c, t) => await c.AskAsync(new VerificationPrompt { Id = "p", Kind = PromptKind.Instruction, Title = new("a"), Text = new("b") }, t));
        var user = new FakeUser().On("p", async t => { await Task.Delay(600, t); return PromptReply.Continue; }); // a minute for the check

        var run = await Runner(host, new VerificationStore(host.RunFolder), new RunnerOptions { HangSeconds = 20, HangFactor = 0 }, check).RunAsync(Quick, user, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(CheckOutcome.Passed, run.Checks[0].Outcome);
        Assert.True(run.Checks[0].Seconds < 20, $"{run.Checks[0].Seconds} s");
        Assert.True(run.Seconds > 50);
    }

    [Fact]
    public async Task Cancelling_stops_quickly_keeps_what_was_found_and_closes_everything()
    {
        await using var host = new FakeHost();
        var store = new VerificationStore(host.RunFolder);
        using var cancel = new CancellationTokenSource();
        var open = new TaskCompletionSource();
        ICheck[] checks =
        [
            Fine("done"),
            new Step("listens", async (c, t) =>
            {
                var monitor = new AudioMonitor();
                c.Set(RunKeys.Monitor, monitor); // never closed by the check itself
                await monitor.StartAsync(() => c.Host.AudioDevices.Open(null, new AudioCaptureOptions()), t);
                File.WriteAllText(Path.Combine(c.Host.TemporaryDirectory, "sound"), "x");
                open.SetResult();
                await Task.Delay(Timeout.Infinite, t);
            }, CheckNeeds.Microphone),
            Fine("later"),
        ];
        var running = Runner(host, store, null, checks).RunAsync(Quick, new FakeUser(), cancellationToken: cancel.Token);
        await open.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(1, host.Devices.Open_);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        cancel.Cancel();
        var run = await running;

        Assert.True(watch.Elapsed.TotalSeconds < 1.5, $"took {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.True(run.Cancelled);
        Assert.Equal([CheckOutcome.Passed, CheckOutcome.NotRun, CheckOutcome.NotRun], run.Checks.Select(c => c.Outcome));
        Assert.All(run.Checks.Skip(1), c => Assert.Equal("verify.run.cancelled", c.Summary.Key));
        Assert.True(store.Get(run.Id)!.Cancelled);
        Assert.Empty(host.Left);
    }

    /// <summary>A check that ignores the cancellation is left behind; what it opens or reports afterwards has no effect.</summary>
    [Fact]
    public async Task A_check_that_does_not_stop_is_left_behind()
    {
        await using var host = new FakeHost();
        using var cancel = new CancellationTokenSource();
        var goOn = new TaskCompletionSource();
        var ended = new TaskCompletionSource();
        var check = new Step("deaf", async (c, _) =>
        {
            cancel.Cancel();
            await goOn.Task;
            var monitor = new AudioMonitor();
            await monitor.StartAsync(() => c.Host.AudioDevices.Open(null, new AudioCaptureOptions()), CancellationToken.None);
            c.Set(RunKeys.Monitor, monitor);
            c.Update(r => r with { Notes = "late" });
            ended.SetResult();
        });
        var store = new VerificationStore(host.RunFolder);

        var run = await Runner(host, store, new RunnerOptions { StopTime = TimeSpan.FromMilliseconds(100) }, check).RunAsync(Quick, new FakeUser(), cancellationToken: cancel.Token);
        goOn.SetResult();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await Until(() => host.Devices.Open_ == 0);

        Assert.True(run.Cancelled);
        Assert.Equal("", store.Get(run.Id)!.Notes);
        Assert.Empty(host.Left);
    }

    [Fact]
    public async Task Pausing_waits_for_the_measurement_and_leaves_prompts_answerable()
    {
        await using var host = new FakeHost();
        var progress = new Collect();
        var measuring = new TaskCompletionSource();
        var measured = new TaskCompletionSource();
        var second = Fine("second");
        ICheck[] checks =
        [
            new Step("first", async (c, t) =>
            {
                measuring.SetResult();
                await measured.Task.WaitAsync(t);
                await c.AskAsync(new VerificationPrompt { Id = "p", Kind = PromptKind.Instruction, Title = new("a"), Text = new("b") }, t);
            }),
            second,
        ];
        var user = new FakeUser();
        var runner = Runner(host, new VerificationStore(host.RunFolder), new RunnerOptions { ProgressInterval = TimeSpan.FromMilliseconds(10) }, checks);
        runner.Pause(); // without a run there is nothing to pause
        Assert.False(runner.IsPaused);
        var running = runner.RunAsync(Quick, user, progress, TestContext.Current.CancellationToken);
        await measuring.Task;

        runner.Pause();
        Assert.True(runner.IsPaused);
        await Until(() => progress.Any(p => p.Activity?.Key == "verify.run.pausing"));
        Assert.False(progress.Any(p => p.IsPaused)); // still measuring
        measured.SetResult();
        await Until(() => progress.Any(p => p.IsPaused));
        Assert.Equal(["p"], user.Asked);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(0, second.Runs);

        runner.Resume();
        var run = await running;
        Assert.Equal(2, run.Count(CheckOutcome.Passed));
        Assert.Equal(1, second.Runs);
    }

    [Fact]
    public async Task A_paused_run_can_be_cancelled()
    {
        await using var host = new FakeHost();
        using var cancel = new CancellationTokenSource();
        VerificationRunner runner = null!;
        runner = Runner(host, new VerificationStore(host.RunFolder), null, new Step("first", (_, _) => { runner.Pause(); return Task.CompletedTask; }), Fine("second"));
        var progress = new Collect();
        var running = runner.RunAsync(Quick, new FakeUser(), progress, cancel.Token);
        await Until(() => progress.Any(p => p.IsPaused));
        cancel.Cancel();
        var run = await running.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.True(run.Cancelled);
        Assert.Equal([CheckOutcome.Passed, CheckOutcome.NotRun], run.Checks.Select(c => c.Outcome));
        Assert.Empty(host.Left);
    }

    [Fact]
    public async Task A_second_run_at_the_same_time_is_refused_and_does_no_harm()
    {
        await using var host = new FakeHost();
        var go = new TaskCompletionSource();
        var runner = Runner(host, new VerificationStore(host.RunFolder), null, new Step("a", (_, t) => go.Task.WaitAsync(t)));
        var first = runner.RunAsync(Quick, new FakeUser(), cancellationToken: TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(Quick, new FakeUser(), cancellationToken: TestContext.Current.CancellationToken));
        go.SetResult();
        Assert.Equal(CheckOutcome.Passed, (await first).Overall);
        Assert.Equal(CheckOutcome.Passed, (await runner.RunAsync(Quick, new FakeUser(), cancellationToken: TestContext.Current.CancellationToken)).Overall); // and then it works again
    }

    [Fact]
    public async Task Without_what_a_check_needs_it_is_not_run_and_says_why()
    {
        await using var host = new FakeHost(microphone: false);
        ICheck[] checks = [Fine("free"), Fine("mic", CheckNeeds.Microphone), Fine("speaker", CheckNeeds.Speaker), Fine("phone", CheckNeeds.Phone)];
        async Task<VerificationRun> Run(VerificationRequest request) => await Runner(host, new VerificationStore(host.RunFolder), null, checks).RunAsync(request, new FakeUser(), cancellationToken: TestContext.Current.CancellationToken);
        (CheckOutcome, string)[] Of(VerificationRun r) => [.. r.Checks.Select(c => (c.Outcome, c.Summary.Key))];

        var run = await Run(Quick);
        Assert.Equal([(CheckOutcome.Passed, "x"), (CheckOutcome.NotConnected, "verify.run.noMicrophone"), (CheckOutcome.NotRun, "verify.run.noSoundConsent"), (CheckOutcome.NotRun, "verify.run.noPhoneConsent")], Of(run));
        Assert.Equal(1, run.Count(CheckOutcome.Passed));
        // In the full validation both are an offer: what was not chosen is not part of it.
        Assert.Equal(["free", "mic"], (await Run(new VerificationRequest { Mode = VerificationMode.Full })).Checks.Select(c => c.Id));
        Assert.Equal(["free", "mic", "phone"], (await Run(new VerificationRequest { Mode = VerificationMode.Full, WithPhone = true })).Checks.Select(c => c.Id));
        Assert.Equal(0, host.Loans); // nobody was disturbed for nothing

        run = await Run(new VerificationRequest { Mode = VerificationMode.Phone, WithTestSounds = true, MicrophoneId = "gone" });
        Assert.Equal([(CheckOutcome.Passed, "x"), (CheckOutcome.NotConnected, "verify.run.microphoneGone"), (CheckOutcome.NotConnected, "verify.run.noSpeaker"), (CheckOutcome.Passed, "x")], Of(run));

        host.Devices.Add(new FakeMicrophone("m"));
        host.Devices.MicrophoneAccessAllowed = Tristate.No;
        Assert.Equal((CheckOutcome.PermissionDenied, "verify.run.micDenied"), Of(await Run(Quick))[1]);

        host.Devices.MicrophoneAccessAllowed = Tristate.Yes;
        host.UserIsRecording = true;
        Assert.Equal((CheckOutcome.NotRun, "verify.run.recording"), Of(await Run(Quick))[1]);
        Assert.Equal(0, host.Devices.Opened);
    }

    /// <summary>Somebody who chooses only "delay" would otherwise get nothing but "not run", because nobody agreed to a volume.</summary>
    [Fact]
    public void A_chosen_check_brings_what_it_cannot_do_without()
    {
        var noise = NoiseTrace.Verification.Engine.Noise.NoiseChecks.Create(new NoiseTrace.Analysis.Diagnosis.SessionAnalyzer(), Bench.Texts);
        var runner = new VerificationRunner([Fine("a"), .. NoiseTrace.Verification.Engine.SoundChain.SoundChainChecks.All, .. noise], () => throw new InvalidOperationException(), null!);
        string[] Plan(params string[] ids) => [.. runner.Plan(new VerificationRequest { Mode = VerificationMode.Custom, CheckIds = ids, WithTestSounds = true }).Select(c => c.Id)];
        Assert.Equal(["a"], Plan("a"));
        Assert.Equal(["chain.prepare", "chain.latency"], Plan("chain.latency"));
        Assert.Equal(["noise.record", "noise.analysis", "noise.feedback"], Plan("noise.feedback"));
    }

    [Fact]
    public void The_plan_follows_mode_selection_and_consent()
    {
        var checks = new[] { Fine("a"), Fine("b", CheckNeeds.Speaker), Fine("c") };
        var runner = new VerificationRunner(checks, () => throw new InvalidOperationException(), null!);
        Assert.Equal(["a", "b", "c"], runner.Plan(Quick).Select(c => c.Id));
        Assert.Equal(0, runner.Plan(Quick)[1].ExpectedSeconds); // stays in the plan as "not run"
        Assert.Equal(1, runner.Plan(Quick with { WithTestSounds = true })[1].ExpectedSeconds);
        Assert.Equal(["a", "c"], runner.Plan(new VerificationRequest { Mode = VerificationMode.Custom, CheckIds = ["c", "a"] }).Select(c => c.Id));
        Assert.Empty(runner.Plan(new VerificationRequest { Mode = VerificationMode.Noise }));
        Assert.Throws<ArgumentException>(() => new VerificationRunner([Fine("a"), Fine("a")], () => null!, null!));
    }

    /// <summary>A disk that takes nothing must not cost the user the results either.</summary>
    [Fact]
    public async Task A_run_that_cannot_be_stored_still_returns_its_results()
    {
        await using var host = new FakeHost();
        var run = await Runner(host, new BrokenStore(), null, Fine("a")).RunAsync(Quick, new FakeUser(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(CheckOutcome.Passed, run.Overall);
    }

    private sealed class BrokenStore : IVerificationStore
    {
        public event Action? Changed { add { } remove { } }
        public IReadOnlyList<VerificationRun> List() => throw FakeLibrary.DiskFull;
        public int Damaged => 0;
        public VerificationRun? Get(Guid id) => null;
        public void Save(VerificationRun run) => throw FakeLibrary.DiskFull;
        public void Delete(Guid id) { }
        public IReadOnlyList<VerificationRun> RecoverInterrupted() => [];
    }

    [Fact]
    public void The_remaining_time_learns_from_what_has_been_measured()
    {
        CheckInfo[] plan = [.. Enumerable.Range(0, 4).Select(i => new CheckInfo { Id = "c" + i, Group = CheckGroup.System, ExpectedSeconds = 20 })];
        var time = new TimeEstimate(plan, new Dictionary<string, double> { ["c3"] = 7 });
        Assert.Equal(67, time.Now(-1, 0, 0).SecondsLeft, 1); // the last one took seven seconds here before
        time.Finished(0, 40, measured: true);
        time.Finished(1, 40, measured: true);
        var (fraction, left) = time.Now(-1, 0, 0);
        Assert.InRange(left, 40, 47); // twice as slow as expected, except for the one that is known
        Assert.InRange(fraction, 0.5, 0.75);
        Assert.InRange(time.Now(2, 10, 0.5).SecondsLeft, 15, 30);
        time.Finished(2, 1, measured: false); // skipped: says nothing about the speed
        Assert.Equal(7, time.Now(-1, 0, 0).SecondsLeft, 1);
    }

    [Fact]
    public async Task Performance_points_stay_few_and_reach_from_start_to_end()
    {
        var sampler = new PerformanceSampler(1, 50);
        for (var t = 0.0; t < 400; t += 1) sampler.Tick(t, null);
        sampler.Tick(400, null, now: true);
        var points = sampler.Points;
        Assert.InRange(points.Length, 25, 51);
        Assert.Equal(0, points[0].Time);
        Assert.Equal(400, points[^1].Time);
        Assert.True(points.Zip(points.Skip(1)).All(p => p.Second.Time > p.First.Time));

        // Lost sound of a microphone that is closed again still counts.
        await using var host = new FakeHost();
        var microphone = host.Devices.Add(new FakeMicrophone("loses") { IsDefault = false, LossSeconds = 0.05, LossEvery = 0.5 });
        await using var monitor = new AudioMonitor();
        await monitor.StartAsync(() => host.Devices.Open(microphone.Id, new AudioCaptureOptions()), TestContext.Current.CancellationToken);
        await Until(() => monitor.Status.Glitches >= 3);
        sampler.Tick(401, monitor, now: true);
        await monitor.StopAsync();
        sampler.Tick(402, null, now: true);
        Assert.True(sampler.Latest!.Value.Glitches >= 3);
    }
}
