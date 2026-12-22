using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Evaluation.Blind.Synthesis;

/// <summary>The microphone and what the software behind it does to the sound.</summary>
internal sealed record Microphone
{
    public double HighPassHz { get; init; } = 60;
    public double PeakHz { get; init; } = 5000;
    public double PeakDb { get; init; } = 4;
    public double RollOffHz { get; init; } = 17000;
    /// <summary>Level of the microphone's own noise, dBFS RMS.</summary>
    public double SelfNoiseDb { get; init; } = -66;
    /// <summary>Hum picked up by the microphone cable (not in the air), dBFS; NaN = none.</summary>
    public double CableHumDb { get; init; } = double.NaN;
    public double CableHumHz { get; init; } = 50;
    /// <summary>Extra gain before the converter limits at full scale.</summary>
    public double OverloadDb { get; init; }
    public bool AutomaticGain { get; init; }
    public bool NoiseSuppression { get; init; }
    /// <summary>Upper limit of a speech codec; 0 = no codec.</summary>
    public double CodecHz { get; init; }
    /// <summary>Stretches without samples (Bluetooth or USB drop-outs): start and length in seconds.</summary>
    public IReadOnlyList<(double Start, double Length)> Gaps { get; init; } = [];

    public static Microphone Random(Rng r) => new()
    {
        HighPassHz = r.LogU(25, 110),
        PeakHz = r.LogU(2200, 9000),
        PeakDb = r.U(-2, 8),
        RollOffHz = r.LogU(12500, 21000),
        SelfNoiseDb = r.U(-76, -58),
    };
}

/// <summary>
/// One recording being put together: sources in a room, a microphone, sensors. Every part draws from its own random stream.
/// </summary>
internal sealed class Scene
{
    private readonly float[] _sum;
    private readonly float[] _reverbSend;
    private readonly List<(string Name, float[] Signal)>? _parts;
    private readonly List<(SensorDescriptor Descriptor, Curve Truth, SensorBehaviour Behaviour)> _sensors = [];
    private readonly List<SessionSegment> _segments = [];

    /// <summary>Set by the self-check to see what each source contributes.</summary>
    [ThreadStatic] internal static List<(string Name, float[] Signal)>? Capture;

    public Scene(ulong seed, double seconds, int fs)
    {
        Rng = new Rng(seed);
        Seconds = seconds;
        Fs = fs;
        N = (int)(seconds * fs);
        _sum = new float[N];
        _reverbSend = new float[N];
        _parts = Capture;
        var r = Rng.Fork("room");
        ReverbSeconds = r.LogU(0.22, 0.7);
        Microphone = Microphone.Random(Rng.Fork("mic"));
        PollSeconds = 1;
    }

    public Rng Rng { get; }
    public double Seconds { get; }
    public int Fs { get; }
    public int N { get; }
    public double ReverbSeconds { get; set; }
    public Microphone Microphone { get; set; }
    public double PollSeconds { get; set; }
    public string? GuidedTestId { get; set; }

    public float[] Buffer() => new float[N];
    public Curve Constant(double v) => Curve.Constant(Seconds, v);
    public Curve Fn(Func<double, double> f) => new(Seconds, f);
    public Curve Wander(Rng r, double sigma, double tau) => Curve.Wander(r, Seconds, sigma, tau);

    /// <summary>
    /// Puts a source into the room. <paramref name="levelDb"/> is the level at the microphone (dBFS RMS) during the loudest
    /// part of the signal. <paramref name="reflections"/> 0 = microphone next to the source, 1 = across the room.
    /// </summary>
    public void Add(string name, float[] signal, double levelDb, double reflections = 0.5)
    {
        var loud = Dsp.LoudRms(signal, Fs);
        if (loud < 1e-9)
        {
            _parts?.Add((name, new float[N]));
            return;
        }
        AddRaw(name, signal, Dsp.Db(levelDb) / loud, reflections);
    }

