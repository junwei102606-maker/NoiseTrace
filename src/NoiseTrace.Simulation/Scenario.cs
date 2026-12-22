using NoiseTrace.Core.Localization;

namespace NoiseTrace.Simulation;

/// <summary>What the virtual PC is doing.</summary>
public enum Workload
{
    /// <summary>Desktop, nothing running.</summary>
    Idle,
    /// <summary>A game: the graphics card is busy, scenes change every few seconds, a frame rate exists.</summary>
    Game,
    /// <summary>Processor work without graphics (rendering, compiling).</summary>
    CpuWork,
    /// <summary>Processor and graphics card busy together, steadily.</summary>
    FullLoad,
}

/// <summary>Kind of virtual PC. Decides power limits, fans, sensors and the meaning of positions on the map.</summary>
public enum VirtualDevice
{
    /// <summary>Desktop tower with a discrete graphics card, seen from the side: x 0 = front, 1 = rear, y 0 = top.</summary>
    Tower,
    /// <summary>Laptop with battery and charger, seen from above: x 0 = left, 1 = right, y 0 = rear (hinge).</summary>
    Laptop,
}

/// <summary>Processing that the simulated microphone applies, to demonstrate the input quality warnings.</summary>
public enum MicrophoneProcessing
{
    /// <summary>Clean signal.</summary>
    None,
    /// <summary>Automatic gain control: quiet passages are turned up, loud ones down.</summary>
    AutomaticGain,
    /// <summary>Noise suppression: steady sound fades away within seconds, only changes come through.</summary>
    NoiseSuppression,
}

/// <summary>One step of the scripted timeline of a scenario.</summary>
/// <param name="Seconds">Length of the step.</param>
/// <param name="Workload">What the PC does meanwhile.</param>
public sealed record ScenarioPhase(double Seconds, Workload Workload)
{
    /// <summary>Whether the 60 fps frame-rate cap is on (only matters in a game).</summary>
    public bool FrameCap { get; init; }

    /// <summary>Whether the charger is connected (only matters for a laptop).</summary>
    public bool ChargerConnected { get; init; } = true;

    /// <summary>Scales the load at the start of the step, 0 to 1. Between start and end it changes linearly.</summary>
    public double IntensityStart { get; init; } = 1;

    /// <summary>Scales the load at the end of the step, 0 to 1.</summary>
    public double IntensityEnd { get; init; } = 1;

    /// <summary>Case fan duty in percent at the start of the step; null = automatic (follows temperature).</summary>
    public double? CaseFanStart { get; init; }

    /// <summary>Case fan duty in percent at the end of the step; null = same as the start.</summary>
    public double? CaseFanEnd { get; init; }
}

/// <summary>
/// One sound source of a scenario. Levels are dBFS (full-scale sine = 0) at the microphone in its default place on the
/// desk; <see cref="X"/> and <see cref="Y"/> place the source on the device layout for the acoustic map.
/// </summary>
/// <param name="Id">Identifier, unique within the scenario. Also used in the ground truth.</param>
public abstract record SoundSourceSpec(string Id)
{
    /// <summary>Horizontal position on the layout, 0 to 1 (see <see cref="VirtualDevice"/>).</summary>
    public double X { get; init; } = 0.5;

    /// <summary>Vertical position on the layout, 0 = top, 1 = bottom.</summary>
    public double Y { get; init; } = 0.5;

    /// <summary>True for sounds from elsewhere in the room: moving the probe on the PC does not change them.</summary>
    public bool IsExternal { get; init; }
}

/// <summary>
/// Coil whine of the graphics card: tones and narrow-band noise at a fixed mechanical resonance, with an amplitude
/// proportional to GPU power and no thermal lag. While frames are rendered, the sound is switched on and off at the
/// frame rate; the more the card is busy, the shorter the pauses.
/// </summary>
public sealed record CoilWhineSpec(string Id) : SoundSourceSpec(Id)
{
    /// <summary>Resonance frequency; the main tone.</summary>
    public double FrequencyHz { get; init; } = 8200;

    /// <summary>Second tone.</summary>
    public double SecondFrequencyHz { get; init; } = 12350;

