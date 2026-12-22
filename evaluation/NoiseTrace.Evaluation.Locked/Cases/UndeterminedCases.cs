using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Core.Analysis.NoiseSource;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>
/// Clear noises whose origin these readings cannot show: the reading is missing, two parts always worked together, there were
/// too few changes, or the noise never changed.
/// </summary>
internal static class UndeterminedCases
{
    public static IEnumerable<Draft> All()
    {
        var list = new CaseList(501);

        // ---- mains hum -------------------------------------------------------------------------------------------------------
        list.Add(UnknownSound, Undetermined, C.Hum, "Steady hum at 100 Hz with even harmonics during normal work.", s =>
        {
            s.Work.Office(35).Encode(25).Idle(30).Compute(25).Browse(30);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(20.5).Hum(MainsHum, 27, [0.05, 1, 0, 0.6, 0, 0.35, 0, 0.12, 0, 0.1], 0.05, 0.7);
        }, [MainsHum], [MainsHum], [PowerSupplyElectronics, ChargerOrAdapter], also: C.LowTone | C.Airflow);

        list.Add(UnknownSound, Undetermined, C.Hum, "Transformer of the supply hums at 120 Hz in a 60 Hz country, the same at any load.", s =>
        {
            s.Mains = 60;
            s.Pc = Pcs.Office;
            s.Mic = Microphone.Webcam;
            s.Room = Room.Office;
            s.Work.Office(40).Encode(30).Office(35).Idle(30).Compile(20);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(21.5).Hum(PowerSupplyElectronics, 34, [0.1, 1, 0.1, 0.7, 0.05, 0.5, 0, 0.3, 0, 0.2, 0, 0.12], 0.1);
        }, [PowerSupplyElectronics], [MainsHum], [PowerSupplyElectronics, HardDisk, GpuElectronics], also: C.LowTone | C.Airflow);

        list.Add(UnknownSound, Undetermined, C.Hum, "A hum begins once in the middle of the recording and stays; no reading changes at that moment.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Work.Browse(130);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(2);
            s.QuietFans(20.5).Hum(MainsHum, 34, [0.1, 1, 0.05, 0.4, 0, 0.5, 0, 0.2], 0.12, 0.8, RoomSounds.During((61, 999)));
        }, [MainsHum], [MainsHum], [PowerSupplyElectronics, GpuElectronics], also: C.LowTone | C.Airflow);

