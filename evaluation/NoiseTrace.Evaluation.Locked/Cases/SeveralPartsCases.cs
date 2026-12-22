using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Core.Analysis.NoiseSource;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>Two or more audible parts, at least one of which can be named.</summary>
internal static class SeveralPartsCases
{
    public static IEnumerable<Draft> All()
    {
        var list = new CaseList(401);

        list.Add(MixedSources, Source, C.HighTone | C.Airflow, "The card buzzes at once when a match starts and its fans get loud half a minute later.", s =>
        {
            s.Pc = Pcs.Tower with { GpuFan = new(1050, 2300, 50, 67) };
            s.Work.Idle(18).Game(46, 144).Browse(34).Encode(22).Game(44, 151).Idle(36);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.GpuWhine(31, Parts.Coil(s, 2700, 8800)).GpuFan(37, Parts.Tonal(s, 11, -8) with { Rotors = 2 }).CpuFan(22, Parts.Soft(s)).CaseFan(20, Parts.Soft(s));
        }, [GpuFan, GpuElectronics], [GpuElectronics, GpuFan, UnspecifiedFan, Airflow], also: C.LowTone | C.Varying);

        list.Add(MixedSources, Source, C.Airflow | C.LowTone, "First the processor works, then the card, several times: both coolers get loud, each at its own time.", s =>
        {
            s.Pc = Pcs.OldTower with { CpuFan = new(980, 2400, 46, 78) { UpRate = 10, DownRate = 6 }, GpuFan = new(1150, 2700, 46, 68) { UpRate = 9, DownRate = 5 }, HeatSink = 15 };
            s.Work.Idle(18).Encode(34).Idle(28).Compute(40).Idle(30).Encode(32).Compute(38).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuFan(40, Parts.Tonal(s, 7, -3)).GpuFan(38, Parts.Tonal(s, 11, -3)).CaseFan(21, Parts.Soft(s));
        }, [CpuFan, GpuFan], [CpuFan, GpuFan, UnspecifiedFan, Airflow]);

        list.Add(MixedSources, Source, C.Airflow | C.IrregularClicks, "An old PC while it copies, searches and calculates: the disk scratches with its activity, the cooler roars with the processor.", s =>
        {
            s.Pc = Pcs.OldTower with { CpuFan = new(1000, 2500, 46, 76) { UpRate = 12, DownRate = 7 }, HeatSink = 14 };
            s.Mic = Microphone.Phone;
            s.Work.Idle(16).Scan(24, 0.95).Encode(32).Idle(26).Scan(26, 0.95).Idle(16).Encode(30).Idle(24).Scan(18, 0.95);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Disk(44, new DiskSound { Rpm = 7200, SpindleDb = -20 }).CpuFan(39, Parts.Tonal(s, 9, -5)).GpuFan(22, Parts.Soft(s)).CaseFan(21, Parts.Soft(s));
        }, [HardDisk, CpuFan], [HardDisk, CpuFan, UnspecifiedFan, Airflow], also: C.LowTone | C.Varying | C.RegularClicks);

        list.Add(MixedSources, Source, C.HighTone | C.IrregularClicks, "Loading screens let the disk clatter, the levels afterwards make the card whistle.", s =>
        {
            s.Pc = Pcs.OldTower with { GpuFan = new(1100, 1400, 60, 85), CpuFan = new(980, 1300, 55, 88) };
            s.Work.Idle(14).Loading(17).Game(28, 88).Loading(15).Game(30, 95).Encode(18).Loading(16).Game(26, 91).Browse(14).Loading(13).Game(22, 97);
            s.Sensors = SensorPlan.Plain(s.Pc).With(s.Pc, Ch.Fps);
            s.GpuWhine(37, Parts.Coil(s, 3300, 7400)).Disk(41, new DiskSound { Rpm = 7200, SpindleDb = -24 }).QuietFans(21.5);
        }, [GpuElectronics, HardDisk], [GpuElectronics, HardDisk], also: C.Airflow | C.LowTone | C.Varying | C.RegularClicks);

        list.Add(MixedSources, Source, C.HighTone | C.Airflow, "Laptop with a whistling adapter and a blower that reports its speed; plug and load change independently.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 55, HeatSink = 11 };
            s.Mic = Microphone.Laptop;
            s.Distance = 0.3;
            s.Work.Idle(18).Plug(false).Idle(16).Encode(26).Plug(true).Encode(14).Idle(30).Plug(false).Idle(20).Plug(true).Idle(16).Encode(26).Plug(false).Idle(26).Plug(true).Idle(16);
            s.Sensors = SensorPlan.Laptop(s.Pc).With(s.Pc, Ch.CpuFan);
            s.CpuFan(38, Parts.Blower(s, -10)).Charger(28, Parts.Whistle(s, 9300, 0.03) with { Exponent = 0.4 }, 0.5);
        }, [CpuFan, ChargerOrAdapter], [CpuFan, ChargerOrAdapter, UnspecifiedFan, Airflow], also: C.LowTone);

