using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using static NoiseTrace.Evaluation.SoundCharacter;
using static NoiseTrace.Evaluation.Unseen.Loudness;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>
/// Cases made of the "locked12" recordings: 35 with invented readings (they count as simulated for anything said about hardware) and 20 that
/// were only made harder. What a recording sounds like is taken over from the catalogue, never decided again here.
/// </summary>
internal static class FromRecordings
{
    private static readonly NoiseSource[] Rattle = [NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance];

    private static Draft Hybrid(Draft d, ExpectedAnswer expected, bool? unusual, Loudness loudness, SoundCharacter hear, SoundCharacter also, NoiseSource[] parts, NoiseSource[] accept, params string[] recordings) => d with
    {
        Kind = EvidenceKind.Hybrid, Expected = expected, Unusual = unusual, Loudness = loudness, Hear = hear, Also = also, Recordings = recordings, Accept = accept,
        Group = expected switch { ExpectedAnswer.Nothing => CaseGroup.Normal, ExpectedAnswer.External => CaseGroup.Environment, ExpectedAnswer.Undetermined => CaseGroup.UnknownSound, _ => unusual == false ? CaseGroup.Normal : CaseGroup.SingleSource },
        True = expected == ExpectedAnswer.Source ? parts : [], Plausible = expected == ExpectedAnswer.Undetermined ? parts : [], Reliability = "medium: the sound is described in the catalogue, the readings are invented", Sources = expected == ExpectedAnswer.Nothing ? 0 : 1,
    };

    private static Draft Named(Draft d, NoiseSource part, bool? unusual, Loudness loudness, SoundCharacter hear, SoundCharacter also, string recording, params NoiseSource[] alsoRight) =>
        Hybrid(d, ExpectedAnswer.Source, unusual, loudness, hear, also, [part], [part, .. alsoRight], recording);

    private static Draft Fine(Draft d, SoundCharacter hear, SoundCharacter also, string recording) =>
        Hybrid(d, ExpectedAnswer.Nothing, false, Loudness.None, hear, also, [], [NoiseSource.UnspecifiedFan, NoiseSource.Airflow, .. hear.HasFlag(IrregularClicks) ? [NoiseSource.EnvironmentOrExternal] : Array.Empty<NoiseSource>()], recording);

    private static Draft Outside(Draft d, bool? unusual, Loudness loudness, SoundCharacter hear, SoundCharacter also, string recording, params NoiseSource[] alsoRight) =>
        Hybrid(d, ExpectedAnswer.External, unusual, loudness, hear, also, [], [NoiseSource.EnvironmentOrExternal, .. alsoRight], recording);

    private static Draft Unknown(Draft d, bool? unusual, Loudness loudness, SoundCharacter hear, SoundCharacter also, NoiseSource[] plausible, NoiseSource[] accept, string recording) =>
        Hybrid(d, ExpectedAnswer.Undetermined, unusual, loudness, hear, also, plausible, accept, recording);

    private static float[] OnOff(float[] gate) => Curve.Map(gate, g => g > 0.02 ? 20 * Math.Log10(Math.Min(1, g)) : -90);

    /// <summary>A PC whose disk makes no sound of its own, because the recording brings it.</summary>
    private static Pc Mute(Rng r)
    {
        var pc = Build.WithDisk(r);
        pc.Drives[1] = pc.Drives[1] with { SeekDb = -30, SpinLevelA = 12 };
        return pc;
    }

    public static IEnumerable<Draft> All() => [.. Drives(), .. Turning(), .. Disturbed(), .. Rooms(), .. Outsiders(), .. Harder()];

