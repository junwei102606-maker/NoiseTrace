using NoiseTrace.Evaluation.Locked.Synthesis;

namespace NoiseTrace.Evaluation.Locked.Check;

/// <summary>Known answers for the building blocks: a mistake there would spoil every case without anybody noticing.</summary>
internal static class ToolCheck
{
    public static List<string> Run()
    {
        var problems = new List<string>();
        void Near(double value, double expected, double tolerance, string what)
        {
            if (!(Math.Abs(value - expected) <= tolerance)) problems.Add($"tool {what}: {value:0.###} instead of {expected:0.###}");
        }
        var r = new Rand("tools");

        var x = r.White(40000);
        var h = r.White(700);
        var y = Fft.Convolve(x, h);
        foreach (var n in new[] { 0, 699, 16000, 39999 })
        {
            var direct = 0.0;
            for (var k = 0; k <= Math.Min(n, h.Length - 1); k++) direct += h[k] * (double)x[n - k];
            Near(y[n], direct, 0.02, "convolution");
        }

        static float[] Tone(double hz, double rms, double seconds, int rate = Rate.Audio) =>
            [.. Enumerable.Range(0, (int)(seconds * rate)).Select(i => (float)(1.4142 * rms * Math.Sin(2 * Math.PI * hz * i / rate)))];
        Near(Loudness.Blocks(Tone(1000, 1, 3), 1)[^1], 94, 0.2, "A-weighted level at 1 kHz");
        Near(Loudness.Blocks(Tone(100, 1, 3), 1)[^1], 94 - 19.1, 0.4, "A-weighted level at 100 Hz");
        Near(Loudness.Weight(100), -19.1, 0.2, "A-weighting at 100 Hz");

        var lower = Resampler.Convert(Tone(5000, 0.1, 1), Rate.Audio / 16000.0);
        Near(lower.Length, 16000, 1, "length after conversion");
        Near(Buffers.Rms(lower.AsSpan(200, 15000)), 0.1, 0.002, "level after conversion");
        var reference = Tone(5000, 0.1, 1, 16000);
        Near(Enumerable.Range(200, 15000).Max(i => Math.Abs(lower[i] - reference[i])), 0, 0.004, "wave after conversion");
        Near(Buffers.Rms(Resampler.Convert(Tone(11000, 0.1, 1), 3).AsSpan(200, 15000)), 0, 0.001, "aliasing after conversion");

        var series = new float[Rate.Audio * 2];
        Tones.Series(series, r, _ => 440, _ => 0.2, [1, 0, 0.5]);
        Near(Buffers.Rms(series), 0.2 * Math.Sqrt((1 + 0.25) / 2), 0.002, "level of a harmonic series");
        double re = 0, im = 0;
        for (var i = 0; i < series.Length; i++)
        {
            re += series[i] * Math.Cos(2 * Math.PI * 1320 * i / Rate.Audio);
            im += series[i] * Math.Sin(2 * Math.PI * 1320 * i / Rate.Audio);
        }
        Near(2 * Math.Sqrt(re * re + im * im) / series.Length, 0.1, 0.002, "third harmonic");

        // The tools for real recordings.
        var noise = Tones.Noise(new Ctx(PcState.Run(new Machine(), new Script(r).Idle(6), [], r), r, 50), Biquad.HighPass(200), Biquad.LowPass(3000));
        Buffers.Scale(noise, 0.05);
        var longer = Recordings.Stretch(noise, 31, r);
        Near(longer.Length, 31 * Rate.Audio, 0, "length after stretching");
        Near(20 * Math.Log10(Buffers.Rms(longer) / 0.05), 0, 0.5, "level after stretching");
        Near(Recordings.Stretch(noise, 2, r).Length, 2 * Rate.Audio, 0, "length after cutting");
        Near(20 * Math.Log10(Buffers.Rms(Recordings.MoveAway(noise, Room.Study, 2, -6, r)) / Buffers.Rms(noise)), -6, 0.1, "level after moving away");
        var second = Tone(1000, 0.001, longer.Length / (double)Rate.Audio);
        var mixed = Recordings.Mix(longer, second, -10);
        for (var i = 0; i < mixed.Length; i++) mixed[i] -= longer[i];
        double Median(float[] v) => Loudness.Blocks(v, 1).Order().ElementAt(15);
        Near(Median(mixed) - Median(longer), -10, 0.3, "level of a mixture");
        var coded = Recordings.Compress(longer, 24);
        Near(coded.Length, longer.Length, 0, "length after compression");
        Near(20 * Math.Log10(Buffers.Rms(coded) / Buffers.Rms(longer)), -1.5, 2, "level after compression"); // a speech codec loses some noise
        var recorded = Recordings.Record(longer, 40, Microphone.Desk with { NoiseDba = -20, PresenceDb = 0, FullScaleSpl = 94 }, r);
        Near(Loudness.Blocks(recorded, 1).Order().ElementAt(28), 40 - 3, 1.6, "level of a recording"); // 94 dB SPL is a full-scale sine here

        var pc = PcState.Run(new Machine(), new Script(r).Do(new() { Seconds = 6 }, exact: true), [], r);
        var faster = Recordings.Turn(Tone(1000, 0.1, 9), new Ctx(pc, r, 50), _ => 1.25, 6);
        double cos = 0, sin = 0;
        for (var i = 0; i < Rate.Audio; i++)
        {
            cos += faster[Rate.Audio + i] * Math.Cos(2 * Math.PI * 1250 * i / Rate.Audio);
            sin += faster[Rate.Audio + i] * Math.Sin(2 * Math.PI * 1250 * i / Rate.Audio);
        }
        Near(Math.Sqrt(2 * (cos * cos + sin * sin)) / Rate.Audio, 0.1 * Math.Pow(1.25, 3), 0.004, "pitch and level of a faster rotor");
        Near(Buffers.Rms(Recordings.Turn(Tone(1000, 0.1, 9), new Ctx(pc, r, 50), _ => 0, 6)), 0, 1e-9, "a rotor that stands still");
        float[] clock = [.. Enumerable.Range(0, 20 * Rate.Audio).Select(i => i / (float)Rate.Audio)];
        var spliced = Recordings.Splice(clock, [(10, 14), (2, 6)]);
        Near(spliced.Length, 8 * Rate.Audio, 0, "length of joined stretches");
        Near(spliced[2 * Rate.Audio], 12, 0.001, "time in the first stretch");
        Near(spliced[5 * Rate.Audio], 3, 0.001, "time in the second stretch");
        var events = Recordings.Events(new Ctx(pc, r, 50), clock, 1.5, 1, 4);
        Near(events[(int)(4.7 * Rate.Audio)], 0.7, 0.001, "time in a repeated event");
        Near(events[3 * Rate.Audio], 0, 0, "silence between events");
        var measured = CharacterCheck.Measure(mixed = Recordings.Mix(longer, Tone(2000, 0.001, 31), 0), Rate.Audio);
        Near(measured.HighTone.Hz, 2000, 3, "frequency of a tone in noise");
        Near(measured.LowTone.Db, -99, 60, "tone where there is none");
        return problems;
    }
}
