using NoiseTrace.Analysis.Common;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;

namespace NoiseTrace.Analysis.Detection;

/// <summary>
/// Parameters of the tone tracker. Frequency limits have the form <c>max(bins of the analysis FFT, percent)</c>, gaps
/// are counted in feature frames, so they scale with the <see cref="AnalysisConfig"/>.
/// </summary>
public sealed record ToneTrackerOptions
{
    /// <summary>Largest step from frame to frame, FFT bins; up to twice as much after missed frames. Origin: research section 6 ("max(1.5 bins, 0.5 %) per hop").</summary>
    public double MatchBins { get; init; } = 1.5;
    /// <summary>Largest step from frame to frame, percent of the frequency. Origin: research section 6.</summary>
    public double MatchPercent { get; init; } = 0.5;
    /// <summary>Frames a confirmed tone may be missing before its track ends. Origin: research section 6 ("gap tolerance 3 frames").</summary>
    public int MaxGapFrames { get; init; } = 3;
    /// <summary>A track also ends when the time since its last detection exceeds this (lost audio), seconds.</summary>
    public double MaxGapSeconds { get; init; } = 2;
    /// <summary>Detections needed before a candidate becomes a track. Origin: research section 6 ("report after 8 frames").</summary>
    public int MinDetections { get; init; } = 8;
    /// <summary>
    /// The same for tones so weak that the feature extractor only sees them in its average over 16 frames. One loud knock
    /// stays in that average for 16 frames and can look like a tone that long, hence 16 + 4.
    /// </summary>
    public int MinWeakDetections { get; init; } = 20;
    /// <summary>Share of frames with a detection a candidate needs; a candidate may miss only one frame in a row. Tuned on noise.</summary>
    public double MinBirthCoverage { get; init; } = 0.6;

    /// <summary>
    /// Batch use only: join a track with an earlier one that ended at the same frequency, so that a tone that comes and
    /// goes (a charger, a GPU under changing load) is one track with a low coverage instead of many.
    /// </summary>
    public bool JoinInterrupted { get; init; } = true;
    /// <summary>Frequency tolerance for joining, FFT bins (research section 6, harmonic tolerance).</summary>
    public double JoinBins { get; init; } = 1;
    /// <summary>Frequency tolerance for joining tones that scatter, percent. Steady tones must return within <see cref="JoinBins"/>.</summary>
    public double JoinPercent { get; init; } = 0.3;
    /// <summary>
    /// Movement allowed during interruptions of up to two seconds, percent per second (at most 10 Hz per second): a fan
    /// tone that changes quickly is smeared and lost for a moment.
    /// </summary>
    public double JoinMovementPercent { get; init; } = 1;
    /// <summary>Interruptions up to this length may be bridged by extrapolating a moving tone from both sides, seconds.</summary>
    public double MaxExtrapolationSeconds { get; init; } = 10;
    /// <summary>A joined track keeps at least this coverage. Origin: research section 3.9 ("intermittent: duty 10-80 %").</summary>
    public double MinJoinedCoverage { get; init; } = 0.1;

    /// <summary>Detections stored per track at full resolution; beyond that every second one is dropped (bounded memory).</summary>
    public int MaxPointsPerTrack { get; init; } = 50_000;
    /// <summary>Approximate number of points of the plot trajectory in <see cref="ToneTrack"/>.</summary>
    public int MaxTrajectoryPoints { get; init; } = 600;

    /// <summary>Thresholds of the stability classes.</summary>
    public ToneStabilityOptions Stability { get; init; } = new();
}

/// <summary>Tone tracks with their details; both lists have the same order (by start time).</summary>
public sealed record ToneTrackingResult(IReadOnlyList<ToneTrack> Tracks, IReadOnlyList<ToneTrackDetail> Details)
{
    /// <summary>No tones.</summary>
    public static ToneTrackingResult Empty { get; } = new([], []);
}

