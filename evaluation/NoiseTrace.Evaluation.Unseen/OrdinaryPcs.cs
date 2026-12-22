using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using static NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>45 PCs nobody would complain about, at work, in games and at rest, heard through every kind of microphone.</summary>
internal static class OrdinaryPcs
{
    private static Draft Fine(Draft d, SoundCharacter hear = Airflow, SoundCharacter also = LowTone | Hum) => d with
    {
        Group = CaseGroup.Normal, Expected = ExpectedAnswer.Nothing, Unusual = false, Hear = hear, Also = also, Sources = 0,
        // Typing, voices and weather are there to be heard; who says that they come from the room is right.
        Accept = [NoiseSource.UnspecifiedFan, NoiseSource.Airflow, .. also.HasFlag(Hum) || hear.HasFlag(Hum) ? [NoiseSource.MainsHum] : Array.Empty<NoiseSource>(), .. (hear & (IrregularClicks | Varying)) != 0 ? [NoiseSource.EnvironmentOrExternal] : Array.Empty<NoiseSource>()],
    };

    /// <summary>The clicks are those of a disk, not of somebody at a keyboard.</summary>
    private static Draft Disk(Draft d) => d with { Accept = [.. d.Accept.Where(a => a != NoiseSource.EnvironmentOrExternal), NoiseSource.HardDisk] };

    public static IEnumerable<Draft> All()
    {
        // Offices.
        yield return Fine(Draft.Sim(1001, "laptop", 28, Build.Office, "idle 21, office 32, idle 17, office 24", "An office PC next to a laptop that records; its owner works, then pauses.",
            sound: (s, _, r) => { Around.Typing(s, 33, r, (22, 51), (71, 93)); Around.Mouse(s, 27, 9, r); }), Airflow | IrregularClicks);
        yield return Fine(Draft.Sim(1002, "webcam", 30, Build.Office, "idle 74", "An office PC at rest, recorded with a webcam; the fan in the case is set a little slower on the way.",
            change: (pc, _) => { pc.Deep = true; pc.CaseFans[0] = pc.CaseFans[0] with { Manual = [(0, 1050), (24, 820), (52, 960)] }; }));
        yield return Fine(Draft.Sim(1003, "usb", 25, Build.Office, "office 46, idle 14, office 41", "Writing and reading at an office PC in a quiet room.",
            sound: (s, _, r) => { Around.Typing(s, 36, r, (2, 40), (63, 99)); Around.Thumps(s, 40, 3, r); }), Airflow | IrregularClicks);
        yield return Fine(Draft.Sim(1004, "jack", 27, Build.Office, "idle 26, office 28, video 31", "An office PC and a cheap analogue microphone that brings some mains hum of its own.",
            change: (pc, r) => pc.HumDb = r.Range(1, 2.4), sound: (s, _, r) => Around.Faint(s, 1000, 1.5, r, Place.Room)), Airflow, LowTone | Hum | HighTone);
        yield return Fine(Draft.Sim(1005, "headset", 28, Build.Office, "office 12, call 74, office 12", "A video call at an office PC with a headset.",
            sound: (s, _, r) => { Around.Voice(s, 62, true, r, spans: [(15, 31), (38, 52), (60, 79)]); Around.Mouse(s, 24, 5, r); }), Varying | Airflow, LowTone | Hum | IrregularClicks) with { Extra = ["noise:voices"] };
        yield return Fine(Draft.Sim(1006, "usb44", 27, Build.Office, "render 24, idle 21, render 26, idle 23", "An office PC computes twice; its fan gets faster and slower again.",
            change: (pc, _) => pc.Deep = false));
        yield return Fine(Draft.Sim(1007, "laptop", 31, Build.Office, "office 88", "Heavy typing and clicking next to an office PC.",
            sound: (s, _, r) => { Around.Typing(s, 41, r, (1, 86)); Around.Mouse(s, 33, 20, r); }), IrregularClicks | Airflow);
        yield return Fine(Draft.Sim(1008, "recorder", 24, Build.Office, "idle 35, office 34, idle 26", "An office PC by an open window with traffic in the distance.",
            sound: (s, _, r) => { Around.Cars(s, 34, 5, r); Around.Birds(s, 34, r); }), Airflow | Varying) with { Extra = ["noise:traffic", "noise:birds"] };
        yield return Fine(Draft.Sim(1009, "phone", 29, Build.Office, "idle 30, office 35, idle 20", "A phone lies next to an office PC; the connection to it is narrow.",
            phone: new PhoneChain { Gain = true, Kbps = 16, BandHz = 3900 }, sound: (s, _, r) => Around.Typing(s, 37, r, (31, 60))), Airflow | IrregularClicks);
        yield return Fine(Draft.Sim(1010, "usb", 26, Build.Office, "compile 58, idle 22, compile 40", "A developer's PC whose processor fan follows every short burst of work.",
            change: (pc, r) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { RiseSeconds = 1.2, FallSeconds = 2.2 }; }));

