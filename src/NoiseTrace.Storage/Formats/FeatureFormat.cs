using System.Buffers.Binary;
using NoiseTrace.Core;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Storage.Formats;

/// <summary>
/// features.bin: one fixed-width record per feature frame. The header carries the complete
/// <see cref="AnalysisConfig"/> (including the band table), so the file can be interpreted on its own.
/// </summary>
internal static class FeatureFormat
{
    public const int MaxBands = 4096;
    public const int MaxTonesLimit = 255;
    public const int MaxSampleRate = 10_000_000;

    private const int FixedLayoutSize = 48;
    private const int BandEntrySize = 24;
    /// <summary>Record bytes before the band array: time, eight scalars, flags, tone count, reserved.</summary>
    public const int RecordPrefixSize = 44;
    private const int ToneSize = 12;

    // Offsets inside a record.
    public const int RmsOffset = 8;
    public const int PeakOffset = 12;
    private const int FlagsOffset = 40;
    private const int ToneCountOffset = 41;
    private const byte DiscontinuityFlag = 1;

    public static int RecordSize(int bands, int maxTones) =>
        RecordPrefixSize + 4 * bands + ToneSize * maxTones + RecordStream.ChecksumSize;

    public static byte[] BuildHeader(AnalysisConfig config)
    {
        var bands = config.Bands.Count;
        var layout = new byte[FixedLayoutSize + BandEntrySize * bands];
        var span = layout.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(span, config.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], config.FftSize);
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], config.HopSize);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..], (int)config.Window);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], config.MaxTones);
        BinaryPrimitives.WriteInt32LittleEndian(span[20..], config.EnvelopeRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], config.SpectrogramBins);
        BinaryPrimitives.WriteDoubleLittleEndian(span[28..], config.SpectrogramMinHz);
        BinaryPrimitives.WriteSingleLittleEndian(span[36..], config.SpectrogramFloorDb);
        BinaryPrimitives.WriteSingleLittleEndian(span[40..], config.SpectrogramCeilingDb);
        BinaryPrimitives.WriteInt32LittleEndian(span[44..], bands);
        for (var b = 0; b < bands; b++)
        {
            var entry = span.Slice(FixedLayoutSize + b * BandEntrySize, BandEntrySize);
            var band = config.Bands[b];
            BinaryPrimitives.WriteDoubleLittleEndian(entry, band.LowHz);
            BinaryPrimitives.WriteDoubleLittleEndian(entry[8..], band.HighHz);
            BinaryPrimitives.WriteDoubleLittleEndian(entry[16..], band.CenterHz);
        }
        return RecordStream.BuildHeader(RecordStream.FeaturesKind, RecordSize(bands, config.MaxTones), layout);
    }

    public static bool TryParseLayout(ReadOnlySpan<byte> layout, out AnalysisConfig? config)
    {
        config = null;
        if (layout.Length < FixedLayoutSize) return false;
        var sampleRate = BinaryPrimitives.ReadInt32LittleEndian(layout);
        var fftSize = BinaryPrimitives.ReadInt32LittleEndian(layout[4..]);
        var hopSize = BinaryPrimitives.ReadInt32LittleEndian(layout[8..]);
        var window = BinaryPrimitives.ReadInt32LittleEndian(layout[12..]);
        var maxTones = BinaryPrimitives.ReadInt32LittleEndian(layout[16..]);
        var envelopeRate = BinaryPrimitives.ReadInt32LittleEndian(layout[20..]);
        var spectrogramBins = BinaryPrimitives.ReadInt32LittleEndian(layout[24..]);
        var bands = BinaryPrimitives.ReadInt32LittleEndian(layout[44..]);
        if (maxTones is < 0 or > MaxTonesLimit || bands is < 0 or > MaxBands || layout.Length != FixedLayoutSize + BandEntrySize * bands)
            return false;

        var table = new FrequencyBand[bands];
        for (var b = 0; b < bands; b++)
        {
            var entry = layout.Slice(FixedLayoutSize + b * BandEntrySize, BandEntrySize);
            table[b] = new FrequencyBand(
                BinaryPrimitives.ReadDoubleLittleEndian(entry),
                BinaryPrimitives.ReadDoubleLittleEndian(entry[8..]),
                BinaryPrimitives.ReadDoubleLittleEndian(entry[16..]));
        }
        config = new AnalysisConfig
        {
            SampleRate = sampleRate,
            FftSize = fftSize,
            HopSize = hopSize,
            Window = (WindowKind)window,
            Bands = table,
            MaxTones = maxTones,
            EnvelopeRate = envelopeRate,
            SpectrogramBins = spectrogramBins,
            SpectrogramMinHz = BinaryPrimitives.ReadDoubleLittleEndian(layout[28..]),
            SpectrogramFloorDb = BinaryPrimitives.ReadSingleLittleEndian(layout[36..]),
            SpectrogramCeilingDb = BinaryPrimitives.ReadSingleLittleEndian(layout[40..]),
        };
        return IsUsable(config);
    }

    /// <summary>
    /// True when a configuration can describe a recording: whoever draws or analyses a session may rely on positive
    /// sizes, ordered finite frequencies and a non-empty level range. Checked when recording and when reading.
    /// </summary>
    public static bool IsUsable(AnalysisConfig config)
    {
        const int maxSize = 1 << 24;
        if (config.SampleRate is <= 0 or > MaxSampleRate || config.FftSize is <= 0 or > maxSize || config.HopSize is <= 0 or > maxSize ||
            !Enum.IsDefined(config.Window) || config.EnvelopeRate is <= 0 or > MaxSampleRate ||
            !SpectrogramFormat.IsUsable(config.SpectrogramBins, config.SpectrogramMinHz, config.NyquistHz, config.SpectrogramFloorDb, config.SpectrogramCeilingDb))
            return false;
        foreach (var band in config.Bands)
            if (!(band.LowHz >= 0 && band.CenterHz > band.LowHz && band.HighHz > band.LowHz && band.CenterHz < MaxSampleRate && band.HighHz < MaxSampleRate))
                return false; // NaN fails every comparison
        return true;
    }

    /// <summary>
    /// Encodes a frame into <paramref name="record"/> (everything except the checksum, which the writer thread
    /// adds). Missing band values become NaN; tones beyond <paramref name="maxTones"/> are not stored (the
    /// frame contract already limits them); unused tone slots are zero.
    /// </summary>
    public static void Encode(FeatureFrame frame, Span<byte> record, int bands, int maxTones)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(record, frame.Time);
        BinaryPrimitives.WriteSingleLittleEndian(record[8..], frame.RmsDb);
        BinaryPrimitives.WriteSingleLittleEndian(record[12..], frame.PeakDb);
        BinaryPrimitives.WriteSingleLittleEndian(record[16..], frame.ClipFraction);
        BinaryPrimitives.WriteSingleLittleEndian(record[20..], frame.NoiseFloorDb);
        BinaryPrimitives.WriteSingleLittleEndian(record[24..], frame.CentroidHz);
        BinaryPrimitives.WriteSingleLittleEndian(record[28..], frame.Flatness);
        BinaryPrimitives.WriteSingleLittleEndian(record[32..], frame.FluxDb);
        BinaryPrimitives.WriteSingleLittleEndian(record[36..], frame.Kurtosis);

        ReadOnlySpan<TonalPeak> tones = frame.Tones;
        var toneCount = Math.Min(tones.Length, maxTones);
        record[FlagsOffset] = frame.Discontinuity ? DiscontinuityFlag : (byte)0;
        record[ToneCountOffset] = (byte)toneCount;
        record[42] = 0;
        record[43] = 0;

        ReadOnlySpan<float> bandDb = frame.BandDb;
        var bandBytes = record.Slice(RecordPrefixSize, 4 * bands);
        for (var b = 0; b < bands; b++)
            BinaryPrimitives.WriteSingleLittleEndian(bandBytes[(4 * b)..], b < bandDb.Length ? bandDb[b] : float.NaN);

        var toneBytes = record.Slice(RecordPrefixSize + 4 * bands, ToneSize * maxTones);
        for (var t = 0; t < toneCount; t++)
        {
            var slot = toneBytes.Slice(t * ToneSize, ToneSize);
            BinaryPrimitives.WriteSingleLittleEndian(slot, tones[t].FrequencyHz);
            BinaryPrimitives.WriteSingleLittleEndian(slot[4..], tones[t].LevelDb);
            BinaryPrimitives.WriteSingleLittleEndian(slot[8..], tones[t].ProminenceDb);
        }
        toneBytes[(toneCount * ToneSize)..].Clear();
    }

    /// <summary>Decodes records into the columnar <see cref="FeatureSeries"/>.</summary>
    public sealed class Loader : RecordSink
    {
        private AnalysisConfig? _config;
        private int _bands;
        private int _maxTones;
        private int _count;
        private double[] _time = [];
        private float[] _rms = [], _peak = [], _clip = [], _floor = [], _centroid = [], _flatness = [], _flux = [], _kurtosis = [];
        private bool[] _discontinuity = [];
        private float[][] _bandDb = [];
        private TonalPeak[][] _tones = [];

        public override StreamStatus Begin(ReadOnlySpan<byte> layout, int recordSize, long maxRecords)
        {
            if (!TryParseLayout(layout, out var config) || config is null) return StreamStatus.LayoutInvalid;
            if (recordSize != RecordSize(config.Bands.Count, config.MaxTones)) return StreamStatus.LayoutInvalid;
            if (maxRecords > Array.MaxLength) return StreamStatus.TooLarge;
            _config = config;
            _bands = config.Bands.Count;
            _maxTones = config.MaxTones;
            var n = (int)maxRecords;
            _time = new double[n];
            _rms = new float[n];
            _peak = new float[n];
            _clip = new float[n];
            _floor = new float[n];
            _centroid = new float[n];
            _flatness = new float[n];
            _flux = new float[n];
            _kurtosis = new float[n];
            _discontinuity = new bool[n];
            _bandDb = new float[_bands][];
            for (var b = 0; b < _bands; b++) _bandDb[b] = new float[n];
            _tones = new TonalPeak[n][];
            return StreamStatus.Ok;
        }

        public override void Add(ReadOnlySpan<byte> record)
        {
            var i = _count++;
            _time[i] = BinaryPrimitives.ReadDoubleLittleEndian(record);
            _rms[i] = BinaryPrimitives.ReadSingleLittleEndian(record[8..]);
            _peak[i] = BinaryPrimitives.ReadSingleLittleEndian(record[12..]);
            _clip[i] = BinaryPrimitives.ReadSingleLittleEndian(record[16..]);
            _floor[i] = BinaryPrimitives.ReadSingleLittleEndian(record[20..]);
            _centroid[i] = BinaryPrimitives.ReadSingleLittleEndian(record[24..]);
            _flatness[i] = BinaryPrimitives.ReadSingleLittleEndian(record[28..]);
            _flux[i] = BinaryPrimitives.ReadSingleLittleEndian(record[32..]);
            _kurtosis[i] = BinaryPrimitives.ReadSingleLittleEndian(record[36..]);
            _discontinuity[i] = (record[FlagsOffset] & DiscontinuityFlag) != 0;

            var bandBytes = record.Slice(RecordPrefixSize, 4 * _bands);
            var bandDb = _bandDb;
            for (var b = 0; b < bandDb.Length; b++)
                bandDb[b][i] = BinaryPrimitives.ReadSingleLittleEndian(bandBytes[(4 * b)..]);

            // FeatureSeries.Tones is an array per frame by Core's definition, so frames that carry tones need one
            // small array each; frames without tones share the empty array.
            var toneCount = Math.Min(record[ToneCountOffset], _maxTones);
            if (toneCount == 0)
            {
                _tones[i] = [];
                return;
            }
            var toneBytes = record.Slice(RecordPrefixSize + 4 * _bands, ToneSize * toneCount);
            var tones = new TonalPeak[toneCount];
            for (var t = 0; t < tones.Length; t++)
            {
                var slot = toneBytes.Slice(t * ToneSize, ToneSize);
                tones[t] = new TonalPeak(
                    BinaryPrimitives.ReadSingleLittleEndian(slot),
                    BinaryPrimitives.ReadSingleLittleEndian(slot[4..]),
                    BinaryPrimitives.ReadSingleLittleEndian(slot[8..]));
            }
            _tones[i] = tones;
        }

        /// <summary>The loaded series, or null when <see cref="Begin"/> never succeeded.</summary>
        public FeatureSeries? Build()
        {
            if (_config is null) return null;
            var n = _count;
            var bandDb = _bandDb;
            if (n != _time.Length)
            {
                // Only after a damaged tail: shrink the columns to the records that survived.
                bandDb = new float[_bands][];
                for (var b = 0; b < _bands; b++) bandDb[b] = Trim(_bandDb[b], n);
            }
            return new FeatureSeries
            {
                Config = _config,
                Time = Trim(_time, n),
                RmsDb = Trim(_rms, n),
                PeakDb = Trim(_peak, n),
                ClipFraction = Trim(_clip, n),
                NoiseFloorDb = Trim(_floor, n),
                CentroidHz = Trim(_centroid, n),
                Flatness = Trim(_flatness, n),
                FluxDb = Trim(_flux, n),
                Kurtosis = Trim(_kurtosis, n),
                Discontinuity = Trim(_discontinuity, n),
                BandDb = bandDb,
                Tones = Trim(_tones, n),
            };
        }
    }

    /// <summary>Reads only what the manifest summary needs: frame count, newest time and level statistics.</summary>
    public sealed class Summary : SummarySink
    {
        public long Frames { get; private set; }
        public LevelAccumulator Levels;

        public override StreamStatus Begin(ReadOnlySpan<byte> layout, int recordSize, long maxRecords) =>
            TryParseLayout(layout, out var config) && config is not null &&
            recordSize == RecordSize(config.Bands.Count, config.MaxTones)
                ? StreamStatus.Ok
                : StreamStatus.LayoutInvalid;

        public override void Add(ReadOnlySpan<byte> record)
        {
            Frames++;
            NoteTime(BinaryPrimitives.ReadDoubleLittleEndian(record));
            Levels.Add(
                BinaryPrimitives.ReadSingleLittleEndian(record[RmsOffset..]),
                BinaryPrimitives.ReadSingleLittleEndian(record[PeakOffset..]));
        }
    }

    internal static T[] Trim<T>(T[] array, int count)
    {
        if (array.Length == count) return array;
        var trimmed = new T[count];
        Array.Copy(array, trimmed, count);
        return trimmed;
    }
}

/// <summary>
/// Running level statistics of a session: the energy average of the frame RMS levels (an Leq-style figure in
/// dBFS) and the highest sample peak. Frames whose level is not finite do not contribute.
/// </summary>
internal struct LevelAccumulator
{
    private double _powerSum;
    private long _count;
    private float _peak;
    private bool _hasPeak;

    public void Add(float rmsDb, float peakDb)
    {
        if (float.IsFinite(rmsDb))
        {
            _powerSum += Db.ToPower(rmsDb);
            _count++;
        }
        if (float.IsFinite(peakDb) && (!_hasPeak || peakDb > _peak))
        {
            _peak = peakDb;
            _hasPeak = true;
        }
    }

    /// <summary>Null when no frame carried a level: "not measured" rather than a made-up number.</summary>
    public readonly float? AverageDb => _count == 0 ? null : Db.FromPower(_powerSum / _count);

    public readonly float? PeakDb => _hasPeak ? _peak : null;
}
