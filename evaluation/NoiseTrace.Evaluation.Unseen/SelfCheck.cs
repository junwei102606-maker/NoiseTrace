using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>
/// Checks the set itself, never NoiseTrace: ids, counts, repeatable sound, levels, whether every noise can be heard as well as its label
/// says, whether it goes with its reading and with no other, and whether the readings are plausible.
/// </summary>
internal static class SelfCheck
{
    private static readonly ConcurrentQueue<string> Problems = new();
    private static readonly ConcurrentDictionary<string, string> Lines = new();

    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var pictures = args.SkipWhile(a => a != "--pictures").Skip(1).FirstOrDefault();
        var only = args.SkipWhile(a => a != "--only").Skip(1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
        var details = args.Contains("--details");
        var library = RealAudioLibrary.Open();
        var all = UnseenCases.Numbered().ToList();
        var chosen = all.Where(c => (only.Length == 0 || only.Any(o => c.Id.EndsWith(o, StringComparison.Ordinal))) && c.Draft.Recordings.All(r => library.Get(r) is not null)).ToList();

        if (only.Length == 0) Sets(all, library);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(chosen, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, c =>
        {
            try { Check(c.Id, c.Draft, pictures); }
            catch (Exception e) { Problems.Enqueue($"{c.Id}: {e.GetType().Name} {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault()}"); }
        });
        if (details) foreach (var l in Lines.OrderBy(l => l.Key, StringComparer.Ordinal)) Console.WriteLine(l.Value);
        Console.WriteLine($"{chosen.Count} cases rendered twice and measured in {watch.Elapsed.TotalSeconds:0} s.");
        foreach (var p in Problems.Order()) Console.WriteLine("PROBLEM " + p);
        Console.WriteLine(Problems.IsEmpty ? "No problems." : $"{Problems.Count} problems.");
        return Problems.IsEmpty ? 0 : 1;
    }

    private static void Need(bool ok, string text) { if (!ok) Problems.Enqueue(text); }

    // ---- the set as a whole ----

