using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Verification.Engine.Noise;

/// <summary>The noise test: record, analyse without knowing what the user expects, and only then ask.</summary>
public static class NoiseChecks
{
    /// <param name="analyzer">Analyses the stored recording.</param>
    /// <param name="localizer">For the name of the recording in the library, which says nothing about what was expected.</param>
    /// <param name="options">Lengths; null = the normal ones.</param>
    public static IReadOnlyList<ICheck> Create(ISessionAnalyzer analyzer, ILocalizer localizer, NoiseTestOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(analyzer);
        ArgumentNullException.ThrowIfNull(localizer);
        return [new NoiseRecordCheck(localizer, options ?? new NoiseTestOptions()), new NoiseAnalysisCheck(analyzer), new NoiseFeedbackCheck()];
    }
}

/// <summary>
/// The analysis. <see cref="Diagnose"/> is everything that happens to a recording, and it is handed nothing but the library and the id of the
/// recording: there is no way for the suspicion to get in.
/// </summary>
internal sealed class NoiseAnalysisCheck(ISessionAnalyzer analyzer) : ICheck
{
    public CheckInfo Info { get; } = new() { Id = "noise.analysis", Group = CheckGroup.Noise, ExpectedSeconds = 8, Modes = [VerificationMode.Noise] };

    public async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        if (context.Run.Noise?.SessionId is not { } id) return context.Result(this, CheckOutcome.NotRun, new("verify.noise.nothingRecorded"));
        context.Report(0.1, new("verify.noise.activity.analysing"));
        var diagnosis = await Task.Run(() => Diagnose(analyzer, context.Host.Sessions, id, cancellationToken), cancellationToken).ConfigureAwait(false);
        context.Update(r => r with { Noise = r.Noise! with { Diagnosis = diagnosis, DiagnosedUtc = context.Host.Clock.UtcNow } });
        var numbers = new List<Measurement> { new("noise_tones", diagnosis.Tones.Count) };
        // "Passed" says that the analysis worked, not that the PC is quiet or healthy. What it found stands in the diagnosis.
        return diagnosis.State == SoundState.NotEnoughEvidence || diagnosis.Confidence == ConfidenceLevel.Insufficient
            ? context.Result(this, CheckOutcome.Attention, new("verify.noise.unclear"), numbers, advice: [new("verify.noise.do.again"), new("verify.noise.do.closer")])
            : context.Result(this, CheckOutcome.Passed, new("verify.noise.analysed"), numbers);
    }

    internal static DiagnosisFacts Diagnose(ISessionAnalyzer analyzer, ISessionStore sessions, Guid id, CancellationToken cancellationToken)
    {
        var session = sessions.Load(id);
        var report = analyzer.Analyze(session, new AnalysisOptions(), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        sessions.SaveAnalysis(id, report);
        return Summarise(report, session);
    }

    /// <summary>The report in a few lines: enough to compare it with what the user knows, too little to recognise a room by it.</summary>
    internal static DiagnosisFacts Summarise(AnalysisReport report, SessionData session)
    {
        const int MaxSources = 5, MaxTones = 12;
        var main = report.Findings.FirstOrDefault(f => report.MainFindingId is { } id && f.Id == id) ?? report.Findings.FirstOrDefault(f => f.PossibleSources.Count > 0 && f.Severity >= FindingSeverity.Notice);
        var seconds = Math.Max(1, report.AnalysedEnd - report.AnalysedStart);
        // A tone that was interrupted is several tracks, but one tone.
        var tones = new List<List<ToneTrack>>();
        foreach (var track in report.ToneTracks.Where(t => double.IsFinite(t.MedianHz) && float.IsFinite(t.MedianLevelDb)).OrderByDescending(t => t.MedianLevelDb))
        {
            if (tones.Find(g => Math.Abs(g[0].MedianHz / track.MedianHz - 1) < 0.015) is { } group) group.Add(track);
            else tones.Add([track]);
        }
        return new DiagnosisFacts
        {
            Headline = report.Headline, State = report.State, Confidence = report.OverallConfidence, Traits = report.Traits,
            Sources = [.. (main?.PossibleSources ?? []).Where(s => s.Support > SupportLevel.None).OrderByDescending(s => s.Support).Take(MaxSources).Select(s => new SourceFacts(s.Source, s.Support))],
            Tones = [.. tones.Take(MaxTones).Select(g => new ToneFacts(Math.Round(g[0].MedianHz, 1), Math.Round(g[0].MedianLevelDb, 1), Math.Round(g.Max(t => t.MedianProminenceDb), 1),
                Math.Round(Math.Clamp(g.Sum(t => t.Duration * t.Coverage) / seconds, 0, 1), 3)))],
            BandLevels = BandLevels(session), BandCentersHz = [.. session.Features?.Config.Bands.Select(b => Math.Round(b.CenterHz, 1)) ?? []],
        };
    }

    private static Dictionary<string, float[]> BandLevels(SessionData session)
    {
        var result = new Dictionary<string, float[]>();
        if (session.Features is not { Count: > 0 } f) return result;
        foreach (var condition in session.Segments.GroupBy(s => s.Condition))
        {
            var frames = Enumerable.Range(0, f.Count).Where(i => condition.Any(s => f.Time[i] >= s.Start + 0.2 && f.Time[i] <= s.End - 0.2)).ToArray();
            if (frames.Length == 0) continue;
            result[condition.Key] = [.. f.BandDb.Select(band =>
            {
                var values = frames.Select(i => band[i]).Where(float.IsFinite).Order().ToArray();
                return values.Length == 0 ? float.NaN : MathF.Round(values[values.Length / 2], 1);
            })];
        }
        return result;
    }
}

