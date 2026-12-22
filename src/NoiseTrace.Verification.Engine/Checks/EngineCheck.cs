using System.Globalization;
using NoiseTrace.Core;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Engine;

/// <summary>What the checks of this module share: short names for texts and results, and waiting on the clock of the host.</summary>
internal abstract class EngineCheck(CheckInfo info) : ICheck
{
    public CheckInfo Info { get; } = info;

    public abstract Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken);

    /// <summary>A sentence of this check: <c>verify.result.{id}.{name}</c>.</summary>
    protected LocalizedText Say(string name, params object?[] args) => new($"verify.result.{Info.Id}.{name}", args);

    protected static LocalizedText Why(string name, params object?[] args) => new("verify.why." + name, args);
    protected static LocalizedText Do(string name, params object?[] args) => new("verify.do." + name, args);
    protected static LocalizedText Doing(string name, params object?[] args) => new("verify.doing." + name, args);

    protected static VerificationPrompt Prompt(string id, PromptKind kind = PromptKind.Instruction, bool detects = false, params object?[] args) => new()
    {
        Id = id, Kind = kind, Title = new($"verify.prompt.{id}.title"), Text = new($"verify.prompt.{id}.text", args), DetectsItself = detects,
    };

    /// <summary>A number for a sentence, with the decimal point every language of NoiseTrace uses.</summary>
    protected static string N(double value, string format = "0") => value.ToString(format, CultureInfo.InvariantCulture);
}

/// <summary>Measurements of a result. What could not be measured is left out; a missing reading is never a zero.</summary>
internal sealed class Measured : List<Measurement>
{
    public Measured Add(string id, double? value, string unit = "")
    {
        if (value is { } v && double.IsFinite(v)) Add(new Measurement(id, Math.Round(v, Math.Abs(v) < 0.1 ? 6 : 3), unit));
        return this;
    }
}

/// <summary>Collects what is wrong; the worst decides the outcome, and the first of the worst the sentence.</summary>
internal sealed class Verdict
{
    private readonly List<LocalizedText> _causes = [], _advice = [];
    private LocalizedText? _summary;

    public CheckOutcome Outcome { get; private set; } = CheckOutcome.Passed;
    public IReadOnlyList<LocalizedText> Causes => _causes;
    public IReadOnlyList<LocalizedText> Advice => _advice;

    public void Attention(LocalizedText summary, LocalizedText? cause = null, LocalizedText? advice = null) => Add(CheckOutcome.Attention, summary, cause, advice);
    public void Failed(LocalizedText summary, LocalizedText? cause = null, LocalizedText? advice = null) => Add(CheckOutcome.Failed, summary, cause, advice);

    private void Add(CheckOutcome outcome, LocalizedText summary, LocalizedText? cause, LocalizedText? advice)
    {
        if (_summary is null || outcome == CheckOutcome.Failed && Outcome != CheckOutcome.Failed) (Outcome, _summary) = (outcome, summary);
        if (cause is not null && !_causes.Exists(c => c.Key == cause.Key)) _causes.Add(cause);
        if (advice is not null && !_advice.Exists(a => a.Key == advice.Key)) _advice.Add(advice);
    }

    public LocalizedText Summary(LocalizedText whenPassed) => _summary ?? whenPassed;
}

internal static class Waiting
{
    /// <summary>Short enough to notice a cancellation or a step of the user at once, long enough to cost nothing.</summary>
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(20);

    public static Task TickAsync(CancellationToken cancellationToken) => Task.Delay(Slice, cancellationToken);

    /// <summary>Waits on the clock of the host; true when the condition came true in time.</summary>
    public static async Task<bool> UntilAsync(IClock clock, double seconds, Func<bool>? condition, CancellationToken cancellationToken, Action<double>? progress = null)
    {
        var start = clock.Now;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (condition is not null && condition()) return true;
            var passed = clock.Now - start;
            if (passed >= seconds) return false;
            progress?.Invoke(passed / seconds);
            await TickAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>How a prompt ended.</summary>
internal enum PromptEnd { Noticed, Continued, Skipped, TimedOut }

internal static class PromptExtensions
{
    /// <summary>
    /// Shows a prompt until it is answered, or until the check notices by itself that the step was done. A prompt nobody answers ends after
    /// <paramref name="seconds"/>: a validation must not stand still for a whole night because somebody went away.
    /// </summary>
    public static async Task<PromptEnd> AskUntilAsync(this CheckContext context, VerificationPrompt prompt, Func<bool>? noticed, double seconds, CancellationToken cancellationToken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = context.Host.Clock;
        var started = clock.Now;
        var ask = context.AskAsync(prompt, end.Token);
        PromptEnd result;
        while (true)
        {
            if (noticed is not null && noticed())
            {
                result = PromptEnd.Noticed;
                break;
            }
            if (ask.IsCompleted)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return (await ask.ConfigureAwait(false)).Skipped ? PromptEnd.Skipped : PromptEnd.Continued;
            }
            if (clock.Now - started > seconds)
            {
                result = PromptEnd.TimedOut;
                break;
            }
            await Waiting.TickAsync(cancellationToken).ConfigureAwait(false);
        }
        await end.CancelAsync().ConfigureAwait(false);
        try
        {
            await ask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
        return result;
    }
}

internal static class Numbers
{
    public static double Median(IEnumerable<double> values) => Quantile(values, 0.5);

    /// <summary>NaN for no values; values that are NaN are left out.</summary>
    public static double Quantile(IEnumerable<double> values, double quantile)
    {
        var sorted = values.Where(double.IsFinite).ToArray();
        if (sorted.Length == 0) return double.NaN;
        Array.Sort(sorted);
        var position = quantile * (sorted.Length - 1);
        var low = (int)position;
        return low + 1 < sorted.Length ? sorted[low] + (position - low) * (sorted[low + 1] - sorted[low]) : sorted[low];
    }

    public static double Max(IEnumerable<double> values) => Quantile(values, 1);
}
