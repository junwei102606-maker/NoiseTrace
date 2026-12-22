using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>Hidden physical quantities of the PC. Sounds follow them exactly, readings only show them as monitoring programs do.</summary>
internal enum Ch
{
    CpuLoad, CpuPower, CpuTemp, CpuClock, CpuFan,
    GpuLoad, GpuPower, GpuTemp, GpuHot, GpuClock, GpuMemClock, GpuFan, GpuFanPct, GpuMemUsed,
    CaseFan, CaseFan2, Pump, PsuFan,
    Fps, Disk, DiskMb, DiskTemp, Disk2, Disk2Mb,
    /// <summary>Head movements per second of the first and the second disk.</summary>
    Seeks, Seeks2,
    /// <summary>Speed of the platters, 0..1 of the nominal speed.</summary>
    Spin, Spin2,
    Ac, BatteryRate, BatteryLevel,
    MemLoad, BoardTemp, SystemPower, Vcore, Network,
    /// <summary>Watts drawn from the charger, 0 on battery.</summary>
    ChargerPower,
}

/// <summary>A quantity over time at <see cref="Rate.Control"/>.</summary>
internal sealed class Track(float[] v)
{
    public float[] V { get; } = v;

    public double At(double seconds)
    {
        var p = Math.Clamp(seconds * Rate.Control, 0, V.Length - 1.001);
        var i = (int)p;
        return V[i] + (V[i + 1] - V[i]) * (p - i);
    }

    public double Tick(int i) => V[Math.Clamp(i, 0, V.Length - 1)];

    /// <summary>Mean over the time span that ends at <paramref name="end"/>.</summary>
    public double Mean(double end, double seconds)
    {
        var b = Math.Clamp((int)(end * Rate.Control), 0, V.Length - 1);
        var a = Math.Clamp((int)((end - seconds) * Rate.Control), 0, b);
        var s = 0.0;
        for (var i = a; i <= b; i++) s += V[i];
        return s / (b - a + 1);
    }

    public Track Map(Func<double, double> f) => new(Array.ConvertAll(V, x => (float)f(x)));

    public static Track Of(int count, Func<int, double> f)
    {
        var v = new float[count];
        for (var i = 0; i < count; i++) v[i] = (float)f(i);
        return new Track(v);
    }

    public double High()
    {
        var s = (float[])V.Clone();
        Array.Sort(s);
        return s[(int)(0.95 * (s.Length - 1))];
    }
}

/// <summary>How a fan is controlled: speed from a temperature, or always the same.</summary>
internal sealed record FanCurve(double MinRpm, double MaxRpm, double FromC, double ToC)
{
    /// <summary>Stands still below <see cref="FromC"/>.</summary>
    public bool Stops { get; init; }
    /// <summary>Kick with which a standing fan is started, share of the maximum speed.</summary>
    public double Kick { get; init; }
    /// <summary>Change of the speed in percent of the range per second.</summary>
    public double UpRate { get; init; } = 7;
    public double DownRate { get; init; } = 2.5;
    public double Hysteresis { get; init; } = 2.5;
    /// <summary>Seconds over which the controller averages the temperature.</summary>
    public double Smooth { get; init; } = 3;

    public static FanCurve Fixed(double rpm) => new(rpm, rpm, 0, 100);
}

internal enum Follows { Cpu, Gpu, Hotter, Board }

internal sealed record Machine
{
    public string Cpu { get; init; } = "Intel Core i5-12400F";
    public string Gpu { get; init; } = "NVIDIA GeForce RTX 3060";
    public string Board { get; init; } = "B660M";
    public string Drive { get; init; } = "SSD 1TB";
    public string Drive2 { get; init; } = "";
    public double CpuIdleW { get; init; } = 16;
    public double CpuMaxW { get; init; } = 95;
    public double CpuIdleC { get; init; } = 37;
    public double CpuMaxC { get; init; } = 74;
    public double GpuIdleW { get; init; } = 15;
    public double GpuMaxW { get; init; } = 170;
    public double GpuIdleC { get; init; } = 39;
    public double GpuMaxC { get; init; } = 69;
    public double GpuMaxMhz { get; init; } = 1905;
    public double CpuMaxMhz { get; init; } = 4400;
    /// <summary>Power of everything else, before the losses of the power supply.</summary>
    public double RestW { get; init; } = 38;
    public FanCurve CpuFan { get; init; } = new(720, 1650, 45, 80);
    public FanCurve GpuFan { get; init; } = new(1050, 2300, 50, 78);
    public FanCurve CaseFan { get; init; } = new(620, 1150, 42, 80);
    public Follows CaseFollows { get; init; } = Follows.Cpu;
    public FanCurve? CaseFan2 { get; init; }
    public FanCurve? Pump { get; init; }
    /// <summary>From total power in watts instead of a temperature.</summary>
    public FanCurve PsuFan { get; init; } = new(450, 1300, 150, 600);
    /// <summary>Time constant of the cooler, seconds.</summary>
    public double HeatSink { get; init; } = 28;
    public bool Laptop { get; init; }
    public double ChargeW { get; init; } = 42;
    public double BatteryStart { get; init; } = 55;
}

