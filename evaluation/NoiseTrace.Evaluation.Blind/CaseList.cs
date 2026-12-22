using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Blind.Synthesis;

namespace NoiseTrace.Evaluation.Blind;

/// <summary>Collects cases of one split and kind and gives them their numbers and seeds.</summary>
internal sealed class CaseList(DataSplit split, EvidenceKind kind, string prefix, ulong seed)
{
    public List<EvaluationCase> Cases { get; } = [];

    /// <param name="id">Short name, unique within the list.</param>
    /// <param name="truth">What can really be heard from the PC, loudest first.</param>
    /// <param name="acceptable">Sources that may be named without being wrong.</param>
    /// <param name="build">Puts the scene together. The random stream of the scene depends on the id only.</param>
    public void Add(string id, CaseGroup group, ExpectedAnswer expected, string description, NoiseSource[] truth, NoiseSource[] acceptable,
        double seconds, int fs, Action<Scene> build)
    {
        var full = $"{prefix}-{id}";
        var own = new Rng(seed).Fork(full).Next();
        Cases.Add(new EvaluationCase
        {
            Id = full, Group = group, Kind = kind, Split = split, Description = description, Expected = expected,
            TrueSources = truth, AcceptableSources = acceptable,
            Render = () =>
            {
                var scene = new Scene(own, seconds, fs);
                build(scene);
                return scene.Finish();
            },
        });
    }
}

/// <summary>Sources that are right for a given part, from the exact name to the more general one.</summary>
internal static class Names
{
    public static readonly NoiseSource[] None = [];
    public static readonly NoiseSource[] CpuFan = [NoiseSource.CpuFan, NoiseSource.UnspecifiedFan, NoiseSource.Airflow];
    public static readonly NoiseSource[] GpuFan = [NoiseSource.GpuFan, NoiseSource.UnspecifiedFan, NoiseSource.Airflow];
    public static readonly NoiseSource[] CaseFan = [NoiseSource.CaseFan, NoiseSource.UnspecifiedFan, NoiseSource.Airflow];
    public static readonly NoiseSource[] PsuFan = [NoiseSource.PowerSupplyFan, NoiseSource.UnspecifiedFan, NoiseSource.Airflow];
    /// <summary>It is clearly a fan, but nothing in the data tells which.</summary>
    public static readonly NoiseSource[] SomeFan = [NoiseSource.UnspecifiedFan, NoiseSource.Airflow];
    public static readonly NoiseSource[] Gpu = [NoiseSource.GpuElectronics];
    public static readonly NoiseSource[] Vrm = [NoiseSource.CpuPowerDelivery];
    public static readonly NoiseSource[] Charger = [NoiseSource.ChargerOrAdapter];
    public static readonly NoiseSource[] Disk = [NoiseSource.HardDisk];
}
