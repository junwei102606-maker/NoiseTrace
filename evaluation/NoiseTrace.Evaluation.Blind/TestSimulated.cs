using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Blind.Synthesis;

namespace NoiseTrace.Evaluation.Blind;

/// <summary>
/// LOCKED. Simulated cases for the final measurement. Reading this file while working on the detector makes the measurement
/// worthless.
/// </summary>
internal static partial class TestSimulated
{
    private const NoiseSource GpuCoil = NoiseSource.GpuElectronics;
    private const ExpectedAnswer Source = ExpectedAnswer.Source, Undetermined = ExpectedAnswer.Undetermined, External = ExpectedAnswer.External;

    private static Rng P(Scene s) => s.Rng.Fork("params");

    private static Curve Drive(Curve value, double from, double to, double power = 1) => value.Map(v => Math.Pow(Math.Clamp((v - from) / (to - from), 0, 1), power));

    private static void Background(Scene s, double low = -63, double high = -48) =>
        s.Add("room", World.RoomTone(s, s.Rng.Fork("room-unrest").U(0.7, 2.6), s.Rng.Fork("room-slope").U(-6, -3)), s.Rng.Fork("room-level").U(low, high), 0.9);

    private static void QuietFans(Scene s, Pc pc, double low = -68, double high = -59)
    {
        var r = s.Rng.Fork("quiet");
        s.Add("quiet cpu fan", PcSources.Fan(s, "quiet-cpu", pc.CpuFan, FanSound.Random(r) with { ToneDb = -13 }), r.U(low, high), 0.7);
        if (r.Chance(0.6)) s.Add("quiet case fan", PcSources.Fan(s, "quiet-case", pc.CaseFan, FanSound.Random(r) with { ToneDb = -13 }), r.U(low, high), 0.7);
    }

    /// <summary>A PC whose build differs from case to case; quiet fans unless told otherwise.</summary>
    private static PcSpec Build(Scene s)
    {
        var r = s.Rng.Fork("build");
        return new PcSpec
        {
            Ambient = r.U(19, 31), CpuIdleW = r.U(9, 38), CpuMaxW = r.U(65, 190), GpuIdleW = r.U(6, 32), GpuMaxW = r.U(120, 340),
            CpuKelvinPerWatt = r.U(0.24, 0.4), CpuSinkSeconds = r.U(25, 110), GpuKelvinPerWatt = r.U(0.12, 0.17), GpuSinkSeconds = r.U(35, 120),
            CpuFan = (r.U(500, 900), r.U(950, 1150)), CpuFanCurve = (r.U(40, 52), r.U(72, 88)), GpuFan = (r.U(800, 1000), r.U(1050, 1250)),
            GpuFanCurve = (r.U(48, 58), r.U(72, 84)), GpuFanStops = r.Chance(0.6), CaseFan = (r.U(450, 700), r.U(720, 900)),
            CaseFanCurve = (r.U(42, 50), r.U(65, 80)), Hysteresis = r.U(1.5, 6), SpinUpSeconds = r.U(0.7, 3), SpinDownSeconds = r.U(2, 9),
        };
    }

    private static void Sensors(Scene s, Pc pc, Show show)
    {
        var r = s.Rng.Fork("sensor-choice");
        s.PollSeconds = r.Pick(0.5, 1, 1, 1, 1.5, 2);
        pc.AddSensors(show, r.LogU(0.001, 0.03), null, r.Chance(0.3) ? r.I(1, 3) : 0);
    }

    private static List<(double From, double To)> Segments(Scene s, string test, string a, string b, int repeats, double length, double pause)
    {
        s.GuidedTestId = test;
        var r = s.Rng.Fork("segments");
        var on = new List<(double, double)>();
        var t = r.U(0.5, 4);
        for (var k = 1; k <= repeats; k++)
        {
            s.AddSegment(a, k, t, t + length);
            t += length;
            var switchOn = t + pause * r.U(0.15, 0.7);
            t += pause;
            s.AddSegment(b, k, t, t + length);
            t += length;
            on.Add((switchOn, t + pause * r.U(0.15, 0.7)));
            t += pause;
        }
        return on;
    }

    private static double SegmentSeconds(int repeats, double length, double pause) => Math.Max(60, 4.5 + repeats * 2 * (length + pause));