        list.Add(MixedSources, Source, C.HighTone | C.Airflow, "Idle whistle of the processor supply, and card fans that get loud while the processor stays lazy.", s =>
        {
            s.Pc = Pcs.AmdTower with { GpuFan = new(900, 2200, 46, 64) { UpRate = 9, DownRate = 5 }, HeatSink = 16, CpuFan = new(780, 1100, 60, 90) };
            s.Work.Idle(20).Compute(36).Idle(30).Encode(20).Idle(18).Compute(34).Encode(18).Idle(26).Compile(16).Idle(16);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuWhine(26, Parts.Whistle(s, 8800, 0.02), whenIdle: true).GpuFan(38, Parts.Tonal(s, 9, -6)).CpuFan(22, Parts.Soft(s)).CaseFan(20, Parts.Soft(s));
        }, [GpuFan, CpuPowerDelivery], [GpuFan, CpuPowerDelivery, UnspecifiedFan, Airflow], also: C.LowTone);

        list.Add(MixedSources, Source, C.LowTone | C.Airflow, "Water cooling: the pump hums with the processor, the case fans follow the card.", s =>
        {
            s.Pc = Pcs.WaterCooled with
            {
                CpuFan = FanCurve.Fixed(800), GpuFan = FanCurve.Fixed(1000), CaseFollows = Follows.Gpu, CaseFan = new(600, 1600, 44, 62) { UpRate = 10, DownRate = 6 }, HeatSink = 14,
                Pump = new(1700, 2850, 45, 72) { UpRate = 14, DownRate = 8 },
            };
            s.Work.Idle(18).Encode(26).Idle(22).Compute(34).Idle(28).Encode(26).Compute(32).Idle(26);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Pump(35, new RotorSound { Blades = 6, ToneDb = 12, Rolloff = 6, UnbalanceDb = -4, MotorOrder = 24, MotorDb = 0, Power = 4, Wander = 0.0012 });
            s.CaseFan(37, Parts.Tonal(s, 7, -5) with { Rotors = 3, Detune = 0.012 }).CpuFan(22, Parts.Soft(s)).GpuFan(22, Parts.Soft(s));
        }, [CaseFan, Pump], [CaseFan, Pump, UnspecifiedFan, Airflow], also: C.HighTone | C.Varying);

        list.Add(MixedSources, Source, C.Airflow | C.IrregularClicks, "Processor cooler, card fans and hard disk, all of them loud at times and each with its own reading.", s =>
        {
            s.Pc = Pcs.OldTower with { CpuFan = new(980, 2350, 46, 76) { UpRate = 12, DownRate = 7 }, GpuFan = new(1150, 2600, 46, 66) { UpRate = 10, DownRate = 6 }, HeatSink = 14 };
            s.Room = Room.Living;
            s.Mic = Microphone.Webcam;
            s.Work.Idle(16).Encode(30).Idle(26).Scan(24, 0.95).Compute(36).Idle(28).Scan(22, 0.95).Encode(28).Compute(32).Idle(26).Scan(16, 0.95);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuFan(40, Parts.Tonal(s, 7, -4)).GpuFan(39, Parts.Tonal(s, 9, -4)).Disk(45, new DiskSound { Rpm = 7200, SpindleDb = -20 }).CaseFan(21, Parts.Soft(s));
        }, [HardDisk, CpuFan, GpuFan], [CpuFan, GpuFan, HardDisk, UnspecifiedFan, Airflow], also: C.LowTone | C.Varying | C.RegularClicks);

