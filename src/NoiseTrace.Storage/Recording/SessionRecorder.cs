using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Storage.Formats;

namespace NoiseTrace.Storage.Recording;

/// <summary>Figures a finished recording contributes to its manifest.</summary>
internal readonly record struct RecordingSummary(double DurationSeconds, int EventCount, float? AverageLevelDb, float? PeakLevelDb);

/// <summary>Recorders that are alive in this process, keyed by session folder. Recovery never touches these.</summary>
internal static class LiveRecorders
{
    private static readonly ConcurrentDictionary<string, SessionRecorder> Live = new(StringComparer.OrdinalIgnoreCase);

    public static void Register(string directory, SessionRecorder recorder) => Live[Path.GetFullPath(directory)] = recorder;

    public static void Unregister(string directory, SessionRecorder recorder) =>
        Live.TryRemove(new KeyValuePair<string, SessionRecorder>(Path.GetFullPath(directory), recorder));

    public static bool IsLive(string directory) => Live.ContainsKey(Path.GetFullPath(directory));
}

/// <summary>
/// Append-only writer of one session.
/// <para><b>Threading.</b> Every Append*/Add*/Remove*/Set* method may be called from any thread and never waits
/// for the disk: it copies its argument into a pre-allocated bounded queue (holding a lock only for that copy)
/// and returns. One dedicated writer thread per recorder drains the queues about ten times a second, adds the
/// record checksums, writes the stream files and, at least every <see cref="SessionStoreOptions.FlushInterval"/>,
/// forces everything to disk (stream files, WAV header, events/segments/map). When a queue is full the data is
/// refused and counted in <see cref="Loss"/>; so is data whose time is not a usable number.</para>
/// </summary>
internal sealed class SessionRecorder : ISessionRecorder, ISessionRecorderDiagnostics
{
    private const int PhaseActive = 0;   // accepting data
    private const int PhaseStopping = 1; // completing or discarding: late appends are ignored
    private const int PhaseFaulted = 2;  // the writer failed: appends are counted as lost

    private const int CommandNone = 0;
    private const int CommandComplete = 1;
    private const int CommandDiscard = 2;
    private const int CommandAbort = 3;

    private const int EnvelopeOutRecords = 128;
    private static readonly TimeSpan DrainInterval = TimeSpan.FromMilliseconds(100);

    private readonly SessionStore _store;
    private readonly ILogger _logger;
    private readonly string _directory;
    private readonly int _bands;
    private readonly int _maxTones;
    private readonly int _bins;
    private readonly int _sensors;
    private readonly int _sampleRate;
    private readonly double _envelopeRate;
    private readonly SpectrogramSeries _quantizer;
    private readonly TimeSpan _flushInterval;
    private readonly bool _durable;
    private readonly int _timelineCapacity;

    private readonly RecordQueue _featureQueue;
    private readonly RecordQueue _spectrogramQueue;
    private readonly RecordQueue _telemetryQueue;
    private readonly EnvelopeQueue _envelopeQueue;
    private readonly AudioQueue? _audioQueue;
    private readonly ConcurrentQueue<TimelineEdit> _edits = new();
    private int _pendingEdits;
    private long _droppedEdits;
    private long _audioSamplesAppended;
    private long _audioLimitLoss;
    private long _durationBits;

    // Owned by the writer thread once it has started.
    private FileStream? _featureFile;
    private FileStream? _spectrogramFile;
    private FileStream? _envelopeFile;
    private FileStream? _telemetryFile;
    private FileStream? _wavStream;
    private WavWriter? _wav;
    private readonly byte[] _envelopeOut;
    private int _envelopeOutUsed;
    private readonly float[] _blockBroadband = new float[EnvelopeFormat.ValuesPerRecord];
    private readonly float[] _blockHighBand = new float[EnvelopeFormat.ValuesPerRecord];
    private int _blockCount;
    private double _blockStart;
    private readonly List<TimelineEvent> _events = [];
    private readonly List<SessionSegment> _segments = [];
    private AcousticMapInfo? _map;
    private bool _eventsDirty;
    private bool _segmentsDirty;
    private bool _mapDirty;
    private LevelAccumulator _levels;
    private RecorderLoss _reportedLoss;

