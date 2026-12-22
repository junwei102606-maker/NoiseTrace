using NoiseTrace.Analysis.Common;
using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Detection;

/// <summary>A problem of the recording itself.</summary>
public enum QualityIssueKind
{
    /// <summary>The input was overdriven. <c>Value</c>: share of feature frames with clipped samples, 0 to 1.</summary>
    Clipping,
    /// <summary>Hardly any signal. <c>Value</c>: median level, dBFS.</summary>
    LevelTooLow,
    /// <summary>Exact silence, as from a muted or blocked microphone. <c>Value</c>: share of frames, 0 to 1.</summary>
    DigitalSilence,
    /// <summary>Signs of automatic gain control. <c>Value</c>: mean correction after a level step, dB.</summary>
    AutomaticGainControl,
    /// <summary>Nothing above a certain frequency. <c>Value</c>: that frequency, Hz.</summary>
    LimitedBandwidth,
    /// <summary>Audio was lost. <c>Value</c>: number of interruptions.</summary>
    DataGaps,
    /// <summary>The recording is too short for <see cref="QualityIssue.Analysis"/>. <c>Value</c>: length, seconds.</summary>
    TooShort,
}

/// <summary>How much an issue limits the analysis.</summary>
public enum QualitySeverity
{
    /// <summary>Worth knowing; results remain usable.</summary>
    Minor,
    /// <summary>Some results are unreliable or impossible.</summary>
    Major,
    /// <summary>The recording is unusable for most purposes.</summary>
    Critical,
}

/// <summary>Analyses that need a minimum amount of data.</summary>
public enum AnalysisTask
{
    /// <summary>Recognising steady tones.</summary>
    ToneTracking,
    /// <summary>Comparing the level before and after a change.</summary>
    BroadbandChanges,
    /// <summary>Repetitions from 2 Hz.</summary>
    Repetition,
    /// <summary>Repetitions between 0.5 and 2 Hz.</summary>
    SlowRepetition,
    /// <summary>Relating tones to fan speeds (needs ten speed readings).</summary>
    SpeedRelation,
    /// <summary>Relating sound to other sensors.</summary>
    SensorAssociation,
}

/// <summary>One structured issue.</summary>
public sealed record QualityIssue
{
    public required QualityIssueKind Kind { get; init; }
    public QualitySeverity Severity { get; init; }
    /// <summary>Measured number; its meaning and unit depend on <see cref="Kind"/>.</summary>
    public double Value { get; init; }
    /// <summary>Limit that was crossed, in the unit of <see cref="Value"/>; NaN when there is none.</summary>
    public double Limit { get; init; } = double.NaN;
    /// <summary>0 to 1, rule-based rating (not a probability). 1 for directly measured facts.</summary>
    public double Confidence { get; init; } = 1;
    /// <summary>For <see cref="QualityIssueKind.TooShort"/>: what cannot be done.</summary>
    public AnalysisTask? Analysis { get; init; }
}

/// <summary>Input health of a recorded session.</summary>
public sealed record RecordingQuality
{
    /// <summary>Nothing was recorded.</summary>
    public static RecordingQuality NoData { get; } = new();

    /// <summary>Problems, most severe first.</summary>
    public IReadOnlyList<QualityIssue> Issues { get; init; } = [];
    /// <summary>Length of the analysed audio including gaps, seconds.</summary>
    public double DurationSeconds { get; init; }
    /// <summary>Share of feature frames containing samples at full scale, 0 to 1.</summary>
    public double ClippedFrameShare { get; init; }
    /// <summary>Median level, dBFS; NaN without frames.</summary>
    public double MedianLevelDb { get; init; } = double.NaN;
    /// <summary>Highest usable frequency, Hz; NaN when it could not be determined.</summary>
    public double EffectiveBandwidthHz { get; init; } = double.NaN;
    /// <summary>Number of interruptions and the time lost in them.</summary>
    public int GapCount { get; init; }
    public double LostSeconds { get; init; }
    /// <summary>
    /// Abrupt level steps that could be examined for gain control. Without any, the absence of an
    /// <see cref="QualityIssueKind.AutomaticGainControl"/> issue means "not assessable", not "none".
    /// </summary>
    public int GainStepsExamined { get; init; }
    /// <summary>Steps followed by a uniform correction of the level.</summary>
    public int GainStepsRegulated { get; init; }

