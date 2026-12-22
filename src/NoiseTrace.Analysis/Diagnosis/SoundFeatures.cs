using NoiseTrace.Analysis.Common;
using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using Stat = NoiseTrace.Statistics;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>A tone worth explaining: one track, standing for its harmonic family when it has one.</summary>
internal sealed record ToneCandidate(ToneTrack Track, ToneTrackDetail? Detail, HarmonicFamily? Family)
{
    public double Hz => Track.MedianHz;
    /// <summary>All tracks this candidate stands for.</summary>
    public IReadOnlyList<int> TrackIds { get; } = Family is null ? [Track.Id] : [.. Family.Members.Select(m => m.TrackId)];
    public string FeatureId => $"tone:{Hz:0}";

    /// <summary>Tone-to-noise ratio while the tone is at its clearest (upper quartile), dB. Below 0 it is hardly noticeable.</summary>
    public double ClearProminenceDb { get; } = Upper(Detail?.ProminenceDb, 0.75) ?? Track.MedianProminenceDb;

    /// <summary>How loud it is to the ear while it is loud: 90th percentile of the level with A-weighting, dB.</summary>
    public double HeardDb { get; } = (Upper(Detail?.LevelDb, 0.9) ?? Track.MaxLevelDb) + AWeighting(Track.MedianHz);

    /// <summary>Hardly noticeable against the surrounding noise even at its clearest (ECMA-418-1: from about 0 dB on).</summary>
    public bool IsFaint => ClearProminenceDb < 1;

    /// <summary>
    /// Whether a tone stands out as one would remark on it. Every fan has soft tones in its rush. The standard for the noise of computers
    /// calls a tone prominent from 8 dB above the noise around it, and low ones, to which the ear is less sensitive, from more
    /// (ECMA-418-1). People remark on tones somewhat earlier.
    /// </summary>
    public static bool StandsOut(double hz, double prominenceDb) => prominenceDb >= ProminentDb(hz) - 6;

    /// <summary>Tone-to-noise ratio from which ECMA-418-1 calls a tone prominent, dB.</summary>
    public static double ProminentDb(double hz) => 8 + (hz < 1000 ? 8.33 * Math.Log10(1000 / hz) : 0);

    private static double? Upper(float[]? values, double quantile)
    {
        if (values is not { Length: > 0 }) return null;
        var sorted = Array.FindAll(values, float.IsFinite);
        if (sorted.Length == 0) return null;
        Array.Sort(sorted);
        return sorted[(int)(quantile * (sorted.Length - 1))];
    }

    /// <summary>A-weighting of IEC 61672-1, dB: the ear hears a 100 Hz tone about 19 dB softer than one at 1 kHz.</summary>
    internal static double AWeighting(double hz)
    {
        var f2 = hz * hz;
        var r = 12194.0 * 12194.0 * f2 * f2 / ((f2 + 20.6 * 20.6) * Math.Sqrt((f2 + 107.7 * 107.7) * (f2 + 737.9 * 737.9)) * (f2 + 12194.0 * 12194.0));
        return 20 * Math.Log10(r) + 2.0;
    }
}

/// <summary>A sound quantity over time that is tested against the sensors.</summary>
internal sealed record SoundFeature(string Id, LocalizedText Label, double[] Times, double[] Values, ToneCandidate? Tone = null)
{
    public Stat.FeatureSeries ToSeries() => new(Id, Times, Values);
}

/// <summary>
/// Chooses what is tested. The choice looks only at the sound, never at the sensors: choosing features because they fit a
/// sensor would invalidate the statistics.
/// </summary>
internal static class SoundFeatures
{
    public const int MaxTones = 5;
    private const double SameTone = 0.015;