    /// <summary>As <see cref="Add"/>, with a fixed gain. Used for impulsive sounds, whose RMS says little.</summary>
    public void AddRaw(string name, float[] signal, double gain, double reflections = 0.5)
    {
        var r = Rng.Fork("place:" + name);
        var placed = new float[N];
        Dsp.Mix(placed, signal, gain);
        // Early reflections: they colour every source differently, depending on where it stands.
        var taps = 5 + (int)(12 * reflections);
        for (var k = 0; k < taps; k++)
        {
            var delay = (int)(r.U(0.0008, 0.006 + 0.03 * reflections) * Fs);
            var g = (float)(gain * r.U(0.15, 0.75) * reflections * Math.Exp(-delay / (0.02 * Fs)) * (r.Chance(0.5) ? 1 : -1));
            for (var i = delay; i < N; i++) placed[i] += signal[i - delay] * g;
        }
        for (var i = 0; i < N; i++)
        {
            _sum[i] += placed[i];
            _reverbSend[i] += placed[i] * (float)(0.12 + 0.5 * reflections);
        }
        _parts?.Add((name, placed));
    }

    public void AddSensor(SensorDescriptor descriptor, Curve truth, SensorBehaviour behaviour) => _sensors.Add((descriptor, truth, behaviour));

    public void AddSegment(string condition, int repeat, double start, double end) => _segments.Add(new SessionSegment
    {
        Id = $"s{_segments.Count + 1}", Start = start, End = end, Condition = condition, Repeat = repeat,
        Label = LocalizedText.Literal(condition),
    });

    public CaseRecording Finish()
    {
        AddReverb();
        var audio = Record(_sum);
        return new CaseRecording
        {
            Audio = audio, SampleRate = Fs, Telemetry = Sensors.Sample(Rng.Fork("sensors"), Seconds, PollSeconds, _sensors),
            Segments = [.. _segments], GuidedTestId = GuidedTestId,
        };
    }

    private void AddReverb()
    {
        var r = Rng.Fork("reverb");
        var h = new float[(int)(ReverbSeconds * 0.8 * Fs)];
        var decay = ReverbSeconds / 6.9 * Fs;
        double low = 0;
        for (var i = (int)(0.008 * Fs); i < h.Length; i++)
        {
            // Treble dies away faster than bass.
            var damp = Math.Min(0.85, 0.2 + 0.65 * i / h.Length);
            low = damp * low + (1 - damp) * r.N();
            h[i] = (float)(low * Math.Exp(-i / decay));
        }
        var g = (float)(0.55 / Math.Sqrt(h.Sum(v => (double)v * v)));
        for (var i = 0; i < h.Length; i++) h[i] *= g;
        var wet = Dsp.Convolve(_reverbSend, h);
        for (var i = 0; i < N; i++) _sum[i] += wet[i];
    }

    private float[] Record(float[] x)
    {
        var m = Microphone;
        var r = Rng.Fork("mic-noise");
        var a = Biquad.HighPass(Fs, m.HighPassHz);
        var b = Biquad.Peak(Fs, m.PeakHz, 0.9, m.PeakDb);
        var c = Biquad.LowPass(Fs, m.RollOffHz);
        a.Run(x);
        b.Run(x);
        c.Run(x);

        var self = Dsp.Shaped(N, Fs, r, 1, (20, 12), (100, 6), (600, 0), (4000, 0), (20000, 3));
        Dsp.Mix(x, self, Dsp.Db(m.SelfNoiseDb));
        if (!double.IsNaN(m.CableHumDb))
        {
            var hum = Buffer();
            foreach (var (k, g) in new[] { (1, 1.0), (2, 0.35), (3, 0.6), (5, 0.35), (7, 0.2), (9, 0.12) })
                Dsp.AddTone(hum, Fs, r, _ => m.CableHumHz * k, _ => g * r.U(0.97, 1.0));
            Dsp.Mix(x, hum, Dsp.Db(m.CableHumDb) / Dsp.Rms(hum));
        }

        if (m.NoiseSuppression || m.CodecHz > 0) x = SpeechProcessing.Run(x, Fs, m.NoiseSuppression, m.CodecHz);
        if (m.AutomaticGain) SpeechProcessing.AutomaticGain(x, Fs);
        if (m.OverloadDb != 0)
        {
            var g = Dsp.Db(m.OverloadDb);
            for (var i = 0; i < x.Length; i++) x[i] *= g;
        }
        foreach (var (start, length) in m.Gaps)
            Array.Clear(x, Math.Min(N - 1, (int)(start * Fs)), Math.Max(0, Math.Min((int)(length * Fs), N - 1 - (int)(start * Fs))));
        for (var i = 0; i < x.Length; i++) x[i] = MathF.Round(Math.Clamp(x[i], -1f, 1f) * 32767f) / 32768f;
        return x;
    }
}