    private static IEnumerable<Draft> Drives()
    {
        NoiseSource[] contact = [NoiseSource.MechanicalContactOrResonance];
        yield return Named(Draft.Sim(5001, "usb", 25, Mute, "idle 15, copy 17, idle 16, render 16, copy 17, idle 14, scan 17, idle 10", "A faulty disk (real recording) knocks in rows whenever files are read.",
            sound: (s, pc, r) => Tape.Add(s, "hdd-faulty-knocking", 47, r, RegularClicks, true, Place.Pc, 9.6, 18.4, OnOff(Fault.Between(pc.DriveBusy[1], 15, 45)))), NoiseSource.HardDisk, true, Clear, HighTone | RegularClicks, IrregularClicks | Airflow | Varying | LowTone | Hum, "hdd-faulty-knocking", contact);
        yield return Unknown(Draft.Sim(5002, "laptop", 27, Mute, "idle 16, copy 19, idle 15, render 17, copy 20, idle 18", "The knocks of a faulty disk (real recording) come and go, but no reading of any drive exists.",
            change: (pc, _) => pc.Drives.Clear(), sound: (s, pc, r) => Tape.Add(s, "hdd-faulty-knocking", 48, r, RegularClicks, true, Place.Pc, 9.6, 18.4, OnOff(pc.When("copy")))), true, Clear, HighTone | RegularClicks, IrregularClicks | Airflow | Varying | LowTone | Hum, [NoiseSource.HardDisk, NoiseSource.MechanicalContactOrResonance], [NoiseSource.HardDisk, NoiseSource.MechanicalContactOrResonance], "hdd-faulty-knocking");
        yield return Named(Draft.Sim(5003, "usb44", 25, Mute, "idle 14, copy 15, idle 19, office 16, copy 15, idle 17, render 15, copy 15, idle 12", "An old disk (real recording) starts, reads and stops each time something wants a file; that is how such disks sound.",
            sound: (s, pc, r) => Tape.Starts(s, "hdd-old-start-stop", 41, r, HighTone, 0.6, 16.3, [.. pc.Steps.Where(p => p.Name == "copy").Select(p => p.Start - 0.4)])), NoiseSource.HardDisk, false, Clear, HighTone | Varying, IrregularClicks | RegularClicks | Airflow | LowTone | Hum, "hdd-old-start-stop", contact);
        yield return Named(Draft.Sim(5004, "recorder", 24, Mute, "idle 15, copy 28, idle 29, render 14, idle 11, copy 28, idle 26", "A server disk (real recording) spins up, works and stops again when files are copied.",
            sound: (s, pc, r) => Tape.Starts(s, "hdd-server-start-stop", 42, r, Airflow, 1.2, 38, [.. pc.Steps.Where(p => p.Name == "copy").Select(p => p.Start - 1)])), NoiseSource.HardDisk, false, Clear, Airflow, HighTone | Varying | IrregularClicks | LowTone | Hum, "hdd-server-start-stop", NoiseSource.Airflow);
        yield return Named(Draft.Sim(5005, "laptop", 26, Mute, "idle 13, scan 14, idle 19, copy 14, idle 16, office 15, scan 14, idle 13", "A working disk (real recording) runs up to its even tone for every access and stops afterwards.",
            sound: (s, pc, r) => Tape.Starts(s, "hdd-western-digital-open", 45, r, HighTone, 1.2, 16.1, [.. pc.Steps.Where(p => p.Name is "copy" or "scan").Select(p => p.Start - 0.6)])), NoiseSource.HardDisk, false, Clear, HighTone, Airflow | Varying | LowTone | IrregularClicks | Hum, "hdd-western-digital-open", contact);
        yield return Named(Draft.Sim(5006, "phone", 27, Mute, "idle 14, copy 24, idle 15, render 16, copy 25, idle 13, copy 18", "An old disk (real recording) sings around one high pitch while files are copied; a phone records it.",
            phone: new PhoneChain { Gain = true, Kbps = 32 }, change: (pc, _) => pc.Drives[1] = pc.Drives[1] with { Reported = null }, sound: (s, pc, r) => Tape.Add(s, "hdd-8gb-copying", 42, r, HighTone, true, Place.Pc, 46, 106, OnOff(Fault.Between(pc.DriveBusy[1], 15, 45)))), NoiseSource.HardDisk, null, Clear, HighTone, Varying | IrregularClicks | Airflow | RegularClicks | LowTone | Hum, "hdd-8gb-copying", contact);
        yield return Fine(Draft.Sim(5007, "usb", 26, Mute, "idle 26, office 27, idle 22", "A PC whose disk (real recording) runs evenly and softly all the time.",
            sound: (s, _, r) => Tape.Add(s, "hdd-80gb-reading", 27, r, Airflow, false, Place.Pc, 0.3, 12.6, share: 1)), Airflow, HighTone | LowTone | Varying | Hum, "hdd-80gb-reading");
    }

