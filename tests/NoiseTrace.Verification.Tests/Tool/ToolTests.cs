using System.Diagnostics;
using System.Globalization;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Verification.Packages;
using NoiseTrace.VerifyTool;
using static NoiseTrace.Verification.Tests.Tool.Community;

namespace NoiseTrace.Verification.Tests.Tool;

/// <summary>The commands, as somebody at the console uses them.</summary>
[Collection(ToolCollection.Name)]
public sealed class ToolTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly Bench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static VerificationRun Good(int device, int hours = 1) => Run(device, hours, "0.12.0", Check("audio.capture", CheckOutcome.Passed, "verify.result.audio.capture.ok"));

    // ------------------------------------------------------------------ import

    [Fact]
    public async Task Dropped_files_and_folders_are_imported_and_a_second_time_changes_nothing()
    {
        for (var i = 0; i < 5; i++) await _bench.Export($@"in\deep\er\{i}.ntverify", Good(i));
        await _bench.Export(@"in\again.ntverify", Good(0)); // the same run once more, under another name
        var single = await _bench.Export("single.NTVERIFY", Good(9));
        var originals = Hash(_bench.In("in"));

        // Without any command: that is what the program gets when files are dropped onto it.
        Assert.Equal(ExitCode.Done, await _bench.Run(single, _bench.In("in")));
        Assert.Equal("", _bench.Error);
        Assert.Contains("New runs: 6. Further copies of known runs: 0. Already there: 1.", _bench.Output);
        Assert.Contains(_bench.Report, _bench.Output); // says where the report is
        Assert.True(File.Exists(_bench.Report));
        Assert.Equal(originals, Hash(_bench.In("in"))); // nothing is moved or changed
        var stored = Directory.GetFiles(Path.Combine(_bench.Store, "packages"));
        Assert.Equal(6, stored.Length);
        Assert.Contains(stored, f => File.ReadAllBytes(f).AsSpan().SequenceEqual(File.ReadAllBytes(single)));

        var before = Hash(_bench.Store);
        Assert.Equal(ExitCode.Done, await _bench.Run("import", _bench.In("in"), single, single, "--language", "zh-CN"));
        Assert.Equal(before, Hash(_bench.Store)); // neither content nor time of any file
        // The folder with the data lies in the folder that is imported: nothing is imported from itself.
        Assert.Equal(ExitCode.Done, await _bench.Run("import", _bench.Folder));
        Assert.Equal(before, Hash(_bench.Store));
    }

    [Fact]
    public async Task A_run_sent_again_with_an_answer_counts_once_with_the_answer()
    {
        var run = Good(1) with { Mode = VerificationMode.Noise, Noise = Noise([NoiseSource.Pump], null, Start) };
        UserFeedback Says(FeedbackVerdict verdict, int days) => new() { Verdict = verdict, ActualSource = NoiseSource.Pump, Evidence = SourceEvidence.Technician, GivenUtc = Start.AddDays(days) };
        await _bench.Export("1.ntverify", run);
        await _bench.Export("2.ntverify", run with { Noise = run.Noise! with { Feedback = Says(FeedbackVerdict.Wrong, 1) } });
        await _bench.Export("3.ntverify", run with { Noise = run.Noise! with { Feedback = Says(FeedbackVerdict.Correct, 2) } });
        await _bench.Export("4.ntverify", run, new PackageOptions { HardwareNames = false });
        Assert.Equal(ExitCode.Done, await _bench.Run("import", _bench.In("3.ntverify"), _bench.In("1.ntverify"), _bench.In("4.ntverify"), _bench.In("2.ntverify")));
        Assert.Contains("New runs: 1. Further copies of known runs: 3.", _bench.Output);
        var package = Assert.Single(_bench.Csv("packages.csv"));
        Assert.Equal(("4", "1"), (package["copies"], package["has_feedback"]));
        Assert.Equal(("known", "Correct", "first"), (_bench.Csv("answers.csv").Single()["kind"], _bench.Csv("answers.csv").Single()["verdict"], _bench.Csv("answers.csv").Single()["comparison"])); // the later answer
        Assert.Equal(ExitCode.Done, await _bench.Run("remove", package["id"]));
        Assert.Empty(Directory.GetFiles(Path.Combine(_bench.Store, "packages"))); // all copies of it
    }

    [Fact]
    public async Task Bad_files_are_listed_with_the_reason_and_left_where_they_are()
    {
        var good = await _bench.Export(@"in\good.ntverify", Good(1));
        var bytes = await File.ReadAllBytesAsync(good, Token);
        await File.WriteAllBytesAsync(_bench.In(@"in\half.ntverify"), bytes[..(bytes.Length / 2)], Token);
        await File.WriteAllTextAsync(_bench.In(@"in\text.ntverify"), "hello", Token);
        await File.WriteAllBytesAsync(_bench.In(@"in\empty.ntverify"), [], Token);
        WriteZip(_bench.In(@"in\newer.ntverify"), ("verification.json", """{"format":"ntverify","version":"9.0"}"""u8.ToArray()));
        WriteZip(_bench.In(@"in\holiday.zip"), [.. Enumerable.Range(0, 60).Select(i => ($"beach{i}.jpg", new byte[] { 1, 2, 3 }))]); // lies about in the folder and is none of our business
        await File.WriteAllTextAsync(_bench.In(@"in\notes.txt"), "hello", Token);
        WriteForged(_bench.In(@"in\changed.ntverify"), Good(2), r => r);
        File.WriteAllBytes(_bench.In(@"in\changed.ntverify"), Replace(File.ReadAllBytes(_bench.In(@"in\changed.ntverify"))));
        var files = Directory.GetFiles(_bench.In("in"));

        Assert.Equal(ExitCode.BadFiles, await _bench.Run("import", _bench.In("in"), _bench.In("missing.ntverify"), "--quiet"));
        Assert.Equal("", _bench.Output); // quiet, but not about what went wrong
        Assert.Contains("Not found: " + _bench.In("missing.ntverify"), _bench.Error);
        Assert.Contains("Files that cannot be used: 5", _bench.Error);
        string After(string name) => _bench.Error[_bench.Error.IndexOf(name, StringComparison.Ordinal)..].Split('\n')[1];
        Assert.Contains("damaged", After("half.ntverify"));
        Assert.Contains("not a NoiseTrace validation package", After("text.ntverify"));
        Assert.Contains("not a NoiseTrace validation package", After("empty.ntverify"));
        Assert.Contains("newer version", After("newer.ntverify"));
        Assert.Contains("damaged", After("changed.ntverify"));
        Assert.DoesNotContain("holiday", _bench.Error);
        Assert.DoesNotContain("notes.txt", _bench.Error);
        Assert.Equal(files, Directory.GetFiles(_bench.In("in")));
        Assert.Single(Directory.GetFiles(Path.Combine(_bench.Store, "packages")));

        // Somebody who names a file gets an answer in any case.
        Assert.Equal(ExitCode.BadFiles, await _bench.Run(_bench.In(@"in\holiday.zip")));
        Assert.Contains("holiday.zip", _bench.Error);
        Directory.CreateDirectory(_bench.In("nothing"));
        Assert.Equal(ExitCode.BadFiles, await _bench.Run("import", _bench.In("nothing")));
        Assert.Contains("No packages were found", _bench.Error);
    }

    /// <summary>Damage in the middle of the compressed data.</summary>
    private static byte[] Replace(byte[] bytes)
    {
        for (var i = 200; i < 240; i++) bytes[i] ^= 0x55;
        return bytes;
    }

    /// <summary>Forms on the web often accept only .zip, so packages arrive renamed or packed once more.</summary>
    [Fact]
    public async Task Packages_in_zip_files_are_found_and_cannot_write_anywhere_else()
    {
        var one = await File.ReadAllBytesAsync(await _bench.Export("1.ntverify", Good(1)), Token);
        var two = await File.ReadAllBytesAsync(await _bench.Export("2.ntverify", Good(2)), Token);
        await File.WriteAllBytesAsync(_bench.In("renamed.zip"), one, Token);
        // More files than a package may have, among them names that lead out of the folder.
        WriteZip(_bench.In("packed.zip"), [(@"..\..\evil.ntverify", two), ("/etc/also evil.ntverify", two), ("bad.ntverify", [1, 2, 3]), .. Enumerable.Range(0, 40).Select(i => ($"{i}.txt", new byte[] { 1 }))]);
        Directory.CreateDirectory(_bench.In("mail"));
        File.Move(_bench.In("renamed.zip"), _bench.In(@"mail\renamed.zip"));
        File.Move(_bench.In("packed.zip"), _bench.In(@"mail\packed.zip"));
        var around = Directory.GetFileSystemEntries(Path.GetDirectoryName(_bench.Folder)!, "*evil*");

        Assert.Equal(ExitCode.BadFiles, await _bench.Run("import", _bench.In("mail")));
        Assert.Contains("New runs: 2. Further copies of known runs: 0. Already there: 1.", _bench.Output);
        Assert.Contains("packed.zip > bad.ntverify", _bench.Error);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_bench.Store, "packages")).Length); // and no temporary file
        Assert.Equal(around, Directory.GetFileSystemEntries(Path.GetDirectoryName(_bench.Folder)!, "*evil*"));
        Assert.Empty(Directory.GetFiles(_bench.Folder, "*evil*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task The_index_can_always_be_made_again()
    {
        for (var i = 0; i < 4; i++) await _bench.Export($@"in\{i}.ntverify", Good(i, i));
        await _bench.Run(_bench.In("in"));
        var index = Path.Combine(_bench.Store, "index.json");
        var original = await File.ReadAllTextAsync(index, Token);
        Assert.DoesNotContain(_bench.Folder.Replace(@"\", @"\\"), original);
        foreach (var damage in new Action[] { () => File.Delete(index), () => File.WriteAllText(index, "{ half"), () => File.WriteAllText(index, "null"), () => File.WriteAllText(index, """{"format":1,"runs":null}"""), () => File.WriteAllText(index, original.Replace("\"format\": 1", "\"format\": 7")) })
        {
            damage();
            Assert.Equal(ExitCode.Done, await _bench.Run("list"));
            Assert.Equal(5, _bench.Output.Trim().Split('\n').Length); // with the headings
            Assert.Equal(original, await File.ReadAllTextAsync(index, Token));
        }
        // Somebody deleted one file, and another one was damaged by the drive.
        var files = Directory.GetFiles(Path.Combine(_bench.Store, "packages")).Order().ToArray();
        File.Delete(files[0]);
        await File.WriteAllBytesAsync(files[1], [1, 2, 3], Token);
        Assert.Equal(ExitCode.BadFiles, await _bench.Run("list"));
        Assert.Equal(3, _bench.Output.Trim().Split('\n').Length);
        Assert.Contains(Path.GetFileName(files[1]), _bench.Error);
        Assert.Equal(ExitCode.BadFiles, await _bench.Run("report"));
        Assert.Contains("Counted: 2 runs from about 2 devices", _bench.Output);
        // Importing the originals again repairs both.
        Assert.Equal(ExitCode.Done, await _bench.Run(_bench.In("in")));
        Assert.Equal(original, await File.ReadAllTextAsync(index, Token));
    }

    // ------------------------------------------------------------------ the other commands

    [Fact]
    public async Task One_package_can_be_shown_checked_and_removed()
    {
        var run = Good(1) with
        {
            Notes = "The whine starts late", Mode = VerificationMode.Noise,
            Noise = Noise([NoiseSource.GpuElectronics], new UserFeedback { Verdict = FeedbackVerdict.Wrong, ActualSource = NoiseSource.Pump, Evidence = SourceEvidence.Guess, ActualText = "sounds like it" }, Start),
        };
        var path = await _bench.Export("a.ntverify", run);
        var copy = await File.ReadAllBytesAsync(path, Token);
        Assert.Equal(ExitCode.Done, await _bench.Run("check", path));
        Assert.Contains("Valid: ", _bench.Output);
        Assert.False(Directory.Exists(_bench.Store)); // checking adds nothing
        await File.WriteAllBytesAsync(_bench.In("bad.ntverify"), copy[..100], Token);
        Assert.Equal(ExitCode.BadFiles, await _bench.Run("check", path, _bench.In("bad.ntverify"), _bench.In("gone.ntverify"), "--quiet"));
        Assert.Contains("Not valid: ", _bench.Error);
        Assert.Contains("Not found: ", _bench.Error);

        await _bench.Export("b.ntverify", Good(2));
        await _bench.Run("import", path, _bench.In("b.ntverify"));
        var id = _bench.Csv("packages.csv").Single(p => p["mode"] == "Noise")["id"];
        foreach (var form in new[] { id, id[..6], id.ToUpperInvariant(), "sha256:" + id })
        {
            Assert.Equal(ExitCode.Done, await _bench.Run("show", form));
            foreach (var part in new[] { id, "AMD Ryzen 5 5001X", "The microphone works, and sound arrives.", "The whine starts late", "Graphics card electronics (Moderate)", "sounds like it", "A guess", "This is an opinion" }) Assert.Contains(part, _bench.Output);
        }
        Assert.DoesNotContain("The source counts as known", _bench.Output);
        foreach (var wrong in new[] { "abc", "zzzzzz", "", "0000000000", "*", @"..\..\x" }) Assert.Equal(ExitCode.Failed, await _bench.Run("show", wrong));

        Assert.Equal(ExitCode.Failed, await _bench.Run("remove", id, "0000000000")); // one of them is wrong, so nothing happens
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_bench.Store, "packages")).Length);
        Assert.Equal(ExitCode.Done, await _bench.Run("remove", id));
        Assert.Single(_bench.Csv("packages.csv")); // the report no longer knows it either
        Assert.DoesNotContain(id, await File.ReadAllTextAsync(_bench.Report, Token));
        Assert.Equal(ExitCode.Failed, await _bench.Run("show", id));
        Assert.True(File.Exists(path)); // the original belongs to the user
    }

    [Fact]
    public async Task Known_answers_are_exported_without_guesses_and_without_simulated_ones()
    {
        VerificationRun Test(int device, SourceEvidence evidence, DataOrigin origin, string text) =>
            Good(device, device) with { Origin = origin, Mode = VerificationMode.Noise, Noise = Noise([NoiseSource.CpuFan, NoiseSource.Pump], new UserFeedback { Verdict = FeedbackVerdict.PartlyCorrect, ActualSource = NoiseSource.Pump, Evidence = evidence, EvidenceText = text }, Start) };
        await _bench.Export(@"in\1.ntverify", Test(1, SourceEvidence.ComparisonTest, DataOrigin.Real, "=cmd|' /C calc'!A0"));
        await _bench.Export(@"in\2.ntverify", Test(2, SourceEvidence.Guess, DataOrigin.Real, "just a feeling"));
        await _bench.Export(@"in\3.ntverify", Test(3, SourceEvidence.Technician, DataOrigin.Simulated, "invented"));
        await _bench.Run(_bench.In("in"));
        Assert.Contains("1 of the new runs are simulated", _bench.Output);

        Assert.Equal(ExitCode.Done, await _bench.Run("export-feedback"));
        var row = Assert.Single(Bench.ReadCsv(await File.ReadAllTextAsync(Path.Combine(_bench.Store, "known-answers.csv"), Token)));
        Assert.Equal(("Pump", "ComparisonTest", "PartlyCorrect", "CpuFan", "Pump", "Real"), (row["actual_source"], row["evidence"], row["verdict"], row["named_1"], row["named_2"], row["origin"]));
        Assert.Equal("'=cmd|' /C calc'!A0", row["evidence_text"]);
        Assert.True(File.Exists(Path.Combine(_bench.Store, "packages", row["package_file"])));
        Assert.Contains("1 opinions were left out", _bench.Output);
        Assert.Contains("1 simulated answers were left out", _bench.Output);

        Assert.Equal(ExitCode.Done, await _bench.Run("export-feedback", "--include-simulated", "--output", _bench.In(@"new\all.csv")));
        var all = Bench.ReadCsv(await File.ReadAllTextAsync(_bench.In(@"new\all.csv"), Token));
        Assert.Equal(["Real", "Simulated"], all.Select(r => r["origin"]).Order()); // marked in every row
        // The report itself repeats nothing that somebody has written.
        Assert.DoesNotContain("calc", await File.ReadAllTextAsync(_bench.Report, Token));
        Assert.All(Directory.GetFiles(Path.Combine(_bench.Store, "report")), f => Assert.DoesNotContain("feeling", File.ReadAllText(f)));
    }

    [Theory]
    [InlineData("fly")]
    [InlineData("import")]
    [InlineData("show")]
    [InlineData("list", "--colour")]
    [InlineData("list", "--data")]
    [InlineData("list", "--language", "xx")]
    public async Task What_is_not_understood_does_nothing_and_says_so(params string[] args)
    {
        Assert.Equal(ExitCode.Usage, await _bench.Run(args));
        Assert.Equal("", _bench.Output);
        Assert.Contains("help", _bench.Error);
        Assert.Empty(Directory.GetFileSystemEntries(_bench.Folder));
    }

    [Fact]
    public async Task Help_and_messages_come_in_the_chosen_language()
    {
        Assert.Equal(ExitCode.Done, await _bench.Run());
        foreach (var command in new[] { "import", "report", "list", "show", "check", "export-feedback", "remove", "make-samples", "--data", "--output", "--include-simulated", "--language", "--quiet" }) Assert.Contains(command, _bench.Output);
        await _bench.Run("help", "--language=zh-CN");
        Assert.Contains("把文件或文件夹拖到程序上", _bench.Output);
        await _bench.Run("fly", "--language", "zh");
        Assert.Contains("既不是命令", _bench.Error);
        Assert.Equal("zh-CN", CommandLine.Parse([], CultureInfo.GetCultureInfo("zh-TW")).Language);
        Assert.Equal("en", CommandLine.Parse([], CultureInfo.GetCultureInfo("de-DE")).Language);
        Assert.Equal(ExitCode.Failed, await _bench.Run("list", "--data", _bench.In("none")));
        Assert.Contains("There are no packages in " + _bench.In("none"), _bench.Error);
        Assert.False(Directory.Exists(_bench.In("none"))); // looking creates nothing
    }

    [Fact]
    public async Task A_folder_that_cannot_be_used_is_explained()
    {
        await File.WriteAllTextAsync(_bench.In("file"), "x", Token);
        var package = await _bench.Export("a.ntverify", Good(1));
        Assert.Equal(ExitCode.Failed, await _bench.Run("import", package, "--data", _bench.In("file")));
        Assert.Contains("--data", _bench.Error);
        await _bench.Run(package);
        // A table that is open in a spreadsheet cannot be replaced.
        await _bench.Export("b.ntverify", Good(2));
        using (new FileStream(Path.Combine(_bench.Store, "report", "checks.csv"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(ExitCode.Failed, await _bench.Run(_bench.In("b.ntverify")));
            Assert.Contains("open in another program", _bench.Error);
        }
        // The advice is to try again. The package itself had been kept, and now the report follows.
        Assert.Equal(ExitCode.Done, await _bench.Run(_bench.In("b.ntverify")));
        Assert.Contains("Already there: 1", _bench.Output);
        Assert.Equal("2", _bench.Csv("checks.csv").Single()["devices"]);
        Assert.DoesNotContain(Directory.GetFiles(_bench.Store, "*", SearchOption.AllDirectories), f => f.EndsWith(".tmp"));
    }

    [Fact]
    public async Task Several_windows_can_import_at_the_same_time()
    {
        for (var i = 0; i < 12; i++) await _bench.Export($@"in{i % 4}\{i}.ntverify", Good(i));
        var tools = Enumerable.Range(0, 4).Select(i => Task.Run(() => new PackageLibrary(_bench.Store).ImportAsync([_bench.In($"in{i}"), _bench.In("in0")], Token)));
        var results = (await Task.WhenAll(tools)).SelectMany(r => r).ToList();
        Assert.Equal(12, results.Count(r => r.Outcome == ImportOutcome.New));
        Assert.DoesNotContain(results, r => r.Outcome is ImportOutcome.Unusable or ImportOutcome.AnotherCopy);
        Assert.Equal(12, (await new PackageLibrary(_bench.Store).LoadAsync(Token)).Runs.Count);
    }

    // ------------------------------------------------------------------ many

    [Fact]
    public async Task Five_hundred_packages_take_seconds()
    {
        const int count = 500;
        var folder = await WriteManyAsync(_bench.In("in"), count, Token);
        var watch = Stopwatch.StartNew();
        Assert.Equal(ExitCode.Done, await _bench.Run(folder));
        var import = watch.Elapsed;
        Assert.Contains($"New runs: {count}", _bench.Output);
        watch.Restart();
        Assert.Equal(ExitCode.Done, await _bench.Run("report"));
        var report = watch.Elapsed;
        TestContext.Current.TestOutputHelper?.WriteLine($"import with report {import.TotalSeconds:0.0} s, report {report.TotalSeconds:0.0} s, page {new FileInfo(_bench.Report).Length / 1024} kB");
        // About two seconds on an ordinary PC. The limit only finds something that grows with the square of the number.
        Assert.InRange(import.TotalSeconds, 0, 40);
        Assert.InRange(report.TotalSeconds, 0, 40);

        // The tables agree with each other and with what was put in.
        var runs = Many(count).ToList();
        var packages = _bench.Csv("packages.csv");
        Assert.Equal(count, packages.Count);
        Assert.Equal(runs.Count(r => r.Origin == DataOrigin.Simulated), packages.Count(p => p["origin"] == "Simulated"));
        var real = packages.Where(p => p["origin"] == "Real").ToList();
        foreach (var check in _bench.Csv("checks.csv"))
        {
            int N(string column) => int.Parse(check[column], CultureInfo.InvariantCulture);
            Assert.Equal(real.Count, N("packages"));
            Assert.Equal(real.Select(p => p["device"]).Distinct().Count(), N("devices"));
            Assert.Equal(N("devices"), N("ran") + N("no_result"));
            Assert.Equal(N("ran"), N("passed") + N("attention") + N("failed"));
            Assert.Equal(N("no_result"), N("not_supported") + N("permission_denied") + N("not_connected") + N("not_run") + N("needs_confirmation"));
        }
        Assert.Equal(real.Sum(p => int.Parse(p["failed"])), _bench.Csv("problems.csv").Where(p => p["outcome"] == "Failed").Sum(p => int.Parse(p["packages"])));
        Assert.All(_bench.Csv("devices-by-class.csv"), r => Assert.True(r["passed_percent"].Length == 0 || int.Parse(r["ran"]) >= 5 && int.Parse(r["devices"]) >= 5));
    }
}