/// <summary>A confirmed tone that is sounding now (streaming use).</summary>
public sealed record ActiveTone
{
    /// <summary>Stays the same as long as the tone is followed.</summary>
    public required int Id { get; init; }
    /// <summary>First and latest detection, clock seconds.</summary>
    public double StartTime { get; init; }
    /// <summary>Latest detection.</summary>
    public double LastTime { get; init; }
    /// <summary>Current frequency: median of the last five detections.</summary>
    public double FrequencyHz { get; init; }
    /// <summary>Current level, dBFS (median of the last five detections).</summary>
    public double LevelDb { get; init; }
    /// <summary>Current tone-to-noise ratio, dB (median of the last five detections).</summary>
    public double ProminenceDb { get; init; }
    /// <summary>True when the ratio reaches the "prominent" criterion of ECMA-418-1 (indicative: microphone position and room are not standardised).</summary>
    public bool Prominent { get; init; }
    /// <summary>Trend over the last 20 s, Hz per second; NaN in the first second.</summary>
    public double DriftHzPerSecond { get; init; } = double.NaN;
    /// <summary>Stability over the last 20 s; refreshed about once per second.</summary>
    public ToneStability Stability { get; init; }
    /// <summary>Share of the frames since the start in which the tone was detected.</summary>
    public double Coverage { get; init; }
    /// <summary>The newest frame did not contain the tone; it is held for a few frames before it disappears.</summary>
    public bool Held { get; init; }
}

/// <summary>
/// Follows tones from frame to frame (McAulay and Quatieri 1986): every track takes the nearest peak of the next frame
/// within the tolerance, unmatched peaks start candidates, and a candidate becomes a track only after enough detections.
/// The expected position is the last frequency or its linear continuation, whichever is closer, so ramps are followed
/// without making steady tones depend on a noisy slope.
/// <para><b>Batch:</b> <see cref="Track"/>. <b>Streaming:</b> create an instance, call <see cref="Push"/> for every feature
/// frame on one thread and read <see cref="Active"/> from any thread.</para>
/// </summary>
public sealed class ToneTracker
{
    private const int LivePoints = 512;
    private const double LiveWindowSeconds = 20;

    private readonly AnalysisConfig _config;
    private readonly ToneTrackerOptions _options;
    private readonly int _maxPoints;
    private readonly List<ToneTrajectory>? _finished; // batch only
    private readonly List<ToneTrajectory> _tracks = [];
    private readonly List<Pairing> _pairings = [];
    private bool[] _taken = [];
    private long _frame = -1;
    private int _nextId = 1;
    private IReadOnlyList<ActiveTone> _active = [];

    private readonly record struct Pairing(ToneTrajectory Track, int Peak, double Cost);

    /// <summary>Creates a tracker for streaming use. Memory is bounded: only tones that are sounding now are kept.</summary>
    public ToneTracker(AnalysisConfig config, ToneTrackerOptions? options = null)
        : this(config, options ?? new ToneTrackerOptions(), batch: false)
    {
    }