    public static IEnumerable<EvaluationCase> All()
    {
        var c = new CaseList(DataSplit.Development, EvidenceKind.Simulated, "test-sim", 0x7E57_CA5E_0011);
        Coils(c);
        Fans(c);
        OtherParts(c);
        Guided(c);
        Normal(c);
        Environment(c);
        Mixed(c);
        Unknown(c);
        Poor(c);
        Several(c);
        return c.Cases;
    }

    private static void Coils(CaseList c)
    {
        // Follows the power, with very different voices.
        for (var v = 0; v < 6; v++)
        {
            var k = v;
            c.Add($"coil-power-{v + 1}", CaseGroup.SingleSource, Source, "Whine of the graphics card that follows its power.", [GpuCoil], Names.Gpu, 130 + 42 * k, k % 3 == 1 ? 44100 : 48000, s =>
            {
                var r = P(s);
                var pc = new Pc(s, Build(s), k switch { 0 => TestActivity.Benchmark(s), 1 => TestActivity.Surges(s), 2 => TestActivity.RoundsWithMenu(s, 240, 0.8), 3 => TestActivity.Independent(s, 0), 4 => TestActivity.Stairs(s, true), _ => TestActivity.Independent(s) });
                Sensors(s, pc, k % 2 == 0 ? Show.Basic : Show.Desktop);
                var f = k switch { 0 => r.U(1250, 1900), 1 => r.U(11000, 13500), 2 => r.U(2100, 3300), 3 => r.U(7500, 10500), 4 => r.U(4200, 6100), _ => r.U(1600, 9000) };
                var partials = Enumerable.Range(0, r.I(1, 5)).Select(i => i == 0 ? (f, 0.0) : (f * r.LogU(0.45, 1.75), -r.U(1, 13))).ToArray();
                s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, pc.Spec.GpuIdleW + r.U(8, 40), pc.Spec.GpuMaxW, r.U(0.5, 2)), new CoilSound
                {
                    Partials = partials, PitchShift = r.U(-0.09, 0.06), PitchWander = r.LogU(0.001, 0.008), Roughness = r.LogU(2, 40),
                    HissDb = r.U(-20, -3), FrameDepth = r.U(0, 0.8), FlutterDb = r.U(0.8, 3.5),
                }, pc.Activity.Fps), r.U(-51, -38), r.U(0.1, 0.9));
                QuietFans(s, pc);
                Background(s);
            });
        }
        // Loudest in the menu with its flood of simple frames, almost silent at full power.
        for (var v = 0; v < 3; v++)
        {
            var k = v;
            var answer = k < 2 ? Source : Undetermined;
            c.Add($"coil-menu-{v + 1}", CaseGroup.SingleSource, answer, k < 2
                    ? "The graphics card buzzes in menus with a very high frame rate, not during the game itself."
                    : "A buzz in the menus of a game; neither load nor power explains it, and the frame rate is not recorded.",
                [GpuCoil], Names.Gpu, 230 + 25 * k, 48000, s =>
                {
                    var r = P(s);
                    var fps = r.U(430, 900);
                    // Without the frame rate the menu must not differ from the game in what the sensors show.
                    var pc = new Pc(s, Build(s), TestActivity.RoundsWithMenu(s, fps, k < 2 ? 0.55 : 0.95));
                    Sensors(s, pc, k < 2 ? Show.Desktop | Show.Fps : Show.Basic & ~Show.CpuLoad);
                    s.Add("buzz", PcSources.FrameBuzz(s, "gpu", pc.Activity.Fps, pc.Activity.Fps.Map(x => Math.Clamp((x - 200) / 300, 0, 1)), r.U(1900, 5200)), r.U(-46, -39), 0.4);
                    QuietFans(s, pc);
                    Background(s);
                });
        }
        c.Add("coil-frame-pitch", CaseGroup.SingleSource, Source, "The pitch of the buzz is the frame rate; its loudness hardly changes.", [GpuCoil], Names.Gpu, 210, 48000, s =>
        {
            var r = P(s);
            var activity = TestActivity.Benchmark(s);
            var pc = new Pc(s, Build(s), activity with { Fps = activity.Gpu.Map(g => g < 0.12 ? 0 : 60 + 260 * (1 - g)).Lag(0.6) });
            Sensors(s, pc, Show.Desktop | Show.Fps);
            s.Add("buzz", PcSources.FrameBuzz(s, "gpu", pc.Activity.Fps, pc.Activity.Gpu.Map(g => g < 0.12 ? 0 : 1), 2600), -41, 0.3);
            QuietFans(s, pc);
            Background(s);
        });
        c.Add("coil-pulses", CaseGroup.SingleSource, Source, "Very short surges of a computing job, each with a chirp of the graphics card.", [GpuCoil], Names.Gpu, 170, 44100, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Surges(s));
            Sensors(s, pc, Show.Basic);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 60, pc.Spec.GpuMaxW * 0.9), new CoilSound { Partials = [(3480, 0), (5230, -3), (6900, -6)], PitchShift = -0.08, HissDb = -6 }), -43, 0.6);
            QuietFans(s, pc);
            Background(s);
        });
        // Processor converters.
        for (var v = 0; v < 3; v++)
        {
            var k = v;
            c.Add($"vrm-{v + 1}", CaseGroup.SingleSource, Source, k == 1 ? "A whine that is there while the processor rests and vanishes when it works." : "A whine that follows the work of the processor.",
                [NoiseSource.CpuPowerDelivery], [NoiseSource.CpuPowerDelivery, NoiseSource.PowerSupplyElectronics], 190 + 35 * k, 48000, s =>
                {
                    var r = P(s);
                    var pc = new Pc(s, Build(s), k switch { 0 => TestActivity.Export(s), 1 => TestActivity.Render(s, false), _ => TestActivity.Stairs(s, false) });
                    Sensors(s, pc, k == 2 ? Show.Basic : Show.Desktop);
                    var up = Drive(pc.CpuPower, pc.Spec.CpuIdleW * 1.6, pc.Spec.CpuMaxW);
                    s.Add("vrm", PcSources.Coil(s, "vrm", k == 1 ? up.Map(x => Math.Pow(1 - x, 3)) : up, new CoilSound
                    {
                        Partials = [(r.LogU(2300, 11500), 0), (r.LogU(3000, 14000), -r.U(3, 10))], PitchShift = r.U(-0.05, 0.05), Roughness = r.LogU(3, 30), PitchWander = 0.004,
                    }), r.U(-49, -42), r.U(0.2, 0.7));
                    QuietFans(s, pc);
                    Background(s);
                });
        }
        // Electronics of the power supply.
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"psu-electronics-{v + 1}", CaseGroup.SingleSource, k == 0 ? Source : Undetermined,
                k == 0 ? "A whine that rises with processor load and with graphics load, whichever of the two is used." : "The power supply whines with the graphics load; nothing shows whether it is the card or the supply.",
                [NoiseSource.PowerSupplyElectronics], k == 0 ? [NoiseSource.PowerSupplyElectronics] : [NoiseSource.PowerSupplyElectronics, GpuCoil], 300, 48000, s =>
                {
                    var pc = new Pc(s, Build(s) with { CpuMaxW = 170, GpuMaxW = 210 }, k == 0 ? TestActivity.Independent(s, 0.2) : TestActivity.Benchmark(s));
                    Sensors(s, pc, Show.Desktop);
                    s.Add("psu", PcSources.Coil(s, "psu", Drive(pc.SystemPower, 110, 300), new CoilSound { Partials = [(8350, 0), (5020, -5)], PitchShift = 0.02, HissDb = -9 }), -43, 0.6);
                    QuietFans(s, pc);
                    Background(s);
                });
        }
    }

    private static void Fans(CaseList c)
    {
        for (var v = 0; v < 4; v++)
        {
            var k = v;
            c.Add($"gpu-fan-{v + 1}", CaseGroup.SingleSource, Source, "The fan of the graphics card reacts to its heat and is loud.", [NoiseSource.GpuFan], Names.GpuFan, 270 + 30 * k, k == 1 ? 44100 : 48000, s =>
            {
                var r = P(s);
                var pc = new Pc(s, Build(s) with { GpuFan = (r.U(850, 1300), r.U(1900, 3400)), GpuSinkSeconds = r.U(22, 45), GpuKelvinPerWatt = 0.2, GpuMaxW = r.U(220, 300), GpuFanStops = k is 0 or 3 },
                    k switch { 0 => TestActivity.Render(s, true), 1 => TestActivity.Benchmark(s), 2 => TestActivity.Independent(s, 0.1), _ => TestActivity.RoundsWithMenu(s, 200, 0.7) });
                Sensors(s, pc, k switch { 0 => Show.Basic, 1 => Show.Basic & ~Show.GpuFanPercent, 2 => Show.Full, _ => Show.Desktop });
                s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, FanSound.Random(r) with { TwinOffset = k == 2 ? 0.013 : 0, Blades = r.Pick(9, 11, 13) }), r.U(-44, -33), r.U(0.2, 0.9));
                QuietFans(s, pc);
                Background(s, -63, -53);
            });
        }
        for (var v = 0; v < 4; v++)
        {
            var k = v;
            c.Add($"cpu-fan-{v + 1}", CaseGroup.SingleSource, Source, k == 3 ? "The fan of a notebook follows the processor; the notebook does not report its speed." : "The processor fan follows the heat of the processor and is loud.",
                [NoiseSource.CpuFan], Names.CpuFan, 250 + 30 * k, 48000, s =>
                {
                    var r = P(s);
                    var pc = new Pc(s, Build(s) with { CpuFan = (r.U(500, 1100), r.U(1900, k == 3 ? 4600 : 2700)), CpuSinkSeconds = r.U(16, 34), CpuKelvinPerWatt = 0.42, CpuMaxW = r.U(120, 160), Hysteresis = r.U(2, 5) },
                        k switch { 0 => TestActivity.Render(s, false), 1 => TestActivity.Independent(s, 0.1), 2 => TestActivity.Stairs(s, false), _ => TestActivity.Render(s, false) });
                    Sensors(s, pc, k switch { 0 => Show.Desktop, 1 => Show.Full, 2 => Show.Desktop & ~Show.CpuTemperature, _ => Show.Notebook });
                    s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, FanSound.Random(r) with { Blades = k == 3 ? 31 : r.Pick(7, 9, 11) }), r.U(-45, -35), r.U(0.2, 0.9));
                    Background(s, -63, -53);
                });
        }
        c.Add("cpu-fan-hunting", CaseGroup.SingleSource, Source, "The processor fan cannot settle and swings between two speeds although the load is constant.", [NoiseSource.CpuFan], Names.CpuFan, 240, 48000, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Film(s));
            pc.CpuFan = TestSounds.Hunting(s, 1450, 330, 23);
            Sensors(s, pc, Show.Full);
            s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, FanSound.Random(P(s)) with { ToneDb = -2 }), -40, 0.5);
            Background(s, -63, -53);
        });
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"case-fan-{v + 1}", CaseGroup.SingleSource, Source, "One of the case fans is loud and changes its speed on its own terms.", [NoiseSource.CaseFan], Names.CaseFan, 300, 48000, s =>
            {
                var r = P(s);
                var pc = new Pc(s, Build(s), TestActivity.Independent(s));
                pc.CaseFan = pc.BoardTemperature.Zip(TestSounds.Hunting(s, 0, 60, 47), (t, h) => 700 + 95 * (t - 33 - 1.5 * k) + h).Map(x => Math.Clamp(x, 550, 1900)).Lag(3);
                Sensors(s, pc, Show.Full);
                s.Add("case fan", PcSources.Fan(s, "case", pc.CaseFan, FanSound.Random(r) with { ToneDb = r.U(-3, 3), AirHz = r.LogU(250, 600) }), r.U(-42, -36), 0.6);
                Background(s, -63, -53);
            });
        }
        c.Add("psu-fan-late", CaseGroup.SingleSource, Source, "A fan starts after a while of high power although every reported fan keeps its speed.", [NoiseSource.PowerSupplyFan], Names.PsuFan, 330, 48000, s =>
        {
            var pc = new Pc(s, Build(s) with { CpuFan = (800, 830), GpuFan = (1000, 1030), CaseFan = (600, 620), GpuFanStops = false, GpuMaxW = 300, CpuMaxW = 120 }, TestActivity.Render(s, true));
            pc.PsuFan = pc.Control(s.Rng.Fork("psu-control"), pc.SystemPower.Lag(12), (170, 330), (850, 2100), true);
            Sensors(s, pc, Show.Full);
            s.Add("psu fan", PcSources.Fan(s, "psu", pc.PsuFan, new FanSound { Blades = 11, ToneDb = 0 }), -39, 0.6);
            QuietFans(s, pc);
            Background(s, -63, -53);
        });
        c.Add("fan-knock", CaseGroup.SingleSource, Source, "A cable touches the blades of the processor fan: knocks in step with the speed.", [NoiseSource.CpuFan],
            [NoiseSource.CpuFan, NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance], 230, 44100, s =>
            {
                var pc = new Pc(s, Build(s) with { CpuFan = (480, 1500), CpuKelvinPerWatt = 0.42, CpuMaxW = 140, CpuSinkSeconds = 24 }, TestActivity.Render(s, false));
                Sensors(s, pc, Show.Desktop);
                s.Add("knock", PcSources.FanRattle(s, "cpu", pc.CpuFan, 1, 900, 0.12), -42, 0.4);
                s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, new FanSound { ToneDb = -12 }), -52, 0.4);
                Background(s, -64, -56);
            });
        c.Add("panel-at-speed", CaseGroup.SingleSource, Source, "A side panel rattles only while the case fan passes a certain speed.", [NoiseSource.MechanicalContactOrResonance, NoiseSource.CaseFan],
            [NoiseSource.MechanicalContactOrResonance, NoiseSource.CaseFan, NoiseSource.UnspecifiedFan], 300, 48000, s =>
            {
                var pc = new Pc(s, Build(s), TestActivity.Film(s));
                pc.CaseFan = TestSounds.Hunting(s, 1050, 300, 41);
                Sensors(s, pc, Show.Full);
                s.Add("panel", PcSources.PanelRattle(s, "side", pc.CaseFan.Map(x => x / 60), pc.CaseFan.Map(x => Math.Exp(-0.5 * Math.Pow((x - 1080) / 60, 2))), 480), -41, 0.4);
                s.Add("case fan", PcSources.Fan(s, "case", pc.CaseFan, new FanSound { ToneDb = -8 }), -52, 0.5);
                Background(s, -64, -56);
            });
        c.Add("fan-unknown-steady", CaseGroup.SingleSource, Undetermined, "An even fan noise; no fan speed is reported and nothing varies with it.", [NoiseSource.CaseFan], Names.SomeFan, 160, 44100, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Office(s));
            Sensors(s, pc, Show.Basic);
            s.Add("fan", PcSources.Fan(s, "case", s.Wander(P(s), 4, 6).Map(x => 960 + x), new FanSound { Blades = 9, ToneDb = 1 }), -41, 0.5);
            Background(s);
        });
        c.Add("fan-stuck-sensor", CaseGroup.SingleSource, Source, "The processor fan speeds up with the load, but its reported speed freezes half way.", [NoiseSource.CpuFan], Names.CpuFan, 300, 48000, s =>
        {
            var pc = new Pc(s, Build(s) with { CpuFan = (700, 2300), CpuKelvinPerWatt = 0.42, CpuMaxW = 140, CpuSinkSeconds = 20 }, TestActivity.Independent(s, 0.1));
            pc.AddSensors(Show.Desktop, 0.01, [(95, 400)]);
            s.Add("cpu fan", PcSources.Fan(s, "cpu", pc.CpuFan, FanSound.Random(P(s)) with { ToneDb = -1 }), -38, 0.5);
            Background(s, -63, -53);
        });
    }

    private static void OtherParts(CaseList c)
    {
        for (var v = 0; v < 3; v++)
        {
            var k = v;
            c.Add($"disk-{v + 1}", CaseGroup.SingleSource, Source, "The hard disk is heard whenever it works.", [NoiseSource.HardDisk], Names.Disk, 150 + 60 * k, k == 1 ? 44100 : 48000, s =>
            {
                var r = P(s);
                var pc = new Pc(s, Build(s), k == 2 ? TestActivity.Export(s) : TestActivity.Scan(s));
                Sensors(s, pc, k == 0 ? Show.Basic : Show.Full);
                s.Add("seeks", PcSources.Seeks(s, "disk", pc.Activity.Disk, r.U(6, 40), k == 1 ? 7 : 0, r.LogU(600, 3400)), r.U(-50, -40), r.U(0.2, 0.8));
                s.Add("spindle", PcSources.Spindle(s, "disk", r.Pick(5400, 5900, 7200), r.U(-14, -4)), r.U(-62, -53), 0.5);
                QuietFans(s, pc);
                Background(s, -63, -53);
            });
        }
        c.Add("disk-own-ticks", CaseGroup.SingleSource, Undetermined, "A tick every few seconds, no matter whether the disk is used.", [NoiseSource.HardDisk],
            [NoiseSource.HardDisk, NoiseSource.MechanicalContactOrResonance], 200, 48000, s =>
            {
                var pc = new Pc(s, Build(s), TestActivity.Office(s));
                Sensors(s, pc, Show.Desktop);
                s.AddRaw("ticks", PcSources.Seeks(s, "disk", s.Constant(0), 1, 4.6, 1900), Dsp.Db(-24), 0.4);
                QuietFans(s, pc);
                Background(s, -64, -56);
            });
        c.Add("disk-spindle", CaseGroup.SingleSource, Undetermined, "The even singing of a hard disk that never stops turning.", [NoiseSource.HardDisk], Names.Disk, 180, 48000, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Film(s));
            Sensors(s, pc, Show.Basic);
            s.Add("spindle", PcSources.Spindle(s, "disk", 7200, 1), -44, 0.4);
            Background(s, -64, -54);
        });
        c.Add("pump-by-heat", CaseGroup.SingleSource, Source, "The pump of the water cooling speeds up with the warmth and reports its speed.", [NoiseSource.Pump], [NoiseSource.Pump], 320, 48000, s =>
        {
            var pc = new Pc(s, Build(s) with { CpuKelvinPerWatt = 0.4, CpuMaxW = 170, CpuSinkSeconds = 45 }, TestActivity.Render(s, false));
            pc.PumpRpm = pc.CpuTemperature.Lag(20).Map(t => Math.Clamp(1700 + 58 * (t - 40), 1700, 4300)).Lag(1.5);
            Sensors(s, pc, Show.Full | Show.Pump);
            s.Add("pump", PcSources.Pump(s, "pump", pc.PumpRpm, 5, 4), -42, 0.4);
            QuietFans(s, pc);
            Background(s, -64, -54);
        });
        c.Add("pump-no-sensor", CaseGroup.SingleSource, Undetermined, "A pump with air bubbles; its speed is neither reported nor does it change.", [NoiseSource.Pump], [NoiseSource.Pump], 210, 44100, s =>
        {
            var pc = new Pc(s, Build(s), TestActivity.Benchmark(s));
            Sensors(s, pc, Show.Desktop);
            s.Add("pump", PcSources.Pump(s, "pump", pc.PumpRpm.Map(x => x * 1.32), 7, 14, -6), -45, 0.4);
            QuietFans(s, pc);
            Background(s, -64, -54);
        });
        for (var v = 0; v < 2; v++)
        {
            var k = v;
            c.Add($"charger-{v + 1}", CaseGroup.SingleSource, Source, k == 0 ? "The charger chirps while it is connected; its pitch moves with the draw." : "A high whine of the charger, only while it is connected.",
                [NoiseSource.ChargerOrAdapter], Names.Charger, 220 + 40 * k, 48000, s =>
                {
                    var r = P(s);
                    var spans = new List<(double, double)>();
                    for (var t = r.U(0, 20); t < 280; t += r.U(9, 40)) { var end = t + r.U(11, 45); spans.Add((t, end)); t = end; }
                    var ac = World.During(s, [.. spans]);
                    var pc = new Pc(s, new PcSpec { CpuIdleW = 4, CpuMaxW = 38, GpuIdleW = 1, GpuMaxW = 10, CpuFan = (0, 0) }, TestActivity.Office(s));
                    Sensors(s, pc, Show.Notebook);
                    pc.AddBattery(ac, r.U(20, 85), r.U(20, 60));
                    var rate = k == 0 ? pc.SystemPower.Lag(0.3).Map(w => 1500 + 34 * w) : s.Fn(_ => 11200);
                    s.Add("charger", PcSources.BurstMode(s, "charger", ac.Lag(0.05, 0.6), rate, r.Pick(50, 60), 0.5), r.U(-50, -43), 0.8);
                    Background(s, -64, -54);
                });
        }
    }

    private static void Guided(CaseList c)
    {
        c.Add("guided-charger-whine", CaseGroup.SingleSource, Source, "Guided test: the noise is there in every phase with the charger and in none without.", [NoiseSource.ChargerOrAdapter], Names.Charger, SegmentSeconds(4, 15, 5), 44100, s =>
        {
            var ac = World.During(s, [.. Segments(s, "charger", "ac-off", "ac-on", 4, 15, 5)]);
            var pc = new Pc(s, new PcSpec { CpuIdleW = 4, CpuMaxW = 32, GpuIdleW = 1, GpuMaxW = 8 }, TestActivity.Nothing(s));
            Sensors(s, pc, Show.Notebook);
            pc.AddBattery(ac, 48, 52);
            s.Add("charger", PcSources.Coil(s, "charger", ac.Lag(0.1, 0.2), new CoilSound { Partials = [(8900, 0), (4450, -7)], Roughness = 25, HissDb = -7, FlutterDb = 3 }), -48, 0.8);
            Background(s, -62, -52);
        });
        c.Add("guided-charger-no-effect", CaseGroup.SingleSource, Undetermined, "Guided test: a steady hum is equally loud with and without the charger.", [NoiseSource.UnspecifiedFan], Names.SomeFan, SegmentSeconds(3, 20, 6), 48000, s =>
        {
            var ac = World.During(s, [.. Segments(s, "charger", "ac-off", "ac-on", 3, 20, 6)]);
            var pc = new Pc(s, new PcSpec { CpuIdleW = 4, CpuMaxW = 32, GpuIdleW = 1, GpuMaxW = 8 }, TestActivity.Office(s));
            Sensors(s, pc, Show.Notebook);
            pc.AddBattery(ac, 71, 40);
            s.Add("fan", PcSources.Fan(s, "notebook", s.Wander(P(s), 12, 7).Map(x => 2350 + x), new FanSound { Blades = 23, ToneDb = -3 }), -42, 0.5);
            Background(s, -62, -52);
        });
        c.Add("guided-charger-coincidence", CaseGroup.Environment, External, "Guided test: something hums in one of the phases with the charger, and again in a phase without it.", Names.None, [NoiseSource.EnvironmentOrExternal, NoiseSource.MainsHum], SegmentSeconds(3, 20, 6), 48000, s =>
        {
            var on = Segments(s, "charger", "ac-off", "ac-on", 3, 20, 6);
            var ac = World.During(s, [.. on]);
            var pc = new Pc(s, new PcSpec { CpuIdleW = 4, CpuMaxW = 32, GpuIdleW = 1, GpuMaxW = 8 }, TestActivity.Office(s));
            Sensors(s, pc, Show.Notebook);
            pc.AddBattery(ac, 71, 40);
            s.Add("house pump", TestSounds.HousePump(s, "cellar", 50, World.During(s, (on[0].From + 2, on[0].To - 3), (on[1].To + 1, on[2].From - 1))), -42, 1);
            Background(s, -62, -52);
        });
        c.Add("guided-gpu-fan", CaseGroup.SingleSource, Source, "Guided test: under load the fan of the graphics card gets loud, and it takes a while to calm down.", [NoiseSource.GpuFan], [.. Names.GpuFan], SegmentSeconds(3, 35, 12), 48000, s =>
        {
            var load = World.During(s, [.. Segments(s, "gpu", "idle", "load", 3, 35, 12)]);
            var pc = new Pc(s, Build(s) with { GpuFan = (900, 2700), GpuKelvinPerWatt = 0.2, GpuMaxW = 260, GpuSinkSeconds = 14, GpuFanStops = false, SpinDownSeconds = 5, Hysteresis = 2 },
                new Activity(load.Map(x => 0.05 + 0.1 * x), load.Map(x => 0.03 + 0.94 * x).Lag(0.5), load.Map(x => 85 * x), s.Constant(0)));
            Sensors(s, pc, Show.Desktop);
            s.Add("gpu fan", PcSources.Fan(s, "gpu", pc.GpuFan, FanSound.Random(P(s)) with { ToneDb = -2 }), -37, 0.5);
            Background(s, -62, -53);
        });
        c.Add("guided-gpu-nothing", CaseGroup.Normal, ExpectedAnswer.Nothing, "Guided test: the graphics card works, and nothing can be heard of it.", Names.None, [.. Names.GpuFan, NoiseSource.CpuFan], SegmentSeconds(2, 25, 8), 48000, s =>
        {
            var load = World.During(s, [.. Segments(s, "gpu", "idle", "load", 2, 25, 8)]);
            var pc = new Pc(s, Build(s), new Activity(load.Map(x => 0.05 + 0.1 * x), load.Map(x => 0.03 + 0.9 * x).Lag(0.5), load.Map(x => 85 * x), s.Constant(0)));
            Sensors(s, pc, Show.Desktop);
            QuietFans(s, pc, -70, -64);
            Background(s, -58, -50);
        });
        c.Add("guided-frames", CaseGroup.SingleSource, Source, "Guided test: with a frame limit the whine drops in level and pitch.", [GpuCoil], Names.Gpu, SegmentSeconds(3, 18, 5), 48000, s =>
        {
            var capped = World.During(s, [.. Segments(s, "electrical", "uncapped", "capped", 3, 18, 5)]);
            var pc = new Pc(s, Build(s), new Activity(s.Constant(0.25), capped.Map(x => x > 0.5 ? 0.42 : 0.98).Lag(0.3), capped.Map(x => x > 0.5 ? 72 : 265), s.Constant(0)));
            Sensors(s, pc, Show.Basic | Show.Fps);
            s.Add("coil", PcSources.Coil(s, "gpu", Drive(pc.GpuPower, 25, pc.Spec.GpuMaxW), new CoilSound { Partials = [(2750, 0), (6400, -2)], PitchShift = 0.11, FrameDepth = 0.7 }, pc.Activity.Fps), -44, 0.5);
            QuietFans(s, pc);
            Background(s, -62, -52);
        });
        c.Add("guided-frames-steady", CaseGroup.SingleSource, Undetermined, "Guided test: a whistle that does not care about the frame limit.", Names.None, [NoiseSource.Unknown], SegmentSeconds(3, 18, 5), 48000, s =>
        {
            var capped = World.During(s, [.. Segments(s, "electrical", "uncapped", "capped", 3, 18, 5)]);
            var pc = new Pc(s, Build(s), new Activity(s.Constant(0.25), capped.Map(x => x > 0.5 ? 0.42 : 0.98).Lag(0.3), capped.Map(x => x > 0.5 ? 72 : 265), s.Constant(0)));
            Sensors(s, pc, Show.Basic | Show.Fps);
            s.Add("whistle", PcSources.Coil(s, "whistle", s.Constant(1), new CoilSound { Partials = [(9350, 0)], Roughness = 4, PitchWander = 0.0015, HissDb = -30 }), -48, 0.6);
            QuietFans(s, pc);
            Background(s, -62, -52);
        });
    }

    private static void Normal(CaseList c)
    {
        for (var v = 0; v < 7; v++)
        {
            var k = v;
            c.Add($"calm-{v + 1}", CaseGroup.Normal, ExpectedAnswer.Nothing, "An ordinary PC with little to do in an ordinary room.", Names.None, [.. Names.SomeFan, NoiseSource.EnvironmentOrExternal], 75 + 40 * k, k % 3 == 2 ? 44100 : 48000, s =>
            {
                var pc = new Pc(s, Build(s), k switch { 0 or 4 => TestActivity.Nothing(s), 1 or 5 => TestActivity.Film(s), _ => TestActivity.Office(s) });
                Sensors(s, pc, k switch { 0 => Show.Basic, 1 => Show.Notebook, 2 => Show.Full, 3 => Show.Desktop, 4 => Show.Full | Show.Pump, 5 => Show.Basic, _ => Show.Notebook });
                QuietFans(s, pc, -76, -67);
                Background(s, -66, -50);
            });
        }
        for (var v = 0; v < 8; v++)
        {
            var k = v;
            c.Add($"working-{v + 1}", CaseGroup.Normal, ExpectedAnswer.Nothing, "An ordinary PC doing real work; its fans stay in the background.", [NoiseSource.CpuFan], [.. Names.CpuFan, NoiseSource.GpuFan, NoiseSource.CaseFan, NoiseSource.EnvironmentOrExternal],
                140 + 25 * k, k % 4 == 1 ? 44100 : 48000, s =>
                {
                    var pc = new Pc(s, Build(s), k switch
                    {
                        0 => TestActivity.Export(s), 1 => TestActivity.Surges(s), 2 => TestActivity.Render(s, true), 3 => TestActivity.Scan(s),
                        4 => TestActivity.Independent(s), 5 => TestActivity.Stairs(s, false), 6 => TestActivity.Streaming(s), _ => TestActivity.RoundsWithMenu(s, 300, 0.6),
                    });
                    Sensors(s, pc, (k % 4) switch { 0 => Show.Basic, 1 => Show.Desktop, 2 => Show.Full, _ => Show.Notebook });
                    QuietFans(s, pc, -68, -63);
                    Background(s, -57, -48);
                });
        }
    }
}
