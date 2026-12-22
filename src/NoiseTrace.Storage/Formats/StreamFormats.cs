using System.Buffers.Binary;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Storage.Formats;

/// <summary>spectrogram.bin: one record per column, <c>Bins</c> bytes quantised with <see cref="SpectrogramSeries.DbToByte"/>.</summary>
internal static class SpectrogramFormat
{
    public const int MaxBins = 65536;
    private const int LayoutSize = 28;
    public const int DataOffset = 8;

    public static int RecordSize(int bins) => DataOffset + bins + RecordStream.ChecksumSize;

    public static byte[] BuildHeader(SpectrogramSeries shape)
    {
        Span<byte> layout = stackalloc byte[LayoutSize];
        BinaryPrimitives.WriteInt32LittleEndian(layout, shape.Bins);
        BinaryPrimitives.WriteDoubleLittleEndian(layout[4..], shape.MinHz);
        BinaryPrimitives.WriteDoubleLittleEndian(layout[12..], shape.MaxHz);
        BinaryPrimitives.WriteSingleLittleEndian(layout[20..], shape.FloorDb);
        BinaryPrimitives.WriteSingleLittleEndian(layout[24..], shape.CeilingDb);
        return RecordStream.BuildHeader(RecordStream.SpectrogramKind, RecordSize(shape.Bins), layout);
    }

    private static bool TryParseLayout(ReadOnlySpan<byte> layout, int recordSize, out int bins)
    {
        bins = 0;
        if (layout.Length != LayoutSize) return false;
        bins = BinaryPrimitives.ReadInt32LittleEndian(layout);
        return recordSize == RecordSize(bins) && IsUsable(bins, BinaryPrimitives.ReadDoubleLittleEndian(layout[4..]), BinaryPrimitives.ReadDoubleLittleEndian(layout[12..]),
            BinaryPrimitives.ReadSingleLittleEndian(layout[20..]), BinaryPrimitives.ReadSingleLittleEndian(layout[24..]));
    }

    /// <summary>Rows, a logarithmic frequency axis and a level axis that can be drawn.</summary>
    public static bool IsUsable(int bins, double minHz, double maxHz, float floorDb, float ceilingDb) =>
        bins is > 0 and <= MaxBins && minHz > 0 && maxHz > minHz && maxHz <= FeatureFormat.MaxSampleRate &&
        float.IsFinite(floorDb) && float.IsFinite(ceilingDb) && floorDb < ceilingDb;

    public sealed class Loader : RecordSink
    {
        private int _bins;
        private double _minHz, _maxHz;
        private float _floorDb, _ceilingDb;
        private double[] _time = [];
        private byte[] _data = [];
        private int _count;
        private bool _begun;

        public override StreamStatus Begin(ReadOnlySpan<byte> layout, int recordSize, long maxRecords)
        {
            if (!TryParseLayout(layout, recordSize, out _bins)) return StreamStatus.LayoutInvalid;
            if (maxRecords * _bins > Array.MaxLength) return StreamStatus.TooLarge;
            _minHz = BinaryPrimitives.ReadDoubleLittleEndian(layout[4..]);
            _maxHz = BinaryPrimitives.ReadDoubleLittleEndian(layout[12..]);
            _floorDb = BinaryPrimitives.ReadSingleLittleEndian(layout[20..]);
            _ceilingDb = BinaryPrimitives.ReadSingleLittleEndian(layout[24..]);
            _time = new double[maxRecords];
            _data = new byte[maxRecords * _bins];
            _begun = true;
            return StreamStatus.Ok;
        }

        public override void Add(ReadOnlySpan<byte> record)
        {
            var i = _count++;
            _time[i] = BinaryPrimitives.ReadDoubleLittleEndian(record);
            record.Slice(DataOffset, _bins).CopyTo(_data.AsSpan(i * _bins, _bins));
        }

