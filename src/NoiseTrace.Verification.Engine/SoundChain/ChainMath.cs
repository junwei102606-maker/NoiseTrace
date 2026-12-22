using NoiseTrace.Core;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Verification.Engine.SoundChain;

/// <summary>What the microphone delivered around one test sound.</summary>
/// <param name="Samples">Mono; what was lost on the way is silence, so that every sample has its place in time.</param>
/// <param name="Rate">Sample rate.</param>
/// <param name="PlayedAt">When the loudspeakers began, counted in seconds from the first sample.</param>
internal sealed record Take(float[] Samples, int Rate, double PlayedAt);

/// <summary>Where a sound was found in a recording.</summary>
/// <param name="Seconds">Its start, from the first sample.</param>
/// <param name="Clarity">How far it stands out from everything else in the search range, as a ratio.</param>
internal readonly record struct Arrival(double Seconds, double Clarity)
{
    public bool IsFound => Clarity >= 7;
}

internal sealed record ToneResult(double Hz, double? MeasuredHz, double SignalToNoiseDb)
{
    public double ErrorHz => MeasuredHz is { } m ? m - Hz : double.NaN;
}
internal sealed record TonesResult(IReadOnlyList<ToneResult> Tones, double RateRatio)
{
    public IEnumerable<ToneResult> Heard => Tones.Where(t => t.MeasuredHz is not null);
    /// <summary>Largest difference in percent, after a wrong sample rate has been taken into account.</summary>
    public double WorstErrorPercent => Heard.Select(t => Math.Abs(t.ErrorHz / t.Hz) * 100).DefaultIfEmpty(double.NaN).Max();
    public double WorstErrorHz => Heard.Select(t => Math.Abs(t.ErrorHz)).DefaultIfEmpty(double.NaN).Max();
}
internal sealed record MultiResult(int Found, int Expected, double ExtraPercent);
internal sealed record LatencyResult(double Seconds, double JitterSeconds, int Found, int Expected);
/// <param name="LowHz">Lowest frequency that arrived; NaN when nothing did.</param>
/// <param name="HighHz">Highest one. The sweep ends at <see cref="TestSounds.HighestHz"/>.</param>
/// <param name="LowLossDb">How much weaker 100 to 200 Hz arrive than the middle; NaN when they cannot be told from the room.</param>
/// <param name="HighLossDb">The same for everything above 8 kHz.</param>
/// <param name="FadeDb">How much a held sound faded within two seconds.</param>
/// <param name="MiddleSignalToNoiseDb">How far the middle frequencies stand out from the room.</param>
/// <param name="HighIsMasked">Above <paramref name="HighHz"/> the room is so loud that even an undiminished sound would not have been noticed.</param>
internal sealed record ResponseResult(double LowHz, double HighHz, double LowLossDb, double HighLossDb, double FadeDb, double MiddleSignalToNoiseDb, bool HighIsMasked);
internal sealed record NoiseResult(double SignalToNoiseDb, double RoomDb, double FadeDb);
/// <param name="PulledBackDb">How much of a level step of 12 dB the chain took back.</param>
/// <param name="FadeDb">How much the soft sound faded before the step.</param>
/// <param name="SignalToNoiseDb">Of the soft part.</param>
internal sealed record GainResult(double PulledBackDb, double FadeDb, double SignalToNoiseDb);
internal sealed record LoudnessResult(double MissingDb, double DistortionPercent, long ClippedSamples, double PeakDb, double SignalToNoiseDb);

/// <summary>
/// The measurements of the sound chain, on plain arrays. Each compares what arrived with what was played; what cannot be told from the noise of
/// the room comes back as NaN or "not found", never as a number.
/// </summary>
internal static class ChainMath
{
    /// <summary>The longest way a sound may take. Wireless loudspeakers and headsets need up to a third of a second each.</summary>
    public const double LongestDelay = 0.7;
    private const int HighestRate = 50000;
    /// <summary>What arrives this much weaker than the middle frequencies counts as lost.</summary>
    private const double LostDb = 25;