        list.Add(PoorQuality, Undetermined, C.Hum, "The hum is not in the room but on the cable of the headset: the mains frequency itself with odd multiples.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Mic = Microphone.Headset with { FromHz = 40, SampleRate = 48000, CableHum = [56, 40, 53, 30, 47, 22, 42, 0, 36, 0, 30] };
            s.Work.Idle(25).Game(30, 90).Browse(30).Encode(25).Idle(20);
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.QuietFans(20.5);
        }, [], [MainsHum, CaptureArtifact], [PowerSupplyElectronics, ChargerOrAdapter], also: C.LowTone | C.Airflow);

        list.Add(UnknownSound, Undetermined, C.Hum | C.LowTone, "Hum with a buzzing edge in an empty, echoing room, heard from far away.", s =>
        {
            s.Pc = Pcs.OldTower;
            s.Room = Room.Empty;
            s.Mic = Microphone.Phone with { OpusKbps = 32 };
            s.Distance = 1.9;
            s.Work.Idle(40).Scan(25).Idle(35).Encode(30);
            s.Sensors = SensorPlan.Plain(s.Pc).WithoutDisk();
            s.QuietFans(21.5).Hum(PowerSupplyElectronics, 33, [0.15, 1, 0.3, 0.8, 0.2, 0.7, 0.1, 0.5, 0.1, 0.4, 0, 0.3, 0, 0.2], 0.25);
        }, [PowerSupplyElectronics], [MainsHum], [PowerSupplyElectronics, GpuElectronics], also: C.Airflow);

        list.Add(SeveralChanges, Undetermined, C.Hum, "The hum grows with the load, but processor and card always work at the same time and nothing reads the supply.", s =>
        {
            s.Pc = Pcs.BigTower;
            Step both = new() { Seconds = 30, Cpu = 0.9, Gpu = 0.97, Unrest = 0.03 };
            s.Work.Idle(22).Do(both).Idle(24).Do(both).Idle(20).Do(both).Idle(20);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(21.5).Hum(PowerSupplyElectronics, 31, [0.05, 1, 0, 0.7, 0, 0.5, 0, 0.35, 0, 0.2], 0.15, follows: (Ch.SystemPower, 120, 760));
        }, [PowerSupplyElectronics], [MainsHum], [PowerSupplyElectronics, GpuElectronics, CpuPowerDelivery], also: C.LowTone | C.Airflow);

        // ---- disks without a reading -----------------------------------------------------------------------------------------
        list.Add(UnknownSound, Undetermined, C.IrregularClicks, "Scratching of a disk that no reading covers; the processor hardly changes.", s =>
        {
            s.Pc = Pcs.OldTower;
            s.Work.Idle(20).Do(new() { Seconds = 26, Cpu = 0.03, Disk = 0.9 }).Idle(25).Do(new() { Seconds = 30, Cpu = 0.03, Disk = 0.8 }).Idle(22).Do(new() { Seconds = 20, Cpu = 0.03, Disk = 0.9 });
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutDisk().Without(Ch.DiskTemp);
            s.Disk(42, new DiskSound { Rpm = 7200, SpindleDb = -20 }).QuietFans(21.5);
        }, [HardDisk], [MechanicalContactOrResonance], [HardDisk, CpuFan, CaseFan], also: C.Airflow | C.LowTone | C.Varying | C.RegularClicks);

        list.Add(UnknownSound, Undetermined, C.IrregularClicks, "Single clicks every few seconds from an external disk that the monitoring does not know.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 100, CpuFan = new(2100, 3000, 70, 100) { Stops = true } };
            s.Mic = Microphone.Laptop;
            s.Distance = 0.4;
            s.Work.Office(50).Browse(45).Idle(40);
            s.Change(Ch.Seeks, (_, _) => 0);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.Disk(43, new DiskSound { Rpm = 5400, SpindleDb = -26, HissDb = -28, ParkEvery = 5, ParkDb = 5, SeekDb = -20 });
        }, [HardDisk], [MechanicalContactOrResonance], [HardDisk, CpuFan, ChargerOrAdapter], also: C.RegularClicks | C.Airflow | C.LowTone);

        list.Add(UnknownSound, Undetermined, C.LowTone, "The even hum of a 5400 disk (90 Hz and multiples) without any head movement; its activity stays at zero.", s =>
        {
            s.Pc = Pcs.TwoDisks;
            s.Mic = Microphone.Phone;
            s.Distance = 0.5;
            s.Work.Browse(35).Encode(25).Idle(30).Compute(25).Office(25);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Disk(35, new DiskSound { Rpm = 5400, SpindleDb = 0, Rolloff = 4, HissDb = -14, SeekDb = double.NaN, Cage = [(272, 8, 9)] }, second: true).QuietFans(20.5);
        }, [HardDisk], [MechanicalContactOrResonance, UnspecifiedFan], [HardDisk, CaseFan, CpuFan, PowerSupplyFan], also: C.Hum | C.Airflow | C.HighTone);

        list.Add(UnknownSound, Undetermined, C.Hum | C.LowTone, "A vibrating disk mount in a 60 Hz country: 120 Hz and multiples, indistinguishable from mains hum; no disk reading.", s =>
        {
            s.Mains = 60;
            s.Pc = Pcs.OldTower with { CpuFan = FanCurve.Fixed(900) };
            s.Room = Room.Bedroom;
            s.Work.Idle(50).Office(40).Compute(25).Idle(35);
            s.Sensors = SensorPlan.Plain(s.Pc).WithoutDisk();
            s.Disk(36, new DiskSound { Rpm = 7200, SpindleDb = 0, Rolloff = 5, HissDb = -22, SeekDb = double.NaN, Cage = [(240, 9, 9)] }).QuietFans(20.5);
        }, [HardDisk], [MainsHum, MechanicalContactOrResonance], [HardDisk, PowerSupplyElectronics], also: C.Airflow);

        list.Add(UnknownSound, Undetermined, C.LowTone, "A disk runs down once and starts again once; there is no reading for it and only this one event.", s =>
        {
            s.Pc = Pcs.OldTower with { CpuFan = FanCurve.Fixed(850) };
            s.Distance = 0.5;
            s.Room = Room.Bedroom;
            s.Work.Idle(60).Browse(50).Idle(50);
            s.Change(Ch.Spin, DiskSound.Sleep((48, 104))).Change(Ch.Seeks, (_, _) => 0);
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutDisk().Without(Ch.DiskTemp);
            s.Disk(37, new DiskSound { Rpm = 7200, SpindleDb = 0, Rolloff = 5, HissDb = -8, SeekDb = double.NaN, ParkDb = 2, Cage = [(362, 9, 8)] }).QuietFans(19.5);
        }, [HardDisk], [MechanicalContactOrResonance, UnspecifiedFan], [HardDisk, CaseFan, PowerSupplyFan], also: C.IrregularClicks | C.Airflow | C.Varying | C.HighTone | C.Hum);

        // ---- parts that always work together ---------------------------------------------------------------------------------
        list.Add(SeveralChanges, Undetermined, C.HighTone, "Whine in every match, but every match loads processor and card at once and pauses relieve both.", s =>
        {
            s.Pc = Pcs.Tower with { GpuMaxW = 200 };
            s.Work.Idle(18).Game(28, 0.0, cpu: 0.9).Idle(20).Game(30, 0.0, cpu: 0.92).Idle(18).Game(26, 0.0, cpu: 0.9).Idle(16);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.GpuWhine(27, Parts.Whistle(s, 7700, 0.05)).QuietFans(21.5);
        }, [GpuElectronics], [], [GpuElectronics, CpuPowerDelivery, PowerSupplyElectronics], also: C.Airflow);

        list.Add(SeveralChanges, Undetermined, C.HighTone, "Guided electrical test with a load program for everything: the whistle belongs to the load, not to one part.", s =>
        {
            s.Pc = Pcs.Small;
            s.Mic = Microphone.Phone;
            s.Work.Guided("electrical", 2, ("idle", 30, w => w.Idle(18)), ("load", 45, w => w.Do(new() { Seconds = 25, Cpu = 1, Gpu = 1, Unrest = 0.01 })));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuWhine(28, Parts.Whistle(s, 6100, 0.06)).QuietFans(21.5);
        }, [CpuPowerDelivery], [], [GpuElectronics, CpuPowerDelivery, PowerSupplyElectronics], also: C.Airflow);

        list.Add(SeveralChanges, Undetermined, C.HighTone, "Buzz of the supply in stress tests that always load processor and card together; quiet idle phases between.", s =>
        {
            s.Pc = Pcs.BigTower with { GpuMaxW = 320 };
            s.Mic = Microphone.Webcam;
            Step all = new() { Seconds = 24, Cpu = 0.97, Gpu = 0.98, Unrest = 0.02 };
            s.Work.Idle(16).Repeat(4, w => w.Do(all).Idle(17));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.PsuWhine(34, Parts.Coil(s, 2000, 5200) with { Jitter = 0.002 }, 140, 640).QuietFans(21);
        }, [PowerSupplyElectronics], [], [PowerSupplyElectronics, GpuElectronics, CpuPowerDelivery], also: C.Hum | C.Airflow | C.LowTone);

        list.Add(SeveralChanges, Undetermined, C.Airflow, "In a small case both coolers follow the same load with nearly equal curves; rushing without a pitch.", s =>
        {
            FanCurve same = new(900, 2100, 46, 66) { UpRate = 8, DownRate = 5 };
            s.Pc = Pcs.Small with { CpuFan = same, GpuFan = same, CaseFollows = Follows.Cpu, CaseFan = new(800, 1900, 46, 68) { UpRate = 8, DownRate = 5 }, HeatSink = 16, CpuIdleC = 42, GpuIdleC = 42, CpuMaxC = 78 };
            Step both = new() { Seconds = 38, Cpu = 0.85, Gpu = 0.9, Unrest = 0.03 };
            s.Work.Idle(22).Do(both).Idle(36).Do(both).Idle(36).Do(both).Idle(24);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.GpuFan(37, Parts.Soft(s) with { ToneDb = -26 }).CpuFan(37, Parts.Soft(s) with { ToneDb = -26 }).CaseFan(28, Parts.Soft(s) with { ToneDb = -26 });
        }, [GpuFan, CpuFan], [UnspecifiedFan, Airflow], [GpuFan, CpuFan, CaseFan, PowerSupplyFan], also: C.LowTone);

        list.Add(SeveralChanges, Undetermined, C.HighTone, "On this laptop the processor always works when the charger is plugged in and rests on battery.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 60, CpuFan = new(2100, 3000, 72, 100) { Stops = true } };
            s.Mic = Microphone.Laptop;
            s.Distance = 0.3;
            s.Work.Encode(24).Plug(false).Idle(22).Plug(true).Encode(23).Plug(false).Idle(20).Plug(true).Encode(24).Plug(false).Idle(20);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.CpuWhine(27, Parts.Whistle(s, 8900, 0.03)).CpuFan(25, Parts.Blower(s, -17));
        }, [CpuPowerDelivery], [], [ChargerOrAdapter, CpuPowerDelivery], also: C.Airflow);

        // ---- missing readings --------------------------------------------------------------------------------------------------
        list.Add(UnknownSound, Undetermined, C.HighTone, "Whine of the card, but only processor load, memory and disk are read, and the processor does the same all the time.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Work.Do(new() { Seconds = 22, Cpu = 0.3 }).Repeat(3, w => w.Do(new() { Seconds = 24, Cpu = 0.3, Gpu = 0.97, Fps = 155, Unrest = 0.08 }).Do(new() { Seconds = 20, Cpu = 0.3 }));
            s.Sensors = SensorPlan.Basic(s.Pc);
            s.GpuWhine(32, Parts.Coil(s, 2500, 8200)).QuietFans(21.5);
        }, [GpuElectronics], [], [GpuElectronics, PowerSupplyElectronics, CpuPowerDelivery], also: C.Airflow | C.Varying | C.LowTone);

        list.Add(UnknownSound, Undetermined, C.Airflow | C.LowTone, "A fan speeds up and down, but this PC delivers no fan speeds and no temperatures.", s =>
        {
            s.Pc = Pcs.OldTower with { CaseFan = new(700, 1700, 46, 72) { UpRate = 8, DownRate = 5 }, CaseFollows = Follows.Hotter, HeatSink = 18 };
            Step both = new() { Seconds = 34, Cpu = 0.8, Gpu = 0.85 };
            s.Work.Idle(22).Do(both).Idle(34).Do(both).Idle(32);
            s.Sensors = SensorPlan.Basic(s.Pc);
            s.CaseFan(39, Parts.Tonal(s, 7, -3)).CpuFan(26, Parts.Soft(s) with { Power = 1 }).GpuFan(25, Parts.Soft(s) with { Power = 1 });
        }, [CaseFan], [UnspecifiedFan, Airflow], [CaseFan, CpuFan, GpuFan, PowerSupplyFan]);

        list.Add(UnknownSound, Undetermined, C.Airflow | C.HighTone, "Gaming laptop with two blowers and no fan speeds; both chips are busy together.", s =>
        {
            s.Pc = Pcs.LaptopGaming with { BatteryStart = 100 };
            s.Mic = Microphone.Laptop with { AutoGainDb = -34, MaxGainDb = 15 };
            s.Distance = 0.3;
            s.Work.Browse(24).Game(45, 80, cpu: 0.7).Browse(40).Game(42, 84, cpu: 0.7).Idle(36);
            s.Sensors = SensorPlan.Laptop(s.Pc, graphics: true);
            s.GpuFan(43, Parts.Blower(s, -7)).CpuFan(42, Parts.Blower(s, -8));
        }, [GpuFan, CpuFan], [UnspecifiedFan, Airflow], [CpuFan, GpuFan], also: C.LowTone | C.Varying);

        list.Add(UnknownSound, Undetermined, C.LowTone, "Droning case fan at a fixed speed; the board reports no speeds.", s =>
        {
            s.Pc = Pcs.Tower with { CaseFan = FanCurve.Fixed(1180) };
            s.Work.Office(40).Encode(26).Idle(30).Game(30, 75).Idle(24);
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutFans();
            s.CaseFan(35, Parts.Tonal(s, 7, 7) with { UnbalanceDb = -2 }).CpuFan(23, Parts.Soft(s) with { Power = 2 }).GpuFan(23, Parts.Soft(s) with { Power = 2 });
        }, [CaseFan], [UnspecifiedFan, Airflow, MechanicalContactOrResonance], [CaseFan, CpuFan, PowerSupplyFan, Pump, HardDisk], also: C.Airflow | C.Hum);

        list.Add(UnknownSound, Undetermined, C.LowTone | C.HighTone, "Pump of a water cooling that is connected to the supply directly: no speed reading, always the same hum.", s =>
        {
            s.Pc = Pcs.WaterCooled with { Pump = FanCurve.Fixed(2850) };
            s.Room = Room.Bedroom;
            s.Work.Idle(30).Encode(28).Idle(25).Compute(28).Office(30);
            s.Sensors = SensorPlan.Desktop(s.Pc).Without(Ch.Pump);
            s.Pump(34, new RotorSound { Blades = 6, ToneDb = 11, Rolloff = 5, UnbalanceDb = -4, MotorOrder = 24, MotorDb = 5, Power = 4, Wander = 0.0008 }).QuietFans(20.5);
        }, [Pump], [UnspecifiedFan], [Pump, CaseFan, CpuFan, PowerSupplyFan, HardDisk], also: C.Airflow);

        list.Add(UnknownSound, Undetermined, C.Airflow, "Laptop on battery: the blower runs up twice, the processor temperature is not available.", s =>
        {
            s.Pc = Pcs.LaptopGaming with { BatteryStart = 88 };
            s.Mic = Microphone.Phone;
            s.Distance = 0.45;
            Step both = new() { Seconds = 40, Cpu = 0.7, Gpu = 0.6 };
            s.Work.Plug(false).Idle(26).Do(both).Idle(40).Do(both).Idle(34);
            s.Sensors = SensorPlan.Laptop(s.Pc, processor: false).Every(5);
            s.CpuFan(41, Parts.Blower(s, -12)).GpuFan(38, Parts.Blower(s, -14));
        }, [CpuFan, GpuFan], [UnspecifiedFan, Airflow], [CpuFan, GpuFan], also: C.LowTone | C.HighTone);

        // ---- noises that never change ------------------------------------------------------------------------------------------
        list.Add(UnknownSound, Undetermined, C.HighTone, "Constant thin tone at any load, day in, day out.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Work.Idle(26).Encode(24).Browse(26).Compute(26).Idle(24);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.PsuWhine(24, Parts.Whistle(s, 8050, 0) with { Exponent = 0.02, ToneJitter = 0.0015 }, 0, 1).QuietFans(20.5);
        }, [PowerSupplyElectronics], [], [PowerSupplyElectronics, CpuPowerDelivery, GpuElectronics], also: C.Airflow);

        list.Add(UnknownSound, Undetermined, C.HighTone, "A card buzzes evenly in one long rendering job; there is no quiet moment to compare with.", s =>
        {
            s.Pc = Pcs.Workstation;
            s.Mic = Microphone.Webcam;
            s.Work.Do(new() { Seconds = 170, Cpu = 0.55, Gpu = 1, Unrest = 0.005, Bursts = 0.02 });
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.GpuWhine(29, Parts.Whistle(s, 6500, 0.01) with { ToneJitter = 0.002 }).QuietFans(21);
        }, [GpuElectronics], [], [GpuElectronics, CpuPowerDelivery, PowerSupplyElectronics], also: C.Airflow);

        list.Add(UnknownSound, Undetermined, C.Varying | C.Airflow, "A worn bearing grinds on and on; no fan speeds, no change with load.", s =>
        {
            s.Pc = Pcs.Office with { CaseFan = FanCurve.Fixed(1350) };
            s.Mic = Microphone.Phone;
            s.Distance = 0.5;
            s.Work.Office(45).Encode(24).Office(40).Idle(40);
            s.Sensors = SensorPlan.Plain(s.Pc).Without(Ch.GpuFanPct);
            s.CaseFan(39, Parts.Tonal(s, 7, -8) with { BearingDb = 6 }).CpuFan(24, Parts.Soft(s) with { Power = 1.5 });
        }, [CaseFan], [UnspecifiedFan, MechanicalContactOrResonance, Airflow], [CaseFan, CpuFan, PowerSupplyFan, HardDisk], also: C.LowTone | C.RegularClicks | C.IrregularClicks | C.HighTone);

        list.Add(UnknownSound, Undetermined, C.RegularClicks, "Fast regular ticking of a fan with an obstacle; there are no speeds that could be compared with its rhythm.", s =>
        {
            s.Pc = Pcs.OldTower with { CaseFan = FanCurve.Fixed(640) };
            s.Work.Idle(40).Browse(35).Compute(20).Idle(35);
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutFans().Every(3);
            s.CaseFan(39, Parts.Soft(s) with { TicksDb = 12, Blades = 7 }).CpuFan(23, Parts.Soft(s) with { Power = 2 }).GpuFan(23, Parts.Soft(s) with { Power = 2 });
        }, [CaseFan], [UnspecifiedFan, MechanicalContactOrResonance], [CaseFan, CpuFan, GpuFan, PowerSupplyFan, HardDisk], also: C.Airflow | C.LowTone | C.IrregularClicks);

        // ---- too little to compare ---------------------------------------------------------------------------------------------
        list.Add(UnknownSound, Undetermined, C.HighTone, "The whistle begins once, when a game starts that loads everything, and lasts to the end.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Work.Idle(48).Game(62, 0, cpu: 0.6);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.GpuWhine(26, Parts.Whistle(s, 9000, 0.04)).QuietFans(21.5);
        }, [GpuElectronics], [], [GpuElectronics, CpuPowerDelivery, PowerSupplyElectronics], also: C.Airflow);

        list.Add(PoorQuality, Undetermined, C.HighTone, "All readings end after half a minute, the whine goes on coming and going for minutes.", s =>
        {
            s.Pc = Pcs.Small;
            s.Work.Idle(25).Repeat(4, w => w.Game(24, 165).Idle(19));
            s.Sensors = SensorPlan.Desktop(s.Pc).Gap(30, 999);
            s.GpuWhine(38, Parts.Coil(s, 2800, 9300)).QuietFans(21.5);
        }, [GpuElectronics], [], [GpuElectronics, CpuPowerDelivery, PowerSupplyElectronics], also: C.Airflow | C.Varying | C.LowTone);

        list.Add(UnknownSound, Undetermined, C.IrregularClicks, "Loose grille that creaks and knocks now and then, without any connection to load or speed.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Mic = Microphone.Desk;
            s.Work.Browse(40).Encode(25).Office(35).Compute(24).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutDisk();
            s.QuietFans(21.5).Loose(47, 26, 420);
        }, [MechanicalContactOrResonance], [MechanicalContactOrResonance], [HardDisk, CaseFan, CpuFan], also: C.Airflow);

        list.Add(PoorQuality, Undetermined, C.Varying | C.HighTone, "A whine under constant loud talking with overdriven microphone; readings only every five seconds.", s =>
        {
            s.Pc = Pcs.Small;
            s.Mic = Microphone.Headset with { FullScaleSpl = 76, OpusKbps = 24, SampleRate = 48000 };
            s.Distance = 0.6;
            s.Work.Idle(25).Game(28, 0, cpu: 0.8).Idle(24).Game(30, 0, cpu: 0.85).Idle(18);
            s.Sensors = SensorPlan.Plain(s.Pc).Every(5);
            s.GpuWhine(41, Parts.Whistle(s, 5600, 0.04)).QuietFans(22.5);
            s.Outside("voices", 66, new Place(0.4), c => RoomSounds.Voices(c, 0.75, RoomSounds.Always)).Tag("noise:voices", "processing:clipping");
        }, [GpuElectronics], [], [GpuElectronics, CpuPowerDelivery, PowerSupplyElectronics], also: C.Airflow | C.LowTone);

        list.Add(UnknownSound, Undetermined, C.HighTone, "A tone starts and stops on its own every half minute while a steady job runs; no reading moves with it.", s =>
        {
            s.Pc = Pcs.Mini;
            s.Mic = Microphone.Phone;
            s.Distance = 0.4;
            s.Work.Video(170);
            s.Sensors = SensorPlan.Basic(s.Pc).With(s.Pc, Ch.CpuPower, Ch.CpuTemp);
            var on = RoomSounds.During(0.6, (17, 44), (71, 96), (125, 150));
            s.CpuFan(22, Parts.Blower(s, -18));
            s.Outside("tone", 27, new Place(0.4), c => RoomSounds.Converter(c, 6900, 0.1, on));
        }, [], [EnvironmentOrExternal], [PowerSupplyElectronics, CpuPowerDelivery, ChargerOrAdapter], also: C.Airflow);

        list.Add(SeveralChanges, Undetermined, C.HighTone, "Mini PC with an external supply: the tone follows the processor load, but the supply is loaded by nothing else.", s =>
        {
            s.Pc = Pcs.Mini with { CpuFan = new(1500, 2300, 60, 95) };
            s.Mic = Microphone.Desk;
            s.Distance = 0.4;
            s.Work.Idle(18).Encode(22).Office(20).Compile(24).Idle(20).Encode(20).Browse(22).Compile(22).Idle(14);
            s.Sensors = SensorPlan.Basic(s.Pc).With(s.Pc, Ch.CpuPower, Ch.CpuTemp);
            s.PsuWhine(27, Parts.Whistle(s, 7200, 0.08), 12, 42).CpuFan(23, Parts.Blower(s, -17));
        }, [PowerSupplyElectronics], [], [CpuPowerDelivery, PowerSupplyElectronics, ChargerOrAdapter], also: C.Airflow);

        list.Add(SeveralChanges, Undetermined, C.LowTone | C.Airflow, "All fans hang on one controller and always turn equally fast; the tone could be any of them.", s =>
        {
            FanCurve one = new(800, 1700, 46, 70) { UpRate = 9, DownRate = 6 };
            s.Pc = Pcs.Tower with { CpuFan = one, CaseFan = one, CaseFan2 = one, CaseFollows = Follows.Cpu, HeatSink = 16, GpuFan = FanCurve.Fixed(1000) };
            s.Work.Idle(20).Encode(34).Idle(32).Compute(22).Encode(32).Idle(34).Compile(28).Idle(20);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CaseFan(39, Parts.Tonal(s, 9, 0)).CpuFan(27, Parts.Soft(s) with { Blades = 9 }).CaseFan2(26, Parts.Soft(s) with { Blades = 9 }).GpuFan(21, Parts.Soft(s));
        }, [CaseFan], [UnspecifiedFan, Airflow], [CaseFan, CpuFan], also: C.Varying);

        return list.Drafts;
    }
}
