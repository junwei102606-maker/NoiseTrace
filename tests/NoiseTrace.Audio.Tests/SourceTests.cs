using System.Collections.Concurrent;
using System.Diagnostics;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Audio.Tests;

public sealed class PushAudioSourceTests
{
    private static readonly AudioDeviceInfo Info = new() { Id = "test", Name = "Test", Origin = DataOrigin.Simulated, Kind = AudioSourceKind.Simulator };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lifecycle_and_sample_index()
    {
        await using var source = new ManualAudioSource(Info, 8000);
        var blocks = new List<(long Index, AudioBlockFlags Flags)>();
        source.BlockAvailable += (in AudioBlock b) => blocks.Add((b.SampleIndex, b.Flags));
        Assert.False(source.Write(new float[10], 1.0)); // not started
        await source.StartAsync(Cancellation);
        await source.StartAsync(Cancellation); // no-op
        Assert.Equal(AudioSourceState.Running, source.Status.State);
        Assert.True(source.Write(new float[10], 1.0));
        source.NotifyDiscontinuity();
        Assert.True(source.Write(new float[5], 1.1));
        Assert.True(source.Write(new float[5]));
        source.NotifyDiscontinuity(countAsGlitch: false);
        Assert.True(source.Write(new float[5], 1.3));
        Assert.Equal([(0L, AudioBlockFlags.None), (10L, AudioBlockFlags.Discontinuity), (15L, AudioBlockFlags.TimestampEstimated),
            (20L, AudioBlockFlags.Discontinuity)], blocks);
        Assert.Equal(1, source.Status.Glitches);
        await source.StopAsync();
        await source.StopAsync();
        Assert.False(source.Write(new float[10], 2.0));
        await source.StartAsync(Cancellation);
        Assert.Equal(0, source.SamplesEmitted); // a new start counts from zero
        Assert.Equal(0, source.Status.Glitches);
        await source.DisposeAsync();
        await source.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.StartAsync(Cancellation));
    }

    [Fact]
    public async Task Arrival_time_estimate_subtracts_the_block_duration()
    {
        var clock = new ManualClock(10);
        await using var source = new ManualAudioSource(Info, 8000, clock);
        double timestamp = 0;
        source.BlockAvailable += (in AudioBlock b) => timestamp = b.Timestamp;
        await source.StartAsync(Cancellation);
        source.Write(new float[800]);
        Assert.Equal(9.9, timestamp, 9);
    }

    [Fact]
    public async Task Throwing_subscribers_do_not_affect_the_others()
    {
        await using var source = new ManualAudioSource(Info, 8000);
        var delivered = 0;
        source.BlockAvailable += (in AudioBlock _) => throw new InvalidOperationException("bad subscriber");
        source.BlockAvailable += (in AudioBlock _) => delivered++;
        await source.StartAsync(Cancellation);
        source.Write(new float[1], 0);
        source.Write(new float[1], 0);
        Assert.Equal(2, delivered);
        Assert.Equal(2, source.SubscriberFaults);
        Assert.Equal("bad subscriber", source.LastSubscriberFault?.Message);
    }

    [Fact]
    public async Task Status_notifications_arrive_in_order_and_a_blocked_subscriber_does_not_stall_the_source()
    {
        await using var source = new ManualAudioSource(Info, 8000);
        using var release = new ManualResetEventSlim();
        var seen = new ConcurrentQueue<AudioSourceState>();
        source.StatusChanged += s =>
        {
            release.Wait(TimeSpan.FromSeconds(5));
            seen.Enqueue(s.State);
        };
        await source.StartAsync(Cancellation).WaitAsync(TimeSpan.FromSeconds(2), Cancellation);
        await source.StopAsync().WaitAsync(TimeSpan.FromSeconds(2), Cancellation);
        release.Set();
        SpinWait.SpinUntil(() => seen.Count == 3, 2000);
        Assert.Equal([AudioSourceState.Starting, AudioSourceState.Running, AudioSourceState.Stopped], seen);
    }

    [Fact]
    public async Task No_handler_runs_after_stop_has_completed()
    {
        await using var source = new ManualAudioSource(Info, 8000);
        var stopped = false;
        var late = 0;
        source.BlockAvailable += (in AudioBlock _) =>
        {
            Thread.SpinWait(2000);
            if (Volatile.Read(ref stopped)) Interlocked.Increment(ref late);
        };
        var end = false;
        var producer = new Thread(() =>
        {
            var block = new float[16];
            while (!Volatile.Read(ref end)) source.Write(block, 0);
        });
        producer.Start();
        for (var i = 0; i < 100; i++)
        {
            Volatile.Write(ref stopped, false);
            await source.StartAsync(Cancellation);
            await Task.Yield();
            await source.StopAsync();
            Volatile.Write(ref stopped, true);
            Thread.SpinWait(5000);
        }

        Volatile.Write(ref end, true);
        producer.Join();
        Assert.Equal(0, late);
    }

    [Fact]
    public async Task Stop_inside_a_block_handler_ends_delivery_at_once()
    {
        await using var source = new ManualAudioSource(Info, 8000);
        var calls = 0;
        source.BlockAvailable += (in AudioBlock _) =>
        {
            calls++;
            source.StopAsync().GetAwaiter().GetResult();
        };
        await source.StartAsync(Cancellation);
        source.Write(new float[1], 0);
        Assert.False(source.Write(new float[1], 0));
        await source.StopAsync();
        Assert.Equal(1, calls);
        Assert.Equal(AudioSourceState.Stopped, source.Status.State);
    }

    [Fact]
    public async Task Failure_and_restart()
    {
        await using var source = new ManualAudioSource(Info, 8000);
        await source.StartAsync(Cancellation);
        source.FailStream(AudioIssue.ConnectionLost, "link down");
        Assert.Equal((AudioSourceState.Faulted, AudioIssue.ConnectionLost, "link down"),
            (source.Status.State, source.Status.Issue, source.Status.Detail));
        Assert.False(source.Write(new float[1], 0));
        await source.StartAsync(Cancellation);
        Assert.Equal((AudioSourceState.Running, AudioIssue.None), (source.Status.State, source.Status.Issue));
        Assert.True(source.Write(new float[1], 0));
    }

    [Fact]
    public async Task Emitting_does_not_allocate()
    {
        await using var source = new ManualAudioSource(Info, 48000);
        long sum = 0;
        source.BlockAvailable += (in AudioBlock b) => sum += b.Count;
        await source.StartAsync(Cancellation);
        var block = new float[480];
        source.Write(block, 0.0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) source.Write(block, 0.0);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1001 * 480, sum);
    }
}

