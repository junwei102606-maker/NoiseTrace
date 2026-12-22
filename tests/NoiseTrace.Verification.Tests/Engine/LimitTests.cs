using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Verification.Engine;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>Where the checks draw their lines, on numbers instead of on the speed of the test PC.</summary>
public class LimitTests
{
    /// <summary>Just enough of a run for a check that only judges.</summary>
    private sealed class Context(FakeHost host) : CheckContext
    {
        public override VerificationRequest Request { get; } = new() { Mode = VerificationMode.Full };
        public override IVerificationHost Host => host;
        public override VerificationRun Run { get; } = new() { Id = Guid.NewGuid(), Mode = VerificationMode.Full };
        public override Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken) => throw new NotSupportedException();
        public override void Report(double fraction, LocalizedText? activity = null, double levelDb = double.NaN) { }
        public override Task WaitWhilePausedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Update(Func<VerificationRun, VerificationRun> change) { }
        public override T? Get<T>(string key) where T : class => null;
        public override void Set(string key, object value) { }
    }

    private static readonly IReadOnlyList<ICheck> Checks = EngineChecks.Create(new Reporting.ReportExporter(Bench.Texts), null, Bench.Texts);

    private static T Check<T>() where T : ICheck => Checks.OfType<T>().Single();

    [Fact]
    public async Task Numbers_become_outcomes()
    {
        await using var host = new FakeHost();
        var c = new Context(host);
        void Is(CheckOutcome expected, CheckResult result, string? text = null)
        {
            Assert.True(result.Outcome == expected && (text is null || result.Summary.Key.EndsWith("." + text)), $"{result.Id}: {result.Outcome} {result.Summary}");
            if (expected is CheckOutcome.Attention or CheckOutcome.Failed) Assert.True(result is { Causes.Count: > 0, Advice.Count: > 0 }, result.Id);
        }

        var clock = Check<ClockCheck>();
        Is(CheckOutcome.NotRun, clock.Judge(c, (ClockFit?)null), "tooShort");
        Is(CheckOutcome.NotRun, clock.Judge(c, new ClockFit(50, 800, 10)), "tooShort"); // measured, but nobody knows how well
        Is(CheckOutcome.Passed, clock.Judge(c, new ClockFit(-300, 5, 300)));
        Is(CheckOutcome.Passed, clock.Judge(c, new ClockFit(1100, 200, 60))); // could still be fine
        Is(CheckOutcome.Attention, clock.Judge(c, new ClockFit(-1500, 5, 300)), "off");
        Is(CheckOutcome.Failed, clock.Judge(c, new ClockFit(88000, 5, 300)), "wrongRate"); // 44100 sold as 48000

        var speed = Check<BasicPerformanceCheck>();
        Is(CheckOutcome.Passed, speed.Judge(c, 60, 300, 5));
        Is(CheckOutcome.Attention, speed.Judge(c, 6, 300, 5), "slow");
        Is(CheckOutcome.Failed, speed.Judge(c, 1.5, 3000, 5), "tooSlow");
        Is(CheckOutcome.Attention, speed.Judge(c, 60, 3000, double.NaN), "memory");
        Assert.DoesNotContain(speed.Judge(c, 60, 3000, double.NaN).Measurements, m => m.Id == "cpu_own"); // not measured, so not there

        var memory = Check<MemoryCheck>();
        Is(CheckOutcome.Passed, memory.Judge(c, 12, 5, 10));
        Is(CheckOutcome.Passed, memory.Judge(c, 12, -3, -2));
        Is(CheckOutcome.Attention, memory.Judge(c, 12, 5, 60), "handles");
        Is(CheckOutcome.Attention, memory.Judge(c, 12, 40, 0), "memory");

        var load = Check<LoadCheck>();
        Is(CheckOutcome.Passed, load.Judge(c, [20, 30], [5], 12, 300, 10, 300), "ok");
        Is(CheckOutcome.Passed, load.Judge(c, [], [5], 12, 300, 10, 300), "okOwn");
        Is(CheckOutcome.Attention, load.Judge(c, [20], [], 80, 300, 10, 300), "ownLoad");
        Is(CheckOutcome.Attention, load.Judge(c, [20], [], 10, 700, 400, 300), "growth");
        Is(CheckOutcome.Attention, load.Judge(c, [], [], 10, 300, 0, 300), "noReadings");

        var refresh = Check<SensorRefreshCheck>();
        SensorDescriptor[] two = [.. FakeHardware.Standard.Take(2)];
        ProviderStatus[] fine = [new("A", true, 2)];
        Reading[] Every(double step, int count, Func<int, float> value) => [.. Enumerable.Range(0, count).Select(i => new Reading(i * step, i * step, [value(i), 1]))];
        Is(CheckOutcome.Passed, refresh.Judge(c, two, Every(1, 10, i => i), fine, 1, 0, 9.5));
        Is(CheckOutcome.Attention, refresh.Judge(c, two, Every(1, 5, i => i), fine, 1, 0, 9.5), "late"); // stopped in the middle
        Is(CheckOutcome.Attention, refresh.Judge(c, two, Every(1, 10, i => i), [new("A", true, 1), new("B", false, 1)], 1, 0, 9.5), "sourceSilent");
        Is(CheckOutcome.Passed, refresh.Judge(c, two, Every(1, 10, i => i), [new("A", true, 2), new("RTSS", false, 0)], 1, 0, 9.5)); // a source that was never there is no fault
        Is(CheckOutcome.Failed, refresh.Judge(c, [two[0]], Every(1, 10, _ => float.NaN), fine, 1, 0, 9.5), "empty");

        var verdict = new Verdict();
        var line = new BlockTimeline();
        for (var i = 0; i < 30000; i++) line.Add(i * 0.01 + (i > 100 ? 0.02 : 0), 48000, 480, i == 101 ? Core.Audio.AudioBlockFlags.Discontinuity : 0);
        Assert.False(Continuity.Judge(verdict, line, 0)); // 20 ms in five minutes
        Assert.True(Continuity.Judge(verdict, line, 3)); // but not when NoiseTrace itself was too slow
        Assert.Equal((CheckOutcome.Attention, "verify.why.busyPc"), (verdict.Outcome, verdict.Causes[0].Key));
    }

    [Fact]
    public void The_worst_problem_is_the_headline()
    {
        var v = new Verdict();
        Assert.Equal((CheckOutcome.Passed, "ok"), (v.Outcome, v.Summary(new("ok")).Key));
        v.Attention(new("a"), new("why"), new("do"));
        v.Attention(new("b"), new("why"), new("else"));
        v.Failed(new("c"));
        v.Attention(new("d"));
        Assert.Equal((CheckOutcome.Failed, "c"), (v.Outcome, v.Summary(new("ok")).Key));
        Assert.Equal((1, 2), (v.Causes.Count, v.Advice.Count));
    }
}
