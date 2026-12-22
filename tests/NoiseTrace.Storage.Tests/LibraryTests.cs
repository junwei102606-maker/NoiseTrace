using Microsoft.Data.Sqlite;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Storage.Tests;

public sealed class LibraryTests
{
    private static async Task<List<Guid>> FillAsync(SessionStore store, int count)
    {
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++)
            ids.Add((await Sample.RecordAsync(store, 3, manifest: Sample.Manifest("s" + i) with { CreatedUtc = new DateTimeOffset(2026, 1, 1 + i, 0, 0, 0, TimeSpan.Zero) })).Id);
        ids.Reverse(); // the list is newest first
        return ids;
    }

    [Fact]
    public async Task The_list_survives_any_loss_of_the_index()
    {
        using var library = new TempLibrary();
        var ids = await FillAsync(library.Store, 5);
        var expected = library.Store.List();
        Assert.Equal(ids, expected.Select(s => s.Id));
        var index = Path.Combine(library.Root, "library.db");

        void Check(string what)
        {
            using var store = new SessionStore(library.Root);
            Same.Assert(expected, store.List());
            Assert.True(File.Exists(index), what);
        }
        library.Store.Dispose();
        Check("untouched");
        File.Delete(index);
        Check("missing");
        File.WriteAllText(index, "this is not a database, but it is long enough to look like a file with content");
        Check("text");
        File.WriteAllBytes(index, new byte[8192]);
        Check("zeros");
        File.WriteAllBytes(index, []);
        Check("empty");
        var random = new Random(1);
        var good = File.ReadAllBytes(index);
        for (var round = 0; round < 40; round++)
        {
            var bytes = good[..random.Next(1, good.Length + 1)].ToArray();
            for (var k = 0; k < 30; k++) bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            File.WriteAllBytes(index, bytes);
            Check("damaged");
        }
        using (var connection = new SqliteConnection($"Data Source={index};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE sessions SET manifest_json = '{ broken';";
            command.ExecuteNonQuery();
        }
        Check("broken rows");
        using (var connection = new SqliteConnection($"Data Source={index};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99;";
            command.ExecuteNonQuery();
        }
        Check("another version");
    }

    [Fact]
    public async Task An_index_that_cannot_be_used_at_all_only_costs_speed()
    {
        using var library = new TempLibrary();
        var ids = await FillAsync(library.Store, 2);
        library.Store.Dispose();
        var index = Path.Combine(library.Root, "library.db");
        File.Delete(index);
        Directory.CreateDirectory(index); // cannot be opened, cannot be deleted as a file
        using (var store = new SessionStore(library.Root))
        {
            Assert.Equal(ids, store.List().Select(s => s.Id));
            store.UpdateDetails(ids[0], "renamed", "");
            Assert.Equal("renamed", store.List()[0].Name);
            store.Delete(ids[1]);
            Assert.Single(store.List());
        }
        Directory.Delete(index);
    }

    [Fact]
    public async Task Folders_that_were_changed_behind_its_back()
    {
        using var library = new TempLibrary();
        var ids = await FillAsync(library.Store, 3);
        library.Store.Dispose();
        Directory.Delete(Path.Combine(library.Root, ids[0].ToString("D")), true);
        var copy = Guid.NewGuid();
        Directory.CreateDirectory(Path.Combine(library.Root, copy.ToString("D")));
        foreach (var file in Directory.GetFiles(Path.Combine(library.Root, ids[1].ToString("D"))))
            File.Copy(file, Path.Combine(library.Root, copy.ToString("D"), Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(library.Root, ids[2].ToString("D"), "manifest.json"), """{ "id": "00000000-0000-0000-0000-000000000000", "name": null, "tags": [null, "x"], "audio": null, "durationSeconds": 1e300 }""");
        Directory.CreateDirectory(Path.Combine(library.Root, "holiday pictures"));

        using var store = new SessionStore(library.Root);
        Assert.Equal(new[] { ids[1], copy, ids[2] }.Order(), store.List().Select(s => s.Id).Order()); // the folder name decides the id
        var edited = store.GetManifest(ids[2])!;
        Assert.Equal(("", 0.0, ""), (edited.Name, edited.DurationSeconds, edited.Audio.DeviceName));
        Assert.Equal(["x"], edited.Tags);
        Assert.Equal(3, store.Load(copy).Features!.Count);

        // While the store is open, "rescan library" picks changes up.
        Directory.Delete(Path.Combine(library.Root, copy.ToString("D")), true);
        Assert.Equal(3, store.List().Count);
        store.RebuildIndex();
        Assert.Equal(2, store.List().Count);
        Assert.Null(store.GetManifest(copy));
    }

    [Fact]
    public async Task Every_change_is_announced_once_and_a_failing_listener_does_no_harm()
    {
        using var library = new TempLibrary();
        var store = library.Store;
        var changes = 0;
        store.LibraryChanged += () => { changes++; store.List(); };
        store.LibraryChanged += () => throw new InvalidOperationException("listener");
        var recorder = store.BeginSession(Sample.Manifest(), Sample.Config, [], new RecordingOptions());
        Assert.Equal(1, changes);
        await recorder.CompleteAsync();
        Assert.Equal(2, changes);
        store.UpdateDetails(recorder.SessionId, "n", "m", ["t"]);
        Assert.Equal(3, changes);
        store.SaveEvents(recorder.SessionId, []);
        Assert.Equal(4, changes);
        store.SaveAnalysis(recorder.SessionId, new Core.Analysis.AnalysisReport());
        Assert.Equal(5, changes);
        var path = Path.Combine(library.Base, "x.ntsession");
        await store.ExportAsync(recorder.SessionId, path, new SessionExportOptions());
        Assert.Equal(5, changes);
        await store.ImportAsync(path);
        Assert.Equal(6, changes);
        store.Delete(recorder.SessionId);
        Assert.Equal(7, changes);
        store.Delete(Guid.NewGuid()); // unknown
        Assert.Equal(7, changes);
        Assert.Equal(["t"], store.List().Single().Tags);
    }

    [Fact]
    public async Task Deleting_is_all_or_nothing()
    {
        using var library = new TempLibrary();
        var id = (await Sample.RecordAsync(library.Store, 10, audio: true)).Id;
        using (new WavReader(library.Store.Load(id).AudioPath!)) // being played
        {
            Assert.Equal(StorageErrorCode.SessionInUse, Assert.Throws<SessionStorageException>(() => library.Store.Delete(id)).Code);
            Assert.Single(library.Store.List());
            Assert.Equal(10, library.Store.Load(id).Features!.Count); // nothing is missing
        }
        library.Store.Delete(id);
        Assert.Empty(library.Store.List());
        Assert.Empty(Directory.GetDirectories(library.Root));

        await using var recorder = library.Store.BeginSession(Sample.Manifest(), Sample.Config, [], new RecordingOptions());
        Assert.Equal(StorageErrorCode.SessionBusy, Assert.Throws<SessionStorageException>(() => library.Store.Delete(recorder.SessionId)).Code);
    }

    [Fact]
    public async Task Leftovers_are_removed_but_never_data()
    {
        using var library = new TempLibrary();
        var id = (await Sample.RecordAsync(library.Store, 10, audio: true)).Id;
        var empty = await library.Store.BeginSession(Sample.Manifest(), Sample.Config, [], new RecordingOptions { SaveAudio = true }).CompleteAsync();
        string Folder(string name) => Path.Combine(library.Root, name);
        var old = DateTime.UtcNow.AddDays(-3);

        // Two sessions without a manifest: one never got a record, the other one holds data.
        File.Delete(library.FileOf(id, "manifest.json"));
        File.Delete(library.FileOf(empty.Id, "manifest.json"));
        foreach (var name in new[] { ".deleted-1", ".import-old", ".import-new" })
        {
            Directory.CreateDirectory(Folder(name));
            File.WriteAllText(Path.Combine(Folder(name), "features.bin"), "x");
        }
        library.Reopen();
        Assert.Equal([".import-new", ".import-old", empty.Id.ToString("D"), id.ToString("D")], Directory.GetDirectories(library.Root).Select(Path.GetFileName).OrderBy(n => n!.StartsWith('.') ? 0 : n == empty.Id.ToString("D") ? 1 : 2).ThenBy(n => n));
        foreach (var name in new[] { ".import-old", id.ToString("D"), empty.Id.ToString("D") }) Directory.SetLastWriteTimeUtc(Folder(name), old);
        library.Reopen();
        Assert.Equal(new[] { ".import-new", id.ToString("D") }.Order(), Directory.GetDirectories(library.Root).Select(Path.GetFileName).Order());
        Assert.Empty(library.Store.List());
    }

    [Fact]
    public async Task Editing_markers_replaces_the_users_own_only()
    {
        using var library = new TempLibrary();
        var id = (await Sample.RecordAsync(library.Store, 60)).Id; // two user markers, one automatic one
        var automatic = library.Store.Load(id).Events.Single(e => e.Origin == EventOrigin.Automatic);
        var mine = new TimelineEvent { Time = 3, Kind = EventKind.NoiseStarted };
        library.Store.SaveEvents(id, [mine, new TimelineEvent { Time = 0.1, Kind = EventKind.DataGap, Origin = EventOrigin.Automatic }]);
        var data = library.Reopen().Load(id);
        Same.Assert(new[] { automatic, mine }, data.Events);
        Assert.Equal(2, data.Manifest.EventCount);
        Assert.Throws<ArgumentException>(() => library.Store.SaveEvents(id, [mine with { Time = double.NaN }]));

        await using var recorder = library.Store.BeginSession(Sample.Manifest(), Sample.Config, [], new RecordingOptions());
        Assert.Equal(StorageErrorCode.SessionBusy, Assert.Throws<SessionStorageException>(() => library.Store.SaveEvents(recorder.SessionId, [])).Code);
    }

    [Fact]
    public async Task Details_keep_tags_unless_new_ones_are_given()
    {
        using var library = new TempLibrary();
        var id = (await Sample.RecordAsync(library.Store, 3)).Id;
        library.Store.UpdateDetails(id, "新名称", "line 1\nline 2");
        var manifest = library.Reopen().GetManifest(id)!;
        Assert.Equal(("新名称", "line 1\nline 2"), (manifest.Name, manifest.Notes));
        Assert.Equal(["a", "b"], manifest.Tags);
        library.Store.UpdateDetails(id, "x", "", []);
        Assert.Empty(library.Store.GetManifest(id)!.Tags);
        Assert.Throws<SessionStorageException>(() => library.Store.UpdateDetails(Guid.NewGuid(), "x", ""));
        Assert.True(library.Store.GetTotalSizeBytes() > 1000);
    }

    [Fact]
    public void A_disposed_store_says_so()
    {
        using var library = new TempLibrary();
        library.Store.Dispose();
        library.Store.Dispose();
        Assert.Throws<ObjectDisposedException>(() => library.Store.List());
    }

    [Fact]
    public void Failures_are_ordinary_io_errors_with_text_in_both_languages()
    {
        using var library = new TempLibrary();
        var error = Assert.Throws<SessionStorageException>(() => library.Store.Load(Guid.Empty));
        Assert.IsAssignableFrom<IOException>(error); // handled wherever file errors are
        var chinese = new Core.Localization.JsonLocalizer("zh-CN").RegisterAssembly(typeof(SessionStore).Assembly);
        Assert.StartsWith("会话库中没有会话", chinese.Resolve(error.Text));
        Assert.StartsWith("Session 0000", error.Message);
    }

    [Fact]
    public void Checksums_match_their_published_check_values()
    {
        Assert.Equal(0xE3069283u, Crc32C.Compute("123456789"u8));
        Assert.Equal(0xCBF43926u, Crc32.Append(0, "123456789"u8));
        Assert.Equal(0xCBF43926u, Crc32.Append(Crc32.Append(0, "1234"u8), "56789"u8));
    }
}
