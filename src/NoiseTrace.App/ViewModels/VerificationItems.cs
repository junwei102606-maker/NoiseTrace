using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Verification;

namespace NoiseTrace.App.ViewModels;

/// <summary>Words, icons and colours of the validation centre. A colour is never the only sign: icon and word say the same.</summary>
internal static partial class VerificationLook
{
    public static Geometry? Icon(string key) => Application.Current?.FindResource(key) as Geometry;

    /// <summary>Technical facts are stored in one language, so that packages from everywhere can be compared. Here they get the words of the rest of the app.</summary>
    public static string FactValue(string value)
    {
        var whole = "verify.value." + value.ToLowerInvariant().Replace(' ', '_');
        if (Loc.Current.HasKey(whole, "en")) return Loc.T(whole);
        var text = FactPhrases.Aggregate(FormatText.Of(value), (t, p) => t.Replace(p, Loc.T("verify.value." + p.Replace(' ', '_')), StringComparison.Ordinal));
        return Words().Replace(text, m => FactWords.Select(p => p + m.Value).Prepend("verify.value." + m.Value.ToLowerInvariant()).FirstOrDefault(k => Loc.Current.HasKey(k, "en")) is { } key ? Loc.T(key) : m.Value);
    }
    private static readonly string[] FactPhrases = ["echo cancellation", "noise suppression", "automatic gain"];
    private static readonly string[] FactWords = ["hardware.role.", "hardware.reason.", "audio.issue.", "audio.state."];
    [GeneratedRegex(@"\b[A-Za-z]+(?:-[a-z]+)*\b")] private static partial Regex Words();

    public static string Text(CheckOutcome outcome) => Loc.T($"verify.outcome.{outcome}");
    public static Geometry? Icon(CheckOutcome outcome) => Icon(outcome switch
    {
        CheckOutcome.Passed => "Icon.circle-check",
        CheckOutcome.Attention => "Icon.alert-triangle",
        CheckOutcome.Failed => "Icon.circle-x",
        CheckOutcome.PermissionDenied => "Icon.lock",
        CheckOutcome.NeedsConfirmation => "Icon.circle-help",
        CheckOutcome.NotConnected => "Icon.unplug",
        CheckOutcome.NotSupported => "Icon.circle-slash",
        _ => "Icon.circle-dashed",
    });
    public static StatusKind Kind(CheckOutcome outcome) => outcome switch
    {
        CheckOutcome.Passed => StatusKind.Accent,
        CheckOutcome.Attention or CheckOutcome.PermissionDenied => StatusKind.Attention,
        CheckOutcome.Failed => StatusKind.Critical,
        CheckOutcome.NeedsConfirmation => StatusKind.Info,
        _ => StatusKind.Neutral,
    };

    public static string Text(VerificationMode mode) => Loc.T($"verify.mode.{mode}");
    public static Geometry? Icon(VerificationMode mode) => Icon(mode switch
    {
        VerificationMode.Quick => "Icon.clipboard-check",
        VerificationMode.Full => "Icon.shield-check",
        VerificationMode.Noise => "Icon.audio-lines",
        VerificationMode.SoundChain => "Icon.volume",
        VerificationMode.Phone => "Icon.smartphone",
        _ => "Icon.list-checks",
    });

    public static Geometry? Icon(CheckGroup group) => Icon(group switch
    {
        CheckGroup.System => "Icon.monitor",
        CheckGroup.Audio => "Icon.mic",
        CheckGroup.Signal => "Icon.audio-lines",
        CheckGroup.Sensors => "Icon.thermometer",
        CheckGroup.Performance => "Icon.gauge",
        CheckGroup.Storage => "Icon.hard-drive",
        CheckGroup.SoundChain => "Icon.volume",
        CheckGroup.Phone => "Icon.smartphone",
        _ => "Icon.stethoscope",
    });

    public static Geometry? Icon(NoiseSuspicion suspicion) => Icon(suspicion switch
    {
        NoiseSuspicion.GpuWhine => "Icon.circuit-board",
        NoiseSuspicion.PowerSupply => "Icon.zap",
        NoiseSuspicion.Fan => "Icon.fan",
        NoiseSuspicion.Pump => "Icon.waves",
        NoiseSuspicion.HardDisk => "Icon.hard-drive",
        NoiseSuspicion.Charger => "Icon.plug",
        NoiseSuspicion.NormalPc => "Icon.circle-check",
        NoiseSuspicion.Custom => "Icon.pencil",
        _ => "Icon.circle-help",
    });

    public static StatusKind Kind(SoundState state) => state switch
    {
        SoundState.Normal => StatusKind.Accent,
        SoundState.SoundFound => StatusKind.Info,
        SoundState.WorthWatching or SoundState.Unusual => StatusKind.Attention,
        _ => StatusKind.Neutral,
    };

