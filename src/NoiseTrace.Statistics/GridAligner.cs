namespace NoiseTrace.Statistics;

/// <summary>Evenly spaced cells on the session clock. Cell i covers [Start + i * CellSeconds, Start + (i + 1) * CellSeconds).</summary>
/// <param name="Start">Time of the beginning of the first cell, in seconds.</param>
/// <param name="Count">Number of cells.</param>
/// <param name="CellSeconds">Cell length; 1 s matches how often hardware sensors are polled.</param>
public readonly record struct TimeGrid(double Start, int Count, double CellSeconds = 1)
{
    public double End => Start + Count * CellSeconds;
    public double CentreOf(int cell) => Start + (cell + 0.5) * CellSeconds;

    /// <summary>Cell containing a time; may lie outside 0..Count-1.</summary>
    public int CellOf(double time) => (int)Math.Floor((time - Start) / CellSeconds);

    /// <summary>The whole cells between two times.</summary>
    public static TimeGrid Covering(double start, double end, double cellSeconds = 1) =>
        new(start, Math.Max(0, (int)Math.Floor((end - start) / cellSeconds + 1e-9)), cellSeconds);
}

/// <summary>How sensor readings are brought onto the grid.</summary>
public enum SensorInterpolation
{
    /// <summary>The last reading stays valid until the next one: states and settings. Never invents values in between.</summary>
    Hold,
    /// <summary>Straight line between neighbouring readings: power, temperature, fan speed.</summary>
    Linear,
}

/// <summary>A series on a <see cref="TimeGrid"/>. Cells without data hold NaN; nothing is ever filled in for them.</summary>
public sealed record GridSeries(double[] Values)
{
    public int ValidCount { get; } = Values.Count(v => !double.IsNaN(v));

    /// <summary>Share of the cells that hold data, 0..1.</summary>
    public double Coverage => Values.Length == 0 ? 0 : ValidCount / (double)Values.Length;
}

/// <summary>
/// Brings sound features (about 12 frames per second) and telemetry (0.2 to 4 readings per second, with jitter and gaps)
/// onto one grid. Times must come from the same monotonic clock and be in ascending order.
/// </summary>
public static class GridAligner
{
    private const double MinLinearGapSeconds = 3;
    private const double MinHoldSeconds = 5;

    /// <summary>
    /// Median of the feature frames in each cell. The median keeps clicks and speech from dominating a cell. A cell with
    /// fewer valid frames than half the usual number is missing; frames without a value (tone not detected) are NaN.
    /// </summary>
    public static GridSeries AlignFeature(ReadOnlySpan<double> times, ReadOnlySpan<double> values, TimeGrid grid)
    {
        CheckInput(times, values);
        var result = NewMissing(grid.Count);
        var frames = new List<double>[grid.Count];
        var total = new int[grid.Count];
        for (var i = 0; i < times.Length; i++)
        {
            var cell = grid.CellOf(times[i]);
            if (cell < 0 || cell >= grid.Count) continue;
            total[cell]++;
            if (double.IsFinite(values[i])) (frames[cell] ??= []).Add(values[i]);
        }
        var occupied = total.Where(t => t > 0).Select(t => (double)t).ToArray();
        var usual = occupied.Length == 0 ? 0 : Robust.Median(occupied);
        for (var cell = 0; cell < grid.Count; cell++)
        {
            if (frames[cell] is { } f && f.Count >= 0.5 * usual)
                result[cell] = Robust.Median(f.ToArray());
        }
        return new GridSeries(result);
    }

