using NoiseTrace.Core.Signal;

namespace NoiseTrace.Charts;

// ---------------------------------------------------------------------------------------------------------------
// Pull-model data contracts.
//
// Charts never receive pushes at audio rate. On the shared render tick (ChartClock) each visible chart reads the
// Version of its source; only when it changed does the chart invalidate itself, and while rendering it calls the
// read method once. All calls come from the UI thread. Implementations must therefore be cheap (a short lock and a
// copy, no waiting, no I/O) and must be safe against their own producer thread.
// ---------------------------------------------------------------------------------------------------------------

/// <summary>A reusable buffer a spectrum source copies its latest spectrum into.</summary>
public sealed class SpectrumSnapshot
{
    private float[] _magnitudeDb = [];

    /// <summary>Number of valid bins.</summary>
    public int BinCount { get; private set; }

    /// <summary>Frequency spacing of the bins; bin <c>i</c> is centred on <c>i * BinHz</c>.</summary>
    public double BinHz { get; set; }

    /// <summary>Time of the spectrum on the source's clock, seconds (used for peak-hold decay and label hold times).</summary>
    public double Time { get; set; }

    /// <summary>Magnitude per bin in dBFS.</summary>
    public ReadOnlySpan<float> MagnitudeDb => _magnitudeDb.AsSpan(0, BinCount);

    /// <summary>Sets the bin count and returns the span to fill with dBFS values.</summary>
    public Span<float> Prepare(int binCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(binCount);
        if (_magnitudeDb.Length < binCount) _magnitudeDb = new float[binCount];
        BinCount = binCount;
        return _magnitudeDb.AsSpan(0, binCount);
    }
}

/// <summary>Supplies the most recent magnitude spectrum to a <c>SpectrumView</c>.</summary>
public interface ISpectrumSource
{
    /// <summary>Changes (increases) whenever a newer spectrum is available. Read on the UI thread every render tick.</summary>
    long Version { get; }

    /// <summary>
    /// Copies the latest spectrum into <paramref name="destination"/> (call <see cref="SpectrumSnapshot.Prepare"/>,
    /// fill the span, set <see cref="SpectrumSnapshot.BinHz"/> and <see cref="SpectrumSnapshot.Time"/>).
    /// Returns <see langword="false"/> when there is no spectrum yet. Called on the UI thread; must not block.
    /// </summary>
    bool TryGetLatest(SpectrumSnapshot destination);
}

/// <summary>Describes what a spectrum history currently holds.</summary>
/// <param name="Generation">Changes when the stream restarts with another bin layout; readers then start over.</param>
/// <param name="BinCount">Bins per column.</param>
/// <param name="BinHz">Frequency spacing of the bins.</param>
/// <param name="FirstColumn">Index of the oldest column still available.</param>
/// <param name="EndColumn">Index one past the newest column.</param>
public readonly record struct SpectrumHistoryInfo(long Generation, int BinCount, double BinHz, long FirstColumn,
    long EndColumn);

/// <summary>
/// Supplies consecutive spectrum columns to a <c>WaterfallView</c>. Columns are numbered from 0 in the order they
/// were produced; the source keeps a bounded number of recent ones so the view can catch up after a slow frame.
/// </summary>
public interface ISpectrumHistorySource
{
    /// <summary>Changes whenever a column was added or the history restarted.</summary>
    long Version { get; }

    /// <summary>Returns a consistent description of the columns currently available. UI thread; must not block.</summary>
    SpectrumHistoryInfo GetInfo();

    /// <summary>
    /// Copies column <paramref name="index"/> (dBFS per bin) into <paramref name="destination"/>, whose length must
    /// equal the bin count. Returns <see langword="false"/> when the column is no longer (or not yet) available or
    /// the bin layout changed since <see cref="GetInfo"/>; the view then re-synchronises on its next tick.
    /// </summary>
    bool TryReadColumn(long index, Span<float> destination, out double time);
}