    /// <summary>The issue of a kind, or null.</summary>
    public QualityIssue? this[QualityIssueKind kind] => Issues.FirstOrDefault(i => i.Kind == kind);
}

/// <summary>Parameters of the quality analysis.</summary>
public sealed record QualityOptions
{
    /// <summary>Share of clipped frames from which an issue is raised, becomes major and critical.</summary>
    public double ClippedShareMinor { get; init; } = 0.0005;
    public double ClippedShareMajor { get; init; } = 0.01;
    public double ClippedShareCritical { get; init; } = 0.2;
    /// <summary>Median level below which the input is too quiet, dBFS (the live level meter uses the same limit).</summary>
    public double MinLevelDb { get; init; } = -70;
    /// <summary>Share of silent frames that counts as a problem.</summary>
    public double SilentShare { get; init; } = 0.02;
    /// <summary>Drop of the spectral density over two third-octaves that marks a cut-off, dB. Natural noise falls by less than 8.</summary>
    public double BandwidthCliffDb { get; init; } = 15;
    /// <summary>Cut-offs above this frequency are normal for microphones and not reported, Hz.</summary>
    public double NormalBandwidthHz { get; init; } = 14000;
    /// <summary>Cut-offs below this frequency hide much of the electronic noise, Hz.</summary>
    public double PoorBandwidthHz { get; init; } = 9000;
    /// <summary>Required length per analysis, seconds.</summary>
    public IReadOnlyDictionary<AnalysisTask, double> RequiredSeconds { get; init; } = new Dictionary<AnalysisTask, double>
    {
        [AnalysisTask.ToneTracking] = 2,        // research section 3.9: a steady tone lasts at least 2 s
        [AnalysisTask.BroadbandChanges] = 5,    // 2 s before, 2 s after and the change itself
        [AnalysisTask.Repetition] = 8,          // one window
        [AnalysisTask.SlowRepetition] = 32,
        [AnalysisTask.SensorAssociation] = 60,
    };
    /// <summary>Speed readings needed by <see cref="AnalysisTask.SpeedRelation"/>. Origin: research section 4.</summary>
    public int MinSpeedReadings { get; init; } = 10;
}

