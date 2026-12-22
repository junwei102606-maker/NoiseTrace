using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Audio.Tests;

/// <summary>Playing test sounds against an output that only exists in memory. Nothing here can be heard.</summary>
public sealed class SpeakerOutputTests
{
    private const int Rate = 48000;

    /// <summary>Takes samples in real time like a device does, 20 ms after they were handed over, and keeps what it "played".</summary>
    private sealed class Device(int rate = Rate, bool tellsPosition = true) : ISpeakerStream
    {
        private const double Delay = 0.02;
        public readonly List<float> Handed = [];
        public double StartedAt = double.NaN, StoppedAt = double.NaN;
        public double FailAfter = double.PositiveInfinity;
        public bool Stalled;
        public int LargestQueue;
        public int SampleRate => rate;
        private int Taken => double.IsNaN(StartedAt) || Stalled ? 0 : (int)Math.Min(Handed.Count, (MonotonicClock.Shared.Now - StartedAt) * rate);
        public int Queued => Handed.Count - Taken;
        public void Write(ReadOnlySpan<float> mono)
        {
            if (MonotonicClock.Shared.Now - StartedAt > FailAfter) throw new System.Runtime.InteropServices.COMException("gone", HResults.AUDCLNT_E_DEVICE_INVALIDATED);
            Handed.AddRange(mono);
            LargestQueue = Math.Max(LargestQueue, Queued);
        }
        public void Start() => StartedAt = MonotonicClock.Shared.Now;
        public void Stop() => StoppedAt = MonotonicClock.Shared.Now;
        public void Wait(int milliseconds) => Thread.Sleep(Math.Min(milliseconds, 5));
        public bool TryGetPosition(out double played, out double clock)
        {
            clock = MonotonicClock.Shared.Now;
            played = tellsPosition ? Math.Min(Handed.Count / (double)rate, clock - StartedAt - Delay) : 0;
            return played > 0;
        }
        public void Dispose() { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static double Play(Device device, float[] samples, CancellationToken? token = null) => SpeakerPlayback.Run(device, samples, MonotonicClock.Shared, token ?? Token);

    [Fact]
    public void Plays_everything_with_soft_edges_and_tells_when_it_began()
    {
        var device = new Device();
        var sound = Enumerable.Repeat(0.1f, Rate / 2).ToArray();
        var start = Play(device, sound, Token);
        Assert.Equal(sound.Length, device.Handed.Count);
        Assert.InRange(start - device.StartedAt, 0.019, 0.022); // the 20 ms this device needs
        Assert.Equal(0f, device.Handed[0], 1e-3f);
        Assert.Equal(0f, device.Handed[^1], 1e-3f);
        Assert.All(device.Handed.Zip(device.Handed.Skip(1)), p => Assert.True(MathF.Abs(p.First - p.Second) < 0.0005f)); // no step anywhere
        Assert.Equal(0.1f, device.Handed[Rate / 4]);
        Assert.InRange(device.StoppedAt - device.StartedAt, 0.5, 0.7);
        Assert.True(device.LargestQueue <= SpeakerPlayback.QueueSeconds * Rate + 1);
    }

    [Fact]
    public async Task Falls_silent_within_a_tenth_of_a_second_and_without_a_click()
    {
        for (var round = 0; round < 5; round++)
        {
            using var cancel = new CancellationTokenSource();
            var device = new Device();
            var playing = Task.Run(() => Play(device, [.. Enumerable.Repeat(0.1f, 10 * Rate)], cancel.Token), TestContext.Current.CancellationToken);
            await Task.Delay(150 + 37 * round, TestContext.Current.CancellationToken);
            var asked = MonotonicClock.Shared.Now;
            cancel.Cancel();
            var start = await playing;
            Assert.True(double.IsFinite(start));
            Assert.InRange(device.StoppedAt - asked, 0, 0.1);
            Assert.Equal(0f, device.Handed[^1], 1e-3f);
            Assert.All(device.Handed.Zip(device.Handed.Skip(1)), p => Assert.True(MathF.Abs(p.First - p.Second) < 0.0005f));
            Assert.True(device.Handed.Count < Rate);
        }
    }

    [Fact]
    public void A_device_without_a_position_is_still_dated_by_its_start()
    {
        var device = new Device(tellsPosition: false);
        Assert.InRange(Play(device, new float[Rate / 5], Token) - device.StartedAt, -0.01, 0.01);
    }

    [Fact]
    public void A_lost_or_stuck_device_ends_with_an_error_and_is_stopped()
    {
        var lost = new Device { FailAfter = 0.1 };
        Assert.ThrowsAny<Exception>(() => Play(lost, new float[2 * Rate], Token));
        Assert.True(double.IsFinite(lost.StoppedAt));
        var stuck = new Device { Stalled = true };
        Assert.Throws<IOException>(() => Play(stuck, new float[2 * Rate], Token));
        Assert.InRange(stuck.StoppedAt - stuck.StartedAt, 0.9, 1.5);
    }

    [Theory]
    [InlineData(-20, true)]
    [InlineData(-19.8, false)]
    [InlineData(0, false)]
    public void Nothing_louder_than_the_limit_is_played(double level, bool accepted)
    {
        var sine = Signals.Sine(Rate, 0.1, 1000, level);
        if (accepted) SpeakerPlayback.Check(sine, Rate);
        else Assert.Throws<ArgumentException>(() => { _ = new WasapiSpeakerOutput().PlayAsync(sine, Rate, Token); });
    }

    [Fact]
    public async Task Nonsense_is_refused_and_a_cancelled_sound_never_starts()
    {
        var speaker = new WasapiSpeakerOutput();
        Assert.Throws<ArgumentException>(() => { _ = speaker.PlayAsync(new[] { float.NaN }, Rate, Token); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = speaker.PlayAsync(new float[10], 100, Token); });
        Assert.Throws<ArgumentException>(() => { _ = speaker.PlayAsync(new float[61 * Rate], Rate, Token); });
        Assert.True(double.IsNaN(await speaker.PlayAsync(new float[Rate], Rate, new CancellationToken(true))));
        Assert.True(double.IsNaN(await speaker.PlayAsync(ReadOnlyMemory<float>.Empty, Rate, Token)));
    }
}

[Trait("Category", "Hardware")]
[Collection("Audio hardware")]
public sealed class SpeakerHardwareTests(ITestOutputHelper output)
{
    /// <summary>The only test that makes a sound: 0.2 s at -60 dBFS.</summary>
    [Fact]
    public async Task Default_loudspeakers_play_a_barely_audible_tone_and_keep_their_volume()
    {
        var speaker = new WasapiSpeakerOutput();
        if (speaker.GetDefault() is not { } before) { Assert.Skip("No loudspeakers on this PC."); return; }
        output.WriteLine($"headphones: {before.IsHeadphones}, volume {before.Volume:P0}, muted: {before.Muted}, {before.SampleRate} Hz");
        var asked = MonotonicClock.Shared.Now;
        var start = await speaker.PlayAsync(Signals.Sine(48000, 0.2, 440, -60), 48000, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var ended = MonotonicClock.Shared.Now;
        output.WriteLine($"first sample {(start - asked) * 1000:0.0} ms after the call, returned after {(ended - asked) * 1000:0} ms");
        Assert.InRange(start - asked, 0, 1);
        Assert.InRange(ended - start, 0.15, 0.8);
        var after = speaker.GetDefault()!;
        Assert.Equal((before.Volume, before.Muted), (after.Volume, after.Muted));
    }
}