    /// <summary>Recordings with very high rates are thinned out: all test sounds end at 16 kHz.</summary>
    public static Take Reduce(Take take)
    {
        var factor = take.Rate / 44100;
        if (take.Rate <= HighestRate || factor < 2) return take;
        var rate = take.Rate / factor;
        var filtered = Effects.BrickWallLowPass(take.Samples, take.Rate, 0.45 * rate);
        var result = new float[filtered.Length / factor];
        for (var i = 0; i < result.Length; i++) result[i] = filtered[i * factor];
        return new Take(result, rate, take.PlayedAt);
    }

    // ------------------------------------------------------------------ finding a sound again

    /// <summary>
    /// Looks for the chirp between two moments. The first clear echo-free arrival counts, not the loudest: behind a screen a reflection can be
    /// louder than the direct sound.
    /// </summary>
    public static Arrival Locate(Take take, double from, double to)
    {
        var envelope = Similarity(take, from, to, out var first);
        if (envelope.Length == 0) return new Arrival(double.NaN, 0);
        var best = Array.IndexOf(envelope, envelope.Max());
        var level = Median(envelope);
        var reach = (int)(0.012 * take.Rate);
        for (var i = Math.Max(1, best - reach); i < best; i++)
            if (envelope[i] >= 0.5 * envelope[best] && envelope[i] >= envelope[i - 1] && envelope[i] > envelope[i + 1])
            {
                best = i;
                break;
            }
        return new Arrival((first + best) / (double)take.Rate, level > 0 ? envelope[best] / level : envelope[best] > 0 ? double.PositiveInfinity : 0);
    }

    /// <summary>How much the recording resembles the chirp, for every place at which it could begin.</summary>
    private static double[] Similarity(Take take, double from, double to, out int first)
    {
        var rate = take.Rate;
        var chirp = TestSounds.Chirp(rate);
        first = Math.Clamp((int)(from * rate), 0, take.Samples.Length);
        var lags = Math.Min((int)((to - from) * rate), take.Samples.Length - first - chirp.Length);
        if (lags < 16) return [];
        var size = 1024;
        while (size < lags + 2 * chirp.Length) size <<= 1;
        var fft = new Fft(size);
        float[] sound = new float[size], pattern = new float[size];
        take.Samples.AsSpan(first, lags + chirp.Length).CopyTo(sound);
        chirp.CopyTo(pattern, 0);
        float[] sr = new float[fft.BinCount], si = new float[fft.BinCount], pr = new float[fft.BinCount], pi = new float[fft.BinCount];
        fft.Forward(sound, sr, si);
        fft.Forward(pattern, pr, pi);
        float[] re = new float[fft.BinCount], im = new float[fft.BinCount], quadratureRe = new float[fft.BinCount], quadratureIm = new float[fft.BinCount];
        for (var k = 1; k < re.Length - 1; k++)
        {
            re[k] = sr[k] * pr[k] + si[k] * pi[k];
            im[k] = si[k] * pr[k] - sr[k] * pi[k];
            (quadratureRe[k], quadratureIm[k]) = (im[k], -re[k]);
        }
        float[] a = new float[size], b = new float[size];
        fft.Inverse(re, im, a);
        fft.Inverse(quadratureRe, quadratureIm, b);
        var envelope = new double[lags];
        for (var i = 0; i < lags; i++) envelope[i] = Math.Sqrt((double)a[i] * a[i] + (double)b[i] * b[i]);
        return envelope;
    }

    /// <summary>Start of the sound itself in the recording, or NaN when its chirp did not arrive.</summary>
    public static double Body(Take take)
    {
        var arrival = Locate(take, take.PlayedAt - 0.02, take.PlayedAt + LongestDelay);
        return arrival.IsFound ? arrival.Seconds + TestSounds.BodyStart : double.NaN;
    }

