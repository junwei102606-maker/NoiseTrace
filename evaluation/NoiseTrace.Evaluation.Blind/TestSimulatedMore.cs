using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Blind.Synthesis;

namespace NoiseTrace.Evaluation.Blind;

/// <summary>LOCKED. Second half of the simulated cases for the final measurement.</summary>
internal static partial class TestSimulated
{
    private static readonly NoiseSource[] FromOutside = [NoiseSource.EnvironmentOrExternal, NoiseSource.Unknown];
    private static readonly NoiseSource[] OutsideHum = [NoiseSource.EnvironmentOrExternal, NoiseSource.MainsHum, NoiseSource.Unknown];

    private static void Environment(CaseList c)
    {
        void Add(string id, string what, NoiseSource[] acceptable, double seconds, int fs, Func<Scene, Activity> activity, Show show, Action<Scene, Pc> noise, ExpectedAnswer answer = External) =>
            c.Add(id, CaseGroup.Environment, answer, what, Names.None, acceptable, seconds, fs, s =>
            {
                var pc = new Pc(s, Build(s), activity(s));
                Sensors(s, pc, show);
                noise(s, pc);
                QuietFans(s, pc);
                Background(s, -64, -54);
            });

        Add("rain", "Rain on the window during rendering.", FromOutside, 240, 48000, s => TestActivity.Render(s, true), Show.Desktop, (s, _) => s.Add("rain", TestSounds.Rain(s, "window"), -42, 0.9));
        Add("vacuum", "Somebody vacuums next door, in between and during the work of the PC.", FromOutside, 300, 48000, s => TestActivity.Independent(s), Show.Basic,
            (s, _) => s.Add("vacuum", TestSounds.Vacuum(s, "next door", World.During(s, (22, 58), (90, 141), (166, 172), (210, 262))), -40, 1));
        Add("washing", "The washing machine starts to spin while the PC exports pictures.", FromOutside, 280, 48000, TestActivity.Export, Show.Full, (s, _) => s.Add("washing", TestSounds.Washing(s, "bathroom", 140), -40, 1));
        Add("television", "A television in the same room.", FromOutside, 220, 44100, s => TestActivity.RoundsWithMenu(s, 260, 0.7), Show.Desktop, (s, _) =>
        {
            s.Add("tv man", World.Speech(s, "tv1", 105, World.During(s, (4, 60), (92, 150), (171, 220)), false), -43, 0.9);
            s.Add("tv woman", World.Speech(s, "tv2", 205, World.During(s, (40, 100), (140, 190)), false), -44, 0.9);
        });
        Add("wall-music", "Bass and beat of music through the wall.", FromOutside, 200, 48000, TestActivity.Surges, Show.Basic, (s, _) => s.Add("music", TestSounds.WallMusic(s, "wall", 124), -40, 1));
        Add("dog", "A dog barks in the yard.", FromOutside, 210, 48000, TestActivity.Scan, Show.Desktop, (s, _) => s.Add("dog", TestSounds.Dog(s, "yard", 13), -41, 1));
        Add("rush-hour", "Dense traffic behind the window.", FromOutside, 260, 44100, s => TestActivity.Independent(s), Show.Full, (s, _) => s.Add("traffic", World.Traffic(s, "avenue", 5), -39, 1));
        Add("steps-upstairs", "Steps and thuds from above.", FromOutside, 190, 48000, s => TestActivity.Render(s, false), Show.Notebook, (s, _) => s.Add("steps", World.Knocks(s, "above", 4, 70), -38, 1));
        Add("typing-while-loading", "Typing, always just before the PC gets busy.", FromOutside, 180, 48000, TestActivity.Office, Show.Desktop, (s, pc) =>
            s.Add("keys", World.Keyboard(s, "keys", pc.Activity.Cpu.Map(x => x > 0.17 ? 1 : 0).Average(7).Delay(-5).Map(x => x > 0.04 ? 1 : 0), 7), -44, 0.2));
        Add("meeting-under-load", "People talk mostly while the PC is busy, but not only then.", FromOutside, 260, 48000, TestActivity.Streaming, Show.Basic, (s, pc) =>
        {
            var talk = pc.Activity.Cpu.Lag(4).Zip(s.Wander(s.Rng.Fork("talk"), 0.35, 12), (a, w) => a + w > 0.45 ? 1 : 0);
            s.Add("voices", World.Speech(s, "team", 128, talk, false), -39, 0.6);
        });
        Add("fridge-many-cycles", "A freezer with short cycles in the same room.", OutsideHum, 340, 48000, s => TestActivity.Independent(s), Show.Desktop,
            (s, _) => s.Add("freezer", World.Compressor(s, "freezer", 60, World.During(s, (12, 61), (104, 150), (198, 247), (291, 338))), -41, 0.7));
        Add("air-conditioner", "An air conditioner cycles with nearly the same rhythm as the load, slowly drifting out of step.", OutsideHum, 345, 48000, s => Activity.From(s.Rng.Fork("activity"), s.Seconds, Enumerable.Range(0, 20).SelectMany(_ => new[] { new Phase(28, 0.05, 0.03), new Phase(28, 0.12, 0.95, 90) })), Show.Basic,
            (s, _) => s.Add("air conditioner", World.Compressor(s, "ac", 50, s.Fn(t => (t + 6) % 67 > 31 ? 1 : 0)), -40, 0.9));
        Add("house-pump", "The heating pump of the house comes on twice.", OutsideHum, 270, 44100, TestActivity.Office, Show.Notebook, (s, _) => s.Add("house pump", TestSounds.HousePump(s, "heating", 50, World.During(s, (31, 96), (158, 233))), -42, 1));
        Add("one-coincidence", "A ventilation system starts within seconds of the only change of load and stays on.", OutsideHum, 170, 48000, s => TestActivity.Once(s, 71, 0.9, 0.05), Show.Desktop, (s, _) =>
        {
            var y = Dsp.Shaped(s.N, s.Fs, s.Rng.Fork("vent"), 2, (60, 0), (200, -1), (700, -7), (2500, -20), (20000, -55));
            Dsp.Gain(y, s.Fs, s.Fn(t => t < 73 ? 0 : 1).Lag(1.5));
            s.Add("ventilation", y, -40, 1);
        }, Undetermined);
        Add("lamp", "A lamp with a buzzing driver is switched on and off.", OutsideHum, 200, 48000, TestActivity.Export, Show.Basic, (s, _) => s.Add("lamp", TestSounds.LampBuzz(s, "desk", 50, World.During(s, (0, 52), (83, 121), (170, 200)).Lag(0.05)), -45, 0.7));
        Add("hum-60", "A constant hum on 120 Hz; it could come from the PC or from the house.", [NoiseSource.MainsHum, .. OutsideHum], 190, 48000, s => TestActivity.Independent(s), Show.Basic,
            (s, _) => s.Add("hum", PcSources.Hum(s, "transformer", 60, s.Constant(1), (2, 0), (4, -8), (6, -3), (8, -14), (10, -11)), -41, 0.9), Undetermined);
    }

