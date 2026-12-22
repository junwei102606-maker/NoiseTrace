namespace NoiseTrace.Charts;

/// <summary>One tick of an axis: where it is, how important it is and what its label says.</summary>
public struct AxisTick
{
    /// <summary>Value in axis units (Hz, dB, seconds ...).</summary>
    public double Value;

    /// <summary>Position along the axis, 0 at the axis minimum and 1 at the maximum.</summary>
    public double Unit;

    /// <summary>Major ticks get a grid line and may carry a label; minor ticks only get a faint grid line.</summary>
    public bool IsMajor;

    /// <summary>Label priority; when labels would overlap, lower priorities are dropped first. 0 = never labelled.</summary>
    public byte Priority;

    /// <summary>Set by the label layout: whether the label fits and is drawn.</summary>
    public bool LabelVisible;

    /// <summary>Set by the label layout: centre of the label along the axis in pixels (may be nudged off the tick to stay inside the plot).</summary>
    public float LabelCenter;

    internal int LabelStart;
    internal int LabelLength;
}

/// <summary>
/// A reusable list of ticks with their label text stored in one shared character buffer, so axes can be re-ticked
/// every frame without allocating. Not thread-safe.
/// </summary>
public sealed class TickList
{
    private AxisTick[] _ticks = new AxisTick[32];
    private char[] _chars = new char[256];
    private int _charCount;

    /// <summary>Number of ticks.</summary>
    public int Count { get; private set; }

    /// <summary>Gets a tick by reference.</summary>
    public ref AxisTick this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count, nameof(index));
            return ref _ticks[index];
        }
    }

    /// <summary>All ticks, in ascending value order.</summary>
    public Span<AxisTick> Ticks => _ticks.AsSpan(0, Count);

    /// <summary>Label text of a tick (empty when the tick has no label).</summary>
    public ReadOnlySpan<char> LabelOf(int index)
    {
        ref var tick = ref this[index];
        return _chars.AsSpan(tick.LabelStart, tick.LabelLength);
    }

    /// <summary>Removes all ticks, keeping the buffers.</summary>
    public void Clear()
    {
        Count = 0;
        _charCount = 0;
    }

    /// <summary>Appends a tick without a label and returns its index.</summary>
    public int Add(double value, double unit, bool isMajor, byte priority)
    {
        if (Count == _ticks.Length) Array.Resize(ref _ticks, _ticks.Length * 2);
        _ticks[Count] = new AxisTick
        {
            Value = value, Unit = unit, IsMajor = isMajor, Priority = priority, LabelCenter = float.NaN,
        };
        return Count++;
    }

    /// <summary>Sets the label of a tick (copied into the shared buffer).</summary>
    public void SetLabel(int index, ReadOnlySpan<char> text)
    {
        ref var tick = ref this[index];
        if (_charCount + text.Length > _chars.Length)
            Array.Resize(ref _chars, Math.Max(_chars.Length * 2, _charCount + text.Length));
        text.CopyTo(_chars.AsSpan(_charCount));
        tick.LabelStart = _charCount;
        tick.LabelLength = text.Length;
        _charCount += text.Length;
    }
}

/// <summary>Helpers for choosing tidy tick steps.</summary>
public static class NiceScale
{
    private static readonly double[] TimeSteps =
    [
        0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800,
        3600, 7200, 10800, 21600, 43200, 86400,
    ];

    /// <summary>
    /// Smallest step of the 1-2-5 series (times a power of ten) that divides <paramref name="span"/> into at most
    /// <paramref name="maxTicks"/> intervals.
    /// </summary>
    public static double Step(double span, int maxTicks)
    {
        if (!(span > 0) || !double.IsFinite(span)) return 1;
        maxTicks = Math.Max(1, maxTicks);
        var raw = span / maxTicks;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var normalised = raw / magnitude;
        var nice = normalised <= 1.0000001 ? 1 : normalised <= 2.0000001 ? 2 : normalised <= 5.0000001 ? 5 : 10;
        return nice * magnitude;
    }

    /// <summary>
    /// Like <see cref="Step"/> but for seconds: above one second the series follows clock conventions
    /// (1, 2, 5, 10, 15, 30 s, 1, 2, 5, 10, 15, 30 min, 1 h ...).
    /// </summary>
    public static double TimeStep(double spanSeconds, int maxTicks)
    {
        if (!(spanSeconds > 0) || !double.IsFinite(spanSeconds)) return 1;
        maxTicks = Math.Max(1, maxTicks);
        var raw = spanSeconds / maxTicks;
        foreach (var step in TimeSteps)
            if (step >= raw * 0.9999999) return step;
        return Step(spanSeconds / 86400, maxTicks) * 86400;
    }

