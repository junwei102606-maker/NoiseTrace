using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Simulation;

/// <summary>True physical state of the virtual PC at one tick. Sensors see it only through <see cref="SensorBank"/>.</summary>
internal struct HardwareState
{
    public double GpuLoad;          // percent
    public double GpuBusy;          // fraction of a frame during which the GPU works, 0..1
    public double GpuPower;         // watts, instantaneous
    public double GpuTemperature;
    public double GpuClock;
    public double GpuMemoryMegabytes;
    public double GpuFanDuty;       // percent, NaN without that fan
    public double GpuFanRpm;        // NaN without that fan
    public double CpuLoad;
    public double CpuPower;
    public double CpuTemperature;
    public double CpuClock;
    public double CpuFanRpm;
    public double CaseFanRpm;       // NaN without that fan
    public double PumpRpm;          // NaN without a pump
    public double FrameRate;        // NaN while nothing is presented
    public double SystemPower;
    public bool ChargerConnected;   // always true for a tower
    public double BatteryLevel;     // percent, NaN without a battery
    public double BatteryRate;      // watts, + charging, NaN without a battery
    public double DiskActivity;
    public double MemoryLoad;

    public readonly double FanRpm(FanPosition fan) => fan switch
    {
        FanPosition.Cpu => CpuFanRpm,
        FanPosition.Gpu => GpuFanRpm,
        _ => CaseFanRpm,
    };
}

/// <summary>What the script or the user asks of the PC during one tick.</summary>
internal readonly record struct HardwareInputs(Workload Workload, double Intensity, bool FrameCap, bool ChargerConnected, double? CaseFanDuty);

/// <summary>Constants of one kind of PC.</summary>
internal sealed record HardwareProfile
{
    public required double GpuIdleWatts { get; init; }
    public required double GpuMaxWatts { get; init; }
    public required double GpuKelvinPerWatt { get; init; }
    public required double CpuIdleWatts { get; init; }
    public required double CpuMaxWatts { get; init; }
    /// <summary>Package to heatsink; follows power within half a second.</summary>
    public required double CpuDieKelvinPerWatt { get; init; }
    /// <summary>Heatsink to air at full fan speed.</summary>
    public required double CpuKelvinPerWatt { get; init; }
    public required double OtherWatts { get; init; }
    /// <summary>Frame rate in a demanding scene without a cap.</summary>
    public required double FrameRate { get; init; }
    public required double CpuFanMaxRpm { get; init; }
    public double GpuFanMaxRpm { get; init; } = double.NaN;
    public double CaseFanMaxRpm { get; init; } = double.NaN;
    public double PumpRpm { get; init; } = double.NaN;
    public double BatteryWattHours { get; init; } = double.NaN;

    public double FanMaxRpm(FanPosition fan) => fan switch
    {
        FanPosition.Cpu => CpuFanMaxRpm,
        FanPosition.Gpu => GpuFanMaxRpm,
        _ => CaseFanMaxRpm,
    };

    public static HardwareProfile For(VirtualDevice device) => device == VirtualDevice.Laptop ? Laptop : Tower;

    private static readonly HardwareProfile Tower = new()
    {
        GpuIdleWatts = 14, GpuMaxWatts = 285, GpuKelvinPerWatt = 0.11,
        CpuIdleWatts = 22, CpuMaxWatts = 125, CpuDieKelvinPerWatt = 0.15, CpuKelvinPerWatt = 0.22,
        OtherWatts = 45, FrameRate = 124,
        CpuFanMaxRpm = 1900, GpuFanMaxRpm = 3000, CaseFanMaxRpm = 1800, PumpRpm = 2700,
    };

    private static readonly HardwareProfile Laptop = new()
    {
        GpuIdleWatts = 4, GpuMaxWatts = 75, GpuKelvinPerWatt = 0.45,
        CpuIdleWatts = 6, CpuMaxWatts = 45, CpuDieKelvinPerWatt = 0.3, CpuKelvinPerWatt = 0.6,
        OtherWatts = 9, FrameRate = 72, CpuFanMaxRpm = 5200, BatteryWattHours = 70,
    };
}

