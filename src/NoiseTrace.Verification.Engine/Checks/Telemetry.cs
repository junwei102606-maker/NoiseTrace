using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Verification.Engine;

/// <summary>One poll of all sensors and when it reached NoiseTrace.</summary>
internal readonly record struct Reading(double Time, double Arrived, float[] Values);

/// <summary>Collects the readings of a stretch of time. Starts the monitor when it is not running, and stops it again in that case only.</summary>
internal sealed class TelemetryWatch : IAsyncDisposable
{
    private readonly IHardwareMonitor _hardware;
    private readonly IClock _clock;
    private readonly Lock _gate = new();
    private readonly List<Reading> _readings = [];
    private bool _started;
    private bool _disposed;

    private TelemetryWatch(IHardwareMonitor hardware, IClock clock)
    {
        _hardware = hardware;
        _clock = clock;
    }

    public static async Task<TelemetryWatch> StartAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var watch = new TelemetryWatch(context.Host.Hardware, context.Host.Clock);
        context.Set("telemetry.watch", watch); // closed by the runner when this check does not get to it
        await watch._hardware.InitializeAsync(cancellationToken).ConfigureAwait(false);
        watch._hardware.SampleAvailable += watch.OnSample;
        if (!watch._hardware.IsRunning)
        {
            watch._started = true;
            await watch._hardware.StartAsync(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
        }
        return watch;
    }

    public IReadOnlyList<SensorDescriptor> Sensors => _hardware.Sensors;

    public Reading[] Readings { get { lock (_gate) return [.. _readings]; } }

    public int Count { get { lock (_gate) return _readings.Count; } }

    private void OnSample(TelemetrySample sample)
    {
        var arrived = _clock.Now;
        lock (_gate) _readings.Add(new Reading(sample.Time, arrived, sample.Values));
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _hardware.SampleAvailable -= OnSample;
        if (_started) await _hardware.StopAsync().ConfigureAwait(false);
    }
}

internal static class Readings
{
    /// <summary>The readings of the first sensor with a role: time and value, without the missing ones.</summary>
    public static IReadOnlyList<(double Time, double Value)> Of(IReadOnlyList<SensorDescriptor> sensors, IReadOnlyList<Reading> readings, SensorRole role)
    {
        for (var i = 0; i < sensors.Count; i++)
        {
            if (sensors[i].Role != role) continue;
            var index = i;
            var values = readings.Where(r => index < r.Values.Length && float.IsFinite(r.Values[index])).Select(r => (r.Time, (double)r.Values[index])).ToList();
            if (values.Count > 0) return values;
        }
        return [];
    }

    public static double[] Between(this IReadOnlyList<(double Time, double Value)> values, double start, double end) =>
        [.. values.Where(v => v.Time >= start && v.Time <= end).Select(v => v.Value)];

    /// <summary>Sensors that had a value, lost it and had one again: a source that failed and came back.</summary>
    public static int Recovered(IReadOnlyList<SensorDescriptor> sensors, IReadOnlyList<Reading> readings)
    {
        var count = 0;
        for (var i = 0; i < sensors.Count; i++)
        {
            var state = 0; // 1 = had a value, 2 = lost it, 3 = has one again
            foreach (var r in readings)
            {
                var there = i < r.Values.Length && float.IsFinite(r.Values[i]);
                state = (state, there) switch { (0, true) => 1, (1, false) => 2, (2, true) => 3, _ => state };
            }
            if (state == 3) count++;
        }
        return count;
    }
}

/// <summary>
/// Finds out how late a reading follows the load behind it. Known stretches of work are compared with the readings: a reading describes the time
/// since the one before, so the expected value is the share of work in that time, moved by the delay that is looked for.
/// </summary>
internal static class DelayEstimator
{
    private const double Step = 0.1;
    private const double MaxDelay = 3;
    /// <summary>
    /// Smallest correlation that counts. Background programs move the load of a PC as well; with fifteen readings a value of 0.7 comes from
    /// chance alone in less than one of a hundred cases.
    /// </summary>
    private const double MinCorrelation = 0.7;

    /// <param name="Seconds">How much later than the work the reading rose.</param>
    /// <param name="Uncertainty">Half the distance of two readings: nothing in between can be told apart.</param>
    /// <param name="Rise">How much the reading rose with the work.</param>
    internal sealed record Result(double Seconds, double Uncertainty, double Rise, double Correlation);

    /// <summary>Null when the work cannot be seen in the reading. On a processor with many cores, one busy core is easily lost.</summary>
    public static Result? Estimate(IReadOnlyList<(double Time, double Value)> readings, IReadOnlyList<(double Start, double End)> work)
    {
        if (work.Count == 0) return null;
        var used = readings.Where(r => r.Time >= work[0].Start - 10 && r.Time <= work[^1].End + 10).ToArray();
        if (used.Length < 8) return null;
        var interval = Numbers.Median(used.Zip(used.Skip(1), (a, b) => b.Time - a.Time));
        if (!(interval > 0)) return null;
        Result? best = null;
        for (var delay = 0.0; delay <= MaxDelay + 1e-9; delay += Step)
        {
            var expected = used.Select(r => Share(work, r.Time - delay - interval, r.Time - delay)).ToArray();
            var (slope, correlation) = Fit(expected, used);
            if (slope > 0 && correlation >= MinCorrelation && (best is null || correlation > best.Correlation)) best = new Result(delay, interval / 2, slope, correlation);
        }
        return best;
    }

    private static double Share(IReadOnlyList<(double Start, double End)> work, double from, double to) =>
        work.Sum(w => Math.Max(0, Math.Min(w.End, to) - Math.Max(w.Start, from))) / (to - from);

    private static (double Slope, double Correlation) Fit(double[] x, (double Time, double Value)[] y)
    {
        var mx = x.Average();
        var my = y.Average(v => v.Value);
        double sxx = 0, sxy = 0, syy = 0;
        for (var i = 0; i < x.Length; i++)
        {
            sxx += (x[i] - mx) * (x[i] - mx);
            sxy += (x[i] - mx) * (y[i].Value - my);
            syy += (y[i].Value - my) * (y[i].Value - my);
        }
        return sxx > 1e-9 && syy > 1e-9 ? (sxy / sxx, sxy / Math.Sqrt(sxx * syy)) : (0, 0);
    }
}
