using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Hardware;
using NoiseTrace.Verification;
using NoiseTrace.Verification.Engine.Noise;

namespace NoiseTrace.App.ViewModels;

/// <summary>
/// What NoiseTrace concluded from a noise test. How unusual a sound is, where it may come from and how sure that is are three statements
/// and are shown as three.
/// </summary>
public sealed class DiagnosisItem(DiagnosisFacts facts)
{
    public string Headline => Loc.Current.Resolve(facts.Headline);
    public bool HasState => facts.State != SoundState.NotAssessed;
    public string StateText => Loc.Term(facts.State);
    public string StateMeaning => Loc.T($"verifyview.state.{facts.State}.text");
    public StatusKind Kind => VerificationLook.Kind(facts.State);
    public int ConfidenceLevel => (int)facts.Confidence;
    public string ConfidenceText => Loc.Term(facts.Confidence);
    public IReadOnlyList<SourceRow> Sources { get; } = [.. facts.Sources.Select(s => new SourceRow(Loc.Term(s.Source), (int)s.Support, Loc.Term(s.Support), [], []))];
    public bool HasSources => Sources.Count > 0;
    public bool HasNoSources => !HasSources;
    public string SoundText => string.Join(Loc.T("common.listSeparator"), Enum.GetValues<SoundTraits>().Where(t => t != SoundTraits.None && facts.Traits.HasFlag(t)).Select(Loc.Term));
    public bool HasSound => SoundText.Length > 0;
    public IReadOnlyList<DetailLine> Tones { get; } =
        [.. facts.Tones.Select(t => new DetailLine(FrequencyBand.FormatHz(t.Hz), Loc.T("verifyview.tone", Math.Round(t.LevelDb), Math.Round(t.ProminenceDb), Math.Round(100 * t.ShareOfTime))))];
    public bool HasTones => Tones.Count > 0;
}

/// <summary>A finished run: a sentence, what needs attention, everything else folded, and what the user adds to it.</summary>
public sealed partial class VerificationResultViewModel : ObservableObject
{
    private readonly Func<VerificationRun, bool> _save;
    private readonly SessionManifest? _recording;

    /// <param name="run">The run as it was stored.</param>
    /// <param name="sessions">The library, which may still have the recording of a noise test.</param>
    /// <param name="save">Stores a changed run; false when that failed.</param>
    public VerificationResultViewModel(VerificationRun run, ISessionStore sessions, Func<VerificationRun, bool> save)
    {
        Run = run;
        _save = save;
        _recording = run.Noise?.SessionId is { } id ? sessions.GetManifest(id) : null;
        Notes = run.Notes;
        Build();
        // Not answered yet: the form is there at once. An answer is shown as a sentence and can be changed.
        if (run.Noise is { Diagnosis: not null, Feedback: null } && !run.Cancelled) AskFeedback();
    }

    public VerificationRun Run { get; private set; }

    public string Headline { get; private set; } = "";
    public string Explanation { get; private set; } = "";
    public Geometry? Icon => VerificationLook.Icon(RunWords.Mark(Run));
    public StatusKind Kind => RunWords.Kind(Run);
    public bool IsSimulated => Run.Origin == DataOrigin.Simulated;
    public IReadOnlyList<OutcomeCount> Judged { get; private set; } = [];
    public IReadOnlyList<OutcomeCount> NotJudged { get; private set; } = [];
    public bool HasJudged => Judged.Count > 0;
    public bool HasNotJudged => NotJudged.Count > 0;
    public IReadOnlyList<CheckRow> Problems { get; private set; } = [];
    public bool HasProblems => Problems.Count > 0;
    public string RestText => Loc.T(HasProblems ? "verifyview.result.rest" : "verifyview.result.all");
    public IReadOnlyList<CheckRow> Unchecked { get; private set; } = [];
    public string UncheckedText => Loc.T("verifyview.result.unchecked", Unchecked.Count);
    public bool HasUnchecked => Unchecked.Count > 0;
    public IReadOnlyList<CheckRow> Passed { get; private set; } = [];
    public string PassedText => Loc.T("verifyview.result.passed", Passed.Count);
    public bool HasPassed => Passed.Count > 0;
    public IReadOnlyList<DetailLine> System { get; private set; } = [];
    /// <summary>The measured numbers of the folded checks.</summary>
    [ObservableProperty] public partial bool ShowsNumbers { get; set; }

    private void Build()
    {
        IReadOnlyList<OutcomeCount> Counts(CheckOutcome[] outcomes) => [.. outcomes.Select(o => new OutcomeCount(o, Run.Count(o))).Where(c => c.Count > 0)];
        Headline = RunWords.Headline(Run);
        Explanation = RunWords.Explanation(Run);
        (Judged, NotJudged) = (Counts(RunWords.Judged), Counts(RunWords.NotJudged));
        Problems = [.. RunWords.Problems(Run).Select(c => new CheckRow(c))];
        Unchecked = [.. Run.Checks.Where(c => RunWords.NotJudged.Contains(c.Outcome)).OrderBy(c => Array.IndexOf(RunWords.NotJudged, c.Outcome)).Select(c => new CheckRow(c))];
        Passed = [.. Run.Checks.Where(c => c.Outcome == CheckOutcome.Passed).Select(c => new CheckRow(c))];
        Diagnosis = Run.Noise?.Diagnosis is { } d ? new DiagnosisItem(d) : null;
        System = [.. Describe()];
    }

