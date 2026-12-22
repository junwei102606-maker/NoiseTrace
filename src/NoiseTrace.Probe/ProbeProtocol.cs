using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NoiseTrace.Probe;

/// <summary>Sample encoding of the PCM payload of an audio chunk.</summary>
public enum ProbeSampleFormat
{
    /// <summary>No audio has been received yet.</summary>
    None = 0,
    /// <summary>Signed 16-bit little-endian (the fallback the phone switches to under back-pressure).</summary>
    Int16 = 1,
    /// <summary>IEEE 754 32-bit float little-endian (the default).</summary>
    Float32 = 2,
}

/// <summary>
/// Constants of the probe wire protocol. Version 1 is the browser page, version 2 the native app: same transport and audio,
/// but a handshake bound to the certificate and a long-term key per phone. The normative description is docs/PROBE_PROTOCOL.md.
/// </summary>
public static class ProbeProtocol
{
    /// <summary>Protocol version of the browser page, carried in <c>hello</c> and <c>welcome</c>.</summary>
    public const int Version = 1;
    /// <summary>Protocol version of the native app.</summary>
    public const int NativeVersion = 2;
    /// <summary>WebSocket sub-protocol the browser page must request.</summary>
    public const string SubProtocol = "noisetrace-probe.v1";
    /// <summary>WebSocket sub-protocol the native app must request.</summary>
    public const string NativeSubProtocol = "noisetrace-probe.v2";
    /// <summary>Path of the only WebSocket endpoint.</summary>
    public const string WebSocketPath = "/ws";
    /// <summary>Largest WebSocket message (text or binary) the server accepts.</summary>
    public const int MaxMessageBytes = 64 * 1024;
    /// <summary>Largest text (JSON) message the server accepts.</summary>
    public const int MaxTextMessageBytes = 8 * 1024;
    /// <summary>Size of the fixed binary header in front of every audio chunk.</summary>
    public const int ChunkHeaderBytes = 32;
    /// <summary>Largest number of frames in one audio chunk.</summary>
    public const int MaxChunkFrames = 8192;
    /// <summary>Chunk size the web client uses (16 render quanta of 128 frames).</summary>
    public const int DefaultChunkFrames = 2048;
    /// <summary>Lowest accepted sample rate in Hz.</summary>
    public const int MinSampleRate = 8000;
    /// <summary>Highest accepted sample rate in Hz.</summary>
    public const int MaxSampleRate = 192000;
    /// <summary>Length of the client and server nonces.</summary>
    public const int NonceBytes = 16;
    /// <summary>Length of the one-time pairing token (128 bit).</summary>
    public const int TokenBytes = 16;
    /// <summary>Length of the resume secret (128 bit).</summary>
    public const int ResumeSecretBytes = 16;
    /// <summary>Length of the (non-secret) session identifier.</summary>
    public const int SessionIdBytes = 8;
    /// <summary>Samples whose magnitude exceeds this value (or that are not finite) invalidate their chunk.</summary>
    public const float MaxSampleMagnitude = 8f;

    /// <summary>Header of a file chunk: type, 7 zero bytes, u64 offset.</summary>
    public const int FileHeaderBytes = 16;
    /// <summary>Largest number of file bytes in one message.</summary>
    public const int MaxFileChunkBytes = 32 * 1024;

    /// <summary>Version of the messages for a validation, carried in <c>welcome</c> and <c>device</c>. Both sides may lack them.</summary>
    public const int CheckVersion = 1;
    /// <summary>Most test data one request may ask for: more than a minute of sound, and over in seconds on any Wi-Fi.</summary>
    public const int MaxTestBytes = 16 << 20;
    /// <summary>Half of the text messages a phone may send per second.</summary>
    public static readonly TimeSpan ShortestPingInterval = TimeSpan.FromMilliseconds(100);

    internal const byte ChunkTypeAudio = 1;
    internal const byte ChunkTypeFile = 2;
    internal const byte ChunkTypeTest = 3;
    internal const byte FlagGap = 1;
    internal const byte FlagDither = 2;
    internal const byte FlagHidden = 4;

    internal const string LabelPair = "noisetrace-probe/1 pair";
    internal const string LabelResume = "noisetrace-probe/1 resume";
    internal const string LabelServer = "noisetrace-probe/1 server";
    internal const string LabelConfirm = "noisetrace-probe/1 confirm";