/// <summary>
/// Thread-safe store for live spectra: the analysis thread publishes, a <c>SpectrumView</c> shows the latest
/// spectrum and a <c>WaterfallView</c> scrolls through the recent history, both from the same data.
/// Publishing copies into a preallocated ring and never allocates once the bin count is stable.
/// </summary>
public sealed class SpectrumStore : ISpectrumSource, ISpectrumHistorySource
{
    private readonly Lock _gate = new();
    private readonly int _capacity;
    private float[] _data = [];
    private readonly double[] _times;
    private int _binCount;
    private double _binHz;
    private long _first;
    private long _end;
    private long _generation;
    private long _version;

    /// <summary>Creates a store that keeps the most recent <paramref name="historyColumns"/> spectra.</summary>
    public SpectrumStore(int historyColumns = 256)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(historyColumns, 1);
        _capacity = historyColumns;
        _times = new double[historyColumns];
    }

    /// <inheritdoc cref="ISpectrumSource.Version"/>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Adds a spectrum. May be called from any single producer thread.</summary>
    /// <param name="magnitudeDb">Magnitude per bin in dBFS.</param>
    /// <param name="binHz">Frequency spacing of the bins.</param>
    /// <param name="time">Time of the spectrum in seconds on the producer's clock (must not go backwards).</param>
    public void Publish(ReadOnlySpan<float> magnitudeDb, double binHz, double time)
    {
        if (magnitudeDb.IsEmpty || !(binHz > 0)) return;
        lock (_gate)
        {
            if (magnitudeDb.Length != _binCount || binHz != _binHz)
            {
                // A different FFT size or sample rate: old columns cannot be mixed with new ones.
                _binCount = magnitudeDb.Length;
                _binHz = binHz;
                if (_data.Length != (long)_capacity * _binCount) _data = new float[(long)_capacity * _binCount];
                _first = _end;
                _generation++;
            }

            var slot = (int)(_end % _capacity);
            magnitudeDb.CopyTo(_data.AsSpan(slot * _binCount, _binCount));
            _times[slot] = time;
            _end++;
            if (_end - _first > _capacity) _first = _end - _capacity;
            _version++;
        }
    }

    /// <summary>Adds a spectrum frame produced by the analysis pipeline.</summary>
    public void Publish(SpectrumFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        Publish(frame.MagnitudeDb, frame.BinHz, frame.Time);
    }

    /// <summary>Forgets all spectra (for example when capture stops). Views show their empty state again.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _first = _end;
            _binCount = 0;
            _binHz = 0;
            _generation++;
            _version++;
        }
    }

    /// <inheritdoc/>
    public bool TryGetLatest(SpectrumSnapshot destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        lock (_gate)
        {
            if (_end == _first || _binCount == 0) return false;
            var slot = (int)((_end - 1) % _capacity);
            _data.AsSpan(slot * _binCount, _binCount).CopyTo(destination.Prepare(_binCount));
            destination.BinHz = _binHz;
            destination.Time = _times[slot];
            return true;
        }
    }

    /// <inheritdoc/>
    public SpectrumHistoryInfo GetInfo()
    {
        lock (_gate) return new SpectrumHistoryInfo(_generation, _binCount, _binHz, _first, _end);
    }

    /// <inheritdoc/>
    public bool TryReadColumn(long index, Span<float> destination, out double time)
    {
        lock (_gate)
        {
            time = 0;
            if (index < _first || index >= _end || destination.Length != _binCount) return false;
            var slot = (int)(index % _capacity);
            _data.AsSpan(slot * _binCount, _binCount).CopyTo(destination);
            time = _times[slot];
            return true;
        }
    }
}

/// <summary>Supplies audio samples to a <c>WaveformView</c>. Samples are numbered from 0 in the order produced.</summary>
public interface ISampleSource
{
    /// <summary>Sample rate in hertz.</summary>
    int SampleRate { get; }