        // Gaming PCs.
        yield return Fine(Draft.Sim(1011, "usb", 25, Build.Gaming, "idle 16, game 34, idle 22, game 30, idle 21", "Two rounds of a game with headphones on; the fans rush clearly more while it runs.",
            change: (pc, _) => pc.HasPlayback = true));
        yield return Fine(Draft.Sim(1012, "webcam", 29, Build.Gaming, "idle 18, load 9, game 48, idle 27", "One long round of a game, recorded with a webcam."), Airflow, LowTone | Hum | HighTone);
        yield return Fine(Draft.Sim(1013, "phone", 28, Build.Gaming, "idle 15, game 40, idle 24, game 26", "A phone records a gaming PC and evens out its loudness.",
            phone: new PhoneChain { Gain = true }));
        yield return Fine(Draft.Sim(1014, "jack", 27, Build.Gaming, "idle 12, game 52, menu 16, game 28, idle 18", "A long evening of games with a sensitive analogue input that shows faint tones of the electronics.",
            sound: (s, pc, r) => { Around.Faint(s, r.Range(7000, 8800), 1.8, r, drive: Fault.Between(pc.GpuW, 60, pc.GpuMaxW)); Around.Faint(s, r.Range(11500, 13000), 0.5, r); }), Airflow, LowTone | Hum | HighTone);
        yield return Fine(Draft.Sim(1015, "headset", 30, Build.Gaming, "menu 14, game 44, menu 12, game 31", "A game in full swing; the headset on the desk hears the PC and the mouse.",
            sound: (s, _, r) => { Around.Mouse(s, 31, 45, r); Around.Typing(s, 30, r, (15, 56), (71, 99)); }), Airflow | IrregularClicks);
        yield return Fine(Draft.Sim(1016, "usb", 24, Build.Gaming, "idle 22, idle 24, game 33, idle 30", "Guided recording of a healthy gaming PC: room, idle, game, idle.",
            sound: (s, pc, r) => Around.Steps(s, pc, 12, r)) with { Guided = "environment" });
        yield return Fine(Draft.Sim(1017, "recorder", 23, Build.Gaming, "idle 18, game 26, idle 24, game 25, idle 22", "Guided comparison of idle and load on a healthy gaming PC.",
            sound: (s, pc, _) => Around.Compare(s, pc, "load", (_, n) => n == "game" ? ("load", "Load") : ("idle", "Idle"), 5)) with { Guided = "steps" });
        yield return Fine(Draft.Sim(1018, "phone", 27, Build.Gaming, "game 30, idle 22, game 33, idle 18", "A gaming PC heard over a phone with noise suppression and a low bit rate.",
            phone: new PhoneChain { SuppressionDb = 10, Kbps = 16 }), Airflow, LowTone | Hum | Varying);
        yield return Fine(Draft.Sim(1019, "usb44", 25, Build.Gaming, "idle 14, capped 45, idle 16, capped 38", "A game with a frame limit; the graphics card works in waves.",
            change: (pc, _) => pc.HasFrameRate = true, sound: (s, pc, r) => Around.Faint(s, r.Range(3600, 5200), 1.0, r, drive: Fault.Between(pc.GpuW, 40, pc.GpuMaxW * 0.8))), Airflow, LowTone | Hum | HighTone);
        yield return Fine(Draft.Sim(1020, "laptop", 28, Build.Gaming, "idle 25, render 28, game 34, idle 25", "Rendering, then a game, on a well cooled PC."), Airflow, LowTone | Hum | HighTone);
        yield return Fine(Draft.Sim(1021, "phone", 26, Build.Gaming, "idle 20, idle 21, game 30, idle 26, game 27, idle 24", "Guided recording of a healthy gaming PC with a phone.",
            phone: new PhoneChain { Gain = true, Kbps = 24 }, sound: (s, pc, r) => Around.Steps(s, pc, 11, r)) with { Guided = "environment" });

