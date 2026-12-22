using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Verification;

/// <summary>What is to be done.</summary>
public sealed record VerificationRequest
{
    public required VerificationMode Mode { get; init; }
    /// <summary>For <see cref="VerificationMode.Custom"/>: ids of the chosen checks.</summary>
    public IReadOnlyList<string> CheckIds { get; init; } = [];
    /// <summary>Length of the continuous recording of the full validation, seconds. With ten minutes the whole validation takes about a quarter of an hour.</summary>
    public double ContinuousSeconds { get; init; } = 600;
    /// <summary>Null follows the default microphone of Windows.</summary>
    public string? MicrophoneId { get; init; }
    /// <summary>The user agreed to check the phone as well.</summary>
    public bool WithPhone { get; init; }
    /// <summary>The user agreed to soft test sounds from the loudspeakers.</summary>
    public bool WithTestSounds { get; init; }
    public NoiseSuspicion Suspicion { get; init; }
    public string CustomSuspicion { get; init; } = "";
    /// <summary>Repetitions of a noise test.</summary>
    public int Rounds { get; init; } = 2;
    /// <summary>The user wants to keep the sound of a noise test on this PC. Never set by default.</summary>
    public bool KeepAudio { get; init; }
}

public enum PromptKind
{
    /// <summary>"Do this, then continue."</summary>
    Instruction,
    /// <summary>One of <see cref="VerificationPrompt.Options"/>.</summary>
    Choice,
    /// <summary>Tells something and goes on by itself after <see cref="VerificationPrompt.Seconds"/>.</summary>
    Countdown,
    /// <summary>A <see cref="UserFeedback"/> is wanted; <see cref="VerificationPrompt.Diagnosis"/> says about what.</summary>
    Feedback,
}

public sealed record PromptOption(string Id, LocalizedText Text);

/// <summary>Something the user has to do or to say. Plain words, one step at a time.</summary>
public sealed record VerificationPrompt
{
    public required string Id { get; init; }
    public required PromptKind Kind { get; init; }
    public required LocalizedText Title { get; init; }
    public required LocalizedText Text { get; init; }
    public IReadOnlyList<PromptOption> Options { get; init; } = [];
    public bool CanSkip { get; init; } = true;
    public double Seconds { get; init; }
    /// <summary>The check goes on by itself as soon as it notices that the step has been done (a device was unplugged, the load rose).</summary>
    public bool DetectsItself { get; init; }
    /// <summary>For <see cref="PromptKind.Feedback"/>: what NoiseTrace concluded.</summary>
    public DiagnosisFacts? Diagnosis { get; init; }
}

public sealed record PromptReply
{
    public static PromptReply Continue { get; } = new();
    public static PromptReply Skip { get; } = new() { Skipped = true };
    public bool Skipped { get; init; }
    public string? OptionId { get; init; }
    public UserFeedback? Feedback { get; init; }
}

/// <summary>The person in front of the PC, as seen by a running check.</summary>
public interface IVerificationUser
{
    /// <summary>
    /// Shows a prompt until it is answered. The token is cancelled when the run ends or when the check has noticed by itself that the step was done;
    /// the prompt has to disappear then.
    /// </summary>
    Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken);
}

/// <summary>State of a run for the display, several times per second.</summary>
public sealed record VerificationProgress
{
    /// <summary>All planned checks with what is known about each so far, in order.</summary>
    public required IReadOnlyList<CheckInfo> Plan { get; init; }
    public required IReadOnlyList<CheckResult> Finished { get; init; }
    /// <summary>The check that is running, or null between two of them.</summary>
    public CheckInfo? Current { get; init; }
    /// <summary>What it is doing right now, or null.</summary>
    public LocalizedText? Activity { get; init; }
    /// <summary>0..1 over the whole run.</summary>
    public double Fraction { get; init; }
    public double SecondsLeft { get; init; }
    public bool IsPaused { get; init; }
    public PerformancePoint? Performance { get; init; }
    /// <summary>Level of the microphone in use, dBFS; NaN when none is listened to. The user can always see when sound is taken in.</summary>
    public double LevelDb { get; init; } = double.NaN;
}

/// <summary>
/// Runs checks one after the other. One run at a time. A check that throws becomes a <see cref="CheckOutcome.Failed"/> result and the run goes on. A
/// cancelled run stops recording, closes devices and connections and deletes its temporary files before the task completes.
/// </summary>
public interface IVerificationRunner
{
    /// <summary>Everything there is.</summary>
    IReadOnlyList<CheckInfo> Checks { get; }
    /// <summary>What a request would run, in order, with expected times.</summary>
    IReadOnlyList<CheckInfo> Plan(VerificationRequest request);
    bool IsRunning { get; }
    bool IsPaused { get; }

