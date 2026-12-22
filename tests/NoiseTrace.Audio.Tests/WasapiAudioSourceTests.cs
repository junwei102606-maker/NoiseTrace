using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Tests;

/// <summary>The capture supervisor against a scripted audio system: everything that cannot be provoked on real hardware.</summary>
public sealed class WasapiAudioSourceTests
{
    private static readonly CaptureTiming Fast = new()
    {
        MonitorTick = TimeSpan.FromMilliseconds(5),
        StatusRefresh = TimeSpan.FromMilliseconds(20),
        StallTimeout = TimeSpan.FromMilliseconds(150),
        StableAfter = TimeSpan.FromSeconds(5),
        DefaultDeviceDebounce = TimeSpan.FromMilliseconds(30),
        DeviceSettle = TimeSpan.FromMilliseconds(5),
        DeviceRecheck = TimeSpan.FromSeconds(30),
        BackoffSteps = [TimeSpan.FromMilliseconds(5)],
        MaxAttempts = 3,
        OpenTimeout = TimeSpan.FromMilliseconds(300),
    };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Running_status_describes_the_negotiated_stream()
    {
        var system = new FakeAudioSystem("mic-a");
        await using var source = Create(system);
        var recorder = new BlockLog(source);
        await source.StartAsync(Cancellation);
        await recorder.WaitForBlocks(5);

        Assert.Equal(AudioSourceState.Running, source.Status.State);
        Assert.Equal(AudioIssue.None, source.Status.Issue);
        Assert.Equal(new AudioFormat(48000, 2, 32, true), source.Status.Format);
        Assert.Equal(Tristate.Yes, source.Status.RawModeActive);
        Assert.Equal(0.5f, source.Status.EndpointVolume);
        Assert.Equal(48000, source.SampleRate);
        Assert.Equal("mic-a", source.Device.Id);
        Assert.Equal(AudioBlockFlags.None, recorder.Blocks.First().Flags);
        await source.StopAsync();
        Assert.Equal(AudioSourceState.Stopped, source.Status.State);
        Assert.All(system.Streams, s => Assert.True(s.IsDisposed));
    }

    [Theory]
    [InlineData(HResults.AUDCLNT_E_DEVICE_INVALIDATED)]
    [InlineData(HResults.AUDCLNT_E_SERVICE_NOT_RUNNING)]
    [InlineData(HResults.AUDCLNT_E_RESOURCES_INVALIDATED)]
    public async Task Stream_error_leads_to_reopening_with_a_discontinuity(int hresult)
    {
        var system = new FakeAudioSystem("mic-a");
        await using var source = Create(system);
        var states = Record(source);
        var recorder = new BlockLog(source);
        await source.StartAsync(Cancellation);
        await recorder.WaitForBlocks(3);
        system.SampleRate = 44100; // the user changed the default format, which is what invalidates a stream
        system.Streams.Last().Fail(hresult);
        await Until(() => source.Status is { State: AudioSourceState.Running, Reconnects: 1 });
        await recorder.WaitForBlocks(recorder.Blocks.Count + 3);

        Assert.Equal([AudioSourceState.Starting, AudioSourceState.Running, AudioSourceState.Recovering, AudioSourceState.Running], Distinct(states));
        Assert.Equal(44100, source.SampleRate);
        var first = recorder.Blocks.First(b => b.Rate == 44100);
        Assert.True((first.Flags & AudioBlockFlags.Discontinuity) != 0);
        Assert.Single(recorder.Blocks, b => (b.Flags & AudioBlockFlags.Discontinuity) != 0);
        Assert.Equal(0, source.Status.Glitches); // a reconnect is not a glitch
        AssertIndicesRunOn(recorder);
    }

    [Fact]
    public async Task Access_denial_faults_without_retrying()
    {
        var system = new FakeAudioSystem("mic-a") { OpenError = () => new COMException("denied", HResults.E_ACCESSDENIED) };
        await using var source = Create(system);
        await source.StartAsync(Cancellation);
        Assert.Equal(AudioSourceState.Faulted, source.Status.State);
        Assert.Equal(AudioIssue.PermissionDenied, source.Status.Issue);
        Assert.Contains("0x80070005", source.Status.Detail);
        await Task.Delay(100, Cancellation);
        Assert.Equal(1, system.OpenCalls);

        // The user flips the switch and presses start again.
        system.OpenError = null;
        await source.StartAsync(Cancellation);
        Assert.Equal(AudioSourceState.Running, source.Status.State);
        Assert.Equal(AudioIssue.None, source.Status.Issue);
    }

