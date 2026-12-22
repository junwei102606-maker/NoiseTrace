using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Locked.Synthesis;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>A case together with the scene it is rendered from, which the self check needs.</summary>
internal sealed record Draft(EvaluationCase Case, Scene Scene);

/// <summary>The simulated part: sounds and readings are both invented.</summary>
internal static class SimulatedCases
{
    public static IReadOnlyList<Draft> All() =>
    [
        .. ElectronicsCases.All(), .. RotorCases.All(), .. DiskCases.All(), .. SeveralPartsCases.All(),
        .. UndeterminedCases.All(), .. OutsideCases.All(), .. OrdinaryCases.All(),
    ];
}

/// <summary>Collects the cases of one file. The number is part of the seed: append new cases, do not insert them.</summary>
internal sealed class CaseList(int first, EvidenceKind kind = EvidenceKind.Simulated)
{
    private int _next = first;

    public List<Draft> Drafts { get; } = [];

    /// <param name="heard">Parts of the PC that can be heard, loudest first.</param>
    /// <param name="right">Sources that may be named, see <see cref="EvaluationCase.AcceptableSources"/>.</param>
    /// <param name="possible">Parts that cannot be ruled out, for undeterminable cases.</param>
    /// <param name="also">Present, but not the main impression.</param>
    public void Add(CaseGroup group, ExpectedAnswer expected, SoundCharacter character, string description, Action<Scene> setUp,
        NoiseSource[]? heard = null, NoiseSource[]? right = null, NoiseSource[]? possible = null, SoundCharacter also = SoundCharacter.None)
    {
        var id = $"locked11-{_next++}";
        var scene = new Scene(id);
        setUp(scene);
        Drafts.Add(new Draft(new EvaluationCase
        {
            Id = id, Group = group, Kind = kind, Split = DataSplit.Test, Description = description, Expected = expected,
            TrueSources = heard ?? [], AcceptableSources = right ?? [], PlausibleParts = possible ?? [], Character = character, AlsoAcceptable = also,
            Conditions = scene.Conditions(heard?.Length ?? 0),
            // A scene draws random numbers while it is set up, so every rendering starts with a new one.
            Render = () => { var s = new Scene(id); setUp(s); return s.Render(); },
        }, scene));
    }
}
