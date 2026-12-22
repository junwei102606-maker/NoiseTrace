using NoiseTrace.Core;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Simulation;

/// <summary>
/// Renders one sound source, one tick at a time. Each call gets the hardware state at the end of the tick; everything
/// is ramped from the previous values, so a tick is the linear interpolation between two states. What a source reports
/// as its tones and level is what it has just rendered, which makes the ground truth exact by construction.
/// </summary>
internal abstract class SoundSource(SoundSourceSpec spec, int sampleRate)
{
    protected int SampleRate { get; } = sampleRate;

    public SoundSourceSpec Spec { get; } = spec;

    public Tone[] Tones { get; protected init; } = [];

    /// <summary>Total mean level, dBFS.</summary>
    public double LevelDb { get; protected set; } = Db.Floor;

    /// <summary>Repetition rate of pulses or modulation, NaN when there is none.</summary>
    public double RepetitionHz { get; protected set; } = double.NaN;

    /// <summary>When set, the start times of individual ticks, clicks and events are added (offline rendering only).</summary>
    public List<double>? EventLog { get; set; }

    /// <param name="state">Hardware at the end of the tick.</param>
    /// <param name="gain">Linear gain from the probe position.</param>
    /// <param name="start">Scenario time of the first sample.</param>
    /// <param name="mix">Samples to add to.</param>
    public abstract void Render(in HardwareState state, double gain, double start, Span<double> mix);

    protected void AddTones(Span<double> mix)
    {
        foreach (var tone in Tones) tone.AddTo(mix);
    }

    protected double TonePower()
    {
        double power = 0;
        foreach (var tone in Tones) power += PowerOf(tone.LevelDb);
        return power;
    }

    protected static double PowerOf(double levelDb) => levelDb <= Db.Floor ? 0 : Db.ToPower(levelDb);

    public static SoundSource Create(SoundSourceSpec spec, HardwareProfile profile, int sampleRate, long seed) => spec switch
    {
        CoilWhineSpec s => new CoilWhineSource(s, profile, sampleRate, seed),
        FanSpec s => new FanSource(s, profile, sampleRate, seed),
        ChargerBuzzSpec s => new ChargerBuzzSource(s, sampleRate, seed),
        PowerSupplyHumSpec s => new PowerSupplyHumSource(s, sampleRate, seed),
        HardDiskSpec s => new HardDiskSource(s, sampleRate, seed),
        PumpSpec s => new PumpSource(s, sampleRate, seed),
        ExternalToneSpec s => new ExternalToneSource(s, sampleRate, seed),
        ExternalEventsSpec s => new ExternalEventsSource(s, sampleRate, seed),
        _ => throw new ArgumentException($"Unknown kind of sound source: {spec.GetType().Name}.", nameof(spec)),
    };
}

/// <summary>Amplitude = reference * P / P_max, multiplied by a pulse train at the frame rate.</summary>
internal sealed class CoilWhineSource : SoundSource
{
    private const double ClosedGain = 0.12;    // what is left of the sound between two frames
    private const double EdgeSeconds = 0.0002;

    private readonly CoilWhineSpec _spec;
    private readonly double _maxWatts;
    private readonly FilteredNoise? _noise;
    private readonly double _noiseGain;
    private readonly double _edge;
    private double _noiseAmplitude = double.NaN;
    private double _phase;
    private double _gate = 1;

    public CoilWhineSource(CoilWhineSpec spec, HardwareProfile profile, int sampleRate, long seed) : base(spec, sampleRate)
    {
        _spec = spec;
        _maxWatts = profile.GpuMaxWatts;
        var random = new NoiseRandom(seed);
        Tones = [new Tone("resonance", sampleRate, random), new Tone("second", sampleRate, random)];
        _noise = FilteredNoise.Band(sampleRate, seed ^ 0x55, spec.FrequencyHz, spec.Q);
        _noiseGain = _noise is null ? 0 : Db.ToAmplitude(spec.NoiseDb);
        _edge = 1 - Math.Exp(-1 / (EdgeSeconds * sampleRate));
    }