    /// <summary>"about 3 min".</summary>
    public static string Duration(double seconds) => seconds < 50 ? Loc.T("verifyview.duration.short") : Loc.T("diagnostics.duration", Math.Max(1, Math.Round(seconds / 60)));

    /// <summary>Rounded to what an estimate can promise.</summary>
    public static string TimeLeft(double seconds) => !double.IsFinite(seconds) ? "" : seconds < 5 ? Loc.T("verifyview.left.soon")
        : seconds < 55 ? Loc.T("verifyview.left.seconds", 10 * Math.Ceiling(seconds / 10)) : Loc.T("verifyview.left.minutes", Math.Max(1, Math.Round(seconds / 60)));

    public static string Number(double value) => !double.IsFinite(value) ? "—"
        : value.ToString(value == Math.Round(value) || Math.Abs(value) >= 1000 ? "0" : Math.Abs(value) >= 10 ? "0.0" : "0.00", CultureInfo.CurrentCulture);

    public static IReadOnlyList<string> Resolve(IReadOnlyList<LocalizedText> texts) => [.. texts.Select(Loc.Current.Resolve).Where(t => t.Length > 0).Distinct()];
}

/// <summary>A device or a group of sensors on the start page: what there is, and one thing to do about it.</summary>
public sealed record SetupItem(string Title, string State, string Hint, Geometry? Icon, StatusKind Kind, Geometry? Mark, string? ActionText, ICommand? Action)
{
    public bool HasAction => ActionText is not null;
}

/// <summary>A kind of validation in the list of the start page.</summary>
public sealed record ModeItem(VerificationMode Mode, string Title, string Text, string Duration, Geometry? Icon, string? Note)
{
    public bool IsAvailable => Note is null;
    public bool HasNote => Note is not null;
}

/// <summary>One of several answers, of which exactly one can be chosen.</summary>
public sealed partial class PickItem<T>(T value, Func<string> text, Geometry? icon, Action<PickItem<T>> picked) : ObservableObject where T : struct
{
    public T Value { get; } = value;
    public string Text => text();
    public Geometry? Icon { get; } = icon;
    [ObservableProperty] public partial bool IsPicked { get; set; }
    partial void OnIsPickedChanged(bool value) { if (value) picked(this); }
    public void RefreshTexts() => OnPropertyChanged(nameof(Text));
}

/// <summary>Answers of which one can be chosen, or none yet.</summary>
public sealed class PickList<T> where T : struct
{
    public PickList(IEnumerable<T> values, Func<T, string> text, Func<T, Geometry?> icon, Action changed) => Items =
    [
        .. values.Select(v => new PickItem<T>(v, () => text(v), icon(v), picked =>
        {
            foreach (var other in Items!.Where(i => i != picked)) other.IsPicked = false;
            changed();
        })),
    ];

    public IReadOnlyList<PickItem<T>> Items { get; }
    public T? Value
    {
        get => Items.FirstOrDefault(i => i.IsPicked)?.Value;
        set { foreach (var item in Items) item.IsPicked = value is { } v && item.Value.Equals(v); }
    }
    public void RefreshTexts() { foreach (var item in Items) item.RefreshTexts(); }
}

/// <summary>A check in the user's own selection.</summary>
public sealed partial class CheckChoice(CheckInfo info, Func<CheckInfo, string?> obstacle, Action changed) : ObservableObject
{
    private static readonly CheckNeeds[] Kinds = [CheckNeeds.Microphone, CheckNeeds.Speaker, CheckNeeds.Phone, CheckNeeds.User];

    public CheckInfo Info { get; } = info;
    public string Title => Loc.Current.Resolve(Info.Title);
    public string Text => Loc.Current.Resolve(Info.Description);
    /// <summary>What has to be there for it, in words; empty when it needs nothing.</summary>
    public string Needs => string.Join(Loc.T("common.listSeparator"), Kinds.Where(n => Info.Needs.HasFlag(n)).Select(n => Loc.T($"verifyview.needs.{n}")));
    public string? Obstacle => obstacle(Info);
    public bool IsAvailable => Obstacle is null;
    [ObservableProperty] public partial bool IsChosen { get; set; }
    partial void OnIsChosenChanged(bool value) => changed();
    public void Refresh() => OnPropertyChanged(string.Empty);
}

public sealed record CheckChoiceGroup(CheckGroup Group, Geometry? Icon, IReadOnlyList<CheckChoice> Checks)
{
    public string Title => Loc.T($"verify.group.{Group}");
}

