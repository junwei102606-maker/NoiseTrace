using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting;
using NoiseTrace.Reporting.Charts;

namespace NoiseTrace.Verification.Engine;

/// <summary>Stores a short computed recording in the library, reads it back, makes a report of it and deletes it.</summary>
internal sealed class SessionStorageCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : EngineCheck(info)
{
    /// <summary>An evening of recording with sound needs about a gigabyte.</summary>
    private const double LittleSpaceMb = 1024;
    /// <summary>Usually well below a second. Ten seconds for eight seconds of recording: the disk could not keep up with a real one.</summary>
    private const double SlowMs = 10000;

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var library = TemporaryLibrary.For(context);
        context.Report(0.1, Doing("store"));
        var watch = Stopwatch.StartNew();
        var (manifest, tap) = await ComputedSession.WriteAsync(library, context.Host.Clock, services.SessionName, options.StoredSeconds, audio: false, cancellationToken).ConfigureAwait(false);
        var stored = watch.Elapsed.TotalMilliseconds;

        watch.Restart();
        var data = library.Load(manifest.Id);
        if (services.Analyzer is { } analyzer)
        {
            context.Report(0.5, Doing("analyse"));
            library.SaveAnalysis(manifest.Id, analyzer.Analyze(data, new AnalysisOptions(), cancellationToken));
            data = library.Load(manifest.Id);
        }
        var loaded = watch.Elapsed.TotalMilliseconds;
        var wrong = SessionComparison.Counts(tap, data) ?? Content(data);

        context.Report(0.7, Doing("report"));
        watch.Restart();
        var path = Path.Combine(context.Host.TemporaryDirectory, "storage.html");
        var written = await services.Exporter.ExportAsync(ExportFormat.Html, data, path, RedactionOptions.Everything, new ReportOptions { Language = services.Localizer.Language }, cancellationToken).ConfigureAwait(false);
        var report = written.IsWritten ? ExportedFiles.Html(path) : "report";
        var reported = watch.Elapsed.TotalMilliseconds;

        library.Delete(manifest.Id);
        var gone = library.GetManifest(manifest.Id) is null && !Directory.Exists(Path.Combine(library.RootPath, manifest.Id.ToString("D")));
        var free = FreeMegabytes(library.RootPath);

        var verdict = new Verdict();
        if (wrong is not null) verdict.Failed(Say("different"), Why("storage"), Do("checkDisk"));
        if (report is not null) verdict.Failed(Say("noReport"), Why("programDamaged"), Do("reinstall"));
        if (!gone) verdict.Failed(Say("notDeleted"), Why("fileHeld"), Do("restart"));
        if (free < LittleSpaceMb) verdict.Attention(Say("littleSpace", N(free)), Why("diskFull"), Do("freeSpace"));
        if (stored > SlowMs) verdict.Attention(Say("slow"), Why("slowDisk"), Do("checkDisk"));
        var facts = new Dictionary<string, string> { ["test_data"] = "computed" };
        if ((wrong ?? report) is { } part) facts["different_part"] = part;
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok")),
            new Measured().Add("store_time", stored, "ms").Add("load_time", loaded, "ms").Add("report_time", reported, "ms").Add("session_size", manifest.SizeBytes / 1024.0, "KB").Add("disk_free", free / 1024, "GB"),
            verdict.Causes, verdict.Advice, facts);
    }

    /// <summary>The computed values are known exactly, so the stored ones have to be the same; what was missing has to be missing still.</summary>
    private static string? Content(SessionData data)
    {
        for (var i = 0; i < data.Telemetry.Count; i++)
        {
            var expected = ComputedSession.Values((int)Math.Round(data.Telemetry.Time[i]));
            for (var s = 0; s < expected.Length; s++)
                if (!data.Telemetry.Values[s][i].Equals(expected[s])) return "readings"; // Equals, because NaN has to equal NaN here
        }
        var tones = data.Features!.Tones;
        if (tones.Any(t => t.Length == 0 || Math.Abs(t[0].FrequencyHz - ComputedSession.ToneHz) > 1)) return "tones";
        return data.Manifest.Origin == DataOrigin.Simulated ? null : "origin";
    }

    private static double FreeMegabytes(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace / 1048576.0;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return double.NaN; // a network folder does not say
        }
    }
}

