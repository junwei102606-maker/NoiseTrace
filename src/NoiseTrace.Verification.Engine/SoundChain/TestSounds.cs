using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Verification.Engine.SoundChain;

/// <summary>
/// A test sound that can be calculated at any sample rate: for the loudspeakers at theirs, and once more at the rate of the microphone to look for
/// it in the recording. The level is that of the highest peak.
/// </summary>
/// <param name="Seconds">Length.</param>
/// <param name="Render">Samples at a rate, peak 1. Leaves out what that rate cannot carry.</param>
internal sealed record TestSound(double Seconds, Func<int, float[]> Render)
{
    public float[] At(int sampleRate, double peakDb)
    {
        if (!(peakDb <= ISpeakerOutput.MaxLevelDb)) throw new ArgumentOutOfRangeException(nameof(peakDb), peakDb, "Louder than a test sound may be.");
        var samples = Render(sampleRate);
        var gain = (float)Db.ToAmplitude(peakDb);
        for (var i = 0; i < samples.Length; i++) samples[i] *= gain;
        return samples;
    }
}

/// <summary>
/// The sounds of the check. None starts or ends suddenly, none has anything above 16 kHz, and the high ones are softer than the others. Each
/// begins with the same short chirp, by which it is found again in the recording however long it was on its way.
/// </summary>
internal static class TestSounds
{
    public const double HighestHz = 15500;
    public const double ChirpSeconds = 0.05;
    /// <summary>From the start of a sound to the start of what comes after its chirp.</summary>
    public const double BodyStart = 0.35;
    private const double ChirpLow = 700, ChirpHigh = 7000;

    /// <summary>Known frequencies one after the other. None is a multiple of the mains frequency or of another one, and all distances differ.</summary>
    public static readonly double[] ToneHz = [431, 997, 2503, 4999, 8009];
    public const double ToneSeconds = 0.8, ToneGap = 0.15;

    /// <summary>Three tones together, for everything that is held for a while. No overtone of one falls on another.</summary>
    public static readonly double[] ChordHz = [523, 1117, 2371];

    /// <summary>Twelve tones together.</summary>
    public static readonly double[] MultiHz = [.. Enumerable.Range(0, 12).Select(i => Math.Round(233 * Math.Pow(11000.0 / 233, i / 11.0)) + 0.5)];
    public const double MultiSeconds = 1.7;

    public const double SweepLow = 80, SweepSeconds = 7, HoldSeconds = 2, SweepGap = 0.25;
    public const double NoiseSeconds = 4, NoiseLow = 100, NoiseHigh = 12000;

    /// <summary>Starts of the chirps of the delay measurement. Uneven, so that one cannot be mistaken for its neighbour.</summary>
    public static readonly double[] ChirpTimes = [0, 0.35, 0.76, 1.13, 1.56, 1.95, 2.40];

    public const double StepDb = 12, LowSeconds = 2, HighSeconds = 2.6;
    public static readonly double[] LoudnessSteps = [-12, -6, 0];
    public const double LoudnessSeconds = 0.6;

    public static TestSound Preview { get; } = new(1.2, rate => Chord(rate, 1.2, _ => 1));
    public static TestSound Hearing { get; } = After(1.0, rate => Chord(rate, 1.0, _ => 1));
    public static TestSound Tones { get; } = After(ToneHz.Length * (ToneSeconds + ToneGap), rate =>
    {
        var result = new float[Count(rate, ToneHz.Length * (ToneSeconds + ToneGap))];
        for (var n = 0; n < ToneHz.Length; n++) AddTone(result, rate, ToneHz[n], n * (ToneSeconds + ToneGap), ToneSeconds, Softness(ToneHz[n]));
        return result;
    });
    public static TestSound Multi { get; } = After(MultiSeconds, rate =>
    {
        var result = new float[Count(rate, MultiSeconds)];
        // These phases keep the sum flat: more of every tone fits under the same peak.
        for (var n = 0; n < MultiHz.Length; n++) AddTone(result, rate, MultiHz[n], 0, MultiSeconds, 1, Math.PI * n * n / MultiHz.Length);
        return result;
    });
    public static TestSound Chirps { get; } = new(ChirpTimes[^1] + ChirpSeconds + 0.05, rate =>
    {
        var result = new float[Count(rate, ChirpTimes[^1] + ChirpSeconds + 0.05)];
        foreach (var time in ChirpTimes) Chirp(rate).CopyTo(result, Count(rate, time));
        return result;
    });
    /// <summary>A soft sweep through all frequencies, then three tones that are held, to see whether steady sound is taken away.</summary>
    public static TestSound Sweep { get; } = After(SweepSeconds + SweepGap + HoldSeconds, rate =>
    {
        var result = new float[Count(rate, SweepSeconds + SweepGap + HoldSeconds)];
        double turns = 0;
        for (var i = 0; i < Count(rate, SweepSeconds); i++)
        {
            var t = i / (double)rate;
            var hz = SweepHz(t);
            if (hz < 0.45 * rate) result[i] = (float)(Edge(t, SweepSeconds, 0.05) * Softness(hz) * Math.Sin(2 * Math.PI * turns));
            turns += hz / rate;
            turns -= Math.Floor(turns);
        }
        Normalised(Chord(rate, HoldSeconds, _ => 1)).CopyTo(result, Count(rate, SweepSeconds + SweepGap));
        return result;
    });
    public static TestSound Noise { get; } = After(NoiseSeconds, rate =>
    {
        var result = Signals.ShapedNoise(rate, NoiseSeconds, -20, 20250, hz => hz is >= NoiseLow and <= NoiseHigh ? 1 / hz : 0);
        for (var i = 0; i < result.Length; i++) result[i] *= (float)Edge(i / (double)rate, NoiseSeconds, 0.1);
        return result;
    });
    public static TestSound Step { get; } = After(2 * LowSeconds + HighSeconds, rate => Chord(rate, 2 * LowSeconds + HighSeconds, t =>
        Db.ToAmplitude(-StepDb * (1 - Smooth((t - LowSeconds) / 0.03) + Smooth((t - LowSeconds - HighSeconds) / 0.03)))));
    public static TestSound Loudness { get; } = After(LoudnessSteps.Length * LoudnessSeconds, rate => Chord(rate, LoudnessSteps.Length * LoudnessSeconds, t =>
        Db.ToAmplitude(LoudnessSteps[0] + (LoudnessSteps[1] - LoudnessSteps[0]) * Smooth((t - LoudnessSeconds) / 0.03) + (LoudnessSteps[2] - LoudnessSteps[1]) * Smooth((t - 2 * LoudnessSeconds) / 0.03))));

