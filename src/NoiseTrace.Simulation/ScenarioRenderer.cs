using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Simulation;

/// <summary>Options for <see cref="ScenarioRenderer"/>.</summary>
public sealed record RenderOptions
{
    /// <summary>Length, rounded to 10 ms.</summary>
    public double Seconds { get; init; } = 60;

    /// <summary>8000 to 192000 Hz, in multiples of 100 Hz.</summary>
    public int SampleRate { get; init; } = 48000;

    /// <summary>The same scenario, options and seed always give the same result, bit for bit.</summary>
    public long Seed { get; init; } = 1;

    /// <summary>Time between telemetry samples, rounded to 10 ms. The first one is at time 0.</summary>
    public double TelemetryIntervalSeconds { get; init; } = 1;

    /// <summary>Overrides that stay in force during the whole rendering.</summary>
    public SimulationControls Controls { get; init; } = new();

    /// <summary>
    /// Overrides as a function of scenario time, for example a probe that moves from place to place. Replaces
    /// <see cref="Controls"/>. Called once per 10 ms.
    /// </summary>
    public Func<double, SimulationControls>? ControlsAt { get; init; }

    /// <summary>Language of the hardware names in the sensor list; English when null.</summary>
    public ILocalizer? Localizer { get; init; }
}

/// <summary>A step of the timeline as it was rendered.</summary>
/// <param name="Start">Start in seconds.</param>
/// <param name="End">End in seconds (cut off at the end of the rendering).</param>
/// <param name="Phase">The scripted step. Overrides in <see cref="RenderOptions.Controls"/> are not reflected here.</param>
public sealed record RenderedPhase(double Start, double End, ScenarioPhase Phase);

/// <summary>A scenario rendered into memory. All times are seconds from the first audio sample.</summary>
public sealed class SimulatedRecording
{
    /// <summary>The scenario.</summary>
    public required ScenarioDefinition Scenario { get; init; }

    /// <summary>Always <see cref="DataOrigin.Simulated"/>.</summary>
    public DataOrigin Origin => DataOrigin.Simulated;

    /// <summary>Sample rate of <see cref="Audio"/>.</summary>
    public required int SampleRate { get; init; }

    /// <summary>Mono samples in [-1, 1].</summary>
    public required float[] Audio { get; init; }

    /// <summary>Length in seconds.</summary>
    public double Seconds => Audio.Length / (double)SampleRate;

    /// <summary>The virtual PC.</summary>
    public required MachineInfo Machine { get; init; }

    /// <summary>Sensors; the values of every telemetry sample are in this order.</summary>
    public required IReadOnlyList<SensorDescriptor> Sensors { get; init; }

    /// <summary>Readings the virtual PC does not offer.</summary>
    public required IReadOnlyList<UnavailableSensor> Unavailable { get; init; }

    /// <summary>Telemetry samples.</summary>
    public required IReadOnlyList<TelemetrySample> Telemetry { get; init; }

    /// <summary>Charger events, exact to 10 ms.</summary>
    public required IReadOnlyList<PowerEvent> PowerEvents { get; init; }

    /// <summary>Steps of the timeline, useful as markers or segments.</summary>
    public required IReadOnlyList<RenderedPhase> Phases { get; init; }

    /// <summary>What an analysis should find.</summary>
    public required GroundTruth Truth { get; init; }

    /// <summary>The telemetry in the columnar form used by stored sessions.</summary>
    public TelemetrySeries ToTelemetrySeries()
    {
        var values = new float[Sensors.Count][];
        for (var s = 0; s < values.Length; s++)
        {
            values[s] = new float[Telemetry.Count];
            for (var i = 0; i < values[s].Length; i++) values[s][i] = Telemetry[i].Values[s];
        }

        return new TelemetrySeries { Sensors = Sensors, Time = [.. Telemetry.Select(t => t.Time)], Values = values };
    }
}

/// <summary>Renders scenarios faster than real time, for tests and example sessions.</summary>
public static class ScenarioRenderer
{
    private const int TruthTicks = 10; // ten truth samples per second

    /// <summary>Renders a built-in scenario.</summary>
    /// <exception cref="KeyNotFoundException">There is no scenario with this id.</exception>
    public static SimulatedRecording Render(string scenarioId, RenderOptions? options = null, CancellationToken cancellationToken = default) =>
        Render(ScenarioCatalog.Get(scenarioId), options, cancellationToken);

