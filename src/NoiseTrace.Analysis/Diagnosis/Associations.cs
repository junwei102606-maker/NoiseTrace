using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using Stat = NoiseTrace.Statistics;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>Runs the statistics over the chosen sound features and sensors and translates the outcome into Core types.</summary>
internal sealed class Associations
{
    private const int MaxSensors = 9;

    /// <summary>Sensors worth asking about, most informative first. Loads only stand in where the power reading is missing.</summary>
    private static readonly (SensorRole Role, Stat.SensorQuantity Quantity, SensorRole Instead)[] Wanted =
    [
        (SensorRole.GpuPower, Stat.SensorQuantity.Power, SensorRole.GpuLoad),
        (SensorRole.CpuPower, Stat.SensorQuantity.Power, SensorRole.CpuLoad),
        (SensorRole.AcOnline, Stat.SensorQuantity.State, SensorRole.None),
        (SensorRole.GpuFanRpm, Stat.SensorQuantity.FanSpeed, SensorRole.GpuFanPercent),
        (SensorRole.CpuFanRpm, Stat.SensorQuantity.FanSpeed, SensorRole.None),
        (SensorRole.CaseFanRpm, Stat.SensorQuantity.FanSpeed, SensorRole.None),
        (SensorRole.PumpRpm, Stat.SensorQuantity.FanSpeed, SensorRole.None),
        (SensorRole.DiskActivity, Stat.SensorQuantity.Load, SensorRole.None),
        (SensorRole.FrameRate, Stat.SensorQuantity.Other, SensorRole.None),
        (SensorRole.PlaybackLevel, Stat.SensorQuantity.Other, SensorRole.None),
    ];

    private const int MaxDisks = 2;

    private readonly Dictionary<string, SensorDescriptor> _sensors;
    private readonly FeatureSeries? _frames;
    private readonly double _interval;
    private readonly Dictionary<(string, string), Response> _responses = [];
    private readonly TelemetrySeries _telemetry;
    private readonly ulong _seed;

    private Associations(Stat.FamilyResult? family, IReadOnlyList<SoundFeature> features, IReadOnlyList<SensorDescriptor> sensors, SessionData session, ulong seed)
    {
        Family = family;
        Features = features;
        _sensors = sensors.ToDictionary(s => s.Id);
        _frames = session.Features;
        _telemetry = session.Telemetry;
        _seed = seed;
        var t = session.Telemetry.Time;
        _interval = t.Length < 2 ? double.NaN : (t[^1] - t[0]) / (t.Length - 1);
        var disks = session.Telemetry.Sensors.Where(s => s.Role == SensorRole.DiskActivity).ToList();
        SpinningDisk = disks.Any(d => d.IsSpinningDisk == true) ? true : disks.Count > 0 && disks.All(d => d.IsSpinningDisk == false) ? false : null;
        SpindleHz = [.. disks.Where(d => d is { IsSpinningDisk: true, SpindleRpm: > 0 }).Select(d => d.SpindleRpm!.Value / 60).Distinct()];
    }

    /// <summary>Whether the PC has a disk with platters: false when all its disks are solid-state drives, null when Windows does not know.</summary>
    public bool? SpinningDisk { get; }
    /// <summary>Turns per second of the disks that say how fast they turn.</summary>
    public IReadOnlyList<double> SpindleHz { get; }

    /// <summary>Whether the sound answers a jump of the reading at once or only after a while.</summary>
    public Response ResponseTo(string featureId, string sensorId)
    {
        if (_responses.TryGetValue((featureId, sensorId), out var known)) return known;
        var feature = Features.FirstOrDefault(f => f.Id == featureId);
        var pair = PairsOf(featureId).FirstOrDefault(p => p.SensorId == sensorId);
        return _responses[(featureId, sensorId)] = feature is null || pair is null ? Response.Unknown
            : ResponseTiming.Of(feature, Family!.Grid, pair.Events, _interval + (Sensor(sensorId).AveragingWindowSeconds ?? 0));
    }

