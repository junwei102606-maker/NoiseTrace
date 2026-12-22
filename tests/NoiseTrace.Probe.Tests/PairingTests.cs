using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace NoiseTrace.Probe.Tests;

/// <summary>The real listener on loopback with a scripted phone: what gets in, what does not.</summary>
public class PairingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static HttpClient NewHttpClient(ProbeStatus status) => new(new SocketsHttpHandler
    {
        UseProxy = false,
        SslOptions = { RemoteCertificateValidationCallback = (_, cert, _, _) =>
            cert is not null && ProbeCertificates.Fingerprint((System.Security.Cryptography.X509Certificates.X509Certificate2)cert) == status.CertificateSha256 },
    }) { BaseAddress = new Uri(status.Origin!) };

    [Fact]
    public async Task Nothing_listens_before_start_and_the_port_is_free_after_stop()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        var port = sut.Server.Status.Port;
        Assert.InRange(port, 1024, 65535);
        Assert.Equal($"https://127.0.0.1:{port}", sut.Server.Status.Origin);

        await sut.Server.StopAsync();

        Assert.Equal(ProbeState.Off, sut.Server.Status.State);
        Assert.Null(sut.Server.Pairing);
        Assert.Equal(0, sut.Server.Status.Port);
        var probe = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        probe.Start();
        probe.Stop();

        // The same port can be requested again right away.
        await sut.Server.StartAsync(sut.Options with { Port = port }, Ct);
        Assert.Equal(port, sut.Server.Status.Port);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.Server.StartAsync(sut.Options, Ct));
        Assert.Equal(ProbeState.Listening, sut.Server.Status.State);
    }

    [Fact]
    public async Task A_port_in_use_and_a_foreign_address_are_reported_as_such()
    {
        using var folder = new TempFolder();
        var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        await using var server = new ProbeServer();
        var options = new ProbeServerOptions { CertificateDirectory = folder.Path, Address = IPAddress.Loopback, Port = ((IPEndPoint)blocker.LocalEndpoint).Port };

        var busy = await Assert.ThrowsAsync<ProbeServerException>(() => server.StartAsync(options, Ct));
        Assert.Equal(ProbeErrorReason.PortInUse, busy.Reason);
        Assert.Equal((ProbeState.Error, ProbeErrorReason.PortInUse), (server.Status.State, server.Status.ErrorReason));

        var foreign = await Assert.ThrowsAsync<ProbeServerException>(() =>
            server.StartAsync(options with { Address = IPAddress.Parse("203.0.113.7"), Port = 0 }, Ct));
        Assert.Equal(ProbeErrorReason.AddressUnavailable, foreign.Reason);

        await Assert.ThrowsAsync<ArgumentException>(() => server.StartAsync(options with { Address = IPAddress.Any }, Ct));

        blocker.Stop();
        await server.StartAsync(options, Ct); // recovers without a new instance
        Assert.Equal(ProbeState.Listening, server.Status.State);
        Assert.Equal(ProbeErrorReason.None, server.Status.ErrorReason);
    }

    [Fact]
    public async Task Page_is_served_with_security_headers_and_nothing_else_is()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        using var http = NewHttpClient(sut.Server.Status);

        foreach (var (path, type) in new[]
                 {
                     ("/", "text/html"), ("/app.css", "text/css"), ("/app.js", "text/javascript"), ("/worker.js", "text/javascript"),
                     ("/capture-worklet.js", "text/javascript"), ("/icon.svg", "image/svg+xml"),
                     ("/strings.en.json", "application/json"), ("/strings.zh-CN.json", "application/json"),
                 })
        {
            using var response = await http.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
            var csp = response.Headers.GetValues("Content-Security-Policy").Single();
            Assert.Contains("default-src 'self'", csp);
            Assert.DoesNotContain("unsafe", csp);
            Assert.False(response.Headers.Contains("Strict-Transport-Security"));
            Assert.False(response.Headers.Contains("Server"));
            Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync(Ct));
        }

        var page = await http.GetStringAsync("/", Ct);
        Assert.DoesNotContain("style=", page);
        Assert.DoesNotMatch(@"<script(?![^>]*\bsrc=)", page);
        Assert.DoesNotMatch(@"(src|href)=""(https?:)?//", page);

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/index.html", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/../appsettings.json", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.DeleteAsync("/", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.UpgradeRequired, (await http.GetAsync("/ws", Ct)).StatusCode);
        using var rebinding = new HttpRequestMessage(HttpMethod.Get, "/") { Headers = { Host = "evil.example" } };
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await http.SendAsync(rebinding, Ct)).StatusCode);
        Assert.Equal(0, sut.Server.Status.FailedAttempts);
    }

    [Fact]
    public async Task WebSocket_requires_the_own_origin_and_the_subprotocol()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var foreign = sut.NewPhone();
        foreign.Origin = "https://evil.example";
        await Assert.ThrowsAsync<WebSocketException>(foreign.ConnectAsync);
        await using var plain = sut.NewPhone();
        plain.SubProtocol = "something-else";
        await Assert.ThrowsAsync<WebSocketException>(plain.ConnectAsync);
    }

    [Fact]
    public async Task Pairing_needs_the_token_and_the_confirmation()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        var pairing = sut.Server.Pairing!;
        Assert.InRange(sut.Server.PairingRemaining.TotalSeconds, 290, 300);

        await using var phone = sut.NewPhone();
        await phone.PairAsync(pairing.Url);
        await Eventually.TrueAsync(() => !sut.Confirmations.IsEmpty, "confirmation event");

        var pending = sut.Server.PendingConfirmation!;
        Assert.Equal(phone.Code, pending.Code);
        Assert.Matches("^[0-9]{4}$", pending.Code);
        Assert.Equal(ProbeBrowserFamily.Chrome, pending.Client.Browser);
        Assert.Equal(("159", "Android", "127.0.0.1"), (pending.Client.BrowserVersion, pending.Client.Platform, pending.Client.RemoteAddress));
        Assert.Equal(ProbeState.AwaitingConfirmation, sut.Server.Status.State);
        Assert.False(phone.Welcome.GetProperty("confirmed").GetBoolean());
        Assert.Null(sut.Server.Pairing); // the token is used up
        Assert.Null(sut.Server.RegeneratePairing());

        Assert.True(pending.Confirm());
        Assert.False(pending.Confirm());
        Assert.False(pending.Reject());
        await phone.ExpectAsync("confirmed");
        Assert.Equal(ProbeState.Connected, sut.Server.Status.State);
        await Eventually.TrueAsync(() => sut.Statuses.Any(s => s.State == ProbeState.Connected), "connected event");
        Assert.Equal([ProbeState.Listening, ProbeState.AwaitingConfirmation, ProbeState.Connected], sut.Statuses.Select(s => s.State).Distinct());

        sut.Server.Disconnect();
        Assert.Equal("disconnected", await phone.ExpectByeAsync());
        Assert.Equal(ProbeState.Listening, sut.Server.Status.State);
        Assert.NotEqual(pairing.Url, sut.Server.Pairing!.Url);
    }

    [Fact]
    public async Task Rejecting_tells_the_phone_and_issues_a_new_token()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        var first = sut.Server.Pairing!.Url;
        await using var phone = sut.NewPhone();
        await phone.PairAsync(first);
        Assert.True(sut.Server.PendingConfirmation!.Reject());
        Assert.Equal("rejected", await phone.ExpectByeAsync());
        await sut.StateAsync(ProbeState.Listening);
        Assert.NotEqual(first, sut.Server.Pairing!.Url);

        // The first token stays dead: it counts as a failed attempt against the new one.
        await using var replay = sut.NewPhone();
        await replay.ConnectAsync();
        await replay.AuthenticateAsync("pair", TestPhone.TokenOf(first));
        Assert.Equal("auth-failed", await replay.ExpectByeAsync());
        Assert.Equal(1, sut.Server.Status.FailedAttempts);
    }

    [Fact]
    public async Task Nobody_confirms_in_time()
    {
        await using var sut = await ServerUnderTest.StartAsync(o => o with { ConfirmationTimeout = TimeSpan.FromMilliseconds(100) });
        await using var phone = sut.NewPhone();
        await phone.PairAsync(sut.Server.Pairing!.Url);
        var pending = sut.Server.PendingConfirmation;
        Assert.Equal("timeout", await phone.ExpectByeAsync());
        Assert.Equal(ProbeState.Listening, sut.Server.Status.State);
        Assert.Null(sut.Server.PendingConfirmation);
        if (pending is not null) Assert.False(pending.Confirm());
    }

    [Fact]
    public async Task Expired_tokens_are_refused_without_counting_as_an_attack()
    {
        await using var sut = await ServerUnderTest.StartAsync(o => o with { PairingTokenLifetime = TimeSpan.FromMilliseconds(1) });
        await Task.Delay(20, Ct);
        Assert.Equal(TimeSpan.Zero, sut.Server.PairingRemaining);
        Assert.Equal(0, sut.Server.Status.PairingSecondsRemaining);
        await using var phone = sut.NewPhone();
        await phone.ConnectAsync();
        await phone.SendAsync(new { type = "hello", proto = 1, mode = "pair", nonce = PairingCrypto.ToBase64Url(new byte[16]) });
        Assert.Equal("expired", await phone.ExpectByeAsync());
        Assert.Equal(0, sut.Server.Status.FailedAttempts);

        var old = sut.Server.Pairing!.Url;
        Assert.NotEqual(old, sut.Server.RegeneratePairing()!.Url);
    }

    [Fact]
    public async Task Five_wrong_tokens_switch_the_listener_off()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        var port = sut.Server.Status.Port;
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(ProbeState.Listening, sut.Server.Status.State);
            await using var phone = sut.NewPhone();
            await phone.ConnectAsync();
            if (i == 2)
            {
                await phone.SendTextAsync("{\"type\":\"hello\"}"); // malformed counts as well
                Assert.Equal("protocol", await phone.ExpectByeAsync());
            }
            else
            {
                await phone.AuthenticateAsync("pair", PairingCrypto.RandomBytes(16));
                Assert.Equal("auth-failed", await phone.ExpectByeAsync());
            }
        }
        await sut.StateAsync(ProbeState.Error);
        Assert.Equal(ProbeErrorReason.TooManyFailedAttempts, sut.Server.Status.ErrorReason);
        Assert.Null(sut.Server.Pairing);
        await sut.Server.StopAsync(); // waits for the shutdown that is in progress
        using var client = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, port, Ct).AsTask());
        Assert.Equal(ProbeState.Off, sut.Server.Status.State);
    }

    [Fact]
    public async Task A_second_phone_is_refused_and_cannot_disturb_the_session()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var phone = await sut.PairAsync();

        for (var i = 0; i < 7; i++)
        {
            await using var second = sut.NewPhone();
            await second.ConnectAsync();
            if (i % 2 == 0)
            {
                await second.SendAsync(new { type = "hello", proto = 1, mode = "pair", nonce = PairingCrypto.ToBase64Url(new byte[16]) });
                Assert.Equal("busy", await second.ExpectByeAsync());
            }
            else
            {
                await second.SendTextAsync("garbage");
                Assert.Equal("protocol", await second.ExpectByeAsync());
            }
        }

        Assert.Equal(ProbeState.Connected, sut.Server.Status.State);
        Assert.Equal(0, sut.Server.Status.FailedAttempts);
        Assert.Equal(7, sut.Server.Status.RejectedConnections);
        await phone.SendAsync(new { type = "status", state = "idle", hidden = true });
        await Eventually.TrueAsync(() => sut.Server.Status.PageHidden, "first phone still being heard");
    }

    [Fact]
    public async Task Positions_travel_in_both_directions()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        sut.Server.SetPositions([new ProbePosition("gpu", "显卡"), new ProbePosition("psu", "Power supply")]);
        await using var phone = await sut.PairAsync();
        var list = phone.Welcome.GetProperty("positions").EnumerateArray().Select(p => p.GetProperty("label").GetString());
        Assert.Equal(["显卡", "Power supply"], list);

        await phone.SendAsync(new { type = "position", id = "gpu" });
        Assert.Equal("gpu", (await phone.ExpectAsync("position")).GetProperty("id").GetString());
        await Eventually.TrueAsync(() => !sut.Positions.IsEmpty, "position event");
        Assert.True(sut.Positions.TryPeek(out var announced));
        Assert.Equal(("gpu", "显卡"), (announced.PositionId, announced.Label));
        Assert.Equal(Core.MonotonicClock.Shared.Now, announced.Timestamp, 1.0);

        sut.Server.SetPositions([new ProbePosition("fan", "Fan")]);
        var pushed = await phone.ExpectAsync("positions");
        Assert.Equal("fan", pushed.GetProperty("positions")[0].GetProperty("id").GetString());
        Assert.Null(sut.Server.Status.AnnouncedPositionId); // "gpu" is no longer on the list

        await phone.SendAsync(new { type = "position", id = "gpu" });
        await phone.ExpectAsync("positions"); // an unknown id is answered with the current list
        Assert.Single(sut.Positions);

        Assert.Throws<ArgumentException>(() => sut.Server.SetPositions([new("a", "A"), new("a", "B")]));
        Assert.Throws<ArgumentException>(() => sut.Server.SetPositions([new("a", new string('x', 81))]));
    }

    [Fact]
    public async Task Stopping_and_phone_goodbye_are_announced()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using (var leaving = await sut.PairAsync())
        {
            await leaving.SendAsync(new { type = "bye" });
            await sut.StateAsync(ProbeState.Listening); // no grace period: the user left on purpose
        }
        await using var phone = await sut.PairAsync();
        var stop = sut.Server.StopAsync();
        Assert.Equal("server-stopping", await phone.ExpectByeAsync());
        await stop.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal(ProbeState.Off, sut.Server.Status.State);
    }

    [Fact]
    public void Handshake_macs_match_an_independent_computation()
    {
        // Spelled out with plain byte concatenation, as a native client would do it from the protocol document.
        var key = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        var server = Enumerable.Repeat((byte)0xA5, 16).ToArray();
        var client = Enumerable.Repeat((byte)0x5A, 16).ToArray();
        byte[] Expected(string label) => HMACSHA256.HashData(key, (byte[])[.. Encoding.UTF8.GetBytes(label), 0, .. server, .. client]);

        Assert.Equal(Expected("noisetrace-probe/1 pair"), PairingCrypto.ComputeMac(key, ProbeProtocol.LabelPair, server, client));
        var digest = Expected("noisetrace-probe/1 confirm");
        var number = ((uint)digest[0] << 24 | (uint)digest[1] << 16 | (uint)digest[2] << 8 | digest[3]) % 10000;
        Assert.Equal(number.ToString("D4"), PairingCrypto.ConfirmCode(key, server, client));
    }
}
