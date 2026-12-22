using NoiseTrace.Analysis.Common;

namespace NoiseTrace.Analysis.Detection;

/// <summary>
/// How steady the frequency (and level) of a tracked tone is. The classes follow research section 3.6
/// (acoustics-dsp.md): locked (mains, hard disks, PWM), drifting (fans), jittery (load-driven electronics);
/// "stable" is everything in between. The class is a compact reading of the numbers in
/// <see cref="ToneTrackDetail"/>, which a consumer may use directly instead.
/// </summary>
public enum ToneStability
{
    /// <summary>Too few points to say anything.</summary>
    Unknown = 0,
    /// <summary>The frequency stays within the lock limit: as steady as the analysis can resolve.</summary>
    Locked = 1,
    /// <summary>Steady, but not within the lock limit, without systematic movement.</summary>
    Stable = 2,
    /// <summary>The frequency moves smoothly and systematically (trend or slow wander) by more than the drift limit.</summary>
    Drifting = 3,
    /// <summary>The frequency scatters irregularly beyond the jitter limit, or the level varies by more than the level limit.</summary>
    Jittery = 4,
}

/// <summary>How continuously a tone was present (research section 3.9: steady / intermittent tone).</summary>
public enum TonePersistence
{
    /// <summary>Shorter than <see cref="ToneStabilityOptions.SustainedSeconds"/>.</summary>
    Brief = 0,
    /// <summary>Long enough, but detected in less than <see cref="ToneStabilityOptions.SustainedCoverage"/> of its frames.</summary>
    Intermittent = 1,
    /// <summary>Long enough and detected in most of its frames.</summary>
    Sustained = 2,
}

/// <summary>
/// Thresholds of the stability classification. Every frequency limit has the form
/// <c>max(percent of the tone frequency, bins of the analysis FFT)</c>: the percentage is the physical criterion and
/// the bin term keeps the limit above what peak interpolation can resolve at low frequencies (at 48 kHz one bin is
/// 2.93 Hz, i.e. 2.9 % of 100 Hz). The three limits keep the ratio 1 : 4 : 10.
/// </summary>
public sealed record ToneStabilityOptions
{
    /// <summary>Lock limit, percent of the tone frequency. Origin: research 3.6 ("locked: spread &lt; 0.05 %").</summary>
    public double LockedSpreadPercent { get; init; } = 0.05;
    /// <summary>Lock limit, FFT bins. Origin: research 3.2 (interpolation error 0.016 bin worst case, noise-limited in practice); tuned on synthetic data.</summary>
    public double LockedSpreadBins { get; init; } = 0.05;
    /// <summary>Systematic movement (5th..95th percentile of the smoothed frequency) above which a tone drifts, percent. Tuned on synthetic data (4 x the lock limit).</summary>
    public double DriftRangePercent { get; init; } = 0.2;
    /// <summary>Drift limit, FFT bins (4 x the lock limit).</summary>
    public double DriftRangeBins { get; init; } = 0.2;
    /// <summary>Jitter limit on the robust spread, percent. Origin: research 3.6 ("jittery: spread &gt; 0.5 %").</summary>
    public double JitterSpreadPercent { get; init; } = 0.5;
    /// <summary>Jitter limit, FFT bins (10 x the lock limit).</summary>
    public double JitterSpreadBins { get; init; } = 0.5;
    /// <summary>
    /// A movement counts as smooth (drift rather than jitter) when the range of the smoothed frequency is at least this
    /// many times the spread of the frame-to-frame residual. White jitter gives about 1.3; tuned on synthetic data.
    /// </summary>
    public double SmoothnessRatio { get; init; } = 3.0;
    /// <summary>Length of the moving median that separates slow movement from frame-to-frame scatter, seconds.</summary>
    public double SmoothingSeconds { get; init; } = 1.0;
    /// <summary>Level spread (10th..90th percentile) above which a tone is jittery, dB. Origin: research 3.6 ("level spread &gt; 6 dB").</summary>
    public double JitterLevelSpreadDb { get; init; } = 6.0;
    /// <summary>Level spread below which the level counts as steady, dB. Origin: research 3.9 ("steady tone: level spread &lt; 3 dB").</summary>
    public double SteadyLevelSpreadDb { get; init; } = 3.0;
    /// <summary>Minimum duration of a sustained or intermittent tone, seconds. Origin: research 3.9 ("track &gt;= 2 s").</summary>
    public double SustainedSeconds { get; init; } = 2.0;
    /// <summary>Minimum coverage of a sustained tone. Origin: research 3.9 ("duty &gt;= 80 %").</summary>
    public double SustainedCoverage { get; init; } = 0.8;
    /// <summary>Fewer detected points than this give <see cref="ToneStability.Unknown"/>.</summary>
    public int MinPoints { get; init; } = 8;