    /// <summary>The most conspicuous tones: well above the noise for a good part of the recording.</summary>
    public static IReadOnlyList<ToneCandidate> SelectTones(DetectionResult detection)
    {
        var result = new List<ToneCandidate>();
        var families = detection.HarmonicFamilies.ToDictionary(f => f.GroupId);
        var usedFamilies = new HashSet<int>();
        // Loud to the ear first; a clear tone gets a bonus over one that drowns in noise.
        var loudest = detection.ToneTracks.Count == 0 ? 0 : detection.ToneTracks.Max(t => t.MaxLevelDb + ToneCandidate.AWeighting(t.MedianHz));
        foreach (var track in detection.ToneTracks.OrderByDescending(t => new ToneCandidate(t, detection.DetailOf(t.Id), null) is var c ? c.HeardDb + c.ClearProminenceDb : 0))
        {
            if (result.Count == MaxTones) break;
            var detail = detection.DetailOf(track.Id);
            // In a clean file even a trace stands out of the digital silence around it, but nobody hears it next to the rest.
            if (track.MaxLevelDb + ToneCandidate.AWeighting(track.MedianHz) < loudest - 55) continue;
            var audible = track.Duration * track.Coverage;
            // Two seconds are the minimum for "a tone"; brief ones only count when they stand out clearly.
            if (audible < 2 || (audible < 5 && track.MedianProminenceDb < 6)) continue;
            var family = families.GetValueOrDefault(track.HarmonicGroup);
            if (family is not null)
            {
                if (!usedFamilies.Add(family.GroupId)) continue;
                var strongest = detection.ToneTracks.First(t => t.Id == family.StrongestTrackId);
                Add(new ToneCandidate(strongest, detection.DetailOf(strongest.Id), family));
                continue;
            }
            Add(new ToneCandidate(track, detail, null));
        }
        return result;

        void Add(ToneCandidate candidate)
        {
            if (!result.Exists(r => Math.Abs(r.Hz / candidate.Hz - 1) < SameTone)) result.Add(candidate);
        }
    }

    /// <summary>Typical level of everything together as the ear weighs it (A-weighted median), dB.</summary>
    public static double Loudness(FeatureSeries? features)
    {
        if (features is not { Count: > 0 }) return double.NaN;
        var bands = features.Config.Bands;
        return 10 * Math.Log10(1e-16 + Enumerable.Range(0, bands.Count).Sum(b => Math.Pow(10, (RobustStats.MedianOfFinite(features.BandDb[b]) + ToneCandidate.AWeighting(bands[b].CenterHz)) / 10) is var p && double.IsFinite(p) ? p : 0));
    }

    /// <summary>
    /// How far short peaks rise above the steady sound, twice per second. Rattling and clicking change this, but hardly the
    /// level. Steady noise gives about 3 dB.
    /// </summary>
    internal static SoundFeature? Clicks(EnvelopeSeries envelope, double start, double end)
    {
        var half = (int)(envelope.Rate / 2);
        var first = Math.Max(half, (int)((start - envelope.StartTime) * envelope.Rate));
        var last = Math.Min(envelope.Count - half, (int)((end - envelope.StartTime) * envelope.Rate));
        if (half < 20 || last - first < 4 * half) return null;
        var times = new List<double>();
        var values = new List<double>();
        var window = new float[2 * half];
        for (var i = first; i < last; i += half)
        {
            Array.Copy(envelope.HighBand, i - half, window, 0, window.Length);
            Array.Sort(window); // NaN first
            var finite = window.AsSpan(window.AsSpan().LastIndexOf(float.NaN) + 1);
            times.Add(envelope.StartTime + i / envelope.Rate);
            var middle = finite.Length < half ? 0 : finite[finite.Length / 2];
            values.Add(middle <= 0 ? double.NaN : 20 * Math.Log10(finite[(int)(0.98 * (finite.Length - 1))] / middle));
        }
        return new SoundFeature("clicks", new LocalizedText("analysis.feature.clicks"), [.. times], [.. values]);
    }

