using System.Globalization;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>
/// Compares two stretches of the same recording, chosen by the user. The microphone stayed where it was, so levels can be
/// compared directly; what caused the difference remains open.
/// </summary>
public static class IntervalComparer
{
    /// <summary>Shortest stretch that gives usable figures, seconds.</summary>
    public const double ShortestSeconds = 1;
    private const string Prefix = "interval:";
    /// <summary>A feature frame looks at a third of a second, so frames at the edges also hear what lies outside.</summary>
    private const double Margin = 0.17;

    /// <exception cref="InvalidDataException">A stretch contains no sound measurements.</exception>
    public static SessionComparison Compare(SessionData session, (double Start, double End) a, (double Start, double End) b, LocalizedText labelA, LocalizedText labelB)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Features is not { Count: > 0 } f) throw new InvalidDataException("The recording contains no sound measurements.");
        var (sliceA, sliceB) = (Cut(a), Cut(b));
        if (sliceA.Parts.Count == 0 || sliceB.Parts.Count == 0) throw new InvalidDataException("One part contains no sound measurements.");
        var bands = f.Config.Bands.Count;
        var comparison = ConditionComparer.Compare(Id(a), labelA, sliceA, Id(b), labelB, sliceB, bands);
        // The comparer speaks of recordings; here it is a part that is short. Its statistics need ten seconds. Below that the
        // plain difference is given, without a range and with nothing to rely on.
        var isShort = !double.IsFinite(comparison.BroadbandDeltaDb) || Math.Min(sliceA.Seconds, sliceB.Seconds) < 10;
        return new SessionComparison
        {
            Comparison = comparison with
            {
                RepeatsA = 1, RepeatsB = 1,
                BroadbandDeltaDb = double.IsFinite(comparison.BroadbandDeltaDb) ? comparison.BroadbandDeltaDb : Level(sliceB) - Level(sliceA),
                Notes = [.. comparison.Notes.Where(n => n.Key != "analysis.compare.short"), .. isShort ? [new LocalizedText("interval.short")] : (LocalizedText[])[], new LocalizedText("interval.single")],
            },
            Bands = f.Config.Bands, LevelsA = sliceA.BandMedians(bands), LevelsB = sliceB.BandMedians(bands),
        };

        static double Level(Slice s) => Slice.Median([.. s.LevelSeconds().SelectMany(p => p).Select(v => (float)v)]);
        Slice Cut((double Start, double End) r) => new(session, [r.End - r.Start > 4 * Margin ? (r.Start + Margin, r.End - Margin) : r]);
    }

    /// <summary>The two stretches of a comparison made here, or null for any other comparison.</summary>
    public static ((double Start, double End) A, (double Start, double End) B)? Ranges(ConditionComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        return Parse(comparison.ConditionA) is { } a && Parse(comparison.ConditionB) is { } b ? (a, b) : null;
    }

    private static string Id((double Start, double End) r) => string.Create(CultureInfo.InvariantCulture, $"{Prefix}{r.Start:0.###}-{r.End:0.###}");

    private static (double Start, double End)? Parse(string id)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var parts = id[Prefix.Length..].Split('-');
        return parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var start) && double.TryParse(parts[1], CultureInfo.InvariantCulture, out var end) && end > start
            ? (start, end) : null;
    }
}