    /// <summary>How far the loudest third of a second after the start stands out from the room, between 0.3 and 8 kHz.</summary>
    public static double HeardDb(Take take)
    {
        var room = BandPower(take, take.PlayedAt - 0.7, take.PlayedAt - 0.05, 300, 8000);
        var loudest = 0.0;
        for (var t = take.PlayedAt; t < take.Samples.Length / (double)take.Rate - 0.3; t += 0.1) loudest = Math.Max(loudest, BandPower(take, t, t + 0.3, 300, 8000));
        return 10 * Math.Log10(Math.Max(loudest, 1e-16) / Math.Max(room, 1e-16));
    }

    /// <summary>
    /// Not the slightest noise before the sound. No microphone does that by itself: something switches it off, or the input records what the PC
    /// plays instead of the room.
    /// </summary>
    public static bool IsDigitallySilent(Take take)
    {
        var before = take.Samples.AsSpan(0, Math.Clamp((int)((take.PlayedAt - 0.05) * take.Rate), 0, take.Samples.Length));
        return before.Length > take.Rate / 5 && before.Count(0f) > 0.9 * before.Length;
    }

    public static LatencyResult Latency(Take take)
    {
        var expected = take.PlayedAt;
        // One chirp alone could be the neighbour of the one that is looked for. Only the right delay fits all of them.
        var likeness = Similarity(take, expected - 0.02, expected + TestSounds.ChirpTimes[^1] + LongestDelay, out var first);
        var delays = new List<double>();
        var range = (int)((LongestDelay + 0.02) * take.Rate);
        if (likeness.Length > range)
        {
            var together = new double[range];
            foreach (var time in TestSounds.ChirpTimes)
            {
                var shift = (int)(time * take.Rate);
                for (var i = 0; i < range && i + shift < likeness.Length; i++) together[i] += likeness[i + shift];
            }
            var rough = (first + Array.IndexOf(together, together.Max())) / (double)take.Rate - expected;
            foreach (var time in TestSounds.ChirpTimes)
                if (Locate(take, expected + time + rough - 0.05, expected + time + rough + 0.05) is { IsFound: true } arrival) delays.Add(arrival.Seconds - expected - time);
        }
        if (delays.Count == 0) return new LatencyResult(double.NaN, double.NaN, 0, TestSounds.ChirpTimes.Length);
        var median = Median([.. delays]);
        return new LatencyResult(median, delays.Max(d => Math.Abs(d - median)), delays.Count, TestSounds.ChirpTimes.Length);
    }

    // ------------------------------------------------------------------ frequencies

