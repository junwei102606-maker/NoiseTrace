using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Core.Analysis.NoiseSource;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>One fan or pump that can be named, because its speed is known and changes apart from the others.</summary>
internal static class RotorCases
{
    public static IEnumerable<Draft> All()
    {
        var list = new CaseList(201);

        // ---- fans of the graphics card ---------------------------------------------------------------------------------------
        list.Add(SingleSource, Source, C.Airflow | C.LowTone, "The fans of the card speed up in every match and slow down afterwards.", s =>
        {
            s.Pc = Pcs.Tower with { GpuFan = new(1050, 2450, 48, 66) { UpRate = 9, DownRate = 5 } };
            s.Work.Idle(20).Game(48, 90).Idle(38).Encode(20).Game(45, 95).Idle(40);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.GpuFan(39, Parts.Tonal(s, 11, -4) with { Rotors = 2 }).CpuFan(22, Parts.Soft(s)).CaseFan(20, Parts.Soft(s));
        }, [GpuFan], [GpuFan, UnspecifiedFan, Airflow]);

        list.Add(SingleSource, Source, C.Airflow | C.LowTone, "Fans of the card that stop at low temperature; they start with a jerk and stop again, over and over.", s =>
        {
            s.Pc = Pcs.AmdTower with { HeatSink = 14, GpuFan = new(1300, 2300, 52, 78) { Stops = true, Kick = 0.85, UpRate = 14, DownRate = 10, Smooth = 1.5 } };
            s.Work.Idle(18).Repeat(5, w => w.Compute(17).Idle(21));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Distance = 0.5;
            s.GpuFan(29, Parts.Tonal(s, 9, -2)).CpuFan(21, Parts.Soft(s)).CaseFan(19, Parts.Soft(s));
        }, [GpuFan], [GpuFan, UnspecifiedFan, Airflow]);

        list.Add(SingleSource, Source, C.Airflow, "A worn bearing in the card's fan grinds as soon as it turns faster; only the fan percentage can be read.", s =>
        {
            s.Pc = Pcs.OldTower with { GpuFan = new(1100, 2600, 46, 70) { UpRate = 10, DownRate = 6 } };
            s.Mic = Microphone.Phone;
            s.Work.Idle(22).Game(40, 70).Browse(35).Compile(24).Game(42, 66).Idle(34).Game(35, 72);
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.GpuFan(40, Parts.Tonal(s, 9, -9) with { BearingDb = 4 }).CpuFan(24, Parts.Soft(s)).CaseFan(21, Parts.Soft(s));
        }, [GpuFan], [GpuFan, UnspecifiedFan, Airflow, MechanicalContactOrResonance], also: C.LowTone | C.HighTone | C.Varying | C.RegularClicks);

        list.Add(SeveralChanges, Source, C.Airflow | C.LowTone, "Without any load the user tries fixed speeds for the card's fans in a tool.", s =>
        {
            s.Pc = Pcs.Tower with { GpuFan = new(1000, 2700, 48, 80) { UpRate = 40, DownRate = 40 } };
            s.Work.Office(165);
            double[] rpm = [1050, 1900, 1350, 2650, 1050, 2250, 1500, 2700, 1200];
            s.Change(Ch.GpuFan, (t, _) => rpm[Math.Min(rpm.Length - 1, (int)(t / 19))]);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(2);
            s.GpuFan(33, Parts.Tonal(s, 13, -5) with { Rotors = 3, Detune = 0.004 }).CpuFan(22, Parts.Soft(s)).CaseFan(20, Parts.Soft(s));
        }, [GpuFan], [GpuFan, UnspecifiedFan, Airflow]);

        list.Add(SingleSource, Source, C.RegularClicks, "Something touches one blade of the card's fan: ticking whose rhythm follows the speed.", s =>
        {
            s.Pc = Pcs.Tower with { GpuFan = new(600, 1500, 46, 64) { UpRate = 8, DownRate = 5 } };
            s.Mic = Microphone.Desk;
            s.Distance = 0.5;
            s.Work.Idle(24).Game(38, 110).Idle(34).Game(36, 104).Encode(18).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.GpuFan(37, Parts.Soft(s) with { TicksDb = 7, ToneDb = -16 }).CpuFan(21, Parts.Soft(s)).CaseFan(19, Parts.Soft(s));
        }, [GpuFan], [GpuFan, UnspecifiedFan, MechanicalContactOrResonance], also: C.Airflow | C.LowTone | C.IrregularClicks);

        list.Add(SingleSource, Source, C.LowTone, "Two rotors of the card turn almost equally fast, so their tone swells and fades while the speed moves with the load.", s =>
        {
            s.Pc = Pcs.Small with { GpuFan = new(1250, 2150, 48, 72) { UpRate = 7, DownRate = 4 } };
            s.Room = Room.Bedroom;
            s.Work.Compute(35).Idle(30).Encode(20).Compute(38).Browse(28).Compute(30).Idle(25);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.GpuFan(36, Parts.Tonal(s, 9, 5) with { Rotors = 2, Detune = 0.0035, Wander = 0.001 }).CpuFan(23, Parts.Soft(s)).CaseFan(21, Parts.Soft(s));
        }, [GpuFan], [GpuFan, UnspecifiedFan], also: C.Airflow | C.Varying);

        // ---- processor fan ---------------------------------------------------------------------------------------------------
        list.Add(SingleSource, Source, C.Airflow | C.LowTone, "Stock cooler that howls with every compiler run, the card stays idle or works silently.", s =>
        {
            s.Pc = Pcs.Tower with { Cpu = "Intel Core i5-10400F", HeatSink = 14, CpuFan = new(1100, 2750, 44, 72) { UpRate = 16, DownRate = 8 }, CaseFan = FanCurve.Fixed(700) };
            s.Work.Idle(18).Compile(26).Idle(20).Compute(24).Compile(28).Browse(24).Compile(22).Idle(18);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuFan(42, Parts.Tonal(s, 7, -2)).GpuFan(22, Parts.Soft(s)).CaseFan(19, Parts.Soft(s));
        }, [CpuFan], [CpuFan, UnspecifiedFan, Airflow]);

        list.Add(SingleSource, Source, C.Airflow | C.HighTone, "Laptop whose fan speed can be read; the blower starts and stops with short tasks.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 100 };
            s.Mic = Microphone.Laptop;
            s.Distance = 0.3;
            s.Work.Idle(20).Encode(32).Office(38).Encode(30).Idle(40).Compile(35).Idle(30);
            s.Sensors = SensorPlan.Laptop(s.Pc).With(s.Pc, Ch.CpuFan);
            s.CpuFan(41, Parts.Blower(s, -6));
        }, [CpuFan], [CpuFan, UnspecifiedFan, Airflow], also: C.LowTone);