    // Signalling between appenders, waiters and the writer thread.
    private readonly object _signal = new();
    private bool _signalled;
    private readonly object _drainSignal = new();
    private long _drainCycles;
    private bool _writerStopped;
    private TaskCompletionSource? _flushWaiter;
    private readonly TaskCompletionSource _writerExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;

    private readonly Lock _lifecycle = new();
    private int _phase;
    private int _command;
    private Task<SessionManifest>? _completion;
    private Task? _discard;
    private bool _aborted;
    private bool _started;
    private volatile Exception? _fault;
    private volatile bool _paused;

    /// <summary>Creates the stream files (headers already on disk) but does not start the writer thread yet.</summary>
    internal SessionRecorder(SessionStore store, Guid sessionId, string directory, AnalysisConfig analysis,
        int sensorCount, RecordingOptions recording, SessionStoreOptions options, ILogger logger)
    {
        _store = store;
        _logger = logger;
        _directory = directory;
        SessionId = sessionId;
        _bands = analysis.Bands.Count;
        _maxTones = analysis.MaxTones;
        _bins = analysis.SpectrogramBins;
        _sensors = sensorCount;
        _sampleRate = analysis.SampleRate;
        _envelopeRate = analysis.EnvelopeRate;
        _quantizer = new SpectrogramSeries
        {
            Bins = analysis.SpectrogramBins,
            MinHz = analysis.SpectrogramMinHz,
            MaxHz = analysis.NyquistHz,
            FloorDb = analysis.SpectrogramFloorDb,
            CeilingDb = analysis.SpectrogramCeilingDb,
        };
        var flushMs = Math.Clamp(options.FlushInterval.TotalMilliseconds, 50, 2000);
        _flushInterval = TimeSpan.FromMilliseconds(double.IsNaN(flushMs) ? 1000 : flushMs);
        _durable = options.DurableFlush;
        _timelineCapacity = Math.Max(options.TimelineQueueItems, 16);

        _featureQueue = new RecordQueue(FeatureFormat.RecordSize(_bands, _maxTones), options.FeatureQueueFrames);
        _spectrogramQueue = new RecordQueue(SpectrogramFormat.RecordSize(_bins), options.FeatureQueueFrames);
        _telemetryQueue = new RecordQueue(TelemetryFormat.RecordSize(_sensors), options.TelemetryQueueSamples);
        _envelopeQueue = new EnvelopeQueue(options.EnvelopeQueueValues);
        _envelopeOut = new byte[EnvelopeFormat.RecordSize(EnvelopeFormat.ValuesPerRecord) * EnvelopeOutRecords];
        HasAudio = recording.SaveAudio;

        try
        {
            _featureFile = CreateStream(SessionFiles.Features, FeatureFormat.BuildHeader(analysis));
            _spectrogramFile = CreateStream(SessionFiles.Spectrogram, SpectrogramFormat.BuildHeader(_quantizer));
            _envelopeFile = CreateStream(SessionFiles.Envelope, EnvelopeFormat.BuildHeader(_envelopeRate));
            _telemetryFile = CreateStream(SessionFiles.Telemetry, TelemetryFormat.BuildHeader(_sensors));
            if (recording.SaveAudio)
            {
                var seconds = double.IsFinite(options.AudioQueueSeconds) ? Math.Clamp(options.AudioQueueSeconds, 0.5, 60) : 4;
                _audioQueue = new AudioQueue((int)Math.Min(int.MaxValue / 8, (long)(_sampleRate * seconds)));
                _wavStream = OpenForAppend(SessionFiles.Audio);
                _wav = new WavWriter(_wavStream, _sampleRate, recording.AudioBitsPerSample, leaveOpen: true);
                _wav.Flush();
                _wavStream.Flush(flushToDisk: true);
            }
        }
        catch
        {
            CloseFiles(finalise: false);
            throw;
        }

        _thread = new Thread(WriterMain) { IsBackground = true, Name = "NoiseTrace session writer" };
    }

    public Guid SessionId { get; }

    /// <summary>Whether audio.wav is being written.</summary>
    internal bool HasAudio { get; }

    public double DurationSeconds => BitConverter.Int64BitsToDouble(Volatile.Read(ref _durationBits));

