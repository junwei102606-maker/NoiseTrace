using System.Net.WebSockets;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe.Tests;

/// <summary>Audio from a scripted phone through the real listener to an <see cref="IAudioSource"/>.</summary>
public class StreamingTests(ITestOutputHelper output)
{
    private const int Chunk = 2048;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static float[] Tone(long first, int count, int rate, double hz = 1000, double amplitude = 0.3)
    {
        var samples = new float[count];
        for (var i = 0; i < count; i++) samples[i] = (float)(amplitude * Math.Sin(2 * Math.PI * hz * (first + i) / rate));
        return samples;
    }

    /// <summary>Sends chunks whose capture started at PC time <paramref name="start"/>; all of them lie in the past.</summary>
    private static async Task SendAsync(TestPhone phone, double start, long firstFrame, int chunks, int rate,
        ProbeSampleFormat format = ProbeSampleFormat.Float32, uint epoch = 1, byte flags = 0)
    {
        for (var i = 0; i < chunks; i++)
        {
            var first = firstFrame + i * Chunk;
            await phone.SendChunkAsync(Tone(first, Chunk, rate), first, rate, start + (first + Chunk) / (double)rate, format, epoch,
                i == 0 ? flags : (byte)0);
        }
    }

    [Theory]
    [InlineData(48000, ProbeSampleFormat.Float32)]
    [InlineData(44100, ProbeSampleFormat.Int16)]
    public async Task Samples_rate_and_timestamps_arrive_intact(int rate, ProbeSampleFormat format)
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var source = sut.Server.CreateAudioSource();
        var recorder = new BlockRecorder(source);
        await source.StartAsync(Ct);
        Assert.Equal((AudioSourceState.Recovering, AudioIssue.DeviceNotFound), (source.Status.State, source.Status.Issue));
        Assert.Equal((AudioSourceKind.PhoneProbe, DataOrigin.Real), (source.Device.Kind, source.Device.Origin));

        await using var phone = await sut.PairAsync(clockOffset: 1234.5);
        await phone.SendAsync(new
        {
            type = "capture", sampleRate = rate, channelCount = 1, echoCancellation = false, noiseSuppression = false, autoGainControl = true,
        });
        await Eventually.TrueAsync(() => phone.PingsAnswered >= 5, "time sync");

        const int chunks = 45;
        var start = MonotonicClock.Shared.Now - chunks * Chunk / (double)rate - 0.01;
        await SendAsync(phone, start, 0, chunks, rate, format);
        await Eventually.TrueAsync(() => recorder.Count == chunks, "all blocks");

        var blocks = recorder.Blocks;
        var worst = 0.0;
        for (var i = 0; i < chunks; i++)
        {
            var expected = Tone(i * Chunk, Chunk, rate);
            Assert.Equal(i * Chunk, blocks[i].Index);
            Assert.Equal(rate, blocks[i].Rate);
            Assert.Equal(AudioBlockFlags.TimestampEstimated, blocks[i].Flags);
            if (format == ProbeSampleFormat.Float32) Assert.Equal(expected, blocks[i].Samples);
            else for (var n = 0; n < Chunk; n++) Assert.Equal(expected[n], blocks[i].Samples[n], 0.5 / 32768 + 1e-7);
            worst = Math.Max(worst, Math.Abs(blocks[i].Timestamp - (start + i * Chunk / (double)rate)));
        }
        output.WriteLine($"worst timestamp error {worst * 1000:0.000} ms, round trip {sut.Server.Status.RoundTripMs:0.00} ms");
        Assert.True(worst < 0.005, $"timestamp error {worst * 1000:0.00} ms");

