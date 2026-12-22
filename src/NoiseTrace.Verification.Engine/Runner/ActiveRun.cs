using Microsoft.Extensions.Logging;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Engine;

namespace NoiseTrace.Verification.Engine;

/// <summary>Names of what checks leave for each other and for the runner.</summary>
public static class RunKeys
{
    /// <summary>
    /// The <see cref="AudioMonitor"/> in use. The runner reads lost blocks and interruptions from it and closes it when a check does not. Checks
    /// that open a microphone through an <see cref="AudioMonitor"/> should set it.
    /// </summary>
    public const string Monitor = "audio.monitor";
}

/// <summary>A check whose length depends on what the user chose.</summary>
public interface IAdjustableCheck : ICheck
{
    double ExpectedSeconds(VerificationRequest request);
}

/// <summary>State of the run that is going on: shared by the runner, the display and the running check.</summary>
internal sealed class ActiveRun(VerificationRequest request, IVerificationHost host, IVerificationUser user, IVerificationStore store, IClock clock, PerformanceSampler sampler, ILogger log)
{
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _asking = new(1, 1);
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly SemaphoreSlim _borrowing = new(1, 1);
    private readonly Dictionary<string, (object Value, string Owner)> _bag = [];
    private VerificationRun _run = null!;
    private TaskCompletionSource? _pause;
    private IAsyncDisposable? _loan;
    private int _waiting;
    private double _worked, _since = double.NaN;
    private bool _halted;

    public VerificationRequest Request => request;
    /// <summary>As the checks see it. Set by <see cref="Begin"/>.</summary>
    public IVerificationHost Host { get; private set; } = null!;
    public double Started { get; } = clock.Now;
    public double Elapsed => clock.Now - Started;

    // What the display shows. Written by the running check, read by the display loop.
    public CheckInfo? Current { get; private set; }
    public LocalizedText? Activity { get; private set; }
    public double Fraction { get; private set; }
    public double LevelDb { get; private set; } = double.NaN;

    /// <summary>The user wants a pause; it begins with the end of the measurement.</summary>
    public bool PauseWanted { get { lock (_gate) return _pause is not null; } }
    /// <summary>Everything stands still and the microphone is closed.</summary>
    public bool IsHalted { get { lock (_gate) return _halted; } }

    public VerificationRun Run
    {
        get { lock (_gate) return _run with { Performance = sampler.Points }; }
    }

    public void Begin(VerificationRun run, string temporaryDirectory)
    {
        lock (_gate) _run = run;
        Host = new RunHost(this, host, temporaryDirectory);
    }

    // ------------------------------------------------------------------ the run

    public void Change(Func<VerificationRun, VerificationRun> change)
    {
        lock (_gate) _run = change(_run);
        Save();
    }

    /// <summary>A run that cannot be stored (disk full) still goes on: its results are shown, and the storage checks say what is wrong.</summary>
    public void Save()
    {
        try
        {
            store.Save(Run);
        }
        catch (Exception e)
        {
            log.LogWarning("The validation could not be stored: {Error}", ErrorText.Of(e));
        }
    }

    // ------------------------------------------------------------------ the check

    public void BeginCheck(CheckInfo info)
    {
        lock (_gate)
        {
            (Current, Activity, Fraction, LevelDb) = (info, null, 0, double.NaN);
            (_worked, _since) = (0, _waiting > 0 ? double.NaN : clock.Now);
        }
        Signal();
    }

    public void EndCheck()
    {
        lock (_gate) (Current, Activity, Fraction, LevelDb) = (null, null, 0, double.NaN);
        Signal();
    }

    public void Report(double fraction, LocalizedText? activity, double levelDb)
    {
        lock (_gate)
        {
            if (double.IsFinite(fraction)) Fraction = Math.Clamp(fraction, 0, 1);
            if (activity is not null) Activity = activity;
            LevelDb = levelDb;
        }
    }

    /// <summary>Seconds the current check has worked, without waiting for the user.</summary>
    public double Worked
    {
        get { lock (_gate) return _worked + (double.IsNaN(_since) ? 0 : clock.Now - _since); }
    }

    private void BeginWait()
    {
        lock (_gate)
        {
            if (_waiting++ > 0 || double.IsNaN(_since)) return;
            _worked += clock.Now - _since;
            _since = double.NaN;
        }
    }

    private void EndWait()
    {
        lock (_gate)
            if (--_waiting == 0) _since = clock.Now;
    }

    // ------------------------------------------------------------------ the user

