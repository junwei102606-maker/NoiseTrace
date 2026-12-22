using System.Collections.Concurrent;
using System.Text.Json;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Dsp;
using NoiseTrace.Engine;
using NoiseTrace.Hardware;
using NoiseTrace.Probe;
using NoiseTrace.Probe.Tests;
using NoiseTrace.Verification.Engine;
using NoiseTrace.Verification.Tests.Engine;

namespace NoiseTrace.Verification.Tests.Phone;

/// <summary>
/// The real checks, the real runner and the real server of the phone connection, on loopback; only the phone and its user are played. Everything
/// runs faster than real time.
/// </summary>
internal sealed class PhoneBench : IAsyncDisposable
{
    public const double Speed = 4;

    public static readonly JsonLocalizer Texts = new JsonLocalizer().RegisterAssembly(typeof(Terms).Assembly).RegisterAssembly(typeof(HardwareText).Assembly).RegisterAssembly(typeof(FeatureExtractor).Assembly)
        .RegisterAssembly(typeof(AudioText).Assembly).RegisterAssembly(typeof(MapLayout).Assembly).RegisterAssembly(typeof(VerificationRun).Assembly).RegisterAssembly(typeof(VerificationEngine).Assembly);

    public static readonly PhoneCheckOptions Short = new()
    {
        ConnectSeconds = 60, PromptSeconds = 40, ReturnSeconds = 8, MicrophoneSeconds = 8, NetworkSeconds = 6, TestBytes = 1 << 20, TestSeconds = 6, ContinuitySeconds = 16, ScreenOffSeconds = 6, HiddenSeconds = 5,
        OutageSeconds = 60, RecordingSeconds = 4, SettleSeconds = 0.5, PositionSeconds = 2, CalmPingSeconds = 0.1,
    };

    public FakeHost Host { get; } = new(Speed) { Origin = DataOrigin.Real };
    public ServerUnderTest Pc { get; }
    public ConcurrentQueue<Task> Work { get; } = new();
    /// <summary>For replacing single answers of the user.</summary>
    public FakeUser User { get; } = new();
    public ScriptedApp App { get; }

    public PhoneBench(Func<ServerUnderTest, ScriptedApp>? app = null, Func<ProbeServerOptions, ProbeServerOptions>? change = null)
    {
        Pc = new ServerUnderTest(Host.Clock, change);
        App = app?.Invoke(Pc) ?? new ScriptedApp(Pc, Speed);
        // Somebody who does what the prompts say, on the phone.
        User.Does("phone.connect", () => Work.Enqueue(App.ScanAsync())).Does("phone.microphone", App.StartMicrophone).Does("phone.screenOff", () => App.Look(false, false)).Does("phone.home", () => App.Look(true, false))
            .Does("phone.return", () => App.Look(true, true)).Does("phone.place", () => Work.Enqueue(PlaceAsync())).On("phone.reconnect", new PromptReply { OptionId = "cut" })
            .Does("phone.wifi", () => Work.Enqueue(App.LoseNetworkAsync(4)));
    }

    private async Task PlaceAsync()
    {
        await Task.Delay(60);
        App.MeasureWanted();
    }

    public IReadOnlyList<ICheck> Checks(PhoneCheckOptions? options = null) => PhoneChecks.Create(Pc.Server, () => Pc.Options, Texts, options ?? Short);

    public async Task<VerificationRun> RunAsync(PhoneCheckOptions? options = null, CancellationToken? cancellation = null, IProgress<VerificationProgress>? progress = null, params string[] ids)
    {
        var runner = new VerificationRunner(Checks(options), () => Host, new VerificationStore(Host.RunFolder, Host.TemporaryDirectory, Host.Library), Host.Clock);
        var request = ids.Length == 0 ? new VerificationRequest { Mode = VerificationMode.Phone, WithPhone = true } : new VerificationRequest { Mode = VerificationMode.Custom, CheckIds = [.. ids.Select(i => "phone." + i)] };
        var run = await runner.RunAsync(request, User, progress, cancellation ?? TestContext.Current.CancellationToken);
        Assert.Empty(Host.Left);
        Speaks(run);
        return run;
    }

    public Task<VerificationRun> RunAsync(params string[] ids) => RunAsync(null, null, null, ids);

    public static CheckResult Of(VerificationRun run, string id) => run.Checks.Single(c => c.Id == "phone." + id);
    public static double Value(CheckResult result, string id) => result.Measurements.Single(m => m.Id == id).Value;
    public static string Describe(VerificationRun run) => string.Join("\n", run.Checks.Select(c =>
        $"{c.Id}: {c.Outcome} {c.Origin} {c.Seconds:0.0} s \"{Texts.Resolve(c.Summary)}\" {c.Error} [{string.Join(" ", c.Causes.Concat(c.Advice).Select(t => t.Key))}] {string.Join(", ", c.Measurements.Select(m => $"{m.Id}={m.Value}{m.Unit}"))} {string.Join(", ", c.Facts.Select(f => $"{f.Key}={f.Value}"))}"));

    public static void Is(CheckOutcome outcome, string text, VerificationRun run, string id)
    {
        var result = Of(run, id);
        Assert.True(result.Outcome == outcome && result.Summary.Key.EndsWith("." + text, StringComparison.Ordinal), $"{id} should be {outcome} {text}\n{Describe(run)}");
    }

    /// <summary>Every result can be said in both languages, and gives away nothing but the model, at the place where it can be left out.</summary>
    private void Speaks(VerificationRun run)
    {
        foreach (var c in run.Checks)
        {
            foreach (var text in new[] { c.Summary, c.Title }.Concat(c.Causes).Concat(c.Advice).Concat(c.Measurements.Select(m => m.Label)))
                foreach (var language in new[] { "en", "zh-CN" })
                    Assert.True(Texts.HasKey(text.Key, language), $"{c.Id}: {text.Key} ({language})");
            Assert.DoesNotContain("{", Texts.Resolve(c.Summary));
            Assert.All(c.Measurements, m => Assert.True(double.IsFinite(m.Value), m.Id));
            if (c.Outcome is CheckOutcome.Failed or CheckOutcome.PermissionDenied or CheckOutcome.NotConnected) Assert.True(c.Advice.Count > 0, $"{c.Id} gives no advice");
            if (c.Outcome == CheckOutcome.Passed) Assert.Empty(c.Causes);
            var said = JsonSerializer.Serialize(c with { Facts = c.Facts.Where(f => !CheckResult.SensitiveFacts.Contains(f.Key)).ToDictionary() });
            foreach (var secret in (string[])[App.Model, "127.0.0.1", Environment.UserName, Environment.MachineName, "noisetrace-verify-", "https://"])
                if (secret.Length > 3)
                    Assert.False(said.Contains(secret, StringComparison.OrdinalIgnoreCase), $"{c.Id} contains {secret}: {said}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        await ((Task)Task.WhenAll(Work)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await Pc.DisposeAsync();
        await Host.DisposeAsync();
    }
}