    public override void Render(in HardwareState state, double gain, double start, Span<double> mix)
    {
        var amplitude = gain * Db.ToAmplitude(_spec.LevelDb) * state.GpuPower / _maxWatts;
        var (main, second) = (Tones[0], Tones[1]);
        main.Begin(_spec.FrequencyHz, amplitude, mix.Length);
        second.Begin(_spec.SecondFrequencyHz, amplitude * Db.ToAmplitude(_spec.SecondToneDb), mix.Length);
        var noiseTarget = amplitude * _noiseGain;
        if (double.IsNaN(_noiseAmplitude)) _noiseAmplitude = noiseTarget;
        var noiseStep = (noiseTarget - _noiseAmplitude) / mix.Length;

        var gated = !double.IsNaN(state.FrameRate);
        var duty = gated ? Math.Clamp(state.GpuBusy, 0.03, 0.95) : 1;
        var phaseStep = gated ? state.FrameRate / SampleRate : 0;
        for (var i = 0; i < mix.Length; i++)
        {
            _phase += phaseStep;
            if (_phase >= 1) _phase -= 1;
            _gate += _edge * ((!gated || _phase < duty ? 1 : ClosedGain) - _gate);
            _noiseAmplitude += noiseStep;
            var sound = main.Next() + second.Next();
            if (_noise is not null) sound += _noiseAmplitude * _noise.Next();
            mix[i] += _gate * sound;
        }

        // Gating scales a spectral line by the mean of the gate and the total power by its mean square.
        var mean = ClosedGain + (1 - ClosedGain) * duty;
        var meanSquare = ClosedGain * ClosedGain + (1 - ClosedGain * ClosedGain) * duty;
        LevelDb = Db.FromPower((TonePower() + noiseTarget * noiseTarget) * meanSquare);
        foreach (var tone in Tones)
            if (tone.LevelDb > Db.Floor) tone.LevelDb += 20 * Math.Log10(mean);
        RepetitionHz = gated && duty < 0.95 ? state.FrameRate : double.NaN;
    }
}

/// <summary>Shaft tone, blade-pass tone with harmonics, air noise, optional resonance and rub.</summary>
internal sealed class FanSource : SoundSource
{
    private readonly FanSpec _spec;
    private readonly double _maxRpm;
    private readonly double[] _toneDb;
    private readonly FilteredNoise _air;
    private readonly Burst? _rub;
    private readonly NoiseRandom _random;
    private double _airAmplitude = double.NaN;
    private double _turn;

    public FanSource(FanSpec spec, HardwareProfile profile, int sampleRate, long seed) : base(spec, sampleRate)
    {
        _spec = spec;
        _maxRpm = profile.FanMaxRpm(spec.Fan);
        _random = new NoiseRandom(seed);
        Tones =
        [
            new Tone("shaft", sampleRate, _random, 1),
            new Tone("blade", sampleRate, _random, spec.Blades),
            new Tone("blade2", sampleRate, _random, 2 * spec.Blades),
            new Tone("blade3", sampleRate, _random, 3 * spec.Blades),
        ];
        _toneDb = [spec.ShaftToneDb, spec.BladeToneDb, spec.BladeToneDb - 9, spec.BladeToneDb - 15];
        // Air noise: broad hump between about 150 Hz and 1.5 kHz, falling off gently above.
        _air = new FilteredNoise(sampleRate, seed ^ 0x55,
            BiquadCoefficients.HighPass(sampleRate, 150, 0.5), BiquadCoefficients.LowPass(sampleRate, Math.Min(1500, 0.4 * sampleRate), 0.5));
        if (spec.TickDb is not null) _rub = new Burst(FilteredNoise.Band(sampleRate, seed ^ 0xAA, 3000, 1), sampleRate, 0.0015);
    }