    private static void Sets(IReadOnlyList<(string Id, Draft Draft)> all, RealAudioLibrary library)
    {
        var loaded = UnseenCases.Load();
        Need(loaded.Select(c => c.Id).Distinct().Count() == loaded.Count, "ids are not unique");
        Need(loaded.All(c => c.Split == DataSplit.Test), "a case is not in the test part");
        var simulated = all.Where(c => c.Draft.Kind == EvidenceKind.Simulated).Select(c => c.Draft).ToList();
        void Count(string what, int n, int low, int high = int.MaxValue)
        {
            Console.WriteLine($"{what,-52} {n}");
            Need(n >= low && n <= high, $"{what}: {n}, wanted {low}{(high == int.MaxValue ? "+" : high == low ? "" : "-" + high)}");
        }
        Count("simulated", simulated.Count, 125, 135);
        Count("  ordinary, nothing to report", simulated.Count(d => d.Expected == ExpectedAnswer.Nothing), 45, 45);
        Count("  unusual, source can be named", simulated.Count(d => d is { Expected: ExpectedAnswer.Source, Unusual: true }), 50, 50);
        foreach (var (source, n) in new[] { (NoiseSource.GpuElectronics, 8), (NoiseSource.CpuPowerDelivery, 5), (NoiseSource.PowerSupplyElectronics, 4), (NoiseSource.ChargerOrAdapter, 4), (NoiseSource.GpuFan, 5), (NoiseSource.CpuFan, 5), (NoiseSource.CaseFan, 5), (NoiseSource.Pump, 4), (NoiseSource.HardDisk, 6) })
            Count($"    {source}", simulated.Count(d => d is { Expected: ExpectedAnswer.Source, Unusual: true } && d.True is [var s] && s == source), n, n);
        Count("    two at once", simulated.Count(d => d is { Expected: ExpectedAnswer.Source, Unusual: true, True.Length: 2 }), 4, 4);
        Count("    weak", simulated.Count(d => d is { Expected: ExpectedAnswer.Source, Unusual: true, Loudness: Loudness.Weak }), 12);
        Count("    fans with regular clicks", simulated.Count(d => d is { Expected: ExpectedAnswer.Source, Unusual: true } && d.Hear.HasFlag(SoundCharacter.RegularClicks) && d.True.Any(s => s is NoiseSource.GpuFan or NoiseSource.CpuFan or NoiseSource.CaseFan)), 6);
        Count("  healthy, source can be named", simulated.Count(d => d is { Expected: ExpectedAnswer.Source, Unusual: false }), 8, 8);
        Count("  cannot be known or not from the PC", simulated.Count(d => d.Expected is ExpectedAnswer.Undetermined or ExpectedAnswer.External), 27, 27);
        Count("    of these external", simulated.Count(d => d.Expected == ExpectedAnswer.External), 5);
        Count("  guided", simulated.Count(d => d.Guided is not null), 14);
        Count("    beginning with the room", simulated.Count(d => d.Guided == "environment"), 7);
        Count("  through a phone", simulated.Count(d => d.Phone is not null), 25);
        Count("hybrid", all.Count(c => c.Draft.Kind == EvidenceKind.Hybrid), 33, 37);
        Count("processed recordings", all.Count(c => c.Draft.Kind == EvidenceKind.ProcessedAudio), 18, 22);
        Count("recordings as they are", loaded.Count(c => c.Kind == EvidenceKind.RealAudio), library.Entries.Count(e => e.Split == "locked12"));
        Need(all.Where(c => c.Draft.Kind == EvidenceKind.Hybrid).SelectMany(c => c.Draft.Recordings).GroupBy(r => r).All(g => g.Count() <= 3), "a recording is used in more than three hybrid cases");
        Need(all.All(c => c.Draft.Kind == EvidenceKind.Simulated == (c.Draft.Recordings.Length == 0)), "recordings are not named");
        foreach (var id in all.SelectMany(c => c.Draft.Recordings).Distinct())
            Need(library.Entries.Count == 0 || library.Get(id)?.Split == "locked12", $"recording {id} is not of the locked part");
        foreach (var (id, d) in all)
        {
            Need(d.Expected != ExpectedAnswer.Source || d.True.Length > 0 && d.True.All(d.Accept.Contains), $"{id}: a source case without its source");
            Need(d.Expected == ExpectedAnswer.Source || d.Kind == EvidenceKind.ProcessedAudio || d.True.Length == 0 || d.Kind == EvidenceKind.Hybrid, $"{id}: true sources without a source answer");
            Need(d.Hear != SoundCharacter.None, $"{id}: no character");
            Need(!d.Text.Contains("unseen", StringComparison.OrdinalIgnoreCase) && d.Text.EndsWith('.'), $"{id}: description");
        }
        // No reading may occur in noisy PCs only: its mere presence would then be an answer.
        var healthy = Roles(all.Where(c => c.Draft.Expected == ExpectedAnswer.Nothing));
        var noisy = Roles(all.Where(c => c.Draft is { Expected: ExpectedAnswer.Source, Unusual: true, Build: not null }));
        foreach (var (role, share) in noisy.OrderBy(r => r.Key))
        {
            Console.WriteLine($"  reading {role,-24} healthy {healthy.GetValueOrDefault(role),4:0 %}  noisy {share,4:0 %}");
            Need(healthy.GetValueOrDefault(role) > 0.04 || share < 0.05, $"{role} occurs in noisy PCs only");
        }
        foreach (var g in simulated.GroupBy(d => d.Mic).OrderBy(g => g.Key)) Console.WriteLine($"  microphone {g.Key,-10} {g.Count()}");

        // Without the library on the PC only the simulated part may appear, under the same ids.
        var before = Environment.GetEnvironmentVariable("NOISETRACE_REAL_AUDIO");
        var empty = Directory.CreateTempSubdirectory("unseen-");
        try
        {
            Environment.SetEnvironmentVariable("NOISETRACE_REAL_AUDIO", empty.FullName);
            var bare = UnseenCases.Load();
            Need(bare.Count == simulated.Count && bare.All(c => c.Kind == EvidenceKind.Simulated), "without recordings something else than the simulated part is returned");
            Need(bare.All(b => all.Any(a => a.Id == b.Id && a.Draft.Text == b.Description)), "ids change without recordings");
            Console.WriteLine($"without recordings on the PC                         {bare.Count}");
        }
        finally
        {
            Environment.SetEnvironmentVariable("NOISETRACE_REAL_AUDIO", before);
            empty.Delete(true);
        }
    }

