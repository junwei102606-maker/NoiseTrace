using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Evaluation.Everyday;

/// <param name="Sensitivity">Digital level (full-scale sine = 0 dB) of 94 dB SPL, including the usual gain setting.</param>
/// <param name="OwnNoise">Self noise as an A-weighted sound level.</param>
internal sealed record Mic(string Name, double Sensitivity, double OwnNoise, double LowHz, double HighHz, double Presence)
{
    /// <summary>Hum picked up by cable and electronics: the level its first partial seems to have.</summary>
    public double Hum { get; init; } = double.NaN;
    /// <summary>Faint tones of the electronics (USB clock, converters): frequency and the level they seem to have.</summary>
    public (double Hz, double Spl)[] Lines { get; init; } = [];
    public bool AutoGain { get; init; }
    public double Suppression { get; init; }

    public double Db(double hz)
    {
        var low = Math.Pow(hz / LowHz, 4);
        var bump = Math.Log2(Math.Max(hz, 10) / 9000) / 0.6;
        return 10 * Math.Log10(low / (1 + low)) - 10 * Math.Log10(1 + Math.Pow(hz / HighHz, 8)) + Presence * Math.Exp(-bump * bump);
    }

    public static Mic Desk(Rng r) => Usual(r, new("desk", r.Range(-9, -1), r.Range(17, 23), 40, 19000, r.Range(0, 4)));
    public static Mic Studio(Rng r) => new("studio", r.Range(-6, 2), r.Range(8, 13), 25, 21000, r.Range(0, 3));
    public static Mic Headset(Rng r) => Usual(r, new("headset", r.Range(-20, -11), r.Range(26, 31), 90, 14500, r.Range(1, 5)));
    public static Mic Wireless(Rng r) => new("wireless-headset", r.Range(-20, -13), r.Range(28, 32), 110, 7400, 0);
    public static Mic Laptop(Rng r) => Usual(r, new("laptop", r.Range(-2, 5), r.Range(27, 31), 120, 16000, r.Range(2, 6)));
    public static Mic Webcam(Rng r) => Usual(r, new("webcam", r.Range(-4, 3), r.Range(29, 33), 100, r.Range(11000, 15500), r.Range(1, 5)));
    public static Mic Phone(Rng r) => new("phone", r.Range(-9, -1), r.Range(25, 29), 60, 19000, r.Range(0, 4));

    /// <summary>Many microphones add a trace of hum or a clock tone that disappears in their own noise when one listens.</summary>
    private static Mic Usual(Rng r, Mic mic)
    {
        if (r.Chance(0.35)) mic = mic with { Hum = r.Range(21, 27) };
        if (!r.Chance(0.4)) return mic;
        var hz = r.Pick(1000.0, 2000, 8000, 8000, 12000);
        // Level of the microphone's own noise in the critical band, less a few decibels.
        return mic with { Lines = [(hz, mic.OwnNoise - 43 + 10 * Math.Log10(Hearing.CriticalBand(hz) * (1 + Math.Pow(hz / 9000, 2))) - r.Range(3, 6))] };
    }
}

/// <summary>The room and what happens in it. Rates are per minute.</summary>
internal sealed record Room(double Dba)
{
    public double Cars { get; init; }
    public bool Heating { get; init; }
    public bool Fridge { get; init; }
    public double Birds { get; init; }
    /// <summary>Typing: bursts per minute.</summary>
    public double Typing { get; init; }
    public double Chair { get; init; }
    /// <summary>Level at the microphone of the user talking, and of the other side from the loudspeaker. NaN = nobody talks.</summary>
    public double Talk { get; init; } = double.NaN;
    public double Answer { get; init; } = double.NaN;
}