internal sealed record Step
{
    public required double Seconds { get; init; }
    public double Cpu { get; init; }
    public double Gpu { get; init; }
    public double Fps { get; init; }
    /// <summary>Share of the time the disk is busy.</summary>
    public double Disk { get; init; }
    public double Disk2 { get; init; }
    /// <summary>Long reads instead of many small ones: few head movements.</summary>
    public bool Sequential { get; init; }
    /// <summary>Relative size of the fluctuations within the step.</summary>
    public double Unrest { get; init; } = 0.06;
    /// <summary>Short bursts of processor work per second (opening pages, background tasks).</summary>
    public double Bursts { get; init; } = 0.12;
    public double BurstLoad { get; init; } = 0.25;
    public bool Ac { get; init; } = true;
}

/// <summary>What the user does with the PC during the recording.</summary>
internal sealed class Script(Rand r)
{
    private readonly List<Step> _steps = [];
    private readonly List<(string Condition, double Start, double End)> _phases = [];
    private bool _ac = true;
    private double _seconds;

    public double Seconds => _seconds;
    public string? Test { get; private set; }
    public IReadOnlyList<Step> Steps => _steps;

    public Script Do(Step step, bool exact = false)
    {
        // Whole ticks, and nobody works to the second.
        var s = Math.Round((exact ? step.Seconds : r.Spread(step.Seconds, 0.14)) * Rate.Control) / Rate.Control;
        _steps.Add(step with { Seconds = s, Ac = _ac });
        _seconds += s;
        return this;
    }

    public Script Repeat(int times, Action<Script> round)
    {
        for (var i = 0; i < times; i++) round(this);
        return this;
    }

    public Script Idle(double s) => Do(new() { Seconds = s, Cpu = 0.025, Gpu = 0.02, Disk = 0.004 });
    public Script Browse(double s) => Do(new() { Seconds = s, Cpu = 0.07, Gpu = 0.05, Disk = 0.02, Bursts = 0.4, BurstLoad = 0.35, Unrest = 0.3 });
    public Script Office(double s) => Do(new() { Seconds = s, Cpu = 0.05, Gpu = 0.03, Disk = 0.015, Bursts = 0.3, BurstLoad = 0.2, Unrest = 0.25 });
    public Script Video(double s) => Do(new() { Seconds = s, Cpu = 0.08, Gpu = 0.13, Disk = 0.01, Bursts = 0.15, BurstLoad = 0.1 });
    public Script Call(double s) => Do(new() { Seconds = s, Cpu = 0.22, Gpu = 0.16, Disk = 0.01, Bursts = 0.3, BurstLoad = 0.15, Unrest = 0.15 });
    public Script Compile(double s) => Do(new() { Seconds = s, Cpu = 0.92, Gpu = 0.03, Disk = 0.12, Unrest = 0.07 });
    public Script Encode(double s) => Do(new() { Seconds = s, Cpu = 0.99, Gpu = 0.02, Disk = 0.03, Unrest = 0.01 });
    public Script Game(double s, double fps, double gpu = 0.97, double cpu = 0.42) =>
        Do(new() { Seconds = s, Cpu = cpu, Gpu = gpu, Fps = fps, Disk = 0.03, Unrest = 0.09, Bursts = 0.2, BurstLoad = 0.15 });
    /// <summary>A game limited to a fixed frame rate.</summary>
    public Script Capped(double s, double fps, double gpu = 0.45) =>
        Do(new() { Seconds = s, Cpu = 0.27, Gpu = gpu, Fps = fps, Disk = 0.02, Unrest = 0.07 });
    /// <summary>A simple picture drawn as fast as possible.</summary>
    public Script Menu(double s, double fps) => Do(new() { Seconds = s, Cpu = 0.2, Gpu = 0.8, Fps = fps, Disk = 0.01, Unrest = 0.03 });
    public Script Loading(double s) => Do(new() { Seconds = s, Cpu = 0.5, Gpu = 0.15, Fps = 60, Disk = 0.75, Unrest = 0.2 });
    /// <summary>Work on the graphics card alone (rendering, neural networks).</summary>
    public Script Compute(double s) => Do(new() { Seconds = s, Cpu = 0.06, Gpu = 1, Unrest = 0.015 });
    public Script Copy(double s) => Do(new() { Seconds = s, Cpu = 0.07, Gpu = 0.02, Disk = 0.96, Sequential = true });
    public Script Scan(double s, double disk = 0.85) => Do(new() { Seconds = s, Cpu = 0.16, Gpu = 0.02, Disk = disk, Unrest = 0.15 });

