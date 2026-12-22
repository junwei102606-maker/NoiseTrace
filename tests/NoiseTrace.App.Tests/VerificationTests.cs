using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Core.Signal;
using NoiseTrace.Verification;

namespace NoiseTrace.App.Tests;

/// <summary>The page of the validation centre. The checks are played by <see cref="ScriptedRunner"/>, so this is about the page alone.</summary>
public class VerificationTests
{
    /// <summary>The app with the page open.</summary>
    private sealed class Centre : IDisposable
    {
        public Centre(Action<TestHost>? prepare = null, FakeHardware? hardware = null)
        {
            Test = new TestHost(s => s.AddSingleton<FileDialogs>(Dialogs), hardware: hardware);
            Get<AppearanceService>().SetLanguage("en");
            Test.Host.Shell.Navigate(PageId.Verification);
            prepare?.Invoke(Test);
            Settle();
        }

        private readonly string _folder = Directory.CreateTempSubdirectory("noisetrace-centre-").FullName;
        public QuietDialogs Dialogs => field ??= new QuietDialogs(_folder);
        public TestHost Test { get; }
        public ShellViewModel Shell => Test.Host.Shell;
        public T Get<T>() where T : notnull => Test.Host.Services.GetRequiredService<T>();
        public VerificationViewModel Page => Get<VerificationViewModel>();
        public VerificationService Service => Get<VerificationService>();
        public ScriptedRunner Runner => Test.Checks;

        public void Settle()
        {
            Dispatcher.UIThread.RunJobs();
            Test.Window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        /// <summary>Everything that can be read on the page.</summary>
        public List<string> Texts()
        {
            Settle();
            return [.. Test.Window.FindControl<ContentControl>("PageHost")!.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Inlines is { Count: > 0 } i ? i.Text ?? "" : t.Text ?? "")];
        }

        public void Options(VerificationMode mode)
        {
            Shell.Navigate(PageId.Verification, mode);
            TestHost.Wait(() => Page.HasSpeaker || Page.IsSpeakerMissing);
        }

        public void Start(VerificationMode mode)
        {
            Options(mode);
            Page.StartCommand.Execute(null);
            TestHost.Wait(() => Service.Progress is not null);
        }

        /// <summary>Opens a stored run as a click on it does.</summary>
        public VerificationResultViewModel Open(VerificationRun run)
        {
            Test.Runs.Save(run);
            Page.OpenRunCommand.Execute(new RunItem(run));
            Settle();
            return Page.Result!;
        }

        public void Dispose()
        {
            Runner.HoldAt = null;
            Service.Cancel();
            TestHost.Wait(() => !Service.IsRunning);
            Test.Dispose();
            Directory.Delete(_folder, true);
        }
    }

    // ------------------------------------------------------------------ outcomes

    /// <summary>Not supported, not connected and not run never look or count like passed.</summary>
    [AvaloniaTheory]
    [InlineData(CheckOutcome.Passed, "Everything works", true)]
    [InlineData(CheckOutcome.Attention, "NoiseTrace works, with some limits", true)]
    [InlineData(CheckOutcome.Failed, "Something does not work yet", true)]
    [InlineData(CheckOutcome.PermissionDenied, "Windows does not allow access yet", true)]
    [InlineData(CheckOutcome.NeedsConfirmation, "Only you can judge the rest", true)]
    [InlineData(CheckOutcome.NotConnected, "What could be checked works", false)]
    [InlineData(CheckOutcome.NotSupported, "What could be checked works", false)]
    [InlineData(CheckOutcome.NotRun, "What could be checked works", false)]
    public void Every_outcome_has_its_own_word_icon_and_place(CheckOutcome outcome, string headline, bool judged)
    {
        using var centre = new Centre();
        var result = centre.Open(ScriptedRunner.Sample(VerificationMode.Quick, 0, CheckOutcome.Passed, CheckOutcome.Passed, outcome));
        Assert.Equal(headline, result.Headline);
        var (own, other) = judged ? (result.Judged, result.NotJudged) : (result.NotJudged, result.Judged);
        Assert.Contains(own, c => c.Outcome == outcome);
        Assert.DoesNotContain(other, c => c.Outcome == outcome);
        Assert.Equal(outcome == CheckOutcome.Passed ? 3 : 2, result.Judged.Single(c => c.Outcome == CheckOutcome.Passed).Count);
        // Exactly one place each: a problem, not checked, or passed.
        Assert.Equal((judged && outcome != CheckOutcome.Passed ? 1 : 0, judged ? 0 : 1, outcome == CheckOutcome.Passed ? 3 : 2), (result.Problems.Count, result.Unchecked.Count, result.Passed.Count));
        Assert.Contains(VerificationLook.Text(outcome), centre.Texts());
        // The icons differ in shape, not only in colour.
        Assert.Equal(8, Enum.GetValues<CheckOutcome>().Select(o => VerificationLook.Icon(o)!.ToString() + VerificationLook.Icon(o)!.Bounds + VerificationLook.Icon(o)!.GetHashCode()).Distinct().Count());
    }

    [AvaloniaFact]
    public void Problems_come_first_with_reason_and_advice_and_the_rest_is_folded()
    {
        using var centre = new Centre();
        var result = centre.Open(ScriptedRunner.Sample(VerificationMode.Full, 0, CheckOutcome.Passed, CheckOutcome.Attention, CheckOutcome.NotConnected, CheckOutcome.PermissionDenied, CheckOutcome.Failed));
        Assert.Equal([CheckOutcome.Failed, CheckOutcome.PermissionDenied, CheckOutcome.Attention], result.Problems.Select(p => p.Result.Outcome));
        var texts = centre.Texts();
        Assert.Contains("A test recording could not be saved.", texts);
        Assert.Contains("Switch off the audio enhancements in the sound settings of Windows.", texts);
        Assert.Contains("Open privacy settings", texts); // the way out where one click is enough
        Assert.DoesNotContain("This PC was recognised.", texts); // passed: only the heading with the number
        Assert.Contains("Passed (1)", texts);
        Assert.Contains("Not checked (1)", texts);
        Assert.DoesNotContain(texts, t => t.Contains("0x80070070")); // behind "Details"
    }

