using Microsoft.Extensions.Logging;

namespace NoiseTrace.Verification.Engine;

/// <summary>
/// The folder for the temporary files of one run. A marker file inside says that NoiseTrace made it: only folders with that marker are ever
/// deleted. The marker stays open while the run lasts, so that a second NoiseTrace does not take a running one for a crashed one.
/// </summary>
internal sealed class TemporaryFolder : IDisposable
{
    public const string Prefix = "run-";
    public const string Marker = "noisetrace-validation.marker";

    private readonly string _parent;
    private readonly bool _madeParent;
    private readonly FileStream _marker;
    private bool _disposed;

    private TemporaryFolder(string parent, bool madeParent, string path, FileStream marker)
    {
        _parent = parent;
        _madeParent = madeParent;
        FullPath = path;
        _marker = marker;
    }

    public string FullPath { get; }

    /// <summary>Makes a folder of its own below <paramref name="parent"/>, whatever else is in there.</summary>
    public static TemporaryFolder Create(string parent, Guid run)
    {
        parent = Path.GetFullPath(parent);
        var madeParent = !Directory.Exists(parent);
        var path = Path.Combine(parent, Prefix + run.ToString("N"));
        Directory.CreateDirectory(path);
        try
        {
            var marker = new FileStream(Path.Combine(path, Marker), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
            marker.Write(run.ToByteArray());
            marker.Flush();
            return new TemporaryFolder(parent, madeParent, path, marker);
        }
        catch
        {
            Directory.Delete(path, true); // made two lines above
            throw;
        }
    }

    /// <summary>Deletes the folder. What another program still holds is left to the next start.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _marker.Dispose();
        TryRemove(FullPath);
        if (_madeParent && Directory.Exists(_parent) && !Directory.EnumerateFileSystemEntries(_parent).Any())
        {
            try { Directory.Delete(_parent); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Removes what a crashed run has left below <paramref name="root"/>: its files, and the recordings it had put into the library.</summary>
    /// <param name="root">Where the runs had their folders.</param>
    /// <param name="deleteSession">Deletes a recording from the library, or null when there is no library at hand; such folders are kept then.</param>
    /// <param name="log">Optional.</param>
    public static int RemoveLeftovers(string root, Action<Guid>? deleteSession, ILogger log)
    {
        if (!Directory.Exists(root)) return 0;
        var removed = 0;
        foreach (var path in Directory.EnumerateDirectories(root, Prefix + "*").ToList())
        {
            var marker = Path.Combine(path, Marker);
            if (!File.Exists(marker)) continue; // not made here
            try
            {
                // Fails while another NoiseTrace is running with it.
                using (new FileStream(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var session in SessionLedger.Read(path))
            {
                if (deleteSession is null) break;
                try
                {
                    deleteSession(session);
                    SessionLedger.Forget(path, session);
                }
                catch (Exception e)
                {
                    log.LogWarning("A temporary recording of an interrupted validation could not be deleted: {Error}", ErrorText.Of(e));
                }
            }
            if (TryRemove(path)) removed++;
        }
        return removed;
    }

    /// <summary>Deletes the files, and the folder too unless recordings in the library still have to be deleted: then the list of them stays.</summary>
    private static bool TryRemove(string path)
    {
        if (!Directory.Exists(path)) return true;
        var keep = SessionLedger.Read(path).Count > 0;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!keep)
                {
                    Directory.Delete(path, true);
                    return true;
                }
                foreach (var file in Directory.EnumerateFiles(path))
                    if (Path.GetFileName(file) is not (Marker or SessionLedger.FileName)) File.Delete(file);
                foreach (var folder in Directory.EnumerateDirectories(path)) Directory.Delete(folder, true);
                return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A virus scanner often holds a new file for a moment.
                if (attempt >= 5) return false;
                Thread.Sleep(20 << attempt);
            }
        }
    }
}

/// <summary>
/// The recordings a run has put into the library of the user for a moment. Each is written down before it is made, so that a crash cannot
/// leave a recording behind that nobody knows of.
/// </summary>
internal static class SessionLedger
{
    public const string FileName = "sessions.txt";

    public static void Remember(string folder, Guid session)
    {
        using var stream = new FileStream(Path.Combine(folder, FileName), FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream);
        writer.WriteLine(session.ToString("D"));
    }

    public static void Forget(string folder, Guid session)
    {
        var path = Path.Combine(folder, FileName);
        var rest = Read(folder).Where(s => s != session).ToList();
        if (rest.Count == 0) File.Delete(path);
        else File.WriteAllLines(path, rest.Select(s => s.ToString("D")));
    }

    public static IReadOnlyList<Guid> Read(string folder)
    {
        try
        {
            var path = Path.Combine(folder, FileName);
            return File.Exists(path) ? [.. File.ReadAllLines(path).Select(l => Guid.TryParse(l, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty)] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
