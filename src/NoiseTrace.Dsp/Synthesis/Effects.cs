using NoiseTrace.Core;

namespace NoiseTrace.Dsp.Synthesis;

/// <summary>Settings of <see cref="Effects.Compress"/>.</summary>
public sealed record CompressorSettings
{
    /// <summary>Level above which the gain is reduced.</summary>
    public double ThresholdDb { get; init; } = -50;
    /// <summary>Input change in dB per dB of output change above the threshold.</summary>
    public double Ratio { get; init; } = 4;
    /// <summary>Time constant of falling gain.</summary>
    public double AttackSeconds { get; init; } = 0.05;
    /// <summary>Time constant of rising gain.</summary>
    public double ReleaseSeconds { get; init; } = 1;
    /// <summary>Constant gain added afterwards.</summary>
    public double MakeUpDb { get; init; }
}

/// <summary>Settings of <see cref="Effects.SpectralGate"/>.</summary>
public sealed record SpectralGateSettings
{
    /// <summary>A bin passes only while it exceeds the noise estimate by this much.</summary>
    public double ThresholdDb { get; init; } = 5;
    /// <summary>Attenuation of bins that do not pass.</summary>
    public double ReductionDb { get; init; } = 30;
    /// <summary>Time constant with which the noise estimate follows the signal.</summary>
    public double AdaptSeconds { get; init; } = 1;
}

/// <summary>
/// Emulations of what capture chains do to a signal, for testing the input checks: clipping, automatic gain control,
/// noise suppression, narrow-band codecs. All return new arrays of the input length and add no delay.
/// </summary>
public static class Effects
{
    /// <summary>Limits samples to a level (peak, dBFS).</summary>
    public static float[] HardClip(ReadOnlySpan<float> signal, double levelDb = 0)
    {
        var limit = (float)Db.ToAmplitude(levelDb);
        var result = new float[signal.Length];
        for (var i = 0; i < result.Length; i++) result[i] = Math.Clamp(signal[i], -limit, limit);
        return result;
    }

    /// <summary>A feed-forward compressor; with a low threshold it behaves like a simple automatic gain control.</summary>
    public static float[] Compress(ReadOnlySpan<float> signal, int sampleRate, CompressorSettings? settings = null)
    {
        settings ??= new CompressorSettings();
        var detector = 1 - Math.Exp(-1 / (0.005 * sampleRate));
        var attack = 1 - Math.Exp(-1 / (settings.AttackSeconds * sampleRate));
        var release = 1 - Math.Exp(-1 / (settings.ReleaseSeconds * sampleRate));
        var slope = 1 - 1 / settings.Ratio;
        double power = 0, gainDb = 0;
        var primed = false;
        var result = new float[signal.Length];
        for (var i = 0; i < result.Length; i++)
        {
            power += detector * ((double)signal[i] * signal[i] - power);
            var level = 10 * Math.Log10(2 * power + 1e-16);
            var target = -slope * Math.Max(0, level - settings.ThresholdDb);
            if (!primed && i >= 0.02 * sampleRate)
            {
                primed = true; // start settled instead of with an artificial fade
                gainDb = target;
            }

            gainDb += (target < gainDb ? attack : release) * (target - gainDb);
            result[i] = (float)(signal[i] * Db.ToAmplitude(gainDb + settings.MakeUpDb));
        }

        return result;
    }

    /// <summary>A crude noise suppressor: every time-frequency cell near the running noise estimate is attenuated.</summary>
    public static float[] SpectralGate(ReadOnlySpan<float> signal, int sampleRate, SpectralGateSettings? settings = null)
    {
        settings ??= new SpectralGateSettings();
        var size = 256;
        while (size < sampleRate * 0.018) size <<= 1; // 1024 at 48 kHz
        var hop = size / 2;
        var fft = new Fft(size);
        var re = new float[fft.BinCount];
        var im = new float[fft.BinCount];
        var block = new float[size];
        var window = new double[size];
        for (var i = 0; i < size; i++) window[i] = Math.Sin(Math.PI * (i + 0.5) / size); // squares add up to one
        var noise = new double[fft.BinCount];
        var adapt = 1 - Math.Exp(-hop / (settings.AdaptSeconds * sampleRate));
        var threshold = Db.ToPower(settings.ThresholdDb);
        var reduction = (float)Db.ToAmplitude(-settings.ReductionDb);
        var result = new float[signal.Length];
        for (var start = -hop; start < signal.Length; start += hop)
        {
            for (var i = 0; i < size; i++)
                block[i] = start + i >= 0 && start + i < signal.Length ? (float)(signal[start + i] * window[i]) : 0;
            fft.Forward(block, re, im);
            for (var k = 0; k < re.Length; k++)
            {
                var power = (double)re[k] * re[k] + (double)im[k] * im[k];
                var pass = power > threshold * noise[k];
                noise[k] += adapt * (power - noise[k]);
                if (pass) continue;
                re[k] *= reduction;
                im[k] *= reduction;
            }

            fft.Inverse(re, im, block);
            for (var i = Math.Max(0, -start); i < size && start + i < result.Length; i++)
                result[start + i] += (float)(block[i] * window[i]);
        }

        return result;
    }

    /// <summary>
    /// Linear-phase low-pass with more than 90 dB rejection and a transition of about 0.6 % of the sample rate centred
    /// on the cut-off, like the band limit of a resampler or speech codec.
    /// </summary>
    public static float[] BrickWallLowPass(ReadOnlySpan<float> signal, int sampleRate, double cutoffHz)
    {
        if (!(cutoffHz > 0 && cutoffHz < sampleRate / 2.0)) throw new ArgumentOutOfRangeException(nameof(cutoffHz));

        // Windowed sinc (4-term Blackman-Harris), applied by overlap-save convolution.
        const int half = 512;
        const int taps = 2 * half + 1;
        const int size = 8192;
        const int step = size - taps + 1;
        var normalised = 2 * cutoffHz / sampleRate;
        var impulse = new float[size];
        for (var i = 0; i < taps; i++)
        {
            var t = i - half;
            var sinc = t == 0 ? 1 : Math.Sin(Math.PI * normalised * t) / (Math.PI * normalised * t);
            var x = 2 * Math.PI * (i + 1) / (taps + 1);
            var window = 0.35875 - 0.48829 * Math.Cos(x) + 0.14128 * Math.Cos(2 * x) - 0.01168 * Math.Cos(3 * x);
            impulse[i] = (float)(normalised * sinc * window);
        }

        var fft = new Fft(size);
        float[] hr = new float[fft.BinCount], hi = new float[fft.BinCount];
        float[] xr = new float[fft.BinCount], xi = new float[fft.BinCount];
        fft.Forward(impulse, hr, hi);
        var block = new float[size];
        var result = new float[signal.Length];
        for (var output = 0; output < result.Length; output += step)
        {
            var first = output + half - (taps - 1); // input sample at block[0]
            for (var i = 0; i < size; i++)
                block[i] = first + i >= 0 && first + i < signal.Length ? signal[first + i] : 0;
            fft.Forward(block, xr, xi);
            for (var k = 0; k < xr.Length; k++)
            {
                var re = xr[k] * hr[k] - xi[k] * hi[k];
                xi[k] = xr[k] * hi[k] + xi[k] * hr[k];
                xr[k] = re;
            }

            fft.Inverse(xr, xi, block);
            block.AsSpan(taps - 1, Math.Min(step, result.Length - output)).CopyTo(result.AsSpan(output));
        }

        return result;
    }
}
