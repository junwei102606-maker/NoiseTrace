using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Engine;

namespace NoiseTrace.Verification.Engine;

/// <summary>Timing of a <see cref="VerificationRunner"/>. Tests shorten it.</summary>
public sealed record RunnerOptions
{
    /// <summary>
    /// A check is given up after this time plus <see cref="HangFactor"/> times what it was expected to take. Generous, because a slow disk or a
    /// first look for sensors may take long; waiting for the user does not count.
    /// </summary>
    public double HangSeconds { get; init; } = 90;
    public double HangFactor { get; init; } = 3;
    /// <summary>How long a cancelled check gets to stop before the run goes on without it.</summary>
    public TimeSpan StopTime { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMilliseconds(200);
    public double SampleSeconds { get; init; } = 1;
    public int MaxPerformancePoints { get; init; } = 400;
}

/// <inheritdoc cref="IVerificationRunner"/>
/// <remarks>
/// <para>The run works on the thread pool; nothing of it needs the UI thread. Progress is reported by one loop, never twice at the same time.</para>
/// <para><see cref="IsPaused"/> says that a pause was asked for (state of the button). <see cref="VerificationProgress.IsPaused"/> says that
/// everything really stands still and the microphone is closed, which begins when the measurement that was running has ended.</para>
/// </remarks>
public sealed class VerificationRunner : IVerificationRunner
{
    internal const string NotReachedKey = "verify.run.notReached";

    private readonly ICheck[] _checks;
    private readonly Func<IVerificationHost> _host;
    private readonly IVerificationStore _store;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly RunnerOptions _options;
    private volatile ActiveRun? _run;
    private int _busy;