        list.Add(SingleSource, Source, C.LowTone, "The cooler is quiet at low and at high speed, but on its way it always passes a loud resonance.", s =>
        {
            s.Pc = Pcs.AmdTower with { HeatSink = 16, CpuFan = new(800, 1950, 48, 76) { UpRate = 6, DownRate = 4 }, CaseFollows = Follows.Gpu };
            s.Work.Idle(18).Encode(34).Idle(32).Encode(30).Compute(28).Encode(28).Idle(34);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuFan(34, Parts.Tonal(s, 9, 0) with { Resonances = [(203, 16, 17), (410, 14, 8)], Power = 4.2 }).GpuFan(21, Parts.Soft(s)).CaseFan(20, Parts.Soft(s));
        }, [CpuFan], [CpuFan, UnspecifiedFan, MechanicalContactOrResonance], also: C.Airflow | C.Varying);

        list.Add(SingleSource, Source, C.Airflow | C.LowTone, "Badly set fan curve: the processor fan speeds up and slows down every few seconds during light work.", s =>
        {
            s.Pc = Pcs.Small with { CpuFan = new(1100, 2900, 50, 66) { UpRate = 45, DownRate = 35, Hysteresis = 0.5, Smooth = 0.4 }, HeatSink = 8, CaseFan = FanCurve.Fixed(900) };
            s.Work.Repeat(9, w => w.Idle(7).Do(new() { Seconds = 5, Cpu = 0.55, Gpu = 0.02 })).Compute(24).Repeat(4, w => w.Browse(8).Do(new() { Seconds = 5, Cpu = 0.5 }));
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(0.5);
            s.CpuFan(39, Parts.Tonal(s, 11, -3)).GpuFan(22, Parts.Soft(s)).CaseFan(21, Parts.Soft(s));
        }, [CpuFan], [CpuFan, UnspecifiedFan, Airflow], also: C.Varying);