internal enum Sort
{
    /// <summary>Electronic tones, switched by the power of a part.</summary>
    Whine,
    /// <summary>Tones tied to the speed of a fan or pump.</summary>
    Drone,
    /// <summary>Tones that keep their frequency.</summary>
    Hum,
    /// <summary>Seeks of a hard disk while it works.</summary>
    Chatter,
    /// <summary>The heads of a hard disk leaving and entering their resting place.</summary>
    Parking,
    /// <summary>The motor of a hard disk.</summary>
    Spindle,
    /// <summary>One tick per turn of a fan.</summary>
    Ticks,
    /// <summary>Knocks at random times.</summary>
    Raps,
    /// <summary>A motor somewhere else, with its own times.</summary>
    Engine,
}

/// <summary>A noise worth a complaint.</summary>
/// <param name="Above">How far it stands above the level at which it would just disappear in the other sounds, dB.</param>
internal sealed record Trouble(Sort Sort, NoiseSource Part, double Above)
{
    public double Hz { get; init; }
    /// <summary>Further partials: frequency as a multiple of the first, and audibility compared with the first.</summary>
    public (double Ratio, double Db)[] Partials { get; init; } = [];
    /// <summary>What switches it on and off.</summary>
    public Follows With { get; init; } = Follows.Nothing;
    public bool WithCharger { get; init; }
    /// <summary>Share of the full power at which it begins.</summary>
    public double Begins { get; init; } = 0.3;
    public double BeatHz { get; init; }
    public double BeatDepth { get; init; }
    /// <summary>Which fan (role) makes it.</summary>
    public SensorRole Fan { get; init; }
    /// <summary>Which drive makes it; -1 = the first one with platters.</summary>
    public int Drive { get; init; } = -1;
    /// <summary>Seeks: how many compared with an average drive, and how sharp they are (0 = dull, 1 = sharp).</summary>
    public double Density { get; init; } = 1;
    public double Sharpness { get; init; } = 0.5;
    /// <summary>Parking: seconds after the end of work.</summary>
    public double Delay { get; init; } = 3;
    /// <summary>Knocks at random times: groups per minute and knocks per group.</summary>
    public double PerMinute { get; init; }
    public int Group { get; init; } = 1;
    /// <summary>Own times, independent of the PC: seconds on and off on average. 0 = always on.</summary>
    public double On { get; init; }
    public double Off { get; init; }
}

/// <summary>One case: a PC, a room, a microphone, what the user does, and perhaps a noise. Everything follows from the number.</summary>
internal sealed class Scene
{
    public required int Number { get; init; }
    public required double Seconds { get; init; }
    public int SampleRate { get; init; } = 48000;
    public double MainsHz { get; init; } = 50;
    public required Pc Pc { get; init; }
    public required Mic Mic { get; init; }
    public required Room Room { get; init; }
    public required Action<Work> Work { get; init; }
    public Trouble[] Troubles { get; init; } = [];
    /// <summary>Level of ordinary disk seeks compared with everything else, dB on a sound level meter.</summary>
    public double SeekLevel { get; init; } = -4;
    /// <summary>Audibility of the faint electronic whistle every graphics card has under load; NaN = too weak to matter.</summary>
    public double FaintWhistle { get; init; } = double.NaN;
    public string? GuidedTestId { get; init; }

    /// <summary>The recording taken apart, for the self check. All parts use the same scale.</summary>
    internal sealed record Parts(float[] Steady, float[] Visitors, TroublePart[] Troubles, double Scale, NoiseBed Bed, MachineRun Run);
    /// <param name="Hz">Main frequency over time, empty when it has none.</param>
    /// <param name="On">How much it sounds over time: a level in dB, or for knocks the work of the drive.</param>
    internal sealed record TroublePart(Trouble Trouble, float[] Sound, double[] Hz, double[] On);

    private Rng For(string purpose) => Rng.For(Number, purpose);