    /// <summary>Level of the main tone at maximum GPU power, without the gating.</summary>
    public double LevelDb { get; init; } = -46;

    /// <summary>Second tone relative to the main tone.</summary>
    public double SecondToneDb { get; init; } = -9;

    /// <summary>Resonant noise relative to the main tone.</summary>
    public double NoiseDb { get; init; } = -3;

    /// <summary>Quality factor of the resonance; the noise is about <c>FrequencyHz / Q</c> wide.</summary>
    public double Q { get; init; } = 14;
}

/// <summary>Which fan of the virtual PC a <see cref="FanSpec"/> sounds like.</summary>
public enum FanPosition
{
    /// <summary>Processor fan; in a laptop the only fan.</summary>
    Cpu,
    /// <summary>Fans of the graphics card.</summary>
    Gpu,
    /// <summary>Case fan.</summary>
    Case,
}

/// <summary>A resonance of a panel or cage that amplifies any fan tone passing through it.</summary>
/// <param name="FrequencyHz">Centre frequency.</param>
/// <param name="GainDb">Amplification at the centre.</param>
/// <param name="Q">Quality factor.</param>
public sealed record FanResonance(double FrequencyHz, double GainDb, double Q);

/// <summary>
/// Fan noise: shaft tone (RPM / 60), blade-pass tone (blades x RPM / 60) with two harmonics, and broadband air noise.
/// Every component follows 50 log10 of the speed ratio. Levels are given at the maximum speed of the fan.
/// </summary>
public sealed record FanSpec(string Id, FanPosition Fan) : SoundSourceSpec(Id)
{
    /// <summary>Number of blades.</summary>
    public int Blades { get; init; } = 9;

    /// <summary>Broadband air noise at maximum speed.</summary>
    public double BroadbandDb { get; init; } = -50;

    /// <summary>Blade-pass tone at maximum speed; its 2nd and 3rd harmonics are 9 and 15 dB lower.</summary>
    public double BladeToneDb { get; init; } = -56;

    /// <summary>Shaft tone at maximum speed.</summary>
    public double ShaftToneDb { get; init; } = -62;

    /// <summary>Optional structural resonance.</summary>
    public FanResonance? Resonance { get; init; }

    /// <summary>Optional rub: one tick per revolution. Level of a tick at its start; null = no rub.</summary>
    public double? TickDb { get; init; }
}

/// <summary>
/// Charger noise while on external power: a kHz tone modulated at twice the mains frequency, plus hum at twice the
/// mains frequency and its harmonics.
/// </summary>
public sealed record ChargerBuzzSpec(string Id) : SoundSourceSpec(Id)
{
    /// <summary>Mains frequency: 50 or 60 Hz.</summary>
    public double MainsHz { get; init; } = 50;

    /// <summary>Frequency of the buzz carrier.</summary>
    public double FrequencyHz { get; init; } = 6800;

    /// <summary>Level of the carrier.</summary>
    public double LevelDb { get; init; } = -50;

    /// <summary>Modulation depth, 0 to 1.</summary>
    public double ModulationDepth { get; init; } = 0.8;

    /// <summary>Level of the hum fundamental.</summary>
    public double HumDb { get; init; } = -62;
}

/// <summary>Hum of the power supply at twice the mains frequency and harmonics; 10 log10 of the total power.</summary>
public sealed record PowerSupplyHumSpec(string Id) : SoundSourceSpec(Id)
{
    /// <summary>Mains frequency: 50 or 60 Hz.</summary>
    public double MainsHz { get; init; } = 50;

    /// <summary>Level of the fundamental at 100 W total power.</summary>
    public double LevelDb { get; init; } = -55;
}

/// <summary>Hard disk: steady spindle tone and clicks of the head while the disk is active.</summary>
public sealed record HardDiskSpec(string Id) : SoundSourceSpec(Id)
{
    /// <summary>Spindle speed.</summary>
    public double Rpm { get; init; } = 7200;

    /// <summary>Level of the spindle tone.</summary>
    public double SpindleDb { get; init; } = -60;

    /// <summary>Level of a seek click at its start.</summary>
    public double SeekDb { get; init; } = -42;
}