    /// <summary>Whether the graphics card (first) or the processor (second) alone is enough for this sound to be there.</summary>
    public Alone AloneFor(string featureId)
    {
        var gpu = Chosen(SensorRole.GpuPower, SensorRole.GpuLoad);
        var cpu = Chosen(SensorRole.CpuPower, SensorRole.CpuLoad);
        if (gpu < 0 || cpu < 0 || Features.FirstOrDefault(f => f.Id == featureId) is not { } sound) return Alone.Unknown;
        var alone = SoloTest.Of(sound, _telemetry.Time, _telemetry.Values[gpu], _telemetry.Values[cpu]);
        // What comes later than the load is a fan that joined in.
        return alone == Alone.Either && (ResponseTo(featureId, _telemetry.Sensors[gpu].Id) == Response.Delayed || ResponseTo(featureId, _telemetry.Sensors[cpu].Id) == Response.Delayed) ? Alone.Unknown : alone;

        int Chosen(params SensorRole[] roles) => _telemetry.Sensors.ToList().FindIndex(s => roles.Contains(s.Role) && _sensors.ContainsKey(s.Id));
    }

    /// <summary>
    /// How a sound goes with the power of graphics card and processor together, which is what the power supply delivers. Neither
    /// reading alone shows such a connection when the two parts take turns. Null without both power readings.
    /// </summary>
    public Stat.PairResult? WithTotalPower(string featureId) => (_total ??= RunTotal())?.Pairs.FirstOrDefault(p => p.FeatureId == featureId);

    private Stat.FamilyResult? _total;
    private Stat.FamilyResult? RunTotal()
    {
        var sensors = _telemetry.Sensors.ToList();
        int gpu = sensors.FindIndex(s => s.Role == SensorRole.GpuPower && _sensors.ContainsKey(s.Id)), cpu = sensors.FindIndex(s => s.Role == SensorRole.CpuPower && _sensors.ContainsKey(s.Id));
        if (gpu < 0 || cpu < 0 || Features.Count == 0) return null;
        double[] sum = [.. _telemetry.Values[gpu].Zip(_telemetry.Values[cpu], (a, b) => (double)a + b)];
        return Stat.FamilyAnalysis.Run([.. Features.Select(f => f.ToSeries())],
            [new Stat.SensorSeries("total-power", _telemetry.Time, sum, Stat.SensorQuantity.Power) { AveragingSeconds = Math.Max(sensors[gpu].AveragingWindowSeconds ?? 0, sensors[cpu].AveragingWindowSeconds ?? 0) }],
            new Stat.FamilyOptions { Start = Family!.Grid.Start, End = Family.Grid.End, Seed = _seed });
    }

    /// <summary>
    /// How often it clicks per minute while a disk works and while all of them rest. Moments within two seconds of a change are left out, because readings
    /// arrive late. NaN for a state that lasted less than ten seconds, and without a disk.
    /// </summary>
    public (double Busy, double Resting) ClicksPerMinute(IReadOnlyList<double> times)
    {
        var t = _telemetry.Time;
        var disks = _sensors.Values.Where(s => s.Role == SensorRole.DiskActivity).Select(s => _telemetry.Values[_telemetry.IndexOf(s.Id)]).Select(v =>
        {
            var known = Array.FindAll(v, float.IsFinite);
            Array.Sort(known);
            return (Values: v, Middle: known.Length < 10 ? float.NaN : (known[(int)(0.1 * (known.Length - 1))] + known[(int)(0.9 * (known.Length - 1))]) / 2);
        }).Where(d => float.IsFinite(d.Middle)).ToArray();
        if (disks.Length == 0) return (double.NaN, double.NaN);
        bool Works(int i) => Array.Exists(disks, d => d.Values[i] > d.Middle);
        bool? Settled(double time)
        {
            var at = Array.BinarySearch(t, time);
            if (at < 0) at = Math.Clamp(~at, 0, t.Length - 1);
            var state = Works(at);
            for (var i = at; i >= 0 && t[i] >= time - 2; i--) if (Works(i) != state) return null;
            for (var i = at; i < t.Length && t[i] <= time + 2; i++) if (Works(i) != state) return null;
            return state;
        }
        double busy = 0, resting = 0;
        for (var time = t[0]; time < t[^1]; time += 0.5) if (Settled(time) is { } state) { if (state) busy += 0.5; else resting += 0.5; }
        int inBusy = 0, inResting = 0;
        foreach (var time in times) if (Settled(time) is { } state) { if (state) inBusy++; else inResting++; }
        return (busy < 10 ? double.NaN : 60 * inBusy / busy, resting < 10 ? double.NaN : 60 * inResting / resting);
    }
    /// <summary>Where in the spectrum the noise gets louder with this reading, Hz; NaN when unclear.</summary>
    public double RiseHz(string featureId, string sensorId) =>
        _frames is null || PairsOf(featureId).FirstOrDefault(p => p.SensorId == sensorId) is not { } pair ? double.NaN : ResponseTiming.RiseHz(_frames, Family!.Grid, pair.Events);