    private static Dictionary<SensorRole, double> Roles(IEnumerable<(string Id, Draft Draft)> cases)
    {
        var series = cases.AsParallel().Select(c => c.Draft.Build!().Pc!.Telemetry()).ToArray();
        return series.SelectMany(t => t.Sensors.Select(s => s.Role).Distinct()).GroupBy(r => r).ToDictionary(g => g.Key, g => g.Count() / (double)series.Length);
    }

    // ---- one case ----

    private static string Hash(CaseRecording c)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(MemoryMarshal.AsBytes(c.Audio.AsSpan()));
        foreach (var v in c.Telemetry.Values) h.AppendData(MemoryMarshal.AsBytes(v.AsSpan()));
        h.AppendData(MemoryMarshal.AsBytes(c.Telemetry.Time.AsSpan()));
        return Convert.ToHexString(h.GetHashAndReset());
    }

    private static void Check(string id, Draft d, string? pictures)
    {
        var @case = d.ToCase(id);
        var recording = @case.Render();
        Need(Hash(recording) == Hash(d.ToCase(id).Render()), $"{id}: not the same when rendered again");
        double seconds = recording.Audio.Length / (double)recording.SampleRate, peak = recording.Audio.Max(MathF.Abs), rms = Measure.Rms(recording.Audio);
        Need(recording.SampleRate is >= 16000 and <= 48000, $"{id}: rate {recording.SampleRate}");
        Need(d.Extra.Contains("quality:overdriven") ? peak > 0.99 : peak < 0.985, $"{id}: peak {peak:0.000}");
        Need(rms is > -86 and < -6, $"{id}: level {rms:0.0} dBFS");
        Need(!recording.Audio.Any(float.IsNaN), $"{id}: not a number in the sound");
        if (d.Kind != EvidenceKind.ProcessedAudio) Readings(id, recording, seconds);
        Need(d.Guided is null == (recording.Segments.Count == 0), $"{id}: segments");
        Need(recording.Segments.All(s => s.Start >= 0 && s.End <= seconds + 0.01 && s.Duration > 8), $"{id}: segment times");

        var line = $"{id} {(d.Phone is null ? ' ' : 'P')}{(d.Guided is null ? ' ' : 'G')} {seconds,4:0}s {recording.SampleRate / 1000,2}k rms {rms,5:0.0} pk {20 * Math.Log10(peak + 1e-9),5:0.0} | {d.Expected,-12} {d.Text[..Math.Min(58, d.Text.Length)],-58} |";
        if (d.Build is not null) line += Listen(id, d, recording);
        Lines[id] = line;
        if (pictures is not null)
        {
            Directory.CreateDirectory(pictures);
            Picture.Save(Path.Combine(pictures, id + ".png"), recording, line);
        }
    }

    /// <summary>Is the noise as loud as its label says, and everything else as quiet as it should be?</summary>
    private static string Listen(string id, Draft d, CaseRecording recording)
    {
        var s = d.Build!();
        var (target, rest) = s.Stems();
        var near = s.Distance;
        var text = "";
        double best = -99, inMix = -99;
        var heard = new List<double>();
        foreach (var t in s.Layers.OfType<ToneLayer>().Where(l => l.Target))
        {
            var room = t.Place == Place.Pc ? near : null;
            double v = Measure.Tone(target, rest, s.Rate, t, room), m = Measure.ToneInMix(recording.Audio, recording.SampleRate, t, room);
            if (v > best) best = v;
            if (m > inMix) inMix = m;
            heard.Add(v);
            text += $" {t.Name} {v:0.0}/{m:0.0}";
        }
        foreach (var c in s.Layers.OfType<ClickLayer>().Where(l => l.Target))
        {
            var room = c.Place == Place.Pc ? near : null;
            // Without a rhythm there is no quiet moment to compare with.
            double v = Measure.Clicks(target, rest, s.Rate, c, room), m = c.Events.Count < 12 || c.Trait == SoundCharacter.IrregularClicks ? v : Measure.ClicksInMix(recording.Audio, recording.SampleRate, c, room);
            if (v > best) best = v;
            if (m > inMix) inMix = m;
            heard.Add(v);
            text += $" {c.Name}({c.Events.Count}) {v:0.0}/{m:0.0}";
        }
        var targets = s.Layers.Where(l => l.Target).ToList();
        if (targets.Any(l => l is WaveLayer or NoiseLayer))
        {
            // Voices, music, blowers, recordings: the level over everything else while they sound.
            var on = Enumerable.Range(0, (int)s.Seconds).Select(k => (T: Measure.Rms(target.AsSpan(k * s.Rate, s.Rate)), R: Measure.Rms(rest.AsSpan(k * s.Rate, s.Rate)))).OrderByDescending(p => p.T - p.R).ToArray();
            var over = on[on.Length / 5];
            text += $" over {over.T - over.R:0.0} dB";
            var stands = Measure.Stands(target, rest, s.Rate);
            text += $" stands {stands:0.0} dB";
            best = Math.Max(best, stands);
            inMix = Math.Max(inMix, best);
        }
        if (d.True.Length == 2) Need(targets.Count >= 2 && heard.Count(v => v >= 9.5) >= 2, $"{id}: only one of two noises is clear");
        if (d.Kind == EvidenceKind.Simulated)
        {
            if (d.Loudness == Loudness.Weak) { Need(best is >= 3.5 and <= 10, $"{id}: weak noise with {best:0.0} dB"); Need(inMix >= 2.5, $"{id}: weak noise is {inMix:0.0} dB in the recording"); }
            if (d.Loudness == Loudness.Clear) { Need(best >= 9.5, $"{id}: clear noise with {best:0.0} dB"); Need(inMix >= 7, $"{id}: clear noise is {inMix:0.0} dB in the recording"); }
        }
        else if (d.Loudness != Loudness.None) Need(best >= (d.Loudness == Loudness.Weak ? 0 : 5), $"{id}: noise with {best:0.0} dB");
        if (d.Loudness == Loudness.None)
        {
            Need(targets.Count == 0, $"{id}: a noise in a case without one");
            text += Quiet(id, d);
        }
        else
        {
            foreach (var l in targets) Need((d.Hear | d.Also).HasFlag(l.Trait), $"{id}: {l.Name} is {l.Trait}, not labelled");
            Need(targets.Any(l => (d.Hear & l.Trait) != 0), $"{id}: the noise is not in the character");
        }
        foreach (var t in s.Layers.OfType<ToneLayer>().Where(l => !l.Target))
        {
            var v = Measure.Tone(Only(d, t.Name), rest, s.Rate, t, t.Place == Place.Pc ? near : null);
            if (v > 3.6) Need(false, $"{id}: ordinary tone {t.Name} at {v:0.0} dB");
            if (v > 2) Need((d.Hear | d.Also).HasFlag(t.Trait), $"{id}: {t.Name} ({t.Trait}, {v:0.0} dB) is not labelled");
        }
        if (d.Kind == EvidenceKind.Simulated || d.Expected == ExpectedAnswer.Source) text += Fits(id, d, s, recording.Telemetry);
        return text;
    }

    private static float[] Only(Draft d, string name)
    {
        var s = d.Build!();
        var keep = s.Layers.First(l => l.Name == name && l is ToneLayer);
        s.Layers.Clear();
        var t = (ToneLayer)keep;
        s.Layers.Add(new ToneLayer { Name = t.Name, Target = true, Place = t.Place, Hz = t.Hz, Db = t.Db, JitterCents = t.JitterCents, JitterSeconds = t.JitterSeconds, WidthHz = t.WidthHz, WobbleDb = t.WobbleDb, Seed = t.Seed });
        return s.Stems().Target;
    }

    /// <summary>The PC alone, without people and weather: no line and no click may stand out.</summary>
    private static string Quiet(string id, Draft d)
    {
        var s = d.Build!();
        s.Layers.RemoveAll(l => l.Place == Place.Room && l is WaveLayer or ClickLayer { Place: Place.Room });
        var (_, rest) = s.Stems();
        // Lines are looked for without the drive, whose short sounds would hide or fake them, and without recordings, for which the catalogue decides.
        var clicks = s.Layers.OfType<ClickLayer>().ToArray();
        s.Layers.RemoveAll(l => l is ClickLayer or WaveLayer);
        var (db, hz, time) = Measure.Clearest(s.Stems().Others, s.Rate);
        Need(db < (d.Expected == ExpectedAnswer.Source ? 5.5 : 4.6), $"{id}: a line at {hz:0} Hz with {db:0.0} dB after {time:0} s in a healthy PC");
        var text = $" line {db:0.0} at {hz:0} Hz";
        foreach (var c in clicks)
        {
            var v = Measure.Clicks(StemOf(d, c.Name), rest, s.Rate, c, s.Distance);
            text += $" {c.Name}({c.Events.Count}) {v:0.0}";
            Need(v < (d.Expected == ExpectedAnswer.Source ? 17 : 12), $"{id}: {c.Name} at {v:0.0} dB in a healthy PC");
        }
        var levels = Enumerable.Range(0, (int)s.Seconds / 2).Select(k => (float)Measure.Rms(rest.AsSpan(k * 2 * s.Rate, 2 * s.Rate))).ToArray();
        // Loudness at the ear: all ordinary noises of the scene, A-weighted.
        // Recordings bring their own level; they were set to an ordinary one.
        var loudest = Enumerable.Range(0, s.N / 25).Max(i => 10 * Math.Log10(s.Layers.OfType<NoiseLayer>().Sum(l => Math.Pow(10, (l.Shape.LevelA() + l.Db[i * 25]) / 10))));
        text += $" rush {Curve.Quantile(levels, 0.95) - Curve.Quantile(levels, 0.05):0.0} dB, up to {loudest:0} dB(A)";
        Need(loudest < 49, $"{id}: {loudest:0.0} dB(A) is not a PC nobody complains about");
        return text;
    }

    private static float[] StemOf(Draft d, string name)
    {
        var s = d.Build!();
        var c = (ClickLayer)s.Layers.First(l => l.Name == name);
        s.Layers.Clear();
        s.Layers.Add(new ClickLayer { Name = c.Name, Target = true, Place = c.Place, Grain = c.Grain, Events = c.Events, Seed = c.Seed });
        return s.Stems().Target;
    }

    // ---- sound and readings ----

    private static readonly (NoiseSource Source, SensorRole[] Roles)[] Causes =
    [
        (NoiseSource.GpuElectronics, [SensorRole.GpuPower, SensorRole.GpuLoad, SensorRole.FrameRate]), (NoiseSource.CpuPowerDelivery, [SensorRole.CpuPower, SensorRole.CpuLoad]),
        (NoiseSource.PowerSupplyElectronics, [SensorRole.SystemPower]), (NoiseSource.ChargerOrAdapter, [SensorRole.AcOnline]), (NoiseSource.HardDisk, [SensorRole.DiskActivity]),
        (NoiseSource.GpuFan, [SensorRole.GpuFanRpm]), (NoiseSource.CpuFan, [SensorRole.CpuFanRpm]), (NoiseSource.CaseFan, [SensorRole.CaseFanRpm]), (NoiseSource.Pump, [SensorRole.PumpRpm]),
    ];

    private static string Fits(string id, Draft d, Scene s, TelemetrySeries telemetry)
    {
        var text = "";
        var found = new HashSet<NoiseSource>();
        foreach (var layer in s.Layers.Where(l => l.Target || d.Loudness == Loudness.None && d.Expected == ExpectedAnswer.Source && Carries(l, d)))
        {
            var (level, pitch) = Course(layer, s);
            var fits = new List<(NoiseSource Source, double Fit, bool Locked)>();
            for (var i = 0; i < telemetry.Sensors.Count; i++)
            {
                var sensor = telemetry.Sensors[i];
                var cause = Causes.FirstOrDefault(c => c.Roles.Contains(sensor.Role));
                if (cause.Roles is null) continue;
#if !OLDER
                if (sensor.Role == SensorRole.DiskActivity && sensor.IsSpinningDisk == false) continue;
#endif
                double fit = 0;
                var locked = false;
                for (var lag = -0.5; lag <= 2.5; lag += 0.5)
                {
                    // What sounds now shows up in a reading a little later.
                    var heard = telemetry.Time.Select(t => (double)Curve.At(level, t - lag)).ToArray();
                    var read = Array.ConvertAll(telemetry.Values[i], v => (double)v);
                    fit = Math.Max(fit, Math.Abs(Measure.Spearman(heard, read)));
                    if (pitch is not null && sensor.Role is SensorRole.GpuFanRpm or SensorRole.CpuFanRpm or SensorRole.CaseFanRpm or SensorRole.PumpRpm or SensorRole.FrameRate) locked |= Locked(telemetry.Time, read, level, pitch!, lag);
                }
                fits.Add((cause.Source, fit, locked));
            }
            var best = fits.GroupBy(f => f.Source).Select(g => (Source: g.Key, Fit: g.Max(f => f.Fit), Locked: g.Any(f => f.Locked))).OrderByDescending(f => f.Locked).ThenByDescending(f => f.Fit).ToList();
            text += $" [{layer.Name}: {string.Join(' ', best.Take(3).Select(f => $"{f.Source} {f.Fit:0.00}{(f.Locked ? "L" : "")}"))}]";
            var part = s.Layers.IndexOf(layer);
            if (d.Expected == ExpectedAnswer.Source && best.Count > 0)
            {
                Need(d.True.Contains(best[0].Source), $"{id}: {layer.Name} goes best with {best[0].Source}, not with {string.Join(" or ", d.True)}");
                if (best.Count > 1 && !best[0].Locked) Need(best[0].Fit - best[1].Fit > 0.1 && best[0].Fit > 0.55, $"{id}: {layer.Name}: {best[0].Source} {best[0].Fit:0.00} is not clearly better than {best[1].Source} {best[1].Fit:0.00}");
                Need(best.Count(f => f.Locked) <= 1, $"{id}: {layer.Name} is locked to {best.Count(f => f.Locked)} speeds");
                found.Add(best[0].Source);
                Need(Changes(level, pitch) >= 3, $"{id}: {layer.Name} changes only {Changes(level, pitch)} times");
            }
            if (d.Expected == ExpectedAnswer.Undetermined && d.Kind == EvidenceKind.Simulated)
            {
                var good = best.Where(f => f.Locked || f.Fit > 0.75).ToList();
                Need(good.Count != 1 || d.Plausible.Length == 0 && best.Count > 0 || d.Plausible.Contains(best[0].Source) && best.Count > 1 && best[1].Fit > best[0].Fit - 0.12 || d.Extra.Length > 0, $"{id}: {layer.Name} points to {string.Join(", ", good.Select(g => g.Source))} alone");
            }
        }
        if (d.Expected == ExpectedAnswer.Source) Need(d.True.All(found.Contains), $"{id}: no sound for {string.Join(", ", d.True.Where(t => !found.Contains(t)))}");
        return text;
    }

    /// <summary>The ordinary sound that carries a healthy case with a source.</summary>
    private static bool Carries(Layer l, Draft d) => l.Name == d.True[0] switch
    {
        NoiseSource.GpuFan => "gpu fan rush", NoiseSource.CpuFan => "cpu fan rush", NoiseSource.CaseFan => "case fan 1 rush", NoiseSource.Pump => "pump rush", _ => "drive seeks",
    };

    /// <summary>Level (dB, with a floor where the sound can no longer be heard) and pitch or rate over time.</summary>
    private static (float[] Level, float[]? Pitch) Course(Layer layer, Scene s)
    {
        switch (layer)
        {
            case ToneLayer t: return (Floor(t.Db, 26), t.Hz);
            case NoiseLayer n: return (Floor(n.Db, 30), null);
            case WaveLayer w: return (w.Db is null ? Curve.Flat(s.N, 0) : Floor(w.Db, 26), w.Pitch);
            case ClickLayer c:
                var power = new float[s.N];
                foreach (var (time, db) in c.Events) power[(int)Math.Clamp(time * Curve.Rate, 0, s.N - 1)] += (float)Math.Pow(10, db / 10);
                var smooth = Curve.Follow(power, 0.6, 0.6);
                var rate = Curve.Flat(s.N, double.NaN);
                for (var k = 4; k + 4 < c.Events.Count; k++)
                {
                    // Median distance over a few clicks: missing ones do not matter.
                    var gaps = Enumerable.Range(k - 4, 8).Select(i => c.Events[i + 1].Time - c.Events[i].Time).Order().ToArray();
                    for (var i = (int)(c.Events[k].Time * Curve.Rate); i < Math.Min(s.N, (int)(c.Events[k + 1].Time * Curve.Rate) + 1); i++) rate[i] = (float)(1 / gaps[4]);
                }
                return (Floor(Curve.Map(smooth, p => 10 * Math.Log10(p + 1e-6)), 26), rate);
            default: return (Curve.Flat(s.N, 0), null);
        }
    }

    private static float[] Floor(float[] db, double range)
    {
        var most = Curve.Quantile(db, 0.98);
        return Curve.Map(db, v => Math.Max(v, most - range));
    }

    private static bool Locked(double[] times, double[] speed, float[] level, float[] pitch, double lag)
    {
        var most = Curve.Quantile(level, 0.98);
        List<float> ratios = [], speeds = [];
        for (var i = 0; i < times.Length; i++)
        {
            var t = times[i] - lag;
            if (t < 0 || double.IsNaN(speed[i]) || speed[i] < 40 || Curve.At(level, t) < most - 24) continue;
            var f = pitch[(int)Math.Clamp(t * Curve.Rate, 0, pitch.Length - 1)];
            if (float.IsNaN(f)) continue;
            ratios.Add((float)(f / speed[i])); speeds.Add((float)speed[i]);
        }
        if (ratios.Count < 12) return false;
        return Curve.Quantile(speeds, 0.9) / Curve.Quantile(speeds, 0.1) > 1.12 && (Curve.Quantile(ratios, 0.8) - Curve.Quantile(ratios, 0.2)) / Curve.Quantile(ratios, 0.5) < 0.045;
    }

    /// <summary>How often the noise comes or goes or clearly changes its pitch.</summary>
    private static int Changes(float[] level, float[]? pitch)
    {
        static int Crossings(float[] c, double low, double high)
        {
            int n = 0, state = 0;
            foreach (var v in c)
            {
                if (float.IsNaN(v)) continue;
                var now = v > high ? 1 : v < low ? -1 : state;
                if (state != 0 && now != state) n++;
                state = now;
            }
            return n;
        }
        double a = Curve.Quantile(level, 0.05), b = Curve.Quantile(level, 0.95);
        var changes = b - a > 5 ? Crossings(level, a + (b - a) * 0.35, a + (b - a) * 0.65) : 0;
        if (pitch is null) return changes;
        // A fan that stands still has no pitch.
        pitch = [.. pitch.Select((v, i) => level[i] <= level.Min() + 0.01 ? float.NaN : v)];
        double p = Curve.Quantile(pitch, 0.05), q = Curve.Quantile(pitch, 0.95);
        return Math.Max(changes, q > p * 1.12 ? Crossings(pitch, p + (q - p) * 0.35, p + (q - p) * 0.65) : 0);
    }

    private static void Readings(string id, CaseRecording c, double seconds)
    {
        var t = c.Telemetry;
        Need(t.Sensors.Count >= 3 && t.Values.Length == t.Sensors.Count && t.Values.All(v => v.Length == t.Count), $"{id}: shape of the readings");
        Need(t.Sensors.Select(s => s.Id).Distinct().Count() == t.Sensors.Count, $"{id}: sensor ids");
        Need(t.Sensors.All(s => s.Origin == Core.DataOrigin.Simulated), $"{id}: a reading is not marked as simulated");
        var steps = Enumerable.Range(1, Math.Max(0, t.Count - 1)).Select(i => t.Time[i] - t.Time[i - 1]).ToArray();
        Need(steps.All(x => x is > 0.2 and < 2.8) && t.Time[^1] <= seconds + 0.05 && t.Time[^1] > seconds - 3, $"{id}: times of the readings");
        for (var i = 0; i < t.Sensors.Count; i++)
        {
            var s = t.Sensors[i];
            var v = t.Values[i].Where(x => !float.IsNaN(x)).ToArray();
            if (v.Length == 0) { Need(false, $"{id}: {s.Id} has no value"); continue; }
            float min = v.Min(), max = v.Max();
            var (low, high) = s.Kind switch
            {
                SensorKind.Load or SensorKind.Level or SensorKind.FanPercent => (0, 100), SensorKind.Temperature => (18, 96), SensorKind.Power => (-60, 520), SensorKind.Clock => (100, 6000),
                SensorKind.FanRpm => (0, 5600), SensorKind.State => (0, 1), SensorKind.Throughput => (0, 1200), SensorKind.FrameRate => (20, 1000), SensorKind.DataMegabytes => (500, 24000), _ => (-1e9, 1e9),
            };
            Need(min >= low && max <= high, $"{id}: {s.Id} from {min:0.#} to {max:0.#}");
        }
    }
}