        list.Add(MixedSources, Source, C.HighTone | C.Airflow | C.Varying, "Somebody talks now and then while the card buzzes in games and the processor cooler howls in exports.", s =>
        {
            s.Pc = Pcs.Tower with { CpuFan = new(900, 2500, 44, 70) { UpRate = 14, DownRate = 8 }, HeatSink = 14, CaseFan = FanCurve.Fixed(680), GpuFan = new(1050, 1350, 58, 85) };
            s.Mic = Microphone.Headset;
            s.Work.Idle(16).Game(30, 160, cpu: 0.25).Encode(30).Idle(26).Game(28, 172, cpu: 0.25).Browse(18).Encode(28).Idle(24).Game(26, 158, cpu: 0.25);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.GpuWhine(35, Parts.Coil(s, 2900, 7000)).CpuFan(41, Parts.Tonal(s, 7, -4)).GpuFan(23, Parts.Soft(s)).CaseFan(20, Parts.Soft(s));
            s.Outside("voices", 46, new Place(1.6), c => RoomSounds.Voices(c, 0.2, RoomSounds.Always)).Tag("noise:voices");
        }, [CpuFan, GpuElectronics], [GpuElectronics, CpuFan, UnspecifiedFan, Airflow], also: C.LowTone);

        list.Add(MixedSources, Source, C.HighTone, "Both voltage regulators sing, the lower one with the processor, the higher one with the card; loads mostly separate.", s =>
        {
            s.Pc = Pcs.BigTower;
            s.Work.Idle(14).Encode(20).Idle(12).Compute(22).Encode(18).Compute(24).Browse(13).Do(new() { Seconds = 16, Cpu = 1, Gpu = 1 }).Idle(14).Encode(17).Compute(18).Idle(12);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.GpuWhine(28, Parts.Whistle(s, 10100, 0.05)).CpuWhine(26, Parts.Whistle(s, 4300, 0.05)).QuietFans(20);
        }, [GpuElectronics, CpuPowerDelivery], [GpuElectronics, CpuPowerDelivery], also: C.Airflow | C.LowTone);

        list.Add(MixedSources, Source, C.LowTone | C.Airflow, "The pump runs at one speed and hums all the time; the radiator fans come and go with the processor.", s =>
        {
            s.Pc = Pcs.WaterCooled with { Pump = FanCurve.Fixed(2700), CpuFan = new(600, 1750, 46, 74) { UpRate = 11, DownRate = 7 }, HeatSink = 14, CaseFan = FanCurve.Fixed(560) };
            s.Room = Room.Bedroom;
            s.Work.Idle(22).Encode(30).Idle(28).Compute(20).Encode(32).Idle(26).Compile(28).Idle(24);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuFan(38, Parts.Tonal(s, 9, -5) with { Rotors = 3, Detune = 0.008 });
            s.Pump(31, new RotorSound { Blades = 6, ToneDb = 12, Rolloff = 7, UnbalanceDb = -6, Power = 4, Wander = 0.0008 }).CaseFan(20, Parts.Soft(s)).GpuFan(21, Parts.Soft(s));
        }, [CpuFan, Pump], [CpuFan, Pump, UnspecifiedFan, Airflow]);

