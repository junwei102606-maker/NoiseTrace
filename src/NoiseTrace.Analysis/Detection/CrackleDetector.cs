using NoiseTrace.Analysis.Common;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Detection;

/// <summary>Clicking so dense that single events cannot be counted: the seeks of a hard disk, a rattle, crackling electronics.</summary>
/// <param name="PerSecond">Short peaks per second.</param>
/// <param name="Irregularity">
/// Scatter of the intervals between peaks divided by their mean. Buzz and the blades of a fan give a steady row (well below 0.5),
/// independent clicks about 1.
/// </param>
/// <param name="Share">Share of the seconds that contain at least two peaks.</param>
/// <param name="HeightDb">How far the highest peaks of a typical second rise above its middle, dB. Steady noise gives 2 to 3.</param>
public readonly record struct Crackle(double PerSecond, double Irregularity, double Share, double HeightDb);

/// <summary>Finds short peaks of the high band above its running median and looks at their rhythm.</summary>
public static class CrackleDetector
{
    public const double PeakDb = 6;

    public static Crackle Detect(EnvelopeSeries envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var level = EnvelopeLevel.Compute(envelope.HighBand, (int)(1.5 * envelope.Rate));
        var relative = level.RelativeDb;
        var peaks = new List<int>();
        for (var i = 1; i + 1 < relative.Length; i++)
        {
            if (!(relative[i] >= PeakDb) || relative[i] < relative[i - 1] || relative[i] <= relative[i + 1]) continue;
            // A peak needs a dip before it; the ripple on top of a long sound is none.
            if (peaks.Count > 0)
            {
                var dip = float.PositiveInfinity;
                for (var k = peaks[^1] + 1; k < i; k++) dip = Math.Min(dip, relative[k]);
                if (!(dip <= Math.Min(relative[i], relative[peaks[^1]]) - 3))
                {
                    if (relative[i] > relative[peaks[^1]]) peaks[^1] = i;
                    continue;
                }
            }
            peaks.Add(i);
        }
        var seconds = relative.Length / envelope.Rate;
        if (seconds < 1 || peaks.Count < 3) return new Crackle(seconds < 1 ? 0 : peaks.Count / seconds, double.NaN, 0, double.NaN);
        var second = (int)envelope.Rate;
        var heights = new List<double>();
        for (var i = 0; i + second <= relative.Length; i += second)
        {
            var one = relative[i..(i + second)].Where(float.IsFinite).Order().ToArray();
            if (one.Length > second / 2) heights.Add(one[(int)(0.98 * (one.Length - 1))] - one[one.Length / 2]);
        }
        // Pauses belong to the work of the machine, not to its rhythm.
        var intervals = peaks.Zip(peaks.Skip(1), (a, b) => (b - a) / envelope.Rate).Where(d => d < 1).ToArray();
        var mean = intervals.Length < 3 ? double.NaN : intervals.Average();
        var scatter = Math.Sqrt(intervals.Select(d => (d - mean) * (d - mean)).DefaultIfEmpty(0).Average());
        return new Crackle(peaks.Count / seconds, scatter / mean, peaks.GroupBy(p => (int)(p / envelope.Rate)).Count(g => g.Count() >= 2) / Math.Max(1, Math.Floor(seconds)), RobustStats.Median([.. heights]));
    }
}