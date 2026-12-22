using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Verification;

namespace NoiseTrace.App.Services;

/// <summary>A question of a running check, open until it is answered or until the check has noticed the answer by itself.</summary>
public sealed class PendingPrompt(VerificationPrompt prompt)
{
    private readonly TaskCompletionSource<PromptReply> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public VerificationPrompt Prompt { get; } = prompt;
    public DateTime ShownUtc { get; } = DateTime.UtcNow;
    internal Task<PromptReply> Answer => _answer.Task;
    public void Reply(PromptReply reply) => _answer.TrySetResult(reply);
    internal void Withdraw(CancellationToken cancellationToken) => _answer.TrySetCanceled(cancellationToken);
}

/// <summary>
/// The run of the validation centre as the window sees it. It belongs to no page, so it goes on wherever the user is. Everything here is
/// used on the UI thread, except <see cref="AskAsync"/>, which the checks call from theirs.
/// </summary>
public sealed partial class VerificationService : ObservableObject, IVerificationUser, IAsyncDisposable
{
    private readonly AppVerificationHost _host;
    private readonly IDialogService _dialogs;
    private readonly ILogger _log;
    private readonly List<PendingPrompt> _prompts = [];
    private CancellationTokenSource? _cancel;
    private Task _run = Task.CompletedTask;
    private Relay? _relay;

    public VerificationService(IVerificationRunner runner, AppVerificationHost host, IDialogService dialogs, ILogger<VerificationService> log)
    {
        Runner = runner;
        _host = host;
        _dialogs = dialogs;
        _log = log;
        Loc.Current.LanguageChanged += () => OnPropertyChanged(nameof(SignText));
    }

    public IVerificationRunner Runner { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMicrophoneOpen), nameof(SignText))] public partial bool IsRunning { get; private set; }
    /// <summary>The user wants to end it; the current check is closing its devices.</summary>
    [ObservableProperty] public partial bool IsStopping { get; private set; }
    /// <summary>The user wants a pause; it begins when the current measurement is finished.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SignText))] public partial bool WantsPause { get; private set; }
    [ObservableProperty] public partial VerificationRequest? Request { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMicrophoneOpen), nameof(IsPaused), nameof(SignText))] public partial VerificationProgress? Progress { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SignText), nameof(NeedsUser))] public partial PendingPrompt? Prompt { get; private set; }

    /// <summary>Whether the checks take in sound at this moment. The user can always see it, on every page.</summary>
    public bool IsMicrophoneOpen => IsRunning && Progress is { } p && double.IsFinite(p.LevelDb);
    public bool IsPaused => Progress?.IsPaused == true;
    public bool NeedsUser => Prompt is { Prompt.Kind: not PromptKind.Countdown };
    /// <summary>For the sign in the top bar.</summary>
    public string SignText => NeedsUser ? Loc.T("verifyview.sign.asks") : WantsPause || IsPaused ? Loc.T("verifyview.sign.paused")
        : Loc.T("verifyview.sign", (int)(100 * Math.Clamp(Progress?.Fraction ?? 0, 0, 1)));

    /// <summary>Raised when a run has ended, however it did. The run has been stored.</summary>
    public event Action<VerificationRun>? Finished;

    /// <summary>Carries out a request.</summary>
    /// <returns>False when nothing came of it; the user has been told why.</returns>
    public async Task<bool> StartAsync(VerificationRequest request)
    {
        if (IsRunning) return false;
        // Taken before anything is awaited: a second click must not start a second run.
        (Request, Progress, IsStopping, WantsPause, IsRunning) = (request, null, false, false, true);
        using var cancel = _cancel = new CancellationTokenSource();
        VerificationRun? finished = null;
        try
        {
            await using var microphone = await _host.BorrowAudioAsync(cancel.Token);
            if (microphone is null)
            {
                _dialogs.Toast(Loc.T("verifyview.recording"), StatusKind.Attention);
                return false;
            }
            var relay = _relay = new Relay(this);
            var run = Task.Run(() => Runner.RunAsync(request, this, relay, cancel.Token));
            _run = run;
            finished = await run;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception e)
        {
            _log.LogError(e, "The validation ended unexpectedly");
            _ = _dialogs.ShowErrorAsync(Loc.T("verifyview.broken"), Loc.T("verifyview.broken.text"), $"{e.GetType().Name}: {e.Message}");
        }
        finally
        {
            (_cancel, _relay) = (null, null);
            _prompts.Clear();
            (Prompt, IsRunning, IsStopping, WantsPause) = (null, false, false, false);
        }
        if (finished is not null) Finished?.Invoke(finished);
        return finished is not null;
    }

    [RelayCommand]
    private void Pause()
    {
        if (!IsRunning || WantsPause) return;
        WantsPause = true;
        Runner.Pause();
    }

    [RelayCommand]
    private void Resume()
    {
        if (!WantsPause) return;
        WantsPause = false;
        Runner.Resume();
    }

    /// <summary>Ends the run. Checks that are finished keep their results.</summary>
    public void Cancel()
    {
        if (!IsRunning || IsStopping) return;
        IsStopping = true;
        _cancel?.Cancel();
    }

    // ------------------------------------------------------------------ called by the checks, from any thread

    /// <inheritdoc />
    /// <remarks>When the token is cancelled the question disappears and the task ends as cancelled.</remarks>
    public Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled<PromptReply>(cancellationToken);
        var pending = new PendingPrompt(prompt);
        var withdrawal = cancellationToken.Register(() => pending.Withdraw(cancellationToken));
        if (prompt.Kind == PromptKind.Countdown)
            _ = Task.Delay(TimeSpan.FromSeconds(Math.Max(0, prompt.Seconds)), cancellationToken)
                .ContinueWith(_ => pending.Reply(PromptReply.Continue), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        Dispatcher.UIThread.Post(() =>
        {
            if (pending.Answer.IsCompleted || !IsRunning) return;
            _prompts.Add(pending);
            Prompt = _prompts[0];
        });
        _ = pending.Answer.ContinueWith(_ =>
        {
            withdrawal.Dispose();
            Dispatcher.UIThread.Post(() =>
            {
                _prompts.Remove(pending);
                Prompt = _prompts.FirstOrDefault();
            });
        }, TaskScheduler.Default);
        return pending.Answer;
    }

    /// <summary>Passes on only the latest state; the checks may report faster than the window can show it.</summary>
    private sealed class Relay(VerificationService service) : IProgress<VerificationProgress>
    {
        private VerificationProgress? _latest;

        public void Report(VerificationProgress value)
        {
            if (Interlocked.Exchange(ref _latest, value) is not null) return; // one is on its way
            Dispatcher.UIThread.Post(() =>
            {
                if (Interlocked.Exchange(ref _latest, null) is { } progress && service._relay == this) service.Progress = progress;
            }, DispatcherPriority.Background);
        }
    }

    /// <summary>The window closes: a running check ends, closes its devices and removes its files.</summary>
    public async ValueTask DisposeAsync()
    {
        _host.Close();
        if (_run.IsCompleted) return;
        try { _cancel?.Cancel(); }
        catch (ObjectDisposedException) { return; } // it has just ended
        await _run.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
