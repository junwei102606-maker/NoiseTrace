using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using static NoiseTrace.Evaluation.SoundCharacter;
using static NoiseTrace.Evaluation.Unseen.Loudness;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>8 healthy PCs in which one part can plainly be heard doing its work, and the readings show which.</summary>
internal static class NamedOrdinary
{
    private static Draft Well(Draft d, NoiseSource source, SoundCharacter hear, SoundCharacter also, params NoiseSource[] alsoRight) => d with
    {
        Group = CaseGroup.Normal, Expected = ExpectedAnswer.Source, Unusual = false, True = [source], Accept = [source, .. alsoRight], Hear = hear, Also = also,
    };

    private static readonly NoiseSource[] Air = [NoiseSource.UnspecifiedFan, NoiseSource.Airflow];

    public static IEnumerable<Draft> All()
    {
        yield return Well(Draft.Sim(3001, "usb", 25, Build.Gaming, "idle 15, game 34, idle 42, compute 30, idle 40", "The graphics card fan starts in the game and rushes, as it should; every other fan keeps its speed.",
            change: (pc, r) => { pc.CaseFans[1] = pc.CaseFans[1] with { Follows = Heat.Fixed }; pc.CpuFan = pc.CpuFan! with { From = 75, To = 95, LevelA = 30 }; pc.GpuFan = pc.GpuFan! with { StopsWhenCool = true, LevelA = 43, ToneDb = r.Range(1, 2), MinRpm = 900, MaxRpm = 2150 }; }),
            NoiseSource.GpuFan, Airflow, LowTone | Hum | Varying, Air);
        yield return Well(Draft.Sim(3002, "recorder", 24, Build.Office, "idle 17, render 25, idle 26, render 24, idle 22, render 22", "The processor fan speeds up under load and slows down again, without any other sound.",
            change: (pc, r) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { LevelA = 42, ToneDb = r.Range(1, 2), Blades = 9 }; }),
            NoiseSource.CpuFan, Airflow, LowTone | Hum | Varying, Air);
        yield return Well(Draft.Sim(3003, "usb", 23, r => { var pc = Build.WithDisk(r); pc.CpuFan = null; pc.CaseFans.Clear(); return pc; }, "idle 18, backup 28, idle 16, render 15, backup 26, office 16, copy 22", "A quiet PC whose disk can be heard seeking whenever files are saved, as every disk does.",
            change: (pc, _) => pc.Drives[1] = pc.Drives[1] with { SeekDb = 14 }),
            NoiseSource.HardDisk, IrregularClicks, Airflow | LowTone | Hum);
        yield return Well(Draft.Sim(3004, "laptop", 26, Build.Laptop, "idle 15, render 24, idle 27, compile 26, idle 22", "The fan of a laptop starts under load and rushes, as it should.",
            change: (pc, r) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { HasReading = true, LevelA = 44, ToneDb = r.Range(1, 2.5) }; }),
            NoiseSource.CpuFan, Airflow, LowTone | HighTone | Hum | Varying, Air);
        yield return Well(Draft.Sim(3005, "usb44", 25, Build.Office, "idle 22, idle 24, office 24, idle 25, idle 24", "A fan in the case rushes more or less, just as its owner turns the knob.",
            change: (pc, r) => { pc.Deep = true; pc.CaseFans[0] = pc.CaseFans[0] with { MaxRpm = 1500, LevelA = 41, ToneDb = r.Range(0.6, 1.6), Manual = [(0, 800), (22, 1420), (46, 950), (70, 1480), (95, 780)] }; }),
            NoiseSource.CaseFan, Airflow, LowTone | Hum | Varying, Air);
        yield return Well(Draft.Sim(3006, "recorder", 23, Build.Water, "idle 24, office 23, idle 24, office 24, idle 23", "The pump murmurs faster and slower, as its owner sets it; nothing about it is unusual.",
            change: (pc, r) => pc.Pump = pc.Pump! with { LevelA = 34, ToneDb = r.Range(1.4, 2.2), Manual = [(0, 1900), (24, 2850), (47, 2100), (71, 2950), (95, 1850)] }),
            NoiseSource.Pump, Airflow | LowTone, Hum | Varying, NoiseSource.Airflow);
        yield return Well(Draft.Sim(3007, "webcam", 26, Build.WithDisk, "idle 20, idle 18, copy 25, idle 20, copy 25, idle 18", "Guided recording: a disk works while files are copied and rests afterwards, with the usual sounds.",
            change: (pc, _) => pc.Drives[1] = pc.Drives[1] with { SeekDb = 15 }, sound: (s, pc, r) => Around.Steps(s, pc, 12, r)) with { Guided = "environment" },
            NoiseSource.HardDisk, IrregularClicks, Airflow | LowTone | Hum);
        yield return Well(Draft.Sim(3008, "phone", 27, Build.GamingLaptop, "idle 16, compute 30, idle 29, compute 27, idle 26", "The graphics fan of a gaming laptop rushes while the graphics unit computes; a phone records it.",
            phone: new PhoneChain { Kbps = 32 }, change: (pc, r) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { From = 80, To = 98, HasReading = true, LevelA = 38 }; pc.GpuFan = pc.GpuFan! with { HasReading = true, LevelA = 45, ToneDb = r.Range(1, 2.5) }; }),
            NoiseSource.GpuFan, Airflow, LowTone | HighTone | Hum | Varying, Air);
    }
}

