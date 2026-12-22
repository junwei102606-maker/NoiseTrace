using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Tests;

public class ModelTests
{
    private static VerificationRun Run(params CheckOutcome[] outcomes) => new()
    {
        Id = Guid.NewGuid(), Mode = VerificationMode.Quick,
        Checks = [.. outcomes.Select((o, i) => new CheckResult { Id = $"c{i}", Group = CheckGroup.System, Outcome = o, Summary = new LocalizedText("x") })],
    };

    /// <summary>What could not run must never look like a success.</summary>
    [Fact]
    public void Only_a_check_that_passed_counts_as_passed()
    {
        Assert.Equal(CheckOutcome.NotRun, Run().Overall);
        Assert.Equal(CheckOutcome.NotConnected, Run(CheckOutcome.NotConnected, CheckOutcome.NotSupported, CheckOutcome.NotRun).Overall);
        Assert.Equal(CheckOutcome.Passed, Run(CheckOutcome.Passed, CheckOutcome.NotConnected).Overall);
        Assert.Equal(CheckOutcome.Failed, Run(CheckOutcome.Passed, CheckOutcome.Failed, CheckOutcome.Attention).Overall);
    }

    [Theory]
    [InlineData(SourceEvidence.None, false)]
    [InlineData(SourceEvidence.Guess, false)]
    [InlineData(SourceEvidence.ComparisonTest, true)]
    [InlineData(SourceEvidence.Technician, true)]
    [InlineData(SourceEvidence.KnownSource, true)]
    public void An_opinion_is_no_known_answer(SourceEvidence evidence, bool reference)
    {
        Assert.Equal(reference, new UserFeedback { Verdict = FeedbackVerdict.Wrong, ActualSource = NoiseSource.Pump, Evidence = evidence }.IsReference);
        Assert.False(new UserFeedback { Verdict = FeedbackVerdict.Correct, Evidence = evidence }.IsReference);
    }
}
