using System.Numerics;

namespace NoiseTrace.Dsp.Internal;

/// <summary>A stretch of usable samples inside a block.</summary>
/// <param name="Offset">Index of the first sample of the stretch within the block.</param>
/// <param name="Length">Number of samples.</param>
/// <param name="AfterGap">True when unusable samples were skipped immediately before the stretch.</param>
internal readonly record struct UsableRun(int Offset, int Length, bool AfterGap);

/// <summary>
/// Splits a block at samples that cannot be audio (NaN, infinity, absurd magnitudes from a broken driver). One such
/// value would poison every recursive filter and average, so callers treat it like a lost sample.
/// </summary>
internal ref struct UsableRuns(ReadOnlySpan<float> samples)
{
    private const float Limit = 1e6f;
    private readonly ReadOnlySpan<float> _samples = samples;
    private int _position = 0;
    private bool _gap = false;

    public UsableRun Current { get; private set; }

    public readonly UsableRuns GetEnumerator() => this;

    /// <summary>
    /// Whether a block ends in a gap. The caller has to remember that: the first usable sample of the next block then comes
    /// after a gap, too, which this enumerator cannot see.
    /// </summary>
    public static bool EndsInGap(ReadOnlySpan<float> samples) => samples.Length > 0 && !(MathF.Abs(samples[^1]) <= Limit);

    public bool MoveNext()
    {
        while (_position < _samples.Length)
        {
            var rest = _samples[_position..];
            var length = UsablePrefix(rest);
            if (length == 0)
            {
                _gap = true;
                _position++;
                continue;
            }

            Current = new UsableRun(_position, length, _gap);
            _gap = false;
            _position += length;
            return true;
        }

        return false;
    }

    private static int UsablePrefix(ReadOnlySpan<float> samples)
    {
        var i = 0;
        var limit = new Vector<float>(Limit);
        for (; i <= samples.Length - Vector<float>.Count; i += Vector<float>.Count)
            if (!Vector.LessThanOrEqualAll(Vector.Abs(new Vector<float>(samples[i..])), limit)) break;
        for (; i < samples.Length; i++)
            if (!(MathF.Abs(samples[i]) <= Limit)) return i;
        return samples.Length;
    }
}

/// <summary>Small vectorised loops.</summary>
internal static class VectorMath
{
    /// <summary>destination += source * scale</summary>
    public static void AddScaled(ReadOnlySpan<float> source, float scale, Span<float> destination)
    {
        destination = destination[..source.Length];
        var factor = new Vector<float>(scale);
        var i = 0;
        for (; i <= source.Length - Vector<float>.Count; i += Vector<float>.Count)
            (new Vector<float>(destination[i..]) + new Vector<float>(source[i..]) * factor).CopyTo(destination[i..]);
        for (; i < source.Length; i++) destination[i] += source[i] * scale;
    }
}

/// <summary>Ring of the most recent samples, addressed by absolute sample index.</summary>
internal sealed class SampleHistory(int capacity)
{
    private readonly float[] _ring = new float[capacity];

    /// <summary>Absolute index one past the newest sample.</summary>
    public long End { get; private set; }

    public int Capacity => _ring.Length;

    /// <summary>Appends at most <see cref="Capacity"/> samples.</summary>
    public void Write(ReadOnlySpan<float> samples)
    {
        var offset = (int)(End % _ring.Length);
        var first = Math.Min(samples.Length, _ring.Length - offset);
        samples[..first].CopyTo(_ring.AsSpan(offset));
        samples[first..].CopyTo(_ring);
        End += samples.Length;
    }

    /// <summary>Copies the samples starting at absolute index <paramref name="start"/>; they must still be held.</summary>
    public void Read(long start, Span<float> destination)
    {
        var offset = (int)(start % _ring.Length);
        var first = Math.Min(destination.Length, _ring.Length - offset);
        _ring.AsSpan(offset, first).CopyTo(destination);
        _ring.AsSpan(0, destination.Length - first).CopyTo(destination[first..]);
    }
}

/// <summary>
/// Maps absolute sample indices to clock time using the timestamps of the blocks they arrived in. The time of a
/// window centre uses the mean timestamp offset over the window, which averages out jitter of estimated timestamps
/// and is exact when the block timestamps are consistent, independent of how the stream was cut into blocks.
/// </summary>
internal sealed class SampleTimeline(int sampleRate, int retainedSamples)
{
    private const int MaxSegments = 2048;
    private const double MergeTolerance = 1e-6;

    private readonly Segment[] _segments = new Segment[MaxSegments];
    private int _first;
    private int _count;

    private struct Segment
    {
        public long Start;
        public long End;
        public double Offset; // time of sample i = Offset + i / sampleRate
    }

    public void Clear()
    {
        _first = 0;
        _count = 0;
    }

    /// <summary>Registers <paramref name="count"/> samples beginning at index <paramref name="start"/>.</summary>
    public void Append(long start, int count, double timestamp)
    {
        if (count <= 0) return;
        var end = start + count;
        var offset = timestamp - start / (double)sampleRate;
        while (_count > 1 && _segments[_first].End <= end - retainedSamples - count)
        {
            _first = (_first + 1) % MaxSegments;
            _count--;
        }

        if (_count > 0)
        {
            ref var last = ref _segments[(_first + _count - 1) % MaxSegments];
            if (Math.Abs(last.Offset - offset) <= MergeTolerance)
            {
                last.End = end;
                return;
            }

            if (_count == MaxSegments)
            {
                // Absurdly small blocks with jittery timestamps: fold into the last segment instead of growing.
                var have = last.End - last.Start;
                last.Offset = (last.Offset * have + offset * count) / (have + count);
                last.End = end;
                return;
            }
        }

        _segments[(_first + _count) % MaxSegments] = new Segment { Start = start, End = end, Offset = offset };
        _count++;
    }

    /// <summary>Clock time of the centre of the samples [from, to).</summary>
    public double CentreTime(long from, long to)
    {
        double weighted = 0;
        long covered = 0;
        for (var i = 0; i < _count; i++)
        {
            ref readonly var s = ref _segments[(_first + i) % MaxSegments];
            var overlap = Math.Min(s.End, to) - Math.Max(s.Start, from);
            if (overlap <= 0) continue;
            weighted += s.Offset * overlap;
            covered += overlap;
        }

        if (covered == 0) return double.NaN;
        return weighted / covered + (from + to) * 0.5 / sampleRate;
    }
}