    private static void Mixed(CaseList c)
    {
        for (var v = 0; v < 4; v++)
        {
            var k = v;
            c.Add($"coil-gpu-fan-{v + 1}", CaseGroup.MixedSources, Source, "Whine at once, fan later: both from the graphics card.", k % 2 == 0 ? [GpuCoil, NoiseSource.GpuFan] : [NoiseSource.GpuFan, GpuCoil], [GpuCoil, .. Names.GpuFan],
                270 + 25 * k, k == 2 ? 44100 : 48000, s =>
                {
                    var r = P(s);
                    var pc = new Pc(s, Build(s) with { GpuFan = (900, r.U(2000, 3200)), GpuKelvinPerWatt = 0.2, GpuMaxW = 270, GpuSinkSeconds = r.U(22, 48) },
                        k switch { 0 => TestActivity.Render(s, true), 1 => TestActivity.Benchmark(s), 2 => TestActivity.Surges(s), _ => TestActivity.Independent(s, 0) });
                    Sensors(s, pc, k % 2 == 0 ? Show.Desktop : Show.Basic);
                    s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 45, 270, r.U(0.6, 1.6)), new CoilSound { Partials = [(r.LogU(1700, 12000), 0), (r.LogU(2500, 13000), -r.U(2, 9))], PitchShift = r.U(-0.05, 0.05), Roughness = r.LogU(3, 25) }), -41 - 3 * (k % 2), r.U(0.2, 0.7));
                    s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, FanSound.Random(r)), -44 + 3 * (k % 2), r.U(0.2, 0.7));
                    Background(s, -64, -55);
                });
        }
        for (var v = 0; v < 3; v++)
        {
            var k = v;
            c.Add($"vrm-coil-{v + 1}", CaseGroup.MixedSources, Source, "Processor and graphics card each have a whine of their own and work at different times.", [GpuCoil, NoiseSource.CpuPowerDelivery], [GpuCoil, NoiseSource.CpuPowerDelivery],
                300, 48000, s =>
                {
                    var r = P(s);
                    var pc = new Pc(s, Build(s), TestActivity.Independent(s, 0.08 * k));
                    Sensors(s, pc, Show.Desktop);
                    var f = r.LogU(2300, 5200);
                    s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 45, pc.Spec.GpuMaxW), new CoilSound { Partials = [(f, 0), (f * 2.07, -8)], HissDb = -12 }), -42, 0.4);
                    s.Add("vrm", PcSources.Coil(s, "vrm", Drive(pc.CpuPower, 50, pc.Spec.CpuMaxW), new CoilSound { Partials = [(f * r.U(1.35, 1.8), 0)], HissDb = -10 }), -44, 0.4);
                    QuietFans(s, pc);
                    Background(s, -64, -55);
                });
            c.Add($"two-fans-{v + 1}", CaseGroup.MixedSources, Source, "Processor fan and graphics fan are both loud, each with its own load.", [NoiseSource.CpuFan, NoiseSource.GpuFan], [NoiseSource.CpuFan, .. Names.GpuFan], 340, 48000, s =>
            {
                var r = P(s);
                var pc = new Pc(s, Build(s) with
                {
                    CpuFan = (r.U(600, 800), r.U(1700, 2300)), CpuSinkSeconds = r.U(16, 28), CpuKelvinPerWatt = 0.42, CpuMaxW = 140,
                    GpuFan = (r.U(850, 1100), r.U(2000, 3000)), GpuKelvinPerWatt = 0.2, GpuMaxW = 270, GpuSinkSeconds = r.U(18, 34), GpuFanStops = k == 1,
                }, TestActivity.Independent(s, 0));
                Sensors(s, pc, k == 2 ? Show.Desktop : Show.Full);
                s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, FanSound.Random(r) with { Blades = 9 }), -40, 0.4);
                s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, FanSound.Random(r) with { Blades = 11 }), -40, 0.4);
                Background(s, -64, -55);
            });
            c.Add($"disk-in-noise-{v + 1}", CaseGroup.MixedSources, Source, "Disk rattling on top of an unrelated sound of the house.", [NoiseSource.HardDisk], [NoiseSource.HardDisk, .. OutsideHum], 260, k == 1 ? 44100 : 48000, s =>
            {
                var pc = new Pc(s, Build(s), TestActivity.Scan(s));
                Sensors(s, pc, Show.Basic);
                s.Add("seeks", PcSources.Seeks(s, "disk", pc.Activity.Disk, 20, 0, 1100 + 700 * k), -41, 0.3);
                if (k == 0) s.Add("traffic", World.Traffic(s, "street", 12), -43, 1);
                else if (k == 1) s.Add("freezer", World.Compressor(s, "freezer", 50, World.During(s, (0, 73), (131, 205))), -42, 0.9);
                else s.Add("rain", TestSounds.Rain(s, "window"), -50, 1);
                QuietFans(s, pc);
                Background(s, -64, -55);
            });
            c.Add($"coil-in-noise-{v + 1}", CaseGroup.MixedSources, Source, "Whine of the graphics card on top of an unrelated sound of the house.", [GpuCoil], [GpuCoil, .. OutsideHum], 280, 48000, s =>
            {
                var pc = new Pc(s, Build(s), k == 1 ? TestActivity.Render(s, true) : TestActivity.Benchmark(s));
                Sensors(s, pc, k == 0 ? Show.Desktop : Show.Basic);
                s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 45, pc.Spec.GpuMaxW), new CoilSound { Partials = [(3900 + 2300 * k, 0), (6900 + 2100 * k, -5)], HissDb = -8, Roughness = 12 }), -43, 0.4);
                if (k == 0) s.Add("vacuum", TestSounds.Vacuum(s, "next door", World.During(s, (40, 105), (170, 215))), -41, 1);
                else if (k == 1) s.Add("music", TestSounds.WallMusic(s, "wall", 98), -41, 1);
                else s.Add("voices", World.Speech(s, "guests", 150, World.During(s, (10, 88), (140, 230)), false), -38, 0.7);
                QuietFans(s, pc);
                Background(s, -64, -55);
            });
        }
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"four-parts-{v + 1}", CaseGroup.MixedSources, Source, "Whine, disk, processor fan and pump in one long session.", [GpuCoil, NoiseSource.CpuFan, NoiseSource.HardDisk, NoiseSource.Pump],
                [GpuCoil, NoiseSource.HardDisk, NoiseSource.Pump, .. Names.CpuFan], 355, 48000, s =>
                {
                    var r = s.Rng.Fork("day");
                    IEnumerable<Phase> Phases()
                    {
                        while (true)
                        {
                            // Every part has its turn in each round, in changing order.
                            foreach (var kind in new[] { 0, 1, 2 }.OrderBy(_ => r.U()).ToArray())
                            {
                                yield return new Phase(r.U(7, 17), 0.05, 0.03);
                                yield return kind switch
                                {
                                    0 => new Phase(r.U(12, 27), 0.12, 0.03, 0, 0.9),
                                    1 => new Phase(r.U(16, 34), 0.97, 0.03),
                                    _ => new Phase(r.U(14, 32), 0.1, 0.96, 140),
                                };
                            }
                        }
                    }
                    var pc = new Pc(s, Build(s) with { CpuFan = (650, 2100), CpuSinkSeconds = 18, CpuKelvinPerWatt = 0.42, CpuMaxW = 140 }, Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases()));
                    Sensors(s, pc, Show.Full | Show.Pump);
                    s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 45, pc.Spec.GpuMaxW), new CoilSound { Partials = [(3300 + 3400 * k, 0), (8700, -6)] }), -42, 0.4);
                    s.Add("seeks", PcSources.Seeks(s, "disk", pc.Activity.Disk, 22, 0, 1700), -42, 0.3);
                    s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, FanSound.Random(P(s))), -41, 0.4);
                    s.Add("pump", PcSources.Pump(s, "pump", pc.PumpRpm, 6, 1), -51, 0.4);
                    Background(s, -64, -56);
                });
        }
        c.Add("fans-in-step", CaseGroup.MixedSources, Source, "Three fans are driven by one curve; it is clear that fans are heard, but not which.", [NoiseSource.CaseFan, NoiseSource.CpuFan, NoiseSource.GpuFan],
            [NoiseSource.UnspecifiedFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.GpuFan, NoiseSource.Airflow], 300, 48000, s =>
            {
                var pc = new Pc(s, Build(s) with { CpuFan = (650, 1900), CpuKelvinPerWatt = 0.42, CpuMaxW = 140, CpuSinkSeconds = 22 }, TestActivity.Streaming(s));
                pc.CaseFan = pc.CpuFan.Map(x => 180 + 0.62 * x).Lag(0.5);
                pc.GpuFan = pc.CpuFan.Map(x => 300 + 0.95 * x).Lag(0.7);
                Sensors(s, pc, Show.Full);
                s.Add("case fan", PcSources.Fan(s, "case", pc.CaseFan, new FanSound { Blades = 7, ToneDb = -5 }), -41, 0.5);
                s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound { Blades = 9, ToneDb = -6 }), -43, 0.5);
                s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, new FanSound { Blades = 13, ToneDb = -7 }), -44, 0.5);
                Background(s, -64, -56);
            });
        c.Add("charger-and-fan", CaseGroup.MixedSources, Source, "A notebook: the charger whines while connected, the fan follows the processor.", [NoiseSource.CpuFan, NoiseSource.ChargerOrAdapter], [NoiseSource.ChargerOrAdapter, .. Names.CpuFan], 330, 48000, s =>
        {
            var ac = World.During(s, (17, 74), (121, 163), (214, 288));
            var pc = new Pc(s, new PcSpec { CpuIdleW = 6, CpuMaxW = 60, CpuKelvinPerWatt = 0.85, CpuSinkSeconds = 16, GpuIdleW = 1, GpuMaxW = 10, CpuFan = (1500, 4200) }, TestActivity.Render(s, false));
            Sensors(s, pc, Show.Notebook);
            pc.AddBattery(ac, 55, 45);
            s.Add("charger", PcSources.BurstMode(s, "charger", ac.Lag(0.08), s.Fn(_ => 7400), 60, 0.4), -46, 0.7);
            s.Add("fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound { Blades = 29, ToneDb = -4, AirHz = 1500 }), -41, 0.4);
            Background(s, -64, -56);
        });
        c.Add("coil-over-steady-pump", CaseGroup.MixedSources, Source, "A pump hums all the time; on top the graphics card whines under load.", [NoiseSource.Pump, GpuCoil], [GpuCoil, NoiseSource.Pump], 240, 48000, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Surges(s));
            Sensors(s, pc, Show.Desktop);
            s.Add("pump", PcSources.Pump(s, "pump", pc.PumpRpm, 6, 0.5), -42, 0.4);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 45, pc.Spec.GpuMaxW), new CoilSound { Partials = [(7800, 0)], HissDb = -5, Roughness = 20 }), -46, 0.4);
            Background(s, -64, -56);
        });
    }

    private static void Unknown(CaseList c)
    {
        void Add(string id, ExpectedAnswer answer, string what, NoiseSource[] acceptable, double seconds, int fs, Func<Scene, Activity> activity, Show show, Action<Scene, Pc> noise) =>
            c.Add(id, CaseGroup.UnknownSound, answer, what, Names.None, acceptable, seconds, fs, s =>
            {
                var pc = new Pc(s, Build(s), activity(s));
                Sensors(s, pc, show);
                noise(s, pc);
                QuietFans(s, pc);
                Background(s, -64, -55);
            });

        Add("toothbrush", External, "An electric toothbrush in the bathroom, twice.", FromOutside, 200, 48000, s => TestActivity.Independent(s), Show.Desktop,
            (s, _) => s.Add("toothbrush", TestSounds.HandAppliance(s, "brush", 258, World.During(s, (18, 77), (112, 171))), -43, 0.9));
        Add("shaver", External, "An electric shaver is used for a while.", FromOutside, 180, 44100, TestActivity.Office, Show.Basic,
            (s, _) => s.Add("shaver", TestSounds.HandAppliance(s, "shaver", 118, World.During(s, (40, 128))), -41, 0.7));
        Add("phone", External, "A phone vibrates on the table again and again.", [.. FromOutside, NoiseSource.MechanicalContactOrResonance], 190, 48000, TestActivity.Export, Show.Full, (s, _) => s.Add("phone", TestSounds.PhoneVibration(s, "table", 14), -40, 0.3));
        Add("drip-regular", External, "A tap drips almost like a clock.", FromOutside, 170, 48000, s => TestActivity.Render(s, true), Show.Basic, (s, _) => s.AddRaw("drip", TestSounds.Drip(s, "sink", 1.35, 0.03), Dsp.Db(-27), 0.9));
        Add("drip-irregular", External, "Drops fall at uneven intervals.", FromOutside, 210, 44100, TestActivity.Surges, Show.Desktop, (s, _) => s.AddRaw("drip", TestSounds.Drip(s, "gutter", 2.1, 0.5), Dsp.Db(-25), 0.9));
        Add("smoke-alarm", External, "A smoke alarm asks for a new battery about every 40 seconds.", FromOutside, 300, 48000, TestActivity.Benchmark, Show.Desktop, (s, _) => s.AddRaw("alarm", TestSounds.AlarmChirp(s, "hall", 41), Dsp.Db(-31), 1));
        Add("whistle-drifting", Undetermined, "A thin whistle wanders slowly by itself; no reading moves with it.", [NoiseSource.Unknown], 260, 48000, s => TestActivity.Independent(s), Show.Full,
            (s, _) => s.Add("whistle", PcSources.Coil(s, "whistle", s.Constant(1), new CoilSound { Partials = [(5870, 0)], PitchWander = 0.02, Roughness = 5, HissDb = -22, FlutterDb = 2.5 }), -47, 0.6));
        Add("sweeping-tone", Undetermined, "A tone sweeps up and down all the time, whatever the PC does.", FromOutside, 200, 48000, TestActivity.Streaming, Show.Desktop, (s, _) => s.Add("sweep", TestSounds.Sweeper(s, "repeller", 8800, 0.12, 9.5), -48, 0.8));
        Add("whistle-comes-and-goes", Undetermined, "A tone switches on and off in a pattern that fits no reading.", [NoiseSource.Unknown, NoiseSource.EnvironmentOrExternal], 280, 48000, s => TestActivity.Independent(s), Show.Desktop, (s, _) =>
        {
            var r = s.Rng.Fork("pattern");
            double until = 0;
            var on = false;
            var gate = s.Fn(t =>
            {
                if (t >= until) { on = !on; until = t + r.U(4, 26); }
                return on ? 1 : 0;
            }).Lag(0.05);
            s.Add("tone", PcSources.Coil(s, "gated", gate, new CoilSound { Partials = [(4430, 0), (8860, -10)], Roughness = 3, HissDb = -25 }), -45, 0.6);
        });
        Add("birds-dense", External, "Many birds in the morning.", FromOutside, 230, 48000, TestActivity.Scan, Show.Notebook, (s, _) =>
        {
            s.Add("bird a", World.Bird(s, "a", 5200, 2.2), -44, 0.9);
            s.Add("bird b", World.Bird(s, "b", 2900, 4), -46, 0.9);
        });
        Add("clock-with-load", External, "A quick clock ticks four times per second during steady rendering.", FromOutside, 200, 44100, s => TestActivity.Render(s, false), Show.Desktop, (s, _) => s.AddRaw("clock", World.Clock(s, "alarm", 0.25, 3900), Dsp.Db(-33), 0.5));
        c.Add("creaking", CaseGroup.UnknownSound, Undetermined, "Plastic cracks now and then, a little more often while the case warms up or cools down.", [NoiseSource.MechanicalContactOrResonance], [NoiseSource.MechanicalContactOrResonance, NoiseSource.Unknown], 310, 48000, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Render(s, true));
            Sensors(s, pc, Show.Desktop);
            var r = s.Rng.Fork("cracks");
            var y = s.Buffer();
            for (var t = r.Exp(9); t < s.Seconds - 0.5; t += 0.4 + r.Exp(11)) Dsp.AddImpact(y, s.Fs, r, t, Math.Exp(0.6 * r.N()), (r.LogU(900, 2600), 0.004, 1), (r.LogU(3000, 6000), 0.002, 0.6), (r.LogU(250, 500), 0.01, 0.4));
            s.AddRaw("cracks", y, Dsp.Db(-22), 0.3);
            QuietFans(s, pc);
            Background(s, -64, -55);
        });
        c.Add("loose-screw", CaseGroup.UnknownSound, Undetermined, "Something buzzes against metal all the time; no reading varies enough to say why.", [NoiseSource.MechanicalContactOrResonance], [NoiseSource.MechanicalContactOrResonance, NoiseSource.Unknown], 180, 48000, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Nothing(s));
            Sensors(s, pc, Show.Desktop);
            s.Add("buzz", PcSources.PanelRattle(s, "screw", s.Wander(s.Rng.Fork("shake"), 0.4, 6).Map(x => 41 + x), s.Constant(0.8), 1500), -43, 0.4);
            Background(s, -64, -55);
        });
        c.Add("fan-like-outside", CaseGroup.UnknownSound, External, "The kitchen hood of the neighbours sounds like a fan and changes its step by itself.", Names.None, FromOutside, 290, 48000, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Independent(s));
            Sensors(s, pc, Show.Full);
            var steps = new[] { 0.0, 1450, 2100, 1450, 0, 2600, 1450 };
            var speed = s.Fn(t => steps[Math.Min(6, (int)(t / 41.5))]).Lag(1, 2.5);
            s.Add("hood", PcSources.Fan(s, "hood", speed, new FanSound { Blades = 8, ToneDb = -6, AirHz = 420 }), -39, 1);
            QuietFans(s, pc);
            Background(s, -64, -55);
        });
    }

    private static void Poor(CaseList c)
    {
        void Add(string id, ExpectedAnswer answer, string what, NoiseSource[] truth, NoiseSource[] acceptable, double seconds, int fs, Func<Scene, Activity> activity, Show show,
            Func<Scene, Microphone, Microphone> microphone, Action<Scene, Pc> noise, Func<PcSpec, PcSpec>? spec = null) =>
            c.Add(id, CaseGroup.PoorQuality, answer, what, truth, acceptable, seconds, fs, s =>
            {
                var pc = new Pc(s, (spec ?? (x => x))(Build(s)), activity(s));
                Sensors(s, pc, show);
                noise(s, pc);
                Background(s, -60, -52);
                s.Microphone = microphone(s, s.Microphone);
            });
        static PcSpec LoudCpuFan(PcSpec x) => x with { CpuFan = (700, 2100), CpuKelvinPerWatt = 0.42, CpuMaxW = 140, CpuSinkSeconds = 20 };
        static PcSpec LoudGpuFan(PcSpec x) => x with { GpuFan = (900, 2700), GpuKelvinPerWatt = 0.2, GpuMaxW = 270, GpuSinkSeconds = 26 };
        static void CpuFanNoise(Scene s, Pc pc, double db) => s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, FanSound.Random(P(s)) with { ToneDb = -9 }), db, 0.5);
        static void Coil(Scene s, Pc pc, double hz, double db) => s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 45, pc.Spec.GpuMaxW), new CoilSound { Partials = [(hz, 0), (hz * 1.42, -5)], HissDb = -10, Roughness = 10 }), db, 0.5);

        Add("clipped-coil", Source, "The level is too high and the loudest moments are cut off, but the whine under load is unmistakable.", [GpuCoil], Names.Gpu, 220, 48000, TestActivity.Benchmark, Show.Desktop,
            (_, m) => m with { OverloadDb = 28 }, (s, pc) => { Coil(s, pc, 3700, -36); s.Add("knocks", World.Knocks(s, "table", 15, 180), -34, 0.4); });
        Add("clipped-all", Undetermined, "Everything is cut off nearly all the time.", [NoiseSource.GpuFan], Names.GpuFan, 200, 44100, s => TestActivity.Render(s, true), Show.Basic,
            (_, m) => m with { OverloadDb = 36 }, (s, pc) => s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, FanSound.Random(P(s))), -31, 0.5), LoudGpuFan);
        Add("gain-pumping", Undetermined, "Automatic gain with voices in between: the fan seems to get louder whenever nobody speaks.", Names.None, Names.SomeFan, 240, 48000, TestActivity.Office, Show.Notebook,
            (_, m) => m with { AutomaticGain = true }, (s, _) =>
            {
                s.Add("voice", World.Speech(s, "me", 112, World.During(s, (12, 40), (71, 109), (150, 158), (190, 226)), false), -35, 0.3);
                s.Add("steady", PcSources.Fan(s, "steady", s.Constant(1300), new FanSound { ToneDb = -12 }), -50, 0.6);
            });
        Add("gain-and-coil", Source, "Automatic gain changes all levels, but the tone still appears with every surge of the graphics card.", [GpuCoil], Names.Gpu, 210, 48000, TestActivity.Surges, Show.Desktop,
            (_, m) => m with { AutomaticGain = true }, (s, pc) => Coil(s, pc, 5300, -46));
        Add("suppressed-fan", Undetermined, "Noise suppression has removed the fan.", [NoiseSource.CpuFan], Names.CpuFan, 260, 48000, s => TestActivity.Render(s, false), Show.Desktop,
            (_, m) => m with { NoiseSuppression = true }, (s, pc) => CpuFanNoise(s, pc, -45), LoudCpuFan);
        Add("suppressed-codec", Undetermined, "Noise suppression and a speech codec together: only scraps are left.", [GpuCoil], Names.Gpu, 180, 48000, TestActivity.Benchmark, Show.Basic,
            (_, m) => m with { NoiseSuppression = true, CodecHz = 7000 }, (s, pc) => Coil(s, pc, 7900, -45));
        Add("codec-fan", Source, "A phone recording without treble; the fan that follows the processor is still clear.", [NoiseSource.CpuFan], Names.CpuFan, 260, 48000, s => TestActivity.Render(s, false), Show.Full,
            (_, m) => m with { CodecHz = 6800 }, (s, pc) => s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound { ToneDb = 1, Blades = 9 }), -38, 0.5), LoudCpuFan);
        Add("codec-narrow", Undetermined, "Telephone quality: the whine lies above what was recorded.", [GpuCoil], Names.Gpu, 190, 44100, TestActivity.Surges, Show.Desktop, (_, m) => m with { CodecHz = 3400 }, (s, pc) => Coil(s, pc, 5100, -42));
        Add("inaudible-level", Undetermined, "The microphone gain is almost zero; only its own noise is left.", [NoiseSource.CpuFan], Names.CpuFan, 170, 48000, s => TestActivity.Render(s, false), Show.Desktop,
            (_, m) => m with { SelfNoiseDb = -71 }, (s, pc) => CpuFanNoise(s, pc, -90), LoudCpuFan);
        Add("cable-hum-60", Undetermined, "The recording device adds mains hum with all its harmonics.", Names.None, [NoiseSource.CaptureArtifact, NoiseSource.MainsHum], 160, 48000, TestActivity.Scan, Show.Basic,
            (_, m) => m with { CableHumDb = -36, CableHumHz = 60, HighPassHz = 20 }, (_, _) => { });
        Add("cable-hum-with-coil", Source, "Mains hum from the cable, and in addition a whine that follows the graphics card.", [GpuCoil], [GpuCoil, NoiseSource.CaptureArtifact, NoiseSource.MainsHum], 230, 48000, TestActivity.Benchmark, Show.Desktop,
            (_, m) => m with { CableHumDb = -43, HighPassHz = 20 }, (s, pc) => Coil(s, pc, 4600, -43));
        Add("one-minute", Undetermined, "One minute with a single, late change of load.", [GpuCoil], Names.Gpu, 60, 48000, s => TestActivity.Once(s, 49, 0.1, 0.95), Show.Basic, (_, m) => m, (s, pc) => Coil(s, pc, 6100, -48));
        Add("many-gaps", Undetermined, "The wireless microphone loses the connection all the time.", [NoiseSource.CpuFan], Names.CpuFan, 130, 44100, TestActivity.Office, Show.Notebook, (s, m) =>
        {
            var r = s.Rng.Fork("gaps");
            var gaps = new List<(double, double)>();
            for (var t = r.U(1, 5); t < 128; t += r.U(2, 7)) { var length = r.U(0.8, 4.5); gaps.Add((t, length)); t += length; }
            return m with { Gaps = gaps };
        }, (s, pc) => CpuFanNoise(s, pc, -47), LoudCpuFan);
        Add("noisy-microphone", Undetermined, "The microphone hisses so much that the faint whine cannot be told from it.", [GpuCoil], Names.Gpu, 200, 48000, TestActivity.Benchmark, Show.Desktop,
            (_, m) => m with { SelfNoiseDb = -41 }, (s, pc) => s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 45, pc.Spec.GpuMaxW), new CoilSound { Partials = [(6700, 0)], HissDb = 0, Roughness = 60 }), -78, 0.5));
    }

    private static void Several(CaseList c)
    {
        for (var v = 0; v < 3; v++)
        {
            var k = v;
            c.Add($"together-{v + 1}", CaseGroup.SeveralChanges, Undetermined, "Playing and encoding: every reading rises and falls at once, and the whine with them.", [k == 1 ? NoiseSource.CpuPowerDelivery : k == 0 ? GpuCoil : NoiseSource.PowerSupplyElectronics],
                [GpuCoil, NoiseSource.CpuPowerDelivery, NoiseSource.PowerSupplyElectronics], 240 + 20 * k, k == 1 ? 44100 : 48000, s =>
                {
                    var r = P(s);
                    var pc = new Pc(s, Build(s), TestActivity.Streaming(s));
                    Sensors(s, pc, k == 2 ? Show.Basic : Show.Desktop);
                    var watts = k switch { 0 => pc.GpuPower, 1 => pc.CpuPower, _ => pc.SystemPower };
                    var (low, high) = (watts.Min, watts.Max);
                    s.Add("coil", PcSources.Coil(s, "coil", Drive(watts, low + 0.25 * (high - low), high), new CoilSound { Partials = [(r.LogU(2000, 11000), 0), (r.LogU(3000, 13000), -6)], Roughness = r.LogU(3, 20) }), -44, r.U(0.2, 0.8));
                    QuietFans(s, pc);
                    Background(s, -64, -55);
                });
        }
        for (var v = 0; v < 3; v++)
        {
            var k = v;
            c.Add($"indifferent-{v + 1}", CaseGroup.SeveralChanges, Undetermined, "All readings are in motion, the audible noise is not.", k == 1 ? [NoiseSource.Pump] : [NoiseSource.PowerSupplyFan], k == 1 ? [NoiseSource.Pump] : Names.PsuFan, 250 + 30 * k, 48000, s =>
            {
                var r = P(s);
                var pc = new Pc(s, Build(s) with { CpuFan = (600, 1500), CpuKelvinPerWatt = 0.4, CpuMaxW = 140, GpuFan = (900, 1600), GpuKelvinPerWatt = 0.2, GpuMaxW = 260 }, k switch { 0 => TestActivity.Independent(s, 0.3), 1 => TestActivity.Streaming(s), _ => TestActivity.Stairs(s, true) });
                Sensors(s, pc, Show.Full);
                if (k == 1) s.Add("steady", PcSources.Pump(s, "steady", pc.PumpRpm.Map(x => x * 0.8), 6, 1), -41, 0.4);
                else s.Add("steady", PcSources.Fan(s, "steady", s.Wander(r, 6, 11).Map(x => r_(k) + x), FanSound.Random(r)), -40, 0.5);
                QuietFans(s, pc, -70, -65);
                Background(s, -64, -56);
            });
        }
        static double r_(int k) => k == 0 ? 1870 : 1090;
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"one-of-many-{v + 1}", CaseGroup.SeveralChanges, Source, "Disk, processor and graphics card are all in use at different times; one of them makes the noise.", [k == 0 ? NoiseSource.HardDisk : GpuCoil], k == 0 ? Names.Disk : Names.Gpu, 320, 48000, s =>
            {
                var r = s.Rng.Fork("mix");
                IEnumerable<Phase> Phases()
                {
                    while (true)
                    {
                        yield return new Phase(r.U(6, 15), 0.05, 0.03);
                        yield return new Phase(r.U(8, 24), r.Chance(0.5) ? 0.9 : 0.08, r.Chance(0.5) ? 0.95 : 0.04, 70, r.Chance(0.5) ? 0.85 : 0.02);
                    }
                }
                var pc = new Pc(s, Build(s), Activity.From(s.Rng.Fork("activity"), s.Seconds, Phases()));
                Sensors(s, pc, Show.Full);
                if (k == 0) s.Add("seeks", PcSources.Seeks(s, "disk", pc.Activity.Disk, 24, 0, 1450), -41, 0.4);
                else s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 45, pc.Spec.GpuMaxW), new CoilSound { Partials = [(2240, 0), (6010, -4)], Roughness = 15, HissDb = -9 }), -43, 0.4);
                QuietFans(s, pc);
                Background(s, -64, -55);
            });
        }
        c.Add("one-fan-of-four", CaseGroup.SeveralChanges, Source, "Four fans with their own curves; the case fan is the loud one.", [NoiseSource.CaseFan], Names.CaseFan, 340, 48000, s =>
        {
            var pc = new Pc(s, Build(s) with { CpuFan = (700, 1700), CpuKelvinPerWatt = 0.42, CpuMaxW = 140, CpuSinkSeconds = 18, GpuFan = (900, 2300), GpuKelvinPerWatt = 0.2, GpuMaxW = 260, GpuSinkSeconds = 24 }, TestActivity.Independent(s, 0));
            pc.CaseFan = TestSounds.Hunting(s, 1150, 380, 58);
            Sensors(s, pc, Show.Full | Show.Pump);
            s.Add("case fan", PcSources.Fan(s, "case", pc.CaseFan, new FanSound { Blades = 7, ToneDb = 1 }), -38, 0.5);
            QuietFans(s, pc);
            Background(s, -64, -56);
        });
        c.Add("cooling-down", CaseGroup.SeveralChanges, Undetermined, "Everything cools down after work while the ventilation of the building fades; nothing repeats.", Names.None, [NoiseSource.EnvironmentOrExternal], 330, 48000, s =>
        {
            var pc = new Pc(s, Build(s) with { CpuSinkSeconds = 130, GpuSinkSeconds = 150 }, Activity.From(s.Rng.Fork("activity"), s.Seconds, [new Phase(14, 0.9, 0.9, 60), new Phase(2000, 0.05, 0.03)]));
            Sensors(s, pc, Show.Desktop);
            var y = Dsp.Shaped(s.N, s.Fs, s.Rng.Fork("vent"), 2, (50, 0), (250, -2), (1000, -9), (3500, -24), (20000, -55));
            Dsp.Gain(y, s.Fs, s.Fn(t => Math.Exp(-t / 160)) * s.Wander(s.Rng.Fork("vent-level"), 0.1, 5).Map(x => Math.Exp(x)));
            s.Add("ventilation", y, -41, 1);
            Background(s, -64, -56);
        });
        c.Add("missing-culprit", CaseGroup.SeveralChanges, Undetermined, "Whine of the graphics card on a PC that reports only the processor, which happens to work at other times.", [GpuCoil], Names.Gpu, 260, 48000, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Independent(s, 0));
            Sensors(s, pc, Show.CpuLoad | Show.CpuTemperature | Show.CpuPower | Show.MemoryLoad);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 45, pc.Spec.GpuMaxW), new CoilSound { Partials = [(3350, 0), (7120, -5)] }), -43, 0.4);
            QuietFans(s, pc);
            Background(s, -64, -55);
        });
        c.Add("warming-up-silent", CaseGroup.SeveralChanges, ExpectedAnswer.Nothing, "Everything warms up and fans change a little; to the ear nothing happens.", [NoiseSource.CpuFan], [.. Names.CpuFan, NoiseSource.CaseFan, NoiseSource.GpuFan, NoiseSource.EnvironmentOrExternal], 290, 48000, s =>
        {
            var pc = new Pc(s, Build(s) with { CpuSinkSeconds = 120 }, TestActivity.Once(s, 25, 0.6, 0.7));
            Sensors(s, pc, Show.Full);
            QuietFans(s, pc, -70, -65);
            Background(s, -57, -50);
        });
    }
}
