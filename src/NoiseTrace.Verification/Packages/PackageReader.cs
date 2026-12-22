using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Packages;

/// <summary>What is wrong with a file. Caught in <see cref="PackageReader.Read"/>.</summary>
internal sealed class PackageException(PackageProblem problem, string detail) : Exception(detail)
{
    public PackageProblem Problem { get; } = problem;
}

/// <summary>
/// Reads packages of strangers. Nothing is ever unpacked to a name the file supplies; sizes are counted while unpacking, not believed; every text,
/// number and list has a limit. What a newer version has added is ignored as long as the first part of the version number is known.
/// </summary>
internal static class PackageReader
{
    public const string DocumentName = "verification.json", ReadmeName = "readme.txt", AudioName = "audio.wav";
    public const long LargestFile = 700L << 20, LargestAudio = 1L << 30;
    public const int LargestDocument = 8 << 20, MostEntries = 32;
    /// <summary>Beyond every value that can be measured here.</summary>
    public const double LargestNumber = 1e12;
    private const int LongestText = 8000, MostItems = 5000;

    public static PackageContent Read(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            if (file.Length > LargestFile) throw new PackageException(PackageProblem.TooLarge, $"{file.Length >> 20} MB");
            return Read(file, cancellationToken);
        }
        catch (PackageException e)
        {
            return new PackageContent { Problem = e.Problem, Detail = e.Message };
        }
        catch (InvalidDataException e)
        {
            return new PackageContent { Problem = PackageProblem.Damaged, Detail = e.GetType().Name };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new PackageContent { Problem = PackageProblem.NotAPackage, Detail = $"{e.GetType().Name} 0x{e.HResult:X8}" };
        }
    }

    private static PackageContent Read(Stream file, CancellationToken cancellationToken)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException)
        {
            // Half a package still begins like one.
            var head = new byte[4];
            file.Position = 0;
            throw new PackageException(file.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4 && head.AsSpan().SequenceEqual("PK\u0003\u0004"u8) ? PackageProblem.Damaged : PackageProblem.NotAPackage, "not a complete ZIP file");
        }
        using (zip)
        {
            if (zip.Entries.Count > MostEntries) throw new PackageException(PackageProblem.TooLarge, $"{zip.Entries.Count} entries");
            ZipArchiveEntry? document = null, audio = null;
            foreach (var entry in zip.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsTrick(entry.FullName)) throw new PackageException(PackageProblem.Damaged, "an entry has a name that leads out of the package");
                // Names count exactly. Anything else is from a newer version and is left alone.
                if (entry.FullName == DocumentName) document = document is null ? entry : throw new PackageException(PackageProblem.Damaged, "two documents");
                if (entry.FullName == AudioName) audio = audio is null ? entry : throw new PackageException(PackageProblem.Damaged, "two recordings");
            }
            if (document is null) throw new PackageException(PackageProblem.NotAPackage, $"no {DocumentName}");
            if (document.Length > LargestDocument) throw new PackageException(PackageProblem.TooLarge, $"{DocumentName}: {document.Length >> 20} MB");
            var content = ReadDocument(Unpack(document, LargestDocument, cancellationToken));
            if (audio is null) return content;
            if (audio.Length > LargestAudio) throw new PackageException(PackageProblem.TooLarge, $"{AudioName}: {audio.Length >> 20} MB");
            using var sound = audio.Open();
            Span<byte> riff = stackalloc byte[12];
            if (sound.ReadAtLeast(riff, 12, throwOnEndOfStream: false) < 12 || !riff[..4].SequenceEqual("RIFF"u8) || !riff[8..].SequenceEqual("WAVE"u8))
                throw new PackageException(PackageProblem.Damaged, $"{AudioName} is no WAV file");
            return content with { HasAudio = true };
        }
    }

    internal static bool IsTrick(string name) => name.Length == 0 || name[0] is '/' or '\\' || name.Contains(':') || name.Any(char.IsControl) || name.Split('/', '\\').Contains("..");

    /// <summary>Counts what really comes out. An entry that says it is small and is not would otherwise fill the memory.</summary>
    internal static byte[] Unpack(ZipArchiveEntry entry, int limit, CancellationToken cancellationToken)
    {
        using var source = entry.Open();
        using var result = new MemoryStream();
        var buffer = new byte[1 << 16];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Length + read > limit) throw new PackageException(PackageProblem.TooLarge, $"{entry.Name} is larger than it says");
            result.Write(buffer, 0, read);
        }
        var bytes = result.ToArray();
        if (bytes.Length != entry.Length || Checksum(bytes) != entry.Crc32) throw new PackageException(PackageProblem.Damaged, $"{entry.Name} is incomplete or changed");
        return bytes;
    }

    /// <summary>The CRC-32 of the ZIP format. The framework reads it, but does not compare it.</summary>
    private static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        var crc = uint.MaxValue;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    internal static PackageContent ReadDocument(ReadOnlySpan<byte> json)
    {
        PackageDocument document;
        try
        {
            // The version decides first: what comes after it may look different in a newer one.
            using (var peek = JsonDocument.Parse(new ReadOnlyMemory<byte>(json.ToArray()), new JsonDocumentOptions { MaxDepth = 64 }))
            {
                var root = peek.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != PackageDocument.FormatName)
                    throw new PackageException(PackageProblem.NotAPackage, $"{DocumentName} is not from NoiseTrace");
                var version = root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                if (!int.TryParse(version.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) || major < 1) throw new PackageException(PackageProblem.Damaged, "no version");
                if (major > PackageDocument.Major) throw new PackageException(PackageProblem.TooNew, Clip(version, 20));
            }
            document = JsonSerializer.Deserialize<PackageDocument>(json, PackageDocument.Json) ?? throw new PackageException(PackageProblem.Damaged, "empty");
        }
        catch (JsonException e)
        {
            throw new PackageException(PackageProblem.Damaged, $"{DocumentName}, line {e.LineNumber + 1}");
        }
        if (document.Run is not { } run) throw new PackageException(PackageProblem.Damaged, "no run");
        Check(run);
        var hash = PackageDocument.Hash(run);
        var fingerprint = "sha256:" + Convert.ToHexStringLower(hash);
        if (document.Fingerprint != fingerprint) throw new PackageException(PackageProblem.Damaged, "the measured values were changed after the package was written");
        var left = 0;
        var result = Build(run, new Guid(hash.AsSpan(0, 16)), ref left);
        return new PackageContent { Run = result, Fingerprint = fingerprint, Detail = left > 0 ? $"{left} values of a newer version were left out" : null };
    }

    // ------------------------------------------------------------------ limits

    /// <summary>Everything that could make a reader of the result stumble: missing members, endless lists, texts and numbers.</summary>
    private static void Check(RunPart run)
    {
        static PackageException Bad(string what) => new(PackageProblem.Damaged, what);
        void List<T>(IReadOnlyCollection<T>? list, int most, string what)
        {
            if (list is null) return;
            if (list.Count > most) throw new PackageException(PackageProblem.TooLarge, $"{list.Count} {what}");
            if (list.Any(x => x is null)) throw Bad($"an empty entry in {what}");
        }
        void Number(double value, string what)
        {
            if (!double.IsFinite(value) || Math.Abs(value) > LargestNumber) throw Bad($"a number that cannot be true in {what}");
        }
        void Text(string? text, string what)
        {
            if (text?.Length > LongestText) throw new PackageException(PackageProblem.TooLarge, $"a text in {what}");
        }
        void Sentence(TextPart? text, string what)
        {
            Text(text?.Key, what);
            Text(text?.En, what);
            List(text?.Args, 50, what);
            foreach (var arg in text?.Args ?? []) Text(arg, what);
        }

        foreach (var text in new[] { run.Mode, run.AppVersion, run.Origin, run.StartedUtc, run.Notes }) Text(text, "run");
        Number(run.Seconds, "run");
        List(run.Checks, 1000, "checks");
        foreach (var c in run.Checks ?? [])
        {
            if (c.Id is null || !PackageWriter.IdPattern().IsMatch(c.Id)) throw Bad("a check without a name");
            Number(c.Seconds, c.Id);
            foreach (var text in new[] { c.Group, c.Outcome, c.Origin, c.Error }) Text(text, c.Id);
            Sentence(c.Summary, c.Id);
            List(c.Causes, 100, "causes");
            List(c.Advice, 100, "advice");
            foreach (var sentence in (c.Causes ?? []).Concat(c.Advice ?? [])) Sentence(sentence, c.Id);
            List(c.Measurements, 1000, "measurements");
            foreach (var m in c.Measurements ?? [])
            {
                if (m.Id is null || !PackageWriter.IdPattern().IsMatch(m.Id)) throw Bad($"a measurement without a name in {c.Id}");
                if (m.Value is { } value) Number(value, c.Id);
                Text(m.Unit, c.Id);
            }
            if (c.Facts?.Count > 1000) throw new PackageException(PackageProblem.TooLarge, "facts");
            foreach (var (key, value) in c.Facts ?? [])
            {
                Text(key, c.Id);
                Text(value ?? throw Bad($"an empty fact in {c.Id}"), c.Id);
            }
        }
        List(run.Performance, MostItems, "performance points");
        foreach (var point in run.Performance ?? [])
        {
            if (point.Length is < 5 or > 50) throw Bad("performance");
            foreach (var value in point) Number(value, "performance");
        }
        if (run.System is { } system)
        {
            foreach (var text in new[] { system.Os, system.Architecture, system.Runtime, system.Processor }) Text(text, "system");
            List(system.GraphicsCards, 64, "graphics cards");
            foreach (var name in system.GraphicsCards ?? []) Text(name, "graphics cards");
            if (system.LogicalProcessors < 0 || system.MemoryGigabytes < 0) throw Bad("system");
            List(system.Microphones, 1000, "microphones");
            foreach (var m in system.Microphones ?? [])
            {
                foreach (var text in new[] { m.Name, m.FormFactor, m.Format, m.Raw, m.Effects, m.Origin }) Text(text, "microphones");
                List(m.SampleRates, 100, "sample rates");
            }
            List(system.Sensors, MostItems, "sensors");
            foreach (var s in system.Sensors ?? [])
            {
                foreach (var text in new[] { s.Role, s.Hardware, s.Provider, s.Missing }) Text(text, "sensors");
                if (s.Count < 0) throw Bad("sensors");
            }
        }
        if (run.Noise is not { } noise) return;
        foreach (var text in new[] { noise.Suspicion, noise.CustomText, noise.DiagnosedUtc }) Text(text, "noise");
        if (noise.Feedback is { } f)
            foreach (var text in new[] { f.Verdict, f.ActualSource, f.ActualText, f.Evidence, f.EvidenceText, f.GivenUtc }) Text(text, "feedback");
        if (noise.Diagnosis is not { } d) return;
        Sentence(d.Headline, "diagnosis");
        List(d.Traits, 100, "traits");
        List(d.Sources, 100, "sources");
        List(d.Tones, 1000, "tones");
        foreach (var t in d.Tones ?? [])
            foreach (var value in new[] { t.Hz, t.LevelDb, t.ProminenceDb, t.ShareOfTime }) Number(value, "tones");
        List(d.BandCentersHz, 500, "bands");
        foreach (var hz in d.BandCentersHz ?? []) Number(hz, "bands");
        if (d.BandLevels?.Count > 100) throw new PackageException(PackageProblem.TooLarge, "situations");
        foreach (var (key, levels) in d.BandLevels ?? [])
        {
            Text(key, "bands");
            if (levels is null || levels.Length > 500) throw Bad("bands");
            foreach (var level in levels)
                if (level is { } value) Number(value, "bands");
        }
    }

    // ------------------------------------------------------------------ back into a run

    private static VerificationRun Build(RunPart run, Guid id, ref int left)
    {
        // The kind of run is indispensable; of everything else a name this version does not know is left out and counted.
        if (Named<VerificationMode>(run.Mode) is not { } mode) throw new PackageException(PackageProblem.TooNew, $"kind of validation: {Clip(run.Mode, 40)}");
        var checks = new List<CheckResult>();
        foreach (var c in run.Checks ?? [])
        {
            if (Named<CheckOutcome>(c.Outcome) is not { } outcome || Named<CheckGroup>(c.Group) is not { } group)
            {
                left++; // never guessed: it could turn "failed" into something else
                continue;
            }
            checks.Add(new CheckResult
            {
                Id = c.Id!, Group = group, Outcome = outcome, Origin = Origin(c.Origin), Seconds = c.Seconds, Summary = Sentence(c.Summary), Error = Plain(c.Error),
                Causes = [.. (c.Causes ?? []).Select(Sentence)], Advice = [.. (c.Advice ?? []).Select(Sentence)],
                Measurements = [.. (c.Measurements ?? []).Select(m => new Measurement(m.Id!, m.Value ?? double.NaN, Plain(m.Unit) ?? ""))],
                Facts = (c.Facts ?? []).ToDictionary(f => Plain(f.Key) ?? "", f => Plain(f.Value) ?? ""),
            });
        }
        return new VerificationRun
        {
            Id = id, Mode = mode, StartedUtc = Time(run.StartedUtc) ?? default, Seconds = run.Seconds, AppVersion = Plain(run.AppVersion) ?? "", Origin = Origin(run.Origin),
            Cancelled = run.Cancelled, Interrupted = run.Interrupted, Notes = Plain(run.Notes) ?? "", System = run.System is { } s ? System(s, ref left) : new SystemFacts(), Checks = checks,
            Performance = [.. (run.Performance ?? []).Select(p => new PerformancePoint(p[0], p[1], p[2], (long)p[3], (long)p[4]))],
            Noise = run.Noise is { } n ? Noise(n, ref left) : null,
        };
    }

    private static SystemFacts System(SystemPart s, ref int left)
    {
        var sensors = new List<SensorFacts>();
        foreach (var x in s.Sensors ?? [])
        {
            if (Named<SensorRole>(x.Role) is { } role && Named<HardwareKind>(x.Hardware) is { } hardware) sensors.Add(new SensorFacts(role, hardware, x.Count, Plain(x.Provider), Named<UnavailableReason>(x.Missing)));
            else left++;
        }
        return new SystemFacts
        {
            OsVersion = Plain(s.Os) ?? "", Architecture = Plain(s.Architecture) ?? "", Runtime = Plain(s.Runtime) ?? "", CpuName = Plain(s.Processor), GpuNames = [.. (s.GraphicsCards ?? []).Select(g => Plain(g) ?? "")],
            LogicalProcessors = s.LogicalProcessors, MemoryMegabytes = s.MemoryGigabytes * 1024L, HasBattery = s.Battery, IsVirtualMachine = s.VirtualMachine, IsElevated = s.Administrator, IsPortable = s.Portable,
            Microphones = [.. (s.Microphones ?? []).Select(m => new MicrophoneFacts
            {
                Name = Plain(m.Name), FormFactor = Plain(m.FormFactor), IsDefault = m.Default, IsActive = m.Active, MixFormat = Plain(m.Format), SampleRates = m.SampleRates ?? [],
                Raw = Named<Tristate>(m.Raw) ?? Tristate.Unknown, Effects = Named<Tristate>(m.Effects) ?? Tristate.Unknown, Origin = Origin(m.Origin),
            })],
            Sensors = sensors,
        };
    }

    private static NoiseObservation Noise(NoisePart n, ref int left)
    {
        UserFeedback? feedback = null;
        if (n.Feedback is { } f)
        {
            // An unknown way of confirming counts as none, so that an opinion can never become a known answer by a misunderstanding.
            if (Named<FeedbackVerdict>(f.Verdict) is { } verdict)
                feedback = new UserFeedback
                {
                    Verdict = verdict, ActualSource = Named<NoiseSource>(f.ActualSource), ActualText = Plain(f.ActualText) ?? "", Evidence = Named<SourceEvidence>(f.Evidence) ?? SourceEvidence.None,
                    EvidenceText = Plain(f.EvidenceText) ?? "", GivenUtc = Time(f.GivenUtc) ?? default,
                };
            else left++;
        }
        DiagnosisFacts? diagnosis = null;
        if (n.Diagnosis is { } d)
        {
            var sources = new List<SourceFacts>();
            foreach (var s in d.Sources ?? [])
            {
                if (Named<NoiseSource>(s.Source) is { } source && Named<SupportLevel>(s.Support) is { } support) sources.Add(new SourceFacts(source, support));
                else left++;
            }
            diagnosis = new DiagnosisFacts
            {
                Headline = Sentence(d.Headline), State = Named<SoundState>(d.State) ?? SoundState.NotAssessed, Confidence = Named<ConfidenceLevel>(d.Confidence) ?? ConfidenceLevel.Insufficient,
                Traits = (d.Traits ?? []).Select(Named<SoundTraits>).Aggregate(SoundTraits.None, (all, t) => all | (t ?? SoundTraits.None)), Sources = sources,
                Tones = [.. (d.Tones ?? []).Select(t => new ToneFacts(t.Hz, t.LevelDb, t.ProminenceDb, t.ShareOfTime))], BandCentersHz = d.BandCentersHz ?? [],
                BandLevels = (d.BandLevels ?? []).ToDictionary(b => Plain(b.Key) ?? "", b => b.Value.Select(l => l is { } v ? (float)v : float.NaN).ToArray()),
            };
        }
        return new NoiseObservation
        {
            Suspicion = Named<NoiseSuspicion>(n.Suspicion) ?? NoiseSuspicion.Unknown, CustomText = Plain(n.CustomText) ?? "", Diagnosis = diagnosis, DiagnosedUtc = Time(n.DiagnosedUtc), Feedback = feedback,
        };
    }

    /// <summary>Only names count. A number would be taken for whatever has this place in the list today.</summary>
    private static T? Named<T>(string? name) where T : struct, Enum => name is { Length: > 0 } && char.IsLetter(name[0]) && !name.Contains(',') && Enum.TryParse<T>(name, out var value) && Enum.IsDefined(value) ? value : null;

    /// <summary>What does not say that it was measured on real hardware is not taken for it.</summary>
    private static DataOrigin Origin(string? name) => Named<DataOrigin>(name) ?? DataOrigin.Simulated;

    private static DateTimeOffset? Time(string? text) =>
        DateTimeOffset.TryParseExact(text, ["yyyy-MM-dd'T'HH'Z'", "yyyy-MM-dd'T'HH':'mm'Z'", "yyyy-MM-dd'T'HH':'mm':'ss'Z'"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    private static LocalizedText Sentence(TextPart? text)
    {
        if (text?.Key is not { Length: > 0 } key) return new LocalizedText();
        // Sentences a table does not know are shown as they are in English rather than as a key.
        return !PackageWriter.KeyPattern().IsMatch(key) ? LocalizedText.Literal(Plain(text.En) ?? "") : new LocalizedText { Key = key, Args = [.. (text.Args ?? []).Select(a => new string([.. a.Where(c => !char.IsControl(c) || c is (char)0x1E or (char)0x1F)]))] };
    }

    private static string? Plain(string? text) => text is null ? null : new string([.. text.Where(c => !char.IsControl(c) || c == '\n')]);
    private static string Clip(string? text, int length) => Plain(text) is { } t ? t.Length > length ? t[..length] : t : "";
}