    /// <summary>
    /// Sensor readings per cell. Sensors polled faster than the grid are averaged within the cell (held: last value at the
    /// cell centre); slower ones are interpolated at the cell centre as <paramref name="interpolation"/> says. Gaps longer
    /// than 3 s (held: 5 s) stay missing; for sensors that are polled more slowly than that, 1.5 polling intervals.
    /// </summary>
    /// <param name="averagingSeconds">
    /// Length of the window the sensor averages over before it reports (0 when instantaneous). The reading then describes
    /// the middle of that window, so it is moved back by half of it.
    /// </param>
    /// <param name="latencySeconds">Additional known reporting delay, also removed.</param>
    public static GridSeries AlignSensor(ReadOnlySpan<double> times, ReadOnlySpan<double> values, TimeGrid grid,
        SensorInterpolation interpolation, double averagingSeconds = 0, double latencySeconds = 0)
    {
        CheckInput(times, values);
        if (!(averagingSeconds >= 0)) throw new ArgumentOutOfRangeException(nameof(averagingSeconds));
        if (!(latencySeconds >= 0)) throw new ArgumentOutOfRangeException(nameof(latencySeconds));
        var shift = averagingSeconds / 2 + latencySeconds;
        var t = new List<double>(times.Length);
        var v = new List<double>(times.Length);
        for (var i = 0; i < times.Length; i++)
        {
            if (!double.IsFinite(values[i])) continue; // a missing reading, not a value
            t.Add(times[i] - shift);
            v.Add(values[i]);
        }
        var result = NewMissing(grid.Count);
        if (t.Count == 0) return new GridSeries(result);

        var period = UsualInterval(t);
        var maxGap = Math.Max(interpolation == SensorInterpolation.Hold ? MinHoldSeconds : MinLinearGapSeconds, 1.5 * period);
        var average = interpolation == SensorInterpolation.Linear && period <= 0.67 * grid.CellSeconds;
        var next = 0; // first reading later than the current position
        for (var cell = 0; cell < grid.Count; cell++)
        {
            var centre = grid.CentreOf(cell);
            if (average)
            {
                var from = centre - grid.CellSeconds / 2;
                while (next < t.Count && t[next] < from) next++;
                double sum = 0;
                var count = 0;
                for (var i = next; i < t.Count && t[i] < from + grid.CellSeconds; i++, count++) sum += v[i];
                if (count > 0)
                {
                    result[cell] = sum / count;
                    continue;
                }
            }
            while (next < t.Count && t[next] <= centre) next++;
            var before = next - 1;
            if (before < 0)
            {
                // Ahead of the first reading: only if it is in this very cell.
                if (t[0] - centre < grid.CellSeconds / 2 && interpolation == SensorInterpolation.Linear) result[cell] = v[0];
            }
            else if (interpolation == SensorInterpolation.Hold)
            {
                if (centre - t[before] <= maxGap) result[cell] = v[before];
            }
            else if (next < t.Count)
            {
                var gap = t[next] - t[before];
                if (gap <= maxGap) result[cell] = v[before] + (v[next] - v[before]) * (centre - t[before]) / gap;
                else if (centre - t[before] <= grid.CellSeconds / 2) result[cell] = v[before];
                else if (t[next] - centre < grid.CellSeconds / 2) result[cell] = v[next];
            }
            else if (centre - t[before] <= grid.CellSeconds / 2)
            {
                result[cell] = v[before];
            }
            if (average) next = Math.Max(0, before); // the next cell looks for its first reading again
        }
        return new GridSeries(result);
    }

    private static double UsualInterval(List<double> times)
    {
        if (times.Count < 2) return 1;
        var steps = new double[times.Count - 1];
        for (var i = 0; i < steps.Length; i++) steps[i] = times[i + 1] - times[i];
        return Robust.Median(steps);
    }

    private static double[] NewMissing(int count)
    {
        var values = new double[count];
        Array.Fill(values, double.NaN);
        return values;
    }

    private static void CheckInput(ReadOnlySpan<double> times, ReadOnlySpan<double> values)
    {
        if (times.Length != values.Length) throw new ArgumentException("Times and values must have the same length.", nameof(values));
        for (var i = 0; i < times.Length; i++)
            if (!double.IsFinite(times[i]) || (i > 0 && times[i] < times[i - 1]))
                throw new ArgumentException("Times must be finite and in ascending order.", nameof(times));
    }
}
