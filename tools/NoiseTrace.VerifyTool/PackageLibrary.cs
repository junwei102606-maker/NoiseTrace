using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NoiseTrace.Core;
using NoiseTrace.Verification.Packages;

namespace NoiseTrace.VerifyTool;

/// <summary>A package that was kept, exactly as it came.</summary>
internal sealed record StoredFile(string Name, long Bytes, bool HasAudio, string? Detail);

/// <summary>One run of the validation centre. The same run may have arrived several times, for example once more with an answer of the user.</summary>
internal sealed record StoredRun
{
    public const int IdLength = 12;
    /// <summary>"sha256:" and 64 digits.</summary>
    public required string Fingerprint { get; init; }
    /// <summary>From the file with the latest answer.</summary>
    public required VerificationRun Run { get; init; }
    /// <summary>The one <see cref="Run"/> was read from comes first.</summary>
    public required IReadOnlyList<StoredFile> Files { get; init; }

    public string Id => Digits(Fingerprint)[..IdLength];
    /// <summary>What is not from real hardware says nothing about hardware.</summary>
    public bool IsReal => Run.Origin == DataOrigin.Real;
    public bool HasAudio => Files.Any(f => f.HasAudio);
    public string Version { get => field ??= Words.Line(Run.AppVersion, 40); }
    /// <summary>A simulated PC never becomes the same device as a real one.</summary>
    public string Device { get => field ??= (IsReal ? "" : "simulated | ") + Devices.Key(Run.System); }

    public static string Digits(string fingerprint) => fingerprint[(fingerprint.IndexOf(':') + 1)..];
}

/// <summary>Everything that was imported, newest first.</summary>
/// <param name="Damaged">Files in the folder that could be read once and cannot any more.</param>
internal sealed record Collection(IReadOnlyList<StoredRun> Runs, IReadOnlyList<(StoredFile File, PackageProblem Problem)> Damaged);

internal enum ImportOutcome
{
    New,
    /// <summary>A run that is already there, exported again with something else in it. Kept, but counted once.</summary>
    AnotherCopy,
    /// <summary>The very same file. Nothing to do.</summary>
    Repeated,
    /// <summary>Left where it is.</summary>
    Unusable,
}

internal sealed record ImportedFile(string Path, ImportOutcome Outcome, PackageContent Content);

/// <summary>
/// The folder with the packages. The files themselves are the only thing that matters: their names are made of the fingerprint of the run and the
/// check sum of the file, and <c>index.json</c> is a table of contents that is written anew whenever it does not fit.
/// </summary>
internal sealed class PackageLibrary(string folder)
{
    private const string Incoming = "incoming-";
    /// <summary>For ZIP files with packages in them, as they come from forms that only accept known kinds of files.</summary>
    private const int MostInOneZip = 2000;
    private const long LargestPackage = 700L << 20, LargestZip = 4L << 30;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly VerificationPackages _reader = new(() => new PrivateNames());

    public string Folder { get; } = Path.GetFullPath(folder);
    public string PackageFolder => Path.Combine(Folder, "packages");
    public string IndexPath => Path.Combine(Folder, "index.json");
    public string ReportFolder => Path.Combine(Folder, "report");

    public Task<PackageContent> ReadAsync(string path, CancellationToken cancellationToken = default) => _reader.ReadAsync(path, cancellationToken);

    // ------------------------------------------------------------------ import

