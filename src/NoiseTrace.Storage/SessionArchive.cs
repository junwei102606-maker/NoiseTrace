using System.Buffers;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Storage.Formats;
using NoiseTrace.Storage.Recording;

namespace NoiseTrace.Storage;

/// <summary>
/// Reading and writing .ntsession files: a zip (deflate) with the files of a session folder at its root.
/// Import treats the archive as hostile input: it is validated completely before a single byte is extracted, no
/// name from the archive is ever used as a path, and declared sizes and checksums are enforced while unpacking. What was unpacked
/// is then checked as a session before it enters the library.
/// </summary>
internal static class SessionArchive
{
    private const int CopyBufferSize = 128 * 1024;
    private const long ManifestSizeLimit = 4L << 20;
    private const long DiskSpaceMargin = 16L << 20;

    // ------------------------------------------------------------------ export

    public static void Export(SessionStore store, Guid id, string destinationPath, SessionExportOptions options,
        CancellationToken cancellationToken)
    {
        var directory = store.GetSessionDirectory(id);
        var manifest = store.ReadManifestStrict(id);
        if (manifest.State == SessionState.Recording) throw SessionStorageException.Busy();
        foreach (var required in SessionFiles.Required)
            if (!File.Exists(Path.Combine(directory, required))) throw SessionStorageException.Damaged(required);

        SensorsDocument sensors;
        try
        {
            sensors = SessionJson.ReadFile<SensorsDocument>(Path.Combine(directory, SessionFiles.Sensors))
                      ?? throw SessionStorageException.Damaged(SessionFiles.Sensors);
        }
        catch (JsonException ex)
        {
            throw SessionStorageException.Damaged(SessionFiles.Sensors, ex);
        }

        var redactor = SessionRedactor.Create(manifest, sensors.Sensors, options.Redaction ?? RedactionOptions.None,
            store.StoreOptions.RedactionContext);
        var audioPath = Path.Combine(directory, SessionFiles.Audio);
        var includeAudio = options.IncludeAudio && manifest.HasAudio && File.Exists(audioPath);

        var destination = Path.GetFullPath(destinationPath);
        if (Path.GetDirectoryName(destination) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        var temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8))
            {
                AddBytes(zip, SessionFiles.Manifest, redactor.ToJson(manifest with { HasAudio = includeAudio }));
                AddBytes(zip, SessionFiles.Sensors, redactor.ToJson(sensors));
                AddJson<EventsDocument>(zip, store, redactor, directory, SessionFiles.Events, indented: true);
                AddJson<SegmentsDocument>(zip, store, redactor, directory, SessionFiles.Segments, indented: true);
                AddJson<AcousticMapInfo>(zip, store, redactor, directory, SessionFiles.Map, indented: true);
                AddJson<AnalysisReport>(zip, store, redactor, directory, SessionFiles.Analysis, indented: false);
                foreach (var stream in SessionFiles.BinaryStreams)
                    AddFile(zip, stream, Path.Combine(directory, stream), CompressionLevel.Optimal, cancellationToken);
                // PCM barely compresses; spending the CPU time of "optimal" on it would only slow the export down.
                if (includeAudio) AddFile(zip, SessionFiles.Audio, audioPath, CompressionLevel.Fastest, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            AtomicFile.Replace(temporary, destination);
        }
        catch
        {
            AtomicFile.TryDelete(temporary);
            throw;
        }
    }

    private static void AddBytes(ZipArchive zip, string name, byte[] bytes)
    {
        using var target = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        target.Write(bytes);
    }

    private static void AddJson<T>(ZipArchive zip, SessionStore store, SessionRedactor redactor, string directory,
        string name, bool indented) where T : class
    {
        // The typed round trip is what lets redaction reach every string; a part that cannot be parsed is left
        // out of the archive rather than exported unredacted.
        if (store.ReadOptionalJson<T>(directory, name) is { } value) AddBytes(zip, name, redactor.ToJson(value, indented));
    }