    public Script Plug(bool connected) { _ac = connected; return this; }

    /// <summary>
    /// A guided test. Between the measured phases the user reads the instruction and sets the PC up; its state changes there.
    /// </summary>
    public Script Guided(string test, int rounds, params (string Condition, double Seconds, Action<Script> Work)[] phases)
    {
        Test = test;
        for (var round = 0; round < rounds; round++)
            foreach (var (condition, seconds, work) in phases)
            {
                var first = _steps.Count;
                work(this);
                // The first step of a phase also covers the instruction; the last one ends with the measuring time.
                var wait = Math.Round(r.In(4, 8) * Rate.Control) / Rate.Control;
                var start = _seconds - _steps.Skip(first).Sum(s => s.Seconds);
                _steps[first] = _steps[first] with { Seconds = _steps[first].Seconds + wait };
                var rest = start + wait + seconds - _steps.Take(_steps.Count - 1).Sum(s => s.Seconds);
                if (rest <= 0) throw new InvalidOperationException("The steps of a phase are longer than the phase.");
                _steps[^1] = _steps[^1] with { Seconds = Math.Round(rest * Rate.Control) / Rate.Control };
                _seconds = _steps.Sum(s => s.Seconds);
                _phases.Add((condition, start + wait, _seconds));
            }
        return this;
    }

    public IReadOnlyList<SessionSegment> Segments() =>
    [
        .. _phases.Select((p, i) => new SessionSegment
        {
            Id = $"seg{i + 1}", Start = Math.Round(p.Start, 2), End = Math.Round(p.End, 2), Condition = p.Condition,
            Label = p.Condition switch
            {
                "custom-a" => LocalizedText.Literal("A"),
                "custom-b" => LocalizedText.Literal("B"),
                _ => new LocalizedText($"engine.condition.{p.Condition}"),
            },
            Repeat = _phases.Take(i + 1).Count(x => x.Condition == p.Condition),
        }),
    ];
}
/// <summary>The PC over the whole recording.</summary>
internal sealed class PcState
{
    private readonly Dictionary<Ch, Track> _tracks = [];
    public int Ticks { get; private init; }
    public double Seconds { get; private init; }
    public Track this[Ch c] => _tracks[c];
    public bool Has(Ch c) => _tracks.ContainsKey(c);

