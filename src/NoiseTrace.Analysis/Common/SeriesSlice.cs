using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Common;

/// <summary>Cuts a time range out of the recorded series. Times stay session seconds; both ends are inclusive.</summary>
internal static class SeriesSlice
{
    public static FeatureSeries Of(FeatureSeries series, double? start, double? end)
    {
        var (from, to) = SeriesMath.IndexRange(series.Time, start, end);
        if (from == 0 && to == series.Count) return series;
        var range = from..to;
        return new FeatureSeries
        {
            Config = series.Config,
            Time = series.Time[range],
            RmsDb = series.RmsDb[range],
            PeakDb = series.PeakDb[range],
            ClipFraction = series.ClipFraction[range],
            NoiseFloorDb = series.NoiseFloorDb[range],
            CentroidHz = series.CentroidHz[range],
            Flatness = series.Flatness[range],
            FluxDb = series.FluxDb[range],
            Kurtosis = series.Kurtosis[range],
            Discontinuity = series.Discontinuity[range],
            BandDb = [.. series.BandDb.Select(b => b[range])],
            Tones = series.Tones[range],
        };
    }

    public static EnvelopeSeries Of(EnvelopeSeries series, double? start, double? end)
    {
        if (series.Count == 0 || !(series.Rate > 0)) return series;
        var from = start is { } s ? Math.Clamp((int)Math.Ceiling((s - series.StartTime) * series.Rate), 0, series.Count) : 0;
        var to = end is { } e ? Math.Clamp((int)Math.Floor((e - series.StartTime) * series.Rate) + 1, from, series.Count) : series.Count;
        return new EnvelopeSeries
        {
            Rate = series.Rate,
            StartTime = series.StartTime + from / series.Rate,
            Broadband = series.Broadband[from..to],
            HighBand = series.HighBand[Math.Min(from, series.HighBand.Length)..Math.Min(to, series.HighBand.Length)],
        };
    }

    public static TelemetrySeries Of(TelemetrySeries series, double? start, double? end)
    {
        var (from, to) = SeriesMath.IndexRange(series.Time, start, end);
        if (from == 0 && to == series.Count) return series;
        return new TelemetrySeries
        {
            Sensors = series.Sensors,
            Time = series.Time[from..to],
            Values = [.. series.Values.Select(v => v[Math.Min(from, v.Length)..Math.Min(to, v.Length)])],
        };
    }
}