        public SpectrogramSeries? Build() => !_begun
            ? null
            : new SpectrogramSeries
            {
                Bins = _bins,
                MinHz = _minHz,
                MaxHz = _maxHz,
                FloorDb = _floorDb,
                CeilingDb = _ceilingDb,
                Time = FeatureFormat.Trim(_time, _count),
                Data = FeatureFormat.Trim(_data, _count * _bins),
            };
    }

    /// <summary>Validates the header and finds the newest column time.</summary>
    public sealed class Summary : SummarySink
    {
        public override StreamStatus Begin(ReadOnlySpan<byte> layout, int recordSize, long maxRecords) =>
            TryParseLayout(layout, recordSize, out _) ? StreamStatus.Ok : StreamStatus.LayoutInvalid;

        public override void Add(ReadOnlySpan<byte> record)
        {
            NoteTime(BinaryPrimitives.ReadDoubleLittleEndian(record));
        }
    }
}

/// <summary>
/// envelope.bin: blocks of up to <see cref="ValuesPerRecord"/> contiguous value pairs. Each block carries the
/// session time of its first value, so gaps between blocks are visible to the reader.
/// </summary>
internal static class EnvelopeFormat
{
    /// <summary>Value pairs per record written by this version (0.256 s at 250 Hz).</summary>
    public const int ValuesPerRecord = 64;
    public const int MaxValuesPerRecord = 65535;
    private const int LayoutSize = 12;
    private const int CountOffset = 8;
    private const int DataOffset = 12;
    /// <summary>
    /// Upper bound of NaN filler a reader inserts for gaps (37 hours at 250 Hz, 256 MB). Keeps a corrupt or hostile
    /// time stamp from turning into an enormous allocation.
    /// </summary>
    public const int MaxGapFillValues = 1 << 25;
    /// <summary>
    /// A block may start this many periods before the end of the previous one without being cut (20 ms at 250 Hz).
    /// Larger than the forward tolerance so that jitter does not cost values.
    /// </summary>
    private const int OverlapTolerance = 5;

    public static int RecordSize(int valuesPerRecord) => DataOffset + 8 * valuesPerRecord + RecordStream.ChecksumSize;

    public static byte[] BuildHeader(double rate)
    {
        Span<byte> layout = stackalloc byte[LayoutSize];
        BinaryPrimitives.WriteDoubleLittleEndian(layout, rate);
        BinaryPrimitives.WriteInt32LittleEndian(layout[8..], ValuesPerRecord);
        return RecordStream.BuildHeader(RecordStream.EnvelopeKind, RecordSize(ValuesPerRecord), layout);
    }

    /// <summary>Encodes one block (everything except the checksum). Unused slots are zero and carry no meaning.</summary>
    public static void Encode(Span<byte> record, double startTime, ReadOnlySpan<float> broadband, ReadOnlySpan<float> highBand)
    {
        var count = broadband.Length;
        record.Clear();
        BinaryPrimitives.WriteDoubleLittleEndian(record, startTime);
        BinaryPrimitives.WriteUInt16LittleEndian(record[CountOffset..], (ushort)count);
        var first = record.Slice(DataOffset, 4 * ValuesPerRecord);
        var second = record.Slice(DataOffset + 4 * ValuesPerRecord, 4 * ValuesPerRecord);
        for (var i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(first[(4 * i)..], broadband[i]);
            BinaryPrimitives.WriteSingleLittleEndian(second[(4 * i)..], highBand[i]);
        }
    }

    private static bool TryParseLayout(ReadOnlySpan<byte> layout, int recordSize, out double rate, out int valuesPerRecord)
    {
        rate = 0;
        valuesPerRecord = 0;
        if (layout.Length != LayoutSize) return false;
        rate = BinaryPrimitives.ReadDoubleLittleEndian(layout);
        valuesPerRecord = BinaryPrimitives.ReadInt32LittleEndian(layout[8..]);
        return double.IsFinite(rate) && rate is > 0 and <= 1e6 &&
               valuesPerRecord is > 0 and <= MaxValuesPerRecord && recordSize == RecordSize(valuesPerRecord);
    }