    public static IReadOnlyList<SoundFeature> Build(SessionData session, IReadOnlyList<ToneCandidate> tones, double start, double end)
    {
        if (session.Features is not { Count: > 0 } f) return [];
        var from = Math.Max(0, Array.FindIndex(f.Time, t => t >= start));
        var to = f.Count;
        while (to > from && f.Time[to - 1] > end) to--;
        var n = to - from;
        if (n <= 0) return [];
        var times = new double[n];
        for (var i = 0; i < n; i++) times[i] = f.Time[from + i];

        var result = new List<SoundFeature> { new("level", new LocalizedText("analysis.feature.level"), times, NoiseLevel()) };
        if (session.Envelope is { Count: > 0 } envelope && Clicks(envelope, start, end) is { } clicks) result.Add(clicks);
        AddBand("analysis.feature.low", 20, 250);
        AddBand("analysis.feature.high", 4000, f.Config.NyquistHz);
        foreach (var tone in tones)
            result.Add(new SoundFeature(tone.FeatureId, new LocalizedText("analysis.feature.tone", FrequencyBand.FormatHz(tone.Hz)), times, ToneLevel(tone), tone));
        return result;

        double[] Column(Func<int, double> value)
        {
            var values = new double[n];
            for (var i = 0; i < n; i++) values[i] = value(from + i);
            return values;
        }

        // What the ear hears of the noise: A-weighted, and without the bands of the clear tones, which are features of their
        // own. Otherwise a loud whine would make "the noise" follow the graphics card and point to its fan.
        double[] NoiseLevel()
        {
            var bands = f.Config.Bands;
            var weights = bands.Select(b => Math.Pow(10, ToneCandidate.AWeighting(b.CenterHz) / 10)).ToArray();
            // Whine brings a skirt of hiss with it that reaches into the neighbouring bands.
            var used = Enumerable.Range(0, bands.Count).Where(b => !tones.Any(t => !t.IsFaint && t.Track.MinHz < bands[b].HighHz * Skirt(t) && t.Track.MaxHz >= bands[b].LowHz / Skirt(t))).ToArray();
            static double Skirt(ToneCandidate t) => t.Hz >= 1000 ? 1.27 : 1;
            if (used.Length < 8) used = [.. Enumerable.Range(0, bands.Count)];
            return Column(i =>
            {
                var power = 1e-16;
                foreach (var b in used)
                    if (float.IsFinite(f.BandDb[b][i])) power += weights[b] * Math.Pow(10, f.BandDb[b][i] / 10);
                return 10 * Math.Log10(power);
            });
        }

        void AddBand(string key, double low, double high)
        {
            var bands = Enumerable.Range(0, f.Config.Bands.Count).Where(b => f.Config.Bands[b].CenterHz >= low && f.Config.Bands[b].CenterHz < high).ToArray();
            if (bands.Length == 0) return;
            result.Add(new SoundFeature($"band:{low:0}-{high:0}", new LocalizedText(key), times, Column(i =>
            {
                var power = 0.0;
                foreach (var b in bands) power += Math.Pow(10, f.BandDb[b][i] / 10);
                return 10 * Math.Log10(power);
            })));
        }

        // For a tone at a fixed frequency the spectrogram gives a level at every moment, also while the tone is too weak to
        // be detected; that is what before/after comparisons need. A moving tone is followed along its track.
        double[] ToneLevel(ToneCandidate tone)
        {
            var track = tone.Track;
            if (track.MaxHz / Math.Max(1, track.MinHz) < 1.03 && session.Spectrogram is { } s && s.Columns >= to)
            {
                var low = Math.Clamp((int)Math.Round(s.HzToRow(track.MedianHz * 0.98)), 0, s.Bins - 1);
                var high = Math.Clamp((int)Math.Round(s.HzToRow(track.MedianHz * 1.02)), 0, s.Bins - 1);
                return Column(i =>
                {
                    byte best = 0;
                    for (var r = low; r <= high; r++) best = Math.Max(best, s.Data[i * s.Bins + r]);
                    return s.ByteToDb(best);
                });
            }
            var values = new double[n];
            Array.Fill(values, double.NaN);
            if (tone.Detail is not { } d) return values;
            var k = 0;
            for (var i = 0; i < n && k < d.Times.Length; i++)
            {
                while (k < d.Times.Length && d.Times[k] < times[i] - 1e-6) k++;
                if (k < d.Times.Length && Math.Abs(d.Times[k] - times[i]) < 1e-6) values[i] = d.LevelDb[k];
            }
            return values;
        }
    }
}
