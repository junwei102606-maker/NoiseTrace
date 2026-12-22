using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Evaluation.Locked.Cases;
using NoiseTrace.Evaluation.Locked.Synthesis;

namespace NoiseTrace.Evaluation.Locked.Check;

/// <summary>
/// Renders a case and measures whether its label can be right: every labelled part is audible in the finished recording, no other
/// part is, the readings show what the label claims and nothing more, an ordinary PC is unobtrusive, a second rendering is equal.
/// The hidden parts of the scene are used for that, so this says nothing about whether a program could find out.
/// </summary>
internal static class SoundCheck
{
    internal sealed record Result(IReadOnlyList<string> Problems, string Details);

    /// <summary>Rise of the loudest band caused by a sound, in dB. 3 dB = the sound is as strong as all the rest in that band.</summary>
    private const double Audible = 5, Noticeable = 5.5;

    /// <param name="twice">Also render the case a second time and compare.</param>
    /// <param name="folder">Where the recording is written to, null = nowhere.</param>
    public static Result Run(Draft draft, bool twice, string? folder = null)
    {
        var (c, scene) = draft;
        var problems = new List<string>();
        void Need(bool ok, string what) { if (!ok) problems.Add($"{c.Id}: {what}"); }

        var built = scene.Build();
        var audio = built.Capture();
        var telemetry = scene.Sensors?.Read(built.Pc, built.Random) ?? new TelemetrySeries();
        if (twice)
        {
            var again = c.Render();
            Need(Hash(audio, telemetry) == Hash(again.Audio, again.Telemetry), "a second rendering differs");
        }
        var rate = scene.Mic.SampleRate;

        // ---- recording -------------------------------------------------------------------------------------------------------
        var seconds = audio.Length / (double)rate;
        Need(c.IsSoundOnly ? seconds is >= 8 and <= 61 : seconds is >= 89 and <= 301, $"lasts {seconds:0} s");
        Need(Math.Abs(seconds - scene.Work.Seconds) < 0.1, "recording and script have different lengths");
        Need(audio.All(float.IsFinite), "contains samples that are no numbers");
        var level = 20 * Math.Log10(Buffers.Rms(audio) + 1e-9);
        var overdriven = c.Conditions.Contains("processing:clipping");
        Need(level > -78 && level < (overdriven ? -6 : -12), $"level {level:0} dBFS");
        var clipped = audio.Count(v => Math.Abs(v) > 0.999) / (double)audio.Length;
        Need(clipped < 1e-5 != overdriven, $"clipped share {clipped:0.00000}");

        Segments(scene.Work, seconds, Need);
        Readings(telemetry, seconds, Need);

        var details = new StringBuilder($"{c.Id} {c.Expected} {seconds:0} s {level:0} dBFS");
        if (folder is not null) WaveFile.Write(Path.Combine(folder, c.Id + ".wav"), audio, rate);
        if (c.Kind != EvidenceKind.Simulated)
        {
            var measured = CharacterCheck.Measure(audio, rate);
            details.Append($" | {c.Character} ({c.AlsoAcceptable}) | {measured}");
            foreach (var p in CharacterCheck.Compare(measured, c.Character, c.AlsoAcceptable, !c.IsSoundOnly)) Need(false, p);
        }

        // ---- audibility --------------------------------------------------------------------------------------------------------
        if (c.IsSoundOnly)
        {
            // Every recording that is named in the case has to be audible in the result.
            for (var i = 0; i < scene.Sounds.Count; i++)
            {
                var rise = Rise(audio, built.Capture(k => k != i), rate, scene.Sounds[i].Clicks);
                details.Append($" | {scene.Sounds[i].Name} rise {rise:0.0}");
                Need(rise >= Audible, $"{scene.Sounds[i].Name} is hardly audible ({rise:0.0} dB)");
            }
            return new Result(problems, details.ToString());
        }
        bool InPc(int i) => scene.Sounds[i].Source != NoiseSource.EnvironmentOrExternal;
        bool Labelled(int i) => c.TrueSources.Contains(scene.Sounds[i].Source);
        var expected = c.TrueSources.Concat(c.Expected == ExpectedAnswer.External ? [NoiseSource.EnvironmentOrExternal] : []);
        foreach (var source in expected)
        {
            // Parts that share a recording with another one cannot be taken out of it.
            if (scene.Sounds.All(s => s.Source != source) && scene.Sounds.Any(s => s.With.Any(w => w.Source == source))) continue;
            var rise = Rise(audio, built.Capture(k => scene.Sounds[k].Source != source), rate, scene.Sounds.Any(s => s.Source == source && s.Clicks));
            details.Append($" | {source} rise {rise:0.0}");
            Need(rise >= Audible, $"{source} is hardly audible ({rise:0.0} dB)");
        }
        if (c.Expected != ExpectedAnswer.Nothing && Enumerable.Range(0, scene.Sounds.Count).Any(i => InPc(i) && !Labelled(i)))
        {
            var rise = Rise(audio, built.Capture(k => !InPc(k) || Labelled(k)), rate, false);
            details.Append($" | others in the PC rise {rise:0.0}");
            Need(rise < Noticeable, $"parts without a label are audible ({rise:0.0} dB)");
        }
        var strength = c.TrueSources.Select(source => scene.Sounds.Select((s, i) => (s, i)).Where(x => x.s.Source == source)
            .Select(x => Loudness.Blocks(built.Stems[x.i], 1).Order().ToArray()).Select(l => l[(int)(0.9 * (l.Length - 1))]).DefaultIfEmpty().Max()).ToArray();
        // Clicks and tones are hard to compare, so only clear differences count.
        for (var i = 1; i < strength.Length; i++) Need(strength[i] < strength[i - 1] + 4, $"{c.TrueSources[i]} is louder than {c.TrueSources[i - 1]} but listed after it");
        foreach (var source in c.TrueSources) Need(scene.Sounds.Any(s => s.Source == source || s.With.Any(w => w.Source == source)), $"{source} is labelled but makes no sound");

        if (c.Expected == ExpectedAnswer.Nothing) Unobtrusive(built, audio, rate, details, Need);
        else if (c.Expected is ExpectedAnswer.Source or ExpectedAnswer.Undetermined) Evidence(c, built, telemetry, details, Need);
        return new Result(problems, details.ToString());
    }