/// <summary>Water pump: shaft tone and vane-pass tone, following the pump speed.</summary>
public sealed record PumpSpec(string Id) : SoundSourceSpec(Id)
{
    /// <summary>Number of vanes.</summary>
    public int Vanes { get; init; } = 6;

    /// <summary>Level of the vane-pass tone.</summary>
    public double VaneToneDb { get; init; } = -56;

    /// <summary>Level of the shaft tone.</summary>
    public double ShaftToneDb { get; init; } = -58;
}

/// <summary>A steady tone from elsewhere in the room that has nothing to do with the PC (a decoy).</summary>
public sealed record ExternalToneSpec(string Id) : SoundSourceSpec(Id)
{
    /// <summary>Frequency.</summary>
    public double FrequencyHz { get; init; } = 2400;

    /// <summary>Level.</summary>
    public double LevelDb { get; init; } = -50;
}

/// <summary>Unrelated events in the room at random times: knocks, something rolling past, a dropped object.</summary>
public sealed record ExternalEventsSpec(string Id) : SoundSourceSpec(Id)
{
    /// <summary>Mean time between events.</summary>
    public double MeanIntervalSeconds { get; init; } = 9;

    /// <summary>Level of an event at its loudest moment; individual events are up to 8 dB quieter.</summary>
    public double LevelDb { get; init; } = -32;
}

/// <summary>A virtual PC, its sounds and a timeline that repeats endlessly.</summary>
public sealed record ScenarioDefinition
{
    /// <summary>Stable id, for example "gpu-coil-whine".</summary>
    public required string Id { get; init; }

    /// <summary>Kind of PC.</summary>
    public VirtualDevice Device { get; init; }

    /// <summary>Scripted timeline; starts over when it reaches the end.</summary>
    public required IReadOnlyList<ScenarioPhase> Phases { get; init; }

    /// <summary>Sound sources.</summary>
    public required IReadOnlyList<SoundSourceSpec> Sources { get; init; }

    /// <summary>Level of the pink background noise of the room.</summary>
    public double RoomDb { get; init; } = -64;

    /// <summary>Length of one pass of the timeline.</summary>
    public double LoopSeconds
    {
        get
        {
            var sum = 0.0;
            foreach (var phase in Phases) sum += phase.Seconds;
            return sum;
        }
    }

    /// <summary>Display name (register this assembly with the localizer).</summary>
    public LocalizedText Name => new($"simulation.scenario.{Id}.name");

    /// <summary>One or two sentences on what can be heard and what it demonstrates.</summary>
    public LocalizedText Description => new($"simulation.scenario.{Id}.description");

    internal void Validate()
    {
        if (Phases.Count == 0) throw new ArgumentException("A scenario needs at least one phase.");
        foreach (var phase in Phases)
            if (!(phase.Seconds > 0)) throw new ArgumentException("Phases must have a positive length.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in Sources)
            if (!ids.Add(source.Id)) throw new ArgumentException($"The source id '{source.Id}' is used twice.");
    }
}

/// <summary>A place of the probe on the device layout, both axes 0 to 1 as in <c>MapPosition</c>.</summary>
public readonly record struct ProbePosition(double X, double Y);

/// <summary>
/// What the user changes in Demo Mode. Null means "follow the scripted timeline of the scenario".
/// Immutable: change it with <c>pc.Controls = pc.Controls with { ... }</c>.
/// </summary>
public sealed record SimulationControls
{
    /// <summary>Fixed workload, or null to follow the script.</summary>
    public Workload? Workload { get; init; }

    /// <summary>Charger plugged in or not, or null to follow the script. No effect on a tower.</summary>
    public bool? ChargerConnected { get; init; }

    /// <summary>60 fps frame-rate cap on or off, or null to follow the script.</summary>
    public bool? FrameCap { get; init; }

    /// <summary>Microphone held at a place on the PC, or null for its default place on the desk.</summary>
    public ProbePosition? Probe { get; init; }

    /// <summary>Processing applied by the microphone.</summary>
    public MicrophoneProcessing Processing { get; init; }

    /// <summary>Input gain. Large values make the signal clip, which demonstrates the clipping warning.</summary>
    public double MicrophoneGainDb { get; init; }
}
