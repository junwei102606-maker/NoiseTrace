using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Engine;
using NoiseTrace.Storage;

namespace NoiseTrace.Engine.Tests;

/// <summary>What a recording goes through on a real PC: long sleep, another microphone, a disk that is full, a driver that sends nonsense.</summary>
public sealed class RecordingTroubleTests : IAsyncLifetime
{
    private const int Rate = 48000;
    private const int Block = Rate / 100;
    private const double Start = 1000;

    private readonly string _dir = Directory.CreateTempSubdirectory("noisetrace-trouble-").FullName;
    private readonly ManualClock _clock = new(Start);
    private readonly ScriptedHardware _hardware = new();
    private readonly AudioMonitor _monitor = new();
    private readonly Counter _counter = new();
    private SessionStore _store = null!;
    private ManualAudioSource _source = null!;
    private SessionRecording _recording = null!;
    private double _time = Start;
    private long _sent;

    private sealed class Counter : IAudioConsumer
    {
        public long Samples;
        public void Process(in AudioBlock block) => Interlocked.Add(ref Samples, block.Count);
    }

    private static AudioDeviceInfo Device(string id) => new() { Id = id, Name = id, Origin = DataOrigin.Real };

    public async ValueTask InitializeAsync()
    {
        _store = new SessionStore(_dir);
        _source = new ManualAudioSource(Device("mic-a"), Rate);
        _recording = new SessionRecording(_store, _monitor, () => _hardware, _clock);
        await _monitor.StartAsync(() => _source);
    }

    public async ValueTask DisposeAsync()
    {
        await _recording.DisposeAsync();
        await _monitor.DisposeAsync();
        _store.Dispose();
        Directory.Delete(_dir, true);
    }

    private void Record(bool audio = true)
    {
        _recording.Start(new RecordingRequest { SaveAudio = audio });
        _monitor.AddConsumer(_counter); // after the recorder: a counted block has passed through it
    }

    private void Feed(double seconds, float amplitude, Action<float[]>? change = null)
    {
        var block = new float[Block];
        for (var b = 0; b < (int)Math.Round(seconds * 100); b++)
        {
            for (var i = 0; i < Block; i++) block[i] = amplitude * MathF.Sin(2 * MathF.PI * 1000 * i / Rate);
            change?.Invoke(block);
            Assert.True(_source.Write(block, _time));
            _time += Block / (double)Rate;
            _sent += Block;
            _clock.Set(_time);
            if (b % 100 == 99) Drain();
        }
        Drain();
    }

    private void Drain() => Assert.True(SpinWait.SpinUntil(() => Interlocked.Read(ref _counter.Samples) >= _sent, 20_000));

    private static float Peak(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var x in samples) peak = Math.Max(peak, Math.Abs(x));
        return peak;
    }

    /// <summary>A laptop that sleeps for a quarter of an hour. What is heard at a place of the timeline must be the sound of that moment.</summary>
    [Fact]
    public async Task Sound_after_a_long_sleep_is_found_at_its_time()
    {
        Record();
        Feed(2, 0.1f);
        _time += 900;
        _source.NotifyDiscontinuity(countAsGlitch: false);
        Feed(2, 0.4f);
        _time += 1;
        _source.NotifyDiscontinuity();
        Feed(2, 0.2f);
        var manifest = await _recording.StopAsync();

        var data = _store.Load(manifest!.Id);
        Assert.Equal(907, manifest.DurationSeconds, 1);
        using var wav = new WavReader(data.AudioPath!);
        Assert.Equal(907, wav.DurationSeconds, 2);
        var second = new float[Rate];
        float PeakAt(double time)
        {
            wav.Position = (long)(time * Rate);
            Assert.Equal(Rate, wav.Read(second));
            return Peak(second);
        }
        Assert.Equal(0.1f, PeakAt(0.5), 2);
        Assert.Equal(0f, PeakAt(700), 2);
        Assert.Equal(0.4f, PeakAt(902.5), 2);
        Assert.Equal(0.2f, PeakAt(905.5), 2);
    }

    /// <summary>The default microphone changes while recording: the levels before and after cannot be compared, so the timeline has to say so.</summary>
    [Fact]
    public async Task Another_microphone_in_the_middle_is_marked()
    {
        Record(audio: false);
        Feed(2, 0.1f);
        _source.SetDeviceInfo(Device("mic-b"));
        _source.NotifyDiscontinuity(countAsGlitch: false);
        Feed(2, 0.4f);
        _source.NotifyDiscontinuity(); // an ordinary gap of the same microphone
        Feed(1, 0.4f);
        var manifest = await _recording.StopAsync();
        var changed = Assert.Single(_store.Load(manifest!.Id).Events, e => e.Kind == EventKind.DeviceChanged);
        Assert.Equal(2, changed.Time, 1);
    }

    /// <summary>The disk is so full that not even the closing entry fits. The user has to get out of the recording nevertheless.</summary>
    [Fact]
    public async Task A_recording_that_cannot_be_closed_is_over_nevertheless()
    {
        Record();
        Feed(1, 0.1f);
        var id = Assert.Single(_store.List()).Id;
        var notified = 0;
        _recording.StateChanged += () => notified++;
        await using (new FileStream(Path.Combine(_store.GetSessionDirectory(id), "manifest.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<Exception>(() => _recording.StopAsync());
        Assert.False(_recording.IsRecording);
        Assert.Equal(1, notified);
        // Nothing is lost: the next start completes it.
        Assert.Equal([id], _store.RecoverInterrupted());
        Assert.Equal(1, _store.Load(id).Features!.Time[^1], 0.3);
    }

    [Fact]
    public async Task Nonsense_from_a_driver_does_not_stay()
    {
        Record();
        Feed(1, 0.1f);
        Feed(0.1, 0.1f, b => { b[7] = float.NaN; b[8] = float.PositiveInfinity; b[9] = 1e30f; });
        Assert.True(_source.Write(new float[1], _time)); // a block of a single sample
        _time += 1.0 / Rate;
        _sent++;
        Feed(3, 0.1f);
        Assert.Equal(-20, _monitor.Meter.Latest.FastRmsDb, 0.5);
        var manifest = await _recording.StopAsync();
        var data = _store.Load(manifest!.Id);
        Assert.Equal(-20, data.Features!.RmsDb[^1], 0.5);
        Assert.All(data.Features.RmsDb, x => Assert.True(float.IsFinite(x)));
        Assert.NotNull(manifest.AverageLevelDb);
        Assert.InRange(manifest.AverageLevelDb.Value, -60, 10);
    }

    /// <summary>One block longer than the whole queue, and time that runs backwards.</summary>
    [Fact]
    public async Task Odd_blocks_and_times()
    {
        Record();
        Feed(2, 0.1f);
        Assert.True(_source.Write(new float[Rate * 20], _time));
        _time += 20;
        Feed(1, 0.1f);
        _time -= 5; // the clock of a phone was corrected
        _source.NotifyDiscontinuity();
        Feed(4, 0.1f);
        var manifest = await _recording.StopAsync();
        var data = _store.Load(manifest!.Id);
        Assert.True(_monitor.DroppedBlocks == 1, $"dropped {_monitor.DroppedBlocks}");
        Assert.Contains(data.Events, e => e.Kind == EventKind.DataGap);
        Assert.Equal(23, manifest.DurationSeconds, 1);
        for (var i = 1; i < data.Features!.Count; i++) Assert.True(data.Features.Time[i] > data.Features.Time[i - 1], $"{data.Features.Time[i - 1]} {data.Features.Time[i]}");
    }
}
