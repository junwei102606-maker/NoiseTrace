namespace NoiseTrace.Statistics;

/// <summary>A change of state: the first cell of the new state, and +1 (low to high, off to on) or -1.</summary>
public readonly record struct Transition(int Cell, int Direction);

/// <summary>A sensor divided into a low and a high state.</summary>
public sealed record StateSegmentation
{
    /// <summary>Value separating the states: the midpoint of the robust range. NaN when the sensor has no data.</summary>
    public double Threshold { get; init; } = double.NaN;
    public IReadOnlyList<Transition> Transitions { get; init; } = [];

    /// <summary>
    /// Splits a series at the midpoint between its 5th and 95th percentile, with a hysteresis of 10 % of that range on
    /// either side and states shorter than <paramref name="minDwell"/> cells merged into their surroundings.
    /// </summary>
    /// <param name="values">Sensor on the grid; missing cells keep the previous state.</param>
    /// <param name="minDwell">Shortest state that counts, in cells.</param>
    /// <param name="twoState">The sensor only knows two values (charger connected or not): use the midpoint of both.</param>
    public static StateSegmentation Split(ReadOnlySpan<double> values, int minDwell = 10, bool twoState = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minDwell, 1);
        var sorted = Robust.SortedValid(values);
        if (sorted.Length == 0) return new StateSegmentation();
        var low = twoState ? sorted[0] : Robust.PercentileOfSorted(sorted, 5);
        var high = twoState ? sorted[^1] : Robust.PercentileOfSorted(sorted, 95);
        var threshold = 0.5 * (low + high);
        if (!(high > low)) return new StateSegmentation { Threshold = threshold };
        var margin = 0.1 * (high - low);

        // Runs of equal state: start cell and state. The state before the first valid cell is that of the first one.
        var runs = new List<(int Start, int State)>();
        var state = 0;
        for (var i = 0; i < values.Length; i++)
        {
            var v = values[i];
            if (double.IsNaN(v)) continue;
            var now = state == 0 ? v > threshold ? 1 : -1
                : state < 0 && v > threshold + margin ? 1
                : state > 0 && v < threshold - margin ? -1
                : state;
            if (now == state) continue;
            runs.Add((runs.Count == 0 ? 0 : i, now));
            state = now;
        }

        // Dissolve the shortest run until all are long enough; its neighbours share a state and join up.
        while (runs.Count > 1)
        {
            int shortest = -1, length = minDwell;
            for (var i = 0; i < runs.Count; i++)
            {
                var duration = (i + 1 < runs.Count ? runs[i + 1].Start : values.Length) - runs[i].Start;
                if (duration >= length) continue;
                (shortest, length) = (i, duration);
            }
            if (shortest < 0) break;
            if (shortest == 0)
            {
                runs[1] = (0, runs[1].State);
                runs.RemoveAt(0);
            }
            else
            {
                runs.RemoveRange(shortest, shortest + 1 < runs.Count ? 2 : 1);
            }
        }
        return new StateSegmentation
        {
            Threshold = threshold,
            Transitions = [.. runs.Skip(1).Select(r => new Transition(r.Start, r.State))],
        };
    }
}

/// <summary>Settings of <see cref="EventTest"/>, in cells.</summary>
public sealed record EventOptions
{
    /// <summary>
    /// Cells skipped on both sides of a transition while sensor and sound settle: 2 for electrical quantities, 8 for
    /// fans (they coast), 20 for temperatures.
    /// </summary>
    public int Guard { get; init; } = 2;
    /// <summary>Longest stretch compared on either side.</summary>
    public int MaxWindow { get; init; } = 20;
    /// <summary>Shortest stretch that is still worth comparing; transitions with less room are not used.</summary>
    public int MinWindow { get; init; } = 5;
}

/// <summary>Sound change at one transition, high state minus low state, in feature units.</summary>
public readonly record struct TransitionChange(int Cell, int Direction, int Window, double Delta);

/// <summary>Every number of the before/after test.</summary>
public sealed record EventTestResult
{
    /// <summary>Transitions offered to the test, usable or not.</summary>
    public int TransitionsSeen { get; init; }
    /// <summary>The usable transitions with the sound change at each.</summary>
    public IReadOnlyList<TransitionChange> Changes { get; init; } = [];
    public int Count => Changes.Count;