    private ToneTracker(AnalysisConfig config, ToneTrackerOptions options, bool batch)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
        _options = options;
        _maxPoints = batch ? Math.Max(64, options.MaxPointsPerTrack) : LivePoints;
        _finished = batch ? [] : null;
    }

    /// <summary>The confirmed tones after the latest <see cref="Push"/>, strongest tone-to-noise ratio first. Immutable snapshot, any thread.</summary>
    public IReadOnlyList<ActiveTone> Active => Volatile.Read(ref _active);

    /// <summary>Processes the tones of the next feature frame. Frames must arrive in time order.</summary>
    public void Push(double time, ReadOnlySpan<TonalPeak> tones)
    {
        Advance(time, tones);
        PublishActive();
    }

    /// <summary>Convenience overload for live feature frames.</summary>
    public void Push(FeatureFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        Push(frame.Time, frame.Tones);
    }

    /// <summary>Forgets all tones, for example when the input device changes.</summary>
    public void Reset()
    {
        _tracks.Clear();
        _frame = -1;
        Volatile.Write(ref _active, []);
    }

    /// <summary>Finds the tone tracks of a recorded session, or of the frames between two times.</summary>
    public static ToneTrackingResult Track(FeatureSeries features, ToneTrackerOptions? options = null,
        double? startTime = null, double? endTime = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(features);
        options ??= new ToneTrackerOptions();
        var (first, last) = SeriesMath.IndexRange(features.Time, startTime, endTime);
        last = Math.Min(last, features.Tones.Length);
        if (last <= first) return ToneTrackingResult.Empty;

        var tracker = new ToneTracker(features.Config, options, batch: true);
        for (var i = first; i < last; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            tracker.Advance(features.Time[i], features.Tones[i]);
        }

        foreach (var track in tracker._tracks) tracker.Finish(track);
        var found = tracker._finished!;
        found.Sort(static (a, b) => a.StartTime.CompareTo(b.StartTime));
        if (options.JoinInterrupted)
        {
            ResolveCrossings(found, features.Config);
            found = Join(found, features.Config, options);
        }

        var tracks = new ToneTrack[found.Count];
        var details = new ToneTrackDetail[found.Count];
        for (var i = 0; i < found.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (tracks[i], details[i]) = found[i].Describe(i + 1, features.Config, options);
        }

        return new ToneTrackingResult(tracks, details);
    }

    private void Advance(double time, ReadOnlySpan<TonalPeak> tones)
    {
        _frame++;
        if (_taken.Length < tones.Length) _taken = new bool[tones.Length];
        Array.Clear(_taken);

        // Established tracks choose before candidates, so a stray peak cannot take a detection away from them.
        Match(time, tones, confirmed: true);
        Match(time, tones, confirmed: false);

        for (var i = _tracks.Count - 1; i >= 0; i--)
        {
            var track = _tracks[i];
            var missed = _frame - track.LastFrame;
            if (missed <= (track.Confirmed ? _options.MaxGapFrames : 1) && time - track.EndTime <= _options.MaxGapSeconds) continue;
            _tracks.RemoveAt(i);
            Finish(track);
        }

        for (var p = 0; p < tones.Length; p++)
        {
            if (_taken[p] || !IsUsable(tones[p])) continue;
            var track = new ToneTrajectory(_maxPoints, recentOnly: _finished is null);
            track.Add(_frame, time, tones[p]);
            if (IsStrong(tones[p])) track.StrongHits++;
            _tracks.Add(track);
        }
    }

    /// <summary>
    /// Whether a tone stands out in a single spectrum: about 12.5 dB above the noise per bin (the threshold of the
    /// extractor), converted to a tone-to-noise ratio over the critical band.
    /// </summary>
    private bool IsStrong(TonalPeak peak) =>
        peak.ProminenceDb >= 12.5 - 10 * Math.Log10(CriticalBand.WidthHz(peak.FrequencyHz) / (1.5 * _config.BinHz));

    private void Match(double time, ReadOnlySpan<TonalPeak> tones, bool confirmed)
    {
        _pairings.Clear();
        foreach (var track in _tracks)
        {
            if (track.Confirmed != confirmed) continue;
            var last = track.LastHz;
            var predicted = track.Predict(time);
            var tolerance = Math.Max(_options.MatchBins * _config.BinHz, _options.MatchPercent / 100 * last);
            // A restless tone may have moved on while it was missed.
            if (confirmed) tolerance *= Math.Min(2, 1 + 0.5 * (_frame - track.LastFrame - 1));
            for (var p = 0; p < tones.Length; p++)
            {
                if (_taken[p] || !IsUsable(tones[p])) continue;
                double hz = tones[p].FrequencyHz;
                var cost = Math.Min(Math.Abs(hz - last), Math.Abs(hz - predicted)) / tolerance;
                if (cost <= 1) _pairings.Add(new Pairing(track, p, cost));
            }
        }

        _pairings.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        foreach (var pairing in _pairings)
        {
            if (_taken[pairing.Peak] || pairing.Track.LastFrame == _frame) continue;
            _taken[pairing.Peak] = true;
            var track = pairing.Track;
            track.Add(_frame, time, tones[pairing.Peak]);
            if (IsStrong(tones[pairing.Peak])) track.StrongHits++;
            if (!track.Confirmed && track.Coverage >= _options.MinBirthCoverage &&
                (track.StrongHits >= _options.MinDetections || track.Hits >= _options.MinWeakDetections))
            {
                track.Confirmed = true;
                track.Id = _nextId++;
            }
        }
    }

    private static bool IsUsable(TonalPeak peak) =>
        float.IsFinite(peak.FrequencyHz) && peak.FrequencyHz > 0 && float.IsFinite(peak.LevelDb) && float.IsFinite(peak.ProminenceDb);

    private void Finish(ToneTrajectory track)
    {
        if (track.Confirmed) _finished?.Add(track);
    }

    private void PublishActive()
    {
        var active = new List<ActiveTone>();
        foreach (var track in _tracks)
            if (track.Confirmed) active.Add(track.Snapshot(_frame, LiveWindowSeconds, _config, _options));
        active.Sort(static (a, b) => b.ProminenceDb.CompareTo(a.ProminenceDb));
        Volatile.Write(ref _active, active);
    }

    /// <summary>
    /// Two tones that cross are one peak while they are close: one track ends, the other lives on, and a new one starts
    /// after the crossing. Which tone is which follows from the slopes before and after; if the surviving track changed
    /// sides, the tails are exchanged.
    /// </summary>
    private static void ResolveCrossings(List<ToneTrajectory> tracks, AnalysisConfig config)
    {
        const double longestSeconds = 15;
        var near = 6 * config.BinHz; // two tones closer than about 4 bins are one peak
        for (var d = 0; d < tracks.Count; d++)
        {
            var ended = tracks[d];
            for (var s = 0; s < tracks.Count; s++)
            {
                var survivor = tracks[s];
                if (s == d || survivor.StartTime > ended.EndTime - 2 || survivor.EndTime < ended.EndTime + 2 || survivor.IsThinned) continue;
                if (Math.Abs(survivor.HzAt(ended.EndTime) - ended.End.Hz) > near) continue;
                var b = tracks.FindIndex(t => t != survivor && t != ended && t.StartTime > ended.EndTime && t.StartTime <= ended.EndTime + longestSeconds &&
                    t.StartTime < survivor.EndTime - 2 && Math.Abs(survivor.HzAt(t.StartTime) - t.Start.Hz) <= near);
                if (b < 0) continue;

                var started = tracks[b];
                var before = survivor.SlopeBetween(ended.EndTime - 3, ended.EndTime);
                var after = survivor.SlopeBetween(started.StartTime, started.StartTime + 3);
                var kept = Math.Abs(ended.End.Slope - started.Start.Slope) + Math.Abs(before - after);
                var exchanged = Math.Abs(ended.End.Slope - after) + Math.Abs(before - started.Start.Slope);
                if (kept < 0.5 || exchanged > 0.5 * kept) break;

                var (head, tail) = survivor.Split((ended.EndTime + started.StartTime) / 2);
                if (head.Count == 0 || tail.Count == 0) break;
                ended.Append(tail);
                head.Append(started);
                tracks[s] = head;
                tracks.RemoveAt(b);
                if (b < d) d--;
                break;
            }
        }
    }

    /// <summary>Joins tracks that continue an earlier one. Both tracks keep their data; only the gap between them is new.</summary>
    private static List<ToneTrajectory> Join(List<ToneTrajectory> tracks, AnalysisConfig config, ToneTrackerOptions options)
    {
        var result = new List<ToneTrajectory>();
        foreach (var next in tracks)
        {
            ToneTrajectory? best = null;
            var bestMismatch = 1.0;
            foreach (var earlier in result)
            {
                if (earlier.EndTime >= next.StartTime) continue;
                var coverage = (earlier.Hits + next.Hits) / (double)(next.LastFrame - earlier.FirstFrame + 1);
                if (coverage < options.MinJoinedCoverage) continue;
                var mismatch = Mismatch(earlier, next, config, options);
                if (mismatch > bestMismatch) continue;
                bestMismatch = mismatch;
                best = earlier;
            }

            if (best is null) result.Add(next);
            else best.Append(next);
        }

        return result;
    }

    /// <summary>Frequency difference at the junction relative to the tolerance; at most 1 means "the same tone".</summary>
    private static double Mismatch(ToneTrajectory earlier, ToneTrajectory next, AnalysisConfig config, ToneTrackerOptions options)
    {
        var (endHz, endSlope, endScatter) = earlier.End;
        var (startHz, startSlope, startScatter) = next.Start;
        var bins = options.JoinBins * config.BinHz;
        var tolerance = Math.Clamp(4 * Math.Max(endScatter, startScatter), bins, Math.Max(bins, options.JoinPercent / 100 * endHz));
        var gap = next.StartTime - earlier.EndTime;
        if (gap <= 2) tolerance += gap * Math.Min(10, options.JoinMovementPercent / 100 * endHz);
        var mismatch = Math.Abs(endHz - startHz) / tolerance;
        if (gap > options.MaxExtrapolationSeconds)
        {
            // After a long pause only a tone that has kept its place is recognisable.
            return Math.Max(mismatch, Math.Abs(earlier.MedianHz - next.MedianHz) / tolerance);
        }

        // Continue both sides to the middle of the gap; the tolerance grows with the distance covered.
        var movement = (Math.Abs(endSlope) + Math.Abs(startSlope)) * gap / 2;
        var extrapolated = Math.Abs(endHz + endSlope * gap / 2 - (startHz - startSlope * gap / 2)) / (tolerance + 0.25 * movement);
        return Math.Min(mismatch, extrapolated);
    }
}