    public Stat.FamilyResult? Family { get; }
    public IReadOnlyList<SoundFeature> Features { get; }
    /// <summary>
    /// Any sensor of the recording. Only one of every kind is compared with the sound, but the ticking of a second case fan is found without that.
    /// </summary>
    public SensorDescriptor Sensor(string id) => _sensors.TryGetValue(id, out var compared) ? compared : _telemetry.Sensors.First(s => s.Id == id);
    /// <summary>Whether any reading with one of these roles was available.</summary>
    public bool Has(params SensorRole[] roles) => _sensors.Values.Any(s => roles.Contains(s.Role));

    public static Associations Run(SessionData session, IReadOnlyList<SoundFeature> features, double start, double end, ulong seed)
    {
        var t = session.Telemetry;
        var chosen = new List<(SensorDescriptor Sensor, int Index, Stat.SensorQuantity Quantity)>();
        var hasBattery = t.IndicesWithRole(SensorRole.BatteryLevel).Any();
        foreach (var (role, quantity, instead) in Wanted)
        {
            if (chosen.Count == MaxSensors) break;
            // "On mains power" is a constant on desktop PCs.
            if (role == SensorRole.AcOnline && !hasBattery) continue;
            if (role == SensorRole.DiskActivity)
            {
                // Solid-state drives are silent. Of the others those that surely turn come first, then the busiest.
                chosen.AddRange(t.IndicesWithRole(role).Where(i => t.Sensors[i].IsSpinningDisk != false && Array.Exists(t.Values[i], float.IsFinite))
                    .OrderByDescending(i => t.Sensors[i].IsSpinningDisk == true).ThenByDescending(i => Range(t.Values[i])).Take(MaxDisks).Select(i => (t.Sensors[i], i, quantity)));
                continue;
            }
            var index = Busiest(role);
            var used = quantity;
            if (index < 0 && instead != SensorRole.None)
            {
                index = Busiest(instead);
                used = instead == SensorRole.GpuFanPercent ? Stat.SensorQuantity.FanDuty : Stat.SensorQuantity.Load;
            }
            if (index >= 0) chosen.Add((t.Sensors[index], index, used));
        }
        if (features.Count == 0 || chosen.Count == 0) return new Associations(null, features, [.. chosen.Select(c => c.Sensor)], session, seed);

        var family = Stat.FamilyAnalysis.Run(
            [.. features.Select(f => f.ToSeries())],
            [.. chosen.Select(c => new Stat.SensorSeries(c.Sensor.Id, t.Time, Array.ConvertAll(t.Values[c.Index], v => (double)v), c.Quantity) { AveragingSeconds = c.Sensor.AveragingWindowSeconds ?? 0 })],
            new Stat.FamilyOptions { Start = start, End = end, Seed = seed });
        return new Associations(family, features, [.. chosen.Select(c => c.Sensor)], session, seed);

        static float Range(float[] values)
        {
            var sorted = Array.FindAll(values, float.IsFinite);
            Array.Sort(sorted);
            return sorted[(int)(0.95 * (sorted.Length - 1))] - sorted[(int)(0.05 * (sorted.Length - 1))];
        }

        // Many PCs have two graphics units and several case fans, and the first one in the list may do nothing at all. Chosen by the readings alone, never by
        // how well they fit the sound; the first one when none stands out.
        int Busiest(SensorRole role) => t.IndicesWithRole(role).Where(i => Array.Exists(t.Values[i], float.IsFinite)).OrderByDescending(i => Range(t.Values[i])).FirstOrDefault(-1);
    }