    /// <summary>Mean change, high state minus low state.</summary>
    public double MeanDelta { get; init; } = double.NaN;
    /// <summary>
    /// The part of <see cref="MeanDelta"/> that steady drift over the recording accounts for. Zero when rises and falls
    /// balance.
    /// </summary>
    public double DriftDelta { get; init; } = double.NaN;
    /// <summary>Mean change beyond the drift; the effect size used for grading.</summary>
    public double NetDelta => MeanDelta - DriftDelta;

    /// <summary>How many transitions changed in the majority direction.</summary>
    public int Consistent { get; init; }
    public int Inconsistent => Count - Consistent;

    /// <summary>95 % interval of <see cref="NetDelta"/> from the scatter between transitions; needs at least three.</summary>
    public double IntervalLow { get; init; } = double.NaN;
    /// <inheritdoc cref="IntervalLow"/>
    public double IntervalHigh { get; init; } = double.NaN;
    /// <summary>t-test p-value that goes with the interval. Unlike <see cref="PValue"/> its resolution is not limited.</summary>
    public double ScatterPValue { get; init; } = double.NaN;

    /// <summary>
    /// Permutation p-value: how often the same pattern of transitions, moved to another time of the recording, shows at
    /// least as large a change. Never below 1 / (Shifts + 1). Not a fault probability.
    /// </summary>
    public double PValue { get; init; } = double.NaN;
    public int Shifts { get; init; }
    public int Guard { get; init; }
    public int MinShift { get; init; }
}

/// <summary>
/// Compares the sound just before and just after each change of a sensor (or each event from any other source). Works on
/// the recorded values without drift removal, because only neighbouring stretches are compared.
/// </summary>
public static class EventTest
{
    private const int MaxShifts = 2000;

    /// <param name="feature">Sound feature on the grid.</param>
    /// <param name="transitions">Changes from <see cref="StateSegmentation"/>, a charger event list or a guided test.</param>
    /// <param name="options">Guard and window lengths.</param>
    /// <param name="sensor">
    /// The sensor the transitions come from. When given, a transition only counts if the sensor level really differs
    /// between the two stretches by a fifth of its range; a slow ramp crossing the threshold is not an event.
    /// </param>
    public static EventTestResult Run(ReadOnlySpan<double> feature, IReadOnlyList<Transition> transitions,
        EventOptions? options = null, ReadOnlySpan<double> sensor = default)
    {
        ArgumentNullException.ThrowIfNull(transitions);
        if (sensor.Length != 0 && sensor.Length != feature.Length) throw new ArgumentException("Series must have the same length.", nameof(sensor));
        options ??= new EventOptions();
        var prepared = new PreparedSeries(feature.ToArray(), 121);
        var usable = UsableTransitions(feature.Length, transitions, options, sensor.Length == 0 ? null : new PreparedSeries(sensor.ToArray(), 121));
        return Run(prepared, transitions.Count, usable, options);
    }