/// <summary>
/// 27 recordings with something to hear whose source these readings cannot show, or which does not come from the PC. Any single part named here
/// would be a guess.
/// </summary>
internal static class OpenCases
{
    private static Draft Open(Draft d, CaseGroup group, Loudness loudness, SoundCharacter hear, SoundCharacter also, NoiseSource[] accept, NoiseSource[] plausible, bool? unusual = true) => d with
    {
        Group = group, Expected = ExpectedAnswer.Undetermined, Unusual = unusual, Hear = hear, Also = also, Accept = accept, Plausible = plausible, Loudness = loudness,
    };

    private static Draft Outside(Draft d, Loudness loudness, SoundCharacter hear, SoundCharacter also, bool? unusual, params NoiseSource[] alsoRight) => d with
    {
        Group = CaseGroup.Environment, Expected = ExpectedAnswer.External, Unusual = unusual, Hear = hear, Also = also, Accept = [NoiseSource.EnvironmentOrExternal, .. alsoRight], Loudness = loudness,
    };

    private static float[] Load(Pc pc) => Fault.Between(pc.GpuW, pc.GpuIdleW + 0.12 * (pc.GpuMaxW - pc.GpuIdleW), pc.GpuMaxW * 0.96);

    public static IEnumerable<Draft> All()
    {
        NoiseSource[] electronics = [NoiseSource.GpuElectronics, NoiseSource.CpuPowerDelivery, NoiseSource.PowerSupplyElectronics];
        NoiseSource[] touching = [NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance];
        // How much memory it uses is all that is left to read of the graphics card.
        SensorRole[] card = [SensorRole.GpuLoad, SensorRole.GpuPower, SensorRole.GpuTemperature, SensorRole.GpuHotSpotTemperature, SensorRole.GpuCoreClock, SensorRole.GpuFanRpm, SensorRole.GpuFanPercent];

        // Missing readings.
        yield return Open(Draft.Sim(4001, "usb", 25, Build.Gaming, "idle 14, game 24, idle 13, render 18, game 23, idle 14, game 20", "A whine comes with every round of a game and not with rendering, but the work of the graphics card cannot be read.",
            change: (pc, _) => { pc.Hidden.UnionWith(card); pc.HasPlayback = true; }, sound: (s, pc, r) => Fault.Whine(s, r.Range(5600, 7900), 13, Load(pc), r)), CaseGroup.UnknownSound, Clear, HighTone, Airflow | LowTone | Hum, [], [NoiseSource.GpuElectronics, NoiseSource.PowerSupplyElectronics]);
        yield return Open(Draft.Sim(4002, "webcam", 28, Build.Office, "idle 30, render 24, idle 29, office 25", "A fan ticks at an even pace all the time; no speed of any fan can be read.",
            change: (pc, _) => pc.Deep = false, sound: (s, _, r) => Fault.Ticks(s, "some fan tick", Curve.Flat(s.N, r.Range(15.5, 18.5)), 14, Fault.Blade(r), r)), CaseGroup.UnknownSound, Clear, RegularClicks, Airflow | LowTone | Hum | HighTone, touching, [NoiseSource.CaseFan, NoiseSource.CpuFan, NoiseSource.PowerSupplyFan]);
        yield return Open(Draft.Sim(4003, "laptop", 26, Build.Laptop, "office 21 @ac, idle 20 @bat, office 22 @ac, idle 18 @bat, idle 21 @ac", "Something whines at times; whether the charger was connected is not known.",
            change: (pc, _) => { foreach (var role in new[] { SensorRole.AcOnline, SensorRole.BatteryRate, SensorRole.BatteryLevel }) pc.Hidden.Add(role); }, sound: (s, pc, r) => Fault.Whine(s, r.Range(6700, 9200), 13, Curve.Follow(pc.Ac, 0.3, 0.05), r)), CaseGroup.UnknownSound, Clear, HighTone, Airflow | LowTone | Hum, [], [NoiseSource.ChargerOrAdapter, NoiseSource.CpuPowerDelivery]);
        yield return Open(Draft.Sim(4004, "phone", 27, Build.Gaming, "idle 14, both 26, idle 27, both 25, idle 24", "Several fans speed up together and one of them rattles; none of their speeds can be read, and a phone recorded it.",
            phone: new PhoneChain { Gain = true, Kbps = 32 }, change: (pc, _) => { pc.Deep = false; pc.Hidden.Add(SensorRole.GpuFanRpm); pc.Hidden.Add(SensorRole.GpuFanPercent); }, sound: (s, pc, r) => Fault.Ticks(s, "rattle", Curve.Map(pc.CaseRpm[1], v => v / 60), 15, Fault.Bearing(r), r, uneven: 0.04, spread: 2.2)),
            CaseGroup.UnknownSound, Clear, RegularClicks, Airflow | LowTone | Hum, touching, [NoiseSource.CpuFan, NoiseSource.GpuFan, NoiseSource.CaseFan]);

        // Always the same.
        yield return Open(Draft.Sim(4005, "usb44", 25, Build.Gaming, "idle 18, game 25, render 20, idle 26, compute 22", "A tone that never changes, whatever the PC does.",
            sound: (s, _, r) => Fault.Whine(s, r.Range(6900, 8800), 13, Curve.Flat(s.N, 1), r)), CaseGroup.UnknownSound, Clear, HighTone, Airflow | LowTone | Hum, [], []);
        yield return Open(Draft.Sim(4006, "jack", 27, Build.Office, "idle 26, render 24, idle 28, office 25", "Strong mains hum, the same at rest and under load.",
            sound: (s, _, r) => Around.Hum(s, 13, 60, r, true, Place.Room, Curve.Flat(s.N, 1))), CaseGroup.UnknownSound, Clear, Hum, LowTone | Airflow, [NoiseSource.MainsHum], [NoiseSource.PowerSupplyElectronics, NoiseSource.ChargerOrAdapter, NoiseSource.EnvironmentOrExternal]);
        yield return Open(Draft.Sim(4007, "phone", 26, Build.Office, "office 32, idle 20, render 22, idle 24", "A soft hum that stays the same in all situations; the phone adds its own changes of loudness.",
            phone: new PhoneChain { Gain = true, Kbps = 24 }, sound: (s, _, r) => { Around.Hum(s, 8, 50, r, true, Place.Room, Curve.Flat(s.N, 1), 25, 2, 3, 4, 5, 6); Around.Typing(s, 38, r, (3, 28)); }), CaseGroup.UnknownSound, Weak, Hum | Airflow | IrregularClicks, LowTone | Varying, [NoiseSource.MainsHum], [NoiseSource.PowerSupplyElectronics, NoiseSource.ChargerOrAdapter, NoiseSource.EnvironmentOrExternal]);
        yield return Open(Draft.Sim(4008, "usb", 24, Build.Water, "idle 19, idle 20, game 24, idle 24, game 23, idle 20", "Guided recording: a steady tone in every step, much weaker away from the PC. It comes from the PC, but every part that could make it keeps its speed.",
            change: (pc, _) => pc.CaseFans[1] = pc.CaseFans[1] with { Follows = Heat.Fixed }, sound: (s, pc, r) => { Fault.Whine(s, r.Range(690, 820), 13, Curve.Flat(s.N, 1), r); Around.Steps(s, pc, 13, r); }) with { Guided = "environment" },
            CaseGroup.UnknownSound, Clear, LowTone, Airflow | Hum | HighTone | IrregularClicks, [NoiseSource.UnspecifiedFan], [NoiseSource.Pump, NoiseSource.CaseFan, NoiseSource.PowerSupplyFan, NoiseSource.PowerSupplyElectronics]);

        // Everything moves together.
        yield return Open(Draft.Sim(4009, "recorder", 24, Build.Gaming, "idle 16, both 23, idle 17, both 22, idle 16, both 21", "Processor and graphics card always work at the same time, and something whines then.",
            sound: (s, pc, r) => { var hz = r.Range(4400, 6200); Fault.Whine(s, hz, 13, Load(pc), r); Fault.Whine(s, hz * 1.633, 7, Load(pc), r); }), CaseGroup.UnknownSound, Clear, HighTone, Airflow | LowTone | Hum, [], electronics);
        yield return Open(Draft.Sim(4010, "usb", 25, Build.Office, "idle 20, render 25, idle 27, render 24, idle 24", "Two fans on one control signal turn equally fast; one of them ticks.",
            change: (pc, _) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { MinRpm = 760, MaxRpm = 1650, Blades = 9, RiseSeconds = 2.5, FallSeconds = 5 }; pc.CaseFans[0] = pc.CpuFan with { Name = "System Fan #1", LevelA = 29 }; },
            sound: (s, pc, r) => Fault.Ticks(s, "one of two", Curve.Map(pc.CpuRpm, v => v / 60), 14, Fault.Blade(r), r)), CaseGroup.UnknownSound, Clear, RegularClicks, Airflow | LowTone | Hum | HighTone, touching, [NoiseSource.CpuFan, NoiseSource.CaseFan]);
        yield return Open(Draft.Sim(4011, "laptop", 27, Build.Water, "idle 18, render 25, idle 27, render 24, idle 24", "Pump and radiator fan follow the same temperature; one of the two hums.",
            change: (pc, _) => { pc.Pump = pc.Pump! with { Follows = Heat.Cpu, MinRpm = 1500, MaxRpm = 2800, From = 46, To = 78, RiseSeconds = 4, FallSeconds = 8 }; pc.CpuFan = pc.CpuFan! with { MinRpm = 700, MaxRpm = 1307, From = 46, To = 78, RiseSeconds = 4, FallSeconds = 8, Blades = 15 }; },
            sound: (s, pc, r) => Fault.Howl(s, pc.PumpRpm, 7, 13, r, exponent: 40)), CaseGroup.UnknownSound, Clear, LowTone, Airflow | Hum | Varying, [NoiseSource.UnspecifiedFan], [NoiseSource.Pump, NoiseSource.CpuFan]);

