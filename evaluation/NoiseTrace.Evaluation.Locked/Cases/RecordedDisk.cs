using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Locked.Synthesis;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>
/// The recording of an open PC with a working hard disk ("pc-disk-working"), measured in advance: how busy the heads are and how
/// fast the small fan next to the disk turns, which speeds up and slows down on its own. Readings invented from these tables move
/// with what really happens in the recording.
/// </summary>
internal static class RecordedDisk
{
    public const string Id = "pc-disk-working";

    /// <summary>Head movements in every half second, 9 = 15 or more per second.</summary>
    private const string Heads =
        "2331003774379721123431000259962221000000001244675201479987699779998789998899779866899789988996574112" +
        "2000121110000012100100122244201210132111125522489999999999997347996665579998789999999987644556763224" +
        "4588767773364223433311232012112321232037741111232122123321112456897553222011134311232001289997798423" +
        "2012211111124432345556899996324774222125522663211247764210122123211112222101012233321012101221242012" +
        "2122100231001122224421222049951232111122112211222112587665689999767887565222113422453123201222797324" +
        "422111110001111138996311112223222222223321112332224786200";

    /// <summary>Turns per minute of the faster one of two fans that move together, from the third to the eighth multiple of its turns.</summary>
    private static readonly (double Second, double Rpm)[] Fan =
    [
        (14.1, 2736), (19.1, 2910), (28.4, 2910), (30.1, 2760), (35.1, 2748), (40.6, 2976), (43.1, 3654), (44.1, 3654), (45.4, 3138), (45.6, 3108),
        (47.9, 3036), (49.4, 2814), (51.6, 2748), (73.9, 2736), (76.6, 2976), (77.9, 3282), (79.1, 3246), (79.6, 3012), (80.6, 2868), (83.6, 3012),
        (92.9, 3024), (94.4, 3318), (95.4, 3402), (95.9, 3588), (96.6, 3690), (98.1, 4236), (99.6, 4458), (100.9, 4440), (102.6, 3462), (103.1, 3306),
        (104.4, 3354), (105.4, 3588), (106.4, 3984), (107.1, 4086), (108.4, 4092), (110.1, 3270), (114.9, 3186), (116.1, 2970), (117.4, 2916), (121.9, 3018),
        (123.6, 3174), (133.4, 3198), (134.6, 3510), (135.6, 3918), (136.1, 3984), (137.1, 3984), (138.6, 3348), (139.4, 3270), (142.6, 3438), (145.4, 3462),
        (160.4, 3462), (161.4, 3330), (162.4, 3330), (163.1, 3558), (164.1, 3684), (165.4, 4272), (166.1, 4368), (166.6, 4566), (167.9, 4794), (171.9, 4896),
        (173.4, 4434), (174.4, 4434), (174.6, 4578), (175.9, 4800), (180.6, 4920), (182.6, 4914), (184.6, 4398), (190.4, 4548), (190.9, 4386), (191.6, 3984),
        (192.1, 3870), (197.6, 3816), (198.6, 3492), (199.1, 3228), (199.6, 3114), (203.9, 3054), (205.4, 2922), (232.9, 3036), (234.4, 3588), (236.4, 3702),
        (237.6, 3348), (238.4, 3276), (239.1, 3030), (240.6, 2916), (249.4, 2916), (251.6, 3342), (254.6, 3444), (254.9, 3438), (255.9, 3114), (258.1, 3012),
        (262.6, 3126), (263.9, 2934), (264.6, 2916), (277.4, 2904),
    ];

    /// <summary>A small PC as the one in the recording: one fan that turns fast, graphics in the processor.</summary>
    public static Machine Compact { get; } = Pcs.Office with
    {
        Drive = "HDD 1TB", CpuFan = new(2700, 5000, 40, 78) { UpRate = 40, DownRate = 40 }, CaseFan = FanCurve.Fixed(0), CpuMaxC = 78, HeatSink = 9,
    };

    /// <summary>What a monitoring program reads on it.</summary>
    public static SensorPlan Readings(Machine m) => SensorPlan.Desktop(m).Without(Ch.GpuFan, Ch.GpuFanPct, Ch.CaseFan);

    /// <summary>Per cent of the time the disk is busy at a second of the recording.</summary>
    public static double Activity(double second)
    {
        // The movements of a second belong to requests that last a little longer than the noise.
        double At(int i) => Heads[Math.Clamp(i, 0, Heads.Length - 1)] - '0';
        var p = second * 2 - 0.5;
        var k = (int)Math.Floor(p);
        return Math.Min(99.5, 11 * (At(k) + (At(k + 1) - At(k)) * (p - k)));
    }

    public static double Rpm(double second)
    {
        var k = 1;
        while (k < Fan.Length - 1 && Fan[k].Second < second) k++;
        var (a, b) = (Fan[k - 1], Fan[k]);
        return a.Rpm + (b.Rpm - a.Rpm) * Math.Clamp((second - a.Second) / (b.Second - a.Second), 0, 1);
    }

    /// <summary>
    /// Plays stretches of the recording and lets the PC do what fits them: the activity follows the heads, the speed follows the
    /// pitch of the fan, and the processor works a moment before the fan speeds up.
    /// </summary>
    /// <param name="second">The disk is the second one; the first is a silent solid state disk that works at other times.</param>
    /// <param name="guided">The script of the scene is already complete.</param>
    public static Scene Play(Scene s, Material m, double dba, bool second, bool guided, params (double From, double To)[] cuts)
    {
        double Original(double t)
        {
            foreach (var (from, to) in cuts)
            {
                if (t < to - from) return from + t;
                t -= to - from;
            }
            return cuts[^1].To;
        }
        var length = cuts.Sum(c => c.To - c.From);
        if (!guided)
        {
            for (var t = 0.0; t < length - 0.01; t += 2)
            {
                var heat = Math.Clamp((Rpm(Original(t + 3)) - 2850) / 2000, 0, 1);
                var other = Activity(Original(t + 1)) < 35 && (int)(t / 14) % 2 == 0;
                // The recording does not tell what the processor did; it was not only the fan that made it warm and cool.
                var load = 0.04 + heat * s.R.In(0.35, 1) + (s.R.Chance(0.14) ? s.R.In(0.1, 0.35) : 0);
                s.Work.Do(new() { Seconds = Math.Min(2, length - t), Cpu = Math.Min(load, 1), Gpu = 0.02, Disk = second && other ? 0.7 : 0.02, Bursts = 0.2, BurstLoad = 0.12 }, exact: true);
            }
        }
        s.Change(second ? Ch.Disk2 : Ch.Disk, (t, _) => Activity(Original(t)));
        s.Change(second ? Ch.Disk2Mb : Ch.DiskMb, (t, v) => Activity(Original(t)) * 0.03 + 0.01 * v);
        s.Change(Ch.CpuFan, (t, _) => Rpm(Original(t)));
        return s.Recorded("disk", NoiseSource.HardDisk, dba, second ? Ch.Disk2 : Ch.Disk, c =>
        {
            var x = Recordings.Splice(m.Cut(Id)(), cuts);
            Array.Resize(ref x, c.Samples);
            return x;
        }, new Place(s.Distance, s.Distance < 1.4 ? 2 : 5), clicks: true, (NoiseSource.CpuFan, Ch.CpuFan));
    }
}
