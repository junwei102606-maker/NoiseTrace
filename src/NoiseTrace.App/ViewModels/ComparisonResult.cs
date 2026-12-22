using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.App.Localization;
using NoiseTrace.Charts;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.App.ViewModels;

public sealed record ToneRow(string Frequency, string LevelA, string LevelB, string Delta, string Note);

/// <summary>
/// The outcome of comparing two recordings, or two parts of one: overall level, level per band, and tones. Built anew when the
/// language changes.
/// </summary>
/// <param name="comparison">The figures.</param>
/// <param name="nameA">What the first side is called on screen.</param>
/// <param name="nameB">What the second side is called on screen.</param>
/// <param name="ofParts">Both sides come from the same recording.</param>
public sealed partial class ComparisonResult(SessionComparison comparison, string nameA, string nameB, bool ofParts) : ObservableObject
{
    private readonly Core.Analysis.ConditionComparison _c = comparison.Comparison;

    public string NameA => nameA;
    public string NameB => nameB;

    [ObservableProperty] public partial bool ShowDifference { get; set; }
    partial void OnShowDifferenceChanged(bool value) => OnPropertyChanged(string.Empty);
    public BandBarsMode Mode => ShowDifference ? BandBarsMode.Difference : BandBarsMode.Levels;

    public IReadOnlyList<FrequencyBand> Bands => comparison.Bands;
    // The chart shows "first minus second"; everywhere else the difference is the second side minus the first.
    public float[] FirstLevels => ShowDifference ? comparison.LevelsB : comparison.LevelsA;
    public float[] SecondLevels => ShowDifference ? comparison.LevelsA : comparison.LevelsB;
    public string FirstLabel => ShowDifference ? nameB : nameA;
    public string SecondLabel => ShowDifference ? nameA : nameB;

    public string? Delta => double.IsFinite(_c.BroadbandDeltaDb) ? Signed(_c.BroadbandDeltaDb) : null;
    public string Headline
    {
        get
        {
            if (!double.IsFinite(_c.BroadbandDeltaDb)) return "";
            // An interval that includes zero does not support any direction.
            if (Math.Abs(_c.BroadbandDeltaDb) < 1) return Loc.T("compare.headline.same");
            if (_c.BroadbandDeltaLowDb <= 0 && _c.BroadbandDeltaHighDb >= 0) return Loc.T(Math.Abs(_c.BroadbandDeltaDb) < 3 ? "compare.headline.same" : "compare.headline.unclear");
            var size = Math.Abs(_c.BroadbandDeltaDb).ToString("0.0", CultureInfo.CurrentCulture);
            var louder = _c.BroadbandDeltaDb > 0;
            return ofParts ? Loc.T(louder ? "intervals.louder" : "intervals.quieter", size) : Loc.T(louder ? "compare.headline.louder" : "compare.headline.quieter", nameB, size);
        }
    }
    public string? Interval => double.IsFinite(_c.BroadbandDeltaLowDb) ? Loc.T("report.compare.interval", Signed(_c.BroadbandDeltaLowDb), Signed(_c.BroadbandDeltaHighDb)) : null;
    public int ConfidenceLevelValue => (int)_c.Confidence;
    public string ConfidenceText => Loc.Term(_c.Confidence);
    public IReadOnlyList<string> Notes => [.. _c.Notes.Select(Loc.Current.Resolve)];

    public string LevelHeaderA => ofParts ? $"{nameA} (dBFS)" : Loc.T("compare.tone.a");
    public string LevelHeaderB => ofParts ? $"{nameB} (dBFS)" : Loc.T("compare.tone.b");
    public IReadOnlyList<ToneRow> Tones =>
    [
        .. _c.Tones.Select(t => new ToneRow(FrequencyBand.FormatHz(t.FrequencyHz), Level(t.LevelADb), Level(t.LevelBDb), double.IsFinite(t.DeltaDb) ? Signed(t.DeltaDb) + " dB" : "",
            !t.OnlyInA && !t.OnlyInB ? "" : ofParts ? Loc.T("intervals.onlyIn", t.OnlyInA ? nameA : nameB) : Loc.T(t.OnlyInA ? "compare.tone.onlyA" : "compare.tone.onlyB"))),
    ];
    public bool HasTones => _c.Tones.Count > 0;

    private static string Signed(double value) => value.ToString("+0.0;−0.0;0.0", CultureInfo.CurrentCulture);
    private static string Level(float value) => float.IsFinite(value) ? value.ToString("0.0", CultureInfo.CurrentCulture) : "—";
}