internal static class SessionComparison
{
    /// <summary>Name of the first part of which not everything has come back, or null.</summary>
    public static string? Counts(RecorderTap tap, SessionData data) =>
        data.Features?.Count != tap.Frames ? "frames"
        : data.Spectrogram?.Columns != tap.Frames ? "spectrogram"
        : data.Telemetry.Count != tap.Telemetry ? "readings"
        : data.Events.Count != tap.Events ? "events"
        : data.Segments.Count != tap.Segments ? "segments"
        : data.Features is { } f && f.Time.Zip(f.Time.Skip(1)).Any(t => t.Second <= t.First) ? "times"
        : null;

    /// <summary>The recording to work with: the long one of this run, or a computed one when there is no microphone.</summary>
    public static async Task<(Guid Id, RecorderTap Tap, bool Computed)> SessionAsync(CheckContext context, EngineCheckOptions options, EngineServices services, CancellationToken cancellationToken)
    {
        if (context.Get<LongRecording>(LongRecording.Key) is { Manifest: { } manifest, Tap: { } tap, StorageError: null }) return (manifest.Id, tap, false);
        if (context.Get<Kept>("storage.computed") is { } known) return (known.Id, known.Tap, true);
        var (made, madeTap) = await ComputedSession.WriteAsync(TemporaryLibrary.For(context), context.Host.Clock, services.SessionName, options.StoredSeconds, audio: true, cancellationToken).ConfigureAwait(false);
        context.Set("storage.computed", new Kept(made.Id, madeTap));
        return (made.Id, madeTap, true);
    }

    private sealed record Kept(Guid Id, RecorderTap Tap);
}

/// <summary>Opens the recording again and plays it back; the sound has to be the same, sample by sample.</summary>
internal sealed class ReplayCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : EngineCheck(info)
{
    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var library = TemporaryLibrary.For(context);
        var (id, tap, computed) = await SessionComparison.SessionAsync(context, options, services, cancellationToken).ConfigureAwait(false);
        context.Report(0.3, Doing("load"));
        var watch = Stopwatch.StartNew();
        var data = library.Load(id);
        var loaded = watch.Elapsed.TotalMilliseconds;
        var missing = SessionComparison.Counts(tap, data);

        context.Report(0.5, Doing("replay"));
        var played = new SampleDigest();
        if (data.AudioPath is { } path)
        {
            // The player of the program, as fast as it can.
            await using var player = new WavFileAudioSource(path, new WavPlaybackOptions { Mode = WavPlaybackMode.Offline, Origin = data.Manifest.Origin, BlockMilliseconds = 100 });
            player.BlockAvailable += (in AudioBlock block) => played.AddStored(block.Samples.Span);
            var end = player.Completion;
            await player.StartAsync(cancellationToken).ConfigureAwait(false);
            await end.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        var samples = tap.Sound.Samples;
        var differences = played.Differences(tap.Sound);

        var verdict = new Verdict();
        if (data.AudioPath is null) verdict.Failed(Say("noSound"), Why("storage"), Do("checkDisk"));
        else if (differences > 0 || played.Samples != samples) verdict.Failed(Say("different"), Why("storage"), Do("checkDisk"));
        if (missing is not null) verdict.Failed(Say("incomplete"), Why("slowDisk"), Do("checkDisk"));
        var facts = new Dictionary<string, string> { ["test_data"] = computed ? "computed" : "recording" };
        if (missing is not null) facts["different_part"] = missing;
        return context.Result(this, verdict.Outcome, verdict.Summary(computed ? Say("okComputed") : Say("ok")),
            new Measured().Add("samples_compared", samples).Add("stretches_different", differences).Add("load_time", loaded, "ms").Add("recorded", data.Manifest.DurationSeconds, "s"), verdict.Causes, verdict.Advice, facts);
    }
}

/// <summary>Writes every kind of file NoiseTrace can write and opens each one again.</summary>
internal sealed class ExportsCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : EngineCheck(info)
{
    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var library = TemporaryLibrary.For(context);
        var (id, tap, computed) = await SessionComparison.SessionAsync(context, options, services, cancellationToken).ConfigureAwait(false);
        var data = library.Load(id);
        if (data.Analysis is null && services.Analyzer is { } analyzer)
        {
            context.Report(0.05, Doing("analyse"));
            library.SaveAnalysis(id, analyzer.Analyze(data, new AnalysisOptions(), cancellationToken));
            data = library.Load(id);
        }

        var folder = Path.Combine(context.Host.TemporaryDirectory, "exports");
        Directory.CreateDirectory(folder);
        string File_(string name) => Path.Combine(folder, name);
        var report = new ReportOptions { Language = services.Localizer.Language };
        var none = RedactionOptions.None;
        async Task<string?> Write(ExportFormat format, string name, Func<string, string?> test)
        {
            var result = await services.Exporter.ExportAsync(format, data, File_(name), none, report, cancellationToken).ConfigureAwait(false);
            return result.IsWritten ? test(File_(name)) : "not written";
        }