    public CaseRecording Render()
    {
        var parts = Compose();
        var sound = parts.Steady;
        foreach (var part in parts.Troubles.Select(p => p.Sound).Prepend(parts.Visitors))
            for (var i = 0; i < sound.Length; i++) sound[i] += part[i];
        if (Mic.Suppression > 0) Sounds.Suppress(sound, Mic.Suppression);
        if (Mic.AutoGain) Sounds.AutoGain(sound, SampleRate, -30, 16);
        var rng = For("converter");
        for (var i = 0; i < sound.Length; i++) sound[i] = (float)Math.Clamp(Math.Round(sound[i] * 32768.0 + rng.Next() - rng.Next()) / 32768, -1, 32767 / 32768.0);
        var repeats = new Dictionary<string, int>();
        return new CaseRecording
        {
            Audio = sound, SampleRate = SampleRate, Telemetry = parts.Run.Read(For("readings")), GuidedTestId = GuidedTestId,
            Segments = [.. parts.Run.Work.Steps.Select((s, i) => new SessionSegment
            {
                Id = $"s{i + 1}", Start = Math.Round(s.From, 2), End = Math.Round(s.To, 2), Condition = s.Condition,
                Label = LocalizedText.Literal(s.Condition), Repeat = repeats[s.Condition] = repeats.GetValueOrDefault(s.Condition) + 1,
            })],
        };
    }

    internal Parts Compose()
    {
        var work = new Work(Seconds, For("work"));
        Work(work);
        var run = new MachineRun(Pc, work, For("machine"));
        var n = work.Cpu.Length;
        var scale = Math.Sqrt(0.5) * Math.Pow(10, (Mic.Sensitivity - 94) / 20);
        var samples = (int)(Seconds * SampleRate);
        var bed = new NoiseBed(SampleRate, Mic.Db);
        AddRoom(bed, n);
        var fans = AddFans(bed, run);

        var steady = new float[samples];
        bed.Render(steady, scale, For("noise"));
        FanTones(steady, bed, run, fans, scale);
        SmallTones(steady, bed, run, scale);
        var knocks = new float[samples];
        for (var d = 0; d < Pc.Drives.Length; d++)
            if (Pc.Drives[d].Turns > 0 && !Troubled(Sort.Chatter, d)) Seeks(knocks, bed, run, new(Sort.Chatter, NoiseSource.HardDisk, SeekLevel) { Drive = d }, scale);
        Sounds.Limit(knocks, SampleRate, Mic.LowHz, Mic.HighHz);
        for (var i = 0; i < samples; i++) steady[i] += knocks[i];

        var troubles = Troubles.Select((trouble, i) =>
        {
            var sound = new float[samples];
            var (hz, on) = AddTrouble(sound, bed, run, trouble, scale, "trouble" + i);
            return new TroublePart(trouble, sound, hz, on);
        });
        return new Parts(steady, Visitors(samples, scale), [.. troubles], scale, bed, run);
    }

    private int DriveOf(Trouble trouble) => trouble.Drive >= 0 ? trouble.Drive : Array.FindIndex(Pc.Drives, d => d.Turns > 0);
    private bool Troubled(Sort sort, int drive) => Troubles.Any(t => t.Sort == sort && DriveOf(t) == drive);

    private void AddRoom(NoiseBed bed, int n)
    {
        var rng = For("room");
        var path = new SoundPath(rng, 1.5);
        bed.Add(hz => Math.Pow(Math.Max(hz, 40), -1.65) * Hearing.Power(path.Db(hz)), Room.Dba, rng.Wander(n, 0.5, 8));
        bed.Add(hz => 1 + Math.Pow(150 / hz, 1.2) + Math.Pow(hz / 9000, 2), Mic.OwnNoise, new double[n], insideMicrophone: true);
        if (Room.Heating) bed.Add(hz => 1 / (1 + Math.Pow(700 / hz, 2)) / (1 + Math.Pow(hz / 1800, 2.5)), Room.Dba - rng.Range(1, 4), rng.Wander(n, 0.6, 5));
        if (Room.Fridge) bed.Add(hz => Math.Pow(Math.Max(hz, 60) / 60, -2.6), Room.Dba - 5, FridgeOn(n));
        if (Room.Cars > 0)
        {
            var level = new double[n];
            for (var t = rng.Range(-5, 15); t < Seconds + 10; t += 3 + rng.Wait(60 / Room.Cars))
            {
                double width = rng.Range(1.8, 4.5), size = Hearing.Power(rng.Range(0, 7));
                for (var i = 0; i < n; i++) level[i] += size * Math.Exp(-0.5 * Math.Pow((i / Track.Rate - t) / width, 2));
            }
            bed.Add(hz => Math.Pow(Math.Max(hz, 50), -0.8) / (1 + Math.Pow(hz / 500, 2.4)), Room.Dba - 1, [.. level.Select(x => Math.Max(-60, Hearing.Db(x)))]);
        }
    }

