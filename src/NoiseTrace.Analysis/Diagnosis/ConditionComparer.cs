using System.Globalization;
using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using Stat = NoiseTrace.Statistics;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>Two recordings side by side.</summary>
public sealed record SessionComparison
{
    /// <summary>A = first recording, B = second; differences are B minus A.</summary>
    public required ConditionComparison Comparison { get; init; }
    public required IReadOnlyList<FrequencyBand> Bands { get; init; }
    /// <summary>Median level per band, dBFS, aligned with <see cref="Bands"/>.</summary>
    public required float[] LevelsA { get; init; }
    public required float[] LevelsB { get; init; }
}

/// <summary>Compares the sound between conditions of one session, or between two sessions.</summary>
public static class SessionComparer
{
    /// <summary>Compares two recordings as a whole.</summary>
    public static SessionComparison Compare(SessionData a, SessionData b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Features is not { Count: > 0 } fa || b.Features is not { Count: > 0 } fb) throw new InvalidDataException("A recording contains no sound measurements.");
        // Different sample rates share their lower bands.
        var bands = Math.Min(fa.Config.Bands.Count, fb.Config.Bands.Count);
        while (bands > 0 && Math.Abs(fa.Config.Bands[bands - 1].HighHz - fb.Config.Bands[bands - 1].HighHz) > 1) bands--;
        var sliceA = new Slice(a, [(0, double.MaxValue)]);
        var sliceB = new Slice(b, [(0, double.MaxValue)]);

        var notes = new List<LocalizedText>();
        if (a.Manifest.Origin == Core.DataOrigin.Simulated || b.Manifest.Origin == Core.DataOrigin.Simulated) notes.Add(new LocalizedText("analysis.compare.simulated"));
        if (a.Manifest.Audio.DeviceName != b.Manifest.Audio.DeviceName) notes.Add(new LocalizedText("analysis.compare.device"));
        if (a.Manifest.Audio.EndpointVolume is { } va && b.Manifest.Audio.EndpointVolume is { } vb && Math.Abs(va - vb) > 0.02f) notes.Add(new LocalizedText("analysis.compare.volume"));
        if (a.Manifest.Audio.RawMode != b.Manifest.Audio.RawMode && a.Manifest.Audio.Kind == AudioSourceKind.Microphone) notes.Add(new LocalizedText("analysis.compare.processing"));
        if (fa.Config.SampleRate != fb.Config.SampleRate) notes.Add(new LocalizedText("analysis.compare.sampleRate"));
        if (Math.Min(a.Manifest.DurationSeconds, b.Manifest.DurationSeconds) < 10) notes.Add(new LocalizedText("analysis.compare.short"));
        notes.Add(new LocalizedText("analysis.compare.single"));

        var comparison = ConditionComparer.Compare("a", LocalizedText.Literal(a.Manifest.Name), sliceA, "b", LocalizedText.Literal(b.Manifest.Name), sliceB, bands);
        return new SessionComparison
        {
            Comparison = comparison with
            {
                Notes = [.. notes, .. comparison.Notes],
                // Two separate recordings can differ in microphone position alone, however clear the numbers are.
                Confidence = (ConfidenceLevel)Math.Min((int)comparison.Confidence, (int)ConfidenceLevel.Low),
            },
            Bands = [.. fa.Config.Bands.Take(bands)],
            LevelsA = sliceA.BandMedians(bands),
            LevelsB = sliceB.BandMedians(bands),
        };
    }
}

/// <summary>The frames of one condition: one or more stretches of a session.</summary>
internal sealed class Slice
{
    private readonly SessionData _session;
    private readonly FeatureSeries _features;

    public Slice(SessionData session, IReadOnlyList<(double Start, double End)> ranges)
    {
        _session = session;
        _features = session.Features!;
        Parts = [.. ranges.Select(r => Enumerable.Range(0, _features.Count).Where(i => _features.Time[i] >= r.Start && _features.Time[i] <= r.End).ToArray()).Where(p => p.Length > 0)];
    }

    /// <summary>Frame indices per stretch.</summary>
    public IReadOnlyList<int[]> Parts { get; }
    public double Seconds => Parts.Sum(p => p.Length) / _features.Config.FrameRate;
    public AnalysisConfig Config => _features.Config;

    /// <summary>One-second medians of the overall level per stretch.</summary>
    public IReadOnlyList<double[]> LevelSeconds() => Seconds1(i => _features.RmsDb[i]);
    public IReadOnlyList<double[]> BandSeconds(int band) => Seconds1(i => _features.BandDb[band][i]);