    public sealed class Loader : RecordSink
    {
        private double _rate;
        private int _perRecord;
        private double _startTime;
        private float[] _broadband = [];
        private float[] _highBand = [];
        private int _count;
        private long _gapBudget;
        private bool _begun;

        /// <summary>Values left out because their time stamp is unusable, too far away or already covered.</summary>
        public long SkippedValues { get; private set; }

        public override StreamStatus Begin(ReadOnlySpan<byte> layout, int recordSize, long maxRecords)
        {
            if (!TryParseLayout(layout, recordSize, out _rate, out _perRecord)) return StreamStatus.LayoutInvalid;
            if (maxRecords * _perRecord > Array.MaxLength) return StreamStatus.TooLarge;
            _broadband = new float[maxRecords * _perRecord];
            _highBand = new float[maxRecords * _perRecord];
            _gapBudget = MaxGapFillValues;
            _begun = true;
            return StreamStatus.Ok;
        }

        public override void Add(ReadOnlySpan<byte> record)
        {
            var start = BinaryPrimitives.ReadDoubleLittleEndian(record);
            var count = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(record[CountOffset..]), _perRecord);
            if (count == 0) return;
            if (!double.IsFinite(start))
            {
                SkippedValues += count;
                return;
            }

            // The series is one evenly spaced array, so a block has to land on the element its time stamp asks for.
            var skip = 0;
            if (_count == 0)
            {
                _startTime = start;
            }
            else
            {
                var gap = Math.Round((start - _startTime) * _rate) - _count;
                if (gap >= 2)
                {
                    // Values missing between two blocks become NaN ("no reading"). A block too far away to be
                    // reached is left out: it must not appear at a wrong time.
                    if (gap > _gapBudget || gap > Array.MaxLength - _count - count)
                    {
                        SkippedValues += count;
                        return;
                    }
                    var fill = (int)gap;
                    EnsureCapacity(_count + fill + count);
                    _broadband.AsSpan(_count, fill).Fill(float.NaN);
                    _highBand.AsSpan(_count, fill).Fill(float.NaN);
                    _count += fill;
                    _gapBudget -= fill;
                }
                else if (gap <= -OverlapTolerance)
                {
                    // The sample clock runs fast against the session clock, so more values arrived than fit into
                    // the elapsed time. Leaving out the overlap keeps everything after it in place.
                    skip = (int)Math.Min(count, -gap);
                    SkippedValues += skip;
                }
            }

            EnsureCapacity(_count + count);
            var first = record.Slice(DataOffset, 4 * _perRecord);
            var second = record.Slice(DataOffset + 4 * _perRecord, 4 * _perRecord);
            for (var i = skip; i < count; i++)
            {
                _broadband[_count] = BinaryPrimitives.ReadSingleLittleEndian(first[(4 * i)..]);
                _highBand[_count] = BinaryPrimitives.ReadSingleLittleEndian(second[(4 * i)..]);
                _count++;
            }
        }
        private void EnsureCapacity(int needed)
        {
            if (needed <= _broadband.Length) return;
            var size = (int)Math.Min(Array.MaxLength, Math.Max(needed, _broadband.Length * 2L));
            Array.Resize(ref _broadband, size);
            Array.Resize(ref _highBand, size);
        }

        public EnvelopeSeries? Build() => !_begun
            ? null
            : new EnvelopeSeries
            {
                Rate = _rate,
                StartTime = _startTime,
                Broadband = FeatureFormat.Trim(_broadband, _count),
                HighBand = FeatureFormat.Trim(_highBand, _count),
            };
    }

    /// <summary>Validates the header and finds the time just after the newest envelope value (as <see cref="SummarySink.LastTime"/>).</summary>
    public sealed class Summary : SummarySink
    {
        private double _rate;
        private int _perRecord;

        public override StreamStatus Begin(ReadOnlySpan<byte> layout, int recordSize, long maxRecords) =>
            TryParseLayout(layout, recordSize, out _rate, out _perRecord) ? StreamStatus.Ok : StreamStatus.LayoutInvalid;

        public override void Add(ReadOnlySpan<byte> record)
        {
            var start = BinaryPrimitives.ReadDoubleLittleEndian(record);
            var count = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(record[CountOffset..]), _perRecord);
            NoteTime(start + count / _rate);
        }
    }
}