    /// <summary>Everything is said anew in the other language. What was typed stays.</summary>
    public void RefreshTexts()
    {
        Build();
        Feedback?.RefreshTexts();
        OnPropertyChanged(string.Empty);
    }

    private IEnumerable<DetailLine> Describe()
    {
        var s = Run.System;
        string List(IEnumerable<string> names) => string.Join(Loc.T("common.listSeparator"), names.Distinct()) is { Length: > 0 } text ? text : "—";
        string Roles(bool missing) => List(s.Sensors.Where(x => x.Missing is not null == missing).Select(x => Loc.Current.Resolve(HardwareText.Role(x.Role))));
        yield return new("NoiseTrace", Run.AppVersion.Length > 0 ? Run.AppVersion : "—");
        yield return new("Windows", List(new[] { $"{s.OsVersion} {s.Architecture}".Trim() }.Where(t => t.Length > 0)));
        yield return new(Loc.T("overview.cpu"), s.CpuName ?? "—");
        yield return new(Loc.T("overview.gpu"), List(s.GpuNames));
        yield return new(Loc.T("verifyview.pc.memory"), s.MemoryMegabytes is { } mb ? $"{Math.Round(mb / 1024.0)} GB" : "—");
        yield return new(Loc.T("devices.microphones"), s.Microphones.Count == 0 ? Loc.T("verifyview.mic.none")
            : List(s.Microphones.Select(m => $"{m.Name ?? Loc.T("live.microphone")}{(m.MixFormat is { } f ? $" ({FormatText.Of(f)})" : "")}")));
        yield return new(Loc.T("devices.sensors"), Roles(missing: false));
        if (s.Sensors.Any(x => x.Missing is not null)) yield return new(Loc.T("devices.missing"), Roles(missing: true));
        var load = Run.Performance.Where(p => double.IsFinite(p.CpuPercent) && double.IsFinite(p.MemoryMegabytes)).ToList();
        if (load.Count > 0)
            yield return new(Loc.T("verifyview.result.load"), Loc.T("verifyview.result.load.text", VerificationLook.Number(Math.Round(load.Average(p => p.CpuPercent), 1)), VerificationLook.Number(Math.Round(load.Max(p => p.MemoryMegabytes)))));
        yield return new(Loc.T("verifyview.result.length"), Services.RecordingService.Format(Run.Seconds));
    }

    // ------------------------------------------------------------------ noise test

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDiagnosis))] public partial DiagnosisItem? Diagnosis { get; private set; }
    public bool HasDiagnosis => Diagnosis is not null;
    public string ExpectedText => Run.Noise is not { } n ? "" : Loc.T("verifyview.expected", n is { Suspicion: NoiseSuspicion.Custom, CustomText.Length: > 0 } ? n.CustomText : Loc.T($"verify.suspicion.{n.Suspicion}"));
    public Guid? SessionId => _recording?.Id;
    /// <summary>The recording may have been deleted from the library since then.</summary>
    public bool CanOpenRecording => _recording is not null;
    /// <summary>Whether the sound itself was kept, which is needed to add it to a package.</summary>
    public bool HasAudio => _recording?.HasAudio == true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsAsking), nameof(HasAnswer))] public partial FeedbackViewModel? Feedback { get; private set; }
    public bool IsAsking => Feedback is not null;
    public bool HasAnswer => !IsAsking && Run.Noise?.Feedback is not null;
    public string AnswerText
    {
        get
        {
            if (Run.Noise?.Feedback is not { } f) return "";
            string Both(string word, string text) => text.Length == 0 ? word : word.Length == 0 ? text : Loc.T("verifyview.answer.both", word, text);
            var source = Both(f.ActualSource is { } s ? Loc.Term(s) : "", f.ActualText);
            var parts = new List<string> { Loc.T("verifyview.answer", Loc.T($"verify.verdict.{f.Verdict}")) };
            if (source.Length > 0) parts.Add(Loc.T("verifyview.answer.source", source));
            if (f.Evidence != SourceEvidence.None) parts.Add(Loc.T("verifyview.answer.evidence", Both(Loc.T($"verify.evidence.{f.Evidence}"), f.EvidenceText)));
            return string.Join("\n", parts);
        }
    }

    [RelayCommand]
    private void AskFeedback() => Feedback = new FeedbackViewModel(Run.Noise?.Diagnosis, Run.Noise?.Feedback, answer =>
    {
        // An opinion leaves the result open, a test or a repair settles it; the same rule as during the run.
        if (Run.Noise is not { Diagnosis: not null, DiagnosedUtc: not null } || !Store(NoiseFeedback.Give(Run, answer, DateTimeOffset.UtcNow))) return;
        Feedback = null;
        RefreshTexts();
    });

    // ------------------------------------------------------------------ notes

    [ObservableProperty] public partial string Notes { get; set; } = "";

    /// <summary>Keeps what was typed. Called when the field or the page is left.</summary>
    [RelayCommand]
    public void CommitNotes()
    {
        if (Notes.Trim() != Run.Notes) Store(Run with { Notes = Notes.Trim() });
    }

    private bool Store(VerificationRun run)
    {
        if (!_save(run)) return false;
        Run = run;
        return true;
    }
}