/// <summary>
/// Dynamics of the virtual PC, advanced in fixed steps. Deliberately simple: first-order lags everywhere.
/// <list type="bullet">
/// <item>Power follows load within about 20 ms: <c>P = idle + (max - idle) * utilisation</c>.</item>
/// <item>Temperature: <c>dT/dt = (T_air + P * R(fan) - T) / tau</c> with <c>R = R_full / (0.2 + 0.8 * speed)</c>,
/// tau 22 s (graphics card) and 40 s (processor heatsink).</item>
/// <item>Fans: duty from a temperature curve, at most 4 % per second; rotor lag 0.9 s up and 1.6 s down.</item>
/// <item>Frames: the uncapped rate falls with scene complexity. With a cap the card idles for the rest of each
/// frame, so load and power fall in proportion.</item>
/// </list>
/// </summary>
internal sealed class HardwareModel
{
    private const double Dt = ScenarioEngine.TickSeconds;
    private const double AirCelsius = 26;
    private const double FrameCapFps = 60;
    private const double WarmUpSeconds = 40;

    private readonly HardwareProfile _p;
    private readonly NoiseRandom _random;
    private readonly FanModel? _gpuFan;
    private readonly FanModel _cpuFan;
    private readonly FanModel? _caseFan;

    private HardwareState _s;
    private double _heatsink;
    private double _scene = 0.8;        // complexity of the current scene, smoothed
    private double _sceneTarget = 0.8;
    private double _sceneLeft = 5;
    private double _cpuWander, _gpuWander, _fpsWander, _pumpWander;
    private double _blipLeft, _blipSize;
    private double _diskLeft, _diskLevel;

    public HardwareModel(HardwareProfile profile, long seed, in HardwareInputs first)
    {
        _p = profile;
        _random = new NoiseRandom(seed);
        _cpuFan = new FanModel(profile.CpuFanMaxRpm, _random, stopBelow: 0,
            double.IsNaN(profile.BatteryWattHours) ? [(35, 28), (60, 45), (75, 75), (85, 100)] : [(40, 30), (60, 50), (78, 85), (88, 100)]);
        if (!double.IsNaN(profile.GpuFanMaxRpm)) _gpuFan = new FanModel(profile.GpuFanMaxRpm, _random, stopBelow: 48, [(52, 30), (65, 52), (75, 80), (85, 100)]);
        if (!double.IsNaN(profile.CaseFanMaxRpm)) _caseFan = new FanModel(profile.CaseFanMaxRpm, _random, stopBelow: 0, [(40, 35), (70, 62), (85, 100)]);

        _s.GpuTemperature = AirCelsius + 8;
        _heatsink = AirCelsius + 10;
        _s.CpuTemperature = _heatsink + 2;
        _s.CpuLoad = 4;
        _s.GpuClock = 210;
        _s.GpuMemoryMegabytes = 900;
        _s.MemoryLoad = 34;
        _s.BatteryLevel = double.IsNaN(profile.BatteryWattHours) ? double.NaN : 62;
        _s.BatteryRate = double.IsNaN(profile.BatteryWattHours) ? double.NaN : 0;

        // The PC has been idling for a while when the scenario begins, so temperatures and fans start settled.
        var idle = first with { Workload = Workload.Idle };
        for (var i = 0; i < (int)(WarmUpSeconds / Dt); i++) Step(in idle);
    }

    public ref readonly HardwareState State => ref _s;

    public void Step(in HardwareInputs input)
    {
        StepScene();
        StepGpu(in input);
        StepCpu(in input);
        _s.SystemPower = (_s.GpuPower + _s.CpuPower + _p.OtherWatts) / 0.9;
        StepThermal(input.CaseFanDuty);
        StepBattery(input.ChargerConnected);
        StepRest(input.Workload);
    }

    /// <summary>Scenes last 4 to 10 s; one in six is a short loading screen with little to draw.</summary>
    private void StepScene()
    {
        _sceneLeft -= Dt;
        if (_sceneLeft <= 0)
        {
            var loading = _random.NextUniform() < 1.0 / 6;
            _sceneTarget = loading ? 0.1 : Between(0.65, 1);
            _sceneLeft = loading ? Between(1, 2.5) : Between(4, 10);
        }

        _scene += (_sceneTarget - _scene) * Lag(0.08);
    }

