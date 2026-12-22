using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Core.Analysis.NoiseSource;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>Hard disks whose activity is known, so that head movements or the platters can be matched with it.</summary>
internal static class DiskCases
{
    public static IEnumerable<Draft> All()
    {
        var list = new CaseList(301);

        list.Add(SingleSource, Source, C.IrregularClicks, "A virus scan runs in stretches; the heads of the desktop disk rattle exactly then.", s =>
        {
            s.Pc = Pcs.OldTower;
            s.Work.Idle(18).Scan(24).Idle(16).Scan(20, 0.7).Encode(20).Scan(26).Browse(18).Scan(16).Idle(14);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Disk(41, new DiskSound { Rpm = 7200, SpindleDb = -22 }).QuietFans(21.5);
        }, [HardDisk], [HardDisk], also: C.Airflow | C.LowTone | C.Varying | C.RegularClicks);

        list.Add(SingleSource, Source, C.IrregularClicks, "Slow data disk next to a solid state disk: only the work on the second disk can be heard, not the busy system disk.", s =>
        {
            s.Pc = Pcs.TwoDisks;
            s.Mic = Microphone.Phone;
            s.Work.Idle(15).Scan(20).Do(new() { Seconds = 22, Cpu = 0.1, Disk2 = 0.8 }).Idle(16).Do(new() { Seconds = 24, Cpu = 0.12, Disk = 0.1, Disk2 = 0.9 }).Scan(22)
                .Do(new() { Seconds = 18, Cpu = 0.08, Disk2 = 0.75 }).Browse(16).Do(new() { Seconds = 20, Cpu = 0.1, Disk2 = 0.85 }).Idle(12);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Disk(32, new DiskSound { Rpm = 5400, SpindleDb = -24, HissDb = -24 }, second: true).QuietFans(20.5);
        }, [HardDisk], [HardDisk], also: C.Airflow | C.LowTone | C.Varying | C.RegularClicks);

        list.Add(SingleSource, Source, C.IrregularClicks, "Energy-saving disk that parks its heads after a few idle seconds, wakes up and parks again; silent while it copies.", s =>
        {
            s.Pc = Pcs.OldTower with { Drive = "HDD 1TB" };
            s.Mic = Microphone.Desk;
            s.Distance = 0.5;
            s.Room = Room.Bedroom;
            s.Work.Idle(38).Copy(24).Idle(40).Copy(22).Idle(36).Copy(20).Idle(32);
            s.Change(Ch.Seeks, (t, v) => v > 20 ? 0 : v);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Disk(39, new DiskSound { Rpm = 5400, SpindleDb = -26, HissDb = -28, SeekDb = -20, ParkEvery = 4, ParkDb = 5 }).QuietFans(19.5);
        }, [HardDisk], [HardDisk], also: C.RegularClicks | C.Airflow | C.LowTone);

        list.Add(SingleSource, Source, C.IrregularClicks | C.LowTone, "In a 60 Hz country the platters turn 120 times per second like mains hum, but the scratching follows the activity.", s =>
        {
            // The even tone alone could be mains hum as well, so that name is no mistake here.
            s.Mains = 60;
            s.Pc = Pcs.OldTower with { CpuFan = FanCurve.Fixed(850), GpuFan = FanCurve.Fixed(1000) };
            s.Work.Idle(20).Scan(26, 0.9).Idle(20).Scan(22, 0.6).Idle(15).Encode(18).Scan(28, 0.85).Idle(18);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(2);
            s.Disk(37, new DiskSound { Rpm = 7200, SpindleDb = -7, Rolloff = 9, Cage = [(121, 9, 8)] }).QuietFans(20.5);
        }, [HardDisk], [HardDisk, MainsHum], also: C.Hum | C.Airflow | C.Varying | C.RegularClicks);

        list.Add(SingleSource, Source, C.IrregularClicks | C.HighTone, "Fast server disk with a singing bearing; loud, dry clatter at each database run.", s =>
        {
            s.Pc = Pcs.Workstation with { Drive = "SAS HDD 300GB 10K" };
            s.Room = Room.Empty;
            s.Mic = Microphone.Phone;
            s.Distance = 1.1;
            s.Work.Idle(14).Scan(18, 0.95).Idle(14).Compute(18).Scan(22, 0.95).Idle(12).Scan(16, 0.9).Compile(18).Scan(20, 0.9).Idle(12);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Disk(43, new DiskSound { Rpm = 10000, SpindleDb = -14, Rolloff = 3, HissDb = -14 }).QuietFans(23.5);
        }, [HardDisk], [HardDisk], also: C.LowTone | C.Airflow | C.Varying | C.RegularClicks);

        list.Add(SingleSource, Source, C.IrregularClicks, "The PC stands under the desk far from the laptop that records; the disk can just be made out.", s =>
        {
            s.Pc = Pcs.OldTower;
            s.Room = Room.Living;
            s.Mic = Microphone.Laptop with { NoiseDba = 27 };
            s.Distance = 1.8;
            s.Work.Idle(20).Scan(30, 0.95).Idle(25).Scan(28, 0.95).Office(22).Scan(32, 0.95).Idle(24);
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.Disk(36, new DiskSound { Rpm = 7200, SpindleDb = -26 }).QuietFans(21.5);
        }, [HardDisk], [HardDisk], also: C.Airflow | C.Varying | C.RegularClicks | C.LowTone);

        list.Add(SingleSource, Source, C.IrregularClicks, "Small disk in an old laptop, recorded by the laptop itself; start of programs, then quiet reading.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { Drive = "HDD 500GB 2.5\"", BatteryStart = 100, CpuFan = new(2100, 3000, 62, 95) { Stops = true } };
            s.Mic = Microphone.Laptop;
            s.Distance = 0.25;
            s.Work.Idle(16).Loading(14).Idle(18).Scan(20, 0.8).Office(20).Loading(16).Idle(16).Scan(18, 0.9).Encode(14).Idle(12).Loading(15).Idle(14);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.Disk(40, new DiskSound { Rpm = 5400, SpindleDb = -20, SeekDb = 0 }).CpuFan(25, Parts.Blower(s, -17));
        }, [HardDisk], [HardDisk], also: C.Airflow | C.LowTone | C.Varying | C.RegularClicks);

        list.Add(SingleSource, Source, C.LowTone, "The data disk goes to sleep and is woken by its next access: humming that fades out, a click, then the run-up.", s =>
        {
            s.Pc = Pcs.TwoDisks;
            s.Room = Room.Bedroom;
            s.Distance = 0.5;
            Step Access(double seconds) => new() { Seconds = seconds, Cpu = 0.05, Disk2 = 0.45 };
            var pauses = new List<(double, double)>();
            for (var k = 0; k < 4; k++)
            {
                s.Work.Do(Access(24));
                var down = s.Work.Seconds + 3;
                s.Work.Do(new() { Seconds = 38, Cpu = 0.05 });
                pauses.Add((down, s.Work.Seconds));
            }
            s.Work.Do(Access(22));
            var sleep = DiskSound.Sleep([.. pauses]);
            s.Change(Ch.Spin2, sleep);
            // While the disk runs up it is busy, but the heads do not move yet.
            s.Change(Ch.Seeks2, (t, v) => sleep(t, 1) < 1 ? 0 : v);
            s.Change(Ch.Disk2, (t, v) => pauses.Any(p => t > p.Item2 && t < p.Item2 + 7) ? 100 : pauses.Any(p => t > p.Item1 && t <= p.Item2) ? 0 : v);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Disk(33, new DiskSound { Rpm = 5900, SpindleDb = 0, Rolloff = 5, HissDb = -8, SeekDb = -5, Cage = [(196, 8, 7)] }, second: true).QuietFans(19.5);
        }, [HardDisk], [HardDisk], also: C.IrregularClicks | C.Airflow | C.Varying | C.Hum);

        list.Add(SingleSource, Source, C.IrregularClicks, "Guided test for periodic noises: instead of a rhythm there is irregular scratching with the activity of the disk.", s =>
        {
            s.Pc = Pcs.OldTower;
            s.Work.Guided("periodic", 1, ("steady", 90, w => w.Idle(9).Scan(12, 0.95).Idle(10).Scan(9, 0.95).Idle(8).Scan(13, 0.95).Idle(9)));
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(0.5);
            s.Disk(43, new DiskSound { Rpm = 7200, SpindleDb = -20 }).QuietFans(21.5);
        }, [HardDisk], [HardDisk], also: C.Airflow | C.LowTone | C.Varying | C.RegularClicks);

        list.Add(PoorQuality, Source, C.IrregularClicks, "Strongly compressed phone recording of a disk under a desk while a backup starts and stops.", s =>
        {
            s.Pc = Pcs.TwoDisks with { Drive = "HDD 2TB", Drive2 = "" };
            s.Mic = Microphone.Phone with { OpusKbps = 16 };
            s.Distance = 0.8;
            s.Quiet = 29;
            s.Work.Idle(18).Scan(22, 0.9).Office(20).Scan(24, 0.85).Idle(20).Scan(21, 0.9).Idle(16);
            s.Sensors = SensorPlan.Plain(s.Pc).Late(1.2);
            s.Disk(39, new DiskSound { Rpm = 7200, SpindleDb = -20 }).QuietFans(21.5);
        }, [HardDisk], [HardDisk], also: C.Airflow | C.Varying | C.RegularClicks | C.LowTone);

        list.Add(SingleSource, Source, C.IrregularClicks | C.LowTone, "Home server with two equal disks in a thin cage that amplifies the platters; their hum swells slowly, the heads follow the work.", s =>
        {
            s.Pc = Pcs.Office with { Cpu = "Intel Celeron J4125", CpuMaxW = 16, CpuIdleW = 4, Drive = "HDD 6TB", CaseFan = FanCurve.Fixed(700), CpuFan = FanCurve.Fixed(1100) };
            s.Mic = Microphone.Phone;
            s.Room = Room.Empty;
            s.Distance = 1.5;
            s.Work.Idle(26).Scan(38, 0.9).Idle(24).Encode(26).Idle(20).Scan(36, 0.9).Encode(22).Idle(22).Scan(30, 0.95).Idle(20);
            s.Sensors = SensorPlan.Plain(s.Pc).Without(Ch.GpuFanPct, Ch.GpuPower, Ch.GpuTemp, Ch.GpuClock).Every(5);
            s.Disk(39, new DiskSound { Rpm = 5400, TwinHz = 0.13, SpindleDb = -6, Rolloff = 5, Cage = [(180, 10, 9)] }).QuietFans(21.5);
        }, [HardDisk], [HardDisk], also: C.Hum | C.Airflow | C.Varying | C.RegularClicks);

        return list.Drafts;
    }
}