    /// <summary>The compressor next door runs for a few minutes and rests as long.</summary>
    private double[] FridgeOn(int n)
    {
        var rng = For("fridge");
        double change = Seconds * rng.Range(0.3, 0.7);
        var first = rng.Chance(0.5);
        var on = Track.Follow([.. Enumerable.Range(0, n).Select(i => i / Track.Rate < change == first ? 1.0 : 0)], 0.4, 0.4, first ? 1 : 0);
        return [.. on.Select(x => Math.Max(-60, 20 * Math.Log10(x + 1e-4)))];
    }

    private (int Layer, SoundPath Path)[] AddFans(NoiseBed bed, MachineRun run)
    {
        var result = new (int, SoundPath)[Pc.Fans.Length];
        for (var i = 0; i < Pc.Fans.Length; i++)
        {
            var rng = For("fan" + i);
            var path = new SoundPath(rng, 2.2);
            result[i] = (bed.AddFan(Pc.Fans[i], run.Speeds[i], path, rng.Range(1.9, 2.6), rng.Wander(run.CpuPower.Length, 0.35, 0.5)), path);
        }
        for (var d = 0; d < Pc.Drives.Length; d++)
            if (Pc.Drives[d].Turns > 0)
                bed.Add(hz => 1 / (1 + Math.Pow(500 / hz, 2)) / (1 + Math.Pow(hz / 2500, 3)), Room.Dba - 7, [.. run.Turns[d].Select(x => Math.Max(-60, 50 * Math.Log10(x / Pc.Drives[d].Turns + 0.01)))]);
        return result;
    }

    /// <summary>Blade tones of healthy fans: tied to their own rush, a few decibels below it.</summary>
    private void FanTones(float[] target, NoiseBed bed, MachineRun run, (int Layer, SoundPath Path)[] layers, double scale)
    {
        for (var f = 0; f < Pc.Fans.Length; f++)
        {
            var fan = Pc.Fans[f];
            var rng = For("blades" + f);
            var speed = run.Speeds[f];
            for (var k = 1; k <= 3; k++)
            {
                var hz = speed.Select(rpm => rpm / 60 * fan.Blades * k).ToArray();
                if (hz.Max() > SampleRate * 0.45) break;
                var flutter = rng.Wander(hz.Length, 1.2, 0.7);
                var fall = (k - 1) * rng.Range(2, 5);
                double[] spl = [.. hz.Select((x, i) => x < 20 ? -40 : bed.BandDb(x, i, layers[f].Layer) + fan.BladeTone - fall + 0.4 * layers[f].Path.Db(x * 1.03) + flutter[i])];
                Sounds.Tone(target, SampleRate, hz, spl, scale, rng);
            }
        }
    }

