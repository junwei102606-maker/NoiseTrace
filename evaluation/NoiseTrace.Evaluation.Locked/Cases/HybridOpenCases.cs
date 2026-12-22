using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Core.Analysis.NoiseSource;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>Real recordings whose origin the invented readings cannot show, and sounds that do not come from the PC at all.</summary>
internal static class HybridOpenCases
{
    private static readonly Ch[] CardFan = [Ch.GpuFan, Ch.GpuFanPct];

    public static IEnumerable<Draft> All(Material m) => [.. Undeterminable(m), .. Outside(m)];

    /// <summary>A recording that is there all the time or, with a level, in some spans of time.</summary>
    private static Func<Ctx, float[]> Steady(Func<float[]> samples, Func<int, double>? level = null) => c => Recordings.Follow(Even(samples, c), level ?? RoomSounds.Always);

    private static float[] Even(Func<float[]> samples, Ctx c)
    {
        var x = Recordings.Stretch(samples(), c.Pc.Seconds, c.R);
        Array.Resize(ref x, c.Samples);
        return x;
    }

    private static IReadOnlyList<Draft> Undeterminable(Material m)
    {
        var list = new RecordedList(m, 841, EvidenceKind.Hybrid);

        list.Add("transformer-campus", UnknownSound, Undetermined, C.Hum | C.LowTone, "Even hum of a transformer somewhere at the PC, the same at any load.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Mic = Microphone.Headset with { OpusKbps = 32, SampleRate = 48000 };
            s.Work.Office(32).Encode(24).Idle(28).Compute(26).Browse(26);
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutDisk();
            s.QuietFans(21).Recorded("hum", MainsHum, 35, null, Steady(m.Cut("transformer-campus", 3, 75)), new Place(0.8));
        }, [MainsHum], [MainsHum], [PowerSupplyElectronics, ChargerOrAdapter, GpuElectronics], also: C.HighTone | C.Airflow);

