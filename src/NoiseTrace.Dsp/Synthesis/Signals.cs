using NoiseTrace.Core;

namespace NoiseTrace.Dsp.Synthesis;

/// <summary>One sinusoid of a mixture.</summary>
/// <param name="Hz">Frequency.</param>
/// <param name="LevelDb">Level in dBFS (full-scale sine = 0).</param>
/// <param name="PhaseRadians">Phase at sample 0.</param>
public readonly record struct ToneSpec(double Hz, double LevelDb, double PhaseRadians = 0);

/// <summary>
/// Deterministic test signals. Everything is mono, full scale = ±1; levels are dBFS with the AES17 convention
/// (a full-scale sine has 0 dBFS RMS), so a tone and a noise of equal level have equal power. The same arguments always
/// give the same samples. These signals are synthetic: whoever feeds them into the application must label the stream
/// <see cref="DataOrigin.Simulated"/>.
/// </summary>
public static class Signals
{
    /// <summary>Number of samples in a duration.</summary>
    public static int Samples(int sampleRate, double seconds) => checked((int)Math.Round(sampleRate * seconds));

    /// <summary>A steady sine.</summary>
    public static float[] Sine(int sampleRate, double seconds, double hz, double levelDb, double phaseRadians = 0) =>
        MultiTone(sampleRate, seconds, new ToneSpec(hz, levelDb, phaseRadians));

    /// <summary>A sum of steady sines.</summary>
    public static float[] MultiTone(int sampleRate, double seconds, params ReadOnlySpan<ToneSpec> tones)
    {
        var sum = new double[Samples(sampleRate, seconds)];
        foreach (var tone in tones)
        {
            var amplitude = Db.ToAmplitude(tone.LevelDb);
            var step = tone.Hz / sampleRate;
            for (var i = 0; i < sum.Length; i++)
            {
                // Reduce to one turn before multiplying by 2 pi: long signals keep their frequency accuracy.
                var turns = step * i;
                sum[i] += amplitude * Math.Sin(2 * Math.PI * (turns - Math.Floor(turns)) + tone.PhaseRadians);
            }
        }

        return ToSingle(sum);
    }

    /// <summary>A harmonic comb: harmonics h = 1..count of a fundamental with amplitudes 1 / h^rollOff.</summary>
    /// <param name="sampleRate">Sample rate.</param>
    /// <param name="seconds">Duration.</param>
    /// <param name="fundamentalHz">Fundamental frequency.</param>
    /// <param name="harmonics">Highest harmonic number; those at or above Nyquist are left out.</param>
    /// <param name="fundamentalDb">Level of the fundamental.</param>
    /// <param name="rollOff">Amplitude exponent: 0 = all equal, 1 = 6 dB per octave.</param>
    /// <param name="oddOnly">Leave out even harmonics.</param>
    /// <param name="seed">Seeds the phases, which keeps the crest factor moderate.</param>
    public static float[] HarmonicComb(int sampleRate, double seconds, double fundamentalHz, int harmonics,
        double fundamentalDb, double rollOff = 1, bool oddOnly = false, long seed = 1)
    {
        var random = new NoiseRandom(seed);
        var tones = new List<ToneSpec>();
        for (var h = 1; h <= harmonics; h++)
        {
            var phase = 2 * Math.PI * random.NextUniform();
            if ((oddOnly && h % 2 == 0) || h * fundamentalHz >= sampleRate / 2.0) continue;
            tones.Add(new ToneSpec(h * fundamentalHz, fundamentalDb - 20 * rollOff * Math.Log10(h), phase));
        }

        return MultiTone(sampleRate, seconds, tones.ToArray());
    }

    /// <summary>White Gaussian noise with the given total level.</summary>
    public static float[] WhiteNoise(int sampleRate, double seconds, double levelDb, long seed)
    {
        var random = new NoiseRandom(seed);
        var sigma = Db.ToAmplitude(levelDb) / Math.Sqrt(2);
        var result = new float[Samples(sampleRate, seconds)];
        for (var i = 0; i < result.Length; i++) result[i] = (float)(sigma * random.NextGaussian());
        return result;
    }

    /// <summary>Pink noise (equal power per octave) between 10 Hz and Nyquist with the given total level.</summary>
    public static float[] PinkNoise(int sampleRate, double seconds, double levelDb, long seed) =>
        ShapedNoise(sampleRate, seconds, levelDb, seed, hz => hz < 10 ? 0 : 1 / hz);

