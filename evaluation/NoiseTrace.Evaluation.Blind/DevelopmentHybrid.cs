using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Blind.Synthesis;

namespace NoiseTrace.Evaluation.Blind;

/// <summary>Real recordings of the development split together with invented sensor values.</summary>
internal static class DevelopmentHybrid
{
    public static IEnumerable<EvaluationCase> All(RealAudioLibrary library)
    {
        var c = new CaseList(DataSplit.Development, EvidenceKind.Hybrid, "dev-hybrid", 0x5EED_0002);
        var needed = new List<(string Case, string[] Recordings)>();

        void Add(string id, CaseGroup group, ExpectedAnswer expected, string what, NoiseSource[] truth, NoiseSource[] acceptable, double seconds, int fs, string[] recordings, Action<Scene, Func<string, float[]>> build)
        {
            needed.Add(("dev-hybrid-" + id, recordings));
            c.Add(id, group, expected, what, truth, acceptable, seconds, fs, s =>
            {
                HybridTools.Transparent(s);
                build(s, name => HybridTools.Loop(s, library, name));
            });
        }

        // A steady real sound while the PC does something unrelated: nothing may be blamed on the load.
        Add("steady-fan", CaseGroup.SingleSource, ExpectedAnswer.Undetermined, "Real PC fan at constant speed, invented builds.", [NoiseSource.UnspecifiedFan], Names.SomeFan, 200, 44100, ["pc-fan-2"], (s, loop) =>
        {
            Pc(s, Blocks(s, 0.95, 0.03), Show.Basic);
            s.Add("fan", loop("pc-fan-2"), -38, 0);
        });
        Add("room-with-pc", CaseGroup.SeveralChanges, ExpectedAnswer.Undetermined, "Real room with a PC and a refrigerator, invented game.", [NoiseSource.UnspecifiedFan], [.. Names.SomeFan, NoiseSource.EnvironmentOrExternal, NoiseSource.MainsHum], 240, 44100, ["room-with-pc"], (s, loop) =>
        {
            Pc(s, Blocks(s, 0.4, 0.95), Show.Desktop);
            s.Add("room recording", loop("room-with-pc"), -42, 0);
        });
        Add("server-rack", CaseGroup.SeveralChanges, ExpectedAnswer.Undetermined, "Real server rack, invented load of one PC.", [NoiseSource.UnspecifiedFan], [.. Names.SomeFan, NoiseSource.EnvironmentOrExternal], 180, 48000, ["server-rack-close"], (s, loop) =>
        {
            Pc(s, Blocks(s, 0.9, 0.9), Show.Full);
            s.Add("rack", loop("server-rack-close"), -34, 0);
        });
        Add("old-monitor", CaseGroup.UnknownSound, ExpectedAnswer.Undetermined, "Real whine of a tube television, invented game.", [], [NoiseSource.Unknown, NoiseSource.EnvironmentOrExternal], 180, 48000, ["crt-whine", "pc-running-3"], (s, loop) =>
        {
            Pc(s, Blocks(s, 0.3, 0.95), Show.Basic);
            s.Add("television", loop("crt-whine"), -46, 0);
            s.Add("room recording", loop("pc-running-3"), -54, 0);
        });

        // Real electronic noise that comes and goes with an invented load.
        Add("buzz-with-gpu", CaseGroup.SingleSource, ExpectedAnswer.Source, "Real electronic buzz, faded in step with an invented graphics load.", [NoiseSource.GpuElectronics], [NoiseSource.GpuElectronics, NoiseSource.PowerSupplyElectronics], 220, 44100, ["psu-buzz-1", "pc-running-3"], (s, loop) =>
        {
            var pc = Pc(s, Blocks(s, 0.12, 0.95), Show.Desktop);
            s.Add("buzz", Faded(s, HybridTools.HighPassed(s, loop("psu-buzz-1"), 3500), Share(pc.GpuPower)), -46, 0);
            s.Add("room recording", loop("pc-running-3"), -50, 0);
        });
        Add("buzz-with-cpu", CaseGroup.SingleSource, ExpectedAnswer.Source, "Real electronic buzz, faded in step with an invented processor load.", [NoiseSource.CpuPowerDelivery], [NoiseSource.CpuPowerDelivery, NoiseSource.PowerSupplyElectronics], 220, 44100, ["psu-buzz-2", "pc-fan-3"], (s, loop) =>
        {
            var pc = Pc(s, Blocks(s, 0.97, 0.03), Show.Desktop);
            s.Add("buzz", Faded(s, HybridTools.HighPassed(s, loop("psu-buzz-2"), 3500), Share(pc.CpuPower)), -47, 0);
            s.Add("room recording", loop("pc-fan-3"), -52, 0);
        });
        Add("charger", CaseGroup.SingleSource, ExpectedAnswer.Source, "Real buzz of a battery charger, present only while the invented charger is connected.", [NoiseSource.ChargerOrAdapter], Names.Charger, 230, 44100, ["charger-buzz", "room-with-pc"], (s, loop) =>
        {
            var ac = World.During(s, (18, 52), (75, 101), (133, 170), (192, 215));
            var pc = Notebook(s, ac);
            s.Add("charger", Faded(s, HybridTools.HighPassed(s, loop("charger-buzz"), 2200), ac.Lag(0.08)), -45, 0);
            s.Add("room recording", loop("room-with-pc"), -52, 0);
        });
        Add("charger-guided", CaseGroup.SingleSource, ExpectedAnswer.Source, "Guided test with the real buzz of a battery charger.", [NoiseSource.ChargerOrAdapter], Names.Charger, 172, 44100, ["charger-buzz", "pc-running-3"], (s, loop) =>
        {
            s.GuidedTestId = "charger";
            var on = new List<(double, double)>();
            for (var k = 0; k < 3; k++)
            {
                var t = 2 + 56.0 * k;
                s.AddSegment("ac-off", k + 1, t, t + 22);
                s.AddSegment("ac-on", k + 1, t + 28, t + 50);
                on.Add((t + 25, t + 53));
            }
            var ac = World.During(s, [.. on]);
            Notebook(s, ac);
            s.Add("charger", Faded(s, HybridTools.HighPassed(s, loop("charger-buzz"), 2200), ac.Lag(0.08)), -47, 0);
            s.Add("room recording", loop("pc-running-3"), -52, 0);
        });

        // Real disks.
        Add("disk-busy", CaseGroup.SingleSource, ExpectedAnswer.Source, "Real hard disk: its idle and its busy sound follow an invented activity.", [NoiseSource.HardDisk], Names.Disk, 210, 44100, ["disk-seagate-1999"], (s, _) =>
        {
            var pc = Pc(s, Disk(s), Show.Desktop);
            var busy = pc.Activity.Disk.Average(0.3).Map(v => Math.Clamp(v * 2, 0, 1));
            s.Add("disk busy", Faded(s, HybridTools.Loop(s, library, "disk-seagate-1999", 56, 86), busy), -36, 0);
            s.Add("disk idle", Faded(s, HybridTools.Loop(s, library, "disk-seagate-1999", 117.5, 127), busy.Map(v => 1 - v)), -39, 0);
        });
        Add("disk-broken-unrelated", CaseGroup.UnknownSound, ExpectedAnswer.Undetermined, "Real clicks of a broken disk; the invented readings have nothing to do with them.", [NoiseSource.HardDisk], [NoiseSource.HardDisk, NoiseSource.MechanicalContactOrResonance], 200, 44100, ["disk-broken"], (s, _) =>
        {
            Pc(s, Blocks(s, 0.9, 0.05), Show.Basic & ~Show.Disk);
            s.Add("disk", HybridTools.Loop(s, library, "disk-broken", 0, 48), -40, 0);
        });

        // A real fan whose speed is changed together with an invented reading.
        Add("fan-with-speed", CaseGroup.SingleSource, ExpectedAnswer.Source, "Real PC fan, played faster and slower in step with an invented speed.", [NoiseSource.CpuFan], Names.CpuFan, 280, 44100, ["pc-fan-old", "pc-fan-3"], (s, loop) =>
        {
            var pc = Pc(s, Blocks(s, 0.97, 0.03), Show.Desktop, new PcSpec { CpuFan = (900, 1900), CpuSinkSeconds = 28, CpuMaxW = 135 });
            s.Add("fan", HybridTools.WithSpeed(s, loop("pc-fan-old"), pc.CpuFan.Map(v => v / 1500)), -38, 0);
            s.Add("room recording", loop("pc-fan-3"), -58, 0);
        });

        // Real sounds of the house.
        Add("fridge", CaseGroup.Environment, ExpectedAnswer.External, "Real refrigerator on its own schedule, invented load.", [], [NoiseSource.EnvironmentOrExternal, NoiseSource.MainsHum], 300, 48000, ["fridge-compressor-1", "pc-running-3"], (s, loop) =>
        {
            Pc(s, Blocks(s, 0.9, 0.05), Show.Basic);
            s.Add("fridge", Faded(s, loop("fridge-compressor-1"), World.During(s, (0, 66), (118, 191), (247, 300)).Lag(0.4)), -40, 0);
            s.Add("room recording", loop("pc-running-3"), -53, 0);
        });
        Add("voices", CaseGroup.Environment, ExpectedAnswer.External, "Real conversation, invented game.", [], [NoiseSource.EnvironmentOrExternal], 200, 44100, ["voices-conference", "pc-fan-3"], (s, loop) =>
        {
            Pc(s, Blocks(s, 0.4, 0.95), Show.Desktop);
            s.Add("voices", Faded(s, loop("voices-conference"), World.During(s, (12, 71), (103, 178)).Lag(0.5)), -36, 0);
            s.Add("room recording", loop("pc-fan-3"), -52, 0);
        });
        Add("steps", CaseGroup.Environment, ExpectedAnswer.External, "Real steps from the floor above, invented builds.", [], [NoiseSource.EnvironmentOrExternal], 200, 44100, ["steps-upstairs"], (s, loop) =>
        {
            Pc(s, Blocks(s, 0.95, 0.03), Show.Desktop);
            s.Add("steps", loop("steps-upstairs"), -36, 0);
        });
        Add("buzz-and-television", CaseGroup.MixedSources, ExpectedAnswer.Source, "Real electronic buzz in step with an invented graphics load, and a real television.", [NoiseSource.GpuElectronics], [NoiseSource.GpuElectronics, NoiseSource.PowerSupplyElectronics, NoiseSource.EnvironmentOrExternal], 240, 48000, ["psu-buzz-2", "television-in-room"], (s, loop) =>
        {
            var pc = Pc(s, Blocks(s, 0.15, 0.97), Show.Basic);
            s.Add("buzz", Faded(s, HybridTools.HighPassed(s, loop("psu-buzz-2"), 3500), Share(pc.GpuPower)), -44, 0);
            s.Add("television", loop("television-in-room"), -44, 0);
        });

        var missing = needed.Where(n => n.Recordings.Any(r => library.Get(r) is null)).Select(n => n.Case).ToHashSet();
        return c.Cases.Where(x => !missing.Contains(x.Id)).Select(x => x with { Recordings = needed.First(n => n.Case == x.Id).Recordings });
    }