/// <summary>The detections of one tone with bounded storage: all of them, thinned out when too many, or only the recent ones.</summary>
internal sealed class ToneTrajectory(int maxPoints, bool recentOnly)
{
    private const int PredictionPoints = 6;
    private const double PredictionSeconds = 1;
    private const int EndPoints = 24;
    private const double EndSeconds = 3;

    private double[] _time = new double[16];
    private float[] _hz = new float[16];
    private float[] _level = new float[16];
    private float[] _prominence = new float[16];
    private int[] _frame = new int[16];
    private int _stride = 1;
    private double _nextStabilityTime = double.NegativeInfinity;
    private ToneStability _stability;
    private double _drift = double.NaN;
    private double? _median;
    private (double Hz, double Slope, double Scatter)? _start;
    private (double Hz, double Slope, double Scatter)? _end;

    public int Id { get; set; }
    public bool Confirmed { get; set; }
    public int Count { get; private set; }
    public int Hits { get; private set; }
    public int StrongHits { get; set; }
    public bool IsThinned => _stride > 1;
    public long FirstFrame { get; private set; }
    public long LastFrame { get; private set; } = -1;
    public double StartTime { get; private set; }
    public double EndTime { get; private set; }
    public double LastHz { get; private set; }
    public double MinHz { get; private set; } = double.PositiveInfinity;
    public double MaxHz { get; private set; }
    public float MaxLevelDb { get; private set; } = float.NegativeInfinity;
    public int Segments { get; private set; } = 1;
    public double LongestGap { get; private set; }
    public double Coverage => Hits / (double)(LastFrame - FirstFrame + 1);