    internal const string NativeLabelPair = "noisetrace-probe/2 pair";
    internal const string NativeLabelServer = "noisetrace-probe/2 server";
    internal const string NativeLabelConfirm = "noisetrace-probe/2 confirm";
    internal const string NativeLabelDevice = "noisetrace-probe/2 device";
}

/// <summary>Reasons carried by the <c>bye</c> message (either direction).</summary>
internal static class ByeReason
{
    public const string Rejected = "rejected";
    public const string Disconnected = "disconnected";
    public const string Busy = "busy";
    public const string AuthFailed = "auth-failed";
    public const string Expired = "expired";
    public const string Locked = "locked";
    public const string Protocol = "protocol";
    public const string Unsupported = "unsupported";
    public const string Stopping = "server-stopping";
    public const string Timeout = "timeout";
    public const string Superseded = "superseded";
}

/// <summary>Additional <c>bye</c> reasons that only the native app can receive.</summary>
internal static class NativeByeReason
{
    /// <summary>The PC does not know the key of this phone (never paired, forgotten, or the PC lost its list).</summary>
    public const string UnknownDevice = "unknown-device";
    /// <summary>The user removed this phone from the list while it was connected.</summary>
    public const string Revoked = "revoked";
}

/// <summary>The fixed 32-byte little-endian header of a binary audio chunk.</summary>
internal readonly struct AudioChunkHeader
{
    public ProbeSampleFormat Format { get; private init; }
    public byte Flags { get; private init; }
    public uint Epoch { get; private init; }
    public long FirstFrame { get; private init; }
    public int FrameCount { get; private init; }
    public int SampleRate { get; private init; }
    /// <summary>Phone monotonic clock in milliseconds when the chunk became available to the sender.</summary>
    public double PhoneTimeMs { get; private init; }

    public bool GapBefore => (Flags & ProbeProtocol.FlagGap) != 0;
    public bool Dithered => (Flags & ProbeProtocol.FlagDither) != 0;
    public bool PageHidden => (Flags & ProbeProtocol.FlagHidden) != 0;
    public int BytesPerSample => Format == ProbeSampleFormat.Float32 ? 4 : 2;

    /// <summary>Validates a complete binary message. On failure <paramref name="error"/> names the first problem.</summary>
    public static bool TryParse(ReadOnlySpan<byte> message, out AudioChunkHeader header, out string? error)
    {
        header = default;
        if (message.Length < ProbeProtocol.ChunkHeaderBytes)
        {
            error = "binary message shorter than the chunk header";
            return false;
        }
        if (message[0] != ProbeProtocol.ChunkTypeAudio)
        {
            error = "unknown binary message type";
            return false;
        }
        var format = message[1] switch
        {
            1 => ProbeSampleFormat.Int16,
            2 => ProbeSampleFormat.Float32,
            _ => ProbeSampleFormat.None,
        };
        if (format == ProbeSampleFormat.None)
        {
            error = "unknown sample format";
            return false;
        }
        if (message[2] != 1)
        {
            error = "only mono chunks are accepted";
            return false;
        }

        var epoch = BinaryPrimitives.ReadUInt32LittleEndian(message[4..]);
        var firstFrame = BinaryPrimitives.ReadUInt64LittleEndian(message[8..]);
        var frames = BinaryPrimitives.ReadUInt32LittleEndian(message[16..]);
        var rate = BinaryPrimitives.ReadUInt32LittleEndian(message[20..]);
        var phoneMs = BinaryPrimitives.ReadDoubleLittleEndian(message[24..]);

        if (frames is 0 or > ProbeProtocol.MaxChunkFrames)
        {
            error = "frame count out of range";
            return false;
        }
        if (rate is < ProbeProtocol.MinSampleRate or > ProbeProtocol.MaxSampleRate)
        {
            error = "sample rate out of range";
            return false;
        }
        if (firstFrame > (1UL << 62))
        {
            error = "frame index out of range";
            return false;
        }
        if (!double.IsFinite(phoneMs) || phoneMs < 0 || phoneMs > 1e13)
        {
            error = "phone timestamp out of range";
            return false;
        }
        var bytesPerSample = format == ProbeSampleFormat.Float32 ? 4 : 2;
        if (message.Length - ProbeProtocol.ChunkHeaderBytes != (long)frames * bytesPerSample)
        {
            error = "payload length does not match the frame count";
            return false;
        }

        header = new AudioChunkHeader
        {
            Format = format,
            Flags = message[3],
            Epoch = epoch,
            FirstFrame = (long)firstFrame,
            FrameCount = (int)frames,
            SampleRate = (int)rate,
            PhoneTimeMs = phoneMs,
        };
        error = null;
        return true;
    }

    /// <summary>Writes a header (used by tests and by documentation examples; the server never sends audio).</summary>
    public static void Write(Span<byte> destination, ProbeSampleFormat format, byte flags, uint epoch, long firstFrame,
        int frameCount, int sampleRate, double phoneTimeMs)
    {
        destination[..ProbeProtocol.ChunkHeaderBytes].Clear();
        destination[0] = ProbeProtocol.ChunkTypeAudio;
        destination[1] = (byte)format;
        destination[2] = 1;
        destination[3] = flags;
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..], epoch);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..], (ulong)firstFrame);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[16..], (uint)frameCount);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[20..], (uint)sampleRate);
        BinaryPrimitives.WriteDoubleLittleEndian(destination[24..], phoneTimeMs);
    }
}

