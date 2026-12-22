using Concentus.Enums;
using Concentus.Structs;

namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>A microphone with everything that happens to the sound before a program gets it.</summary>
internal sealed record Microphone(string Name)
{
    public int SampleRate { get; init; } = 48000;
    /// <summary>Lower and upper end of the transmitted range.</summary>
    public double FromHz { get; init; } = 45;
    public double ToHz { get; init; } = 19000;
    /// <summary>Rise of the response in the presence range.</summary>
    public double PresenceDb { get; init; } = 2;
    public double PresenceHz { get; init; } = 5200;
    /// <summary>Own noise as a sound level in dB(A).</summary>
    public double NoiseDba { get; init; } = 24;
    /// <summary>Sound pressure level that drives the converter to its limit.</summary>
    public double FullScaleSpl { get; init; } = 98;
    /// <summary>Hum picked up on the cable, dB SPL that the 1st, 2nd, 3rd ... multiple of the mains frequency correspond to.</summary>
    public double[] CableHum { get; init; } = [];
    /// <summary>Automatic gain: the level it aims at in dBFS. NaN = off.</summary>
    public double AutoGainDb { get; init; } = double.NaN;
    /// <summary>Greatest gain of the automatic.</summary>
    public double MaxGainDb { get; init; } = 24;
    /// <summary>Noise suppression: how much it takes away from steady sound. 0 = off.</summary>
    public double SuppressDb { get; init; }
    /// <summary>Bit rate of an Opus connection in kbit/s. 0 = uncompressed.</summary>
    public int OpusKbps { get; init; }
    public int Bits { get; init; } = 16;

    public static Microphone Desk { get; } = new("desk") { NoiseDba = 18, FullScaleSpl = 96 };
    public static Microphone Laptop { get; } = new("laptop") { FromHz = 110, ToHz = 16000, PresenceDb = 5, PresenceHz = 7000, NoiseDba = 29, FullScaleSpl = 94, SampleRate = 48000 };
    public static Microphone Headset { get; } = new("headset") { FromHz = 95, ToHz = 13000, PresenceDb = 6, PresenceHz = 4000, NoiseDba = 31, FullScaleSpl = 100, SampleRate = 44100 };
    /// <summary>Bluetooth headset in call mode.</summary>
    public static Microphone Wireless { get; } = new("headset") { FromHz = 120, ToHz = 7200, PresenceDb = 5, PresenceHz = 3000, NoiseDba = 33, FullScaleSpl = 98, SampleRate = 16000 };
    public static Microphone Phone { get; } = new("phone") { FromHz = 70, ToHz = 18000, PresenceDb = 3, PresenceHz = 9000, NoiseDba = 26, FullScaleSpl = 100 };
    public static Microphone Webcam { get; } = new("webcam") { FromHz = 85, ToHz = 15000, PresenceDb = 4, PresenceHz = 6000, NoiseDba = 30, FullScaleSpl = 92 };

    /// <summary>From sound pressure in pascal to samples as an application receives them.</summary>
    public float[] Capture(float[] pascal, Rand random, double mainsHz)
    {
        var r = random.Fork("microphone");
        var x = (float[])pascal.Clone();
        Biquad.HighPass(FromHz).Run(x);
        Biquad.Peak(PresenceHz, 0.9, PresenceDb).Run(x);
        Biquad.Peak(r.In(500, 1400), 0.8, r.In(-1.5, 1.5)).Run(x);
        if (ToHz < 20000) { Biquad.LowPass(ToHz, 0.55).Run(x); Biquad.LowPass(ToHz, 1.3).Run(x); }

        var own = r.White(x.Length);
        Biquad.HighShelf(300, -4).Run(own);
        Buffers.AddTo(x, own, Loudness.ToPascal(NoiseDba + 1.5));
        if (CableHum.Length > 0)
            Tones.Series(x, r, _ => mainsHz, _ => 1, [.. CableHum.Select(spl => spl <= 0 ? 0 : 1.414 * Loudness.ToPascal(spl))]);

        Buffers.Scale(x, 1 / (1.414 * Loudness.ToPascal(FullScaleSpl)));
        if (SuppressDb > 0) x = Suppress(x, SuppressDb);
        if (!double.IsNaN(AutoGainDb)) AutoGain(x);
        // Converters are limited hard.
        for (var i = 0; i < x.Length; i++) x[i] = Math.Clamp(x[i], -1f, 1f);
        if (OpusKbps > 0) x = Opus.Pass(x, SampleRate == 16000 ? 16000 : 48000, OpusKbps, SampleRate == 16000 ? 3.0 : 1.0);
        else x = Resampler.Convert(x, Rate.Audio / (double)SampleRate);
        var steps = Math.Pow(2, Bits - 1);
        for (var i = 0; i < x.Length; i++) x[i] = (float)Math.Clamp((Math.Round(x[i] * steps + r.Next() - r.Next())) / steps, -1, 1);
        return x;
    }

