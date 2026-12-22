using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Core.Analysis.NoiseSource;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>
/// Real recordings with invented readings that allow the source to be named. Where a recording stands in for a part of a PC that
/// it was not made of, the description says so.
/// </summary>
internal static class HybridPartCases
{
    private const C DiskAlso = C.Airflow | C.Hum | C.HighTone | C.Varying | C.RegularClicks;
    private static readonly Ch[] CardFan = [Ch.GpuFan, Ch.GpuFanPct];

    public static IEnumerable<Draft> All(Material m)
    {
        var list = new RecordedList(m, 801, EvidenceKind.Hybrid);

        // ---- hard disks --------------------------------------------------------------------------------------------------------
        list.Add(RecordedDisk.Id, MixedSources, Source, C.IrregularClicks | C.LowTone,
            "Four minutes next to an old office PC: the heads of its disk work in bursts, and the small fan runs up once for longer.", s =>
        {
            s.Pc = RecordedDisk.Compact;
            s.Mic = Microphone.Desk;
            RecordedDisk.Play(s, m, 46, false, false, (17, 257));
            s.Sensors = RecordedDisk.Readings(s.Pc);
        }, [HardDisk, CpuFan], [HardDisk, CpuFan, UnspecifiedFan], also: DiskAlso);

        list.Add(RecordedDisk.Id, SingleSource, Source, C.IrregularClicks, "The data disk scratches while files are searched; the solid state disk works at other times and makes no sound.", s =>
        {
            s.Pc = RecordedDisk.Compact with { Drive = "SSD 500GB", Drive2 = "HDD 3TB" };
            s.Mic = Microphone.Webcam;
            RecordedDisk.Play(s, m, 44, true, false, (49.5, 71), (74, 92), (200, 226), (226, 236), (112, 118), (26, 48));
            s.Sensors = RecordedDisk.Readings(s.Pc);
        }, [HardDisk, CpuFan], [HardDisk, CpuFan, UnspecifiedFan], also: DiskAlso | C.LowTone);

        list.Add(RecordedDisk.Id, PoorQuality, Source, C.IrregularClicks, "Phone recording from the other side of the room, strongly compressed; an index of all files is built in stretches.", s =>
        {
            s.Pc = RecordedDisk.Compact with { Drive = "HDD 2TB" };
            s.Mic = Microphone.Phone with { OpusKbps = 16 };
            s.Distance = 1.6;
            RecordedDisk.Play(s, m, 43, false, false, (53, 73), (74, 95), (203, 214), (26, 48), (177, 184), (237, 246), (72, 80), (152, 160));
            s.Sensors = SensorPlan.Plain(s.Pc).Without(CardFan).Every(2);
        }, [HardDisk, CpuFan], [HardDisk, UnspecifiedFan], also: DiskAlso | C.LowTone);

        list.Add(RecordedDisk.Id, SingleSource, Source, C.IrregularClicks | C.LowTone, "In a 60 Hz country the platters hum exactly like the mains, but the scratching over it moves with the activity.", s =>
        {
            // The even tone alone could be mains hum as well, so that name is no mistake here.
            s.Mains = 60;
            s.Pc = RecordedDisk.Compact with { Drive = "HDD 500GB" };
            s.Mic = Microphone.Desk;
            s.Room = Room.Bedroom;
            RecordedDisk.Play(s, m, 42, false, false, (142, 156), (26, 48), (206, 226), (72, 80), (55, 70), (86, 93), (240, 246), (156, 162));
            s.Sensors = SensorPlan.Plain(s.Pc).Without(CardFan);
        }, [HardDisk, CpuFan], [HardDisk, MainsHum, UnspecifiedFan], also: DiskAlso);

        list.Add(RecordedDisk.Id, SingleSource, Source, C.IrregularClicks, "Small home server that is checked by a slow monitoring program every five seconds; the nightly backup starts and stops.", s =>
        {
            // Another country with 60 Hz.
            s.Mains = 60;
            s.Pc = RecordedDisk.Compact with { Cpu = "Intel Celeron J4125", CpuMaxW = 16, CpuIdleW = 4, Drive = "HDD 6TB" };
            s.Mic = Microphone.Phone;
            s.Room = Room.Empty;
            RecordedDisk.Play(s, m, 45, false, false, (50, 72), (26, 48), (200, 226), (72, 96), (177, 200), (226, 236), (112, 119), (240, 246), (143, 149), (263, 274), (156, 177));
            s.Sensors = SensorPlan.Plain(s.Pc).Without(CardFan).Without(Ch.GpuPower, Ch.GpuTemp, Ch.GpuClock).Every(5).SinceLastTime();
        }, [HardDisk, CpuFan], [HardDisk, MainsHum, UnspecifiedFan], also: DiskAlso | C.LowTone);

        list.Add(RecordedDisk.Id + " library-study-room-2", PoorQuality, Source, C.IrregularClicks | C.Varying, "Disk of a PC in a reading room where people walk, put down books and talk at the same time.", s =>
        {
            s.Pc = RecordedDisk.Compact;
            s.Mic = Microphone.Headset;
            RecordedDisk.Play(s, m, 47, false, false, (26, 48), (52, 72), (73, 110), (199, 226), (226, 246));
            s.Outside("people", 41, new Place(2.5), c => Recordings.Stretch(m.Cut("library-study-room-2", 2, 142)(), c.Pc.Seconds, c.R)).Tag("noise:voices");
            s.Sensors = RecordedDisk.Readings(s.Pc);
        }, [HardDisk, CpuFan], [HardDisk, CpuFan, UnspecifiedFan], also: C.Airflow | C.LowTone | C.Hum | C.HighTone | C.RegularClicks);

        list.Add(RecordedDisk.Id, SingleSource, Source, C.IrregularClicks, "Guided test for periodic noises on a PC whose disk scratches without any rhythm.", s =>
        {
            s.Mains = 60;
            s.Pc = RecordedDisk.Compact with { Drive = "HDD 1TB 7200" };
            s.Work.Guided("periodic", 1, ("steady", 90, w => w.Office(60)));
            RecordedDisk.Play(s, m, 46, false, true, (55, 72), (72, 93), (203, 226), (226, 236), (177, 190), (26, 48));
            s.Sensors = RecordedDisk.Readings(s.Pc).Every(0.5);
        }, [HardDisk, CpuFan], [HardDisk, CpuFan, MainsHum, UnspecifiedFan], also: DiskAlso | C.LowTone);

        list.Add(RecordedDisk.Id, PoorQuality, Source, C.IrregularClicks, "The readings arrive more than a second late and are missing for a while; the disk works on regardless.", s =>
        {
            s.Pc = RecordedDisk.Compact with { Drive = "HDD 4TB" };
            s.Mic = Microphone.Webcam with { AutoGainDb = -30, MaxGainDb = 16 };
            RecordedDisk.Play(s, m, 45, false, false, (200, 246), (246, 262), (50, 72), (72, 94), (142, 160));
            s.Sensors = RecordedDisk.Readings(s.Pc).Late(1.3).Gap(64, 81);
        }, [HardDisk, CpuFan], [HardDisk, CpuFan, UnspecifiedFan], also: DiskAlso | C.LowTone);

        list.Add(RecordedDisk.Id + " server-supermicro", MixedSources, Source, C.LowTone | C.IrregularClicks, "Rack server in the study: its case fan howls under load, its disk scratches whenever files are written.", s =>
        {
            s.Pc = RecordedDisk.Compact with { Cpu = "Intel Xeon E-2236", CpuMaxW = 88, Board = "X11", Drive = "HDD 4TB", CaseFan = new(3400, 5400, 44, 72) { UpRate = 9, DownRate = 6 } };
            s.Mic = Microphone.Desk;
            s.Distance = 1.1;
            // The processor works on its own schedule here, so the fan and the disk go different ways.
            s.Work.Idle(26).Encode(32).Idle(38).Compile(30).Idle(34);
            RecordedDisk.Play(s, m, 50, false, true, (52, 72), (72, 80), (203, 214), (26, 48), (214, 226), (226, 236), (81, 93), (240, 246), (142, 160), (110, 134), (50, 72));
            s.RecordedRotor("case-fan", CaseFan, 47, m.Cut("server-supermicro", 1, 31), Ch.CaseFan, 5000);
            s.Sensors = SensorPlan.Desktop(s.Pc).Without(CardFan).Without(Ch.CpuFan);
        }, [HardDisk, CaseFan, CpuFan], [HardDisk, CaseFan, UnspecifiedFan], also: C.Airflow | C.Hum | C.HighTone | C.Varying | C.RegularClicks);

        list.Add("disk-ipod-dead", SingleSource, Source, C.RegularClicks, "Dying disk of an old laptop: at every access the heads hit the stop again and again until the disk gives up. "
            + "The recording is a 1.8 inch disk from a music player.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { Drive = "HDD 320GB 1.8\"", BatteryStart = 100, CpuFan = new(2100, 3000, 66, 95) { Stops = true } };
            s.Mic = Microphone.Phone;
            s.Distance = 0.4;
            double[] tries = [14, 52, 98, 131];
            s.Work.Office(60).Encode(16).Office(60).Idle(26);
            s.Sensors = SensorPlan.Laptop(s.Pc).Without(Ch.DiskMb);
            s.Change(Ch.Disk, (t, v) => tries.Any(a => t > a && t < a + 20) ? 100 : Math.Min(v, 2));
            s.Recorded("disk", HardDisk, 44, Ch.Disk, c => Recordings.Events(c, m.Cut("disk-ipod-dead")(), 21, tries), new Place(0.4, 1), clicks: true);
        }, [HardDisk], [HardDisk], also: C.IrregularClicks | C.HighTone | C.Varying | C.Airflow);

        list.Add("disk-ipod-dead", SingleSource, Source, C.RegularClicks, "An external disk that no longer reads: short salvos of clicks whenever the file manager asks for it, while the system disk works silently. "
            + "The recording is a 1.8 inch disk from a music player.", s =>
        {
            s.Pc = Pcs.TwoDisks with { Drive2 = "USB HDD 1TB" };
            double[] tries = [11, 33, 47, 78, 104, 121, 152];
            s.Work.Browse(30).Scan(18).Idle(26).Scan(16).Office(30).Encode(18).Idle(28);
            s.Sensors = SensorPlan.Plain(s.Pc).Without(Ch.Disk2Mb);
            s.Change(Ch.Disk2, (t, _) => tries.Any(a => t > a && t < a + 8.5) ? 100 : 0);
            s.QuietFans(21).Recorded("disk", HardDisk, 45, Ch.Disk2, c => Recordings.Events(c, m.Cut("disk-ipod-dead", 3, 12)(), 9, tries), new Place(0.6), clicks: true);
        }, [HardDisk], [HardDisk], also: C.IrregularClicks | C.HighTone | C.Varying | C.Airflow | C.LowTone);

        list.Add("disk-external-turned", SingleSource, Source, C.HighTone | C.Varying, "The backup disk is put to sleep and woken again by the next access; its bright whine runs down, stops and runs up. "
            + "In the recording the disk was moved, so the whine swells.", s =>
        {
            s.Pc = Pcs.TwoDisks with { Drive2 = "HDD 750GB 5400" };
            s.Room = Room.Bedroom;
            s.Mic = Microphone.Desk;
            var pauses = new List<(double, double)>();
            for (var k = 0; k < 4; k++)
            {
                s.Work.Do(new() { Seconds = 26, Cpu = 0.05, Disk2 = 0.6 });
                var down = s.Work.Seconds + 2;
                if (k == 1) s.Work.Encode(16);
                s.Work.Do(new() { Seconds = 27, Cpu = 0.05 });
                pauses.Add((down, s.Work.Seconds));
            }
            s.Work.Do(new() { Seconds = 18, Cpu = 0.05, Disk2 = 0.6 });
            var sleep = DiskSound.Sleep([.. pauses]);
            s.Change(Ch.Spin2, sleep);
            // While the disk runs up it is busy.
            s.Change(Ch.Disk2, (t, v) => pauses.Any(p => t > p.Item2 && t < p.Item2 + 7) ? 100 : pauses.Any(p => t > p.Item1 && t <= p.Item2) ? 0 : v);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(20).Recorded("disk", HardDisk, 40, Ch.Disk2, c => Recordings.Turn(m.Cut("disk-external-turned", 2, 60)(), c, i => c.Pc[Ch.Spin2].Tick(i), 4), new Place(0.6, 2));
        }, [HardDisk], [HardDisk], also: C.Airflow | C.LowTone | C.IrregularClicks | C.RegularClicks | C.Hum);

        list.Add("disk-external-turned", SingleSource, Source, C.HighTone | C.Varying, "USB disk that only gets power while the synchronisation runs; heard by the microphone of the laptop next to it. "
            + "In the recording the disk was moved, so the whine swells.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { Drive = "SSD 256GB", Drive2 = "USB HDD 500GB", BatteryStart = 100, CpuFan = new(2100, 3000, 66, 95) { Stops = true } };
            s.Mic = Microphone.Laptop with { AutoGainDb = -34, MaxGainDb = 14 };
            s.Distance = 0.4;
            var runs = new List<(double From, double Until)>();
            for (var k = 0; k < 4; k++)
            {
                if (k == 2) s.Work.Encode(14);
                s.Work.Office(16);
                var from = s.Work.Seconds;
                s.Work.Do(new() { Seconds = 21, Cpu = 0.09, Disk2 = 0.95, Sequential = true });
                runs.Add((from, s.Work.Seconds));
            }
            s.Work.Office(14);
            s.Change(Ch.Spin2, (t, _) => runs.Max(r => Math.Clamp(Math.Min((t - r.From) / 2.5, 1 - (t - r.Until) / 6), 0, 1)));
            s.Change(Ch.Disk2, (t, _) => runs.Any(r => t > r.From && t < r.Until) ? 96 : 0);
            s.Sensors = SensorPlan.Laptop(s.Pc).With(s.Pc, Ch.Disk2, Ch.Disk2Mb).Every(2);
            s.Recorded("disk", HardDisk, 43, Ch.Disk2, c => Recordings.Turn(m.Cut("disk-external-turned", 2, 66)(), c, i => c.Pc[Ch.Spin2].Tick(i), 4), new Place(0.4));
        }, [HardDisk], [HardDisk], also: C.Airflow | C.LowTone | C.IrregularClicks | C.RegularClicks | C.Hum);

        // ---- fans --------------------------------------------------------------------------------------------------------------
        list.Add("server-supermicro", SingleSource, Source, C.LowTone | C.Airflow, "Flat rack server without a fan of its own on the processor: the case fan answers every load with a howl.", s =>
        {
            s.Pc = Pcs.Workstation with { Board = "Supermicro X12", CpuFan = FanCurve.Fixed(0), GpuFan = FanCurve.Fixed(0), CaseFan = new(3300, 5900, 44, 78) { UpRate = 9, DownRate = 5 } };
            s.Distance = 1;
            s.Work.Idle(25).Encode(36).Idle(38).Compute(18).Compile(34).Idle(32);
            s.Sensors = SensorPlan.Desktop(s.Pc).Without(CardFan).Without(Ch.CpuFan);
            s.RecordedRotor("case-fan", CaseFan, 53, m.Cut("server-supermicro", 1, 31), Ch.CaseFan, 5000);
        }, [CaseFan], [CaseFan, UnspecifiedFan], also: C.HighTone | C.Varying);

        list.Add("laptop-fan-worn-out", SingleSource, Source, C.Airflow, "Worn-out blower of a laptop that reports its speed; it rushes after every longer job.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 100, CpuFan = new(2300, 4700, 50, 84) { UpRate = 9, DownRate = 5 } };
            s.Mic = Microphone.Phone;
            s.Distance = 0.5;
            s.Work.Office(26).Encode(34).Idle(34).Compile(32).Browse(34).Encode(28).Idle(28);
            s.Sensors = SensorPlan.Laptop(s.Pc).With(s.Pc, Ch.CpuFan);
            s.RecordedRotor("cpu-fan", CpuFan, 45, m.Cut("laptop-fan-worn-out", 3, 100), Ch.CpuFan, 3900);
        }, [CpuFan], [CpuFan, UnspecifiedFan], also: C.LowTone | C.HighTone | C.RegularClicks | C.Varying);

        list.Add("computer-rack-bearing library-study-room-2", SingleSource, Source, C.Airflow, "Bright hiss of a card whose fan bearing is failing, while people move about in the room; the card computes three times, the processor once.", s =>
        {
            s.Pc = Pcs.Workstation with { GpuFan = new(1300, 2900, 46, 72) { UpRate = 8, DownRate = 4 }, CpuFan = new(700, 1000, 46, 90), CaseFan = FanCurve.Fixed(650) };
            s.Work.Idle(22).Compute(36).Idle(40).Encode(24).Compute(34).Idle(38).Compute(30).Idle(24);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.RecordedRotor("gpu-fan", GpuFan, 47, m.Cut("computer-rack-bearing", 4, 115), Ch.GpuFan, 2500);
            s.CpuFan(22, Parts.Soft(s)).CaseFan(20, Parts.Soft(s));
            s.Outside("people", 37, new Place(2.5), c => Recordings.Stretch(m.Cut("library-study-room-2", 2, 142)(), c.Pc.Seconds, c.R)).Tag("noise:voices");
        }, [GpuFan], [GpuFan, UnspecifiedFan], also: C.LowTone | C.HighTone | C.Varying | C.IrregularClicks);

        list.Add("cooling-cabinet-rattling", SingleSource, Source, C.LowTone | C.Airflow, "Rough drone of a worn case fan that follows the temperature of the processor, heard through a headset.", s =>
        {
            s.Pc = Pcs.OldTower with { CaseFan = new(1100, 2100, 46, 78) { UpRate = 8, DownRate = 5 }, CpuFan = FanCurve.Fixed(900), GpuFan = FanCurve.Fixed(1000) };
            s.Mic = Microphone.Headset;
            s.Work.Idle(26).Encode(34).Idle(38).Compute(20).Compile(32).Idle(36);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(2);
            s.RecordedRotor("case-fan", CaseFan, 47, m.Cut("cooling-cabinet-rattling", 125, 232), Ch.CaseFan, 1980);
        }, [CaseFan], [CaseFan, UnspecifiedFan], also: C.HighTone | C.Varying | C.Hum | C.RegularClicks | C.IrregularClicks);

        list.Add("server-room-fans", SingleSource, Source, C.Airflow | C.LowTone, "Storage server with a wall of equal fans on one controller, played from a recording of a whole room of servers.", s =>
        {
            s.Pc = Pcs.Workstation with { Board = "EPYCD8", CpuFan = FanCurve.Fixed(0), GpuFan = FanCurve.Fixed(0), CaseFan = new(2600, 5200, 45, 80) { UpRate = 7, DownRate = 4 } };
            s.Room = Room.Empty;
            s.Mic = Microphone.Phone;
            s.Distance = 1.8;
            s.Work.Idle(28).Compile(40).Idle(42).Encode(38).Compute(18).Idle(40);
            s.Sensors = SensorPlan.Desktop(s.Pc).Without(CardFan).Without(Ch.CpuFan).Every(3);
            s.RecordedRotor("case-fan", CaseFan, 51, m.Cut("server-room-fans", 4, 84), Ch.CaseFan, 4200);
        }, [CaseFan], [CaseFan, UnspecifiedFan], also: C.HighTone | C.Varying);

        list.Add("industrial-fan-ok", SingleSource, Source, C.Airflow, "Cooler of the processor that rushes under load. A small industrial fan stands in for it.", s =>
        {
            s.Pc = Pcs.AmdTower with { CpuFan = new(900, 1950, 52, 80) { UpRate = 8, DownRate = 4 }, GpuFan = FanCurve.Fixed(800), CaseFan = FanCurve.Fixed(700) };
            s.Work.Browse(24).Encode(36).Idle(36).Compute(24).Compile(34).Office(36);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Sensors.Late(1);
            s.RecordedRotor("cpu-fan", CpuFan, 45, m.Cut("industrial-fan-ok"), Ch.CpuFan, 1700).CaseFan(20, Parts.Soft(s));
        }, [CpuFan], [CpuFan, UnspecifiedFan], also: C.LowTone | C.HighTone | C.Varying);

        list.Add("industrial-fan-fault-1", PoorQuality, Source, C.LowTone | C.Airflow, "Humming card fan in a compressed phone recording; games and pauses in turn. A small industrial fan with a fault stands in for it.", s =>
        {
            s.Pc = Pcs.Tower with { GpuFan = new(1050, 2400, 48, 66) { UpRate = 8, DownRate = 4 }, CpuFan = new(720, 1000, 50, 85) };
            s.Mic = Microphone.Phone with { OpusKbps = 32 };
            s.Work.Idle(22).Game(38, 110).Idle(38).Game(36, 105).Idle(20).Encode(20).Idle(20);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.RecordedRotor("gpu-fan", GpuFan, 46, m.Cut("industrial-fan-fault-1"), Ch.GpuFan, 2100).CpuFan(20, Parts.Soft(s));
        }, [GpuFan], [GpuFan, UnspecifiedFan], also: C.HighTone | C.Hum | C.Varying);

        list.Add("industrial-fan-fault-3", SingleSource, Source, C.Airflow, "Fan of a digital power supply that reports its speed; it stands still until the PC draws much power. A small industrial fan stands in for it.", s =>
        {
            s.Pc = Pcs.BigTower with { PsuFan = new(700, 1900, 330, 640) { Stops = true }, CpuFan = new(560, 800, 50, 92), GpuFan = FanCurve.Fixed(900), CaseFan = FanCurve.Fixed(550) };
            Step all = new() { Seconds = 34, Cpu = 0.55, Gpu = 0.9, Fps = 100, Unrest = 0.03 };
            s.Work.Idle(22).Do(all).Idle(40).Encode(26).Do(all).Idle(36).Do(all).Idle(26);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.PsuFan);
            s.RecordedRotor("psu-fan", PowerSupplyFan, 44, m.Cut("industrial-fan-fault-3"), Ch.PsuFan, 1600).QuietFans(20);
        }, [PowerSupplyFan], [PowerSupplyFan, UnspecifiedFan], also: C.LowTone | C.HighTone | C.Varying | C.Hum);

        list.Add("small-fan-three-speeds", SingleSource, Source, C.LowTone, "Deep even tone of a large slow case fan that is driven a little faster under load. A small room fan stands in for it.", s =>
        {
            s.Pc = Pcs.Tower with { CaseFan = new(700, 1150, 44, 66) { UpRate = 10, DownRate = 6 }, CpuFan = FanCurve.Fixed(750), GpuFan = FanCurve.Fixed(900) };
            s.Mic = Microphone.Desk;
            s.Work.Idle(24).Encode(34).Idle(34).Compute(20).Compile(30).Idle(32);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.RecordedRotor("case-fan", CaseFan, 36, m.Cut("small-fan-three-speeds", 19, 28.4), Ch.CaseFan, 950);
        }, [CaseFan], [CaseFan, UnspecifiedFan], also: C.Airflow | C.HighTone | C.Hum | C.Varying);

        // ---- pumps ---------------------------------------------------------------------------------------------------------------
        list.Add("industrial-pump-2", SingleSource, Source, C.HighTone | C.LowTone, "Whining pump of a water cooling that is turned up and down with the temperature. A small industrial water pump stands in for it.", s =>
        {
            s.Pc = Pcs.WaterCooled with { Pump = new(1700, 2850, 44, 70) { UpRate = 12, DownRate = 6 }, CpuFan = FanCurve.Fixed(700), GpuFan = FanCurve.Fixed(900), CaseFan = FanCurve.Fixed(550) };
            s.Mic = Microphone.Desk;
            s.Work.Idle(25).Encode(30).Idle(36).Compute(26).Compile(32).Idle(34);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Sensors.Every(0.5);
            s.RecordedRotor("pump", Pump, 40, m.Cut("industrial-pump-2"), Ch.Pump, 2700, 4).QuietFans(20);
        }, [Pump], [Pump], also: C.Airflow | C.Varying);

        list.Add("industrial-pump-fault-2", SingleSource, Source, C.HighTone, "The user tries several speeds of the pump by hand; the whistle follows each step, whatever the PC does. "
            + "A small industrial water pump with a fault stands in for it.", s =>
        {
            s.Pc = Pcs.WaterCooled with { CpuFan = new(600, 850, 50, 90), GpuFan = FanCurve.Fixed(900), CaseFan = FanCurve.Fixed(550) };
            s.Room = Room.Bedroom;
            s.Mic = Microphone.Phone;
            s.Work.Browse(50).Encode(20).Idle(45).Compute(20).Browse(45);
            s.Change(Ch.Pump, (t, _) => t < 28 ? 1800 : t < 58 ? 2600 : t < 85 ? 2000 : t < 118 ? 2850 : t < 146 ? 1700 : 2400);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.RecordedRotor("pump", Pump, 40, m.Cut("industrial-pump-fault-2"), Ch.Pump, 2600, 4).QuietFans(20);
        }, [Pump], [Pump], also: C.Airflow | C.LowTone | C.IrregularClicks | C.Varying);

        list.Add("industrial-pump-fault-1", PoorQuality, Source, C.LowTone | C.Airflow, "Grumbling pump over a wireless headset; the pump runs faster while the processor is hot. A small industrial water pump with a fault stands in for it.", s =>
        {
            s.Pc = Pcs.WaterCooled with { Pump = new(1900, 3000, 46, 72) { UpRate = 12, DownRate = 6 }, CpuFan = FanCurve.Fixed(700), GpuFan = FanCurve.Fixed(900), CaseFan = FanCurve.Fixed(550) };
            s.Mic = Microphone.Wireless;
            s.Work.Idle(26).Encode(34).Idle(38).Compute(22).Encode(32).Idle(36);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(2);
            s.Sensors.Gap(70, 88);
            s.RecordedRotor("pump", Pump, 45, m.Cut("industrial-pump-fault-1"), Ch.Pump, 2700, 4);
        }, [Pump], [Pump], also: C.HighTone | C.Varying);

        // ---- chargers --------------------------------------------------------------------------------------------------------------
        C chargerAlso = C.Hum | C.HighTone | C.LowTone | C.Varying;
        Func<Ctx, float[]> Plugged(string id, double from, double until) => c =>
            Recordings.Follow(Recordings.Stretch(m.Cut(id, from, until)(), c.Pc.Seconds, c.R), i => c.Pc[Ch.Ac].Tick(i));

        list.Add("phone-charging-1", SingleSource, Source, C.Airflow, "Guided charger test: with the charger plugged in there is a fine hiss with a hum below it, on battery there is silence. "
            + "A phone charger at work stands in for that of a laptop.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 48, CpuFan = new(1900, 2500, 66, 95) { Stops = true } };
            s.Mic = Microphone.Desk;
            s.Room = Room.Bedroom;
            s.Distance = 0.4;
            s.Work.Guided("charger", 3, ("ac-off", 25, w => w.Plug(false).Idle(14)), ("ac-on", 25, w => w.Plug(true).Idle(14)));
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.Recorded("charger", ChargerOrAdapter, 35, Ch.Ac, Plugged("phone-charging-1", 1, 59), new Place(0.35));
        }, [ChargerOrAdapter], [ChargerOrAdapter, MainsHum], also: chargerAlso);

        list.Add("phone-charging-2", SingleSource, Source, C.Airflow, "The charger is pulled and plugged in again several times during a video. A phone charger at work stands in for that of a laptop.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 60, CpuFan = new(1900, 2500, 66, 95) { Stops = true } };
            s.Mic = Microphone.Phone;
            s.Distance = 0.4;
            s.Work.Video(22).Plug(false).Video(20).Plug(true).Video(24).Plug(false).Video(18).Plug(true).Encode(14).Video(16).Plug(false).Encode(12).Video(14).Plug(true).Video(18);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.Sensors.Every(0.5);
            s.Recorded("charger", ChargerOrAdapter, 36, Ch.Ac, Plugged("phone-charging-2", 1, 64), new Place(0.3));
        }, [ChargerOrAdapter], [ChargerOrAdapter, MainsHum], also: chargerAlso);

        list.Add("converter-box-buzz", SingleSource, Source, C.Hum | C.HighTone, "The power adapter on the floor buzzes fiercely whenever it is connected. The recording is a small converter box.", s =>
        {
            s.Pc = Pcs.LaptopGaming with { BatteryStart = 58, CpuFan = new(1900, 2600, 60, 95), GpuFan = new(1900, 2400, 60, 95) };
            s.Mic = Microphone.Laptop with { AutoGainDb = -34, MaxGainDb = 14 };
            s.Distance = 0.35;
            s.Work.Office(20).Plug(false).Office(22).Plug(true).Browse(18).Encode(12).Plug(false).Idle(20).Plug(true).Office(24).Plug(false).Encode(12).Office(16).Plug(true).Browse(18);
            s.Sensors = SensorPlan.Laptop(s.Pc, graphics: true);
            s.Recorded("charger", ChargerOrAdapter, 38, Ch.Ac, Plugged("converter-box-buzz", 3, 76), new Place(1.1));
        }, [ChargerOrAdapter], [ChargerOrAdapter, MainsHum], also: C.LowTone | C.Airflow | C.Varying | C.RegularClicks);

        // ---- electronics ------------------------------------------------------------------------------------------------------------
        list.Add("halogen-lamp-buzz", SingleSource, Source, C.HighTone, "Shrill buzz of a power supply under load, no matter whether the processor or the card draws the power. "
            + "The recording is a halogen lamp that buzzes at twice the mains frequency like a badly potted supply.", s =>
        {
            s.Pc = Pcs.BigTower with { CpuFan = FanCurve.Fixed(600), GpuFan = FanCurve.Fixed(900), CaseFan = FanCurve.Fixed(550), CpuMaxW = 260, GpuMaxW = 290 };
            s.Work.Idle(18).Encode(20).Idle(18).Compute(22).Idle(16).Do(new() { Seconds = 20, Cpu = 0.95, Gpu = 0.95 }).Idle(20).Compute(18).Idle(14).Encode(20).Idle(16);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.SystemPower);
            s.QuietFans(20).Recorded("psu", PowerSupplyElectronics, 38, Ch.SystemPower, c =>
                Recordings.Follow(Recordings.Stretch(Recordings.WithoutRumble(m.Cut("halogen-lamp-buzz", 2, 32)(), 400), c.Pc.Seconds, c.R), i => Math.Min(1, 1.3 * Scene.Share(c, Ch.SystemPower, i, 110, 380))));
        }, [PowerSupplyElectronics], [PowerSupplyElectronics, MainsHum], also: C.Hum | C.LowTone | C.Varying | C.Airflow | C.IrregularClicks);

        list.Add("transformer-alley", SingleSource, Source, C.Hum | C.LowTone, "The hum of the power supply grows with the total power, no matter which part draws it. The recording is a transformer in a street.", s =>
        {
            s.Pc = Pcs.BigTower with { CpuFan = FanCurve.Fixed(600), GpuFan = FanCurve.Fixed(900), CaseFan = FanCurve.Fixed(550), CpuMaxW = 270, GpuMaxW = 280 };
            s.Mic = Microphone.Desk;
            s.Work.Idle(20).Compute(22).Idle(18).Encode(20).Idle(20).Encode(18).Do(new() { Seconds = 18, Cpu = 0.95, Gpu = 0.95 }).Idle(18).Compute(20).Idle(18);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.SystemPower).Every(2);
            s.QuietFans(20).Recorded("psu", PowerSupplyElectronics, 39, Ch.SystemPower, c =>
                Recordings.Follow(Recordings.Stretch(m.Cut("transformer-alley", 5, 88)(), c.Pc.Seconds, c.R), i => 0.12 + 0.88 * Math.Min(1, Scene.Share(c, Ch.SystemPower, i, 110, 420))));
        }, [PowerSupplyElectronics], [PowerSupplyElectronics, MainsHum], also: C.HighTone | C.Airflow | C.Varying);

        // Lines 60 Hz apart are what coils do at 60 pictures per second; in a 50 Hz country they cannot come from the mains.
        const string coils = "The recording is a buzzing electric device in a 60 Hz country, without the noise of the street.";
        Func<Ctx, float[]> Drawing(double from, double until, double fullW) => c => Recordings.Follow(
            Recordings.Stretch(Recordings.WithoutRumble(m.Cut("transformer-street-60hz", from, until)(), 1500), c.Pc.Seconds, c.R), i => Math.Min(1, 1.2 * Scene.Share(c, Ch.GpuPower, i, 25, fullW)));

        list.Add("transformer-street-60hz", SingleSource, Source, C.HighTone, "Card that squeals in games with the picture rate fixed at 60; lines 60 Hz apart in a 50 Hz country. " + coils, s =>
        {
            s.Pc = Pcs.Tower with { GpuFan = new(1050, 1350, 50, 78), CpuFan = new(720, 950, 45, 85) };
            s.Work.Idle(20).Capped(26, 60, 0.7).Idle(20).Encode(18).Idle(12).Capped(28, 60, 0.75).Browse(22).Capped(24, 60, 0.65).Idle(18);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.QuietFans(19.5).Recorded("gpu", GpuElectronics, 33, Ch.GpuPower, Drawing(43, 86, 110));
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.Varying | C.Hum | C.LowTone);

        list.Add("transformer-street-60hz", PoorQuality, Source, C.HighTone, "Guided graphics card test on a card that squeals at 60 pictures per second, recorded by a phone and compressed; no reading of the picture rate. " + coils, s =>
        {
            s.Pc = Pcs.AmdTower with { GpuFan = FanCurve.Fixed(850), CpuFan = new(780, 950, 50, 88) };
            s.Mic = Microphone.Phone with { OpusKbps = 24 };
            s.Work.Guided("gpu", 2, ("idle", 30, w => w.Idle(18)), ("uncapped", 45, w => w.Capped(28, 60, 0.95)), ("capped", 45, w => w.Capped(28, 60, 0.4)));
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.QuietFans(18).Recorded("gpu", GpuElectronics, 34, Ch.GpuPower, Drawing(160, 200, 270));
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.Varying | C.Hum | C.LowTone);

        return list.Drafts;
    }
}