    /// <summary>Lock limit in Hz for a tone at <paramref name="hz"/> analysed with bins of <paramref name="binHz"/>.</summary>
    public double LockLimitHz(double hz, double binHz) =>
        Math.Max(LockedSpreadPercent / 100.0 * hz, LockedSpreadBins * binHz);

    /// <summary>Drift limit in Hz.</summary>
    public double DriftLimitHz(double hz, double binHz) =>
        Math.Max(DriftRangePercent / 100.0 * hz, DriftRangeBins * binHz);

    /// <summary>Jitter limit in Hz.</summary>
    public double JitterLimitHz(double hz, double binHz) =>
        Math.Max(JitterSpreadPercent / 100.0 * hz, JitterSpreadBins * binHz);
}

/// <summary>
/// Everything the tracker knows about one tone track beyond the Core <c>ToneTrack</c>: the stability reading with
/// the numbers and limits behind it, presence statistics and the full-resolution trajectory.
/// </summary>
public sealed record ToneTrackDetail
{
    /// <summary>Id of the Core <c>ToneTrack</c> this record describes.</summary>
    public required int TrackId { get; init; }
    public ToneStability Stability { get; init; }
    public TonePersistence Persistence { get; init; }
    /// <summary>
    /// True when the frequency alone satisfies the lock criterion (spread and total drift within the limits), whatever
    /// the level does. A locked-frequency tone with a strongly varying level has <see cref="Stability"/> Jittery but
    /// stays FrequencyLocked; the mains-family test uses this criterion.
    /// </summary>
    public bool FrequencyLocked { get; init; }
    /// <summary>True when <see cref="LevelSpreadDb"/> is below the steady-level limit.</summary>
    public bool LevelSteady { get; init; }
    /// <summary>
    /// True when the median tone-to-noise ratio reaches the "prominent" criterion of ECMA-418-1. Indicative only: the
    /// standard prescribes a measuring position and a room.
    /// </summary>
    public bool Prominent { get; init; }
    /// <summary>Robust spread of the frequency (1.4826 x MAD about the median) in percent of the median.</summary>
    public double SpreadPercent { get; init; }
    /// <summary>Robust spread of the frame-to-frame scatter (frequency minus its moving median), percent of the median.</summary>
    public double FastSpreadPercent { get; init; }
    /// <summary>5th..95th percentile range of the smoothed frequency, percent of the median: the systematic movement.</summary>
    public double SlowRangePercent { get; init; }
    /// <summary>Theil-Sen drift over the whole track (slope x duration), percent of the median; signed.</summary>
    public double TotalDriftPercent { get; init; }
    /// <summary>The lock limit that applied at this frequency, percent.</summary>
    public double LockLimitPercent { get; init; }
    /// <summary>The drift limit that applied at this frequency, percent.</summary>
    public double DriftLimitPercent { get; init; }
    /// <summary>The jitter limit that applied at this frequency, percent.</summary>
    public double JitterLimitPercent { get; init; }
    /// <summary>10th..90th percentile range of the tone level, dB (relative, needs no calibration).</summary>
    public double LevelSpreadDb { get; init; }
    /// <summary>Feature frames in which the tone was detected.</summary>
    public int DetectedFrames { get; init; }
    /// <summary>Feature frames between the first and the last detection, inclusive.</summary>
    public int SpannedFrames { get; init; }
    /// <summary>Longest stretch without a detection inside the track, seconds (0 when never lost).</summary>
    public double LongestGapSeconds { get; init; }
    /// <summary>Number of uninterrupted detection runs (1 = never lost).</summary>
    public int Segments { get; init; }
    /// <summary>
    /// True when the stored trajectory was thinned because the track outgrew
    /// <see cref="ToneTrackerOptions.MaxPointsPerTrack"/> (very long live sessions). Statistics are then computed
    /// from every 2nd, 4th ... detection; counts, coverage, minimum and maximum stay exact.
    /// </summary>
    public bool HistoryDecimated { get; init; }
    /// <summary>Detection times, session (or clock) seconds, ascending.</summary>
    public double[] Times { get; init; } = [];
    /// <summary>Tone frequency at each detection, Hz.</summary>
    public float[] Hz { get; init; } = [];
    /// <summary>Tone level at each detection, dBFS.</summary>
    public float[] LevelDb { get; init; } = [];
    /// <summary>Tone-to-noise ratio (ECMA-418-1) at each detection, dB.</summary>
    public float[] ProminenceDb { get; init; } = [];
}

