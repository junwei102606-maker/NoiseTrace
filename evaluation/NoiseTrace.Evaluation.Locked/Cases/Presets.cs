using NoiseTrace.Evaluation.Locked.Synthesis;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>PCs as they are really built, so that the cases differ in power, temperatures and speeds.</summary>
internal static class Pcs
{
    public static Machine Tower { get; } = new();

    public static Machine BigTower { get; } = new()
    {
        Cpu = "Intel Core i9-14900K", Gpu = "NVIDIA GeForce RTX 4090", Board = "Z790 ATX", CpuIdleW = 28, CpuMaxW = 245, CpuIdleC = 36, CpuMaxC = 91,
        GpuIdleW = 24, GpuMaxW = 430, GpuIdleC = 35, GpuMaxC = 66, GpuMaxMhz = 2745, CpuMaxMhz = 5700, RestW = 62,
        CpuFan = new(560, 1550, 50, 92), GpuFan = new(900, 1950, 48, 70) { Stops = true, Kick = 0.62 }, CaseFan = new(500, 1050, 45, 85),
        PsuFan = new(480, 1350, 380, 900) { Stops = true },
    };

    public static Machine AmdTower { get; } = new()
    {
        Cpu = "AMD Ryzen 7 7800X3D", Gpu = "AMD Radeon RX 7800 XT", Board = "B650", CpuIdleW = 26, CpuMaxW = 92, CpuIdleC = 42, CpuMaxC = 82,
        GpuIdleW = 18, GpuMaxW = 258, GpuIdleC = 41, GpuMaxC = 68, GpuMaxMhz = 2430, CpuMaxMhz = 5050,
        CpuFan = new(780, 1850, 50, 86), GpuFan = new(750, 1750, 50, 74) { Stops = true, Kick = 0.7 }, CaseFan = new(700, 1300, 48, 84),
    };

    /// <summary>Some years old, with a small cooler and a hard disk.</summary>
    public static Machine OldTower { get; } = new()
    {
        Cpu = "Intel Core i7-4790K", Gpu = "NVIDIA GeForce GTX 970", Board = "Z97", Drive = "HDD 2TB", CpuIdleW = 14, CpuMaxW = 98, CpuIdleC = 38, CpuMaxC = 84,
        GpuIdleW = 17, GpuMaxW = 152, GpuIdleC = 38, GpuMaxC = 74, GpuMaxMhz = 1316, CpuMaxMhz = 4400, HeatSink = 20,
        CpuFan = new(980, 2350, 48, 88), GpuFan = new(1150, 2550, 48, 80), CaseFan = FanCurve.Fixed(950), RestW = 46,
    };

    /// <summary>System on a solid state disk, data on a hard disk.</summary>
    public static Machine TwoDisks { get; } = Tower with { Drive = "SSD 500GB", Drive2 = "HDD 4TB", Cpu = "AMD Ryzen 5 5600", CpuMaxW = 80 };

    public static Machine Small { get; } = new()
    {
        Cpu = "AMD Ryzen 5 7600", Gpu = "NVIDIA GeForce RTX 4070", Board = "B650I", CpuIdleW = 22, CpuMaxW = 88, CpuIdleC = 44, CpuMaxC = 86,
        GpuIdleW = 13, GpuMaxW = 200, GpuIdleC = 42, GpuMaxC = 72, GpuMaxMhz = 2610, CpuMaxMhz = 5100, HeatSink = 18,
        CpuFan = new(1050, 2700, 52, 88), GpuFan = new(1100, 2250, 52, 78) { Stops = true, Kick = 0.55 }, CaseFan = new(850, 1500, 50, 86),
    };

    public static Machine Office { get; } = new()
    {
        Cpu = "Intel Core i3-10100", Gpu = "Intel UHD Graphics 630", Board = "H410", CpuIdleW = 9, CpuMaxW = 62, CpuIdleC = 34, CpuMaxC = 66,
        GpuIdleW = 0.4, GpuMaxW = 11, GpuIdleC = 34, GpuMaxC = 48, GpuMaxMhz = 1100, CpuMaxMhz = 4300, RestW = 22,
        CpuFan = new(980, 2100, 42, 78), GpuFan = FanCurve.Fixed(0), CaseFan = FanCurve.Fixed(820), PsuFan = new(700, 1100, 60, 220),
    };

    public static Machine Mini { get; } = new()
    {
        Cpu = "AMD Ryzen 7 5700U", Gpu = "AMD Radeon Graphics", Board = "Mini PC", CpuIdleW = 4, CpuMaxW = 34, CpuIdleC = 41, CpuMaxC = 83,
        GpuIdleW = 0.8, GpuMaxW = 14, GpuIdleC = 41, GpuMaxC = 62, GpuMaxMhz = 1900, CpuMaxMhz = 4300, RestW = 7, HeatSink = 15,
        CpuFan = new(1500, 3900, 48, 86), GpuFan = FanCurve.Fixed(0), CaseFan = FanCurve.Fixed(0), PsuFan = FanCurve.Fixed(0),
    };

    public static Machine Workstation { get; } = new()
    {
        Cpu = "AMD Ryzen Threadripper 7960X", Gpu = "NVIDIA RTX A4000", Board = "TRX50", CpuIdleW = 48, CpuMaxW = 340, CpuIdleC = 38, CpuMaxC = 85,
        GpuIdleW = 14, GpuMaxW = 138, GpuIdleC = 40, GpuMaxC = 78, GpuMaxMhz = 1560, CpuMaxMhz = 4800, RestW = 85,
        CpuFan = new(700, 1900, 46, 86), GpuFan = new(1200, 2900, 48, 82), CaseFan = new(600, 1300, 44, 84), HeatSink = 34,
    };