    private static IEnumerable<Draft> Turning()
    {
        yield return Named(Draft.Sim(5008, "usb", 25, Build.Office, "idle 23, office 24, idle 22, office 24, idle 21", "Something is stuck in a fan of the case (real recording); its beat follows the speed its owner sets.",
            change: (pc, _) => { pc.Deep = true; pc.CaseFans[0] = pc.CaseFans[0] with { MaxRpm = 1200, Manual = [(0, 960), (23, 790), (47, 1160), (69, 850), (93, 1080)] }; },
            sound: (s, pc, r) => Tape.Turning(s, "fan-object-stuck-1", 45, pc.CaseRpm[0], 960, 16, r, RegularClicks, 0.5, 23.5)), NoiseSource.CaseFan, true, Clear, RegularClicks, Airflow | HighTone | LowTone | Hum | Varying, "fan-object-stuck-1", Rattle);
        yield return Named(Draft.Sim(5009, "recorder", 24, Build.Office, "idle 19, render 25, idle 27, render 24, idle 26", "Something is stuck in the processor fan (real recording); it beats faster under load.",
            change: (pc, _) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { MinRpm = 700, MaxRpm = 1080, RiseSeconds = 2, FallSeconds = 4, LevelA = 30 }; },
            sound: (s, pc, r) => Tape.Turning(s, "fan-object-stuck-2", 46, pc.CpuRpm, 768, 12.8, r, RegularClicks, 2, 24.5)), NoiseSource.CpuFan, true, Clear, RegularClicks, Airflow | HighTone | LowTone | Varying | Hum, "fan-object-stuck-2", Rattle);
        yield return Unknown(Draft.Sim(5010, "webcam", 28, Build.Office, "idle 25, render 22, idle 27, office 23", "Something beats in a fan (real recording) at an even pace, and no speed of any fan can be read.",
            change: (pc, _) => pc.Deep = false, sound: (s, _, r) => Tape.Add(s, "fan-object-stuck-1", 47, r, RegularClicks, true, Place.Pc, 0.5, 23.5)), true, Clear, RegularClicks, Airflow | HighTone | LowTone | Hum | Varying, [NoiseSource.CaseFan, NoiseSource.CpuFan, NoiseSource.PowerSupplyFan], Rattle, "fan-object-stuck-1");
        yield return Unknown(Draft.Sim(5011, "usb44", 25, Build.Gaming, "idle 19, idle 21, game 24, idle 23, game 22, idle 21", "Guided recording: a fan beats (real recording) in every step near the PC, and hardly away from it; its speed cannot be read.",
            change: (pc, _) => pc.Deep = false, sound: (s, pc, r) => { Tape.Add(s, "fan-object-stuck-2", 45, r, RegularClicks, true, Place.Pc, 2, 24.5); Around.Steps(s, pc, 13, r); }) with { Guided = "environment" },
            true, Clear, RegularClicks, Airflow | HighTone | LowTone | Varying | Hum | IrregularClicks, [NoiseSource.CaseFan, NoiseSource.CpuFan, NoiseSource.PowerSupplyFan], Rattle, "fan-object-stuck-2");
        yield return Fine(Draft.Sim(5012, "recorder", 25, Build.Silent, "idle 30, office 31, idle 19", "A PC with one small, even fan (real recording).",
            sound: (s, _, r) => Tape.Add(s, "fan-small-close", 38, r, LowTone, false, Place.Pc, 1, 16, share: 1)), LowTone | Airflow, Hum, "fan-small-close");
        yield return Fine(Draft.Sim(5013, "phone", 27, Build.Silent, "office 37, idle 25, office 21", "A PC with one small, even fan (real recording), heard by a phone.",
            phone: new PhoneChain { Gain = true, Kbps = 32 }, sound: (s, _, r) => { Tape.Add(s, "fan-small-close", 38, r, LowTone, false, Place.Pc, 1, 16, share: 1); Around.Mouse(s, 28, 8, r); }), LowTone | Airflow, Hum | IrregularClicks, "fan-small-close");
        yield return Named(Draft.Sim(5014, "usb", 24, Build.Silent, "idle 18, render 25, idle 27, render 24, idle 24", "A small processor fan (real recording) turns faster under load, as it should.",
            change: (pc, _) => { pc.Deep = true; pc.CpuFan = new Fan("CPU Fan", Heat.Cpu, 1050, 1900, 45, 76, 5, 26) { RiseSeconds = 2.5, FallSeconds = 5 }; },
            sound: (s, pc, r) => Tape.Turning(s, "fan-small-close", 46, pc.CpuRpm, 1404, 93.6, r, LowTone, 1, 16)), NoiseSource.CpuFan, false, Clear, LowTone | Airflow, Hum | Varying, "fan-small-close", NoiseSource.UnspecifiedFan, NoiseSource.Airflow);
        yield return Unknown(Draft.Sim(5015, "jack", 27, Build.Office, "idle 27, render 23, idle 25, office 24", "A buzz at multiples of the mains frequency (real recording of a fan) that no reading explains.",
            sound: (s, _, r) => Tape.Add(s, "fan-buzzing", 46, r, Hum, true, Place.Pc, 0.3, 25)), null, Clear, Hum | LowTone, Airflow | IrregularClicks, [NoiseSource.PowerSupplyElectronics, NoiseSource.PowerSupplyFan, NoiseSource.CaseFan], [NoiseSource.MainsHum, NoiseSource.UnspecifiedFan], "fan-buzzing");
        yield return Named(Draft.Sim(5016, "usb", 25, Build.Laptop, "idle 19 @bat, office 20 @ac, idle 18 @bat, office 19 @ac, office 17 @bat, idle 18 @ac", "The charger of a laptop buzzes at multiples of the mains frequency while it is connected (real recording of such a buzz).",
            sound: (s, pc, r) => Tape.Add(s, "fan-buzzing", 45, r, Hum, true, Place.Pc, 0.3, 25, OnOff(Curve.Follow(pc.Ac, 0.08, 0.05)))), NoiseSource.ChargerOrAdapter, true, Clear, Hum | LowTone, Airflow | IrregularClicks, "fan-buzzing", NoiseSource.MainsHum);
        yield return Named(Draft.Sim(5017, "laptop", 26, Build.Gaming, "idle 14, game 30, idle 46, compute 28, idle 38", "A noisy fan (real recording) turns on the graphics card and follows its speed.",
            change: (pc, _) => pc.GpuFan = pc.GpuFan! with { StopsWhenCool = true, MinRpm = 1250, MaxRpm = 2150, FallSeconds = 4, LevelA = 34 },
            sound: (s, pc, r) => Tape.Turning(s, "fan-garage-noisy", 47, pc.GpuRpm, 1800, 30, r, LowTone, 0.2, 14)), NoiseSource.GpuFan, null, Clear, LowTone | HighTone | Airflow, Hum | RegularClicks | Varying, "fan-garage-noisy", Rattle);
    }

    /// <summary>A simulated noise that has to be found while real people work at real keyboards.</summary>
    private static IEnumerable<Draft> Disturbed()
    {
        static float[] Gpu(Pc pc) => Fault.Between(pc.GpuW, pc.GpuIdleW + 0.12 * (pc.GpuMaxW - pc.GpuIdleW), pc.GpuMaxW * 0.96);
        yield return Named(Draft.Sim(5018, "usb", 25, Build.Gaming, "idle 14, compute 21, idle 13, render 19, compute 22, idle 12, compute 18", "The graphics card whines while it computes and somebody types next to it (real typing).",
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(5200, 7700), 14, Gpu(pc), r); Tape.Add(s, "laptop-typing-macbook", 47, r, IrregularClicks, false, Place.Room); }), NoiseSource.GpuElectronics, true, Clear, HighTone | IrregularClicks, Airflow | LowTone | Hum | Varying, "laptop-typing-macbook") with { Sources = 2 };
        yield return Named(Draft.Sim(5019, "recorder", 24, Build.Laptop, "office 19 @bat, office 20 @ac, idle 17 @bat, office 21 @ac, office 18 @bat, idle 18 @ac", "The charger of a laptop whines in a reading room (real recording of the room).",
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(6900, 9100), 14, Curve.Follow(pc.Ac, 0.3, 0.05), r); Tape.Add(s, "reading-room-laptops", 42, r, Airflow, false, Place.Room, 20, 160); }), NoiseSource.ChargerOrAdapter, true, Clear, HighTone, Airflow | IrregularClicks | Varying | LowTone | Hum, "reading-room-laptops") with { Sources = 2, Extra = ["noise:voices"] };
        yield return Named(Draft.Sim(5020, "laptop", 27, Build.WithDisk, "idle 15, copy 23, idle 16, render 18, copy 24, idle 13, scan 19", "The disk clicks regularly while files are read, in a library room with other people (real recording of the room).",
            sound: (s, pc, r) => { Fault.Ticks(s, "retry", Curve.Flat(s.N, r.Range(1.1, 1.5)), 24, Fault.Head(r), r, Fault.Between(pc.DriveBusy[1], 20, 40), uneven: 0.01, missing: 0); Tape.Add(s, "library-computers-typing", 40, r, IrregularClicks, false, Place.Room); }), NoiseSource.HardDisk, true, Clear, RegularClicks | IrregularClicks, Airflow | Varying | LowTone | Hum, "library-computers-typing", NoiseSource.MechanicalContactOrResonance) with { Sources = 2, Extra = ["noise:voices"] };
        yield return Named(Draft.Sim(5021, "usb44", 25, Build.Gaming, "idle 13, render 19, idle 12, compute 18, render 18, idle 13, render 17", "Something near the processor whines while it renders and somebody types on a laptop with a tone of its own (real recording).",
            change: (pc, _) => pc.CpuFan = pc.CpuFan! with { RiseSeconds = 7, FallSeconds = 14 }, sound: (s, pc, r) => { Fault.Whine(s, r.Range(7900, 9900), 12, Fault.Between(pc.CpuW, pc.CpuIdleW + 0.3 * (pc.CpuMaxW - pc.CpuIdleW), pc.CpuMaxW * 0.95), r); Tape.Add(s, "laptop-typing-tone", 45, r, IrregularClicks, false, Place.Room, 0.3, 24); }), NoiseSource.CpuPowerDelivery, true, Clear, HighTone | IrregularClicks, Airflow | LowTone | Varying | Hum, "laptop-typing-tone") with { Sources = 2 };
    }

    private static IEnumerable<Draft> Rooms()
    {
        yield return Fine(Draft.Sim(5022, "usb", 25, Build.Laptop, "office 48, idle 22", "Typing on a laptop with an even noise of its own (real recording).",
            sound: (s, _, r) => Tape.Add(s, "laptop-typing-tone", 52, r, IrregularClicks, false, Place.Room, 0.3, 24)), IrregularClicks | Airflow, LowTone | Varying | Hum, "laptop-typing-tone");
        yield return Fine(Draft.Sim(5023, "recorder", 25, Build.Office, "idle 21, office 34, render 18, idle 19", "Slow typing with a running PC behind it (real recording) next to another PC that works for a moment.",
            sound: (s, _, r) => Tape.Add(s, "pc-slow-typing", 52, r, IrregularClicks, false, Place.Room)), IrregularClicks, LowTone | Airflow | Hum, "pc-slow-typing");
        yield return Fine(Draft.Sim(5024, "laptop", 27, Build.Laptop, "office 61", "Quick typing on a laptop (real recording).",
            sound: (s, _, r) => Tape.Add(s, "laptop-typing-toshiba", 58, r, IrregularClicks, false, Place.Room)), IrregularClicks, RegularClicks | Airflow | LowTone | Hum, "laptop-typing-toshiba");
        yield return Fine(Draft.Sim(5025, "usb", 25, Build.Laptop, "office 27, compile 38, office 24", "Typing (real recording) while the fan of a laptop starts and rushes.",
            sound: (s, _, r) => Tape.Add(s, "laptop-typing-macbook", 54, r, IrregularClicks, false, Place.Room)), IrregularClicks | Airflow, Varying | LowTone | HighTone | Hum, "laptop-typing-macbook");
        yield return Fine(Draft.Sim(5026, "headset", 28, Build.Office, "office 39, idle 28", "A library room with keyboards and students (real recording) and an office PC.",
            sound: (s, _, r) => Tape.Add(s, "library-computers-typing", 50, r, IrregularClicks, false, Place.Room)), IrregularClicks | Airflow, Varying | LowTone | Hum, "library-computers-typing") with { Extra = ["noise:voices"] };
        yield return Fine(Draft.Sim(5027, "phone", 27, Build.Office, "office 66", "Mouse and keyboard (real recording) at an office PC, sent through a phone.",
            phone: new PhoneChain { Gain = true, SuppressionDb = 10, Kbps = 24 }, sound: (s, _, r) => Tape.Add(s, "pc-mouse-keyboard-phone", 54, r, IrregularClicks, false, Place.Room)), IrregularClicks, Varying | Airflow | LowTone | Hum, "pc-mouse-keyboard-phone");
        yield return Fine(Draft.Sim(5028, "usb", 24, Build.Gaming, "idle 17, idle 21, game 28, idle 26", "Guided recording of a healthy PC in a reading room with other people (real recording of the room).",
            sound: (s, pc, r) => { Tape.Add(s, "reading-room-laptops", 40, r, IrregularClicks, false, Place.Room, 60, 170); Around.Steps(s, pc, 11, r); }) with { Guided = "environment" }, Airflow | IrregularClicks, Varying | LowTone | Hum, "reading-room-laptops") with { Extra = ["noise:voices"] };
    }

    private static IEnumerable<Draft> Outsiders()
    {
        yield return Outside(Draft.Sim(5029, "usb", 26, Build.Gaming, "idle 21, game 27, idle 25, game 26", "An alarm clock (real recording) stands next to a gaming PC.",
            sound: (s, _, r) => Tape.Add(s, "clock-alarm-ezwa", 41, r, RegularClicks, true, Place.Room, 0.1, 20.1, steady: true)), true, Clear, RegularClicks, LowTone | Hum | Airflow, "clock-alarm-ezwa", NoiseSource.MechanicalContactOrResonance);
        yield return Outside(Draft.Sim(5030, "headset", 27, Build.Office, "idle 19, idle 20, render 22, idle 24, render 21, idle 20", "Guided recording: a worn clock (real recording) ticks just as loud away from the PC.",
            sound: (s, pc, r) => { Tape.Add(s, "clock-worn-webcam", 47, r, RegularClicks, true, Place.Room, 0.2, 8.2, steady: true); Around.Steps(s, pc, 12, r); }) with { Guided = "environment" }, true, Clear, RegularClicks, Airflow | LowTone | Hum | IrregularClicks, "clock-worn-webcam", NoiseSource.MechanicalContactOrResonance);
        yield return Outside(Draft.Sim(5031, "laptop", 28, Build.Office, "office 27, idle 21, render 22, office 29", "A scanner (real recording) runs now and then next to an office PC.",
            sound: (s, _, r) => Tape.Add(s, "scanner-hp-phone", 50, r, Varying, true, Place.Room, 0.1, 18.8, OnOff(Curve.Gate(s.N, 0.1, (7, 25), (39, 57), (80, 97))))), null, Clear, Varying | HighTone, LowTone | Airflow | Hum, "scanner-hp-phone");
        yield return Outside(Draft.Sim(5032, "recorder", 25, Build.Gaming, "idle 24, game 26, idle 25, render 22, idle 20", "A refrigerator and an air conditioner (real recording) hum all the time next to a gaming PC.",
            sound: (s, _, r) => Tape.Add(s, "fridge-and-air-conditioner", 45, r, LowTone, true, Place.Room, 10, 140)), null, Clear, LowTone | Airflow, IrregularClicks | Varying | Hum, "fridge-and-air-conditioner", NoiseSource.MainsHum, NoiseSource.UnspecifiedFan, NoiseSource.Airflow);
        yield return Unknown(Draft.Sim(5033, "usb", 25, Build.Gaming, "idle 24, game 30, idle 41", "A ticking (real recording of a large clock) begins with the only round of a game and does not stop afterwards.",
            sound: (s, _, r) => Tape.Add(s, "clock-aircraft-cockpit", 44, r, RegularClicks, true, Place.Pc, 0.2, 24, OnOff(Curve.Gate(s.N, 0.2, (25.5, 300))))), true, Clear, RegularClicks, Airflow | HighTone | LowTone | Hum, [NoiseSource.GpuFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.HardDisk], Rattle, "clock-aircraft-cockpit");
        yield return Unknown(Draft.Sim(5034, "phone", 27, Build.Gaming, "idle 22, game 28, idle 26, game 27, idle 17", "A timer (real recording) runs twice, roughly during two rounds of a game; a phone records it.",
            phone: new PhoneChain { Kbps = 24 }, sound: (s, _, r) => Tape.Add(s, "kitchen-timer-oven", 47, r, RegularClicks, true, Place.Room, 0.2, 15.7, OnOff(Curve.Gate(s.N, 0.2, (17, 46), (81, 106))))), true, Clear, RegularClicks | Airflow, LowTone | Hum, [NoiseSource.GpuFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.EnvironmentOrExternal], [.. Rattle, NoiseSource.EnvironmentOrExternal], "kitchen-timer-oven");
        yield return Outside(Draft.Sim(5035, "phone", 27, Build.WithDisk, "idle 23, copy 24, idle 22, scan 25, idle 16", "An electric fence (real recording) clicks behind the window while a PC copies files; a phone records it.",
            phone: new PhoneChain { Gain = true, Kbps = 32 }, change: (pc, _) => pc.Drives[1] = pc.Drives[1] with { SeekDb = 4 }, sound: (s, _, r) => Tape.Add(s, "electric-fence", 47, r, RegularClicks, true, Place.Room, 30, 150, share: 0.03)), true, Clear, RegularClicks, Airflow | Varying | IrregularClicks | LowTone | Hum, "electric-fence", NoiseSource.MechanicalContactOrResonance) with { Extra = ["noise:birds", "noise:wind"] };
    }

    // ---- without readings ----

    private static Draft Made(string text, CaseGroup group, bool? unusual, SoundCharacter hear, SoundCharacter also, NoiseSource[] sources, string reliability, string[] conditions, string[] recordings, ulong seed, Func<Rng, (float[] Audio, int Rate)> make) => new()
    {
        Text = text, Group = group, Kind = EvidenceKind.ProcessedAudio, Expected = ExpectedAnswer.Undetermined, Unusual = unusual, Hear = hear, Also = also, True = sources, Reliability = reliability + ": as the original recording; made harder afterwards",
        Sources = 0, Extra = conditions, Recordings = recordings, Direct = () =>
        {
            var (audio, rate) = make(new Rng(seed));
            for (var i = 0; i < audio.Length; i++) audio[i] = MathF.Round(audio[i] * 32767f) / 32768f;
            return new CaseRecording { Audio = audio, SampleRate = rate };
        },
    };

    private static IEnumerable<Draft> Harder()
    {
        const int rate = 48000;
        NoiseSource[] disk = [NoiseSource.HardDisk], fan = [NoiseSource.UnspecifiedFan];

        // Through a phone.
        Draft Phone(ulong seed, string id, string text, CaseGroup group, bool? unusual, SoundCharacter hear, SoundCharacter also, NoiseSource[] sources, string reliability, PhoneChain chain, double seconds, double from = 0, double to = 1e6, string[]? extra = null) =>
            Made(text, group, unusual, hear, also, sources, reliability, [.. chain.Conditions(), .. extra ?? []], [id], seed, r =>
                (Tape.Normal(PhoneSound.Process(Tape.Normal(Tape.WithNoise(Tape.Loop(Tape.Piece(id, rate, from, to), (int)(seconds * rate), rate, r), rate, 34, r), -42), rate, chain), -28), PhoneSound.OutputRate(chain, rate)));
        yield return Phone(6001, "hdd-faulty-knocking", "A faulty disk, recorded over a phone with a low bit rate.", CaseGroup.SingleSource, true, HighTone | RegularClicks, IrregularClicks | Airflow | Varying | LowTone, disk, "high", new PhoneChain { Gain = true, Kbps = 16 }, 24);
        yield return Phone(6002, "hdd-server-start-stop", "A server disk that starts and stops, recorded with a phone that evens out the loudness.", CaseGroup.SingleSource, false, Airflow, HighTone | Varying | IrregularClicks | LowTone, disk, "high", new PhoneChain { Gain = true, Kbps = 24 }, 39);
        yield return Phone(6003, "fan-object-stuck-1", "Something is stuck in a fan, heard through the noise suppression of a phone.", CaseGroup.SingleSource, true, RegularClicks, Airflow | HighTone | LowTone | Hum | Varying, fan, "high", new PhoneChain { SuppressionDb = 9, Kbps = 24 }, 40, 0.5, 23.5);
        yield return Phone(6004, "fan-small-close", "A small fan over a phone.", CaseGroup.SingleSource, false, LowTone | Airflow, Hum, fan, "high", new PhoneChain { Gain = true, Kbps = 32 }, 30, 1, 16);
        yield return Phone(6005, "turn-signal-saab", "The turn signal of a car over a narrow telephone connection.", CaseGroup.UnknownSound, true, RegularClicks, Varying | LowTone | Airflow, [], "high", new PhoneChain { Gain = true, Kbps = 16, BandHz = 3600 }, 28);
        yield return Phone(6006, "clock-room-tone", "A clock in a room, evened out and coded by a phone.", CaseGroup.Environment, true, RegularClicks, LowTone | HighTone | Hum | Varying, [], "high", new PhoneChain { Gain = true, Kbps = 24 }, 29);
        yield return Phone(6007, "library-computers-typing", "A library room with keyboards over a phone.", CaseGroup.Normal, false, IrregularClicks | Airflow, Varying | LowTone | Hum, [], "high", new PhoneChain { SuppressionDb = 7, Kbps = 32 }, 23, extra: ["noise:voices"]);
        yield return Phone(6008, "fan-buzzing", "A buzzing fan over a phone with a low bit rate.", CaseGroup.SingleSource, null, Hum | LowTone, Airflow | IrregularClicks, fan, "high", new PhoneChain { Kbps = 24 }, 25);

        // From the other side of the room.
        Draft Distant(ulong seed, string id, string text, CaseGroup group, bool? unusual, SoundCharacter hear, SoundCharacter also, NoiseSource[] sources, string reliability, double seconds, double roomBelow, double from = 0, double to = 1e6, bool steady = false) =>
            Made(text, group, unusual, hear, also | Airflow, sources, reliability, ["distance:far", "processing:room"], [id], seed, r =>
                (Tape.Normal(Tape.Far(Tape.Loop(Tape.Piece(id, rate, from, to), (int)(seconds * rate), rate, r, steady), rate, roomBelow, r), -34), rate));
        yield return Distant(6009, "clock-grandfather-tall", "A tall clock from the other side of a room.", CaseGroup.Environment, true, RegularClicks, IrregularClicks | Varying, [], "high", 22, 22);
        yield return Distant(6010, "hdd-8gb-copying", "An old disk copies files at the other end of a room.", CaseGroup.SingleSource, null, HighTone, Varying | IrregularClicks | RegularClicks, disk, "medium", 55, 16, 47, 104);
        yield return Distant(6011, "timer-darkroom", "A darkroom timer from the other side of a room.", CaseGroup.Environment, true, RegularClicks, HighTone, [], "high", 24, 20, 0.2, 12.2, true);
        yield return Distant(6012, "fan-garage-noisy", "A noisy fan from some distance.", CaseGroup.SingleSource, null, LowTone | HighTone | Airflow, Hum | RegularClicks | Varying, fan, "high", 28, 18, 0.2, 14.1);
        yield return Distant(6013, "laptop-typing-toshiba", "Quick typing at the other end of a room.", CaseGroup.Normal, false, IrregularClicks, RegularClicks | Varying, [], "high", 27, 20);
        yield return Distant(6014, "fan-object-stuck-2", "Something beats in a fan in the next corner.", CaseGroup.SingleSource, true, RegularClicks, HighTone | LowTone | Varying, fan, "high", 44, 19, 2, 24.5);

        // Two things at once.
        Draft Together(ulong seed, string a, string b, double second, string text, CaseGroup group, bool? unusual, SoundCharacter hear, SoundCharacter also, NoiseSource[] sources, string reliability, double seconds, double fromA = 0, double toA = 1e6, double fromB = 0, double toB = 1e6) =>
            Made(text, group, unusual, hear, also, sources, reliability, ["sources:2", "processing:mixed"], [a, b], seed, r =>
            {
                var n = (int)(seconds * rate);
                return (Tape.Normal(Tape.Mix(Tape.Loop(Tape.Piece(a, rate, fromA, toA), n, rate, r), Tape.Loop(Tape.Piece(b, rate, fromB, toB), n, rate, r), second), -30), rate);
            });
        yield return Together(6015, "fan-small-close", "clock-aircraft-cockpit", 4, "A small fan and a large clock.", CaseGroup.MixedSources, true, LowTone | Airflow | RegularClicks, Hum | HighTone, fan, "high", 24, 1, 16, 0.2, 24);
        yield return Together(6016, "hdd-western-digital-open", "laptop-typing-toshiba", 3, "A running disk and quick typing.", CaseGroup.MixedSources, false, HighTone | IrregularClicks, Airflow | Varying | LowTone | RegularClicks, disk, "high", 30, 7, 13.8);
        yield return Together(6017, "fan-object-stuck-1", "reading-room-laptops", -6, "Something beats in a fan in a reading room.", CaseGroup.MixedSources, true, RegularClicks, Airflow | HighTone | LowTone | Hum | Varying | IrregularClicks, fan, "high", 46, 0.5, 23.5, 20, 150);
        yield return Together(6018, "clock-tower-air-conditioner", "pc-slow-typing", -2, "The mechanism of a tower clock, an air conditioner and slow typing.", CaseGroup.MixedSources, true, RegularClicks | LowTone, Hum | Airflow | IrregularClicks, [], "high", 40);
        yield return Together(6019, "fridge-and-air-conditioner", "turn-signal-saab", 5, "A refrigerator, an air conditioner and a turn signal.", CaseGroup.MixedSources, true, LowTone | Airflow | RegularClicks, IrregularClicks | Varying | Hum, [], "high", 60, 20, 100, 0.8, 19);
        yield return Together(6020, "hdd-80gb-reading", "clock-with-room-noise", 0, "A running disk and a clock in a noisy room.", CaseGroup.MixedSources, true, Airflow | RegularClicks, HighTone | LowTone | Varying | Hum, disk, "medium", 24, 0.2, 12.7);
    }
}