    /// <summary>
    /// Expands [<paramref name="min"/>, <paramref name="max"/>] outwards to multiples of a tidy step, for automatic
    /// value ranges. A degenerate range is widened so the result always has a positive span.
    /// </summary>
    public static (double Min, double Max) Expand(double min, double max, int targetTicks = 4)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max)) return (0, 1);
        if (max < min) (min, max) = (max, min);
        if (max - min < 1e-12 * Math.Max(1, Math.Abs(max)))
        {
            var pad = Math.Max(Math.Abs(max) * 0.05, 0.5);
            min -= pad;
            max += pad;
        }

        var step = Step(max - min, targetTicks);
        var lo = Math.Floor(min / step + 1e-9) * step;
        var hi = Math.Ceiling(max / step - 1e-9) * step;
        if (hi <= lo) hi = lo + step;
        return (lo, hi);
    }
}

/// <summary>A label to be placed near an anchor point without overlapping other labels.</summary>
public struct LabelBox
{
    /// <summary>Anchor point the label describes (pixels).</summary>
    public float AnchorX;

    /// <summary>Anchor point the label describes (pixels).</summary>
    public float AnchorY;

    /// <summary>Label size in pixels.</summary>
    public float Width;

    /// <summary>Label size in pixels.</summary>
    public float Height;

    /// <summary>Higher priorities are placed first and therefore win conflicts.</summary>
    public float Priority;

    /// <summary>Result: left edge of the placed label.</summary>
    public float X;

    /// <summary>Result: top edge of the placed label.</summary>
    public float Y;

    /// <summary>Result: whether a free position was found.</summary>
    public bool Visible;
}

/// <summary>Label placement with collision avoidance. Allocation-free for up to 64 labels per call.</summary>
public static class LabelLayout
{
    /// <summary>
    /// Decides which labels of a horizontal or vertical axis are shown. Labels are centred on their tick; labels
    /// near the ends are nudged inwards so they are not clipped; where two labels would come closer than
    /// <paramref name="gap"/>, the one with the lower priority (then the later one) is hidden.
    /// </summary>
    /// <param name="centers">Tick positions along the axis in pixels.</param>
    /// <param name="extents">Label size along the axis in pixels (width for a horizontal axis, height for a vertical one).</param>
    /// <param name="priorities">Priority per label; 0 hides the label unconditionally.</param>
    /// <param name="min">Lowest pixel a label may occupy.</param>
    /// <param name="max">Highest pixel a label may occupy.</param>
    /// <param name="gap">Minimum free space between two labels.</param>
    /// <param name="visible">Receives whether each label is shown.</param>
    /// <param name="resolvedCenters">Receives the final centre of each label.</param>
    /// <returns>Number of visible labels.</returns>
    public static int ResolveAxis(ReadOnlySpan<float> centers, ReadOnlySpan<float> extents,
        ReadOnlySpan<byte> priorities, float min, float max, float gap, Span<bool> visible,
        Span<float> resolvedCenters)
    {
        var n = centers.Length;
        if (extents.Length < n || priorities.Length < n || visible.Length < n || resolvedCenters.Length < n)
            throw new ArgumentException("All spans must be at least as long as 'centers'.");

        byte top = 0;
        for (var i = 0; i < n; i++)
        {
            visible[i] = false;
            var half = extents[i] / 2;
            var c = centers[i];
            // Nudge inwards, but never further than half a label: a tick far outside the range gets no label.
            if (c - half < min) c = Math.Min(min + half, c + half);
            if (c + half > max) c = Math.Max(max - half, c - half);
            resolvedCenters[i] = c;
            if (priorities[i] > top) top = priorities[i];
        }

        var shown = 0;
        for (int p = top; p >= 1; p--)
        {
            for (var i = 0; i < n; i++)
            {
                if (priorities[i] != p || !(extents[i] > 0)) continue;
                var lo = resolvedCenters[i] - extents[i] / 2;
                var hi = resolvedCenters[i] + extents[i] / 2;
                if (lo < min - 0.5f || hi > max + 0.5f) continue;
                var free = true;
                for (var j = 0; j < n && free; j++)
                {
                    if (!visible[j]) continue;
                    var otherLo = resolvedCenters[j] - extents[j] / 2;
                    var otherHi = resolvedCenters[j] + extents[j] / 2;
                    if (lo < otherHi + gap && hi > otherLo - gap) free = false;
                }

                if (!free) continue;
                visible[i] = true;
                shown++;
            }
        }

        return shown;
    }

