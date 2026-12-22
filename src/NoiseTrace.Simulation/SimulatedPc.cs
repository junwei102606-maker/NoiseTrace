using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Simulation;

/// <summary>What the virtual PC is doing right now, for the Demo Mode controls.</summary>
/// <param name="Scenario">Current scenario.</param>
/// <param name="ScenarioSeconds">Time since the scenario was selected.</param>
/// <param name="PhaseIndex">Current step of the scripted timeline.</param>
/// <param name="Workload">Effective workload (script or override).</param>
/// <param name="FrameCap">Whether the frame-rate cap is on.</param>
/// <param name="ChargerConnected">Whether external power is connected; always true for a tower.</param>
public sealed record SimulationStatus(ScenarioDefinition Scenario, double ScenarioSeconds, int PhaseIndex,
    Workload Workload, bool FrameCap, bool ChargerConnected)
{
    /// <summary>Whether plugging the charger in and out makes sense for this PC.</summary>
    public bool HasCharger => Scenario.Device == VirtualDevice.Laptop;
}

/// <summary>Hardware state of one tick together with everything the sound model needs to render it.</summary>
internal struct LiveFrame
{
    public HardwareState State;
    public ScenarioDefinition Scenario;
    public SimulationControls Controls;
    /// <summary>Counts scenario selections; a change means the sound model has to be replaced.</summary>
    public int Generation;
}

/// <summary>Sensor values together with the list they belong to.</summary>
internal readonly record struct LiveReading(int Generation, SensorBank Sensors, MachineInfo Machine, float[] Values);

/// <summary>
/// The virtual PC of Demo Mode. It runs on the application clock and is shared by the audio sources and hardware
/// monitors created from it, so sound and telemetry always describe the same moment.
/// <para>All members are thread-safe. The object owns no threads and needs no disposal: it advances when a source or a
/// monitor asks for the present. If nobody asks for two seconds (nothing is running, or the machine slept), the
/// scenario pauses and continues where it was.</para>
/// </summary>
public sealed class SimulatedPc
{
    private const int HistoryTicks = 128;
    private const int MaxCatchUpTicks = 2 * ScenarioEngine.TickRate;
    private const int MaxEvents = 64;

    private readonly Lock _gate = new();
    private readonly IClock _clock;
    private readonly ILocalizer? _localizer;
    private readonly long _seed;
    private readonly LiveFrame[] _frames = new LiveFrame[HistoryTicks];
    private readonly Queue<PowerEvent> _events = new();
    private ScenarioEngine _engine;
    private DeviceNames _names;
    private SimulationControls _controls = new();
    private long _eventCount;
    private long _tick = -1;   // latest computed tick; counts on across scenario changes
    private double _origin;    // clock time of tick 0
    private int _generation;

    /// <param name="scenarioId">Built-in scenario to begin with; unknown ids fall back to the default.</param>
    /// <param name="localizer">Language of the device names. They are read when a scenario is selected.</param>
    /// <param name="clock">Defaults to <see cref="MonotonicClock.Shared"/>.</param>
    /// <param name="seed">Seed of all random variations.</param>
    public SimulatedPc(string? scenarioId = null, ILocalizer? localizer = null, IClock? clock = null, long seed = 1)
    {
        _clock = clock ?? MonotonicClock.Shared;
        _localizer = localizer;
        _seed = seed;
        _names = SimulationText.Names(localizer);
        _engine = CreateEngine(ScenarioCatalog.Find(scenarioId) ?? ScenarioCatalog.Get(ScenarioCatalog.DefaultId), _names, _controls);
    }

    /// <summary>The current scenario. Change it with <see cref="SelectScenario(string)"/>.</summary>
    public ScenarioDefinition Scenario
    {
        get
        {
            lock (_gate) return _engine.Scenario;
        }
    }

