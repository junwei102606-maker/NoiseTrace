using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Everyday;

/// <summary>
/// Locked cases about everyday PCs: 40 ordinary ones that nobody would complain about, 24 with a moderate, real noise and 30
/// around hard disks. Written without knowledge of the analysis, the labels decided before anything was measured. Only for
/// measuring a finished version.
/// </summary>
public static class EverydayCases
{
    internal sealed record Entry(int Number, string Description, Func<Rng, Scene> Make, string[] Conditions)
    {
        public ExpectedAnswer Expected { get; init; } = ExpectedAnswer.Nothing;
        public NoiseSource[] Sources { get; init; } = [];
        public NoiseSource[] Acceptable { get; init; } = [];
        public NoiseSource[] Plausible { get; init; } = [];
        public SoundCharacter Character { get; init; }
        public SoundCharacter Also { get; init; }

        public Scene Scene() => Make(Rng.For(Number, "scene"));
    }

    public static IReadOnlyList<EvaluationCase> Load() => [.. All().Select(x => new EvaluationCase
    {
        Id = x.Id, Description = x.Entry.Description, Kind = EvidenceKind.Simulated, Split = DataSplit.Test,
        Group = x.Entry.Expected switch
        {
            ExpectedAnswer.Nothing => CaseGroup.Normal, ExpectedAnswer.Source => CaseGroup.SingleSource, ExpectedAnswer.External => CaseGroup.Environment, _ => CaseGroup.UnknownSound,
        },
        Expected = x.Entry.Expected, TrueSources = x.Entry.Sources, AcceptableSources = x.Entry.Acceptable, PlausibleParts = x.Entry.Plausible,
        Character = x.Entry.Character, AlsoAcceptable = x.Entry.Also, Conditions = x.Entry.Conditions, Render = () => x.Entry.Scene().Render(),
    })];

    /// <summary>All cases in the order of their ids. The order is shuffled, so that an id says nothing.</summary>
    internal static IReadOnlyList<(string Id, Entry Entry)> All()
    {
        Entry[] entries = [.. Shuffled([.. Ordinary(), .. Noisy(), .. Unclear()], 64), .. Shuffled([.. Disks(), .. NotTheDisk()], 30)];
        return [.. entries.Select((e, i) => ($"everyday-{i + 1:00}", e))];
    }

    private static Entry[] Shuffled(Entry[] entries, int seed)
    {
        var rng = Rng.For(seed, "order");
        for (var i = entries.Length - 1; i > 0; i--)
        {
            var j = rng.Int(0, i);
            (entries[i], entries[j]) = (entries[j], entries[i]);
        }
        return entries;
    }

    private static Entry Normal(int number, string description, Func<Rng, Scene> make, params string[] conditions) => new(number, description, make, conditions);