    /// <summary>
    /// Places labels around their anchors (above first, then diagonals, then sideways, then below), inside
    /// the given bounds and clear of each other and of the other anchors. Labels that find no free position
    /// are marked invisible. Higher <see cref="LabelBox.Priority"/> is placed first.
    /// </summary>
    /// <param name="boxes">Labels; <see cref="LabelBox.X"/>, <see cref="LabelBox.Y"/> and <see cref="LabelBox.Visible"/> are written.</param>
    /// <param name="left">Bounds: left edge.</param>
    /// <param name="top">Bounds: top edge.</param>
    /// <param name="right">Bounds: right edge.</param>
    /// <param name="bottom">Bounds: bottom edge.</param>
    /// <param name="offset">Distance between an anchor and its label.</param>
    /// <param name="gap">Minimum free space between two labels.</param>
    /// <param name="allowBelow">Whether labels may also go below their anchor (not wanted above a filled curve).</param>
    /// <returns>Number of labels placed.</returns>
    public static int Place(Span<LabelBox> boxes, float left, float top, float right, float bottom, float offset,
        float gap, bool allowBelow = true)
    {
        var n = boxes.Length;
        Span<int> order = n <= 64 ? stackalloc int[n] : new int[n];
        for (var i = 0; i < n; i++)
        {
            order[i] = i;
            boxes[i].Visible = false;
        }

        // Insertion sort by priority, highest first; stable so equal priorities keep their input order.
        for (var i = 1; i < n; i++)
        {
            var key = order[i];
            var j = i - 1;
            while (j >= 0 && boxes[order[j]].Priority < boxes[key].Priority)
            {
                order[j + 1] = order[j];
                j--;
            }

            order[j + 1] = key;
        }

        var placed = 0;
        Span<float> candidateX = stackalloc float[8];
        Span<float> candidateY = stackalloc float[8];
        for (var k = 0; k < n; k++)
        {
            ref var box = ref boxes[order[k]];
            if (!(box.Width > 0) || !(box.Height > 0)) continue;
            if (!float.IsFinite(box.AnchorX) || !float.IsFinite(box.AnchorY)) continue;
            var w = box.Width;
            var h = box.Height;
            var ax = box.AnchorX;
            var ay = box.AnchorY;
            candidateX[0] = ax - w / 2;      candidateY[0] = ay - offset - h;      // above
            candidateX[1] = ax + offset;     candidateY[1] = ay - offset - h;      // above right
            candidateX[2] = ax - offset - w; candidateY[2] = ay - offset - h;      // above left
            candidateX[3] = ax + offset;     candidateY[3] = ay - h / 2;           // right
            candidateX[4] = ax - offset - w; candidateY[4] = ay - h / 2;           // left
            candidateX[5] = ax - w / 2;      candidateY[5] = ay + offset;          // below
            candidateX[6] = ax + offset;     candidateY[6] = ay + offset;          // below right
            candidateX[7] = ax - offset - w; candidateY[7] = ay + offset;          // below left

            for (var c = 0; c < (allowBelow ? 8 : 5); c++)
            {
                var x = candidateX[c];
                var y = candidateY[c];
                // Slide horizontally into the bounds when centred above/below; other candidates must fit as is.
                if (c is 0 or 5) x = Math.Clamp(x, left, Math.Max(left, right - w));
                if (x < left - 0.5f || x + w > right + 0.5f || y < top - 0.5f || y + h > bottom + 0.5f) continue;

                var free = true;
                for (var j = 0; j < n && free; j++)
                {
                    ref var other = ref boxes[j];
                    if (other.Visible)
                    {
                        if (x < other.X + other.Width + gap && x + w > other.X - gap &&
                            y < other.Y + other.Height + gap && y + h > other.Y - gap) free = false;
                    }

                    // Do not cover another label's anchor point either.
                    if (free && j != order[k] && float.IsFinite(other.AnchorX) &&
                        other.AnchorX > x - 2 && other.AnchorX < x + w + 2 &&
                        other.AnchorY > y - 2 && other.AnchorY < y + h + 2) free = false;
                }

                if (!free) continue;
                box.X = x;
                box.Y = y;
                box.Visible = true;
                placed++;
                break;
            }
        }

        return placed;
    }
}