    public RecorderLoss Loss => new(
        _featureQueue.Dropped,
        _spectrogramQueue.Dropped,
        _envelopeQueue.Dropped,
        _telemetryQueue.Dropped,
        (_audioQueue?.Dropped ?? 0) + Volatile.Read(ref _audioLimitLoss),
        Volatile.Read(ref _droppedEdits));

    public Exception? Fault => _fault;

    public double QueueFill => Math.Max(
        Math.Max(_featureQueue.Fill, _spectrogramQueue.Fill),
        Math.Max(Math.Max(_envelopeQueue.Fill, _telemetryQueue.Fill), _audioQueue?.Fill ?? 0));

    public event Action<RecorderLoss>? LossChanged;

    internal void Start()
    {
        LiveRecorders.Register(_directory, this);
        _started = true;
        _thread.Start();
    }

    /// <summary>Undoes a recorder whose session could not be registered: closes the files, writes nothing.</summary>
    internal void AbortCreation()
    {
        if (_started)
        {
            SimulateCrash();
            return;
        }
        Volatile.Write(ref _phase, PhaseStopping);
        CloseFiles(finalise: false);
        LiveRecorders.Unregister(_directory, this);
    }

    // ------------------------------------------------------------------ appending (any thread, never blocks on I/O)

    public void AppendAudio(ReadOnlySpan<float> samples)
    {
        if (_audioQueue is null || samples.IsEmpty) return;
        var phase = Volatile.Read(ref _phase);
        if (phase != PhaseActive)
        {
            if (phase == PhaseFaulted) _audioQueue.CountDropped(samples.Length);
            return;
        }
        var wake = _audioQueue.Append(samples);
        NoteTime(Interlocked.Add(ref _audioSamplesAppended, samples.Length) / (double)_sampleRate);
        if (wake) Wake();
    }

    public void AppendSilence(long samples)
    {
        if (_audioQueue is null || samples <= 0 || Volatile.Read(ref _phase) != PhaseActive) return;
        _audioQueue.AppendSilence(samples);
        NoteTime(Interlocked.Add(ref _audioSamplesAppended, samples) / (double)_sampleRate);
    }

    public void AppendFeature(FeatureFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var phase = Volatile.Read(ref _phase);
        if (phase != PhaseActive)
        {
            if (phase == PhaseFaulted) _featureQueue.CountDropped(1);
            return;
        }
        if (!SessionTime.IsUsable(frame.Time))
        {
            _featureQueue.CountDropped(1);
            return;
        }
        bool wake;
        lock (_featureQueue.Gate)
        {
            var record = _featureQueue.ReserveLocked(out wake);
            if (!record.IsEmpty) FeatureFormat.Encode(frame, record, _bands, _maxTones);
        }
        NoteTime(frame.Time);
        if (wake) Wake();
    }

    public void AppendSpectrogramColumn(double time, ReadOnlySpan<float> db)
    {
        var phase = Volatile.Read(ref _phase);
        if (phase != PhaseActive)
        {
            if (phase == PhaseFaulted) _spectrogramQueue.CountDropped(1);
            return;
        }
        if (db.Length != _bins || !SessionTime.IsUsable(time))
        {
            // A column with the wrong number of rows or no time cannot be stored without inventing or discarding data.
            _spectrogramQueue.CountDropped(1);
            return;
        }
        bool wake;
        lock (_spectrogramQueue.Gate)
        {
            var record = _spectrogramQueue.ReserveLocked(out wake);
            if (!record.IsEmpty)
            {
                BinaryPrimitives.WriteDoubleLittleEndian(record, time);
                var data = record.Slice(SpectrogramFormat.DataOffset, db.Length);
                var quantizer = _quantizer;
                for (var i = 0; i < db.Length; i++) data[i] = quantizer.DbToByte(db[i]);
            }
        }
        NoteTime(time);
        if (wake) Wake();
    }