/// <summary>Pairing primitives: random secrets, base64url, the handshake MACs and the confirm code.</summary>
internal static class PairingCrypto
{
    public static byte[] RandomBytes(int count) => RandomNumberGenerator.GetBytes(count);

    public static string ToBase64Url(ReadOnlySpan<byte> bytes) => Base64Url.EncodeToString(bytes);

    /// <summary>Decodes unpadded base64url of exactly <paramref name="expectedBytes"/> bytes.</summary>
    public static bool TryFromBase64Url(string? text, int expectedBytes, out byte[] bytes)
    {
        bytes = [];
        if (text is null || text.Length != Base64Url.GetEncodedLength(expectedBytes)) return false;
        var buffer = new byte[expectedBytes];
        if (!Base64Url.TryDecodeFromChars(text, buffer, out var written) || written != expectedBytes) return false;
        bytes = buffer;
        return true;
    }

    /// <summary>Decodes unpadded base64url of any length except zero.</summary>
    public static bool TryFromBase64Url(string? text, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(text) || !Base64Url.IsValid(text)) return false;
        bytes = Base64Url.DecodeFromChars(text);
        return bytes.Length > 0;
    }

    /// <summary>HMAC-SHA256(key, UTF-8(label) || 0x00 || serverNonce || clientNonce).</summary>
    public static byte[] ComputeMac(ReadOnlySpan<byte> key, string label, ReadOnlySpan<byte> serverNonce,
        ReadOnlySpan<byte> clientNonce)
    {
        var labelBytes = Encoding.UTF8.GetByteCount(label);
        Span<byte> message = stackalloc byte[labelBytes + 1 + serverNonce.Length + clientNonce.Length];
        Encoding.UTF8.GetBytes(label, message);
        message[labelBytes] = 0;
        serverNonce.CopyTo(message[(labelBytes + 1)..]);
        clientNonce.CopyTo(message[(labelBytes + 1 + serverNonce.Length)..]);
        return HMACSHA256.HashData(key, message);
    }

    /// <summary>
    /// What both sides of a version 2 handshake sign: UTF-8(label) || 0x00 || serverNonce || clientNonce || certificate pin ||
    /// SHA-256 of the phone's public key. The pin ties every MAC and signature to the TLS certificate the phone really saw, so
    /// nothing can be relayed through a connection that ends at somebody else's certificate.
    /// </summary>
    public static byte[] NativeTranscript(string label, ReadOnlySpan<byte> serverNonce, ReadOnlySpan<byte> clientNonce,
        ReadOnlySpan<byte> pin, ReadOnlySpan<byte> deviceKeyHash) =>
        [.. Encoding.UTF8.GetBytes(label), 0, .. serverNonce, .. clientNonce, .. pin, .. deviceKeyHash];

    /// <summary>Checks a DER-encoded ECDSA P-256 / SHA-256 signature by <paramref name="publicKey"/> (SubjectPublicKeyInfo).</summary>
    public static bool VerifySignature(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKey, out var read);
            return read == publicKey.Length && IsP256(key) &&
                   key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (CryptographicException)
        {
            return false;
        }

        static bool IsP256(ECDsa key) => key.ExportParameters(false).Curve.Oid.Value == "1.2.840.10045.3.1.7";
    }

    public static bool MacEquals(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual) =>
        expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);

    /// <summary>The four-digit code both screens show: big-endian uint32 of the first MAC bytes, modulo 10000.</summary>
    public static string ConfirmCode(ReadOnlySpan<byte> token, ReadOnlySpan<byte> serverNonce, ReadOnlySpan<byte> clientNonce)
    {
        return ConfirmCode(ComputeMac(token, ProbeProtocol.LabelConfirm, serverNonce, clientNonce));
    }

    public static string ConfirmCode(ReadOnlySpan<byte> mac) =>
        (BinaryPrimitives.ReadUInt32BigEndian(mac) % 10000u).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Builders for the JSON messages the server sends.</summary>