    /// <summary>Renders a scenario.</summary>
    public static SimulatedRecording Render(ScenarioDefinition scenario, RenderOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        options ??= new RenderOptions();
        scenario.Validate();
        if (!(options.Seconds > 0 && options.Seconds <= 4 * 3600))
            throw new ArgumentOutOfRangeException(nameof(options), options.Seconds, "Seconds must be positive and at most four hours.");
        if (!(options.TelemetryIntervalSeconds >= ScenarioEngine.TickSeconds))
            throw new ArgumentOutOfRangeException(nameof(options), options.TelemetryIntervalSeconds, "The telemetry interval must be at least 10 ms.");

        var controlsAt = options.ControlsAt ?? (_ => options.Controls);
        var names = SimulationText.Names(options.Localizer);
        var engine = new ScenarioEngine(scenario, options.Seed, names, controlsAt(0));
        var sound = new SoundModel(scenario, options.SampleRate, options.Seed);
        foreach (var source in sound.Sources) source.EventLog = [];

        var ticks = Math.Max(1, (int)Math.Round(options.Seconds * ScenarioEngine.TickRate));
        var telemetryTicks = (int)Math.Round(options.TelemetryIntervalSeconds * ScenarioEngine.TickRate);
        var audio = new float[checked((long)ticks * sound.BlockLength)];
        var telemetry = new List<TelemetrySample>(ticks / telemetryTicks + 1) { new(0, engine.Sensors.Read()) };
        var events = new List<PowerEvent>();
        var phases = new List<RenderedPhase>();
        var phaseStart = 0.0;
        var phaseIndex = 0;

        var truthCount = ticks / TruthTicks;
        var time = new double[truthCount];
        var truth = Array.ConvertAll(sound.Sources, s => new SourceTruth(s.Spec, [.. s.Tones.Select(t => new ToneTruth(t.Name, t.Order, truthCount))], truthCount));

        for (var tick = 1; tick <= ticks; tick++)
        {
            if (tick % 100 == 0) cancellationToken.ThrowIfCancellationRequested();
            var start = (tick - 1) * ScenarioEngine.TickSeconds;
            var end = tick * ScenarioEngine.TickSeconds;
            var controls = controlsAt(end);
            if (engine.Step(controls) is { } kind) events.Add(new PowerEvent(end, kind));
            if (engine.PhaseChanged)
            {
                phases.Add(new RenderedPhase(phaseStart, end, scenario.Phases[phaseIndex]));
                (phaseStart, phaseIndex) = (end, engine.PhaseIndex);
            }

            sound.Render(in engine.State, controls, start, audio.AsSpan((tick - 1) * sound.BlockLength, sound.BlockLength));
            if (tick % telemetryTicks == 0) telemetry.Add(new TelemetrySample(end, engine.Sensors.Read()));
            if (tick % TruthTicks == 0) Record(tick / TruthTicks - 1, end);
        }

        var length = ticks * ScenarioEngine.TickSeconds;
        if (length > phaseStart) phases.Add(new RenderedPhase(phaseStart, length, scenario.Phases[phaseIndex]));
        for (var i = 0; i < truth.Length; i++) truth[i].EventTimes = [.. sound.Sources[i].EventLog!];

        return new SimulatedRecording
        {
            Scenario = scenario,
            SampleRate = options.SampleRate,
            Audio = audio,
            Machine = SensorBank.Machine(scenario.Device, names),
            Sensors = engine.Sensors.Sensors,
            Unavailable = engine.Sensors.Unavailable,
            Telemetry = telemetry,
            PowerEvents = events,
            Phases = phases,
            Truth = new GroundTruth { Time = time, Sources = truth, Links = GroundTruth.LinksOf(scenario, engine.Sensors.Sensors) },
        };

        void Record(int index, double now)
        {
            time[index] = now;
            for (var s = 0; s < truth.Length; s++)
            {
                var source = sound.Sources[s];
                truth[s].LevelDb[index] = (float)source.LevelDb;
                truth[s].RepetitionHz[index] = (float)source.RepetitionHz;
                for (var t = 0; t < source.Tones.Length; t++)
                {
                    truth[s].Tones[t].FrequencyHz[index] = (float)source.Tones[t].Hz;
                    truth[s].Tones[t].LevelDb[index] = (float)source.Tones[t].LevelDb;
                }
            }
        }
    }
}
