using NoiseTrace.Evaluation.Locked.Synthesis;

namespace NoiseTrace.Evaluation.Locked.Check;

/// <summary>
/// Measures a finished recording and compares it with what a listener is said to notice. Needed where the sound was not made from
/// known parts: a real recording can lose a tone on its way through a codec, or bring one along that nobody labelled. Only clear
/// contradictions count, because the measures are much coarser than an ear.
/// </summary>
internal static class CharacterCheck
{
    /// <param name="LowTone">Most prominent tone from 100 Hz to 1 kHz against the limit of ECMA-418-1 in dB, and its frequency.</param>
    /// <param name="Mains">Number of multiples of twice the mains frequency up to 3 kHz that stand out.</param>
    /// <param name="Clicks">Sudden rises above 700 Hz per minute.</param>
    /// <param name="Rhythm">Share of the distances between them that are close to the usual one.</param>
    /// <param name="Spread">Difference between loud and quiet half seconds in dB.</param>
    /// <param name="Noise">Share of the A-weighted power that lies between the tones.</param>
    internal sealed record Measures((double Hz, double Db) LowTone, (double Hz, double Db) HighTone, int Mains, double Clicks, double Rhythm, double Spread, double Noise)
    {
        public override string ToString() =>
            $"low {LowTone.Hz:0} Hz {LowTone.Db:0.0}, high {HighTone.Hz:0} Hz {HighTone.Db:0.0}, mains {Mains}, clicks {Clicks:0}/min rhythm {Rhythm:0.00}, spread {Spread:0.0}, noise {Noise:0.00}";
    }

    public static Measures Measure(float[] audio, int rate)
    {
        var stretches = Spectra(audio, 2 * SpectrumBins, Math.Max(1, (int)(2.5 * rate / SpectrumBins)));
        var (clicks, rhythm) = Clicks(audio, rate);
        var levels = Loudness.Blocks(Resampler.Convert(audio, rate / (double)Rate.Audio), 0.5);
        Array.Sort(levels);
        var (mains, noise) = Lines(audio, rate);
        return new Measures(Tone(stretches, rate, 100, 1000), Tone(stretches, rate, 1000, 16000), mains, clicks, rhythm, levels[(int)(0.95 * (levels.Length - 1))] - levels[(int)(0.1 * (levels.Length - 1))], noise);
    }

    /// <param name="withPc">Sounds of a PC come and go with its work; that does not make them varying sounds.</param>
    public static IEnumerable<string> Compare(Measures m, SoundCharacter main, SoundCharacter also, bool withPc)
    {
        bool Main(SoundCharacter c) => (main & c) != 0;
        bool Named(SoundCharacter c) => ((main | also) & c) != 0;
        const SoundCharacter clicks = SoundCharacter.RegularClicks | SoundCharacter.IrregularClicks;
        // Hum consists of tones, so either name covers the other.
        if (Main(SoundCharacter.HighTone) && m.HighTone.Db < -5) yield return $"high tone is not prominent ({m.HighTone.Db:0.0} dB)";
        if (!Named(SoundCharacter.HighTone) && m.HighTone.Db > 2) yield return $"unnamed high tone at {m.HighTone.Hz:0} Hz ({m.HighTone.Db:0.0} dB)";
        if (Main(SoundCharacter.LowTone) && m.LowTone.Db < -8) yield return $"low tone is not prominent ({m.LowTone.Db:0.0} dB)";
        if (!Named(SoundCharacter.LowTone | SoundCharacter.Hum) && m.LowTone.Db > 0) yield return $"unnamed low tone at {m.LowTone.Hz:0} Hz ({m.LowTone.Db:0.0} dB)";
        if (Main(SoundCharacter.Hum) && m.Mains < 4 && (m.LowTone.Db < -6 || Math.Abs(m.LowTone.Hz - 110) > 14)) yield return $"only {m.Mains} multiples of the mains";
        if (!Named(SoundCharacter.Hum) && m.Mains > 7) yield return $"{m.Mains} multiples of the mains, but no hum is named";
        if (Main(clicks) && m.Clicks < 10) yield return $"only {m.Clicks:0} clicks per minute";
        if (!Named(clicks | SoundCharacter.Varying) && m.Clicks > 40) yield return $"unnamed clicks, {m.Clicks:0} per minute";
        if (Main(SoundCharacter.Varying) && m.Spread < 3) yield return $"hardly varies ({m.Spread:0.0} dB)";
        if (!withPc && !Named(clicks | SoundCharacter.Varying) && m.Spread > 9) yield return $"unnamed changes of {m.Spread:0.0} dB";
        if (Main(SoundCharacter.Airflow) && m.Noise < 0.2) yield return $"little noise between the tones ({m.Noise:0.00})";
        if (!Named(SoundCharacter.Airflow) && m.Noise > 0.8 && !Named(clicks | SoundCharacter.Varying)) yield return $"unnamed noise ({m.Noise:0.00})";
    }