public sealed class WavFileAudioSourceTests
{
    private const int Rate = 8000;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static MemoryStream Ramp(int samples)
    {
        var stream = new MemoryStream();
        using (var writer = new WavWriter(stream, Rate, 32, leaveOpen: true))
            writer.Write(Enumerable.Range(0, samples).Select(i => i / 16384f).ToArray());
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task Offline_playback_derives_timestamps_from_the_sample_index()
    {
        await using var source = new WavFileAudioSource(Ramp(8050), "ramp",
            new WavPlaybackOptions { Mode = WavPlaybackMode.Offline, OfflineStartTimestamp = 100, BlockMilliseconds = 20 });
        var samples = new List<float>();
        var problems = 0;
        source.BlockAvailable += (in AudioBlock b) =>
        {
            if (b.SampleIndex != samples.Count || b.Timestamp != 100 + b.SampleIndex / (double)Rate || b.Flags != AudioBlockFlags.None) problems++;
            samples.AddRange(b.Samples.Span);
        };
        var completion = source.Completion;
        await source.StartAsync(Cancellation);
        await completion.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        Assert.Equal(0, problems);
        Assert.Equal(Enumerable.Range(0, 8050).Select(i => i / 16384f), samples); // including the incomplete last block
        Assert.Equal(AudioSourceState.Stopped, source.Status.State);
        Assert.True(source.EndOfFileReached);
        Assert.Equal((DataOrigin.Imported, AudioSourceKind.File, "ramp"), (source.Device.Origin, source.Device.Kind, source.Device.Name));

        samples.Clear(); // the same source plays again from the start
        await source.StartAsync(Cancellation);
        await source.Completion.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        Assert.Equal(8050, samples.Count);
        Assert.Equal(0, problems);
    }

    [Fact]
    public async Task Real_time_playback_is_paced_without_drift()
    {
        await using var source = new WavFileAudioSource(Ramp(Rate * 2), "ramp");
        var blocks = new List<(double Timestamp, long Index, int Count, double Arrival)>();
        source.BlockAvailable += (in AudioBlock b) => blocks.Add((b.Timestamp, b.SampleIndex, b.Count, MonotonicClock.Shared.Now));
        var watch = Stopwatch.StartNew();
        await source.StartAsync(Cancellation);
        await source.Completion.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        Assert.InRange(watch.Elapsed.TotalSeconds, 1.99, 2.2);
        Assert.Equal(200, blocks.Count);
        foreach (var b in blocks)
        {
            Assert.Equal(blocks[0].Timestamp + b.Index / (double)Rate, b.Timestamp, 9);
            Assert.True(b.Arrival >= b.Timestamp + b.Count / (double)Rate - 0.001, "block released before its last sample was due");
        }

        // Lateness must not accumulate: compare the typical delay of the first and the last half second.
        double Delay(IEnumerable<(double Timestamp, long Index, int Count, double Arrival)> part) =>
            part.Select(b => b.Arrival - b.Timestamp - b.Count / (double)Rate).Order().ElementAt(25);
        Assert.InRange(Delay(blocks.TakeLast(50)) - Delay(blocks.Take(50)), -0.02, 0.02);
    }

    [Fact]
    public async Task Looping_marks_the_seam_and_stops_on_request()
    {
        await using var source = new WavFileAudioSource(Ramp(100), "loop", new WavPlaybackOptions { Mode = WavPlaybackMode.Offline, Loop = true });
        var seams = new List<long>();
        source.BlockAvailable += (in AudioBlock b) =>
        {
            if ((b.Flags & AudioBlockFlags.Discontinuity) != 0) seams.Add(b.SampleIndex);
            if (b.SampleIndex >= 300) source.StopAsync();
        };
        await source.StartAsync(Cancellation);
        await source.Completion.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        await source.StopAsync();
        Assert.Equal([100L, 200L, 300L], seams);
        Assert.Equal(0, source.Status.Glitches); // an intended splice is not a glitch
        Assert.False(source.EndOfFileReached);
    }

    [Fact]
    public async Task Stop_interrupts_real_time_playback_promptly()
    {
        await using var source = new WavFileAudioSource(Ramp(Rate * 60), "long", new WavPlaybackOptions { BlockMilliseconds = 1000 });
        await source.StartAsync(Cancellation);
        var watch = Stopwatch.StartNew();
        await source.StopAsync();
        Assert.True(watch.ElapsedMilliseconds < 500);
        Assert.True(source.Completion.IsCompleted);
    }

    [Fact]
    public void Invalid_files_and_options_are_rejected()
    {
        Assert.Throws<InvalidDataException>(() => new WavFileAudioSource(new MemoryStream(new byte[100]), "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WavFileAudioSource(Ramp(10), "x", new WavPlaybackOptions { Channel = 1 }));
        Assert.ThrowsAny<IOException>(() => new WavFileAudioSource(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav")));
    }
}

public sealed class AudioTextTests
{
    [Fact]
    public void Every_key_exists_in_both_languages_and_both_tables_match()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(AudioText).Assembly);
        Assert.Equal(localizer.Keys("en").Order(), localizer.Keys("zh-CN").Order());
        IEnumerable<string> keys =
        [
            AudioText.SystemDefaultDeviceKey, AudioText.NotConnectedDeviceKey, AudioText.RawModeKey, AudioText.ProcessedModeKey,
            AudioText.ExclusiveModeKey, .. AudioText.FormFactors.Select(AudioText.FormFactorKey),
            .. Enum.GetValues<AudioSourceState>().Select(AudioText.StateKey), .. Enum.GetValues<AudioIssue>().Select(AudioText.IssueKey),
            .. Enum.GetValues<AudioIssue>().Select(AudioText.IssueHintKey), .. Enum.GetValues<AudioSourceKind>().Select(AudioText.KindKey),
            .. Enum.GetValues<Tristate>().Select(AudioText.TristateKey),
            AudioText.DescribeFormat(new AudioFormat(1, 1, 16, false)).Key, AudioText.DescribeFormat(new AudioFormat(1, 1, 32, true)).Key,
        ];
        foreach (var key in keys)
        {
            Assert.True(localizer.HasKey(key, "en"), key);
            Assert.True(localizer.HasKey(key, "zh-CN"), key);
        }
    }

    [Fact]
    public void Device_names_and_formats_are_rendered()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(AudioText).Assembly);
        var device = new AudioDeviceInfo { Id = "1", Name = "USB Mic" };
        Assert.Equal("USB Mic", localizer.Resolve(AudioText.DeviceDisplayName(device)));
        Assert.Equal("USB Mic (not connected)", localizer.Resolve(AudioText.DeviceDisplayName(device with { IsActive = false })));
        Assert.Equal("System default microphone", localizer.Resolve(AudioText.DeviceDisplayName(device with { Name = "" })));
        Assert.Equal("audio.formFactor.Unknown", AudioText.FormFactorKey(null));
        Assert.Contains("24-bit", localizer.Resolve(AudioText.DescribeFormat(new AudioFormat(96000, 2, 24, false))));
    }
}