        // Too little or contradictory.
        yield return Open(Draft.Sim(4012, "phone", 27, Build.Gaming, "idle 13, game 20, idle 15, game 21, render 14, idle 18, game 19, idle 14", "A whine in one round of a game and once at rest, but not in the other rounds.",
            phone: new PhoneChain { Kbps = 24 }, sound: (s, _, r) => Fault.Whine(s, r.Range(3500, 5100), 14, Curve.Gate(s.N, 0.4, (16, 33), (84, 98)), r)), CaseGroup.SeveralChanges, Clear, HighTone, Airflow | LowTone | Hum, [], []);
        yield return Open(Draft.Sim(4013, "usb", 25, Build.Gaming, "idle 29, game 25, idle 66", "A whine begins with the only round of a game and stays when the game is over.",
            change: (pc, _) => { pc.GpuFan = pc.GpuFan! with { StopsWhenCool = false, FallSeconds = 3 }; pc.CaseFans[1] = pc.CaseFans[1] with { FallSeconds = 4 }; }, sound: (s, _, r) => Fault.Whine(s, r.Range(7600, 9900), 13, Curve.Gate(s.N, 0.5, (30.5, 300)), r)), CaseGroup.UnknownSound, Clear, HighTone, Airflow | LowTone | Hum, [], electronics);
        yield return Open(Draft.Sim(4014, "usb44", 25, Build.Office, "idle 16, copy 24, idle 18, render 17, copy 25, idle 14, scan 20", "Clicks like those of a disk go with the accesses, but the only drive reports to have no moving parts.",
            change: (pc, _) => pc.Drives[0] = new Drive("Samsung SSD 860 EVO", false), sound: (s, pc, r) => Fault.Ticks(s, "clicks", Curve.Flat(s.N, 1.6), 19, Fault.Head(r), r, Fault.Between(pc.DriveBusy[0], 20, 40), uneven: 0.12)), CaseGroup.SeveralChanges, Clear, RegularClicks, IrregularClicks | Airflow | LowTone | Hum, [NoiseSource.MechanicalContactOrResonance], [NoiseSource.HardDisk, NoiseSource.MechanicalContactOrResonance, NoiseSource.EnvironmentOrExternal]);
        yield return Open(Draft.Sim(4015, "phone", 27, Build.WithDisk, "idle 31, office 30, scan 21, idle 34", "Four single knocks in two minutes, at no special moment.",
            phone: new PhoneChain { SuppressionDb = 8, Kbps = 32 }, change: (pc, _) => pc.Drives[1] = pc.Drives[1] with { SeekDb = 3 }, sound: (s, _, r) => Fault.Knocks(s, "knock", [14.2, 41.7, 88.9, 109.3], 24, Fault.Head(r), r, IrregularClicks)), CaseGroup.UnknownSound, Clear, IrregularClicks, Airflow | LowTone | Hum | Varying, [NoiseSource.MechanicalContactOrResonance], []);
        yield return Open(Draft.Sim(4016, "headset", 27, Build.Gaming, "idle 14, game 32", "A short, badly overdriven recording with a whine somewhere in it.",
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(2700, 3600), 17, Load(pc), r); s.OverdriveDb = 45 - s.Mic.Dbfs94; }), CaseGroup.PoorQuality, Clear, HighTone, Airflow | LowTone | Hum | Varying, [NoiseSource.CaptureArtifact], electronics) with { Extra = ["quality:overdriven"] };

        // A device in the room that happens to run while the PC works.
        yield return Open(Draft.Sim(4017, "usb", 26, Build.Gaming, "idle 24, game 34, idle 27, game 35, idle 15", "An air purifier runs twice, roughly while a game is played. Its hum fits the game, but none of the speeds that can be read.",
            sound: (s, _, r) => Around.Blower(s, 39, Curve.Follow(Curve.Gate(s.N, 0.5, (18, 53), (92, 124)), 1.2, 1.8), r, true, 131, 14)), CaseGroup.SeveralChanges, Clear, Airflow | LowTone, Hum | Varying, [NoiseSource.UnspecifiedFan, NoiseSource.Airflow, NoiseSource.EnvironmentOrExternal], [NoiseSource.GpuFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.EnvironmentOrExternal]);

        // Not from the PC.
        yield return Outside(Draft.Sim(4018, "usb", 25, Build.Gaming, "idle 14, game 27, idle 17, game 26, idle 15, game 22", "The loudspeakers play the sound of a game; the reading of the playback goes with it.",
            change: (pc, _) => pc.HasPlayback = true, sound: (s, pc, r) => Around.GameSound(s, 52, pc.Playback, r, true)), Clear, Varying, Airflow | LowTone | Hum | IrregularClicks | HighTone, null, NoiseSource.Airflow, NoiseSource.UnspecifiedFan);
        yield return Open(Draft.Sim(4019, "webcam", 28, Build.Gaming, "idle 15, game 28, idle 16, game 30, idle 15", "The loudspeakers play the sound of a game, and nothing tells that they do.",
            change: (pc, _) => pc.HasPlayback = false, sound: (s, pc, r) => Around.GameSound(s, 50, pc.Playback, r, true)), CaseGroup.Environment, Clear, Varying, Airflow | LowTone | Hum | IrregularClicks | HighTone, [NoiseSource.EnvironmentOrExternal, NoiseSource.Airflow, NoiseSource.UnspecifiedFan], [], null);
        yield return Outside(Draft.Sim(4020, "laptop", 27, Build.Laptop, "office 18, video 30, idle 13, video 31, office 17", "A laptop plays music videos through its own loudspeakers.",
            change: (pc, _) => pc.HasPlayback = true, sound: (s, pc, r) => Around.Music(s, 54, r, true, Curve.Map(pc.Playback, p => p / 45), Place.Room)), Clear, Varying, Airflow | LowTone | Hum | IrregularClicks | HighTone, null);
        yield return Outside(Draft.Sim(4021, "recorder", 25, Build.Office, "idle 22, render 23, office 24, render 21", "A radio plays in the room, whatever the PC does.",
            sound: (s, _, r) => Around.Music(s, 47, r, true)), Clear, Varying, Airflow | LowTone | Hum | IrregularClicks | HighTone, null);
        yield return Outside(Draft.Sim(4022, "phone", 27, Build.Gaming, "idle 21, game 26, idle 25, game 24", "Two people talk next to a PC; a phone records and cleans up.",
            phone: new PhoneChain { Gain = true, SuppressionDb = 11, Kbps = 24 }, sound: (s, _, r) => { Around.Voice(s, 60, false, r, true, spans: [(3, 14), (24, 41), (58, 70), (82, 91)]); Around.Voice(s, 56, true, r, true, spans: [(15, 23), (42, 57), (71, 81)]); }), Clear, Varying, Airflow | LowTone | Hum | HighTone | IrregularClicks, null) with { Extra = ["noise:voices"] };
        yield return Outside(Draft.Sim(4023, "jack", 27, Build.Office, "office 31, idle 19, render 25, idle 23", "A refrigerator hums in its own rhythm next to an office PC.",
            sound: (s, _, r) => Around.Hum(s, 13, 50, r, true, Place.Room, Curve.Gate(s.N, 0.5, (9, 34), (45, 60), (76, 91)))), Clear, Hum | LowTone, Airflow, true, NoiseSource.MainsHum);
        yield return Outside(Draft.Sim(4024, "phone", 27, Build.Gaming, "idle 24, game 27, idle 26, game 25", "A clock ticks in the room while the fans of the PC speed up and slow down.",
            phone: new PhoneChain { Gain = true, Kbps = 32 }, sound: (s, _, r) => Fault.Ticks(s, "clock", Curve.Flat(s.N, 2), 18, Fault.Cable(r), r, uneven: 0.004, missing: 0, spread: 0.7, place: Place.Room, pattern: [0, -4])), Clear, RegularClicks, Airflow | LowTone | Hum, true, NoiseSource.MechanicalContactOrResonance);
        yield return Outside(Draft.Sim(4025, "usb", 26, Build.Gaming, "idle 20, game 28, render 20, idle 26, game 20", "A device in the room beeps thinly for some seconds and pauses, in a rhythm of its own.",
            sound: (s, _, r) => Fault.Whine(s, r.Range(11200, 13600), 13, Curve.Of(s.N, t => t % 13.7 < 7.9 ? 1 : 0), r, place: Place.Room)), Clear, HighTone, Airflow | LowTone | Hum, true);
        yield return Outside(Draft.Sim(4026, "usb44", 24, Build.Office, "idle 21, idle 20, render 24, idle 23, render 22, idle 20", "Guided recording: an aquarium pump hums in the room, just as loud away from the PC as next to it.",
            sound: (s, pc, r) => { Around.Hum(s, 13, 50, r, true, Place.Room, Curve.Flat(s.N, 1), 25, 2, 4, 5, 6, 8, 10); Around.Steps(s, pc, 12, r); }) with { Guided = "environment" }, Clear, Hum | LowTone, Airflow | IrregularClicks, true, NoiseSource.MainsHum);
        yield return Outside(Draft.Sim(4027, "webcam", 27, Build.Mini, "idle 20, idle 21, render 24, idle 23, render 23, idle 20", "Guided recording: a tone is already there in the first step, with the microphone away from the PC, and stays as it is.",
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(3300, 4900), 13, Curve.Flat(s.N, 1), r, place: Place.Room); Around.Steps(s, pc, 13, r); }) with { Guided = "environment" }, Clear, HighTone, Airflow | LowTone | Hum | IrregularClicks, true);
    }
}