/// <summary>telemetry.bin: one record per poll, a float32 per sensor in the order of sensors.json, NaN = no reading.</summary>
internal static class TelemetryFormat
{
    public const int MaxSensors = 65535;
    private const int LayoutSize = 4;
    private const int ValuesOffset = 8;

    public static int RecordSize(int sensors) => ValuesOffset + 4 * sensors + RecordStream.ChecksumSize;

    public static byte[] BuildHeader(int sensors)
    {
        Span<byte> layout = stackalloc byte[LayoutSize];
        BinaryPrimitives.WriteInt32LittleEndian(layout, sensors);
        return RecordStream.BuildHeader(RecordStream.TelemetryKind, RecordSize(sensors), layout);
    }

    /// <summary>Encodes a sample (everything except the checksum). Sensors without a supplied value are NaN.</summary>
    public static void Encode(TelemetrySample sample, Span<byte> record, int sensors)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(record, sample.Time);
        ReadOnlySpan<float> values = sample.Values;
        var bytes = record.Slice(ValuesOffset, 4 * sensors);
        for (var s = 0; s < sensors; s++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes[(4 * s)..], s < values.Length ? values[s] : float.NaN);
    }

    private static bool TryParseLayout(ReadOnlySpan<byte> layout, int recordSize, out int sensors)
    {
        sensors = 0;
        if (layout.Length != LayoutSize) return false;
        sensors = BinaryPrimitives.ReadInt32LittleEndian(layout);
        return sensors is >= 0 and <= MaxSensors && recordSize == RecordSize(sensors);
    }

    public sealed class Loader : RecordSink
    {
        private double[] _time = [];
        private float[][] _values = [];
        private int _count;

        /// <summary>Number of sensors per record according to the file header; -1 before <see cref="Begin"/> succeeded.</summary>
        public int SensorCount { get; private set; } = -1;

        public override StreamStatus Begin(ReadOnlySpan<byte> layout, int recordSize, long maxRecords)
        {
            if (!TryParseLayout(layout, recordSize, out var sensors)) return StreamStatus.LayoutInvalid;
            if (maxRecords > Array.MaxLength) return StreamStatus.TooLarge;
            SensorCount = sensors;
            _time = new double[maxRecords];
            _values = new float[sensors][];
            for (var s = 0; s < sensors; s++) _values[s] = new float[maxRecords];
            return StreamStatus.Ok;
        }

        public override void Add(ReadOnlySpan<byte> record)
        {
            var i = _count++;
            _time[i] = BinaryPrimitives.ReadDoubleLittleEndian(record);
            var values = _values;
            var bytes = record.Slice(ValuesOffset, 4 * values.Length);
            for (var s = 0; s < values.Length; s++)
                values[s][i] = BinaryPrimitives.ReadSingleLittleEndian(bytes[(4 * s)..]);
        }

        public double[] Time => FeatureFormat.Trim(_time, _count);

        public float[][] Values
        {
            get
            {
                if (_count == _time.Length) return _values;
                var trimmed = new float[_values.Length][];
                for (var s = 0; s < trimmed.Length; s++) trimmed[s] = FeatureFormat.Trim(_values[s], _count);
                return trimmed;
            }
        }
    }

    /// <summary>Validates the header and finds the newest sample time.</summary>
    public sealed class Summary : SummarySink
    {
        public int SensorCount { get; private set; } = -1;
        public override StreamStatus Begin(ReadOnlySpan<byte> layout, int recordSize, long maxRecords)
        {
            if (!TryParseLayout(layout, recordSize, out var sensors)) return StreamStatus.LayoutInvalid;
            SensorCount = sensors;
            return StreamStatus.Ok;
        }

        public override void Add(ReadOnlySpan<byte> record)
        {
            NoteTime(BinaryPrimitives.ReadDoubleLittleEndian(record));
        }
    }
}