        var status = sut.Server.Status;
        Assert.Equal(ProbeState.Streaming, status.State);
        Assert.Equal((rate, format, 0L, 0L), (status.SampleRate, status.Format, status.Gaps, status.FramesLost));
        Assert.Equal(chunks * Chunk / (double)rate, status.SecondsReceived, 1e-9);
        Assert.Equal(1234.5, status.ClockOffsetSeconds, 0.005);
        Assert.Equal((Tristate.No, Tristate.Yes), (status.Client!.EchoCancellation, status.Client.AutoGainControl));
        Assert.Equal(AudioSourceState.Running, source.Status.State);
        Assert.Equal(rate, source.SampleRate);
        Assert.Equal(new AudioFormat(rate, 1, format == ProbeSampleFormat.Int16 ? 16 : 32, format == ProbeSampleFormat.Float32), source.Status.Format);
        Assert.Equal(Tristate.Yes, source.Status.SystemEffectsEnabled); // the phone admits to automatic gain

        // Without further audio the probe falls back to Connected and the source says so.
        await sut.StateAsync(ProbeState.Connected);
        await Eventually.TrueAsync(() => source.Status.State == AudioSourceState.Recovering, "source notices the pause");
        Assert.Equal(AudioIssue.None, source.Status.Issue);

        await source.StopAsync();
        await SendAsync(phone, start, chunks * Chunk, 2, rate, format);
        await sut.StateAsync(ProbeState.Streaming);
        Assert.Equal(chunks, recorder.Count); // a stopped source stays silent
    }

    [Fact]
    public async Task Missing_frames_and_interruptions_become_discontinuities()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var source = sut.Server.CreateAudioSource();
        var recorder = new BlockRecorder(source);
        await source.StartAsync(Ct);
        await using var phone = await sut.PairAsync();
        await Eventually.TrueAsync(() => phone.PingsAnswered >= 3, "time sync");

        const int rate = 48000;
        var start = MonotonicClock.Shared.Now - 3;
        await SendAsync(phone, start, 0, 10, rate);
        await phone.SendAsync(new { type = "gap", frames = 3 * Chunk, reason = "overflow" });
        await SendAsync(phone, start, 13 * Chunk, 5, rate);                         // 3 chunks missing
        await SendAsync(phone, start + 0.4, 18 * Chunk, 5, rate, flags: 1);         // capture paused for 0.4 s, counter did not move
        await SendAsync(phone, start + 1.2, 128, 5, rate, epoch: 2);                // microphone restarted
        await SendAsync(phone, start, 22 * Chunk, 1, rate, epoch: 1);               // straggler of the old epoch
        await SendAsync(phone, start + 1.2, 128 + 5 * Chunk, 1, rate, epoch: 2);
        await Eventually.TrueAsync(() => recorder.Count == 26, $"26 blocks (got {recorder.Count})");

        var blocks = recorder.Blocks;
        var broken = Enumerable.Range(0, blocks.Length).Where(i => blocks[i].Flags.HasFlag(AudioBlockFlags.Discontinuity));
        Assert.Equal([10, 15, 20], broken);
        Assert.Equal(Enumerable.Range(0, 26).Select(i => (long)i * Chunk), blocks.Select(b => b.Index)); // never zero-filled
        Assert.Equal(start + 13 * Chunk / (double)rate, blocks[10].Timestamp, 0.005);
        Assert.Equal(start + 0.4 + 18 * Chunk / (double)rate, blocks[15].Timestamp, 0.005);
        Assert.Equal(start + 1.2 + 128 / (double)rate, blocks[20].Timestamp, 0.005);
        Assert.Equal(3 * Chunk, sut.Server.Status.FramesLost);
        Assert.Equal(2, sut.Server.Status.Gaps);
        Assert.Equal(3, source.Status.Glitches);
    }

    [Fact]
    public async Task A_dropped_connection_resumes_without_pairing_and_without_losing_audio()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var source = sut.Server.CreateAudioSource();
        var recorder = new BlockRecorder(source);
        await source.StartAsync(Ct);
        const int rate = 48000;
        var start = MonotonicClock.Shared.Now - 1;
        await using var phone = await sut.PairAsync();
        await SendAsync(phone, start, 0, 10, rate);
        await Eventually.TrueAsync(() => recorder.Count == 10, "first blocks");

        await phone.DropAsync();
        await sut.StateAsync(ProbeState.Reconnecting);
        await Eventually.TrueAsync(() => source.Status.Issue == AudioIssue.ConnectionLost, "connection loss at the source");
        Assert.Equal(AudioSourceState.Recovering, source.Status.State);
        Assert.InRange(sut.Server.Status.ReconnectSecondsRemaining, 55, 60);
        Assert.Null(sut.Server.Pairing);

        // A stranger who does not know the secret gets nowhere, and the session survives the attempt.
        await using (var stranger = sut.NewPhone())
        {
            await stranger.ConnectAsync();
            stranger.SessionId = phone.SessionId;
            await stranger.AuthenticateAsync("resume", PairingCrypto.RandomBytes(16));
            Assert.Equal("auth-failed", await stranger.ExpectByeAsync());
        }

        await using var back = sut.NewPhone();
        back.ClockId = phone.ClockId;
        await back.ResumeAsync(phone);
        Assert.True(back.Welcome.GetProperty("confirmed").GetBoolean());
        Assert.Equal(1, back.Welcome.GetProperty("epoch").GetInt32());
        Assert.Equal(10 * Chunk, back.Welcome.GetProperty("nextFrame").GetInt64());
        Assert.False(back.Welcome.TryGetProperty("resume", out _));

        await SendAsync(back, start, 8 * Chunk, 12, rate); // the phone resends two chunks the PC already has
        await Eventually.TrueAsync(() => recorder.Count == 20, "blocks after the resume");
        await Task.Delay(50, Ct);
        var blocks = recorder.Blocks;
        Assert.Equal(20, blocks.Length);
        Assert.DoesNotContain(blocks, b => b.Flags.HasFlag(AudioBlockFlags.Discontinuity));
        for (var i = 0; i < 20; i++) Assert.Equal(Tone(i * Chunk, Chunk, rate), blocks[i].Samples);
        Assert.Equal((AudioSourceState.Running, 1), (source.Status.State, source.Status.Reconnects));
        Assert.Equal(1, sut.Server.Status.Reconnects);
        Assert.Single(sut.Confirmations);
    }

    [Fact]
    public async Task A_resume_replaces_a_connection_that_only_looks_alive()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var phone = await sut.PairAsync();
        await using var back = sut.NewPhone();
        await back.ResumeAsync(phone);
        Assert.Equal("superseded", await phone.ExpectByeAsync());
        await Task.Delay(100, Ct);
        Assert.Equal(ProbeState.Connected, sut.Server.Status.State);
    }

    [Fact]
    public async Task The_session_ends_when_the_grace_period_is_over()
    {
        await using var sut = await ServerUnderTest.StartAsync(o => o with { ReconnectGracePeriod = TimeSpan.FromMilliseconds(200) });
        await using var source = sut.Server.CreateAudioSource();
        await source.StartAsync(Ct);
        var phone = await sut.PairAsync();
        await SendAsync(phone, MonotonicClock.Shared.Now - 1, 0, 3, 48000);
        await Eventually.TrueAsync(() => source.Status.State == AudioSourceState.Running, "audio");
        await phone.DisposeAsync();

        await sut.StateAsync(ProbeState.Listening);
        await Eventually.TrueAsync(() => source.Status.State == AudioSourceState.Stopped, "source stopped");
        Assert.Equal(AudioIssue.ConnectionLost, source.Status.Issue);
        Assert.NotNull(sut.Server.Pairing);

        await using var late = sut.NewPhone();
        late.SessionId = phone.SessionId;
        await late.ConnectAsync();
        await late.SendAsync(new { type = "hello", proto = 1, mode = "resume", nonce = PairingCrypto.ToBase64Url(new byte[16]), session = phone.SessionId });
        Assert.Equal("expired", await late.ExpectByeAsync());
        Assert.Equal(0, sut.Server.Status.FailedAttempts);

        // The same source works again with the next phone.
        await source.StartAsync(Ct);
        await using var next = await sut.PairAsync();
        await SendAsync(next, MonotonicClock.Shared.Now - 1, 0, 3, 44100);
        await Eventually.TrueAsync(() => source.Status.State == AudioSourceState.Running, "audio from the next phone");
        Assert.Equal(44100, source.SampleRate);
    }

    [Fact]
    public async Task A_silent_connection_is_dropped()
    {
        await using var sut = await ServerUnderTest.StartAsync(o => o with { IdleTimeout = TimeSpan.FromMilliseconds(300) });
        await using var phone = sut.NewPhone();
        phone.AnswerPings = false;
        await phone.PairAsync(sut.Server.Pairing!.Url);
        sut.Server.PendingConfirmation!.Confirm();
        await sut.StateAsync(ProbeState.Reconnecting);
    }

    [Fact]
    public async Task Malformed_audio_ends_the_session_and_unusable_samples_do_not_reach_the_source()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var source = sut.Server.CreateAudioSource();
        var recorder = new BlockRecorder(source);
        await source.StartAsync(Ct);
        var now = MonotonicClock.Shared.Now;

        await using (var phone = await sut.PairAsync())
        {
            await SendAsync(phone, now - 1, 0, 2, 48000);
            var bad = Tone(0, Chunk, 48000);
            bad[7] = float.NaN;
            await phone.SendChunkAsync(bad, 2 * Chunk, 48000, now - 1 + 3 * Chunk / 48000.0);
            await SendAsync(phone, now - 1, 3 * Chunk, 1, 48000);
            await Eventually.TrueAsync(() => recorder.Count == 3, "blocks around the bad chunk");
            Assert.True(recorder.Blocks[2].Flags.HasFlag(AudioBlockFlags.Discontinuity));
            Assert.Equal(Chunk, sut.Server.Status.FramesLost);

            await phone.SendRawAsync(new byte[40], WebSocketMessageType.Binary);
            Assert.Equal("protocol", await phone.ExpectByeAsync());
            await sut.StateAsync(ProbeState.Listening);
        }

        await using (var eager = sut.NewPhone())
        {
            await eager.PairAsync(sut.Server.Pairing!.Url);
            await SendAsync(eager, now - 1, 0, 1, 48000); // before anyone confirmed
            Assert.Equal("protocol", await eager.ExpectByeAsync());
            await sut.StateAsync(ProbeState.Listening);
        }

        await using var flooding = await sut.PairAsync();
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            for (var i = 0; i < 2000; i++) await flooding.SendAsync(new { type = "status", hidden = false });
            await flooding.ExpectAsync("never");
        });
        await sut.StateAsync(ProbeState.Listening);
        Assert.Equal(3, recorder.Count);
    }

    [Fact]
    public async Task Starting_a_source_while_the_phone_streams_returns_running()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var phone = await sut.PairAsync();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var start = MonotonicClock.Shared.Now;
        var sender = Task.Run(async () =>
        {
            for (var i = 0L; !stop.IsCancellationRequested; i++)
            {
                await SendAsync(phone, start, i * Chunk, 1, 48000);
                await Task.Delay(40, CancellationToken.None);
            }
        }, Ct);
        await sut.StateAsync(ProbeState.Streaming);
        await using var source = sut.Server.CreateAudioSource();
        await source.StartAsync(Ct);
        Assert.Equal((AudioSourceState.Running, 48000), (source.Status.State, source.SampleRate));
        await stop.CancelAsync();
        await sender;
        sut.Server.Disconnect();
        await Eventually.TrueAsync(() => source.Status.State == AudioSourceState.Stopped, "source stopped");
        Assert.Equal(AudioIssue.None, source.Status.Issue);
    }
}