        list.Add(MixedSources, Source, C.HighTone | C.Airflow, "Card with coil whine while the case fans are the loud ones; the processor fan reading is stuck.", s =>
        {
            s.Pc = Pcs.Small with { CaseFollows = Follows.Hotter, CaseFan = new(850, 2100, 50, 74) { UpRate = 10, DownRate = 6 }, HeatSink = 14, CpuFan = new(1050, 1400, 60, 95), GpuFan = new(1100, 1500, 58, 82) };
            s.Mic = Microphone.Webcam;
            s.Work.Idle(20).Game(34, 150).Idle(30).Encode(30).Idle(26).Game(36, 158).Browse(26).Encode(24).Game(28, 149).Idle(18);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps).Freeze(Ch.CpuFan, 12, 400);
            s.GpuWhine(31, Parts.Coil(s, 3400, 8600)).CaseFan(40, Parts.Tonal(s, 7, -4) with { Rotors = 2 }).CpuFan(22, Parts.Soft(s)).GpuFan(22, Parts.Soft(s));
        }, [CaseFan, GpuElectronics], [CaseFan, GpuElectronics, UnspecifiedFan, Airflow], also: C.LowTone | C.Varying);

        list.Add(MixedSources, Source, C.Hum | C.IrregularClicks, "Humming desk loudspeakers all the time, and a disk that scratches while indexing.", s =>
        {
            s.Pc = Pcs.OldTower;
            s.Mic = Microphone.Desk;
            s.Work.Idle(20).Scan(26, 0.95).Office(20).Scan(24, 0.95).Encode(16).Scan(22, 0.95).Idle(18);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Disk(43, new DiskSound { Rpm = 7200, SpindleDb = -26 }).QuietFans(21.5);
            s.Hum(MainsHum, 28, [0.3, 1, 0.1, 0.5, 0.05, 0.4, 0, 0.2, 0, 0.15], 0.08, 0.6);
        }, [HardDisk, MainsHum], [HardDisk, MainsHum], also: C.LowTone | C.Airflow | C.Varying | C.RegularClicks);

        list.Add(MixedSources, Source, C.LowTone | C.RegularClicks, "The rear fan drives a loose slot cover that buzzes only in a narrow range of its speed.", s =>
        {
            s.Pc = Pcs.BigTower with { CaseFollows = Follows.Cpu, CaseFan = new(600, 1500, 46, 74) { UpRate = 6, DownRate = 4 }, CpuFan = FanCurve.Fixed(700), HeatSink = 15 };
            s.Work.Idle(18).Encode(36).Idle(34).Compute(20).Encode(34).Idle(34).Compile(30).Idle(20);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CaseFan(35, Parts.Tonal(s, 7, -1)).Panel(40, Ch.CaseFan, 7, 122, 0.09).CpuFan(21, Parts.Soft(s)).GpuFan(21, Parts.Soft(s));
        }, [MechanicalContactOrResonance, CaseFan], [CaseFan, UnspecifiedFan, MechanicalContactOrResonance, Airflow], also: C.Airflow | C.Varying | C.IrregularClicks);

        list.Add(MixedSources, Source, C.HighTone | C.Airflow | C.IrregularClicks, "Old gaming PC in full use: buzzing card, its fans and the disk in loading screens.", s =>
        {
            s.Pc = Pcs.OldTower with { GpuFan = new(1150, 2600, 48, 68) { UpRate = 9, DownRate = 5 }, CpuFan = new(980, 1300, 55, 90), HeatSink = 17 };
            s.Distance = 1.0;
            s.Work.Idle(18).Loading(18).Game(42, 92).Idle(32).Loading(16).Game(40, 99).Encode(24).Idle(20).Loading(16).Game(34, 95).Idle(20);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.GpuWhine(38, Parts.Coil(s, 2600, 8000)).GpuFan(39, Parts.Tonal(s, 9, -6)).Disk(44, new DiskSound { Rpm = 7200, SpindleDb = -22 }).CpuFan(23, Parts.Soft(s)).CaseFan(22, Parts.Soft(s));
        }, [HardDisk, GpuFan, GpuElectronics], [GpuElectronics, GpuFan, HardDisk, UnspecifiedFan, Airflow], also: C.LowTone | C.Varying | C.RegularClicks);

        list.Add(MixedSources, Source, C.HighTone | C.Airflow, "Gaming laptop with readable speeds: two blowers that get loud for different jobs and an adapter that whistles while it is connected.", s =>
        {
            s.Pc = Pcs.LaptopGaming with { BatteryStart = 45, HeatSink = 11, CpuFan = new(2200, 5600, 52, 82) { UpRate = 14, DownRate = 8 }, GpuFan = new(2100, 5300, 50, 72) { UpRate = 13, DownRate = 8 } };
            s.Mic = Microphone.Webcam;
            s.Distance = 0.5;
            s.Work.Idle(18).Encode(30).Plug(false).Idle(26).Plug(true).Idle(14).Compute(32).Plug(false).Idle(28).Encode(28).Plug(true).Idle(24).Compute(30).Plug(false).Idle(22);
            s.Sensors = SensorPlan.Laptop(s.Pc, graphics: true).With(s.Pc, Ch.CpuFan, Ch.GpuFan);
            s.CpuFan(37, Parts.Blower(s, -7)).GpuFan(37, Parts.Blower(s, -10)).Charger(29, Parts.Whistle(s, 10400, 0.02) with { Exponent = 0.4 }, 0.6, 0, 130);
        }, [CpuFan, GpuFan, ChargerOrAdapter], [CpuFan, GpuFan, ChargerOrAdapter, UnspecifiedFan, Airflow], also: C.LowTone);

        return list.Drafts;
    }
}