    private static Activity Blocks(Scene s, double cpu, double gpu)
    {
        var r = s.Rng.Fork("blocks");
        IEnumerable<Phase> Phases()
        {
            yield return new Phase(r.U(8, 22), 0.05, 0.03);
            while (true)
            {
                yield return new Phase(r.U(14, 38), cpu, gpu, gpu > 0.5 ? 90 : 0, 0.05);
                yield return new Phase(r.U(10, 28), 0.05, 0.03);
            }
        }
        return Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases());
    }

    private static Activity Disk(Scene s)
    {
        var r = s.Rng.Fork("blocks");
        IEnumerable<Phase> Phases()
        {
            while (true)
            {
                yield return new Phase(r.U(9, 24), 0.05, 0.03);
                yield return new Phase(r.U(9, 26), 0.1, 0.03, 0, 0.85);
            }
        }
        return Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases());
    }

    private static Pc Pc(Scene s, Activity activity, Show show, PcSpec? spec = null)
    {
        var pc = new Pc(s, spec ?? new PcSpec { CpuFan = (750, 1000) }, activity);
        pc.AddSensors(show);
        return pc;
    }

    private static Pc Notebook(Scene s, Curve ac)
    {
        var pc = new Pc(s, new PcSpec { CpuIdleW = 5, CpuMaxW = 28, GpuIdleW = 2, GpuMaxW = 12 }, Activity.From(s.Rng.Fork("activity"), s.Seconds, [new Phase(1000, 0.06, 0.03)]));
        pc.AddSensors(Show.Notebook);
        pc.AddBattery(ac, 55, 40);
        return pc;
    }

    /// <summary>Power as a share of its range, 0..1.</summary>
    private static Curve Share(Curve watts)
    {
        double low = watts.Min, high = watts.Max;
        return watts.Map(v => Math.Clamp((v - low - 0.15 * (high - low)) / (0.85 * (high - low)), 0, 1));
    }

    private static float[] Faded(Scene s, float[] x, Curve gain)
    {
        Dsp.Gain(x, s.Fs, gain);
        return x;
    }
}
