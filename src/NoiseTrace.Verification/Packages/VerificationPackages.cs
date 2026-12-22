using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Packages;

/// <inheritdoc cref="IVerificationPackages"/>
/// <remarks>Thread-safe. Nothing is ever sent anywhere: a package is a file, and what happens to it is up to the user.</remarks>
public sealed class VerificationPackages : IVerificationPackages
{
    public const string Extension = ".ntverify";

    /// <summary>All entries carry this date; the time of the export is nobody's business. The oldest one the format can express.</summary>
    private static readonly DateTimeOffset NoDate = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly Func<PrivateNames> _names;
    private readonly Func<Guid, string?>? _audioPath;
    private readonly ILocalizer? _english;

    /// <param name="names">
    /// Names to remove, asked for every package: <c>() => PrivateNames.FromEnvironment()</c>, with the Wi-Fi names the app knows.
    /// </param>
    /// <param name="audioPath">Path of the sound of a recording in the library, or null when it was not kept. Without it packages never contain sound.</param>
    /// <param name="english">All text tables in English. With it every sentence is also readable without NoiseTrace.</param>
    public VerificationPackages(Func<PrivateNames>? names = null, Func<Guid, string?>? audioPath = null, ILocalizer? english = null)
    {
        _names = names ?? (() => PrivateNames.FromEnvironment());
        _audioPath = audioPath;
        _english = english;
    }

