using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Engine;

/// <summary>
/// One check. Has no state of its own between runs; what it needs besides the host comes through its constructor. It may throw: the runner turns
/// that into a failed result and goes on. It must stop soon after the token is cancelled and leave nothing running and no file behind.
/// </summary>
public interface ICheck
{
    CheckInfo Info { get; }
    Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken);
}

/// <summary>What a running check can use and tell. Made by the runner for every check.</summary>
public abstract class CheckContext
{
    public abstract VerificationRequest Request { get; }
    public abstract IVerificationHost Host { get; }
    /// <summary>The run as it is so far: system facts, results of the checks before this one.</summary>
    public abstract VerificationRun Run { get; }
    /// <summary>Asks the user. Time spent waiting does not count for the remaining time.</summary>
    public abstract Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken);
    /// <summary>For the display: how far this check is (0..1), what it does, and the level while a microphone is open.</summary>
    public abstract void Report(double fraction, LocalizedText? activity = null, double levelDb = double.NaN);
    /// <summary>Returns at once, or after the user has resumed. Call it where nothing is being measured and no device is open.</summary>
    public abstract Task WaitWhilePausedAsync(CancellationToken cancellationToken);
    /// <summary>Changes the run itself, for example to add the system facts or the observation of a noise test. Stored at once.</summary>
    public abstract void Update(Func<VerificationRun, VerificationRun> change);
    /// <summary>Something an earlier check has left for later ones ("audio.recording"), or null.</summary>
    public abstract T? Get<T>(string key) where T : class;
    public abstract void Set(string key, object value);

    /// <summary>A result with the origin of the host. Several checks may be answered by one measurement; each still returns its own result.</summary>
    public CheckResult Result(ICheck check, CheckOutcome outcome, LocalizedText summary, IReadOnlyList<Measurement>? measurements = null,
        IReadOnlyList<LocalizedText>? causes = null, IReadOnlyList<LocalizedText>? advice = null, IReadOnlyDictionary<string, string>? facts = null)
    {
        ArgumentNullException.ThrowIfNull(check);
        return new CheckResult
        {
            Id = check.Info.Id, Group = check.Info.Group, Outcome = outcome, Summary = summary, Origin = Host.Origin,
            Measurements = measurements ?? [], Causes = causes ?? [], Advice = advice ?? [], Facts = facts ?? new Dictionary<string, string>(),
        };
    }
}
