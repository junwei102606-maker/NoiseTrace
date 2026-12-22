using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace NoiseTrace.Probe;

/// <summary>A recording the phone made on its own and then sent over. All descriptions come from the phone.</summary>
public sealed record ProbeRecording
{
    /// <summary>The WAV file on this PC, complete and checked against the hash the phone sent. The receiver owns it.</summary>
    public required string Path { get; init; }
    public required long Bytes { get; init; }
    /// <summary>Name the user gave the recording on the phone.</summary>
    public string Name { get; init; } = "";
    /// <summary>Name of the phone.</summary>
    public string DeviceName { get; init; } = "";
    public DateTimeOffset? StartedAt { get; init; }
    public double DurationSeconds { get; init; } = double.NaN;
    /// <summary>Device drawing and position chosen on the phone, or null.</summary>
    public string? LayoutId { get; init; }
    public string? PositionId { get; init; }
    public string? PositionLabel { get; init; }
    public ProbeCaptureSource CaptureSource { get; init; }
    /// <summary>Places where the microphone was interrupted. They are silent in the file so that its timeline stays true.</summary>
    public IReadOnlyList<ProbeRecordingGap> Gaps { get; init; } = [];
    /// <summary>Made for a validation: temporary, and nothing the user wants to keep.</summary>
    public bool IsForCheck { get; init; }
}

/// <summary>A stretch of a phone recording without sound from the microphone, in seconds from the start of the file.</summary>
public sealed record ProbeRecordingGap(double Start, double Duration);

/// <summary>
/// Receives one file at a time from a paired phone. The phone chooses neither the path nor the file name. Data goes to a
/// temporary file and gets its final name only when length and SHA-256 are right. Used by the receive loop of one connection.
/// </summary>
internal sealed class ProbeFileReceiver : IDisposable
{
    private const long MaxFileBytes = 1L << 32; // the WAV format ends there
    private const long KeepFreeBytes = 1L << 30;
    private const int MaxGaps = 1000;
    /// <summary>A recording for a validation lasts seconds. This is five minutes of the largest format the app writes.</summary>
    private const long MaxCheckBytes = 64L << 20;

    private readonly string? _directory;
    private readonly Func<string?> _checkDirectory;
    private readonly Func<DateTimeOffset> _utcNow;
    private FileStream? _file;
    private IncrementalHash? _hash;
    private ProbeRecording? _recording;
    private byte[] _expectedHash = [];
    private string _id = "";
    private long _received;

    /// <param name="directory">Where files go; null refuses all of them.</param>
    /// <param name="checkDirectory">The same for recordings of a validation; asked for every offer.</param>
    /// <param name="utcNow">For the file names.</param>
    public ProbeFileReceiver(string? directory, Func<string?> checkDirectory, Func<DateTimeOffset> utcNow)
    {
        _directory = directory;
        _checkDirectory = checkDirectory;
        _utcNow = utcNow;
    }