    /// <summary>For the tests: a drive that fills up while something is written.</summary>
    internal Func<string, Stream> CreateFile { get; init; } = path => new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16);

    public PackagePreview Preview(VerificationRun run, PackageOptions options)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(options);
        var audio = AudioOf(run, options);
        var (document, unknown) = Build(run, options, audio is not null);
        var json = document.ToBytes();
        return new PackagePreview
        {
            Lines = PackageSummary.Lines(run, document, options, audio, unknown), Json = Encoding.UTF8.GetString(json),
            ApproximateBytes = Compressed(json) + 1200 + (audio is null ? 0 : (long)(new FileInfo(audio).Length * 0.85)),
        };
    }

    public Task ExportAsync(VerificationRun run, PackageOptions options, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Task.Run(() => Export(run, options, Path.GetFullPath(path), cancellationToken), cancellationToken);
    }

    public Task<PackageContent> ReadAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(() => string.IsNullOrWhiteSpace(path) ? new PackageContent { Problem = PackageProblem.NotAPackage } : PackageReader.Read(path, cancellationToken), cancellationToken);

    private (PackageDocument Document, IReadOnlyCollection<string> UnknownFacts) Build(VerificationRun run, PackageOptions options, bool audio)
    {
        var writer = new PackageWriter(run, options, _names(), _english);
        return (writer.Build(audio), writer.UnknownFacts);
    }

    /// <summary>Only when the user has switched it on for this export, the run is a noise test, and its sound was kept.</summary>
    private string? AudioOf(VerificationRun run, PackageOptions options) =>
        options.Audio && run.Noise?.SessionId is { } id && _audioPath?.Invoke(id) is { } path && File.Exists(path) ? path : null;

    private void Export(VerificationRun run, PackageOptions options, string path, CancellationToken cancellationToken)
    {
        var audio = AudioOf(run, options);
        var json = Build(run, options, audio is not null).Document.ToBytes();
        var temporary = $"{path}.{Guid.NewGuid():N}"[..(path.Length + 9)] + ".tmp";
        try
        {
            using (var file = CreateFile(temporary))
            {
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8))
                {
                    Add(zip, PackageReader.DocumentName, json);
                    Add(zip, PackageReader.ReadmeName, Encoding.UTF8.GetBytes(PackageSummary.Readme(audio is not null)));
                    if (audio is not null) AddAudio(zip, audio, cancellationToken);
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (file is FileStream real) real.Flush(flushToDisk: true);
            }
            Replace(temporary, path);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the drive is gone, and the file with it
            throw;
        }
    }

    private static void Replace(string temporary, string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temporary, path, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < 5 && !Directory.Exists(path) && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(15 << attempt); // a virus scanner looks at the new file
            }
        }
    }

    private static Stream Create(ZipArchive zip, string name, CompressionLevel level = CompressionLevel.Optimal)
    {
        var entry = zip.CreateEntry(name, level);
        entry.LastWriteTime = NoDate;
        return entry.Open();
    }

    private static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        using var target = Create(zip, name);
        target.Write(bytes);
    }

    /// <summary>
    /// The samples with a new header. The file itself is not copied: a WAV file can carry texts, for example the name of the program or the user
    /// who last saved it.
    /// </summary>
    private static void AddAudio(ZipArchive zip, string path, CancellationToken cancellationToken)
    {
        using var source = new WavReader(path);
        using var target = Create(zip, PackageReader.AudioName, CompressionLevel.Fastest);
        var bytes = source.Length * 2;
        if (bytes > PackageReader.LargestAudio - 1000) throw new IOException("The recording is too long for a package.");
        Span<byte> header = stackalloc byte[44];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], (uint)(36 + bytes));
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[22..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[24..], (uint)source.SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(header[28..], (uint)source.SampleRate * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header[32..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[40..], (uint)bytes);
        target.Write(header);
        var samples = new float[1 << 14];
        var block = new byte[samples.Length * 2];
        for (long left = source.Length; left > 0;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = source.Read(samples.AsSpan(0, (int)Math.Min(left, samples.Length)));
            if (count == 0) throw new IOException("The recording ended too early.");
            for (var i = 0; i < count; i++) BinaryPrimitives.WriteInt16LittleEndian(block.AsSpan(2 * i), (short)MathF.Round(Math.Clamp(samples[i], -1f, 1f) * 32767f));
            target.Write(block, 0, 2 * count);
            left -= count;
        }
    }

    private static long Compressed(byte[] bytes)
    {
        using var result = new MemoryStream();
        using (var deflate = new DeflateStream(result, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(bytes);
        return result.Length;
    }
}

/// <summary>The preview in words, and the note that goes with every package. Both say the same as the document, only shorter.</summary>
internal static class PackageSummary
{
    private const int Shown = 160;

    public static IReadOnlyList<PackagePreviewLine> Lines(VerificationRun run, PackageDocument document, PackageOptions options, string? audio, IReadOnlyCollection<string> unknownFacts)
    {
        var part = document.Run!;
        var system = part.System!;
        var lines = new List<PackagePreviewLine>();
        void Add(string name, LocalizedText value) => lines.Add(new PackagePreviewLine(new($"verify.package.line.{name}"), value, true));
        void Leave(string name, string? reason = null) => lines.Add(new PackagePreviewLine(new($"verify.package.line.{name}"), new("verify.package.out." + (reason ?? name)), false));
        static LocalizedText Plain(string? text) => LocalizedText.Literal(string.IsNullOrEmpty(text) ? "–" : text.Length > Shown ? text[..Shown] + "…" : text);
        static string N(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

        Add("version", Plain(part.AppVersion));
        if (run.Origin != DataOrigin.Real) Add("origin", new("verify.package.value." + run.Origin));
        Add("mode", new("verify.mode." + run.Mode));
        Add("time", Plain(part.StartedUtc));
        Add("checks", new("verify.package.value.checks", part.Checks!.Count, run.Count(CheckOutcome.Passed), run.Count(CheckOutcome.Attention), run.Count(CheckOutcome.Failed),
            part.Checks.Count - run.Count(CheckOutcome.Passed) - run.Count(CheckOutcome.Attention) - run.Count(CheckOutcome.Failed)));
        if (part.Checks.Exists(c => c.Error is not null)) Add("errors", Plain(string.Join(", ", part.Checks.Where(c => c.Error is not null).Select(c => c.Error).Distinct())));
        Add("windows", Plain($"{system.Os}, {system.Architecture}"));
        Add("size", new("verify.package.value.size", system.LogicalProcessors, system.MemoryGigabytes is { } memory ? memory : "–"));
        var names = string.Join(", ", new[] { system.Processor }.Concat(system.GraphicsCards ?? []).Where(n => !string.IsNullOrEmpty(n)));
        if (options.HardwareNames) Add("hardware", Plain(names));
        if (system.Sensors!.Count > 0) Add("sensors", new("verify.package.value.sensors", system.Sensors.Where(s => s.Missing is null).Sum(s => s.Count), system.Sensors.Count(s => s.Missing is not null)));
        // Inputs without a format are known to Windows, but unplugged or switched off.
        var formats = system.Microphones!.Where(m => !string.IsNullOrEmpty(m.Format)).Select(m => m.Format).Distinct().ToList();
        if (system.Microphones!.Count > 0) Add("microphones", formats.Count > 0 ? Plain(string.Join(", ", formats)) : new("verify.package.value.noMicrophone"));
        var devices = system.Microphones.Select(m => m.Name).Concat(part.Checks.SelectMany(c => c.Facts ?? []).Where(f => CheckResult.SensitiveFacts.Contains(f.Key)).Select(f => f.Value)).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
        if (options.DeviceNames && devices.Count > 0) Add("devices", Plain(string.Join(", ", devices)));
        if (part.Performance!.Count > 0) Add("performance", new("verify.package.value.performance", part.Performance.Count, N(part.Performance.Max(p => p[1])), N(part.Performance.Max(p => p[2]))));
        if (part.Noise is { } noise)
        {
            Add("suspicion", new("verify.suspicion." + noise.Suspicion));
            if (noise.Diagnosis is { } d)
            {
                Add("diagnosis", d.Headline?.Key is { } key && PackageWriter.KeyPattern().IsMatch(key) ? new LocalizedText { Key = key, Args = d.Headline.Args ?? [] } : Plain(d.Headline?.En));
                if (d.BandLevels is { Count: > 0 }) Add("spectrum", new("verify.package.value.spectrum", d.BandCentersHz!.Count, d.Tones!.Count));
            }
            if (noise.Feedback is { } f) Add("feedback", new("verify.package.value.feedback", new LocalizedText("verify.verdict." + f.Verdict), new LocalizedText("verify.evidence." + f.Evidence)));
        }
        var written = string.Join(" / ", new[] { part.Notes, part.Noise?.CustomText, part.Noise?.Feedback?.ActualText, part.Noise?.Feedback?.EvidenceText }.Where(t => !string.IsNullOrEmpty(t)));
        if (options.Notes && written.Length > 0) Add("notes", Plain(written));
        if (audio is not null) Add("audio", new("verify.package.value.audio", N(new FileInfo(audio).Length / 1048576.0)));

        // What stays here, said as clearly as what goes.
        if (audio is null) Leave("audio", options.Audio ? "noAudio" : "audio");
        if (!options.HardwareNames) Leave("hardware");
        if (!options.DeviceNames) Leave("devices");
        if (!options.Notes) Leave("notes");
        foreach (var never in new[] { "people", "addresses", "ids", "paths", "keys" }) Leave(never);
        if (unknownFacts.Count > 0) lines.Add(new PackagePreviewLine(new("verify.package.line.unknown"), Plain(string.Join(", ", unknownFacts)), false));
        return lines;
    }

    /// <summary>In both languages, because nobody knows who opens it.</summary>
    public static string Readme(bool audio)
    {
        var text = new StringBuilder();
        foreach (var language in new[] { "en", "zh-CN" })
        {
            var table = new JsonLocalizer(language).RegisterAssembly(typeof(PackageSummary).Assembly);
            text.Append(table.Get("verify.package.readme.title")).Append("\r\n\r\n").Append(table.Get("verify.package.readme.text")).Append("\r\n")
                .Append(table.Get(audio ? "verify.package.readme.withAudio" : "verify.package.readme.withoutAudio")).Append("\r\n\r\n\r\n");
        }
        return text.ToString();
    }
}