    public override void Render(in HardwareState state, double gain, double start, Span<double> mix)
    {
        var rpm = state.FanRpm(_spec.Fan);
        if (double.IsNaN(rpm)) return; // this PC has no such fan

        // 50 log10 of the speed ratio in level is the power 2.5 in amplitude.
        var law = gain * Math.Pow(Math.Max(0, rpm / _maxRpm), 2.5);
        var shaft = rpm / 60;
        for (var t = 0; t < Tones.Length; t++)
        {
            var hz = Tones[t].Order!.Value * shaft;
            Tones[t].Begin(hz, law * Db.ToAmplitude(_toneDb[t]) * ResonanceGain(_spec.Resonance, hz), mix.Length);
        }

        AddTones(mix);

        var airTarget = law * Db.ToAmplitude(_spec.BroadbandDb);
        if (double.IsNaN(_airAmplitude)) _airAmplitude = airTarget;
        var airStep = (airTarget - _airAmplitude) / mix.Length;
        if (airTarget > 0 || _airAmplitude > 0)
        {
            for (var i = 0; i < mix.Length; i++)
            {
                _airAmplitude += airStep;
                mix[i] += _airAmplitude * _air.Next();
            }
        }

        _airAmplitude = airTarget;
        var power = TonePower() + airTarget * airTarget;
        if (_rub is not null)
        {
            var amplitude = gain * Db.ToAmplitude(_spec.TickDb!.Value);
            var step = shaft / SampleRate;
            for (var i = 0; i < mix.Length; i++)
            {
                _turn += step;
                if (_turn >= 1)
                {
                    _turn -= 1;
                    _rub.Trigger(amplitude * (1 + 0.1 * Math.Clamp(_random.NextGaussian(), -3, 3)));
                    EventLog?.Add(start + i / (double)SampleRate);
                }

                mix[i] += _rub.Next();
            }

            RepetitionHz = shaft > 0 ? shaft : double.NaN;
            power += PowerOf(_rub.TrainLevelDb(amplitude, shaft));
        }

        LevelDb = Db.FromPower(power);
    }

    /// <summary>Amplitude factor of a second-order resonance, 1 far away from it.</summary>
    internal static double ResonanceGain(FanResonance? resonance, double hz)
    {
        if (resonance is null || hz <= 0) return 1;
        var detune = resonance.Q * (hz / resonance.FrequencyHz - resonance.FrequencyHz / hz);
        return 1 + (Db.ToAmplitude(resonance.GainDb) - 1) / Math.Sqrt(1 + detune * detune);
    }
}

/// <summary>A tone (1 + depth * sin(2 pi 2 f_mains t)) * sin(2 pi f t) plus hum, only on external power.</summary>
internal sealed class ChargerBuzzSource : SoundSource
{
    private static readonly double[] HumDb = [0, -7, -12];

    private readonly ChargerBuzzSpec _spec;

    public ChargerBuzzSource(ChargerBuzzSpec spec, int sampleRate, long seed) : base(spec, sampleRate)
    {
        _spec = spec;
        var random = new NoiseRandom(seed);
        Tones =
        [
            new Tone("carrier", sampleRate, random),
            new Tone("lower", sampleRate, random), new Tone("upper", sampleRate, random),
            new Tone("hum", sampleRate, random, 1), new Tone("hum2", sampleRate, random, 2), new Tone("hum3", sampleRate, random, 3),
        ];
    }

    public override void Render(in HardwareState state, double gain, double start, Span<double> mix)
    {
        var on = state.ChargerConnected ? gain : 0;
        var buzz = on * Db.ToAmplitude(_spec.LevelDb);
        var hum = 2 * _spec.MainsHz;
        // Amplitude modulation is the carrier plus two side lines of half the modulation depth.
        Tones[0].Begin(_spec.FrequencyHz, buzz, mix.Length);
        Tones[1].Begin(_spec.FrequencyHz - hum, buzz * _spec.ModulationDepth / 2, mix.Length);
        Tones[2].Begin(_spec.FrequencyHz + hum, buzz * _spec.ModulationDepth / 2, mix.Length);
        for (var h = 0; h < HumDb.Length; h++) Tones[3 + h].Begin(hum * (h + 1), on * Db.ToAmplitude(_spec.HumDb + HumDb[h]), mix.Length);
        AddTones(mix);
        LevelDb = Db.FromPower(TonePower());
        RepetitionHz = on > 0 ? hum : double.NaN;
    }
}

