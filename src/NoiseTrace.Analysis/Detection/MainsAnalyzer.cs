using NoiseTrace.Core.Analysis;

namespace NoiseTrace.Analysis.Detection;

/// <summary>How much speaks for tones that come from the power grid.</summary>
public enum MainsEvidence
{
    /// <summary>No frequency-locked tone on one of the first multiples of the mains frequency.</summary>
    None = 0,
    /// <summary>One frequency-locked line on a mains multiple. Could also be a disk (7200 RPM = 120 Hz) or another clocked source.</summary>
    SingleLine = 1,
    /// <summary>Two or more lines, at least one of them locked, that share the same small grid deviation.</summary>
    Family = 2,
}

/// <summary>A tone on a multiple of the mains frequency.</summary>
/// <param name="TrackId">Id of the tone track.</param>
/// <param name="Multiple">Multiple of the mains frequency (2 = 100 Hz on a 50 Hz grid).</param>
/// <param name="DeviationHz">Measured frequency minus the exact multiple of 50 or 60 Hz.</param>
public readonly record struct MainsLine(int TrackId, int Multiple, double DeviationHz);

/// <summary>Result of testing the 50 Hz and the 60 Hz grid.</summary>
public sealed record MainsAssessment
{
    /// <summary>No mains tones.</summary>
    public static MainsAssessment None { get; } = new();

    /// <summary>Strength of the evidence for <see cref="GridHz"/>.</summary>
    public MainsEvidence Evidence { get; init; }
    /// <summary>50 or 60; null without evidence.</summary>
    public int? GridHz { get; init; }
    /// <summary>True when the caller supplied the grid frequency instead of having it detected.</summary>
    public bool GridGiven { get; init; }
    /// <summary>Lines on the chosen grid, lowest multiple first.</summary>
    public IReadOnlyList<MainsLine> Lines { get; init; } = [];
    /// <summary>
    /// All lines lie on even multiples (100, 200 ... or 120, 240 ... Hz). That is what transformers, chokes and rectifier
    /// ripple produce, acoustically or in the wiring; odd multiples point to pick-up in the microphone signal path.
    /// </summary>
    public bool EvenMultiplesOnly { get; init; }
    /// <summary>Common deviation of the grid from its nominal frequency, percent (weighted mean over the lines).</summary>
    public double GridDeviationPercent { get; init; } = double.NaN;
    /// <summary>Comb weight of the 50 Hz lines.</summary>
    public double Score50 { get; init; }
    /// <summary>Comb weight of the 60 Hz lines.</summary>
    public double Score60 { get; init; }
    /// <summary>True when the other grid scores at least three quarters as much, so the choice is uncertain.</summary>
    public bool Ambiguous { get; init; }
    /// <summary>
    /// All lines are multiples of 120 Hz. That is hum on a 60 Hz grid as well as the spindle of a hard disk with 7200 turns
    /// per minute, and the frequencies cannot tell them apart.
    /// </summary>
    public bool FitsHardDisk { get; init; }
    /// <summary>Level of the strongest line on one of the first multiples, dBFS.</summary>
    public double AnchorLevelDb { get; init; } = double.NaN;

    /// <summary>Whether a tone is part of the hum: on the grid itself, and not far louder than the first multiples.</summary>
    public bool Contains(ToneTrack tone) => Lines.Any(l => l.TrackId == tone.Id) && !(tone.MedianLevelDb > AnchorLevelDb + 30);
}

/// <summary>Parameters of the mains test.</summary>
public sealed record MainsOptions
{
    /// <summary>Highest frequency considered, Hz. Higher harmonics say little: with 10 Hz between candidate lines almost any tone fits.</summary>
    public double MaxHz { get; init; } = 1000;
    /// <summary>Largest deviation of the grid, percent. Origin: research section 1.4 ("well below 0.5 %").</summary>
    public double MaxGridDeviationPercent { get; init; } = 0.2;
    /// <summary>Allowance for the frequency measurement, FFT bins (2 x the lock limit of the stability classes).</summary>
    public double MeasurementBins { get; init; } = 0.1;
    /// <summary>
    /// At least one line must be frequency-locked. Further lines may scatter by this many lock limits, because weak
    /// harmonics are measured less precisely.
    /// </summary>
    public double WeakLineFactor { get; init; } = 3;
    /// <summary>
    /// That locked line must be one of the first multiples (up to 200 or 240 Hz), where hum is strongest (research section
    /// 1.4). Higher up, one in ten steady tones fits a multiple of 50 or 60 Hz by chance: 900 Hz alone proves nothing.
    /// </summary>
    public int MaxAnchorMultiple { get; init; } = 4;
    /// <summary>Highest multiple of the mains frequency.</summary>
    public int MaxMultiple { get; init; } = 20;
}

