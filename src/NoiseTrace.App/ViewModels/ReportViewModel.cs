using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.App.ViewModels;

public sealed record EvidenceRow(string Label, string Value, int Level, bool HasLevel);

public sealed record SourceRow(string Name, int Level, string LevelText, IReadOnlyList<string> Reasons, IReadOnlyList<string> Against);

/// <summary>One finding, resolved to the current language.</summary>
public sealed partial class FindingItem : ObservableObject
{
    public FindingItem(Finding finding)
    {
        Finding = finding;
        Title = Resolve(finding.Title);
        Summary = Resolve(finding.Summary);
        Interpretation = finding.Interpretation is { } i ? Resolve(i) : null;
        Evidence = [.. finding.Evidence.Select(e => new EvidenceRow(Resolve(e.Label), Resolve(e.Value), (int)(e.Support ?? 0), e.Support is not null))];
        Sources = [.. finding.PossibleSources.Select(s => new SourceRow(Loc.Term(s.Source), (int)s.Support, Loc.Term(s.Support), Resolve(s.Reasons), Resolve(s.Against)))];
        NotExcluded = Resolve(finding.NotExcluded);
        NextSteps = Resolve(finding.NextSteps);
        Limitations = Resolve(finding.Limitations);
    }

    public Finding Finding { get; }
    public string Title { get; }
    public string Summary { get; }
    public string? Interpretation { get; }
    public string KindText => Loc.Term(Finding.Kind);
    /// <summary>Colour by what the sound means; reports of older versions only know how much it stands out.</summary>
    public StatusKind Kind => Finding.State != SoundState.NotAssessed ? ReportViewModel.KindOf(Finding.State) : Finding.Severity switch
    {
        FindingSeverity.Severe => StatusKind.Critical,
        FindingSeverity.Attention => StatusKind.Attention,
        FindingSeverity.Notice => StatusKind.Info,
        _ => StatusKind.Neutral,
    };
    public bool HasState => Finding.State is not (SoundState.NotAssessed or SoundState.NotEnoughEvidence);
    public string StateText => Loc.Term(Finding.State);
    public int ConfidenceLevel => (int)Finding.Confidence;
    public string ConfidenceText => Loc.Term(Finding.Confidence);
    public IReadOnlyList<EvidenceRow> Evidence { get; }
    public IReadOnlyList<SourceRow> Sources { get; }
    public IReadOnlyList<string> NotExcluded { get; }
    public IReadOnlyList<string> NextSteps { get; }
    public IReadOnlyList<string> Limitations { get; }
    public bool HasSources => Sources.Count > 0;
    public bool HasNextSteps => NextSteps.Count > 0;
    public bool HasDetails => Evidence.Count + NotExcluded.Count + Limitations.Count > 0;

    private static string Resolve(LocalizedText text) => Loc.Current.Resolve(text);
    private static IReadOnlyList<string> Resolve(IReadOnlyList<LocalizedText> texts) => [.. texts.Select(Resolve)];
}

/// <summary>A tested sound/sensor pair in plain words.</summary>
public sealed record AssociationRow(string Feature, string Sensor, int Level, string LevelText, string Detail, bool IsMuted);

public sealed record ComparisonRow(string Title, string Delta, string Detail);

/// <summary>One thing to do, in the order in which it helps most.</summary>
public sealed record Step(int Number, string Text);

/// <summary>An analysis report as shown in the app. Built anew when the language changes.</summary>
public sealed partial class ReportViewModel : ObservableObject
{
    private readonly Action<Finding>? _showInCharts;

    /// <param name="report">The analysis.</param>
    /// <param name="showInCharts">Highlights a finding in the charts, where there are any.</param>
    /// <param name="remarks">Limits that come from the origin of the recording, such as a compressed file.</param>
    public ReportViewModel(AnalysisReport report, Action<Finding>? showInCharts = null, IReadOnlyList<LocalizedText>? remarks = null)
    {
        Report = report;
        _showInCharts = showInCharts;
        Headline = Loc.Current.Resolve(report.Headline);
        var points = KeyPoints.Of(report);
        (Why, Caution, Next) = (Resolve(points.Why), Resolve(points.Caution), [.. Resolve(points.Next).Select((t, i) => new Step(i + 1, t))]);
        Findings = [.. report.Findings.Select(f => new FindingItem(f))];
        QualityNotes = [.. (remarks ?? []).Concat(report.DataQualityNotes).Select(Loc.Current.Resolve)];
        Limitations = [.. report.Limitations.Select(Loc.Current.Resolve)];
        Associations =
        [
            .. report.Associations.OrderByDescending(a => a.Strength).Select(a => new AssociationRow(
                Loc.Current.Resolve(a.FeatureLabel), a.Role == Core.Hardware.SensorRole.None ? a.SensorName : Loc.Current.Resolve(Hardware.HardwareText.Role(a.Role)), Math.Max(0, (int)a.Strength), Loc.Term(a.Strength), Describe(a),
                a.Strength <= AssociationStrength.None)),
        ];
        Comparisons =
        [
            .. report.Comparisons.Select(c => new ComparisonRow(
                Loc.T("report.compare.title", Loc.Current.Resolve(c.LabelA), Loc.Current.Resolve(c.LabelB)),
                Signed(c.BroadbandDeltaDb) + " dB",
                string.Join("  ·  ", Details(c)))),
        ];
    }