/// <summary>
/// Judges a recorded session from its feature frames alone. The live <c>InputHealthMonitor</c> of NoiseTrace.Dsp sees
/// the audio itself and recognises more (clipping by shape, noise suppression); this class works on any stored session.
/// </summary>
public static class RecordingQualityAnalyzer
{
    /// <param name="features">Recorded feature frames.</param>
    /// <param name="spectrogram">Refines the bandwidth estimate; optional.</param>
    /// <param name="telemetry">Counts speed readings; optional.</param>
    /// <param name="options">Thresholds.</param>
    public static RecordingQuality Analyze(FeatureSeries features, SpectrogramSeries? spectrogram = null, TelemetrySeries? telemetry = null, QualityOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(features);
        options ??= new QualityOptions();
        var n = features.Count;
        if (n == 0) return RecordingQuality.NoData;

        var issues = new List<QualityIssue>();
        var window = features.Config.FftSize / (double)features.Config.SampleRate;
        var duration = features.Time[^1] - features.Time[0] + window;

        var clipped = features.ClipFraction.Count(f => f > 0) / (double)n;
        if (clipped >= options.ClippedShareMinor)
        {
            issues.Add(new QualityIssue
            {
                Kind = QualityIssueKind.Clipping,
                Severity = Grade(clipped, options.ClippedShareMajor, options.ClippedShareCritical),
                Value = clipped,
                Limit = options.ClippedShareMinor,
            });
        }

        var silent = features.RmsDb.Count(l => l <= -140) / (double)n;
        var audible = Array.FindAll(features.RmsDb, l => l > -140);
        var level = RobustStats.MedianOfFinite(features.RmsDb);
        if (silent >= options.SilentShare)
            issues.Add(new QualityIssue { Kind = QualityIssueKind.DigitalSilence, Severity = Grade(silent, 0.1, 0.9), Value = silent, Limit = options.SilentShare });
        var audibleLevel = RobustStats.MedianOfFinite(audible);
        if (audibleLevel < options.MinLevelDb)
            issues.Add(new QualityIssue { Kind = QualityIssueKind.LevelTooLow, Severity = QualitySeverity.Major, Value = audibleLevel, Limit = options.MinLevelDb });

        var (gaps, lost) = CountGaps(features, window);
        if (gaps > 0)
        {
            issues.Add(new QualityIssue
            {
                Kind = QualityIssueKind.DataGaps,
                Severity = Grade(lost / duration, 0.02, 0.5),
                Value = gaps,
            });
        }

        var bandwidth = Bandwidth(features, spectrogram, options);
        if (bandwidth < Math.Min(options.NormalBandwidthHz, 0.85 * features.Config.NyquistHz))
        {
            issues.Add(new QualityIssue
            {
                Kind = QualityIssueKind.LimitedBandwidth,
                Severity = bandwidth < options.PoorBandwidthHz ? QualitySeverity.Major : QualitySeverity.Minor,
                Value = bandwidth,
                Limit = options.NormalBandwidthHz,
            });
        }

        var gain = GainControl(features);
        if (gain.Confidence >= 0.5)
        {
            issues.Add(new QualityIssue
            {
                Kind = QualityIssueKind.AutomaticGainControl,
                Severity = QualitySeverity.Major,
                Value = gain.MeanResponseDb,
                Confidence = gain.Confidence,
            });
        }

        foreach (var (task, seconds) in options.RequiredSeconds)
            if (duration < seconds && (task != AnalysisTask.SensorAssociation || telemetry is { Count: > 0 })) issues.Add(TooShort(task, duration, seconds));
        if (telemetry is not null && SensorTrace.Speeds(telemetry) is { Count: > 0 } speeds && speeds.Max(s => s.Time.Length) < options.MinSpeedReadings)
            issues.Add(TooShort(AnalysisTask.SpeedRelation, duration, options.MinSpeedReadings));

        return new RecordingQuality
        {
            Issues = [.. issues.OrderByDescending(i => i.Severity)],
            DurationSeconds = duration,
            ClippedFrameShare = clipped,
            MedianLevelDb = level,
            EffectiveBandwidthHz = bandwidth,
            GapCount = gaps,
            LostSeconds = lost,
            GainStepsExamined = gain.Steps,
            GainStepsRegulated = gain.Regulated,
        };
    }

    private static QualitySeverity Grade(double value, double major, double critical) =>
        value >= critical ? QualitySeverity.Critical : value >= major ? QualitySeverity.Major : QualitySeverity.Minor;

    private static QualityIssue TooShort(AnalysisTask task, double duration, double required) => new()
    {
        Kind = QualityIssueKind.TooShort,
        Severity = task == AnalysisTask.ToneTracking ? QualitySeverity.Critical : QualitySeverity.Minor,
        Analysis = task,
        Value = duration,
        Limit = required,
    };

    private static (int Gaps, double LostSeconds) CountGaps(FeatureSeries features, double window)
    {
        var hop = 1 / features.Config.FrameRate;
        var gaps = 0;
        double lost = 0;
        for (var i = 0; i < features.Count; i++)
        {
            var step = i > 0 ? features.Time[i] - features.Time[i - 1] : hop;
            if (!features.Discontinuity[i] && step <= 2 * hop) continue;
            gaps++;
            // After an interruption the window has to fill again, so the frame times are that much further apart.
            if (i > 0) lost += Math.Max(0, step - window);
        }

        return (gaps, lost);
    }

