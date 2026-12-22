using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Simulation;

/// <summary>
/// Microphone of a <see cref="SimulatedPc"/>: 10 ms blocks, released when their last sample "has happened" on the
/// clock and stamped with the exact time of their first sample. Blocks are up to one OS timer tick (about 16 ms) late,
/// like those of a real device. Always <see cref="AudioSourceKind.Simulator"/> and <see cref="DataOrigin.Simulated"/>.
/// <para>A background thread renders and raises <see cref="PushAudioSource.BlockAvailable"/>; see
/// <see cref="PushAudioSource"/> for the threading rules. It allocates only when the scenario changes.</para>
/// </summary>
public sealed class SimulatedAudioSource : PushAudioSource
{
    /// <summary>When rendering is this late (suspend, debugger), the missed time is skipped instead of caught up.</summary>
    private const double MaxLagSeconds = 0.5;
    private const int MaxWaitMilliseconds = 50;
    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(5);

    private readonly SimulatedPc _pc;
    private readonly ManualResetEventSlim _wake = new(false, 0);
    private Thread? _thread;
    private SoundModel? _model;
    private int _generation = -1;
    private long _seed;
    private volatile bool _stopRequested;

    internal SimulatedAudioSource(SimulatedPc pc, int sampleRate) : base(Describe(pc, sampleRate), sampleRate, pc.Clock)
    {
        _pc = pc;
    }

    /// <inheritdoc />
    protected override Task OnStartAsync(CancellationToken cancellationToken)
    {
        if (!Join()) throw new InvalidOperationException("The previous run is still blocked inside a BlockAvailable subscriber.");
        _stopRequested = false;
        _wake.Reset();

        // Building the sound model takes a while the first time; do it before the clock of this run starts.
        var tick = _pc.CurrentTick();
        if (_pc.TryGetFrame(tick, out var frame)) SwitchModel(in frame);

        var format = new AudioFormat(SampleRate, 1, 32, true);
        UpdateStatus(s => s with
        {
            State = AudioSourceState.Running,
            Format = format,
            LatencyMs = 1000 * ScenarioEngine.TickSeconds,
            RawModeActive = IsProcessed(frame.Controls) ? Tristate.No : Tristate.Yes,
            SystemEffectsEnabled = IsProcessed(frame.Controls) ? Tristate.Yes : Tristate.No,
        });
        _thread = new Thread(Run) { IsBackground = true, Name = "NoiseTrace simulator audio", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override Task OnStopAsync()
    {
        _stopRequested = true;
        _wake.Set();
        Join();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override ValueTask OnDisposeAsync()
    {
        if (_thread is null) _wake.Dispose();
        return ValueTask.CompletedTask;
    }

    private void Run()
    {
        try
        {
            Render();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Fault(AudioIssue.Unknown, e.Message);
        }
    }

    private void Render()
    {
        var block = new float[SampleRate / ScenarioEngine.TickRate];
        var fading = new float[block.Length];
        var previous = default(LiveFrame);
        var processed = Status.SystemEffectsEnabled == Tristate.Yes;
        var expected = double.NaN;
        var tick = _pc.CurrentTick();
        while (!_stopRequested)
        {
            var wait = _pc.ClockOf(tick + 1) - Clock.Now;
            if (wait > 0)
            {
                // The stop signal doubles as the sleep primitive, so a stop request ends the wait at once.
                _wake.Wait(Math.Clamp((int)Math.Ceiling(wait * 1000), 1, MaxWaitMilliseconds));
                continue;
            }

            if (-wait > MaxLagSeconds || !_pc.TryGetFrame(tick + 1, out var frame))
            {
                tick = _pc.CurrentTick();
                continue;
            }

            var start = tick * ScenarioEngine.TickSeconds;
            if (frame.Generation == _generation)
            {
                _model!.Render(in frame.State, frame.Controls, start, block);
            }
            else
            {
                // Cross-fade from the old scenario, held at its last state, into the new one.
                var old = _model;
                SwitchModel(in frame);
                _model!.Render(in frame.State, frame.Controls, start, block);
                if (old is not null && previous.Scenario is not null)
                {
                    old.Render(in previous.State, frame.Controls, start, fading);
                    for (var i = 0; i < block.Length; i++)
                    {
                        var share = (i + 1f) / block.Length;
                        block[i] = block[i] * share + fading[i] * (1 - share);
                    }
                }
            }

            previous = frame;
            if (IsProcessed(frame.Controls) != processed)
            {
                processed = !processed;
                var now = processed;
                UpdateStatus(s => s with { SystemEffectsEnabled = now ? Tristate.Yes : Tristate.No, RawModeActive = now ? Tristate.No : Tristate.Yes });
            }

            var timestamp = _pc.ClockOf(tick);
            if (Math.Abs(timestamp - expected) > 0.001) MarkDiscontinuity(); // false for NaN, that is before the first block
            if (!Emit(block, timestamp)) return;
            expected = timestamp + ScenarioEngine.TickSeconds;
            tick++;
        }
    }

    private void SwitchModel(in LiveFrame frame)
    {
        if (frame.Generation == _generation && _model is not null) return;
        _model = new SoundModel(frame.Scenario, SampleRate, ++_seed);
        _generation = frame.Generation;
    }

    private bool Join()
    {
        var thread = _thread;
        if (thread is null) return true;
        if (thread == Thread.CurrentThread || !thread.Join(JoinTimeout)) return false;
        _thread = null;
        return true;
    }

    private static bool IsProcessed(SimulationControls? controls) => controls is { Processing: not MicrophoneProcessing.None };

    private static AudioDeviceInfo Describe(SimulatedPc pc, int sampleRate)
    {
        SoundModel.ValidateSampleRate(sampleRate);
        return new AudioDeviceInfo
        {
            Id = "simulator",
            Name = pc.MicrophoneName,
            Kind = AudioSourceKind.Simulator,
            Origin = DataOrigin.Simulated,
            MixFormat = new AudioFormat(sampleRate, 1, 32, true),
            SupportedSampleRates = [sampleRate],
            SupportsRawMode = Tristate.Yes,
            SystemEffectsEnabled = IsProcessed(pc.Controls) ? Tristate.Yes : Tristate.No,
        };
    }
}