    // ---- audibility ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// How much a sound raises the band in which it stands out most, in its better moments: the 85th percentile over time, for
    /// clicks over short windows.
    /// </summary>
    private static double Rise(float[] with, float[] without, int rate, bool clicks)
    {
        var size = clicks ? 1024 : 8192;
        double[][] a = Bands(with, rate, size, clicks ? 1 : 4), b = Bands(without, rate, size, clicks ? 1 : 4);
        var best = new double[a.Length];
        for (var t = 0; t < a.Length; t++)
        {
            for (var k = 0; k < a[t].Length; k++)
            {
                // Bands below the rounding noise of a 16-bit file cannot be heard whatever their ratio is.
                if (a[t][k] < 1e-10) continue;
                best[t] = Math.Max(best[t], 10 * Math.Log10(a[t][k] / Math.Max(b[t][k], 1e-11)));
            }
        }
        Array.Sort(best);
        return best[(int)((clicks ? 0.95 : 0.85) * (best.Length - 1))];
    }

    /// <summary>Power in sixth-octave bands (thirds for short windows) from 70 Hz.</summary>
    private static double[][] Bands(float[] x, int rate, int size, int average)
    {
        var fft = new Fft(size);
        var window = new float[size];
        for (var i = 0; i < size; i++) window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size));
        var edges = new List<int>();
        var ratio = Math.Pow(2, size < 4096 ? 1.0 / 3 : 1.0 / 6);
        for (var f = 70.0; f < rate * 0.46; f *= ratio)
        {
            var bin = (int)Math.Round(f / rate * size);
            if (bin > 0 && (edges.Count == 0 || bin >= edges[^1] + 2)) edges.Add(bin);
        }
        var hop = size / 2;
        var frames = Math.Max(0, (x.Length - size) / hop + 1);
        var rows = new double[(frames + average - 1) / average][];
        float[] re = new float[size], im = new float[size];
        for (var t = 0; t < rows.Length; t++)
        {
            rows[t] = new double[edges.Count - 1];
            var n = 0;
            for (var k = t * average; k < Math.Min(frames, (t + 1) * average); k++, n++)
            {
                for (var i = 0; i < size; i++) { re[i] = x[k * hop + i] * window[i]; im[i] = 0; }
                fft.Forward(re, im);
                for (var e = 0; e < edges.Count - 1; e++)
                    for (var bin = edges[e]; bin < edges[e + 1]; bin++) rows[t][e] += re[bin] * (double)re[bin] + im[bin] * (double)im[bin];
            }
            for (var e = 0; e < rows[t].Length; e++) rows[t][e] *= 16 / 3.0 / size / size / Math.Max(1, n);
        }
        return rows;
    }

    // ---- ordinary PCs ----------------------------------------------------------------------------------------------------------

    private static void Unobtrusive(Built built, float[] audio, int rate, StringBuilder details, Action<bool, string> need)
    {
        var pc = new float[built.Quiet.Length];
        for (var i = 0; i < built.Stems.Length; i++) if (built.Scene.Sounds[i].Source != NoiseSource.EnvironmentOrExternal) Buffers.AddTo(pc, built.Stems[i]);
        var all = (float[])built.Quiet.Clone();
        foreach (var s in built.Stems) Buffers.AddTo(all, s);
        var own = Loudness.Blocks(pc, 5);
        var total = Loudness.Blocks(all, 5);
        Array.Sort(total);
        double loud = own.Max(), change = total[(int)(0.95 * (total.Length - 1))] - total[(int)(0.05 * (total.Length - 1))];
        need(loud < 34.5, $"an ordinary PC with {loud:0} dB(A)");
        need(change < 4.5, $"the level of an ordinary PC changes by {change:0.0} dB");
        var (hz, excess) = Prominence(audio, rate);
        details.Append($" | PC {loud:0} dBA, change {change:0.0} dB, tone {hz:0} Hz {excess:0.0} dB against the limit");
        // The limit marks tones that people call prominent. A few decibels below it nobody remarks on them.
        need(excess < -4, $"an ordinary PC with a tone at {hz:0} Hz, {excess:0.0} dB from prominent");
    }

    /// <summary>
    /// The most prominent tone by the tone-to-noise method of ECMA-418-1, relative to its limit (8 dB from 1 kHz up, more below).
    /// Taken as the median over stretches of five seconds.
    /// </summary>
    private static (double Hz, double Db) Prominence(float[] x, int rate)
    {
        const int size = 16384;
        var fft = new Fft(size);
        var perStretch = Math.Max(1, 5 * rate / (size / 2));
        float[] re = new float[size], im = new float[size];
        var stretches = new List<double[]>();
        for (var start = 0; start + size + (perStretch - 1) * size / 2 <= x.Length; start += perStretch * size / 2)
        {
            var p = new double[size / 2];
            for (var k = 0; k < perStretch; k++)
            {
                for (var i = 0; i < size; i++) { re[i] = x[start + k * size / 2 + i] * (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size)); im[i] = 0; }
                fft.Forward(re, im);
                for (var i = 0; i < p.Length; i++) p[i] += re[i] * (double)re[i] + im[i] * (double)im[i];
            }
            stretches.Add(p);
        }
        double bestHz = 0, best = -99;
        for (var bin = (int)(100.0 / rate * size); bin < size * 0.42; bin++)
        {
            var values = new List<double>();
            foreach (var p in stretches)
            {
                if (p[bin] < p[bin - 1] || p[bin] < p[bin + 1]) { values.Add(-99); continue; }
                var f = bin * (double)rate / size;
                var width = 25 + 75 * Math.Pow(1 + 1.4 * f * f / 1e6, 0.69);
                int from = Math.Max(1, (int)((f - width / 2) / rate * size)), to = Math.Min(p.Length - 1, (int)((f + width / 2) / rate * size) + 1);
                double tone = 0, noise = 0;
                for (var i = from; i <= to; i++) if (Math.Abs(i - bin) <= 2) tone += p[i]; else noise += p[i];
                var floor = noise / Math.Max(1, to - from - 4);
                tone -= 5 * floor;
                noise = floor * (to - from + 1);
                values.Add(tone <= 0 ? -99 : 10 * Math.Log10(tone / noise) - (f >= 1000 ? 8 : 8 + 8.33 * Math.Log10(1000 / f)));
            }
            values.Sort();
            // Neighbouring stretches may put the peak one bin aside, so a tone does not have to win in all of them.
            var typical = values[(int)(0.7 * (values.Count - 1))];
            if (typical > best) (bestHz, best) = (bin * (double)rate / size, typical);
        }
        return (bestHz, best);
    }

    // ---- readings --------------------------------------------------------------------------------------------------------------

    private static void Segments(Script script, double seconds, Action<bool, string> need)
    {
        var segments = script.Segments();
        need(script.Test is null == (segments.Count == 0), "guided test without phases or the other way round");
        var end = 0.0;
        foreach (var s in segments)
        {
            need(s.Start > end + 2.9, "a phase starts without settling time");
            need(s.End > s.Start && s.End <= seconds + 0.05, "a phase ends outside the recording");
            end = s.End;
        }
    }
    private static void Readings(TelemetrySeries t, double seconds, Action<bool, string> need)
    {
        if (t.Sensors.Count == 0) return;
        need(t.Sensors.Select(s => s.Id).Distinct().Count() == t.Sensors.Count, "two readings with the same id");
        need(t.Time.Zip(t.Time.Skip(1)).All(p => p.Second > p.First), "times of the readings do not grow");
        need(t.Time[^1] <= seconds && t.Time[^1] > seconds - 13, "readings do not cover the recording");
        for (var i = 0; i < t.Sensors.Count; i++)
        {
            var s = t.Sensors[i];
            need(t.Values[i].Length == t.Count, $"{s.Id} has another number of values");
            var v = t.Values[i].Where(float.IsFinite).ToArray();
            if (v.Length == 0) { need(s.Role == SensorRole.FrameRate, $"{s.Id} has no value at all"); continue; }
            var (low, high) = s.Kind switch
            {
                SensorKind.Load or SensorKind.FanPercent or SensorKind.Level => (0, 100),
                SensorKind.Temperature => (18, 102),
                SensorKind.Power => s.Role == SensorRole.BatteryRate ? (-260, 110) : (0, 900),
                SensorKind.Clock => (100, 8000),
                SensorKind.FanRpm => (0, 6000),
                SensorKind.Voltage => (0.5, 1.6),
                SensorKind.DataMegabytes => (0, 48000),
                SensorKind.Throughput => (0, 300),
                SensorKind.FrameRate => (5, 4000),
                SensorKind.State => (0, 1),
                _ => (double.MinValue, double.MaxValue),
            };
            need(v.Min() >= low && v.Max() <= high, $"{s.Id} between {v.Min()} and {v.Max()}");
        }
    }

    // ---- does the label follow from the readings? ------------------------------------------------------------------------------

    /// <summary>Readings that stand for a part, and the part.</summary>
    private static readonly (NoiseSource Part, string Family, SensorRole[] Roles)[] Families =
    [
        (NoiseSource.GpuElectronics, "gpu", [SensorRole.GpuPower, SensorRole.GpuLoad, SensorRole.FrameRate]),
        (NoiseSource.CpuPowerDelivery, "cpu", [SensorRole.CpuPower, SensorRole.CpuLoad]),
        (NoiseSource.PowerSupplyElectronics, "system", [SensorRole.SystemPower]),
        (NoiseSource.ChargerOrAdapter, "ac", [SensorRole.AcOnline, SensorRole.BatteryRate]),
        (NoiseSource.GpuFan, "gpu-fan", [SensorRole.GpuFanRpm, SensorRole.GpuFanPercent]),
        (NoiseSource.CpuFan, "cpu-fan", [SensorRole.CpuFanRpm]),
        (NoiseSource.CaseFan, "case-fan", [SensorRole.CaseFanRpm]),
        (NoiseSource.Pump, "pump", [SensorRole.PumpRpm]),
        (NoiseSource.HardDisk, "disk", [SensorRole.DiskActivity]),
        (NoiseSource.PowerSupplyFan, "psu-fan", []),
    ];

    private static void Evidence(EvaluationCase c, Built built, TelemetrySeries telemetry, StringBuilder details, Action<bool, string> need)
    {
        foreach (var (i, s) in built.Scene.Sounds.SelectMany((s, i) => s.With.Select(w => (i, s with { Name = $"{w.Driver} in {s.Name}", Source = w.Source, Driver = w.Driver })).Prepend((i, s))))
        {
            if (!c.TrueSources.Contains(s.Source)) continue;
            var family = Families.FirstOrDefault(f => f.Part == s.Source);
            if (family.Roles is null) continue;
            var sound = Loudness.Blocks(built.Stems[i], 1);
            var top = sound.Order().ElementAt((int)(0.95 * (sound.Length - 1)));
            for (var k = 0; k < sound.Length; k++) sound[k] = Math.Max(sound[k], top - 14);
            // A rotor that passes a resonance is not loudest at its highest speed; its pitch still follows the speed.
            if (family.Family.EndsWith("fan", StringComparison.Ordinal) || family.Family == "pump")
                for (var k = 0; k < sound.Length; k++) sound[k] = (float)built.Pc[s.Driver!.Value].At(k + 0.5);
            // Clicks and head movements are short; whether there are any at all matters, not every single one.
            var brief = family.Family == "disk";
            if (brief) sound = Hold(sound);
            // Only what happened while the part was being read counts.
            var read = Enumerable.Range(0, telemetry.Sensors.Count).Where(k => family.Roles.Contains(telemetry.Sensors[k].Role)).ToArray();
            var changes = Changes(read.Length == 0 ? sound : [.. sound.Where((_, second) => Enumerable.Range(0, telemetry.Count).Any(p =>
                Math.Abs(telemetry.Time[p] - second - 0.5) <= 3 && read.Any(k => float.IsFinite(telemetry.Values[k][p]))))]);
            double own = 0, other = 0;
            var rival = "";
            for (var k = 0; k < telemetry.Sensors.Count; k++)
            {
                var d = telemetry.Sensors[k];
                var isOwn = family.Roles.Contains(d.Role) || (s.Source == NoiseSource.PowerSupplyFan && d.Id == "lhm/psu0/fan");
                var isRival = !isOwn && Families.Any(f => f.Roles.Contains(d.Role));
                if (!isOwn && !isRival) continue;
                var r = Match(sound, telemetry, k, brief);
                if (isOwn) own = Math.Max(own, r);
                else if (r > other) (other, rival) = (r, d.Id);
            }
            details.Append($" | {s.Name} changes {changes}, own {own:0.00}, next {other:0.00} {rival}");
            // The pitch of a rotor follows its speed all the time, so it needs fewer changes than a sound that is only on or off.
            var clear = own >= 0.6 && own >= other + (own > 0.85 ? 0.05 : 0.1) && changes >= (family.Family.EndsWith("fan", StringComparison.Ordinal) ? 2 : 3);
            if (c.Expected == ExpectedAnswer.Undetermined) need(!clear, $"{s.Name} looks determinable (own {own:0.00}, next {other:0.00}, {changes} changes)");
            else if (c.AcceptableSources.Contains(s.Source) && changes > 0)
                need(clear, $"{s.Name} may be named, but the readings show it weakly (own {own:0.00}, next {other:0.00} {rival}, {changes} changes)");
            else if (c.Kind == EvidenceKind.Hybrid) need(!clear, $"{s.Name} may not be named, but the readings show it (own {own:0.00}, next {other:0.00} {rival}, {changes} changes)");
        }
    }

    /// <summary>Largest value within three seconds before and after.</summary>
    private static float[] Hold(float[] x, double interval = 1)
    {
        var reach = (int)Math.Round(3 / interval);
        return [.. x.Select((_, i) => x[Math.Max(0, i - reach)..Math.Min(x.Length, i + reach + 1)].Max())];
    }

    /// <summary>How often a quantity goes from its low to its high state or back.</summary>
    private static int Changes(float[] x)
    {
        var s = x.Order().ToArray();
        double low = s[(int)(0.05 * (s.Length - 1))], high = s[(int)(0.95 * (s.Length - 1))];
        if (high - low < 1e-3 + 0.02 * Math.Abs(high)) return 0;
        var up = x[0] > (low + high) / 2;
        var n = 0;
        foreach (var v in x)
        {
            var p = (v - low) / (high - low);
            if (up ? p < 0.35 : p > 0.65) { up = !up; n++; }
        }
        return n;
    }

    /// <summary>Largest rank correlation between a sound (per second) and a reading for delays up to five seconds, whatever its sign.</summary>
    private static double Match(float[] sound, TelemetrySeries t, int sensor, bool hold)
    {
        var best = 0.0;
        var values = hold ? Hold(t.Values[sensor], (t.Time[^1] - t.Time[0]) / Math.Max(1, t.Count - 1)) : t.Values[sensor];
        for (var lag = -1; lag <= 5; lag++)
        {
            var a = new List<double>();
            var b = new List<double>();
            for (var i = 0; i < t.Count; i++)
            {
                var at = (int)(t.Time[i] - 0.5) - lag;
                if (at < 0 || at >= sound.Length || !float.IsFinite(values[i])) continue;
                a.Add(sound[at]);
                b.Add(values[i]);
            }
            if (a.Count < 12) continue;
            var r = Math.Abs(Pearson(Ranks(a), Ranks(b)));
            var linear = Math.Abs(Pearson([.. a], [.. b]));
            best = Math.Max(best, Math.Max(r, linear));
        }
        return best;
    }

    private static double[] Ranks(List<double> v)
    {
        var order = Enumerable.Range(0, v.Count).OrderBy(i => v[i]).ToArray();
        var ranks = new double[v.Count];
        for (var i = 0; i < order.Length;)
        {
            var j = i;
            while (j < order.Length && v[order[j]] == v[order[i]]) j++;
            for (var k = i; k < j; k++) ranks[order[k]] = (i + j - 1) / 2.0;
            i = j;
        }
        return ranks;
    }

    private static double Pearson(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            ab += (a[i] - ma) * (b[i] - mb);
            aa += (a[i] - ma) * (a[i] - ma);
            bb += (b[i] - mb) * (b[i] - mb);
        }
        return aa < 1e-12 || bb < 1e-12 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    private static string Hash(float[] audio, TelemetrySeries t)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(MemoryMarshal.AsBytes(audio.AsSpan()));
        sha.AppendData(MemoryMarshal.AsBytes(t.Time.AsSpan()));
        foreach (var v in t.Values) sha.AppendData(MemoryMarshal.AsBytes(v.AsSpan()));
        return Convert.ToHexString(sha.GetHashAndReset());
    }
}
