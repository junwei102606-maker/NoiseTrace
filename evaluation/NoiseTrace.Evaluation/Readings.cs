using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Evaluation;

/// <summary>Worse readings for the same sound, to see what the diagnosis is worth on a less convenient PC.</summary>
internal static class Readings
{
    public static SessionData Worsen(SessionData s, string how) => new()
    {
        Manifest = s.Manifest, Features = s.Features, Spectrogram = s.Spectrogram, Envelope = s.Envelope, Segments = s.Segments, Telemetry = Worsen(s.Telemetry, how),
    };

    private static TelemetrySeries Worsen(TelemetrySeries t, string how)
    {
        if (t.Count == 0) return t;
        switch (how)
        {
            case "slow":
                var kept = new List<int>();
                for (var i = 0; i < t.Time.Length; i++) if (kept.Count == 0 || t.Time[i] >= t.Time[kept[^1]] + 3.9) kept.Add(i);
                return new TelemetrySeries { Sensors = t.Sensors, Time = [.. kept.Select(i => t.Time[i])], Values = [.. t.Values.Select(v => kept.Select(i => v[i]).ToArray())] };
            case "late":
                var from = Array.FindIndex(t.Time, x => x >= t.Time[0] + 3);
                return new TelemetrySeries { Sensors = t.Sensors, Time = t.Time[from..], Values = [.. t.Values.Select(v => v[..^from])] };
            case "noisy":
                return new TelemetrySeries
                {
                    Sensors = t.Sensors, Time = t.Time,
                    Values = [.. t.Values.Select((v, s) =>
                    {
                        // On/off states have no noise.
                        if (t.Sensors[s].Role is SensorRole.AcOnline) return v;
                        var random = new Random(s + 1);
                        var good = v.Where(float.IsFinite).Order().ToArray();
                        var range = good.Length == 0 ? 0 : good[(int)(0.95 * (good.Length - 1))] - good[(int)(0.05 * (good.Length - 1))];
                        return Array.ConvertAll(v, x => x + (float)(0.08 * range * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble())));
                    })],
                };
            case "few":
                var rows = Enumerable.Range(0, t.Sensors.Count).Where(i => t.Sensors[i].Kind is not (SensorKind.FanRpm or SensorKind.FanPercent)).ToArray();
                return new TelemetrySeries { Sensors = [.. rows.Select(i => t.Sensors[i])], Time = t.Time, Values = [.. rows.Select(i => t.Values[i])] };
            case "twins":
                // A second graphics card, fan or disk that does nothing and comes first in the list. What makes the noise is then not the one that is looked at first.
                var all = Enumerable.Range(0, t.Sensors.Count).SelectMany(i => new[]
                {
                    (Sensor: t.Sensors[i] with { Id = "twin/" + t.Sensors[i].Id }, Values: Array.ConvertAll(t.Values[i], v => float.IsFinite(v) ? t.Values[i].Where(float.IsFinite).DefaultIfEmpty(float.NaN).Min() : v)),
                    (Sensor: t.Sensors[i], Values: t.Values[i]),
                }).ToList();
                return new TelemetrySeries { Sensors = [.. all.Select(a => a.Sensor)], Time = t.Time, Values = [.. all.Select(a => a.Values)] };
            default: throw new ArgumentException($"Unknown change of the readings: {how}");
        }
    }
}