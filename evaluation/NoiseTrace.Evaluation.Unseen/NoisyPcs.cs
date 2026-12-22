using NoiseTrace.Core.Analysis;
using static NoiseTrace.Evaluation.SoundCharacter;
using static NoiseTrace.Evaluation.Unseen.Loudness;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>50 PCs with a noise their owner would complain about, where the readings are enough to name the part.</summary>
internal static class NoisyPcs
{
    private static Draft Bad(Draft d, NoiseSource source, Loudness loudness, SoundCharacter hear, SoundCharacter also, params NoiseSource[] alsoRight) => d with
    {
        Expected = ExpectedAnswer.Source, Unusual = true, True = [source], Accept = [source, .. alsoRight], Loudness = loudness, Hear = hear, Also = also,
    };

    private static Draft Both(Draft d, NoiseSource first, NoiseSource second, Loudness loudness, SoundCharacter hear, SoundCharacter also, params NoiseSource[] alsoRight) => d with
    {
        Group = CaseGroup.MixedSources, Expected = ExpectedAnswer.Source, Unusual = true, True = [first, second], Accept = [first, second, .. alsoRight], Loudness = loudness, Hear = hear, Also = also, Sources = 2,
    };

    /// <summary>With the total power among the readings the power supply would fit as well as the part itself.</summary>
    private static void NoTotal(Pc pc, Rng r) => pc.HasSystemPower = false;

    private static float[] GpuPower(Pc pc) => Fault.Between(pc.GpuW, pc.GpuIdleW + 0.12 * (pc.GpuMaxW - pc.GpuIdleW), pc.GpuMaxW * 0.96);
    private static float[] CpuPower(Pc pc) => Fault.Between(pc.CpuW, pc.CpuIdleW + 0.3 * (pc.CpuMaxW - pc.CpuIdleW), pc.CpuMaxW * 0.95);

    public static IEnumerable<Draft> All() => [.. Graphics(), .. Supplies(), .. Fans(), .. PumpsAndDisks(), .. Pairs()];