    public static Machine WaterCooled { get; } = BigTower with
    {
        CpuFan = new(600, 1500, 50, 90), Pump = new(1700, 2850, 45, 85) { UpRate = 12, DownRate = 6 }, CpuMaxC = 84,
    };

    public static Machine LaptopOffice { get; } = new()
    {
        Laptop = true, Cpu = "Intel Core i5-1240P", Gpu = "Intel Iris Xe Graphics", Board = "Notebook", CpuIdleW = 3.5, CpuMaxW = 38, CpuIdleC = 42, CpuMaxC = 88,
        GpuIdleW = 0.3, GpuMaxW = 13, GpuIdleC = 41, GpuMaxC = 64, GpuMaxMhz = 1300, CpuMaxMhz = 4400, RestW = 5, HeatSink = 16, ChargeW = 38,
        CpuFan = new(2100, 5100, 54, 90) { Stops = true, Kick = 0.4, UpRate = 9, DownRate = 4 }, GpuFan = FanCurve.Fixed(0), CaseFan = FanCurve.Fixed(0),
        PsuFan = FanCurve.Fixed(0),
    };

    public static Machine LaptopGaming { get; } = new()
    {
        Laptop = true, Cpu = "AMD Ryzen 9 7940HS", Gpu = "NVIDIA GeForce RTX 4060 Laptop GPU", Board = "Notebook", CpuIdleW = 7, CpuMaxW = 72, CpuIdleC = 47,
        CpuMaxC = 92, GpuIdleW = 4, GpuMaxW = 108, GpuIdleC = 44, GpuMaxC = 80, GpuMaxMhz = 2370, CpuMaxMhz = 5200, RestW = 12, HeatSink = 17, ChargeW = 58,
        CpuFan = new(2200, 5600, 52, 90) { UpRate = 9, DownRate = 4 }, GpuFan = new(2100, 5300, 50, 80) { UpRate = 8, DownRate = 4 }, CaseFan = FanCurve.Fixed(0),
        PsuFan = FanCurve.Fixed(0),
    };
}

/// <summary>Sounds of healthy parts, varied a little from case to case.</summary>
internal static class Parts
{
    /// <summary>Good fan: mostly air, blade tone hardly there.</summary>
    public static RotorSound Soft(Scene s) => new()
    {
        Blades = s.R.Pick(7, 9, 9, 11), ToneDb = s.R.In(-22, -16), UnbalanceDb = s.R.In(-22, -15), Rolloff = s.R.In(6, 10), Power = s.R.In(5, 5.8),
    };

    /// <summary>Fan with a blade tone that can be heard.</summary>
    public static RotorSound Tonal(Scene s, int blades, double toneDb = -3) => new()
    {
        Blades = blades, ToneDb = toneDb, UnbalanceDb = s.R.In(-16, -9), Rolloff = s.R.In(4, 8), Power = s.R.In(5, 6),
        MotorOrder = s.R.Chance(0.5) ? 12 : 0, MotorDb = s.R.In(-20, -13),
    };

    /// <summary>Radial fan of a laptop: many blades, so the tone lies high.</summary>
    public static RotorSound Blower(Scene s, double toneDb = -9) => new()
    {
        Blades = s.R.Pick(31, 37, 41, 53), ToneDb = toneDb, UnbalanceDb = -22, Rolloff = 14, Power = s.R.In(4.6, 5.4), MotorOrder = 8, MotorDb = s.R.In(-21, -15),
    };

    /// <summary>Everything in a desktop turns quietly.</summary>
    /// <param name="toneDb">Strength of the blade tones against the air noise. NaN = different from fan to fan and hardly there.</param>
    public static Scene QuietFans(this Scene s, double dba, double toneDb = double.NaN)
    {
        RotorSound Fan() { var f = Soft(s); return double.IsNaN(toneDb) ? f : f with { ToneDb = s.R.In(toneDb - 3, toneDb) }; }
        s.CpuFan(dba + s.R.In(-1.5, 1), Fan());
        if (s.Pc.CaseFan.MaxRpm > 0) s.CaseFan(dba + s.R.In(-3, 0), Fan());
        if (s.Pc.GpuFan.MaxRpm > 0) s.GpuFan(dba + s.R.In(-1.5, 1), Fan() with { Rotors = s.R.Int(1, 3), Blades = s.R.Pick(9, 11, 13) });
        return s;
    }

    public static CoilSound Coil(Scene s, double lowHz, double highHz) => new()
    {
        Modes =
        [
            (s.R.In(lowHz, lowHz * 1.3), s.R.In(8, 20), 0), (s.R.In(Math.Sqrt(lowHz * highHz) * 0.9, Math.Sqrt(lowHz * highHz) * 1.15), s.R.In(10, 25), s.R.In(-6, 0)),
            (s.R.In(highHz * 0.8, highHz), s.R.In(12, 28), s.R.In(-10, -3)),
        ],
        Jitter = s.R.In(0.006, 0.03), Exponent = s.R.In(1, 1.6),
    };

    public static CoilSound Whistle(Scene s, double hz, double shift = 0.05) => new()
    {
        PulsesDb = double.NaN, ToneDb = 0, ToneHz = hz, ToneShift = shift, ToneJitter = s.R.In(0.002, 0.007), SecondTone = s.R.Chance(0.4) ? s.R.In(1.2, 1.8) : 0,
        Exponent = s.R.In(1, 1.6),
    };
}