        var kinds = new List<(string Name, Func<Task<string?>> Run)>
        {
            ("HTML", () => Write(ExportFormat.Html, "report.html", ExportedFiles.Html)),
            ("PDF", () => Write(ExportFormat.Pdf, "report.pdf", ExportedFiles.Pdf)),
            ("JSON", () => Write(ExportFormat.Json, "report.json", ExportedFiles.Json)),
            ("CSV levels", () => Write(ExportFormat.FeaturesCsv, "levels.csv", p => ExportedFiles.Csv(p, data.Features!.Count))),
            ("CSV readings", () => data.Telemetry.Count == 0 ? Task.FromResult<string?>(null) : Write(ExportFormat.TelemetryCsv, "readings.csv", p => ExportedFiles.Csv(p, data.Telemetry.Count))),
            ("CSV events", () => data.Events.Count == 0 ? Task.FromResult<string?>(null) : Write(ExportFormat.EventsCsv, "events.csv", p => ExportedFiles.Csv(p, data.Events.Count))),
            ("PNG", async () =>
            {
                var render = new ChartRenderOptions { Width = 1280, Height = 720 };
                foreach (var kind in (SessionChartKind[])[SessionChartKind.Spectrogram, SessionChartKind.LevelTimeline, SessionChartKind.AverageSpectrum])
                {
                    var path = File_(kind + ".png");
                    var result = await services.Exporter.ExportChartAsync(kind, data, path, none, render, cancellationToken: cancellationToken).ConfigureAwait(false);
                    if (!result.IsWritten || ExportedFiles.Png(path, render.Width, render.Height) is not null) return kind.ToString();
                }
                return null;
            }),
            ("WAV", () => Task.Run(() =>
            {
                if (data.AudioPath is not { } source) return "no sound";
                File.Copy(source, File_("sound.wav"), overwrite: true);
                using var wav = new WavReader(File_("sound.wav"));
                return wav.Length == tap.Sound.Samples ? null : "length";
            }, cancellationToken)),
            ("ntsession", async () =>
            {
                var path = File_("session" + AppInfo.SessionFileExtension);
                await library.ExportAsync(id, path, new SessionExportOptions(), cancellationToken).ConfigureAwait(false);
                if (ExportedFiles.Zip(path) is { } problem) return problem;
                var copy = await library.ImportAsync(path, cancellationToken).ConfigureAwait(false);
                var again = library.Load(copy);
                var same = again.Features?.Count == data.Features?.Count && again.Telemetry.Count == data.Telemetry.Count && again.Events.Count == data.Events.Count;
                library.Delete(copy);
                return same ? null : "content";
            }),
        };

        List<string> good = [], bad = [];
        Exception? error = null;
        for (var i = 0; i < kinds.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            context.Report(0.1 + 0.9 * i / kinds.Count, Doing("export", kinds[i].Name));
            try
            {
                if (await kinds[i].Run().ConfigureAwait(false) is { } problem) bad.Add($"{kinds[i].Name}: {problem}");
                else good.Add(kinds[i].Name);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One kind of file that fails must not hide whether the others work.
                error ??= e;
                bad.Add($"{kinds[i].Name}: {ErrorText.Of(e)}");
            }
        }
        var megabytes = new DirectoryInfo(folder).EnumerateFiles().Sum(f => f.Length) / 1048576.0;
        var facts = new Dictionary<string, string> { ["test_data"] = computed ? "computed" : "recording", ["files_ok"] = string.Join(", ", good) };
        var measured = new Measured().Add("exports", kinds.Count).Add("exports_ok", good.Count).Add("written", megabytes, "MB");
        if (bad.Count == 0) return context.Result(this, CheckOutcome.Passed, Say("ok", good.Count), measured, facts: facts);
        facts["files_bad"] = string.Join("; ", bad);
        var (cause, advice) = error is null ? (Why("programDamaged"), Do("reinstall")) : ErrorText.Explain(error);
        return context.Result(this, CheckOutcome.Failed, Say("failed", bad.Count, kinds.Count), measured, [cause ?? Why("programDamaged")], [advice ?? Do("reinstall")], facts) with { Error = error is null ? null : ErrorText.Of(error) };
    }
}

