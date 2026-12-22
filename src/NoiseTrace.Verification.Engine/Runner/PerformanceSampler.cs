using System.Diagnostics;
using NoiseTrace.Engine;

namespace NoiseTrace.Verification.Engine;

/// <summary>What the process has used so far.</summary>
internal readonly record struct ProcessUsage(double WallSeconds, double CpuSeconds, double MemoryMegabytes, int Handles)
{
    public static ProcessUsage Read()
    {
        using var process = Process.GetCurrentProcess();
        return new(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, process.TotalProcessorTime.TotalSeconds, process.PrivateMemorySize64 / 1048576.0, process.HandleCount);
    }

    /// <summary>Processor time between two readings in percent of one core.</summary>
    public double CpuPercentSince(ProcessUsage earlier) =>
        WallSeconds > earlier.WallSeconds ? 100 * (CpuSeconds - earlier.CpuSeconds) / (WallSeconds - earlier.WallSeconds) : 0;
}

/// <summary>
/// Collects the use of processor and memory over a run. Keeps at most a few hundred points: when there are more, every second one is
/// dropped and the distance doubles, so that a long run is described as evenly as a short one.
/// </summary>
internal sealed class PerformanceSampler(double interval, int limit)
{
    private readonly Lock _gate = new();
    private readonly List<PerformancePoint> _points = [];
    private double _interval = interval;
    private double _next;
    private ProcessUsage _last = ProcessUsage.Read();
    private AudioMonitor? _monitor;
    private long _dropped, _glitches;       // of the microphones that have been closed again
    private long _seenDropped, _seenGlitches; // of the one that is open

    public PerformancePoint? Latest { get { lock (_gate) return _points.Count > 0 ? _points[^1] : null; } }

    public PerformancePoint[] Points { get { lock (_gate) return [.. _points]; } }

    /// <summary>Looks at the open microphone, and takes a point when it is time for one.</summary>
    /// <param name="time">Seconds since the start of the run.</param>
    /// <param name="monitor">The microphone in use, or null.</param>
    /// <param name="now">Take a point in any case.</param>
    public void Tick(double time, AudioMonitor? monitor, bool now = false)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(monitor, _monitor))
            {
                (_dropped, _glitches) = (_dropped + _seenDropped, _glitches + _seenGlitches);
                (_seenDropped, _seenGlitches, _monitor) = (0, 0, monitor);
            }
            if (monitor is not null)
            {
                // Both counters go back to zero when the microphone is closed.
                _seenDropped = Math.Max(_seenDropped, monitor.DroppedBlocks);
                _seenGlitches = Math.Max(_seenGlitches, monitor.Status.Glitches);
            }
            if (!now && time < _next) return;
            _next = time + _interval;
            var usage = ProcessUsage.Read();
            _points.Add(new PerformancePoint(Math.Round(time, 2), Math.Round(usage.CpuPercentSince(_last), 1), Math.Round(usage.MemoryMegabytes, 1), _dropped + _seenDropped, _glitches + _seenGlitches));
            _last = usage;
            if (_points.Count <= limit) return;
            for (var i = _points.Count - 2; i > 0; i -= 2) _points.RemoveAt(i);
            _interval *= 2;
        }
    }
}
