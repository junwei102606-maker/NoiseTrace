using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Storage.Formats;

namespace NoiseTrace.Storage.Tests;

/// <summary>One valid archive, taken apart, that the tests rebuild with changes.</summary>
public sealed class ArchiveFixture : IAsyncLifetime
{
    internal Dictionary<string, byte[]> Entries { get; } = [];
    internal byte[] Bytes { get; private set; } = [];

    public async ValueTask InitializeAsync()
    {
        using var library = new TempLibrary();
        var manifest = await Sample.RecordAsync(library.Store, 60, audio: true);
        library.Store.SaveAnalysis(manifest.Id, new AnalysisReport
        {
            Headline = new Core.Localization.LocalizedText("h", "1"),
            Findings = [new Finding { Id = "f", Kind = FindingKind.SteadyTone, Title = new Core.Localization.LocalizedText("t"), Summary = new Core.Localization.LocalizedText("s"), Metrics = new Dictionary<string, double> { ["a"] = double.NaN } }],
        });
        var path = Path.Combine(library.Base, "a.ntsession");
        await library.Store.ExportAsync(manifest.Id, path, new SessionExportOptions());
        Bytes = File.ReadAllBytes(path);
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            var copy = new MemoryStream();
            stream.CopyTo(copy);
            Entries[entry.FullName] = copy.ToArray();
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public sealed class ArchiveTests(ArchiveFixture fixture) : IClassFixture<ArchiveFixture>
{
    private static byte[] Zip(IEnumerable<KeyValuePair<string, byte[]>> entries)
    {
        var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in entries)
            {
                using var stream = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
                stream.Write(bytes);
            }
        return memory.ToArray();
    }

    internal byte[] ZipWith(string name, byte[] content) => Zip(new Dictionary<string, byte[]>(fixture.Entries) { [name] = content });

    private byte[] ZipWithJson(string name, Action<JsonObject> change)
    {
        var node = JsonNode.Parse(fixture.Entries[name])!.AsObject();
        change(node);
        return ZipWith(name, Encoding.UTF8.GetBytes(node.ToJsonString()));
    }

    /// <summary>Imports and expects a refusal that leaves the library as it was.</summary>
    internal static void AssertRejected(byte[] archive, StorageErrorCode? code = null, SessionImportLimits? limits = null)
    {
        using var library = new TempLibrary(new SessionStoreOptions { ImportLimits = limits ?? new SessionImportLimits() });
        var changes = 0;
        library.Store.LibraryChanged += () => changes++;
        var path = Path.Combine(library.Base, "hostile.ntsession");
        File.WriteAllBytes(path, archive);
        var error = Assert.ThrowsAsync<SessionStorageException>(() => library.Store.ImportAsync(path)).GetAwaiter().GetResult();
        if (code is not null) Assert.Equal(code, error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
        Assert.DoesNotContain("storage.error", error.Message); // a sentence, not a key
        Assert.Equal(0, changes);
        Assert.Empty(library.Store.List());
        Assert.Empty(Directory.GetDirectories(library.Root));
        Assert.Equal(["hostile.ntsession"], Directory.GetFiles(library.Base).Select(Path.GetFileName)); // nothing beside the library
    }

    private static Guid Import(TempLibrary library, string path) => library.Store.ImportAsync(path, TestContext.Current.CancellationToken).GetAwaiter().GetResult();

    internal static SessionData Accept(byte[] archive)
    {
        using var library = new TempLibrary();
        var path = Path.Combine(library.Base, "ok.ntsession");
        File.WriteAllBytes(path, archive);
        var id = Import(library, path);
        return library.Reopen().Load(id);
    }

    // ------------------------------------------------------------------ round trip

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Export_and_import_keep_everything(bool audio)
    {
        using var library = new TempLibrary();
        var manifest = await Sample.RecordAsync(library.Store, 60, audio: true);
        library.Store.SaveAnalysis(manifest.Id, new Filler().Create<AnalysisReport>());
        var original = library.Store.Load(manifest.Id);
        var path = Path.Combine(library.Base, "sub", "x.ntsession");
        await library.Store.ExportAsync(manifest.Id, path, new SessionExportOptions { IncludeAudio = audio });
        Assert.Equal(["x.ntsession"], Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName));

        // Into the same library: the id is taken, so the copy gets another one.
        var copy = library.Store.Load(await library.Store.ImportAsync(path));
        Assert.NotEqual(manifest.Id, copy.Manifest.Id);
        Assert.Equal(2, library.Store.List().Count);
        AssertSame(original, copy, audio);

        // Into another library: it keeps its id.
        using var other = new TempLibrary();
        Assert.Equal(manifest.Id, await other.Store.ImportAsync(path));
        AssertSame(original, other.Store.Load(manifest.Id), audio);

        static void AssertSame(SessionData original, SessionData copy, bool audio)
        {
            Same.Assert(original.Manifest with { Id = copy.Manifest.Id, HasAudio = audio, SizeBytes = copy.Manifest.SizeBytes }, copy.Manifest);
            Assert.Equal(DataOrigin.Simulated, copy.Manifest.Origin);
            Same.Assert(original.Features, copy.Features);
            Same.Assert(original.Spectrogram, copy.Spectrogram);
            Same.Assert(original.Envelope, copy.Envelope);
            Same.Assert(original.Telemetry, copy.Telemetry);
            Same.Assert(original.Events, copy.Events);
            Same.Assert(original.Segments, copy.Segments);
            Same.Assert(original.Map, copy.Map);
            Same.Assert(original.Analysis, copy.Analysis);
            if (audio) Assert.Equal(File.ReadAllBytes(original.AudioPath!), File.ReadAllBytes(copy.AudioPath!));
            else Assert.Null(copy.AudioPath);
        }
    }

    [Fact]
    public async Task Export_refuses_running_and_unknown_sessions_and_leaves_no_file_behind()
    {
        using var library = new TempLibrary();
        await using var recorder = library.Store.BeginSession(Sample.Manifest(), Sample.Config, [], new RecordingOptions());
        var path = Path.Combine(library.Base, "x.ntsession");
        Assert.Equal(StorageErrorCode.SessionBusy, (await Assert.ThrowsAsync<SessionStorageException>(() => library.Store.ExportAsync(recorder.SessionId, path, new SessionExportOptions()))).Code);
        Assert.Equal(StorageErrorCode.SessionNotFound, (await Assert.ThrowsAsync<SessionStorageException>(() => library.Store.ExportAsync(Guid.NewGuid(), path, new SessionExportOptions()))).Code);

        // A failed export keeps the file that was there before.
        var id = (await Sample.RecordAsync(library.Store, 5)).Id;
        File.WriteAllText(path, "old");
        File.Delete(library.FileOf(id, "telemetry.bin"));
        Assert.Equal(StorageErrorCode.SessionDamaged, (await Assert.ThrowsAsync<SessionStorageException>(() => library.Store.ExportAsync(id, path, new SessionExportOptions()))).Code);
        Assert.Equal("old", File.ReadAllText(path));
        var cancelled = new CancellationToken(true);
        id = (await Sample.RecordAsync(library.Store, 5)).Id;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => library.Store.ExportAsync(id, path, new SessionExportOptions(), cancelled));
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(library.Base));
    }

    [Fact]
    public void The_untouched_archive_is_accepted() => Assert.Equal(60, Accept(Zip(fixture.Entries)).Features!.Count);

    // ------------------------------------------------------------------ container

    [Fact]
    public void Files_that_are_not_archives()
    {
        AssertRejected([], StorageErrorCode.ArchiveNotValid);
        AssertRejected("hello"u8.ToArray(), StorageErrorCode.ArchiveNotValid);
        AssertRejected(new byte[100_000], StorageErrorCode.ArchiveNotValid);
        for (var i = 1; i < 10; i++) AssertRejected(fixture.Bytes[..(fixture.Bytes.Length * i / 10)], StorageErrorCode.ArchiveNotValid);
        AssertRejected(Zip([]), StorageErrorCode.ArchiveMissingEntry);
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("..\\evil.txt")]
    [InlineData("a/../../evil.txt")]
    [InlineData("a\\..\\..\\evil.txt")]
    [InlineData("/evil.txt")]
    [InlineData("\\evil.txt")]
    [InlineData("\\\\server\\share\\evil.txt")]
    [InlineData("C:\\evil.txt")]
    [InlineData("C:evil.txt")]
    [InlineData("features.bin:stream")]
    [InlineData("features.bin\0.txt")]
    [InlineData("..")]
    public void Path_traversal(string name)
    {
        AssertRejected(ZipWith(name, "evil"u8.ToArray()), StorageErrorCode.ArchiveUnsafePath);
    }

    [Fact]
    public void Foreign_entries_are_ignored_and_never_extracted()
    {
        using var library = new TempLibrary();
        var path = Path.Combine(library.Base, "x.ntsession");
        File.WriteAllBytes(path, Zip(new Dictionary<string, byte[]>(fixture.Entries)
        {
            ["readme.txt"] = [1], ["run.exe"] = [1], ["sub/features.bin"] = [1], ["sub/"] = [], ["library.db"] = [1], ["manifest.json.tmp"] = [1], ["CON"] = [1],
        }));
        var id = Import(library, path);
        Assert.Equal(fixture.Entries.Keys.Order(), Directory.GetFileSystemEntries(library.Store.GetSessionDirectory(id)).Select(Path.GetFileName).Order()!);
    }

    [Fact]
    public void Missing_and_repeated_entries()
    {
        foreach (var required in new[] { "manifest.json", "features.bin", "spectrogram.bin", "envelope.bin", "telemetry.bin", "sensors.json" })
        {
            AssertRejected(Zip(fixture.Entries.Where(e => e.Key != required)), StorageErrorCode.ArchiveMissingEntry);
            AssertRejected(Zip(fixture.Entries.Append(new(required, fixture.Entries[required]))), StorageErrorCode.ArchiveDuplicateEntry);
            AssertRejected(Zip(fixture.Entries.Append(new(required.ToUpperInvariant(), fixture.Entries[required]))), StorageErrorCode.ArchiveDuplicateEntry);
        }
    }

    [Fact]
    public void Too_many_entries()
    {
        AssertRejected(Zip(fixture.Entries.Concat(Enumerable.Range(0, 60).Select(i => KeyValuePair.Create("f" + i, Array.Empty<byte>())))), StorageErrorCode.ArchiveTooManyEntries);
        AssertRejected(Zip(Enumerable.Range(0, 70_000).Select(i => KeyValuePair.Create("f" + i, Array.Empty<byte>()))), StorageErrorCode.ArchiveTooManyEntries);
    }

    [Fact]
    public void Size_limits_hold_before_anything_is_unpacked()
    {
        var limits = new SessionImportLimits { MaxJsonEntryBytes = 100_000, MaxStreamEntryBytes = 1 << 20, MaxAudioEntryBytes = 2 << 20, MaxTotalBytes = 3 << 20 };
        AssertRejected(ZipWith("features.bin", new byte[(1 << 20) + 1]), StorageErrorCode.ArchiveEntryTooLarge, limits);
        AssertRejected(ZipWith("events.json", new byte[100_001]), StorageErrorCode.ArchiveEntryTooLarge, limits);
        AssertRejected(ZipWith("audio.wav", new byte[(2 << 20) + 1]), StorageErrorCode.ArchiveEntryTooLarge, limits);
        AssertRejected(Zip(new Dictionary<string, byte[]>(fixture.Entries) { ["features.bin"] = new byte[1 << 20], ["spectrogram.bin"] = new byte[1 << 20], ["envelope.bin"] = new byte[1 << 20] }),
            StorageErrorCode.ArchiveTooLarge, limits);
        AssertRejected(ZipWith("manifest.json", new byte[(4 << 20) + 1]), StorageErrorCode.ArchiveEntryTooLarge);
    }

    [Fact]
    public void Entries_that_cannot_be_unpacked()
    {
        foreach (var name in new[] { "features.bin", "manifest.json", "sensors.json" })
        {
            var archive = Zip(fixture.Entries);
            PatchHeaders(archive, name, (span, central) => BinaryPrimitives.WriteUInt16LittleEndian(span[(central ? 8 : 6)..], 1)); // "encrypted"
            AssertRejected(archive);
            archive = Zip(fixture.Entries);
            PatchHeaders(archive, name, (span, central) => BinaryPrimitives.WriteUInt16LittleEndian(span[(central ? 10 : 8)..], 99)); // unknown method
            AssertRejected(archive);
            archive = Zip(fixture.Entries);
            PatchHeaders(archive, name, (span, central) => { if (central) BinaryPrimitives.WriteUInt32LittleEndian(span[42..], 0x7FFFFFF0); }); // data outside the file
            AssertRejected(archive);
        }
    }

    [Fact]
    public void Damage_in_transit_is_noticed()
    {
        // Stored (not deflated) entries: only the checksum of the zip container can tell that a byte has changed.
        var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in fixture.Entries)
            {
                using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                stream.Write(bytes);
            }
        var archive = memory.ToArray();
        Accept(archive);
        foreach (var name in new[] { "audio.wav", "features.bin", "manifest.json", "analysis.json" })
        {
            var content = fixture.Entries[name];
            var at = archive.AsSpan().IndexOf(content);
            Assert.True(at > 0);
            var position = at + content.Length / 2;
            archive[position] ^= 1;
            AssertRejected(archive);
            archive[position] ^= 1;
        }
        Accept(archive);
    }

    // ------------------------------------------------------------------ content

    [Fact]
    public void Versions()
    {
        AssertRejected(ZipWithJson("manifest.json", m => m["formatVersion"] = 2), StorageErrorCode.ArchiveUnsupportedVersion);
        AssertRejected(ZipWithJson("manifest.json", m => m["formatVersion"] = 0), StorageErrorCode.ArchiveInvalidManifest);
        AssertRejected(ZipWithJson("manifest.json", m => m["formatVersion"] = -5), StorageErrorCode.ArchiveInvalidManifest);
        AssertRejected(ZipWithJson("manifest.json", m => m["formatVersion"] = 1e30), StorageErrorCode.ArchiveInvalidManifest);
        AssertRejected(ZipWith("features.bin", Header(h => BinaryPrimitives.WriteUInt16LittleEndian(h[8..], 2))), StorageErrorCode.ArchiveUnsupportedVersion);
    }

    [Fact]
    public void Json_of_the_wrong_shape()
    {
        foreach (var name in new[] { "manifest.json", "sensors.json", "events.json", "segments.json", "map.json", "analysis.json" })
        foreach (var content in new[] { "", "[]", "7", "\"text\"", "{", "{}}", "\0\0\0\0", "[[[[", new string('[', 5000), "{\"id\":" + new string('{', 5000) })
            AssertRejected(ZipWith(name, Encoding.UTF8.GetBytes(content)));
        AssertRejected(ZipWith("sensors.json", "null"u8.ToArray()));
        AssertRejected(ZipWith("manifest.json", "null"u8.ToArray()));
    }

    /// <summary>Replaces every single value of every JSON file by values of other types.</summary>
    [Fact]
    public void Json_values_of_the_wrong_type_never_reach_the_library()
    {
        int accepted = 0, rejected = 0;
        var cases = fixture.Entries.Keys.Where(k => k.EndsWith(".json", StringComparison.Ordinal))
            .SelectMany(name => Pointers(JsonNode.Parse(fixture.Entries[name]), []).Select(pointer => (name, pointer))).ToList();
        Parallel.ForEach(cases, new ParallelOptions { MaxDegreeOfParallelism = 8 }, () => new TempLibrary(), (item, _, library) =>
        {
            var (name, pointer) = item;
            var path = Path.Combine(library.Base, "x.ntsession");
            foreach (var replacement in new[] { "null", "-1", "99", "1e300", "\"x\"", "\"99\"", "\"NaN\"", "[null]", "{}", "true" })
            {
                var copy = JsonNode.Parse(fixture.Entries[name])!;
                var parent = pointer[..^1].Aggregate(copy, (node, key) => key is int i ? node[i]! : node[(string)key]!);
                if (pointer[^1] is int index) parent[index] = JsonNode.Parse(replacement);
                else parent[(string)pointer[^1]] = JsonNode.Parse(replacement);
                File.WriteAllBytes(path, ZipSmall(name, Encoding.UTF8.GetBytes(copy.ToJsonString())));
                Guid id;
                try
                {
                    id = Import(library, path);
                }
                catch (SessionStorageException)
                {
                    Interlocked.Increment(ref rejected);
                    continue;
                }
                Interlocked.Increment(ref accepted);
                try
                {
                    AssertUsable(library.Store.Load(id));
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    Assert.Fail($"{name}: {string.Join('/', pointer)} = {replacement}: {e.Message}");
                }
                library.Store.Delete(id);
            }
            return library;
        }, library => library.Dispose());
        Assert.True(accepted > 100 && rejected > 500, $"accepted {accepted}, rejected {rejected}");
    }
    private byte[] ZipSmall(string name, byte[] content) =>
        Zip(new Dictionary<string, byte[]>(fixture.Entries.Where(e => e.Key != "audio.wav")) { [name] = content });

    private static IEnumerable<object[]> Pointers(JsonNode? node, object[] path)
    {
        if (path.Length > 0) yield return path;
        if (node is JsonObject o)
            foreach (var (key, value) in o)
            foreach (var p in Pointers(value, [.. path, key])) yield return p;
        if (node is JsonArray a)
            for (var i = 0; i < Math.Min(a.Count, 2); i++)
                foreach (var p in Pointers(a[i], [.. path, i])) yield return p;
    }

    /// <summary>What the app does with a session: walk over all of it without meeting null, undefined or absurd values.</summary>
    private static void AssertUsable(SessionData data)
    {
        WalkNonNull(data.Manifest, "manifest");
        WalkNonNull(data.Telemetry.Sensors, "sensors");
        WalkNonNull(data.Events, "events");
        WalkNonNull(data.Segments, "segments");
        if (data.Map is not null) WalkNonNull(data.Map, "map");
        if (data.Analysis is not null) WalkNonNull(data.Analysis, "analysis");
        Assert.InRange(data.Manifest.DurationSeconds, 0, 3600);
        Assert.Equal(data.Events.Count, data.Manifest.EventCount);
        Assert.Equal(data.Telemetry.Sensors.Count, data.Manifest.SensorCount);
        Assert.Equal(data.Analysis?.Findings.Count ?? 0, data.Manifest.FindingCount);
        Assert.All(data.Events, e => Assert.True(double.IsFinite(e.Time)));
        Assert.All(data.Segments, s => Assert.True(double.IsFinite(s.Start) && double.IsFinite(s.End)));
    }

    private static readonly ThreadLocal<System.Reflection.NullabilityInfoContext> Nullability = new(() => new()); // not thread-safe, and the cases run in parallel

    private static void WalkNonNull(object value, string path)
    {
        var type = value.GetType();
        if (type.IsEnum)
        {
            Assert.True(Enum.IsDefined(type, value), $"{path} = {value}");
            return;
        }
        if (type.IsPrimitive || value is string or Guid or DateTimeOffset) return;
        if (value is System.Collections.IEnumerable list)
        {
            foreach (var item in list)
            {
                Assert.True(item is not null, path + " contains null");
                WalkNonNull(item, path + "[]");
            }
            return;
        }
        foreach (var property in type.GetProperties().Where(p => p.GetIndexParameters().Length == 0))
        {
            var member = property.GetValue(value);
            if (member is not null) WalkNonNull(member, path + "." + property.Name);
            else Assert.True(Nullability.Value!.Create(property).ReadState == System.Reflection.NullabilityState.Nullable, $"{path}.{property.Name} is null");
        }
    }

    // ------------------------------------------------------------------ stream headers

    /// <summary>The header of the valid features.bin after a change, with a correct checksum, followed by its records.</summary>
    private byte[] Header(SpanAction change, string name = "features.bin")
    {
        var bytes = fixture.Entries[name].ToArray();
        change(bytes);
        var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(fixture.Entries[name].AsSpan(12));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(size - 4), Crc32C.Compute(bytes.AsSpan(0, size - 4)));
        return bytes;
    }

    private delegate void SpanAction(Span<byte> header);

    [Fact]
    public void Huge_counts_in_stream_headers()
    {
        const int layout = RecordStream.CommonHeaderSize;
        int[] absurd = [int.MaxValue, int.MinValue, -1, 1 << 30];
        foreach (var value in absurd)
        {
            foreach (var offset in new[] { 12, 16, layout, layout + 4, layout + 8, layout + 16, layout + 20, layout + 24, layout + 44 })
                AssertRejected(ZipWith("features.bin", Header(h => BinaryPrimitives.WriteInt32LittleEndian(h[offset..], value))));
            AssertRejected(ZipWith("spectrogram.bin", Header(h => BinaryPrimitives.WriteInt32LittleEndian(h[layout..], value), "spectrogram.bin")));
            AssertRejected(ZipWith("envelope.bin", Header(h => BinaryPrimitives.WriteInt32LittleEndian(h[(layout + 8)..], value), "envelope.bin")));
            AssertRejected(ZipWith("telemetry.bin", Header(h => BinaryPrimitives.WriteInt32LittleEndian(h[layout..], value), "telemetry.bin")));
        }
        // A header that is consistent in itself but does not match sensors.json.
        AssertRejected(ZipWith("telemetry.bin", TelemetryFormat.BuildHeader(50_000)));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-20)]
    [InlineData(1e300)]
    public void Frequencies_that_would_break_the_axes(double value)
    {
        const int layout = RecordStream.CommonHeaderSize;
        AssertRejected(ZipWith("features.bin", Header(h => BinaryPrimitives.WriteDoubleLittleEndian(h[(layout + 28)..], value)))); // lowest row
        AssertRejected(ZipWith("features.bin", Header(h => BinaryPrimitives.WriteDoubleLittleEndian(h[(layout + 48 + 16)..], value)))); // band centre
        AssertRejected(ZipWith("spectrogram.bin", Header(h => BinaryPrimitives.WriteDoubleLittleEndian(h[(layout + 4)..], value), "spectrogram.bin")));
        AssertRejected(ZipWith("spectrogram.bin", Header(h => BinaryPrimitives.WriteDoubleLittleEndian(h[(layout + 12)..], value), "spectrogram.bin")));
        AssertRejected(ZipWith("envelope.bin", Header(h => BinaryPrimitives.WriteDoubleLittleEndian(h[layout..], value), "envelope.bin")));
    }

    [Theory]
    [InlineData(1e300)]
    [InlineData(double.NaN)]
    [InlineData(-5e9)]
    public void Times_that_no_recording_can_have(double time)
    {
        foreach (var name in new[] { "features.bin", "spectrogram.bin", "envelope.bin", "telemetry.bin" })
        {
            var bytes = fixture.Entries[name].ToArray();
            var header = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16));
            var record = bytes.AsSpan(header + size, size);
            BinaryPrimitives.WriteDoubleLittleEndian(record, time);
            RecordStream.Seal(record);
            AssertRejected(ZipWith(name, bytes), StorageErrorCode.ArchiveCorruptEntry);
        }
    }

    [Fact]
    public void A_damaged_tail_is_accepted_but_not_a_file_full_of_nothing()
    {
        var size = FeatureFormat.RecordSize(Sample.Config.Bands.Count, Sample.Config.MaxTones);
        Assert.Equal(60, Accept(ZipWith("features.bin", [.. fixture.Entries["features.bin"], .. new byte[20 * size + 7]])).Features!.Count);
        AssertRejected(ZipWith("features.bin", [.. fixture.Entries["features.bin"], .. new byte[5000 * size]]), StorageErrorCode.ArchiveCorruptEntry);
    }

    /// <summary>Random damage anywhere in the file: refused, or a session that loads.</summary>
    [Fact]
    public void Random_damage()
    {
        using var library = new TempLibrary();
        var path = Path.Combine(library.Base, "x.ntsession");
        var original = Zip(fixture.Entries.Where(e => e.Key != "audio.wav"));
        var random = new Random(99);
        var accepted = 0;
        for (var round = 0; round < 600; round++)
        {
            var bytes = original.ToArray();
            for (var k = 0; k <= round % 4; k++)
            {
                // Half of the hits go to the directory at the end, where the names, offsets and sizes are.
                var position = round % 2 == 0 ? random.Next(bytes.Length) : bytes.Length - 1 - random.Next(900);
                bytes[position] = (byte)random.Next(256);
            }
            File.WriteAllBytes(path, bytes);
            try
            {
                AssertUsable(library.Store.Load(Import(library, path)));
                accepted++;
            }
            catch (SessionStorageException)
            {
            }
        }
        Assert.Equal(accepted, library.Store.List().Count);
        Assert.Equal(accepted, Directory.GetDirectories(library.Root).Length);
    }

    [Fact]
    public void An_unfinished_session_in_an_archive_is_closed()
    {
        var data = Accept(ZipWithJson("manifest.json", m => { m["state"] = "Recording"; m["durationSeconds"] = 0; m["eventCount"] = 0; }));
        Assert.Equal(SessionState.Recovered, data.Manifest.State);
        Assert.Equal(3, data.Manifest.EventCount);
        Assert.Equal(Sample.FrameTime(59), data.Manifest.DurationSeconds, 9);
    }

    // ------------------------------------------------------------------ zip surgery

    internal static void PatchSizes(byte[] archive, string name, uint size) => PatchHeaders(archive, name, (span, central) =>
        BinaryPrimitives.WriteUInt32LittleEndian(span[(central ? 24 : 22)..], size));

    private delegate void HeaderPatch(Span<byte> header, bool central);

    /// <summary>Calls back with the local header and the central directory record of an entry.</summary>
    private static void PatchHeaders(byte[] archive, string name, HeaderPatch patch)
    {
        var wanted = Encoding.UTF8.GetBytes(name);
        var found = 0;
        for (var i = 0; i + 46 < archive.Length; i++)
        {
            if (archive[i] != 'P' || archive[i + 1] != 'K') continue;
            var signature = BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(i));
            var central = signature == 0x02014b50;
            if (!central && signature != 0x04034b50) continue;
            var length = BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(i + (central ? 28 : 26)));
            if (!archive.AsSpan(i + (central ? 46 : 30), Math.Min(length, archive.Length - i - 46)).SequenceEqual(wanted)) continue;
            patch(archive.AsSpan(i), central);
            found++;
        }
        Assert.Equal(2, found);
    }
}