internal static class ServerMessages
{
    private static byte[] Build(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>(128);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    public static byte[] Challenge(ReadOnlySpan<byte> serverNonce, int version)
    {
        var nonce = PairingCrypto.ToBase64Url(serverNonce);
        return Build(w =>
        {
            w.WriteString("type", "challenge");
            w.WriteNumber("proto", version);
            w.WriteString("nonce", nonce);
        });
    }

    /// <param name="proof">Null when a known phone returns: its pin of the certificate already identifies this PC.</param>
    public static byte[] Welcome(int version, string? proof, string sessionId, string? resumeSecret, bool confirmed,
        double graceSeconds, uint epoch, long nextFrame, bool hasStream, bool acceptsFiles, ProbeMap map, string? activePosition) =>
        Build(w =>
        {
            w.WriteString("type", "welcome");
            w.WriteNumber("proto", version);
            if (proof is not null) w.WriteString("proof", proof);
            w.WriteString("session", sessionId);
            if (resumeSecret is not null) w.WriteString("resume", resumeSecret);
            w.WriteBoolean("confirmed", confirmed);
            w.WriteNumber("graceSeconds", graceSeconds);
            w.WriteNumber("maxChunkFrames", ProbeProtocol.MaxChunkFrames);
            if (hasStream)
            {
                w.WriteNumber("epoch", epoch);
                w.WriteNumber("nextFrame", nextFrame);
            }
            if (version == ProbeProtocol.NativeVersion)
            {
                w.WriteBoolean("files", acceptsFiles);
                w.WriteNumber("check", ProbeProtocol.CheckVersion);
            }
            WriteMap(w, map, activePosition);
        });

    public static byte[] Confirmed() => Build(w => w.WriteString("type", "confirmed"));

    public static byte[] Bye(string reason) =>
        Build(w =>
        {
            w.WriteString("type", "bye");
            w.WriteString("reason", reason);
        });

    public static byte[] Ping(int id) =>
        Build(w =>
        {
            w.WriteString("type", "ping");
            w.WriteNumber("id", id);
        });

    public static byte[] Positions(ProbeMap map, string? activePosition) =>
        Build(w =>
        {
            w.WriteString("type", "positions");
            WriteMap(w, map, activePosition);
        });

    public static byte[] FileAnswer(string type, string id, string? reason = null) =>
        Build(w =>
        {
            w.WriteString("type", type);
            w.WriteString("id", id);
            if (reason is not null) w.WriteString("reason", reason);
        });

    /// <summary>A step of a validation, or its end.</summary>
    public static byte[] Check(ProbeCheckStep step) =>
        Build(w =>
        {
            w.WriteString("type", "check");
            w.WriteString("state", step.State switch { ProbeCheckState.Running => "running", ProbeCheckState.Done => "done", _ => "cancelled" });
            if (step.State == ProbeCheckState.Running)
            {
                w.WriteString("step", step.Step);
                w.WriteNumber("number", step.Number);
                w.WriteNumber("count", step.Count);
                if (step.Seconds > 0) w.WriteNumber("seconds", step.Seconds);
            }
            else if (step.State == ProbeCheckState.Done)
            {
                w.WriteNumber("passed", step.Passed);
                w.WriteNumber("attention", step.Attention);
                w.WriteNumber("failed", step.Failed);
                w.WriteNumber("open", step.Open);
            }
        });

    /// <summary>Asks for test data; 0 stops it.</summary>
    public static byte[] CheckData(int bytes) =>
        Build(w =>
        {
            w.WriteString("type", "check-data");
            w.WriteNumber("bytes", bytes);
        });

    public static byte[] PositionAck(string? id) =>
        Build(w =>
        {
            w.WriteString("type", "position");
            if (id is null) w.WriteNull("id");
            else w.WriteString("id", id);
        });

    /// <summary>The browser page only reads <c>positions</c> and <c>position</c> and ignores the rest.</summary>
    private static void WriteMap(Utf8JsonWriter w, ProbeMap map, string? active)
    {
        w.WriteStartArray("positions");
        foreach (var position in map.Positions)
        {
            w.WriteStartObject();
            w.WriteString("id", position.Id);
            w.WriteString("label", position.Label);
            if (double.IsFinite(position.X) && double.IsFinite(position.Y))
            {
                w.WriteNumber("x", position.X);
                w.WriteNumber("y", position.Y);
            }
            if (position.IsMeasured) w.WriteBoolean("measured", true);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (active is null) w.WriteNull("position");
        else w.WriteString("position", active);
        if (map.LayoutId is not null) w.WriteString("layout", map.LayoutId);
        if (map.WantedPositionId is not null) w.WriteString("wanted", map.WantedPositionId);
        w.WriteStartObject("measure");
        w.WriteString("state", map.Measurement switch
        {
            ProbeMeasurementState.Ready => "ready",
            ProbeMeasurementState.Settling => "settling",
            ProbeMeasurementState.Measuring => "measuring",
            _ => "unavailable",
        });
        if (map.MeasuredPositionId is not null) w.WriteString("id", map.MeasuredPositionId);
        if (map.PhaseSeconds > 0) w.WriteNumber("seconds", map.PhaseSeconds);
        w.WriteEndObject();
    }
}

/// <summary>Strict, allocation-light accessors for the JSON messages the phone sends (untrusted input).</summary>
internal static class ClientJson
{
    public static readonly JsonDocumentOptions Options = new()
    {
        MaxDepth = 6,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };

    public static bool TryParse(ReadOnlyMemory<byte> utf8, out JsonDocument? document)
    {
        try
        {
            document = JsonDocument.Parse(utf8, Options);
            if (document.RootElement.ValueKind == JsonValueKind.Object && HasWholeCharacters(document.RootElement)) return true;
            document.Dispose();
        }
        catch (JsonException)
        {
        }
        document = null;
        return false;
    }

    /// <summary>False for half characters ("\ud800"): JSON allows them, but reading such a name or string throws later.</summary>
    private static bool HasWholeCharacters(JsonElement element)
    {
        try
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    _ = element.GetString();
                    return true;
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        _ = property.Name;
                        if (!HasWholeCharacters(property.Value)) return false;
                    }
                    return true;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        if (!HasWholeCharacters(item)) return false;
                    return true;
                default:
                    return true;
            }
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static string? GetString(JsonElement obj, string name, int maxLength)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var text = value.GetString();
        return text is null || text.Length > maxLength ? null : text;
    }