    /// <summary>Highest frequency below a cliff in the long-term spectrum; Nyquist when there is none.</summary>
    private static double Bandwidth(FeatureSeries features, SpectrogramSeries? spectrogram, QualityOptions options)
    {
        var bands = features.Config.Bands;
        var count = Math.Min(bands.Count, features.BandDb.Length);
        var toneShare = new double[count];
        var frames = Math.Min(features.Count, features.Tones.Length);
        for (var i = 0; i < frames; i++)
            foreach (var tone in features.Tones[i])
                for (var b = 0; b < count; b++)
                    if (bands[b].Contains(tone.FrequencyHz)) toneShare[b] += 1.0 / frames;

        // Level per hertz in the quieter part of the recording. In a band with a steady tone it is an upper limit for the
        // noise: enough to show that there is something above a supposed cliff, but not for the level below it.
        var density = new double[count];
        var noise = new double[count];
        for (var b = 0; b < count; b++)
        {
            var values = RobustStats.FiniteValues(features.BandDb[b]);
            density[b] = values.Length == 0 ? double.NegativeInfinity : RobustStats.Percentile(values, 0.2) - 10 * Math.Log10(bands[b].HighHz - bands[b].LowHz);
            noise[b] = values.Length > 0 && toneShare[b] <= 0.2 ? density[b] : b > 0 ? Math.Min(noise[b - 1], density[b]) : density[b];
        }

        for (var b = count - 3; b >= 0; b--)
        {
            if (bands[b].CenterHz < 1500) break; // no capture device stops that low; a rumble spectrum could look like it
            var above = density.AsSpan(b + 2).ToArray().Max();
            if (double.IsNegativeInfinity(above) || noise[b] - above < options.BandwidthCliffDb) continue;
            return Refine(spectrogram, bands[b].LowHz, bands[b + 2].HighHz) ?? bands[b].HighHz;
        }

        return features.Config.NyquistHz;
    }

    /// <summary>Position of the cliff in the finer spectrogram rows: the last row nearer to the lower side than to the upper.</summary>
    private static double? Refine(SpectrogramSeries? spectrogram, double lowHz, double highHz)
    {
        if (spectrogram is null || spectrogram.Columns < 8) return null;
        var first = Math.Max(0, (int)spectrogram.HzToRow(lowHz));
        var last = Math.Min(spectrogram.Bins - 1, (int)spectrogram.HzToRow(highHz));
        if (last - first < 4) return null;
        var rows = new double[last - first + 1];
        var step = Math.Max(1, spectrogram.Columns / 500);
        for (var r = first; r <= last; r++)
        {
            var values = new List<double>();
            for (var c = 0; c < spectrogram.Columns; c += step) values.Add(spectrogram.ByteToDb(spectrogram.Data[c * spectrogram.Bins + r]));
            rows[r - first] = RobustStats.Median([.. values]);
        }

        var quarter = Math.Max(1, rows.Length / 4);
        var inside = RobustStats.Median(rows.AsSpan(0, quarter));
        var outside = RobustStats.Median(rows.AsSpan(rows.Length - quarter));
        var edge = Array.FindLastIndex(rows, v => v > (inside + outside) / 2);
        return edge < 0 ? null : spectrogram.RowToHz(first + edge);
    }