/// <summary>Tests that measure time or memory of the whole process run after all others, one at a time.</summary>
[CollectionDefinition(nameof(Alone), DisableParallelization = true)]
public sealed class Alone;

[Collection(nameof(Alone))]
public sealed class ArchiveMemoryTests(ArchiveFixture fixture) : IClassFixture<ArchiveFixture>
{
    private readonly ArchiveTests _archives = new(fixture);
    /// <summary>The bomb declares a harmless size in both headers and unpacks to 200 MB.</summary>
    [Fact]
    public void A_bomb_that_lies_about_its_size_is_stopped()
    {
        foreach (var name in new[] { "features.bin", "manifest.json" })
        {
            var archive = _archives.ZipWith(name, new byte[200 << 20]);
            ArchiveTests.PatchSizes(archive, name, 1000);
            var before = GC.GetTotalAllocatedBytes();
            ArchiveTests.AssertRejected(archive);
            Assert.InRange(GC.GetTotalAllocatedBytes() - before, 0, 60 << 20);
        }
    }

    [Fact]
    public void Envelope_gaps_cannot_exhaust_memory()
    {
        using var file = new MemoryStream();
        file.Write(EnvelopeFormat.BuildHeader(1e6));
        for (var i = 0; i < 4; i++)
        {
            var record = new byte[EnvelopeFormat.RecordSize(EnvelopeFormat.ValuesPerRecord)];
            EnvelopeFormat.Encode(record, i * 30, [1], [1]);
            RecordStream.Seal(record);
            file.Write(record);
        }
        var before = GC.GetTotalAllocatedBytes();
        try
        {
            var data = ArchiveTests.Accept(_archives.ZipWith("envelope.bin", file.ToArray()));
            Assert.InRange(data.Envelope!.Count, 1, EnvelopeFormat.MaxGapFillValues + 10);
        }
        catch (SessionStorageException)
        {
            // refusing the rate is fine as well
        }
        Assert.InRange(GC.GetTotalAllocatedBytes() - before, 0, 700L << 20);
    }
}