    [Fact]
    public async Task Unplugged_device_is_waited_for_and_picked_up_again()
    {
        var system = new FakeAudioSystem("mic-a", "mic-b");
        await using var source = Create(system, "mic-a");
        await source.StartAsync(Cancellation);
        system.Unplug("mic-a");
        await Until(() => source.Status is { State: AudioSourceState.Recovering, Issue: AudioIssue.DeviceUnplugged });
        var calls = system.OpenCalls;
        await Task.Delay(100, Cancellation);
        Assert.InRange(system.OpenCalls - calls, 0, 2); // waiting for a notification, not polling
        Assert.Equal(AudioSourceState.Recovering, source.Status.State); // an explicit choice does not wander to mic-b

        system.Plug("mic-a");
        await Until(() => source.Status.State == AudioSourceState.Running);
        Assert.Equal("mic-a", source.Device.Id);
        Assert.Equal(1, source.Status.Reconnects);
        Assert.Equal(AudioIssue.None, source.Status.Issue);
    }

    [Fact]
    public async Task Starting_without_any_device_waits_for_the_first_one()
    {
        var system = new FakeAudioSystem();
        await using var source = Create(system);
        await source.StartAsync(Cancellation);
        Assert.Equal(AudioSourceState.Recovering, source.Status.State);
        Assert.Equal(AudioIssue.DeviceNotFound, source.Status.Issue);
        system.Plug("mic-a");
        await Until(() => source.Status.State == AudioSourceState.Running);
        Assert.Equal(0, source.Status.Reconnects); // it was never connected before
    }

    [Theory]
    [InlineData(null, false, true)]     // opened as "default"
    [InlineData("mic-a", true, true)]   // explicit device, but asked to follow
    [InlineData("mic-a", false, false)] // explicit device stays put
    public async Task Default_device_change_is_followed_only_when_asked_to(string? deviceId, bool follow, bool expectMove)
    {
        var system = new FakeAudioSystem("mic-a", "mic-b");
        await using var source = Create(system, deviceId, new AudioCaptureOptions { FollowDefaultDevice = follow });
        await source.StartAsync(Cancellation);
        Assert.Equal("mic-a", source.Device.Id);
        system.SetDefault("mic-b");
        if (expectMove)
        {
            await Until(() => source.Device.Id == "mic-b" && source.Status.State == AudioSourceState.Running);
            Assert.Equal(AudioIssue.DefaultDeviceChanged, source.Status.Issue);
            Assert.Equal(1, source.Status.Reconnects);
        }
        else
        {
            await Task.Delay(150, Cancellation);
            Assert.Equal("mic-a", source.Device.Id);
            Assert.Equal(0, source.Status.Reconnects);
        }
    }

    [Fact]
    public async Task Default_change_during_a_slow_open_is_not_missed()
    {
        var system = new FakeAudioSystem("mic-a", "mic-b");
        var changed = false;
        system.Opened = () =>
        {
            if (changed) return;
            changed = true;
            system.SetDefault("mic-b"); // mic-a has been chosen already, but its stream is not being watched yet
        };
        await using var source = Create(system);
        await source.StartAsync(Cancellation);
        await Until(() => source.Device.Id == "mic-b" && source.Status.State == AudioSourceState.Running);
    }

    [Fact]
    public async Task Follower_moves_to_the_new_default_when_its_device_is_unplugged()
    {
        var system = new FakeAudioSystem("mic-a", "mic-b");
        await using var source = Create(system, "mic-a", new AudioCaptureOptions { FollowDefaultDevice = true });
        await source.StartAsync(Cancellation);
        system.Unplug("mic-a"); // Windows makes mic-b the default
        await Until(() => source.Device.Id == "mic-b" && source.Status.State == AudioSourceState.Running);
        Assert.Equal(AudioIssue.DefaultDeviceChanged, source.Status.Issue);
    }

    [Fact]
    public async Task Stalled_stream_is_detected_and_given_up_after_bounded_attempts()
    {
        var system = new FakeAudioSystem("mic-a") { Silent = true }; // opens fine, never delivers
        await using var source = Create(system);
        await source.StartAsync(Cancellation);
        await Until(() => source.Status.State == AudioSourceState.Faulted);
        Assert.Equal(AudioIssue.Unknown, source.Status.Issue);
        Assert.Contains("no audio", source.Status.Detail);
        Assert.Equal(1 + Fast.MaxAttempts, system.OpenCalls);
        Assert.All(system.Streams, s => Assert.True(s.IsDisposed));
    }