    public async Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken)
    {
        BeginWait();
        try
        {
            await _asking.WaitAsync(cancellationToken).ConfigureAwait(false); // one question at a time
            try
            {
                // Also when the page behind the prompt is slow to notice the cancellation.
                return await user.AskAsync(prompt, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _asking.Release();
            }
        }
        finally
        {
            EndWait();
        }
    }

    public void Pause()
    {
        lock (_gate) _pause ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Signal();
    }

    public void Resume()
    {
        lock (_gate)
        {
            _pause?.TrySetResult();
            _pause = null;
        }
        Signal();
    }

    public async Task WaitWhilePausedAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        while (true)
        {
            Task resumed;
            lock (_gate)
            {
                if (_pause is null) return;
                resumed = _pause.Task;
                _halted = true;
            }
            Signal();
            BeginWait();
            try
            {
                await resumed.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                EndWait();
                lock (_gate) _halted = false;
                Signal();
            }
        }
    }

    // ------------------------------------------------------------------ what checks share

    public T? Get<T>(string key) where T : class
    {
        lock (_gate) return _bag.TryGetValue(key, out var entry) ? entry.Value as T : null;
    }

    public void Set(string key, object value, string owner)
    {
        lock (_gate) _bag[key] = (value, owner);
    }

    /// <summary>Closes what checks have left open, newest first. With an owner only what that check has left.</summary>
    public async Task CloseSharedAsync(string? owner = null)
    {
        List<object> values;
        lock (_gate)
        {
            var mine = _bag.Where(e => owner is null || e.Value.Owner == owner).ToList();
            foreach (var entry in mine) _bag.Remove(entry.Key);
            values = [.. mine.Select(e => e.Value.Value).Reverse()];
        }
        foreach (var value in values) await CloseAsync(value).ConfigureAwait(false);
    }

    public async Task CloseAsync(object value)
    {
        try
        {
            // A wedged driver must not keep the whole run from ending.
            if (value is IAsyncDisposable a) await Task.Run(async () => await a.DisposeAsync().ConfigureAwait(false)).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            else if (value is IDisposable d) d.Dispose();
        }
        catch (Exception e)
        {
            log.LogWarning("{Type} did not close cleanly: {Error}", value.GetType().Name, ErrorText.Of(e));
        }
    }

    // ------------------------------------------------------------------ the microphone

    /// <summary>
    /// Takes the microphone over from the rest of the app and keeps it until the end of the run, so that the live display does not switch on
    /// and off between two checks. False while a recording of the user is running; the next check asks again.
    /// </summary>
    public async Task<bool> BorrowAudioAsync(CancellationToken cancellationToken)
    {
        await _borrowing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return (_loan ??= await host.BorrowAudioAsync(cancellationToken).ConfigureAwait(false)) is not null;
        }
        finally
        {
            _borrowing.Release();
        }
    }

    public async Task ReturnAudioAsync()
    {
        if (Interlocked.Exchange(ref _loan, null) is { } loan) await CloseAsync(loan).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ the display loop

    /// <summary>Lets the display loop show a change at once.</summary>
    public void Signal()
    {
        if (_signal.CurrentCount > 0) return;
        try { _signal.Release(); }
        catch (SemaphoreFullException) { }
    }

    public Task WaitForSignalAsync(TimeSpan timeout, CancellationToken cancellationToken) => _signal.WaitAsync(timeout, cancellationToken);

    /// <summary>The host as checks see it: with a temporary folder for this run, and with a microphone that has been borrowed already.</summary>
    private sealed class RunHost(ActiveRun run, IVerificationHost host, string temporaryDirectory) : IVerificationHost
    {
        public DataOrigin Origin => host.Origin;
        public IAudioDeviceService AudioDevices => host.AudioDevices;
        public IHardwareMonitor Hardware => host.Hardware;
        public ISessionStore Sessions => host.Sessions;
        public ISpeakerOutput? Speaker => host.Speaker;
        public IClock Clock => host.Clock;
        public string TemporaryDirectory => temporaryDirectory;
        public async Task<IAsyncDisposable?> BorrowAudioAsync(CancellationToken cancellationToken) =>
            await run.BorrowAudioAsync(cancellationToken).ConfigureAwait(false) ? Nothing.Instance : null;
    }

    private sealed class Nothing : IAsyncDisposable
    {
        public static readonly Nothing Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>What one check sees. After the check has been given up, whatever it still says has no effect.</summary>
internal sealed class RunContext(ActiveRun run, CheckInfo info) : CheckContext
{
    private volatile bool _closed;

    public override VerificationRequest Request => run.Request;
    public override IVerificationHost Host => run.Host;
    public override VerificationRun Run => run.Run;
    public void Close() => _closed = true;

    public override Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken) =>
        _closed ? throw new OperationCanceledException() : run.AskAsync(prompt, cancellationToken);

    public override void Report(double fraction, LocalizedText? activity = null, double levelDb = double.NaN)
    {
        if (!_closed) run.Report(fraction, activity, levelDb);
    }

    public override Task WaitWhilePausedAsync(CancellationToken cancellationToken) =>
        _closed ? throw new OperationCanceledException() : run.WaitWhilePausedAsync(cancellationToken);

    public override void Update(Func<VerificationRun, VerificationRun> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!_closed) run.Change(change);
    }

    public override T? Get<T>(string key) where T : class => run.Get<T>(key);

    public override void Set(string key, object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (_closed) _ = run.CloseAsync(value); // opened too late: nobody else would close it
        else run.Set(key, value, info.Id);
    }
}
