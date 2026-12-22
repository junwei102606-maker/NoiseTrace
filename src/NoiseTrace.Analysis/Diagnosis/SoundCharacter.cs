using NoiseTrace.Analysis.Common;
using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>
/// Describes what a recording sounds like: tones, hum, air, clicks, or a changing scene. This needs no hardware readings
/// and says nothing about the origin. It is all that can be said about a file that was recorded elsewhere.
/// </summary>
internal static class SoundCharacter
{
    /// <summary>The numbers behind the description, for tests and tuning.</summary>
    /// <param name="LevelSpreadDb">10th to 90th percentile of the level of single seconds between 200 Hz and 8 kHz.</param>
    /// <param name="TonalShare">Share of steady tones in the power of that range, 0 to 1.</param>
    /// <param name="LevelDb">Median level of that range, dBFS.</param>
    /// <param name="FlickerDb">10th to 90th percentile of the change of the level within one second: speech and music about 8 dB and more, a fan below 2.</param>
    internal readonly record struct Measures(double LevelSpreadDb, double TonalShare, double LevelDb, double FlickerDb);

    /// <summary>Tone-to-noise ratio from which a tone shapes the impression, dB (ECMA-418-1: audible from about 0 dB).</summary>
    private const double ClearToneDb = 3;
    /// <summary>Seconds a tone must last; shorter ones are part of a changing sound.</summary>
    private const double ToneSeconds = 3;
    /// <summary>In a changing sound a tone counts from this length on, however long the recording is. No note and no vowel lasts that long.</summary>
    private const double LongToneSeconds = 15;
    /// <summary>Steady machines stay below 6 dB, even in a room.</summary>
    private const double VaryingSpreadDb = 7.5;
    /// <summary>Movement of the level within a second: fans stay below 2 dB, speech and music start at about 4.5.</summary>
    private const double VaryingFlickerDb = 4.5;
    private const double SteadySpreadDb = 6;
    /// <summary>A fan that starts and stops changes its level, but it does so evenly.</summary>
    private const double EvenFlickerDb = 2;
    private const double QuietDb = -75;
    private const double ClicksPerMinute = 4;
    /// <summary>Above this rate the clicks themselves move the level.</summary>
    private const double DenseClicksPerMinute = 40;

    public static SoundTraits Describe(DetectionResult detection, IReadOnlyList<ToneCandidate> tones, FeatureSeries? features, double seconds, out Measures measures)
    {
        measures = default;
        if (features is not { Count: > 0 } || seconds < 1) return SoundTraits.None;
        var traits = SoundTraits.None;
        measures = Measure(detection, features);
        var clicksPerMinute = detection.Bursts is { Assessed: true, IsolatedCount: >= 3 } bursts ? bursts.IsolatedCount * 60 / seconds : 0;
        var ticking = detection.Repetitions.PeriodicImpulses.Count > 0 || detection.Bursts.Rhythm is not null || detection.Repetitions.Shafts.Any(s => s.Ticks);
        // Clicks move the level within every second; that alone does not make it a changing sound. Voices and music also change from second to second.
        var varying = measures.LevelSpreadDb >= VaryingSpreadDb || measures.FlickerDb >= VaryingFlickerDb && clicksPerMinute < DenseClicksPerMinute && !ticking;
        var needed = Math.Min(ToneSeconds, 0.5 * seconds);
        var loudness = SoundFeatures.Loudness(features);

        foreach (var tone in tones)
        {
            // Notes of music and vowels are tones, too, but they do not last.
            var heardFor = tone.Track.Duration * tone.Track.Coverage;
            var lasting = heardFor >= (varying ? Math.Max(needed, Math.Min(LongToneSeconds, 0.3 * seconds)) : needed);
            // The buzz of electronics is a narrow band of noise rather than a pure tone. It stands out less in the spectrum and is heard all the same when it is
            // as loud as everything else together.
            var buzz = tone.Hz >= 1000 && tone.HeardDb >= loudness - 3 && tone.ClearProminenceDb >= -2.5 && heardFor >= Math.Min(LongToneSeconds, 0.3 * seconds);
            if (!(lasting && tone.ClearProminenceDb >= ClearToneDb || buzz)) continue;
            // The multiples of the hum are a low tone of their own: a transformer sings at 200, 300 and 400 Hz.
            if (detection.Mains.Evidence == MainsEvidence.Family && detection.Mains.Contains(tone.Track)) traits |= SoundTraits.Hum | (tone.Hz >= 90 ? SoundTraits.LowTone : 0);
            // Not proven to be hum, but it sounds the same.
            else if (IsNear(tone.Hz, 100) || IsNear(tone.Hz, 120)) traits |= tone.Detail?.Stability == ToneStability.Drifting ? SoundTraits.LowTone : SoundTraits.Hum | SoundTraits.LowTone;
            else if (tone.Hz >= 1000) traits |= SoundTraits.HighTone;
            else if (tone.Hz >= 90) traits |= SoundTraits.LowTone;
        }
        // The ear hardly weighs low tones, so they are easily missing among the loudest few although they are clear.
        if (detection.ToneTracks.Any(t => t.MedianHz is >= 90 and < 1000 && t.Duration * t.Coverage >= (varying ? Math.Max(needed, 0.3 * seconds) : needed)
            && new ToneCandidate(t, detection.DetailOf(t.Id), null) is var low && low.ClearProminenceDb >= ClearToneDb && low.HeardDb > loudness - 30)) traits |= SoundTraits.LowTone;

        if (Hums(detection, loudness, varying ? Math.Max(needed, 0.3 * seconds) : needed)) traits |= SoundTraits.Hum;
        if (ticking) traits |= SoundTraits.RegularClicks;
        // Either single clicks that can be counted, or a clicking so dense that it cannot.
        var dense = detection.Crackle is { Share: >= 0.6, PerSecond: >= 2, Irregularity: >= 0.7, HeightDb: >= CrackleDetector.PeakDb } && !traits.HasFlag(SoundTraits.RegularClicks);
        if (clicksPerMinute >= ClicksPerMinute || dense) traits |= SoundTraits.IrregularClicks;
        if (varying) traits |= SoundTraits.Varying;
        // Below loud clicks the rest is the noise of the room and of the recorder.
        var covered = ticking && measures.FlickerDb >= VaryingFlickerDb;
        if ((!varying && !covered && measures.LevelSpreadDb <= SteadySpreadDb || measures.FlickerDb <= EvenFlickerDb) && measures.TonalShare < 0.5 && measures.LevelDb > QuietDb) traits |= SoundTraits.Airflow;
        return traits;
    }

