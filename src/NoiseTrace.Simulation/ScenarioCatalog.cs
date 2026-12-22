namespace NoiseTrace.Simulation;

/// <summary>The built-in scenarios.</summary>
public static class ScenarioCatalog
{
    /// <summary>Id of the scenario Demo Mode starts with.</summary>
    public const string DefaultId = "gpu-coil-whine";

    private static readonly FanSpec GpuFan = new("gpu-fan", FanPosition.Gpu) { X = 0.6, Y = 0.62, Blades = 11, BroadbandDb = -50, BladeToneDb = -58 };
    private static readonly FanSpec CpuFan = new("cpu-fan", FanPosition.Cpu) { X = 0.62, Y = 0.32, Blades = 7, BroadbandDb = -54, BladeToneDb = -60 };
    private static readonly FanSpec CaseFan = new("case-fan", FanPosition.Case) { X = 0.06, Y = 0.5, Blades = 9, BroadbandDb = -53, BladeToneDb = -58 };
    private static readonly CoilWhineSpec GpuCoils = new("gpu-coils") { X = 0.5, Y = 0.58 };

    /// <summary>All scenarios in the order they should be offered.</summary>
    public static IReadOnlyList<ScenarioDefinition> All { get; } = Array.AsReadOnly<ScenarioDefinition>(
    [
        new()
        {
            Id = DefaultId,
            Phases =
            [
                new(6, Workload.Idle),
                new(20, Workload.Game),
                new(8, Workload.Idle),
                new(14, Workload.Game),
                new(14, Workload.Game) { FrameCap = true },
                new(10, Workload.Game),
                new(12, Workload.Idle),
            ],
            Sources = [GpuCoils, GpuFan, CpuFan, CaseFan],
        },
        new()
        {
            Id = "laptop-charger-buzz",
            Device = VirtualDevice.Laptop,
            Phases =
            [
                new(15, Workload.Idle),
                new(15, Workload.Idle) { ChargerConnected = false },
            ],
            Sources =
            [
                new ChargerBuzzSpec("charger") { X = 0.95, Y = 0.05 },
                new FanSpec("laptop-fan", FanPosition.Cpu) { X = 0.22, Y = 0.15, Blades = 37, BroadbandDb = -44, BladeToneDb = -54, ShaftToneDb = -66 },
            ],
        },
        new()
        {
            Id = "fan-resonance",
            Phases =
            [
                new(6, Workload.Idle) { CaseFanStart = 35 },
                new(45, Workload.Idle) { CaseFanStart = 35, CaseFanEnd = 85 },
                new(6, Workload.Idle) { CaseFanStart = 85 },
                new(40, Workload.Idle) { CaseFanStart = 85, CaseFanEnd = 35 },
            ],
            // The blade-pass tone meets the resonance of the side panel at 1267 RPM.
            Sources = [CaseFan with { BladeToneDb = -50, Resonance = new FanResonance(190, 18, 25) }, CpuFan],
        },
        new()
        {
            Id = "idle-hum",
            Phases = [new(60, Workload.Idle)],
            Sources =
            [
                new PowerSupplyHumSpec("power-supply") { X = 0.8, Y = 0.92 },
                new PumpSpec("pump") { X = 0.62, Y = 0.3 },
                new HardDiskSpec("hard-disk") { X = 0.2, Y = 0.9 },
                CaseFan,
            ],
        },
        new()
        {
            Id = "periodic-tick",
            Phases = [new(20, Workload.Idle), new(35, Workload.CpuWork), new(25, Workload.Idle)],
            Sources = [CpuFan with { TickDb = -32 }, CaseFan],
        },
        new()
        {
            Id = "quiet-baseline",
            RoomDb = -68,
            Phases = [new(60, Workload.Idle)],
            Sources = [CpuFan with { BroadbandDb = -56, BladeToneDb = -66, ShaftToneDb = -70 }, CaseFan with { BroadbandDb = -56, BladeToneDb = -66, ShaftToneDb = -70 }],
        },
        new()
        {
            Id = "confounded-load",
            Phases =
            [
                new(10, Workload.FullLoad) { IntensityStart = 0.05, IntensityEnd = 0.05, CaseFanStart = 35 },
                new(25, Workload.FullLoad) { IntensityStart = 0.05, CaseFanStart = 35, CaseFanEnd = 90 },
                new(15, Workload.FullLoad) { CaseFanStart = 90 },
                new(25, Workload.FullLoad) { IntensityEnd = 0.05, CaseFanStart = 90, CaseFanEnd = 35 },
            ],
            Sources = [GpuCoils, GpuFan, CpuFan, CaseFan with { BroadbandDb = -48, BladeToneDb = -52 }],
        },
        new()
        {
            Id = "unrelated-tone",
            Phases = [new(14, Workload.Idle), new(20, Workload.Game), new(14, Workload.CpuWork), new(12, Workload.Idle)],
            Sources = [new ExternalToneSpec("other-device") { IsExternal = true }, GpuFan, CpuFan, CaseFan],
        },
        new()
        {
            Id = "external-noise",
            Phases = [new(30, Workload.Idle), new(20, Workload.Game) { FrameCap = true }, new(20, Workload.Idle)],
            Sources = [new ExternalEventsSpec("room-events") { IsExternal = true, MeanIntervalSeconds = 6 }, CpuFan, CaseFan],
        },
    ]);

    /// <summary>Finds a scenario by id.</summary>
    /// <exception cref="KeyNotFoundException">There is no such scenario.</exception>
    public static ScenarioDefinition Get(string id) =>
        Find(id) ?? throw new KeyNotFoundException($"There is no simulation scenario '{id}'.");

    /// <summary>Finds a scenario by id; null when there is none (for example an id from an old settings file).</summary>
    public static ScenarioDefinition? Find(string? id) => All.FirstOrDefault(s => s.Id == id);
}