    public AnalysisReport Report { get; }
    public string Headline { get; }
    /// <summary>Whether the sound is normal, whatever its source. Reports of older versions do not say.</summary>
    public bool HasState => Report.State != SoundState.NotAssessed;
    public string StateText => Loc.Term(Report.State);
    public StatusKind StateKind => KindOf(Report.State);
    public string StateReason => Report.StateReason is { } r ? Loc.Current.Resolve(r) : "";
    /// <summary>Never the colour of an error: a recording does not show that something is broken.</summary>
    internal static StatusKind KindOf(SoundState state) => state switch
    {
        SoundState.Normal => StatusKind.Accent, SoundState.WorthWatching => StatusKind.Info, SoundState.Unusual => StatusKind.Attention, _ => StatusKind.Neutral,
    };
    public int ConfidenceLevel => (int)Report.OverallConfidence;
    public string ConfidenceText => Loc.Term(Report.OverallConfidence);
    /// <summary>What the confidence means for somebody who has to decide something.</summary>
    public string ConfidenceMeaning => Loc.Current.Resolve(KeyPoints.Meaning(Report.OverallConfidence));
    public IReadOnlyList<string> Why { get; }
    public IReadOnlyList<string> Caution { get; }
    public IReadOnlyList<Step> Next { get; }
    public IReadOnlyList<FindingItem> Findings { get; }
    public IReadOnlyList<string> QualityNotes { get; }
    public IReadOnlyList<string> Limitations { get; }
    public IReadOnlyList<AssociationRow> Associations { get; }
    public IReadOnlyList<ComparisonRow> Comparisons { get; }
    public bool HasQualityNotes => QualityNotes.Count > 0;
    public bool HasAssociations => Associations.Count > 0;
    public bool HasComparisons => Comparisons.Count > 0;
    public bool CanShowInCharts => _showInCharts is not null;

    private static IReadOnlyList<string> Resolve(IReadOnlyList<LocalizedText> texts) => [.. texts.Select(Loc.Current.Resolve).Where(t => t.Length > 0).Distinct()];

    [RelayCommand] private void ShowInCharts(FindingItem item) => _showInCharts?.Invoke(item.Finding);

    private static string Signed(double value) => double.IsFinite(value) ? value.ToString("+0.0;−0.0;0.0", CultureInfo.CurrentCulture) : "—";

    private static string Describe(AssociationResult a)
    {
        if (a.Strength == AssociationStrength.NotAssessable) return Loc.Term(a.Reason);
        var parts = new List<string>();
        if (a.Transitions > 0) parts.Add(Loc.T("report.assoc.transitions", a.ConsistentTransitions, a.Transitions));
        if (double.IsFinite(a.EventDelta) && a.Strength > 0)
            parts.Add($"{Signed(a.EventDelta)} {(a.FeatureId.StartsWith("tonefreq:", StringComparison.Ordinal) ? "Hz" : "dB")}");
        if (a.Strength > 0 && Math.Abs(a.LagSeconds) >= 1.5) parts.Add(Loc.T("report.assoc.lag", a.LagSeconds.ToString("0", CultureInfo.CurrentCulture)));
        if (a.GroupSensorIds.Count > 0) parts.Add(Loc.T("report.assoc.group"));
        if (a.SlowDriftOnly) parts.Add(Loc.T("report.assoc.drift"));
        return string.Join("  ·  ", parts);
    }

    private static IEnumerable<string> Details(ConditionComparison c)
    {
        if (double.IsFinite(c.BroadbandDeltaLowDb) && double.IsFinite(c.BroadbandDeltaHighDb))
            yield return Loc.T("report.compare.interval", Signed(c.BroadbandDeltaLowDb), Signed(c.BroadbandDeltaHighDb));
        if (!AnalysisService.IsParts(c)) yield return Loc.T("report.compare.repeats", c.RepeatsA, c.RepeatsB);
        if (c.ConsistentAcrossRepeats is { } same) yield return Loc.T(same ? "report.compare.consistent" : "report.compare.inconsistent");
        foreach (var tone in c.Tones.Take(3))
        {
            var hz = FrequencyBand.FormatHz(tone.FrequencyHz);
            yield return tone.OnlyInB ? Loc.T("report.compare.newTone", hz) : tone.OnlyInA ? Loc.T("report.compare.goneTone", hz) : $"{hz} {Signed(tone.DeltaDb)} dB";
        }
    }
}