        list.Add(SingleSource, Source, C.RegularClicks, "A cable is caught by the processor fan of an office PC and clatters at every turn, faster with load.", s =>
        {
            s.Pc = Pcs.Office with { CpuFan = new(750, 1900, 40, 62) { UpRate = 12, DownRate = 7 }, HeatSink = 15 };
            s.Room = Room.Office;
            s.Mic = Microphone.Webcam;
            s.Distance = 0.8;
            s.Work.Office(28).Encode(26).Office(32).Encode(24).Idle(30).Encode(28).Office(24);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuFan(43, Parts.Soft(s) with { TicksDb = 9, Blades = 7 }).CaseFan(23, Parts.Soft(s));
        }, [CpuFan], [CpuFan, UnspecifiedFan, MechanicalContactOrResonance], also: C.Airflow | C.LowTone | C.IrregularClicks);

        list.Add(SingleSource, Source, C.Airflow | C.LowTone, "Guided fan test: only the processor cooler gets loud and calms down in the cool-down phase.", s =>
        {
            s.Pc = Pcs.OldTower with { HeatSink = 24, CpuFan = new(1000, 2500, 46, 80) { UpRate = 5, DownRate = 3 } };
            s.Work.Guided("fan", 1, ("idle", 45, w => w.Idle(30)), ("load", 120, w => w.Encode(55).Do(new() { Seconds = 16, Cpu = 0.3 }).Encode(30)), ("cooldown", 105, w => w.Idle(70)));
            s.Sensors = SensorPlan.Desktop(s.Pc).Late(1.5);
            s.CpuFan(43, Parts.Tonal(s, 9, -3)).GpuFan(22, Parts.Soft(s)).CaseFan(21, Parts.Soft(s));
        }, [CpuFan], [CpuFan, UnspecifiedFan, Airflow]);

        // ---- fans of the case and the supply ---------------------------------------------------------------------------------
        list.Add(SingleSource, Source, C.LowTone | C.Airflow, "Case fans that follow the board temperature chip and drone; processor and graphics fans hold their speed.", s =>
        {
            s.Pc = Pcs.BigTower with { CpuFan = FanCurve.Fixed(900), GpuFan = FanCurve.Fixed(1100), CaseFollows = Follows.Hotter, CaseFan = new(620, 1650, 46, 68) { UpRate = 9, DownRate = 6 }, HeatSink = 18 };
            s.Work.Idle(22).Compute(34).Idle(36).Encode(30).Idle(34).Compute(30).Idle(26);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CaseFan(32, Parts.Tonal(s, 7, 1) with { Rotors = 3, Detune = 0.01 }).CpuFan(21, Parts.Soft(s)).GpuFan(21, Parts.Soft(s));
        }, [CaseFan], [CaseFan, UnspecifiedFan, Airflow], also: C.Varying);

        list.Add(SeveralChanges, Source, C.Airflow | C.LowTone, "Someone turns the knob of the front fans up and down; everything else runs evenly.", s =>
        {
            s.Pc = Pcs.WaterCooled with { CaseFan2 = FanCurve.Fixed(800), CaseFan = new(500, 1700, 0, 100) { UpRate = 60, DownRate = 60 } };
            s.Room = Room.Living;
            s.Distance = 1.5;
            s.Work.Office(80).Video(70);
            s.Change(Ch.CaseFan, (t, _) => 1100 + 560 * Math.Sin(t / 7.3) * Math.Cos(t / 17));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CaseFan(33, Parts.Tonal(s, 9, -4) with { Rotors = 2 }).CaseFan2(20, Parts.Soft(s)).CpuFan(21, Parts.Soft(s));
        }, [CaseFan], [CaseFan, UnspecifiedFan, Airflow], also: C.Varying);

