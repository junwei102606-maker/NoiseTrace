using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NoiseTrace.Probe;

/// <summary>A phone with the native app that was paired and confirmed. It may connect again without a new code until it is forgotten.</summary>
public sealed record ProbeDevice
{
    /// <summary>SHA-256 of the phone's public key, base64url. Not a hardware identifier: a new pairing after reinstalling the app gives a new one.</summary>
    public required string Id { get; init; }
    /// <summary>Name the phone gave itself (its model).</summary>
    public required string Name { get; init; }
    public DateTimeOffset PairedAt { get; init; }
    public DateTimeOffset LastSeen { get; init; }
}

/// <summary>
/// The paired phones and their public keys. Contains no secret (the private keys never leave the phones) but decides who may
/// connect, so the file is protected like the certificate. It is bound to the identity key of this PC: with a new identity the
/// phones cannot recognise the PC any more, and the list starts empty. Thread-safe.
/// </summary>
internal sealed class ProbeDeviceStore
{
    private const int MaxDevices = 16;
    private const string FileName = "probe-devices.bin";
    private static readonly byte[] Entropy = Encoding.ASCII.GetBytes("NoiseTrace.Probe.Devices.v1");

    private sealed record Entry(string Id, string Name, byte[] PublicKey, DateTimeOffset PairedAt, DateTimeOffset LastSeen);
    private sealed record Content(byte[] Identity, int Port, List<Entry> Devices);

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly ISecretProtector? _protector;
    private readonly byte[] _identity;
    private readonly List<Entry> _devices = [];
    private int _port;

    /// <param name="directory">Folder of the certificate.</param>
    /// <param name="identity">Public-key pin of this PC.</param>
    /// <param name="protector">As for the certificate; without one the list lives in memory only.</param>
    public ProbeDeviceStore(string directory, byte[] identity, ISecretProtector? protector)
    {
        _path = Path.Combine(directory, FileName);
        _identity = identity;
        _protector = protector ?? (OperatingSystem.IsWindows() ? Dpapi() : null);
        if (_protector is null || !File.Exists(_path)) return;
        try
        {
            var content = JsonSerializer.Deserialize<Content>(_protector.Unprotect(File.ReadAllBytes(_path)));
            if (content is null || !content.Identity.AsSpan().SequenceEqual(identity)) return;
            _port = content.Port;
            _devices.AddRange(content.Devices);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            Warning = "The list of paired phones could not be read: " + ex.Message;
        }
    }

    [SupportedOSPlatform("windows")]
    private static ISecretProtector Dpapi() => new DpapiSecretProtector(Entropy);

    /// <summary>The last storage problem, or null. The list keeps working in memory.</summary>
    public string? Warning { get; private set; }

    /// <summary>Port on which paired phones will look for this PC; 0 when no phone is paired.</summary>
    public int Port
    {
        get { lock (_gate) return _devices.Count == 0 ? 0 : _port; }
        set
        {
            lock (_gate)
            {
                if (_port == value) return;
                _port = value;
                if (_devices.Count > 0) Save();
            }
        }
    }

    public IReadOnlyList<ProbeDevice> Devices
    {
        get
        {
            lock (_gate)
                return [.. _devices.Select(d => new ProbeDevice { Id = d.Id, Name = d.Name, PairedAt = d.PairedAt, LastSeen = d.LastSeen })];
        }
    }

    public byte[]? KeyOf(string id)
    {
        lock (_gate) return _devices.Find(d => d.Id == id)?.PublicKey;
    }

    /// <summary>Adds a phone, or updates it when it paired again. The phone that was away longest makes room when the list is full.</summary>
    public void Add(string id, string name, byte[] publicKey, DateTimeOffset now)
    {
        lock (_gate)
        {
            _devices.RemoveAll(d => d.Id == id);
            if (_devices.Count >= MaxDevices) _devices.Remove(_devices.MinBy(d => d.LastSeen)!);
            _devices.Add(new Entry(id, name, publicKey, now, now));
            Save();
        }
    }

    public void Seen(string id, DateTimeOffset now)
    {
        lock (_gate)
        {
            var index = _devices.FindIndex(d => d.Id == id);
            if (index < 0) return;
            _devices[index] = _devices[index] with { LastSeen = now };
            Save();
        }
    }

    public bool Remove(string id)
    {
        lock (_gate)
        {
            if (_devices.RemoveAll(d => d.Id == id) == 0) return false;
            Save();
            return true;
        }
    }

    private void Save()
    {
        if (_protector is null) return;
        try
        {
            ProbeCertificates.WriteProtected(_path, JsonSerializer.SerializeToUtf8Bytes(new Content(_identity, _port, _devices)), _protector);
            Warning = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Warning = "The list of paired phones could not be stored: " + ex.Message;
        }
    }
}