/// <summary>What voice software does to a microphone signal, block by block in the frequency domain.</summary>
internal static class SpeechProcessing
{
    public static float[] Run(float[] x, int fs, bool suppress, double codecHz)
    {
        const int size = 1024, hop = size / 2;
        var fft = new Fft(size);
        var window = new double[size];
        for (var i = 0; i < size; i++) window[i] = Math.Sin(Math.PI * (i + 0.5) / size);
        var floor = new double[size / 2 + 1];
        var smooth = new double[size / 2 + 1];
        var gain = new double[size / 2 + 1];
        var y = new float[x.Length];
        var re = new double[size];
        var im = new double[size];
        var rise = Math.Pow(10, 3.0 / 20 * hop / fs); // the noise estimate may rise by 3 dB per second
        var frame = 0;
        for (var s = -hop; s < x.Length; s += hop, frame++)
        {
            for (var i = 0; i < size; i++)
            {
                re[i] = s + i >= 0 && s + i < x.Length ? x[s + i] * window[i] : 0;
                im[i] = 0;
            }
            fft.Forward(re, im);
            for (var k = 0; k <= hop; k++)
            {
                var mag = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                var g = 1.0;
                if (suppress)
                {
                    smooth[k] = frame == 0 ? mag : 0.8 * smooth[k] + 0.2 * mag;
                    floor[k] = frame == 0 ? smooth[k] : Math.Min(floor[k] * rise + 1e-9, smooth[k]);
                    var target = Math.Clamp(1.25 - 2.0 * floor[k] / Math.Max(smooth[k], 1e-12), 0.07, 1);
                    gain[k] = 0.6 * gain[k] + 0.4 * target;
                    g = gain[k];
                }
                if (codecHz > 0)
                {
                    var f = (double)k * fs / size;
                    if (f > codecHz) g = 0;
                    else if (mag < 3e-3 && ((k / 4 + frame / 3) % 3) == 0) g *= 0.25; // holes where the codec saves bits
                }
                re[k] *= g;
                im[k] *= g;
                if (k is > 0 and < hop)
                {
                    re[size - k] = re[k];
                    im[size - k] = -im[k];
                }
            }
            fft.Inverse(re, im);
            for (var i = 0; i < size; i++)
                if (s + i >= 0 && s + i < y.Length) y[s + i] += (float)(re[i] * window[i]);
        }
        return y;
    }

    /// <summary>Quick to turn down, slow to turn up: quiet parts are pulled up, so the level no longer means anything.</summary>
    public static void AutomaticGain(float[] x, int fs)
    {
        double level = 0.01, gain = 1;
        var up = 1 - Math.Exp(-1 / (0.02 * fs));
        var down = 1 - Math.Exp(-1 / (2.5 * fs));
        for (var i = 0; i < x.Length; i++)
        {
            var a = Math.Abs(x[i]);
            level += (a - level) * (a > level ? up : down);
            var target = Math.Clamp(0.12 / Math.Max(level, 1e-5), 0.3, 60);
            gain += (target - gain) * (target < gain ? up : down * 0.7);
            x[i] = (float)Math.Tanh(x[i] * gain);
        }
    }
}