    /// <summary>
    /// The most prominent tone of a range against its limit, as it is in the better stretches of the recording. The tone may move
    /// from stretch to stretch, and lines that lie closely together count as one tone.
    /// </summary>
    private static (double Hz, double Db) Tone(List<double[]> stretches, int rate, double lowest, double highest)
    {
        const int size = 2 * SpectrumBins;
        var best = new List<(double Hz, double Db)>();
        foreach (var p in stretches)
        {
            (double Hz, double Db) top = (0, -99);
            for (var bin = (int)(lowest / rate * size); bin < Math.Min(size * 0.42, highest / rate * size); bin++)
            {
                if (p[bin] < p[bin - 1] || p[bin] < p[bin + 1] || p[bin] < 1e-13) continue;
                var f = bin * (double)rate / size;
                var width = 25 + 75 * Math.Pow(1 + 1.4 * f * f / 1e6, 0.69);
                int from = Math.Max(1, (int)((f - width / 2) / rate * size)), to = Math.Min(p.Length - 1, (int)((f + width / 2) / rate * size) + 1);
                var near = p[from..(to + 1)];
                // Both sides on their own: where a codec cuts the high frequencies off, silence on one side is no tone.
                double Quiet(Range side) { var part = p[side]; Array.Sort(part); return part[part.Length / 3]; }
                var floor = Math.Max(Math.Max(Quiet(from..bin), Quiet((bin + 1)..(to + 1))), 1e-16);
                if (p[bin] < 5 * floor) continue;
                var tone = near.Where(v => v > 4 * floor).Sum(v => v - floor);
                var db = 10 * Math.Log10(tone / (floor * near.Length)) - (f >= 1000 ? 8 : 8 + 8.33 * Math.Log10(1000 / f));
                if (db > top.Db) top = (f, db);
            }
            best.Add(top);
        }
        return best.Count == 0 ? (0, -99) : best.OrderBy(t => t.Db).ElementAt((int)(0.8 * (best.Count - 1)));
    }

    private const int SpectrumBins = 8192;
    /// <summary>Power spectra of consecutive stretches of a recording, each the mean over a number of half-overlapping windows.</summary>
    private static List<double[]> Spectra(float[] x, int size, int perStretch)
    {
        var fft = new Fft(size);
        float[] re = new float[size], im = new float[size];
        var stretches = new List<double[]>();
        for (var start = 0; start + size + (perStretch - 1) * size / 2 <= x.Length; start += perStretch * size / 2)
        {
            var p = new double[size / 2];
            for (var k = 0; k < perStretch; k++)
            {
                for (var i = 0; i < size; i++) { re[i] = x[start + k * size / 2 + i] * (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size)); im[i] = 0; }
                fft.Forward(re, im);
                for (var i = 0; i < p.Length; i++) p[i] += (re[i] * (double)re[i] + im[i] * (double)im[i]) * 8 / 3 / size / size / perStretch;
            }
            stretches.Add(p);
        }
        return stretches;
    }

    private static (int Mains, double Noise) Lines(float[] x, int rate)
    {
        const int size = 65536;
        var pieces = Spectra(x, size, 1);
        // The median over time keeps what is always there; a source that is on for a part of the time still counts with the upper half.
        var p = new double[size / 2];
        for (var i = 0; i < p.Length; i++) p[i] = pieces.Select(s => s[i]).Order().ElementAt((int)(0.7 * (pieces.Count - 1)));
        double Floor(int bin, double hz)
        {
            var reach = (int)(hz / rate * size);
            return p[Math.Max(1, bin - reach)..Math.Min(p.Length, bin + reach + 1)].Order().ElementAt(Math.Min(p.Length, bin + reach + 1) - Math.Max(1, bin - reach) >> 1);
        }
        var most = 0;
        foreach (var twice in new[] { 100.0, 120.0 })
        {
            var count = 0;
            for (var f = twice; f <= 3000; f += twice)
            {
                var bin = (int)Math.Round(f / rate * size);
                var reach = Math.Max(1, (int)Math.Ceiling(f * 0.0006 / rate * size));
                var line = p[(bin - reach)..(bin + reach + 1)].Max();
                // A line of its own has nothing as strong next to it.
                var beside = p[(bin - 4 * reach - 8)..(bin - reach - 3)].Concat(p[(bin + reach + 4)..(bin + 4 * reach + 9)]).Max();
                if (line > 6 * Floor(bin, 25) && line > 2.5 * beside && line > 1e-13) count++;
            }
            most = Math.Max(most, count);
        }
        double all = 0, between = 0;
        for (var bin = (int)(60.0 / rate * size); bin < p.Length; bin += 8)
        {
            var weight = Math.Pow(10, Loudness.Weight(bin * (double)rate / size) / 10);
            var floor = Floor(bin, 40);
            for (var i = bin; i < Math.Min(p.Length, bin + 8); i++) { all += weight * p[i]; between += weight * Math.Min(p[i], 2.5 * floor); }
        }
        return (most, between / Math.Max(all, 1e-20));
    }

    private static (double PerMinute, double Rhythm) Clicks(float[] audio, int rate)
    {
        var x = (float[])audio.Clone();
        Biquad.HighPass(700, rate: rate).Run(x);
        Biquad.HighPass(700, rate: rate).Run(x);
        var hop = rate / 200;
        var level = new double[x.Length / hop];
        for (var i = 0; i < level.Length; i++) level[i] = 20 * Math.Log10(Buffers.Rms(x.AsSpan(i * hop, hop)) + 1e-7);
        var hits = new List<double>();
        for (var i = 1; i < level.Length - 1; i++)
        {
            if (level[i] < level[i - 1] || level[i] <= level[i + 1]) continue;
            var around = level[Math.Max(0, i - 60)..Math.Min(level.Length, i + 60)].Order().ToArray();
            if (level[i] < around[around.Length * 2 / 5] + 8) continue;
            if (hits.Count > 0 && i / 200.0 - hits[^1] < 0.05) continue;
            hits.Add(i / 200.0);
        }
        var gaps = hits.Zip(hits.Skip(1), (a, b) => b - a).Where(g => g < 3).Order().ToArray();
        var usual = gaps.Length == 0 ? 1 : gaps[gaps.Length / 2];
        return (hits.Count / (x.Length / (double)rate) * 60, gaps.Length < 5 ? 0 : gaps.Count(g => Math.Abs(g - usual) < 0.18 * usual) / (double)gaps.Length);
    }
}