    /// <summary>
    /// The footprint of a gain control: after a sound stops, the background is too quiet and rises by the same amount in
    /// every band; after a sound starts, the level is pulled down uniformly but stays above the old one. Same criteria as
    /// the live check in NoiseTrace.Dsp, applied to third-octave bands.
    /// </summary>
    private static (int Steps, int Regulated, double MeanResponseDb, double Confidence) GainControl(FeatureSeries features)
    {
        const double stepDb = 3.5, minResponseDb = 2, maxSpreadDb = 1.2;
        const int side = 4;
        var rate = features.Config.FrameRate;
        var bands = new List<int>();
        for (var b = 0; b < Math.Min(features.Config.Bands.Count, features.BandDb.Length); b++)
            if (features.Config.Bands[b].LowHz >= 600 && features.Config.Bands[b].HighHz <= 11000) bands.Add(b);
        var n = features.Count;
        if (bands.Count < 5 || n < 4 * side) return default;

        // Level change around every frame, common to the bands.
        var change = new double[n];
        for (var i = side; i < n - side; i++)
            change[i] = Broken(i - side, i + side) ? 0 : Common(i - side, i, i + 1, i + 1 + side).Median;
        var steps = new List<int>();
        for (var i = 2 * side; i < n - 2 * side; i++)
        {
            var value = Math.Abs(change[i]);
            if (value < stepDb) continue;
            var isPeak = true;
            for (var k = i - side; k <= i + side && isPeak; k++) isPeak = Math.Abs(change[k]) < value || (Math.Abs(change[k]) == value && k >= i);
            if (isPeak) steps.Add(i);
        }

        int examined = 0, regulated = 0;
        double evidence = 0, response = 0;
        var settle = Math.Max(2, (int)(0.3 * rate));
        for (var s = 0; s < steps.Count; s++)
        {
            var step = steps[s];
            var end = Math.Min(step + (int)(4 * rate), s + 1 < steps.Count ? steps[s + 1] - side : n);
            if ((end - step) / rate < 0.9 || Broken(step, end - 1)) continue;
            examined++;
            if (change[step] < 0)
            {
                // The sound may take a while to die away: the recovery starts at the lowest point of the next second.
                double best = 0;
                for (var from = step + 1 + side; from <= Math.Min(step + (int)rate, end - settle - 2 * side); from += side)
                {
                    var (rise, spread) = Common(from, from + 2 * side, end - settle, end);
                    if (spread <= maxSpreadDb) best = Math.Max(best, rise);
                }

                if (best < minResponseDb) continue;
                evidence += 1;
                response += best;
            }
            else
            {
                var (fall, spread) = Common(end - settle, end, step + 1, step + 1 + side);
                if (fall < minResponseDb || spread > maxSpreadDb) continue;
                // An impact that dies away falls back to where it came from.
                if (Common(step - side, step, end - settle, end).Median < 1) continue;
                evidence += 0.5;
                response += fall;
            }

            regulated++;
        }

        if (regulated == 0) return (examined, 0, 0, 0);
        var confidence = (1 - Math.Pow(0.5, evidence)) * Math.Min(1, 1.5 * regulated / examined);
        return (examined, regulated, response / regulated, confidence);

        bool Broken(int from, int to)
        {
            for (var i = from + 1; i <= to; i++)
                if (features.Discontinuity[i]) return true;
            return false;
        }

        // Median and robust spread over the bands of the level difference (second range minus first range).
        (double Median, double Spread) Common(int from1, int to1, int from2, int to2)
        {
            var differences = new List<double>();
            foreach (var b in bands)
            {
                double before = Mean(b, from1, to1), after = Mean(b, from2, to2);
                if (Math.Max(before, after) > -110) differences.Add(after - before);
            }

            if (differences.Count < bands.Count / 2) return (0, double.PositiveInfinity);
            double[] values = [.. differences];
            var median = RobustStats.Median(values);
            return (median, RobustStats.MadToSigma * RobustStats.Mad(values, median));
        }

        double Mean(int band, int from, int to)
        {
            double power = 0;
            for (var i = Math.Max(0, from); i < Math.Min(n, to); i++) power += Db.ToPower(features.BandDb[band][i]);
            return Db.FromPower(power / Math.Max(1, to - from));
        }
    }
}
