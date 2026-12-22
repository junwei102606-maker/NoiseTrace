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

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>Runs the real checks on a pretended PC and looks after every run whether anything was left behind.</summary>
internal static class Bench
{
    internal static readonly JsonLocalizer Texts = Register(new JsonLocalizer());

    internal static JsonLocalizer Register(JsonLocalizer l) => l.RegisterAssembly(typeof(Terms).Assembly).RegisterAssembly(typeof(HardwareText).Assembly).RegisterAssembly(typeof(SessionAnalyzer).Assembly)
        .RegisterAssembly(typeof(ReportExporter).Assembly).RegisterAssembly(typeof(FeatureExtractor).Assembly).RegisterAssembly(typeof(AudioText).Assembly)
        .RegisterAssembly(typeof(VerificationRun).Assembly).RegisterAssembly(typeof(VerificationEngine).Assembly);

    /// <summary>Short, and generous where the speed of the test PC would decide.</summary>
    internal static readonly EngineCheckOptions Short = new()
    {
        CaptureSeconds = 6, OpenSeconds = 6, RefreshSeconds = 6, RateSeconds = 1, SwitchSeconds = 0.5, PromptSeconds = 60, StepSeconds = 8, WorkSeconds = 2, OwnRecordingSeconds = 14, StandInSeconds = 1.2,
        SpeedSeconds = 0.1, StoredSeconds = 4, OpenCloseCycles = 2, DiskMegabytes = 2, MaxDelaySeconds = 1000,
    };

    internal static VerificationRunner Runner(FakeHost host, EngineCheckOptions? options = null, Func<bool>? minimized = null) =>
        new(EngineChecks.Create(new ReportExporter(Texts), new SessionAnalyzer(), Texts, minimized, options ?? Short), () => host, new VerificationStore(host.RunFolder, host.TemporaryDirectory, host.Library), host.Clock);

    internal static async Task<VerificationRun> RunAsync(FakeHost host, VerificationRequest request, FakeUser? user = null, EngineCheckOptions? options = null, Func<bool>? minimized = null, CancellationToken? cancellation = null,
        IProgress<VerificationProgress>? progress = null)
    {
        var run = await Runner(host, options, minimized).RunAsync(request, user ?? new FakeUser(), progress, cancellation ?? TestContext.Current.CancellationToken);
        Assert.Empty(host.Left); // after every single run, however it went
        Speaks(run);
        return run;
    }

    internal static Task<VerificationRun> RunAsync(FakeHost host, params string[] ids) => RunAsync(host, new VerificationRequest { Mode = VerificationMode.Custom, CheckIds = ids, ContinuousSeconds = 14 });

    internal static VerificationRequest Only(params string[] ids) => new() { Mode = VerificationMode.Custom, CheckIds = ids, ContinuousSeconds = 14 };

    internal static CheckResult Of(VerificationRun run, string id) => run.Checks.Single(c => c.Id == id);
    internal static double Value(CheckResult result, string id) => result.Measurements.Single(m => m.Id == id).Value;
    internal static string Describe(VerificationRun run) => string.Join("\n", run.Checks.Select(c => $"{c.Id}: {c.Outcome} \"{Texts.Resolve(c.Summary)}\" {c.Error} {string.Join(", ", c.Measurements.Select(m => $"{m.Id}={m.Value}"))} {string.Join(", ", c.Facts.Select(f => $"{f.Key}={f.Value}"))}"));

    /// <summary>Every result can be said in both languages, explains what is wrong, and gives nobody away.</summary>
    internal static void Speaks(VerificationRun run)
    {
        foreach (var c in run.Checks)
        {
            foreach (var text in new[] { c.Summary, c.Title }.Concat(c.Causes).Concat(c.Advice).Concat(c.Measurements.Select(m => m.Label)))
                foreach (var language in new[] { "en", "zh-CN" })
                    Assert.True(Texts.HasKey(text.Key, language), $"{c.Id}: {text.Key} ({language})");
            Assert.DoesNotContain("{", Texts.Resolve(c.Summary));
            Assert.All(c.Measurements, m => Assert.True(double.IsFinite(m.Value), m.Id));
            if (c.Outcome is CheckOutcome.Failed or CheckOutcome.PermissionDenied or CheckOutcome.NotConnected) Assert.True(c.Advice.Count > 0, $"{c.Id} gives no advice");
            // The name of a device may appear under the keys that can be left out of a package, and nowhere else.
            var text2 = JsonSerializer.Serialize(c with { Facts = c.Facts.Where(f => !CheckResult.SensitiveFacts.Contains(f.Key)).ToDictionary() });
            foreach (var secret in (string[])["somebody", Environment.UserName, Environment.MachineName, "\\\\Users", "mic-1", "noisetrace-verify-"])
                if (secret.Length > 3)
                    Assert.False(text2.Contains(secret, StringComparison.OrdinalIgnoreCase), $"{c.Id} contains {secret}");
        }
    }

    internal static void Same(CheckOutcome expected, VerificationRun run, params string[] except)
    {
        foreach (var c in run.Checks.Where(c => !except.Contains(c.Id))) Assert.True(c.Outcome == expected, Describe(run));
    }
}

/// <summary>Does something once, as soon as the display shows a certain state.</summary>
internal sealed class Act(Func<VerificationProgress, bool> when, Action action) : IProgress<VerificationProgress>
{
    private bool _done;
    public void Report(VerificationProgress value)
    {
        if (_done || !when(value)) return;
        _done = true;
        action();
    }
}