    public void AppendEnvelope(double startTime, ReadOnlySpan<float> broadband, ReadOnlySpan<float> highBand)
    {
        var count = Math.Min(broadband.Length, highBand.Length);
        var unmatched = Math.Max(broadband.Length, highBand.Length) - count;
        var phase = Volatile.Read(ref _phase);
        if (phase != PhaseActive)
        {
            if (phase == PhaseFaulted) _envelopeQueue.CountDropped(count + unmatched);
            return;
        }
        // The two arrays describe the same instants; values without a partner cannot be stored.
        if (unmatched > 0) _envelopeQueue.CountDropped(unmatched);
        if (count == 0) return;
        if (!SessionTime.IsUsable(startTime))
        {
            _envelopeQueue.CountDropped(count);
            return;
        }
        var wake = _envelopeQueue.Append(startTime, broadband[..count], highBand[..count]);
        NoteTime(startTime + count / _envelopeRate);
        if (wake) Wake();
    }

    public void AppendTelemetry(TelemetrySample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var phase = Volatile.Read(ref _phase);
        if (phase != PhaseActive)
        {
            if (phase == PhaseFaulted) _telemetryQueue.CountDropped(1);
            return;
        }
        if (!SessionTime.IsUsable(sample.Time))
        {
            _telemetryQueue.CountDropped(1);
            return;
        }
        bool wake;
        lock (_telemetryQueue.Gate)
        {
            var record = _telemetryQueue.ReserveLocked(out wake);
            if (!record.IsEmpty) TelemetryFormat.Encode(sample, record, _sensors);
        }
        NoteTime(sample.Time);
        if (wake) Wake();
    }

    public void AddEvent(TimelineEvent timelineEvent)
    {
        ArgumentNullException.ThrowIfNull(timelineEvent);
        if (!SessionTime.IsUsable(timelineEvent.Time)) Interlocked.Increment(ref _droppedEdits);
        else Enqueue(new TimelineEdit(TimelineEditKind.AddEvent, timelineEvent, default, null, null));
    }

    public void RemoveEvent(Guid eventId) =>
        Enqueue(new TimelineEdit(TimelineEditKind.RemoveEvent, null, eventId, null, null));

    public void AddSegment(SessionSegment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (!SessionTime.IsUsable(segment.Start) || !SessionTime.IsUsable(segment.End)) Interlocked.Increment(ref _droppedEdits);
        else Enqueue(new TimelineEdit(TimelineEditKind.AddSegment, null, default, segment, null));
    }

    public void SetMap(AcousticMapInfo map)
    {
        ArgumentNullException.ThrowIfNull(map);
        Enqueue(new TimelineEdit(TimelineEditKind.SetMap, null, default, null, map));
    }

    private void Enqueue(in TimelineEdit edit)
    {
        var phase = Volatile.Read(ref _phase);
        if (phase != PhaseActive)
        {
            if (phase == PhaseFaulted) Interlocked.Increment(ref _droppedEdits);
            return;
        }
        if (Interlocked.Increment(ref _pendingEdits) > _timelineCapacity)
        {
            Interlocked.Decrement(ref _pendingEdits);
            Interlocked.Increment(ref _droppedEdits);
            Wake();
            return;
        }
        _edits.Enqueue(edit);
    }

    private void NoteTime(double time)
    {
        if (!(time > 0) || double.IsPositiveInfinity(time)) return; // also rejects NaN
        var bits = BitConverter.DoubleToInt64Bits(time);
        while (true)
        {
            var current = Volatile.Read(ref _durationBits);
            if (time <= BitConverter.Int64BitsToDouble(current)) return;
            if (Interlocked.CompareExchange(ref _durationBits, bits, current) == current) return;
        }
    }

    private void Wake()
    {
        lock (_signal)
        {
            if (_signalled) return;
            _signalled = true;
            Monitor.Pulse(_signal);
        }
    }

    // ------------------------------------------------------------------ diagnostics and back-pressure

    public bool WaitForDrain(TimeSpan timeout)
    {
        var infinite = timeout == Timeout.InfiniteTimeSpan;
        var deadline = Stopwatch.GetTimestamp() + (long)(Math.Max(timeout.TotalSeconds, 0) * Stopwatch.Frequency);
        lock (_drainSignal)
        {
            // A cycle that is already running may have emptied some queues before the caller's data arrived,
            // so wait for two cycle boundaries.
            var target = _drainCycles + 2;
            while (_drainCycles < target && !_writerStopped)
            {
                var wait = DrainInterval;
                if (!infinite)
                {
                    var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
                    if (remaining <= TimeSpan.Zero) return false;
                    if (remaining < wait) wait = remaining;
                }
                Wake();
                Monitor.Wait(_drainSignal, wait);
            }
            return true;
        }
    }