    public ReadOnlySpan<double> Times => _time.AsSpan(0, Count);

    public double MedianHz => _median ??= RobustStats.MedianOfFinite(_hz.AsSpan(0, Count));

    /// <summary>Frequency, slope and scatter about the slope at the first detections.</summary>
    public (double Hz, double Slope, double Scatter) Start => _start ??= Edge(0, 1);

    /// <summary>The same at the last detections.</summary>
    public (double Hz, double Slope, double Scatter) End => _end ??= Edge(Count - 1, -1);

    public void Add(long frame, double time, TonalPeak peak)
    {
        if (Hits == 0)
        {
            FirstFrame = frame;
            StartTime = time;
        }
        else if (frame != LastFrame + 1)
        {
            Segments++;
            LongestGap = Math.Max(LongestGap, time - EndTime);
        }

        LastFrame = frame;
        EndTime = time;
        LastHz = peak.FrequencyHz;
        MinHz = Math.Min(MinHz, peak.FrequencyHz);
        MaxHz = Math.Max(MaxHz, peak.FrequencyHz);
        MaxLevelDb = Math.Max(MaxLevelDb, peak.LevelDb);
        if (Hits++ % _stride == 0) Store(frame, time, peak.FrequencyHz, peak.LevelDb, peak.ProminenceDb);
        _median = null;
        _end = _start = null;
    }