    public static bool TryGetInt(JsonElement obj, string name, out int result)
    {
        result = 0;
        return obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt32(out result);
    }

    public static bool TryGetLong(JsonElement obj, string name, out long result)
    {
        result = 0;
        return obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt64(out result);
    }

    public static bool TryGetFiniteDouble(JsonElement obj, string name, out double result)
    {
        result = double.NaN;
        return obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
               value.TryGetDouble(out result) && double.IsFinite(result);
    }

    /// <summary>
    /// Text for display: control characters become spaces, characters that change the direction of the text are dropped, long text is
    /// cut, anything else than a string is empty.
    /// </summary>
    public static string GetPlainText(JsonElement obj, string name, int maxLength)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return "";
        var text = string.Concat(value.GetString()!.Where(c => c is not ((>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F'))
            .Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        return text.Length <= maxLength ? text : text[..(char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength)];
    }

    public static ProbeCaptureSource GetCaptureSource(JsonElement obj) => GetString(obj, "source", 32) switch
    {
        null => ProbeCaptureSource.Unknown,
        "unprocessed" => ProbeCaptureSource.Unprocessed,
        "voice-recognition" => ProbeCaptureSource.VoiceRecognition,
        "test-signal" => ProbeCaptureSource.TestSignal,
        _ => ProbeCaptureSource.Other,
    };

    /// <summary>True/false when the property is a JSON boolean, otherwise null ("not reported").</summary>
    public static bool? GetBool(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }
}