    private IReadOnlyList<double[]> Seconds1(Func<int, float> value) =>
    [
        .. Parts.Select(part => part.GroupBy(i => (int)Math.Floor(_features.Time[i] - _features.Time[part[0]])).Where(g => g.Count() >= 3).Select(g => (double)Median([.. g.Select(value)])).ToArray()),
    ];

    public float[] BandMedians(int bands)
    {
        var result = new float[bands];
        for (var b = 0; b < bands; b++) result[b] = Median([.. Parts.SelectMany(p => p).Select(i => _features.BandDb[b][i])]);
        return result;
    }

    /// <summary>Tones heard in at least half of the frames: frequency, level.</summary>
    public IReadOnlyList<(double Hz, float LevelDb, float ProminenceDb)> Tones()
    {
        var clusters = new List<List<TonalPeak>>();
        var frames = 0;
        foreach (var i in Parts.SelectMany(p => p))
        {
            frames++;
            foreach (var tone in _features.Tones[i])
            {
                var home = clusters.Find(c => Math.Abs(c[0].FrequencyHz / tone.FrequencyHz - 1) < 0.015);
                if (home is null) clusters.Add([tone]);
                else home.Add(tone);
            }
        }
        return [.. clusters.Where(c => c.Count >= 0.5 * frames && frames >= 6).Select(c => ((double)Median([.. c.Select(t => t.FrequencyHz)]), Median([.. c.Select(t => t.LevelDb)]), Median([.. c.Select(t => t.ProminenceDb)])))];
    }

    /// <summary>Median level at a frequency from the spectrogram, also where no tone was detected.</summary>
    public float LevelAt(double hz)
    {
        if (_session.Spectrogram is not { Columns: > 0 } s || hz >= s.MaxHz) return float.NaN;
        var low = Math.Clamp((int)Math.Round(s.HzToRow(hz * 0.985)), 0, s.Bins - 1);
        var high = Math.Clamp((int)Math.Round(s.HzToRow(hz * 1.015)), 0, s.Bins - 1);
        var values = new List<float>();
        foreach (var i in Parts.SelectMany(p => p))
        {
            if (i >= s.Columns) continue;
            byte best = 0;
            for (var r = low; r <= high; r++) best = Math.Max(best, s.Data[i * s.Bins + r]);
            values.Add(s.ByteToDb(best));
        }
        return values.Count == 0 ? float.NaN : Median([.. values]);
    }

    internal static float Median(float[] values)
    {
        var finite = Array.FindAll(values, float.IsFinite);
        if (finite.Length == 0) return float.NaN;
        Array.Sort(finite);
        return finite.Length % 2 == 1 ? finite[finite.Length / 2] : (finite[finite.Length / 2 - 1] + finite[finite.Length / 2]) / 2;
    }
}

internal static class ConditionComparer
{
    /// <summary>Differences below this are inaudible or within what a PC does by itself.</summary>
    public const double NotableDb = 3;

    /// <summary>
    /// Compares the conditions of a session: the first one recorded is the reference for all others, except that a frame
    /// limit is compared with the same game without it, because that is the question the test asks.
    /// </summary>
    public static IReadOnlyList<ConditionComparison> CompareConditions(SessionData session)
    {
        if (session.Features is not { Count: > 0 } f) return [];
        // The room without the PC is no situation of the PC. Rest after the noise is the same situation as rest before it, so it counts as its repetition.
        var conditions = session.Segments.Where(s => s.PositionId is null && s.Condition != SessionConditions.Environment)
            .GroupBy(s => s.Condition == SessionConditions.Recovery ? SessionConditions.Idle : s.Condition).OrderBy(g => g.Min(s => s.Start)).ToList();
        if (conditions.Count < 2) return [];
        var result = new List<ConditionComparison>();
        foreach (var condition in conditions.Skip(1))
        {
            var reference = condition.Key == "capped" && conditions.Find(c => c.Key == "uncapped") is { } uncapped ? uncapped : conditions[0];
            result.Add(Compare(reference.Key, reference.First().Label, Cut(reference), condition.Key, condition.First().Label, Cut(condition), f.Config.Bands.Count));
        }
        return result;

        // A feature frame looks at a third of a second, so the first and last moments of a segment are left out.
        Slice Cut(IEnumerable<SessionSegment> segments) => new(session, [.. segments.Select(s => (s.Start + 0.2, s.End - 0.2))]);
    }