    /// <summary>Hum, clock tones of the microphone, the motor of a disk, a refrigerator: small tones that are always there.</summary>
    private void SmallTones(float[] target, NoiseBed bed, MachineRun run, double scale)
    {
        var rng = For("small");
        var n = run.CpuPower.Length;
        double[] Steady(double value) { var track = new double[n]; Array.Fill(track, value); return track; }
        if (!double.IsNaN(Mic.Hum))
            foreach (var (k, less) in new[] { (1, 0.0), (2, rng.Range(4, 9)), (3, rng.Range(7, 14)), (5, rng.Range(14, 20)) })
                Sounds.Tone(target, SampleRate, Steady(MainsHz * k), Steady(Mic.Hum - less), scale, rng);
        foreach (var (hz, spl) in Mic.Lines) Sounds.Tone(target, SampleRate, Steady(hz), [.. rng.Wander(n, 0.3, 5).Select(x => spl + x)], scale, rng);
        for (var d = 0; d < Pc.Drives.Length; d++)
            if (Pc.Drives[d].Turns > 0 && !Troubled(Sort.Spindle, d))
                foreach (var k in new[] { 1, 2, 4 }) Motor(target, bed, run.Turns[d], Pc.Drives[d].Turns, k, (hz, i) => bed.BandDb(hz, i) - 8 + 3 * rng.Next(), scale, rng);
        if (Room.Fridge)
        {
            var on = FridgeOn(n);
            foreach (var (k, below) in new[] { (2, 2.0), (4, 5.0), (6, 8.0) })
            {
                var level = Hearing.Masked(MainsHz * k, bed.BandDb(MainsHz * k, 0)) - below;
                Sounds.Tone(target, SampleRate, Steady(MainsHz * k), [.. on.Select(x => level + x)], scale, rng);
            }
        }
        if (!double.IsNaN(FaintWhistle))
            AddTrouble(target, bed, run, new Trouble(Sort.Whine, NoiseSource.Unknown, FaintWhistle) { Hz = rng.Range(3200, 9500), With = Pc.Card ? Follows.Gpu : Follows.Cpu, Begins = 0.4 }, scale, "whistle");
    }

    /// <summary>One order of the turning platters. The level is the median of what is wanted at full speed.</summary>
    private double[] Motor(float[] target, NoiseBed bed, double[] turns, double full, double order, Func<double, int, double> wanted, double scale, Rng rng)
    {
        var level = Median(bed, i => turns[i] > 0.95 * full, (_, i) => wanted(full / 60 * order, i));
        var flutter = rng.Wander(turns.Length, 0.4, 3);
        double[] spl = [.. turns.Select((x, i) => x < 0.1 * full ? -60 : level + 45 * Math.Log10(x / full) + flutter[i])];
        Sounds.Tone(target, SampleRate, [.. turns.Select(x => x / 60 * order)], spl, scale, rng);
        return spl;
    }

    /// <summary>
    /// Several versions of one knock of a drive. Its case and the case of the PC have a row of resonances that stay the same; how
    /// strongly each one answers differs from knock to knock. The sharper, the more of the high ones.
    /// </summary>
    private float[][] DriveKnocks(Rng rng, double sharpness, double heavier = 1)
    {
        var resonances = Enumerable.Range(0, 9).Select(k => 200 * Math.Pow(38, (k + rng.Next()) / 9)).Select(hz => (Hz: hz, Seconds: heavier * rng.Range(3, 7) / (Math.PI * hz), Size: rng.Range(0.4, 1) * Math.Pow(hz / 900, 1.1 * sharpness - 0.9))).ToArray();
        return [.. Enumerable.Range(0, 24).Select(_ => Sounds.Knock(SampleRate, rng, [.. resonances.Select(r => (r.Hz * rng.Range(0.97, 1.03), r.Seconds, r.Size * rng.Range(0.2, 1.2)))],
            0.15 + 0.5 * sharpness, 0.0025, heavier * rng.Range(0.004, 0.014)))];
    }

    private void Seeks(float[] target, NoiseBed bed, MachineRun run, Trouble trouble, double scale)
    {
        var drive = DriveOf(trouble);
        var rng = For("seeks" + drive);
        var sounds = DriveKnocks(rng, trouble.Sharpness);
        var level = Median(bed, _ => true, (_, i) => bed.LevelA(i)) + trouble.Above;
        var busy = run.Busy(drive);
        // Work comes in groups: some stretches keep the arm moving, others read along one track.
        var restless = rng.Wander(busy.Length, 0.5, 0.4);
        for (var i = 0; i < busy.Length; i++)
        {
            if (busy[i] < 0.03 || run.Turns[drive][i] < 0.93 * Pc.Drives[drive].Turns) continue;
            var perSecond = trouble.Density * (3 + 34 * busy[i]) * Math.Clamp(1 + restless[i], 0.1, 2.2);
            if (rng.Chance(perSecond / Track.Rate))
                Sounds.Put(target, SampleRate, (i + rng.Next()) / Track.Rate, rng.Pick(sounds), scale * Math.Pow(10, (level + rng.Range(-5, 1)) / 20));
        }
    }