    /// <param name="changes">Interventions that the script cannot express, such as a fan set by hand: (channel, (seconds, value) → value).</param>
    public static PcState Run(Machine m, Script script, IReadOnlyList<(Ch Channel, Func<double, double, double> Change)> changes, Rand random)
    {
        const double dt = 1.0 / Rate.Control;
        var n = (int)Math.Round(script.Seconds * Rate.Control) + 2;
        var v = Enum.GetValues<Ch>().ToDictionary(c => c, _ => new float[n]);
        var state = new PcState { Ticks = n, Seconds = script.Seconds };
        Func<double, double, double>? Change(Ch c) => changes.FirstOrDefault(x => x.Channel == c).Change;
        double Apply(Ch c, int i, double x) => Change(c)?.Invoke(i * dt, x) ?? x;

        var r = random.Fork("state");
        float[] w1 = r.Wander(n, Rate.Control, 1.6), w2 = r.Wander(n, Rate.Control, 2.4), w3 = r.Wander(n, Rate.Control, 1.1),
            w4 = r.Wander(n, Rate.Control, 0.25), slow = r.Wander(n, Rate.Control, 60), net = r.Wander(n, Rate.Control, 4);

        var step = 0;
        var stepEnd = script.Steps[0].Seconds;
        double cpu = script.Steps[0].Cpu, gpu = script.Steps[0].Gpu, burst = 0, burstEnd = 0, nextBurst = r.Wait(0.1);
        double cpuP = 0, gpuP = 0;
        var room = m.CpuIdleC;
        double cpuDie = 0, cpuSink = 0, gpuDie = 0, gpuSink = 0, board = 0;
        double[] felt = new double[5], held = new double[5], duty = new double[5], rpm = new double[5], kick = new double[5];
        Array.Fill(held, -99);
        Array.Fill(felt, double.NaN);
        var level = m.BatteryStart;
        var memory = r.In(28, 55);
        double vram = r.In(600, 1500), diskOn = 0, diskSwitch = 0, disk2On = 0, disk2Switch = 0, diskT = r.In(31, 37);

        // Before the recording the PC has been in the first state for a while; run the slow quantities in.
        for (var i = -(int)(150 / dt); i < n; i++)
        {
            var t = i * dt;
            var k = Math.Max(i, 0);
            while (step < script.Steps.Count - 1 && t >= stepEnd) stepEnd += script.Steps[++step].Seconds;
            var s = script.Steps[step];

            if (t >= nextBurst)
            {
                burst = s.BurstLoad * r.In(0.4, 1.3);
                burstEnd = t + r.In(0.15, 1.4);
                nextBurst = t + r.Wait(Math.Max(s.Bursts, 0.02));
            }
            var cpuGoal = Math.Clamp(s.Cpu * (1 + s.Unrest * w1[k]) + (t < burstEnd ? burst : 0), 0.008, 1);
            var gpuGoal = Math.Clamp(s.Gpu * (1 + s.Unrest * w2[k]) + (t < burstEnd ? burst * 0.12 : 0), 0.004, 1);
            cpu += (cpuGoal - cpu) * Math.Min(1, dt / 0.12);
            gpu += (gpuGoal - gpu) * Math.Min(1, dt / 0.15);
            // On battery a laptop does not give its chips full power.
            var onBattery = m.Laptop && !s.Ac;
            cpuP = m.CpuIdleW + (m.CpuMaxW - m.CpuIdleW) * Math.Pow(cpu, 0.78) * (1 + 0.015 * w4[k]) * (onBattery ? 0.65 : 1);
            gpuP = m.GpuIdleW + (m.GpuMaxW - m.GpuIdleW) * Math.Pow(gpu, 1.15) * (1 + 0.03 * w3[k]) * (onBattery ? 0.45 : 1);

            // Die and heat sink as two time constants; more air makes the heat sink a little cooler.
            var cpuRise = (m.CpuMaxC - m.CpuIdleC) * (cpuP - m.CpuIdleW) / (m.CpuMaxW - m.CpuIdleW);
            var gpuRise = (m.GpuMaxC - m.GpuIdleC) * (gpuP - m.GpuIdleW) / Math.Max(1, m.GpuMaxW - m.GpuIdleW);
            cpuDie += (0.45 * cpuRise - cpuDie) * dt / 1.2;
            cpuSink += (0.55 * cpuRise - cpuSink) * dt / m.HeatSink;
            gpuDie += (0.3 * gpuRise - gpuDie) * dt / 1.8;
            gpuSink += (0.7 * gpuRise - gpuSink) * dt / (m.HeatSink * 1.1);
            var cpuT = room + cpuDie + cpuSink + 0.4 * slow[k];
            var gpuT = m.GpuIdleC + gpuDie + gpuSink + 0.3 * slow[k];
            board += (0.12 * (cpuSink + gpuSink) - board) * dt / 90;

            var total = (cpuP + gpuP + m.RestW) / 0.89;
            double Fan(int f, FanCurve? curve, double celsius, Ch channel)
            {
                if (curve is null) return 0;
                if (double.IsNaN(felt[f])) felt[f] = celsius;
                felt[f] += (celsius - felt[f]) * dt / curve.Smooth;
                if (Math.Abs(felt[f] - held[f]) > curve.Hysteresis || held[f] < -90) held[f] = felt[f];
                var share = Math.Clamp((held[f] - curve.FromC) / (curve.ToC - curve.FromC), 0, 1);
                var stopped = curve.Stops && (duty[f] <= -1 ? felt[f] < curve.FromC + 1 : felt[f] < curve.FromC - 5);
                if (i < 0 && i < -(int)(149.9 / dt)) duty[f] = stopped ? -1 : share;
                if (stopped) duty[f] = -1;
                else if (duty[f] <= -1) { duty[f] = 0; kick[f] = 0.9; }
                else duty[f] += Math.Clamp(share - duty[f], -curve.DownRate / 100 * dt, curve.UpRate / 100 * dt);
                var goal = duty[f] < 0 ? 0 : curve.MinRpm + (curve.MaxRpm - curve.MinRpm) * duty[f];
                if ((kick[f] -= dt) > 0 && curve.Kick > 0) goal = Math.Max(goal, curve.Kick * curve.MaxRpm);
                goal = i >= 0 ? Apply(channel, i, goal) : Apply(channel, 0, goal);
                rpm[f] += (goal - rpm[f]) * Math.Min(1, dt / (goal < rpm[f] ? 1.3 : 0.7));
                return rpm[f] < 25 ? 0 : rpm[f];
            }
            var cpuFan = Fan(0, m.CpuFan, cpuT, Ch.CpuFan);
            var gpuFan = Fan(1, m.GpuFan, gpuT, Ch.GpuFan);
            var caseT = m.CaseFollows switch { Follows.Cpu => cpuT, Follows.Gpu => gpuT, Follows.Hotter => Math.Max(cpuT, gpuT), _ => 36 + board };
            var caseFan = Fan(2, m.CaseFan, caseT, Ch.CaseFan);
            var case2 = Fan(3, m.CaseFan2, caseT, Ch.CaseFan2);
            var pump = Fan(4, m.Pump, cpuT, Ch.Pump);
            if (i < 0) continue;

            v[Ch.CpuLoad][i] = (float)(cpu * 100);
            v[Ch.CpuPower][i] = (float)cpuP;
            v[Ch.CpuTemp][i] = (float)cpuT;
            v[Ch.CpuClock][i] = (float)(m.CpuMaxMhz * (cpu < 0.05 ? 0.35 + 0.5 * r.Next() : 0.93 + 0.05 * (1 - cpu)));
            v[Ch.Vcore][i] = (float)(0.78 + 0.45 * Math.Pow(cpu, 0.3) + 0.01 * w4[i]);
            v[Ch.GpuLoad][i] = (float)(gpu * 100);
            v[Ch.GpuPower][i] = (float)gpuP;
            v[Ch.GpuTemp][i] = (float)gpuT;
            v[Ch.GpuHot][i] = (float)(gpuT + 4 + 0.35 * gpuDie + 0.055 * gpuP);
            v[Ch.GpuClock][i] = (float)(gpu < 0.03 ? 210 : m.GpuMaxMhz * (0.75 + 0.25 * Math.Min(1, gpu * 2)) - 15 * Math.Round((gpuT - 50) / 6));
            v[Ch.GpuMemClock][i] = gpu < 0.03 ? 405 : 7501;
            vram += ((gpu > 0.3 ? 6200 : 1100) - vram) * dt / 6;
            v[Ch.GpuMemUsed][i] = (float)vram;
            v[Ch.CpuFan][i] = (float)cpuFan;
            v[Ch.GpuFan][i] = (float)gpuFan;
            v[Ch.GpuFanPct][i] = (float)(gpuFan / Math.Max(1, m.GpuFan.MaxRpm * 1.25) * 100);
            v[Ch.CaseFan][i] = (float)caseFan;
            v[Ch.CaseFan2][i] = (float)case2;
            v[Ch.Pump][i] = (float)pump;
            var psuDuty = Math.Clamp((total - m.PsuFan.FromC) / (m.PsuFan.ToC - m.PsuFan.FromC), 0, 1);
            var psuGoal = m.PsuFan.Stops && total < m.PsuFan.FromC ? 0 : m.PsuFan.MinRpm + (m.PsuFan.MaxRpm - m.PsuFan.MinRpm) * psuDuty;
            var psuBefore = i == 0 ? psuGoal : v[Ch.PsuFan][i - 1];
            v[Ch.PsuFan][i] = (float)(psuBefore + (Apply(Ch.PsuFan, i, psuGoal) - psuBefore) * dt / 6);
            v[Ch.Fps][i] = (float)Math.Max(0, s.Fps * (1 + (s.Fps is 60 or 30 or 0 ? 0.004 : 0.055) * w3[i] + 0.03 * w2[i] * (s.Fps > 60 ? 1 : 0)));

            // Disks work in stretches, not evenly.
            if (t >= diskSwitch) { diskOn = r.Chance(s.Disk) ? 1 : 0; diskSwitch = t + (s.Disk > 0.9 ? 2 : r.In(0.1, s.Disk < 0.05 ? 0.5 : 1.6)); }
            if (t >= disk2Switch) { disk2On = r.Chance(s.Disk2) ? 1 : 0; disk2Switch = t + r.In(0.1, s.Disk2 < 0.05 ? 0.5 : 1.6); }
            var busy = diskOn * Math.Clamp(0.93 + 0.08 * w4[i], 0.3, 1);
            var busy2 = disk2On * Math.Clamp(0.93 + 0.08 * w4[i], 0.3, 1);
            v[Ch.Disk][i] = (float)Apply(Ch.Disk, i, busy * 100);
            v[Ch.DiskMb][i] = (float)Apply(Ch.DiskMb, i, busy * (s.Sequential ? 145 + 12 * w2[i] : 3 + 2 * Math.Abs(w2[i])));
            v[Ch.Seeks][i] = (float)Apply(Ch.Seeks, i, busy * (s.Sequential ? 7 : 62 + 12 * w1[i]));
            v[Ch.Disk2][i] = (float)Apply(Ch.Disk2, i, busy2 * 100);
            v[Ch.Disk2Mb][i] = (float)Apply(Ch.Disk2Mb, i, busy2 * (s.Sequential ? 130 + 10 * w2[i] : 2.5 + 2 * Math.Abs(w1[i])));
            v[Ch.Seeks2][i] = (float)Apply(Ch.Seeks2, i, busy2 * (s.Sequential ? 7 : 58 + 12 * w3[i]));
            diskT += (33 + 5 * (busy + busy2) - diskT) * dt / 400;
            v[Ch.DiskTemp][i] = (float)diskT;
            v[Ch.Spin][i] = (float)Apply(Ch.Spin, i, 1);
            v[Ch.Spin2][i] = (float)Apply(Ch.Spin2, i, 1);

            memory += ((s.Cpu > 0.4 ? 58 : 38) - memory) * dt / 40 + 0.05 * w4[i];
            v[Ch.MemLoad][i] = (float)Math.Clamp(memory, 12, 94);
            v[Ch.BoardTemp][i] = (float)(33 + board + 0.5 * slow[i]);
            v[Ch.SystemPower][i] = (float)total;
            v[Ch.Network][i] = (float)Math.Max(0, 0.15 * Math.Exp(1.1 * net[i]));

            var ac = Apply(Ch.Ac, i, s.Ac ? 1 : 0) > 0.5;
            v[Ch.Ac][i] = ac ? 1 : 0;
            var charge = !m.Laptop || level >= 99.5 ? 0 : m.ChargeW * Math.Clamp((100 - level) / 18, 0.05, 1) * Math.Clamp(1.15 - total / 240, 0.2, 1);
            var rate = ac ? charge : -total;
            var before = i == 0 ? rate : v[Ch.BatteryRate][i - 1];
            v[Ch.BatteryRate][i] = (float)(before + (rate - before) * dt / 0.8);
            level = Math.Clamp(level + rate * dt / 3600 / 62 * 100, 1, 100);
            v[Ch.BatteryLevel][i] = (float)level;
            v[Ch.ChargerPower][i] = ac ? (float)(total + Math.Max(0, v[Ch.BatteryRate][i])) : 0;
        }
        foreach (var (c, values) in v) state._tracks[c] = new Track(values);
        return state;
    }
}