/// <summary>A finished check in words.</summary>
public sealed class CheckRow
{
    public CheckRow(CheckResult result)
    {
        Result = result;
        Title = Loc.Current.Resolve(result.Title);
        Summary = Loc.Current.Resolve(result.Summary);
        Causes = VerificationLook.Resolve(result.Causes);
        Advice = VerificationLook.Resolve(result.Advice);
        var numbers = new List<DetailLine>();
        foreach (var m in result.Measurements) numbers.Add(new(Loc.Current.Resolve(m.Label), $"{VerificationLook.Number(m.Value)} {m.Unit}".TrimEnd()));
        foreach (var (key, value) in result.Facts) numbers.Add(new(Loc.Current.HasKey($"verify.fact.{key}", "en") ? Loc.T($"verify.fact.{key}") : key.Replace('_', ' '), CheckResult.SensitiveFacts.Contains(key) ? value : VerificationLook.FactValue(value)));
        if (result.Seconds > 0) numbers.Add(new(Loc.T("verifyview.detail.time"), $"{result.Seconds.ToString(result.Seconds < 10 ? "0.0" : "0", CultureInfo.CurrentCulture)} s"));
        if (result.Error is { } error) numbers.Add(new(Loc.T("verifyview.detail.error"), error));
        Numbers = numbers;
    }

    public CheckResult Result { get; }
    public string Title { get; }
    public string Summary { get; }
    public string OutcomeText => VerificationLook.Text(Result.Outcome);
    public bool IsPassed => Result.Outcome == CheckOutcome.Passed;
    public Geometry? Icon => VerificationLook.Icon(Result.Outcome);
    public StatusKind Kind => VerificationLook.Kind(Result.Outcome);
    public IReadOnlyList<string> Causes { get; }
    public IReadOnlyList<string> Advice { get; }
    /// <summary>For those who want to know exactly.</summary>
    public IReadOnlyList<DetailLine> Numbers { get; }
    public bool IsMicrophoneAccess => Result is { Outcome: CheckOutcome.PermissionDenied, Group: CheckGroup.Audio or CheckGroup.SoundChain or CheckGroup.Noise };
}

/// <summary>How often an outcome occurred.</summary>
public sealed record OutcomeCount(CheckOutcome Outcome, int Count)
{
    public Geometry? Icon => VerificationLook.Icon(Outcome);
    public StatusKind Kind => VerificationLook.Kind(Outcome);
    public string Text => VerificationLook.Text(Outcome);
}

/// <summary>A run in the list on the start page.</summary>
public sealed class RunItem(VerificationRun run)
{
    public static string Time(VerificationRun run) => run.StartedUtc.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public VerificationRun Run { get; } = run;
    public string Title => VerificationLook.Text(Run.Mode);
    public string When => Time(Run);
    public string Headline { get; } = RunWords.Headline(run);
    public string Counts { get; } = RunWords.Counts(run);
    public Geometry? Icon => VerificationLook.Icon(RunWords.Mark(Run));
    public StatusKind Kind => RunWords.Kind(Run);
    public bool IsSimulated => Run.Origin == DataOrigin.Simulated;
    /// <summary>What matters most, for the newest run.</summary>
    public IReadOnlyList<CheckRow> Findings { get; } = [.. RunWords.Problems(run).Take(3).Select(c => new CheckRow(c))];
    /// <summary>For screen readers.</summary>
    public string Name => $"{Title}, {When}: {Headline}";
}

/// <summary>What a run means, for somebody who has never seen a log.</summary>
internal static class RunWords
{
    private static readonly CheckOutcome[] Urgency = [CheckOutcome.Failed, CheckOutcome.PermissionDenied, CheckOutcome.Attention, CheckOutcome.NeedsConfirmation];
    public static readonly CheckOutcome[] Judged = [CheckOutcome.Passed, .. Urgency];
    /// <summary>Says nothing about whether NoiseTrace works, so it is counted apart.</summary>
    public static readonly CheckOutcome[] NotJudged = [CheckOutcome.NotConnected, CheckOutcome.NotSupported, CheckOutcome.NotRun];

    public static IReadOnlyList<CheckResult> Problems(VerificationRun run) => [.. run.Checks.Where(c => Urgency.Contains(c.Outcome)).OrderBy(c => Array.IndexOf(Urgency, c.Outcome))];
    private static int Unchecked(VerificationRun run) => NotJudged.Sum(run.Count);

    /// <summary>A run that was ended early shows the open circle unless something was found until then.</summary>
    public static CheckOutcome Mark(VerificationRun run) => (run.Cancelled || run.Interrupted) && run.Overall == CheckOutcome.Passed ? CheckOutcome.NotRun : run.Overall;

    /// <summary>A success of the simulated PC is violet like everything simulated, not green.</summary>
    public static StatusKind Kind(VerificationRun run) => run.Origin == DataOrigin.Simulated && Mark(run) == CheckOutcome.Passed ? StatusKind.Violet : VerificationLook.Kind(Mark(run));