    /// <summary>
    /// Stationary Gaussian noise with an arbitrary spectrum.
    /// </summary>
    /// <param name="sampleRate">Sample rate.</param>
    /// <param name="seconds">Duration.</param>
    /// <param name="levelDb">Expected total level.</param>
    /// <param name="seed">Random seed.</param>
    /// <param name="powerDensity">Relative power per hertz at a frequency (0 to Nyquist); the scale does not matter.</param>
    public static float[] ShapedNoise(int sampleRate, double seconds, double levelDb, long seed,
        Func<double, double> powerDensity)
    {
        ArgumentNullException.ThrowIfNull(powerDensity);

        // Independent random-phase blocks with the exact spectrum, cross-faded with sin / cos (constant total power).
        const int size = 1 << 16;
        const int half = size / 2;
        var random = new NoiseRandom(seed);
        var fft = new Fft(size);
        var gain = new double[fft.BinCount];
        double total = 0;
        for (var k = 1; k < half; k++)
        {
            var density = powerDensity(k * (double)sampleRate / size);
            if (!(density >= 0) || double.IsInfinity(density))
                throw new ArgumentException("The power density must be finite and not negative.", nameof(powerDensity));
            gain[k] = Math.Sqrt(density);
            total += density;
        }

        if (total <= 0) throw new ArgumentException("The power density is zero everywhere.", nameof(powerDensity));

        // Mean square of the block is sum over bins of 2 |X|^2 / N^2 with |X|^2 = 2 (g s)^2 on average.
        var meanSquare = Db.ToPower(levelDb) / 2;
        var scale = size * Math.Sqrt(meanSquare / (4 * total));
        var re = new float[fft.BinCount];
        var im = new float[fft.BinCount];
        var block = new float[size];
        var result = new float[Samples(sampleRate, seconds)];
        for (var start = -half; start < result.Length; start += half)
        {
            for (var k = 1; k < half; k++)
            {
                re[k] = (float)(gain[k] * scale * random.NextGaussian());
                im[k] = (float)(gain[k] * scale * random.NextGaussian());
            }

            fft.Inverse(re, im, block);
            var from = Math.Max(0, -start);
            var to = Math.Min(size, result.Length - start);
            for (var i = from; i < to; i++)
                result[start + i] += (float)(block[i] * Math.Sin(Math.PI * (i + 0.5) / size));
        }

        return result;
    }

    /// <summary>A sweep whose frequency changes linearly with time.</summary>
    public static float[] LinearSweep(int sampleRate, double seconds, double startHz, double endHz, double levelDb) =>
        FromFrequency(sampleRate, seconds, levelDb, t => startHz + (endHz - startHz) * t / seconds);

    /// <summary>A sweep that passes through every octave in the same time.</summary>
    public static float[] LogSweep(int sampleRate, double seconds, double startHz, double endHz, double levelDb) =>
        FromFrequency(sampleRate, seconds, levelDb, t => startHz * Math.Pow(endHz / startHz, t / seconds));

    /// <summary>A tone with an arbitrary frequency trajectory (Hz as a function of seconds).</summary>
    public static float[] FromFrequency(int sampleRate, double seconds, double levelDb, Func<double, double> frequencyHz)
    {
        ArgumentNullException.ThrowIfNull(frequencyHz);
        var amplitude = Db.ToAmplitude(levelDb);
        var result = new float[Samples(sampleRate, seconds)];
        double turns = 0;
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = (float)(amplitude * Math.Sin(2 * Math.PI * turns));
            turns += frequencyHz((i + 0.5) / sampleRate) / sampleRate;
            turns -= Math.Floor(turns);
        }

