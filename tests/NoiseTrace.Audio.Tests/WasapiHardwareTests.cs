using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.MicProbe;

namespace NoiseTrace.Audio.Tests;

/// <summary>
/// Tests against the real Windows audio system. No audio leaves the process and nothing is written to disk.
/// The loopback tests run the production capture stream on an output endpoint, fed by a faint tone the test renders
/// itself. They only use outputs that are not the default device, so they never record what the user is listening to.
/// </summary>
[Trait("Category", "Hardware")]
[Collection("Audio hardware")]
public sealed class WasapiHardwareTests(ITestOutputHelper output)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void Enumeration_describes_every_endpoint_consistently()
    {
        using var service = new WasapiDeviceService();
        var devices = service.GetDevices();
        output.WriteLine($"{devices.Count} endpoint(s), {devices.Count(d => d.IsActive)} active; access: {service.MicrophoneAccessAllowed}");
        Assert.Equal(devices.Count, devices.Select(d => d.Id).Distinct().Count());
        Assert.Equal(devices.OrderByDescending(d => d.IsActive).Select(d => d.Id), devices.Select(d => d.Id)); // active first
        Assert.True(devices.Count(d => d.IsDefault) <= 1);
        Assert.Equal(devices.FirstOrDefault(d => d.IsDefault), service.GetDefaultDevice());
        foreach (var device in devices)
        {
            Assert.Equal(DataOrigin.Real, device.Origin);
            Assert.Equal(AudioSourceKind.Microphone, device.Kind);
            if (device.IsActive && device.MixFormat is { } mix) Assert.Contains(mix.SampleRate, device.SupportedSampleRates);
            if (!device.IsActive) Assert.Null(device.MixFormat);
        }

        Assert.True(WasapiDeviceService.SameDevices(devices, service.Refresh()));
    }

    [Fact]
    public async Task Opening_an_unknown_device_reports_it_without_throwing()
    {
        using var service = new WasapiDeviceService();
        await using var source = service.Open("{0.0.1.00000000}.{00000000-0000-0000-0000-000000000000}", new AudioCaptureOptions());
        await source.StartAsync(Cancellation);
        Assert.Equal(AudioSourceState.Recovering, source.Status.State);
        Assert.Equal(AudioIssue.DeviceNotFound, source.Status.Issue);
        await source.StopAsync();
        Assert.Equal(AudioSourceState.Stopped, source.Status.State);
    }

    [Fact]
    public async Task Default_microphone_delivers_a_continuous_timeline()
    {
        using var service = new WasapiDeviceService();
        if (service.GetDefaultDevice() is null) Assert.Skip("No active capture endpoint on this PC.");
        await using var source = service.Open(null, new AudioCaptureOptions());
        var recorder = new BlockRecorder();
        source.BlockAvailable += recorder.Add;
        await source.StartAsync(Cancellation);
        if (source.Status.Issue is AudioIssue.PermissionDenied or AudioIssue.DeviceInUseExclusively)
            Assert.Skip($"The microphone cannot be opened right now: {source.Status.Issue}.");
        await Task.Delay(2000, Cancellation);
        output.WriteLine(source.Status.ToString());
        await source.StopAsync();
        AssertContinuous(recorder, source.SampleRate, 2.0);
    }

    [Fact]
    public async Task Stopping_the_microphone_inside_a_handler_does_not_deadlock()
    {
        using var service = new WasapiDeviceService();
        if (service.GetDefaultDevice() is null) Assert.Skip("No active capture endpoint on this PC.");
        await using var source = service.Open(null, new AudioCaptureOptions());
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.BlockAvailable += (in AudioBlock _) =>
        {
            source.StopAsync().GetAwaiter().GetResult();
            stopped.TrySetResult();
        };
        await source.StartAsync(Cancellation);
        if (source.Status.State != AudioSourceState.Running) Assert.Skip($"Not capturing: {source.Status.Issue}.");
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        await source.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        Assert.Equal(AudioSourceState.Stopped, source.Status.State);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Loopback_stream_reproduces_a_rendered_tone(int outputNumber)
    {
        var device = OutputOrSkip(outputNumber);
        using var backend = new LoopbackBackend(device);
        const double frequency = 1000, amplitude = 0.0001; // -80 dBFS: inaudible, but exact in the float engine
        using var tone = new QuietTone(device, frequency, amplitude);
        await using var source = new WasapiAudioSource(backend, null, new AudioCaptureOptions(), null, CaptureTiming.Default);
        var recorder = new BlockRecorder();
        source.BlockAvailable += recorder.Add;
        await source.StartAsync(Cancellation);
        Assert.Equal(AudioSourceState.Running, source.Status.State);
        await Task.Delay(3000, Cancellation);
        var status = source.Status;
        await source.StopAsync();
        output.WriteLine($"{source.Device.Name}: {status}");
        AssertContinuous(recorder, source.SampleRate, 3.0);
        Assert.Equal(0, recorder.AllocatedBytes);
        Assert.Equal(0, status.Glitches);

        // The tone comes back with the right frequency and amplitude (independent single-bin correlation).
        var samples = recorder.Samples.Skip(source.SampleRate / 2).Take(source.SampleRate * 2).ToArray();
        var level = ToneAmplitude(samples, source.SampleRate, frequency);
        var offTone = ToneAmplitude(samples, source.SampleRate, frequency + 50);
        output.WriteLine($"tone amplitude {level:E3} (rendered {amplitude:E3}), 50 Hz beside it {offTone:E3}");
        // The endpoint's own volume may apply to what is looped back; the ratio to the neighbouring frequency does not care.
        Assert.True(level > 1e-6, "tone not found");
        Assert.True(level > 30 * offTone, "spectrum is not a clean tone");
    }

    [Fact]
    public async Task Loopback_stream_can_be_restarted_and_stopped_from_handlers()
    {
        var device = OutputOrSkip();
        using var backend = new LoopbackBackend(device);
        using var tone = new QuietTone(device, 500, 0.0001);
        await using var source = new WasapiAudioSource(backend, null, new AudioCaptureOptions(), null, CaptureTiming.Default);
        for (var cycle = 0; cycle < 3; cycle++)
        {
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            AudioBlockHandler handler = (in AudioBlock block) =>
            {
                Assert.Equal(0, block.SampleIndex); // nothing may arrive after the stop inside the first call
                Interlocked.Increment(ref calls);
                source.StopAsync().GetAwaiter().GetResult();
                stopped.TrySetResult();
            };
            source.BlockAvailable += handler;
            await source.StartAsync(Cancellation);
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
            await source.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
            Assert.Equal(AudioSourceState.Stopped, source.Status.State);
            Assert.Equal(1, calls);
            source.BlockAvailable -= handler;
        }

        Assert.Equal(0, source.SubscriberFaults);
    }

    private void AssertContinuous(BlockRecorder recorder, int sampleRate, double seconds)
    {
        var blocks = recorder.Blocks;
        Assert.True(blocks.Count > 10, $"only {blocks.Count} blocks arrived");
        Assert.InRange(recorder.Samples.Count / (double)sampleRate, seconds * 0.8, seconds * 1.3);
        var index = 0L;
        double worstGap = 0, worstJitter = 0;
        for (var i = 0; i < blocks.Count; i++)
        {
            Assert.Equal(index, blocks[i].Index);
            index += blocks[i].Count;
            if (i == 0) continue;
            Assert.True(blocks[i].Timestamp > blocks[i - 1].Timestamp, $"timestamp went backwards at block {i}");
            worstGap = Math.Max(worstGap, blocks[i].Timestamp - blocks[i - 1].Timestamp);
            if (blocks.Take(i + 1).Any(b => (b.Flags & AudioBlockFlags.Discontinuity) != 0)) continue;
            var byCount = blocks[i].Index / (double)sampleRate;
            worstJitter = Math.Max(worstJitter, Math.Abs(blocks[i].Timestamp - blocks[0].Timestamp - byCount));
        }

        output.WriteLine($"{blocks.Count} blocks of {blocks[0].Count} samples at {sampleRate} Hz, largest interval {worstGap * 1000:0.000} ms, " +
                         $"largest deviation from the sample count {worstJitter * 1e6:0} us, " +
                         $"{blocks.Count(b => (b.Flags & AudioBlockFlags.TimestampEstimated) != 0)} estimated timestamps, " +
                         $"{recorder.AllocatedBytes} bytes allocated on the capture thread");
        Assert.True(worstJitter < 0.010, $"timestamps deviate {worstJitter * 1000:0.0} ms from the sample count");
        // Loopback packets are stamped with their future play time, hence the negative tolerance.
        Assert.InRange(recorder.LastArrival - blocks[^1].Timestamp, -0.1, 0.5);
    }

    private static double ToneAmplitude(float[] samples, int sampleRate, double frequency)
    {
        double re = 0, im = 0, gain = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var window = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / samples.Length);
            var phase = 2 * Math.PI * frequency * i / sampleRate;
            re += window * samples[i] * Math.Cos(phase);
            im += window * samples[i] * Math.Sin(phase);
            gain += window;
        }

        return 2 * Math.Sqrt(re * re + im * im) / gain;
    }

    /// <summary>A non-default output, so that a test never records what the user is listening to.</summary>
    private static string OutputOrSkip(int number = 0)
    {
        var id = LoopbackBackend.NonDefaultOutputs().ElementAtOrDefault(number);
        if (id is null) Assert.Skip($"There is no active output number {number + 1} besides the default one.");
        return id!;
    }
}

