using System.Text;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Storage.Tests;

/// <summary>What stays on the disk after the user has deleted something.</summary>
public sealed class PrivacyTests
{
    [Fact]
    public async Task Nothing_of_a_deleted_or_renamed_session_stays_in_the_library()
    {
        using var library = new TempLibrary();
        var kept = await Sample.RecordAsync(library.Store, 3);
        var ids = new List<Guid>();
        for (var i = 0; i < 40; i++)
        {
            var manifest = Sample.Manifest($"PrivateName{i}") with { Notes = "PrivateNote " + new string('x', 300) };
            ids.Add((await Sample.RecordAsync(library.Store, 3, audio: i == 0, manifest: manifest)).Id);
        }
        library.Store.UpdateDetails(kept.Id, "PrivateOldName", "PrivateOldNote");
        library.Store.UpdateDetails(kept.Id, "Public", "");
        foreach (var id in ids) library.Store.Delete(id);

        // While the app is still running, and after it was closed.
        AssertNoTrace(library.Root);
        library.Reopen();
        AssertNoTrace(library.Root);
        Assert.Equal("Public", Assert.Single(library.Store.List()).Name);
    }

    private static void AssertNoTrace(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            Assert.False(Encoding.Latin1.GetString(bytes).Contains("Private", StringComparison.Ordinal), Path.GetFileName(file));
        }
    }
}
