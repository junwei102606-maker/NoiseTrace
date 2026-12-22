using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NoiseTrace.App.Services;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Verification;

namespace NoiseTrace.App.Tests;

/// <summary>
/// The states of the validation centre that are worth looking at. The checks are played by <see cref="ScriptedRunner"/>; pictures made
/// from these scenes show the page, not a measurement.
/// </summary>
internal sealed class ValidationScenes(SituationHost host)
{
    private TestHost Test => host.Test;
    private VerificationViewModel Page { get; } = host.Get<VerificationViewModel>();
    private VerificationService Service { get; } = host.Get<VerificationService>();
    private ScriptedRunner Runner => Test.Checks;

    public IReadOnlyList<(string, Action)> Views() => host.Situation switch
    {
        Situation.Validation => Prepare(),
        Situation.ValidationRunning => Running(),
        Situation.ValidationResult => Results(),
        _ => Demo(),
    };

    /// <summary>Ends whatever is running, so that the microphone is free again.</summary>
    public void Stop()
    {
        Runner.HoldAt = null;
        Service.Cancel();
        TestHost.Wait(() => !Service.IsRunning && !Test.Monitor.IsBusy);
    }

    private void Home() => Test.Host.Shell.Navigate(PageId.Verification, VerificationStage.Home);

    private void Options(VerificationMode mode)
    {
        if (Test.Host.Shell.Current != PageId.Verification || !Page.IsOptions || Page.Mode != mode) Test.Host.Shell.Navigate(PageId.Verification, mode);
        TestHost.Wait(() => Page.HasSpeaker || Page.IsSpeakerMissing);
    }

    private static CheckOutcome[] Many(int count, CheckOutcome outcome) => [.. Enumerable.Repeat(outcome, count)];
    private static readonly CheckOutcome[] Everything =
    [
        CheckOutcome.Passed, CheckOutcome.PermissionDenied, CheckOutcome.Passed, CheckOutcome.Attention, CheckOutcome.Passed, CheckOutcome.NeedsConfirmation, CheckOutcome.NotSupported, CheckOutcome.Passed,
        CheckOutcome.Failed, CheckOutcome.Passed, CheckOutcome.NotRun, CheckOutcome.NotConnected, CheckOutcome.Passed, CheckOutcome.NotRun,
    ];

    private IReadOnlyList<(string, Action)> Prepare()
    {
        Test.Runs.Save(ScriptedRunner.Sample(VerificationMode.Full, 0, Everything));
        Test.Runs.Save(ScriptedRunner.Sample(VerificationMode.Quick, 1, Many(9, CheckOutcome.Passed)));
        Test.Runs.Save(ScriptedRunner.Sample(VerificationMode.Noise, 2, Many(3, CheckOutcome.Passed)));
        Test.Runs.Save(ScriptedRunner.Sample(VerificationMode.Quick, 3, [.. Many(4, CheckOutcome.Passed), .. Many(5, CheckOutcome.NotRun)]) with { Cancelled = true });
        Test.Runs.Save(ScriptedRunner.Sample(VerificationMode.Quick, 4, Many(9, CheckOutcome.Passed)) with { Origin = Core.DataOrigin.Simulated });
        Test.Runs.Save(ScriptedRunner.Sample(VerificationMode.Full, 5, [.. Many(4, CheckOutcome.Passed), .. Many(10, CheckOutcome.NotRun)]) with { Interrupted = true });
        for (var i = 6; i < 10; i++) Test.Runs.Save(ScriptedRunner.Sample(VerificationMode.Quick, i, [.. Many(6, CheckOutcome.Passed), .. Many(3, CheckOutcome.NotConnected)]));
        Test.Runs.Damaged = 2;
        return
        [
            ("Home", () => { Home(); TestHost.Wait(() => Page.HasEarlier); }),
            ("Full", () => Options(VerificationMode.Full)),
            ("Noise", () => { Options(VerificationMode.Noise); Page.Suspicions.Value = NoiseSuspicion.Custom; }),
            ("SoundChain", () => Options(VerificationMode.SoundChain)),
            ("Phone", () => Options(VerificationMode.Phone)),
            ("Custom", () => { Options(VerificationMode.Custom); if (!Page.HasPlan) Page.Choices[0].Checks[0].IsChosen = true; }),
        ];
    }

    private void Run(VerificationMode mode, string? holdAt, double roomSeconds = 0.01)
    {
        if (Service.IsRunning && Service.Request!.Mode == mode && Runner.HoldAt == holdAt) return;
        Stop();
        (Runner.HoldAt, ScriptedRunner.RoomSeconds) = (holdAt, roomSeconds);
        Options(mode);
        Page.StartCommand.Execute(null);
        TestHost.Wait(() => Service.Progress is not null);
    }