        // Laptops.
        yield return Fine(Draft.Sim(1022, "laptop", 26, Build.Laptop, "idle 26 @bat, office 22 @ac, office 20 @bat", "A thin laptop on battery and on its charger; its fan stands still."), Airflow);
        yield return Fine(Draft.Sim(1023, "laptop", 28, Build.Laptop, "video 28 @ac, video 32 @bat, idle 22 @ac", "A film on a laptop with earphones; the charger comes and goes without a sound."), Airflow);
        yield return Fine(Draft.Sim(1024, "laptop", 27, Build.Laptop, "idle 14, compile 44, idle 26, render 20, idle 16", "A laptop builds software; its fan starts and rushes."), Airflow, LowTone | HighTone | Hum);
        yield return Fine(Draft.Sim(1025, "phone", 25, Build.Laptop, "office 21 @bat, office 22 @ac, office 20 @bat, office 23 @ac", "Guided charger test with a charger that makes no noise.",
            phone: new PhoneChain { Kbps = 32 }, sound: (s, pc, r) => { Around.Compare(s, pc, "charger", (i, _) => i % 2 == 0 ? ("ac-off", "Unplugged") : ("ac-on", "Plugged in")); Around.Thumps(s, 38, 4, r); }) with { Guided = "steps" });
        yield return Fine(Draft.Sim(1026, "laptop", 29, Build.Laptop, "call 81", "A video call on a laptop.",
            sound: (s, _, r) => { Around.Voice(s, 58, false, r, spans: [(4, 22), (36, 47), (62, 78)]); Around.Voice(s, 51, true, r, spans: [(23, 35), (48, 60)]); }), Varying, Airflow | LowTone | Hum | HighTone) with { Extra = ["noise:voices"] };
        yield return Fine(Draft.Sim(1027, "headset", 28, Build.GamingLaptop, "idle 15, game 47, idle 25", "A gaming laptop under full load; both fans rush."), Airflow, LowTone | HighTone | Hum);
        yield return Fine(Draft.Sim(1028, "phone", 27, Build.GamingLaptop, "idle 12, game 36, idle 21, game 30", "A gaming laptop heard by a phone that suppresses steady noise.",
            phone: new PhoneChain { Gain = true, SuppressionDb = 12, Kbps = 24 }), Airflow, LowTone | HighTone | Hum | Varying);
        yield return Fine(Draft.Sim(1029, "usb", 25, Build.GamingLaptop, "idle 19, idle 20, game 32, idle 27", "Guided recording of a healthy gaming laptop.",
            sound: (s, pc, r) => Around.Steps(s, pc, 13, r)) with { Guided = "environment" }, Airflow, LowTone | HighTone | Hum);
        yield return Fine(Draft.Sim(1030, "laptop", 27, Build.GamingLaptop, "office 30, compute 26, office 30", "A gaming laptop between office work and a short computation.",
            change: (pc, _) => pc.HasPlayback = false), Airflow, LowTone | HighTone | Hum);