    /// <param name="checks">All checks, in the order in which they run.</param>
    /// <param name="host">Asked at the start of every run: the real PC or the demo.</param>
    /// <param name="store">Where runs are kept.</param>
    /// <param name="clock">For durations and dates.</param>
    /// <param name="log">Optional.</param>
    /// <param name="options">Optional timing.</param>
    public VerificationRunner(IEnumerable<ICheck> checks, Func<IVerificationHost> host, IVerificationStore store, IClock? clock = null,
        ILogger<VerificationRunner>? log = null, RunnerOptions? options = null)
    {
        _checks = [.. checks];
        if (_checks.GroupBy(c => c.Info.Id).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ArgumentException($"Two checks have the id {twice.Key}.", nameof(checks));
        _host = host;
        _store = store;
        _clock = clock ?? MonotonicClock.Shared;
        _log = log ?? NullLogger<VerificationRunner>.Instance;
        _options = options ?? new RunnerOptions();
    }

    public IReadOnlyList<CheckInfo> Checks => [.. _checks.Select(c => c.Info)];

    public bool IsRunning => Volatile.Read(ref _busy) != 0;

    public bool IsPaused => _run?.PauseWanted ?? false;

    public void Pause() => _run?.Pause();

    public void Resume() => _run?.Resume();

    public IReadOnlyList<CheckInfo> Plan(VerificationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return [.. Selected(request).Select(c => Describe(c, request))];
    }

    private IEnumerable<ICheck> Selected(VerificationRequest request) =>
        _checks.Where(c => request.Mode == VerificationMode.Custom ? request.CheckIds.Contains(c.Info.Id) || IsPartOfChosen(c, request)
            // Phone and test sounds are an offer of the full validation. Whoever does not take it has not left anything undone.
            : c.Info.Modes.Contains(request.Mode) && (request.Mode != VerificationMode.Full || MissingConsent(c.Info, request) is null));

    /// <summary>
    /// The first check of the sound chain finds the volume the user agrees to, and without it nothing is played, so it comes with every other one. A noise test is
    /// one sequence and only makes sense as a whole. The checks of the phone connect it by themselves.
    /// </summary>
    private bool IsPartOfChosen(ICheck check, VerificationRequest request)
    {
        var group = check.Info.Group;
        if (group is not (CheckGroup.SoundChain or CheckGroup.Noise)) return false;
        return (group == CheckGroup.Noise || _checks.First(c => c.Info.Group == group) == check) && _checks.Any(c => c.Info.Group == group && request.CheckIds.Contains(c.Info.Id));
    }

    /// <summary>Where a check was chosen without the agreement it needs, it stays in the plan, takes no time and is reported as not run.</summary>
    private static CheckInfo Describe(ICheck check, VerificationRequest request) =>
        MissingConsent(check.Info, request) is not null ? check.Info with { ExpectedSeconds = 0 }
        : check is IAdjustableCheck a ? check.Info with { ExpectedSeconds = a.ExpectedSeconds(request) } : check.Info;

    public async Task<VerificationRun> RunAsync(VerificationRequest request, IVerificationUser user, IProgress<VerificationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(user);
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new InvalidOperationException("A validation is already running.");
        try
        {
            return await Task.Run(() => RunCoreAsync(request, user, progress, cancellationToken), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _run = null;
            Volatile.Write(ref _busy, 0);
        }
    }

    private async Task<VerificationRun> RunCoreAsync(VerificationRequest request, IVerificationUser user, IProgress<VerificationProgress>? progress, CancellationToken cancellation)
    {
        var host = _host();
        var checks = Selected(request).ToArray();
        var plan = checks.Select(c => Describe(c, request)).ToArray();
        var time = new TimeEstimate(plan, Learned(host.Origin, checks));
        var sampler = new PerformanceSampler(_options.SampleSeconds, _options.MaxPerformancePoints);
        var run = new ActiveRun(request, host, user, _store, _clock, sampler, _log);
        var id = Guid.NewGuid();
        TemporaryFolder? folder = null;
        try
        {
            folder = TemporaryFolder.Create(host.TemporaryDirectory, id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("No folder for temporary files: {Error}", ErrorText.Of(e)); // the checks that need it will say so
        }
        run.Begin(new VerificationRun
        {
            Id = id, Mode = request.Mode, StartedUtc = _clock.UtcNow, AppVersion = AppInfo.Version, Origin = host.Origin,
            Checks = [.. plan.Select(c => Unrun(c, CheckOutcome.NotRun, NotReachedKey, host.Origin))],
        }, folder?.FullPath ?? Path.Combine(host.TemporaryDirectory, TemporaryFolder.Prefix + id.ToString("N")));
        _run = run;
        _log.LogInformation("Validation started: {Mode}, {Count} checks, {Origin}", request.Mode, plan.Length, host.Origin);

        using var stopDisplay = new CancellationTokenSource();
        var display = DisplayAsync(run, plan, time, sampler, progress, stopDisplay.Token);
        try
        {
            await ReadFactsAsync(run, cancellation).ConfigureAwait(false);
            run.Save();
            for (var i = 0; i < checks.Length && !cancellation.IsCancellationRequested; i++)
            {
                try
                {
                    await run.WaitWhilePausedAsync(cancellation).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                run.BeginCheck(plan[i]);
                var result = await RunCheckAsync(checks[i], plan[i], run, cancellation).ConfigureAwait(false);
                var seconds = run.Worked;
                run.EndCheck();
                time.Finished(i, seconds, measured: result.Outcome is CheckOutcome.Passed or CheckOutcome.Attention or CheckOutcome.Failed);
                run.Change(r => r with { Checks = [.. r.Checks.Select(c => c.Id == result.Id ? result with { Seconds = Math.Round(seconds, 2) } : c)] });
                _log.LogInformation("{Check}: {Outcome} in {Seconds:0.0} s", result.Id, result.Outcome, seconds);
            }
            // Sensors may have been found, and permissions given, while the checks were running.
            if (!cancellation.IsCancellationRequested) await ReadFactsAsync(run, cancellation).ConfigureAwait(false);
        }
        finally
        {
            await run.CloseSharedAsync().ConfigureAwait(false);
            await run.ReturnAudioAsync().ConfigureAwait(false);
            folder?.Dispose();
            sampler.Tick(run.Elapsed, null, now: true);
            await stopDisplay.CancelAsync().ConfigureAwait(false);
            await display.ConfigureAwait(false);
        }

        run.Change(r =>
        {
            var open = cancellation.IsCancellationRequested && r.Checks.Any(c => c.Summary.Key is NotReachedKey or CancelledKey);
            return r with
            {
                Cancelled = open,
                Seconds = Math.Max(0.001, Math.Round(run.Elapsed, 2)),
                Checks = open ? [.. r.Checks.Select(c => c.Summary.Key == NotReachedKey ? c with { Summary = new LocalizedText(CancelledKey) } : c)] : r.Checks,
            };
        });
        var finished = run.Run;
        Publish(progress, Snapshot(run, plan, time, sampler) with { Fraction = 1, SecondsLeft = 0, Finished = finished.Checks });
        _log.LogInformation("Validation {State} after {Seconds:0} s: {Overall}", finished.Cancelled ? "cancelled" : "finished", finished.Seconds, finished.Overall);
        return finished;
    }

    // ------------------------------------------------------------------ one check

    private const string CancelledKey = "verify.run.cancelled";

    private async Task<CheckResult> RunCheckAsync(ICheck check, CheckInfo info, ActiveRun run, CancellationToken cancellation)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var token = stop.Token;
        var context = new RunContext(run, info);
        var limit = _options.HangSeconds + _options.HangFactor * info.ExpectedSeconds;
        var work = Task.Run(async () => await MissingAsync(info, run, token).ConfigureAwait(false) ?? await check.RunAsync(context, token).ConfigureAwait(false), CancellationToken.None);
        var hangs = false;
        while (!work.IsCompleted && !cancellation.IsCancellationRequested && !hangs)
        {
            await Task.WhenAny(work, Task.Delay(100, cancellation)).ConfigureAwait(false);
            hangs = !work.IsCompleted && run.Worked > limit;
        }
        if (!work.IsCompleted)
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAny(work, Task.Delay(_options.StopTime, CancellationToken.None)).ConfigureAwait(false);
        }
        context.Close();
        var origin = run.Host.Origin;
        if (!work.IsCompleted)
        {
            _log.LogError("{Check} does not stop and is left behind", info.Id);
            _ = work.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
        // A check that ends normally closes its microphone; after an error it may be open still.
        if (!work.IsCompletedSuccessfully) await run.CloseSharedAsync(info.Id).ConfigureAwait(false);

        if (cancellation.IsCancellationRequested && !work.IsCompletedSuccessfully) return Unrun(info, CheckOutcome.NotRun, CancelledKey, origin);
        if (hangs && !work.IsCompletedSuccessfully)
            return Unrun(info, CheckOutcome.Failed, "verify.run.hung", origin) with { Error = ErrorText.Of(new TimeoutException()), Advice = [new("verify.do.restart")] };
        try
        {
            var result = await work.ConfigureAwait(false);
            // One simulated part makes the whole result a simulated one, whatever the check says.
            return result with { Id = info.Id, Group = info.Group, Origin = origin == DataOrigin.Simulated ? origin : result.Origin };
        }
        catch (Exception e)
        {
            var error = ErrorText.Of(e);
            _log.LogWarning("{Check} failed: {Error}", info.Id, error);
            var (cause, advice) = ErrorText.Explain(e);
            return Unrun(info, CheckOutcome.Failed, "verify.run.error", origin) with
            {
                Error = error, Causes = cause is null ? [] : [cause], Advice = [advice ?? new("verify.do.restart")],
            };
        }
    }

    private static CheckResult Unrun(CheckInfo info, CheckOutcome outcome, string text, DataOrigin origin) =>
        new() { Id = info.Id, Group = info.Group, Outcome = outcome, Summary = new LocalizedText(text), Origin = origin };

    /// <summary>Test sounds need a yes for exactly that; the phone was agreed to by choosing its mode or its check.</summary>
    private static string? MissingConsent(CheckInfo info, VerificationRequest request) =>
        info.Needs.HasFlag(CheckNeeds.Speaker) && !request.WithTestSounds ? "verify.run.noSoundConsent"
        : info.Needs.HasFlag(CheckNeeds.Phone) && !request.WithPhone && request.Mode is not (VerificationMode.Phone or VerificationMode.Custom) ? "verify.run.noPhoneConsent"
        : null;

    /// <summary>The result of a check that cannot run here, or null when everything it needs is there.</summary>
    private static async Task<CheckResult?> MissingAsync(CheckInfo info, ActiveRun run, CancellationToken cancellation)
    {
        var origin = run.Host.Origin;
        if (MissingConsent(info, run.Request) is { } consent) return Unrun(info, CheckOutcome.NotRun, consent, origin);
        if (info.Needs.HasFlag(CheckNeeds.Speaker) && run.Host.Speaker?.GetDefault() is null)
            return Unrun(info, CheckOutcome.NotConnected, "verify.run.noSpeaker", origin) with { Advice = [new("verify.do.connectSpeaker")] };
        if (!info.Needs.HasFlag(CheckNeeds.Microphone)) return null;
        if (run.Host.AudioDevices.MicrophoneAccessAllowed == Tristate.No)
            return Unrun(info, CheckOutcome.PermissionDenied, "verify.run.micDenied", origin) with { Advice = [new("verify.do.allowMicrophone")] };
        if (Microphones.Choose(run.Host.AudioDevices, run.Request.MicrophoneId) is null)
            return Unrun(info, CheckOutcome.NotConnected, run.Request.MicrophoneId is null ? "verify.run.noMicrophone" : "verify.run.microphoneGone", origin) with { Advice = [new("verify.do.connectMicrophone")] };
        if (!await run.BorrowAudioAsync(cancellation).ConfigureAwait(false))
            return Unrun(info, CheckOutcome.NotRun, "verify.run.recording", origin) with { Advice = [new("verify.do.stopRecording")] };
        return null;
    }

    private async Task ReadFactsAsync(ActiveRun run, CancellationToken cancellation)
    {
        try
        {
            // Windows can take its time to answer for a wedged sound driver; the facts are not worth waiting long.
            var facts = await Task.Run(() => SystemFactsReader.Read(run.Host), cancellation).WaitAsync(TimeSpan.FromSeconds(10), cancellation).ConfigureAwait(false);
            run.Change(r => r with { System = facts });
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            _log.LogWarning("The description of the PC could not be read completely: {Error}", ErrorText.Of(e));
        }
    }

    // ------------------------------------------------------------------ the display

    private async Task DisplayAsync(ActiveRun run, CheckInfo[] plan, TimeEstimate time, PerformanceSampler sampler, IProgress<VerificationProgress>? progress, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                sampler.Tick(run.Elapsed, run.Get<AudioMonitor>(RunKeys.Monitor));
                Publish(progress, Snapshot(run, plan, time, sampler));
                await run.WaitForSignalAsync(_options.ProgressInterval, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                _log.LogWarning("Progress could not be shown: {Error}", ErrorText.Of(e));
                await Task.Delay(_options.ProgressInterval, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static VerificationProgress Snapshot(ActiveRun run, CheckInfo[] plan, TimeEstimate time, PerformanceSampler sampler)
    {
        var state = run.Run;
        var current = run.Current;
        var (fraction, left) = time.Now(current is null ? -1 : Array.FindIndex(plan, c => c.Id == current.Id), run.Worked, run.Fraction);
        var halted = run.IsHalted;
        return new VerificationProgress
        {
            Plan = plan,
            Finished = [.. state.Checks.Where(c => c.Summary.Key != NotReachedKey)],
            Current = current,
            Activity = halted ? new("verify.run.paused") : run.PauseWanted ? new("verify.run.pausing") : run.Activity,
            Fraction = fraction,
            SecondsLeft = left,
            IsPaused = halted,
            Performance = sampler.Latest,
            LevelDb = run.LevelDb,
        };
    }

    private void Publish(IProgress<VerificationProgress>? progress, VerificationProgress state)
    {
        try
        {
            progress?.Report(state);
        }
        catch (Exception e)
        {
            _log.LogWarning("Progress could not be shown: {Error}", ErrorText.Of(e));
        }
    }

    /// <summary>How long each check took on this PC before: the median of the last runs.</summary>
    private Dictionary<string, double> Learned(DataOrigin origin, ICheck[] checks)
    {
        try
        {
            var fixedLength = checks.Where(c => c is not IAdjustableCheck).Select(c => c.Info.Id).ToHashSet();
            return _store.List().Where(r => r.Origin == origin && !r.Interrupted).Take(8).SelectMany(r => r.Checks)
                .Where(c => fixedLength.Contains(c.Id) && c.Seconds > 0 && c.Outcome is CheckOutcome.Passed or CheckOutcome.Attention)
                .GroupBy(c => c.Id).ToDictionary(g => g.Key, g => Numbers.Median(g.Select(c => c.Seconds)));
        }
        catch (Exception e)
        {
            _log.LogInformation("No earlier times: {Error}", ErrorText.Of(e));
            return [];
        }
    }
}

/// <summary>
/// Remaining time. Starts with what each check is expected to take, or took on this PC before; while the run goes on, checks without a history
/// are corrected by how fast the finished ones were.
/// </summary>
internal sealed class TimeEstimate
{
    private readonly Lock _gate = new();
    private readonly double[] _expected;
    private readonly bool[] _known, _done;
    private double _planned = 5, _measured = 5; // a small weight for "as expected", so that one fast check does not turn everything around
    private double _shown;

    public TimeEstimate(IReadOnlyList<CheckInfo> plan, IReadOnlyDictionary<string, double> learned)
    {
        _known = [.. plan.Select(c => learned.ContainsKey(c.Id))];
        _expected = [.. plan.Select(c => c.ExpectedSeconds > 0 ? learned.GetValueOrDefault(c.Id, c.ExpectedSeconds) : 0)];
        _done = new bool[_expected.Length];
    }

    public void Finished(int index, double seconds, bool measured)
    {
        lock (_gate)
        {
            _done[index] = true;
            if (!measured || _known[index]) return;
            _planned += _expected[index];
            _measured += seconds;
        }
    }

    /// <summary>Share that is done, which never goes back, and the seconds left.</summary>
    public (double Fraction, double SecondsLeft) Now(int current, double worked, double fraction)
    {
        lock (_gate)
        {
            var factor = Math.Clamp(_measured / _planned, 0.3, 3);
            double left = 0, done = 0;
            for (var i = 0; i < _expected.Length; i++)
            {
                var whole = _expected[i] * (_known[i] ? 1 : factor);
                if (_done[i])
                {
                    done += whole;
                }
                else if (i == current)
                {
                    // The further the check is, the more its own speed counts.
                    var length = fraction > 0.02 ? (1 - fraction) * whole + fraction * (worked / fraction) : Math.Max(whole, worked);
                    var part = fraction > 0.02 ? fraction : length > 0 ? Math.Min(0.95, worked / length) : 0;
                    done += part * length;
                    left += (1 - part) * length;
                }
                else
                {
                    left += whole;
                }
            }
            _shown = Math.Max(_shown, done + left > 0 ? done / (done + left) : 0);
            return (Math.Clamp(_shown, 0, 1), left);
        }
    }
}