    /// <summary>
    /// Measures the known tones without assuming when they arrived or that the sample rate is what the device says: the ratio under which most of
    /// them are found is taken, and one that differs from 1 means that every frequency NoiseTrace shows would be wrong by it.
    /// </summary>
    public static TonesResult Tones(Take take)
    {
        var (x, rate) = (take.Samples, take.Rate);
        var size = 1024;
        while (size < rate * 0.12) size <<= 1;
        var hop = size / 8;
        var spectrum = new PowerSpectrum(size, WindowKind.Hann);
        var power = new float[spectrum.BinCount];
        var binHz = rate / (double)size;
        var frames = new List<double>(); // frequency of the strongest clear tone per frame, NaN without one
        for (var start = 0; start + size <= x.Length; start += hop)
        {
            spectrum.Compute(x.AsSpan(start, size), power);
            frames.Add(StrongestTone(power, binHz));
        }

        var ratio = 1.0;
        var bestScore = 0.0;
        const double step = 0.002;
        for (var c = (int)(Math.Log(0.3) / step); c <= Math.Log(3.4) / step; c++)
        {
            double score = 0;
            var candidate = Math.Exp(c * step);
            foreach (var hz in TestSounds.ToneHz)
            {
                var hits = frames.Count(f => Math.Abs(Math.Log(f / (hz * candidate))) < 1.5 * step);
                if (hits >= 6) score += 1 + Math.Min(hits, 60) / 1000.0;
            }
            // Of two that explain the same the one nearer to 1 is taken; it takes at least two tones to claim that a rate is wrong.
            if (Math.Abs(c) > 2 && score < 2) continue;
            if (score > bestScore + 1e-9 || score > bestScore - 0.02 && Math.Abs(c * step) < Math.Abs(Math.Log(ratio))) (bestScore, ratio) = (Math.Max(score, bestScore), candidate);
        }

        var results = new List<ToneResult>();
        foreach (var hz in TestSounds.ToneHz)
        {
            var (first, count) = LongestRun(frames, f => Math.Abs(Math.Log(f / (hz * ratio))) < 0.006);
            if (bestScore == 0 || count < 6)
            {
                results.Add(new ToneResult(hz, null, double.NaN));
                continue;
            }
            // Only the part in which the tone stands. While the echoes of a room build up and die away, the phase still moves, and that would
            // look like another frequency.
            var middle = (first + 0.5 * (count - 1)) * hop + 0.5 * size;
            var from = Math.Max(0, (int)(middle - 0.10 * rate / ratio));
            var to = (int)(middle + 0.30 * rate / ratio);
            var near = frames.Skip(first).Take(count).Order().ElementAt(count / 2);
            var measured = PhaseFrequency(x.AsSpan(from, Math.Min(to, x.Length) - from), rate, near);
            var level = ToneLevelDb(x.AsSpan(from, Math.Min(to, x.Length) - from), rate, measured);
            var quiet = Math.Max(0, (int)((take.PlayedAt - 0.02) * rate));
            var noise = quiet > rate / 10 ? ToneLevelDb(x.AsSpan(quiet - Math.Min(quiet, to - from), Math.Min(quiet, to - from)), rate, measured) : double.NaN;
            results.Add(new ToneResult(hz, measured, level - noise));
        }
        return new TonesResult(results, ratio);
    }

    /// <summary>Tones played together: how many can be told apart, and how much was added that nobody played.</summary>
    public static MultiResult Multi(Take take)
    {
        var body = Body(take);
        var expected = TestSounds.MultiHz.Where(hz => hz < 0.45 * take.Rate).ToArray();
        if (double.IsNaN(body)) return new MultiResult(0, TestSounds.MultiHz.Length, double.NaN);
        var size = 1024;
        while (2 * size <= (TestSounds.MultiSeconds - 0.15) * take.Rate) size <<= 1;
        var start = (int)((body + 0.5 * (TestSounds.MultiSeconds - size / (double)take.Rate)) * take.Rate);
        if (start + size > take.Samples.Length) return new MultiResult(0, TestSounds.MultiHz.Length, double.NaN);
        var spectrum = new PowerSpectrum(size, WindowKind.BlackmanHarris);
        var power = new float[spectrum.BinCount];
        spectrum.Compute(take.Samples.AsSpan(start, size), power);
        var binHz = take.Rate / (double)size;
        var found = 0;
        foreach (var hz in expected)
        {
            var centre = (int)Math.Round(hz / binHz);
            double sum = 0;
            for (var k = centre - 5; k <= centre + 5; k++) sum += power[k];
            var beside = Median([.. Enumerable.Range(8, 40).SelectMany(d => new[] { (double)power[centre - d], power[centre + d] })]);
            if (sum > 11 * beside * 10) found++;
        }
        return new MultiResult(found, TestSounds.MultiHz.Length, Added(take, body + 0.12, body + TestSounds.MultiSeconds - 0.08, expected));
    }

