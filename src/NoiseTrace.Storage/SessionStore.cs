using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Storage.Formats;
using NoiseTrace.Storage.Recording;

namespace NoiseTrace.Storage;

/// <summary>
/// The local session library: one folder per session below <see cref="RootPath"/> plus <c>library.db</c>, a SQLite
/// cache of the manifests. The folders are the truth; the index is rebuilt from them whenever it is missing,
/// corrupt or out of date. The on-disk format is specified in docs/SESSION_FORMAT.md.
/// <para><b>Threading.</b> Every member is thread-safe. Index access and manifest updates are serialised by one
/// internal lock that is never held while session data is read, exported or imported. <see cref="LibraryChanged"/>
/// is raised after the lock is released, on whichever thread made the change (for a finished recording that is a
/// thread-pool thread), so UI subscribers must marshal to their own thread.</para>
/// </summary>
public sealed class SessionStore : ISessionStore
{
    private readonly Lock _gate = new();
    private readonly SessionStoreOptions _options;
    private readonly ILogger _logger;
    private readonly string _indexPath;
    private readonly ConcurrentDictionary<Guid, SessionRecorder> _recorders = new();
    private LibraryIndex? _index;
    private IReadOnlyList<SessionManifest>? _list;
    private Dictionary<Guid, SessionManifest>? _byId;
    private int _disposed;

    /// <summary>Opens (creating it if necessary) the library in <paramref name="rootPath"/>.</summary>
    /// <param name="rootPath">Folder of the library, e.g. <c>AppPaths.DefaultSessionDirectory</c>.</param>
    /// <param name="options">Tuning; null = defaults.</param>
    /// <param name="logger">Receives warnings about damaged files and index rebuilds; null = none.</param>
    public SessionStore(string rootPath, SessionStoreOptions? options = null, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        RootPath = Path.GetFullPath(rootPath);
        _options = options ?? new SessionStoreOptions();
        _logger = logger ?? NullLogger.Instance;
        Directory.CreateDirectory(RootPath);
        _indexPath = Path.Combine(RootPath, SessionFiles.Index);
        RemoveLeftovers();
        lock (_gate)
        {
            OpenIndexLocked();
            SynchronizeIndexLocked(allowRebuild: true);
        }
    }

    public string RootPath { get; }

    public event Action? LibraryChanged;

    internal ILogger Logger => _logger;

    internal SessionStoreOptions StoreOptions => _options;

    /// <summary>Folder of a session (it need not exist).</summary>
    public string GetSessionDirectory(Guid id) => Path.Combine(RootPath, SessionFiles.FolderName(id));

    /// <summary>True while a recorder of this store is writing the session.</summary>
    public bool IsRecording(Guid id) => _recorders.ContainsKey(id);

    // ------------------------------------------------------------------ recording

    /// <summary>
    /// Creates the session folder and returns its recorder. The returned object also implements
    /// <see cref="ISessionRecorderDiagnostics"/>. The manifest is stored with <see cref="SessionState.Recording"/>;
    /// its format version, sensor count and audio flag are set here, and creation time and app version are filled
    /// in when left empty.
    /// </summary>
    /// <exception cref="SessionStorageException">A session with this id already exists.</exception>
    public ISessionRecorder BeginSession(SessionManifest manifest, AnalysisConfig analysis,
        IReadOnlyList<SensorDescriptor> sensors, RecordingOptions options)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(options);
        ThrowIfDisposed();
        ValidateRecordingArguments(manifest, analysis, sensors, options);

        var id = manifest.Id;
        var directory = GetSessionDirectory(id);
        var initial = manifest with
        {
            FormatVersion = AppInfo.SessionFormatVersion,
            State = SessionState.Recording,
            HasAudio = options.SaveAudio,
            SensorCount = sensors.Count,
            CreatedUtc = manifest.CreatedUtc == default ? DateTimeOffset.UtcNow : manifest.CreatedUtc,
            AppVersion = string.IsNullOrEmpty(manifest.AppVersion) ? AppInfo.Version : manifest.AppVersion,
            Audio = manifest.Audio.SampleRate > 0 ? manifest.Audio : manifest.Audio with { SampleRate = analysis.SampleRate },
            SizeBytes = 0,
        };

