using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe.Tests;

/// <summary>Scratch folder for one test, below the temp folder.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("noisetrace-probe-test-").FullName;

    public void Dispose()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                Directory.Delete(Path, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100); // a browser that is shutting down may still hold a file
            }
        }
    }
}

internal static class Eventually
{
    public static async Task TrueAsync(Func<bool> condition, string what, double seconds = 5)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail($"Timed out waiting for: {what}");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}

/// <summary>A started server on loopback that records its events.</summary>
internal sealed class ServerUnderTest : IAsyncDisposable
{
    private readonly TempFolder _folder = new();

    public ProbeServer Server { get; }
    public IClock Clock { get; }
    public ConcurrentQueue<ProbeStatus> Statuses { get; } = new();
    public ConcurrentQueue<PendingConfirmation> Confirmations { get; } = new();
    public ConcurrentQueue<ProbePositionAnnouncement> Positions { get; } = new();
    public ProbeServerOptions Options { get; }

    /// <summary>Not started yet.</summary>
    public ServerUnderTest(IClock? clock = null, Func<ProbeServerOptions, ProbeServerOptions>? change = null)
    {
        Clock = clock ?? MonotonicClock.Shared;
        Server = new ProbeServer(clock: Clock);
        Server.StatusChanged += Statuses.Enqueue;
        Server.ConfirmationRequested += Confirmations.Enqueue;
        Server.PositionAnnounced += Positions.Enqueue;
        var options = new ProbeServerOptions { CertificateDirectory = _folder.Path, Address = IPAddress.Loopback };
        Options = change?.Invoke(options) ?? options;
    }

    public static async Task<ServerUnderTest> StartAsync(Func<ProbeServerOptions, ProbeServerOptions>? change = null, IClock? clock = null)
    {
        var sut = new ServerUnderTest(clock, change);
        await sut.Server.StartAsync(sut.Options, TestContext.Current.CancellationToken);
        return sut;
    }

    public TestPhone NewPhone(double clockOffset = 5000) => new(Server.Status, clockOffset, Clock);

    /// <summary>Pairs a phone and confirms it on the desktop side.</summary>
    public async Task<TestPhone> PairAsync(double clockOffset = 5000)
    {
        var phone = NewPhone(clockOffset);
        await phone.PairAsync(Server.Pairing!.Url);
        await Eventually.TrueAsync(() => Server.PendingConfirmation is not null, "confirmation request");
        Assert.True(Server.PendingConfirmation!.Confirm());
        await phone.ExpectAsync("confirmed");
        // The phones of the tests send sound from a second ago. It needs aligned clocks; real sound arrives within milliseconds.
        for (var i = 0; i < 200 && !double.IsFinite(Server.Status.RoundTripMs); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        return phone;
    }

    public Task StateAsync(ProbeState state, double seconds = 5) =>
        Eventually.TrueAsync(() => Server.Status.State == state, $"state {state} (is {Server.Status.State})", seconds);

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        _folder.Dispose();
    }
}

/// <summary>Collects the blocks of a source.</summary>
internal sealed class BlockRecorder
{
    public sealed record Block(float[] Samples, int Rate, double Timestamp, long Index, AudioBlockFlags Flags);

    private readonly ConcurrentQueue<Block> _blocks = new();

    public BlockRecorder(IAudioSource source) => source.BlockAvailable += (in AudioBlock b) =>
        _blocks.Enqueue(new Block(b.Samples.ToArray(), b.SampleRate, b.Timestamp, b.SampleIndex, b.Flags));

    public Block[] Blocks => [.. _blocks];
    public int Count => _blocks.Count;
}

/// <summary>
/// The phone side of the protocol, written against docs/PROBE_PROTOCOL.md: handshake, pings, audio chunks. Its clock
/// runs a fixed offset away from the PC clock. Only the certificate with the fingerprint shown by the PC is accepted.
/// </summary>
internal sealed class TestPhone : IAsyncDisposable
{
    private readonly ProbeStatus _server;
    private readonly IClock _clock;
    private readonly ClientWebSocket _socket = new();
    private readonly Channel<JsonElement> _inbox = Channel.CreateUnbounded<JsonElement>();
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private Task _reader = Task.CompletedTask;