        // Small, old, silent and water-cooled PCs.
        yield return Fine(Draft.Sim(1031, "usb", 25, Build.Mini, "idle 20, scan 38, idle 19", "A mini PC scans its drive."), Airflow, LowTone | HighTone | Hum);
        yield return Fine(Draft.Sim(1032, "webcam", 31, Build.Mini, "office 71", "A mini PC under the monitor of an office desk.",
            sound: (s, _, r) => Around.Typing(s, 35, r, (3, 28), (40, 68))), Airflow | IrregularClicks, LowTone | HighTone | Hum);
        yield return Fine(Draft.Sim(1033, "phone", 28, Build.Mini, "idle 67", "A mini PC at rest, recorded with a phone.",
            phone: new PhoneChain { Gain = true, Kbps = 32 }), Airflow, LowTone | HighTone | Hum);
        yield return Disk(Fine(Draft.Sim(1034, "recorder", 24, Build.WithDisk, "backup 62, idle 19, backup 34", "A home server saves files; its disk seeks as disks do.", change: (pc, _) => { pc.CaseFans[0] = pc.CaseFans[0] with { ToneDb = -4 }; pc.CpuFan = pc.CpuFan! with { ToneDb = -3 }; }), Airflow | IrregularClicks));
        yield return Disk(Fine(Draft.Sim(1035, "usb", 25, Build.WithDisk, "idle 20, idle 18, copy 27, idle 24, copy 26, idle 21", "Guided recording of a healthy PC with a disk that copies files.",
            sound: (s, pc, r) => Around.Steps(s, pc, 12, r)) with { Guided = "environment" }, Airflow | IrregularClicks));
        yield return Disk(Fine(Draft.Sim(1036, "laptop", 28, Build.WithDisk, "office 42, scan 30, office 26", "An older PC with a disk during office work and a virus scan.",
            change: (pc, _) => pc.Drives[1] = pc.Drives[1] with { Reported = null }, sound: (s, _, r) => Around.Mouse(s, 30, 10, r)), Airflow | IrregularClicks));
        yield return Disk(Fine(Draft.Sim(1037, "webcam", 30, Build.WithDisk, "copy 35, idle 20, copy 30", "Files are copied to a disk; a webcam listens.",
            change: (pc, r) => pc.HumDb = r.Range(0, 2)), Airflow | IrregularClicks));
        yield return Fine(Draft.Sim(1038, "usb", 24, Build.Water, "idle 20, render 36, idle 30, render 25", "A water-cooled PC renders; the pump keeps its speed."));
        yield return Fine(Draft.Sim(1039, "phone", 26, Build.Water, "idle 13, game 42, idle 26, game 24", "A water-cooled PC in a game, recorded with a phone.",
            phone: new PhoneChain { SuppressionDb = 9 }), Airflow, LowTone | Hum | Varying);
        yield return Fine(Draft.Sim(1040, "laptop", 27, Build.Water, "idle 66", "A water-cooled PC at rest; its pump is quiet at every speed.",
            change: (pc, _) => pc.Pump = pc.Pump! with { ToneDb = -4, Manual = [(0, 2700), (17, 1900), (33, 2450), (50, 2050)] }));
        yield return Fine(Draft.Sim(1041, "usb", 23, Build.Silent, "idle 40, office 45", "A PC without fans in a room with a refrigerator behind the wall.",
            sound: (s, _, r) => Around.Blower(s, 23, Curve.Gate(s.N, 1.5, (24, 70)), r, false, 49.5, 0.5)), Airflow);
        yield return Fine(Draft.Sim(1042, "recorder", 22, Build.Silent, "video 52, idle 25", "A PC without fans while it rains outside.",
            sound: (s, _, r) => { Around.Rain(s, 33, r); Around.Cars(s, 33, 3, r); }), Airflow, LowTone | Hum | Varying) with { Extra = ["noise:rain"], Accept = [NoiseSource.Airflow, NoiseSource.EnvironmentOrExternal, NoiseSource.UnspecifiedFan] };
        yield return Fine(Draft.Sim(1043, "jack", 28, Build.Silent, "office 59, idle 17", "A PC without fans; the cheap input adds hum and a faint tone.",
            change: (pc, r) => (pc.HumDb, pc.MainsHz) = (r.Range(1.5, 2.8), 60), sound: (s, _, r) => { Around.Faint(s, r.Range(5200, 6400), 2.2, r, Place.Room); Around.Typing(s, 34, r, (5, 50)); }), Airflow | IrregularClicks, Hum | LowTone | HighTone);
        yield return Fine(Draft.Sim(1044, "phone", 28, Build.Office, "call 70, idle 12", "A call at an office PC; the phone on the desk cleans up the sound.",
            phone: new PhoneChain { Gain = true, SuppressionDb = 13, Kbps = 24 }, sound: (s, _, r) => { Around.Voice(s, 57, true, r, spans: [(2, 18), (30, 49), (57, 69)]); Around.Voice(s, 48, false, r, spans: [(19, 29), (50, 56)]); }), Varying, Airflow | LowTone | Hum | HighTone) with { Extra = ["noise:voices"] };
        yield return Fine(Draft.Sim(1045, "usb44", 26, Build.Office, "idle 21, office 24, render 21, idle 26", "An office PC with a little hum from the power strip.",
            change: (pc, r) => { pc.HumDb = r.Range(1.8, 2.9); pc.Hidden.Add(SensorRole.CpuTemperature); }), Airflow, Hum | LowTone);
    }
}
