using System.Buffers;
using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;

namespace NoiseTrace.Storage.Formats;

/// <summary>Outcome of opening a record stream file.</summary>
internal enum StreamStatus
{
    Ok,
    /// <summary>The file does not exist.</summary>
    Missing,
    /// <summary>Too short, wrong magic or kind, or the header checksum does not match.</summary>
    HeaderInvalid,
    /// <summary>Written by a newer format version than this reader understands.</summary>
    UnsupportedVersion,
    /// <summary>The header is intact but its layout fields are out of range or contradict the record size.</summary>
    LayoutInvalid,
    /// <summary>Valid, but with more records than fit in memory.</summary>
    TooLarge,
}

/// <summary>What a read found: how many records were usable and how much of the tail was ignored.</summary>
internal readonly record struct StreamReadResult(StreamStatus Status, long Records, long InvalidRecords, long TrailingBytes)
{
    public bool IsOk => Status == StreamStatus.Ok;
}

/// <summary>Receives the checksum-verified records of one stream, in file order.</summary>
internal abstract class RecordSink
{
    /// <summary>Validates the layout fields and prepares for at most <paramref name="maxRecords"/> records.</summary>
    public abstract StreamStatus Begin(ReadOnlySpan<byte> layout, int recordSize, long maxRecords);

    /// <summary>One whole record (including its trailing checksum, which has already been verified).</summary>
    public abstract void Add(ReadOnlySpan<byte> record);
}

/// <summary>The range of times a session can contain, in session seconds.</summary>
internal static class SessionTime
{
    /// <summary>115 days; also far beyond what the stream size limits allow.</summary>
    public const double Max = 1e7;
    /// <summary>Estimated time stamps may start slightly before the first sample.</summary>
    public const double Min = -60;

    /// <summary>False for NaN, infinities and anything no recording can contain.</summary>
    public static bool IsUsable(double time) => time is >= Min and <= Max;
}

/// <summary>Measures a stream without keeping it.</summary>
internal abstract class SummarySink : RecordSink
{
    /// <summary>Newest time in the stream, 0 when it is empty.</summary>
    public double LastTime { get; private set; }

    /// <summary>Records whose time no recording can have. NoiseTrace never writes such records.</summary>
    public long UnusableTimes { get; private set; }

    protected void NoteTime(double time)
    {
        if (!SessionTime.IsUsable(time)) UnusableTimes++;
        else if (time > LastTime) LastTime = time;
    }
}

/// <summary>
/// The container shared by features.bin, spectrogram.bin, envelope.bin and telemetry.bin: a checksummed,
/// self-describing header followed by fixed-width records that each end in a CRC-32C. Everything is little-endian.
/// The byte-exact specification is docs/SESSION_FORMAT.md.
/// </summary>
internal static class RecordStream
{
    /// <summary>Bytes of the part of the header that is identical for every stream kind.</summary>
    public const int CommonHeaderSize = 20;
    public const ushort CurrentVersion = 1;
    public const int ChecksumSize = 4;
    private const int MaxHeaderSize = 1 << 20;
    private const int MaxRecordSize = 1 << 24;
    private const int ReadChunkBytes = 1 << 20;

    public static readonly uint Magic = FourCc("NTRS");
    public static readonly uint FeaturesKind = FourCc("FEAT");
    public static readonly uint SpectrogramKind = FourCc("SPEC");
    public static readonly uint EnvelopeKind = FourCc("ENVL");
    public static readonly uint TelemetryKind = FourCc("TELE");

    private static uint FourCc(string text) =>
        (uint)(text[0] | text[1] << 8 | text[2] << 16 | text[3] << 24);