    private void WaitFor(string prompt)
    {
        while (Service.Prompt?.Prompt.Id != prompt)
        {
            TestHost.Wait(() => Service.Prompt is not null);
            if (Service.Prompt!.Prompt.Id == prompt) break;
            var before = Service.Prompt;
            Page.ContinueCommand.Execute(null);
            TestHost.Wait(() => Service.Prompt != before);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private void Hold()
    {
        Run(VerificationMode.Full, "audio.continuous");
        TestHost.Wait(() => Service.Progress?.Current?.Id == "audio.continuous" && Page.HasDone);
    }

    private void Show() { if (Test.Host.Shell.Current != PageId.Verification) Test.Host.Shell.Navigate(PageId.Verification); }

    private IReadOnlyList<(string, Action)> Running() =>
    [
        ("Measuring", () => { Hold(); Show(); if (Page.WantsPause) Page.TogglePauseCommand.Execute(null); TestHost.Wait(() => Page.IsMicrophoneOpen); }),
        ("Paused", () => { Hold(); Show(); if (!Page.WantsPause) Page.TogglePauseCommand.Execute(null); TestHost.Wait(() => Service.IsPaused); }),
        ("Elsewhere", () => { Hold(); if (Page.WantsPause) Page.TogglePauseCommand.Execute(null); TestHost.Wait(() => Page.IsMicrophoneOpen); Test.Host.Shell.Navigate(PageId.Overview); }),
        ("Instruction", () => { Run(VerificationMode.Full, null); Show(); WaitFor("unplug"); }),
        ("Choice", () => { Run(VerificationMode.Full, null); Show(); WaitFor("load"); }),
        ("Countdown", () => { Run(VerificationMode.Noise, null, 600); Show(); WaitFor("room"); }),
        ("Feedback", () =>
        {
            if (ScriptedRunner.RoomSeconds > 1) Stop();
            Run(VerificationMode.Noise, null);
            Show();
            WaitFor("feedback");
            Page.Feedback!.Verdicts.Value = FeedbackVerdict.Wrong;
        }),
        ("Phone", () =>
        {
            Run(VerificationMode.Phone, null);
            Show();
            WaitFor("phone");
            var probe = host.Get<ProbeViewModel>();
            TestHost.Wait(() => probe.ShowQr && Page.ShowsPhone);
        }),
    ];

    private void Open(VerificationRun run)
    {
        Home();
        if (Test.Runs.Get(run.Id) is null) Test.Runs.Save(run);
        Page.OpenRunCommand.Execute(new RunItem(Test.Runs.Get(run.Id)!));
    }

    private void Unfold()
    {
        Dispatcher.UIThread.RunJobs();
        Test.Window.UpdateLayout();
        foreach (var expander in Test.Window.GetVisualDescendants().OfType<Expander>().Where(e => e.IsEffectivelyVisible).ToList()) expander.IsExpanded = true;
        Dispatcher.UIThread.RunJobs();
    }

    private IReadOnlyList<(string, Action)> Results()
    {
        var everything = ScriptedRunner.Sample(VerificationMode.Full, 0, Everything);
        var passed = ScriptedRunner.Sample(VerificationMode.Quick, 1, Many(9, CheckOutcome.Passed));
        var partly = ScriptedRunner.Sample(VerificationMode.Quick, 2, [.. Many(6, CheckOutcome.Passed), .. Many(3, CheckOutcome.NotConnected)]);
        var noise = ScriptedRunner.Sample(VerificationMode.Noise, 3, Many(3, CheckOutcome.Passed));
        var answered = ScriptedRunner.Sample(VerificationMode.Noise, 4, Many(3, CheckOutcome.Passed));
        answered = answered with
        {
            Notes = "Microphone 20 cm in front of the case.",
            Noise = answered.Noise! with { Feedback = new UserFeedback { Verdict = FeedbackVerdict.PartlyCorrect, ActualSource = Core.Analysis.NoiseSource.CaseFan, ActualText = "the lower one at the front", Evidence = SourceEvidence.ComparisonTest, EvidenceText = "I stopped it for a moment and the noise was gone" } },
        };
        void Export()
        {
            Open(everything);
            Page.OpenExportCommand.Execute(null);
            TestHost.Wait(() => !Page.Export.IsLoading);
        }
        return
        [
            ("Problems", () => Open(everything)),
            ("Unfolded", () => { Open(everything); Unfold(); }),
            ("Passed", () => Open(passed)),
            ("Partly", () => Open(partly)),
            ("Noise", () => Open(noise)),
            ("Answered", () => Open(answered)),
            ("Export", Export),
            ("Exported", () =>
            {
                Export();
                Page.Export.ToggleFullTextCommand.Execute(null);
                host.Dialogs.Accepts = true;
                Page.Export.SaveCommand.Execute(null);
                TestHost.Wait(() => Page.Export.IsSaved);
                host.Dialogs.Accepts = false;
            }),
        ];
    }

    private IReadOnlyList<(string, Action)> Demo() =>
    [
        ("Home", Home),
        ("Options", () => Options(VerificationMode.Full)),
        ("Running", () => { Hold(); Show(); }),
        ("Result", () =>
        {
            Runner.HoldAt = null;
            Runner.Asks = false;
            if (Service.IsRunning) TestHost.Wait(() => !Service.IsRunning, 10000);
            Home();
            Page.QuickCommand.Execute(null);
            TestHost.Wait(() => Page.IsResult, 10000);
            Runner.Asks = true;
        }),
    ];
}