    [Fact]
    public async Task Stalled_stream_recovers_when_the_device_delivers_again()
    {
        var system = new FakeAudioSystem("mic-a");
        await using var source = Create(system);
        await source.StartAsync(Cancellation);
        system.Streams.Last().Pause();
        await Until(() => source.Status is { State: AudioSourceState.Running, Reconnects: 1 });
    }

    [Fact]
    public async Task Shared_open_keeps_waiting_while_another_application_holds_the_device()
    {
        var system = new FakeAudioSystem("mic-a") { OpenError = () => new COMException("in use", HResults.AUDCLNT_E_DEVICE_IN_USE) };
        await using var source = Create(system);
        await source.StartAsync(Cancellation);
        await Until(() => system.OpenCalls > Fast.MaxAttempts + 2); // not bounded
        Assert.Equal(AudioSourceState.Recovering, source.Status.State);
        Assert.Equal(AudioIssue.DeviceInUseExclusively, source.Status.Issue);
        system.OpenError = null;
        await Until(() => source.Status.State == AudioSourceState.Running);
    }

    [Theory]
    [InlineData(HResults.AUDCLNT_E_DEVICE_IN_USE, AudioIssue.DeviceInUseExclusively)]
    [InlineData(HResults.AUDCLNT_E_UNSUPPORTED_FORMAT, AudioIssue.FormatNotSupported)]
    [InlineData(HResults.AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED, AudioIssue.FormatNotSupported)]
    public async Task Exclusive_open_failures_are_reported_at_once(int hresult, AudioIssue expected)
    {
        var system = new FakeAudioSystem("mic-a") { OpenError = () => new COMException("no", hresult) };
        await using var source = Create(system, null, new AudioCaptureOptions { ExclusiveMode = true, SampleRate = 96000 });
        await source.StartAsync(Cancellation);
        Assert.Equal(AudioSourceState.Faulted, source.Status.State);
        Assert.Equal(expected, source.Status.Issue);
        Assert.Equal(1, system.OpenCalls);
    }

    [Fact]
    public async Task Volume_changes_reach_the_status_while_running()
    {
        var system = new FakeAudioSystem("mic-a");
        await using var source = Create(system);
        await source.StartAsync(Cancellation);
        system.Streams.Last().SetVolume(new EndpointVolumeState(0.25f, -12f, true));
        await Until(() => source.Status.EndpointMuted == true);
        Assert.Equal(0.25f, source.Status.EndpointVolume);
        Assert.Equal(-12f, source.Status.EndpointVolumeDb);
        Assert.Equal(AudioSourceState.Running, source.Status.State);
    }

    [Fact]
    public async Task Device_glitches_are_counted_and_published()
    {
        var system = new FakeAudioSystem("mic-a");
        await using var source = Create(system);
        long published = 0;
        source.StatusChanged += s => Interlocked.Exchange(ref published, s.Glitches);
        await source.StartAsync(Cancellation);
        system.Streams.Last().InjectFlags(AudioBlockFlags.Discontinuity);
        await Until(() => Interlocked.Read(ref published) == 1);
        Assert.Equal(1, source.Status.Glitches);
        Assert.Equal(0, source.Status.Reconnects);
    }

    [Fact]
    public async Task Stop_and_dispose_from_handlers_do_not_deadlock()
    {
        var system = new FakeAudioSystem("mic-a");
        var source = Create(system);
        var fromBlock = new TaskCompletionSource();
        AudioBlockHandler onBlock = (in AudioBlock _) =>
        {
            source.StopAsync().GetAwaiter().GetResult();
            fromBlock.TrySetResult();
        };
        source.BlockAvailable += onBlock;
        await source.StartAsync(Cancellation);
        await fromBlock.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        await source.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        source.BlockAvailable -= onBlock;

        var fromStatus = new TaskCompletionSource();
        source.StatusChanged += s =>
        {
            if (s.State != AudioSourceState.Running) return;
            source.StopAsync().GetAwaiter().GetResult(); // blocks the notification thread, which capture must not depend on
            source.DisposeAsync().AsTask().GetAwaiter().GetResult();
            fromStatus.TrySetResult();
        };
        await source.StartAsync(Cancellation);
        await fromStatus.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        await source.DisposeAsync();
        await source.StopAsync();
        Assert.Equal(AudioSourceState.Stopped, source.Status.State);
        Assert.True(system.IsDisposed);
    }