    private void StepGpu(in HardwareInputs input)
    {
        Wander(ref _gpuWander, 0.02, 0.4);
        Wander(ref _fpsWander, 0.03, 0.6);
        double busy, depth;
        var fps = double.NaN;
        switch (input.Workload)
        {
            case Workload.Game:
                var uncapped = _p.FrameRate * 1.1 / (0.6 + 0.5 * _scene) * (1 + _fpsWander);
                fps = input.FrameCap ? Math.Min(FrameCapFps, uncapped) : uncapped;
                busy = fps / uncapped * input.Intensity;
                depth = 0.3 + 0.7 * _scene;
                break;
            case Workload.FullLoad:
                busy = input.Intensity;
                depth = 0.97;
                break;
            default:
                busy = 0.02;
                depth = 0.1;
                break;
        }

        busy = Math.Clamp(busy, 0, 1);
        var used = Math.Clamp(busy * depth * (1 + _gpuWander), 0, 1);
        _s.FrameRate = fps;
        _s.GpuBusy = busy;
        _s.GpuLoad = Math.Clamp(100 * busy * (0.97 + _gpuWander), 0, 100);
        _s.GpuPower += (_p.GpuIdleWatts + (_p.GpuMaxWatts - _p.GpuIdleWatts) * used - _s.GpuPower) * Lag(0.02);
        _s.GpuClock += (210 + 2340 * Math.Min(1, busy * 2) - _s.GpuClock) * Lag(0.15);
        var memory = input.Workload is Workload.Game or Workload.FullLoad ? 7400 : 900;
        _s.GpuMemoryMegabytes += (memory - _s.GpuMemoryMegabytes) * Lag(1.5);
    }

    private void StepCpu(in HardwareInputs input)
    {
        Wander(ref _cpuWander, 1, 0.5);
        var (level, spread) = input.Workload switch
        {
            Workload.Game => (36.0 * input.Intensity, 4.0),
            Workload.CpuWork => (95.0 * input.Intensity, 1.5),
            Workload.FullLoad => (92.0 * input.Intensity, 1.5),
            _ => (3.0, 0.8),
        };

        // Background tasks wake up every ten seconds or so.
        _blipLeft -= Dt;
        if (_blipLeft < 0)
        {
            if (_blipSize > 0) (_blipSize, _blipLeft) = (0, 10 * _random.NextExponential());
            else (_blipSize, _blipLeft) = (Between(6, 18), Between(0.4, 1.2));
        }

        var target = Math.Clamp(level + spread * _cpuWander + _blipSize, 0.5, 100);
        _s.CpuLoad += (target - _s.CpuLoad) * Lag(0.05);
        var used = Math.Pow(_s.CpuLoad / 100, 0.9);
        _s.CpuPower += (_p.CpuIdleWatts + (_p.CpuMaxWatts - _p.CpuIdleWatts) * used - _s.CpuPower) * Lag(0.03);
        _s.CpuClock = 1200 + 3600 * Math.Sqrt(_s.CpuLoad / 100);
    }

    private void StepThermal(double? caseFanDuty)
    {
        var hottest = Math.Max(_s.CpuTemperature, _s.GpuTemperature);
        _cpuFan.Step(_gpuFan is null ? hottest : _s.CpuTemperature, null);
        _gpuFan?.Step(_s.GpuTemperature, null);
        _caseFan?.Step(hottest, caseFanDuty);

        var caseAir = AirCelsius + 0.012 * (_s.GpuPower + _s.CpuPower);
        var gpuCooling = 0.2 + 0.8 * (_gpuFan ?? _cpuFan).Speed;
        var cpuCooling = 0.2 + 0.8 * _cpuFan.Speed;
        _s.GpuTemperature += (caseAir + _s.GpuPower * _p.GpuKelvinPerWatt / gpuCooling - _s.GpuTemperature) * (Dt / 22);
        _heatsink += (caseAir + _s.CpuPower * _p.CpuKelvinPerWatt / cpuCooling - _heatsink) * (Dt / 40);
        _s.CpuTemperature += (_heatsink + _s.CpuPower * _p.CpuDieKelvinPerWatt - _s.CpuTemperature) * Lag(0.5);

        _s.CpuFanRpm = _cpuFan.Rpm;
        _s.GpuFanRpm = _gpuFan?.Rpm ?? double.NaN;
        _s.GpuFanDuty = _gpuFan?.Duty ?? double.NaN;
        _s.CaseFanRpm = _caseFan?.Rpm ?? double.NaN;
        Wander(ref _pumpWander, 0.002, 4);
        _s.PumpRpm = _p.PumpRpm * (1 + _pumpWander);
    }