    /// <summary>Transitions with enough room on both sides, with their window lengths. Does not look at the sound.</summary>
    internal static List<(Transition Transition, int Window)> UsableTransitions(int cells, IReadOnlyList<Transition> transitions,
        EventOptions options, PreparedSeries? sensor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(options.Guard);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MinWindow, 3);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxWindow, options.MinWindow);
        var usable = new List<(Transition, int)>();
        var range = sensor is null ? 0 : Robust.Range(sensor.Raw);
        for (var k = 0; k < transitions.Count; k++)
        {
            var t = transitions[k];
            if (t.Direction is not (1 or -1)) throw new ArgumentException("Direction must be +1 or -1.", nameof(transitions));
            if (k > 0 && t.Cell < transitions[k - 1].Cell) throw new ArgumentException("Transitions must be in order.", nameof(transitions));
            var before = t.Cell - (k > 0 ? transitions[k - 1].Cell : 0);
            var after = (k + 1 < transitions.Count ? transitions[k + 1].Cell : cells) - t.Cell;
            var window = Math.Min(options.MaxWindow, Math.Min(before, after) - options.Guard);
            if (window < options.MinWindow) continue;
            if (sensor is not null)
            {
                var change = ChangeAt(sensor.WindowMedians(window), t.Cell, options.Guard, window);
                if (!(t.Direction * change >= 0.2 * range)) continue; // also skips transitions inside a gap
            }
            usable.Add((t, window));
        }
        return usable;
    }

    internal static EventTestResult Run(PreparedSeries feature, int seen, IReadOnlyList<(Transition Transition, int Window)> transitions, EventOptions options)
    {
        var n = feature.Raw.Length;
        var minShift = 2 * (options.Guard + options.MaxWindow); // closer shifts would still see part of the true change
        var changes = new List<TransitionChange>();
        var events = new List<(int Cell, int Direction, int Window, double[] Medians, double Usual)>();
        foreach (var (t, window) in transitions)
        {
            var medians = feature.WindowMedians(window);
            var delta = t.Direction * ChangeAt(medians, t.Cell, options.Guard, window);
            if (double.IsNaN(delta)) continue;
            changes.Add(new TransitionChange(t.Cell, t.Direction, window, delta));
            events.Add((t.Cell, t.Direction, window, medians, feature.UsualChange(options.Guard, window)));
        }
        var result = new EventTestResult { TransitionsSeen = seen, Changes = changes, Guard = options.Guard, MinShift = minShift };
        if (changes.Count == 0) return result;

        var mean = changes.Average(c => c.Delta);
        var rising = changes.Count(c => c.Delta > 0);
        var falling = changes.Count(c => c.Delta < 0);

        var drift = events.Average(e => e.Direction * e.Usual);

        // Move the whole train of events through the recording, keeping its rhythm. An event whose windows would reach
        // over the end of the recording is left out of that round: the jump from the end to the start is not sound.
        int shifts = 0, reached = 0;
        // Long recordings use every second, third, ... shift: 2000 rounds are plenty.
        var step = Math.Max(1, (n - 2 * minShift) / MaxShifts);
        for (var s = minShift; s <= n - minShift; s += step)
        {
            double sum = 0;
            var used = 0;
            foreach (var (cell, direction, window, medians, usual) in events)
            {
                var delta = ChangeAt(medians, (cell + s) % n, options.Guard, window);
                if (double.IsNaN(delta)) continue;
                sum += direction * (delta - usual);
                used++;
            }
            if (used == 0 || 2 * used < events.Count) continue;
            shifts++;
            if (Math.Abs(sum / used) >= Math.Abs(mean - drift)) reached++;
        }
        var (low, high, p) = Interval(changes, options.Guard);
        return result with
        {
            MeanDelta = mean,
            DriftDelta = drift,
            Consistent = Math.Max(rising, falling),
            IntervalLow = low - drift,
            IntervalHigh = high - drift,
            ScatterPValue = p,
            PValue = shifts > 0 ? (1.0 + reached) / (1 + shifts) : double.NaN,
            Shifts = shifts,
        };
    }

    /// <summary>Median after minus median before a cell; NaN when either window is incomplete.</summary>
    internal static double ChangeAt(double[] windowMedians, int cell, int guard, int window)
    {
        var before = cell - guard - window;
        var after = cell + guard;
        return before < 0 || after >= windowMedians.Length ? double.NaN : windowMedians[after] - windowMedians[before];
    }

    /// <summary>
    /// t interval for the mean change. Neighbouring changes are not independent: the stretch between two transitions is the
    /// "after" of the first and the "before" of the second, so an error in it pushes both the same way. Ignoring that makes
    /// the interval about 1.4 times too narrow; here the known overlap enters the standard error.
    /// </summary>
    private static (double Low, double High, double PValue) Interval(List<TransitionChange> changes, int guard)
    {
        var k = changes.Count;
        if (k < 3) return (double.NaN, double.NaN, double.NaN);
        var mean = changes.Average(c => c.Delta);
        var variance = changes.Sum(c => (c.Delta - mean) * (c.Delta - mean)) / (k - 1);
        double covariance = 0; // sum over neighbouring pairs of the correlation caused by the shared stretch
        for (var i = 0; i + 1 < k; i++)
        {
            var (a, b) = (changes[i], changes[i + 1]);
            var window = Math.Max(a.Window, b.Window);
            var distance = Math.Abs(b.Cell - guard - b.Window - (a.Cell + guard));
            var shared = Math.Max(0, 1 - distance / (double)window);
            covariance += -a.Direction * b.Direction * 0.5 * shared;
        }
        var average = 2 * covariance / (k * (k - 1.0)); // mean correlation between any two changes
        var error = Math.Sqrt(variance / k * (1 + (k - 1) * average) / (1 - average));
        var critical = Distributions.StudentTCritical(0.05, k - 1);
        var p = error > 0 ? Distributions.StudentTTwoSidedP(mean / error, k - 1) : mean == 0 ? 1 : 0;
        return (mean - critical * error, mean + critical * error, p);
    }
}