/// <summary>Twice the mains frequency and harmonics, 10 log10 of the total power.</summary>
internal sealed class PowerSupplyHumSource : SoundSource
{
    private static readonly double[] HarmonicDb = [0, -8, -13, -20];

    private readonly PowerSupplyHumSpec _spec;

    public PowerSupplyHumSource(PowerSupplyHumSpec spec, int sampleRate, long seed) : base(spec, sampleRate)
    {
        _spec = spec;
        var random = new NoiseRandom(seed);
        Tones = [.. HarmonicDb.Select((_, h) => new Tone(h == 0 ? "hum" : $"hum{h + 1}", sampleRate, random, h + 1))];
    }

    public override void Render(in HardwareState state, double gain, double start, Span<double> mix)
    {
        var amplitude = gain * Db.ToAmplitude(_spec.LevelDb) * Math.Sqrt(state.SystemPower / 100);
        for (var h = 0; h < HarmonicDb.Length; h++)
            Tones[h].Begin(2 * _spec.MainsHz * (h + 1), amplitude * Db.ToAmplitude(HarmonicDb[h]), mix.Length);
        AddTones(mix);
        LevelDb = Db.FromPower(TonePower());
    }
}

/// <summary>Spindle tone, and clicks at random times whose density follows the disk activity.</summary>
internal sealed class HardDiskSource : SoundSource
{
    private const double ClicksPerSecond = 22; // at 100 % activity

    private readonly HardDiskSpec _spec;
    private readonly NoiseRandom _random;
    private readonly Burst _click;
    private double _untilClick;

    public HardDiskSource(HardDiskSpec spec, int sampleRate, long seed) : base(spec, sampleRate)
    {
        _spec = spec;
        _random = new NoiseRandom(seed);
        _untilClick = _random.NextExponential();
        Tones = [new Tone("spindle", sampleRate, _random, 1), new Tone("spindle2", sampleRate, _random, 2)];
        _click = new Burst(FilteredNoise.Band(sampleRate, seed ^ 0x55, 1800, 1.2), sampleRate, 0.003);
    }

    public override void Render(in HardwareState state, double gain, double start, Span<double> mix)
    {
        var amplitude = gain * Db.ToAmplitude(_spec.SpindleDb);
        Tones[0].Begin(_spec.Rpm / 60, amplitude, mix.Length);
        Tones[1].Begin(_spec.Rpm / 30, amplitude * Db.ToAmplitude(-12), mix.Length);
        AddTones(mix);

        var seek = gain * Db.ToAmplitude(_spec.SeekDb);
        var rate = state.DiskActivity < 1 ? 0 : ClicksPerSecond * state.DiskActivity / 100;
        for (var i = 0; i < mix.Length; i++)
        {
            _untilClick -= rate / SampleRate;
            if (_untilClick <= 0)
            {
                _untilClick = _random.NextExponential();
                _click.Trigger(seek * (0.6 + 0.4 * _random.NextUniform()));
                EventLog?.Add(start + i / (double)SampleRate);
            }

            mix[i] += _click.Next();
        }

        LevelDb = Db.FromPower(TonePower() + PowerOf(_click.TrainLevelDb(0.8 * seek, rate)));
    }
}

/// <summary>Shaft and vane-pass tone of the pump.</summary>
internal sealed class PumpSource : SoundSource
{
    private readonly PumpSpec _spec;

    public PumpSource(PumpSpec spec, int sampleRate, long seed) : base(spec, sampleRate)
    {
        _spec = spec;
        var random = new NoiseRandom(seed);
        Tones =
        [
            new Tone("shaft", sampleRate, random, 1),
            new Tone("vane", sampleRate, random, spec.Vanes),
            new Tone("vane2", sampleRate, random, 2 * spec.Vanes),
        ];
    }