    public TestPhone(ProbeStatus server, double clockOffset, IClock? clock = null)
    {
        _server = server;
        _clock = clock ?? MonotonicClock.Shared;
        ClockOffset = clockOffset;
        Origin = server.Origin!;
        _socket.Options.UseDefaultCredentials = false;
        _socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            certificate is not null && ProbeCertificates.Fingerprint(new X509Certificate2(certificate)) == server.CertificateSha256;
    }

    public double ClockOffset { get; }
    public string Origin { get; set; }
    public string SubProtocol { get; set; } = ProbeProtocol.SubProtocol;
    public string ClockId { get; set; } = Guid.NewGuid().ToString("N");
    public string UserAgent { get; set; } = "Mozilla/5.0 (Linux; Android 16; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/159.0.0.0 Mobile Safari/537.36";
    public bool AnswerPings { get; set; } = true;
    /// <summary>Everything that has arrived and nobody has read, pings only when <see cref="AnswerPings"/> is off.</summary>
    public ChannelReader<JsonElement> Inbox => _inbox.Reader;
    public int PingsAnswered { get; private set; }
    public string? SessionId { get; set; }
    public byte[]? ResumeSecret { get; set; }
    public string? Code { get; set; }
    public JsonElement Welcome { get; set; }

    /// <summary>Converts PC clock seconds to this phone's clock in milliseconds.</summary>
    public double PhoneMs(double pcSeconds) => (pcSeconds + ClockOffset) * 1000;

    public async Task ConnectAsync()
    {
        _socket.Options.SetRequestHeader("Origin", Origin);
        _socket.Options.SetRequestHeader("User-Agent", UserAgent);
        _socket.Options.AddSubProtocol(SubProtocol);
        await _socket.ConnectAsync(new Uri($"wss://{_server.Address}:{_server.Port}/ws"), TestContext.Current.CancellationToken);
        _reader = Task.Run(ReadLoopAsync);
    }

    /// <summary>The one-time token in a pairing link; the rest of the fragment is for the native app.</summary>
    public static byte[] TokenOf(string pairingUrl)
    {
        Assert.True(PairingCrypto.TryFromBase64Url(new Uri(pairingUrl).Fragment.TrimStart('#').Split('.')[0], 16, out var token));
        return token;
    }

    public async Task PairAsync(string pairingUrl)
    {
        var token = TokenOf(pairingUrl);
        await ConnectAsync();
        var (serverNonce, clientNonce) = await AuthenticateAsync("pair", token);
        Welcome = await ExpectAsync("welcome");
        Assert.Equal(PairingCrypto.ToBase64Url(PairingCrypto.ComputeMac(token, "noisetrace-probe/1 server", serverNonce, clientNonce)),
            Welcome.GetProperty("proof").GetString());
        SessionId = Welcome.GetProperty("session").GetString();
        Assert.True(PairingCrypto.TryFromBase64Url(Welcome.GetProperty("resume").GetString(), 16, out var secret));
        ResumeSecret = secret;
        Code = PairingCrypto.ConfirmCode(token, serverNonce, clientNonce);
    }

    /// <summary>Opens a new connection and resumes the session of <paramref name="previous"/>.</summary>
    public async Task ResumeAsync(TestPhone previous)
    {
        SessionId = previous.SessionId;
        ResumeSecret = previous.ResumeSecret;
        Code = previous.Code;
        await ConnectAsync();
        await AuthenticateAsync("resume", ResumeSecret!);
        Welcome = await ExpectAsync("welcome");
    }