    /// <summary>
    /// Returns the finished or cancelled run after it has been stored; cancelling does not throw. Progress may arrive on any thread.
    /// </summary>
    Task<VerificationRun> RunAsync(VerificationRequest request, IVerificationUser user, IProgress<VerificationProgress>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Stops after the current measurement; the microphone is closed while paused.</summary>
    void Pause();
    void Resume();
}

/// <summary>What the checks work with. The demo and the tests supply a simulated one.</summary>
public interface IVerificationHost
{
    DataOrigin Origin { get; }
    IAudioDeviceService AudioDevices { get; }
    IHardwareMonitor Hardware { get; }
    /// <summary>The library of the user. Checks delete what they put into it; only the recording of a noise test stays.</summary>
    ISessionStore Sessions { get; }
    ISpeakerOutput? Speaker { get; }
    IClock Clock { get; }
    /// <summary>Own folder for temporary files of this run; removed afterwards, also after a crash at the next start.</summary>
    string TemporaryDirectory { get; }
    /// <summary>
    /// Asks the rest of the app to let go of the microphone (live monitor, recording) and gives it back afterwards. Null when the user has a
    /// recording running and it must not be disturbed.
    /// </summary>
    Task<IAsyncDisposable?> BorrowAudioAsync(CancellationToken cancellationToken);
}

/// <summary>Runs kept on this PC.</summary>
public interface IVerificationStore
{
    /// <summary>Raised on any thread when a run was added, changed or removed.</summary>
    event Action? Changed;
    /// <summary>Newest first. Damaged files are left out and reported through <see cref="Damaged"/>.</summary>
    IReadOnlyList<VerificationRun> List();
    int Damaged { get; }
    VerificationRun? Get(Guid id);
    /// <summary>Adds or replaces. A running check saves after every step, so that a crash loses at most one.</summary>
    void Save(VerificationRun run);
    void Delete(Guid id);
    /// <summary>Marks runs that were cut off as interrupted. Called once at the start.</summary>
    IReadOnlyList<VerificationRun> RecoverInterrupted();
}

/// <summary>What the user allows to go into a package.</summary>
public sealed record PackageOptions
{
    /// <summary>Processor and graphics card models.</summary>
    public bool HardwareNames { get; init; } = true;
    /// <summary>Names of microphones, loudspeakers and the phone.</summary>
    public bool DeviceNames { get; init; }
    /// <summary>What the user wrote, after names and paths were removed from it.</summary>
    public bool Notes { get; init; } = true;
    /// <summary>The sound of the noise test, if it was kept. Off unless the user switches it on for this one export.</summary>
    public bool Audio { get; init; }
}

/// <summary>One line of the preview before an export.</summary>
/// <param name="Name">What it is.</param>
/// <param name="Value">What exactly will be written, shortened when long.</param>
/// <param name="Included">False for what is deliberately left out.</param>
public sealed record PackagePreviewLine(LocalizedText Name, LocalizedText Value, bool Included);

public sealed record PackagePreview
{
    public required IReadOnlyList<PackagePreviewLine> Lines { get; init; }
    /// <summary>The complete text of the package as it will be written, for those who want to read all of it.</summary>
    public required string Json { get; init; }
    public long ApproximateBytes { get; init; }
}

public enum PackageProblem
{
    None,
    NotAPackage,
    Damaged,
    /// <summary>Written by a newer version whose format this one does not know.</summary>
    TooNew,
    TooLarge,
}

public sealed record PackageContent
{
    public PackageProblem Problem { get; init; }
    public string? Detail { get; init; }
    public VerificationRun? Run { get; init; }
    /// <summary>Fingerprint of the measured content; the same run exported twice has the same one.</summary>
    public string Fingerprint { get; init; } = "";
    public bool HasAudio { get; init; }
}

/// <summary>Writes and reads <c>.ntverify</c> files (docs/VERIFY_FORMAT.md).</summary>
public interface IVerificationPackages
{
    PackagePreview Preview(VerificationRun run, PackageOptions options);
    /// <summary>Writes to a temporary file first; a failed or cancelled export leaves nothing behind.</summary>
    Task ExportAsync(VerificationRun run, PackageOptions options, string path, CancellationToken cancellationToken = default);
    /// <summary>Never throws for a bad file; <see cref="PackageContent.Problem"/> says what is wrong.</summary>
    Task<PackageContent> ReadAsync(string path, CancellationToken cancellationToken = default);
}