    /// <summary>Median over the moments (every half second) for which a condition holds.</summary>
    private double Median(NoiseBed bed, Func<int, bool> when, Func<NoiseBed, int, double> value) =>
        Track.Quantile(Enumerable.Range(0, (int)(Seconds * 2)).Select(i => (int)(i * Track.Rate / 2)).Where(when).Select(i => value(bed, i)), 0.5);

    /// <summary>Adds the noise and returns, for the check, its main frequency (0 = none) and its level over time.</summary>
    private (double[] Hz, double[] On) AddTrouble(float[] target, NoiseBed bed, MachineRun run, Trouble trouble, double scale, string purpose)
    {
        var rng = For(purpose);
        var n = run.CpuPower.Length;
        double Just(double hz, int i) => Hearing.Masked(hz, bed.BandDb(hz, i));
        double[] on = trouble.WithCharger ? Track.Follow(run.Work.Mains, 0.05, 0.05, run.Work.Mains[0]) : trouble.With switch
        {
            Follows.Gpu => Switch(run.GpuPower, Pc.GpuMax),
            Follows.Cpu => Switch(run.CpuPower, Pc.CpuMax),
            Follows.Both => [.. Switch(run.GpuPower, Pc.GpuMax).Zip(Switch(run.CpuPower, Pc.CpuMax), Math.Max)],
            _ => OwnTimes(),
        };
        double[] OwnTimes()
        {
            var times = new double[n];
            for (var t = trouble.On > 0 ? rng.Range(0, trouble.Off) : 0; t < Seconds; t += rng.Range(0.7, 1.4) * trouble.Off)
            {
                var end = trouble.On > 0 ? t + rng.Range(0.6, 1.5) * trouble.On : Seconds + 1;
                for (var i = (int)(t * Track.Rate); i < Math.Min(n, end * Track.Rate); i++) times[i] = 1;
                t = end;
            }
            return Track.Follow(times, 0.5, 0.8, times[0]);
        }
        var usualLevel = Median(bed, _ => true, (_, i) => bed.LevelA(i));
        double[] Switch(double[] power, double full) => [.. power.Select(p => Math.Clamp((p / full - trouble.Begins) / 0.15, 0, 1))];

        switch (trouble.Sort)
        {
            case Sort.Whine:
            case Sort.Hum:
            case Sort.Engine:
            {
                var spread = trouble.Sort switch { Sort.Hum => 0, Sort.Engine => 0.03, _ => 0.0012 };
                var drift = rng.Wander(n, spread, 3);
                double[] first = [], level = [];
                double[]? beat = trouble.BeatHz > 0 ? [.. rng.Wander(n, 0.04, 2).Select(x => trouble.BeatHz * (1 + x))] : null;
                foreach (var (ratio, less) in trouble.Partials.Prepend((1, 0)))
                {
                    double[] hz = [.. drift.Select((x, i) => trouble.Hz * ratio * (1 + x + 2 * spread * on[i]))];
                    var flutter = rng.Wander(n, trouble.Sort == Sort.Hum ? 0.2 : 0.8, 0.6);
                    var just = Median(bed, i => on[i] > 0.7, (_, i) => Just(hz[i], i)) + trouble.Above + less;
                    double[] spl = [.. on.Select((x, i) => just + 20 * Math.Log10(x + 1e-4) + flutter[i])];
                    Sounds.Tone(target, SampleRate, hz, spl, scale, rng, beat, trouble.BeatDepth);
                    if (first.Length == 0) (first, level) = (hz, spl);
                }
                return (first, level);
            }
            case Sort.Drone:
            {
                var index = Array.FindIndex(Pc.Fans, f => f.Role == trouble.Fan);
                var speed = run.Speeds[index];
                var usual = Track.Quantile(speed.Where(x => x > 0), 0.6);
                double[] first = [], level = [];
                foreach (var (ratio, less) in trouble.Partials.Prepend((1, 0)))
                {
                    double[] hz = [.. speed.Select(x => x / 60 * Pc.Fans[index].Blades * ratio)];
                    var flutter = rng.Wander(n, 0.8, 0.8);
                    var just = Median(bed, i => Math.Abs(speed[i] / usual - 1) < 0.12, (_, i) => Just(hz[i], i)) + trouble.Above + less;
                    double[] spl = [.. speed.Select((x, i) => x <= 0 ? -60 : just + 45 * Math.Log10(x / usual) + flutter[i])];
                    Sounds.Tone(target, SampleRate, hz, spl, scale, rng, [.. speed.Select(x => x / 60)], trouble.BeatDepth);
                    if (first.Length == 0) (first, level) = (hz, spl);
                }
                return (first, level);
            }
            case Sort.Chatter:
                Seeks(target, bed, run, trouble, scale);
                Sounds.Limit(target, SampleRate, Mic.LowHz, Mic.HighHz);
                return ([], run.Busy(DriveOf(trouble)));
            case Sort.Parking:
            {
                var busy = run.Busy(DriveOf(trouble));
                var sounds = DriveKnocks(rng, trouble.Sharpness, 1.8);
                var free = trouble.Delay + 1;
                for (var i = 0; i < n; i++)
                {
                    var works = busy[i] > 0.03;
                    if (works && free >= trouble.Delay) Clack(i, 0);
                    if (!works && free < trouble.Delay && free + 1 / Track.Rate >= trouble.Delay) Clack(i, 0.6);
                    free = works ? 0 : free + 1 / Track.Rate;
                }
                Sounds.Limit(target, SampleRate, Mic.LowHz, Mic.HighHz);
                return ([], busy);
                void Clack(int i, double more) =>
                    Sounds.Put(target, SampleRate, i / Track.Rate, rng.Pick(sounds), scale * Math.Pow(10, (usualLevel + trouble.Above + more + rng.Range(-1.5, 1.5)) / 20));
            }
            case Sort.Spindle:
            {
                var drive = DriveOf(trouble);
                double[] level = [];
                foreach (var (order, less) in trouble.Partials.Prepend((1, 0)))
                {
                    var spl = Motor(target, bed, run.Turns[drive], Pc.Drives[drive].Turns, order, (hz, i) => Just(hz, i) + trouble.Above + less, scale, rng);
                    if (level.Length == 0) level = spl;
                }
                return ([.. run.Turns[drive].Select(x => x / 60)], level);
            }
            case Sort.Raps:
            {
                var sounds = Enumerable.Range(0, 8).Select(_ => Sounds.Knock(SampleRate, rng,
                    [(trouble.Hz * rng.Range(0.93, 1.07), 0.015, 1), (trouble.Hz * 2.7 * rng.Range(0.95, 1.05), 0.006, 0.2 + 0.6 * trouble.Sharpness)], 0.1 + 0.4 * trouble.Sharpness, 0.003, 0, 0.5)).ToArray();
                for (var t = rng.Wait(60 / trouble.PerMinute); t < Seconds - 1; t += 0.4 + rng.Wait(60 / trouble.PerMinute))
                {
                    if (Track.At(on, t) < 0.5) continue;
                    var step = rng.Range(0.3, 0.6);
                    for (var k = rng.Int(1, trouble.Group); k > 0; k--, t += step * rng.Range(0.85, 1.15))
                        Sounds.Put(target, SampleRate, t, rng.Pick(sounds), scale * Math.Pow(10, (usualLevel + trouble.Above + rng.Range(-3, 1.5)) / 20));
                }
                Sounds.Limit(target, SampleRate, Mic.LowHz, Mic.HighHz);
                return ([], on);
            }
            default:
            {
                // Something touches the wheel once per turn.
                var speed = run.Speeds[Array.FindIndex(Pc.Fans, f => f.Role == trouble.Fan)];
                var sounds = Enumerable.Range(0, 8).Select(_ => Sounds.Knock(SampleRate, rng, [(trouble.Hz * rng.Range(0.98, 1.02), 0.004, 1), (trouble.Hz * 2.3, 0.002, 0.6)], 0.4, 0.0015)).ToArray();
                var size = usualLevel + trouble.Above;
                var wander = rng.Wander(n, 1.5, 2);
                for (var t = 0.0; t < Seconds; t += 60 / Math.Max(200, Track.At(speed, t)))
                    Sounds.Put(target, SampleRate, t + rng.Range(0, 0.001), rng.Pick(sounds), scale * Math.Pow(10, (size + Track.At(wander, t)) / 20));
                Sounds.Limit(target, SampleRate, Mic.LowHz, Mic.HighHz);
                return ([], on);
            }
        }
    }