    public static ConditionComparison Compare(string idA, LocalizedText labelA, Slice a, string idB, LocalizedText labelB, Slice b, int bands)
    {
        var level = Stat.ConditionTest.Compare(a.LevelSeconds(), b.LevelSeconds());
        var bandResults = new BandDifference[bands];
        var (mediansA, mediansB) = (a.BandMedians(bands), b.BandMedians(bands));
        for (var i = 0; i < bands; i++)
        {
            var delta = mediansB[i] - mediansA[i];
            var notable = Math.Abs(delta) >= NotableDb;
            if (notable)
            {
                // The direction must also hold within the scatter of the seconds.
                var test = Stat.ConditionTest.Compare(a.BandSeconds(i), b.BandSeconds(i));
                notable = !(test.IntervalLow <= 0 && test.IntervalHigh >= 0);
            }
            bandResults[i] = new BandDifference(a.Config.Bands[i].CenterHz, mediansA[i], mediansB[i], delta, notable);
        }

        var tones = CompareTones(a, b);
        var notes = new List<LocalizedText>();
        if (level.ConsistentAcrossRepeats == false) notes.Add(new LocalizedText("analysis.compare.inconsistent"));
        if (Math.Min(a.Seconds, b.Seconds) < 10) notes.Add(new LocalizedText("analysis.compare.short"));
        var confidence = level.Level switch
        {
            Stat.EvidenceLevel.Strong => ConfidenceLevel.High,
            Stat.EvidenceLevel.Moderate => ConfidenceLevel.Moderate,
            Stat.EvidenceLevel.NotAssessable => ConfidenceLevel.Insufficient,
            // "No difference" from several repeats is a result, too.
            Stat.EvidenceLevel.None when level.RepeatsA > 1 && level.RepeatsB > 1 => ConfidenceLevel.Moderate,
            _ => ConfidenceLevel.Low,
        };
        return new ConditionComparison
        {
            ConditionA = idA, ConditionB = idB, LabelA = labelA, LabelB = labelB,
            RepeatsA = level.RepeatsA, RepeatsB = level.RepeatsB, SecondsA = a.Seconds, SecondsB = b.Seconds,
            BroadbandDeltaDb = level.Delta, BroadbandDeltaLowDb = level.IntervalLow, BroadbandDeltaHighDb = level.IntervalHigh,
            Bands = bandResults, Tones = tones, ConsistentAcrossRepeats = level.ConsistentAcrossRepeats, Confidence = confidence, Notes = notes,
        };
    }

    private static IReadOnlyList<ToneDifference> CompareTones(Slice a, Slice b)
    {
        var tonesA = a.Tones();
        var tonesB = b.Tones();
        var result = new List<(ToneDifference Tone, double Weight)>();
        foreach (var t in tonesA)
        {
            var match = tonesB.Where(o => Math.Abs(o.Hz / t.Hz - 1) < 0.015).OrderBy(o => Math.Abs(o.Hz / t.Hz - 1)).FirstOrDefault();
            Add(t.Hz, t.LevelDb, match.Hz > 0 ? match.LevelDb : b.LevelAt(t.Hz), onlyA: match.Hz == 0 && ToneCandidate.StandsOut(t.Hz, t.ProminenceDb), onlyB: false);
        }
        foreach (var t in tonesB)
            if (!tonesA.Any(o => Math.Abs(o.Hz / t.Hz - 1) < 0.015)) Add(t.Hz, a.LevelAt(t.Hz), t.LevelDb, onlyA: false, onlyB: ToneCandidate.StandsOut(t.Hz, t.ProminenceDb));
        return [.. result.OrderByDescending(r => r.Weight).Take(12).Select(r => r.Tone)];

        void Add(double hz, float levelA, float levelB, bool onlyA, bool onlyB)
        {
            var delta = levelB - levelA;
            // "Only in one" must not merely be a detection that fell just below the threshold.
            if (Math.Abs(delta) < NotableDb) (onlyA, onlyB) = (false, false);
            // A tone missing from one side cannot be louder there: what was measured is a neighbouring tone.
            if (onlyA && delta > 0 || onlyB && delta < 0) return;
            result.Add((new ToneDifference { FrequencyHz = hz, LevelADb = levelA, LevelBDb = levelB, DeltaDb = delta, OnlyInA = onlyA, OnlyInB = onlyB }, float.IsFinite(delta) ? Math.Abs(delta) : 0));
        }
    }

    internal static string Signed(double value) => value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
}