    /// <summary>Slow upwards, fast downwards, as in the drivers of laptops.</summary>
    private void AutoGain(float[] x)
    {
        const int block = 480;
        // The automatic has been running before the recording starts.
        var level = 20 * Math.Log10(Buffers.Rms(x.AsSpan(0, Math.Min(x.Length, 3 * Rate.Audio))) + 1e-7);
        var gain = Math.Clamp(AutoGainDb - level, -6, MaxGainDb);
        for (var start = 0; start < x.Length; start += block)
        {
            var part = x.AsSpan(start, Math.Min(block, x.Length - start));
            var now = 20 * Math.Log10(Buffers.Rms(part) + 1e-7);
            level += (now - level) * (now > level ? 0.12 : 0.004);
            var goal = Math.Clamp(AutoGainDb - level, -6, MaxGainDb);
            var before = gain;
            gain += (goal - gain) * (goal < gain ? 0.05 : 0.0035);
            for (var i = 0; i < part.Length; i++) part[i] *= (float)Math.Pow(10, (before + (gain - before) * i / part.Length) / 20);
        }
    }

    /// <summary>Spectral suppression of everything that stays the same for a second or two, as in conference programs.</summary>
    private static float[] Suppress(float[] x, double db)
    {
        const int n = 1024, hop = n / 2, bins = n / 2 + 1;
        var fft = new Fft(n);
        var window = new float[n];
        for (var i = 0; i < n; i++) window[i] = (float)Math.Sin(Math.PI * (i + 0.5) / n);
        var y = new float[x.Length];
        var smooth = new double[bins];
        var noise = new double[bins];
        var low = new double[bins];
        var gain = new double[bins];
        Array.Fill(gain, 1);
        Array.Fill(low, double.MaxValue);
        var floor = Math.Pow(10, -db / 20);
        float[] re = new float[n], im = new float[n];
        for (int start = 0, frame = 0; start + n <= x.Length; start += hop, frame++)
        {
            for (var i = 0; i < n; i++) { re[i] = x[start + i] * window[i]; im[i] = 0; }
            fft.Forward(re, im);
            for (var k = 0; k < bins; k++)
            {
                var p = re[k] * (double)re[k] + im[k] * (double)im[k];
                smooth[k] = frame == 0 ? p : 0.85 * smooth[k] + 0.15 * p;
                low[k] = Math.Min(low[k], smooth[k]);
                if (frame % 140 == 139) { noise[k] = low[k] * 1.6; low[k] = smooth[k]; }
                else if (frame < 140) noise[k] = low[k] * 1.6;
                else noise[k] = Math.Min(noise[k], Math.Max(low[k] * 1.6, noise[k] * 0.97));
                var clean = Math.Max(floor, 1 - Math.Sqrt(1.5 * noise[k] / Math.Max(p, 1e-20)));
                gain[k] += (clean - gain[k]) * (clean > gain[k] ? 0.5 : 0.15);
            }
            for (var k = 0; k < bins; k++)
            {
                var g = (float)(0.5 * gain[k] + 0.25 * gain[Math.Max(0, k - 1)] + 0.25 * gain[Math.Min(bins - 1, k + 1)]);
                re[k] *= g;
                im[k] *= g;
                if (k > 0 && k < n / 2) { re[n - k] = re[k]; im[n - k] = -im[k]; }
            }
            fft.Inverse(re, im);
            for (var i = 0; i < n; i++) y[start + i] += re[i] * window[i];
        }
        return y;
    }
}

internal static class Opus
{
    /// <summary>Encodes to Opus packets of 20 ms and decodes them again.</summary>
    /// <param name="step">Input samples per sample of the codec rate.</param>
    public static float[] Pass(float[] input, int rate, int kbps, double step = 1)
    {
        var x = Resampler.Convert(input, step);
#pragma warning disable CS0618 // The factory would look for a native library first; the managed code gives the same result on every PC.
        var encoder = new OpusEncoder(rate, 1, OpusApplication.OPUS_APPLICATION_VOIP) { Bitrate = kbps * 1000, UseVBR = true, Complexity = 5 };
        var decoder = new OpusDecoder(rate, 1);
        var frame = rate / 50;
        var y = new float[x.Length];
        var packet = new byte[1500];
        for (var start = 0; start + frame <= x.Length; start += frame)
        {
            var size = encoder.Encode(x.AsSpan(start, frame), frame, packet.AsSpan(), packet.Length);
            decoder.Decode(packet.AsSpan(0, size), y.AsSpan(start, frame), frame, false);
        }
#pragma warning restore CS0618
        return y;
    }
}