    [Fact]
    public async Task Stop_while_waiting_for_a_device_returns_promptly()
    {
        var system = new FakeAudioSystem();
        await using var source = Create(system);
        await source.StartAsync(Cancellation);
        await source.StopAsync().WaitAsync(TimeSpan.FromSeconds(1), Cancellation);
        system.Plug("mic-a");
        await Task.Delay(50, Cancellation);
        Assert.Equal(AudioSourceState.Stopped, source.Status.State);
        Assert.Empty(system.Streams);
    }

    /// <summary>A wedged driver: the call that opens the device does not return for a long time.</summary>
    [Fact]
    public async Task A_driver_that_does_not_answer_blocks_neither_start_nor_stop()
    {
        using var answer = new ManualResetEventSlim();
        var system = new FakeAudioSystem("mic-a") { Opened = () => answer.Wait(TimeSpan.FromSeconds(20)) };
        await using var source = Create(system);
        await source.StartAsync(Cancellation).WaitAsync(TimeSpan.FromSeconds(2), Cancellation);
        Assert.Equal(AudioSourceState.Recovering, source.Status.State);
        answer.Set();
        await Until(() => source.Status.State == AudioSourceState.Running); // better late than never
        await source.StopAsync();
        Assert.All(system.Streams, s => Assert.True(s.IsDisposed));
    }

    [Fact]
    public async Task Repeated_start_stop_cycles_leave_nothing_open()
    {
        var system = new FakeAudioSystem("mic-a");
        await using var source = Create(system);
        for (var i = 0; i < 50; i++)
        {
            await source.StartAsync(Cancellation);
            Assert.Equal(AudioSourceState.Running, source.Status.State);
            Assert.Equal(0, source.Status.Reconnects);
            await source.StopAsync();
        }

        Assert.Equal(50, system.Streams.Count);
        Assert.All(system.Streams, s => Assert.True(s.IsDisposed));
    }

    private static WasapiAudioSource Create(FakeAudioSystem system, string? deviceId = null, AudioCaptureOptions? options = null) =>
        new(system, deviceId, options ?? new AudioCaptureOptions(), null, Fast);

    private static ConcurrentQueue<AudioSourceState> Record(IAudioSource source)
    {
        var states = new ConcurrentQueue<AudioSourceState>();
        source.StatusChanged += s => states.Enqueue(s.State);
        return states;
    }

    private static List<AudioSourceState> Distinct(IEnumerable<AudioSourceState> states)
    {
        var result = new List<AudioSourceState>();
        foreach (var state in states)
            if (result.Count == 0 || result[^1] != state) result.Add(state);
        return result;
    }

    private static void AssertIndicesRunOn(BlockLog log)
    {
        var expected = 0L;
        foreach (var block in log.Blocks)
        {
            Assert.Equal(expected, block.Index);
            expected += block.Count;
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, "condition not reached within 5 s");
            await Task.Delay(2, Cancellation);
        }
    }

    private sealed class BlockLog
    {
        private readonly ConcurrentQueue<(long Index, int Count, int Rate, AudioBlockFlags Flags)> _blocks = new();

        public BlockLog(IAudioSource source) => source.BlockAvailable += (in AudioBlock b) =>
            _blocks.Enqueue((b.SampleIndex, b.Count, b.SampleRate, b.Flags));

        public IReadOnlyCollection<(long Index, int Count, int Rate, AudioBlockFlags Flags)> Blocks => _blocks;

        public Task WaitForBlocks(int count) => Until(() => _blocks.Count >= count);
    }
}

/// <summary>A scripted audio system: devices can be plugged, unplugged and made the default; opening can be made to fail.</summary>
internal sealed class FakeAudioSystem(params string[] devices) : ICaptureBackend
{
    private readonly Lock _gate = new();
    private readonly List<string> _active = [.. devices];
    private readonly List<FakeStream> _streams = [];
    private string? _default = devices.FirstOrDefault();
    private int _openCalls;

    public event Action<DeviceSignals>? Signalled;

    public Func<Exception>? OpenError { get; set; }
    /// <summary>Runs inside Open after the device was chosen.</summary>
    public Action? Opened { get; set; }
    public bool Silent { get; set; }
    public int SampleRate { get; set; } = 48000;
    public bool IsDisposed { get; private set; }
    public int OpenCalls => Volatile.Read(ref _openCalls);