    /// <summary>
    /// Overrides made by the user. Takes effect within 10 ms, also while running:
    /// <c>pc.Controls = pc.Controls with { ChargerConnected = false };</c>
    /// </summary>
    public SimulationControls Controls
    {
        get
        {
            lock (_gate) return _controls;
        }
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                // The ticks up to now happened under the old settings; a change must not reach back in time.
                if (_tick >= 0) Advance();
                _controls = value;
            }
        }
    }

    internal IClock Clock => _clock;

    internal string MicrophoneName
    {
        get
        {
            lock (_gate) return _names.Microphone;
        }
    }

    /// <summary>Switches to a built-in scenario.</summary>
    /// <exception cref="KeyNotFoundException">There is no scenario with this id.</exception>
    public void SelectScenario(string scenarioId) => SelectScenario(ScenarioCatalog.Get(scenarioId));

    /// <summary>
    /// Switches to a scenario and starts its timeline from the beginning. Running audio sources and monitors carry on
    /// with the new one. Workload, charger and frame-cap overrides are cleared; probe and microphone settings stay.
    /// </summary>
    public void SelectScenario(ScenarioDefinition scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        scenario.Validate();
        var names = SimulationText.Names(_localizer);
        var controls = Controls with { Workload = null, ChargerConnected = null, FrameCap = null };
        var engine = CreateEngine(scenario, names, controls); // takes a few milliseconds, so not inside the lock
        lock (_gate)
        {
            if (_tick >= 0) Advance();
            var wasConnected = _engine.State.ChargerConnected;
            _controls = controls;
            _names = names;
            _engine = engine;
            _generation++;
            if (_tick >= 0 && engine.State.ChargerConnected != wasConnected)
                AddEvent(wasConnected ? PowerEventKind.AcDisconnected : PowerEventKind.AcConnected);
        }
    }

    /// <summary>Current activity of the virtual PC.</summary>
    public SimulationStatus GetStatus()
    {
        lock (_gate)
        {
            var inputs = _engine.Inputs;
            return new SimulationStatus(_engine.Scenario, _engine.Tick * ScenarioEngine.TickSeconds, _engine.PhaseIndex,
                inputs.Workload, inputs.FrameCap, _engine.State.ChargerConnected);
        }
    }

    /// <summary>
    /// Creates a microphone that listens to this PC. Create a new one for every start of the capture pipeline; the
    /// caller owns and disposes it.
    /// </summary>
    /// <param name="sampleRate">8000 to 192000 Hz, in multiples of 100 Hz.</param>
    public SimulatedAudioSource CreateAudioSource(int sampleRate = 48000) => new(this, sampleRate);

    /// <summary>Creates a hardware monitor that reads the sensors of this PC. The caller owns and disposes it.</summary>
    public SimulatedHardwareMonitor CreateHardwareMonitor() => new(this);

    // ------------------------------------------------------------------ used by the source and the monitor

    /// <summary>Latest tick that has begun.</summary>
    internal long CurrentTick()
    {
        lock (_gate)
        {
            Advance();
            return _tick;
        }
    }

    /// <summary>Clock time of a tick.</summary>
    internal double ClockOf(long tick)
    {
        lock (_gate) return _origin + tick * ScenarioEngine.TickSeconds;
    }

    /// <summary>Copies the state at a tick. False when it lies in the future or too far in the past.</summary>
    internal bool TryGetFrame(long tick, out LiveFrame frame)
    {
        lock (_gate)
        {
            Advance();
            var available = tick <= _tick && tick > _tick - HistoryTicks && tick >= 0;
            frame = available ? _frames[tick % HistoryTicks] : default;
            return available;
        }
    }

    internal LiveReading ReadSensors()
    {
        lock (_gate)
        {
            Advance();
            return new LiveReading(_generation, _engine.Sensors, SensorBank.Machine(_engine.Scenario.Device, _names), _engine.Sensors.Read());
        }
    }

    internal long EventCount
    {
        get
        {
            lock (_gate) return _eventCount;
        }
    }

    /// <summary>Returns the next power event after <paramref name="cursor"/>, or null.</summary>
    internal PowerEvent? NextEvent(ref long cursor)
    {
        lock (_gate)
        {
            Advance();
            var oldest = _eventCount - _events.Count;
            if (cursor < oldest) cursor = oldest;
            return cursor < _eventCount ? _events.ElementAt((int)(cursor++ - oldest)) : null;
        }
    }

    private ScenarioEngine CreateEngine(ScenarioDefinition scenario, DeviceNames names, SimulationControls controls) =>
        new(scenario, _seed, names, controls);

    /// <summary>Computes all ticks up to the present. Called with the lock held.</summary>
    private void Advance()
    {
        var now = _clock.Now;
        if (_tick < 0)
        {
            _origin = now;
            _tick = 0;
            StoreFrame();
            return;
        }

        var due = (long)Math.Floor((now - _origin) / ScenarioEngine.TickSeconds + 1e-6);
        if (due - _tick > MaxCatchUpTicks)
        {
            _origin += (due - _tick) * ScenarioEngine.TickSeconds; // pause instead of replaying a long gap
            return;
        }

        while (_tick < due)
        {
            var change = _engine.Step(_controls);
            _tick++;
            StoreFrame();
            if (change is { } kind) AddEvent(kind);
        }
    }

    private void StoreFrame()
    {
        ref var frame = ref _frames[_tick % HistoryTicks];
        frame.State = _engine.State;
        frame.Scenario = _engine.Scenario;
        frame.Controls = _controls;
        frame.Generation = _generation;
    }

    private void AddEvent(PowerEventKind kind)
    {
        if (_events.Count == MaxEvents) _events.Dequeue();
        _events.Enqueue(new PowerEvent(_origin + _tick * ScenarioEngine.TickSeconds, kind));
        _eventCount++;
    }
}