        list.Add("transformer-house-hum", UnknownSound, Undetermined, C.Hum | C.LowTone, "A humming starts once while pages are read and stays; none of the readings changes at that moment.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Mic = Microphone.Phone;
            s.Work.Browse(140);
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutFans().Every(2);
            s.QuietFans(21).Recorded("hum", MainsHum, 37, null, Steady(m.Cut("transformer-house-hum", 36, 108), RoomSounds.During((57, 999))), new Place(0.8));
        }, [MainsHum], [MainsHum], [PowerSupplyElectronics, GpuElectronics], also: C.HighTone | C.Airflow | C.Varying);

        list.Add(RecordedDisk.Id, UnknownSound, Undetermined, C.IrregularClicks | C.LowTone, "Irregular scratching and a deep even tone, but the monitoring program knows nothing about disks and fan speeds.", s =>
        {
            s.Pc = RecordedDisk.Compact with { Drive = "HDD 1TB", Cpu = "Intel Core i5-7500" };
            s.Mic = Microphone.Desk;
            s.Work.Office(130);
            RecordedDisk.Play(s, m, 45, false, true, (50, 72), (72, 94), (201, 249), (110, 142), (26, 48));
            s.Sensors = SensorPlan.Plain(s.Pc).Without(CardFan).WithoutDisk();
        }, [HardDisk, CpuFan], [MechanicalContactOrResonance, UnspecifiedFan], [HardDisk, CpuFan, CaseFan, PowerSupplyFan], also: C.Airflow | C.Hum | C.HighTone | C.Varying | C.RegularClicks);

        list.Add("disk-ipod-dead", UnknownSound, Undetermined, C.RegularClicks, "Salvos of hard clicks from something at the PC that no reading covers; the known disk is idle. "
            + "The recording is a failing disk from a music player.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Work.Office(45).Browse(45).Office(40);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Change(Ch.Disk, (_, _) => 0).Change(Ch.DiskMb, (_, _) => 0);
            s.QuietFans(20).Recorded("disk", HardDisk, 45, null, c => Recordings.Events(c, m.Cut("disk-ipod-dead")(), 21, 9, 47, 86), new Place(0.7), clicks: true);
        }, [HardDisk], [MechanicalContactOrResonance], [HardDisk, CaseFan, CpuFan, GpuFan], also: C.IrregularClicks | C.HighTone | C.Varying | C.Airflow | C.LowTone);

        list.Add("disk-external-turned", UnknownSound, Undetermined, C.HighTone | C.Varying, "A disk turns on and on without being used: its activity reads zero while its whine swells and fades. "
            + "In the recording the disk was moved.", s =>
        {
            s.Pc = Pcs.TwoDisks with { Drive2 = "HDD 750GB 5400" };
            s.Mic = Microphone.Desk;
            s.Work.Browse(34).Encode(22).Idle(28).Compute(24).Office(26);
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutFans();
            s.QuietFans(20.5).Recorded("disk", HardDisk, 40, null, Steady(m.Cut("disk-external-turned", 2, 66)), new Place(0.6, 2));
        }, [HardDisk], [MechanicalContactOrResonance, UnspecifiedFan], [HardDisk, CaseFan, CpuFan, PowerSupplyFan, Pump], also: C.Airflow | C.LowTone | C.IrregularClicks | C.RegularClicks | C.Hum);

        list.Add("laptop-fan-worn-out", UnknownSound, Undetermined, C.Airflow, "Gaming laptop that does not tell its fan speeds; both chips work together and one blower rushes.", s =>
        {
            s.Pc = Pcs.LaptopGaming with { BatteryStart = 100, GpuFan = new(1800, 2300, 58, 90) };
            s.Mic = Microphone.Laptop with { OpusKbps = 16 };
            s.Distance = 0.35;
            s.Work.Browse(26).Game(44, 75, cpu: 0.7).Idle(42).Game(40, 78, cpu: 0.7).Browse(38);
            s.Sensors = SensorPlan.Laptop(s.Pc, graphics: true);
            s.RecordedRotor("cpu-fan", CpuFan, 46, m.Cut("laptop-fan-worn-out", 3, 100), Ch.CpuFan, 4300, place: new Place(0.35, 1.5));
        }, [CpuFan], [UnspecifiedFan, Airflow], [CpuFan, GpuFan], also: C.LowTone | C.HighTone | C.RegularClicks | C.Varying);

        list.Add("computer-rack-bearing", UnknownSound, Undetermined, C.Airflow, "Hissing fan with a worn bearing at a fixed speed; the board reports no speeds and nothing changes.", s =>
        {
            s.Pc = Pcs.OldTower with { CaseFan = FanCurve.Fixed(1400) };
            s.Mic = Microphone.Webcam with { OpusKbps = 32 };
            s.Work.Office(36).Encode(24).Idle(30).Compute(24).Office(30);
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutFans().Every(3);
            s.RecordedRotor("case-fan", CaseFan, 46, m.Cut("computer-rack-bearing", 4, 115), Ch.CaseFan, 1400)
                .CpuFan(22, Parts.Soft(s) with { Power = 1.5 }).GpuFan(22, Parts.Soft(s) with { Power = 1.5 });
        }, [CaseFan], [UnspecifiedFan, Airflow, MechanicalContactOrResonance], [CaseFan, CpuFan, GpuFan, PowerSupplyFan], also: C.LowTone | C.HighTone);

        list.Add("cooling-cabinet-rattling library-study-room-2", SeveralChanges, Undetermined, C.LowTone | C.Airflow, "All fans of the tower hang on one controller and turn equally fast; one of them drones, and people move about in the room.", s =>
        {
            FanCurve one = new(1050, 2100, 46, 70) { UpRate = 9, DownRate = 6 };
            s.Pc = Pcs.Tower with { CpuFan = one, CaseFan = one, CaseFollows = Follows.Cpu, HeatSink = 16, GpuFan = FanCurve.Fixed(1000) };
            s.Mic = Microphone.Phone;
            s.Work.Idle(24).Encode(34).Idle(34).Compile(32).Idle(36);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.RecordedRotor("case-fan", CaseFan, 47, m.Cut("cooling-cabinet-rattling", 125, 232), Ch.CaseFan, 1980).CpuFan(26, Parts.Soft(s)).GpuFan(21, Parts.Soft(s));
            s.Outside("people", 37, new Place(2.5), c => Recordings.Stretch(m.Cut("library-study-room-2", 2, 142)(), c.Pc.Seconds, c.R)).Tag("noise:voices");
        }, [CaseFan], [UnspecifiedFan, Airflow], [CaseFan, CpuFan, PowerSupplyFan], also: C.HighTone | C.Varying | C.Hum | C.RegularClicks | C.IrregularClicks);

        list.Add("industrial-pump-2", UnknownSound, Undetermined, C.HighTone, "Pump of a water cooling on a fixed voltage: always the same two tones and no speed reading. "
            + "A small industrial water pump stands in for it.", s =>
        {
            s.Pc = Pcs.WaterCooled with { Pump = FanCurve.Fixed(2700), CpuFan = new(600, 850, 50, 90), GpuFan = FanCurve.Fixed(900), CaseFan = FanCurve.Fixed(550) };
            s.Room = Room.Bedroom;
            s.Work.Idle(30).Encode(28).Idle(26).Compute(26).Office(28);
            s.Sensors = SensorPlan.Desktop(s.Pc).Without(Ch.Pump);
            s.RecordedRotor("pump", Pump, 39, m.Cut("industrial-pump-2"), Ch.Pump, 2700, 4).QuietFans(20);
        }, [Pump], [UnspecifiedFan], [Pump, CaseFan, CpuFan, PowerSupplyFan, HardDisk], also: C.LowTone | C.Airflow);

        list.Add("phone-charging-2", UnknownSound, Undetermined, C.Airflow, "A laptop that hangs on its charger the whole time; hiss and hum next to it never change. "
            + "A phone charger at work stands in for that of a laptop.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 82, CpuFan = new(1900, 2500, 66, 95) { Stops = true } };
            s.Mic = Microphone.Desk;
            s.Distance = 0.4;
            s.Work.Office(40).Encode(18).Browse(40).Idle(35);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.Recorded("charger", ChargerOrAdapter, 35, null, Steady(m.Cut("phone-charging-2", 1, 64)), new Place(0.35));
        }, [ChargerOrAdapter], [MainsHum], [ChargerOrAdapter, CpuPowerDelivery, PowerSupplyElectronics], also: C.Hum | C.HighTone | C.LowTone);

        list.Add("transformer-street-60hz", SeveralChanges, Undetermined, C.HighTone, "A squeal in every match at 60 pictures per second, but the matches load processor and card at once and nothing else happens. "
            + "The recording is a buzzing electric device in a 60 Hz country, without the noise of the street.", s =>
        {
            s.Pc = Pcs.Tower with { GpuFan = new(1050, 1350, 50, 78), CpuFan = new(720, 950, 45, 85), GpuMaxW = 200 };
            Step match = new() { Seconds = 28, Cpu = 0.9, Gpu = 0.95, Unrest = 0.03 };
            s.Work.Idle(20).Do(match).Idle(22).Do(match).Idle(20).Do(match).Idle(18);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(21).Recorded("gpu", GpuElectronics, 33, Ch.GpuPower, c => Recordings.Follow(
                Even(() => Recordings.WithoutRumble(m.Cut("transformer-street-60hz", 0, 30)(), 1500), c), i => Math.Min(1, Scene.Share(c, Ch.GpuPower, i, 25, 150))));
        }, [GpuElectronics], [], [GpuElectronics, CpuPowerDelivery, PowerSupplyElectronics], also: C.Airflow | C.Varying | C.Hum | C.LowTone);

        list.Add("converter-box-buzz", UnknownSound, Undetermined, C.Hum | C.HighTone, "Fierce buzzing that starts together with a long job for processor and card and never stops again. The recording is a small converter box.", s =>
        {
            s.Pc = Pcs.BigTower with { CpuFan = FanCurve.Fixed(600), GpuFan = FanCurve.Fixed(900), CaseFan = FanCurve.Fixed(550) };
            s.Mic = Microphone.Phone;
            s.Work.Idle(50).Do(new() { Seconds = 75, Cpu = 0.8, Gpu = 0.95, Unrest = 0.02 });
            var from = s.Work.Steps[0].Seconds;
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(20).Recorded("psu", PowerSupplyElectronics, 39, null, Steady(m.Cut("converter-box-buzz", 3, 78), RoomSounds.During((from, 999))));
        }, [PowerSupplyElectronics], [MainsHum], [PowerSupplyElectronics, GpuElectronics, CpuPowerDelivery], also: C.LowTone | C.Airflow | C.Varying | C.RegularClicks);

        list.Add("floppy-scratching", UnknownSound, Undetermined, C.RegularClicks, "A floppy drive scrapes over an old disk several times; the monitoring program does not know the drive.", s =>
        {
            s.Pc = Pcs.OldTower with { Drive = "SSD 250GB", CpuFan = FanCurve.Fixed(900), GpuFan = FanCurve.Fixed(1000) };
            s.Work.Office(40).Browse(45).Office(45).Idle(20);
            s.Room = Room.Bedroom;
            s.Distance = 0.35;
            s.Sensors = SensorPlan.Plain(s.Pc).WithoutDisk();
            s.QuietFans(20.5).Recorded("floppy", MechanicalContactOrResonance, 45, null, Steady(m.Cut("floppy-scratching", 1, 50), RoomSounds.During((13, 41), (62, 83), (105, 131))), new Place(0.35));
        }, [MechanicalContactOrResonance], [MechanicalContactOrResonance], [HardDisk, CaseFan, CpuFan, GpuFan], also: C.IrregularClicks | C.HighTone | C.Airflow | C.LowTone | C.Varying);

        return list.Drafts;
    }

    private static IReadOnlyList<Draft> Outside(Material m)
    {
        var list = new RecordedList(m, 861, EvidenceKind.Hybrid);

        list.Add("fridge-flat-strange", CaseGroup.Environment, External, C.Hum | C.HighTone, "A refrigerator with a whistling hum switches on and off in the next room; the PC works at other times.", s =>
        {
            s.Work.Office(40).Encode(22).Idle(42).Compute(24).Browse(40).Encode(20).Idle(26);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(20.5).Outside("fridge", 38, new Place(2.4), Steady(m.Cut("fridge-flat-strange", 8, 68), RoomSounds.During(0.4, (19, 77), (118, 181)))).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, MainsHum], also: C.LowTone | C.Airflow | C.Varying | C.IrregularClicks);

        list.Add("printer-in-office", CaseGroup.Environment, External, C.Varying, "The office printer prints four times while the PC only writes letters.", s =>
        {
            s.Pc = Pcs.Office;
            s.Mic = Microphone.Phone with { OpusKbps = 16 };
            s.Room = Room.Office;
            s.Work.Office(80).Encode(14).Office(90);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(21).Outside("printer", 50, new Place(2.2), c => Recordings.Events(c, m.Cut("printer-in-office")(), 28, 6, 49, 97, 136)).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, MechanicalContactOrResonance], also: C.LowTone | C.Airflow | C.HighTone | C.RegularClicks | C.IrregularClicks);

        list.Add("ventilator-bakery", CaseGroup.Environment, External, C.Airflow, "The ventilator of a bakery across the yard is switched by a clock; loads of the PC fall into its breaks as well as into its runs.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Room = Room.Living;
            s.Mic = Microphone.Phone;
            s.Quiet = 29;
            s.Work.Idle(30).Compute(24).Idle(34).Encode(24).Idle(30).Compute(22).Idle(34);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(2).Late(1.2);
            s.QuietFans(20.5).Outside("ventilator", 43, new Place(2.4), Steady(m.Cut("ventilator-bakery", 5, 22), RoomSounds.During(1.5, (15, 66), (92, 121), (151, 999)))).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, Airflow, UnspecifiedFan], also: C.LowTone | C.Varying);

        list.Add("fluorescent-light-ticking", CaseGroup.Environment, External, C.IrregularClicks, "A fluorescent light ticks whenever it is switched on; the PC stays in one state for most of the time.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Mic = Microphone.Desk;
            s.Room = Room.Empty;
            s.Work.Idle(70).Encode(24).Idle(80);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(21).Outside("light", 40, new Place(1.6), Steady(m.Cut("fluorescent-light-ticking", 2, 90), RoomSounds.During((8, 34), (52, 79), (108, 141))), clicks: true).Tag("noise:electronics");
        }, [], [EnvironmentOrExternal, MechanicalContactOrResonance], also: C.Airflow | C.RegularClicks | C.HighTone | C.Hum | C.Varying);

        list.Add("halogen-lamp-buzz", CaseGroup.Environment, External, C.HighTone, "A halogen lamp buzzes at its dimmer and is switched several times; the PC idles or computes in between.", s =>
        {
            s.Pc = Pcs.Small;
            s.Mic = Microphone.Phone;
            s.Work.Idle(64).Compute(28).Idle(84);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(20.5).Outside("lamp", 39, new Place(1.3), Steady(m.Cut("halogen-lamp-buzz", 2, 32), RoomSounds.During((10, 33), (47, 76), (111, 128), (145, 164)))).Tag("noise:electronics");
        }, [], [EnvironmentOrExternal, MainsHum], also: C.Hum | C.LowTone | C.Varying | C.Airflow | C.IrregularClicks);

        list.Add("typing-and-laptop-fan-1", CaseGroup.Environment, External, C.IrregularClicks, "Someone types on the laptop with short pauses; its fan can hardly be heard.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 100, CpuFan = new(1900, 2400, 62, 95) { Stops = true } };
            s.Mic = Microphone.Desk;
            s.Distance = 0.4;
            s.Work.Office(150);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.Outside("keyboard", 52, new Place(0.4), c =>
            {
                var x = Recordings.Splice(m.Cut("typing-and-laptop-fan-1")(), [(2, 12.6), (13, 17), (18, 31.5), (2, 9), (24, 31.5), (13.5, 16), (4, 12.6), (18, 27)]);
                return Recordings.Stretch(x, c.Pc.Seconds, c.R);
            }, clicks: true).Tag("noise:desk");
        }, [], [EnvironmentOrExternal, MechanicalContactOrResonance], also: C.Airflow | C.Varying | C.LowTone | C.RegularClicks);

        list.Add("air-conditioner-garage", CaseGroup.Environment, External, C.LowTone | C.Airflow, "An old air conditioner cools in intervals while the PC runs one even job.", s =>
        {
            s.Pc = Pcs.BigTower;
            s.Room = Room.Living;
            s.Mic = Microphone.Laptop;
            s.Work.Do(new() { Seconds = 210, Cpu = 0.35, Gpu = 0.3, Unrest = 0.02, Bursts = 0.03 });
            s.Sensors = SensorPlan.Plain(s.Pc).Every(5).Gap(80, 121);
            s.QuietFans(21.5).Outside("conditioner", 45, new Place(2.4), Steady(m.Cut("air-conditioner-garage"), RoomSounds.During(1, (23, 71), (104, 149), (178, 999)))).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, Airflow, UnspecifiedFan], also: C.HighTone | C.Hum | C.Varying);

        list.Add("airbrush-compressor", CaseGroup.Environment, External, C.LowTone | C.HighTone, "A hobby compressor in the same room starts for some seconds now and then to refill its tank.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Mic = Microphone.Headset with { OpusKbps = 24, SampleRate = 48000 };
            s.Work.Browse(45).Compute(24).Office(40).Encode(20).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(21.5).Outside("compressor", 50, new Place(1.9), c => Recordings.Events(c, m.Cut("airbrush-compressor")(), 8.6, 12, 31, 54, 74, 103, 139)).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, MechanicalContactOrResonance, Airflow, UnspecifiedFan], also: C.RegularClicks | C.Airflow | C.Hum | C.Varying | C.IrregularClicks);

        list.Add("typing-and-laptop-fan-3", CaseGroup.Environment, External, C.Varying, "A phone on the desk rings three times while nobody uses the PC.", s =>
        {
            s.Pc = Pcs.Mini;
            s.Mic = Microphone.Desk;
            s.Distance = 0.5;
            s.Work.Idle(120);
            s.Sensors = SensorPlan.Basic(s.Pc).With(s.Pc, Ch.CpuPower, Ch.CpuTemp);
            s.CpuFan(22, Parts.Blower(s, -17)).Outside("phone", 55, new Place(0.8), c => Recordings.Events(c, m.Cut("typing-and-laptop-fan-3", 7.3, 17.4)(), 10.1, 17, 52, 94)).Tag("noise:electronics");
        }, [], [EnvironmentOrExternal], also: C.LowTone | C.HighTone | C.Airflow | C.Hum);

        list.Add("table-fan-and-typing", CaseGroup.Environment, External, C.Airflow, "On a hot day a table fan next to the PC is switched on for a while again and again.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Mic = Microphone.Webcam;
            s.Work.Browse(50).Encode(24).Office(45).Compute(22).Idle(35);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(20.5).Outside("table fan", 43, new Place(1.2), Steady(m.Cut("table-fan-and-typing", 5.2, 12.2), RoomSounds.During(1.2, (14, 43), (61, 98), (131, 152)))).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, Airflow, UnspecifiedFan], also: C.LowTone | C.Varying | C.IrregularClicks | C.Hum);

        return list.Drafts;
    }
}
