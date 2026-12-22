using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Simulation;

namespace NoiseTrace.Evaluation;

/// <summary>
/// The demonstration PCs of the application, at several random seeds. The thresholds of the diagnosis were developed on
/// them, so good results here are expected and prove nothing; bad ones show that something broke.
/// </summary>
internal static class RegressionCases
{
    private static readonly long[] Seeds = [7, 1001, 2002, 3003];

    private static readonly NoiseSource[] Fans = [NoiseSource.GpuFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.UnspecifiedFan];

    public static IReadOnlyList<EvaluationCase> Load()
    {
        var cases = new List<EvaluationCase>();
        foreach (var seed in Seeds)
        {
            Add("gpu-coil-whine", ExpectedAnswer.Source, [NoiseSource.GpuElectronics, .. Fans], [NoiseSource.GpuElectronics], CaseGroup.SingleSource);
            Add("laptop-charger-buzz", ExpectedAnswer.Source, [NoiseSource.ChargerOrAdapter], [NoiseSource.ChargerOrAdapter], CaseGroup.SingleSource);
            Add("fan-resonance", ExpectedAnswer.Source, [NoiseSource.CaseFan, NoiseSource.MechanicalContactOrResonance, NoiseSource.CpuFan], [NoiseSource.CaseFan, NoiseSource.MechanicalContactOrResonance, NoiseSource.UnspecifiedFan], CaseGroup.SingleSource);
            Add("periodic-tick", ExpectedAnswer.Source, [NoiseSource.CpuFan, NoiseSource.MechanicalContactOrResonance, NoiseSource.CaseFan], [NoiseSource.CpuFan, NoiseSource.MechanicalContactOrResonance, NoiseSource.UnspecifiedFan], CaseGroup.SingleSource);
            Add("unrelated-tone", ExpectedAnswer.External, Fans, [], CaseGroup.Environment);
            // Graphics card and processor always rise together: "one of the two" is as far as an expert could go.
            Add("confounded-load", ExpectedAnswer.Undetermined, [NoiseSource.GpuElectronics, .. Fans], [], CaseGroup.SeveralChanges);
            Add("quiet-baseline", ExpectedAnswer.Nothing, Fans, [], CaseGroup.Normal);
            // Knocks and dropped things in the room: neither the PC nor "nothing".
            Add("external-noise", ExpectedAnswer.External, Fans, [], CaseGroup.Environment);
            // The pump hardly changes its speed and the power supply and the disk have no reading that varies with the sound.
            Add("idle-hum", ExpectedAnswer.Undetermined, [NoiseSource.PowerSupplyElectronics, NoiseSource.Pump, NoiseSource.HardDisk, NoiseSource.CaseFan, NoiseSource.MainsHum], [], CaseGroup.MixedSources);
            Add("gpu-coil-whine", ExpectedAnswer.Undetermined, [NoiseSource.GpuElectronics, .. Fans], [], CaseGroup.PoorQuality, 25);

            // The shortest guided test a user can choose: two rounds of 15 s. The whine is there with every game and never without.
            Guided(2, 15);

            void Guided(int rounds, double length)
            {
                var segments = new List<SessionSegment>();
                for (var r = 1; r <= rounds; r++)
                    foreach (var condition in (string[])["custom-a", "custom-b"])
                        segments.Add(new SessionSegment { Id = $"{condition}#{r}", Condition = condition, Repeat = r, Label = LocalizedText.Literal(condition), Start = segments.Count * (length + 5) + 5, End = (segments.Count + 1) * (length + 5) });
                cases.Add(new EvaluationCase
                {
                    Id = $"gpu-coil-whine/guided-{rounds}x{length:0}/{seed}", Group = CaseGroup.SeveralChanges, Kind = EvidenceKind.Simulated, Split = DataSplit.Development,
                    Description = $"Guided test, {rounds} rounds of {length:0} s idle and game", Expected = ExpectedAnswer.Undetermined, TrueSources = [NoiseSource.GpuElectronics, .. Fans],
                    PlausibleParts = [NoiseSource.GpuElectronics, NoiseSource.CpuPowerDelivery, NoiseSource.PowerSupplyElectronics],
                    Render = () =>
                    {
                        var r = ScenarioRenderer.Render("gpu-coil-whine", new RenderOptions
                        {
                            Seconds = segments[^1].End + 1, Seed = seed, ControlsAt = t => new SimulationControls { Workload = segments.FirstOrDefault(s => t < s.End)?.Condition == "custom-b" ? Workload.Game : Workload.Idle },
                        });
                        return new CaseRecording { Audio = r.Audio, SampleRate = r.SampleRate, Telemetry = r.ToTelemetrySeries(), Segments = segments, GuidedTestId = "custom" };
                    },
                });
            }

            void Add(string id, ExpectedAnswer expected, NoiseSource[] truth, NoiseSource[] acceptable, CaseGroup group, double seconds = 240) => cases.Add(new EvaluationCase
            {
                Id = $"{id}/{seconds:0}s/{seed}", Group = group, Kind = EvidenceKind.Simulated, Split = DataSplit.Development, Description = $"Demonstration PC \"{id}\", {seconds:0} s",
                Expected = expected, TrueSources = truth, AcceptableSources = acceptable,
                Render = () =>
                {
                    var r = ScenarioRenderer.Render(id, new RenderOptions { Seconds = seconds, Seed = seed });
                    return new CaseRecording { Audio = r.Audio, SampleRate = r.SampleRate, Telemetry = r.ToTelemetrySeries() };
                },
            });
        }
        return cases;
    }
}