    /// <summary>Total number of samples produced so far (the index one past the newest sample). Acts as the data version.</summary>
    long SamplesWritten { get; }

    /// <summary>
    /// Copies samples starting at absolute index <paramref name="start"/> into <paramref name="destination"/>. If the
    /// oldest samples requested are no longer held, copying starts at the oldest available one.
    /// </summary>
    /// <param name="start">Absolute index of the first sample wanted.</param>
    /// <param name="destination">Receives the samples (full scale = ±1).</param>
    /// <param name="firstIndex">Absolute index of the sample copied to <c>destination[0]</c>.</param>
    /// <returns>Number of samples copied (0 when nothing newer than <paramref name="start"/> exists).</returns>
    int Read(long start, Span<float> destination, out long firstIndex);
}

/// <summary>Thread-safe ring of recent audio samples: one producer thread writes, the UI thread reads.</summary>
public sealed class SampleRingBuffer : ISampleSource
{
    private readonly Lock _gate = new();
    private readonly float[] _ring;
    private int _sampleRate;
    private long _written;

    /// <summary>Creates a ring holding the most recent <paramref name="capacitySamples"/> samples.</summary>
    public SampleRingBuffer(int sampleRate, int capacitySamples)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacitySamples, 1);
        _sampleRate = sampleRate;
        _ring = new float[capacitySamples];
    }

    /// <inheritdoc/>
    public int SampleRate
    {
        get
        {
            lock (_gate) return _sampleRate;
        }
    }

    /// <inheritdoc/>
    public long SamplesWritten => Interlocked.Read(ref _written);

    /// <summary>Number of samples the ring holds.</summary>
    public int Capacity => _ring.Length;

    /// <summary>Appends samples. Never allocates; takes a short lock.</summary>
    public void Write(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty) return;
        lock (_gate)
        {
            if (samples.Length >= _ring.Length)
            {
                // Only the tail fits; keep ring positions aligned with absolute indices.
                var tail = samples[^_ring.Length..];
                var startIndex = _written + samples.Length - _ring.Length;
                var offset = (int)(startIndex % _ring.Length);
                var firstPart = _ring.Length - offset;
                tail[..firstPart].CopyTo(_ring.AsSpan(offset));
                tail[firstPart..].CopyTo(_ring);
            }
            else
            {
                var offset = (int)(_written % _ring.Length);
                var firstPart = Math.Min(samples.Length, _ring.Length - offset);
                samples[..firstPart].CopyTo(_ring.AsSpan(offset));
                samples[firstPart..].CopyTo(_ring);
            }

            _written += samples.Length;
        }
    }

    /// <summary>Empties the ring and restarts sample numbering at 0 (new capture run or device change).</summary>
    public void Reset(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        lock (_gate)
        {
            _sampleRate = sampleRate;
            _written = 0;
        }
    }

    /// <inheritdoc/>
    public int Read(long start, Span<float> destination, out long firstIndex)
    {
        lock (_gate)
        {
            var oldest = Math.Max(0, _written - _ring.Length);
            firstIndex = Math.Max(start, oldest);
            var count = (int)Math.Min(destination.Length, _written - firstIndex);
            if (count <= 0) return 0;
            var offset = (int)(firstIndex % _ring.Length);
            var firstPart = Math.Min(count, _ring.Length - offset);
            _ring.AsSpan(offset, firstPart).CopyTo(destination);
            _ring.AsSpan(0, count - firstPart).CopyTo(destination[firstPart..]);
            return count;
        }
    }
}