    /// <summary>Continues this trajectory with a later one.</summary>
    public void Append(ToneTrajectory next)
    {
        while (_stride != next._stride || Count + next.Count > maxPoints)
        {
            if (_stride <= next._stride) Thin();
            else next.Thin();
        }

        LongestGap = Math.Max(Math.Max(LongestGap, next.LongestGap), next.StartTime - EndTime);
        Segments += next.Segments;
        Hits += next.Hits;
        LastFrame = next.LastFrame;
        EndTime = next.EndTime;
        LastHz = next.LastHz;
        MinHz = Math.Min(MinHz, next.MinHz);
        MaxHz = Math.Max(MaxHz, next.MaxHz);
        MaxLevelDb = Math.Max(MaxLevelDb, next.MaxLevelDb);
        for (var i = 0; i < next.Count; i++) Store(next._frame[i], next._time[i], next._hz[i], next._level[i], next._prominence[i]);

        _median = null;
        _end = null;
    }

    private void Store(long frame, double time, float hz, float level, float prominence)
    {
        if (Count >= maxPoints)
        {
            if (recentOnly) DropOldHalf();
            else Thin();
        }

        if (Count == _time.Length)
        {
            var size = Count * 2;
            Array.Resize(ref _time, size);
            Array.Resize(ref _hz, size);
            Array.Resize(ref _level, size);
            Array.Resize(ref _prominence, size);
            Array.Resize(ref _frame, size);
        }

        _frame[Count] = (int)frame;
        _time[Count] = time;
        _hz[Count] = hz;
        _level[Count] = level;
        _prominence[Count] = prominence;
        Count++;
    }

    private void DropOldHalf()
    {
        var drop = Count / 2;
        Count -= drop;
        Array.Copy(_time, drop, _time, 0, Count);
        Array.Copy(_hz, drop, _hz, 0, Count);
        Array.Copy(_level, drop, _level, 0, Count);
        Array.Copy(_prominence, drop, _prominence, 0, Count);
        Array.Copy(_frame, drop, _frame, 0, Count);
    }

    private void Thin()
    {
        var kept = 0;
        for (var i = 0; i < Count; i += 2, kept++)
        {
            _time[kept] = _time[i];
            _hz[kept] = _hz[i];
            _level[kept] = _level[i];
            _prominence[kept] = _prominence[i];
            _frame[kept] = _frame[i];
        }

        Count = kept;
        _stride *= 2;
    }

    /// <summary>Divides the detections at a time. Only for trajectories that were not thinned.</summary>
    public (ToneTrajectory Head, ToneTrajectory Tail) Split(double time)
    {
        var head = new ToneTrajectory(maxPoints, recentOnly) { Confirmed = true };
        var tail = new ToneTrajectory(maxPoints, recentOnly) { Confirmed = true };
        for (var i = 0; i < Count; i++)
            (_time[i] <= time ? head : tail).Add(_frame[i], _time[i], new TonalPeak(_hz[i], _level[i], _prominence[i]));
        return (head, tail);
    }

    /// <summary>Frequency of the detection nearest to a time.</summary>
    public double HzAt(double time)
    {
        var i = Math.Clamp(SeriesMath.LowerBound(Times, time), 0, Count - 1);
        return i > 0 && time - _time[i - 1] < _time[i] - time ? _hz[i - 1] : _hz[i];
    }

