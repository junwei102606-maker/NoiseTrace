using System.Buffers.Binary;
using System.Numerics;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Storage;

/// <summary>
/// CRC-32C (Castagnoli polynomial 0x1EDC6F41, reflected, initial value 0xFFFFFFFF, final XOR 0xFFFFFFFF), the
/// checksum of iSCSI and ext4. <c>Compute("123456789") == 0xE3069283</c>. Hardware accelerated where available.
/// </summary>
internal static class Crc32C
{
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        while (data.Length >= sizeof(ulong))
        {
            crc = BitOperations.Crc32C(crc, BinaryPrimitives.ReadUInt64LittleEndian(data));
            data = data[sizeof(ulong)..];
        }
        foreach (var b in data) crc = BitOperations.Crc32C(crc, b);
        return ~crc;
    }
}

/// <summary>
/// The CRC-32 of the zip container (polynomial 0x04C11DB7, reflected). The framework does not compare it when reading
/// an archive. <c>Append(0, "123456789") == 0xCBF43926</c>.
/// </summary>
internal static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    /// <summary>Continues a checksum; start with 0.</summary>
    public static uint Append(uint crc, ReadOnlySpan<byte> data)
    {
        var table = Table;
        crc = ~crc;
        foreach (var b in data) crc = table[(byte)(crc ^ b)] ^ (crc >> 8);
        return ~crc;
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            table[i] = value;
        }
        return table;
    }
}

/// <summary>File names inside a session folder and inside a .ntsession archive (identical in both).</summary>
internal static class SessionFiles
{
    public const string Index = "library.db";
    public const string Manifest = "manifest.json";
    public const string Features = "features.bin";
    public const string Spectrogram = "spectrogram.bin";
    public const string Envelope = "envelope.bin";
    public const string Telemetry = "telemetry.bin";
    public const string Sensors = "sensors.json";
    public const string Events = "events.json";
    public const string Segments = "segments.json";
    public const string Map = "map.json";
    public const string Analysis = "analysis.json";
    public const string Audio = "audio.wav";

    /// <summary>Prefix of the scratch folders an import extracts into before it is committed.</summary>
    public const string ImportFolderPrefix = ".import-";

    /// <summary>Prefix a session folder gets just before it is deleted.</summary>
    public const string DeletedFolderPrefix = ".deleted-";

    /// <summary>Entries every archive must carry (every recorder creates them when a session begins).</summary>
    public static readonly string[] Required = [Manifest, Features, Spectrogram, Envelope, Telemetry, Sensors];

    public static readonly string[] BinaryStreams = [Features, Spectrogram, Envelope, Telemetry];

    public static readonly string[] OptionalJson = [Events, Segments, Map, Analysis];

    public static string FolderName(Guid id) => id.ToString("D");
}

/// <summary>Whole-file writes that either fully happen or leave the previous file untouched.</summary>
internal static class AtomicFile
{
    public const string TempSuffix = ".tmp";