/// <summary>A consistent view of a time series: sample times (seconds, non-decreasing) and values (NaN = no reading).</summary>
public readonly ref struct TimeSeriesData
{
    /// <summary>Wraps two spans of equal length.</summary>
    public TimeSeriesData(ReadOnlySpan<double> times, ReadOnlySpan<float> values)
    {
        var count = Math.Min(times.Length, values.Length);
        Times = times[..count];
        Values = values[..count];
    }

    /// <summary>Sample times in seconds, non-decreasing.</summary>
    public ReadOnlySpan<double> Times { get; }

    /// <summary>Sample values; NaN marks a missing reading and is drawn as a gap.</summary>
    public ReadOnlySpan<float> Values { get; }

    /// <summary>Number of samples.</summary>
    public int Count => Times.Length;
}

/// <summary>Supplies a time series to a <c>TimelineView</c> or <c>Sparkline</c>.</summary>
public interface ITimeSeriesSource
{
    /// <summary>Changes whenever the data changed. Read on the UI thread every render tick.</summary>
    long Version { get; }

    /// <summary>
    /// Whether the data can change on its own. Charts poll only live sources; a chart that shows nothing but fixed data
    /// lets the render clock stop.
    /// </summary>
    bool IsLive => true;

    /// <summary>
    /// Returns the current samples. Called on the UI thread; the chart uses the spans only until it returns to the
    /// dispatcher and never keeps them. The elements returned must not be modified while the chart is using them:
    /// append-only storage (as in <see cref="TimeSeriesBuffer"/>) or immutable arrays satisfy this.
    /// </summary>
    TimeSeriesData Read();
}

/// <summary>
/// Append-only time series for live data: one producer thread appends, the UI thread reads without locking.
/// Optionally bounded: when more than twice <c>maxPoints</c> have accumulated the oldest are dropped, so memory stays
/// bounded during long monitoring runs.
/// </summary>
public sealed class TimeSeriesBuffer : ITimeSeriesSource
{
    private readonly int _maxPoints;
    private Block _block;
    private long _version;

    /// <summary>Creates a buffer.</summary>
    /// <param name="maxPoints">Number of most recent points guaranteed to be kept; 0 = unbounded.</param>
    /// <param name="initialCapacity">Initial array size.</param>
    public TimeSeriesBuffer(int maxPoints = 0, int initialCapacity = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxPoints);
        ArgumentOutOfRangeException.ThrowIfLessThan(initialCapacity, 1);
        _maxPoints = maxPoints;
        if (maxPoints > 0) initialCapacity = Math.Min(initialCapacity, checked(maxPoints * 2));
        _block = new Block(initialCapacity);
    }

    /// <inheritdoc/>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Number of points currently held.</summary>
    public int Count => Volatile.Read(ref Volatile.Read(ref _block).Count);

    /// <summary>
    /// Appends a point. Call from one producer thread only. Returns <see langword="false"/> (and stores nothing) when
    /// <paramref name="time"/> is NaN or earlier than the previous point: the series must stay ordered.
    /// </summary>
    public bool Append(double time, float value)
    {
        var block = _block;
        var count = block.Count;
        if (double.IsNaN(time) || (count > 0 && time < block.Times[count - 1])) return false;
        if (count == block.Times.Length)
        {
            // Readers may still hold the old arrays, so they are never modified in place: copy into new ones.
            Block next;
            if (_maxPoints > 0 && count >= _maxPoints * 2)
            {
                next = new Block(count);
                block.Times.AsSpan(count - _maxPoints, _maxPoints).CopyTo(next.Times);
                block.Values.AsSpan(count - _maxPoints, _maxPoints).CopyTo(next.Values);
                next.Count = _maxPoints;
            }
            else
            {
                var capacity = _maxPoints > 0 ? Math.Min(count * 2, _maxPoints * 2) : count * 2;
                next = new Block(capacity);
                block.Times.AsSpan(0, count).CopyTo(next.Times);
                block.Values.AsSpan(0, count).CopyTo(next.Values);
                next.Count = count;
            }

            block = next;
            count = block.Count;
        }

        block.Times[count] = time;
        block.Values[count] = value;
        Volatile.Write(ref block.Count, count + 1);
        if (!ReferenceEquals(block, _block)) Volatile.Write(ref _block, block);
        Interlocked.Increment(ref _version);
        return true;
    }

    /// <summary>Removes all points. Call from the producer thread.</summary>
    public void Clear()
    {
        Volatile.Write(ref _block, new Block(Math.Max(16, Math.Min(_block.Times.Length, 1024))));
        Interlocked.Increment(ref _version);
    }

    /// <inheritdoc/>
    public TimeSeriesData Read()
    {
        var block = Volatile.Read(ref _block);
        var count = Volatile.Read(ref block.Count);
        return new TimeSeriesData(block.Times.AsSpan(0, count), block.Values.AsSpan(0, count));
    }

    private sealed class Block(int capacity)
    {
        public readonly double[] Times = new double[capacity];
        public readonly float[] Values = new float[capacity];
        public int Count;
    }
}

