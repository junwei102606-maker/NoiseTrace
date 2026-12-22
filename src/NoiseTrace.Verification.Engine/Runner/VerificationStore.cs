using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Verification.Engine;

/// <summary>
/// Keeps the runs of the validation centre, one JSON file each. Files that cannot be read are left alone and only counted. A run without a
/// length (<see cref="VerificationRun.Seconds"/> = 0) that was neither cancelled nor marked as interrupted has not been finished: the runner
/// saves like that after every check. <see cref="RecoverInterrupted"/> turns such runs of an earlier start into interrupted ones.
/// <para>Thread-safe. <see cref="Changed"/> is raised without a lock.</para>
/// </summary>
public sealed class VerificationStore : IVerificationStore
{
    private readonly string _folder;
    private readonly ISessionStore? _sessions;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private Dictionary<Guid, (VerificationRun Run, string Path)>? _runs;

    /// <param name="folder">Where the files are kept.</param>
    /// <param name="temporaryRoot">Folder for the temporary files of the runs; null = "Temp" below <paramref name="folder"/>. The host has to use the same one.</param>
    /// <param name="sessions">The library: recordings a crashed run has left there are deleted. Without it they stay until a start that has it.</param>
    /// <param name="log">Optional.</param>
    public VerificationStore(string folder, string? temporaryRoot = null, ISessionStore? sessions = null, ILogger<VerificationStore>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = Path.GetFullPath(folder);
        TemporaryRoot = Path.GetFullPath(temporaryRoot ?? Path.Combine(_folder, "Temp"));
        _sessions = sessions;
        _log = log ?? NullLogger<VerificationStore>.Instance;
        Directory.CreateDirectory(_folder);
    }

    /// <summary>For <see cref="IVerificationHost.TemporaryDirectory"/>: each run makes a folder of its own in it and removes it again.</summary>
    public string TemporaryRoot { get; }

    public event Action? Changed;

    public int Damaged { get; private set; }

    public IReadOnlyList<VerificationRun> List()
    {
        lock (_gate) return [.. Load().Values.Select(r => r.Run).OrderByDescending(r => r.StartedUtc)];
    }

    public VerificationRun? Get(Guid id)
    {
        lock (_gate) return Load().TryGetValue(id, out var entry) ? entry.Run : null;
    }

    /// <exception cref="IOException">The file could not be written; the previous one is untouched.</exception>
    /// <exception cref="InvalidOperationException">The run was written by a newer version: saving it would drop what this one does not know.</exception>
    public void Save(VerificationRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Format > VerificationRun.CurrentFormat) throw new InvalidOperationException("A run of a newer version cannot be changed.");
        lock (_gate)
        {
            var runs = Load();
            var path = runs.TryGetValue(run.Id, out var known) ? known.Path : Path.Combine(_folder, run.Id.ToString("N") + ".json");
            Write(path, run);
            runs[run.Id] = (run, path);
        }
        Changed?.Invoke();
    }

    public void Delete(Guid id)
    {
        lock (_gate)
        {
            if (!Load().TryGetValue(id, out var entry)) return;
            File.Delete(entry.Path);
            _runs!.Remove(id);
        }
        Changed?.Invoke();
    }

    public IReadOnlyList<VerificationRun> RecoverInterrupted()
    {
        var recovered = new List<VerificationRun>();
        lock (_gate)
        {
            foreach (var (run, path) in Load().Values.ToList())
            {
                if (run.Seconds > 0 || run.Cancelled || run.Interrupted || run.Format > VerificationRun.CurrentFormat) continue;
                var closed = run with
                {
                    Interrupted = true,
                    Seconds = Math.Max(0.001, Math.Max(run.Checks.Sum(c => c.Seconds), run.Performance.Count > 0 ? run.Performance[^1].Time : 0)),
                    Checks = [.. run.Checks.Select(c => c.Summary.Key == VerificationRunner.NotReachedKey ? c with { Summary = new LocalizedText("verify.run.interrupted") } : c)],
                };
                try
                {
                    Write(path, closed);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _log.LogWarning("An interrupted validation could not be marked: {Error}", ErrorText.Of(e));
                }
                _runs![run.Id] = (closed, path);
                recovered.Add(closed);
            }
        }
        try
        {
            var folders = TemporaryFolder.RemoveLeftovers(TemporaryRoot, _sessions is null ? null : _sessions.Delete, _log);
            if (folders > 0) _log.LogInformation("Temporary files of {Count} interrupted validations removed", folders);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("Temporary files of an interrupted validation could not be removed: {Error}", ErrorText.Of(e));
        }
        if (recovered.Count > 0) Changed?.Invoke();
        return recovered;
    }

    private Dictionary<Guid, (VerificationRun Run, string Path)> Load()
    {
        if (_runs is not null) return _runs;
        _runs = [];
        Damaged = 0;
        foreach (var path in Directory.EnumerateFiles(_folder, "*.json"))
        {
            try
            {
                if (RunJson.Read(File.ReadAllBytes(path)) is { } run && run.Id != Guid.Empty) _runs[run.Id] = (run, path);
                else Damaged++;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
            {
                Damaged++;
                _log.LogWarning("A stored validation cannot be read and is left out: {Error}", ErrorText.Of(e));
            }
        }
        return _runs;
    }

    /// <summary>The file either is the new one or stays the old one.</summary>
    private static void Write(string path, VerificationRun run)
    {
        var temporary = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, run, RunJson.Options);
                stream.Flush(flushToDisk: true);
            }
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(temporary, path, overwrite: true);
                    return;
                }
                catch (Exception e) when (attempt < 5 && e is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(15 << attempt); // a virus scanner looks at the old file
                }
            }
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}

/// <summary>How runs are stored. Names instead of numbers, so that files stay readable when a list of values grows.</summary>
internal static class RunJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new TolerantEnums() },
    };

    /// <summary>Missing lists become empty ones: a file written by hand or by another version must not break the pages that show it.</summary>
    public static VerificationRun? Read(ReadOnlySpan<byte> json)
    {
        if (json.StartsWith("\uFEFF"u8)) json = json[3..];
        var run = JsonSerializer.Deserialize<VerificationRun>(json, Options);
        return run is null ? null : run with
        {
            AppVersion = run.AppVersion ?? "", Notes = run.Notes ?? "", System = run.System ?? new SystemFacts(), Performance = run.Performance ?? [],
            Checks = [.. (run.Checks ?? []).Where(c => c is { Id: not null, Summary: not null }).Select(c => c with
            {
                Causes = c.Causes ?? [], Advice = c.Advice ?? [], Measurements = c.Measurements ?? [], Facts = c.Facts ?? new Dictionary<string, string>(),
            })],
        };
    }

    /// <summary>
    /// A value this version does not know becomes the first one of its list. For <see cref="CheckOutcome"/> that is "not run", which never
    /// counts as passed.
    /// </summary>
    private sealed class TolerantEnums : JsonConverterFactory
    {
        public override bool CanConvert(Type type) => type.IsEnum;
        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(type))!;

        private sealed class Converter<T> : JsonConverter<T> where T : struct, Enum
        {
            public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.Number)) throw new JsonException();
                var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : reader.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Enum.TryParse<T>(text, ignoreCase: true, out var value) && (Enum.IsDefined(value) || typeof(T).IsDefined(typeof(FlagsAttribute), false)) ? value : default;
            }

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
        }
    }
}