    private static IEnumerable<Draft> Graphics()
    {
        yield return Bad(Draft.Sim(2001, "usb", 25, Build.Gaming, "idle 14, game 24, idle 12, render 20, game 22, idle 10, game 18", "The graphics card whines in every round of a game and is silent while the processor renders.",
            sound: (s, pc, r) => { var hz = r.Range(6100, 7600); Fault.Whine(s, hz, 13, GpuPower(pc), r); Fault.Whine(s, hz * 1.417, 8, GpuPower(pc), r); }), NoiseSource.GpuElectronics, Clear, HighTone, Airflow | LowTone | Hum);
        yield return Bad(Draft.Sim(2002, "laptop", 27, Build.Gaming, "idle 13, game 21, render 17, idle 12, game 23, idle 11, game 19", "A soft whine of the graphics card hides in the rush of the fans during games.",
            sound: (s, pc, r) => Fault.Whine(s, r.Range(3300, 4600), 6.5, GpuPower(pc), r, widthHz: 6)), NoiseSource.GpuElectronics, Weak, HighTone | Airflow, LowTone | Hum);
        yield return Bad(Draft.Sim(2003, "jack", 27, Build.Gaming, "idle 15, menu 18, game 24, idle 9, menu 16, render 15, menu 17, game 20", "The graphics card buzzes in step with the frame rate, loudest in the menu with its many hundred frames per second.",
            change: (pc, _) => pc.HasFrameRate = true,
            sound: (s, pc, r) => Fault.Comb(s, Curve.Map(pc.Fps, f => float.IsNaN((float)f) ? 520 : f), [2, 3, 4, 5, 6, 7, 8, 9, 10, 12], r.Range(2700, 3500), 5, 12, Curve.Map(pc.When("menu"), pc.When("game"), (m, g) => Math.Max(m, 0.55 * g)), r, jitterCents: 3)), NoiseSource.GpuElectronics, Clear, HighTone, Airflow | LowTone | Hum | Varying);
        yield return Bad(Draft.Sim(2004, "phone", 27, Build.Gaming, "idle 12, compute 20, idle 14, render 18, compute 22, idle 12, compute 16", "The graphics card squeals while it computes; a phone sends the sound at a low bit rate.",
            change: NoTotal, phone: new PhoneChain { Kbps = 24 }, sound: (s, pc, r) => Fault.Whine(s, r.Range(2300, 3400), 17, GpuPower(pc), r, widthHz: 14)), NoiseSource.GpuElectronics, Clear, HighTone, Airflow | LowTone | Hum);
        yield return Bad(Draft.Sim(2005, "recorder", 24, Build.Gaming, "capped 36, idle 14, capped 30, render 16, idle 10, capped 29", "A very high, thin whine of the graphics card that gets stronger and weaker with its power.",
            change: NoTotal, sound: (s, pc, r) => Fault.Whine(s, r.Range(9800, 12600), 10.5, Fault.Between(pc.GpuW, 45, pc.GpuMaxW * 0.8), r, rangeDb: 24)), NoiseSource.GpuElectronics, Weak, HighTone | Airflow, LowTone | Hum);
        yield return Bad(Draft.Sim(2006, "usb44", 25, Build.Gaming, "idle 17, idle 18, game 23, idle 20, render 19, idle 17, game 22, idle 18", "Guided recording: the graphics card whines in both rounds of a game, but neither at rest nor while the processor renders.",
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(4900, 6300), 12, GpuPower(pc), r, shiftCents: 60); Around.Steps(s, pc, 12, r); }) with { Guided = "environment" }, NoiseSource.GpuElectronics, Clear, HighTone, Airflow | LowTone | Hum | IrregularClicks);
        yield return Bad(Draft.Sim(2007, "laptop", 28, Build.GamingLaptop, "idle 15, game 22, light 14, idle 9, compute 21, render 17, idle 10, game 20", "A gaming laptop chirps softly from its graphics unit whenever that has work.",
            change: NoTotal, sound: (s, pc, r) => { var hz = r.Range(7300, 8900); Fault.Whine(s, hz, 6, GpuPower(pc), r); Fault.Whine(s, hz * 0.731, 5, GpuPower(pc), r, widthHz: 10); }), NoiseSource.GpuElectronics, Weak, HighTone | Airflow, LowTone | Hum);
        yield return Bad(Draft.Sim(2008, "phone", 28, Build.Gaming, "idle 11, game 17, idle 13, game 19, render 16, idle 10, game 18, idle 12", "The graphics card whines in a game; the phone raises quiet and suppresses steady sound.",
            phone: new PhoneChain { Gain = true, SuppressionDb = 9, Kbps = 32 }, sound: (s, pc, r) => Fault.Whine(s, r.Range(3700, 5400), 15, GpuPower(pc), r, widthHz: 4)), NoiseSource.GpuElectronics, Clear, HighTone, Airflow | LowTone | Hum | Varying);
    }

    private static IEnumerable<Draft> Supplies()
    {
        // Supply of the processor.
        yield return Bad(Draft.Sim(2009, "usb", 24, Build.Gaming, "idle 12, render 17, idle 11, compute 18, render 15, idle 12, render 18, idle 9", "Something near the processor whines while it renders; the graphics card at work changes nothing.",
            sound: (s, pc, r) => Fault.Whine(s, r.Range(8100, 10400), 12, CpuPower(pc), r)), NoiseSource.CpuPowerDelivery, Clear, HighTone, Airflow | LowTone | Hum);
        yield return Bad(Draft.Sim(2010, "recorder", 23, Build.Gaming, "idle 20, render 15, idle 18, compute 18, render 14, idle 19, render 16, idle 15", "A faint chirp near the processor that is there at rest and gone as soon as the processor works.",
            sound: (s, pc, r) => Fault.Whine(s, r.Range(4300, 6100), 7, Curve.Map(pc.CpuLoad, l => Math.Clamp((45 - l) / 30, 0, 1)), r, widthHz: 14)), NoiseSource.CpuPowerDelivery, Weak, HighTone | Airflow, LowTone | Hum);
        yield return Bad(Draft.Sim(2011, "laptop", 26, Build.Laptop, "idle 13 @bat, compile 26, idle 12, render 16, idle 14, compile 24, idle 10", "A laptop on battery whines in the rhythm of its processor.",
            change: NoTotal, sound: (s, pc, r) => { var hz = r.Range(5200, 6900); Fault.Whine(s, hz, 13, CpuPower(pc), r, shiftCents: 90); Fault.Whine(s, hz * 1.29, 8, CpuPower(pc), r); }), NoiseSource.CpuPowerDelivery, Clear, HighTone, Airflow | LowTone | Hum);
        yield return Bad(Draft.Sim(2012, "phone", 26, Build.Gaming, "idle 14, render 18, game 20, idle 13, render 19, idle 12, render 14", "A soft whine follows the processor; a phone records it.",
            phone: new PhoneChain { Kbps = 32 }, sound: (s, pc, r) => Fault.Whine(s, r.Range(2600, 3900), 7.5, Fault.Between(pc.CpuW, pc.CpuIdleW + 0.6 * (pc.CpuMaxW - pc.CpuIdleW), pc.CpuMaxW * 0.96), r, rangeDb: 34)), NoiseSource.CpuPowerDelivery, Weak, HighTone | Airflow, LowTone | Hum);
        yield return Bad(Draft.Sim(2013, "usb", 25, Build.Gaming, "idle 17, render 18, idle 16, compute 18, idle 16, render 18, idle 14, compute 16", "Guided comparison of rest, work for the processor and work for the graphics card; only the processor brings a soft whine.",
            change: (pc, _) => pc.CpuFan = pc.CpuFan! with { RiseSeconds = 6, FallSeconds = 12 }, sound: (s, pc, r) => { Fault.Whine(s, r.Range(10200, 12400), 7.5, CpuPower(pc), r); Around.Compare(s, pc, "load", (_, n) => n switch { "render" => ("load-cpu", "Processor at work"), "compute" => ("load-gpu", "Graphics card at work"), _ => ("idle", "Idle") }); }) with { Guided = "steps" }, NoiseSource.CpuPowerDelivery, Weak, HighTone | Airflow, LowTone | Hum);

        // Power supply: whatever draws power, wherever.
        yield return Bad(Draft.Sim(2014, "usb", 25, Build.Gaming, "idle 13, compute 18, render 18, both 18, idle 13, render 15, compute 16, idle 9", "The power supply whines with the total power, no matter which part draws it.",
            change: (pc, _) => { pc.HasSystemPower = true; (pc.CpuMaxW, pc.GpuMaxW) = (170, 190); },
            sound: (s, pc, r) => Fault.Whine(s, r.Range(2100, 3200), 15, Curve.Map(pc.TotalW, w => Math.Clamp((w - 110) / 230, 0, 1)), r, rangeDb: 22)), NoiseSource.PowerSupplyElectronics, Clear, HighTone, Airflow | LowTone | Hum);
        yield return Bad(Draft.Sim(2015, "laptop", 26, Build.Gaming, "idle 12, render 19, idle 11, compute 19, idle 12, both 17, idle 11, render 14, compute 14", "A weak whine comes with load of any kind, from the processor as well as from the graphics card.",
            change: (pc, _) => { pc.HasSystemPower = true; (pc.CpuMaxW, pc.GpuMaxW) = (160, 175); },
            sound: (s, pc, r) => Fault.Whine(s, r.Range(4700, 6600), 7.5, Curve.Map(pc.TotalW, w => Math.Clamp((w - 90) / 200, 0, 1)), r, rangeDb: 16)), NoiseSource.PowerSupplyElectronics, Weak, HighTone | Airflow, LowTone | Hum);
        yield return Bad(Draft.Sim(2016, "recorder", 24, Build.Gaming, "idle 14, both 17, idle 12, render 19, idle 11, compute 18, both 15, idle 12", "The power supply hums at multiples of the mains frequency, stronger with every kind of load.",
            change: (pc, _) => { pc.HasSystemPower = true; (pc.CpuMaxW, pc.GpuMaxW) = (165, 185); },
            sound: (s, pc, r) => Around.Hum(s, 13, 50, r, true, Place.Pc, Curve.Map(pc.TotalW, w => Math.Clamp((w - 95) / 220, 0, 1)), 20, 2, 4, 6, 8, 10, 12)), NoiseSource.PowerSupplyElectronics, Clear, Hum | LowTone, Airflow, NoiseSource.MainsHum);
        yield return Bad(Draft.Sim(2017, "usb", 24, Build.Gaming, "idle 17, idle 19, render 21, idle 18, compute 21, idle 17, both 20, idle 16", "Guided recording: processor, graphics card and both at once make the power supply whine.",
            change: (pc, _) => { pc.HasSystemPower = true; (pc.CpuMaxW, pc.GpuMaxW) = (175, 180); },
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(1500, 2400), 14, Curve.Map(pc.TotalW, w => Math.Clamp((w - 100) / 250, 0, 1)), r, rangeDb: 22); Around.Steps(s, pc, 12, r); }) with { Guided = "environment" }, NoiseSource.PowerSupplyElectronics, Clear, HighTone, Airflow | LowTone | Hum | IrregularClicks);

        // Chargers.
        yield return Bad(Draft.Sim(2018, "laptop", 26, Build.Laptop, "office 18 @bat, office 19 @ac, office 17 @bat, office 19 @ac, office 18 @bat, office 18 @ac", "Guided charger test: the charger whines whenever it is plugged in.",
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(6200, 8800), 13, Curve.Follow(pc.Ac, 0.3, 0.05), r); Around.Compare(s, pc, "charger", (i, _) => i % 2 == 0 ? ("ac-off", "Unplugged") : ("ac-on", "Plugged in")); }) with { Guided = "steps" }, NoiseSource.ChargerOrAdapter, Clear, HighTone, Airflow | LowTone | Hum);
        yield return Bad(Draft.Sim(2019, "usb", 25, Build.Laptop, "video 24 @ac, office 20 @bat, office 21 @ac, video 19 @bat, idle 18 @ac, office 17 @bat", "The charger of a laptop chirps faintly while it charges.",
            sound: (s, pc, r) => Fault.Whine(s, r.Range(9300, 11800), 7, Curve.Follow(pc.Ac, 0.5, 0.05), r, widthHz: 8)), NoiseSource.ChargerOrAdapter, Weak, HighTone | Airflow, LowTone | Hum | Varying);
        yield return Bad(Draft.Sim(2020, "recorder", 24, Build.Laptop, "idle 19 @bat, idle 18 @ac, office 18 @bat, office 20 @ac, idle 16 @bat, office 19 @ac", "The charger of a laptop hums at multiples of the mains frequency as soon as it is connected.",
            sound: (s, pc, r) => Around.Hum(s, 13, 60, r, true, Place.Pc, Curve.Follow(pc.Ac, 0.1, 0.05), 20, 2, 4, 6, 8, 12)), NoiseSource.ChargerOrAdapter, Clear, Hum | LowTone, Airflow, NoiseSource.MainsHum);
        yield return Bad(Draft.Sim(2021, "phone", 27, Build.Laptop, "office 17 @ac, office 18 @bat, idle 17 @ac, idle 15 @bat, render 19 @ac, render 15 @bat, idle 14 @ac", "The charger of a laptop whines while it is connected; a phone records and compresses the sound.",
            phone: new PhoneChain { Gain = true, Kbps = 16 }, sound: (s, pc, r) => Fault.Whine(s, r.Range(2900, 4300), 14, Curve.Follow(pc.Ac, 0.4, 0.05), r)), NoiseSource.ChargerOrAdapter, Clear, HighTone, Airflow | LowTone | Hum | Varying);
    }

    private static IEnumerable<Draft> Fans()
    {
        NoiseSource[] touching = [NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance];

        // Graphics card.
        yield return Bad(Draft.Sim(2022, "usb", 25, Build.Gaming, "idle 14, game 30, idle 26, game 27, idle 22", "A blade of the graphics card fan ticks once per turn, faster and slower with its speed; at rest the fan stands still.",
            change: (pc, _) => pc.GpuFan = pc.GpuFan! with { StopsWhenCool = true, MinRpm = 700, MaxRpm = 1650, FallSeconds = 3 },
            sound: (s, pc, r) => Fault.Ticks(s, "gpu fan tick", Curve.Map(pc.GpuRpm, v => v / 60), 14, Fault.Blade(r), r)), NoiseSource.GpuFan, Clear, RegularClicks, Airflow | LowTone | Hum | HighTone, touching);
        yield return Bad(Draft.Sim(2023, "laptop", 27, Build.Gaming, "idle 13, game 32, idle 28, compute 24, idle 24", "The graphics card fan howls where its blade tone meets a resonance on the way up and down.",
            change: (pc, _) => pc.GpuFan = pc.GpuFan! with { StopsWhenCool = false, MinRpm = 950, MaxRpm = 2050, Blades = 11, RiseSeconds = 4 },
            sound: (s, pc, r) => { Fault.Howl(s, pc.GpuRpm, 11, 14, r, 335, 3.2); Fault.Howl(s, pc.GpuRpm, 22, 8, r, 670, 3); }), NoiseSource.GpuFan, Clear, LowTone, Airflow | Hum | Varying, NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance);
        yield return Bad(Draft.Sim(2024, "phone", 28, Build.Gaming, "idle 12, game 28, idle 21, render 16, game 27, idle 18", "The bearing of the graphics card fan purrs softly, one swell per turn; a phone evens out the loudness.",
            phone: new PhoneChain { Gain = true }, change: (pc, _) => pc.GpuFan = pc.GpuFan! with { StopsWhenCool = true, MinRpm = 800 },
            sound: (s, pc, r) => Fault.Ticks(s, "gpu fan purr", Curve.Map(pc.GpuRpm, v => v / 60), 6, Fault.Bearing(r), r, uneven: 0.035, spread: 2.2)), NoiseSource.GpuFan, Weak, RegularClicks | Airflow, LowTone | Hum, touching);
        yield return Bad(Draft.Sim(2025, "recorder", 24, Build.Gaming, "idle 16, compute 27, idle 25, game 28, idle 22", "The graphics card fan whistles thinly; the whistle climbs and falls with its speed.",
            change: (pc, _) => pc.GpuFan = pc.GpuFan! with { StopsWhenCool = false, MinRpm = 1050, MaxRpm = 2300 },
            sound: (s, pc, r) => Fault.Howl(s, pc.GpuRpm, 72, 7, r, exponent: 28)), NoiseSource.GpuFan, Weak, HighTone | Airflow, LowTone | Hum | Varying, NoiseSource.UnspecifiedFan);
        yield return Bad(Draft.Sim(2026, "webcam", 28, Build.Gaming, "idle 16, idle 18, game 27, idle 25, game 26, idle 22", "Guided recording: a cable touches the graphics card fan, which only turns when the card is warm.",
            change: (pc, _) => pc.GpuFan = pc.GpuFan! with { StopsWhenCool = true, MinRpm = 800, FallSeconds = 3 },
            sound: (s, pc, r) => { Fault.Ticks(s, "gpu fan cable", Curve.Map(pc.GpuRpm, v => v / 60), 15, Fault.Cable(r), r, missing: 0.06); Around.Steps(s, pc, 11, r); }) with { Guided = "environment" }, NoiseSource.GpuFan, Clear, RegularClicks, Airflow | LowTone | Hum | HighTone | IrregularClicks, touching);

        // Processor.
        yield return Bad(Draft.Sim(2027, "usb", 26, Build.Office, "idle 18, render 26, idle 24, office 18, render 25, idle 20", "The processor fan ticks softly once per turn, at rest slowly, under load quickly.",
            change: (pc, _) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { MinRpm = 640, MaxRpm = 1600 }; }, sound: (s, pc, r) => Fault.Ticks(s, "cpu fan tick", Curve.Map(pc.CpuRpm, v => v / 60), 5.5, Fault.Bearing(r), r)), NoiseSource.CpuFan, Weak, RegularClicks | Airflow, LowTone | Hum, touching);
        yield return Bad(Draft.Sim(2028, "recorder", 23, Build.Office, "idle 15, render 28, idle 26, render 24, idle 24", "The processor fan hums loudly with a pitch that follows its speed.",
            change: (pc, _) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { Blades = 7, MinRpm = 900, MaxRpm = 2300, RiseSeconds = 3.5 }; },
            sound: (s, pc, r) => { Fault.Howl(s, pc.CpuRpm, 7, 13, r, exponent: 30); Fault.Howl(s, pc.CpuRpm, 14, 9, r, exponent: 34); }), NoiseSource.CpuFan, Clear, LowTone, Airflow | Hum | Varying, NoiseSource.UnspecifiedFan);
        yield return Bad(Draft.Sim(2029, "laptop", 27, Build.Laptop, "idle 14, render 25, idle 23, compile 27, idle 21", "The fan of a laptop scrapes; the sound comes, climbs and goes with its speed.",
            change: (pc, _) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { HasReading = true }; },
            sound: (s, pc, r) => { Fault.Howl(s, pc.CpuRpm, 31, 13, r, exponent: 35); Fault.Ticks(s, "laptop fan scrape", Curve.Map(pc.CpuRpm, v => v / 60), 10, Fault.Cable(r), r, uneven: 0.03); }), NoiseSource.CpuFan, Clear, HighTone | LowTone, RegularClicks | Airflow | Hum | Varying, touching);
        yield return Bad(Draft.Sim(2030, "usb44", 25, Build.Mini, "idle 17, render 24, idle 23, scan 19, render 23, idle 21", "The small fan of a mini PC sings with a thin tone that moves with its speed.",
            change: (pc, _) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { Blades = 23 }; },
            sound: (s, pc, r) => Fault.Howl(s, pc.CpuRpm, 23, 5, r, exponent: 30)), NoiseSource.CpuFan, Weak, HighTone | Airflow, LowTone | Hum | Varying, NoiseSource.UnspecifiedFan);
        yield return Bad(Draft.Sim(2031, "phone", 27, Build.Office, "idle 24, render 24, idle 30, render 22, idle 30", "The processor fan knocks only while it turns slowly; under load the knocking is gone.",
            phone: new PhoneChain { Kbps = 32 }, change: (pc, _) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { MinRpm = 680, MaxRpm = 2000, RiseSeconds = 2 }; },
            sound: (s, pc, r) => Fault.Ticks(s, "cpu fan knock", Curve.Map(pc.CpuRpm, v => v / 60), 15, Fault.Head(r), r, Curve.Map(pc.CpuRpm, v => Math.Clamp((1050 - v) / 150, 0, 1)))), NoiseSource.CpuFan, Clear, RegularClicks, Airflow | LowTone | Hum, touching);

        // Fans in the case.
        yield return Bad(Draft.Sim(2032, "usb", 25, Build.Office, "idle 24, office 25, idle 23, office 26, idle 22", "A fan in the case clicks once per turn; its owner turns its speed up and down.",
            change: (pc, _) => { pc.Deep = true; pc.CaseFans[0] = pc.CaseFans[0] with { MaxRpm = 1300, Manual = [(0, 690), (24, 1040), (49, 770), (72, 1260), (98, 850)] }; },
            sound: (s, pc, r) => Fault.Ticks(s, "case fan tick", Curve.Map(pc.CaseRpm[0], v => v / 60), 15, Fault.Blade(r), r)), NoiseSource.CaseFan, Clear, RegularClicks, Airflow | LowTone | Hum | HighTone, touching);
        yield return Bad(Draft.Sim(2033, "recorder", 24, Build.Gaming, "idle 23, office 24, idle 22, game 24, idle 24", "A fan in the case hums softly at some of the speeds its owner tries.",
            change: (pc, _) => pc.CaseFans[0] = pc.CaseFans[0] with { Blades = 9, MaxRpm = 1400, Manual = [(0, 820), (20, 1230), (41, 900), (63, 1310), (88, 760), (103, 1180)] },
            sound: (s, pc, r) => { Fault.Howl(s, pc.CaseRpm[0], 9, 7.5, r, 186, 3.5); Fault.Howl(s, pc.CaseRpm[0], 18, 5, r, 372, 3.5); }), NoiseSource.CaseFan, Weak, LowTone | Airflow, Hum, NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance);
        yield return Bad(Draft.Sim(2034, "jack", 26, Build.Gaming, "idle 17, render 27, idle 30, render 25, idle 27", "The rear fan rattles once per turn, unevenly; its speed follows the warmth in the case.",
            change: (pc, _) => pc.CaseFans[1] = pc.CaseFans[1] with { MinRpm = 520, MaxRpm = 1450, From = 42, To = 78, RiseSeconds = 7, FallSeconds = 11 },
            sound: (s, pc, r) => Fault.Ticks(s, "rear fan rattle", Curve.Map(pc.CaseRpm[1], v => v / 60), 15, Fault.Bearing(r), r, uneven: 0.05, spread: 2.6, missing: 0.07)), NoiseSource.CaseFan, Clear, RegularClicks, Airflow | LowTone | Hum | IrregularClicks, touching);
        yield return Bad(Draft.Sim(2035, "phone", 26, Build.Office, "idle 25, idle 24, office 25, idle 24, idle 23", "A fan in the case knocks softly; a phone hears it slow down and speed up.",
            phone: new PhoneChain { Gain = true, Kbps = 32 }, change: (pc, _) => { pc.Deep = true; pc.CaseFans[0] = pc.CaseFans[0] with { MaxRpm = 1200, Manual = [(0, 1150), (25, 720), (49, 960), (74, 640), (98, 1080)] }; },
            sound: (s, pc, r) => Fault.Ticks(s, "case fan knock", Curve.Map(pc.CaseRpm[0], v => v / 60), 6.5, Fault.Head(r), r, uneven: 0.015)), NoiseSource.CaseFan, Weak, RegularClicks | Airflow, LowTone | Hum, touching);
        yield return Bad(Draft.Sim(2036, "usb", 25, Build.Office, "idle 20, idle 21, idle 20, idle 21, idle 20, idle 21", "Guided comparison of two speeds of a fan in the case that howls when it is fast.",
            change: (pc, _) => { pc.Deep = true; pc.CaseFans[0] = pc.CaseFans[0] with { Blades = 7, MaxRpm = 1500, Manual = [(0, 760), (20, 1420), (41, 760), (61, 1420), (82, 760), (102, 1420)] }; },
            sound: (s, pc, r) => { Fault.Howl(s, pc.CaseRpm[0], 21, 13, r, exponent: 70); Fault.Howl(s, pc.CaseRpm[0], 14, 9, r, exponent: 60); Around.Compare(s, pc, "fan-speed", (i, _) => i % 2 == 0 ? ("fan-slow", "Slow") : ("fan-fast", "Fast"), 3); }) with { Guided = "steps" }, NoiseSource.CaseFan, Clear, LowTone, Airflow | Hum, NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance);
    }

    private static IEnumerable<Draft> PumpsAndDisks()
    {
        yield return Bad(Draft.Sim(2037, "usb", 25, Build.Water, "idle 24, office 23, render 24, idle 26, office 22", "The pump sings with a tone that changes with every speed its owner sets, whatever the PC does.",
            change: (pc, _) => pc.Pump = pc.Pump! with { Manual = [(0, 2850), (22, 2150), (44, 2600), (70, 1950), (95, 2850)] },
            sound: (s, pc, r) => { Fault.Howl(s, pc.PumpRpm, 12, 13, r, exponent: 30); Fault.Howl(s, pc.PumpRpm, 24, 8, r, exponent: 35); }), NoiseSource.Pump, Clear, LowTone, Airflow | Hum | HighTone);
        yield return Bad(Draft.Sim(2038, "recorder", 24, Build.Water, "idle 25, render 22, idle 24, office 24, idle 22", "The pump rattles softly, once per turn, at every speed.",
            change: (pc, _) => pc.Pump = pc.Pump! with { MaxRpm = 1900, Manual = [(0, 1750), (21, 1180), (48, 1520), (73, 1060), (96, 1800)] },
            sound: (s, pc, r) => Fault.Ticks(s, "pump rattle", Curve.Map(pc.PumpRpm, v => v / 60), 8, Fault.Head(r), r, uneven: 0.03)), NoiseSource.Pump, Weak, RegularClicks | Airflow, LowTone | Hum, NoiseSource.MechanicalContactOrResonance);
        yield return Bad(Draft.Sim(2039, "phone", 26, Build.Water, "office 24, idle 25, render 23, idle 24, office 23", "The motor of the pump whines thinly; a phone records how its owner changes the speed.",
            phone: new PhoneChain { Gain = true, Kbps = 24 }, change: (pc, _) => pc.Pump = pc.Pump! with { Manual = [(0, 2100), (24, 2800), (47, 1900), (73, 2550), (98, 2050)] },
            sound: (s, pc, r) => Fault.Howl(s, pc.PumpRpm, 60, 8, r, exponent: 30)), NoiseSource.Pump, Weak, HighTone | Airflow, LowTone | Hum | Varying);
        yield return Bad(Draft.Sim(2040, "usb44", 24, Build.Water, "idle 17, idle 19, render 24, idle 24, render 24, idle 23", "Guided recording: the pump speeds up under load and howls.",
            change: (pc, _) => pc.Pump = pc.Pump! with { Follows = Heat.Cpu, MinRpm = 1500, MaxRpm = 2900, From = 45, To = 72, RiseSeconds = 1.5, FallSeconds = 2 },
            sound: (s, pc, r) => { Fault.Howl(s, pc.PumpRpm, 18, 14, r, exponent: 60); Around.Steps(s, pc, 12, r); }) with { Guided = "environment" }, NoiseSource.Pump, Clear, LowTone, Airflow | HighTone | Hum | IrregularClicks);

        NoiseSource[] contact = [NoiseSource.MechanicalContactOrResonance];
        float[] Busy(Pc pc) => Fault.Between(pc.DriveBusy[1], 5, 55);
        yield return Bad(Draft.Sim(2041, "usb", 25, Build.WithDisk, "idle 16, copy 24, idle 17, render 18, copy 25, idle 14, scan 20", "The disk clicks about once per second, again and again, as long as it is asked for something.",
            sound: (s, pc, r) => Fault.Ticks(s, "retry", Curve.Flat(s.N, r.Range(1.0, 1.4)), 20, Fault.Head(r), r, Fault.Between(pc.DriveBusy[1], 20, 40), uneven: 0.01, missing: 0)), NoiseSource.HardDisk, Clear, RegularClicks, IrregularClicks | Airflow | LowTone | Hum, contact);
        yield return Bad(Draft.Sim(2042, "laptop", 27, Build.WithDisk, "idle 14, scan 25, render 17, idle 13, copy 23, office 16, backup 27", "The disk rattles and grinds loudly with every access.",
            sound: (s, pc, r) => s.Layers.Add(Pc.Seeks(s, pc.DriveBusy[1], 23, r, 34, true))), NoiseSource.HardDisk, Clear, IrregularClicks, Airflow | LowTone | Hum | RegularClicks, contact);
        yield return Bad(Draft.Sim(2043, "usb44", 25, Build.WithDisk, "idle 15, copy 22, render 16, idle 12, copy 23, office 17, copy 21, idle 11", "A thin squeal goes with the accesses of the disk.",
            change: (pc, _) => pc.Drives[1] = pc.Drives[1] with { Reported = null }, sound: (s, pc, r) => Fault.Whine(s, r.Range(3100, 4700), 9.5, Busy(pc), r, widthHz: 5)), NoiseSource.HardDisk, Weak, HighTone | Airflow, IrregularClicks | LowTone | Hum);
        yield return Bad(Draft.Sim(2044, "phone", 27, Build.WithDisk, "idle 13, backup 28, idle 15, render 16, scan 24, idle 14, copy 20", "The case buzzes in sympathy whenever the disk works; a phone listens.",
            phone: new PhoneChain { Gain = true, Kbps = 32 }, change: (pc, _) => pc.Drives[1] = pc.Drives[1] with { Rpm = 7200 },
            sound: (s, pc, r) => Fault.Comb(s, Curve.Flat(s.N, 120), [2, 3, 4, 5, 6, 7], 480, 5, 14, Busy(pc), r, jitterCents: 0.5)), NoiseSource.HardDisk, Clear, LowTone, Hum | IrregularClicks | Airflow, NoiseSource.MechanicalContactOrResonance);
        yield return Bad(Draft.Sim(2045, "jack", 27, Build.WithDisk, "office 15, copy 26, idle 16, scan 24, render 17, idle 12, copy 24", "The disk knocks five times in a row, stops, and tries again as long as something wants to read it.",
            change: (pc, _) => pc.Drives[1] = pc.Drives[1] with { Reported = null }, sound: (s, pc, r) =>
            {
                var row = r.Range(3.6, 4.6);
                Fault.Ticks(s, "retry row", Curve.Flat(s.N, 2.1), 21, Fault.Head(r), r, Curve.Map(Fault.Between(pc.DriveBusy[1], 20, 40), Curve.Of(s.N, t => t % row < 2.4 ? 1 : 0), Math.Min), uneven: 0.01, missing: 0);
            }), NoiseSource.HardDisk, Clear, RegularClicks, IrregularClicks | Airflow | LowTone | Hum, contact);
        yield return Bad(Draft.Sim(2046, "usb", 24, Build.WithDisk, "idle 19, copy 21, idle 18, copy 21, idle 18, copy 21", "Guided comparison: a disk crackles softly while files are copied; a solid-state drive works at the same time.",
            change: (pc, _) => { pc.Drives[0] = pc.Drives[0] with { Work = 0.5 }; pc.Drives[1] = pc.Drives[1] with { SeekDb = 2 }; },
            sound: (s, pc, r) => { Fault.Ticks(s, "crackle", Curve.Flat(s.N, 11), 7, Fault.Cable(r), r, Busy(pc), uneven: 0.3, spread: 3, missing: 0.1, trait: IrregularClicks); Around.Compare(s, pc, "disk", (_, n) => n == "copy" ? ("load", "Copying") : ("idle", "Idle")); }) with { Guided = "steps" }, NoiseSource.HardDisk, Weak, IrregularClicks | Airflow, LowTone | Hum | RegularClicks, contact);
    }

    private static IEnumerable<Draft> Pairs()
    {
        yield return Both(Draft.Sim(2047, "usb", 25, Build.Gaming, "idle 18, game 24, idle 22, render 18, game 23, idle 20", "The graphics card whines in the game, and a fan in the case clicks at whatever speed its owner sets.",
            change: (pc, _) => pc.CaseFans[0] = pc.CaseFans[0] with { MaxRpm = 1300, Manual = [(0, 700), (28, 1120), (55, 820), (84, 1250), (108, 760)] },
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(6500, 8300), 13, GpuPower(pc), r); Fault.Ticks(s, "case fan tick", Curve.Map(pc.CaseRpm[0], v => v / 60), 13, Fault.Bearing(r), r); }), NoiseSource.GpuElectronics, NoiseSource.CaseFan, Clear, HighTone | RegularClicks, Airflow | LowTone | Hum, NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance);
        yield return Both(Draft.Sim(2048, "laptop", 26, Build.Laptop, "idle 16 @bat, render 24 @bat, idle 21 @ac, office 17 @bat, render 23 @ac, idle 20 @bat, idle 14 @ac", "The charger of a laptop whines while connected, and its fan sings with a lower tone that moves with its speed.",
            change: (pc, _) => { pc.Deep = true; pc.CpuFan = pc.CpuFan! with { HasReading = true }; },
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(6800, 8700), 13, Curve.Follow(pc.Ac, 0.3, 0.05), r); Fault.Howl(s, pc.CpuRpm, 31, 13, r, exponent: 35); }), NoiseSource.ChargerOrAdapter, NoiseSource.CpuFan, Clear, HighTone, Airflow | LowTone | Hum | Varying, NoiseSource.UnspecifiedFan);
        yield return Both(Draft.Sim(2049, "phone", 26, r => { var pc = Build.Water(r); pc.Drives.Add(new Drive("ST4000DM004", true) { Rpm = 5400, SpinLevelA = 23, SeekDb = 5 }); pc.Drives[0] = pc.Drives[0] with { Work = 0.05 }; return pc; },
            "idle 17, copy 23, idle 20, render 19, copy 22, idle 21, copy 18", "The pump hums at each of its speeds, and the disk knocks whenever it works; a phone evens out the loudness.",
            phone: new PhoneChain { Gain = true }, change: (pc, _) => pc.Pump = pc.Pump! with { Manual = [(0, 2700), (29, 2000), (52, 2450), (88, 1850), (113, 2700)] },
            sound: (s, pc, r) => { Fault.Howl(s, pc.PumpRpm, 12, 13, r, exponent: 30); Fault.Ticks(s, "disk knock", Curve.Flat(s.N, r.Range(1.3, 1.7)), 20, Fault.Head(r), r, Fault.Between(pc.DriveBusy[1], 20, 40), uneven: 0.01, missing: 0); }), NoiseSource.HardDisk, NoiseSource.Pump, Clear, LowTone | RegularClicks, IrregularClicks | Airflow | Hum, NoiseSource.MechanicalContactOrResonance);
        yield return Both(Draft.Sim(2050, "jack", 26, Build.Gaming, "idle 13, render 20, idle 14, compute 26, idle 25, render 19, compute 24, idle 20", "Something near the processor whines when it renders; the fan of the graphics card ticks when that computes.",
            change: (pc, _) => { pc.GpuFan = pc.GpuFan! with { StopsWhenCool = true, MinRpm = 700, MaxRpm = 1700, FallSeconds = 3 }; pc.CpuFan = pc.CpuFan! with { RiseSeconds = 7, FallSeconds = 14 }; },
            sound: (s, pc, r) => { Fault.Whine(s, r.Range(5300, 7400), 13, CpuPower(pc), r); Fault.Ticks(s, "gpu fan tick", Curve.Map(pc.GpuRpm, v => v / 60), 14, Fault.Blade(r), r); }), NoiseSource.CpuPowerDelivery, NoiseSource.GpuFan, Clear, HighTone | RegularClicks, Airflow | LowTone | Hum, NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance);
    }
}