    /// <summary>
    /// Reads files and folders and keeps what is a package. Two windows that import at the same time wait for each other. Files that were named come first, then the folders.
    /// </summary>
    public async Task<IReadOnlyList<ImportedFile>> ImportAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        using var gate = Lock();
        foreach (var old in Directory.EnumerateFileSystemEntries(PackageFolder, Incoming + "*")) Delete(old); // from an import that was cut off
        var folders = paths.ToLookup(Directory.Exists);
        var results = await ImportAllAsync(folders[false].Select(p => (p, p)), named: true, cancellationToken).ConfigureAwait(false);
        foreach (var path in folders[true]) results.AddRange(await ImportAllAsync(FilesIn(path), named: false, cancellationToken).ConfigureAwait(false));
        return results;
    }

    /// <summary>Links are not followed: they could lead round in a circle or out of the folder. What was imported before is not imported from itself.</summary>
    private IEnumerable<(string Path, string Shown)> FilesIn(string path)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return Directory.EnumerateFiles(path, "*", options).Where(f => Path.GetExtension(f).ToLowerInvariant() is VerificationPackages.Extension or ".zip")
            .Where(f => !Path.GetFullPath(f).StartsWith(PackageFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).Select(f => (f, f));
    }

    /// <param name="files">Where the file is, and how it is called towards the user.</param>
    /// <param name="named">The user meant exactly these files, so that every one gets an answer. ZIP files that lie about in a folder are none of our business.</param>
    private async Task<List<ImportedFile>> ImportAllAsync(IEnumerable<(string Path, string Shown)> files, bool named, CancellationToken cancellationToken)
    {
        var list = files.ToList();
        var results = new List<ImportedFile>[list.Count];
        await Parallel.ForAsync(0, list.Count, cancellationToken, async (i, token) =>
        {
            var (path, shown) = list[i];
            var result = await ImportOneAsync(path, shown, token).ConfigureAwait(false);
            var (inside, foreign) = result.Outcome == ImportOutcome.Unusable ? await UnpackAsync(path, shown, token).ConfigureAwait(false) : ([], false);
            results[i] = inside.Count > 0 ? inside : foreign && !named && Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? [] : [result];
        }).ConfigureAwait(false);
        // Which of several equal files came first is decided by their order, not by which processor was faster.
        var seen = new HashSet<string>();
        return [.. results.SelectMany(r => r).Select(r => r.Outcome is ImportOutcome.New && !seen.Add(r.Content.Fingerprint) ? r with { Outcome = ImportOutcome.AnotherCopy } : r)];
    }

    private async Task<ImportedFile> ImportOneAsync(string path, string shown, CancellationToken cancellationToken)
    {
        ImportedFile Bad(PackageContent content) => new(shown, ImportOutcome.Unusable, content);
        FileStream source;
        try
        {
            // Kept open without letting anybody write, so that what is checked is what is kept.
            source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Bad(new PackageContent { Problem = PackageProblem.NotAPackage, Detail = $"{e.GetType().Name} 0x{e.HResult:X8}" });
        }
        await using (source)
        {
            var content = await _reader.ReadAsync(path, cancellationToken).ConfigureAwait(false);
            if (content.Problem != PackageProblem.None) return Bad(content);
            var temporary = Path.Combine(PackageFolder, Incoming + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                byte[] sum;
                await using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.Asynchronous))
                {
                    await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                    target.Position = 0;
                    sum = await SHA256.HashDataAsync(target, cancellationToken).ConfigureAwait(false);
                }
                var run = StoredRun.Digits(content.Fingerprint)[..16];
                var name = $"{run}-{Convert.ToHexStringLower(sum)[..16]}{VerificationPackages.Extension}";
                lock (_reader) // the same run may be in several of the files that are read side by side
                {
                    var target = new FileInfo(Path.Combine(PackageFolder, name));
                    if (target.Exists && target.Length == source.Length) return new ImportedFile(shown, ImportOutcome.Repeated, content);
                    var known = Directory.EnumerateFiles(PackageFolder, run + "-*" + VerificationPackages.Extension).Any();
                    File.Move(temporary, target.FullName, overwrite: true);
                    return new ImportedFile(shown, known ? ImportOutcome.AnotherCopy : ImportOutcome.New, content);
                }
            }
            finally
            {
                Delete(temporary);
            }
        }
    }

    /// <summary>
    /// Packages inside of an ordinary ZIP file. The names in it are shown and nothing else; every file is written under a name of our own, and counted while
    /// it is unpacked. ZIP files in ZIP files are not opened.
    /// </summary>
    /// <returns>Foreign: a sound ZIP file that has nothing to do with NoiseTrace.</returns>
    private async Task<(List<ImportedFile> Inside, bool Foreign)> UnpackAsync(string path, string shown, CancellationToken cancellationToken)
    {
        var results = new List<ImportedFile>();
        var foreign = false;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            foreign = !zip.Entries.Any(e => e.FullName == "verification.json");
            var left = LargestZip;
            foreach (var entry in zip.Entries.Where(e => e.Name.EndsWith(VerificationPackages.Extension, StringComparison.OrdinalIgnoreCase)))
            {
                var name = $"{shown} > {Words.Line(entry.FullName, 120)}";
                void TooLarge() => results.Add(new ImportedFile(name, ImportOutcome.Unusable, new PackageContent { Problem = PackageProblem.TooLarge }));
                if (results.Count >= MostInOneZip)
                {
                    TooLarge();
                    break;
                }
                var temporary = Path.Combine(PackageFolder, Incoming + Guid.NewGuid().ToString("N") + ".unpacked");
                try
                {
                    var size = 0L;
                    await using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    await using (var source = entry.Open())
                    {
                        var buffer = new byte[1 << 16];
                        for (int read; (read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0 && (size += read) <= Math.Min(left, LargestPackage);) await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }
                    if (size > Math.Min(left, LargestPackage)) TooLarge();
                    else results.Add(await ImportOneAsync(temporary, name, cancellationToken).ConfigureAwait(false));
                    left -= size;
                }
                catch (InvalidDataException)
                {
                    results.Add(new ImportedFile(name, ImportOutcome.Unusable, new PackageContent { Problem = PackageProblem.Damaged }));
                }
                finally
                {
                    Delete(temporary);
                }
                if (left <= 0) break;
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { } // no ZIP file: what the reader said about it stands
        return (results, foreign);
    }

    // ------------------------------------------------------------------ what is there

    /// <summary>Reads every package again. Several files of the same run become one, with the latest answer of the user.</summary>
    public async Task<Collection> LoadAsync(CancellationToken cancellationToken = default)
    {
        var files = Files();
        var contents = new (StoredFile File, PackageContent Content)[files.Length];
        await Parallel.ForAsync(0, files.Length, cancellationToken, async (i, token) =>
        {
            var content = await _reader.ReadAsync(files[i].FullName, token).ConfigureAwait(false);
            contents[i] = (new StoredFile(files[i].Name, files[i].Length, content.HasAudio, content.Detail), content);
        }).ConfigureAwait(false);
        return Combine(contents);
    }

    internal static Collection Combine(IReadOnlyList<(StoredFile File, PackageContent Content)> contents)
    {
        var runs = contents.Where(c => c.Content.Run is not null).GroupBy(c => c.Content.Fingerprint).Select(copies =>
        {
            var ordered = copies.OrderByDescending(c => c.Content.Run!.Noise?.Feedback is { } f ? f.GivenUtc.UtcDateTime : DateTime.MinValue).ThenByDescending(c => c.Content.Run!.Noise?.Feedback is not null)
                .ThenByDescending(c => c.Content.Run!.System.CpuName is not null || c.Content.Run.System.GpuNames.Count > 0).ThenBy(c => c.File.Name, StringComparer.Ordinal).ToList();
            return new StoredRun { Fingerprint = copies.Key, Run = ordered[0].Content.Run!, Files = [.. ordered.Select(c => c.File)] };
        });
        return new Collection([.. runs.OrderByDescending(r => r.Run.StartedUtc).ThenBy(r => r.Fingerprint, StringComparer.Ordinal)],
            [.. contents.Where(c => c.Content.Run is null).OrderBy(c => c.File.Name, StringComparer.Ordinal).Select(c => (c.File, c.Content.Problem))]);
    }

    private FileInfo[] Files() => Directory.Exists(PackageFolder) ? [.. new DirectoryInfo(PackageFolder).EnumerateFiles("*" + VerificationPackages.Extension).OrderBy(f => f.Name, StringComparer.Ordinal)] : [];

    /// <summary>Whether a package was added after the file had been written, or there is no such file.</summary>
    public bool HasNewerThan(string path) => !File.Exists(path) || File.GetLastWriteTimeUtc(path) is var written && Files().Any(f => f.LastWriteTimeUtc > written);

    /// <summary>Finds runs by the beginning of their fingerprint, with or without "sha256:". Only their own files are read.</summary>
    public async Task<Collection> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        var digits = StoredRun.Digits(id.Trim()).ToLowerInvariant();
        if (digits.Length < 4 || !digits.All(char.IsAsciiHexDigitLower)) return new Collection([], []);
        var start = digits.Length > 16 ? digits[..16] : digits;
        var contents = new List<(StoredFile, PackageContent)>();
        foreach (var file in Files().Where(f => f.Name.StartsWith(start, StringComparison.Ordinal)))
        {
            var content = await _reader.ReadAsync(file.FullName, cancellationToken).ConfigureAwait(false);
            if (content.Run is null || StoredRun.Digits(content.Fingerprint).StartsWith(digits, StringComparison.Ordinal)) contents.Add((new StoredFile(file.Name, file.Length, content.HasAudio, content.Detail), content));
        }
        return Combine(contents);
    }

    public void Remove(IEnumerable<StoredFile> files)
    {
        using var gate = Lock();
        foreach (var file in files) File.Delete(Path.Combine(PackageFolder, file.Name));
    }

    // ------------------------------------------------------------------ table of contents

    /// <summary>One line per run. Can be used by other programs; NoiseTrace reads it only to list quickly.</summary>
    internal sealed record IndexEntry
    {
        public string Id { get; init; } = "";
        public string Fingerprint { get; init; } = "";
        public IReadOnlyList<IndexFile> Files { get; init; } = [];
        public DateTimeOffset StartedUtc { get; init; }
        public VerificationMode Mode { get; init; }
        public string Version { get; init; } = "";
        public DataOrigin Origin { get; init; }
        public CheckOutcome Result { get; init; }
        public string Device { get; init; } = "";
        public bool HasAudio { get; init; }
        public bool HasFeedback { get; init; }
    }

    internal sealed record IndexFile(string Name, long Bytes);
    internal sealed record IndexDocument
    {
        public const int CurrentFormat = 1;
        public int Format { get; init; }
        public IReadOnlyList<IndexEntry> Runs { get; init; } = [];
        public IReadOnlyList<IndexFile> Damaged { get; init; } = [];
    }

    /// <summary>The table of contents if it fits the files; otherwise it is made again.</summary>
    public async Task<IndexDocument> IndexAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (File.Exists(IndexPath) && JsonSerializer.Deserialize<IndexDocument>(await File.ReadAllBytesAsync(IndexPath, cancellationToken).ConfigureAwait(false), Json) is { Format: IndexDocument.CurrentFormat } index
                && index.Runs.SelectMany(r => r.Files).Concat(index.Damaged).OrderBy(f => f.Name, StringComparer.Ordinal).SequenceEqual(Files().Select(f => new IndexFile(f.Name, f.Length)))) return index;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NullReferenceException or ArgumentNullException) { } // it is only a copy of what the packages say
        return WriteIndex(await LoadAsync(cancellationToken).ConfigureAwait(false));
    }

    public IndexDocument WriteIndex(Collection collection)
    {
        static IndexFile File_(StoredFile f) => new(f.Name, f.Bytes);
        var index = new IndexDocument
        {
            Format = IndexDocument.CurrentFormat, Damaged = [.. collection.Damaged.Select(d => File_(d.File))],
            Runs = [.. collection.Runs.Select(r => new IndexEntry
            {
                Id = r.Id, Fingerprint = r.Fingerprint, Files = [.. r.Files.Select(File_)], StartedUtc = r.Run.StartedUtc, Mode = r.Run.Mode, Version = r.Version, Origin = r.Run.Origin, Result = r.Run.Overall,
                Device = r.Device, HasAudio = r.HasAudio, HasFeedback = r.Run.Noise?.Feedback is not null,
            })],
        };
        if (Directory.Exists(Folder)) WriteWhenDifferent(IndexPath, JsonSerializer.SerializeToUtf8Bytes(index, Json));
        return index;
    }

    /// <summary>Leaves a file alone that already says the same, and never leaves half a file.</summary>
    public static void WriteWhenDifferent(string path, byte[] content)
    {
        if (File.Exists(path) && new FileInfo(path).Length == content.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(content)) return;
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, content);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            Delete(temporary);
        }
    }

    // ------------------------------------------------------------------ files

    private FileStream Lock()
    {
        Directory.CreateDirectory(PackageFolder);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(Path.Combine(Folder, "in-use.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 100 && File.Exists(Path.Combine(Folder, "in-use.lock")))
            {
                Thread.Sleep(100);
            }
        }
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the next import tries again
    }
}