    [AvaloniaFact]
    public void Runs_that_were_cut_off_are_never_called_a_success()
    {
        using var centre = new Centre();
        var passed = ScriptedRunner.Sample(VerificationMode.Quick, 0, CheckOutcome.Passed, CheckOutcome.NotRun);
        foreach (var (run, headline) in new[] { (passed with { Cancelled = true }, "Stopped early"), (passed with { Interrupted = true, Id = Guid.NewGuid() }, "NoiseTrace was closed during this run") })
        {
            var result = centre.Open(run);
            Assert.Equal(headline, result.Headline);
            Assert.NotEqual(StatusKind.Accent, result.Kind);
        }
    }

    /// <summary>Facts are stored in English for the packages and shown in the words of the app.</summary>
    [AvaloniaTheory]
    [InlineData("yes", "是")]
    [InlineData("Unknown", "未知")]
    [InlineData("said by the user", "由你确认")]
    [InlineData("CpuLoad, GpuLoad", "CPU 占用率, 显卡占用率")]
    [InlineData("48000, 44100", "48000, 44100")]
    [InlineData("echo cancellation Yes, noise suppression No, automatic gain Unknown", "回声消除 是, 降噪 否, 自动增益 未知")]
    [InlineData("built-in, usb", "内置, usb")]
    public void Technical_facts_are_shown_in_the_language_of_the_app(string stored, string shown)
    {
        using var centre = new Centre();
        centre.Get<AppearanceService>().SetLanguage("zh-CN");
        Assert.Equal(shown, VerificationLook.FactValue(stored));
        centre.Get<AppearanceService>().SetLanguage("en");
    }

    // ------------------------------------------------------------------ a run

    [AvaloniaFact]
    public void Quick_validation_needs_one_click_and_shows_its_result()
    {
        using var centre = new Centre();
        centre.Page.QuickCommand.Execute(null);
        Assert.True(centre.Page.IsRunningStage);
        centre.Page.QuickCommand.Execute(null); // an impatient second click
        TestHost.Wait(() => centre.Page.IsResult);
        Assert.Equal(VerificationMode.Quick, Assert.Single(centre.Runner.Requests).Mode);
        Assert.Empty(centre.Runner.Replies); // no questions
        Assert.Equal("Everything works", centre.Page.Result!.Headline);
        Assert.Contains("Everything works", centre.Texts());
        Assert.Single(centre.Test.Runs.List());
        centre.Page.BackCommand.Execute(null);
        TestHost.Wait(() => centre.Page.HasLatest);
        Assert.Contains("Last result", centre.Texts());
        // Nothing but the checks opened a device.
        Assert.Empty(centre.Test.Devices.Opened);
    }

