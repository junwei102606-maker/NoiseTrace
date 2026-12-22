using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Blind.Synthesis;

namespace NoiseTrace.Evaluation.Blind;

/// <summary>Simulated cases that may be used for tuning. The parameter ranges and scripts differ from those of the test cases.</summary>
internal static class DevelopmentSimulated
{
    private const NoiseSource GpuCoil = NoiseSource.GpuElectronics;
    private const ExpectedAnswer Source = ExpectedAnswer.Source, Undetermined = ExpectedAnswer.Undetermined;

    // --- What the user does ---

    private static Activity Game(Scene s, double loadingGpu = 0.12, double fps = 90)
    {
        var r = s.Rng.Fork("game");
        IEnumerable<Phase> Phases()
        {
            yield return new Phase(r.U(8, 25), 0.06, 0.04);
            while (true)
            {
                yield return new Phase(r.U(5, 12), 0.65, loadingGpu, r.U(20, 60), 0.75);
                yield return new Phase(r.U(22, 60), r.U(0.35, 0.5), r.U(0.82, 0.97), fps * r.U(0.8, 1.25), 0.04, 0.07, 0.04);
                if (r.Chance(0.3)) yield return new Phase(r.U(10, 20), 0.07, 0.05);
            }
            // ReSharper disable once IteratorNeverReturns
        }
        return Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases());
    }

    private static Activity Compile(Scene s)
    {
        var r = s.Rng.Fork("compile");
        IEnumerable<Phase> Phases()
        {
            yield return new Phase(r.U(10, 25), 0.05, 0.03);
            while (true)
            {
                yield return new Phase(r.U(12, 45), r.U(0.85, 1), 0.04, 0, 0.25, 0.08);
                yield return new Phase(r.U(8, 30), 0.06, 0.03, 0, 0.02);
            }
        }
        return Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases());
    }

    private static Activity VideoCall(Scene s) => Activity.From(s.Rng.Fork("activity"), s.Seconds, [new Phase(1000, 0.24, 0.1, 30, 0.01, 0.06, 0.03)]);

    private static Activity Browsing(Scene s)
    {
        var r = s.Rng.Fork("browse");
        IEnumerable<Phase> Phases()
        {
            while (true)
            {
                yield return new Phase(r.U(6, 25), 0.05, 0.03);
                yield return new Phase(r.U(1, 5), r.U(0.25, 0.6), 0.12, 0, 0.3);
            }
        }
        return Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases());
    }

    private static Activity Idle(Scene s) => Activity.From(s.Rng.Fork("activity"), s.Seconds, [new Phase(1000, 0.03, 0.02, 0, 0, 0.015, 0.01)]);

    private static Activity Copying(Scene s)
    {
        var r = s.Rng.Fork("copy");
        IEnumerable<Phase> Phases()
        {
            yield return new Phase(r.U(8, 20), 0.04, 0.03);
            while (true)
            {
                yield return new Phase(r.U(10, 35), 0.12, 0.03, 0, r.U(0.7, 1));
                yield return new Phase(r.U(8, 28), 0.04, 0.03);
            }
        }
        return Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases());
    }

    private static Curve Drive(Curve value, double from, double to, double power = 1) => value.Map(v => Math.Pow(Math.Clamp((v - from) / (to - from), 0, 1), power));

    private static void Background(Scene s, double low = -60, double high = -51) => s.Add("room", World.RoomTone(s), s.Rng.Fork("room-level").U(low, high), 0.8);

    /// <summary>The unavoidable quiet fans of a normal PC, buried in the background of the room.</summary>
    private static void QuietFans(Scene s, Pc pc, double db = -62)
    {
        s.Add("quiet cpu fan", PcSources.Fan(s, "quiet-cpu", pc.CpuFan, FanSound.Random(s.Rng.Fork("qf1")) with { ToneDb = -14 }), db, 0.6);
    }

    /// <summary>Alternating conditions of a guided test with a few seconds in between; returns the times at which B is active.</summary>
    private static List<(double From, double To)> Segments(Scene s, string test, string a, string b, int repeats, double length, double pause)
    {
        s.GuidedTestId = test;
        var on = new List<(double, double)>();
        var t = 1.5;
        for (var k = 1; k <= repeats; k++)
        {
            s.AddSegment(a, k, t, t + length);
            t += length;
            on.Add((t + pause * 0.4, t + pause + length + pause * 0.4));
            t += pause;
            s.AddSegment(b, k, t, t + length);
            t += length + pause;
        }
        return on;
    }

    private static double SegmentSeconds(int repeats, double length, double pause) => 1.5 + repeats * 2 * (length + pause) + 0.5;

    public static IEnumerable<EvaluationCase> All()
    {
        var c = new CaseList(DataSplit.Development, EvidenceKind.Simulated, "dev-sim", 0x5EED_0001);
        SingleSource(c);
        Normal(c);
        Environment(c);
        Mixed(c);
        Unknown(c);
        Poor(c);
        Several(c);
        return c.Cases;
    }

    private static void SingleSource(CaseList c)
    {
        for (var v = 0; v < 3; v++)
        {
            var k = v;
            c.Add($"gpu-coil-game-{v + 1}", CaseGroup.SingleSource, Source, "Games with loading pauses; the graphics card whines under load.", [GpuCoil], Names.Gpu,
                180 + 30 * v, 48000, s =>
                {
                    var r = s.Rng.Fork("params");
                    var pc = new Pc(s, new PcSpec { GpuMaxW = r.U(170, 260) }, Game(s));
                    pc.AddSensors(Show.Desktop);
                    var f = r.LogU(2600, 7800);
                    s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 35, pc.Spec.GpuMaxW, 0.8 + 0.3 * k), new CoilSound
                    {
                        Partials = [(f, 0), (f * r.U(1.3, 1.9), -r.U(3, 9)), (f * r.U(0.5, 0.8), -r.U(5, 12))], PitchShift = r.U(-0.02, 0.02),
                    }), r.U(-47, -40), r.U(0.2, 0.7));
                    QuietFans(s, pc);
                    Background(s);
                });
        }
        c.Add("gpu-coil-window", CaseGroup.SingleSource, Source, "The graphics card sings only at medium power, not at full power.", [GpuCoil], Names.Gpu, 240, 48000, s =>
        {
            var r = s.Rng.Fork("steps");
            IEnumerable<Phase> Phases()
            {
                while (true)
                {
                    yield return new Phase(r.U(8, 18), 0.05, 0.03);
                    yield return new Phase(r.U(14, 26), 0.2, r.U(0.45, 0.6), 60);
                    yield return new Phase(r.U(10, 20), 0.25, 0.97, 95);
                }
            }
            var pc = new Pc(s, new PcSpec(), Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases()));
            pc.AddSensors(Show.Desktop | Show.Fps);
            s.Add("coil", PcSources.Coil(s, "gpu", pc.GpuPower.Map(w => Math.Exp(-0.5 * Math.Pow((w - 100) / 28, 2))), new CoilSound
            {
                Partials = [(4300, 0), (8600, -8)], PitchShift = 0.03,
            }), -44, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("gpu-coil-basic-sensors", CaseGroup.SingleSource, Source, "Coil whine of the graphics card on a PC that shows only the usual few sensors.", [GpuCoil], Names.Gpu, 200, 44100, s =>
        {
            var pc = new Pc(s, new PcSpec(), Game(s));
            pc.AddSensors(Show.Basic);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 40, 200), new CoilSound { Partials = [(3150, 0), (6420, -4), (9100, -11)], FrameDepth = 0.4 }, pc.Activity.Fps), -43, 0.5);
            QuietFans(s, pc);
            Background(s);
        });
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"gpu-fan-{v + 1}", CaseGroup.SingleSource, Source, "The fan of the graphics card starts when the card gets warm and becomes loud.", [NoiseSource.GpuFan], Names.GpuFan, 300, 48000, s =>
            {
                var r = s.Rng.Fork("params");
                var pc = new Pc(s, new PcSpec { GpuFan = (1100, r.U(2300, 2900)), GpuSinkSeconds = 40, GpuFanStops = k == 0 }, Game(s));
                pc.AddSensors(k == 0 ? Show.Desktop : Show.Basic);
                s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, FanSound.Random(r)), r.U(-41, -36), r.U(0.3, 0.7));
                QuietFans(s, pc);
                Background(s);
            });
            c.Add($"cpu-fan-{v + 1}", CaseGroup.SingleSource, Source, "The processor fan speeds up with every build and is clearly audible.", [NoiseSource.CpuFan], Names.CpuFan, 260, 48000, s =>
            {
                var r = s.Rng.Fork("params");
                var pc = new Pc(s, new PcSpec { CpuFan = (r.U(650, 800), r.U(1700, 2300)), CpuSinkSeconds = 32, CpuMaxW = 130 }, Compile(s));
                pc.AddSensors(k == 0 ? Show.Desktop : Show.Full);
                s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, FanSound.Random(r)), r.U(-42, -36), r.U(0.3, 0.7));
                Background(s);
            });
        }
        c.Add("cpu-fan-without-sensor", CaseGroup.SingleSource, Source, "A fan follows the processor load with a delay; its speed is not reported.", [NoiseSource.CpuFan], Names.CpuFan, 300, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (700, 2200), CpuSinkSeconds = 28, CpuMaxW = 140 }, Compile(s));
            pc.AddSensors(Show.Basic);
            s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, FanSound.Random(s.Rng.Fork("params")) with { ToneDb = 0 }), -38, 0.4);
            Background(s);
        });
        c.Add("case-fan", CaseGroup.SingleSource, Source, "A case fan with a tone that rises and falls; the other fans stay quiet.", [NoiseSource.CaseFan], Names.CaseFan, 300, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CaseFan = (600, 1600), CpuFan = (900, 1000), GpuFan = (1000, 1150) }, Game(s));
            pc.AddSensors(Show.Full);
            s.Add("case fan", PcSources.Fan(s, "case", pc.CaseFan, FanSound.Random(s.Rng.Fork("params")) with { ToneDb = 1 }), -38, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("case-fan-rattle", CaseGroup.SingleSource, Source, "The worn bearing of a case fan ticks once per turn, faster when the fan turns faster.", [NoiseSource.CaseFan],
            [NoiseSource.CaseFan, NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance], 220, 48000, s =>
            {
                var pc = new Pc(s, new PcSpec { CaseFan = (420, 1250), CpuFan = (900, 960) }, Compile(s));
                pc.AddSensors(Show.Full);
                s.Add("rattle", PcSources.FanRattle(s, "case", pc.CaseFan, 1, 1900, 0.04), -45, 0.4);
                s.Add("case fan", PcSources.Fan(s, "case", pc.CaseFan, new FanSound { ToneDb = -10 }), -50, 0.4);
                Background(s, -62, -57);
            });
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"disk-seeks-{v + 1}", CaseGroup.SingleSource, Source, "A hard disk rattles whenever files are copied.", [NoiseSource.HardDisk], Names.Disk, 180, k == 0 ? 48000 : 44100, s =>
            {
                var pc = new Pc(s, new PcSpec(), Copying(s));
                pc.AddSensors(k == 0 ? Show.Desktop : Show.Basic);
                s.Add("seeks", PcSources.Seeks(s, "disk", pc.Activity.Disk, 14 + 14 * k, 0, 1300 + 900 * k), -44, 0.4);
                s.Add("spindle", PcSources.Spindle(s, "disk", 7200, -6), -56, 0.4);
                QuietFans(s, pc);
                Background(s);
            });
        }
        c.Add("vrm-compile", CaseGroup.SingleSource, Source, "The voltage converters of the processor whine during builds.", [NoiseSource.CpuPowerDelivery], Names.Vrm, 200, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (800, 1000) }, Compile(s));
            pc.AddSensors(Show.Desktop);
            s.Add("vrm", PcSources.Coil(s, "vrm", Drive(pc.CpuPower, 35, 110), new CoilSound { Partials = [(5200, 0), (7350, -6)], PitchShift = -0.015 }), -45, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("charger-guided", CaseGroup.SingleSource, Source, "Guided test: the charger whines while it is plugged in.", [NoiseSource.ChargerOrAdapter], Names.Charger,
            SegmentSeconds(3, 22, 6), 48000, s =>
            {
                var on = Segments(s, "charger", "ac-off", "ac-on", 3, 22, 6);
                var ac = World.During(s, [.. on]);
                var pc = new Pc(s, new PcSpec { CpuMaxW = 28, CpuIdleW = 5, GpuIdleW = 2, GpuMaxW = 15 }, Idle(s));
                pc.AddSensors(Show.Notebook);
                pc.AddBattery(ac, 62, 38);
                s.Add("charger", PcSources.BurstMode(s, "charger", ac.Lag(0.08), s.Wander(s.Rng.Fork("rate"), 25, 9).Map(v => 6100 + v), 50, 0.35), -44, 0.6);
                Background(s);
            });
        c.Add("charger-free", CaseGroup.SingleSource, Source, "The charger is plugged in and out several times; its buzz comes and goes with it.", [NoiseSource.ChargerOrAdapter], Names.Charger, 240, 48000, s =>
        {
            var r = s.Rng.Fork("plug");
            var spans = new List<(double, double)>();
            for (var t = r.U(12, 25); t < 235; t += r.U(14, 30)) { var end = t + r.U(16, 34); spans.Add((t, end)); t = end; }
            var ac = World.During(s, [.. spans]);
            var pc = new Pc(s, new PcSpec { CpuMaxW = 30, CpuIdleW = 5, GpuIdleW = 2, GpuMaxW = 12 }, Browsing(s));
            pc.AddSensors(Show.Notebook);
            pc.AddBattery(ac, 41, 45);
            s.Add("charger", PcSources.BurstMode(s, "charger", ac.Lag(0.1, 0.3), s.Fn(_ => 3400), 50, 0.6), -46, 0.5);
            Background(s);
        });
        c.Add("gpu-guided", CaseGroup.SingleSource, Source, "Guided test: the graphics card whines under load and is silent when idle.", [GpuCoil], Names.Gpu, SegmentSeconds(3, 20, 7), 48000, s =>
        {
            var on = Segments(s, "gpu", "idle", "load", 3, 20, 7);
            var load = World.During(s, [.. on]);
            var pc = new Pc(s, new PcSpec(), new Activity(load.Map(v => 0.04 + 0.1 * v), load.Map(v => 0.02 + 0.93 * v).Lag(0.4), load.Map(v => 110 * v), s.Constant(0)));
            pc.AddSensors(Show.Basic);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 40, 200), new CoilSound { Partials = [(5600, 0), (3730, -5), (9900, -9)] }), -42, 0.5);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("frame-limit-guided", CaseGroup.SingleSource, Source, "Guided test: a buzz at the rhythm of the frames disappears with a frame limit.", [GpuCoil], Names.Gpu, SegmentSeconds(2, 24, 6), 48000, s =>
        {
            var capped = World.During(s, [.. Segments(s, "electrical", "uncapped", "capped", 2, 24, 6)]);
            var fps = capped.Zip(s.Wander(s.Rng.Fork("fps"), 0.04, 1.5), (v, w) => (v > 0.5 ? 60 : 310) * (1 + w * (v > 0.5 ? 0.1 : 1)));
            var pc = new Pc(s, new PcSpec(), new Activity(s.Constant(0.2), capped.Map(v => v > 0.5 ? 0.35 : 0.96), fps, s.Constant(0)));
            pc.AddSensors(Show.Basic | Show.Fps);
            s.Add("buzz", PcSources.FrameBuzz(s, "gpu", fps, capped.Map(v => v > 0.5 ? 0.12 : 1), 3300), -42, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("pump-steps", CaseGroup.SingleSource, Source, "The pump of the water cooling runs at three speeds one after the other.", [NoiseSource.Pump], [NoiseSource.Pump], 210, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (800, 1000) }, Browsing(s));
            var r = s.Rng.Fork("pump-steps");
            var levels = new[] { 2000.0, 3200, 2600, 1900, 3300, 2500, 3100, 2100 };
            pc.PumpRpm = s.Fn(t => levels[(int)(t / 28) % levels.Length]).Lag(1.4) + s.Wander(r, 8, 4);
            pc.AddSensors(Show.Full | Show.Pump);
            s.Add("pump", PcSources.Pump(s, "pump", pc.PumpRpm, 6, 2), -43, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("pump-constant", CaseGroup.SingleSource, Undetermined, "A pump hums at a fixed speed while the load changes; nothing in the data varies with it.", [NoiseSource.Pump], [NoiseSource.Pump], 180, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (800, 950) }, Compile(s));
            pc.AddSensors(Show.Desktop);
            s.Add("pump", PcSources.Pump(s, "pump", pc.PumpRpm, 6, 0.5), -44, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("psu-fan-constant", CaseGroup.SingleSource, Undetermined, "The fan of the power supply hums evenly; it has no sensor.", [NoiseSource.PowerSupplyFan], Names.PsuFan, 180, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (700, 900) }, Browsing(s));
            pc.AddSensors(Show.Desktop);
            s.Add("psu fan", PcSources.Fan(s, "psu", s.Wander(s.Rng.Fork("psu"), 6, 8).Map(v => 1180 + v), new FanSound { Blades = 11, ToneDb = 0 }), -42, 0.5);
            QuietFans(s, pc);
            Background(s);
        });
    }

    private static void Normal(CaseList c)
    {
        for (var v = 0; v < 4; v++)
        {
            var k = v;
            c.Add($"quiet-{v + 1}", CaseGroup.Normal, ExpectedAnswer.Nothing, "A quiet PC at the desk, hardly in use.", Names.None, Names.SomeFan, 120 + 20 * k, k == 2 ? 44100 : 48000, s =>
            {
                var pc = new Pc(s, new PcSpec(), k < 2 ? Idle(s) : Browsing(s));
                pc.AddSensors(k switch { 0 => Show.Desktop, 1 => Show.Basic, 2 => Show.Notebook, _ => Show.Full });
                QuietFans(s, pc, -68);
                Background(s, -62, -54);
            });
        }
        for (var v = 0; v < 4; v++)
        {
            var k = v;
            c.Add($"busy-{v + 1}", CaseGroup.Normal, ExpectedAnswer.Nothing, "An ordinary PC at work; its fans react but stay near the background noise.", [NoiseSource.CpuFan], [.. Names.CpuFan, NoiseSource.GpuFan, NoiseSource.CaseFan], 200, 48000, s =>
            {
                var pc = new Pc(s, new PcSpec { CpuFan = (750, 1100), GpuFan = (900, 1250) }, k switch { 0 => Compile(s), 1 => Game(s), 2 => VideoCall(s), _ => Copying(s) });
                pc.AddSensors(k % 2 == 0 ? Show.Desktop : Show.Basic);
                QuietFans(s, pc, -61);
                Background(s, -56, -50);
            });
        }
    }

    private static void Environment(CaseList c)
    {
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"traffic-{v + 1}", CaseGroup.Environment, ExpectedAnswer.External, "Cars pass by while the PC is used for something else.", Names.None, [NoiseSource.EnvironmentOrExternal], 220, 48000, s =>
            {
                var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, k == 0 ? Compile(s) : Game(s));
                pc.AddSensors(k == 0 ? Show.Desktop : Show.Basic);
                s.Add("traffic", World.Traffic(s, "street", 9 + 12 * k), -41, 1);
                QuietFans(s, pc);
                Background(s);
            });
        }
        c.Add("call-voices", CaseGroup.Environment, ExpectedAnswer.External, "A video call: voices in the room while the processor is moderately busy.", Names.None, [NoiseSource.EnvironmentOrExternal], 180, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, VideoCall(s));
            pc.AddSensors(Show.Notebook);
            s.Add("voice", World.Speech(s, "me", 118, s.Constant(1), false), -38, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("typing", CaseGroup.Environment, ExpectedAnswer.External, "Typing and clicking; pages load shortly afterwards.", Names.None, [NoiseSource.EnvironmentOrExternal], 150, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec(), Browsing(s));
            pc.AddSensors(Show.Desktop);
            // People type before the page loads, so the clicks go together with the load to some extent.
            var typing = pc.Activity.Cpu.Map(x => x > 0.2 ? 1 : 0).Average(9).Delay(-6).Map(x => x > 0.05 ? 1 : 0);
            s.Add("keys", World.Keyboard(s, "keys", typing), -45, 0.2);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("fridge-unrelated", CaseGroup.Environment, ExpectedAnswer.External, "A refrigerator in the next room switches on and off on its own schedule.", Names.None, [NoiseSource.EnvironmentOrExternal, NoiseSource.MainsHum], 330, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Compile(s));
            pc.AddSensors(Show.Desktop);
            s.Add("fridge", World.Compressor(s, "fridge", 50, World.During(s, (35, 118), (190, 262), (310, 400))), -42, 0.9);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("fridge-coincident", CaseGroup.Environment, Undetermined, "By chance a refrigerator starts together with the only load phase of the recording.", Names.None, [NoiseSource.EnvironmentOrExternal, NoiseSource.MainsHum], 150, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Activity.From(s.Rng.Fork("activity"), s.Seconds, [new Phase(58, 0.05, 0.03), new Phase(200, 0.4, 0.92, 80)]));
            pc.AddSensors(Show.Basic);
            s.Add("fridge", World.Compressor(s, "fridge", 50, World.During(s, (60, 400))), -41, 0.8);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("clock", CaseGroup.Environment, ExpectedAnswer.External, "A clock ticks on the wall, whatever the PC does.", Names.None, [NoiseSource.EnvironmentOrExternal], 180, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Copying(s));
            pc.AddSensors(Show.Desktop);
            s.Add("clock", World.Clock(s, "wall", 1, 2800), -52, 0.8);
            QuietFans(s, pc);
            Background(s, -62, -57);
        });
        c.Add("hum-constant", CaseGroup.Environment, Undetermined, "A constant mains hum from somewhere in the house while the load changes.", Names.None, [NoiseSource.MainsHum, NoiseSource.EnvironmentOrExternal], 180, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Game(s));
            pc.AddSensors(Show.Basic);
            s.Add("hum", PcSources.Hum(s, "house", 50, s.Constant(1), (2, 0), (4, -5), (6, -9), (1, -6), (8, -16)), -42, 0.8);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("music-while-gaming", CaseGroup.Environment, ExpectedAnswer.External, "Someone talks next door during a game.", Names.None, [NoiseSource.EnvironmentOrExternal], 200, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Game(s));
            pc.AddSensors(Show.Desktop);
            s.Add("voices", World.Speech(s, "neighbour", 165, World.During(s, (20, 75), (96, 180)), true), -42, 1);
            QuietFans(s, pc);
            Background(s);
        });
    }

    private static void Mixed(CaseList c)
    {
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"coil-and-fan-{v + 1}", CaseGroup.MixedSources, Source, "The graphics card whines and its fan gets loud a little later.", [GpuCoil, NoiseSource.GpuFan], [GpuCoil, .. Names.GpuFan], 300, 48000, s =>
            {
                var r = s.Rng.Fork("params");
                var pc = new Pc(s, new PcSpec { GpuFan = (1000, 2500), GpuSinkSeconds = 40 }, Game(s));
                pc.AddSensors(k == 0 ? Show.Desktop : Show.Basic);
                s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 40, 200), new CoilSound { Partials = [(r.LogU(3000, 7000), 0), (r.LogU(7000, 11000), -7)] }), -42, 0.4);
                s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, FanSound.Random(r)), -41, 0.4);
                Background(s);
            });
            c.Add($"disk-and-fan-{v + 1}", CaseGroup.MixedSources, Source, "Disk rattling during copies and a processor fan that follows its own load.", [NoiseSource.HardDisk, NoiseSource.CpuFan],
                [NoiseSource.HardDisk, .. Names.CpuFan], 280, 48000, s =>
                {
                    var r = s.Rng.Fork("phases");
                    IEnumerable<Phase> Phases()
                    {
                        while (true)
                        {
                            yield return new Phase(r.U(10, 22), 0.05, 0.03);
                            yield return r.Chance(0.5) ? new Phase(r.U(14, 30), 0.1, 0.03, 0, 0.9) : new Phase(r.U(16, 36), 0.95, 0.03, 0, 0.05);
                        }
                    }
                    var pc = new Pc(s, new PcSpec { CpuFan = (700, 1900), CpuSinkSeconds = 28 }, Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases()));
                    pc.AddSensors(Show.Desktop);
                    s.Add("seeks", PcSources.Seeks(s, "disk", pc.Activity.Disk, 18, 0), -43, 0.3);
                    s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, FanSound.Random(s.Rng.Fork("fan"))), -41, 0.4);
                    Background(s);
                });
        }
        c.Add("coil-and-fridge", CaseGroup.MixedSources, Source, "Coil whine under load plus an unrelated refrigerator.", [GpuCoil], Names.Gpu, 260, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec(), Game(s));
            pc.AddSensors(Show.Basic);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 40, 200), new CoilSound { Partials = [(4870, 0), (7300, -6)] }), -43, 0.4);
            s.Add("fridge", World.Compressor(s, "fridge", 50, World.During(s, (0, 80), (165, 235))), -41, 0.9);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("coil-and-voices", CaseGroup.MixedSources, Source, "Coil whine under load while people talk in the room.", [GpuCoil], [GpuCoil, NoiseSource.EnvironmentOrExternal], 240, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec(), Game(s));
            pc.AddSensors(Show.Desktop);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 40, 200), new CoilSound { Partials = [(6240, 0), (9400, -6)] }), -43, 0.4);
            s.Add("voices", World.Speech(s, "guest", 140, World.During(s, (30, 90), (130, 170)), false), -38, 0.6);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("fans-together", CaseGroup.MixedSources, Source, "Processor fan and case fan are controlled by the same temperature and rise together.", [NoiseSource.CpuFan, NoiseSource.CaseFan],
            [NoiseSource.UnspecifiedFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.Airflow], 280, 48000, s =>
            {
                var pc = new Pc(s, new PcSpec { CpuFan = (700, 2000), CpuSinkSeconds = 30 }, Compile(s));
                pc.CaseFan = pc.CpuFan.Map(v => 200 + v * 0.55).Lag(0.8);
                pc.AddSensors(Show.Full);
                s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound { Blades = 9, ToneDb = -3 }), -41, 0.4);
                s.Add("case fan", PcSources.Fan(s, "case", pc.CaseFan, new FanSound { Blades = 7, ToneDb = -5, AirHz = 480 }), -42, 0.5);
                Background(s);
            });
        c.Add("three-parts", CaseGroup.MixedSources, Source, "Coil whine, disk and processor fan at different times of the same session.", [GpuCoil, NoiseSource.CpuFan, NoiseSource.HardDisk],
            [GpuCoil, NoiseSource.HardDisk, .. Names.CpuFan], 330, 48000, s =>
            {
                var r = s.Rng.Fork("phases");
                IEnumerable<Phase> Phases()
                {
                    while (true)
                    {
                        yield return new Phase(r.U(8, 18), 0.05, 0.03);
                        yield return r.I(0, 2) switch
                        {
                            0 => new Phase(r.U(14, 30), 0.1, 0.03, 0, 0.9),
                            1 => new Phase(r.U(16, 32), 0.95, 0.03, 0, 0.05),
                            _ => new Phase(r.U(16, 32), 0.15, 0.95, 90, 0.03),
                        };
                    }
                }
                var pc = new Pc(s, new PcSpec { CpuFan = (700, 1900), CpuSinkSeconds = 26 }, Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases()));
                pc.AddSensors(Show.Desktop);
                s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 40, 200), new CoilSound { Partials = [(5480, 0), (8020, -5)] }), -42, 0.4);
                s.Add("seeks", PcSources.Seeks(s, "disk", pc.Activity.Disk, 18, 0), -44, 0.3);
                s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound { Blades = 9 }), -42, 0.4);
                Background(s);
            });
    }

    private static void Unknown(CaseList c)
    {
        c.Add("birds", CaseGroup.UnknownSound, ExpectedAnswer.External, "Birds sing in front of the window.", Names.None, [NoiseSource.EnvironmentOrExternal, NoiseSource.Unknown], 200, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Game(s));
            pc.AddSensors(Show.Desktop);
            s.Add("bird", World.Bird(s, "bird", 3700, 5), -42, 0.8);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("steady-tone", CaseGroup.UnknownSound, Undetermined, "A steady tone of unknown origin that never changes, whatever the PC does.", Names.None, [NoiseSource.Unknown], 200, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Game(s));
            pc.AddSensors(Show.Desktop);
            s.Add("tone", PcSources.Coil(s, "unknown", s.Constant(1), new CoilSound { Partials = [(1730, 0)], Roughness = 1, HissDb = -40, FlutterDb = 0.5 }), -46, 0.6);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("panel", CaseGroup.UnknownSound, Undetermined, "Something rattles now and then, unrelated to any reading.", [NoiseSource.MechanicalContactOrResonance], [NoiseSource.MechanicalContactOrResonance, NoiseSource.Unknown], 220, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Compile(s));
            pc.AddSensors(Show.Desktop);
            var gusts = s.Wander(s.Rng.Fork("gusts"), 1, 4).Map(v => v > 0.6 ? Math.Min(1, v - 0.4) : 0);
            s.Add("panel", PcSources.PanelRattle(s, "panel", s.Constant(24), gusts, 620), -43, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("knocks", CaseGroup.UnknownSound, ExpectedAnswer.External, "Dull knocks and steps from the floor above.", Names.None, [NoiseSource.EnvironmentOrExternal, NoiseSource.Unknown], 200, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Copying(s));
            pc.AddSensors(Show.Desktop);
            s.Add("knocks", World.Knocks(s, "upstairs", 7, 95), -38, 0.9);
            QuietFans(s, pc);
            Background(s);
        });
    }

    private static void Poor(CaseList c)
    {
        c.Add("clipped-fan", CaseGroup.PoorQuality, Undetermined, "The recording level is far too high; the loud part is cut off.", [NoiseSource.GpuFan], Names.GpuFan, 240, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { GpuFan = (1000, 2500), GpuSinkSeconds = 40 }, Game(s));
            pc.AddSensors(Show.Basic);
            s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, new FanSound()), -34, 0.4);
            Background(s, -46, -42);
            s.Microphone = s.Microphone with { OverloadDb = 34 };
        });
        c.Add("automatic-gain", CaseGroup.PoorQuality, Undetermined, "Automatic gain pulls quiet parts up, so the level says nothing about the fan.", [NoiseSource.CpuFan], Names.CpuFan, 220, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (800, 1700), CpuSinkSeconds = 30 }, Compile(s));
            pc.AddSensors(Show.Notebook);
            s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound { ToneDb = -14 }), -46, 0.5);
            s.Add("voice", World.Speech(s, "me", 120, World.During(s, (30, 60), (110, 150)), false), -36, 0.4);
            Background(s);
            s.Microphone = s.Microphone with { AutomaticGain = true };
        });
        c.Add("suppressed", CaseGroup.PoorQuality, Undetermined, "Noise suppression removes every steady sound; the fan is gone from the recording.", [NoiseSource.CpuFan], Names.CpuFan, 220, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (800, 1800), CpuSinkSeconds = 30 }, Compile(s));
            pc.AddSensors(Show.Desktop);
            s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound()), -44, 0.5);
            Background(s);
            s.Microphone = s.Microphone with { NoiseSuppression = true };
        });
        c.Add("very-quiet", CaseGroup.PoorQuality, Undetermined, "The level is so low that the microphone's own noise covers nearly everything.", [GpuCoil], Names.Gpu, 180, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec(), Game(s));
            pc.AddSensors(Show.Desktop);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 40, 200), new CoilSound { Partials = [(5100, 0)], Roughness = 25, HissDb = -3 }), -92, 0.5);
            Background(s, -92, -86);
            s.Microphone = s.Microphone with { SelfNoiseDb = -74 };
        });
        c.Add("short-with-gaps", CaseGroup.PoorQuality, Undetermined, "One minute with several drop-outs and a single change of load.", [NoiseSource.CpuFan], Names.CpuFan, 60, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (800, 1900), CpuSinkSeconds = 22 }, Activity.From(s.Rng.Fork("activity"), s.Seconds, [new Phase(33, 0.05, 0.03), new Phase(60, 0.95, 0.04)]));
            pc.AddSensors(Show.Desktop, 0.15);
            s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound()), -44, 0.5);
            Background(s, -52, -48);
            s.Microphone = s.Microphone with { Gaps = [(11, 2.4), (24.5, 4), (37, 6.5), (51, 1.2)] };
        });
        c.Add("cable-hum", CaseGroup.PoorQuality, Undetermined, "The microphone cable picks up mains hum; the room itself is quiet.", Names.None, [NoiseSource.CaptureArtifact, NoiseSource.MainsHum], 150, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec(), Browsing(s));
            pc.AddSensors(Show.Desktop);
            QuietFans(s, pc);
            Background(s);
            s.Microphone = s.Microphone with { CableHumDb = -40, HighPassHz = 25 };
        });
        c.Add("phone-codec", CaseGroup.PoorQuality, Undetermined, "Recorded through a speech codec: nothing above 4 kHz is left, and the whine was above it.", [GpuCoil], Names.Gpu, 180, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Game(s));
            pc.AddSensors(Show.Basic);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 40, 200), new CoilSound { Partials = [(6900, 0), (9700, -5)] }), -42, 0.5);
            QuietFans(s, pc);
            Background(s);
            s.Microphone = s.Microphone with { CodecHz = 3900 };
        });
    }

    private static void Several(CaseList c)
    {
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"cpu-and-gpu-together-{v + 1}", CaseGroup.SeveralChanges, Undetermined, "Processor and graphics card are always busy at the same time; one of them whines, but which cannot be told.",
                [k == 0 ? GpuCoil : NoiseSource.CpuPowerDelivery], [GpuCoil, NoiseSource.CpuPowerDelivery], 200, 48000, s =>
                {
                    var r = s.Rng.Fork("phases");
                    IEnumerable<Phase> Phases()
                    {
                        while (true)
                        {
                            yield return new Phase(r.U(12, 24), 0.05, 0.04, 0, 0, 0.01, 0.01);
                            yield return new Phase(r.U(16, 34), 0.9, 0.93, 80, 0, 0.02, 0.02);
                        }
                    }
                    var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases()));
                    pc.AddSensors(Show.Desktop);
                    var drive = k == 0 ? Drive(pc.GpuPower, 40, 200) : Drive(pc.CpuPower, 40, 110);
                    s.Add("coil", PcSources.Coil(s, "coil", drive, new CoilSound { Partials = [(4100 + 2600 * k, 0), (8800, -8)] }), -43, 0.4);
                    QuietFans(s, pc);
                    Background(s);
                });
            c.Add($"steady-while-all-changes-{v + 1}", CaseGroup.SeveralChanges, Undetermined, "Load, heat and fan speeds change all the time, but the audible noise stays as it is.", [NoiseSource.PowerSupplyFan], Names.PsuFan, 260, 48000, s =>
            {
                var pc = new Pc(s, new PcSpec { CpuFan = (700, 1300), CpuSinkSeconds = 30 }, k == 0 ? Compile(s) : Game(s));
                pc.AddSensors(Show.Full);
                s.Add("constant fan", PcSources.Fan(s, "constant", s.Wander(s.Rng.Fork("constant"), 5, 9).Map(x => 1420 - 300 * k + x), FanSound.Random(s.Rng.Fork("fan"))), -40, 0.5);
                s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound { ToneDb = -16 }), -62, 0.5);
                Background(s);
            });
        }
        c.Add("only-gpu-fan-of-three", CaseGroup.SeveralChanges, Source, "Three fans change their speed at different times; only the one on the graphics card is loud.", [NoiseSource.GpuFan], Names.GpuFan, 340, 48000, s =>
        {
            var r = s.Rng.Fork("phases");
            IEnumerable<Phase> Phases()
            {
                while (true)
                {
                    yield return new Phase(r.U(14, 28), 0.05, 0.03);
                    yield return r.Chance(0.5) ? new Phase(r.U(22, 40), 0.95, 0.03) : new Phase(r.U(26, 44), 0.12, 0.97, 100);
                }
            }
            var pc = new Pc(s, new PcSpec { CpuFan = (700, 1700), CpuSinkSeconds = 25, GpuSinkSeconds = 28, GpuFan = (1000, 2600) }, Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases()));
            pc.AddSensors(Show.Full);
            s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, new FanSound { Blades = 9, ToneDb = 0 }), -38, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("vrm-not-gpu", CaseGroup.SeveralChanges, Source, "Processor and graphics card work at different times; only the processor's converters whine.", [NoiseSource.CpuPowerDelivery], Names.Vrm, 300, 48000, s =>
        {
            var r = s.Rng.Fork("phases");
            IEnumerable<Phase> Phases()
            {
                while (true)
                {
                    yield return new Phase(r.U(10, 20), 0.05, 0.03);
                    yield return r.Chance(0.5) ? new Phase(r.U(14, 30), 0.95, 0.03) : new Phase(r.U(14, 30), 0.1, 0.95, 100);
                }
            }
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1000) }, Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases()));
            pc.AddSensors(Show.Desktop);
            s.Add("vrm", PcSources.Coil(s, "vrm", Drive(pc.CpuPower, 45, 110), new CoilSound { Partials = [(7100, 0), (4650, -4)] }), -43, 0.4);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("warming-up", CaseGroup.SeveralChanges, Undetermined, "Everything gets slowly warmer while the street outside gets louder; the two only happen to run in parallel.", Names.None, [NoiseSource.EnvironmentOrExternal], 300, 48000, s =>
        {
            var pc = new Pc(s, new PcSpec { CpuFan = (750, 1050), CpuSinkSeconds = 140, GpuSinkSeconds = 140 }, Activity.From(s.Rng.Fork("activity"), s.Seconds, [new Phase(12, 0.05, 0.03), new Phase(1000, 0.45, 0.6, 60)]));
            pc.AddSensors(Show.Desktop);
            var street = Dsp.Shaped(s.N, s.Fs, s.Rng.Fork("street"), 1.5, (40, 0), (200, -6), (1200, -9), (4000, -24), (20000, -50));
            Dsp.Gain(street, s.Fs, s.Fn(t => 0.25 + 0.75 * t / 300) * s.Wander(s.Rng.Fork("street-level"), 0.12, 6).Map(v => Math.Exp(v)));
            s.Add("street", street, -42, 1);
            QuietFans(s, pc);
            Background(s);
        });
    }
}