    private static Entry[] Ordinary() =>
    [
        Normal(1, "Quiet office PC, nobody works on it.", r => new() { Number = 1, Seconds = 120, Pc = Pc.Office(r), Mic = Mic.Desk(r), Room = new(27), Work = _ => { } }, "mic:desk"),
        Normal(2, "Office PC with a hard disk during office work.", r => new()
        {
            Number = 2, Seconds = 210, Pc = Pc.Office(r) with { Drives = [Drive.Disk(7200)], Driver = true }, Mic = Mic.Desk(r) with { Hum = 26 }, Room = new(29) { Chair = 0.8 },
            Work = w => w.Desk(8).Files(20, (3, 12), (10, 30)), SeekLevel = -1,
        }, "mic:desk", "disk:hdd"),
        Normal(3, "Office PC, typing and scrolling, webcam microphone.", r => new() { Number = 3, Seconds = 150, Pc = Pc.Office(r), Mic = Mic.Webcam(r), Room = new(31) { Typing = 5, Chair = 0.5 }, Work = w => w.Desk(7) }, "mic:webcam", "noise:typing"),
        Normal(4, "Office PC during a video call with two voices, headset microphone.", r => new()
        {
            Number = 4, Seconds = 180, Pc = Pc.Office(r), Mic = Mic.Headset(r), Room = new(30) { Talk = 88 },
            Work = w => { w.Busy(w.Cpu, 4, 176, 0.22, 0.2); w.Busy(w.Gpu, 4, 176, 0.12, 0.2); w.Desk(20); },
        }, "mic:headset", "noise:voices"),
        Normal(5, "Office PC with bursts of processor load, phone lying beside it.", r => new()
        {
            Number = 5, Seconds = 160, Pc = Pc.Office(r) with { Driver = true }, Mic = Mic.Phone(r), Room = new(28),
            Work = w => w.Bursts(w.Cpu, 12, (10, 26), (12, 25), (0.6, 1)),
        }, "mic:phone", "distance:near"),
        Normal(6, "Older office PC, first idle, then some work; the microphone cable picks up a trace of hum.", r => new()
        {
            Number = 6, Seconds = 200, Pc = Pc.Office(r) with { Drives = [Drive.Disk(5400)], Driver = false }, Mic = Mic.Desk(r) with { Hum = 28 }, Room = new(30) { Heating = true },
            Work = w => { w.Busy(w.Cpu, 80, 120, 0.7); w.Busy(w.Cpu, 150, 175, 0.9); w.Files(70, (4, 10), (15, 30)); }, SeekLevel = -2,
        }, "mic:desk", "disk:hdd", "noise:heating"),
        Normal(7, "Office PC by the window of a street.", r => new() { Number = 7, Seconds = 240, SampleRate = 44100, Pc = Pc.Office(r), Mic = Mic.Webcam(r), Room = new(31) { Cars = 4 }, Work = w => w.Desk(12) }, "mic:webcam", "noise:traffic"),
        Normal(8, "Quiet gaming PC through a whole game.", r => new()
        {
            Number = 8, Seconds = 260, Pc = Pc.Gaming(r).Change(SensorRole.GpuFanRpm, f => f with { LoudnessAtFastest = 38 }), Mic = Mic.Desk(r), Room = new(27),
            Work = w => w.Desk(15).Game(40, 215),
        }, "mic:desk"),
        Normal(9, "Louder but healthy gaming PC, two games one after the other, headset microphone.", r => new()
        {
            Number = 9, Seconds = 300, Pc = Pc.Gaming(r).Change(SensorRole.GpuFanRpm, f => f with { LoudnessAtFastest = 47, Fastest = 2400 }), Mic = Mic.Headset(r), Room = new(31),
            Work = w => { w.Game(25, 130, 0.97, 0.5); w.Game(170, 270, 0.9, 0.35); },
        }, "mic:headset"),
        Normal(10, "Gaming PC whose graphics fans stand still when idle, games started and left again.", r => new()
        {
            Number = 10, Seconds = 240, Pc = Pc.Gaming(r).Change(SensorRole.GpuFanRpm, f => f with { Stops = true }), Mic = Mic.Desk(r), Room = new(28) { Chair = 0.6 },
            Work = w => { w.Game(15, 60); w.Game(105, 150); w.Game(190, 228); },
        }, "mic:desk"),
        Normal(11, "Gaming PC during a game, webcam microphone with automatic gain.", r => new()
        {
            Number = 11, Seconds = 200, Pc = Pc.Gaming(r), Mic = Mic.Webcam(r) with { AutoGain = true }, Room = new(30) { Typing = 2 }, Work = w => w.Game(30, 160),
        }, "mic:webcam", "mic:auto-gain"),
        Normal(12, "Gaming PC at the other end of a room with a street outside, recorded with a phone.", r => new()
        {
            Number = 12, Seconds = 220, Pc = Pc.Gaming(r).Change(SensorRole.GpuFanRpm, f => f with { LoudnessAtFastest = 34 }).Change(SensorRole.CpuFanRpm, f => f with { LoudnessAtFastest = 29 }).Change(SensorRole.CaseFanRpm, f => f with { LoudnessAtFastest = 28 }),
            Mic = Mic.Phone(r), Room = new(32) { Cars = 3 }, Work = w => { w.Game(20, 95); w.Game(130, 200); },
        }, "mic:phone", "distance:far", "noise:traffic"),
        Normal(13, "Gaming with voice chat, headset with noise suppression.", r => new()
        {
            Number = 13, Seconds = 180, Pc = Pc.Gaming(r), Mic = Mic.Wireless(r) with { Suppression = 14 }, Room = new(30) { Talk = 90 }, Work = w => w.Game(20, 165, 0.93, 0.45),
        }, "mic:headset", "mic:noise-suppression", "noise:voices"),
        Normal(14, "Gaming PC computing pictures in short runs, good microphone in a quiet room.", r => new()
        {
            Number = 14, Seconds = 230, Pc = Pc.Gaming(r) with { Driver = true }, Mic = Mic.Studio(r), Room = new(24),
            Work = w => w.Bursts(w.Gpu, 10, (12, 28), (10, 24), (0.8, 1)).Bursts(w.Cpu, 6, (5, 15), (12, 30), (0.3, 0.8)),
        }, "mic:studio"),
        Normal(15, "Gaming PC with the trace of electronic whistle that every graphics card has.", r => new()
        {
            Number = 15, Seconds = 190, Pc = Pc.Gaming(r), Mic = Mic.Desk(r), Room = new(29), FaintWhistle = -1, Work = w => w.Bursts(w.Gpu, 15, (20, 40), (14, 26), (0.85, 1)).Desk(18),
        }, "mic:desk"),
        Normal(16, "Gaming PC, only the desktop is shown.", r => new() { Number = 16, Seconds = 100, Pc = Pc.Gaming(r), Mic = Mic.Headset(r), Room = new(29), Work = _ => { } }, "mic:headset"),
        Normal(17, "Gaming PC that loads its levels from a hard disk.", r => new()
        {
            Number = 17, Seconds = 240, Pc = Pc.Gaming(r) with { Drives = [Drive.Disk(7200)] }, Mic = Mic.Desk(r), Room = new(29), SeekLevel = 0,
            Work = w => { w.Game(30, 205); w.Files(10, (3, 9), (12, 35)); },
        }, "mic:desk", "disk:hdd"),
        Normal(18, "Gaming PC with a water cooler in good order.", r => new()
        {
            Number = 18, Seconds = 210, Pc = Cooled(Pc.Gaming(r)), Mic = Mic.Desk(r), Room = new(28), Work = w => w.Bursts(w.Cpu, 14, (15, 35), (14, 30), (0.6, 1)).Game(120, 185, 0.9, 0.5),
        }, "mic:desk"),
        Normal(19, "Guided test of a gaming PC: idle and load in turn.", r => new()
        {
            Number = 19, Seconds = 170, Pc = Pc.Gaming(r), Mic = Mic.Desk(r), Room = new(29), Work = w => w.Guided("idle", "load", 3, (a, b) => { w.Busy(w.Gpu, a, b, 0.97, 0.03); w.Busy(w.Cpu, a, b, 0.5); }),
        }, "mic:desk", "guided"),
        Normal(20, "Guided test of a louder but healthy gaming PC: idle and load in turn.", r => new()
        {
            Number = 20, Seconds = 200, Pc = Pc.Gaming(r).Change(SensorRole.GpuFanRpm, f => f with { LoudnessAtFastest = 46 }).Change(SensorRole.CpuFanRpm, f => f with { LoudnessAtFastest = 40 }),
            Mic = Mic.Webcam(r), Room = new(31), Work = w => w.Guided("idle", "load", 3, (a, b) => { w.Busy(w.Gpu, a, b, 0.98, 0.03); w.Busy(w.Cpu, a, b, 0.75); }),
        }, "mic:webcam", "guided"),
        Normal(21, "Laptop doing nothing, its own microphone.", r => new() { Number = 21, Seconds = 90, Pc = Pc.Laptop(r), Mic = Mic.Laptop(r), Room = new(28), Work = _ => { } }, "mic:laptop"),
        Normal(22, "Laptop during office work with typing, its own microphone.", r => new()
        {
            Number = 22, Seconds = 180, Pc = Pc.Laptop(r), Mic = Mic.Laptop(r), Room = new(30) { Typing = 6 }, Work = w => w.Desk(6),
        }, "mic:laptop", "noise:typing"),
        Normal(23, "Gaming laptop, its fans rush during the game as they should.", r => new()
        {
            Number = 23, Seconds = 240, Pc = Pc.Laptop(r, true), Mic = Mic.Laptop(r), Room = new(29), Work = w => { w.Game(20, 100, 0.95, 0.5); w.Game(145, 215, 0.95, 0.5); },
        }, "mic:laptop"),
        Normal(24, "Guided charger test of a laptop, nothing changes in its sound.", r => new()
        {
            Number = 24, Seconds = 150, Pc = Pc.Laptop(r), Mic = Mic.Laptop(r), Room = new(28), GuidedTestId = "charger", Work = w => Charger(w, 3),
        }, "mic:laptop", "guided"),
        Normal(25, "Guided charger test of a laptop with a phone beside it, some work in between.", r => new()
        {
            Number = 25, Seconds = 180, Pc = Pc.Laptop(r), Mic = Mic.Phone(r), Room = new(30) { Birds = 3 }, GuidedTestId = "charger", Work = w => { Charger(w, 3); w.Desk(12); },
        }, "mic:phone", "guided", "noise:birds"),
        Normal(26, "Laptop in a video call, microphone with noise suppression and automatic gain.", r => new()
        {
            Number = 26, Seconds = 170, Pc = Pc.Laptop(r), Mic = Mic.Laptop(r) with { Suppression = 12, AutoGain = true }, Room = new(30) { Talk = 60, Answer = 54 },
            Work = w => { w.Busy(w.Cpu, 3, 167, 0.35, 0.2); w.Busy(w.Gpu, 3, 167, 0.25, 0.2); },
        }, "mic:laptop", "mic:noise-suppression", "mic:auto-gain", "noise:voices"),
        Normal(27, "Laptop installing updates in bursts, webcam on the monitor above it.", r => new()
        {
            Number = 27, Seconds = 220, Pc = Pc.Laptop(r) with { PowerMeter = true }, Mic = Mic.Webcam(r), Room = new(29) { Chair = 0.5 },
            Work = w => w.Bursts(w.Cpu, 10, (12, 35), (12, 30), (0.5, 1)).Files(8, (4, 20), (8, 20)),
        }, "mic:webcam"),
        Normal(28, "Laptop on battery with a refrigerator behind the wall.", r => new()
        {
            Number = 28, Seconds = 200, Pc = Pc.Laptop(r), Mic = Mic.Laptop(r), Room = new(29) { Fridge = true }, Work = w => { w.Unplug(0, 201); w.Desk(15); },
        }, "mic:laptop", "noise:household"),
        Normal(29, "Mini PC, idle.", r => new() { Number = 29, Seconds = 110, Pc = Pc.Mini(r), Mic = Mic.Desk(r), Room = new(26), Work = _ => { } }, "mic:desk"),
        Normal(30, "Mini PC under changing work, its small fan follows softly.", r => new()
        {
            Number = 30, Seconds = 190, SampleRate = 44100, Pc = Pc.Mini(r) with { Driver = true }, Mic = Mic.Desk(r), Room = new(28), Work = w => w.Bursts(w.Cpu, 12, (10, 30), (10, 25), (0.5, 1)),
        }, "mic:desk"),
        Normal(31, "Guided test of a mini PC: idle and load in turn.", r => new()
        {
            Number = 31, Seconds = 160, Pc = Pc.Mini(r), Mic = Mic.Headset(r), Room = new(28), Work = w => w.Guided("idle", "load", 3, (a, b) => w.Busy(w.Cpu, a, b, 0.95)),
        }, "mic:headset", "guided"),
        Normal(32, "PC without any fan under changing work, good microphone in a quiet room.", r => new()
        {
            Number = 32, Seconds = 180, Pc = Pc.Passive(r), Mic = Mic.Studio(r) with { Hum = 20 }, Room = new(22), Work = w => w.Bursts(w.Cpu, 10, (12, 30), (12, 28), (0.5, 1)),
        }, "mic:studio"),
        Normal(33, "Guided test of a PC without any fan, with a trace of electronic whistle under load.", r => new()
        {
            Number = 33, Seconds = 150, Pc = Pc.Passive(r), Mic = Mic.Desk(r), Room = new(26), FaintWhistle = -2, Work = w => w.Guided("idle", "load", 3, (a, b) => w.Busy(w.Cpu, a, b, 0.95)),
        }, "mic:desk", "guided"),
        Normal(34, "PC making a backup to its hard disk.", r => new()
        {
            Number = 34, Seconds = 240, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(7200)] }, Mic = Mic.Desk(r), Room = new(29), SeekLevel = -3,
            Work = w => { w.Busy(w.Second, 20, 110, 0.85, 0.15); w.Busy(w.Second, 140, 215, 0.8, 0.15); w.Busy(w.Disk, 20, 110, 0.3, 0.2); w.Busy(w.Disk, 140, 215, 0.3, 0.2); w.Busy(w.Cpu, 20, 110, 0.15, 0.3); w.Busy(w.Cpu, 140, 215, 0.12, 0.3); },
        }, "mic:desk", "disk:hdd"),
        Normal(35, "PC copying files in several goes, webcam microphone.", r => new()
        {
            Number = 35, Seconds = 170, Pc = Pc.Office(r) with { Drives = [Drive.Disk(5400)] }, Mic = Mic.Webcam(r), Room = new(31) { Typing = 1.5 }, SeekLevel = -1, Work = w => w.Files(12, (8, 25), (10, 22)),
        }, "mic:webcam", "disk:hdd", "noise:typing"),
        Normal(36, "Living-room PC playing a film without sound, phone on the sofa, heating on.", r => new()
        {
            Number = 36, Seconds = 210, Pc = Pc.Office(r).Change(SensorRole.CpuFanRpm, f => f with { LoudnessAtFastest = 31 }).Change(SensorRole.CaseFanRpm, f => f with { LoudnessAtFastest = 21 }),
            Mic = Mic.Phone(r), Room = new(30) { Heating = true, Cars = 1 }, Work = w => { w.Busy(w.Gpu, 5, 205, 0.3, 0.1); w.Busy(w.Cpu, 5, 205, 0.12, 0.2); w.Desk(40); },
        }, "mic:phone", "distance:far", "noise:heating"),
        Normal(37, "Workstation computing in long runs, headset microphone.", r => new()
        {
            Number = 37, Seconds = 280, Pc = Pc.Workstation(r) with { Driver = true }, Mic = Mic.Headset(r), Room = new(31), Work = w => { w.Busy(w.Cpu, 25, 100, 0.97, 0.03); w.Busy(w.Cpu, 135, 170, 0.6, 0.1); w.Busy(w.Cpu, 205, 260, 0.97, 0.03); },
        }, "mic:headset"),
        Normal(38, "Guided test of a workstation, webcam microphone with automatic gain.", r => new()
        {
            Number = 38, Seconds = 220, Pc = Pc.Workstation(r), Mic = Mic.Webcam(r) with { AutoGain = true }, Room = new(31), Work = w => w.Guided("idle", "load", 4, (a, b) => { w.Busy(w.Cpu, a, b, 0.95, 0.03); w.Busy(w.Gpu, a, b, 0.6); }),
        }, "mic:webcam", "mic:auto-gain", "guided"),
        Normal(39, "Guided test of an office PC with a phone, birds outside.", r => new()
        {
            Number = 39, Seconds = 160, SampleRate = 44100, Pc = Pc.Office(r) with { Driver = true }, Mic = Mic.Phone(r), Room = new(30) { Birds = 4 }, Work = w => w.Guided("idle", "load", 3, (a, b) => w.Busy(w.Cpu, a, b, 0.95, 0.03)),
        }, "mic:phone", "guided", "noise:birds"),
        Normal(40, "Family PC in a room where people move about.", r => new()
        {
            Number = 40, Seconds = 200, Pc = Pc.Office(r), Mic = Mic.Webcam(r), Room = new(32) { Chair = 3, Birds = 2, Typing = 2, Answer = 44 }, Work = w => w.Desk(10),
        }, "mic:webcam", "noise:voices", "noise:birds"),
    ];

    private static Entry Known(int number, string description, NoiseSource source, SoundCharacter character, NoiseSource[] general, Func<Rng, Scene> make, params string[] conditions) =>
        new(number, description, make, conditions) { Expected = ExpectedAnswer.Source, Sources = [source], Acceptable = [source, .. general], Character = character, Also = SoundCharacter.Airflow };

    private static Entry[] Noisy() =>
    [
        Known(41, "The graphics card whistles whenever it computes; the processor works at other times.", NoiseSource.GpuElectronics, SoundCharacter.HighTone, [], r => new()
        {
            Number = 41, Seconds = 240, Pc = Pc.Gaming(r), Mic = Mic.Desk(r), Room = new(28),
            Work = w => w.Bursts(w.Gpu, 9, (12, 32), (10, 22), (0.85, 1)).Bursts(w.Cpu, 4, (5, 18), (8, 24), (0.3, 0.85)),
            Troubles = [new(Sort.Whine, NoiseSource.GpuElectronics, 12) { Hz = 3650, Partials = [(1.5, -5), (2, -4)], With = Follows.Gpu, BeatHz = 118, BeatDepth = 0.3 }],
        }, "mic:desk"),
        Known(42, "Guided test: a whine of the graphics card in every loaded part.", NoiseSource.GpuElectronics, SoundCharacter.HighTone, [], r => new()
        {
            Number = 42, Seconds = 190, Pc = Pc.Gaming(r), Mic = Mic.Headset(r), Room = new(30),
            Work = w => { w.Guided("idle", "load", 3, (a, b) => w.Busy(w.Gpu, a, b, 0.97, 0.03)); w.Bursts(w.Cpu, 5, (4, 14), (8, 22), (0.3, 0.8)); },
            Troubles = [new(Sort.Whine, NoiseSource.GpuElectronics, 11) { Hz = 6900, Partials = [(0.62, -4)], With = Follows.Gpu }],
        }, "mic:headset", "guided"),
        Known(43, "The graphics card buzzes in the rhythm of the pictures while a game runs.", NoiseSource.GpuElectronics, SoundCharacter.HighTone, [], r => new()
        {
            Number = 43, Seconds = 270, Pc = Pc.Gaming(r) with { Driver = true }, Mic = Mic.Webcam(r), Room = new(30) { Typing = 1 },
            Work = w => w.Bursts(w.Gpu, 14, (18, 42), (12, 26), (0.8, 1)).Bursts(w.Cpu, 8, (6, 20), (10, 26), (0.35, 0.9)),
            Troubles = [new(Sort.Whine, NoiseSource.GpuElectronics, 13) { Hz = 2480, Partials = [(2, -3), (3, -4), (4.1, -7)], With = Follows.Gpu, BeatHz = 72, BeatDepth = 0.55 }],
        }, "mic:webcam"),
        Known(44, "The power stage of the processor sings when the processor works.", NoiseSource.CpuPowerDelivery, SoundCharacter.HighTone, [], r => new()
        {
            Number = 44, Seconds = 210, Pc = Pc.Office(r) with { PowerMeter = true }, Mic = Mic.Desk(r), Room = new(28),
            Work = w => w.Bursts(w.Cpu, 8, (8, 24), (9, 20), (0.7, 1)).Bursts(w.Gpu, 15, (6, 14), (12, 30), (0.2, 0.7)).Files(5, (2, 8), (9, 20)),
            Troubles = [new(Sort.Whine, NoiseSource.CpuPowerDelivery, 12) { Hz = 5300, Partials = [(1.33, -5)], With = Follows.Cpu, Begins = 0.4 }],
        }, "mic:desk"),
        Known(45, "A laptop chirps from its processor supply under load.", NoiseSource.CpuPowerDelivery, SoundCharacter.HighTone, [], r => new()
        {
            Number = 45, Seconds = 180, Pc = Pc.Laptop(r) with { PowerMeter = true }, Mic = Mic.Laptop(r), Room = new(28),
            Work = w => w.Bursts(w.Cpu, 7, (7, 20), (8, 18), (0.65, 1)).Bursts(w.Gpu, 12, (5, 12), (10, 25), (0.2, 0.8)),
            Troubles = [new(Sort.Whine, NoiseSource.CpuPowerDelivery, 11) { Hz = 8200, With = Follows.Cpu, Begins = 0.4, BeatHz = 32, BeatDepth = 0.35 }],
        }, "mic:laptop"),
        Known(46, "The fan of the graphics card drones, louder and higher the faster it turns.", NoiseSource.GpuFan, SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], r => new()
        {
            Number = 46, Seconds = 260, Pc = Pc.Gaming(r).Change(SensorRole.GpuFanRpm, f => f with { Blades = 9, Stops = false, SpeedUp = 2, SlowDown = 4 }) with { HeatSeconds = 28 }, Mic = Mic.Desk(r), Room = new(29),
            Work = w => w.Bursts(w.Gpu, 14, (18, 36), (18, 32), (0.6, 1)).Bursts(w.Cpu, 5, (6, 20), (10, 28), (0.3, 0.8)),
            Troubles = [new(Sort.Drone, NoiseSource.GpuFan, 10) { Fan = SensorRole.GpuFanRpm, Partials = [(2, -3), (3, -7)], BeatDepth = 0.2 }],
        }, "mic:desk"),
        Known(47, "The graphics fans stand still when idle and hum as soon as they start.", NoiseSource.GpuFan, SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], r => new()
        {
            Number = 47, Seconds = 280, Pc = Pc.Gaming(r).Change(SensorRole.GpuFanRpm, f => f with { Blades = 11, Stops = true, SpeedUp = 1.5, SlowDown = 3 }) with { HeatSeconds = 22 }, Mic = Mic.Headset(r), Room = new(29),
            Work = w => w.Bursts(w.Gpu, 12, (22, 40), (24, 38), (0.75, 1)).Bursts(w.Cpu, 5, (6, 18), (10, 28), (0.3, 0.7)),
            Troubles = [new(Sort.Drone, NoiseSource.GpuFan, 12) { Fan = SensorRole.GpuFanRpm, Partials = [(2, -5)], BeatDepth = 0.15 }],
        }, "mic:headset"),
        Known(48, "A humming graphics fan, recorded with a phone.", NoiseSource.GpuFan, SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], r => new()
        {
            Number = 48, Seconds = 230, SampleRate = 44100, Pc = Pc.Gaming(r).Change(SensorRole.GpuFanRpm, f => f with { Blades = 13, Stops = false, SpeedUp = 2, SlowDown = 4 }) with { HeatSeconds = 30, Driver = false }, Mic = Mic.Phone(r), Room = new(30) { Cars = 1.5 },
            Work = w => w.Bursts(w.Gpu, 10, (16, 32), (16, 28), (0.55, 1)).Desk(14),
            Troubles = [new(Sort.Drone, NoiseSource.GpuFan, 11) { Fan = SensorRole.GpuFanRpm, Partials = [(2, -4)], BeatDepth = 0.1 }],
        }, "mic:phone", "noise:traffic"),
        Known(49, "The fan of the processor hums in step with its speed.", NoiseSource.CpuFan, SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], r => new()
        {
            Number = 49, Seconds = 220, Pc = Pc.Office(r).Change(SensorRole.CpuFanRpm, f => f with { Blades = 7, SpeedUp = 2, SlowDown = 4 }) with { Driver = true, HeatSeconds = 30, Interval = 1 }, Mic = Mic.Desk(r), Room = new(28),
            Work = w => w.Bursts(w.Cpu, 8, (14, 30), (14, 28), (0.5, 1)).Files(10, (3, 10), (10, 24)),
            Troubles = [new(Sort.Drone, NoiseSource.CpuFan, 13) { Fan = SensorRole.CpuFanRpm, Partials = [(2, -3), (3, -5)], BeatDepth = 0.2 }],
        }, "mic:desk"),
        Known(50, "The small fan of a laptop whirs with a pitch that rises and falls with its speed.", NoiseSource.CpuFan, SoundCharacter.HighTone, [NoiseSource.UnspecifiedFan], r => new()
        {
            Number = 50, Seconds = 200, Pc = Pc.Laptop(r).Change(SensorRole.CpuFanRpm, f => f with { Blades = 37, Shown = true, Stops = false }) with { PowerMeter = true, Interval = 1 }, Mic = Mic.Laptop(r), Room = new(29),
            Work = w => w.Bursts(w.Cpu, 8, (12, 28), (12, 24), (0.45, 1)),
            Troubles = [new(Sort.Drone, NoiseSource.CpuFan, 11) { Fan = SensorRole.CpuFanRpm, Partials = [(2, -6)] }],
        }, "mic:laptop"),
        Known(51, "A case fan drones when the case gets warm.", NoiseSource.CaseFan, SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], r => new()
        {
            Number = 51, Seconds = 270, Pc = WarmCase(Pc.Workstation(r)), Mic = Mic.Desk(r), Room = new(29),
            Work = w => w.Bursts(w.Cpu, 10, (16, 34), (18, 32), (0.5, 1)).Bursts(w.Gpu, 20, (8, 20), (15, 40), (0.3, 0.9)),
            Troubles = [new(Sort.Drone, NoiseSource.CaseFan, 12) { Fan = SensorRole.CaseFanRpm, Partials = [(2, -4), (3, -7)], BeatDepth = 0.25 }],
        }, "mic:desk"),
        Known(52, "The pump of a water cooler buzzes, more so when it speeds up.", NoiseSource.Pump, SoundCharacter.LowTone, [], r => new()
        {
            Number = 52, Seconds = 240, Pc = Cooled(Pc.Gaming(r)) with { HeatSeconds = 35 }, Mic = Mic.Desk(r), Room = new(28),
            Work = w => w.Bursts(w.Cpu, 9, (15, 32), (16, 30), (0.55, 1)).Bursts(w.Gpu, 20, (10, 24), (18, 40), (0.3, 0.8)),
            Troubles = [new(Sort.Drone, NoiseSource.Pump, 13) { Fan = SensorRole.PumpRpm, Partials = [(2, -2), (3, -3), (4, -5)], BeatDepth = 0.1 }],
        }, "mic:desk"),
        Known(53, "The hard disk chatters clearly whenever it works.", NoiseSource.HardDisk, SoundCharacter.IrregularClicks, [], r => new()
        {
            Number = 53, Seconds = 200, Pc = Pc.Office(r) with { Drives = [Drive.Disk(7200)] }, Mic = Mic.Desk(r), Room = new(27),
            Work = w => w.Files(8, (5, 16), (9, 20)).Bursts(w.Cpu, 14, (5, 14), (12, 30), (0.2, 0.7)),
            Troubles = [new(Sort.Chatter, NoiseSource.HardDisk, 5)],
        }, "mic:desk", "disk:hdd"),
        Known(54, "An old hard disk rattles while files are copied, webcam microphone.", NoiseSource.HardDisk, SoundCharacter.IrregularClicks, [], r => new()
        {
            Number = 54, Seconds = 230, Pc = Pc.Gaming(r) with { Drives = [Drive.Disk(5400)] }, Mic = Mic.Webcam(r), Room = new(30),
            Work = w => w.Files(12, (8, 26), (12, 28), 0.5, 1).Bursts(w.Gpu, 25, (15, 40), (25, 50), (0.3, 0.7)).Desk(25),
            Troubles = [new(Sort.Chatter, NoiseSource.HardDisk, 6) { Sharpness = 0.7 }],
        }, "mic:webcam", "disk:hdd"),
        Known(55, "Guided charger test: a buzz whenever the charger is connected.", NoiseSource.ChargerOrAdapter, SoundCharacter.Hum | SoundCharacter.LowTone, [NoiseSource.MainsHum], r => new()
        {
            Number = 55, Seconds = 180, Pc = Pc.Laptop(r), Mic = Mic.Laptop(r), Room = new(28), GuidedTestId = "charger", Work = w => { Charger(w, 3); w.Desk(14); },
            Troubles = [new(Sort.Hum, NoiseSource.ChargerOrAdapter, 12) { Hz = 300, Partials = [(2 / 3.0, -5), (5 / 3.0, -2), (7 / 3.0, -4), (3, -6)], WithCharger = true }],
        }, "mic:laptop", "guided"),
        Known(56, "The charger whistles; it is plugged in and out several times.", NoiseSource.ChargerOrAdapter, SoundCharacter.HighTone, [], r => new()
        {
            Number = 56, Seconds = 210, MainsHz = 60, Pc = Pc.Laptop(r), Mic = Mic.Phone(r), Room = new(29) { Typing = 1 },
            Work = w => { w.Unplug(0, 22); w.Unplug(51, 78); w.Unplug(104, 126); w.Unplug(160, 188); w.Desk(11); },
            Troubles = [new(Sort.Whine, NoiseSource.ChargerOrAdapter, 12) { Hz = 4450, Partials = [(2, -5)], WithCharger = true }],
        }, "mic:phone"),
    ];

    private static Entry Open(int number, string description, NoiseSource[] source, SoundCharacter character, NoiseSource[] shown, NoiseSource[] plausible, Func<Rng, Scene> make, params string[] conditions) =>
        new(number, description, make, conditions) { Expected = ExpectedAnswer.Undetermined, Sources = source, Acceptable = shown, Plausible = plausible, Character = character, Also = SoundCharacter.Airflow };

    private static Entry[] Unclear() =>
    [
        Open(57, "A whine under load, but processor and graphics card always work together.", [NoiseSource.GpuElectronics], SoundCharacter.HighTone, [], [NoiseSource.GpuElectronics, NoiseSource.CpuPowerDelivery, NoiseSource.PowerSupplyElectronics], r => new()
        {
            Number = 57, Seconds = 220, Pc = Pc.Gaming(r), Mic = Mic.Desk(r), Room = new(29),
            Work = w => Together(w, 10, (14, 30), (12, 24)),
            Troubles = [new(Sort.Whine, NoiseSource.GpuElectronics, 12) { Hz = 4700, Partials = [(1.4, -5)], With = Follows.Gpu, BeatHz = 90, BeatDepth = 0.3 }],
        }, "mic:desk"),
        Open(58, "A fan drones with the heat of the PC, but no fan speed can be read.", [NoiseSource.GpuFan], SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], [NoiseSource.GpuFan, NoiseSource.CpuFan, NoiseSource.CaseFan], r => new()
        {
            Number = 58, Seconds = 240, Pc = Pc.Gaming(r).Change(SensorRole.GpuFanRpm, f => f with { Blades = 9, Stops = false, Shown = false }) with { Driver = false, HeatSeconds = 30 }, Mic = Mic.Webcam(r), Room = new(30),
            Work = w => Together(w, 12, (18, 34), (18, 30)),
            Troubles = [new(Sort.Drone, NoiseSource.GpuFan, 13) { Fan = SensorRole.GpuFanRpm, Partials = [(2, -3), (3, -6)], BeatDepth = 0.2 }],
        }, "mic:webcam", "sensors:no-fan-speed"),
        Open(59, "A fine whistle that never changes, whatever the PC does.", [NoiseSource.PowerSupplyElectronics], SoundCharacter.HighTone, [], [NoiseSource.PowerSupplyElectronics, NoiseSource.ChargerOrAdapter, NoiseSource.EnvironmentOrExternal], r => new()
        {
            Number = 59, Seconds = 170, Pc = Pc.Office(r), Mic = Mic.Desk(r), Room = new(28), Work = w => w.Desk(9).Bursts(w.Cpu, 20, (8, 20), (15, 30), (0.4, 0.9)),
            Troubles = [new(Sort.Whine, NoiseSource.PowerSupplyElectronics, 11) { Hz = 7350 }],
        }, "mic:desk"),
        Open(60, "A fan hums at a fixed speed and none of its speeds can be read.", [NoiseSource.CaseFan], SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], [NoiseSource.CaseFan, NoiseSource.CpuFan, NoiseSource.PowerSupplyFan], r => new()
        {
            Number = 60, Seconds = 160, Pc = Pc.Office(r).Change(SensorRole.CaseFanRpm, f => f with { Blades = 9, Slowest = 1180, Fastest = 1220, Follows = Follows.Nothing, LoudnessAtFastest = 28 }) with { Driver = false }, Mic = Mic.Headset(r), Room = new(29),
            Work = w => w.Desk(9), Troubles = [new(Sort.Drone, NoiseSource.CaseFan, 12) { Fan = SensorRole.CaseFanRpm, Partials = [(2, -4), (3, -6)], BeatDepth = 0.2 }],
        }, "mic:headset", "sensors:no-fan-speed"),
        Open(61, "A steady mains hum.", [NoiseSource.PowerSupplyElectronics], SoundCharacter.Hum | SoundCharacter.LowTone, [NoiseSource.MainsHum], [NoiseSource.PowerSupplyElectronics, NoiseSource.ChargerOrAdapter, NoiseSource.EnvironmentOrExternal], r => new()
        {
            Number = 61, Seconds = 180, Pc = Pc.Office(r) with { Driver = true }, Mic = Mic.Desk(r), Room = new(28), Work = w => w.Desk(12).Bursts(w.Cpu, 25, (10, 25), (20, 35), (0.4, 1)),
            Troubles = [new(Sort.Hum, NoiseSource.PowerSupplyElectronics, 13) { Hz = 100, Partials = [(2, -2), (3, -3), (4, -6), (6, -7)] }],
        }, "mic:desk"),
        Open(62, "Irregular chattering, but the activity of the disk cannot be read.", [NoiseSource.HardDisk], SoundCharacter.IrregularClicks, [NoiseSource.MechanicalContactOrResonance], [NoiseSource.HardDisk, NoiseSource.MechanicalContactOrResonance], r => new()
        {
            Number = 62, Seconds = 190, Pc = Pc.Office(r) with { Drives = [Drive.Disk(7200) with { ShowsActivity = false, ShowsThroughput = false }] }, Mic = Mic.Desk(r), Room = new(28),
            Work = w => w.Files(6, (5, 18), (9, 20)).Bursts(w.Cpu, 13, (6, 16), (12, 28), (0.3, 0.8)), Troubles = [new(Sort.Chatter, NoiseSource.HardDisk, 6)],
        }, "mic:desk", "disk:hdd", "sensors:no-disk"),
        Open(63, "Two fans turn at the same speed on one connector, one of them hums.", [NoiseSource.CpuFan], SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], [NoiseSource.CpuFan, NoiseSource.CaseFan], r =>
        {
            var pc = Pc.Office(r) with { Driver = true, HeatSeconds = 30 };
            Fan Same(Fan f) => f with { Blades = 9, Slowest = 800, Fastest = 1700, Cool = 42, Hot = 68, SpeedUp = 2.5, SlowDown = 5, LoudnessAtFastest = 33 };
            return new()
            {
                Number = 63, Seconds = 230, Pc = pc.Change(SensorRole.CpuFanRpm, Same).Change(SensorRole.CaseFanRpm, Same), Mic = Mic.Webcam(r), Room = new(29),
                Work = w => w.Bursts(w.Cpu, 9, (15, 32), (15, 28), (0.5, 1)),
                Troubles = [new(Sort.Drone, NoiseSource.CpuFan, 13) { Fan = SensorRole.CpuFanRpm, Partials = [(2, -3), (3, -6)], BeatDepth = 0.2 }],
            };
        }, "mic:webcam"),
        Open(64, "Something ticks regularly against a fan, no fan speed can be read.", [NoiseSource.CaseFan], SoundCharacter.RegularClicks, [NoiseSource.UnspecifiedFan, NoiseSource.MechanicalContactOrResonance], [NoiseSource.CaseFan, NoiseSource.CpuFan, NoiseSource.PowerSupplyFan], r => new()
        {
            Number = 64, Seconds = 150, Pc = Pc.Office(r).Change(SensorRole.CaseFanRpm, f => f with { Slowest = 780, Fastest = 800, Follows = Follows.Nothing }) with { Driver = false }, Mic = Mic.Phone(r), Room = new(28),
            Work = w => w.Desk(10), Troubles = [new(Sort.Ticks, NoiseSource.CaseFan, 9) { Fan = SensorRole.CaseFanRpm, Hz = 1900 }],
        }, "mic:phone", "sensors:no-fan-speed"),
    ];

    private static Entry Platters(int number, string description, Func<Rng, Scene> make, bool hums, params string[] conditions) =>
        new(number, description, make, ["disk:hdd", .. conditions])
        {
            Expected = ExpectedAnswer.Source, Sources = [NoiseSource.HardDisk], Acceptable = [NoiseSource.HardDisk],
            Character = SoundCharacter.IrregularClicks | (hums ? SoundCharacter.LowTone : 0), Also = SoundCharacter.Airflow | (hums ? SoundCharacter.Hum : 0),
        };

    private static Trouble Chatter(double above, double density, double sharpness, int drive = -1) => new(Sort.Chatter, NoiseSource.HardDisk, above) { Density = density, Sharpness = sharpness, Drive = drive };

    private static Entry[] Disks() =>
    [
        Platters(65, "Dull, dense chatter of a data disk during copying.", r => new()
        {
            Number = 65, Seconds = 210, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(7200)] }, Mic = Mic.Desk(r), Room = new(28),
            Work = w => w.Files(8, (5, 18), (9, 20), second: true).Bursts(w.Cpu, 14, (5, 14), (12, 28), (0.2, 0.8)).Files(3, (2, 8), (8, 22)), Troubles = [Chatter(4, 1.4, 0.1)],
        }, false, "mic:desk"),
        Platters(66, "Single sharp seeks of a data disk beside a gaming PC at work.", r => new()
        {
            Number = 66, Seconds = 240, Pc = Pc.Gaming(r) with { Drives = [Drive.Solid(), Drive.Disk(7200)] }, Mic = Mic.Headset(r), Room = new(29),
            Work = w => w.Files(11, (8, 22), (10, 24), second: true).Bursts(w.Gpu, 20, (15, 35), (20, 40), (0.4, 0.9)), Troubles = [Chatter(11, 0.25, 0.95)],
        }, false, "mic:headset"),
        Platters(67, "Older laptop with only a hard disk, its own microphone.", r => new()
        {
            Number = 67, Seconds = 200, Pc = Pc.Laptop(r) with { Drives = [Drive.Disk(5400, "Hard disk 1 TB")] }, Mic = Mic.Laptop(r), Room = new(28), Work = w => w.Files(9, (5, 16), (10, 22)).Desk(16), Troubles = [Chatter(6, 0.9, 0.4)],
        }, false, "mic:laptop"),
        Platters(68, "An external disk starts to turn, hums, chatters and stops again.", r => new()
        {
            Number = 68, Seconds = 280, Pc = Pc.Mini(r) with { Drives = [Drive.Solid(), Drive.External(5400, 10)] }, Mic = Mic.Phone(r), Room = new(28),
            Work = w => w.Files(16, (12, 26), (24, 40), second: true).Bursts(w.Cpu, 10, (6, 18), (12, 30), (0.2, 0.7)),
            Troubles = [Chatter(5, 0.8, 0.35), new(Sort.Spindle, NoiseSource.HardDisk, 10) { Partials = [(2, -1), (4, -5)] }],
        }, true, "mic:phone", "disk:external"),
        Platters(69, "Two hard disks that chatter in turn.", r => new()
        {
            Number = 69, Seconds = 230, Pc = Pc.Office(r) with { Drives = [Drive.Disk(7200, "Hard disk 1 TB"), Drive.Disk(5400, "Hard disk 4 TB")] }, Mic = Mic.Desk(r), Room = new(29),
            Work = w => w.Files(7, (6, 15), (16, 30)).Files(20, (6, 16), (15, 30), second: true).Bursts(w.Cpu, 9, (5, 14), (14, 30), (0.2, 0.7)), Troubles = [Chatter(5, 1.2, 0.6, 0), Chatter(4, 1, 0.3, 1)],
        }, false, "mic:desk", "disk:two"),
        Platters(70, "The heads of a data disk park with a knock after every piece of work.", r => new()
        {
            Number = 70, Seconds = 260, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(5400)] }, Mic = Mic.Desk(r), Room = new(28),
            Work = w => w.Files(9, (3, 9), (9, 20), second: true).Bursts(w.Cpu, 12, (5, 15), (14, 28), (0.2, 0.8)),
            Troubles = [Chatter(4, 0.7, 0.4), new(Sort.Parking, NoiseSource.HardDisk, 14) { Delay = 2.5, Sharpness = 0.5 }],
        }, false, "mic:desk"),
        Platters(71, "A data disk that runs up for every copy, hums and chatters, and stops soon after.", r => new()
        {
            Number = 71, Seconds = 290, Pc = Pc.Gaming(r) with { Drives = [Drive.Solid(), Drive.Disk(7200) with { SleepsAfter = 9 }] }, Mic = Mic.Desk(r), Room = new(29),
            Work = w => w.Files(14, (12, 24), (22, 38), second: true).Bursts(w.Gpu, 30, (10, 25), (25, 45), (0.3, 0.7)),
            Troubles = [Chatter(4, 1, 0.5), new(Sort.Spindle, NoiseSource.HardDisk, 10) { Partials = [(2, -3), (4, -6)] }],
        }, true, "mic:desk"),
        Platters(72, "A disk with 7200 turns that hums all the time and chatters when it works.", r => new()
        {
            Number = 72, Seconds = 200, Pc = Pc.Office(r) with { Drives = [Drive.Disk(7200)] }, Mic = Mic.Desk(r), Room = new(28), Work = w => w.Files(10, (6, 18), (10, 22)).Bursts(w.Cpu, 6, (5, 14), (12, 28), (0.2, 0.7)),
            Troubles = [Chatter(6, 1, 0.5), new(Sort.Spindle, NoiseSource.HardDisk, 9) { Partials = [(2, -2), (3, -5)] }],
        }, true, "mic:desk"),
        Platters(73, "A disk with 5400 turns whose hum comes and goes with its work.", r => new()
        {
            Number = 73, Seconds = 270, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(5400) with { SleepsAfter = 8 }] }, Mic = Mic.Phone(r), Room = new(29),
            Work = w => w.Files(12, (12, 26), (20, 36), second: true).Desk(14),
            Troubles = [new(Sort.Chatter, NoiseSource.HardDisk, 4) { Density = 0.7, Sharpness = 0.2 }, new(Sort.Spindle, NoiseSource.HardDisk, 11) { Partials = [(2, -1), (3, -4), (4, -5)] }],
        }, true, "mic:phone"),
        Platters(74, "Chatter of a data disk of which only the throughput can be read.", r => new()
        {
            Number = 74, Seconds = 220, Pc = Pc.Workstation(r) with { Drives = [Drive.Solid(), Drive.Disk(7200) with { ShowsActivity = false }] }, Mic = Mic.Desk(r), Room = new(29),
            Work = w => w.Files(9, (6, 18), (10, 22), second: true).Bursts(w.Cpu, 15, (12, 28), (16, 32), (0.3, 0.8)), Troubles = [Chatter(5, 1.2, 0.6)],
        }, false, "mic:desk"),
        Platters(75, "A long backup in several goes on a slow, soft disk.", r => new()
        {
            Number = 75, Seconds = 300, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(5400, "Hard disk 6 TB")] }, Mic = Mic.Desk(r), Room = new(29),
            Work = w => w.Files(15, (22, 42), (18, 32), 0.5, 0.9, true).Desk(20), Troubles = [Chatter(6, 1, 0.15)],
        }, false, "mic:desk"),
        Platters(76, "A game loads from a chattering disk while the fans go up and down.", r => new()
        {
            Number = 76, Seconds = 250, Pc = Pc.Gaming(r) with { Drives = [Drive.Solid(), Drive.Disk(7200)] }, Mic = Mic.Webcam(r), Room = new(30),
            Work = w => w.Files(10, (5, 14), (11, 26), second: true).Bursts(w.Gpu, 25, (30, 55), (20, 35), (0.8, 1)).Bursts(w.Cpu, 20, (10, 30), (15, 30), (0.3, 0.6)), Troubles = [Chatter(6, 1.1, 0.7)],
        }, false, "mic:webcam"),
        Platters(77, "A soft disk rumbles during a conversation, headset microphone.", r => new()
        {
            Number = 77, Seconds = 230, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(5400)] }, Mic = Mic.Headset(r), Room = new(29) { Talk = 84 },
            Work = w => { w.Files(8, (8, 20), (12, 24), second: true); w.Busy(w.Cpu, 3, 227, 0.2, 0.2); w.Busy(w.Gpu, 3, 227, 0.12, 0.2); }, Troubles = [Chatter(7, 1.2, 0.2)],
        }, false, "mic:headset", "noise:voices"),
        Platters(78, "Somebody types while the disk of the PC chatters.", r => new()
        {
            Number = 78, Seconds = 210, Pc = Pc.Office(r) with { Drives = [Drive.Disk(7200)] }, Mic = Mic.Webcam(r), Room = new(30) { Typing = 2.5 }, Work = w => w.Files(12, (7, 18), (10, 22)).Bursts(w.Cpu, 5, (4, 12), (12, 28), (0.2, 0.6)), Troubles = [Chatter(6, 1.2, 0.7)],
        }, false, "mic:webcam", "noise:typing"),
        Platters(79, "Phone beside a PC with a chattering data disk; the solid-state drive works at other times.", r => new()
        {
            Number = 79, Seconds = 220, SampleRate = 44100, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(7200)], Driver = true }, Mic = Mic.Phone(r), Room = new(28),
            Work = w => w.Files(8, (6, 16), (12, 24), second: true).Files(18, (6, 16), (12, 24)).Bursts(w.Cpu, 13, (6, 16), (12, 26), (0.3, 0.9)), Troubles = [Chatter(5, 1, 0.5)],
        }, false, "mic:phone", "distance:near"),
        Platters(80, "Workstation with two disks of which one is loud.", r => new()
        {
            Number = 80, Seconds = 240, Pc = Pc.Workstation(r) with { Drives = [Drive.Disk(7200, "Hard disk 2 TB"), Drive.Disk(7200, "Hard disk 8 TB")] }, Mic = Mic.Desk(r), Room = new(29), SeekLevel = -8,
            Work = w => w.Files(6, (5, 14), (12, 26)).Files(13, (7, 18), (12, 24), second: true).Bursts(w.Cpu, 20, (10, 24), (16, 32), (0.3, 0.8)), Troubles = [Chatter(6, 1.1, 0.6, 1)],
        }, false, "mic:desk", "disk:two"),
        Platters(81, "Few but sharp ticks of an external disk at a mini PC.", r => new()
        {
            Number = 81, Seconds = 210, Pc = Pc.Mini(r) with { Drives = [Drive.Solid(), Drive.External(7200)] }, Mic = Mic.Desk(r), Room = new(27),
            Work = w => w.Files(9, (8, 20), (10, 22), second: true).Bursts(w.Cpu, 14, (6, 18), (12, 28), (0.3, 0.9)), Troubles = [Chatter(10, 0.3, 0.9)],
        }, false, "mic:desk", "disk:external"),
        Platters(82, "External disk on a laptop that clacks when it begins and ends its work.", r => new()
        {
            Number = 82, Seconds = 240, Pc = Pc.Laptop(r) with { Drives = [Drive.Solid("SSD 512 GB"), Drive.External(5400)] }, Mic = Mic.Laptop(r), Room = new(28),
            Work = w => w.Files(11, (4, 11), (10, 20), second: true).Desk(13), Troubles = [Chatter(5, 0.8, 0.4), new(Sort.Parking, NoiseSource.HardDisk, 13) { Delay = 1.5, Sharpness = 0.7 }],
        }, false, "mic:laptop", "disk:external"),
        Platters(83, "Sparse, dull thuds of a slow disk in an office PC.", r => new()
        {
            Number = 83, Seconds = 190, SampleRate = 44100, Pc = Pc.Office(r) with { Drives = [Drive.Disk(5400)] }, Mic = Mic.Desk(r), Room = new(28), Work = w => w.Files(7, (7, 18), (10, 20)).Bursts(w.Cpu, 15, (5, 14), (12, 28), (0.2, 0.8)), Troubles = [Chatter(10, 0.35, 0.05)],
        }, false, "mic:desk"),
        Platters(84, "Dense, sharp chatter in a gaming PC, phone recording with traffic outside.", r => new()
        {
            Number = 84, Seconds = 230, Pc = Pc.Gaming(r) with { Drives = [Drive.Solid(), Drive.Disk(7200)] }, Mic = Mic.Phone(r), Room = new(30) { Cars = 2 },
            Work = w => w.Files(10, (6, 18), (10, 24), second: true).Bursts(w.Gpu, 25, (15, 35), (20, 40), (0.3, 0.8)), Troubles = [Chatter(4, 1.7, 0.85)],
        }, false, "mic:phone", "noise:traffic"),
    ];

    private static Entry Outside(int number, string description, SoundCharacter character, Func<Rng, Scene> make, params string[] conditions) =>
        new(number, description, make, conditions) { Expected = ExpectedAnswer.External, Acceptable = [NoiseSource.EnvironmentOrExternal], Character = character, Also = SoundCharacter.Airflow | SoundCharacter.Varying };

    private static Entry[] NotTheDisk() =>
    [
        Open(85, "Chatter of an external disk that shows no readings; only the solid-state drive does.", [NoiseSource.HardDisk], SoundCharacter.IrregularClicks, [NoiseSource.MechanicalContactOrResonance], [NoiseSource.HardDisk, NoiseSource.MechanicalContactOrResonance], r => new()
        {
            Number = 85, Seconds = 200, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.External(5400) with { ShowsActivity = false, ShowsThroughput = false }] }, Mic = Mic.Desk(r), Room = new(28),
            Work = w => w.Files(8, (5, 16), (10, 20), second: true).Files(14, (4, 14), (10, 22)).Desk(12), Troubles = [Chatter(6, 1, 0.5)],
        }, "mic:desk", "disk:external", "sensors:no-disk"),
        Outside(86, "A heating pipe ticks at its own times while the disk of the PC works quietly.", SoundCharacter.IrregularClicks, r => new()
        {
            Number = 86, Seconds = 240, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(7200)] }, Mic = Mic.Desk(r), Room = new(28) { Heating = true }, SeekLevel = -9,
            Work = w => w.Files(15, (10, 25), (12, 25), second: true).Desk(15), Troubles = [new(Sort.Raps, NoiseSource.EnvironmentOrExternal, 13) { Hz = 1250, PerMinute = 22, Group = 2, Sharpness = 0.5 }],
        }, "mic:desk", "disk:hdd", "noise:heating"),
        Known(87, "The solid-state drive is busy now and then, but it is the graphics card that whines.", NoiseSource.GpuElectronics, SoundCharacter.HighTone, [], r => new()
        {
            Number = 87, Seconds = 230, Pc = Pc.Gaming(r), Mic = Mic.Desk(r), Room = new(29),
            Work = w => w.Bursts(w.Gpu, 11, (12, 30), (11, 24), (0.8, 1)).Files(6, (5, 18), (9, 22)).Bursts(w.Cpu, 8, (5, 16), (12, 26), (0.2, 0.7)),
            Troubles = [new(Sort.Whine, NoiseSource.GpuElectronics, 12) { Hz = 5900, Partials = [(0.5, -4)], With = Follows.Gpu, BeatHz = 60, BeatDepth = 0.4 }],
        }, "mic:desk", "disk:ssd"),
        Known(88, "An installation keeps processor and solid-state drive busy; the fan of the processor hums.", NoiseSource.CpuFan, SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], r => new()
        {
            Number = 88, Seconds = 240, Pc = Pc.Office(r).Change(SensorRole.CpuFanRpm, f => f with { Blades = 9, SpeedUp = 2, SlowDown = 4 }) with { Driver = true, HeatSeconds = 30, Interval = 1 }, Mic = Mic.Phone(r), Room = new(29),
            Work = w =>
            {
                w.Bursts(w.Cpu, 10, (15, 30), (15, 28), (0.55, 1));
                for (var i = 0; i < w.Disk.Length; i++) w.Disk[i] = Math.Max(w.Disk[i], 0.6 * w.Cpu[i]);
            },
            Troubles = [new(Sort.Drone, NoiseSource.CpuFan, 13) { Fan = SensorRole.CpuFanRpm, Partials = [(2, -3), (3, -6)], BeatDepth = 0.2 }],
        }, "mic:phone", "disk:ssd"),
        Open(89, "Irregular ticks in a PC that has only a solid-state drive.", [NoiseSource.MechanicalContactOrResonance], SoundCharacter.IrregularClicks, [NoiseSource.MechanicalContactOrResonance], [NoiseSource.MechanicalContactOrResonance, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.EnvironmentOrExternal], r => new()
        {
            Number = 89, Seconds = 200, Pc = Pc.Office(r), Mic = Mic.Desk(r), Room = new(28), Work = w => w.Desk(10).Files(9, (4, 14), (10, 22)),
            Troubles = [new(Sort.Raps, NoiseSource.MechanicalContactOrResonance, 12) { Hz = 1700, PerMinute = 45, Group = 4, Sharpness = 0.6 }],
        }, "mic:desk", "disk:ssd"),
        Outside(90, "A motor outside runs at its own times while a backup is made.", SoundCharacter.LowTone | SoundCharacter.Varying, r => new()
        {
            Number = 90, Seconds = 280, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(5400)] }, Mic = Mic.Webcam(r), Room = new(30) { Birds = 1 }, SeekLevel = -7,
            Work = w => { w.Busy(w.Second, 20, 260, 0.8, 0.15); w.Busy(w.Cpu, 20, 260, 0.12, 0.3); w.Desk(18); },
            Troubles = [new(Sort.Engine, NoiseSource.EnvironmentOrExternal, 12) { Hz = 152, Partials = [(0.5, -6), (1.5, -4), (2, -2), (3, -5)], On = 22, Off = 20 }],
        }, "mic:webcam", "disk:hdd", "noise:outside"),
        Known(91, "A case fan drones; the hard disk works quietly beside it.", NoiseSource.CaseFan, SoundCharacter.LowTone, [NoiseSource.UnspecifiedFan], r => new()
        {
            Number = 91, Seconds = 260, Pc = WarmCase(Pc.Gaming(r)) with { Drives = [Drive.Solid(), Drive.Disk(7200)] }, Mic = Mic.Headset(r), Room = new(29), SeekLevel = -7,
            Work = w => w.Bursts(w.Cpu, 12, (16, 32), (18, 30), (0.5, 1)).Files(7, (8, 20), (12, 26), second: true).Bursts(w.Gpu, 25, (8, 18), (18, 40), (0.3, 0.8)),
            Troubles = [new(Sort.Drone, NoiseSource.CaseFan, 12) { Fan = SensorRole.CaseFanRpm, Partials = [(2, -3)], BeatDepth = 0.2 }],
        }, "mic:headset", "disk:hdd"),
        Open(92, "A steady hum at 120 Hz where the mains have 60 Hz and the disk turns 7200 times a minute.", [NoiseSource.HardDisk], SoundCharacter.Hum | SoundCharacter.LowTone, [NoiseSource.MainsHum], [NoiseSource.HardDisk, NoiseSource.PowerSupplyElectronics, NoiseSource.ChargerOrAdapter, NoiseSource.EnvironmentOrExternal], r => new()
        {
            Number = 92, Seconds = 180, MainsHz = 60, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.Disk(7200)] }, Mic = Mic.Desk(r), Room = new(28), SeekLevel = -10, Work = w => w.Desk(9),
            Troubles = [new(Sort.Spindle, NoiseSource.HardDisk, 13) { Partials = [(2, -2), (3, -4), (4, -6)] }],
        }, "mic:desk", "disk:hdd"),
        Open(93, "Chatter all the time while the disk is busy all the time: nothing changes that could connect them.", [NoiseSource.HardDisk], SoundCharacter.IrregularClicks, [NoiseSource.MechanicalContactOrResonance], [NoiseSource.HardDisk, NoiseSource.MechanicalContactOrResonance], r => new()
        {
            Number = 93, Seconds = 150, Pc = Pc.Office(r) with { Drives = [Drive.Solid(), Drive.External(5400)] }, Mic = Mic.Phone(r), Room = new(28), Work = w => { w.Busy(w.Second, -5, 160, 0.9, 0.02); w.Desk(10); },
            Troubles = [Chatter(5, 0.8, 0.5)],
        }, "mic:phone", "disk:external"),
        Outside(94, "Hammering in the house while files are copied.", SoundCharacter.IrregularClicks, r => new()
        {
            Number = 94, Seconds = 220, Pc = Pc.Gaming(r) with { Drives = [Drive.Solid(), Drive.Disk(5400)] }, Mic = Mic.Headset(r), Room = new(30), SeekLevel = -8,
            Work = w => w.Files(12, (10, 26), (12, 26), second: true).Desk(16), Troubles = [new(Sort.Raps, NoiseSource.EnvironmentOrExternal, 13) { Hz = 210, PerMinute = 9, Group = 7, Sharpness = 0.1 }],
        }, "mic:headset", "disk:hdd", "noise:neighbours"),
    ];

    /// <summary>A guided charger test: unplugged and plugged in turn.</summary>
    private static void Charger(Work w, int repeats)
    {
        w.Guided("ac-off", "ac-on", repeats, (_, _) => { });
        foreach (var (from, to, condition) in w.Steps)
            if (condition == "ac-off") w.Unplug(from - 3, to + w.Random.Range(0.5, 2));
    }

    private static void Together(Work w, double first, (double Low, double High) on, (double Low, double High) off)
    {
        for (var t = first; t < w.Seconds - 6;)
        {
            var end = t + w.Random.Range(on.Low, on.High);
            var level = w.Random.Range(0.8, 1);
            w.Busy(w.Gpu, t, end, level, 0.04);
            w.Busy(w.Cpu, t, end, 0.85 * level, 0.06);
            t = end + w.Random.Range(off.Low, off.High);
        }
    }

    /// <summary>A case fan with a wide range that follows the processor, and the driver to read it.</summary>
    private static Pc WarmCase(Pc pc) => pc.Change(SensorRole.CaseFanRpm, f => f with { Blades = 9, Slowest = 650, Fastest = 1500, Follows = Follows.Cpu, Cool = 42, Hot = 66, SpeedUp = 3, SlowDown = 5 }) with { Driver = true, HeatSeconds = 32 };

    /// <summary>Replaces the processor cooler by a water cooler: a pump and fans on the radiator.</summary>
    private static Pc Cooled(Pc pc) => pc with
    {
        Driver = true,
        Fans =
        [
            .. pc.Fans.Select(f => f.Role == SensorRole.CpuFanRpm ? f with { Name = "CPU Radiator Fan", Cool = 50 } : f),
            new(SensorRole.PumpRpm, "Pump", 6, 1750, 2850, 23, Follows.Cpu) { Cool = 42, Hot = 66, SpeedUp = 1.5, SlowDown = 4, BladeTone = -5, RushHz = 260 },
        ],
    };
}
