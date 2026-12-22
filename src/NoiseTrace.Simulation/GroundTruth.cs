using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Simulation;

/// <summary>How a sound really depends on a reading.</summary>
public enum TrueLinkKind
{
    /// <summary>The level follows the reading.</summary>
    Level,
    /// <summary>The tone frequencies are proportional to the reading.</summary>
    Frequency,
    /// <summary>The repetition rate of pulses follows the reading.</summary>
    Repetition,
}

/// <summary>A dependency that is built into the simulation. Any other association found in the data is a coincidence.</summary>
/// <param name="SourceId">Id of the sound source.</param>
/// <param name="Role">Reading that drives it.</param>
/// <param name="Kind">What depends on it.</param>
public sealed record TrueLink(string SourceId, SensorRole Role, TrueLinkKind Kind);

/// <summary>One spectral line of a source over time.</summary>
public sealed class ToneTruth
{
    internal ToneTruth(string name, double? order, int count)
    {
        Name = name;
        Order = order;
        FrequencyHz = new float[count];
        LevelDb = new float[count];
    }

    /// <summary>Short technical name, for example "blade" or "carrier".</summary>
    public string Name { get; }

    /// <summary>Multiple of the fundamental (of the shaft rate for rotating sources), if there is one.</summary>
    public double? Order { get; }

    /// <summary>Frequency at each time, NaN while silent.</summary>
    public float[] FrequencyHz { get; }

    /// <summary>Level at each time in dBFS, <see cref="Db.Floor"/> while silent.</summary>
    public float[] LevelDb { get; }
}

/// <summary>What one sound source really did.</summary>
public sealed class SourceTruth
{
    internal SourceTruth(SoundSourceSpec spec, IReadOnlyList<ToneTruth> tones, int count)
    {
        Spec = spec;
        Tones = tones;
        LevelDb = new float[count];
        RepetitionHz = new float[count];
    }

    /// <summary>Id within the scenario.</summary>
    public string Id => Spec.Id;

    /// <summary>The definition the source was created from; its type tells the kind of source.</summary>
    public SoundSourceSpec Spec { get; }

    /// <summary>Tones of the source.</summary>
    public IReadOnlyList<ToneTruth> Tones { get; }

    /// <summary>
    /// Expected total level of the source at the microphone (tones and noise), dBFS, <see cref="Db.Floor"/> while silent.
    /// </summary>
    public float[] LevelDb { get; }

    /// <summary>Rate of pulses or modulation, NaN when there is none.</summary>
    public float[] RepetitionHz { get; }

    /// <summary>Start times of individual ticks, clicks or events, in seconds.</summary>
    public double[] EventTimes { get; internal set; } = [];

    /// <summary>Whether the source was audible at all at a time index.</summary>
    public bool IsActive(int index) => LevelDb[index] > Db.Floor;

    /// <summary>The tone with the given name.</summary>
    public ToneTruth Tone(string name) =>
        Tones.FirstOrDefault(t => t.Name == name) ?? throw new KeyNotFoundException($"{Id} has no tone '{name}'.");
}

/// <summary>
/// The correct answer for a rendered scenario, sampled ten times per second. Levels include the probe position but not
/// the microphone (bandwidth, gain, processing). They are expected values computed from the parameters used for
/// rendering, not measurements of the result.
/// </summary>
public sealed class GroundTruth
{
    /// <summary>Times in seconds at which the series are given; each value describes the 10 ms before that time.</summary>
    public required double[] Time { get; init; }

    /// <summary>All sound sources, in the order of the scenario.</summary>
    public required IReadOnlyList<SourceTruth> Sources { get; init; }

    /// <summary>All real dependencies between sources and sensors that exist in the rendered sensor list.</summary>
    public required IReadOnlyList<TrueLink> Links { get; init; }

    /// <summary>The source with the given id.</summary>
    public SourceTruth Source(string id) =>
        Sources.FirstOrDefault(s => s.Id == id) ?? throw new KeyNotFoundException($"There is no source '{id}'.");

    internal static IReadOnlyList<TrueLink> LinksOf(ScenarioDefinition scenario, IReadOnlyList<SensorDescriptor> sensors)
    {
        var links = new List<TrueLink>();
        foreach (var source in scenario.Sources)
        {
            IEnumerable<TrueLink> all = source switch
            {
                CoilWhineSpec => [new(source.Id, SensorRole.GpuPower, TrueLinkKind.Level), new(source.Id, SensorRole.FrameRate, TrueLinkKind.Repetition)],
                ChargerBuzzSpec => [new(source.Id, SensorRole.AcOnline, TrueLinkKind.Level)],
                HardDiskSpec => [new(source.Id, SensorRole.DiskActivity, TrueLinkKind.Level)],
                FanSpec { TickDb: not null } fan => [new(source.Id, RoleOf(fan.Fan), TrueLinkKind.Repetition),
                    new(source.Id, RoleOf(fan.Fan), TrueLinkKind.Frequency), new(source.Id, RoleOf(fan.Fan), TrueLinkKind.Level)],
                FanSpec fan => [new(source.Id, RoleOf(fan.Fan), TrueLinkKind.Frequency), new(source.Id, RoleOf(fan.Fan), TrueLinkKind.Level)],
                PumpSpec => [new(source.Id, SensorRole.PumpRpm, TrueLinkKind.Frequency)],
                _ => [],
            };
            links.AddRange(all.Where(l => sensors.Any(s => s.Role == l.Role)));
        }

        return links;
    }

    private static SensorRole RoleOf(FanPosition fan) => fan switch
    {
        FanPosition.Cpu => SensorRole.CpuFanRpm,
        FanPosition.Gpu => SensorRole.GpuFanRpm,
        _ => SensorRole.CaseFanRpm,
    };
}