/// <summary>Whether a file is complete and can be read by others: looks at how it begins, how it ends, and at what has to be in it. Null when it is fine.</summary>
internal static class ExportedFiles
{
    public static string? Html(string path)
    {
        var text = File.ReadAllText(path, Encoding.UTF8).Trim();
        if (!text.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase)) return "start";
        if (!text.EndsWith("</html>", StringComparison.OrdinalIgnoreCase)) return "end";
        return text.Contains(AppInfo.Name, StringComparison.Ordinal) ? null : "content";
    }

    public static string? Pdf(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 1000 || !bytes.AsSpan().StartsWith("%PDF-"u8)) return "start";
        var end = bytes.AsSpan(bytes.Length - 1024 < 0 ? 0 : bytes.Length - 1024);
        if (end.IndexOf("%%EOF"u8) < 0) return "end";
        // The number after "startxref" is where the table of contents of the file begins.
        var at = end.LastIndexOf("startxref"u8);
        if (at < 0) return "index";
        var number = Encoding.ASCII.GetString(end[(at + 9)..]).Split((char[])['\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries)[0];
        return long.TryParse(number, out var offset) && offset > 0 && offset < bytes.Length ? null : "index";
    }

    public static string? Json(string path)
    {
        using var stream = File.OpenRead(path);
        using var json = JsonDocument.Parse(stream);
        return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.EnumerateObject().Any() ? null : "content";
    }

    public static string? Csv(string path, int rows)
    {
        var lines = File.ReadLines(path, Encoding.UTF8).Where(l => l.Length > 0).ToList();
        if (lines.Count != rows + 1) return "rows";
        var columns = lines[0].Count(c => c == ',');
        return columns > 0 ? null : "columns";
    }

    public static string? Png(string path, int width, int height)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 100 || !bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10])) return "start";
        if (BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)) != width || BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)) != height) return "size";
        return bytes.AsSpan(bytes.Length - 8, 4).SequenceEqual("IEND"u8) ? null : "end";
    }

    public static string? Zip(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        if (archive.GetEntry("manifest.json") is null) return "manifest";
        foreach (var entry in archive.Entries)
        {
            using var stream = entry.Open();
            var length = 0L;
            var buffer = new byte[65536];
            for (int n; (n = stream.Read(buffer)) > 0;) length += n;
            if (length != entry.Length) return "entry";
        }
        return null;
    }
}

/// <summary>How much NoiseTrace writes while recording, and whether the disk is fast enough for it.</summary>
internal sealed class DiskCheck(CheckInfo info, EngineCheckOptions options, EngineServices services) : EngineCheck(info)
{
    /// <summary>
    /// The largest stream there is, 192 kHz with sound kept, writes 0.4 MB per second. Five times that leaves room for whatever else the PC writes.
    /// </summary>
    private const double Enough = 2, Slow = 20;

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var (id, tap, computed) = await SessionComparison.SessionAsync(context, options, services, cancellationToken).ConfigureAwait(false);
        var manifest = TemporaryLibrary.For(context).GetManifest(id);
        var minutes = manifest?.DurationSeconds / 60;
        var total = manifest?.SizeBytes / 1048576.0;
        var sound = tap.Sound.Samples * 2 / 1048576.0;

        context.Report(0.3, Doing("disk"));
        var speed = await Task.Run(() => Speed(context.Host.TemporaryDirectory, options.DiskMegabytes, cancellationToken), cancellationToken).ConfigureAwait(false);
        var verdict = new Verdict();
        if (speed < Enough) verdict.Failed(Say("tooSlow"), Why("slowDisk"), Do("checkDisk"));
        else if (speed < Slow) verdict.Attention(Say("slow", N(speed)), Why("slowDisk"), Do("checkDisk"));
        var withSound = total / minutes;
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", N((total - sound) / minutes * 60 ?? 0), N(withSound * 60 ?? 0))),
            new Measured().Add("written_with_sound", withSound, "MB/min").Add("written_without_sound", (total - sound) / minutes, "MB/min").Add("disk_speed", speed, "MB/s"),
            verdict.Causes, verdict.Advice, new Dictionary<string, string> { ["test_data"] = computed ? "computed" : "recording" });
    }

    /// <summary>Writes a file down to the disk itself, not only into the memory of Windows, and removes it.</summary>
    private static double Speed(string folder, int megabytes, CancellationToken cancellationToken)
    {
        var path = Path.Combine(folder, "speed.bin");
        var piece = new byte[1 << 20];
        new Random(1).NextBytes(piece); // some disks compress; noise cannot be compressed
        try
        {
            var watch = Stopwatch.StartNew();
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1))
            {
                for (var i = 0; i < megabytes; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    file.Write(piece);
                }
                file.Flush(flushToDisk: true);
            }
            return megabytes / Math.Max(1e-6, watch.Elapsed.TotalSeconds);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