    private const double HumMatch = 0.025;
    private static bool IsNear(double hz, double nominal) => Math.Abs(hz / nominal - 1) < 0.015;

    /// <summary>
    /// The deep steady hum of transformers and motors: near 50 or 60 Hz, or several multiples that are off by the same small share.
    /// Motors turn a little slower than the grid, and the clocks of recorders are off by up to about two percent. For the
    /// description only; for a source the frequency has to be exact. The ear hardly weighs these tones, so all of them are looked
    /// at, not only the loudest few.
    /// </summary>
    private static bool Hums(DetectionResult detection, double loudness, double needed)
    {
        var steady = detection.ToneTracks.Where(t => t.MedianHz < 420 && t.Duration * t.Coverage >= needed)
            .Select(t => new ToneCandidate(t, detection.DetailOf(t.Id), null)).Where(t => t.Detail?.Stability != ToneStability.Drifting).ToList();
        var clear = steady.Where(t => t.ClearProminenceDb >= ClearToneDb && t.HeardDb > loudness - 30).ToList();
        if (clear.Exists(t => t.Detail?.Stability is ToneStability.Locked or ToneStability.Stable && t.ClearProminenceDb >= 5 && (t.Hz is > 48 and < 51 || t.Hz is > 57.5 and < 61.5))) return true;
        foreach (var grid in (double[])[50, 60])
        {
            double Offset(ToneCandidate t) => t.Hz / (grid * Math.Max(1, Math.Round(t.Hz / grid))) - 1;
            foreach (var t in clear.Where(t => Math.Round(t.Hz / grid) <= 4 && Math.Abs(Offset(t)) < HumMatch))
                if (steady.Exists(o => Math.Round(o.Hz / grid) != Math.Round(t.Hz / grid) && Math.Abs(Offset(o)) < HumMatch && Math.Abs(Offset(o) - Offset(t)) < 0.003)) return true;
        }
        return false;
    }

    /// <summary>The level moves within a second the way it does with speech and music.</summary>
    public static bool IsSpeechLike(Measures m) => m.FlickerDb >= VaryingFlickerDb;

    /// <summary>Whether the sound moves in a way that a PC at work does not: a level that goes up and down for no measured reason, or many knocks.</summary>
    public static bool IsRestless(DetectionResult detection, Measures m, double seconds) =>
        m.FlickerDb >= 3 || m.LevelSpreadDb >= 6 || detection.Bursts is { Assessed: true, IsolatedCount: >= 5 } b && b.IsolatedCount * 60 >= 6 * seconds;

    private static Measures Measure(DetectionResult detection, FeatureSeries features)
    {
        var bands = Enumerable.Range(0, features.Config.Bands.Count).Where(b => features.Config.Bands[b].LowHz >= 170 && features.Config.Bands[b].HighHz <= 9000).ToArray();
        var level = new double[features.Count];
        var tonal = new double[features.Count];
        var steady = detection.ToneTracks.Where(t => t.Duration >= 2).ToArray();
        for (var i = 0; i < level.Length; i++)
        {
            foreach (var b in bands) level[i] += Math.Pow(10, features.BandDb[b][i] / 10);
            foreach (var t in features.Tones[i])
                if (t.FrequencyHz is > 170 and < 9000 && steady.Any(s => features.Time[i] >= s.StartTime && features.Time[i] <= s.EndTime && t.FrequencyHz >= 0.99 * s.MinHz && t.FrequencyHz <= 1.01 * s.MaxHz))
                    tonal[i] += Math.Pow(10, t.LevelDb / 10);
        }
        var perSecond = Math.Max(1, (int)Math.Round(features.Config.FrameRate));
        var seconds = level.Chunk(perSecond).Where(c => c.Length >= Math.Min(perSecond, 3)).Select(c => 10 * Math.Log10(Math.Max(1e-16, RobustStats.Median(c)))).Order().ToArray();
        if (seconds.Length == 0) return default;
        var flicker = new List<double>();
        for (var i = 0; i + perSecond <= level.Length; i += perSecond)
        {
            var middle = 10 * Math.Log10(Math.Max(1e-16, RobustStats.Median(level.AsSpan(i, perSecond))));
            for (var k = i; k < i + perSecond; k++) flicker.Add(10 * Math.Log10(Math.Max(1e-16, level[k])) - middle);
        }
        double[] flickers = [.. flicker.Order()];
        var sumLevel = RobustStats.Median(level);
        return new Measures(RobustStats.PercentileSorted(seconds, 0.9) - RobustStats.PercentileSorted(seconds, 0.1), sumLevel > 0 ? Math.Clamp(RobustStats.Median(tonal) / sumLevel, 0, 1) : 0, RobustStats.PercentileSorted(seconds, 0.5),
            flickers.Length == 0 ? 0 : RobustStats.PercentileSorted(flickers, 0.9) - RobustStats.PercentileSorted(flickers, 0.1));
    }
}