    public IReadOnlyList<FakeStream> Streams
    {
        get { lock (_gate) return [.. _streams]; }
    }

    public void Plug(string id)
    {
        bool becameDefault;
        lock (_gate)
        {
            _active.Add(id);
            becameDefault = _default is null;
            _default ??= id;
        }

        Signalled?.Invoke(DeviceSignals.EndpointsChanged);
        if (becameDefault) Signalled?.Invoke(DeviceSignals.DefaultChanged);
    }

    public void Unplug(string id)
    {
        lock (_gate)
        {
            _active.Remove(id);
            if (_default == id) _default = _active.FirstOrDefault();
        }

        Signalled?.Invoke(DeviceSignals.EndpointsChanged);
        Signalled?.Invoke(DeviceSignals.DefaultChanged);
    }

    public void SetDefault(string id)
    {
        lock (_gate) _default = id;
        Signalled?.Invoke(DeviceSignals.DefaultChanged);
    }

    public string? GetDefaultDeviceId()
    {
        lock (_gate) return _default;
    }

    public bool IsActive(string deviceId)
    {
        lock (_gate) return _active.Contains(deviceId);
    }

    public ICaptureStream Open(string? deviceId, AudioCaptureOptions options)
    {
        Interlocked.Increment(ref _openCalls);
        if (OpenError is { } error) throw error();
        FakeStream stream;
        lock (_gate)
        {
            var id = deviceId ?? _default ?? throw new EndpointUnavailableException(AudioIssue.DeviceNotFound, "none");
            if (!_active.Contains(id)) throw new EndpointUnavailableException(AudioIssue.DeviceUnplugged, "unplugged");
            stream = new FakeStream(id, SampleRate, Silent);
            _streams.Add(stream);
        }

        Opened?.Invoke();
        return stream;
    }

    public void Renew()
    {
    }

    public void Dispose() => IsDisposed = true;
}

internal sealed class FakeStream(string id, int sampleRate, bool silent) : ICaptureStream
{
    private readonly TaskCompletionSource<Exception?> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _volumeGate = new();
    private EndpointVolumeState _volume = new(0.5f, -6f, false);
    private Thread? _thread;
    private double _lastPacket = MonotonicClock.Shared.Now;
    private int _error;
    private int _flags;
    private volatile bool _paused = silent;
    private volatile bool _stop;

    public AudioDeviceInfo Device { get; } = new() { Id = id, Name = id };
    public AudioFormat Format { get; } = new(sampleRate, 2, 32, true);
    public Tristate RawModeActive => Tristate.Yes;
    public Tristate SystemEffectsEnabled => Tristate.No;
    public string? Note => null;
    public double LatencyMs => 12;
    public double SecondsSinceLastPacket => MonotonicClock.Shared.Now - Volatile.Read(ref _lastPacket);
    public Task<Exception?> Ended => _ended.Task;
    public bool IsDisposed { get; private set; }

    public event Action? VolumeChanged;

    public EndpointVolumeState ReadVolume()
    {
        lock (_volumeGate) return _volume;
    }

    public void SetVolume(EndpointVolumeState volume)
    {
        lock (_volumeGate) _volume = volume;
        VolumeChanged?.Invoke();
    }

    public void Fail(int hresult) => Volatile.Write(ref _error, hresult);
    public void Pause() => _paused = true;
    public void InjectFlags(AudioBlockFlags flags) => Interlocked.Exchange(ref _flags, (int)flags);

    public void Begin(CapturePacketHandler handler)
    {
        _lastPacket = MonotonicClock.Shared.Now;
        _thread = new Thread(() =>
        {
            var buffer = new float[sampleRate / 100];
            Exception? error = null;
            while (!_stop)
            {
                if (Volatile.Read(ref _error) is var hr and not 0)
                {
                    error = new COMException("scripted failure", hr);
                    break;
                }

                if (!_paused)
                {
                    Volatile.Write(ref _lastPacket, MonotonicClock.Shared.Now);
                    handler(buffer, MonotonicClock.Shared.Now, (AudioBlockFlags)Interlocked.Exchange(ref _flags, 0));
                }

                Thread.Sleep(1);
            }

            _ended.TrySetResult(error);
        }) { IsBackground = true };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop = true;
        if (_thread is null) _ended.TrySetResult(null);
        else _thread.Join(2000);
        IsDisposed = true;
    }
}
