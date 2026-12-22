using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Signal;
using NoiseTrace.Engine;

namespace NoiseTrace.Engine.Tests;

public class AudioMonitorTests
{
    private const int Rate = 48000;

    private static ManualAudioSource NewSource() => new(
        new AudioDeviceInfo { Id = "test", Name = "Test", Kind = AudioSourceKind.Simulator, Origin = DataOrigin.Simulated }, Rate);

    /// <summary>Writes a sine in 10 ms blocks, slowly enough for the bounded queue.</summary>
    private static void Feed(ManualAudioSource source, double hz, double amplitude, double seconds, AudioMonitor monitor, Counter counter)
    {
        var block = new float[Rate / 100];
        var n = 0L;
        for (var b = 0; b < seconds * 100; b++)
        {
            for (var i = 0; i < block.Length; i++, n++) block[i] = (float)(amplitude * Math.Sin(2 * Math.PI * hz * n / Rate));
            Assert.True(source.Write(block, b * 0.01));
            if (b % 50 == 49) Assert.True(SpinWait.SpinUntil(() => counter.Samples == n, 5000));
        }
    }

    private sealed class Counter : IAudioConsumer
    {
        public long Samples;
        public int Discontinuities;

        public void Process(in AudioBlock block)
        {
            if (block.Flags.HasFlag(AudioBlockFlags.Discontinuity)) Discontinuities++;
            Interlocked.Add(ref Samples, block.Count);
        }
    }

    private sealed class Failing : IAudioConsumer
    {
        public int Calls;
        public void Process(in AudioBlock block)
        {
            Calls++;
            throw new InvalidOperationException("test");
        }
    }

    [Fact]
    public async Task Tone_reaches_spectrum_and_level_meter_at_the_right_frequency_and_level()
    {
        await using var monitor = new AudioMonitor();
        var counter = new Counter();
        monitor.AddConsumer(counter);
        var source = NewSource();
        await monitor.StartAsync(() => source, TestContext.Current.CancellationToken);
        Assert.Equal(AudioSourceState.Running, monitor.Status.State);

        Feed(source, 3000, 0.1, 2, monitor, counter);

        var frame = new SpectrumFrame();
        long version = 0;
        Assert.True(monitor.Spectrum.TryGetLatest(ref version, frame));
        var max = 0;
        for (var i = 1; i < frame.MagnitudeDb.Length; i++) if (frame.MagnitudeDb[i] > frame.MagnitudeDb[max]) max = i;
        Assert.Equal(3000, max * frame.BinHz, frame.BinHz);            // within one bin
        Assert.InRange(frame.MagnitudeDb[max], -21.5, -19.9);          // -20 dBFS; up to 1.4 dB scalloping loss with Hann
        Assert.Equal(-20, monitor.Meter.Latest.FastRmsDb, 0.3);        // full-scale sine reads 0 dBFS
        Assert.Equal(0, monitor.DroppedBlocks);
    }

    [Fact]
    public async Task Failing_consumer_is_removed_and_does_not_stop_the_others()
    {
        await using var monitor = new AudioMonitor();
        var failing = new Failing();
        var counter = new Counter();
        monitor.AddConsumer(failing);
        monitor.AddConsumer(counter);
        var source = NewSource();
        await monitor.StartAsync(() => source, TestContext.Current.CancellationToken);
        Feed(source, 500, 0.5, 0.5, monitor, counter);
        Assert.Equal(1, failing.Calls);
        Assert.Equal(Rate / 2, counter.Samples);
    }

    [Fact]
    public async Task Source_can_be_replaced_and_stopped_repeatedly()
    {
        await using var monitor = new AudioMonitor();
        for (var i = 0; i < 20; i++)
        {
            var source = NewSource();
            await monitor.StartAsync(() => source, TestContext.Current.CancellationToken);
            Assert.Same(source, monitor.Source);
            Assert.True(source.Write(new float[480], i));
            if (i % 3 == 0) await monitor.StopAsync();
        }
        await monitor.StopAsync();
        Assert.False(monitor.IsActive);
        Assert.Equal(AudioSourceState.Stopped, monitor.Status.State);
    }

    [Fact]
    public async Task Status_of_the_source_is_forwarded()
    {
        await using var monitor = new AudioMonitor();
        var source = NewSource();
        var seen = new List<AudioSourceState>();
        monitor.StatusChanged += s => { lock (seen) seen.Add(s.State); };
        await monitor.StartAsync(() => source, TestContext.Current.CancellationToken);
        source.SetStatus(s => s with { State = AudioSourceState.Recovering, Issue = AudioIssue.DeviceUnplugged });
        Assert.Equal(AudioIssue.DeviceUnplugged, monitor.Status.Issue);
        Assert.True(SpinWait.SpinUntil(() => { lock (seen) return seen.Contains(AudioSourceState.Recovering); }, 5000));
        source.SetStatus(s => s with { State = AudioSourceState.Running, Issue = AudioIssue.None });
        Assert.Equal(AudioSourceState.Running, monitor.Status.State);
        await monitor.StopAsync();
        Assert.Equal(AudioSourceState.Stopped, monitor.Status.State);
        lock (seen) Assert.Equal(AudioSourceState.Stopped, seen[^1]);
    }
}
