using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace NoiseTrace.Probe;

/// <summary>The TLS certificate of the probe listener plus what the UI needs to know about it.</summary>
public sealed class ProbeCertificate : IDisposable
{
    internal ProbeCertificate(X509Certificate2 certificate, bool wasReused, bool isPersisted, string? persistenceWarning)
    {
        Certificate = certificate;
        WasReused = wasReused;
        IsPersisted = isPersisted;
        PersistenceWarning = persistenceWarning;
        Sha256Fingerprint = ProbeCertificates.Fingerprint(certificate);
        PublicKeyPin = SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo());
        NotBefore = new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero);
        NotAfter = new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);
    }

    /// <summary>The certificate with its private key. Owned by this object.</summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>SHA-256 over the DER encoding, as colon-separated upper-case hex (what browsers show).</summary>
    public string Sha256Fingerprint { get; }

    /// <summary>
    /// SHA-256 over the SubjectPublicKeyInfo: the identity of this PC that the QR code hands to the native app. It belongs to
    /// the key, not to the certificate, so it survives renewals and changes of the network address.
    /// </summary>
    internal byte[] PublicKeyPin { get; }

    public DateTimeOffset NotBefore { get; }
    public DateTimeOffset NotAfter { get; }

    /// <summary>True when the certificate was loaded from the store instead of being created now.</summary>
    public bool WasReused { get; }

    /// <summary>True when the certificate is on disk (protected) and will be reused next time.</summary>
    public bool IsPersisted { get; }

    /// <summary>Why the certificate could not be persisted or an old one could not be read; null when all went well.</summary>
    public string? PersistenceWarning { get; }

    /// <summary>Releases the certificate handle (on Windows this also removes the temporary key container).</summary>
    public void Dispose() => Certificate.Dispose();
}

/// <summary>
/// Creates and persists the runtime certificates: self-signed ECDSA P-256 leaves, the bound IPv4 address as the
/// only subject alternative name, serverAuth, valid from two days ago for 397 days. All certificates of a PC share one
/// persistent key (its identity), so a phone that pinned the key recognises the PC after a renewal or in another network.
/// </summary>
public static class ProbeCertificates
{
    public const string SubjectName = "CN=NoiseTrace phone probe";
    public const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";
    /// <summary>Total lifetime after "now". Chromium on Android rejects longer lifetimes even for local certificates.</summary>
    public const int ValidityDays = 397;
    /// <summary>notBefore is back-dated to tolerate a phone clock that is behind.</summary>
    public const int BackdateDays = 2;
    /// <summary>A stored certificate with less than this left is replaced.</summary>
    public const int RenewBeforeDays = 30;

    private const int MaxStoredCertificates = 8;
    private const string FilePrefix = "probe-cert-";
    private const string FileSuffix = ".bin";
    private const string IdentityFile = "probe-identity.bin";
    private static readonly byte[] Entropy = Encoding.ASCII.GetBytes("NoiseTrace.Probe.Certificate.v1");

    /// <summary>Creates a new in-memory certificate for <paramref name="address"/>. Nothing is written to disk.</summary>
    public static ProbeCertificate Create(IPAddress address, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pfx = CreatePfx(address, now, key);
        try
        {
            return new ProbeCertificate(LoadPfx(pfx), wasReused: false, isPersisted: false, persistenceWarning: null);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
        }
    }

