using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace NoiseTrace.Probe.Tests;
/// <summary>Protocol version 2: a scripted phone with a key of its own, written against docs/PROBE_PROTOCOL.md.</summary>
internal sealed class NativePhone : IDisposable
{
    public NativePhone() => PublicKey = Key.ExportSubjectPublicKeyInfo();

    public ECDsa Key { get; set; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public byte[] PublicKey { get; }
    public string Id => PairingCrypto.ToBase64Url(SHA256.HashData(PublicKey));
    public string? ExpectedProof { get; private set; }

    public static byte[] PinOf(string url)
    {
        var parts = new Uri(url).Fragment.TrimStart('#').Split('.');
        Assert.Equal(("2", 3), (parts[1], parts.Length));
        Assert.True(PairingCrypto.TryFromBase64Url(parts[2], 32, out var pin));
        return pin;
    }

    public string UserAgent { get; init; } = "NoiseTraceProbe/0.10.0 (Android 17; Pixel 9)";
    public string Name { get; init; } = "Pixel\t9";

    public static TestPhone Connection(ServerUnderTest sut, string userAgent = "NoiseTraceProbe/0.10.0 (Android 17; Pixel 9)", double clockOffset = 5000)
    {
        var phone = sut.NewPhone(clockOffset);
        phone.SubProtocol = "noisetrace-probe.v2";
        phone.UserAgent = userAgent;
        return phone;
    }

    private static byte[] Transcript(string label, byte[] serverNonce, byte[] clientNonce, byte[] pin, byte[] keyHash) =>
        [.. Encoding.UTF8.GetBytes("noisetrace-probe/2 " + label), 0, .. serverNonce, .. clientNonce, .. pin, .. keyHash];

    /// <summary>hello, challenge, auth. A null token means "device" mode.</summary>
    /// <param name="prepare">Changes the connection before it is opened.</param>
    public async Task<TestPhone> AuthenticateAsync(ServerUnderTest sut, byte[]? token, byte[] pin, string clock = "clock-1", double clockOffset = 5000, Action<TestPhone>? prepare = null)
    {
        var phone = Connection(sut, UserAgent, clockOffset);
        prepare?.Invoke(phone);
        await phone.ConnectAsync();
        var clientNonce = PairingCrypto.RandomBytes(16);
        var keyHash = SHA256.HashData(PublicKey);
        await phone.SendAsync(new { type = "hello", proto = 2, mode = token is null ? "device" : "pair", nonce = PairingCrypto.ToBase64Url(clientNonce), device = Id, clock });
        var challenge = await phone.ExpectAsync("challenge");
        Assert.Equal(2, challenge.GetProperty("proto").GetInt32());
        Assert.True(PairingCrypto.TryFromBase64Url(challenge.GetProperty("nonce").GetString(), 16, out var serverNonce));
        byte[] T(string label) => Transcript(label, serverNonce, clientNonce, pin, keyHash);
        var sig = PairingCrypto.ToBase64Url(Key.SignData(T("device"), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        if (token is null)
        {
            await phone.SendAsync(new { type = "auth", sig });
            return phone;
        }
        await phone.SendAsync(new
        {
            type = "auth", sig, mac = PairingCrypto.ToBase64Url(HMACSHA256.HashData(token, T("pair"))),
            key = PairingCrypto.ToBase64Url(PublicKey), name = Name,
        });
        ExpectedProof = PairingCrypto.ToBase64Url(HMACSHA256.HashData(token, T("server")));
        phone.Code = (BinaryPrimitives.ReadUInt32BigEndian(HMACSHA256.HashData(token, T("confirm"))) % 10000).ToString("D4");
        return phone;
    }

    public async Task<TestPhone> PairAsync(ServerUnderTest sut)
    {
        var url = sut.Server.Pairing!.Url;
        var phone = await AuthenticateAsync(sut, TestPhone.TokenOf(url), PinOf(url));
        phone.Welcome = await phone.ExpectAsync("welcome");
        Assert.Equal(ExpectedProof, phone.Welcome.GetProperty("proof").GetString());
        await Eventually.TrueAsync(() => sut.Server.PendingConfirmation is not null, "confirmation request");
        Assert.Equal(phone.Code, sut.Server.PendingConfirmation!.Code);
        sut.Server.PendingConfirmation.Confirm();
        await phone.ExpectAsync("confirmed");
        return phone;
    }

    public async Task<TestPhone> ReturnAsync(ServerUnderTest sut, byte[] pin)
    {
        var phone = await AuthenticateAsync(sut, null, pin);
        phone.Welcome = await phone.ExpectAsync("welcome");
        return phone;
    }

    public void Dispose() => Key.Dispose();
}