        return result;
    }

    /// <summary>An amplitude-modulated tone; <paramref name="levelDb"/> is the level of the carrier.</summary>
    /// <param name="sampleRate">Sample rate.</param>
    /// <param name="seconds">Duration.</param>
    /// <param name="carrierHz">Carrier frequency.</param>
    /// <param name="modulationHz">Modulation frequency.</param>
    /// <param name="depth">Modulation depth, 0 to 1.</param>
    /// <param name="levelDb">Carrier level.</param>
    public static float[] AmTone(int sampleRate, double seconds, double carrierHz, double modulationHz, double depth,
        double levelDb)
    {
        var result = Sine(sampleRate, seconds, carrierHz, levelDb);
        for (var i = 0; i < result.Length; i++)
            result[i] *= (float)(1 + depth * Math.Sin(2 * Math.PI * modulationHz * i / sampleRate));
        return result;
    }

    /// <summary>A frequency-modulated tone with the given peak deviation.</summary>
    public static float[] FmTone(int sampleRate, double seconds, double carrierHz, double modulationHz,
        double deviationHz, double levelDb) =>
        FromFrequency(sampleRate, seconds, levelDb,
            t => carrierHz + deviationHz * Math.Sin(2 * Math.PI * modulationHz * t));

    /// <summary>
    /// Coil-whine-like noise: noise through a resonance, switched by a pulse train at the rate of the load
    /// (for example the frame rate).
    /// </summary>
    /// <param name="sampleRate">Sample rate.</param>
    /// <param name="seconds">Duration.</param>
    /// <param name="resonanceHz">Centre of the resonance.</param>
    /// <param name="q">Quality factor of the resonance.</param>
    /// <param name="gateHz">Repetition rate of the pulses.</param>
    /// <param name="duty">Fraction of each period during which the noise is on, 0 to 1.</param>
    /// <param name="levelDb">Level while the gate is open.</param>
    /// <param name="seed">Random seed.</param>
    public static float[] GatedResonance(int sampleRate, double seconds, double resonanceHz, double q, double gateHz,
        double duty, double levelDb, long seed)
    {
        var random = new NoiseRandom(seed);
        var filter = new BiquadFilter(BiquadCoefficients.BandPass(sampleRate, resonanceHz, q));
        var settle = sampleRate / 10;
        for (var i = 0; i < settle; i++) filter.Process(random.NextGaussian());

        // Power gain of the filter for white noise: mean of |H|^2 from 0 to Nyquist.
        const int points = 4096;
        double powerGain = 0;
        for (var k = 0; k < points; k++)
        {
            var h = filter.Magnitude(sampleRate, (k + 0.5) * sampleRate / 2 / points);
            powerGain += h * h / points;
        }

        var gain = Db.ToAmplitude(levelDb) / Math.Sqrt(2 * powerGain);
        var slew = 1 - Math.Exp(-1 / (0.0002 * sampleRate)); // 0.2 ms edges
        double gate = 0;
        var result = new float[Samples(sampleRate, seconds)];
        for (var i = 0; i < result.Length; i++)
        {
            var turns = gateHz * i / sampleRate;
            var open = turns - Math.Floor(turns) < duty;
            gate += slew * ((open ? 1 : 0) - gate);
            result[i] = (float)(gain * gate * filter.Process(random.NextGaussian()));
        }

        return result;
    }

    /// <summary>Short noise bursts with exponential decay, such as ticks and clicks, at the given times.</summary>
    /// <param name="sampleRate">Sample rate.</param>
    /// <param name="seconds">Duration.</param>
    /// <param name="timesSeconds">Start times of the bursts.</param>
    /// <param name="decaySeconds">Time in which the amplitude falls to 1/e.</param>
    /// <param name="peakDb">RMS level at the start of each burst.</param>
    /// <param name="seed">Random seed.</param>
    public static float[] Bursts(int sampleRate, double seconds, IReadOnlyList<double> timesSeconds,
        double decaySeconds, double peakDb, long seed)
    {
        ArgumentNullException.ThrowIfNull(timesSeconds);
        var random = new NoiseRandom(seed);
        var sigma = Db.ToAmplitude(peakDb) / Math.Sqrt(2);
        var result = new float[Samples(sampleRate, seconds)];
        var length = (int)(decaySeconds * sampleRate * 10);
        foreach (var time in timesSeconds)
        {
            var start = (int)Math.Round(time * sampleRate);
            for (var i = 0; i < length; i++)
            {
                var value = sigma * Math.Exp(-i / (decaySeconds * sampleRate)) * random.NextGaussian();
                if (start + i >= 0 && start + i < result.Length) result[start + i] += (float)value;
            }
        }

        return result;
    }

    /// <summary>Event times at a fixed rate, optionally with Gaussian jitter (a fraction of the period).</summary>
    public static double[] PeriodicTimes(double seconds, double rateHz, double firstSeconds = 0, double jitter = 0,
        long seed = 1)
    {
        var random = new NoiseRandom(seed);
        var times = new List<double>();
        for (var i = 0; ; i++)
        {
            var nominal = firstSeconds + i / rateHz;
            if (nominal >= seconds) return [.. times];
            times.Add(nominal + jitter / rateHz * random.NextGaussian());
        }
    }

    /// <summary>Event times of a Poisson process with the given mean rate.</summary>
    public static double[] PoissonTimes(double seconds, double meanRateHz, long seed)
    {
        var random = new NoiseRandom(seed);
        var times = new List<double>();
        for (var t = random.NextExponential() / meanRateHz; t < seconds; t += random.NextExponential() / meanRateHz)
            times.Add(t);
        return [.. times];
    }

    /// <summary>Adds signals sample by sample; the result has the length of the longest one.</summary>
    public static float[] Mix(params ReadOnlySpan<float[]> signals)
    {
        var length = 0;
        foreach (var s in signals) length = Math.Max(length, s.Length);
        var result = new float[length];
        foreach (var s in signals)
            for (var i = 0; i < s.Length; i++) result[i] += s[i];
        return result;
    }

    /// <summary>Applies a gain trajectory (dB as a function of seconds) to a copy of the signal.</summary>
    public static float[] WithGain(ReadOnlySpan<float> signal, int sampleRate, Func<double, double> gainDb)
    {
        ArgumentNullException.ThrowIfNull(gainDb);
        var result = new float[signal.Length];
        for (var i = 0; i < result.Length; i++)
            result[i] = (float)(signal[i] * Db.ToAmplitude(gainDb(i / (double)sampleRate)));
        return result;
    }

    private static float[] ToSingle(double[] values)
    {
        var result = new float[values.Length];
        for (var i = 0; i < result.Length; i++) result[i] = (float)values[i];
        return result;
    }
}