    /// <summary>
    /// What a bent wave adds to the tones that were played, in percent of them: their overtones, sums and differences. Only those frequencies are looked at,
    /// and only what stands out from their neighbours and from the room before: a fan or a whine that starts in the same second is no distortion. NaN when
    /// there are fewer than three such frequencies, because distortion never makes a single one.
    /// </summary>
    private static double Added(Take take, double from, double to, IReadOnlyList<double> tones)
    {
        var size = 1024;
        while (2 * size <= (to - from) * take.Rate) size <<= 1;
        var start = (int)(0.5 * (from + to) * take.Rate) - size / 2;
        var quiet = Math.Max(0, (int)((take.PlayedAt - 0.03) * take.Rate) - size);
        if (start < 0 || Math.Max(start, quiet) + size > take.Samples.Length || quiet + size > take.PlayedAt * take.Rate) return double.NaN;
        var spectrum = new PowerSpectrum(size, WindowKind.BlackmanHarris);
        float[] power = new float[spectrum.BinCount], room = new float[spectrum.BinCount];
        spectrum.Compute(take.Samples.AsSpan(start, size), power);
        spectrum.Compute(take.Samples.AsSpan(quiet, size), room);
        var binHz = take.Rate / (double)size;
        double wanted = 0, extra = 0;
        for (var k = (int)(200 / binHz); k < Math.Min(14000, 0.45 * take.Rate) / binHz; k++)
            if (IsNear(tones, k, 9)) wanted += power[k];
        var found = 0;
        foreach (var hz in Products(tones).Where(hz => hz > 200 && hz < Math.Min(14000, 0.45 * take.Rate)))
        {
            var centre = (int)Math.Round(hz / binHz);
            if (centre < 80 || centre + 80 >= power.Length || IsNear(tones, centre, 16)) continue;
            double sum = 0, before = 0;
            for (var k = centre - 5; k <= centre + 5; k++) (sum, before) = (sum + power[k], before + room[k]);
            var background = Math.Max(before, 11 * Median([.. Enumerable.Range(10, 50).SelectMany(d => new[] { (double)power[centre - d], power[centre + d] })]));
            if (sum < 10 * background) continue;
            extra += sum - background;
            found++;
        }
        return wanted > 0 && found >= 3 ? Math.Sqrt(extra / wanted) * 100 : double.NaN;

        bool IsNear(IReadOnlyList<double> list, int bin, int width) => list.Any(hz => Math.Abs(bin * binHz - hz) <= width * binHz);
    }

    /// <summary>Second and third overtones, sums and differences of two tones, and twice one tone with another: what remains audible of every bend.</summary>
    private static List<double> Products(IReadOnlyList<double> tones)
    {
        var all = new List<double>();
        for (var a = 0; a < tones.Count; a++)
        {
            all.AddRange([2 * tones[a], 3 * tones[a]]);
            for (var b = 0; b < tones.Count; b++)
            {
                if (a == b) continue;
                if (a < b) all.AddRange([tones[a] + tones[b], tones[b] - tones[a]]);
                all.AddRange([2 * tones[a] + tones[b], Math.Abs(2 * tones[a] - tones[b])]);
            }
        }
        all.Sort();
        // Two that fall together would be counted twice.
        var distinct = new List<double>();
        foreach (var hz in all)
            if (distinct.Count == 0 || hz - distinct[^1] > 40) distinct.Add(hz);
        return distinct;
    }

