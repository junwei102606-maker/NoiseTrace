using Concentus;
using Concentus.Enums;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>Resampling, automatic gain, noise suppression and speech codec, in the order in which phones and call programs apply them.</summary>
internal static class PhoneSound
{
    public static int OutputRate(PhoneChain p, int rate) => p.BandHz is > 0 and <= 4000 ? 16000 : p.Kbps > 0 ? 48000 : rate;

    public static float[] Process(float[] x, int rate, PhoneChain p)
    {
        if (p.SuppressionDb > 0) x = Suppress(x, rate, p.SuppressionDb);
        if (p.Gain) Automatic(x, rate);
        if (p.BandHz > 0)
            for (var i = 0; i < 3; i++) Biquad.LowPass(p.BandHz, rate, i == 0 ? 0.52 : i == 1 ? 0.71 : 1.93).Run(x);
        if (p.BandHz is > 0 and <= 4000) Biquad.HighPass(280, rate).Run(x);
        if (p.Kbps > 0)
        {
            x = Code(Resample(x, rate, 48000), p.Kbps);
            rate = 48000;
        }
        return Resample(x, rate, OutputRate(p, rate));
    }

    /// <summary>
    /// Band-limited interpolation with a windowed sinc. <paramref name="speed"/> above 1 plays faster and higher, as a motor that turns
    /// faster does.
    /// </summary>
    public static float[] Resample(float[] x, int from, int to, double speed = 1)
    {
        if (from == to && speed == 1) return x;
        var step = from * speed / to;
        var cut = Math.Min(1, 1 / step) * 0.94;
        const int phases = 256;
        var half = (int)Math.Ceiling(14 / cut);
        var table = new float[phases + 1][];
        for (var p = 0; p <= phases; p++)
        {
            table[p] = new float[2 * half];
            for (var k = 0; k < 2 * half; k++)
            {
                var d = k - half + 1 - p / (double)phases;
                var w = Math.Abs(d) < half ? 0.5 + 0.5 * Math.Cos(Math.PI * d / half) : 0;
                table[p][k] = (float)(cut * (d == 0 ? 1 : Math.Sin(Math.PI * cut * d) / (Math.PI * cut * d)) * w);
            }
        }
        var y = new float[(int)(x.Length / step)];
        for (var i = 0; i < y.Length; i++)
        {
            var pos = i * step;
            var n = (int)pos;
            var row = table[(int)((pos - n) * phases + 0.5)];
            int first = n - half + 1, skip = Math.Max(0, -first), length = Math.Min(2 * half, x.Length - first) - skip;
            if (length > 0) y[i] = Vec.Dot(x.AsSpan(first + skip, length), row.AsSpan(skip, length));
        }
        return y;
    }

    /// <summary>Raises quiet sound slowly and lowers loud sound quickly towards one level.</summary>
    private static void Automatic(float[] x, int rate)
    {
        const double wanted = -24, most = 26;
        var block = rate / 100;
        double level = -60, gain = 6, last = 6;
        for (var start = 0; start < x.Length; start += block)
        {
            var part = x.AsSpan(start, Math.Min(block, x.Length - start));
            var db = 10 * Math.Log10(Vec.SumOfSquares(part) / part.Length + 1e-12);
            level += (db - level) * (db > level ? 0.25 : 0.006);
            var goal = Math.Clamp(wanted - level, -12, most);
            gain += (goal - gain) * (goal < gain ? 0.12 : 0.004);
            // A limiter for the first moment of a loud sound.
            var peak = Vec.Largest(part);
            var now = Math.Min(gain, -1.5 - 20 * Math.Log10(Math.Abs(peak) + 1e-9));
            for (var i = 0; i < part.Length; i++)
            {
                var g = Math.Pow(10, Math.Min(now, last + (now - last) * (i + 1) / part.Length) / 20);
                part[i] = (float)(part[i] * g);
            }
            last = now;
        }
    }

