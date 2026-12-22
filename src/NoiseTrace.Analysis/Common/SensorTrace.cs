using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Analysis.Common;

/// <summary>Valid readings of one sensor, at most about one per second (the sensors used here refresh no faster).</summary>
internal sealed class SensorTrace
{
    private const double MinSpacing = 0.8;

    public required SensorDescriptor Descriptor { get; init; }
    public required double[] Time { get; init; }
    public required float[] Values { get; init; }

    /// <summary>Step between neighbouring readings in percent of the typical value (boards often count in steps of 1 to 3 %), at most 4.</summary>
    public double StepPercent => _stepPercent ??= Step();
    private double? _stepPercent;

    private double Step()
    {
        var values = Values.Where(v => v > 0).Distinct().Order().ToArray();
        if (values.Length < 2) return 0;
        var step = double.PositiveInfinity;
        for (var i = 1; i < values.Length; i++) step = Math.Min(step, values[i] - values[i - 1]);
        return Math.Min(4, 100 * step / values[values.Length / 2]);
    }

    /// <summary>Fan and pump speeds.</summary>
    public static List<SensorTrace> Speeds(TelemetrySeries telemetry) => Read(telemetry, d =>
        d.Kind == SensorKind.FanRpm || d.Role is SensorRole.CpuFanRpm or SensorRole.GpuFanRpm or SensorRole.CaseFanRpm or SensorRole.PumpRpm);

    /// <summary>The sensors that satisfy <paramref name="wanted"/> and have at least one valid, non-negative reading.</summary>
    public static List<SensorTrace> Read(TelemetrySeries telemetry, Func<SensorDescriptor, bool> wanted)
    {
        var result = new List<SensorTrace>();
        for (var s = 0; s < Math.Min(telemetry.Sensors.Count, telemetry.Values.Length); s++)
        {
            if (!wanted(telemetry.Sensors[s])) continue;
            var time = new List<double>();
            var values = new List<float>();
            for (var i = 0; i < Math.Min(telemetry.Count, telemetry.Values[s].Length); i++)
            {
                var v = telemetry.Values[s][i];
                if (!float.IsFinite(v) || v < 0 || (time.Count > 0 && telemetry.Time[i] - time[^1] < MinSpacing)) continue;
                time.Add(telemetry.Time[i]);
                values.Add(v);
            }

            if (time.Count > 0) result.Add(new SensorTrace { Descriptor = telemetry.Sensors[s], Time = [.. time], Values = [.. values] });
        }

        return result;
    }
}