    /// <summary>Slope of the frequency over a time range, Hz per second; 0 with fewer than 8 detections.</summary>
    public double SlopeBetween(double from, double to)
    {
        var (first, end) = SeriesMath.IndexRange(Times, from, to);
        return end - first < 8 ? 0 : Slope(first, end);
    }

    /// <summary>Linear continuation of the last detections to <paramref name="time"/>.</summary>
    public double Predict(double time)
    {
        var first = Count;
        while (first > 0 && Count - first < PredictionPoints && EndTime - _time[first - 1] <= PredictionSeconds) first--;
        return Count - first < 3 ? LastHz : LastHz + Slope(first, Count) * (time - EndTime);
    }

    private (double Hz, double Slope, double Scatter) Edge(int from, int step)
    {
        var to = from;
        var count = 1;
        while (count < EndPoints && to + step >= 0 && to + step < Count && Math.Abs(_time[to + step] - _time[from]) <= EndSeconds)
        {
            to += step;
            count++;
        }

        var first = Math.Min(from, to);
        var slope = count < 8 ? 0 : Slope(first, first + count);
        var near = Math.Min(count, 8);
        var nearest = step > 0 ? first : first + count - near;
        var hz = RobustStats.MedianOfFinite(_hz.AsSpan(nearest, near));

        // The median belongs to the middle of those points; move it to the edge.
        var edge = hz + slope * (_time[from] - (_time[nearest] + _time[nearest + near - 1]) / 2);
        var deviation = new double[count];
        for (var i = 0; i < count; i++) deviation[i] = _hz[first + i] - edge - slope * (_time[first + i] - _time[from]);
        return (edge, slope, RobustStats.RobustSigma(deviation));
    }

    private double Slope(int first, int end)
    {
        double meanT = 0, meanF = 0;
        for (var i = first; i < end; i++)
        {
            meanT += _time[i];
            meanF += _hz[i];
        }

        var n = end - first;
        meanT /= n;
        meanF /= n;
        double tt = 0, tf = 0;
        for (var i = first; i < end; i++)
        {
            var t = _time[i] - meanT;
            tt += t * t;
            tf += t * (_hz[i] - meanF);
        }

        return tt > 0 ? tf / tt : 0;
    }

    public ActiveTone Snapshot(long frame, double windowSeconds, AnalysisConfig config, ToneTrackerOptions options)
    {
        if (EndTime >= _nextStabilityTime)
        {
            _nextStabilityTime = EndTime + 1;
            var first = SeriesMath.LowerBound(Times, EndTime - windowSeconds);
            var hz = RobustStats.FiniteValues(_hz.AsSpan(first, Count - first));
            var level = RobustStats.FiniteValues(_level.AsSpan(first, Count - first));
            var duration = EndTime - _time[first];
            if (duration >= 1) _drift = RobustStats.TheilSenSlope(Times[first..], hz, 60);
            _stability = ToneStabilityAnalyzer.Describe(hz, level, RobustStats.Median(hz), _drift, duration,
                config.FrameRate / _stride, config.BinHz, options.Stability).Stability;
        }

        var recent = Math.Max(0, Count - 5);
        var current = RobustStats.MedianOfFinite(_hz.AsSpan(recent, Count - recent));
        var ratio = RobustStats.MedianOfFinite(_prominence.AsSpan(recent, Count - recent));
        return new ActiveTone
        {
            Id = Id,
            StartTime = StartTime,
            LastTime = EndTime,
            FrequencyHz = current,
            LevelDb = RobustStats.MedianOfFinite(_level.AsSpan(recent, Count - recent)),
            ProminenceDb = ratio,
            Prominent = ratio >= CriticalBand.ProminentToneToNoiseDb(current),
            DriftHzPerSecond = _drift,
            Stability = _stability,
            Coverage = Coverage,
            Held = LastFrame != frame,
        };
    }