    /// <summary>Writes to "<paramref name="path"/>.tmp", optionally forces it to disk, then renames over the target.</summary>
    public static void WriteAllBytes(string path, ReadOnlySpan<byte> bytes, bool durable = true)
    {
        var temp = path + TempSuffix;
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
            {
                stream.Write(bytes);
                stream.Flush(durable);
            }
            Replace(temp, path);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Renames <paramref name="temp"/> over <paramref name="path"/>; retries briefly when a scanner holds the file.</summary>
    public static void Replace(string temp, string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(15 << attempt);
            }
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover scratch file is harmless and is overwritten by the next write.
        }
    }

    /// <summary>Deletes a folder tree, retrying while handles that allow deletion are still closing.</summary>
    public static void DeleteDirectory(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(20 << attempt);
            }
        }
    }

    /// <summary>Renames a folder. Windows refuses while any file inside is open, so it is retried briefly.</summary>
    public static void MoveDirectory(string from, string to)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(20 << attempt);
            }
        }
    }

    public static bool TryDeleteDirectory(string path)
    {
        try
        {
            DeleteDirectory(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Sum of the sizes of all files below <paramref name="directory"/>; unreadable entries count as 0.</summary>
    public static long DirectorySize(string directory, Func<FileInfo, bool>? filter = null)
    {
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try
                {
                    if (filter is null || filter(file)) total += file.Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The file vanished or is locked between enumeration and stat: skip it.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Folder vanished while enumerating.
        }
        return total;
    }
}

/// <summary>What went wrong in a storage operation, for callers that react differently per cause.</summary>
public enum StorageErrorCode
{
    SessionNotFound,
    SessionAlreadyExists,
    /// <summary>The session is owned by a live recorder (or is still marked as recording).</summary>
    SessionBusy,
    /// <summary>A file of the session is open (playback, export), so it cannot be deleted now.</summary>
    SessionInUse,
    SessionDamaged,
    SessionTooLarge,
    ArchiveNotValid,
    ArchiveMissingEntry,
    ArchiveUnsupportedVersion,
    ArchiveInvalidManifest,
    /// <summary>An entry name tried to leave the session folder (zip-slip) or is not a plain file name.</summary>
    ArchiveUnsafePath,
    ArchiveDuplicateEntry,
    ArchiveTooManyEntries,
    ArchiveEntryTooLarge,
    ArchiveTooLarge,
    ArchiveCorruptEntry,
    NotEnoughDiskSpace,
}

/// <summary>
/// A storage failure the user can be told about. <see cref="Text"/> is a localisable key plus arguments
/// (resolve it with the app's <see cref="ILocalizer"/>); <see cref="Exception.Message"/> is its English rendering
/// for logs. It is an <see cref="IOException"/>, so code that handles failing file access handles it as well.
/// </summary>
public sealed class SessionStorageException : IOException
{
    public SessionStorageException(StorageErrorCode code, LocalizedText text, Exception? innerException = null)
        : base(StorageText.English.Resolve(text), innerException)
    {
        Code = code;
        Text = text;
    }

    public StorageErrorCode Code { get; }

    /// <summary>Localisable description (keys live in Strings\storage.*.json).</summary>
    public LocalizedText Text { get; }

    internal static SessionStorageException NotFound(Guid id) =>
        new(StorageErrorCode.SessionNotFound, new LocalizedText("storage.error.sessionNotFound", id.ToString("D")));

    internal static SessionStorageException Busy() =>
        new(StorageErrorCode.SessionBusy, new LocalizedText("storage.error.sessionBusy"));

    internal static SessionStorageException Damaged(string file, Exception? inner = null) =>
        new(StorageErrorCode.SessionDamaged, new LocalizedText("storage.error.sessionDamaged", file), inner);

    internal static SessionStorageException TooLarge(string file) =>
        new(StorageErrorCode.SessionTooLarge, new LocalizedText("storage.error.sessionTooLarge", file));

    internal static SessionStorageException CorruptEntry(string entry, Exception? inner = null) =>
        new(StorageErrorCode.ArchiveCorruptEntry, new LocalizedText("storage.error.archiveCorruptEntry", entry), inner);
}

/// <summary>The storage string tables, for places that need text without the app's localizer.</summary>
internal static class StorageText
{
    private static readonly Lazy<JsonLocalizer> EnglishTable =
        new(() => new JsonLocalizer(JsonLocalizer.FallbackLanguage).RegisterAssembly(typeof(StorageText).Assembly));

    /// <summary>English rendering of the storage keys (exception messages, default redaction labels).</summary>
    public static ILocalizer English => EnglishTable.Value;

    /// <summary>Megabytes with one decimal, invariant culture, for size arguments of error texts.</summary>
    public static string Megabytes(long bytes) =>
        (bytes / (1024.0 * 1024.0)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
}