    /// <summary>What of the sweep arrives, band by band, and whether a held sound fades.</summary>
    public static ResponseResult Response(Take take)
    {
        var body = Body(take);
        if (double.IsNaN(body)) return new ResponseResult(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, false);
        var bands = new List<(double Hz, double High, double LevelDb, double AboveRoomDb)>();
        for (var n = -10; n <= 12; n++)
        {
            var centre = 1000 * Math.Pow(10, n / 10.0);
            var low = Math.Max(TestSounds.SweepLow * 1.03, centre * Math.Pow(10, -0.05));
            var high = Math.Min(TestSounds.HighestHz * 0.985, centre * Math.Pow(10, 0.05));
            if (high < low * 1.05 || high > 0.49 * take.Rate) continue;
            var (from, to) = (body + TestSounds.SweepTime(low), body + TestSounds.SweepTime(high) + 0.03);
            var played = BandPower(take, from, to, low, high);
            var length = to - from;
            var room = BandPower(take, take.PlayedAt - 0.03 - length, take.PlayedAt - 0.03, low, high);
            var signal = Math.Max(played - room, 1e-16);
            var loss = 20 * Math.Log10(TestSounds.Softness(centre));
            bands.Add((centre, high, 10 * Math.Log10(signal) - loss, 10 * Math.Log10(Math.Max(played, 1e-16) / Math.Max(room, 1e-16))));
        }
        var middle = Median([.. bands.Where(b => b.Hz is > 480 and < 4100).Select(b => b.LevelDb)]);
        var clear = Median([.. bands.Where(b => b.Hz is > 480 and < 4100).Select(b => b.AboveRoomDb)]);
        // "Arrived" is what stands out from the room and is not merely the leakage of a filter's edge.
        bool Arrived((double Hz, double High, double LevelDb, double AboveRoomDb) b) => b.AboveRoomDb >= 5 && b.LevelDb > middle - LostDb;
        var arrived = bands.Where(Arrived).ToList();
        double Loss(double from, double to)
        {
            var part = bands.Where(b => b.Hz > from && b.Hz < to).ToList();
            return part.Count == 0 ? double.NaN : middle - Median([.. part.Select(b => b.LevelDb)]);
        }
        // The room of a band is what was measured before the sound; the loudspeaker may lose 10 dB without anything being wrong.
        var next = bands.Where(b => arrived.Count > 0 && b.Hz > arrived[^1].Hz).Select(b => (double?)(b.LevelDb - b.AboveRoomDb)).FirstOrDefault();
        var masked = next + 5 > middle - 10;
        var held = body + TestSounds.SweepSeconds + TestSounds.SweepGap;
        var levels = ChordLevels(take);
        var fade = levels(held + 0.12, held + 0.4) - levels(held + TestSounds.HoldSeconds - 0.5, held + TestSounds.HoldSeconds - 0.1);
        return new ResponseResult(arrived.Count == 0 ? double.NaN : arrived[0].Hz, arrived.Count == 0 ? double.NaN : arrived[^1].High, Loss(95, 210), Loss(7900, 16000), fade, clear, masked);
    }

    // ------------------------------------------------------------------ levels

    public static NoiseResult Noise(Take take)
    {
        var body = Body(take);
        var room = Level(take.PlayedAt - 0.8, take.PlayedAt - 0.05);
        if (double.IsNaN(body)) return new NoiseResult(double.NaN, Db(room), double.NaN);
        var early = Level(body + 0.15, body + 0.75);
        var late = Level(body + TestSounds.NoiseSeconds - 0.9, body + TestSounds.NoiseSeconds - 0.2);
        return new NoiseResult(Db(Math.Max(early - room, 1e-16) / Math.Max(room, 1e-16)), Db(room), Db(Math.Max(early - room, 1e-16) / Math.Max(late - room, 1e-3 * early)));

        double Level(double from, double to) => BandPower(take, from, to, TestSounds.NoiseLow, TestSounds.NoiseHigh);
        static double Db(double power) => 10 * Math.Log10(Math.Max(power, 1e-16));
    }

    public static GainResult Gain(Take take)
    {
        var body = Body(take);
        if (double.IsNaN(body)) return new GainResult(double.NaN, double.NaN, double.NaN);
        var level = ChordLevels(take);
        var up = body + TestSounds.LowSeconds;
        var down = up + TestSounds.HighSeconds;
        var end = down + TestSounds.LowSeconds;
        var soft = level(up - 0.7, up - 0.08);
        var loud = level(down - 0.7, down - 0.08);
        var softAgain = level(end - 0.6, end - 0.1);
        return new GainResult(TestSounds.StepDb - (loud - 0.5 * (soft + softAgain)), level(body + 0.12, body + 0.45) - soft, soft - level(take.PlayedAt - 0.75, take.PlayedAt - 0.05));
    }

