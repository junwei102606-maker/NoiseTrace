using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>Healthy PCs in everyday use. Everything that can be heard is soft and normal; every alarm here is a needless one.</summary>
internal static class OrdinaryCases
{
    public static IEnumerable<Draft> All()
    {
        var list = new CaseList(701);
        void Quiet(string description, Action<Scene> setUp) =>
            list.Add(Normal, Nothing, C.Airflow, description, setUp, also: C.LowTone | C.Varying);

        Quiet("Tower during surfing and office work.", s =>
        {
            s.Work.Browse(60).Office(60).Video(40);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(27, 3).Hum(NoiseTrace.Core.Analysis.NoiseSource.MainsHum, 9, [0, 1, 0, 0.3], 0, 0.8);
        });
        Quiet("Tower in a game with a frame limit; the fans hardly react.", s =>
        {
            s.Pc = Pcs.Tower with { GpuFan = new(1050, 1450, 50, 80), CpuFan = new(720, 950, 45, 85) };
            s.Work.Idle(30).Capped(70, 60, 0.5).Idle(35).Capped(45, 60, 0.5);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.QuietFans(27, 5);
        });
        Quiet("Fast PC that copes with a compiler run and a rendering job without getting loud.", s =>
        {
            s.Pc = Pcs.BigTower with { CpuFan = new(560, 800, 50, 92), GpuFan = new(900, 1200, 48, 75), CaseFan = new(500, 640, 45, 85) };
            s.Work.Idle(25).Compile(35).Idle(25).Compute(40).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(28).CpuWhine(7, Parts.Whistle(s, 7300, 0.05));
        });
        Quiet("Office PC in an office with a colleague far away.", s =>
        {
            s.Pc = Pcs.Office with { CpuFan = new(980, 1250, 42, 78) };
            s.Room = Room.Office;
            s.Mic = Microphone.Webcam;
            s.Quiet = 32;
            s.Work.Office(90).Encode(15).Office(60);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(28, 4).Outside("voices", 27, new Place(4) { WallHz = 900 }, c => RoomSounds.Voices(c, 0.12, RoomSounds.Always));
        });
        Quiet("Thin laptop with its fan standing still or barely turning, own microphone.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 90, CpuFan = new(1900, 2600, 47, 95) { Stops = true } };
            s.Mic = Microphone.Laptop;
            s.Distance = 0.3;
            s.Work.Office(60).Call(50).Browse(50);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.CpuFan(27, Parts.Blower(s, -13));
        });
        Quiet("Laptop on battery and on the mains; nothing worth a remark changes in the sound.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 64, CpuFan = new(1900, 2500, 58, 95) };
            s.Mic = Microphone.Phone;
            s.Distance = 0.5;
            s.Work.Office(30).Plug(false).Office(28).Plug(true).Browse(32).Plug(false).Idle(26).Plug(true).Office(30);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.CpuFan(27, Parts.Blower(s, -13)).Charger(5, Parts.Whistle(s, 8600, 0.03), 0.6);
        });
        Quiet("Guided electrical test on a PC without any coil noise.", s =>
        {
            s.Pc = Pcs.Tower with { CpuFan = new(720, 980, 45, 85), GpuFan = new(1050, 1350, 50, 80) };
            s.Work.Guided("electrical", 2, ("idle", 30, w => w.Idle(18)), ("load", 45, w => w.Game(28, 140)));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(27, 5);
        });
        Quiet("Guided charger test with a charger that nobody would hear.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 48, CpuFan = new(1900, 2500, 60, 95) };
            s.Mic = Microphone.Laptop;
            s.Distance = 0.3;
            s.Work.Guided("charger", 3, ("ac-off", 25, w => w.Plug(false).Idle(14)), ("ac-on", 25, w => w.Plug(true).Idle(14)));
            s.Sensors = SensorPlan.Laptop(s.Pc, processor: false);
            s.CpuFan(26, Parts.Blower(s, -13)).Charger(6, Parts.Whistle(s, 6400, 0.03), 0.6);
        });
        Quiet("Guided fan test; the fans speed up by a few hundred turns and stay soft.", s =>
        {
            s.Pc = Pcs.AmdTower with { CpuFan = new(780, 1080, 50, 88), GpuFan = new(750, 980, 48, 76), CaseFan = new(700, 850, 48, 84) };
            s.Work.Guided("fan", 1, ("idle", 45, w => w.Idle(30)), ("load", 120, w => w.Do(new() { Seconds = 90, Cpu = 0.8, Gpu = 0.8 })), ("cooldown", 110, w => w.Idle(80)));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(28, 5);
        });
        Quiet("Mini PC on the desk of a student.", s =>
        {
            s.Pc = Pcs.Mini with { CpuFan = new(1500, 2000, 50, 90) };
            s.Distance = 0.5;
            s.Work.Browse(50).Video(50).Office(40);
            s.Sensors = SensorPlan.Basic(s.Pc);
            s.CpuFan(28, Parts.Blower(s, -13));
        });
        Quiet("Old PC whose hard disk murmurs so softly that nobody notices it.", s =>
        {
            s.Pc = Pcs.OldTower with { CpuFan = new(900, 1100, 48, 88), GpuFan = new(1000, 1200, 48, 80), CaseFan = FanCurve.Fixed(800) };
            s.Work.Idle(40).Browse(40).Copy(25).Office(40);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(28, 6).Disk(20, new DiskSound { Rpm = 7200, SpindleDb = -6, Rolloff = 9, SeekDb = -14, HissDb = -8 });
        });
        Quiet("A card whose coils can only be measured, not heard, in a game at high frame rate.", s =>
        {
            s.Pc = Pcs.Tower with { GpuFan = new(1050, 1400, 50, 80), CpuFan = new(720, 900, 45, 85) };
            s.Work.Idle(25).Game(40, 130).Idle(25).Game(40, 125).Browse(25);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.QuietFans(28, -10).GpuWhine(9, Parts.Coil(s, 2600, 7600));
        });
        Quiet("Compressed phone recording of a quiet tower in the evening.", s =>
        {
            s.Mic = Microphone.Phone with { OpusKbps = 16 };
            s.Work.Browse(50).Video(60).Idle(30);
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.QuietFans(28);
        });
        Quiet("Headset with noise suppression in a call; only remains of the room are left.", s =>
        {
            s.Pc = Pcs.Small with { CpuFan = new(1050, 1300, 52, 90), CaseFan = new(850, 1000, 50, 90) };
            s.Mic = Microphone.Headset with { SuppressDb = 14, OpusKbps = 32, SampleRate = 48000 };
            s.Work.Call(110);
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.QuietFans(26, -8);
        });
        Quiet("Wireless headset in call mode, office work.", s =>
        {
            s.Pc = Pcs.AmdTower with { CpuFan = new(780, 950, 50, 90) };
            s.Mic = Microphone.Wireless;
            s.Work.Office(60).Browse(40).Encode(16).Office(35);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(27, 4);
        });
        Quiet("Automatic gain raises the hiss of the microphone in a very quiet room.", s =>
        {
            s.Pc = Pcs.Office with { CpuFan = FanCurve.Fixed(850), CaseFan = FanCurve.Fixed(600) };
            s.Mic = Microphone.Webcam with { AutoGainDb = -32, MaxGainDb = 24 };
            s.Quiet = 24;
            s.Room = Room.Bedroom;
            s.Work.Idle(60).Office(60).Encode(14).Idle(30);
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.QuietFans(24, -9);
        });
        Quiet("Water-cooled PC; the pump lies below the noise of the room.", s =>
        {
            s.Pc = Pcs.WaterCooled with { Pump = FanCurve.Fixed(2100), CpuFan = new(600, 780, 50, 90), GpuFan = new(900, 1100, 50, 80), CaseFan = new(500, 600, 50, 90) };
            s.Quiet = 30;
            s.Work.Idle(30).Encode(30).Idle(30).Capped(40, 60).Idle(25);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(27, -10).Pump(16, new RotorSound { Blades = 6, ToneDb = 6, UnbalanceDb = -4, Power = 4 });
        });
        Quiet("Workstation under constant full load, evenly rushing.", s =>
        {
            s.Pc = Pcs.Workstation with { CpuFan = FanCurve.Fixed(1000), CaseFan = FanCurve.Fixed(800), GpuFan = FanCurve.Fixed(1300) };
            s.Room = Room.Office;
            s.Quiet = 31;
            s.Work.Do(new() { Seconds = 200, Cpu = 0.95, Gpu = 0.9, Unrest = 0.02 });
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(5);
            s.QuietFans(30, 7);
        });
        Quiet("Several short jobs on processor and card in turn; no part answers with a sound.", s =>
        {
            s.Pc = Pcs.AmdTower with { CpuFan = new(780, 900, 50, 90), GpuFan = FanCurve.Fixed(800), CaseFan = FanCurve.Fixed(700) };
            s.Work.Repeat(4, w => w.Idle(12).Encode(14).Idle(10).Compute(14));
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(0.5);
            s.QuietFans(27, -8);
        });
        Quiet("Gaming laptop in office use with cars in the distance.", s =>
        {
            s.Pc = Pcs.LaptopGaming with { BatteryStart = 100, CpuFan = new(1900, 2500, 58, 95), GpuFan = new(1800, 2200, 58, 90) };
            s.Mic = Microphone.Webcam;
            s.Distance = 0.5;
            s.Work.Office(70).Browse(60).Video(40);
            s.Sensors = SensorPlan.Laptop(s.Pc, graphics: true).Every(2);
            s.CpuFan(27, Parts.Blower(s, -13)).GpuFan(25, Parts.Blower(s, -13));
            s.Outside("traffic", 28, new Place(3) { WallHz = 700 }, c => RoomSounds.Traffic(c, 2));
        });
        Quiet("Tower under the desk, recorded from the other end of the living room.", s =>
        {
            s.Room = Room.Living;
            s.Mic = Microphone.Laptop;
            s.Distance = 2.3;
            s.Quiet = 30;
            s.Work.Browse(50).Capped(60, 60).Idle(50);
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.QuietFans(26, 6);
        });
        Quiet("Two solid state disks and one hard disk that only spins, all of it soft.", s =>
        {
            s.Pc = Pcs.TwoDisks with { CpuFan = new(700, 900, 45, 85), GpuFan = FanCurve.Fixed(950) };
            s.Work.Browse(40).Copy(30).Idle(30).Do(new() { Seconds = 25, Cpu = 0.08, Disk2 = 0.6 }).Office(30);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(28, 5).Disk(19, new DiskSound { Rpm = 5400, SpindleDb = -4, Rolloff = 9, SeekDb = -16, HissDb = -8 }, second: true);
        });
        Quiet("Guided graphics card test on a card without coil noise.", s =>
        {
            s.Pc = Pcs.Small with { GpuFan = new(1050, 1300, 50, 80), CpuFan = new(1050, 1250, 52, 90), CaseFan = new(850, 950, 50, 90) };
            s.Mic = Microphone.Phone;
            s.Work.Guided("gpu", 2, ("idle", 30, w => w.Idle(18)), ("uncapped", 45, w => w.Game(28, 190)), ("capped", 45, w => w.Capped(28, 60, 0.4)));
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.QuietFans(28, -7);
        });
        Quiet("Guided test for periodic noises on a PC that has none.", s =>
        {
            s.Pc = Pcs.OldTower with { CpuFan = new(900, 1050, 48, 90) };
            s.Work.Guided("periodic", 1, ("steady", 90, w => w.Office(70)));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(28, -10);
        });
        Quiet("Readings with gaps and a zero in between, but nothing to hear.", s =>
        {
            s.Pc = Pcs.Tower with { CpuFan = new(720, 900, 45, 85), GpuFan = new(1000, 1200, 50, 80) };
            s.Work.Idle(30).Game(35, 100).Browse(30).Encode(25).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc).Gap(40, 55).Zero(Ch.CpuFan, 80, 92).Zero(Ch.GpuPower, 100, 104);
            s.QuietFans(27, 6);
        });
        Quiet("Very quiet room at night, PC asleep apart from its fans; microphone with noticeable hiss.", s =>
        {
            s.Pc = Pcs.Tower with { CpuFan = FanCurve.Fixed(650), GpuFan = FanCurve.Fixed(0), CaseFan = FanCurve.Fixed(500) };
            s.Mic = Microphone.Headset;
            s.Quiet = 22;
            s.Room = Room.Bedroom;
            s.Work.Idle(120);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(2);
            s.QuietFans(24, -9);
        });
        Quiet("Video evening with a weak draught at the window.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Quiet = 31;
            s.Room = Room.Living;
            s.Work.Video(190);
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.QuietFans(27, 7).Outside("draught", 28, new Place(2.4), c =>
            {
                var w = c.R.Wander(c.Ticks + 2, Rate.Control, 9);
                return RoomSounds.Ventilation(c, 0, i => Math.Max(0.2, 1 + 0.25 * w[Math.Min(i, c.Ticks)]));
            });
        });
        Quiet("Guided comparison of the user's own: door of the case open and closed.", s =>
        {
            s.Work.Guided("custom", 2, ("custom-a", 30, w => w.Browse(18)), ("custom-b", 30, w => w.Browse(18)));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(28, -9);
        });
        Quiet("Home server that backs up without getting loud.", s =>
        {
            s.Pc = Pcs.Office with { Cpu = "Intel Celeron J4125", CpuMaxW = 16, CpuIdleW = 4, Drive = "HDD 6TB", CaseFan = FanCurve.Fixed(650), CpuFan = FanCurve.Fixed(900) };
            s.Mic = Microphone.Phone;
            s.Distance = 1.6;
            s.Quiet = 29;
            s.Work.Idle(60).Copy(70).Idle(60);
            s.Sensors = SensorPlan.Plain(s.Pc).Without(Ch.GpuFanPct, Ch.GpuPower).Every(5);
            s.QuietFans(26, 6).Disk(19, new DiskSound { Rpm = 5400, SpindleDb = -4, Rolloff = 9, SeekDb = -18, HissDb = -8 });
        });
        Quiet("Small PC in the living room showing a film; zero-speed card fans stay off.", s =>
        {
            s.Pc = Pcs.Small with { CpuFan = new(900, 1150, 52, 90), CaseFan = FanCurve.Fixed(750), GpuFan = new(1000, 1400, 62, 85) { Stops = true } };
            s.Mic = Microphone.Desk;
            s.Room = Room.Living;
            s.Distance = 1.5;
            s.Quiet = 28;
            s.Work.Browse(25).Video(140).Idle(25);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(3);
            s.QuietFans(26);
        });
        Quiet("Laptop during a video call, compressed, with quiet keys now and then.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 100, CpuFan = new(1900, 2700, 58, 95) };
            s.Mic = Microphone.Laptop with { OpusKbps = 24 };
            s.Distance = 0.3;
            s.Work.Call(80).Office(50);
            s.Sensors = SensorPlan.Laptop(s.Pc, processor: false);
            s.CpuFan(28, Parts.Blower(s, -13)).Outside("keyboard", 25, new Place(0.5), c => RoomSounds.Keyboard(c, 0.06, RoomSounds.Always), clicks: true);
        });
        Quiet("PC in an echoing hallway, fans a little livelier, without a pitch.", s =>
        {
            s.Pc = Pcs.OldTower with { CpuFan = new(980, 1250, 48, 90), GpuFan = new(1100, 1300, 48, 85), CaseFan = FanCurve.Fixed(900) };
            s.Room = Room.Empty;
            s.Mic = Microphone.Phone;
            s.Distance = 1.4;
            s.Quiet = 30;
            s.Work.Idle(35).Encode(28).Idle(35).Game(35, 60, 0.6).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(4);
            s.QuietFans(28, 5);
        });

        return list.Drafts;
    }
}