    /// <summary>
    /// Returns the stored certificate for <paramref name="address"/> when it is still usable (same IP in the SAN, the
    /// identity key of this PC, more than <see cref="RenewBeforeDays"/> days left); otherwise creates a new one and stores it.
    /// Storage problems never prevent a certificate from being returned: see <see cref="ProbeCertificate.PersistenceWarning"/>.
    /// </summary>
    /// <param name="directory">Folder for the protected file(s); created when missing.</param>
    /// <param name="address">The IPv4 address the listener binds.</param>
    /// <param name="now">Current wall-clock time.</param>
    /// <param name="forceNew">Replace the stored certificate and the identity key. Paired phones have to pair again.</param>
    /// <param name="protector">At-rest protection; null = DPAPI (CurrentUser) on Windows, no persistence elsewhere.</param>
    public static ProbeCertificate LoadOrCreate(string directory, IPAddress address, DateTimeOffset now,
        bool forceNew = false, ISecretProtector? protector = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        protector ??= OperatingSystem.IsWindows() ? new DpapiSecretProtector(Entropy) : null;
        var path = Path.Combine(directory, FilePrefix + address.ToString().Replace('.', '-') + FileSuffix);
        using var identity = LoadOrCreateIdentity(directory, forceNew, protector, out var warning);

        if (protector is not null && !forceNew)
        {
            try
            {
                if (File.Exists(path))
                {
                    var pfx = protector.Unprotect(File.ReadAllBytes(path));
                    try
                    {
                        var stored = LoadPfx(pfx);
                        if (IsUsable(stored, address, now, out var reason))
                        {
                            if (stored.PublicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(identity.ExportSubjectPublicKeyInfo()))
                                return new ProbeCertificate(stored, wasReused: true, isPersisted: true, persistenceWarning: warning);
                            reason = "it was made with another key";
                        }
                        stored.Dispose();
                        warning ??= "Stored certificate replaced: " + reason;
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(pfx);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                warning ??= "Stored certificate could not be read: " + ex.Message;
            }
        }

        var fresh = CreatePfx(address, now, identity);
        try
        {
            var persisted = false;
            if (protector is null)
            {
                warning ??= "No secret protector is available on this platform; the certificate is not persisted.";
            }
            else
            {
                try
                {
                    WriteProtected(path, fresh, protector);
                    persisted = true;
                    PruneStore(directory, path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
                {
                    warning = "Certificate could not be stored: " + ex.Message;
                }
            }
            return new ProbeCertificate(LoadPfx(fresh), wasReused: false, persisted, warning);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(fresh);
        }
    }

    /// <summary>Writes a protected file completely or not at all.</summary>
    internal static void WriteProtected(string path, ReadOnlySpan<byte> plaintext, ISecretProtector protector)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, protector.Protect(plaintext));
        File.Move(temp, path, overwrite: true);
    }

    private static ECDsa LoadOrCreateIdentity(string directory, bool forceNew, ISecretProtector? protector, out string? warning)
    {
        warning = null;
        var path = Path.Combine(directory, IdentityFile);
        var key = ECDsa.Create();
        if (protector is not null && !forceNew)
        {
            try
            {
                if (File.Exists(path))
                {
                    var stored = protector.Unprotect(File.ReadAllBytes(path));
                    try
                    {
                        key.ImportPkcs8PrivateKey(stored, out _);
                        if (key.KeySize == 256) return key;
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(stored);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                warning = "The stored identity of this PC could not be read; paired phones have to pair again: " + ex.Message;
            }
        }

        key.GenerateKey(ECCurve.NamedCurves.nistP256);
        if (protector is null) return key;
        var fresh = key.ExportPkcs8PrivateKey();
        try
        {
            WriteProtected(path, fresh, protector);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            warning ??= "The identity of this PC could not be stored: " + ex.Message;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(fresh);
        }
        return key;
    }

    /// <summary>Deletes every stored probe certificate in <paramref name="directory"/> and the identity key. Returns the number of certificates removed.</summary>
    public static int DeleteStored(string directory)
    {
        var removed = 0;
        try
        {
            if (!Directory.Exists(directory)) return 0;
            File.Delete(Path.Combine(directory, IdentityFile));
            foreach (var file in Directory.EnumerateFiles(directory, FilePrefix + "*" + FileSuffix))
            {
                File.Delete(file);
                removed++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return removed;
    }

    /// <summary>SHA-256 over the DER encoding as "AB:CD:...".</summary>
    public static string Fingerprint(X509Certificate2 certificate)
    {
        var hash = SHA256.HashData(certificate.RawData);
        var text = new StringBuilder(hash.Length * 3);
        for (var i = 0; i < hash.Length; i++)
        {
            if (i > 0) text.Append(':');
            text.Append(hash[i].ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
        return text.ToString();
    }

    /// <summary>Whether a certificate matches the profile and can still be used for <paramref name="address"/>.</summary>
    internal static bool IsUsable(X509Certificate2 certificate, IPAddress address, DateTimeOffset now, out string reason)
    {
        if (!certificate.HasPrivateKey)
        {
            reason = "the private key is missing";
            return false;
        }
        using (var key = certificate.GetECDsaPublicKey())
        {
            if (key is null || key.KeySize != 256)
            {
                reason = "it is not an ECDSA P-256 certificate";
                return false;
            }
        }
        var utcNow = now.UtcDateTime;
        if (certificate.NotBefore.ToUniversalTime() > utcNow)
        {
            reason = "it is not valid yet";
            return false;
        }
        if (certificate.NotAfter.ToUniversalTime() - utcNow < TimeSpan.FromDays(RenewBeforeDays))
        {
            reason = "it expires soon";
            return false;
        }

        var hasAddress = false;
        var hasServerAuth = false;
        foreach (var extension in certificate.Extensions)
        {
            if (extension is X509SubjectAlternativeNameExtension san)
            {
                foreach (var ip in san.EnumerateIPAddresses())
                    if (ip.Equals(address)) hasAddress = true;
            }
            else if (extension is X509EnhancedKeyUsageExtension eku)
            {
                foreach (var oid in eku.EnhancedKeyUsages)
                    if (oid.Value == ServerAuthOid) hasServerAuth = true;
            }
        }
        if (!hasAddress)
        {
            reason = "the address changed";
            return false;
        }
        if (!hasServerAuth)
        {
            reason = "the server-authentication usage is missing";
            return false;
        }
        reason = "";
        return true;
    }

    private static byte[] CreatePfx(IPAddress address, DateTimeOffset now, ECDsa key)
    {
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            throw new ArgumentException("The probe certificate is issued for an IPv4 address.", nameof(address));

        var request = new CertificateRequest(SubjectName, key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(address);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthOid)], critical: false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        using var ephemeral = request.CreateSelfSigned(now.AddDays(-BackdateDays), now.AddDays(ValidityDays));
        return ephemeral.Export(X509ContentType.Pkcs12);
    }

    /// <summary>
    /// Re-imports the PKCS#12 so the private key lives in a key container: a certificate straight from
    /// CreateSelfSigned has an ephemeral key that SChannel cannot use (0x8009030E).
    /// </summary>
    private static X509Certificate2 LoadPfx(byte[] pfx) =>
        X509CertificateLoader.LoadPkcs12(pfx, password: null, X509KeyStorageFlags.DefaultKeySet);

    private static void PruneStore(string directory, string keep)
    {
        var files = new DirectoryInfo(directory).GetFiles(FilePrefix + "*" + FileSuffix);
        if (files.Length <= MaxStoredCertificates) return;
        foreach (var file in files.OrderByDescending(f => f.LastWriteTimeUtc).Skip(MaxStoredCertificates))
        {
            if (!string.Equals(file.FullName, keep, StringComparison.OrdinalIgnoreCase))
                file.Delete();
        }
    }
}

/// <summary>Windows DPAPI (CryptProtectData) scoped to the current user. No prompts, no machine scope.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class DpapiSecretProtector : ISecretProtector
{
    private const uint CryptProtectUiForbidden = 0x1;
    private readonly byte[] _entropy;

    /// <param name="entropy">Optional additional entropy that must be supplied again to unprotect.</param>
    public DpapiSecretProtector(ReadOnlySpan<byte> entropy = default)
    {
        _entropy = entropy.ToArray();
    }

    public byte[] Protect(ReadOnlySpan<byte> plaintext) => Transform(plaintext, protect: true);

    public byte[] Unprotect(ReadOnlySpan<byte> protectedData) => Transform(protectedData, protect: false);

    private byte[] Transform(ReadOnlySpan<byte> input, bool protect)
    {
        if (input.IsEmpty) throw new CryptographicException("Nothing to transform.");
        DataBlob output = default;
        try
        {
            fixed (byte* inputPointer = input)
            fixed (byte* entropyPointer = _entropy)
            {
                var inputBlob = new DataBlob { Size = (uint)input.Length, Data = inputPointer };
                var entropyBlob = new DataBlob { Size = (uint)_entropy.Length, Data = entropyPointer };
                var entropyArgument = _entropy.Length == 0 ? null : &entropyBlob;
                var ok = protect
                    ? CryptProtectData(&inputBlob, null, entropyArgument, null, null, CryptProtectUiForbidden, &output)
                    : CryptUnprotectData(&inputBlob, null, entropyArgument, null, null, CryptProtectUiForbidden, &output);
                if (!ok)
                {
                    throw new CryptographicException(
                        $"DPAPI {(protect ? "protect" : "unprotect")} failed (error {Marshal.GetLastPInvokeError()}).");
                }
            }
            return new ReadOnlySpan<byte>(output.Data, checked((int)output.Size)).ToArray();
        }
        finally
        {
            if (output.Data is not null)
            {
                if (!protect) CryptographicOperations.ZeroMemory(new Span<byte>(output.Data, (int)output.Size));
                Marshal.FreeHGlobal((IntPtr)output.Data);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public uint Size;
        public byte* Data;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(DataBlob* dataIn, char* description, DataBlob* optionalEntropy,
        void* reserved, void* promptStruct, uint flags, DataBlob* dataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(DataBlob* dataIn, char** description, DataBlob* optionalEntropy,
        void* reserved, void* promptStruct, uint flags, DataBlob* dataOut);
}