    /// <summary>Builds a complete header (common part, layout fields, checksum).</summary>
    public static byte[] BuildHeader(uint kind, int recordSize, ReadOnlySpan<byte> layout)
    {
        var size = CommonHeaderSize + layout.Length + ChecksumSize;
        var header = new byte[size];
        var span = header.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], kind);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], CurrentVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], 0); // flags, reserved
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)size);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], (uint)recordSize);
        layout.CopyTo(span[CommonHeaderSize..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[^ChecksumSize..], Crc32C.Compute(span[..^ChecksumSize]));
        return header;
    }

    /// <summary>Writes the trailing checksum of one record.</summary>
    public static void Seal(Span<byte> record) =>
        BinaryPrimitives.WriteUInt32LittleEndian(record[^ChecksumSize..], Crc32C.Compute(record[..^ChecksumSize]));

    /// <summary>Writes the trailing checksum of each record in a run of records.</summary>
    public static void SealAll(Span<byte> records, int recordSize)
    {
        for (var offset = 0; offset + recordSize <= records.Length; offset += recordSize)
            Seal(records.Slice(offset, recordSize));
    }


    /// <summary>True when the file is one of the four streams and ends before its first complete record.</summary>
    public static bool HasNoRecords(string path, string name)
    {
        RecordSink sink;
        uint kind;
        switch (name)
        {
            case SessionFiles.Features: (sink, kind) = (new FeatureFormat.Summary(), FeaturesKind); break;
            case SessionFiles.Spectrogram: (sink, kind) = (new SpectrogramFormat.Summary(), SpectrogramKind); break;
            case SessionFiles.Envelope: (sink, kind) = (new EnvelopeFormat.Summary(), EnvelopeKind); break;
            case SessionFiles.Telemetry: (sink, kind) = (new TelemetryFormat.Summary(), TelemetryKind); break;
            default: return false;
        }
        if (new FileInfo(path).Length == 0) return true;
        var result = Read(path, kind, sink);
        return result is { IsOk: true, Records: 0, InvalidRecords: 0 };
    }

    /// <summary>
    /// Feeds every intact record of the file to <paramref name="sink"/>. A trailing partial record and records
    /// whose checksum does not match (a torn or zero-filled tail after power loss) are skipped and counted.
    /// The file may be open for appending by a recorder.
    /// </summary>
    public static StreamReadResult Read(string path, uint expectedKind, RecordSink sink)
    {
        SafeFileHandle handle;
        try
        {
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new StreamReadResult(StreamStatus.Missing, 0, 0, 0);
        }

        using (handle)
        {
            var length = RandomAccess.GetLength(handle);
            Span<byte> common = stackalloc byte[CommonHeaderSize];
            if (ReadFully(handle, common, 0) < CommonHeaderSize) return Invalid(StreamStatus.HeaderInvalid);
            if (BinaryPrimitives.ReadUInt32LittleEndian(common) != Magic ||
                BinaryPrimitives.ReadUInt32LittleEndian(common[4..]) != expectedKind)
                return Invalid(StreamStatus.HeaderInvalid);
            var version = BinaryPrimitives.ReadUInt16LittleEndian(common[8..]);
            if (version == 0) return Invalid(StreamStatus.HeaderInvalid);
            if (version > CurrentVersion) return Invalid(StreamStatus.UnsupportedVersion);
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(common[12..]);
            var recordSize = BinaryPrimitives.ReadUInt32LittleEndian(common[16..]);
            if (headerSize < CommonHeaderSize + ChecksumSize || headerSize > MaxHeaderSize || headerSize > length ||
                recordSize <= ChecksumSize || recordSize > MaxRecordSize)
                return Invalid(StreamStatus.HeaderInvalid);

            var header = new byte[headerSize];
            if (ReadFully(handle, header, 0) < header.Length) return Invalid(StreamStatus.HeaderInvalid);
            var stored = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(header.Length - ChecksumSize));
            if (stored != Crc32C.Compute(header.AsSpan(0, header.Length - ChecksumSize)))
                return Invalid(StreamStatus.HeaderInvalid);

            var size = (int)recordSize;
            var maxRecords = (length - headerSize) / size;
            var trailing = (length - headerSize) % size;
            var status = sink.Begin(header.AsSpan(CommonHeaderSize, header.Length - CommonHeaderSize - ChecksumSize), size, maxRecords);
            if (status != StreamStatus.Ok) return Invalid(status);

            var perChunk = Math.Max(1, ReadChunkBytes / size);
            var buffer = ArrayPool<byte>.Shared.Rent(perChunk * size);
            try
            {
                long valid = 0, invalid = 0, remaining = maxRecords, offset = headerSize;
                while (remaining > 0)
                {
                    var wanted = (int)Math.Min(perChunk, remaining);
                    var chunk = buffer.AsSpan(0, wanted * size);
                    var complete = ReadFully(handle, chunk, offset) / size;
                    for (var i = 0; i < complete; i++)
                    {
                        var record = chunk.Slice(i * size, size);
                        if (BinaryPrimitives.ReadUInt32LittleEndian(record[^ChecksumSize..]) == Crc32C.Compute(record[..^ChecksumSize]))
                        {
                            sink.Add(record);
                            valid++;
                        }
                        else
                        {
                            invalid++;
                        }
                    }
                    if (complete < wanted) break; // the file shrank underneath us: nothing more to read
                    offset += (long)wanted * size;
                    remaining -= wanted;
                }
                return new StreamReadResult(StreamStatus.Ok, valid, invalid, trailing);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        static StreamReadResult Invalid(StreamStatus status) => new(status, 0, 0, 0);
    }

    private static int ReadFully(SafeFileHandle handle, Span<byte> buffer, long offset)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = RandomAccess.Read(handle, buffer[total..], offset + total);
            if (read <= 0) break;
            total += read;
        }
        return total;
    }
}