    private static void AddFile(ZipArchive zip, string name, string path, CompressionLevel level, CancellationToken cancellationToken)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            CopyBufferSize, FileOptions.SequentialScan);
        using var target = zip.CreateEntry(name, level).Open();
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                target.Write(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // ------------------------------------------------------------------ import

    public static Guid Import(SessionStore store, string sourcePath, SessionImportLimits limits, CancellationToken cancellationToken)
    {
        using var file = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        ZipArchive zip;
        Dictionary<string, ZipArchiveEntry> entries;
        try
        {
            zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            throw NotAnArchive(ex);
        }

        using (zip)
        {
            try
            {
                entries = Validate(zip, limits);
            }
            catch (InvalidDataException ex)
            {
                throw NotAnArchive(ex);
            }

            var manifest = ReadManifest(entries[SessionFiles.Manifest]);
            var hasAudio = manifest.HasAudio && entries.ContainsKey(SessionFiles.Audio);
            if (!hasAudio) entries.Remove(SessionFiles.Audio); // audio the manifest does not claim is not part of the session
            entries.Remove(SessionFiles.Manifest);
            EnsureDiskSpace(store.RootPath, entries.Values.Sum(e => e.Length));

            var temporary = Path.Combine(store.RootPath, SessionFiles.ImportFolderPrefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try
            {
                foreach (var (name, entry) in entries)
                    Extract(entry, name, Path.Combine(temporary, name), cancellationToken);
                var content = ValidateExtracted(temporary, hasAudio, store.Logger);

                // The figures the library shows are measured again instead of trusted.
                manifest = manifest with
                {
                    FormatVersion = AppInfo.SessionFormatVersion,
                    HasAudio = hasAudio,
                    // Exported by something that never finished the session: closed the way recovery would.
                    State = manifest.State == SessionState.Recording ? SessionState.Recovered : manifest.State,
                    // Without its audio a session can be a moment shorter; the original length stays valid then.
                    DurationSeconds = Math.Abs(manifest.DurationSeconds - content.Summary.DurationSeconds) < 1
                        ? manifest.DurationSeconds
                        : content.Summary.DurationSeconds,
                    AverageLevelDb = content.Summary.AverageLevelDb,
                    PeakLevelDb = content.Summary.PeakLevelDb,
                    EventCount = content.Summary.EventCount,
                    SensorCount = content.SensorCount,
                    FindingCount = content.Analysis?.Findings.Count ?? 0,
                    Headline = content.Analysis is null ? null : manifest.Headline,
                };
                cancellationToken.ThrowIfCancellationRequested();
                return store.CommitImport(temporary, manifest);
            }
            catch
            {
                AtomicFile.TryDeleteDirectory(temporary);
                throw;
            }
        }
    }

    /// <summary>Checks every entry of the archive and returns the ones that belong to the format, by canonical name.</summary>
    private static Dictionary<string, ZipArchiveEntry> Validate(ZipArchive zip, SessionImportLimits limits)
    {
        if (zip.Entries.Count > limits.MaxEntries)
            throw new SessionStorageException(StorageErrorCode.ArchiveTooManyEntries,
                new LocalizedText("storage.error.archiveTooManyEntries", zip.Entries.Count, limits.MaxEntries));

        var known = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            if (IsUnsafePath(name))
                throw new SessionStorageException(StorageErrorCode.ArchiveUnsafePath,
                    new LocalizedText("storage.error.archiveUnsafePath", Printable(name)));
            // Folders and files inside folders are not part of the format: tolerated, never extracted.
            if (name.Contains('/') || name.Contains('\\')) continue;
            var canonical = Canonical(name);
            if (canonical is null) continue; // an unknown file from a newer version: ignored

            if (!known.TryAdd(canonical, entry))
                throw new SessionStorageException(StorageErrorCode.ArchiveDuplicateEntry,
                    new LocalizedText("storage.error.archiveDuplicateEntry", canonical));
            var limit = canonical == SessionFiles.Audio ? limits.MaxAudioEntryBytes
                : canonical == SessionFiles.Manifest ? Math.Min(limits.MaxJsonEntryBytes, ManifestSizeLimit)
                : canonical.EndsWith(".json", StringComparison.Ordinal) ? limits.MaxJsonEntryBytes
                : limits.MaxStreamEntryBytes;
            if (entry.Length > limit)
                throw new SessionStorageException(StorageErrorCode.ArchiveEntryTooLarge,
                    new LocalizedText("storage.error.archiveEntryTooLarge", canonical, StorageText.Megabytes(entry.Length), StorageText.Megabytes(limit)));
            if (entry.IsEncrypted) throw SessionStorageException.CorruptEntry(canonical);
            total += entry.Length;
            if (total > limits.MaxTotalBytes)
                throw new SessionStorageException(StorageErrorCode.ArchiveTooLarge,
                    new LocalizedText("storage.error.archiveTooLarge", StorageText.Megabytes(total), StorageText.Megabytes(limits.MaxTotalBytes)));
        }

        foreach (var required in SessionFiles.Required)
            if (!known.ContainsKey(required))
                throw new SessionStorageException(StorageErrorCode.ArchiveMissingEntry,
                    new LocalizedText("storage.error.archiveMissingEntry", required));
        return known;
    }

    /// <summary>
    /// True for names that try to leave the destination folder or are not plain relative paths: absolute or
    /// drive-qualified paths, ".." segments, alternate data streams, control characters.
    /// </summary>
    private static bool IsUnsafePath(string name)
    {
        if (name.Length == 0 || name[0] is '/' or '\\' || name.Contains(':')) return true;
        foreach (var c in name)
            if (c < ' ') return true;
        foreach (var segment in name.Split('/', '\\'))
            if (segment == "..") return true;
        return false;
    }

    private static string? Canonical(string name)
    {
        foreach (var known in SessionFiles.Required)
            if (string.Equals(name, known, StringComparison.OrdinalIgnoreCase)) return known;
        foreach (var known in SessionFiles.OptionalJson)
            if (string.Equals(name, known, StringComparison.OrdinalIgnoreCase)) return known;
        return string.Equals(name, SessionFiles.Audio, StringComparison.OrdinalIgnoreCase) ? SessionFiles.Audio : null;
    }

    private static string Printable(string name)
    {
        var builder = new StringBuilder(Math.Min(name.Length, 120));
        foreach (var c in name)
        {
            if (builder.Length >= 120) break;
            builder.Append(char.IsControl(c) ? '?' : c);
        }
        return builder.ToString();
    }

    private static SessionManifest ReadManifest(ZipArchiveEntry entry)
    {
        SessionManifest? manifest;
        try
        {
            var declared = (int)entry.Length; // bounded by ManifestSizeLimit in Validate
            var bytes = new byte[declared];
            using var source = entry.Open();
            var total = 0;
            while (total < declared)
            {
                var read = source.Read(bytes, total, declared - total);
                if (read <= 0) break;
                total += read;
            }
            if (total != declared || source.ReadByte() >= 0 || Crc32.Append(0, bytes) != entry.Crc32)
                throw SessionStorageException.CorruptEntry(SessionFiles.Manifest);
            manifest = SessionJson.DeserializeManifest(bytes);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw InvalidManifest(ex);
        }
        if (manifest is null || manifest.FormatVersion < 1) throw InvalidManifest(null);
        if (manifest.FormatVersion > AppInfo.SessionFormatVersion)
            throw new SessionStorageException(StorageErrorCode.ArchiveUnsupportedVersion,
                new LocalizedText("storage.error.archiveUnsupportedVersion", manifest.FormatVersion, AppInfo.SessionFormatVersion));
        return SessionStore.Sanitize(manifest, manifest.Id);

        static SessionStorageException InvalidManifest(Exception? inner) =>
            new(StorageErrorCode.ArchiveInvalidManifest, new LocalizedText("storage.error.archiveInvalidManifest"), inner);
    }

    private static void EnsureDiskSpace(string rootPath, long needed)
    {
        long available;
        try
        {
            var root = Path.GetPathRoot(rootPath);
            if (string.IsNullOrEmpty(root)) return;
            available = new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return; // network share or similar: the write itself will report a full disk
        }
        if (available < needed + DiskSpaceMargin)
            throw new SessionStorageException(StorageErrorCode.NotEnoughDiskSpace,
                new LocalizedText("storage.error.notEnoughDiskSpace", StorageText.Megabytes(needed + DiskSpaceMargin), StorageText.Megabytes(available)));
    }

    /// <summary>Unpacks one entry to a path chosen by us, refusing to write more than the entry declared.</summary>
    private static void Extract(ZipArchiveEntry entry, string name, string path, CancellationToken cancellationToken)
    {
        var declared = entry.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            using var source = entry.Open();
            using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferSize);
            long written = 0;
            uint checksum = 0;
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                written += read;
                if (written > declared) throw SessionStorageException.CorruptEntry(name); // lies about its size
                checksum = Crc32.Append(checksum, buffer.AsSpan(0, read));
                target.Write(buffer, 0, read);
            }
            if (written != declared || checksum != entry.Crc32) throw SessionStorageException.CorruptEntry(name);
        }
        catch (InvalidDataException ex)
        {
            throw SessionStorageException.CorruptEntry(name, ex);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private readonly record struct Content(RecordingSummary Summary, int SensorCount, AnalysisReport? Analysis);

    /// <summary>
    /// Checks that what was unpacked really is a session before it may enter the library: every stream readable, every
    /// time within a range that can be drawn, as many sensors as telemetry columns, every document of the right shape.
    /// </summary>
    private static Content ValidateExtracted(string directory, bool hasAudio, ILogger logger)
    {
        var streams = SessionSummary.ReadStreams(directory);
        foreach (var (file, sink, result) in streams)
        {
            if (result.Status == StreamStatus.UnsupportedVersion)
                throw new SessionStorageException(StorageErrorCode.ArchiveUnsupportedVersion,
                    new LocalizedText("storage.error.archiveUnsupportedVersion", file, AppInfo.SessionFormatVersion));
            if (!result.IsOk || sink.UnusableTimes > 0 || result.InvalidRecords > 1000 + result.Records / 10)
                throw SessionStorageException.CorruptEntry(file); // a crash damages the last moments of a stream, not most of it
            if (result.InvalidRecords > 0 || result.TrailingBytes > 0)
                logger.LogInformation("Import: {File} contains {Records} damaged records and {Bytes} trailing bytes, as a session recovered after a crash may",
                    file, result.InvalidRecords, result.TrailingBytes);
        }

        var sensors = Parse<SensorsDocument>(SessionFiles.Sensors) ?? throw SessionStorageException.CorruptEntry(SessionFiles.Sensors);
        if (sensors.Sensors.Count != ((TelemetryFormat.Summary)streams[3].Sink).SensorCount) throw SessionStorageException.CorruptEntry(SessionFiles.Sensors);
        if (Parse<EventsDocument>(SessionFiles.Events) is { } events && events.Events.Any(e => !SessionTime.IsUsable(e.Time)))
            throw SessionStorageException.CorruptEntry(SessionFiles.Events);
        if (Parse<SegmentsDocument>(SessionFiles.Segments) is { } segments &&
            segments.Segments.Any(s => !SessionTime.IsUsable(s.Start) || !SessionTime.IsUsable(s.End)))
            throw SessionStorageException.CorruptEntry(SessionFiles.Segments);
        if (Parse<AcousticMapInfo>(SessionFiles.Map) is { } map && map.Positions.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)))
            throw SessionStorageException.CorruptEntry(SessionFiles.Map);
        var analysis = Parse<AnalysisReport>(SessionFiles.Analysis);

        if (hasAudio)
        {
            try
            {
                using var reader = new WavReader(Path.Combine(directory, SessionFiles.Audio));
                if (reader.SampleRate > FeatureFormat.MaxSampleRate || !SessionTime.IsUsable(reader.DurationSeconds))
                    throw SessionStorageException.CorruptEntry(SessionFiles.Audio);
            }
            catch (InvalidDataException ex)
            {
                throw SessionStorageException.CorruptEntry(SessionFiles.Audio, ex);
            }
        }
        return new Content(SessionSummary.Scan(directory, streams, logger), sensors.Sensors.Count, analysis);

        T? Parse<T>(string name) where T : class
        {
            try
            {
                var value = SessionJson.ReadFile<T>(Path.Combine(directory, name));
                if (value is null && File.Exists(Path.Combine(directory, name))) throw SessionStorageException.CorruptEntry(name); // the JSON literal null
                return value;
            }
            catch (JsonException ex)
            {
                throw SessionStorageException.CorruptEntry(name, ex);
            }
        }
    }
    private static SessionStorageException NotAnArchive(Exception inner) =>
        new(StorageErrorCode.ArchiveNotValid, new LocalizedText("storage.error.archiveNotValid"), inner);
}
