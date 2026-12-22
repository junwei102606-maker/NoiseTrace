using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe.Tests;

public class NativeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_paired_phone_returns_without_a_new_code_even_after_a_restart_of_the_PC_side()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        using var native = new NativePhone();
        var pin = NativePhone.PinOf(sut.Server.Pairing!.Url);
        var port = sut.Server.Status.Port;
        Assert.InRange(sut.Server.Pairing.QrModules.GetLength(0), 21, 41); // still easy to scan
        Assert.Empty(sut.Server.PairedDevices);

        await using (var phone = await native.PairAsync(sut))
        {
            var client = sut.Server.Status.Client!;
            Assert.Equal((ProbeBrowserFamily.NativeApp, true, "Pixel 9", "0.10.0", native.Id),
                (client.Browser, client.IsNativeApp, client.DeviceName, client.BrowserVersion, client.DeviceId));
            Assert.False(phone.Welcome.TryGetProperty("resume", out _)); // the phone's key takes the place of a shared secret
            Assert.False(phone.Welcome.GetProperty("files").GetBoolean());
            await phone.SendAsync(new { type = "bye" });
            await sut.StateAsync(ProbeState.Listening);
        }
        var device = Assert.Single(sut.Server.PairedDevices);
        Assert.Equal((native.Id, "Pixel 9"), (device.Id, device.Name));

        await sut.Server.StopAsync();
        await sut.Server.StartAsync(sut.Options, Ct);
        Assert.Equal(port, sut.Server.Status.Port); // where the phone looks for it
        Assert.Equal(pin, NativePhone.PinOf(sut.Server.Pairing!.Url));
        Assert.Single(sut.Server.PairedDevices);

        await using var back = await native.ReturnAsync(sut, pin);
        Assert.True(back.Welcome.GetProperty("confirmed").GetBoolean());
        Assert.False(back.Welcome.TryGetProperty("nextFrame", out _));
        Assert.Equal((ProbeState.Connected, "Pixel 9"), (sut.Server.Status.State, sut.Server.Status.Client!.DeviceName));
        Assert.Null(sut.Server.Pairing);
        Assert.Null(sut.Server.Status.ConfirmCode);
        Assert.Single(sut.Confirmations);
    }

    [Fact]
    public async Task A_taken_port_is_no_obstacle()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        using var native = new NativePhone();
        await (await native.PairAsync(sut)).DisposeAsync();
        var port = sut.Server.Status.Port;
        await sut.Server.StopAsync();
        var blocker = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
        blocker.Start();
        await sut.Server.StartAsync(sut.Options, Ct);
        Assert.NotEqual(port, sut.Server.Status.Port);
        blocker.Stop();
    }

    [Fact]
    public async Task Secrets_work_once_in_time_and_only_for_the_certificate_the_phone_sees()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        using var native = new NativePhone();
        var url = sut.Server.Pairing!.Url;
        var (token, pin) = (TestPhone.TokenOf(url), NativePhone.PinOf(url));

        // Somebody in the middle ends TLS with a certificate of their own: the phone's answer covers that one and is worthless here.
        await using (var relayed = await native.AuthenticateAsync(sut, token, RandomNumberGenerator.GetBytes(32)))
            Assert.Equal("auth-failed", await relayed.ExpectByeAsync());
        await using (var guess = await native.AuthenticateAsync(sut, RandomNumberGenerator.GetBytes(16), pin))
            Assert.Equal("auth-failed", await guess.ExpectByeAsync());
        Assert.Equal(2, sut.Server.Status.FailedAttempts);

        // The token is right, but the phone does not own the key it presents.
        using var stolen = new NativePhone { Key = ECDsa.Create(ECCurve.NamedCurves.nistP256) };
        await using (var thief = await stolen.AuthenticateAsync(sut, token, pin))
            Assert.Equal("auth-failed", await thief.ExpectByeAsync());

        await using (var phone = await native.PairAsync(sut))
        {
            sut.Server.Disconnect();
            Assert.Equal("disconnected", await phone.ExpectByeAsync());
        }

        // Replay of the used token against the new one.
        using var second = new NativePhone();
        await using (var replay = await second.AuthenticateAsync(sut, token, pin))
            Assert.Equal("auth-failed", await replay.ExpectByeAsync());
        Assert.Single(sut.Server.PairedDevices);

        await using var late = await ServerUnderTest.StartAsync(o => o with { PairingTokenLifetime = TimeSpan.FromMilliseconds(1) });
        await Task.Delay(20, Ct);
        await using var expired = NativePhone.Connection(late);
        await expired.ConnectAsync();
        await expired.SendAsync(new { type = "hello", proto = 2, mode = "pair", nonce = PairingCrypto.ToBase64Url(new byte[16]) });
        Assert.Equal("expired", await expired.ExpectByeAsync());
    }

    [Fact]
    public async Task A_phone_that_was_refused_forgotten_or_never_known_stays_out()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        using var native = new NativePhone();
        var url = sut.Server.Pairing!.Url;

        await using (var refused = await native.AuthenticateAsync(sut, TestPhone.TokenOf(url), NativePhone.PinOf(url)))
        {
            await refused.ExpectAsync("welcome");
            sut.Server.PendingConfirmation!.Reject();
            Assert.Equal("rejected", await refused.ExpectByeAsync());
        }
        Assert.Empty(sut.Server.PairedDevices);
        await ExpectUnknownAsync();

        await using (var phone = await native.PairAsync(sut))
        {
            Assert.False(sut.Server.ForgetDevice("somebody else"));
            Assert.True(sut.Server.ForgetDevice(native.Id));
            Assert.Equal("revoked", await phone.ExpectByeAsync());
        }
        await sut.StateAsync(ProbeState.Listening);
        Assert.Empty(sut.Server.PairedDevices);
        await ExpectUnknownAsync();
        await sut.Server.StopAsync();
        await sut.Server.StartAsync(sut.Options, Ct);
        await ExpectUnknownAsync(); // also after a restart
        Assert.Equal(0, sut.Server.Status.FailedAttempts);

        async Task ExpectUnknownAsync()
        {
            await using var phone = NativePhone.Connection(sut);
            await phone.ConnectAsync();
            await phone.SendAsync(new { type = "hello", proto = 2, mode = "device", device = native.Id, nonce = PairingCrypto.ToBase64Url(new byte[16]) });
            Assert.Equal("unknown-device", await phone.ExpectByeAsync());
        }
    }

    [Fact]
    public async Task Knowing_the_id_of_a_paired_phone_is_not_enough()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        using var native = new NativePhone();
        var pin = NativePhone.PinOf(sut.Server.Pairing!.Url);
        await using var phone = await native.PairAsync(sut);

        native.Key = ECDsa.Create(ECCurve.NamedCurves.nistP256); // same id, other private key
        await using (var impostor = await native.AuthenticateAsync(sut, null, pin))
            Assert.Equal("auth-failed", await impostor.ExpectByeAsync());
        Assert.Equal(ProbeState.Connected, sut.Server.Status.State);

        // Resetting the certificate is a new identity: nobody is known any more.
        await sut.Server.StopAsync();
        await sut.Server.StartAsync(sut.Options with { ForceNewCertificate = true }, Ct);
        Assert.Empty(sut.Server.PairedDevices);
        Assert.NotEqual(pin, NativePhone.PinOf(sut.Server.Pairing!.Url));
    }

    [Fact]
    public async Task A_lost_connection_continues_the_stream_and_other_phones_wait()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var source = sut.Server.CreateAudioSource();
        var recorder = new BlockRecorder(source);
        await source.StartAsync(Ct);
        using var native = new NativePhone();
        var pin = NativePhone.PinOf(sut.Server.Pairing!.Url);
        var phone = await native.PairAsync(sut);
        await phone.SendAsync(new
        {
            type = "capture", sampleRate = 48000, channelCount = 1, echoCancellation = false, noiseSuppression = false, autoGainControl = false,
            source = "unprocessed",
        });
        var start = MonotonicClock.Shared.Now - 1;
        for (var i = 0; i < 3; i++) await phone.SendChunkAsync(new float[2048], i * 2048, 48000, start + (i + 1) * 2048 / 48000.0);
        await Eventually.TrueAsync(() => recorder.Count == 3, "first blocks");
        await Eventually.TrueAsync(() => source.Status.State == AudioSourceState.Running, "running");
        Assert.Equal(Tristate.Yes, source.Status.RawModeActive);
        Assert.Contains("Pixel 9", source.Device.Name);
        await phone.DropAsync();
        await sut.StateAsync(ProbeState.Reconnecting);

        await using (var second = NativePhone.Connection(sut))
        {
            await second.ConnectAsync();
            await second.SendAsync(new { type = "hello", proto = 2, mode = "pair", nonce = PairingCrypto.ToBase64Url(new byte[16]) });
            Assert.Equal("busy", await second.ExpectByeAsync());
        }

        await using var back = await native.ReturnAsync(sut, pin);
        Assert.Equal((1, 3 * 2048L), (back.Welcome.GetProperty("epoch").GetInt32(), back.Welcome.GetProperty("nextFrame").GetInt64()));
        await back.SendChunkAsync(new float[2048], 3 * 2048, 48000, start + 4 * 2048 / 48000.0);
        await Eventually.TrueAsync(() => recorder.Count == 4, "the next block");
        Assert.DoesNotContain(recorder.Blocks, b => b.Flags.HasFlag(AudioBlockFlags.Discontinuity));
        Assert.Equal(1, sut.Server.Status.Reconnects);

        // The artificial signal of a debug build is never passed off as a real recording.
        await back.SendAsync(new { type = "capture", sampleRate = 48000, source = "test-signal" });
        await Eventually.TrueAsync(() => source.Device.Origin == DataOrigin.Simulated, "simulated origin");
    }

    [Fact]
    public async Task The_map_reaches_the_phone_and_the_phone_may_measure_when_the_PC_allows_it()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        var requests = new ConcurrentQueue<ProbeMeasurementRequest>();
        sut.Server.MeasurementRequested += requests.Enqueue;
        var map = new ProbeMap
        {
            LayoutId = "tower", WantedPositionId = "psu",
            Positions = [new("gpu", "Graphics card") { X = 0.6, Y = 0.5, IsMeasured = true }, new("psu", "Power supply") { X = 0.8, Y = 0.9 }],
        };
        sut.Server.SetMap(map);
        using var native = new NativePhone();
        await using var phone = await native.PairAsync(sut);
        var w = phone.Welcome;
        Assert.Equal(("tower", "psu", "unavailable"),
            (w.GetProperty("layout").GetString(), w.GetProperty("wanted").GetString(), w.GetProperty("measure").GetProperty("state").GetString()));
        Assert.Equal(0.6, w.GetProperty("positions")[0].GetProperty("x").GetDouble());
        Assert.True(w.GetProperty("positions")[0].GetProperty("measured").GetBoolean());

        await phone.SendAsync(new { type = "position", id = "gpu" });
        await phone.ExpectAsync("position");
        await Eventually.TrueAsync(() => !sut.Positions.IsEmpty, "position event");
        Assert.False(sut.Positions.Single().StartsMeasurement);

        await phone.SendAsync(new { type = "measure", start = true, id = "gpu" });
        await phone.ExpectAsync("positions"); // not possible now: the phone gets the current state instead
        sut.Server.SetMap(map with { Measurement = ProbeMeasurementState.Ready });
        Assert.Equal("ready", (await phone.ExpectAsync("positions")).GetProperty("measure").GetProperty("state").GetString());
        Assert.Empty(requests);

        await phone.SendAsync(new { type = "measure", start = true, id = "psu" });
        await Eventually.TrueAsync(() => requests.Count == 1, "start request");
        sut.Server.SetMap(map with { Measurement = ProbeMeasurementState.Settling, MeasuredPositionId = "psu", PhaseSeconds = 1.5 });
        var measure = (await phone.ExpectAsync("positions")).GetProperty("measure");
        Assert.Equal(("settling", "psu", 1.5),
            (measure.GetProperty("state").GetString(), measure.GetProperty("id").GetString(), measure.GetProperty("seconds").GetDouble()));
        await phone.SendAsync(new { type = "measure", start = false });
        await Eventually.TrueAsync(() => requests.Count == 2, "stop request");
        Assert.Equal([new(true, "psu"), new(false, null)], requests);
    }

    private static byte[] Wav(int frames)
    {
        var wav = new byte[44 + frames * 2];
        Random.Shared.NextBytes(wav.AsSpan(44));
        "RIFF"u8.CopyTo(wav);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        return wav; // the receiver looks no further than this; reading the format is the job of the import
    }

    private static async Task SendFileAsync(TestPhone phone, byte[] content, long from = 0)
    {
        for (var at = from; at < content.Length; at += ProbeProtocol.MaxFileChunkBytes)
        {
            var count = (int)Math.Min(ProbeProtocol.MaxFileChunkBytes, content.Length - at);
            var message = new byte[16 + count];
            message[0] = 2;
            BinaryPrimitives.WriteInt64LittleEndian(message.AsSpan(8), at);
            content.AsSpan((int)at, count).CopyTo(message.AsSpan(16));
            await phone.SendRawAsync(message, WebSocketMessageType.Binary);
        }
    }

    [Fact]
    public async Task Recordings_arrive_complete_or_not_at_all()
    {
        using var folder = new TempFolder();
        var target = Path.Combine(folder.Path, "received");
        await using var sut = await ServerUnderTest.StartAsync(o => o with { RecordingsDirectory = target });
        var received = new ConcurrentQueue<ProbeRecording>();
        sut.Server.RecordingReceived += received.Enqueue;
        using var native = new NativePhone();
        await using var phone = await native.PairAsync(sut);
        Assert.True(phone.Welcome.GetProperty("files").GetBoolean());
        var wav = Wav(100_000);
        var hash = PairingCrypto.ToBase64Url(SHA256.HashData(wav));
        object Offer(string id, string sha256, long bytes) => new
        {
            type = "file-offer", id, bytes, sha256, name = @"..\..\evil:" + "\u0001name", startedAt = 1_798_000_000_000, seconds = 2.08,
            layout = "tower", position = "gpu", positionLabel = "显卡外侧", source = "unprocessed", gaps = new[] { new { start = 1.0, seconds = 0.5 } },
        };

        await phone.SendAsync(Offer("a", hash, wav.Length));
        Assert.Equal("a", (await phone.ExpectAsync("file-accept")).GetProperty("id").GetString());
        await SendFileAsync(phone, wav);
        Assert.Equal("a", (await phone.ExpectAsync("file-done")).GetProperty("id").GetString());
        await Eventually.TrueAsync(() => !received.IsEmpty, "recording event");
        var recording = received.Single();
        Assert.Equal(target, Path.GetDirectoryName(recording.Path)); // the name the phone sent is a label, never a path
        Assert.Matches(@"^phone-\d{8}-\d{6}-[0-9a-f]{6}\.wav$", Path.GetFileName(recording.Path));
        Assert.Equal(wav, File.ReadAllBytes(recording.Path));
        Assert.Equal((@"..\..\evil: name", "Pixel 9", "tower", "gpu", "显卡外侧", ProbeCaptureSource.Unprocessed, 2.08),
            (recording.Name, recording.DeviceName, recording.LayoutId, recording.PositionId, recording.PositionLabel, recording.CaptureSource, recording.DurationSeconds));
        Assert.Equal([new ProbeRecordingGap(1, 0.5)], recording.Gaps);

        await phone.SendAsync(Offer("b", PairingCrypto.ToBase64Url(new byte[32]), wav.Length));
        await phone.ExpectAsync("file-accept");
        await phone.SendAsync(Offer("c", hash, wav.Length));
        Assert.Equal("busy", (await phone.ExpectAsync("file-refuse")).GetProperty("reason").GetString());
        await SendFileAsync(phone, wav);
        Assert.Equal("hash", (await phone.ExpectAsync("file-refuse")).GetProperty("reason").GetString());

        await phone.SendAsync(Offer("d", hash, 1L << 33));
        Assert.Equal("too-large", (await phone.ExpectAsync("file-refuse")).GetProperty("reason").GetString());

        await phone.SendAsync(Offer("e", hash, 2000));
        await phone.ExpectAsync("file-accept");
        await SendFileAsync(phone, new byte[2000]);
        Assert.Equal("not-wav", (await phone.ExpectAsync("file-refuse")).GetProperty("reason").GetString());

        // Cancelled, and cut off by a lost connection: nothing stays behind. Audio keeps working in between.
        await phone.SendAsync(Offer("f", hash, wav.Length));
        await phone.ExpectAsync("file-accept");
        await SendFileAsync(phone, wav[..50_000]);
        await phone.SendAsync(new { type = "file-cancel" });
        await phone.SendAsync(Offer("g", hash, wav.Length));
        await phone.ExpectAsync("file-accept");
        await SendFileAsync(phone, wav[..50_000]);
        await phone.SendChunkAsync(new float[2048], 0, 48000, MonotonicClock.Shared.Now);
        await sut.StateAsync(ProbeState.Streaming);
        await phone.DropAsync();
        await sut.StateAsync(ProbeState.Reconnecting);
        await Eventually.TrueAsync(() => Directory.GetFiles(target).Length == 1, "no leftovers");
        Assert.Single(received);
    }

    [Fact]
    public async Task Files_are_refused_unless_a_folder_is_set_and_wrong_offsets_end_the_connection()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        using var native = new NativePhone();
        await using (var phone = await native.PairAsync(sut))
        {
            await phone.SendAsync(new { type = "file-offer", id = "a", bytes = 100, sha256 = PairingCrypto.ToBase64Url(new byte[32]) });
            Assert.Equal("disabled", (await phone.ExpectAsync("file-refuse")).GetProperty("reason").GetString());
        }

        using var folder = new TempFolder();
        await using var open = await ServerUnderTest.StartAsync(o => o with { RecordingsDirectory = folder.Path });
        await using var sender = await native.PairAsync(open);
        var wav = Wav(40_000);
        await sender.SendAsync(new { type = "file-offer", id = "a", bytes = wav.Length, sha256 = PairingCrypto.ToBase64Url(SHA256.HashData(wav)) });
        await sender.ExpectAsync("file-accept");
        await SendFileAsync(sender, wav, from: ProbeProtocol.MaxFileChunkBytes);
        Assert.Equal("protocol", await sender.ExpectByeAsync());
        await open.StateAsync(ProbeState.Listening);
        await Eventually.TrueAsync(() => Directory.GetFiles(folder.Path).Length == 0, "no leftovers");

        // The browser protocol has none of this.
        await using var browser = await open.PairAsync();
        await browser.SendAsync(new { type = "file-offer", id = "a", bytes = 100, sha256 = PairingCrypto.ToBase64Url(new byte[32]) });
        await browser.SendRawAsync([2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1], WebSocketMessageType.Binary);
        Assert.Equal("protocol", await browser.ExpectByeAsync());
        Assert.Empty(Directory.GetFiles(folder.Path));
    }
}