/// <summary>
/// A time series over existing arrays (recorded sessions). The arrays are not copied. Charts do not poll it: after
/// <see cref="Replace"/> or <see cref="NotifyChanged"/> call <c>InvalidateVisual()</c> on the charts that show it.
/// </summary>
public sealed class ArrayTimeSeries : ITimeSeriesSource
{
    private double[] _times;
    private float[] _values;
    private int _count;
    private long _version = 1;

    /// <summary>Wraps arrays; <paramref name="count"/> defaults to the shorter array's length.</summary>
    public ArrayTimeSeries(double[] times, float[] values, int count = -1)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(values);
        _times = times;
        _values = values;
        _count = ClampCount(times, values, count);
    }

    /// <inheritdoc/>
    public long Version => Interlocked.Read(ref _version);

    /// <inheritdoc/>
    public bool IsLive => false;

    /// <summary>Replaces the arrays (UI thread) and signals the change.</summary>
    public void Replace(double[] times, float[] values, int count = -1)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(values);
        _times = times;
        _values = values;
        _count = ClampCount(times, values, count);
        Interlocked.Increment(ref _version);
    }

    /// <summary>Signals that the array contents were changed in place (UI thread).</summary>
    public void NotifyChanged() => Interlocked.Increment(ref _version);

    /// <inheritdoc/>
    public TimeSeriesData Read() => new(_times.AsSpan(0, _count), _values.AsSpan(0, _count));

    private static int ClampCount(double[] times, float[] values, int count)
    {
        var max = Math.Min(times.Length, values.Length);
        return count < 0 ? max : Math.Min(count, max);
    }
}

/// <summary>One reading of a level meter.</summary>
/// <param name="RmsDb">RMS level in dBFS; NaN when not measured.</param>
/// <param name="PeakDb">Sample peak in dBFS; NaN when not measured.</param>
/// <param name="Clipped">True when samples reached full scale in this reading.</param>
/// <param name="Time">Time of the reading in seconds (drives peak-hold and clip-lamp hold times).</param>
public readonly record struct LevelReading(float RmsDb, float PeakDb, bool Clipped, double Time);

/// <summary>Supplies readings to a <c>LevelMeterBar</c>.</summary>
public interface ILevelSource
{
    /// <summary>Changes whenever a new reading is available.</summary>
    long Version { get; }

    /// <summary>Returns the latest reading. UI thread; must not block.</summary>
    LevelReading Read();
}

/// <summary>Supplies band levels (for example third-octave levels) to a <c>BandBarsView</c>.</summary>
public interface IBandLevelSource
{
    /// <summary>Changes whenever new levels are available.</summary>
    long Version { get; }

    /// <summary>
    /// Copies the latest levels in dBFS, one per band, into <paramref name="levelsDb"/> and, if tracked, held peak
    /// levels into <paramref name="peaksDb"/> (write NaN where no peak is tracked). Returns the number of bands
    /// written (at most the span length). UI thread; must not block.
    /// </summary>
    int Read(Span<float> levelsDb, Span<float> peaksDb);
}