    public static IReadOnlyList<TestSound> All => [Preview, Hearing, Tones, Multi, Chirps, Sweep, Noise, Step, Loudness];

    public static double SweepHz(double t) => SweepLow * Math.Pow(HighestHz / SweepLow, t / SweepSeconds);
    public static double SweepTime(double hz) => SweepSeconds * Math.Log(hz / SweepLow) / Math.Log(HighestHz / SweepLow);

    /// <summary>High tones are unpleasant sooner, so they are played at half the amplitude.</summary>
    public static double Softness(double hz) => 1 - 0.5 * Smooth((Math.Log2(hz) - Math.Log2(3000)) / 1.2);

    /// <summary>The chirp all sounds begin with: 0.7 to 7 kHz in a twentieth of a second.</summary>
    public static float[] Chirp(int rate)
    {
        var result = new float[Count(rate, ChirpSeconds)];
        for (var i = 0; i < result.Length; i++)
        {
            var t = i / (double)rate;
            var hz = ChirpLow + (ChirpHigh - ChirpLow) * t / ChirpSeconds;
            if (hz >= 0.45 * rate) break;
            result[i] = (float)((0.5 - 0.5 * Math.Cos(2 * Math.PI * t / ChirpSeconds)) * Math.Sin(2 * Math.PI * (ChirpLow + (ChirpHigh - ChirpLow) * t / (2 * ChirpSeconds)) * t));
        }
        return result;
    }

    public static int Count(int rate, double seconds) => (int)Math.Round(rate * seconds);

    /// <summary>Puts the chirp in front.</summary>
    private static TestSound After(double seconds, Func<int, float[]> body) => new(BodyStart + seconds, rate =>
    {
        var result = new float[Count(rate, BodyStart + seconds)];
        Chirp(rate).CopyTo(result, 0);
        var rest = Normalised(body(rate));
        rest.AsSpan(0, Math.Min(rest.Length, result.Length - Count(rate, BodyStart))).CopyTo(result.AsSpan(Count(rate, BodyStart)));
        return result;
    });

    private static float[] Chord(int rate, double seconds, Func<double, double> gain)
    {
        var result = new float[Count(rate, seconds)];
        foreach (var hz in ChordHz) AddTone(result, rate, hz, 0, seconds, 1);
        for (var i = 0; i < result.Length; i++) result[i] *= (float)gain(i / (double)rate);
        return Normalised(result);
    }

    private static void AddTone(float[] target, int rate, double hz, double start, double seconds, double amplitude, double phase = 0)
    {
        if (hz >= 0.45 * rate) return;
        var first = Count(rate, start);
        for (var i = 0; i < Count(rate, seconds) && first + i < target.Length; i++)
        {
            var turns = hz * i / rate;
            target[first + i] += (float)(amplitude * Edge(i / (double)rate, seconds, 0.04) * Math.Sin(2 * Math.PI * (turns - Math.Floor(turns)) + phase));
        }
    }

    private static float[] Normalised(float[] samples)
    {
        var peak = 0f;
        foreach (var x in samples) peak = MathF.Max(peak, MathF.Abs(x));
        if (peak > 0)
            for (var i = 0; i < samples.Length; i++) samples[i] /= peak;
        return samples;
    }

    /// <summary>Soft start and end.</summary>
    private static double Edge(double t, double seconds, double length) => Smooth(t / length) * Smooth((seconds - t) / length);

    /// <summary>From 0 to 1 without a corner.</summary>
    private static double Smooth(double x) => x <= 0 ? 0 : x >= 1 ? 1 : 0.5 - 0.5 * Math.Cos(Math.PI * x);
}