/// <summary>Copies blocks into preallocated storage, so that it does not disturb allocation measurements.</summary>
internal sealed class BlockRecorder
{
    private const int Warmup = 10;
    private readonly List<(double Timestamp, long Index, int Count, int Rate, AudioBlockFlags Flags)> _blocks = new(20_000);
    private readonly float[] _samples = new float[2_000_000];
    private int _count;
    private long _allocatedAtStart;

    public IReadOnlyList<(double Timestamp, long Index, int Count, int Rate, AudioBlockFlags Flags)> Blocks => _blocks;
    public ArraySegment<float> Samples => new(_samples, 0, _count);

    /// <summary>Bytes allocated by the delivering thread after the first few blocks.</summary>
    public long AllocatedBytes { get; private set; }

    public double LastArrival { get; private set; }

    public void Add(in AudioBlock block)
    {
        LastArrival = MonotonicClock.Shared.Now;
        if (_blocks.Count == Warmup) _allocatedAtStart = GC.GetAllocatedBytesForCurrentThread();
        if (_blocks.Count > Warmup) AllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - _allocatedAtStart;
        _blocks.Add((block.Timestamp, block.SampleIndex, block.Count, block.SampleRate, block.Flags));
        var n = Math.Min(block.Count, _samples.Length - _count);
        block.Samples.Span[..n].CopyTo(_samples.AsSpan(_count));
        _count += n;
    }
}
