namespace NoiseTrace.Evaluation.Unseen;

/// <summary>
/// Measures finished sound for the self check, independently of the way it was made: tones after DIN 45681, clicks as energy over noise
/// density, both on spectra of the samples. See <see cref="Ear"/> for the criterion.
/// </summary>
internal static class Measure
{
    private static double[] HannWindow(int n) => [.. Enumerable.Range(0, n).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / n))];

    /// <summary>Power spectra (density per bin) at the given times.</summary>
    private sealed class Spectra(float[] x, int rate, int n)
    {
        private readonly Fft _fft = new(n);
        private readonly double[] _window = HannWindow(n), _re = new double[n], _im = new double[n];
        public double BinHz => rate / (double)n;

        public bool At(double time, double[] power)
        {
            var start = (int)(time * rate) - n / 2;
            if (start < 0 || start + n > x.Length) return false;
            for (var i = 0; i < n; i++) { _re[i] = x[start + i] * _window[i]; _im[i] = 0; }
            _fft.Forward(_re, _im);
            for (var k = 0; k <= n / 2; k++) power[k] = (_re[k] * _re[k] + _im[k] * _im[k]) * 2 / (n * 0.375 * n);
            return true;
        }
    }

    private static double Sum(double[] p, double low, double high, double binHz)
    {
        double s = 0;
        for (var k = Math.Max(1, (int)Math.Ceiling(low / binHz)); k <= Math.Min(high / binHz, p.Length - 1); k++) s += p[k];
        return s;
    }

    private static int Size(int rate) => rate > 30000 ? 8192 : 4096;

    /// <summary>Median audibility of a tone in the target against the rest, over the times when it is on.</summary>
    public static double Tone(float[] target, float[] rest, int rate, ToneLayer t, float[]? near = null)
    {
        var n = Size(rate);
        Spectra a = new(target, rate, n), b = new(rest, rate, n);
        double[] p = new double[n / 2 + 1], q = new double[n / 2 + 1];
        var most = Curve.Quantile(t.Db, 0.97);
        var values = new List<float>();
        for (var time = 0.2; time < rest.Length / (double)rate; time += 0.37)
        {
            if (Curve.At(t.Db, time) < most - 8 || near is not null && Curve.At(near, time) > 1 || !a.At(time, p) || !b.At(time, q)) continue;
            var hz = Curve.At(t.Hz, time);
            if (hz > rate * 0.47) continue;
            var (low, high) = Ear.CriticalBand(hz);
            var half = Half(t, time, hz, a.BinHz, n / (double)rate);
            values.Add((float)(10 * Math.Log10(Sum(p, hz - half, hz + half, a.BinHz) / Sum(q, low, high, b.BinHz)) - Ear.MaskingIndex(hz)));
        }
        return Curve.Quantile(values, 0.5);
    }

    /// <summary>Half the width that holds the line, wider when it moves within one window.</summary>
    private static double Half(ToneLayer t, double time, double hz, double binHz, double window) =>
        Math.Max(3 * binHz, t.WidthHz * 2 + hz * 0.004) + Math.Abs(Curve.At(t.Hz, time + window / 2) - Curve.At(t.Hz, time - window / 2)) / 2;

    /// <summary>The same in the finished recording, where tone and noise can no longer be told apart: the line against its surroundings.</summary>
    public static double ToneInMix(float[] x, int rate, ToneLayer t, float[]? near = null)
    {
        var n = Size(rate);
        var a = new Spectra(x, rate, n);
        var p = new double[n / 2 + 1];
        var most = Curve.Quantile(t.Db, 0.97);
        var values = new List<float>();
        for (var time = 0.2; time < x.Length / (double)rate; time += 0.37)
        {
            if (Curve.At(t.Db, time) < most - 8 || near is not null && Curve.At(near, time) > 1 || !a.At(time, p)) continue;
            var hz = Curve.At(t.Hz, time);
            if (hz > rate * 0.47) continue;
            var (low, high) = Ear.CriticalBand(hz);
            var half = Half(t, time, hz, a.BinHz, n / (double)rate);
            // The median of the bins leaves other lines in the same band aside; for noise it is ln 2 of the average.
            int first = Math.Max(1, (int)Math.Ceiling(low / a.BinHz)), last = Math.Min(n / 2, (int)(high / a.BinHz));
            var middle = p[first..(last + 1)].Order().ElementAt((last - first + 1) / 2) / 0.693;
            double line = Sum(p, hz - half, hz + half, a.BinHz) - middle * 2 * half / a.BinHz;
            values.Add((float)(10 * Math.Log10(Math.Max(1e-20, line) / (middle * (last - first + 1) + 1e-20)) - Ear.MaskingIndex(hz)));
        }
        return Curve.Quantile(values, 0.5);
    }

    /// <summary>Median audibility of single clicks: energy in the best critical band over the density of the rest.</summary>
    public static double Clicks(float[] target, float[] rest, int rate, ClickLayer c, float[]? near = null)
    {
        const double length = 0.032;
        var n = rate > 30000 ? 2048 : 1024;
        var values = new List<float>();
        Spectra b = new(rest, rate, n);
        var fft = new Fft(n);
        double[] re = new double[n], im = new double[n], p = new double[n / 2 + 1], q = new double[n / 2 + 1];
        var top = Curve.Quantile(c.Events.Select(e => (float)e.Db), 0.9);
        var events = c.Events.Where(e => e.Db > top - 8 && (near is null || Curve.At(near, e.Time) < 1)).ToArray();
        var step = Math.Max(1, events.Length / 160);
        for (var k = 0; k < events.Length; k += step)
        {
            int start = (int)((events[k].Time - 0.001) * rate), count = Math.Min(n, (int)(length * rate));
            if (start < 0 || start + count > target.Length) continue;
            Array.Clear(re); Array.Clear(im); Array.Clear(q);
            for (var i = 0; i < count; i++) re[i] = target[start + i];
            fft.Forward(re, im);
            // Energy in units² s: sum over time = sum over bins / n, times the length of one sample.
            for (var i = 0; i <= n / 2; i++) p[i] = (re[i] * re[i] + im[i] * im[i]) * 2 / n / rate;
            var sum = new double[n / 2 + 1];
            var got = 0;
            for (var d = -4; d <= 4; d++)
                if (b.At(events[k].Time + d * 0.07, q)) { got++; for (var i = 0; i < q.Length; i++) sum[i] += q[i]; }
            if (got == 0) continue;
            values.Add((float)Best(p, sum, got, rate, n));
        }
        return Curve.Quantile(values, 0.5);
    }

    private static double Best(double[] energy, double[] noise, int count, int rate, int n)
    {
        var bin = rate / (double)n;
        var best = -99.0;
        foreach (var f in Ear.Bands(rate * 0.44))
        {
            var (low, high) = Ear.CriticalBand(f);
            var width = (Math.Floor(high / bin) - Math.Ceiling(low / bin) + 1) * bin;
            var density = Sum(noise, low, high, bin) / count / width;
            if (density > 0) best = Math.Max(best, 10 * Math.Log10(Sum(energy, low, high, bin) / density + 1e-12) - Ear.ClickThresholdDb);
        }
        return best;
    }

    /// <summary>Clicks in the finished recording: how much more energy there is at the events than half-way between them.</summary>
    public static double ClicksInMix(float[] x, int rate, ClickLayer c, float[]? near = null)
    {
        var n = rate > 30000 ? 2048 : 1024;
        double[] at = new double[n / 2 + 1], between = new double[n / 2 + 1];
        var top = Curve.Quantile(c.Events.Select(e => (float)e.Db), 0.9);
        var events = c.Events.Where(e => e.Db > top - 8 && (near is null || Curve.At(near, e.Time) < 1)).ToArray();
        if (events.Length < 2) return double.NaN;
        // Quick clicks leave less room for the comparison.
        var usual = Curve.Quantile(events.Skip(1).Zip(events, (b, a) => (float)(b.Time - a.Time)), 0.5);
        var count = (int)(Math.Min(0.024, 0.3 * usual) * rate);
        var fft = new Fft(n);
        var used = 0;
        void Add(double time, double[] sum)
        {
            var start = (int)(time * rate);
            if (start < 0 || start + count > x.Length) return;
            double[] re = new double[n], im = new double[n];
            for (var i = 0; i < count; i++) re[i] = x[start + i];
            fft.Forward(re, im);
            for (var i = 0; i <= n / 2; i++) sum[i] += (re[i] * re[i] + im[i] * im[i]) * 2 / n / rate;
        }
        for (var k = 0; k + 1 < events.Length; k += Math.Max(1, events.Length / 250))
        {
            Add(events[k].Time - 0.002, at);
            var gap = events[k + 1].Time - events[k].Time;
            if (gap > 1.6 * usual && usual < 0.2) continue;
            Add(events[k].Time + (gap < 0.5 ? gap * 0.6 : 0.25), between);
            used++;
        }
        var best = -99.0;
        var bin = rate / (double)n;
        foreach (var f in Ear.Bands(rate * 0.44))
        {
            var (low, high) = Ear.CriticalBand(f);
            double e = Sum(at, low, high, bin) / used, m = Sum(between, low, high, bin) / used, density = m / (count / (double)rate) / (high - low);
            best = Math.Max(best, 10 * Math.Log10(Math.Max(1e-20, e - m) / (density + 1e-20)) - Ear.ClickThresholdDb);
        }
        return best;
    }

    /// <summary>
    /// Finds the clearest steady line without knowing where to look: spectra averaged over some seconds, every bin against the median of its critical band.
    /// </summary>
    public static (double Db, double Hz, double Time) Clearest(float[] x, int rate, double seconds = 5, double from = 60)
    {
        var n = 2 * Size(rate);
        var a = new Spectra(x, rate, n);
        double[] p = new double[n / 2 + 1], sum = new double[n / 2 + 1];
        (double Db, double Hz, double Time) best = (-99, 0, 0);
        var step = n / (double)rate / 2;
        for (double start = 0; start + seconds < x.Length / (double)rate; start += seconds)
        {
            Array.Clear(sum);
            var count = 0;
            for (var t = start + step; t < start + seconds; t += step) if (a.At(t, p)) { count++; for (var k = 0; k < p.Length; k++) sum[k] += p[k]; }
            if (count == 0) continue;
            foreach (var f in Ear.Bands(rate * 0.44))
            {
                if (f < from) continue;
                var (low, high) = Ear.CriticalBand(f);
                int first = (int)Math.Ceiling(low / a.BinHz), last = (int)(high / a.BinHz);
                if (last - first < 5 || last >= sum.Length - 3) continue;
                var sorted = sum[first..(last + 1)].Order().ToArray();
                var middle = sorted[sorted.Length / 2];
                for (var k = first; k <= last; k++)
                {
                    if (sum[k] < sum[k - 1] || sum[k] < sum[k + 1]) continue;
                    double line = 0;
                    for (var d = -2; d <= 2; d++) line += sum[k + d] - middle;
                    var db = 10 * Math.Log10(Math.Max(1e-30, line) / (middle * (last - first + 1))) - Ear.MaskingIndex(k * a.BinHz);
                    if (db > best.Db) best = (db, k * a.BinHz, start);
                }
            }
        }
        return best;
    }

    /// <summary>
    /// For sounds of any kind: in every second the clearest moment of 21 ms in any critical band, against the noise of the same second. The median of the
    /// louder half of all seconds.
    /// </summary>
    public static double Stands(float[] target, float[] rest, int rate)
    {
        var n = rate > 30000 ? 1024 : 512;
        Spectra a = new(target, rate, n), b = new(rest, rate, n);
        double[] p = new double[n / 2 + 1], noise = new double[n / 2 + 1], sum = new double[n / 2 + 1];
        var values = new List<float>();
        for (var second = 0; second + 1 < rest.Length / rate; second++)
        {
            Array.Clear(sum);
            var count = 0;
            for (var t = second + 0.03; t < second + 1; t += 0.04) if (b.At(t, noise)) { count++; for (var k = 0; k < sum.Length; k++) sum[k] += noise[k]; }
            var best = -99.0;
            for (var t = second + 0.012; t < second + 1; t += n / (double)rate / 2)
            {
                if (!a.At(t, p)) continue;
                // Average power of the window times its length is the energy of the moment.
                for (var k = 0; k < p.Length; k++) p[k] *= n / (double)rate;
                best = Math.Max(best, Best(p, sum, count, rate, n));
            }
            values.Add((float)best);
        }
        return Curve.Quantile(values, 0.75);
    }

    public static double Rms(ReadOnlySpan<float> x)
    {
        double s = 0;
        foreach (var v in x) s += v * v;
        return 10 * Math.Log10(s / Math.Max(1, x.Length) + 1e-20);
    }

    public static double Spearman(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        var pairs = Enumerable.Range(0, a.Count).Where(i => !double.IsNaN(a[i]) && !double.IsNaN(b[i])).ToArray();
        if (pairs.Length < 10) return 0;
        double[] x = Ranks(pairs.Select(i => a[i])), y = Ranks(pairs.Select(i => b[i]));
        double mx = x.Average(), my = y.Average(), xy = 0, xx = 0, yy = 0;
        for (var i = 0; i < x.Length; i++) { xy += (x[i] - mx) * (y[i] - my); xx += (x[i] - mx) * (x[i] - mx); yy += (y[i] - my) * (y[i] - my); }
        return xx < 1e-9 || yy < 1e-9 ? 0 : xy / Math.Sqrt(xx * yy);
    }

    private static double[] Ranks(IEnumerable<double> values)
    {
        var v = values.ToArray();
        var order = Enumerable.Range(0, v.Length).OrderBy(i => v[i]).ToArray();
        var ranks = new double[v.Length];
        for (var i = 0; i < order.Length;)
        {
            var j = i;
            while (j + 1 < order.Length && v[order[j + 1]] == v[order[i]]) j++;
            for (var k = i; k <= j; k++) ranks[order[k]] = (i + j) / 2.0;
            i = j + 1;
        }
        return ranks;
    }
}