    public IEnumerable<Stat.PairResult> PairsOf(string featureId) => Family?.Pairs.Where(p => p.FeatureId == featureId) ?? [];
    public IEnumerable<Stat.SensorGroup> GroupsOf(string featureId) => Family?.Groups.Where(g => g.FeatureId == featureId) ?? [];

    /// <summary>All tested pairs for the report table.</summary>
    public IReadOnlyList<AssociationResult> ToResults()
    {
        if (Family is null) return [];
        var labels = Features.ToDictionary(f => f.Id, f => f.Label);
        return
        [
            .. Family.Pairs.Select(p =>
            {
                var sensor = _sensors[p.SensorId];
                var c = p.Correlation;
                var e = p.Events;
                return new AssociationResult
                {
                    FeatureId = p.FeatureId, FeatureLabel = labels[p.FeatureId],
                    SensorId = p.SensorId, SensorName = sensor.Name, SensorUnit = sensor.Unit, Role = sensor.Role,
                    Strength = (AssociationStrength)(int)p.Level,
                    Reason = p.Reason switch
                    {
                        Stat.EvidenceReason.SensorUnavailable => NotAssessableReason.SensorUnavailable,
                        Stat.EvidenceReason.TooFewSamples => NotAssessableReason.TooFewSamples,
                        Stat.EvidenceReason.TooMuchMissingData => NotAssessableReason.TooMuchMissingData,
                        Stat.EvidenceReason.SensorDidNotVary => NotAssessableReason.SensorDidNotVary,
                        Stat.EvidenceReason.FeatureDidNotVary => NotAssessableReason.FeatureDidNotVary,
                        _ => NotAssessableReason.None,
                    },
                    SampleCount = p.SampleCount, SensorRange = p.SensorRange, FeatureRange = p.FeatureRange,
                    EffectiveSampleCount = c?.EffectiveSampleCount ?? double.NaN,
                    Pearson = c?.RawPearson ?? double.NaN, Spearman = c?.Spearman ?? double.NaN,
                    LagSeconds = c is { LagResolved: true } ? c.Lag : 0, LagSpearman = c?.PeakSpearman ?? double.NaN,
                    PValue = c?.EffectiveSamplePValue ?? double.NaN, // The p-value that belongs to the test the grade rests on.
                    AdjustedPValue = p.Basis switch { Stat.EvidenceBasis.Events => p.EventFamilyP, Stat.EvidenceBasis.GuidedTest => p.GuidedFamilyP, _ => p.CorrelationFdrP },
                    Significant = p.Level >= Stat.EvidenceLevel.Moderate,
                    Slope = c?.Slope ?? double.NaN, SpearmanLow = c?.IntervalLow ?? double.NaN, SpearmanHigh = c?.IntervalHigh ?? double.NaN,
                    PartialSpearman = p.PartialSpearman,
                    GroupSensorIds = p.GroupSensorIds, ConfoundedWithSensorId = p.ExplainedBySensorId ?? p.GroupSensorIds.FirstOrDefault(),
                    SlowDriftOnly = p.Reason == Stat.EvidenceReason.SlowDriftOnly,
                    Transitions = e?.Count ?? 0, ConsistentTransitions = e?.Consistent ?? 0,
                    EventDelta = e?.NetDelta ?? double.NaN, EventDeltaLow = e?.IntervalLow ?? double.NaN, EventDeltaHigh = e?.IntervalHigh ?? double.NaN,
                    EventPValue = p.EventFamilyP, EventThreshold = p.EventThreshold,
                };
            }),
        ];
    }
}