    /// <summary>
    /// Follows the quietest value of every frequency of the last seconds and takes away what is not clearly above it. Steady sounds sink together
    /// with the noise around them, changing sounds pass.
    /// </summary>
    private static float[] Suppress(float[] x, int rate, double deepest)
    {
        var n = rate > 30000 ? 1024 : 512;
        var half = n / 2;
        var fft = new Fft(n);
        var window = new double[n];
        for (var i = 0; i < n; i++) window[i] = Math.Sin(Math.PI * (i + 0.5) / n);
        const int parts = 8;
        var perPart = Math.Max(1, (int)(0.24 * rate / half));
        var floor = Math.Pow(10, -deepest / 20);
        double[] power = new double[half + 1], gain = new double[half + 1], raw = new double[half + 1], noise = new double[half + 1];
        var minima = new double[parts][];
        for (var i = 0; i < parts; i++) { minima[i] = new double[half + 1]; Array.Fill(minima[i], double.MaxValue); }
        Array.Fill(gain, floor);
        var y = new float[x.Length];
        double[] re = new double[n], im = new double[n];
        for (int start = -half, frame = 0; start < x.Length; start += half, frame++)
        {
            for (var i = 0; i < n; i++)
            {
                var at = start + i;
                re[i] = at >= 0 && at < x.Length ? x[at] * window[i] : 0;
                im[i] = 0;
            }
            fft.Forward(re, im);
            var slot = frame / perPart % parts;
            if (frame % perPart == 0) Array.Fill(minima[slot], double.MaxValue);
            for (var k = 0; k <= half; k++)
            {
                var p = re[k] * re[k] + im[k] * im[k];
                power[k] = frame == 0 ? p : power[k] * 0.82 + p * 0.18;
                minima[slot][k] = Math.Min(minima[slot][k], power[k]);
                var low = double.MaxValue;
                for (var s = 0; s < parts; s++) low = Math.Min(low, minima[s][k]);
                noise[k] = low * 2.6;
                raw[k] = Math.Max(floor, Math.Sqrt(Math.Max(0, 1 - noise[k] / (0.5 * power[k] + 0.5 * p + 1e-20))));
            }
            for (var k = 0; k <= half; k++)
            {
                var g = (raw[Math.Max(0, k - 1)] + 2 * raw[k] + raw[Math.Min(half, k + 1)]) / 4;
                gain[k] += (g - gain[k]) * (g > gain[k] ? 0.6 : 0.25);
                re[k] *= gain[k]; im[k] *= gain[k];
            }
            // Back again: the conjugate of a forward transform of the conjugate.
            for (var k = half + 1; k < n; k++) { re[k] = re[n - k]; im[k] = -im[n - k]; }
            for (var k = 0; k < n; k++) im[k] = -im[k];
            fft.Forward(re, im);
            for (var i = 0; i < n; i++)
            {
                var at = start + i;
                if (at >= 0 && at < y.Length) y[at] += (float)(re[i] / n * window[i]);
            }
        }
        return y;
    }

    private static float[] Code(float[] x, int kbps)
    {
        const int frame = 960;
        var encoder = OpusCodecFactory.CreateEncoder(48000, 1, kbps >= 32 ? OpusApplication.OPUS_APPLICATION_AUDIO : OpusApplication.OPUS_APPLICATION_VOIP);
        encoder.Bitrate = kbps * 1000;
        encoder.UseVBR = true;
        encoder.Complexity = 7;
        var decoder = OpusCodecFactory.CreateDecoder(48000, 1);
        var skip = encoder.Lookahead;
        var y = new float[x.Length];
        var packet = new byte[1500];
        float[] input = new float[frame], output = new float[frame];
        for (var start = 0; start < x.Length + skip; start += frame)
        {
            for (var i = 0; i < frame; i++) input[i] = start + i < x.Length ? x[start + i] : 0;
            var size = encoder.Encode(input, frame, packet, packet.Length);
            var got = decoder.Decode(packet.AsSpan(0, size), output, frame, false);
            for (var i = 0; i < got; i++)
            {
                var at = start + i - skip;
                if (at >= 0 && at < y.Length) y[at] = output[i];
            }
        }
        return y;
    }
}
