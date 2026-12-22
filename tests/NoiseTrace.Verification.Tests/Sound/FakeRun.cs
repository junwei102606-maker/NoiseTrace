using System.Collections.Concurrent;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Verification.Engine;

namespace NoiseTrace.Verification.Tests.Sound;

internal sealed class FakeHost(IAudioDeviceService audio, ISpeakerOutput? speaker, IClock clock, ISessionStore? sessions = null, IHardwareMonitor? hardware = null) : IVerificationHost
{
    public DataOrigin Origin => DataOrigin.Simulated;
    public IAudioDeviceService AudioDevices => audio;
    public IHardwareMonitor Hardware => hardware ?? throw new NotSupportedException();
    public ISessionStore Sessions => sessions ?? throw new NotSupportedException();
    public ISpeakerOutput? Speaker => speaker;
    public IClock Clock => clock;
    public string TemporaryDirectory => throw new NotSupportedException();
    public bool RecordingRuns { get; set; }
    public int Borrowed;

    public Task<IAsyncDisposable?> BorrowAudioAsync(CancellationToken cancellationToken)
    {
        if (RecordingRuns) return Task.FromResult<IAsyncDisposable?>(null);
        Interlocked.Increment(ref Borrowed);
        return Task.FromResult<IAsyncDisposable?>(new Loan(this));
    }

    private sealed class Loan(FakeHost host) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            Interlocked.Decrement(ref host.Borrowed);
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A run without the runner: carries out checks one by one and answers their questions from a script.</summary>
internal sealed class FakeRun(IVerificationHost host, VerificationRequest request, Func<VerificationPrompt, CancellationToken, Task<PromptReply>> answer) : CheckContext
{
    private readonly ConcurrentDictionary<string, object> _left = new();
    private readonly Lock _gate = new();
    private VerificationRun _run = new() { Id = Guid.NewGuid(), Mode = request.Mode, Origin = host.Origin };

    public FakeRun(IVerificationHost host, VerificationRequest request, Func<VerificationPrompt, PromptReply> answer) : this(host, request, (p, _) => Task.FromResult(answer(p))) { }

    public List<VerificationPrompt> Asked { get; } = [];
    public List<(double Fraction, LocalizedText? Activity, double Level)> Reports { get; } = [];

    public override VerificationRequest Request { get; } = request;
    public override IVerificationHost Host { get; } = host;
    public override VerificationRun Run { get { lock (_gate) return _run; } }
    public override Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken)
    {
        lock (_gate) Asked.Add(prompt);
        return answer(prompt, cancellationToken);
    }
    public override void Report(double fraction, LocalizedText? activity = null, double levelDb = double.NaN)
    {
        lock (_gate) Reports.Add((fraction, activity, levelDb));
    }
    /// <summary>What the check is given when it asks whether the user wants a pause.</summary>
    public Func<Task>? Pause { get; set; }
    public override Task WaitWhilePausedAsync(CancellationToken cancellationToken) => Pause?.Invoke() ?? Task.CompletedTask;
    public override void Update(Func<VerificationRun, VerificationRun> change)
    {
        lock (_gate) _run = change(_run);
    }
    public override T? Get<T>(string key) where T : class => _left.GetValueOrDefault(key) as T;
    public override void Set(string key, object value) => _left[key] = value;

    public async Task<List<CheckResult>> CarryOutAsync(IEnumerable<ICheck> checks, CancellationToken cancellationToken)
    {
        var results = new List<CheckResult>();
        foreach (var check in checks)
        {
            var result = await check.RunAsync(this, cancellationToken);
            results.Add(result);
            Update(r => r with { Checks = [.. r.Checks, result] });
        }
        return results;
    }
}