    /// <summary>People, animals and furniture: not from the PC and not lasting.</summary>
    private float[] Visitors(int samples, double scale)
    {
        var sound = new float[samples];
        var rng = For("visitors");
        double Size(double spl) => scale * Math.Pow(10, spl / 20);
        if (Room.Birds > 0)
            for (var t = rng.Wait(60 / Room.Birds); t < Seconds - 2; t += 1 + rng.Wait(60 / Room.Birds)) Sounds.Bird(sound, SampleRate, t, rng.Range(16, 30), scale, rng);
        if (Room.Chair > 0)
            for (var t = rng.Wait(60 / Room.Chair); t < Seconds - 2; t += 4 + rng.Wait(60 / Room.Chair))
                for (var k = rng.Int(1, 4); k > 0; k--)
                    Sounds.Put(sound, SampleRate, t + rng.Range(0, 0.9), Sounds.Knock(SampleRate, rng, [(rng.Range(140, 420), 0.02, 1), (rng.Range(500, 1200), 0.01, 0.4)], 0.3, 0.01, rng.Range(0.01, 0.05), 0.5), Size(rng.Range(34, 46)));
        if (Room.Typing > 0)
        {
            var keys = Enumerable.Range(0, 10).Select(_ => Sounds.Knock(SampleRate, rng, [(rng.Range(350, 800), 0.006, 0.6), (rng.Range(1500, 2600), 0.004, 0.8), (rng.Range(3500, 5500), 0.002, 0.5)], 0.8, 0.003, rng.Range(0.05, 0.09))).ToArray();
            for (var t = rng.Wait(60 / Room.Typing); t < Seconds - 3; t += 2 + rng.Wait(60 / Room.Typing))
                for (var k = rng.Int(2, 22); k > 0 && t < Seconds - 1; k--, t += rng.Range(0.1, 0.35)) Sounds.Put(sound, SampleRate, t, rng.Pick(keys), Size(rng.Range(40, 50)));
        }
        if (!double.IsNaN(Room.Talk) || !double.IsNaN(Room.Answer))
        {
            double own = rng.Pick(105, 118, 195, 210), other = rng.Pick(100, 124, 188, 205);
            var user = rng.Chance(0.5);
            for (var t = rng.Range(1, 5); t < Seconds - 3;)
            {
                var end = Math.Min(Seconds - 1, t + rng.Range(1.2, 5));
                var level = user ? Room.Talk : Room.Answer;
                if (!double.IsNaN(level)) Sounds.Speak(sound, SampleRate, t, end, level + rng.Range(-3, 2), user ? own : other, scale, rng);
                t = end + rng.Range(0.3, 1.5) + (rng.Chance(0.15) ? rng.Range(4, 12) : 0);
                if (rng.Chance(0.45)) user = !user;
            }
        }
        Sounds.Reflect(sound, SampleRate, rng);
        Sounds.Limit(sound, SampleRate, Mic.LowHz, Mic.HighHz);
        return sound;
    }
}
