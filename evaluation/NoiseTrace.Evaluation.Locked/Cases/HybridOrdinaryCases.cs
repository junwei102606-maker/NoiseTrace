using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Core.Analysis.NoiseSource;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>Healthy PCs in rooms whose background is real. Nothing here deserves a remark.</summary>
internal static class HybridOrdinaryCases
{
    public static IEnumerable<Draft> All(Material m)
    {
        var list = new RecordedList(m, 881, EvidenceKind.Hybrid);
        void Quiet(string recordings, string description, Action<Scene> setUp, C also = C.None) =>
            list.Add(recordings, Normal, Nothing, C.Airflow, description, setUp, also: C.LowTone | C.Varying | also);
        static Func<Ctx, float[]> Steady(Func<float[]> samples) => c => Recordings.Stretch(samples(), c.Pc.Seconds, c.R);

        Quiet("hotel-room-high-floor", "Tower in a room high above a city during surfing and a film.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Quiet = 22;
            s.Work.Browse(60).Video(60).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(26, 3).Outside("city", 30, new Place(2), Steady(m.Cut("hotel-room-high-floor", 18, 100)));
        });
        Quiet("laptop-work-apartment", "Laptop in a flat where hardly anything happens, its fan standing still.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 92, CpuFan = new(1900, 2400, 66, 95) { Stops = true } };
            s.Mic = Microphone.Desk;
            s.Distance = 0.5;
            s.Quiet = 24;
            s.Work.Office(55).Browse(45).Idle(40);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.Outside("flat", 25, new Place(1.5), Steady(m.Cut("laptop-work-apartment", 80, 206))).Tag("noise:desk");
        }, C.IrregularClicks | C.Hum);
        Quiet("library-study-room-2", "Office PC in a large reading room in a quiet hour.", s =>
        {
            s.Pc = Pcs.Office with { CpuFan = new(980, 1250, 42, 78) };
            s.Mic = Microphone.Webcam;
            s.Quiet = 28;
            s.Room = Room.Office;
            s.Work.Office(70).Encode(16).Office(50);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(2);
            s.QuietFans(27, 4).Outside("room", 30, new Place(3), Steady(m.Cut("library-study-room-2", 33, 55)));
        }, C.IrregularClicks);
        Quiet("computer-lab-typing", "One of many PCs in a computer room; steady soft noise from everywhere and a few keys in the distance.", s =>
        {
            s.Pc = Pcs.Office with { CpuFan = new(980, 1200, 42, 78) };
            s.Mic = Microphone.Headset;
            s.Quiet = 28;
            s.Room = Room.Office;
            s.Work.Office(60).Browse(50).Idle(30);
            s.Sensors = SensorPlan.Plain(s.Pc);
            s.QuietFans(27, 4).Outside("room", 32, new Place(3), Steady(m.Cut("computer-lab-typing", 190, 236))).Tag("noise:desk");
        }, C.IrregularClicks);
        Quiet("ventilation-underground", "Shaft of the underground far outside, only a breath of it in the room; a job on the processor changes nothing.", s =>
        {
            s.Pc = Pcs.AmdTower with { CpuFan = new(780, 1000, 50, 88), GpuFan = new(750, 950, 50, 76), CaseFan = new(700, 800, 48, 84) };
            s.Quiet = 24;
            s.Work.Idle(35).Encode(28).Idle(35).Compute(26).Idle(25);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(27, 5).Outside("shaft", 25, new Place(3) { WallHz = 900 }, Steady(m.Cut("ventilation-underground", 4, 148)));
        });
        Quiet("laptop-loud-typing", "The even fan of a laptop, soft at some distance, between two stretches of typing; nothing else in the room.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 100, CpuFan = FanCurve.Fixed(2300) };
            s.Mic = Microphone.Desk;
            s.Distance = 0.5;
            s.Work.Office(50).Browse(50).Video(40);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.RecordedRotor("cpu-fan", CpuFan, 28, m.Cut("laptop-loud-typing", 12.7, 16.7), Ch.CpuFan, 2300);
        });
        Quiet("mine-water-pump-8", "A brook in front of the window; flowing water at a distance and a healthy PC.", s =>
        {
            s.Pc = Pcs.Small with { CpuFan = new(1050, 1250, 52, 90), CaseFan = new(850, 950, 50, 90), GpuFan = new(1000, 1250, 58, 85) { Stops = true } };
            s.Mic = Microphone.Phone;
            s.Quiet = 25;
            s.Work.Browse(45).Video(50).Capped(35, 60, 0.35);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(26, -6).Outside("brook", 28, new Place(2.5) { WallHz = 2500 }, Steady(m.Cut("mine-water-pump-8", 6, 118)));
        });
        Quiet("neon-light-street", "Tower with a soft game in the evening, a street behind closed windows.", s =>
        {
            s.Pc = Pcs.Tower with { CpuFan = new(720, 900, 45, 85), GpuFan = new(1050, 1300, 50, 80) };
            s.Quiet = 25;
            s.Mic = Microphone.Webcam;
            s.Work.Idle(25).Capped(50, 60, 0.45).Idle(30).Capped(40, 60, 0.45);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.QuietFans(27, -4).Outside("street", 29, new Place(3) { WallHz = 1200 }, Steady(m.Cut("neon-light-street", 24, 74)));
        });
        Quiet("office-before-hours", "Office before opening time with other PCs far away; compressed by the phone.", s =>
        {
            s.Pc = Pcs.Office with { CpuFan = new(980, 1200, 42, 78) };
            s.Mic = Microphone.Phone with { OpusKbps = 24 };
            s.Quiet = 27;
            s.Room = Room.Office;
            s.Work.Office(80).Encode(15).Office(60);
            s.Sensors = SensorPlan.Plain(s.Pc).Every(5);
            s.QuietFans(28, 3).Outside("office", 25, new Place(3) { WallHz = 700 }, Steady(m.Cut("office-before-hours", 80, 120)));
        });
        Quiet("fridge-flat-strange", "Small PC in the living room; the refrigerator behind a closed door is barely there.", s =>
        {
            s.Pc = Pcs.Mini with { CpuFan = new(1500, 1900, 50, 90) };
            s.Mic = Microphone.Desk;
            s.Room = Room.Living;
            s.Distance = 1.5;
            s.Quiet = 28;
            s.Work.Video(70).Browse(40).Video(40);
            s.Sensors = SensorPlan.Basic(s.Pc);
            s.CpuFan(26, Parts.Blower(s, -13)).Outside("fridge", 19, new Place(3) { WallHz = 350 }, Steady(m.Cut("fridge-flat-strange", 50, 68)));
        }, C.Hum);

        return list.Drafts;
    }
}