/// <summary>Asks what the user observed. Appears only after the diagnosis has been stored.</summary>
internal sealed class NoiseFeedbackCheck : ICheck
{
    public CheckInfo Info { get; } = new() { Id = NoiseFeedback.CheckId, Group = CheckGroup.Noise, ExpectedSeconds = 1, Needs = CheckNeeds.User, Modes = [VerificationMode.Noise] };

    public async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        if (context.Run.Noise is not { Diagnosis: { } diagnosis, DiagnosedUtc: not null }) return context.Result(this, CheckOutcome.NotRun, new("verify.noise.noDiagnosis"));
        var reply = await context.AskAsync(new VerificationPrompt
        {
            Id = "noise.feedback", Kind = PromptKind.Feedback, Title = new("verify.noise.feedback.title"), Text = new("verify.noise.feedback.text"), Diagnosis = diagnosis,
        }, cancellationToken).ConfigureAwait(false);
        if (!reply.Skipped && reply.Feedback is { } feedback) context.Update(r => NoiseFeedback.Give(r, feedback, context.Host.Clock.UtcNow));
        var (outcome, summary) = NoiseFeedback.Judge(context.Run.Noise?.Feedback);
        return context.Result(this, outcome, summary);
    }
}

/// <summary>What the user says about a diagnosis: during the run or any time later, as often as he likes. The diagnosis stays as it was.</summary>
public static class NoiseFeedback
{
    public const string CheckId = "noise.feedback";

    /// <summary>Adds or replaces the feedback of a finished noise test. Give the result to <see cref="IVerificationStore.Save"/>.</summary>
    /// <exception cref="InvalidOperationException">There is no diagnosis yet. What the user knows must not be there before it.</exception>
    public static VerificationRun Give(VerificationRun run, UserFeedback feedback, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(feedback);
        if (run.Noise is not { Diagnosis: not null, DiagnosedUtc: { } diagnosed }) throw new InvalidOperationException("There is no diagnosis to give feedback on.");
        var given = feedback with { GivenUtc = nowUtc > diagnosed ? nowUtc : diagnosed, ActualText = feedback.ActualText.Trim(), EvidenceText = feedback.EvidenceText.Trim() };
        var (outcome, summary) = Judge(given);
        return run with
        {
            Noise = run.Noise with { Feedback = given },
            Checks = [.. run.Checks.Select(c => c.Id == CheckId ? c with { Outcome = outcome, Summary = summary } : c)],
        };
    }

    /// <summary>
    /// What feedback is worth. Only somebody who has tested it, a technician, or a source that was known beforehand can confirm or refute a
    /// diagnosis; an opinion leaves it open, whether it agrees or not.
    /// </summary>
    public static (CheckOutcome Outcome, LocalizedText Summary) Judge(UserFeedback? feedback)
    {
        if (feedback is null) return (CheckOutcome.NeedsConfirmation, new("verify.noise.feedback.none"));
        var known = feedback.Evidence is SourceEvidence.ComparisonTest or SourceEvidence.Technician or SourceEvidence.KnownSource;
        return feedback.Verdict switch
        {
            FeedbackVerdict.Correct when known => (CheckOutcome.Passed, new("verify.noise.feedback.confirmed")),
            FeedbackVerdict.Correct => (CheckOutcome.NeedsConfirmation, new("verify.noise.feedback.agreed")),
            FeedbackVerdict.Wrong or FeedbackVerdict.PartlyCorrect when known => (CheckOutcome.Attention, new(feedback.Verdict == FeedbackVerdict.Wrong ? "verify.noise.feedback.refuted" : "verify.noise.feedback.partly")),
            FeedbackVerdict.Wrong or FeedbackVerdict.PartlyCorrect => (CheckOutcome.NeedsConfirmation, new("verify.noise.feedback.disagreed")),
            FeedbackVerdict.NothingHeard => (CheckOutcome.NeedsConfirmation, new("verify.noise.feedback.nothingHeard")),
            _ => (CheckOutcome.NeedsConfirmation, new("verify.noise.feedback.open")),
        };
    }
}