    public (ToneTrack, ToneTrackDetail) Describe(int id, AnalysisConfig config, ToneTrackerOptions options)
    {
        var hz = RobustStats.FiniteValues(_hz.AsSpan(0, Count));
        var level = RobustStats.FiniteValues(_level.AsSpan(0, Count));
        var median = RobustStats.Median(hz);
        var cents = new double[hz.Length];
        for (var i = 0; i < cents.Length; i++) cents[i] = 1200 * Math.Log2(hz[i] / median);
        var drift = RobustStats.TheilSenSlope(Times, hz, 200);
        if (!double.IsFinite(drift)) drift = 0;
        var duration = EndTime - StartTime;
        var reading = ToneStabilityAnalyzer.Describe(hz, level, median, drift, duration, config.FrameRate / _stride,
            config.BinHz, options.Stability);
        var prominence = RobustStats.MedianOfFinite(_prominence.AsSpan(0, Count));
        var (times, plotHz, plotLevel) = PlotTrajectory(options.MaxTrajectoryPoints);

        var track = new ToneTrack
        {
            Id = id,
            StartTime = StartTime,
            EndTime = EndTime,
            MedianHz = median,
            MinHz = MinHz,
            MaxHz = MaxHz,
            SpreadCents = RobustStats.RobustSigma(cents),
            DriftHzPerSecond = drift,
            MedianLevelDb = (float)RobustStats.Median(level),
            MaxLevelDb = MaxLevelDb,
            MedianProminenceDb = (float)prominence,
            Coverage = Coverage,
            Times = times,
            Hz = plotHz,
            LevelDb = plotLevel,
        };
        var detail = new ToneTrackDetail
        {
            TrackId = id,
            Stability = reading.Stability,
            Persistence = ToneStabilityAnalyzer.Persistence(duration, Coverage, options.Stability),
            FrequencyLocked = reading.FrequencyLocked,
            LevelSteady = reading.LevelSteady,
            Prominent = prominence >= CriticalBand.ProminentToneToNoiseDb(median),
            SpreadPercent = reading.SpreadPercent,
            FastSpreadPercent = reading.FastSpreadPercent,
            SlowRangePercent = reading.SlowRangePercent,
            TotalDriftPercent = reading.TotalDriftPercent,
            LockLimitPercent = reading.LockLimitPercent,
            DriftLimitPercent = reading.DriftLimitPercent,
            JitterLimitPercent = reading.JitterLimitPercent,
            LevelSpreadDb = reading.LevelSpreadDb,
            DetectedFrames = Hits,
            SpannedFrames = (int)Math.Min(int.MaxValue, LastFrame - FirstFrame + 1),
            LongestGapSeconds = LongestGap,
            Segments = Segments,
            HistoryDecimated = _stride > 1,
            Times = Times.ToArray(),
            Hz = _hz.AsSpan(0, Count).ToArray(),
            LevelDb = _level.AsSpan(0, Count).ToArray(),
            ProminenceDb = _prominence.AsSpan(0, Count).ToArray(),
        };
        return (track, detail);
    }

    /// <summary>Medians of equal numbers of detections; NaN marks interruptions so that plots do not draw across them.</summary>
    private (double[] Times, float[] Hz, float[] Level) PlotTrajectory(int maxPoints)
    {
        var size = (Count + maxPoints - 1) / Math.Max(1, maxPoints);
        var breakSeconds = Math.Max(1, (EndTime - StartTime) / 300);
        var times = new List<double>();
        var hz = new List<float>();
        var level = new List<float>();
        for (var start = 0; start < Count;)
        {
            var end = start + 1;
            while (end < Count && end - start < size && _time[end] - _time[end - 1] <= breakSeconds) end++;
            times.Add((_time[start] + _time[end - 1]) / 2);
            hz.Add((float)RobustStats.MedianOfFinite(_hz.AsSpan(start, end - start)));
            level.Add((float)RobustStats.MedianOfFinite(_level.AsSpan(start, end - start)));
            if (end < Count && _time[end] - _time[end - 1] > breakSeconds)
            {
                times.Add((_time[end] + _time[end - 1]) / 2);
                hz.Add(float.NaN);
                level.Add(float.NaN);
            }

            start = end;
        }

        return ([.. times], [.. hz], [.. level]);
    }
}