/// <summary>
/// Looks for frequency-locked tones on exact multiples of 50 or 60 Hz (research sections 1.4 and 3.7). The frequency-lock
/// requirement separates the grid from fans that happen to turn at a matching speed.
/// </summary>
public static class MainsAnalyzer
{
    /// <param name="tones">Tone tracks and details.</param>
    /// <param name="binHz">FFT bin width of the analysis.</param>
    /// <param name="knownGridHz">50 or 60 when known; only that grid is then tested.</param>
    /// <param name="options">Thresholds.</param>
    public static MainsAssessment Analyze(ToneTrackingResult tones, double binHz, int? knownGridHz = null, MainsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tones);
        options ??= new MainsOptions();
        var fifty = knownGridHz is null or 50 ? Test(50, tones, binHz, options) : default;
        var sixty = knownGridHz is null or 60 ? Test(60, tones, binHz, options) : default;
        var (grid, chosen, other) = fifty.Score >= sixty.Score ? (50, fifty, sixty) : (60, sixty, fifty);
        if (chosen.Lines is not { Count: > 0 } lines) return None(knownGridHz);
        return new MainsAssessment
        {
            Evidence = lines.Select(l => l.Multiple).Distinct().Count() >= 2 ? MainsEvidence.Family : MainsEvidence.SingleLine,
            GridHz = grid,
            GridGiven = knownGridHz is not null,
            Lines = lines,
            EvenMultiplesOnly = lines.All(l => l.Multiple % 2 == 0),
            FitsHardDisk = grid == 60 && lines.All(l => l.Multiple % 2 == 0),
            AnchorLevelDb = lines.Where(l => l.Multiple <= options.MaxAnchorMultiple).Select(l => (double)tones.Tracks.First(t => t.Id == l.TrackId).MedianLevelDb).DefaultIfEmpty(double.NaN).Max(),
            GridDeviationPercent = chosen.DeviationPercent,
            Score50 = fifty.Score,
            Score60 = sixty.Score,
            Ambiguous = other.Score >= 0.75 * chosen.Score,
        };

        static MainsAssessment None(int? known) => new() { GridGiven = known is not null };
    }

    private static (double Score, List<MainsLine>? Lines, double DeviationPercent) Test(int grid, ToneTrackingResult tones, double binHz, MainsOptions options)
    {
        var candidates = new List<(MainsLine Line, double Weight)>();
        var anchored = false;
        for (var i = 0; i < tones.Tracks.Count; i++)
        {
            var track = tones.Tracks[i];
            var detail = tones.Details[i];
            if (!(detail.SpreadPercent <= options.WeakLineFactor * detail.LockLimitPercent) || track.MedianHz > options.MaxHz) continue;
            var multiple = (int)Math.Round(track.MedianHz / grid);
            if (multiple < 1 || multiple > options.MaxMultiple) continue;
            var deviation = track.MedianHz - multiple * grid;
            if (Math.Abs(deviation) > options.MaxGridDeviationPercent / 100 * track.MedianHz + options.MeasurementBins * binHz) continue;
            // Multiples of 300 Hz lie on both grids and cannot decide between them; they count little.
            var weight = Math.Clamp((track.MedianProminenceDb + 12) / 24, 0.25, 1) * (multiple * grid % 300 == 0 ? 0.25 : 1);
            candidates.Add((new MainsLine(track.Id, multiple, deviation), weight));
            anchored |= detail.FrequencyLocked && multiple <= options.MaxAnchorMultiple;
        }

        if (!anchored) return (0, null, double.NaN);

        // All lines come from one grid, so they share its relative deviation. Least squares of deviation = d x nominal.
        double sum = 0, squares = 0;
        foreach (var (line, _) in candidates)
        {
            double nominal = line.Multiple * grid;
            sum += nominal * line.DeviationHz;
            squares += nominal * nominal;
        }

        var common = squares > 0 ? sum / squares : 0;
        candidates.RemoveAll(c => Math.Abs(c.Line.DeviationHz - common * c.Line.Multiple * grid) > 2 * options.MeasurementBins * binHz);
        if (candidates.Count == 0) return (0, null, double.NaN);

        // Repeated tracks of the same line count once.
        var score = candidates.GroupBy(c => c.Line.Multiple).Sum(g => g.Max(c => c.Weight));
        return (score, [.. candidates.Select(c => c.Line).OrderBy(l => l.Multiple)], common * 100);
    }
}