    /// <summary>Handles a <c>file-offer</c> and returns the answer.</summary>
    public byte[] Offer(JsonElement message, string deviceName)
    {
        var id = ClientJson.GetString(message, "id", 64);
        if (string.IsNullOrEmpty(id) || !ClientJson.TryGetLong(message, "bytes", out var bytes) || bytes <= 0 ||
            !PairingCrypto.TryFromBase64Url(ClientJson.GetString(message, "sha256", 64), SHA256.HashSizeInBytes, out var hash))
            throw new ProbeProtocolViolationException("bad file offer");
        var forCheck = ClientJson.GetBool(message, "check") == true;
        if ((forCheck ? _checkDirectory() : _directory) is not { } directory) return Refuse("disabled");
        if (_file is not null) return Refuse("busy");
        if (bytes > (forCheck ? MaxCheckBytes : MaxFileBytes)) return Refuse("too-large");

        try
        {
            Directory.CreateDirectory(directory);
            if (new DriveInfo(Path.GetFullPath(directory)).AvailableFreeSpace - bytes < KeepFreeBytes) return Refuse("no-space");
            var stamp = _utcNow().ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var path = Path.Combine(directory, $"phone-{stamp}-{Convert.ToHexStringLower(PairingCrypto.RandomBytes(3))}.wav");
            _file = new FileStream(path + ".part", FileMode.CreateNew, FileAccess.Write, FileShare.None);
            _recording = Describe(message, path, bytes, deviceName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Cancel();
            return Refuse("storage");
        }
        _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        _expectedHash = hash;
        _id = id;
        _received = 0;
        return ServerMessages.FileAnswer("file-accept", id);

        byte[] Refuse(string reason) => ServerMessages.FileAnswer("file-refuse", id, reason);
    }

    /// <summary>Handles one binary file chunk. Returns the answer and the finished recording once the file is complete.</summary>
    public async ValueTask<(byte[]? Answer, ProbeRecording? Recording)> WriteAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        if (_file is null || _recording is null || _hash is null) return default; // cancelled or refused while chunks were on their way
        var data = message[Math.Min(message.Length, ProbeProtocol.FileHeaderBytes)..];
        if (data.IsEmpty || data.Length > ProbeProtocol.MaxFileChunkBytes ||
            BinaryPrimitives.ReadUInt64LittleEndian(message.Span[8..]) != (ulong)_received || data.Length > _recording.Bytes - _received)
            throw new ProbeProtocolViolationException("bad file chunk");
        if (_received == 0 && !(data.Length >= 12 && data.Span[..4].SequenceEqual("RIFF"u8) && data.Span[8..12].SequenceEqual("WAVE"u8)))
            return Fail("not-wav");

        try
        {
            await _file.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            _hash.AppendData(data.Span);
            _received += data.Length;
            if (_received < _recording.Bytes) return default;

            if (!CryptographicOperations.FixedTimeEquals(_hash.GetHashAndReset(), _expectedHash)) return Fail("hash");
            var part = _file.Name;
            await _file.DisposeAsync().ConfigureAwait(false);
            File.Move(part, _recording.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail("storage");
        }
        var done = _recording;
        _file = null;
        Cancel();
        return (ServerMessages.FileAnswer("file-done", _id), done);

        (byte[]?, ProbeRecording?) Fail(string reason)
        {
            Cancel();
            return (ServerMessages.FileAnswer("file-refuse", _id, reason), null);
        }
    }

    /// <summary>Drops the current transfer, if any, and its temporary file.</summary>
    public void Cancel()
    {
        _hash?.Dispose();
        _hash = null;
        _recording = null;
        if (_file is null) return;
        var part = _file.Name;
        _file.Dispose();
        _file = null;
        try
        {
            File.Delete(part);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose() => Cancel();

    private static ProbeRecording Describe(JsonElement message, string path, long bytes, string deviceName)
    {
        var gaps = new List<ProbeRecordingGap>();
        if (message.TryGetProperty("gaps", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var gap in list.EnumerateArray().Take(MaxGaps))
            {
                if (gap.ValueKind == JsonValueKind.Object && ClientJson.TryGetFiniteDouble(gap, "start", out var start) &&
                    ClientJson.TryGetFiniteDouble(gap, "seconds", out var length))
                    gaps.Add(new ProbeRecordingGap(start, length));
            }
        }
        return new ProbeRecording
        {
            Path = path,
            Bytes = bytes,
            Name = ClientJson.GetPlainText(message, "name", 120),
            DeviceName = deviceName,
            StartedAt = ClientJson.TryGetLong(message, "startedAt", out var ms) && ms is > 0 and < 253_402_300_800_000
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null,
            DurationSeconds = ClientJson.TryGetFiniteDouble(message, "seconds", out var seconds) ? seconds : double.NaN,
            LayoutId = ClientJson.GetString(message, "layout", 64),
            PositionId = ClientJson.GetString(message, "position", 64),
            PositionLabel = ClientJson.GetPlainText(message, "positionLabel", 80) is { Length: > 0 } label ? label : null,
            CaptureSource = ClientJson.GetCaptureSource(message),
            Gaps = gaps,
            IsForCheck = ClientJson.GetBool(message, "check") == true,
        };
    }
}