/// <summary>Computes the stability numbers and class of a tone trajectory. Pure functions.</summary>
internal static class ToneStabilityAnalyzer
{
    internal readonly record struct Reading(
        ToneStability Stability, bool FrequencyLocked, bool LevelSteady,
        double SpreadPercent, double FastSpreadPercent, double SlowRangePercent, double TotalDriftPercent,
        double LockLimitPercent, double DriftLimitPercent, double JitterLimitPercent, double LevelSpreadDb);

    /// <param name="hz">Detected frequencies in time order.</param>
    /// <param name="levelDb">Detected levels, same length.</param>
    /// <param name="medianHz">Median of <paramref name="hz"/>.</param>
    /// <param name="driftHzPerSecond">Theil-Sen drift of the track.</param>
    /// <param name="durationSeconds">Track duration.</param>
    /// <param name="pointsPerSecond">Average detection rate, used to size the smoothing window.</param>
    public static Reading Describe(ReadOnlySpan<double> hz, ReadOnlySpan<double> levelDb, double medianHz,
        double driftHzPerSecond, double durationSeconds, double pointsPerSecond, double binHz,
        ToneStabilityOptions options)
    {
        var n = hz.Length;
        var lockLimitHz = options.LockLimitHz(medianHz, binHz);
        var driftLimitHz = options.DriftLimitHz(medianHz, binHz);
        var jitterLimitHz = options.JitterLimitHz(medianHz, binHz);
        var toPercent = medianHz > 0 ? 100.0 / medianHz : double.NaN;

        var levelSpread = double.NaN;
        if (levelDb.Length > 0)
        {
            var sortedLevel = levelDb.ToArray();
            Array.Sort(sortedLevel);
            levelSpread = RobustStats.PercentileSorted(sortedLevel, 0.9) - RobustStats.PercentileSorted(sortedLevel, 0.1);
        }
        var levelSteady = levelSpread < options.SteadyLevelSpreadDb;

        if (n == 0 || !(medianHz > 0))
        {
            return new Reading(ToneStability.Unknown, false, levelSteady, double.NaN, double.NaN, double.NaN, double.NaN,
                double.NaN, double.NaN, double.NaN, levelSpread);
        }

        var spreadHz = RobustStats.MadToSigma * RobustStats.Mad(hz, medianHz);

        // Split the trajectory into slow movement (moving median) and frame-to-frame scatter (the rest).
        var window = (int)Math.Round(options.SmoothingSeconds * Math.Max(pointsPerSecond, 0.0));
        window = Math.Clamp(window | 1, 5, Math.Max(5, n | 1));
        var slow = RobustStats.MovingMedian(hz, window);
        var residual = new double[n];
        for (var i = 0; i < n; i++) residual[i] = hz[i] - slow[i];
        var fastHz = RobustStats.MadToSigma * RobustStats.Mad(residual, RobustStats.Median(residual));
        Array.Sort(slow);
        var slowRangeHz = RobustStats.PercentileSorted(slow, 0.95) - RobustStats.PercentileSorted(slow, 0.05);

        var totalDriftHz = double.IsFinite(driftHzPerSecond) ? driftHzPerSecond * durationSeconds : 0.0;
        var frequencyLocked = n >= options.MinPoints && spreadHz <= lockLimitHz && Math.Abs(totalDriftHz) <= driftLimitHz;

        ToneStability stability;
        if (n < options.MinPoints)
            stability = ToneStability.Unknown;
        else if (slowRangeHz > driftLimitHz && slowRangeHz >= options.SmoothnessRatio * fastHz)
            stability = ToneStability.Drifting;
        else if (spreadHz > jitterLimitHz || levelSpread > options.JitterLevelSpreadDb)
            stability = ToneStability.Jittery;
        else if (frequencyLocked)
            stability = ToneStability.Locked;
        else
            stability = ToneStability.Stable;

        return new Reading(stability, frequencyLocked, levelSteady,
            spreadHz * toPercent, fastHz * toPercent, slowRangeHz * toPercent, totalDriftHz * toPercent,
            lockLimitHz * toPercent, driftLimitHz * toPercent, jitterLimitHz * toPercent, levelSpread);
    }

    public static TonePersistence Persistence(double durationSeconds, double coverage, ToneStabilityOptions options)
    {
        if (durationSeconds < options.SustainedSeconds) return TonePersistence.Brief;
        return coverage >= options.SustainedCoverage ? TonePersistence.Sustained : TonePersistence.Intermittent;
    }
}
