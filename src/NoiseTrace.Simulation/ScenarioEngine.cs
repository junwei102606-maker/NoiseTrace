using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Simulation;

/// <summary>
/// One run of a scenario: script, hardware and sensors, advanced in ticks of 10 ms. Offline rendering and Demo Mode
/// use the same engine, so the same seed gives the same course of events. Not thread-safe.
/// </summary>
internal sealed class ScenarioEngine
{
    /// <summary>Tick length. Every supported sample rate has a whole number of samples per tick.</summary>
    public const double TickSeconds = 0.01;

    /// <summary>Ticks per second.</summary>
    public const int TickRate = 100;

    private readonly HardwareModel _hardware;
    private int _phase;
    private long _phaseStart;
    private long _phaseTicks;

    public ScenarioEngine(ScenarioDefinition scenario, long seed, DeviceNames names, SimulationControls controls)
    {
        Scenario = scenario;
        _phaseTicks = Ticks(scenario.Phases[0]);
        Inputs = ReadInputs(controls);
        _hardware = new HardwareModel(HardwareProfile.For(scenario.Device), Mix(seed, 1), Inputs);
        Sensors = new SensorBank(scenario.Device, names, Mix(seed, 2));
        // Fill the averaging windows with the idle state before the scenario, so the first sample is complete.
        for (var i = 0; i < TickRate; i++) Sensors.Step(in _hardware.State);
    }

    public ScenarioDefinition Scenario { get; }
    public SensorBank Sensors { get; }

    /// <summary>State at scenario time <see cref="Tick"/> * <see cref="TickSeconds"/>.</summary>
    public ref readonly HardwareState State => ref _hardware.State;

    public HardwareInputs Inputs { get; private set; }

    public long Tick { get; private set; }

    /// <summary>Index of the current step of the timeline.</summary>
    public int PhaseIndex => _phase;

    /// <summary>True when the last <see cref="Step"/> entered a new step of the timeline.</summary>
    public bool PhaseChanged { get; private set; }

    /// <summary>Advances by one tick. Returns a power event when the charger was connected or disconnected.</summary>
    public PowerEventKind? Step(SimulationControls controls)
    {
        var wasConnected = State.ChargerConnected;
        Tick++;
        PhaseChanged = false;
        if (Tick - _phaseStart >= _phaseTicks)
        {
            _phase = (_phase + 1) % Scenario.Phases.Count;
            _phaseStart = Tick;
            _phaseTicks = Ticks(Scenario.Phases[_phase]);
            PhaseChanged = true;
        }

        Inputs = ReadInputs(controls);
        _hardware.Step(Inputs);
        Sensors.Step(in _hardware.State);
        return State.ChargerConnected == wasConnected ? null
            : wasConnected ? PowerEventKind.AcDisconnected : PowerEventKind.AcConnected;
    }

    /// <summary>Independent random streams from one seed.</summary>
    public static long Mix(long seed, int stream) => unchecked(seed * 6364136223846793005L + stream * 1442695040888963407L);

    private static long Ticks(ScenarioPhase phase) => Math.Max(1, (long)Math.Round(phase.Seconds * TickRate));

    private HardwareInputs ReadInputs(SimulationControls controls)
    {
        var phase = Scenario.Phases[_phase];
        var progress = (Tick - _phaseStart) / (double)_phaseTicks;
        var intensity = controls.Workload is null
            ? phase.IntensityStart + (phase.IntensityEnd - phase.IntensityStart) * progress
            : 1;
        double? fan = phase.CaseFanStart is { } start ? start + ((phase.CaseFanEnd ?? start) - start) * progress : null;
        return new HardwareInputs(
            controls.Workload ?? phase.Workload,
            Math.Clamp(intensity, 0, 1),
            controls.FrameCap ?? phase.FrameCap,
            controls.ChargerConnected ?? phase.ChargerConnected,
            fan);
    }
}
