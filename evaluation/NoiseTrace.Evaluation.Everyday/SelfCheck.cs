using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Everyday;

/// <summary>
/// Checks that the cases are what their labels say, by hearing and arithmetic only; the analysis of NoiseTrace is not involved.
/// Without arguments all cases are checked. "--dump folder id id ..." writes sound and readings of some cases.
/// </summary>
/// <remarks>
/// What counts as "nobody would complain" and "clearly noticeable" was fixed before the first measurement:
/// a tone is judged by its audibility as in ISO 1996-2 annex C (tone level above the level at which the noise of its critical band
/// hides it), extended by the threshold of hearing. That standard gives no penalty up to 4 dB. Ordinary PCs have to stay below
/// that even when the recording is played 15 dB louder than it was; complaints have to reach at least 7 dB at natural level.
/// Knocks are judged by how far they move a sound level meter (A, fast): up to 5 dB for ordinary PCs, 7 dB and more for complaints.
/// The upper limit for complaints (they are meant to be moderate) was lowered to 16.5 dB after the first run of this check.
/// </remarks>
internal static class SelfCheck
{
    private const double Replay = 15, PenaltyFree = 4, Noticeable = 7, TooLoud = 16.5, KnockFree = 5, Loudest = 46;

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args is ["--dump", var folder, .. var ids]) return Dump(folder, ids);

        var problems = new ConcurrentBag<string>();
        var lines = new ConcurrentDictionary<string, string>();
        var changes = new ConcurrentBag<(bool Ordinary, string Role, double Spread)>();
        var cases = EverydayCases.Load();
        var again = EverydayCases.Load();
        var entries = EverydayCases.All();
        CheckList(cases, problems);
        Parallel.For(0, cases.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var item = cases[i];
            void Problem(string text) => problems.Add($"{item.Id}: {text}");
            var recording = item.Render();
            if (Fingerprint(recording) != Fingerprint(again[i].Render())) Problem("rendering is not repeatable");
            var line = new StringBuilder($"{item.Id} {item.Expected,-12} {recording.Audio.Length / recording.SampleRate,3} s");
            CheckRecording(recording, line, Problem);
            foreach (var (role, spread) in Spreads(recording.Telemetry)) changes.Add((item.Expected == ExpectedAnswer.Nothing, role, spread));
            var parts = entries[i].Entry.Scene().Compose();
            if (item.Expected == ExpectedAnswer.Nothing) CheckOrdinary(parts, recording.SampleRate, line, Problem);
            else CheckNoise(item, parts, recording, line, Problem);
            lines[item.Id] = line.ToString();
        });
        foreach (var (_, line) in lines.OrderBy(x => x.Key, StringComparer.Ordinal)) Console.WriteLine(line);
        Console.WriteLine();
        foreach (var group in cases.GroupBy(c => (c.Expected, c.Group)).OrderBy(g => g.Key)) Console.WriteLine($"{group.Key.Expected} / {group.Key.Group}: {group.Count()}");
        Console.WriteLine("Spread of the readings, median over the cases, ordinary | with a noise:");
        foreach (var role in changes.GroupBy(c => c.Role).OrderBy(g => g.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {role.Key,-14} {Track.Quantile(role.Where(x => x.Ordinary).Select(x => x.Spread), 0.5),7:0.0} | {Track.Quantile(role.Where(x => !x.Ordinary).Select(x => x.Spread), 0.5),7:0.0}");
        Console.WriteLine();
        foreach (var problem in problems.Order(StringComparer.Ordinal)) Console.WriteLine("PROBLEM " + problem);
        Console.WriteLine(problems.IsEmpty ? $"All {cases.Count} cases are as they should be." : $"{problems.Count} problems.");
        return problems.IsEmpty ? 0 : 1;
    }

    private static void CheckList(IReadOnlyList<EvaluationCase> cases, ConcurrentBag<string> problems)
    {
        void Must(bool ok, string text) { if (!ok) problems.Add("list: " + text); }
        Must(cases.Select(c => c.Id).Distinct().Count() == cases.Count, "ids are not unique");
        Must(cases.Select(c => c.Description).Distinct().Count() == cases.Count, "descriptions are not unique");
        Must(cases.Take(64).Count(c => c.Expected == ExpectedAnswer.Nothing) == 40, "not 40 ordinary PCs");
        Must(cases.Take(64).Count(c => c.Expected == ExpectedAnswer.Source) == 16 && cases.Take(64).Count(c => c.Expected == ExpectedAnswer.Undetermined) == 8, "not 16 + 8 noisy PCs");
        Must(cases.Skip(64).Count(c => c.TrueSources is [NoiseSource.HardDisk, ..] && c.Expected == ExpectedAnswer.Source) == 20 && cases.Count == 94, "not 20 + 10 cases around disks");
        Must(cases.Count(c => c.Expected == ExpectedAnswer.Nothing && c.Conditions.Contains("guided")) == 8, "not 8 guided tests of ordinary PCs");
        foreach (var c in cases)
        {
            var quiet = c.Expected is ExpectedAnswer.Nothing;
            Must(quiet == (c.Character == SoundCharacter.None), c.Id + ": character");
            Must(!quiet || (c.TrueSources.Count == 0 && c.AcceptableSources.Count == 0 && c.Group == CaseGroup.Normal), c.Id + ": sources of an ordinary PC");
            Must(c.Expected != ExpectedAnswer.Source || (c.TrueSources.Count > 0 && c.TrueSources.All(c.AcceptableSources.Contains)), c.Id + ": source not acceptable");
            Must((c.Expected == ExpectedAnswer.Undetermined) == (c.PlausibleParts.Count > 1), c.Id + ": plausible parts");
        }
    }

    private static string Fingerprint(CaseRecording recording)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes<float>(recording.Audio));
        hash.AppendData(MemoryMarshal.AsBytes<double>(recording.Telemetry.Time));
        foreach (var values in recording.Telemetry.Values) hash.AppendData(MemoryMarshal.AsBytes<float>(values));
        hash.AppendData(Encoding.UTF8.GetBytes(string.Join('|', recording.Telemetry.Sensors) + string.Join('|', recording.Segments)));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void CheckRecording(CaseRecording recording, StringBuilder line, Action<string> problem)
    {
        var (audio, rate, telemetry) = (recording.Audio, recording.SampleRate, recording.Telemetry);
        var seconds = audio.Length / (double)rate;
        var peak = audio.Max(Math.Abs);
        var rms = Math.Sqrt(audio.Average(x => x * (double)x));
        line.Append($"  {20 * Math.Log10(rms * Math.Sqrt(2)),6:0.0} dBFS, peak {20 * Math.Log10(peak),6:0.0}");
        if (peak > 0.98) problem("clipping");
        if (rms < 2e-5 || audio.Any(float.IsNaN)) problem("no usable sound");
        if (seconds is < 90 or > 300) problem("length");

        if (telemetry.Values.Length != telemetry.Sensors.Count || telemetry.Values.Any(v => v.Length != telemetry.Count)) problem("readings do not fit together");
        if (telemetry.Sensors.Select(s => s.Id).Distinct().Count() != telemetry.Sensors.Count) problem("sensor ids");
        if (telemetry.Sensors.Any(s => s.Origin != DataOrigin.Simulated)) problem("origin of a sensor");
        var steps = telemetry.Time.Skip(1).Zip(telemetry.Time, (b, a) => b - a).ToArray();
        if (steps.Min() < 0.45 || steps.Max() > 2.1 || telemetry.Time[0] > 1 || telemetry.Time[^1] < seconds - 2.2) problem("times of the readings");
        for (var s = 0; s < telemetry.Sensors.Count; s++)
        {
            var sensor = telemetry.Sensors[s];
            var values = telemetry.Values[s].Where(v => !float.IsNaN(v)).ToArray();
            var (low, high) = sensor.Kind switch
            {
                SensorKind.Load or SensorKind.FanPercent or SensorKind.Level => (0, 100), SensorKind.Temperature => (20, 95), SensorKind.Clock => (200, 5500),
                SensorKind.FanRpm => (0, 5200), SensorKind.Power => sensor.Role == SensorRole.BatteryRate ? (-200.0, 100.0) : (0.5, 360.0), SensorKind.State => (0, 1),
                SensorKind.Throughput => (0, 1000), _ => (0.0, 1e6),
            };
            if (values.Length < 0.97 * telemetry.Count || values.Min() < low || values.Max() > high) problem($"values of {sensor.Id}: {values.Min()} to {values.Max()}");
            if (sensor.Unit != SensorDescriptor.UnitFor(sensor.Kind)) problem("unit of " + sensor.Id);
        }
        if (recording.Segments.Count > 0 && (recording.Segments.Any(s => s.Start < 0 || s.End > seconds || s.Duration < 10) || recording.Segments.GroupBy(s => s.Condition).Any(g => g.Count() < 3))) problem("steps of the guided test");
    }

    private static IEnumerable<(string, double)> Spreads(TelemetrySeries telemetry)
    {
        for (var i = 0; i < telemetry.Sensors.Count; i++)
            if (telemetry.Sensors[i].Role is SensorRole.CpuLoad or SensorRole.GpuLoad or SensorRole.CpuPower or SensorRole.GpuPower or SensorRole.CpuFanRpm or SensorRole.GpuFanRpm or SensorRole.DiskActivity)
            {
                var values = telemetry.Values[i].Where(v => !float.IsNaN(v)).Select(v => (double)v).ToArray();
                var mean = values.Average();
                yield return (telemetry.Sensors[i].Role.ToString(), Math.Sqrt(values.Average(v => (v - mean) * (v - mean))));
            }
    }

    private static void CheckOrdinary(Scene.Parts parts, int rate, StringBuilder line, Action<string> problem)
    {
        var tones = Windows(parts.Steady.Length, rate, 4).Select(at => Strongest(Spectrum(parts.Steady, rate, at, 4, parts.Scale), rate)).ToArray();
        var worst = tones.MaxBy(t => t.Above);
        var usual = Track.Quantile(tones.Select(t => t.Above), 0.95);
        var level = LevelFast(parts.Steady, rate, parts.Scale);
        var jumps = Track.Quantile(Jumps(level, level, rate), 0.99);
        var loudest = Track.Quantile(level, 0.95);
        line.Append($"  tone {usual,5:0.0} (worst {worst.Above,5:0.0} at {worst.Hz,5:0} Hz), knocks {jumps,4:0.0} dB, {Track.Quantile(level, 0.1):0.0} to {loudest:0.0} dBA");
        if (usual > PenaltyFree || worst.Above > PenaltyFree + 2) problem($"a tone stands out: {usual:0.0} dB, worst {worst.Above:0.0} dB at {worst.Hz:0} Hz");
        if (jumps > KnockFree) problem($"knocks stand out: {jumps:0.0} dB");
        if (loudest > Loudest) problem($"too loud for an ordinary PC: {loudest:0.0} dBA");
    }

    private static void CheckNoise(EvaluationCase item, Scene.Parts parts, CaseRecording recording, StringBuilder line, Action<string> problem)
    {
        var rate = recording.SampleRate;
        var quiet = LevelFast(parts.Steady, rate, parts.Scale);
        foreach (var part in parts.Troubles)
        {
            var knocks = part.Hz.Length == 0;
            line.Append($"  {part.Trouble.Sort}");
            if (knocks)
            {
                var both = new float[parts.Steady.Length];
                for (var i = 0; i < both.Length; i++) both[i] = parts.Steady[i] + part.Sound[i];
                var jumps = Jumps(LevelFast(both, rate, parts.Scale), quiet, rate);
                // Peaks in every second in which the drive works (or, for other knocks, in which something can be heard).
                var perSecond = rate / 512.0;
                var peaks = Enumerable.Range(0, (int)(jumps.Length / perSecond) - 1).Where(s => part.Trouble.Sort != Sort.Chatter || Track.Mean(part.On, s, s + 1) > 0.3)
                    .Select(s => Enumerable.Range((int)(s * perSecond), (int)perSecond).Max(k => jumps[k])).ToArray();
                if (part.Trouble.Sort != Sort.Chatter) peaks = [.. peaks.Where(p => p > 4)];
                var typical = Track.Quantile(peaks, 0.5);
                line.Append($" {typical,4:0.0} dB in {peaks.Length} s");
                if (typical < Noticeable || typical > TooLoud || peaks.Length < 8) problem($"{part.Trouble.Sort}: {typical:0.0} dB in {peaks.Length} s");
            }
            else
            {
                var top = part.On.Max();
                var above = new List<double>();
                foreach (var at in Windows(part.Sound.Length, rate, 2))
                {
                    var seconds = at / (double)rate;
                    if (Track.Mean(part.On, seconds, seconds + 2) < top - 9) continue;
                    double[] tone = Spectrum(part.Sound, rate, at, 2, parts.Scale), rest = Spectrum(parts.Steady, rate, at, 2, parts.Scale);
                    var hz = Track.Mean(part.Hz, seconds, seconds + 2);
                    above.Add(part.Trouble.Partials.Select(p => p.Ratio).Prepend(1).Max(r => Hearing.Db(Band(tone, rate, hz * r)) - Hearing.Masked(hz * r, Hearing.Db(Band(rest, rate, hz * r)))));
                }
                double typical = Track.Quantile(above, 0.5), weak = Track.Quantile(above, 0.2);
                line.Append($" {typical,4:0.0} dB (weak moments {weak:0.0}) in {2 * above.Count} s");
                if (weak < Noticeable - 1.5 || typical < Noticeable || typical > TooLoud || above.Count < 8) problem($"{part.Trouble.Sort} at {part.Hz.Max():0} Hz: {typical:0.0} dB, weak moments {weak:0.0}, {above.Count} windows");
            }
        }
        CheckReadings(item, parts, recording, line, problem);
    }

    /// <summary>Does the noise go with the reading of its part, several times, and not as well with another one?</summary>
    private static void CheckReadings(EvaluationCase item, Scene.Parts parts, CaseRecording recording, StringBuilder line, Action<string> problem)
    {
        var telemetry = recording.Telemetry;
        var part = parts.Troubles[0];
        var level = part.Trouble.Sort is Sort.Chatter or Sort.Raps or Sort.Ticks or Sort.Parking ? LevelFast(part.Sound, recording.SampleRate, parts.Scale) : [];
        var floor = level.Length == 0 ? 0 : Track.Quantile(LevelFast(parts.Steady, recording.SampleRate, parts.Scale), 0.5) - 10;
        double Sound(double t)
        {
            var from = Math.Max(0, t - 1);
            if (part.Trouble.Sort == Sort.Drone) return Track.Mean(part.Hz, from, t);
            if (level.Length == 0) return Math.Max(-20, Track.Mean(part.On, from, t));
            var step = recording.SampleRate / 512.0;
            return Math.Max(floor, Enumerable.Range((int)(from * step), (int)step + 1).Where(k => k < level.Length).Max(k => level[k]));
        }
        var sound = telemetry.Time.Select(Sound).ToArray();
        double Rank(int sensor) => Spearman(sound, [.. telemetry.Values[sensor].Select(v => (double)v)]);
        var ranks = Enumerable.Range(0, telemetry.Sensors.Count).Where(i => telemetry.Sensors[i].Role is not (SensorRole.MemoryLoad or SensorRole.BatteryLevel or SensorRole.MotherboardTemperature or SensorRole.GpuMemoryUsed)).ToDictionary(i => i, Rank);
        var steady = sound.Max() - sound.Min() < 1e-6;

        if (item.Expected == ExpectedAnswer.Source)
        {
            SensorRole[] own = part.Trouble.Part switch
            {
                NoiseSource.GpuElectronics => [SensorRole.GpuPower], NoiseSource.CpuPowerDelivery => [SensorRole.CpuPower], NoiseSource.GpuFan => [SensorRole.GpuFanRpm], NoiseSource.CpuFan => [SensorRole.CpuFanRpm],
                NoiseSource.CaseFan => [SensorRole.CaseFanRpm], NoiseSource.Pump => [SensorRole.PumpRpm], NoiseSource.ChargerOrAdapter => [SensorRole.AcOnline], _ => [SensorRole.DiskActivity, SensorRole.DiskThroughput],
            };
            var drive = part.Trouble.Drive >= 0 ? part.Trouble.Drive : Array.FindIndex(parts.Run.Pc.Drives, d => d.Turns > 0);
            var isDisk = part.Trouble.Part == NoiseSource.HardDisk;
            var sensor = ranks.Keys.Where(i => own.Contains(telemetry.Sensors[i].Role) && (!isDisk || telemetry.Sensors[i].HardwareIndex == drive)).DefaultIfEmpty(-1).First();
            if (sensor < 0) { problem("the reading of the part is missing"); return; }
            var together = Together(telemetry.Time, sound, [.. telemetry.Values[sensor].Select(v => (double)v)]);
            line.Append($"; goes with {telemetry.Sensors[sensor].Id} {ranks[sensor]:0.00}, {together} changes together");
            if (ranks[sensor] < 0.6 || together < 4) problem($"does not go with its reading: {ranks[sensor]:0.00}, {together} changes");
            // Whatever may switch electronics or click must be told apart by its times. Fans are told apart by the pitch itself.
            if (part.Trouble.Sort is Sort.Drone or Sort.Hum || part.Trouble.WithCharger) return;
            SensorRole[] others = part.Trouble.Part switch
            {
                NoiseSource.GpuElectronics => [SensorRole.CpuLoad, SensorRole.CpuPower, SensorRole.DiskActivity], NoiseSource.CpuPowerDelivery => [SensorRole.GpuLoad, SensorRole.GpuPower, SensorRole.DiskActivity],
                _ => [SensorRole.CpuLoad, SensorRole.CpuPower, SensorRole.GpuLoad, SensorRole.GpuPower, SensorRole.DiskActivity],
            };
            var rival = ranks.Where(r => others.Contains(telemetry.Sensors[r.Key].Role) && !(isDisk && telemetry.Sensors[r.Key].Hardware == HardwareKind.Storage && telemetry.Sensors[r.Key].HardwareIndex == drive)).OrderByDescending(r => Math.Abs(r.Value)).FirstOrDefault();
            line.Append($", next {telemetry.Sensors[rival.Key].Id} {rival.Value:0.00}");
            if (Math.Abs(rival.Value) > 0.5 || Math.Abs(rival.Value) > ranks[sensor] - 0.2) problem($"goes as well with {telemetry.Sensors[rival.Key].Id}: {rival.Value:0.00}");
            return;
        }
        if (steady) { line.Append("; never changes"); return; }
        var best = ranks.Where(r => !double.IsNaN(r.Value)).MaxBy(r => Math.Abs(r.Value));
        line.Append($"; best reading {telemetry.Sensors[best.Key].Id} {best.Value:0.00}");
        if (item.Expected == ExpectedAnswer.External && Math.Abs(best.Value) > 0.35) problem($"a sound from outside goes with {telemetry.Sensors[best.Key].Id}: {best.Value:0.00}");
    }

    private static double Spearman(double[] a, double[] b)
    {
        var use = Enumerable.Range(0, a.Length).Where(i => !double.IsNaN(a[i]) && !double.IsNaN(b[i])).ToArray();
        double[] x = Ranks([.. use.Select(i => a[i])]), y = Ranks([.. use.Select(i => b[i])]);
        double mx = x.Average(), my = y.Average(), xy = 0, xx = 0, yy = 0;
        for (var i = 0; i < x.Length; i++) (xy, xx, yy) = (xy + (x[i] - mx) * (y[i] - my), xx + (x[i] - mx) * (x[i] - mx), yy + (y[i] - my) * (y[i] - my));
        return xx * yy > 0 ? xy / Math.Sqrt(xx * yy) : double.NaN;

        static double[] Ranks(double[] values)
        {
            var order = Enumerable.Range(0, values.Length).OrderBy(i => values[i]).ToArray();
            var ranks = new double[values.Length];
            for (var i = 0; i < order.Length;)
            {
                var j = i;
                while (j + 1 < order.Length && values[order[j + 1]] == values[order[i]]) j++;
                for (var k = i; k <= j; k++) ranks[order[k]] = (i + j) / 2.0;
                i = j + 1;
            }
            return ranks;
        }
    }

    /// <summary>How often the reading changes between low and high and the sound does the same within a few seconds.</summary>
    private static int Together(double[] time, double[] sound, double[] reading)
    {
        List<(double Time, bool High)> a = Switches(reading), b = Switches(sound);
        return a.Count(x => b.Any(y => y.High == x.High && Math.Abs(y.Time - x.Time) < 6));

        List<(double, bool)> Switches(double[] values)
        {
            var usable = values.Where(v => !double.IsNaN(v)).ToArray();
            double low = Track.Quantile(usable, 0.1), high = Track.Quantile(usable, 0.9);
            var result = new List<(double, bool)>();
            bool? state = null;
            for (var i = 0; i < values.Length; i++)
            {
                bool? now = values[i] > low + 0.65 * (high - low) ? true : values[i] < low + 0.35 * (high - low) ? false : null;
                if (now is null || now == state) continue;
                if (state is not null) result.Add((time[i], now.Value));
                state = now;
            }
            return result;
        }
    }

    private static IEnumerable<int> Windows(int samples, int rate, double seconds)
    {
        for (var at = 0; at + seconds * rate <= samples; at += (int)(seconds * rate)) yield return at;
    }

    private const int Size = 16384;

    /// <summary>Power density per bin (reference pressure squared per hertz), averaged over some seconds.</summary>
    private static double[] Spectrum(float[] sound, int rate, int start, double seconds, double scale)
    {
        var result = new double[Size / 2 + 1];
        float[] re = new float[Size], im = new float[Size];
        var count = 0;
        for (var at = start; at + Size <= start + seconds * rate; at += Size / 2, count++)
        {
            for (var i = 0; i < Size; i++)
            {
                re[i] = sound[at + i] * (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size));
                im[i] = 0;
            }
            Fourier.Transform(re, im);
            for (var k = 0; k < result.Length; k++) result[k] += re[k] * (double)re[k] + im[k] * (double)im[k];
        }
        var norm = 2 / (rate * 0.375 * Size * count * scale * scale);
        for (var k = 0; k < result.Length; k++) result[k] *= norm;
        return result;
    }

    private static double Band(double[] spectrum, int rate, double hz)
    {
        double bin = rate / (double)Size, width = Hearing.CriticalBand(hz), sum = 0;
        for (var k = Math.Max(3, (int)((hz - width / 2) / bin)); k <= Math.Min(spectrum.Length - 1, (int)((hz + width / 2) / bin) + 1); k++) sum += spectrum[k] * bin;
        return sum;
    }

    /// <summary>The most audible tone of a spectrum: every narrow peak against the rest of its critical band, for loud replay.</summary>
    private static (double Hz, double Above) Strongest(double[] spectrum, int rate)
    {
        var bin = rate / (double)Size;
        int first = (int)(40 / bin), last = (int)(16000 / bin);
        // Peaks are cut out of the noise by comparing every bin with the middle value of its neighbourhood.
        var around = new double[spectrum.Length];
        var sorted = new double[41];
        for (var k = 4; k < spectrum.Length - 21; k++)
        {
            var from = Math.Max(3, k - 20);
            Array.Copy(spectrum, from, sorted, 0, 41);
            Array.Sort(sorted);
            // At the lower end the noise is steep; there the middle value of the closer neighbours is the better one.
            around[k] = k * bin < 150 ? Math.Min(sorted[20], Math.Max(spectrum[Math.Max(3, k - 6)], spectrum[k + 6])) : sorted[20];
        }
        var isTone = new bool[spectrum.Length];
        for (var k = first; k < last; k++)
        {
            if (spectrum[k] < 3.5 * around[k]) continue;
            isTone[k] = true;
            for (var j = k + 1; j < k + 8 && spectrum[j] > 1.6 * around[j]; j++) isTone[j] = true;
            for (var j = k - 1; j > k - 8 && spectrum[j] > 1.6 * around[j]; j--) isTone[j] = true;
        }
        (double Hz, double Above) best = (0, -20);
        for (var k = first; k < last; k++)
        {
            if (!isTone[k] || spectrum[k] < spectrum[k - 1] || spectrum[k] < spectrum[k + 1]) continue;
            var hz = k * bin;
            var width = Hearing.CriticalBand(hz);
            double tone = 0, noise = 0;
            var bins = 0;
            for (var j = Math.Max(3, (int)((hz - width / 2) / bin)); j <= Math.Min(spectrum.Length - 22, (int)((hz + width / 2) / bin)); j++)
            {
                if (isTone[j]) tone += Math.Max(0, spectrum[j] - around[j]) * bin;
                else (noise, bins) = (noise + spectrum[j], bins + 1);
            }
            if (bins == 0) continue;
            var above = Hearing.Db(tone) - Hearing.Masked(hz, Hearing.Db(noise / bins * width), Replay);
            if (above > best.Above) best = (hz, above);
        }
        return best;
    }

    /// <summary>A sound level meter: A-weighted, time constant 125 ms, one value per 512 samples.</summary>
    private static double[] LevelFast(float[] sound, int rate, double scale)
    {
        const int size = 1024, hop = 512;
        var weight = new double[size / 2 + 1];
        for (var k = 1; k < weight.Length; k++) weight[k] = Hearing.Power(Hearing.AWeight(k * rate / (double)size)) * 2 / (0.375 * size * (double)size * scale * scale);
        var window = new float[size];
        for (var i = 0; i < size; i++) window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size));
        var result = new double[sound.Length / hop - 1];
        float[] re = new float[size], im = new float[size];
        var power = 0.0;
        var keep = Math.Exp(-hop / (0.125 * rate));
        for (var t = 0; t < result.Length; t++)
        {
            for (var i = 0; i < size; i++) (re[i], im[i]) = (sound[t * hop + i] * window[i], 0);
            Fourier.Transform(re, im);
            var sum = 0.0;
            for (var k = 1; k < weight.Length; k++) sum += weight[k] * (re[k] * (double)re[k] + im[k] * (double)im[k]);
            power = t == 0 ? sum : keep * power + (1 - keep) * sum;
            result[t] = Hearing.Db(power);
        }
        return result;
    }

    /// <summary>Level above the usual level of the two seconds around it.</summary>
    private static double[] Jumps(double[] level, double[] reference, int rate)
    {
        var half = (int)(rate / 512.0);
        var result = new double[level.Length];
        var part = new double[2 * half + 1];
        var usual = 0.0;
        for (var t = 0; t < level.Length; t++)
        {
            if (t % 8 == 0)
            {
                Array.Copy(reference, Math.Clamp(t - half, 0, reference.Length - part.Length), part, 0, part.Length);
                Array.Sort(part);
                usual = part[half];
            }
            result[t] = level[t] - usual;
        }
        return result;
    }

    private static int Dump(string folder, string[] ids)
    {
        Directory.CreateDirectory(folder);
        foreach (var item in EverydayCases.Load().Where(c => ids.Length == 0 || ids.Contains(c.Id)))
        {
            var recording = item.Render();
            using (var writer = new BinaryWriter(File.Create(Path.Combine(folder, item.Id + ".wav"))))
            {
                var bytes = 2 * recording.Audio.Length;
                writer.Write("RIFF"u8); writer.Write(36 + bytes); writer.Write("WAVEfmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
                writer.Write(recording.SampleRate); writer.Write(2 * recording.SampleRate); writer.Write((short)2); writer.Write((short)16); writer.Write("data"u8); writer.Write(bytes);
                foreach (var x in recording.Audio) writer.Write((short)Math.Round(x * 32768));
            }
            var text = new StringBuilder("time," + string.Join(',', recording.Telemetry.Sensors.Select(s => s.Id)) + "\n");
            for (var i = 0; i < recording.Telemetry.Count; i++) text.Append(recording.Telemetry.Time[i]).Append(',').AppendJoin(',', recording.Telemetry.Values.Select(v => v[i])).Append('\n');
            File.WriteAllText(Path.Combine(folder, item.Id + ".csv"), text.ToString());
            Console.WriteLine($"{item.Id}: {item.Expected}, {item.Description}");
        }
        return 0;
    }
}
