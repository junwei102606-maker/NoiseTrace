using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Blind.Synthesis;

/// <summary>How a real sensor distorts the value it reports.</summary>
internal sealed record SensorBehaviour
{
    public double Quantum { get; init; }
    public double Noise { get; init; }
    public double LagSeconds { get; init; }
    public double AverageSeconds { get; init; }
    /// <summary>Probability that a single reading is missing.</summary>
    public double Missing { get; init; }
    /// <summary>Stretches in which the last value is repeated.</summary>
    public IReadOnlyList<(double Start, double End)> Stuck { get; init; } = [];
    /// <summary>Stretches without any reading.</summary>
    public IReadOnlyList<(double Start, double End)> Absent { get; init; } = [];
}

internal static class Sensors
{
    public static SensorDescriptor Describe(string id, HardwareKind hardware, SensorKind kind, SensorRole role, string name, int index = 0,
        double? window = null) => new()
    {
        Id = id, Hardware = hardware, Kind = kind, Role = role, Name = name, Unit = SensorDescriptor.UnitFor(kind),
        Provider = "Test", HardwareIndex = index, AveragingWindowSeconds = window, Origin = DataOrigin.Simulated,
        HardwareName = hardware switch
        {
            HardwareKind.Cpu => "CPU 1",
            HardwareKind.Gpu => "GPU 1",
            HardwareKind.Storage => $"Drive {index + 1}",
            HardwareKind.Battery => "Battery 1",
            HardwareKind.Cooling => "Cooling 1",
            _ => "Board 1",
        },
    };

    public static TelemetrySeries Sample(Rng rng, double seconds, double poll,
        IReadOnlyList<(SensorDescriptor Descriptor, Curve Truth, SensorBehaviour Behaviour)> sensors)
    {
        if (sensors.Count == 0) return new TelemetrySeries();
        var times = new List<double>();
        var clock = rng.Fork("clock");
        for (var t = clock.U(0.1, 0.9) * poll; t < seconds; t += poll)
        {
            if (clock.Chance(0.004)) continue; // a poll that did not finish in time
            times.Add(t + Math.Abs(clock.N()) * 0.02 * poll);
        }
        var values = new float[sensors.Count][];
        for (var s = 0; s < sensors.Count; s++)
        {
            var (d, truth, b) = sensors[s];
            var r = rng.Fork(d.Id);
            var c = b.AverageSeconds > 0 ? truth.Average(b.AverageSeconds) : truth;
            var row = values[s] = new float[times.Count];
            var last = float.NaN;
            for (var i = 0; i < row.Length; i++)
            {
                var t = times[i];
                var v = c[t - b.LagSeconds];
                if (v != 0 || d.Kind is not (SensorKind.FanRpm or SensorKind.FanPercent)) v += b.Noise * r.N();
                if (b.Quantum > 0) v = Math.Round(v / b.Quantum) * b.Quantum;
                if (d.Kind is SensorKind.Load or SensorKind.FanPercent or SensorKind.Level) v = Math.Clamp(v, 0, 100);
                if (d.Kind is SensorKind.FanRpm or SensorKind.Power or SensorKind.Clock && d.Role != SensorRole.BatteryRate) v = Math.Max(v, 0);
                var f = (float)v;
                if (b.Stuck.Any(x => t >= x.Start && t < x.End) && !float.IsNaN(last)) f = last;
                last = f;
                if (r.Chance(b.Missing) || b.Absent.Any(x => t >= x.Start && t < x.End)) f = float.NaN;
                row[i] = f;
            }
        }
        return new TelemetrySeries { Sensors = [.. sensors.Select(x => x.Descriptor)], Time = [.. times], Values = values };
    }
}