    [AvaloniaFact]
    public void Progress_is_shown_in_plain_words_and_an_open_microphone_on_every_page()
    {
        using var centre = new Centre();
        centre.Runner.HoldAt = "audio.continuous";
        centre.Start(VerificationMode.Full);
        TestHost.Wait(() => centre.Service.Progress?.Current?.Id == "audio.continuous" && centre.Page.Done.Count == 10);
        var texts = centre.Texts();
        foreach (var expected in new[] { "Check 11 of 14", Loc.T("verify.check.audio.continuous.title"), "Listening for interruptions. You can use the PC as usual.", "The microphone is open", "Different sample rates", "Still to come: 3" }) Assert.Contains(expected, texts);
        Assert.Contains(texts, t => t.EndsWith("min left"));
        Assert.Contains(texts, t => t.EndsWith("dBFS"));
        Assert.Contains(texts, t => t.Contains("182 MB"));

        centre.Shell.Navigate(PageId.Files);
        TestHost.Wait(() => centre.Test.Window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "Validation is listening"));
        var sign = centre.Test.Window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && ControlAutomationPeer.CreatePeerForElement(b).GetName().StartsWith("Validation 7", StringComparison.Ordinal));
        sign.Command!.Execute(null);
        Assert.Equal(PageId.Verification, centre.Shell.Current);
        Assert.True(centre.Page.IsRunningStage);
    }

    [AvaloniaFact]
    public void A_run_goes_on_while_the_user_is_elsewhere_and_changes_language_and_theme()
    {
        using var centre = new Centre();
        centre.Runner.HoldAt = "audio.continuous";
        centre.Start(VerificationMode.Full);
        TestHost.Wait(() => centre.Service.Progress?.Current?.Id == "audio.continuous");
        foreach (var page in Enum.GetValues<PageId>())
        {
            centre.Shell.Navigate(page);
            centre.Get<AppearanceService>().SetLanguage((int)page % 2 == 0 ? "zh-CN" : "en");
            centre.Get<AppearanceService>().SetTheme((int)page % 2 == 0 ? ThemePreference.Light : ThemePreference.Dark);
            centre.Settle();
        }
        Assert.True(centre.Service.IsRunning);
        centre.Get<AppearanceService>().SetLanguage("zh-CN");
        Assert.Contains(Loc.T("verify.check.audio.continuous.title"), centre.Texts());
        Assert.Equal("通过", centre.Page.Done[0].OutcomeText);
        centre.Get<AppearanceService>().SetLanguage("en");

        // It finishes while another page is open: a message leads to the result.
        centre.Runner.Asks = false;
        centre.Shell.Navigate(PageId.Settings);
        centre.Runner.HoldAt = null;
        TestHost.Wait(() => centre.Shell.ToastActionText is not null);
        Assert.Equal((PageId.Settings, "The validation has finished."), (centre.Shell.Current, centre.Shell.ToastMessage));
        centre.Shell.RunToastActionCommand.Execute(null);
        Assert.True(centre.Shell.Current == PageId.Verification && centre.Page.IsResult);
    }

    [AvaloniaFact]
    public void Pause_closes_the_microphone_and_cancel_keeps_what_was_found()
    {
        using var centre = new Centre();
        centre.Runner.HoldAt = "audio.input";
        centre.Page.QuickCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsMicrophoneOpen);
        centre.Page.TogglePauseCommand.Execute(null);
        TestHost.Wait(() => centre.Service.IsPaused && !centre.Page.IsMicrophoneOpen);
        var texts = centre.Texts();
        Assert.Contains("Paused", texts);
        Assert.Contains("The microphone is closed", texts);
        Assert.Contains("Continue", texts);
        centre.Page.TogglePauseCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsMicrophoneOpen);

        // Two checks were finished. A short run is ended without a question, and the page waits until the devices are closed.
        centre.Runner.ClosingMilliseconds = 200;
        centre.Page.CancelCommand.Execute(null);
        Assert.Null(centre.Shell.Dialog);
        Assert.True(centre.Service.IsStopping);
        Assert.Contains("Stopping…", centre.Texts());
        TestHost.Wait(() => centre.Page.IsResult);
        Assert.Equal(("Stopped early", 2), (centre.Page.Result!.Headline, centre.Page.Result.Passed.Count));
        Assert.Equal(7, centre.Page.Result.Unchecked.Count);

        // Paused and then cancelled: it must not wait for "Continue".
        centre.Page.AgainCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsMicrophoneOpen);
        centre.Page.TogglePauseCommand.Execute(null);
        TestHost.Wait(() => centre.Service.IsPaused);
        centre.Page.CancelCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsResult && !centre.Service.WantsPause);
    }

    [AvaloniaFact]
    public void Only_a_cancellation_that_costs_work_asks_first()
    {
        using var centre = new Centre();
        ScriptedRunner.RoomSeconds = 0.05;
        centre.Start(VerificationMode.Noise);
        TestHost.Wait(() => centre.Page.IsInstruction);
        centre.Page.CancelCommand.Execute(null);
        Assert.Equal("Stop the validation?", centre.Shell.Dialog!.Title);
        centre.Shell.Dialog.CancelCommand.Execute(null);
        TestHost.Wait(() => centre.Shell.Dialog is null);
        Assert.True(centre.Service.IsRunning);
        centre.Page.CancelCommand.Execute(null);
        centre.Shell.Dialog!.ConfirmCommand.Execute(null);
        TestHost.Wait(() => !centre.Service.IsRunning);

        // Loudspeakers are playing: silence comes at once.
        centre.Runner.HoldAt = "chain.tones";
        centre.Start(VerificationMode.SoundChain);
        TestHost.Wait(() => centre.Service.Progress?.Current?.Id == "chain.tones");
        Assert.Equal("Stop at once", centre.Page.CancelText);
        centre.Page.CancelCommand.Execute(null);
        Assert.Null(centre.Shell.Dialog);
        // Nothing had been found out yet, so there is no result to look at.
        TestHost.Wait(() => centre.Page.IsHome);
    }

    [AvaloniaFact]
    public void A_runner_that_breaks_is_explained_and_leaves_nothing_behind()
    {
        using var centre = new Centre();
        centre.Runner.Breaks = new InvalidOperationException("test");
        centre.Page.QuickCommand.Execute(null);
        TestHost.Wait(() => centre.Shell.Dialog is not null);
        Assert.Equal("The validation ended unexpectedly", centre.Shell.Dialog!.Title);
        centre.Shell.Dialog.ConfirmCommand.Execute(null);
        Assert.True(centre.Page.IsHome && !centre.Service.IsRunning && !centre.Test.Monitor.IsLent);
        centre.Runner.Breaks = null;
        centre.Page.QuickCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsResult);
    }

    /// <summary>The window may be closed at any time. Its thread waits for the services then, so nothing may wait for the window.</summary>
    [AvaloniaFact]
    public void Closing_the_window_ends_a_run_quickly()
    {
        var folder = Directory.CreateTempSubdirectory("noisetrace-close-").FullName;
        var test = new TestHost(folder: folder);
        test.Host.Shell.Navigate(PageId.Verification);
        var (service, page) = (test.Host.Services.GetRequiredService<VerificationService>(), test.Host.Services.GetRequiredService<VerificationViewModel>());
        test.Checks.HoldAt = "audio.input";
        page.QuickCommand.Execute(null);
        TestHost.Wait(() => service.IsMicrophoneOpen);
        var started = Environment.TickCount64;
        test.Dispose();
        Assert.True(Environment.TickCount64 - started < 3000);
        Assert.False(test.Checks.IsRunning);
        Assert.True(test.Runs.List().Single().Cancelled);
    }

    // ------------------------------------------------------------------ prompts

    [AvaloniaFact]
    public void Prompts_are_friendly_steps_that_vanish_when_they_are_done()
    {
        using var centre = new Centre();
        centre.Start(VerificationMode.Full);
        TestHost.Wait(() => centre.Page.HasPrompt);
        var texts = centre.Texts();
        foreach (var expected in new[] { "Your turn", "Unplug the microphone", "Wait two seconds, then plug it in again.", "NoiseTrace notices by itself when this is done.", "Done", "Skip this step" }) Assert.Contains(expected, texts);
        // On another page the sign asks for the user.
        centre.Shell.Navigate(PageId.Overview);
        Assert.Equal("Validation: your turn", centre.Service.SignText);
        centre.Shell.Navigate(PageId.Verification);

        // The check has noticed it: the step disappears without a click, and the next one comes.
        centre.Runner.Notice();
        TestHost.Wait(() => centre.Page.PromptTitle == "Can you start a game now?");
        Assert.Empty(centre.Runner.Replies);
        Assert.DoesNotContain("Unplug the microphone", centre.Texts().Take(12));
        Assert.Equal(["yes", "video"], centre.Page.Answers.Select(a => a.Id));
        centre.Page.AnswerCommand.Execute(centre.Page.Answers[1]);
        TestHost.Wait(() => centre.Page.IsResult);
        Assert.False(centre.Page.HasPrompt);
        Assert.Equal("video", Assert.Single(centre.Runner.Replies).OptionId);

        centre.Start(VerificationMode.Full);
        TestHost.Wait(() => centre.Page.HasPrompt);
        centre.Page.SkipCommand.Execute(null);
        TestHost.Wait(() => centre.Runner.Replies.Count == 2);
        Assert.True(centre.Runner.Replies[1].Skipped);
    }

    [AvaloniaFact]
    public void Noise_test_counts_down_asks_and_stores_what_the_user_says()
    {
        using var centre = new Centre();
        ScriptedRunner.RoomSeconds = 0.3;
        centre.Options(VerificationMode.Noise);
        centre.Page.Suspicions.Value = NoiseSuspicion.Custom;
        centre.Page.CustomSuspicion = " Buzzing at the back ";
        (centre.Page.Rounds, centre.Page.KeepAudio) = (3, true);
        centre.Page.StartCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsCountdown);
        Assert.Equal("1", centre.Page.Countdown);
        TestHost.Wait(() => centre.Page.IsInstruction); // the countdown went on by itself
        Assert.False(centre.Page.CanSkip); // without the noise there is no test
        centre.Page.ContinueCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsFeedback);
        var request = Assert.Single(centre.Runner.Requests);
        Assert.Equal((NoiseSuspicion.Custom, "Buzzing at the back", 3, true), (request.Suspicion, request.CustomSuspicion, request.Rounds, request.KeepAudio));

        // How unusual it is, where it comes from and how sure that is are three statements.
        var texts = centre.Texts();
        foreach (var expected in new[] { "A high tone near 8 kHz rises and falls with the load of the graphics card", "Worth watching", "Graphics card electronics", "Confidence", "Is this result right?" }) Assert.Contains(expected, texts);
        Assert.DoesNotContain("How do you know?", texts); // asked only when a source is named
        var feedback = centre.Page.Feedback!;
        Assert.False(feedback.SaveCommand.CanExecute(null));
        feedback.Verdicts.Value = FeedbackVerdict.Correct;
        Assert.Equal(NoiseSource.GpuElectronics, feedback.Source.Value); // "right" means the source that was named
        Assert.Contains("How do you know?", centre.Texts());
        feedback.Verdicts.Value = FeedbackVerdict.Wrong;
        Assert.Null(feedback.Source.Value); // the named one was just called wrong
        feedback.Source = feedback.Sources.First(s => Equals(s.Value, NoiseSource.CaseFan));
        (feedback.SourceText, feedback.EvidenceText) = ("front, below", "stopped it");
        feedback.Evidence.Value = SourceEvidence.Guess;
        centre.Get<AppearanceService>().SetLanguage("zh-CN"); // what was typed survives
        centre.Get<AppearanceService>().SetLanguage("en");
        Assert.Same(feedback, centre.Page.Feedback);
        feedback.SaveCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsResult);
        var stored = centre.Test.Runs.List().Single().Noise!.Feedback!;
        Assert.Equal((FeedbackVerdict.Wrong, (NoiseSource?)NoiseSource.CaseFan, "front, below", SourceEvidence.Guess, "stopped it"), (stored.Verdict, stored.ActualSource, stored.ActualText, stored.Evidence, stored.EvidenceText));
        Assert.False(stored.IsReference); // an opinion is no known answer
        Assert.Contains("You had chosen: Buzzing at the back. The analysis did not know that.", centre.Texts());
    }

    [AvaloniaFact]
    public void Feedback_can_be_given_later_and_changed()
    {
        using var centre = new Centre();
        var result = centre.Open(ScriptedRunner.Sample(VerificationMode.Noise, 0, CheckOutcome.Passed));
        Assert.True(result.IsAsking);
        result.Feedback!.Verdicts.Value = FeedbackVerdict.SourceUnknown;
        result.Feedback.SaveCommand.Execute(null);
        Assert.True(result.HasAnswer);
        Assert.Contains("Your answer: I do not know the real source.", centre.Texts());
        Assert.Null(centre.Test.Runs.List().Single().Noise!.Feedback!.ActualSource);
        result.AskFeedbackCommand.Execute(null);
        Assert.Equal(FeedbackVerdict.SourceUnknown, result.Feedback!.Verdicts.Value);
        result.Feedback.Verdicts.Value = FeedbackVerdict.PartlyCorrect;
        result.Feedback.Source = result.Feedback.Sources.First(s => Equals(s.Value, NoiseSource.Pump));
        result.Feedback.Evidence.Value = SourceEvidence.ComparisonTest;
        result.Feedback.SaveCommand.Execute(null);
        Assert.True(centre.Test.Runs.List().Single().Noise!.Feedback!.IsReference);
        // The diagnosis itself is never touched by an answer.
        Assert.Same(ScriptedRunner.Diagnosis, centre.Test.Runs.List().Single().Noise!.Diagnosis);
    }

    [AvaloniaFact]
    public void The_phone_is_connected_in_the_same_place_and_is_not_taken_for_a_microphone_to_listen_to()
    {
        using var centre = new Centre();
        centre.Start(VerificationMode.Phone);
        TestHost.Wait(() => centre.Page.HasPrompt && centre.Page.ShowsPhone);
        var probe = centre.Get<ProbeViewModel>();
        TestHost.Wait(() => probe.ShowQr); // the agreement was given with "Start"
        centre.Settle();
        Assert.Contains(centre.Test.Window.GetVisualDescendants().OfType<QrCode>(), q => q.IsEffectivelyVisible);
        centre.Test.Probe.Ask("4821");
        TestHost.Wait(() => probe.IsConfirming);
        Assert.Contains(centre.Texts(), t => t.Contains("4821"));
        probe.ConfirmPairingCommand.Execute(null);
        centre.Test.Probe.Set(centre.Test.Probe.Status with { State = Probe.ProbeState.Streaming, SampleRate = 48000 });
        TestHost.Wait(() => !centre.Page.ShowsPhone);
        centre.Runner.Notice();
        TestHost.Wait(() => centre.Page.IsResult);
        Assert.False(centre.Test.Monitor.IsListening); // the check listens, not the live monitor
        TestHost.Wait(() => probe.IsOff); // what was switched on for the run is switched off after it
        Assert.Equal(1, centre.Test.Probe.Starts);

        // Whoever had the connection on before keeps it.
        probe.SwitchOnCommand.Execute(null);
        TestHost.Wait(() => probe.ShowQr);
        centre.Start(VerificationMode.Phone);
        TestHost.Wait(() => centre.Page.HasPrompt && centre.Page.ShowsPhone);
        centre.Page.CancelCommand.Execute(null);
        TestHost.Wait(() => !centre.Service.IsRunning);
        centre.Settle();
        Assert.True(probe.IsOn);
        Assert.Equal(2, centre.Test.Probe.Starts);
    }

    // ------------------------------------------------------------------ beside the rest of the app

    [AvaloniaFact]
    public void The_live_monitor_steps_aside_and_comes_back()
    {
        using var centre = new Centre();
        var monitor = centre.Test.Monitor;
        monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => monitor.IsRunning);
        centre.Runner.HoldAt = "audio.input";
        centre.Page.QuickCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsMicrophoneOpen);
        Assert.True(!monitor.IsListening && monitor.IsLent);

        // Whoever wants to listen now is told why not, and nothing is opened.
        var opened = centre.Test.Devices.Opened.Count;
        monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => centre.Shell.ToastMessage?.StartsWith("A validation is running", StringComparison.Ordinal) == true);
        // Neither is the PC exchanged for the simulated one under a running check.
        centre.Get<DemoViewModel>().EnterCommand.Execute(null);
        centre.Settle();
        Assert.False(centre.Get<DemoViewModel>().IsOn);
        Assert.True(!monitor.IsListening && centre.Test.Devices.Opened.Count == opened);

        centre.Runner.HoldAt = null;
        TestHost.Wait(() => centre.Page.IsResult && monitor.IsRunning && !monitor.IsLent);
        Assert.Equal(opened + 1, centre.Test.Devices.Opened.Count);
        monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => !monitor.IsListening && !monitor.IsBusy);

        // Nobody was listening before: nobody is afterwards.
        centre.Page.AgainCommand.Execute(null);
        TestHost.Wait(() => centre.Service.IsRunning);
        TestHost.Wait(() => !centre.Service.IsRunning);
        centre.Settle();
        Assert.False(monitor.IsListening);
    }

    [AvaloniaFact]
    public void A_recording_is_never_disturbed()
    {
        using var centre = new Centre();
        var (monitor, recording) = (centre.Test.Monitor, centre.Get<RecordingService>());
        monitor.ToggleListeningCommand.Execute(null);
        TestHost.Wait(() => monitor.IsRunning);
        recording.ToggleCommand.Execute(null);
        TestHost.Wait(() => recording.IsRecording);
        Assert.False(centre.Page.QuickCommand.CanExecute(null));
        Assert.Contains(centre.Texts(), t => t.StartsWith("A recording is running.", StringComparison.Ordinal));
        // Even a start that comes around the button is refused.
        var refused = centre.Service.StartAsync(new VerificationRequest { Mode = VerificationMode.Quick });
        TestHost.Wait(() => refused.IsCompleted);
        Assert.False(refused.Result);
        Assert.Empty(centre.Runner.Requests);
        Assert.True(recording.IsRecording && monitor.IsRunning && !centre.Service.IsRunning);
        var stop = recording.StopAsync();
        TestHost.Wait(() => stop.IsCompleted && !recording.IsRecording);
        Assert.True(centre.Page.QuickCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void In_the_demo_everything_is_simulated_and_says_so()
    {
        using var centre = new Centre();
        var demo = centre.Get<DemoViewModel>();
        demo.EnterCommand.Execute(null);
        TestHost.Wait(() => demo.IsOn && centre.Test.Monitor.IsRunning, 10000);
        var host = centre.Get<AppVerificationHost>();
        Assert.Equal(DataOrigin.Simulated, host.Origin);
        Assert.All(host.AudioDevices.GetDevices(), d => Assert.Equal(DataOrigin.Simulated, d.Origin));
        Assert.Equal(DataOrigin.Simulated, host.Hardware.Origin);
        Assert.Equal(DataOrigin.Simulated, host.Speaker!.GetDefault()!.Origin);
        Assert.False(centre.Page.Modes.Single(m => m.Mode == VerificationMode.Phone).IsAvailable);

        centre.Page.QuickCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsResult);
        Assert.Equal(DataOrigin.Simulated, centre.Runner.SeenOrigin);
        var texts = centre.Texts();
        Assert.Contains("Demo: 9 of 9 checks passed", texts);
        Assert.Contains("Simulated data", texts);
        Assert.DoesNotContain("Everything works", texts); // would be a statement about the real PC
        // Screen readers get the strip with the explanation too, although its texts belong to a template.
        Assert.Contains(centre.Test.Window.GetVisualDescendants().OfType<InfoBar>().Where(b => b.IsEffectivelyVisible), b => ControlAutomationPeer.CreatePeerForElement(b) is var peer && peer.GetName().Contains("This says nothing about your own.") && peer.IsControlElement());
        Assert.Empty(centre.Test.Devices.Opened);
        Assert.Empty(centre.Test.Speaker.Played);
        TestHost.Wait(() => centre.Test.Monitor.IsRunning); // the live monitor of the demo is back

        // The result keeps its label after the demo.
        demo.ExitCommand.Execute(null);
        TestHost.Wait(() => !demo.IsOn);
        Assert.Equal(DataOrigin.Real, host.Origin);
        Assert.Contains("Simulated data", centre.Texts());
    }

    [AvaloniaFact]
    public void The_simulated_microphone_hears_the_simulated_loudspeakers()
    {
        using var centre = new Centre();
        var demo = centre.Get<DemoViewModel>();
        demo.EnterCommand.Execute(null);
        TestHost.Wait(() => demo.IsOn && centre.Test.Monitor.IsRunning, 10000);
        var host = centre.Get<AppVerificationHost>();
        var (heard, first) = (new List<float>(), double.NaN);
        var source = host.AudioDevices.Open(null, new AudioCaptureOptions());
        source.BlockAvailable += (in AudioBlock b) =>
        {
            lock (heard)
            {
                if (double.IsNaN(first)) first = b.Timestamp;
                heard.AddRange(b.Samples.Span);
            }
        };
        _ = source.StartAsync(TestContext.Current.CancellationToken);
        TestHost.Wait(() => { lock (heard) return heard.Count > 4800; });
        var tone = Enumerable.Range(0, 24000).Select(i => (float)(0.1 * Math.Sin(2 * Math.PI * 1000 * i / 48000))).ToArray();
        Assert.ThrowsAny<ArgumentException>(() => host.Speaker!.PlayAsync(tone.Select(s => 5 * s).ToArray(), 48000, TestContext.Current.CancellationToken).GetAwaiter().GetResult());
        var play = host.Speaker!.PlayAsync(tone, 48000, TestContext.Current.CancellationToken);
        TestHost.Wait(() => play.IsCompleted);
        TestHost.Wait(() => { lock (heard) return first + heard.Count / 48000.0 > play.Result + 0.6; });
        _ = source.StopAsync();
        // How loud 1 kHz is before and while it is played.
        double At(double time) { lock (heard) { var from = (int)((time - first) * 48000); double re = 0, im = 0; for (var i = 0; i < 4800; i++) { re += heard[from + i] * Math.Cos(2 * Math.PI * 1000 * i / 48000); im += heard[from + i] * Math.Sin(2 * Math.PI * 1000 * i / 48000); } return 20 * Math.Log10(Math.Sqrt(re * re + im * im) / 2400 + 1e-9); } }
        Assert.InRange(At(play.Result + 0.2), -28, -24); // -20 dBFS peak, 6 dB lost on the way
        Assert.True(At(play.Result - 0.05) < -45);
        Assert.Empty(centre.Test.Speaker.Played);
        Assert.Empty(centre.Test.Devices.Opened);
    }

    [AvaloniaFact]
    public void Without_microphone_and_sensors_the_rest_is_checked_and_nobody_is_alarmed()
    {
        using var centre = new Centre(t => { t.Devices.List.Clear(); t.Devices.RaiseChanged(); TestHost.Wait(() => t.Monitor.Devices.Count == 0); }, FakeHardware.Without());
        var texts = centre.Texts();
        Assert.Contains("No microphone connected", texts);
        Assert.Contains("No readings available", texts);
        Assert.Contains("Not known", texts); // never an invented name
        centre.Page.QuickCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsResult);
        var result = centre.Page.Result!;
        Assert.Equal("What could be checked works", result.Headline);
        Assert.Equal((7, 2), (result.Passed.Count, result.Unchecked.Count));
        Assert.False(result.HasProblems);
        Assert.Contains("Passed: 7. Could not be checked: 2. These say nothing about whether they work; you find the reasons below.", centre.Texts());
    }

    // ------------------------------------------------------------------ options

    [AvaloniaFact]
    public void Options_reach_the_checks_and_careful_ones_are_off()
    {
        using var centre = new Centre();
        centre.Test.Host.Settings.Current.AudioDeviceId = "mic1";
        centre.Options(VerificationMode.Full);
        Assert.True(centre.Page is { WithPhone: false, WithTestSounds: false, HasLength: true });
        var short_ = centre.Page.PlanText;
        centre.Page.Length = centre.Page.Lengths[3];
        Assert.NotEqual(short_, centre.Page.PlanText);
        (centre.Page.WithPhone, centre.Page.WithTestSounds) = (true, true);
        centre.Runner.HoldAt = "system.info";
        centre.Page.StartCommand.Execute(null);
        TestHost.Wait(() => centre.Runner.Requests.Count == 1);
        var request = centre.Runner.Requests[0];
        Assert.Equal((900.0, true, true, "mic1", false), (request.ContinuousSeconds, request.WithPhone, request.WithTestSounds, request.MicrophoneId, request.KeepAudio));
        centre.Page.CancelCommand.Execute(null);
        TestHost.Wait(() => !centre.Service.IsRunning);

        // Sound is kept only when somebody says so every time.
        centre.Options(VerificationMode.Noise);
        centre.Page.KeepAudio = true;
        centre.Page.BackCommand.Execute(null);
        centre.Options(VerificationMode.Noise);
        Assert.False(centre.Page.KeepAudio);
        Assert.Contains(centre.Texts(), t => t.StartsWith("Your choice is only compared with the result afterwards.", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void Own_selection_starts_with_what_was_ticked()
    {
        using var centre = new Centre();
        centre.Options(VerificationMode.Custom);
        Assert.False(centre.Page.StartCommand.CanExecute(null));
        Assert.Equal("Choose at least one check.", centre.Page.StartReason);
        var checks = centre.Page.Choices.SelectMany(g => g.Checks).ToList();
        Assert.DoesNotContain(checks, c => c.Info.Group == CheckGroup.Noise);
        foreach (var id in new[] { "signal.fft", "chain.tones" }) checks.Single(c => c.Info.Id == id).IsChosen = true;
        centre.Page.StartCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsResult);
        var request = Assert.Single(centre.Runner.Requests);
        Assert.Equal(["signal.fft", "chain.tones"], request.CheckIds);
        Assert.Equal((false, true), (request.WithPhone, request.WithTestSounds)); // choosing it is the agreement
        // "Run again" remembers the selection.
        centre.Page.AgainCommand.Execute(null);
        Assert.Equal(["signal.fft", "chain.tones"], centre.Page.Choices.SelectMany(g => g.Checks).Where(c => c.IsChosen).Select(c => c.Info.Id));
    }

    [AvaloniaFact]
    public void Headphones_and_missing_loudspeakers_are_said_before_anything_is_played()
    {
        using var centre = new Centre();
        centre.Options(VerificationMode.SoundChain);
        Assert.Contains(centre.Texts(), t => t.StartsWith("These are headphones. Take them off", StringComparison.Ordinal));
        Assert.True(centre.Page.StartCommand.CanExecute(null));
        centre.Test.Speaker.Info = null;
        centre.Page.BackCommand.Execute(null);
        centre.Options(VerificationMode.SoundChain);
        TestHost.Wait(() => centre.Page.IsSpeakerMissing);
        Assert.False(centre.Page.StartCommand.CanExecute(null));
        Assert.Equal(Loc.T("verifyview.speaker.none"), centre.Page.StartReason);
        Assert.Empty(centre.Test.Speaker.Played);
    }

    // ------------------------------------------------------------------ history, notes, export

    [AvaloniaFact]
    public void History_leaves_out_damaged_runs_and_says_how_many()
    {
        using var centre = new Centre(t =>
        {
            for (var i = 0; i < 9; i++) t.Runs.Save(ScriptedRunner.Sample(VerificationMode.Quick, i, CheckOutcome.Passed, i == 3 ? CheckOutcome.Failed : CheckOutcome.Passed));
            t.Runs.Damaged = 3;
        });
        TestHost.Wait(() => centre.Page is { HasLatest: true, HasEarlier: true, HasDamaged: true });
        Assert.Equal(1, centre.Test.Runs.Recoveries);
        Assert.Equal(5, centre.Page.Earlier.Count);
        Assert.Contains("Results that cannot be read any more and are not shown: 3.", centre.Texts());
        centre.Page.ShowAllCommand.Execute(null);
        Assert.Equal(8, centre.Page.Earlier.Count);
        Assert.False(centre.Page.CanShowAll);
        Assert.Equal("Something does not work yet", centre.Page.Earlier[2].Headline);

        centre.Page.OpenRunCommand.Execute(centre.Page.Earlier[2]);
        centre.Page.DeleteCommand.Execute(null);
        Assert.True(centre.Shell.Dialog!.IsDanger);
        centre.Shell.Dialog.ConfirmCommand.Execute(null);
        TestHost.Wait(() => centre.Page.IsHome && centre.Page.Earlier.Count == 7);
        Assert.DoesNotContain(centre.Test.Runs.List(), r => r.Count(CheckOutcome.Failed) > 0);
    }

    [AvaloniaFact]
    public void Notes_are_kept_when_the_page_is_left_and_a_full_disk_is_reported()
    {
        using var centre = new Centre();
        var result = centre.Open(ScriptedRunner.Sample(VerificationMode.Quick, 0, CheckOutcome.Passed));
        result.Notes = " Behind the desk ";
        centre.Shell.Navigate(PageId.Overview);
        Assert.Equal("Behind the desk", centre.Test.Runs.List().Single().Notes);
        centre.Shell.Navigate(PageId.Verification);
        centre.Test.Runs.Problem = new IOException("disk full");
        result.Notes = "More";
        result.CommitNotes();
        Assert.StartsWith("Your entry could not be saved", centre.Shell.ToastMessage);
        centre.Test.Runs.Problem = null;
        result.CommitNotes(); // nothing was lost, the next attempt succeeds
        Assert.Equal("More", centre.Test.Runs.List().Single().Notes);
    }

    [AvaloniaFact]
    public void What_is_exported_is_exactly_what_the_preview_showed()
    {
        using var centre = new Centre();
        var sessions = centre.Get<ISessionStore>();
        var recording = new SessionManifest { Id = Guid.NewGuid(), Name = "Noise", CreatedUtc = DateTimeOffset.UtcNow, State = SessionState.Recording, HasAudio = true };
        sessions.BeginSession(recording, AnalysisConfig.ForSampleRate(48000), [], new RecordingOptions()).CompleteAsync().Wait(TestContext.Current.CancellationToken);
        var run = ScriptedRunner.Sample(VerificationMode.Noise, 0, CheckOutcome.Passed);
        run = run with { Noise = run.Noise! with { SessionId = recording.Id } };
        var result = centre.Open(run);
        Assert.True(result.CanOpenRecording);
        result.Notes = "Typed just now";
        centre.Page.OpenExportCommand.Execute(null);
        var export = centre.Page.Export;
        TestHost.Wait(() => !export.IsLoading);
        // The careful choice, whatever was chosen last time.
        Assert.Equal((true, false, true, false), (export.HardwareNames, export.DeviceNames, export.Notes, export.Audio));
        Assert.Contains(export.Included, l => l.Value == "Typed just now");
        Assert.Contains(export.LeftOut, l => l.Label == "USB, Bluetooth");

        centre.Dialogs.Accepts = true;
        (export.HardwareNames, export.DeviceNames) = (false, true);
        Assert.False(export.SaveCommand.CanExecute(null)); // the preview still shows the old choice
        TestHost.Wait(() => !export.IsLoading);
        Assert.Contains(export.LeftOut, l => l.Label == "CPU, GPU");
        Assert.Contains(export.Included, l => l.Label == "USB, Bluetooth");
        export.SaveCommand.Execute(null);
        TestHost.Wait(() => export.IsSaved);
        var (options, path, exported) = Assert.Single(centre.Test.Packages.Exported);
        Assert.Equal(new PackageOptions { HardwareNames = false, DeviceNames = true }, options);
        Assert.Contains(options, centre.Test.Packages.Previewed);
        Assert.Equal("Typed just now", exported.Notes);
        Assert.EndsWith(".ntverify", path);
        Assert.DoesNotContain(Environment.UserName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(centre.Texts(), t => t.StartsWith("If you want to pass it on, attach the file yourself", StringComparison.Ordinal));
        export.ToggleFullTextCommand.Execute(null);
        Assert.Equal(File.ReadAllText(path), export.FullText);
    }

    [AvaloniaFact]
    public void Sound_is_added_only_after_a_second_question_and_a_failed_export_is_explained()
    {
        using var centre = new Centre();
        var export = centre.Get<VerificationExportViewModel>();
        export.Open(ScriptedRunner.Sample(VerificationMode.Noise, 0, CheckOutcome.Passed) with { Origin = DataOrigin.Simulated }, hasAudio: true);
        TestHost.Wait(() => !export.IsLoading);
        export.Audio = true;
        Assert.Equal("Really add the sound?", centre.Shell.Dialog!.Title);
        Assert.False(export.SaveCommand.CanExecute(null));
        centre.Shell.Dialog.CancelCommand.Execute(null);
        TestHost.Wait(() => !export.Audio && !export.IsLoading);
        export.Audio = true;
        centre.Shell.Dialog!.ConfirmCommand.Execute(null);
        TestHost.Wait(() => export.SaveCommand.CanExecute(null));
        Assert.Contains(export.Included, l => l.Label == "WAV");

        centre.Dialogs.Accepts = true;
        centre.Test.Packages.Problem = new IOException("disk full");
        export.SaveCommand.Execute(null);
        TestHost.Wait(() => centre.Shell.Dialog is not null);
        Assert.Contains("SIMULATED", centre.Dialogs.LastName);
        Assert.Equal("The package could not be saved", centre.Shell.Dialog!.Title);
        Assert.False(export.IsSaved);
        centre.Shell.Dialog.ConfirmCommand.Execute(null);
        TestHost.Wait(() => export.SaveCommand.CanExecute(null));
    }

    // ------------------------------------------------------------------ the way there, the keyboard

    [AvaloniaFact]
    public void The_page_is_reached_from_overview_devices_and_keyboard_and_begins_at_its_start()
    {
        using var centre = new Centre();
        centre.Open(ScriptedRunner.Sample(VerificationMode.Quick, 0, CheckOutcome.Passed));
        foreach (var (page, command) in new[] { (PageId.Overview, centre.Get<OverviewViewModel>().CheckPcCommand), (PageId.Devices, centre.Get<DevicesViewModel>().CheckPcCommand) })
        {
            centre.Shell.Navigate(page);
            centre.Settle();
            Assert.Contains(centre.Test.Window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Command == command);
            command.Execute(null);
            Assert.True(centre.Shell.Current == PageId.Verification && centre.Page.IsHome);
        }
        centre.Shell.Navigate(PageId.Overview);
        centre.Test.Window.KeyPress(Key.D0, RawInputModifiers.Control, PhysicalKey.Digit0, null);
        Assert.Equal(PageId.Verification, centre.Shell.Current);
    }

    [AvaloniaFact]
    public void The_keyboard_stays_on_the_page_when_a_step_replaces_another()
    {
        using var centre = new Centre();
        centre.Test.Window.CaptureRenderedFrame();
        var start = centre.Test.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == centre.Page.QuickCommand);
        start.Focus();
        centre.Runner.HoldAt = "audio.input";
        centre.Test.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        TestHost.Wait(() => centre.Page.IsMicrophoneOpen);
        Button? Focused() => centre.Test.Window.FocusManager!.GetFocusedElement() as Button;
        TestHost.Wait(() => Focused()?.Command == centre.Page.TogglePauseCommand);
        centre.Test.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        Assert.Same(centre.Page.CancelCommand, Focused()?.Command);
    }

    /// <summary>These keys are put together while the app runs, so a search through the source does not find a missing one.</summary>
    [Fact]
    public void Every_text_that_is_put_together_exists()
    {
        var outcomes = Enum.GetNames<CheckOutcome>();
        var keys = new List<string>
        {
            "nav.verification", "verifyview.head.Demo", "verifyview.head.Demo.text", "verifyview.head.PassedPartly", "verifyview.head.PassedPartly.text", "verifyview.head.Cancelled", "verifyview.head.Cancelled.text",
            "verifyview.head.Interrupted", "verifyview.head.Interrupted.text",
        };
        keys.AddRange(outcomes.Select(o => $"verify.outcome.{o}"));
        keys.AddRange(outcomes.Where(o => o != nameof(CheckOutcome.NotSupported)).SelectMany(o => new[] { $"verifyview.head.{o}", $"verifyview.head.{o}.text" })); // "not supported" says the same as "not run"
        keys.AddRange(Enum.GetNames<VerificationMode>().Select(m => $"verify.mode.{m}"));
        keys.AddRange(Enum.GetNames<VerificationMode>().Except(["Quick"]).SelectMany(m => new[] { $"verifyview.mode.{m}", $"verifyview.intro.{m}" })); // begins at once
        keys.AddRange(Enum.GetNames<CheckGroup>().Select(g => $"verify.group.{g}"));
        keys.AddRange(Enum.GetNames<CheckNeeds>().Except(["Nothing"]).Select(n => $"verifyview.needs.{n}"));
        keys.AddRange(Enum.GetNames<NoiseSuspicion>().Select(s => $"verify.suspicion.{s}"));
        keys.AddRange(Enum.GetNames<FeedbackVerdict>().Select(v => $"verify.verdict.{v}"));
        keys.AddRange(Enum.GetNames<SourceEvidence>().Select(e => $"verify.evidence.{e}"));
        // Every technical fact that a check can state, read from the source.
        keys.AddRange(Directory.EnumerateFiles(Path.Combine(AppTests.Root, "src", "NoiseTrace.Verification.Engine"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"\[""([a-z_]+)""\] = ").Select(m => "verify.fact." + m.Groups[1].Value)));
        keys.AddRange(Enum.GetNames<SoundState>().Except(["NotAssessed"]).SelectMany(s => new[] { $"term.SoundState.{s}", $"verifyview.state.{s}.text" }));
        Loc.Current.RegisterAssembly(typeof(VerificationRun).Assembly);
        Assert.Equal([], keys.Where(k => !Loc.Current.HasKey(k, "en") || !Loc.Current.HasKey(k, "zh-CN")));
    }

    [Fact]
    public void Tiles_leave_no_gap_where_it_can_be_avoided()
    {
        Assert.Equal([4, 2, 2, 1], new[] { 1200.0, 900, 560, 400 }.Select(w => Tiles.ColumnsFor(4, w, 270, 12, 4)));
        Assert.Equal([3, 2, 1], new[] { 1000.0, 500, 300 }.Select(w => Tiles.ColumnsFor(3, w, 228, 12, 3)));
        Assert.Equal(3, Tiles.ColumnsFor(9, 772, 180, 8, 4));
    }
}