    public static LoudnessResult Loudness(Take take)
    {
        var clip = new ClipDetector(take.Rate);
        clip.Process(take.Samples);
        var peak = 0f;
        foreach (var x in take.Samples) peak = MathF.Max(peak, MathF.Abs(x));
        var body = Body(take);
        if (double.IsNaN(body)) return new LoudnessResult(double.NaN, double.NaN, clip.ClippedSamples, Core.Db.FromAmplitude(peak), double.NaN);
        var level = ChordLevels(take);
        double Step(int n) => level(body + n * TestSounds.LoudnessSeconds + 0.12, body + (n + 1) * TestSounds.LoudnessSeconds - 0.08);
        var top = (From: body + 2 * TestSounds.LoudnessSeconds + 0.12, To: body + 3 * TestSounds.LoudnessSeconds - 0.08);
        var missing = TestSounds.LoudnessSteps[2] - TestSounds.LoudnessSteps[0] - (Step(2) - Step(0));
        return new LoudnessResult(missing, Added(take, top.From, top.To, TestSounds.ChordHz), clip.ClippedSamples, Core.Db.FromAmplitude(peak), Step(0) - level(take.PlayedAt - 0.5, take.PlayedAt - 0.05));
    }

    // ------------------------------------------------------------------ tools

    /// <summary>Level of the three held tones together between two moments, dBFS.</summary>
    private static Func<double, double, double> ChordLevels(Take take) => (from, to) =>
        Core.Db.FromPower(TestSounds.ChordHz.Sum(hz => Core.Db.ToPower(TonePart(take, from, to, hz))));

    private static double TonePart(Take take, double from, double to, double hz)
    {
        var first = Math.Clamp((int)(from * take.Rate), 0, take.Samples.Length);
        var last = Math.Clamp((int)(to * take.Rate), first, take.Samples.Length);
        return last - first < take.Rate / 50 ? Core.Db.Floor : ToneLevelDb(take.Samples.AsSpan(first, last - first), take.Rate, hz);
    }

    /// <summary>Power between two frequencies per second of sound (a full-scale sine is 1), from a transform of the whole stretch.</summary>
    private static double BandPower(Take take, double from, double to, double lowHz, double highHz)
    {
        var first = Math.Clamp((int)(from * take.Rate), 0, take.Samples.Length);
        var last = Math.Clamp((int)(to * take.Rate), first, take.Samples.Length);
        var length = last - first;
        if (length < 64) return 0;
        var size = 64;
        while (size < length) size <<= 1;
        var fft = new Fft(size);
        var block = new float[size];
        // Short soft edges, otherwise low hum leaks into every band.
        var edge = Math.Max(1, length / 16);
        for (var i = 0; i < length; i++) block[i] = (float)(take.Samples[first + i] * (i < edge ? 0.5 - 0.5 * Math.Cos(Math.PI * (i + 0.5) / edge) : i >= length - edge ? 0.5 - 0.5 * Math.Cos(Math.PI * (length - i - 0.5) / edge) : 1));
        float[] re = new float[fft.BinCount], im = new float[fft.BinCount];
        fft.Forward(block, re, im);
        double sum = 0;
        for (var k = (int)Math.Ceiling(lowHz * size / take.Rate); k <= highHz * size / take.Rate && k < re.Length; k++) sum += (double)re[k] * re[k] + (double)im[k] * im[k];
        return 4 * sum / size / length;
    }