    public async Task<(byte[] ServerNonce, byte[] ClientNonce)> AuthenticateAsync(string mode, byte[] key)
    {
        var clientNonce = PairingCrypto.RandomBytes(16);
        await SendAsync(new { type = "hello", proto = 1, mode, nonce = PairingCrypto.ToBase64Url(clientNonce), session = SessionId, clock = ClockId });
        var challenge = await ExpectAsync("challenge");
        Assert.True(PairingCrypto.TryFromBase64Url(challenge.GetProperty("nonce").GetString(), 16, out var serverNonce));
        var mac = PairingCrypto.ComputeMac(key, "noisetrace-probe/1 " + mode, serverNonce, clientNonce);
        await SendAsync(new { type = "auth", mac = PairingCrypto.ToBase64Url(mac) });
        return (serverNonce, clientNonce);
    }

    public Task SendAsync(object message) => SendTextAsync(JsonSerializer.Serialize(message));

    public Task SendTextAsync(string text) => SendRawAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text);

    public async Task SendRawAsync(byte[] bytes, WebSocketMessageType type)
    {
        await _sendGate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            await _socket.SendAsync(bytes, type, true, TestContext.Current.CancellationToken);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    /// <summary>Sends one chunk. <paramref name="availableAtPc"/> is the PC time at which the last frame was captured.</summary>
    public Task SendChunkAsync(ReadOnlySpan<float> samples, long firstFrame, int rate, double availableAtPc,
        ProbeSampleFormat format = ProbeSampleFormat.Float32, uint epoch = 1, byte flags = 0) =>
        SendRawAsync(Chunk(samples, firstFrame, rate, PhoneMs(availableAtPc), format, epoch, flags), WebSocketMessageType.Binary);

    public static byte[] Chunk(ReadOnlySpan<float> samples, long firstFrame, int rate, double phoneMs,
        ProbeSampleFormat format, uint epoch, byte flags)
    {
        var bytesPerSample = format == ProbeSampleFormat.Float32 ? 4 : 2;
        var message = new byte[32 + samples.Length * bytesPerSample];
        AudioChunkHeader.Write(message, format, flags, epoch, firstFrame, samples.Length, rate, phoneMs);
        var payload = message.AsSpan(32);
        if (format == ProbeSampleFormat.Float32)
        {
            MemoryMarshal.AsBytes(samples).CopyTo(payload);
        }
        else
        {
            for (var i = 0; i < samples.Length; i++)
                BitConverter.TryWriteBytes(payload[(i * 2)..], (short)Math.Round(samples[i] * 32768));
        }
        return message;
    }

    /// <summary>Waits for a message of the given type, skipping others.</summary>
    public async Task<JsonElement> ExpectAsync(string type)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var seen = new List<string>();
        try
        {
            await foreach (var message in _inbox.Reader.ReadAllAsync(timeout.Token))
            {
                var actual = message.GetProperty("type").GetString();
                if (actual == type) return message;
                seen.Add(message.GetRawText());
            }
        }
        catch (OperationCanceledException)
        {
        }
        throw new Xunit.Sdk.XunitException($"No '{type}' message. Received: {string.Join(", ", seen)}");
    }

    public async Task<string?> ExpectByeAsync() => (await ExpectAsync("bye")).GetProperty("reason").GetString();

    /// <summary>Drops the TCP connection without a closing handshake, as when Wi-Fi disappears.</summary>
    public async Task DropAsync()
    {
        _socket.Abort();
        await _reader;
    }

    public async ValueTask DisposeAsync()
    {
        _socket.Abort();
        await _reader;
        _socket.Dispose();
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                var length = 0;
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer.AsMemory(length), CancellationToken.None);
                    length += result.Count;
                } while (!result.EndOfMessage);
                var received = _clock.Now;
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                    return;
                }
                using var document = JsonDocument.Parse(buffer.AsMemory(0, length));
                var message = document.RootElement.Clone();
                if (!AnswerPings || message.GetProperty("type").GetString() != "ping")
                {
                    _inbox.Writer.TryWrite(message);
                }
                else
                {
                    await SendAsync(new { type = "pong", id = message.GetProperty("id").GetInt32(), t2 = PhoneMs(received), t3 = PhoneMs(_clock.Now) });
                    PingsAnswered++;
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
        finally
        {
            _inbox.Writer.TryComplete();
        }
    }
}