        SessionRecorder? recorder = null;
        lock (_gate)
        {
            if (Directory.Exists(directory))
                throw new SessionStorageException(StorageErrorCode.SessionAlreadyExists,
                    new LocalizedText("storage.error.sessionAlreadyExists", id.ToString("D")));
            Directory.CreateDirectory(directory);
            try
            {
                AtomicFile.WriteAllBytes(Path.Combine(directory, SessionFiles.Sensors),
                    SessionJson.Serialize(new SensorsDocument { Sensors = [.. sensors] }));
                recorder = new SessionRecorder(this, id, directory, analysis, sensors.Count, options, _options, _logger);
                // The manifest is written last: a folder without one is not a session.
                WriteManifestLocked(initial);
                _recorders[id] = recorder;
                recorder.Start();
            }
            catch
            {
                if (recorder is not null)
                {
                    _recorders.TryRemove(id, out _);
                    recorder.AbortCreation();
                }
                AtomicFile.TryDeleteDirectory(directory);
                RemoveFromIndexLocked(id);
                throw;
            }
        }
        RaiseLibraryChanged();
        return recorder;
    }

    private static void ValidateRecordingArguments(SessionManifest manifest, AnalysisConfig analysis,
        IReadOnlyList<SensorDescriptor> sensors, RecordingOptions options)
    {
        if (manifest.Id == Guid.Empty) throw new ArgumentException("The manifest needs a non-empty id.", nameof(manifest));

        if (analysis.Bands.Count > FeatureFormat.MaxBands)
            throw new ArgumentException($"At most {FeatureFormat.MaxBands} bands can be stored.", nameof(analysis));
        if (analysis.MaxTones is < 0 or > FeatureFormat.MaxTonesLimit)
            throw new ArgumentException($"MaxTones must be 0..{FeatureFormat.MaxTonesLimit}.", nameof(analysis));
        if (analysis.SpectrogramBins is < 1 or > SpectrogramFormat.MaxBins)
            throw new ArgumentException($"SpectrogramBins must be 1..{SpectrogramFormat.MaxBins}.", nameof(analysis));
        if (!FeatureFormat.IsUsable(analysis))
            throw new ArgumentException("The analysis configuration has sizes, rates, frequencies or levels that make no sense.", nameof(analysis));
        if (sensors.Count > TelemetryFormat.MaxSensors)
            throw new ArgumentException($"At most {TelemetryFormat.MaxSensors} sensors can be stored.", nameof(sensors));
        if (options.SaveAudio && options.AudioBitsPerSample is not (16 or 24 or 32))
            throw new ArgumentException("AudioBitsPerSample must be 16, 24 or 32.", nameof(options));
    }

    /// <summary>Called by a recorder on a thread-pool thread once its writer thread has closed the files.</summary>
    internal SessionManifest CompleteRecording(SessionRecorder recorder, string? name, string? notes)
    {
        var directory = GetSessionDirectory(recorder.SessionId);
        // After a writer failure the in-memory figures describe data that never reached the disk: measure the files.
        var summary = recorder.Fault is null ? recorder.GetSummary() : SessionSummary.Scan(directory, _logger);
        return MutateManifest(recorder.SessionId, (manifest, _) => manifest with
        {
            State = SessionState.Complete,
            Name = name ?? manifest.Name,
            Notes = notes ?? manifest.Notes,
            DurationSeconds = summary.DurationSeconds,
            EventCount = summary.EventCount,
            AverageLevelDb = summary.AverageLevelDb,
            PeakLevelDb = summary.PeakLevelDb,
        });
    }

    internal void DiscardRecording(SessionRecorder recorder)
    {
        lock (_gate)
        {
            DeleteSessionFolder(GetSessionDirectory(recorder.SessionId));
            RemoveFromIndexLocked(recorder.SessionId);
        }
        RaiseLibraryChanged();
    }

    internal void Forget(SessionRecorder recorder) =>
        _recorders.TryRemove(new KeyValuePair<Guid, SessionRecorder>(recorder.SessionId, recorder));

    // ------------------------------------------------------------------ reading

    public IReadOnlyList<SessionManifest> List()
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            EnsureListLocked();
            return _list!;
        }
    }

    public SessionManifest? GetManifest(Guid id)
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            EnsureListLocked();
            return _byId!.GetValueOrDefault(id);
        }
    }

    /// <summary>
    /// Loads a session into memory. Works on a session that is still being recorded (returns what has been
    /// written so far). Stream files that are missing or unreadable yield null / empty series and a log entry;
    /// damaged records at the end of a stream are skipped.
    /// </summary>
    /// <exception cref="SessionStorageException">The session does not exist, its manifest is unreadable, or a stream is too large for memory.</exception>
    public SessionData Load(Guid id)
    {
        ThrowIfDisposed();
        var directory = GetSessionDirectory(id);
        var manifest = ReadManifestStrict(id);
        var sensors = ReadOptionalJson<SensorsDocument>(directory, SessionFiles.Sensors)?.Sensors ?? [];
        sensors = [.. sensors.Where(s => s is not null)];

        var features = new FeatureFormat.Loader();
        Report(id, SessionFiles.Features, RecordStream.Read(Path.Combine(directory, SessionFiles.Features), RecordStream.FeaturesKind, features));
        var spectrogram = new SpectrogramFormat.Loader();
        Report(id, SessionFiles.Spectrogram, RecordStream.Read(Path.Combine(directory, SessionFiles.Spectrogram), RecordStream.SpectrogramKind, spectrogram));
        var envelope = new EnvelopeFormat.Loader();
        Report(id, SessionFiles.Envelope, RecordStream.Read(Path.Combine(directory, SessionFiles.Envelope), RecordStream.EnvelopeKind, envelope));
        if (envelope.SkippedValues > 0)
            _logger.LogInformation("Session {SessionId}: {Values} envelope values do not fit the even time spacing and were left out", id, envelope.SkippedValues);
        var telemetry = new TelemetryFormat.Loader();
        var telemetryRead = RecordStream.Read(Path.Combine(directory, SessionFiles.Telemetry), RecordStream.TelemetryKind, telemetry);
        Report(id, SessionFiles.Telemetry, telemetryRead);

        TelemetrySeries series;
        if (telemetryRead.IsOk && telemetry.SensorCount == sensors.Count)
        {
            series = new TelemetrySeries { Sensors = sensors, Time = telemetry.Time, Values = telemetry.Values };
        }
        else
        {
            if (telemetryRead.IsOk)
                _logger.LogWarning("Session {SessionId}: telemetry.bin holds {Columns} sensors but sensors.json describes {Described}; telemetry was not loaded",
                    id, telemetry.SensorCount, sensors.Count);
            // Columns that cannot be attributed to a sensor are not data anybody could interpret.
            var empty = new float[sensors.Count][];
            Array.Fill(empty, Array.Empty<float>());
            series = new TelemetrySeries { Sensors = sensors, Time = [], Values = empty };
        }

        var audioPath = Path.Combine(directory, SessionFiles.Audio);
        return new SessionData
        {
            Manifest = manifest,
            Features = features.Build(),
            Spectrogram = spectrogram.Build(),
            Envelope = envelope.Build(),
            Telemetry = series,
            Events = ReadOptionalJson<EventsDocument>(directory, SessionFiles.Events)?.Events ?? [],
            Segments = ReadOptionalJson<SegmentsDocument>(directory, SessionFiles.Segments)?.Segments ?? [],
            Map = ReadOptionalJson<AcousticMapInfo>(directory, SessionFiles.Map),
            Analysis = ReadOptionalJson<AnalysisReport>(directory, SessionFiles.Analysis),
            AudioPath = manifest.HasAudio && File.Exists(audioPath) ? audioPath : null,
        };
    }

    private void Report(Guid id, string file, StreamReadResult result)
    {
        switch (result.Status)
        {
            case StreamStatus.TooLarge:
                throw SessionStorageException.TooLarge(file);
            case StreamStatus.Ok:
                if (result.InvalidRecords > 0 || result.TrailingBytes > 0)
                    _logger.LogInformation("Session {SessionId}: ignored {Records} damaged records and {Bytes} trailing bytes in {File}",
                        id, result.InvalidRecords, result.TrailingBytes, file);
                break;
            default:
                _logger.LogWarning("Session {SessionId}: {File} could not be read ({Status})", id, file, result.Status);
                break;
        }
    }

    public long GetTotalSizeBytes()
    {
        ThrowIfDisposed();
        return AtomicFile.DirectorySize(RootPath);
    }

    // ------------------------------------------------------------------ editing

    public void SaveAnalysis(Guid id, AnalysisReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        ThrowIfDisposed();
        var bytes = SessionJson.Serialize(report, indented: false);
        MutateManifest(id, (manifest, directory) =>
        {
            AtomicFile.WriteAllBytes(Path.Combine(directory, SessionFiles.Analysis), bytes);
            return manifest with
            {
                FindingCount = report.Findings.Count,
                Headline = report.Headline is { IsEmpty: false } headline ? headline : null,
            };
        });
    }

    public void UpdateDetails(Guid id, string name, string notes, IReadOnlyList<string>? tags = null)
    {
        ThrowIfDisposed();
        MutateManifest(id, (manifest, _) => manifest with
        {
            Name = name ?? "",
            Notes = notes ?? "",
            Tags = tags is null ? manifest.Tags : [.. tags],
        });
    }

    /// <summary>
    /// Replaces the user markers of a finished session: every stored event with <see cref="EventOrigin.User"/> is
    /// removed and the user-origin events of <paramref name="events"/> take their place. Automatic and
    /// guided-test markers are facts of the recording and are kept as stored (entries of that kind in
    /// <paramref name="events"/> are ignored), so passing either the full list or only the user markers works.
    /// </summary>
    /// <exception cref="SessionStorageException">The session is still being recorded (use the recorder's AddEvent / RemoveEvent).</exception>
    public void SaveEvents(Guid id, IReadOnlyList<TimelineEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Any(e => !SessionTime.IsUsable(e.Time))) throw new ArgumentException("Every event needs a time within the session.", nameof(events));
        ThrowIfDisposed();
        MutateManifest(id, (manifest, directory) =>
        {
            if (IsLive(id)) throw SessionStorageException.Busy();
            var stored = ReadOptionalJson<EventsDocument>(directory, SessionFiles.Events)?.Events ?? [];
            var merged = new Dictionary<Guid, TimelineEvent>();
            foreach (var e in stored)
                if (e.Origin != EventOrigin.User) merged[e.Id] = e;
            foreach (var e in events)
                if (e is { Origin: EventOrigin.User }) merged[e.Id] = e;
            var document = new EventsDocument { Events = [.. merged.Values.OrderBy(e => e.Time)] };
            AtomicFile.WriteAllBytes(Path.Combine(directory, SessionFiles.Events), SessionJson.Serialize(document));
            return manifest with { EventCount = document.Events.Count };
        });
    }

    /// <summary>Deletes a session. Unknown ids are ignored.</summary>
    /// <exception cref="SessionStorageException">
    /// The session is being recorded (use the recorder's DiscardAsync), or one of its files is open (playback, export).
    /// Nothing has been deleted in either case.
    /// </exception>
    public void Delete(Guid id)
    {
        ThrowIfDisposed();
        var directory = GetSessionDirectory(id);
        bool changed;
        lock (_gate)
        {
            if (IsLive(id)) throw SessionStorageException.Busy();
            EnsureListLocked();
            changed = Directory.Exists(directory) || _byId!.ContainsKey(id);
            DeleteSessionFolder(directory);
            RemoveFromIndexLocked(id);
        }
        if (changed) RaiseLibraryChanged();
    }

    /// <summary>
    /// Renames the folder before deleting it, so that a session disappears in one step: a file in use or a crash
    /// half-way can never leave a session that is listed but has lost part of its data.
    /// </summary>
    private void DeleteSessionFolder(string directory)
    {
        if (!Directory.Exists(directory)) return;
        var discarded = Path.Combine(RootPath, SessionFiles.DeletedFolderPrefix + Guid.NewGuid().ToString("N"));
        try
        {
            AtomicFile.MoveDirectory(directory, discarded);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SessionStorageException(StorageErrorCode.SessionInUse, new LocalizedText("storage.error.sessionInUse"), ex);
        }
        if (!AtomicFile.TryDeleteDirectory(discarded))
            _logger.LogWarning("The deleted session folder {Directory} is still in use; it is removed at the next start", discarded);
    }

    // ------------------------------------------------------------------ export / import

    /// <summary>
    /// Writes a .ntsession archive. The file appears at <paramref name="destinationPath"/> only when it is
    /// complete (an existing file is replaced); redaction affects the archive only, never the library.
    /// </summary>
    /// <exception cref="SessionStorageException">Unknown session, a session that is still recording, or a damaged one.</exception>
    public Task ExportAsync(Guid id, string destinationPath, SessionExportOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(options);
        ThrowIfDisposed();
        return Task.Run(() => SessionArchive.Export(this, id, destinationPath, options, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Imports a .ntsession archive after validating it (see <see cref="SessionImportLimits"/>). Nothing is added
    /// to the library unless the whole archive passes. The session keeps its <see cref="DataOrigin"/>; it receives
    /// a new id when its own id is already present.
    /// </summary>
    /// <exception cref="SessionStorageException">The archive was rejected; <see cref="SessionStorageException.Code"/> says why.</exception>
    public Task<Guid> ImportAsync(string sourcePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ThrowIfDisposed();
        return Task.Run(() => SessionArchive.Import(this, sourcePath, _options.ImportLimits, cancellationToken), cancellationToken);
    }

    /// <summary>Moves a fully validated import folder into the library under a free id.</summary>
    internal Guid CommitImport(string temporaryDirectory, SessionManifest manifest)
    {
        Guid id;
        lock (_gate)
        {
            id = manifest.Id;
            while (id == Guid.Empty || Directory.Exists(GetSessionDirectory(id))) id = Guid.NewGuid();
            var directory = GetSessionDirectory(id);
            Directory.Move(temporaryDirectory, directory);
            try
            {
                WriteManifestLocked(manifest with { Id = id });
            }
            catch
            {
                AtomicFile.TryDeleteDirectory(directory);
                RemoveFromIndexLocked(id);
                throw;
            }
        }
        RaiseLibraryChanged();
        return id;
    }

    // ------------------------------------------------------------------ recovery

    /// <summary>
    /// Finalises sessions whose manifest still says <see cref="SessionState.Recording"/> although nobody is
    /// writing them: not a recorder in this process, and no other process holding the stream files open for
    /// writing. Duration, level figures, event count and size are measured from what is on disk and the state
    /// becomes <see cref="SessionState.Recovered"/>. Data files are not modified. An interrupted import of a sound file is
    /// deleted instead.
    /// </summary>
    public IReadOnlyList<Guid> RecoverInterrupted()
    {
        ThrowIfDisposed();
        var recovered = new List<Guid>();
        foreach (var listed in List())
        {
            if (listed.State != SessionState.Recording) continue;
            var id = listed.Id;
            var directory = GetSessionDirectory(id);
            if (IsLive(id) || IsOpenForWritingElsewhere(directory)) continue;
            try
            {
                if (listed.Kind == SessionKind.ImportedAudio)
                {
                    // Half of an imported file helps nobody, and the file itself is still there.
                    Delete(id);
                    continue;
                }
                var summary = SessionSummary.Scan(directory, _logger);
                var finalised = false;
                MutateManifest(id, (manifest, dir) =>
                {
                    if (manifest.State != SessionState.Recording) return manifest; // the index was behind
                    foreach (var leftover in Directory.EnumerateFiles(dir, "*" + AtomicFile.TempSuffix))
                        AtomicFile.TryDelete(leftover);
                    finalised = true;
                    return manifest with
                    {
                        State = SessionState.Recovered,
                        DurationSeconds = summary.DurationSeconds,
                        EventCount = summary.EventCount,
                        AverageLevelDb = summary.AverageLevelDb,
                        PeakLevelDb = summary.PeakLevelDb,
                        HasAudio = manifest.HasAudio && File.Exists(Path.Combine(dir, SessionFiles.Audio)),
                    };
                }, notify: false);
                if (finalised) recovered.Add(id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SessionStorageException)
            {
                _logger.LogWarning(ex, "Session {SessionId} could not be recovered", id);
            }
        }
        if (recovered.Count > 0) RaiseLibraryChanged();
        return recovered;
    }

    private bool IsLive(Guid id) => _recorders.ContainsKey(id) || LiveRecorders.IsLive(GetSessionDirectory(id));

    /// <summary>
    /// A recorder keeps its stream files open for writing and lets others only read, so asking for write access
    /// fails exactly while some process is still recording into the folder.
    /// </summary>
    private static bool IsOpenForWritingElsewhere(string directory)
    {
        try
        {
            using var probe = new FileStream(Path.Combine(directory, SessionFiles.Features), FileMode.Open,
                FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    // ------------------------------------------------------------------ index maintenance

    /// <summary>Discards library.db and rebuilds it from the session folders ("rescan library").</summary>
    public void RebuildIndex()
    {
        ThrowIfDisposed();
        lock (_gate) RebuildIndexLocked();
        RaiseLibraryChanged();
    }

    private static bool IsIndexFailure(Exception ex) =>
        ex is SqliteException or InvalidDataException or IOException or UnauthorizedAccessException;

    private void OpenIndexLocked()
    {
        _index?.Dispose();
        _index = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                _index = LibraryIndex.Open(_indexPath);
                return;
            }
            catch (Exception ex) when (IsIndexFailure(ex))
            {
                _logger.LogWarning(ex, "The library index is unusable and will be rebuilt from the session folders");
                DeleteIndexFiles();
            }
        }
        // Read-only folder, or the file is locked by something else. The library still works, just slower.
        _logger.LogError("The library index could not be created; sessions are listed straight from their folders");
    }

    private void DeleteIndexFiles()
    {
        AtomicFile.TryDelete(_indexPath);
        AtomicFile.TryDelete(_indexPath + "-wal");
        AtomicFile.TryDelete(_indexPath + "-shm");
    }

    private void RebuildIndexLocked()
    {
        _index?.Dispose();
        _index = null;
        DeleteIndexFiles();
        OpenIndexLocked();
        SynchronizeIndexLocked(allowRebuild: false);
    }

    /// <summary>Brings the index in line with the folders: new and changed manifests are re-read, vanished ones removed.</summary>
    private void SynchronizeIndexLocked(bool allowRebuild)
    {
        InvalidateLocked();
        if (_index is null) return;
        try
        {
            var known = new Dictionary<Guid, IndexRow>();
            foreach (var row in _index.ReadAll()) known[row.Id] = row;

            var upserts = new List<IndexRow>();
            var removals = new List<Guid>();
            foreach (var (id, directory) in EnumerateSessionFolders())
            {
                var info = new FileInfo(Path.Combine(directory, SessionFiles.Manifest));
                if (!info.Exists) continue;
                var wasKnown = known.Remove(id, out var row);
                if (wasKnown && row.ManifestTicks == info.LastWriteTimeUtc.Ticks && row.ManifestLength == info.Length) continue;
                var manifest = TryReadManifest(id);
                if (manifest is not null) upserts.Add(ToRow(manifest, info));
                else if (wasKnown) removals.Add(id);
            }
            removals.AddRange(known.Keys); // rows whose folder or manifest is gone
            _index.Apply(upserts, removals);
        }
        catch (Exception ex) when (IsIndexFailure(ex))
        {
            _logger.LogWarning(ex, "Synchronising the library index failed");
            if (allowRebuild)
            {
                RebuildIndexLocked();
            }
            else
            {
                _index?.Dispose();
                _index = null;
            }
        }
    }

    private IEnumerable<(Guid Id, string Directory)> EnumerateSessionFolders()
    {
        IEnumerable<string> directories;
        try
        {
            directories = Directory.EnumerateDirectories(RootPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The library folder cannot be listed");
            yield break;
        }
        foreach (var directory in directories)
            if (Guid.TryParseExact(Path.GetFileName(directory), "D", out var id) && id != Guid.Empty)
                yield return (id, directory);
    }

    private static IndexRow ToRow(SessionManifest manifest, FileInfo manifestFile) => new(
        manifest.Id,
        manifest.CreatedUtc.ToUnixTimeMilliseconds(),
        JsonSerializer.Serialize(manifest, SessionJson.CompactOptions),
        manifestFile.LastWriteTimeUtc.Ticks,
        manifestFile.Length);

    private void InvalidateLocked()
    {
        _list = null;
        _byId = null;
    }

    private void EnsureListLocked()
    {
        if (_list is not null) return;
        List<SessionManifest>? manifests = null;
        if (_index is not null)
        {
            try
            {
                manifests = ParseRows(_index.ReadAll());
            }
            catch (Exception ex) when (IsIndexFailure(ex) || ex is JsonException)
            {
                _logger.LogWarning(ex, "Reading the library index failed; rebuilding it");
                RebuildIndexLocked();
                if (_index is not null)
                {
                    try
                    {
                        manifests = ParseRows(_index.ReadAll());
                    }
                    catch (Exception again) when (IsIndexFailure(again) || again is JsonException)
                    {
                        _logger.LogError(again, "The rebuilt library index is unusable as well");
                        _index.Dispose();
                        _index = null;
                    }
                }
            }
        }

        if (manifests is null)
        {
            // No usable index: list straight from the folders.
            manifests = [];
            foreach (var (id, _) in EnumerateSessionFolders())
                if (TryReadManifest(id) is { } manifest) manifests.Add(manifest);
            manifests.Sort((a, b) =>
            {
                var byTime = b.CreatedUtc.CompareTo(a.CreatedUtc);
                return byTime != 0 ? byTime : a.Id.CompareTo(b.Id);
            });
        }

        var byId = new Dictionary<Guid, SessionManifest>(manifests.Count);
        foreach (var manifest in manifests) byId[manifest.Id] = manifest;
        _byId = byId;
        _list = manifests.AsReadOnly();
    }

    private static List<SessionManifest> ParseRows(List<IndexRow> rows)
    {
        var manifests = new List<SessionManifest>(rows.Count);
        foreach (var row in rows)
        {
            var manifest = JsonSerializer.Deserialize<SessionManifest>(row.ManifestJson, SessionJson.CompactOptions)
                           ?? throw new JsonException("Empty manifest in the index.");
            manifests.Add(Sanitize(manifest, row.Id));
        }
        return manifests;
    }

    private void RemoveFromIndexLocked(Guid id)
    {
        InvalidateLocked();
        if (_index is null) return;
        try
        {
            _index.Remove(id);
        }
        catch (Exception ex) when (IsIndexFailure(ex))
        {
            _logger.LogWarning(ex, "Updating the library index failed; rebuilding it");
            RebuildIndexLocked();
        }
    }

    // ------------------------------------------------------------------ manifests

    /// <summary>The manifest as stored in the session folder, or null when it is missing or unreadable.</summary>
    private SessionManifest? TryReadManifest(Guid id)
    {
        try
        {
            var manifest = SessionJson.ReadManifestFile(Path.Combine(GetSessionDirectory(id), SessionFiles.Manifest));
            return manifest is null ? null : Sanitize(manifest, id);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Session {SessionId}: manifest.json is unreadable; the session is not listed", id);
            return null;
        }
    }

    /// <exception cref="SessionStorageException">Missing or unreadable manifest.</exception>
    internal SessionManifest ReadManifestStrict(Guid id)
    {
        SessionManifest? manifest;
        try
        {
            manifest = SessionJson.ReadManifestFile(Path.Combine(GetSessionDirectory(id), SessionFiles.Manifest));
        }
        catch (JsonException ex)
        {
            throw SessionStorageException.Damaged(SessionFiles.Manifest, ex);
        }
        return manifest is null ? throw SessionStorageException.NotFound(id) : Sanitize(manifest, id);
    }

    /// <summary>
    /// Guards against hand-edited or foreign manifests: the folder name decides the id, explicit JSON nulls never
    /// reach members that are declared non-null, and times that no session can have become 0.
    /// </summary>
    internal static SessionManifest Sanitize(SessionManifest manifest, Guid id) => manifest with
    {
        Id = id,
        Name = manifest.Name ?? "",
        Notes = manifest.Notes ?? "",
        AppVersion = manifest.AppVersion ?? "",
        Audio = manifest.Audio is null
            ? new AudioCaptureSummary()
            : manifest.Audio with { DeviceName = manifest.Audio.DeviceName ?? "", Format = manifest.Audio.Format ?? "" },
        DurationSeconds = manifest.DurationSeconds is >= 0 and <= SessionTime.Max ? manifest.DurationSeconds : 0,
        TelemetryIntervalSeconds = manifest.TelemetryIntervalSeconds is >= 0 and <= SessionTime.Max ? manifest.TelemetryIntervalSeconds : 0,
        Tags = manifest.Tags is null ? [] : [.. manifest.Tags.Where(tag => tag is not null)],
        Remarks = manifest.Remarks is null ? [] : [.. manifest.Remarks.Where(remark => remark is not null)],
        Machine = manifest.Machine is null
            ? null
            : manifest.Machine with { GpuNames = manifest.Machine.GpuNames is null ? [] : [.. manifest.Machine.GpuNames.Where(n => n is not null)] },
    };

    /// <summary>Reads an optional JSON part of a session; a damaged file counts as absent and is logged.</summary>
    internal T? ReadOptionalJson<T>(string directory, string file) where T : class
    {
        try
        {
            return SessionJson.ReadFile<T>(Path.Combine(directory, file));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "{File} in {Directory} is unreadable and was ignored", file, directory);
            return null;
        }
    }

    /// <summary>
    /// Read-modify-write of a manifest under the store lock: the copy on disk is the starting point, the result
    /// replaces it atomically and the index follows. <paramref name="change"/> receives the session folder and may
    /// write other files of the session first.
    /// </summary>
    private SessionManifest MutateManifest(Guid id, Func<SessionManifest, string, SessionManifest> change, bool notify = true)
    {
        SessionManifest updated;
        lock (_gate)
        {
            var current = ReadManifestStrict(id);
            updated = WriteManifestLocked(change(current, GetSessionDirectory(id)));
        }
        if (notify) RaiseLibraryChanged();
        return updated;
    }

    /// <summary>Stores the manifest (temp file + rename) with an up-to-date size, then updates the index.</summary>
    private SessionManifest WriteManifestLocked(SessionManifest manifest)
    {
        var directory = GetSessionDirectory(manifest.Id);
        var path = Path.Combine(directory, SessionFiles.Manifest);
        if (manifest.State != SessionState.Recording)
        {
            // The size includes the manifest itself, whose length depends on the number being written: measure once.
            var data = AtomicFile.DirectorySize(directory, file =>
                !file.Name.Equals(SessionFiles.Manifest, StringComparison.OrdinalIgnoreCase) &&
                !file.Name.EndsWith(AtomicFile.TempSuffix, StringComparison.OrdinalIgnoreCase));
            manifest = manifest with { SizeBytes = data };
            manifest = manifest with { SizeBytes = data + SessionJson.Serialize(manifest).Length };
        }
        AtomicFile.WriteAllBytes(path, SessionJson.Serialize(manifest));

        InvalidateLocked();
        if (_index is not null)
        {
            try
            {
                _index.Upsert(ToRow(manifest, new FileInfo(path)));
            }
            catch (Exception ex) when (IsIndexFailure(ex))
            {
                _logger.LogWarning(ex, "Updating the library index failed; rebuilding it");
                RebuildIndexLocked();
            }
        }
        return manifest;
    }

    // ------------------------------------------------------------------ housekeeping

    /// <summary>
    /// Removes what a crash can leave in the library folder: deleted sessions that were still in use, scratch folders
    /// of imports (after a day, another process may be importing) and sessions that never got a manifest or a single
    /// record (after an hour). Folders that hold data are never touched.
    /// </summary>
    private void RemoveLeftovers()
    {
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(RootPath, SessionFiles.DeletedFolderPrefix + "*"))
                AtomicFile.TryDeleteDirectory(directory);
            foreach (var directory in Directory.EnumerateDirectories(RootPath, SessionFiles.ImportFolderPrefix + "*"))
                if (Directory.GetLastWriteTimeUtc(directory) < DateTime.UtcNow.AddDays(-1))
                    AtomicFile.TryDeleteDirectory(directory);
            foreach (var (id, directory) in EnumerateSessionFolders())
            {
                if (File.Exists(Path.Combine(directory, SessionFiles.Manifest))) continue;
                if (Directory.GetLastWriteTimeUtc(directory) >= DateTime.UtcNow.AddHours(-1)) continue;
                if (HoldsNoData(directory)) AtomicFile.TryDeleteDirectory(directory);
                else _logger.LogWarning("Session {SessionId} has no manifest.json and is not listed; its data was left in place", id);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Leftovers in the library folder could not be cleaned up");
        }
    }

    /// <summary>True when the folder contains nothing but what a recorder writes before the first record.</summary>
    private static bool HoldsNoData(string directory)
    {
        if (Directory.EnumerateDirectories(directory).Any()) return false;
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            var name = Path.GetFileName(path);
            if (name.EndsWith(AtomicFile.TempSuffix, StringComparison.Ordinal) || name == SessionFiles.Sensors) continue;
            if (name == SessionFiles.Audio ? new FileInfo(path).Length <= 44 : RecordStream.HasNoRecords(path, name)) continue;
            return false;
        }
        return true;
    }
    private void RaiseLibraryChanged()
    {
        try
        {
            LibraryChanged?.Invoke();
        }
        catch (Exception ex)
        {
            // The change is already on disk; a failing subscriber must not turn it into a failed save.
            _logger.LogError(ex, "A LibraryChanged handler threw");
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    /// <summary>
    /// Completes recordings that are still running (blocking until their data is on disk) and closes the index.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        foreach (var recorder in _recorders.Values.ToArray())
        {
            try
            {
                recorder.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SessionStorageException or InvalidOperationException)
            {
                _logger.LogError(ex, "Closing session {SessionId} while disposing the store failed", recorder.SessionId);
            }
        }
        lock (_gate)
        {
            _index?.Dispose();
            _index = null;
            InvalidateLocked();
        }
    }
}

/// <summary>Measures a session folder: what recovery, import and completion after a writer failure put in the manifest.</summary>
internal static class SessionSummary
{
    /// <summary>One measured stream file.</summary>
    internal readonly record struct Stream(string File, SummarySink Sink, StreamReadResult Result);

    /// <summary>Reads all records of the four streams, in the order features, spectrogram, envelope, telemetry.</summary>
    public static Stream[] ReadStreams(string directory)
    {
        return
        [
            Read(SessionFiles.Features, RecordStream.FeaturesKind, new FeatureFormat.Summary()),
            Read(SessionFiles.Spectrogram, RecordStream.SpectrogramKind, new SpectrogramFormat.Summary()),
            Read(SessionFiles.Envelope, RecordStream.EnvelopeKind, new EnvelopeFormat.Summary()),
            Read(SessionFiles.Telemetry, RecordStream.TelemetryKind, new TelemetryFormat.Summary()),
        ];

        Stream Read(string file, uint kind, SummarySink sink) => new(file, sink, RecordStream.Read(Path.Combine(directory, file), kind, sink));
    }

    public static RecordingSummary Scan(string directory, ILogger logger) => Scan(directory, ReadStreams(directory), logger);

    public static RecordingSummary Scan(string directory, Stream[] streams, ILogger logger)
    {
        var duration = streams.Max(s => s.Sink.LastTime);
        var audio = Path.Combine(directory, SessionFiles.Audio);
        if (File.Exists(audio))
        {
            try
            {
                using var reader = new WavReader(audio);
                duration = Math.Max(duration, reader.DurationSeconds);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "audio.wav in {Directory} is unreadable", directory);
            }
        }

        var events = 0;
        try
        {
            events = SessionJson.ReadFile<EventsDocument>(Path.Combine(directory, SessionFiles.Events))?.Events.Count ?? 0;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "events.json in {Directory} is unreadable", directory);
        }
        var levels = ((FeatureFormat.Summary)streams[0].Sink).Levels;
        return new RecordingSummary(duration, events, levels.AverageDb, levels.PeakDb);
    }
}