        list.Add(SingleSource, Source, C.Airflow | C.LowTone, "A digital supply shows the speed of its own fan; it starts late under full load and is the loudest part then.", s =>
        {
            s.Pc = Pcs.BigTower with
            {
                GpuFan = new(900, 1250, 55, 80), CpuFan = new(560, 900, 55, 95), CaseFan = new(500, 700, 50, 90), PsuFan = new(1000, 2300, 330, 620) { Stops = true },
            };
            s.Work.Idle(18).Compute(40).Idle(30).Compute(36).Encode(24).Idle(16).Compute(42).Idle(26);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.SystemPower, Ch.PsuFan);
            s.PsuFan(38, Parts.Tonal(s, 7, 0)).GpuFan(22, Parts.Soft(s)).CpuFan(21, Parts.Soft(s)).CaseFan(18, Parts.Soft(s));
        }, [PowerSupplyFan], [PowerSupplyFan, UnspecifiedFan, Airflow]);

        // ---- pumps -------------------------------------------------------------------------------------------------------------
        list.Add(SingleSource, Source, C.LowTone, "The pump of the water cooling follows the processor temperature and hums higher with every job.", s =>
        {
            s.Pc = Pcs.WaterCooled with { CpuFan = FanCurve.Fixed(850), CaseFan = FanCurve.Fixed(620), HeatSink = 14 };
            s.Work.Idle(20).Encode(26).Idle(24).Compute(22).Encode(30).Browse(24).Encode(22).Idle(20);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Pump(30, new RotorSound { Blades = 6, ToneDb = 12, Rolloff = 5, UnbalanceDb = -4, MotorOrder = 24, MotorDb = 2, Power = 3.4, Wander = 0.0012 });
            s.CpuFan(22, Parts.Soft(s)).CaseFan(20, Parts.Soft(s)).GpuFan(22, Parts.Soft(s));
        }, [Pump], [Pump], also: C.HighTone | C.Airflow);

        list.Add(SeveralChanges, Source, C.LowTone | C.HighTone, "Speed steps of the pump are tried out in the settings while the PC does nothing.", s =>
        {
            s.Pc = Pcs.WaterCooled with { Pump = new(1500, 3100, 0, 100) { UpRate = 80, DownRate = 80 } };
            s.Mic = Microphone.Phone;
            s.Distance = 0.35;
            s.Work.Idle(150);
            double[] rpm = [1600, 2900, 2200, 1600, 3050, 1900, 2600, 1600];
            s.Change(Ch.Pump, (t, _) => rpm[Math.Min(rpm.Length - 1, (int)(t / 20))]);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Pump(31, new RotorSound { Blades = 8, ToneDb = 9, Rolloff = 4, UnbalanceDb = -6, MotorOrder = 36, MotorDb = 7, Power = 4, Wander = 0.001 });
            s.CpuFan(21, Parts.Soft(s)).CaseFan(19, Parts.Soft(s));
        }, [Pump], [Pump], also: C.Airflow);

        list.Add(SingleSource, Source, C.LowTone | C.IrregularClicks, "Pump with air in the loop: hum and gurgling, both stronger when the pump turns faster.", s =>
        {
            s.Pc = Pcs.WaterCooled with { CpuFan = FanCurve.Fixed(800), CaseFollows = Follows.Gpu, HeatSink = 13, Pump = new(1500, 2900, 44, 72) { UpRate = 14, DownRate = 9 } };
            s.Room = Room.Bedroom;
            s.Work.Idle(22).Encode(25).Idle(28).Encode(28).Compute(22).Encode(24).Idle(26);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(2);
            s.Pump(35, new RotorSound { Blades = 6, ToneDb = 11, Rolloff = 5, UnbalanceDb = -2, Power = 4.5, Wander = 0.002 });
            s.Bubbles(35, 5).CpuFan(21, Parts.Soft(s)).CaseFan(19, Parts.Soft(s)).GpuFan(21, Parts.Soft(s));
        }, [Pump], [Pump], also: C.Airflow | C.Varying);

        return list.Drafts;
    }
}