    private void StepBattery(bool charger)
    {
        if (double.IsNaN(_p.BatteryWattHours))
        {
            _s.ChargerConnected = true;
            return;
        }

        _s.ChargerConnected = charger;
        // Constant power up to 90 %, then tapering off; on battery the whole system draws from it.
        var target = charger ? Math.Min(40, 4 * (100 - _s.BatteryLevel)) : -_s.SystemPower;
        _s.BatteryRate += (target - _s.BatteryRate) * Lag(0.3);
        _s.BatteryLevel = Math.Clamp(_s.BatteryLevel + _s.BatteryRate * Dt / 3600 / _p.BatteryWattHours * 100, 5, 100);
    }

    private void StepRest(Workload workload)
    {
        _diskLeft -= Dt;
        if (_diskLeft <= 0)
        {
            if (_diskLevel > 0) (_diskLevel, _diskLeft) = (0, 2 + 8 * _random.NextExponential());
            else (_diskLevel, _diskLeft) = (Between(25, 90), Between(0.8, 3));
        }

        _s.DiskActivity += (_diskLevel - _s.DiskActivity) * Lag(0.05);
        var memory = workload switch { Workload.Idle => 34, Workload.CpuWork => 51, _ => 58 };
        _s.MemoryLoad += (memory - _s.MemoryLoad) * Lag(3);
    }

    private double Between(double low, double high) => low + (high - low) * _random.NextUniform();

    /// <summary>Slow random variation with the given standard deviation and correlation time.</summary>
    private void Wander(ref double value, double deviation, double seconds) =>
        value += -value * Dt / seconds + deviation * Math.Sqrt(2 * Dt / seconds) * _random.NextGaussian();

    /// <summary>Share of the remaining distance a first-order lag covers in one tick.</summary>
    private static double Lag(double seconds) => 1 - Math.Exp(-Dt / seconds);

    /// <summary>One fan: temperature curve, limited duty slew, rotor inertia and a small natural speed variation.</summary>
    private sealed class FanModel(double maxRpm, NoiseRandom random, double stopBelow, (double Celsius, double Duty)[] curve)
    {
        private const double SlewPercentPerSecond = 4;
        private bool _running = stopBelow <= 0;
        private bool _primed;
        private double _wander;

        public double Duty { get; private set; }
        /// <summary>Speed relative to the maximum, 0 to 1.</summary>
        public double Speed { get; private set; }
        public double Rpm => maxRpm * Speed * (1 + _wander);

        public void Step(double celsius, double? fixedDuty)
        {
            if (stopBelow > 0) _running = celsius > (_running ? stopBelow : curve[0].Celsius);
            var target = fixedDuty is { } duty ? Math.Clamp(duty, 0, 100) : _running ? FromCurve(celsius) : 0;
            // The very first step takes the duty over at once, and a script moves the fan directly.
            var slew = _primed && fixedDuty is null ? SlewPercentPerSecond * Dt : 100;
            // A fan cannot turn steadily below its minimum duty: it jumps between off and the start of the curve.
            if (fixedDuty is null && target > 0 && Duty < curve[0].Duty && target >= curve[0].Duty) Duty = curve[0].Duty;
            Duty += Math.Clamp(target - Duty, -slew, slew);
            if (fixedDuty is null && target == 0 && Duty < curve[0].Duty) Duty = 0;

            var speed = Duty / 100;
            Speed = _primed ? Speed + (speed - Speed) * Lag(speed > Speed ? 0.9 : 1.6) : speed;
            if (speed == 0 && Speed < 0.02) Speed = 0;
            _wander += -_wander * Dt / 3 + 0.002 * Math.Sqrt(2 * Dt / 3) * random.NextGaussian();
            _primed = true;
        }

        private double FromCurve(double celsius)
        {
            if (celsius <= curve[0].Celsius) return curve[0].Duty;
            for (var i = 1; i < curve.Length; i++)
            {
                var (t1, d1) = curve[i];
                var (t0, d0) = curve[i - 1];
                if (celsius < t1) return d0 + (d1 - d0) * (celsius - t0) / (t1 - t0);
            }

            return curve[^1].Duty;
        }
    }
}
