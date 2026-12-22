using NoiseTrace.Core;
using NoiseTrace.Dsp;

namespace NoiseTrace.Simulation;

/// <summary>
/// Everything the microphone hears in one scenario: the sources, the room and the microphone itself.
/// Renders one tick per call and allocates nothing after construction. Not thread-safe.
/// </summary>
internal sealed class SoundModel
{
    /// <summary>Distance at which a source has its nominal level, in units of the layout.</summary>
    public const double ReferenceDistance = 0.6;

    /// <summary>The probe never gets closer to the actual noise source than this.</summary>
    public const double ClosestDistance = 0.15;

    private readonly int _sampleRate;
    private readonly double[] _mix;
    private readonly FilteredNoise _room;
    private readonly double _roomAmplitude;
    private readonly MicrophoneModel _microphone;

    public SoundModel(ScenarioDefinition scenario, int sampleRate, long seed)
    {
        ValidateSampleRate(sampleRate);
        _sampleRate = sampleRate;
        _mix = new double[sampleRate / ScenarioEngine.TickRate];
        _room = FilteredNoise.Pink(sampleRate, ScenarioEngine.Mix(seed, 10));
        _roomAmplitude = Db.ToAmplitude(scenario.RoomDb);
        _microphone = new MicrophoneModel(sampleRate, ScenarioEngine.Mix(seed, 11));
        var profile = HardwareProfile.For(scenario.Device);
        Sources = new SoundSource[scenario.Sources.Count];
        for (var i = 0; i < Sources.Length; i++)
            Sources[i] = SoundSource.Create(scenario.Sources[i], profile, sampleRate, ScenarioEngine.Mix(seed, 20 + i));
    }

    public SoundSource[] Sources { get; }

    /// <summary>Samples per tick.</summary>
    public int BlockLength => _mix.Length;

    public static void ValidateSampleRate(int sampleRate)
    {
        if (sampleRate is < 8000 or > 192000 || sampleRate % ScenarioEngine.TickRate != 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "Use 8000 to 192000 Hz in multiples of 100 Hz.");
    }

    /// <summary>Renders the tick that ends with <paramref name="state"/>.</summary>
    public void Render(in HardwareState state, SimulationControls controls, double start, Span<float> output)
    {
        for (var i = 0; i < _mix.Length; i++) _mix[i] = _roomAmplitude * _room.Next();
        foreach (var source in Sources) source.Render(in state, ProbeGain(source.Spec, controls.Probe), start, _mix);
        _microphone.Process(_mix, controls.Processing, controls.MicrophoneGainDb, output);
    }

    /// <summary>
    /// Deliberately simple position model: the level falls by 6 dB per doubling of the distance between probe and
    /// source on the flat layout drawing (free field, no shadowing by panels, no reflections, no frequency dependence).
    /// On the desk (no probe position) every source has its nominal level. External sounds do not depend on the probe.
    /// </summary>
    public static double ProbeGain(SoundSourceSpec source, ProbePosition? probe)
    {
        if (probe is not { } p || source.IsExternal) return 1;
        var dx = p.X - source.X;
        var dy = p.Y - source.Y;
        return ReferenceDistance / Math.Sqrt(dx * dx + dy * dy + ClosestDistance * ClosestDistance);
    }
}

/// <summary>
/// Microphone: limited bandwidth (40 Hz to 18 kHz), self-noise, optional gain control or noise suppression, input
/// gain and hard clipping at full scale.
/// </summary>
internal sealed class MicrophoneModel
{
    public const double SelfNoiseDb = -84;
    private const double LowCutHz = 40;
    private const double HighCutHz = 18000;
    private const double AgcTargetDb = -28;
    private const double AgcMaxGainDb = 30;
    private const double SuppressionDb = -26;

    private readonly BiquadFilter _band;
    private readonly FilteredNoise _selfNoise;
    private readonly double _selfNoiseAmplitude = Db.ToAmplitude(SelfNoiseDb);
    private readonly double _attack, _release;                 // gain control: 50 ms and 1 s
    private readonly double _fast, _floorUp, _floorDown, _open, _close; // suppression
    private double _loudness = Db.ToPower(AgcTargetDb); // unity gain at first, so switching it on does not blare
    private double _level, _floor, _gate = 1;

    public MicrophoneModel(int sampleRate, long seed)
    {
        var lowCut = BiquadCoefficients.HighPass(sampleRate, LowCutHz);
        _band = HighCutHz < 0.45 * sampleRate
            ? new BiquadFilter(lowCut, BiquadCoefficients.LowPass(sampleRate, HighCutHz, 0.5412), BiquadCoefficients.LowPass(sampleRate, HighCutHz, 1.3066))
            : new BiquadFilter(lowCut);
        _selfNoise = new FilteredNoise(sampleRate, seed);
        double Smoothing(double seconds) => 1 - Math.Exp(-1 / (seconds * sampleRate));
        (_attack, _release) = (Smoothing(0.05), Smoothing(1));
        (_fast, _floorUp, _floorDown) = (Smoothing(0.03), Smoothing(1.5), Smoothing(0.1));
        (_open, _close) = (Smoothing(0.01), Smoothing(0.5));
    }

    public void Process(ReadOnlySpan<double> input, MicrophoneProcessing processing, double gainDb, Span<float> output)
    {
        var gain = Db.ToAmplitude(gainDb);
        for (var i = 0; i < input.Length; i++)
        {
            var x = _band.Process(input[i]) + _selfNoiseAmplitude * _selfNoise.Next();
            if (processing == MicrophoneProcessing.AutomaticGain) x = ControlGain(x);
            else if (processing == MicrophoneProcessing.NoiseSuppression) x = Suppress(x);
            output[i] = (float)Math.Clamp(x * gain, -1, 1);
        }
    }

    /// <summary>Steers the loudness towards a fixed target: fast down, slow up.</summary>
    private double ControlGain(double x)
    {
        var power = 2 * x * x;
        _loudness += (power > _loudness ? _attack : _release) * (power - _loudness);
        var gainDb = Math.Clamp(AgcTargetDb - Db.FromPower(_loudness), -20, AgcMaxGainDb);
        return x * Db.ToAmplitude(gainDb);
    }

    /// <summary>Learns the steady level within a second or two and turns the signal down unless it rises 6 dB above that.</summary>
    private double Suppress(double x)
    {
        _level += _fast * (2 * x * x - _level);
        _floor += (_level > _floor ? _floorUp : _floorDown) * (_level - _floor);
        var target = _level > 4 * _floor ? 1 : Db.ToAmplitude(SuppressionDb);
        _gate += (target > _gate ? _open : _close) * (target - _gate);
        return x * _gate;
    }
}
