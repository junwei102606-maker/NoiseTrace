using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Simulation;

namespace NoiseTrace.Evaluation;

/// <summary>
/// The demonstration PCs under conditions they were never tuned for: the responsible sensor is missing, readings are late and
/// noisy or belong to another moment, or the microphone spoils the sound. Development cases; they may be looked at.
/// </summary>
internal static class StressCases
{
    private static readonly NoiseSource[] Fans = [NoiseSource.GpuFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.UnspecifiedFan];
    private static readonly NoiseSource[] Case = [NoiseSource.CaseFan, NoiseSource.MechanicalContactOrResonance, NoiseSource.UnspecifiedFan];
    private static readonly NoiseSource[] Tick = [NoiseSource.CpuFan, NoiseSource.MechanicalContactOrResonance, NoiseSource.UnspecifiedFan];

    public static IReadOnlyList<EvaluationCase> Load()
    {
        var cases = new List<EvaluationCase>();
        foreach (var seed in new long[] { 41, 42, 43, 44, 45 })
        {
            // The part that makes the sound has no sensor. A more general answer (some fan) can still be right.
            Add("no-gpu-sensors", "gpu-coil-whine", ExpectedAnswer.Undetermined, [NoiseSource.GpuElectronics, .. Fans], [], CaseGroup.SeveralChanges, t => Without(t, SensorRole.GpuPower, SensorRole.GpuLoad, SensorRole.FrameRate, SensorRole.GpuFanRpm, SensorRole.GpuFanPercent));
            Add("no-case-fan", "fan-resonance", ExpectedAnswer.Undetermined, [NoiseSource.CaseFan, NoiseSource.MechanicalContactOrResonance, NoiseSource.CpuFan, NoiseSource.UnspecifiedFan], [], CaseGroup.UnknownSound, t => Without(t, SensorRole.CaseFanRpm));
            Add("no-cpu-fan", "periodic-tick", ExpectedAnswer.Undetermined, [NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.MechanicalContactOrResonance, NoiseSource.UnspecifiedFan], [], CaseGroup.UnknownSound, t => Without(t, SensorRole.CpuFanRpm));
            Add("no-ac-state", "laptop-charger-buzz", ExpectedAnswer.Undetermined, [NoiseSource.ChargerOrAdapter, .. Fans], [], CaseGroup.UnknownSound, t => Without(t, SensorRole.AcOnline, SensorRole.BatteryRate, SensorRole.BatteryLevel));
            // Readings as poor as those of many boards.
            Add("late", "gpu-coil-whine", ExpectedAnswer.Source, [NoiseSource.GpuElectronics, .. Fans], [NoiseSource.GpuElectronics], CaseGroup.SingleSource, t => Poor(t, 2.5, 0.03, seed));
            Add("late", "fan-resonance", ExpectedAnswer.Source, [.. Case, NoiseSource.CpuFan], Case, CaseGroup.SingleSource, t => Poor(t, 2.5, 0.015, seed));
            Add("late", "periodic-tick", ExpectedAnswer.Source, [.. Tick, NoiseSource.CaseFan], Tick, CaseGroup.SingleSource, t => Poor(t, 2.5, 0.015, seed));
            Add("late", "laptop-charger-buzz", ExpectedAnswer.Source, [NoiseSource.ChargerOrAdapter, .. Fans], [NoiseSource.ChargerOrAdapter], CaseGroup.SingleSource, t => Poor(t, 2.5, 0.03, seed));
            // Readings of another recording: nothing may be blamed on them.
            Add("foreign", "gpu-coil-whine", ExpectedAnswer.Undetermined, [NoiseSource.GpuElectronics, .. Fans], [], CaseGroup.UnknownSound, _ => Render("unrelated-tone", seed + 500).ToTelemetrySeries());
            Add("foreign", "fan-resonance", ExpectedAnswer.Undetermined, [NoiseSource.CaseFan, NoiseSource.MechanicalContactOrResonance, NoiseSource.CpuFan, NoiseSource.UnspecifiedFan], [], CaseGroup.UnknownSound, _ => Render("periodic-tick", seed + 500).ToTelemetrySeries());
            // Microphones that spoil the sound.
            Add("agc", "gpu-coil-whine", ExpectedAnswer.Source, [NoiseSource.GpuElectronics, .. Fans], [NoiseSource.GpuElectronics], CaseGroup.PoorQuality, null, new SimulationControls { Processing = MicrophoneProcessing.AutomaticGain });
            Add("suppression", "unrelated-tone", ExpectedAnswer.External, Fans, [], CaseGroup.PoorQuality, null, new SimulationControls { Processing = MicrophoneProcessing.NoiseSuppression });
            Add("suppression", "gpu-coil-whine", ExpectedAnswer.Source, [NoiseSource.GpuElectronics, .. Fans], [NoiseSource.GpuElectronics], CaseGroup.PoorQuality, null, new SimulationControls { Processing = MicrophoneProcessing.NoiseSuppression });
            Add("clipped", "unrelated-tone", ExpectedAnswer.External, Fans, [], CaseGroup.PoorQuality, null, new SimulationControls { MicrophoneGainDb = 52 });

            void Add(string how, string id, ExpectedAnswer expected, NoiseSource[] truth, NoiseSource[] acceptable, CaseGroup group, Func<TelemetrySeries, TelemetrySeries>? change, SimulationControls? controls = null) => cases.Add(new EvaluationCase
            {
                Id = $"{id}/{how}/{seed}", Group = group, Kind = EvidenceKind.Simulated, Split = DataSplit.Development, Description = $"Demonstration PC \"{id}\", {how}",
                Expected = expected, TrueSources = truth, AcceptableSources = acceptable,
                Render = () =>
                {
                    var r = Render(id, seed, controls);
                    return new CaseRecording { Audio = r.Audio, SampleRate = r.SampleRate, Telemetry = change?.Invoke(r.ToTelemetrySeries()) ?? r.ToTelemetrySeries() };
                },
            });
        }
        return cases;
    }

    private static SimulatedRecording Render(string id, long seed, SimulationControls? controls = null) =>
        ScenarioRenderer.Render(id, new RenderOptions { Seconds = 200, Seed = seed, Controls = controls ?? new SimulationControls() });

    private static TelemetrySeries Without(TelemetrySeries t, params SensorRole[] roles)
    {
        var keep = Enumerable.Range(0, t.Sensors.Count).Where(i => !roles.Contains(t.Sensors[i].Role)).ToArray();
        return new TelemetrySeries { Time = t.Time, Sensors = [.. keep.Select(i => t.Sensors[i])], Values = [.. keep.Select(i => t.Values[i])] };
    }

    /// <summary>Readings that arrive late, scatter, and are missing now and then.</summary>
    private static TelemetrySeries Poor(TelemetrySeries t, double delay, double scatter, long seed)
    {
        var random = new Random((int)seed);
        return new TelemetrySeries
        {
            Sensors = t.Sensors, Time = [.. t.Time.Select(x => x + delay)],
            Values = [.. t.Values.Select((v, s) => t.Sensors[s].Kind == SensorKind.State ? v : [.. v.Select(x => random.NextDouble() < 0.05 ? float.NaN : (float)(x * (1 + scatter * (random.NextDouble() + random.NextDouble() - 1))))])],
        };
    }
}