    public static string Headline(VerificationRun run) =>
        run.Noise?.Diagnosis is { } diagnosis ? Loc.Current.Resolve(diagnosis.Headline)
        // What the simulated PC can do is no statement about this one.
        : run.Origin == DataOrigin.Simulated && !run.Cancelled && !run.Interrupted ? Loc.T("verifyview.head.Demo", run.Count(CheckOutcome.Passed), run.Checks.Count)
        : Loc.T($"verifyview.head.{Case(run)}");

    public static string Explanation(VerificationRun run) => Case(run) == "Demo" && Unchecked(run) == 0 ? "" : Loc.T($"verifyview.head.{Case(run)}.text", run.Count(CheckOutcome.Passed), Unchecked(run));

    private static string Case(VerificationRun run) => run.Interrupted ? "Interrupted" : run.Cancelled ? "Cancelled" : run.Origin == DataOrigin.Simulated ? "Demo" : run.Overall switch
    {
        CheckOutcome.Passed => Unchecked(run) == 0 ? "Passed" : "PassedPartly",
        CheckOutcome.NotSupported => "NotRun",
        var other => $"{other}",
    };

    public static string Counts(VerificationRun run) => string.Join("  ·  ", Judged.Concat(NotJudged).Where(o => run.Count(o) > 0).Select(o => $"{VerificationLook.Text(o)} {run.Count(o)}"));
}

/// <summary>What the user says about a diagnosis: whether it was right, what it really was and how that is known.</summary>
public sealed partial class FeedbackViewModel : ObservableObject
{
    private readonly Action<UserFeedback> _save;
    private readonly NoiseSource? _suggested;

    /// <param name="diagnosis">What NoiseTrace concluded.</param>
    /// <param name="given">An earlier answer that is to be changed.</param>
    /// <param name="save">Called with the answer.</param>
    public FeedbackViewModel(DiagnosisFacts? diagnosis, UserFeedback? given, Action<UserFeedback> save)
    {
        _save = save;
        _suggested = diagnosis?.Sources.Where(s => s.Support >= SupportLevel.Weak && s.Source != NoiseSource.Unknown).Select(s => (NoiseSource?)s.Source).FirstOrDefault();
        Sources = [Choice.Key(null, "verifyview.feedback.source.none"), .. Enum.GetValues<NoiseSource>().Where(s => s != NoiseSource.Unknown).Select(s => Choice.Key(s, Terms.Key(s)))];
        Source = Sources[0];
        Verdicts = new(Enum.GetValues<FeedbackVerdict>(), v => Loc.T($"verify.verdict.{v}"), _ => null, OnVerdict);
        Evidence = new([SourceEvidence.Guess, SourceEvidence.ComparisonTest, SourceEvidence.Technician, SourceEvidence.KnownSource, SourceEvidence.None], e => Loc.T($"verify.evidence.{e}"), _ => null, () => { });
        if (given is null) return;
        Verdicts.Value = given.Verdict;
        Evidence.Value = given.Evidence;
        Source = Choice.Of(Sources, given.ActualSource);
        (SourceText, EvidenceText) = (given.ActualText, given.EvidenceText);
    }

    public PickList<FeedbackVerdict> Verdicts { get; }
    public PickList<SourceEvidence> Evidence { get; }
    public IReadOnlyList<Choice> Sources { get; }
    [ObservableProperty] public partial Choice Source { get; set; }
    [ObservableProperty] public partial string SourceText { get; set; } = "";
    [ObservableProperty] public partial string EvidenceText { get; set; } = "";
    /// <summary>Only these answers name a source.</summary>
    public bool AsksForSource => Verdicts.Value is FeedbackVerdict.Correct or FeedbackVerdict.Wrong or FeedbackVerdict.PartlyCorrect;

    private void OnVerdict()
    {
        // "Right" means the source that was named. It stays visible and can be changed; how it is known is asked all the same.
        if (Verdicts.Value == FeedbackVerdict.Correct && Source.Value is null && _suggested is { } source) Source = Choice.Of(Sources, source);
        else if (Verdicts.Value == FeedbackVerdict.Wrong && Source.Value is not null && Equals(Source.Value, _suggested)) Source = Sources[0];
        OnPropertyChanged(nameof(AsksForSource));
        SaveCommand.NotifyCanExecuteChanged();
    }

    private bool CanSave() => Verdicts.Value is not null;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save() => _save(new UserFeedback
    {
        Verdict = Verdicts.Value!.Value,
        ActualSource = AsksForSource ? Source?.Value as NoiseSource? : null,
        ActualText = AsksForSource ? SourceText.Trim() : "",
        Evidence = AsksForSource ? Evidence.Value ?? SourceEvidence.None : SourceEvidence.None,
        EvidenceText = AsksForSource ? EvidenceText.Trim() : "",
        GivenUtc = DateTimeOffset.UtcNow,
    });

    public void RefreshTexts()
    {
        Verdicts.RefreshTexts();
        Evidence.RefreshTexts();
    }
}
