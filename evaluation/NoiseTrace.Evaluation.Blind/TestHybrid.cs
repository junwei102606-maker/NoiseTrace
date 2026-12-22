using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Blind.Synthesis;

namespace NoiseTrace.Evaluation.Blind;

/// <summary>LOCKED. Real recordings of the test split together with invented sensor values, for the final measurement.</summary>
internal static class TestHybrid
{
    private const ExpectedAnswer Source = ExpectedAnswer.Source, Undetermined = ExpectedAnswer.Undetermined, External = ExpectedAnswer.External;
    private static readonly NoiseSource[] FromOutside = [NoiseSource.EnvironmentOrExternal, NoiseSource.Unknown];
    private static readonly NoiseSource[] OutsideHum = [NoiseSource.EnvironmentOrExternal, NoiseSource.MainsHum, NoiseSource.Unknown];
    private static readonly NoiseSource[] GpuOrSupply = [NoiseSource.GpuElectronics, NoiseSource.PowerSupplyElectronics];

    public static IEnumerable<EvaluationCase> All(RealAudioLibrary library)
    {
        var c = new CaseList(DataSplit.Development, EvidenceKind.Hybrid, "test-hybrid", 0x7E57_CA5E_0022);
        var needed = new List<(string Case, string[] Recordings)>();

        void Add(string id, CaseGroup group, ExpectedAnswer expected, string what, NoiseSource[] truth, NoiseSource[] acceptable, double seconds, int fs, string[] recordings, Action<Scene, Loops> build)
        {
            needed.Add(("test-hybrid-" + id, recordings));
            c.Add(id, group, expected, what, truth, acceptable, seconds, fs, s =>
            {
                HybridTools.Transparent(s);
                build(s, new Loops(s, library));
            });
        }

        // --- A real sound that has nothing to do with the readings ---
        void Steady(string id, string recording, string what, NoiseSource[] truth, NoiseSource[] acceptable, double seconds, int fs, Func<Scene, Activity> activity, Show show, double db, double from = 0, double to = double.PositiveInfinity) =>
            Add(id, CaseGroup.SeveralChanges, Undetermined, what, truth, acceptable, seconds, fs, [recording], (s, x) =>
            {
                Pc(s, activity(s), show);
                s.Add("recording", x.Loop(recording, from, to), db, 0);
            });
        Steady("fan-a", "pc-fan-1", "Real PC fan, invented game.", [NoiseSource.UnspecifiedFan], Names.SomeFan, 230, 48000, s => TestActivity.RoundsWithMenu(s, 300, 0.7), Show.Basic, -36);
        Steady("fan-b", "inside-pc", "Real recording inside a PC, invented renders on the processor.", [NoiseSource.UnspecifiedFan], Names.SomeFan, 210, 44100, s => TestActivity.Render(s, false), Show.Desktop, -38);
        Steady("fan-c", "disk-rack-fan", "Real fan of a disk rack, invented surges.", [NoiseSource.UnspecifiedFan], Names.SomeFan, 190, 44100, TestActivity.Surges, Show.Full, -34);
        Steady("server-a", "file-server", "Real file server, invented load of one PC.", [NoiseSource.UnspecifiedFan, NoiseSource.HardDisk], [.. Names.SomeFan, NoiseSource.HardDisk], 240, 44100, s => TestActivity.Independent(s), Show.Full, -37, 10, 118);
        Steady("server-b", "data-centre", "Real data centre, invented benchmark.", [NoiseSource.UnspecifiedFan], [.. Names.SomeFan, NoiseSource.EnvironmentOrExternal], 200, 48000, TestActivity.Benchmark, Show.Basic, -33);
        Steady("pc-a", "pc-quadcore", "Real PC running evenly, invented use of processor and graphics card.", [NoiseSource.UnspecifiedFan], [.. Names.SomeFan, NoiseSource.HardDisk], 280, 44100, s => TestActivity.Independent(s, 0.3), Show.Desktop, -39, 14, 136);
        Steady("pc-b", "pc-running-2", "Real PC with several steady tones, invented game and encoding.", [NoiseSource.UnspecifiedFan], [.. Names.SomeFan, NoiseSource.Unknown], 220, 44100, TestActivity.Streaming, Show.Desktop, -40);
        Steady("pump-a", "water-pump-slow", "Real water pump, invented stairs of load.", [NoiseSource.Pump], [NoiseSource.Pump, .. OutsideHum], 200, 48000, s => TestActivity.Stairs(s, true), Show.Desktop, -35);
        Steady("fan-restless", "laptop-fan-unbalanced", "Real worn notebook fan that changes its speed by itself, invented office work.", [NoiseSource.UnspecifiedFan], [.. Names.SomeFan, NoiseSource.MechanicalContactOrResonance], 200, 48000, TestActivity.Office, Show.Notebook, -38, 14, 53);
        Steady("room-with-devices", "editing-room", "Real room with three computers and mouse clicks, invented export.", [NoiseSource.UnspecifiedFan], [.. Names.SomeFan, NoiseSource.EnvironmentOrExternal, NoiseSource.MainsHum], 230, 44100, TestActivity.Export, Show.Basic, -39, 12);

        // --- Real electronic noise in step with an invented reading ---
        Add("whine-gpu-a", CaseGroup.SingleSource, Source, "Real notebook coil whine (with its fan hiss) in step with an invented graphics load.", [NoiseSource.GpuElectronics], [.. GpuOrSupply, .. Names.SomeFan], 240, 48000, ["coil-laptop-loud", "data-centre"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Benchmark(s), Show.Desktop);
            s.Add("whine", Faded(s, HybridTools.HighPassed(s, x.Loop("coil-laptop-loud"), 2100), Share(pc.GpuPower)), -39, 0);
            s.Add("room recording", x.Loop("data-centre"), -50, 0);
        });
        Add("whine-gpu-b", CaseGroup.SingleSource, Source, "Real tones of a faulty power supply in step with invented surges of the graphics card.", [NoiseSource.GpuElectronics], GpuOrSupply, 200, 44100, ["psu-faulty-on", "pc-fan-1"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Surges(s), Show.Basic);
            s.Add("whine", Faded(s, HybridTools.HighPassed(s, x.Loop("psu-faulty-on"), 4300), Share(pc.GpuPower)), -45, 0);
            s.Add("room recording", x.Loop("pc-fan-1"), -50, 0);
        });
        Add("whine-gpu-c", CaseGroup.SingleSource, Source, "Real electronic squeal in step with invented stairs of graphics load.", [NoiseSource.GpuElectronics], GpuOrSupply, 230, 44100, ["charger-squeal", "inside-pc"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Stairs(s, true), Show.Desktop);
            s.Add("whine", Faded(s, HybridTools.HighPassed(s, x.Loop("charger-squeal", 45.2, 50.6), 2500), Share(pc.GpuPower)), -45, 0);
            s.Add("room recording", x.Loop("inside-pc"), -48, 0);
        });
        Add("whine-both", CaseGroup.SingleSource, Source, "Real tones of a faulty power supply that follow the invented total power, whichever part draws it.", [NoiseSource.PowerSupplyElectronics], [NoiseSource.PowerSupplyElectronics], 320, 44100, ["psu-faulty-on", "disk-rack-fan"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Independent(s, 0.2), Show.Desktop, new PcSpec { CpuMaxW = 190, GpuMaxW = 205, CpuKelvinPerWatt = 0.28, CpuFan = (700, 950) });
            s.Add("whine", Faded(s, HybridTools.HighPassed(s, x.Loop("psu-faulty-on"), 4300), Share(pc.SystemPower)), -43, 0);
            s.Add("room recording", x.Loop("disk-rack-fan"), -51, 0);
        });
        Add("whine-with-everything", CaseGroup.SeveralChanges, Undetermined, "Real electronic squeal while every invented reading rises and falls together.", [NoiseSource.GpuElectronics], [.. GpuOrSupply, NoiseSource.CpuPowerDelivery], 240, 44100, ["charger-squeal", "data-centre"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Streaming(s), Show.Desktop);
            s.Add("whine", Faded(s, HybridTools.HighPassed(s, x.Loop("charger-squeal", 45.2, 50.6), 2500), Share(pc.GpuPower)), -44, 0);
            s.Add("room recording", x.Loop("data-centre"), -49, 0);
        });
        Add("charger-a", CaseGroup.SingleSource, Source, "Real squeal of a battery charger while the invented charger is connected.", [NoiseSource.ChargerOrAdapter], Names.Charger, 260, 48000, ["charger-squeal", "room-tone-office"], (s, x) =>
        {
            var ac = World.During(s, (0, 33), (58, 71), (99, 156), (170, 188), (221, 260));
            Notebook(s, ac, TestActivity.Office(s));
            s.Add("charger", Faded(s, HybridTools.HighPassed(s, x.Loop("charger-squeal", 45.2, 50.6), 2500), ac.Lag(0.06)), -48, 0);
            s.Add("room recording", x.Loop("room-tone-office"), -52, 0);
        });
        Add("charger-pulses", CaseGroup.SingleSource, Source, "Real pulses of a battery charger while the invented charger is connected.", [NoiseSource.ChargerOrAdapter], Names.Charger, 240, 44100, ["charger-pulses", "pc-running-2"], (s, x) =>
        {
            var ac = World.During(s, (22, 65), (96, 131), (160, 214));
            Notebook(s, ac, TestActivity.Film(s));
            s.Add("charger", Faded(s, HybridTools.HighPassed(s, x.Loop("charger-pulses"), 6000), ac.Lag(0.06)), -45, 0);
            s.Add("room recording", x.Loop("pc-running-2"), -52, 0);
        });
        Add("charger-guided", CaseGroup.SingleSource, Source, "Guided test with the real squeal of a battery charger, four repeats.", [NoiseSource.ChargerOrAdapter], Names.Charger, 180, 44100, ["charger-squeal", "disk-rack-fan"], (s, x) =>
        {
            s.GuidedTestId = "charger";
            var on = new List<(double, double)>();
            for (var k = 0; k < 4; k++)
            {
                var t = 1 + 44.0 * k;
                s.AddSegment("ac-off", k + 1, t, t + 17);
                s.AddSegment("ac-on", k + 1, t + 22, t + 39);
                on.Add((t + 19, t + 41.5));
            }
            var ac = World.During(s, [.. on]);
            Notebook(s, ac, TestActivity.Nothing(s));
            s.Add("charger", Faded(s, HybridTools.HighPassed(s, x.Loop("charger-squeal", 45.2, 50.6), 2500), ac.Lag(0.06)), -49, 0);
            s.Add("room recording", x.Loop("disk-rack-fan"), -50, 0);
        });

        // --- Real disks ---
        Add("disk-a", CaseGroup.SingleSource, Source, "Real head movements in step with an invented virus scan.", [NoiseSource.HardDisk], Names.Disk, 240, 44100, ["disk-random-seek", "pc-fan-1"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Scan(s), Show.Basic);
            s.Add("disk", Faded(s, HybridTools.HighPassed(s, x.Loop("disk-random-seek"), 300), Busy(pc)), -43, 0);
            s.Add("room recording", x.Loop("pc-fan-1"), -53, 0);
        });
        Add("disk-b", CaseGroup.SingleSource, Source, "Real old disk whose busy and idle sound follow an invented activity.", [NoiseSource.HardDisk], Names.Disk, 230, 44100, ["disk-deskstar-22gxp"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Scan(s), Show.Desktop);
            var busy = Busy(pc);
            s.Add("disk busy", Faded(s, x.Loop("disk-deskstar-22gxp", 20.3, 26.8), busy), -37, 0);
            s.Add("disk idle", Faded(s, x.Loop("disk-deskstar-22gxp", 11, 19), busy.Map(v => 1 - v)), -40, 0);
        });
        Add("disk-c", CaseGroup.SingleSource, Source, "Real clicking of a drive with bad heads whenever the invented drive is used.", [NoiseSource.HardDisk], Names.Disk, 220, 44100, ["disk-click-of-death", "inside-pc"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Scan(s), Show.Full);
            s.Add("disk", Faded(s, x.Loop("disk-click-of-death", 9.3, 36.5), Busy(pc)), -38, 0);
            s.Add("room recording", x.Loop("inside-pc"), -48, 0);
        });
        Add("disk-d", CaseGroup.UnknownSound, Undetermined, "Real regular clicks of a failing drive; no invented reading belongs to them.", [NoiseSource.HardDisk], [NoiseSource.HardDisk, NoiseSource.MechanicalContactOrResonance], 190, 48000, ["disk-failing-1"], (s, x) =>
        {
            Pc(s, TestActivity.Benchmark(s), Show.Basic & ~Show.Disk);
            s.Add("disk", x.Loop("disk-failing-1"), -39, 0);
        });

        // --- Real fans at an invented speed ---
        Add("fan-speed-a", CaseGroup.SingleSource, Source, "Real PC fan played at the changing speed of an invented graphics card fan.", [NoiseSource.GpuFan], Names.GpuFan, 330, 44100, ["pc-fan-stops", "inside-pc"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Render(s, true), Show.Desktop, new PcSpec { GpuFan = (900, 2100), GpuFanStops = false, GpuSinkSeconds = 32, CpuFan = (700, 900) });
            s.Add("fan", HybridTools.WithSpeed(s, x.Loop("pc-fan-stops", 3, 34), pc.GpuFan.Map(v => v / 1500)), -36, 0);
            s.Add("room recording", x.Loop("inside-pc"), -54, 0);
        });
        Add("fan-speed-b", CaseGroup.SingleSource, Source, "Real processor fan played at an invented speed that is not reported.", [NoiseSource.CpuFan], Names.CpuFan, 300, 44100, ["cpu-fan-start-stop", "data-centre"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Render(s, false), Show.Notebook, new PcSpec { CpuFan = (1300, 2800), CpuSinkSeconds = 22, CpuMaxW = 135 });
            s.Add("fan", HybridTools.WithSpeed(s, x.Loop("cpu-fan-start-stop", 4, 12.5), pc.CpuFan.Map(v => v / 2100)), -37, 0);
            s.Add("room recording", x.Loop("data-centre"), -55, 0);
        });
        Add("fan-speed-c", CaseGroup.SeveralChanges, Source, "Real graphics card fan played at an invented speed, while two other reported fans keep to their own.", [NoiseSource.GpuFan], Names.GpuFan, 340, 44100, ["gpu-fan", "pc-fan-1"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Independent(s, 0), Show.Full, new PcSpec { GpuFan = (900, 2400), GpuFanStops = false, GpuSinkSeconds = 26, CpuFan = (700, 1700), CpuSinkSeconds = 20 });
            s.Add("fan", HybridTools.WithSpeed(s, x.Loop("gpu-fan"), pc.GpuFan.Map(v => v / 1700)), -36, 0);
            s.Add("room recording", x.Loop("pc-fan-1"), -56, 0);
        });

        // --- Real sounds of the house ---
        void Outside(string id, CaseGroup group, string recording, string what, NoiseSource[] acceptable, double seconds, int fs, Func<Scene, Activity> activity, Show show, double db, Func<Scene, Curve>? gate = null, double from = 0, double to = double.PositiveInfinity) =>
            Add(id, group, External, what, [], acceptable, seconds, fs, [recording, "room-tone-office"], (s, x) =>
            {
                Pc(s, activity(s), show);
                var y = x.Loop(recording, from, to);
                if (gate is not null) Dsp.Gain(y, s.Fs, gate(s).Lag(0.5));
                s.Add("outside", y, db, 0);
                s.Add("room recording", x.Loop("room-tone-office"), -54, 0);
            });
        Outside("fridge", CaseGroup.Environment, "fridge-kitchen", "Real refrigerator on its own schedule, invented renders.", OutsideHum, 320, 48000, s => TestActivity.Render(s, true), Show.Desktop, -38, s => World.During(s, (24, 71), (112, 160), (205, 251), (301, 320)));
        Outside("rain", CaseGroup.Environment, "rain-on-window", "Real rain, invented surges.", FromOutside, 210, 48000, TestActivity.Surges, Show.Basic, -40);
        Outside("street", CaseGroup.Environment, "street-through-window", "Real street noise, invented game.", FromOutside, 240, 48000, s => TestActivity.RoundsWithMenu(s, 280, 0.6), Show.Desktop, -36, null, 0, 64);
        Outside("drill", CaseGroup.Environment, "neighbour-drilling", "Real drilling next door, invented export.", FromOutside, 200, 48000, TestActivity.Export, Show.Full, -37, null, 0, 23.5);
        Outside("office", CaseGroup.Environment, "office-people", "Real office with people, invented stairs of load.", FromOutside, 250, 48000, s => TestActivity.Stairs(s, false), Show.Basic, -38);
        Outside("tap", CaseGroup.UnknownSound, "dripping-tap", "Real dripping tap, invented benchmark.", FromOutside, 190, 48000, TestActivity.Benchmark, Show.Desktop, -46);
        Outside("lamp", CaseGroup.UnknownSound, "lamp-ballast", "Real buzz of a lamp that is switched on and off, invented use.", OutsideHum, 260, 48000, s => TestActivity.Independent(s), Show.Desktop, -40, s => World.During(s, (0, 47), (90, 149), (183, 230)), 20, 41);

        // --- Mixtures ---
        Add("whine-and-fridge", CaseGroup.MixedSources, Source, "Real electronic squeal in step with an invented graphics load, and a real refrigerator.", [NoiseSource.GpuElectronics], [.. GpuOrSupply, .. OutsideHum], 290, 48000, ["charger-squeal", "fridge-compressor-2"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Render(s, true), Show.Basic);
            s.Add("whine", Faded(s, HybridTools.HighPassed(s, x.Loop("charger-squeal", 45.2, 50.6), 2500), Share(pc.GpuPower)), -44, 0);
            s.Add("fridge", Faded(s, x.Loop("fridge-compressor-2"), World.During(s, (0, 77), (139, 218)).Lag(0.5)), -40, 0);
        });
        Add("disk-and-office", CaseGroup.MixedSources, Source, "Real head movements in step with an invented activity, in a real office.", [NoiseSource.HardDisk], [NoiseSource.HardDisk, NoiseSource.EnvironmentOrExternal], 260, 48000, ["disk-random-seek", "office-people"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Scan(s), Show.Desktop);
            s.Add("disk", Faded(s, HybridTools.HighPassed(s, x.Loop("disk-random-seek"), 300), Busy(pc)), -38, 0);
            s.Add("office", x.Loop("office-people"), -44, 0);
        });
        Add("fan-and-whine", CaseGroup.MixedSources, Source, "Real electronic squeal at once and a real fan a little later, both with the invented graphics card.", [NoiseSource.GpuFan, NoiseSource.GpuElectronics], [.. GpuOrSupply, .. Names.GpuFan], 320, 44100, ["charger-squeal", "gpu-fan", "room-tone-office"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Render(s, true), Show.Desktop, new PcSpec { GpuFan = (900, 2300), GpuFanStops = false, GpuSinkSeconds = 40, CpuFan = (700, 900) });
            s.Add("whine", Faded(s, HybridTools.HighPassed(s, x.Loop("charger-squeal", 45.2, 50.6), 2500), Share(pc.GpuPower)), -47, 0);
            s.Add("fan", HybridTools.WithSpeed(s, x.Loop("gpu-fan"), pc.GpuFan.Map(v => v / 1700)), -39, 0);
            s.Add("room recording", x.Loop("room-tone-office"), -56, 0);
        });

        // --- Quiet and spoiled ---
        Add("quiet-office", CaseGroup.Normal, ExpectedAnswer.Nothing, "Real quiet office, invented office work.", [], [.. Names.SomeFan, NoiseSource.EnvironmentOrExternal, NoiseSource.MainsHum], 180, 48000, ["room-tone-office"], (s, x) =>
        {
            Pc(s, TestActivity.Office(s), Show.Basic);
            s.Add("room recording", x.Loop("room-tone-office"), -53, 0);
        });
        Add("whine-through-codec", CaseGroup.PoorQuality, Undetermined, "Real electronic squeal in step with an invented load, recorded with a telephone codec that cuts it away.", [NoiseSource.GpuElectronics], GpuOrSupply, 200, 44100, ["charger-squeal", "pc-fan-1"], (s, x) =>
        {
            var pc = Pc(s, TestActivity.Benchmark(s), Show.Desktop);
            s.Add("whine", Faded(s, HybridTools.HighPassed(s, x.Loop("charger-squeal", 45.2, 50.6), 4000), Share(pc.GpuPower)), -46, 0);
            s.Add("room recording", x.Loop("pc-fan-1"), -46, 0);
            s.Microphone = s.Microphone with { CodecHz = 2800 };
        });

        var missing = needed.Where(n => n.Recordings.Any(r => library.Get(r) is null)).Select(n => n.Case).ToHashSet();
        return c.Cases.Where(x => !missing.Contains(x.Id)).Select(x => x with { Recordings = needed.First(n => n.Case == x.Id).Recordings });
    }

    private sealed class Loops(Scene scene, RealAudioLibrary library)
    {
        public float[] Loop(string id, double from = 0, double to = double.PositiveInfinity) => HybridTools.Loop(scene, library, id, from, to);
    }

    private static Pc Pc(Scene s, Activity activity, Show show, PcSpec? spec = null)
    {
        var r = s.Rng.Fork("sensor-choice");
        s.PollSeconds = r.Pick(0.5, 1, 1, 1.5, 2);
        var pc = new Pc(s, spec ?? new PcSpec { Ambient = r.U(19, 30), CpuFan = (r.U(550, 800), r.U(850, 1100)), GpuFan = (900, 1200), CpuMaxW = r.U(70, 140), GpuMaxW = r.U(130, 240) }, activity);
        pc.AddSensors(show, r.LogU(0.001, 0.03), null, r.Chance(0.3) ? 2 : 0);
        return pc;
    }

    private static void Notebook(Scene s, Curve ac, Activity activity)
    {
        var pc = Pc(s, activity, Show.Notebook, new PcSpec { CpuIdleW = 4, CpuMaxW = 36, GpuIdleW = 1, GpuMaxW = 9 });
        pc.AddBattery(ac, 63, 48);
    }

    private static Curve Busy(Pc pc) => pc.Activity.Disk.Average(0.25).Map(v => Math.Clamp((v - 0.08) * 2.2, 0, 1));

    private static Curve Share(Curve watts)
    {
        double low = watts.Min, high = watts.Max;
        return watts.Map(v => Math.Clamp((v - low - 0.2 * (high - low)) / (0.8 * (high - low)), 0, 1));
    }

    private static float[] Faded(Scene s, float[] x, Curve gain)
    {
        Dsp.Gain(x, s.Fs, gain);
        return x;
    }
}