    public override void Render(in HardwareState state, double gain, double start, Span<double> mix)
    {
        if (double.IsNaN(state.PumpRpm)) return;
        var shaft = state.PumpRpm / 60;
        Tones[0].Begin(shaft, gain * Db.ToAmplitude(_spec.ShaftToneDb), mix.Length);
        Tones[1].Begin(shaft * _spec.Vanes, gain * Db.ToAmplitude(_spec.VaneToneDb), mix.Length);
        Tones[2].Begin(shaft * _spec.Vanes * 2, gain * Db.ToAmplitude(_spec.VaneToneDb - 10), mix.Length);
        AddTones(mix);
        LevelDb = Db.FromPower(TonePower());
    }
}

/// <summary>A constant tone.</summary>
internal sealed class ExternalToneSource : SoundSource
{
    private readonly ExternalToneSpec _spec;

    public ExternalToneSource(ExternalToneSpec spec, int sampleRate, long seed) : base(spec, sampleRate)
    {
        _spec = spec;
        Tones = [new Tone("tone", sampleRate, new NoiseRandom(seed))];
    }

    public override void Render(in HardwareState state, double gain, double start, Span<double> mix)
    {
        Tones[0].Begin(_spec.FrequencyHz, gain * Db.ToAmplitude(_spec.LevelDb), mix.Length);
        AddTones(mix);
        LevelDb = Tones[0].LevelDb;
    }
}

/// <summary>Random events: a knock (low, short), a dropped object (high, short) or something passing by (up to 2 s).</summary>
internal sealed class ExternalEventsSource : SoundSource
{
    private readonly ExternalEventsSpec _spec;
    private readonly NoiseRandom _random;
    private readonly Burst _knock;
    private readonly Burst _drop;
    private readonly FilteredNoise _passing;
    private double _untilEvent;
    private double _passAmplitude;
    private long _passSamples;
    private long _passPosition;

    public ExternalEventsSource(ExternalEventsSpec spec, int sampleRate, long seed) : base(spec, sampleRate)
    {
        _spec = spec;
        _random = new NoiseRandom(seed);
        _untilEvent = 0.4; // the first event comes early, so a demonstration does not begin with a long wait
        _knock = new Burst(FilteredNoise.Band(sampleRate, seed ^ 0x55, 180, 0.8), sampleRate, 0.05);
        _drop = new Burst(FilteredNoise.Band(sampleRate, seed ^ 0xAA, 2500, 0.8), sampleRate, 0.02);
        _passing = new FilteredNoise(sampleRate, seed ^ 0xFF, BiquadCoefficients.BandPass(sampleRate, 500, 0.6));
    }

    public override void Render(in HardwareState state, double gain, double start, Span<double> mix)
    {
        var envelope = 0.0;
        for (var i = 0; i < mix.Length; i++)
        {
            _untilEvent -= 1 / (_spec.MeanIntervalSeconds * SampleRate);
            if (_untilEvent <= 0)
            {
                _untilEvent = _random.NextExponential();
                EventLog?.Add(start + i / (double)SampleRate);
                var amplitude = gain * Db.ToAmplitude(_spec.LevelDb - 8 * _random.NextUniform());
                switch ((int)(3 * _random.NextUniform()))
                {
                    case 0:
                        _knock.Trigger(amplitude);
                        break;
                    case 1:
                        _drop.Trigger(amplitude);
                        break;
                    default:
                        _passAmplitude = amplitude / 2;
                        _passSamples = (long)((0.5 + 1.5 * _random.NextUniform()) * SampleRate);
                        _passPosition = 0;
                        break;
                }
            }

            mix[i] += _knock.Next() + _drop.Next();
            if (_passPosition < _passSamples)
            {
                envelope = _passAmplitude * Math.Pow(Math.Sin(Math.PI * _passPosition++ / _passSamples), 2);
                mix[i] += envelope * _passing.Next();
            }
        }

        LevelDb = Db.FromPower(PowerOf(_knock.LevelDb) + PowerOf(_drop.LevelDb) + envelope * envelope);
    }
}