    /// <summary>Strongest tone of a spectrum that clearly stands out from its surroundings, or NaN.</summary>
    private static double StrongestTone(ReadOnlySpan<float> power, double binHz)
    {
        var first = (int)(100 / binHz) + 1;
        var best = first;
        for (var k = first; k < power.Length - 1; k++)
            if (power[k] > power[best]) best = k;
        if (best <= first || best >= power.Length - 2) return double.NaN;
        var around = new List<double>();
        for (var d = 4; d <= 24; d++)
        {
            if (best - d > 0) around.Add(power[best - d]);
            if (best + d < power.Length) around.Add(power[best + d]);
        }
        if (!(power[best] > 20 * Median([.. around]))) return double.NaN;
        double l = Math.Log(power[best - 1] + 1e-30), m = Math.Log(power[best] + 1e-30), r = Math.Log(power[best + 1] + 1e-30);
        var shift = Math.Abs(l - 2 * m + r) < 1e-12 ? 0 : 0.5 * (l - r) / (l - 2 * m + r);
        return (best + Math.Clamp(shift, -0.5, 0.5)) * binHz;
    }

    private static (int First, int Count) LongestRun(List<double> frames, Func<double, bool> belongs)
    {
        int best = 0, length = 0, start = 0;
        for (var i = 0; i <= frames.Count; i++)
        {
            if (i < frames.Count && belongs(frames[i])) continue;
            if (i - start > length) (best, length) = (start, i - start);
            start = i + 1;
        }
        return (best, length);
    }

    /// <summary>Frequency from the progress of the phase, far finer than the bins of a transform. The estimate may be wrong by up to about 10 Hz.</summary>
    internal static double PhaseFrequency(ReadOnlySpan<float> x, int rate, double nearHz)
    {
        var block = Math.Max(16, rate / 50);
        var count = x.Length / block;
        if (count < 4) return nearHz;
        var phases = new double[count];
        var weights = new double[count];
        for (var b = 0; b < count; b++)
        {
            double re = 0, im = 0;
            for (var i = 0; i < block; i++)
            {
                var n = b * block + i;
                var turns = nearHz * n / rate;
                var (sin, cos) = Math.SinCos(2 * Math.PI * (turns - Math.Floor(turns)));
                var w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / block);
                re += w * x[n] * cos;
                im -= w * x[n] * sin;
            }
            phases[b] = Math.Atan2(im, re);
            weights[b] = re * re + im * im;
            if (b > 0) phases[b] -= 2 * Math.PI * Math.Round((phases[b] - phases[b - 1]) / (2 * Math.PI));
        }
        double sum = 0, meanT = 0, meanP = 0;
        for (var b = 0; b < count; b++) (sum, meanT, meanP) = (sum + weights[b], meanT + weights[b] * b, meanP + weights[b] * phases[b]);
        if (sum <= 0) return nearHz;
        (meanT, meanP) = (meanT / sum, meanP / sum);
        double tt = 0, tp = 0;
        for (var b = 0; b < count; b++) (tt, tp) = (tt + weights[b] * (b - meanT) * (b - meanT), tp + weights[b] * (b - meanT) * (phases[b] - meanP));
        return nearHz + tp / tt / (2 * Math.PI) * rate / block;
    }

    /// <summary>Level of a tone at a known frequency, dBFS.</summary>
    internal static double ToneLevelDb(ReadOnlySpan<float> x, int rate, double hz)
    {
        double re = 0, im = 0, gain = 0;
        for (var i = 0; i < x.Length; i++)
        {
            var turns = hz * i / rate;
            var (sin, cos) = Math.SinCos(2 * Math.PI * (turns - Math.Floor(turns)));
            var w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / x.Length);
            re += w * x[i] * cos;
            im += w * x[i] * sin;
            gain += w;
        }
        return gain <= 0 ? Core.Db.Floor : Core.Db.FromAmplitude(2 * Math.Sqrt(re * re + im * im) / gain);
    }

    internal static double Median(double[] values)
    {
        if (values.Length == 0) return double.NaN;
        values = [.. values.Order()];
        return values.Length % 2 == 1 ? values[values.Length / 2] : 0.5 * (values[values.Length / 2 - 1] + values[values.Length / 2]);
    }
}