    public Task FlushAsync()
    {
        var waiter = Volatile.Read(ref _flushWaiter);
        if (waiter is null)
        {
            var created = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiter = Interlocked.CompareExchange(ref _flushWaiter, created, null) ?? created;
        }
        if (_writerExited.Task.IsCompleted) CompleteFlushWaiter(Interlocked.Exchange(ref _flushWaiter, null));
        Wake();
        return waiter.Task;
    }

    private void CompleteFlushWaiter(TaskCompletionSource? waiter)
    {
        if (waiter is null) return;
        if (_fault is { } fault) waiter.TrySetException(fault);
        else waiter.TrySetResult();
    }

    // ------------------------------------------------------------------ lifecycle

    public Task<SessionManifest> CompleteAsync(string? name = null, string? notes = null)
    {
        Task<SessionManifest> task;
        lock (_lifecycle)
        {
            if (_completion is not null) return _completion;
            if (_discard is not null || _aborted)
                throw new InvalidOperationException("The recording was discarded and cannot be completed.");
            Interlocked.CompareExchange(ref _phase, PhaseStopping, PhaseActive);
            Volatile.Write(ref _command, CommandComplete);
            task = _completion = FinishAsync(name, notes);
        }
        Wake();
        return task;
    }

    private async Task<SessionManifest> FinishAsync(string? name, string? notes)
    {
        // Always continue on the thread pool: this method is entered while _lifecycle is held.
        await _writerExited.Task.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            return _store.CompleteRecording(this, name, notes);
        }
        finally
        {
            Release();
        }
    }

    public Task DiscardAsync()
    {
        Task task;
        lock (_lifecycle)
        {
            if (_discard is not null) return _discard;
            if (_completion is not null)
                throw new InvalidOperationException("The recording was already completed; delete the session instead.");
            if (_aborted) return Task.CompletedTask;
            Volatile.Write(ref _phase, PhaseStopping);
            Volatile.Write(ref _command, CommandDiscard);
            task = _discard = DiscardCoreAsync();
        }
        Wake();
        return task;
    }

    private async Task DiscardCoreAsync()
    {
        await _writerExited.Task.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            _store.DiscardRecording(this);
        }
        finally
        {
            Release();
        }
    }

    /// <summary>
    /// Completes the recording if neither <see cref="CompleteAsync"/> nor <see cref="DiscardAsync"/> was called, so
    /// that leaving an <c>await using</c> block can never lose recorded data.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        Task? pending;
        lock (_lifecycle) pending = (Task?)_completion ?? _discard;
        if (pending is null)
        {
            try
            {
                pending = CompleteAsync();
            }
            catch (InvalidOperationException)
            {
                lock (_lifecycle) pending = _discard; // discarded or aborted in the meantime
            }
        }
        if (pending is null) return;
        try
        {
            await pending.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SessionStorageException)
        {
            // Whoever awaited CompleteAsync/DiscardAsync has seen this already. If nobody did, the session stays in
            // the Recording state on disk and is finalised by RecoverInterrupted at the next start.
            _logger.LogError(ex, "Closing session {SessionId} failed", SessionId);
        }
    }

    /// <summary>Figures for the manifest. Valid once the writer thread has exited.</summary>
    internal RecordingSummary GetSummary() =>
        new(DurationSeconds, _events.Count, _levels.AverageDb, _levels.PeakDb);

    private void Release()
    {
        LiveRecorders.Unregister(_directory, this);
        _store.Forget(this);
    }

    /// <summary>
    /// Test hook: stops the writer thread on the spot, as a killed process would. Nothing that is still queued is
    /// written, nothing is flushed, the WAV header and the manifest are left as they are.
    /// </summary>
    internal void SimulateCrash()
    {
        lock (_lifecycle)
        {
            _aborted = true;
            Volatile.Write(ref _phase, PhaseStopping);
            Volatile.Write(ref _command, CommandAbort);
        }
        Wake();
        _writerExited.Task.GetAwaiter().GetResult();
        Release();
    }

    /// <summary>Test hook: while paused the writer thread leaves the queues alone (commands are still obeyed).</summary>
    internal void SetWriterPaused(bool paused)
    {
        _paused = paused;
        if (!paused) Wake();
    }

    // ------------------------------------------------------------------ writer thread

    private void WriterMain()
    {
        var command = CommandNone;
        try
        {
            var lastFlush = Stopwatch.GetTimestamp();
            while (true)
            {
                lock (_signal)
                {
                    if (!_signalled) Monitor.Wait(_signal, DrainInterval);
                    _signalled = false;
                }
                command = Volatile.Read(ref _command);
                if (command is CommandDiscard or CommandAbort) break;
                if (_paused && command == CommandNone) continue;

                // Taken before the queues are emptied, so everything appended before FlushAsync returned is covered.
                var flushWaiter = Interlocked.Exchange(ref _flushWaiter, null);
                try
                {
                    Drain();
                    if (command == CommandComplete)
                    {
                        Drain(); // appends that were in flight when the stop was requested
                        Flush(final: true);
                        flushWaiter?.TrySetResult();
                        break;
                    }
                    if (flushWaiter is not null || Stopwatch.GetElapsedTime(lastFlush) >= _flushInterval)
                    {
                        Flush();
                        lastFlush = Stopwatch.GetTimestamp();
                        flushWaiter?.TrySetResult();
                    }
                }
                catch (Exception ex)
                {
                    flushWaiter?.TrySetException(ex);
                    throw;
                }
                PublishDrainCycle();
                ReportLoss();
            }
        }
        catch (Exception ex)
        {
            // Disk full, device removed, access revoked ... The recorder must not take the process down: it
            // remembers the error, counts everything from here on as lost and lets the owner finalise what is on disk.
            _fault = ex;
            Interlocked.CompareExchange(ref _phase, PhaseFaulted, PhaseActive);
            _logger.LogError(ex, "The writer of session {SessionId} stopped after an I/O error", SessionId);
        }
        finally
        {
            CloseFiles(finalise: command == CommandComplete && _fault is null);
            lock (_drainSignal)
            {
                _writerStopped = true;
                Monitor.PulseAll(_drainSignal);
            }
            // Exit first, waiter second: FlushAsync does it the other way round, so one of the two sees the other.
            _writerExited.TrySetResult();
            CompleteFlushWaiter(Interlocked.Exchange(ref _flushWaiter, null));
            ReportLoss();
        }
    }

    private void Drain()
    {
        var features = _featureQueue.Swap();
        if (!features.IsEmpty)
        {
            var size = _featureQueue.RecordSize;
            for (var offset = 0; offset < features.Length; offset += size)
            {
                var record = features.Slice(offset, size);
                _levels.Add(
                    BinaryPrimitives.ReadSingleLittleEndian(record[FeatureFormat.RmsOffset..]),
                    BinaryPrimitives.ReadSingleLittleEndian(record[FeatureFormat.PeakOffset..]));
                RecordStream.Seal(record);
            }
            _featureFile!.Write(features);
        }

        var columns = _spectrogramQueue.Swap();
        if (!columns.IsEmpty)
        {
            RecordStream.SealAll(columns, _spectrogramQueue.RecordSize);
            _spectrogramFile!.Write(columns);
        }

        var samples = _telemetryQueue.Swap();
        if (!samples.IsEmpty)
        {
            RecordStream.SealAll(samples, _telemetryQueue.RecordSize);
            _telemetryFile!.Write(samples);
        }

        DrainEnvelope();
        DrainAudio();
        while (_edits.TryDequeue(out var edit))
        {
            Interlocked.Decrement(ref _pendingEdits);
            Apply(edit);
        }
    }

    private void DrainEnvelope()
    {
        var segments = _envelopeQueue.Swap();
        while (!segments.IsEmpty)
        {
            var start = BinaryPrimitives.ReadDoubleLittleEndian(segments);
            var count = BinaryPrimitives.ReadInt32LittleEndian(segments[8..]);
            var broadband = segments.Slice(EnvelopeQueue.SegmentHeaderSize, 4 * count);
            var highBand = segments.Slice(EnvelopeQueue.SegmentHeaderSize + 4 * count, 4 * count);
            AddEnvelope(start, broadband, highBand, count);
            segments = segments[(EnvelopeQueue.SegmentHeaderSize + 8 * count)..];
        }
        WriteEnvelopeOut();
    }

    private void AddEnvelope(double start, ReadOnlySpan<byte> broadband, ReadOnlySpan<byte> highBand, int count)
    {
        if (_blockCount > 0)
        {
            // Not the continuation of the open block: close it so the next one records its own start time and the
            // gap stays visible to readers.
            var expected = _blockStart + _blockCount / _envelopeRate;
            if (Math.Abs(start - expected) > 0.5 / _envelopeRate) EmitEnvelopeBlock();
        }

        var offset = 0;
        while (offset < count)
        {
            if (_blockCount == 0) _blockStart = start + offset / _envelopeRate;
            var take = Math.Min(count - offset, EnvelopeFormat.ValuesPerRecord - _blockCount);
            broadband.Slice(4 * offset, 4 * take).CopyTo(MemoryMarshal.AsBytes(_blockBroadband.AsSpan(_blockCount, take)));
            highBand.Slice(4 * offset, 4 * take).CopyTo(MemoryMarshal.AsBytes(_blockHighBand.AsSpan(_blockCount, take)));
            _blockCount += take;
            offset += take;
            if (_blockCount == EnvelopeFormat.ValuesPerRecord) EmitEnvelopeBlock();
        }
    }

    private void EmitEnvelopeBlock()
    {
        if (_blockCount == 0) return;
        var size = EnvelopeFormat.RecordSize(EnvelopeFormat.ValuesPerRecord);
        if (_envelopeOutUsed + size > _envelopeOut.Length) WriteEnvelopeOut();
        var record = _envelopeOut.AsSpan(_envelopeOutUsed, size);
        EnvelopeFormat.Encode(record, _blockStart, _blockBroadband.AsSpan(0, _blockCount), _blockHighBand.AsSpan(0, _blockCount));
        RecordStream.Seal(record);
        _envelopeOutUsed += size;
        _blockCount = 0;
    }

    private void WriteEnvelopeOut()
    {
        if (_envelopeOutUsed == 0) return;
        _envelopeFile!.Write(_envelopeOut, 0, _envelopeOutUsed);
        _envelopeOutUsed = 0;
    }

    private void DrainAudio()
    {
        if (_audioQueue is null || _wav is null) return;
        var samples = _audioQueue.Swap(out var silences, out var gap);
        var done = 0;
        foreach (var (at, count) in silences)
        {
            WriteSamples(samples[done..at]);
            _wav.WriteSilence(count);
            done = at;
        }
        WriteSamples(samples[done..]);
        if (gap <= 0) return;

        // The queue overflowed here. Pad with silence so later audio stays aligned with the session clock, and
        // mark the place: the loss is in the counters and on the timeline, never hidden.
        var position = _wav.SamplesWritten / (double)_sampleRate;
        _wav.WriteSilence(gap);
        _events.Add(new TimelineEvent { Time = position, Kind = EventKind.DataGap, Origin = EventOrigin.Automatic });
        _eventsDirty = true;
    }

    private void WriteSamples(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty) return;
        var before = _wav!.SamplesWritten;
        _wav.Write(samples);
        var refused = samples.Length - (_wav.SamplesWritten - before); // plain RIFF is full at 4 GiB
        if (refused > 0) Interlocked.Add(ref _audioLimitLoss, refused);
    }

    private void Apply(in TimelineEdit edit)
    {
        switch (edit.Kind)
        {
            case TimelineEditKind.AddEvent:
                var added = edit.Event!;
                var existing = _events.FindIndex(e => e.Id == added.Id);
                if (existing >= 0) _events[existing] = added;
                else _events.Add(added);
                _eventsDirty = true;
                break;
            case TimelineEditKind.RemoveEvent:
                var id = edit.EventId;
                if (_events.RemoveAll(e => e.Id == id) > 0) _eventsDirty = true;
                break;
            case TimelineEditKind.AddSegment:
                var segment = edit.Segment!;
                var index = _segments.FindIndex(s => s.Id == segment.Id);
                if (index >= 0) _segments[index] = segment;
                else _segments.Add(segment);
                _segmentsDirty = true;
                break;
            case TimelineEditKind.SetMap:
                _map = edit.Map;
                _mapDirty = true;
                break;
        }
    }

    /// <summary>Forces everything received so far onto the disk.</summary>
    private void Flush(bool final = false)
    {
        EmitEnvelopeBlock(); // a partly filled block must survive a crash as well
        WriteEnvelopeOut();
        _featureFile!.Flush(_durable);
        _spectrogramFile!.Flush(_durable);
        _envelopeFile!.Flush(_durable);
        _telemetryFile!.Flush(_durable);
        if (_wav is not null)
        {
            _wav.Flush(); // rewrites the RIFF sizes: the file is a valid WAV up to here
            _wavStream!.Flush(_durable);
        }

        if (_eventsDirty)
            _eventsDirty = !WriteDocument(SessionFiles.Events, new EventsDocument { Events = [.. _events.OrderBy(e => e.Time)] }, final);
        if (_segmentsDirty)
            _segmentsDirty = !WriteDocument(SessionFiles.Segments, new SegmentsDocument { Segments = [.. _segments.OrderBy(s => s.Start)] }, final);
        if (_mapDirty && _map is not null)
            _mapDirty = !WriteDocument(SessionFiles.Map, _map, final);
    }

    /// <summary>
    /// Replaces one of the small JSON files. Unlike the streams these are opened anew every time, so another program
    /// (virus scanner, backup) can be in the way for a moment. That must not end the recording: the document stays
    /// marked as changed and the next flush tries again. The last flush insists for some seconds and then reports the
    /// failure.
    /// </summary>
    private bool WriteDocument<T>(string name, T document, bool final)
    {
        for (var remaining = final ? 8 : 1; ; remaining--)
        {
            try
            {
                AtomicFile.WriteAllBytes(Path.Combine(_directory, name), SessionJson.Serialize(document), _durable);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (remaining > 1) continue;
                if (final) throw;
                _logger.LogWarning(ex, "{File} of session {SessionId} could not be written; trying again at the next flush", name, SessionId);
                return false;
            }
        }
    }

    private void PublishDrainCycle()
    {
        lock (_drainSignal)
        {
            _drainCycles++;
            Monitor.PulseAll(_drainSignal);
        }
    }

    private void ReportLoss()
    {
        var loss = Loss;
        if (loss == _reportedLoss) return;
        _reportedLoss = loss;
        try
        {
            LossChanged?.Invoke(loss);
        }
        catch (Exception ex)
        {
            // A subscriber's bug must not stop the recording.
            _logger.LogError(ex, "A LossChanged handler threw");
        }
    }

    private FileStream CreateStream(string name, byte[] header)
    {
        var stream = OpenForAppend(name);
        try
        {
            stream.Write(header);
            stream.Flush(flushToDisk: true);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens a new file for exclusive writing. Readers may open it concurrently; a second writer cannot, which
    /// is also how another process recognises that this session is being recorded.
    /// </summary>
    private FileStream OpenForAppend(string name) => new(Path.Combine(_directory, name), new FileStreamOptions
    {
        Mode = FileMode.CreateNew,
        Access = FileAccess.Write,
        Share = FileShare.Read,
        BufferSize = 0, // writes are already batched; nothing may linger in a managed buffer
        Options = FileOptions.SequentialScan,
    });

    private void CloseFiles(bool finalise)
    {
        if (_wav is not null && finalise)
        {
            try
            {
                _wav.Dispose(); // final RIFF sizes
                _wavStream?.Flush(flushToDisk: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                _logger.LogWarning(ex, "Finalising audio.wav of session {SessionId} failed", SessionId);
            }
        }
        _wav = null;
        Close(ref _featureFile);
        Close(ref _spectrogramFile);
        Close(ref _envelopeFile);
        Close(ref _telemetryFile);
        Close(ref _wavStream);

        void Close(ref FileStream? stream)
        {
            try
            {
                stream?.Dispose();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Closing a stream of session {SessionId} failed", SessionId);
            }
            stream = null;
        }
    }

    private enum TimelineEditKind { AddEvent, RemoveEvent, AddSegment, SetMap }

    private readonly record struct TimelineEdit(TimelineEditKind Kind, TimelineEvent? Event, Guid EventId,
        SessionSegment? Segment, AcousticMapInfo? Map);
}
