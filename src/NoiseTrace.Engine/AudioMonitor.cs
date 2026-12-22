using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Audio;
using NoiseTrace.Core.Audio;
using NoiseTrace.Dsp;

namespace NoiseTrace.Engine;

/// <summary>Receives every captured block on the analysis thread. Must not block; samples are valid during the call only.</summary>
public interface IAudioConsumer
{
    void Process(in AudioBlock block);
}

/// <summary>
/// Runs one audio source and feeds it to the live analysers and any further consumers (recording, feature extraction).
/// <para>Threads: the capture thread only copies blocks into a bounded queue. One analysis thread takes them out and
/// calls <see cref="Meter"/>, <see cref="Spectrum"/> and the consumers in order. If analysis ever falls behind by two
/// seconds, whole blocks are dropped, counted in <see cref="DroppedBlocks"/> and marked as a discontinuity.</para>
/// <para>Start, stop and dispose are serialised and may be called from any thread.</para>
/// </summary>
public sealed class AudioMonitor : IAsyncDisposable
{
    private const int QueueSamples = 1 << 19; // 2.7 s at 192 kHz, 11 s at 48 kHz
    private static readonly AudioSourceStatus StoppedStatus = new() { State = AudioSourceState.Stopped };

    private readonly ILogger _log;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Lock _consumerGate = new();
    private IAudioConsumer[] _consumers = [];
    private Run? _run;
    private bool _disposed;

    public AudioMonitor(ILogger<AudioMonitor>? log = null) => _log = log ?? NullLogger<AudioMonitor>.Instance;

    /// <summary>Spectrum for the live display.</summary>
    public SpectrumAnalyzer Spectrum { get; } = new();

    public LevelMeter Meter { get; } = new();

    /// <summary>The running source, or null.</summary>
    public IAudioSource? Source => _run?.Source;

    /// <summary>True between a start and the matching stop, including while the source is recovering or faulted.</summary>
    public bool IsActive => _run is not null;

    /// <summary>Always the current state of the source, even when its notification has not been delivered yet.</summary>
    public AudioSourceStatus Status => Volatile.Read(ref _run)?.Source.Status ?? StoppedStatus;

    /// <summary>Blocks lost because analysis could not keep up (not device glitches; those are in <see cref="Status"/>).</summary>
    public long DroppedBlocks => _run?.Queue.DroppedBlocks ?? 0;

    /// <summary>Raised on any thread.</summary>
    public event Action<AudioSourceStatus>? StatusChanged;

    public void AddConsumer(IAudioConsumer consumer)
    {
        lock (_consumerGate) Volatile.Write(ref _consumers, [.. _consumers, consumer]);
    }

    /// <summary>After this returns the consumer may still be inside one last <see cref="IAudioConsumer.Process"/> call.</summary>
    public void RemoveConsumer(IAudioConsumer consumer)
    {
        lock (_consumerGate) Volatile.Write(ref _consumers, [.. _consumers.Where(c => !ReferenceEquals(c, consumer))]);
    }

    /// <summary>
    /// Stops the current source, if any, and starts the one the factory creates. Audio problems do not throw; they
    /// appear in <see cref="Status"/>. The monitor owns the source and disposes it.
    /// </summary>
    public async Task StartAsync(Func<IAudioSource> createSource, CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await StopCoreAsync().ConfigureAwait(false);
            Spectrum.Reset();
            Meter.Reset();

            var source = createSource();
            var run = new Run(source);
            run.BlockHandler = (in AudioBlock block) => run.Queue.TryEnqueue(block);
            // Sources deliver notifications asynchronously, so a late one may describe a state that has already passed.
            // It only serves as a signal here; the status itself is read from the source.
            run.StatusHandler = _ =>
            {
                if (ReferenceEquals(Volatile.Read(ref _run), run)) StatusChanged?.Invoke(Status);
            };
            source.BlockAvailable += run.BlockHandler;
            source.StatusChanged += run.StatusHandler;
            run.Worker = new Thread(() => Analyse(run))
            {
                IsBackground = true,
                Name = "NoiseTrace analysis",
                Priority = ThreadPriority.AboveNormal,
            };
            Volatile.Write(ref _run, run);
            run.Worker.Start();
            try
            {
                await source.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await StopCoreAsync().ConfigureAwait(false);
                throw;
            }
            StatusChanged?.Invoke(Status);
            _log.LogInformation("Audio started: {Kind}, {State}, {Format}", source.Device.Kind, source.Status.State, source.Status.Format);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        if (_run is not { } run) return;
        Volatile.Write(ref _run, null);
        run.Source.BlockAvailable -= run.BlockHandler;
        run.Source.StatusChanged -= run.StatusHandler;
        try
        {
            await run.Source.StopAsync().ConfigureAwait(false);
            await run.Source.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "Audio source did not stop cleanly");
        }
        run.StopRequested = true;
        run.Queue.WakeReader();
        if (Thread.CurrentThread != run.Worker && run.Worker!.Join(TimeSpan.FromSeconds(3))) run.Queue.Dispose();
        StatusChanged?.Invoke(StoppedStatus);
        _log.LogInformation("Audio stopped; {Dropped} blocks dropped by analysis", run.Queue.DroppedBlocks);
    }

    private void Analyse(Run run)
    {
        while (true)
        {
            if (!run.Queue.TryDequeue(out var block))
            {
                if (run.StopRequested) return;
                run.Queue.WaitForData(250);
                continue;
            }
            Meter.Process(block);
            Spectrum.Process(block);
            foreach (var consumer in Volatile.Read(ref _consumers))
            {
                try
                {
                    consumer.Process(block);
                }
                catch (Exception e)
                {
                    // One broken consumer must not take the live display down. It is removed so the log does not flood.
                    _log.LogError(e, "Audio consumer {Type} failed and was removed", consumer.GetType().Name);
                    RemoveConsumer(consumer);
                }
            }
        }
    }

    private sealed class Run(IAudioSource source)
    {
        public IAudioSource Source { get; } = source;
        public AudioBlockQueue Queue { get; } = new(QueueSamples);
        public AudioBlockHandler? BlockHandler;
        public Action<AudioSourceStatus>? StatusHandler;
        public Thread? Worker;
        public volatile bool StopRequested;
    }
}
