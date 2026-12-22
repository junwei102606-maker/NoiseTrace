using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Core.Analysis.NoiseSource;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>One coil or converter that can be named, because its load changes often and apart from the load of the other parts.</summary>
internal static class ElectronicsCases
{
    public static IEnumerable<Draft> All()
    {
        var list = new CaseList(101);

        // ---- graphics card -------------------------------------------------------------------------------------------------
        list.Add(SingleSource, Source, C.HighTone, "Matches of a shooter with pauses and a long processor job; the card buzzes with the pictures per second.", s =>
        {
            s.Work.Idle(18).Game(38, 165).Browse(20).Encode(26).Game(34, 150).Idle(16).Game(30, 172);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.GpuWhine(37, Parts.Coil(s, 2400, 8500)).QuietFans(20.5);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.Varying);

        list.Add(SingleSource, Source, C.HighTone, "The menu of a game runs unlimited at some thousand pictures per second and squeals, the game itself is quiet.", s =>
        {
            s.Pc = Pcs.AmdTower with { Gpu = "NVIDIA GeForce RTX 3070", GpuMaxW = 220 };
            s.Work.Idle(14).Menu(17, 2100).Capped(30, 60, 0.6).Menu(13, 2300).Compile(24).Menu(20, 2000).Capped(24, 60, 0.6).Browse(12).Menu(12, 2250);
            s.Sensors = SensorPlan.Plain(s.Pc).With(s.Pc, Ch.Fps);
            s.Mic = Microphone.Laptop;
            s.GpuWhine(30, Parts.Coil(s, 3800, 11000) with { Exponent = 1.1 }).QuietFans(20.5);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.Varying);

        list.Add(SingleSource, Source, C.HighTone, "Training runs on the card in short batches; a thin whistle comes with each batch, compiling does not cause it.", s =>
        {
            s.Pc = Pcs.Workstation;
            s.Work.Idle(12).Repeat(3, w => w.Compute(22).Idle(11)).Compile(30).Repeat(3, w => w.Compute(18).Idle(13));
            s.Sensors = SensorPlan.Desktop(s.Pc).WithoutFans();
            s.GpuWhine(21, Parts.Whistle(s, 9400, 0.09)).QuietFans(21.5);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow);

        list.Add(SingleSource, Source, C.HighTone, "Guided graphics card test: loud buzzing without a frame limit, hardly any with one.", s =>
        {
            s.Work.Guided("gpu", 2, ("idle", 30, w => w.Idle(20)), ("uncapped", 45, w => w.Game(30, 240, cpu: 0.3)), ("capped", 45, w => w.Capped(30, 60, 0.38)));
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.GpuWhine(38, Parts.Coil(s, 2100, 7200) with { Exponent = 1.7 }).QuietFans(20.5);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.LowTone);

        list.Add(SingleSource, Source, C.HighTone, "Guided electrical test with a load that uses only the graphics card; it whistles in both rounds.", s =>
        {
            s.Pc = Pcs.Small;
            s.Work.Guided("electrical", 2, ("idle", 30, w => w.Browse(9).Encode(7).Idle(8)), ("load", 45, w => w.Compute(14).Do(new() { Seconds = 6, Cpu = 0.05, Gpu = 0.35 }).Compute(12)));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Distance = 0.5;
            s.GpuWhine(26, Parts.Whistle(s, 7100, 0.07) with { PulsesDb = double.NaN, SecondTone = 1.31 }).QuietFans(21.5);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow);

        list.Add(SingleSource, Source, C.HighTone, "Guided game test; loading screens interrupt the buzzing several times although the processor works harder then.", s =>
        {
            s.Pc = Pcs.BigTower;
            s.Work.Guided("game", 1, ("idle", 30, w => w.Idle(20)),
                ("game", 180, w => w.Loading(12).Game(35, 128).Loading(14).Game(30, 140).Loading(11).Game(34, 119).Encode(12).Game(20, 132)), ("idle", 30, w => w.Idle(20)));
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.Distance = 0.9;
            s.GpuWhine(34, Parts.Coil(s, 1700, 6100)).QuietFans(20);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.Varying | C.LowTone);

        list.Add(CaseGroup.Environment, Source, C.HighTone | C.Varying, "The card whines in every match while the players talk; recorded with a headset during a call.", s =>
        {
            s.Pc = Pcs.Small;
            s.Work.Idle(16).Game(32, 190).Encode(25).Game(28, 175).Browse(22).Game(36, 205).Idle(15);
            s.Sensors = SensorPlan.Plain(s.Pc).With(s.Pc, Ch.Fps);
            s.Mic = Microphone.Headset with { SampleRate = 48000, OpusKbps = 32 };
            s.GpuWhine(35, Parts.Coil(s, 2600, 6400)).QuietFans(22.5);
            s.Outside("voices", 46, new Place(0.5), c => RoomSounds.Voices(c, 0.3, RoomSounds.Always)).Tag("noise:voices");
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow);

        list.Add(SingleSource, Source, C.HighTone, "The pitch of the buzzing follows the pictures per second, which change a lot from scene to scene.", s =>
        {
            s.Work.Idle(10).Game(18, 88).Game(15, 210, 0.9).Game(18, 122).Encode(20).Game(14, 260, 0.85).Idle(12).Game(16, 74).Game(15, 184).Browse(11);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps).Every(0.5);
            s.GpuWhine(35, Parts.Coil(s, 1300, 5200) with { Jitter = 0.01 }).QuietFans(20.5);
        }, [GpuElectronics], [GpuElectronics], also: C.LowTone | C.Airflow | C.Varying);

        list.Add(SingleSource, Source, C.HighTone, "A phone on the other side of an empty room picks up the whistle of the card in rendering jobs.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Room = Room.Empty;
            s.Mic = Microphone.Phone;
            s.Distance = 1.7;
            s.Quiet = 29;
            s.Work.Idle(18).Compute(28).Office(15).Compute(24).Encode(28).Compute(31).Idle(17).Compute(20);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.GpuWhine(22, Parts.Whistle(s, 5300, 0.04)).QuietFans(20.5);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow);

        list.Add(SingleSource, Source, C.HighTone, "Slow and late readings, but the buzzing card is switched between load and rest often enough.", s =>
        {
            s.Pc = Pcs.OldTower;
            s.Work.Idle(25).Game(42, 98).Idle(28).Compile(38).Idle(20).Game(46, 105).Browse(30).Game(40, 92);
            s.Sensors = SensorPlan.Plain(s.Pc).Every(4).Late(1.6);
            s.GpuWhine(38, Parts.Coil(s, 2900, 7800)).QuietFans(22.5);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.Varying | C.LowTone);

        list.Add(PoorQuality, Source, C.HighTone, "Whine of the card under load; the monitoring program has gaps and one temperature stands still.", s =>
        {
            s.Pc = Pcs.BigTower;
            s.Work.Browse(20).Game(26, 143).Idle(20).Encode(25).Game(30, 137).Idle(16).Game(27, 150).Encode(16).Game(24, 141).Idle(14);
            s.Sensors = SensorPlan.Desktop(s.Pc).Gap(52, 71).Gap(128, 137).Freeze(Ch.GpuTemp, 60, 400).Freeze(Ch.CpuFan, 90, 400);
            s.Mic = Microphone.Webcam;
            s.GpuWhine(31, Parts.Coil(s, 3100, 9800)).QuietFans(22.5);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.Varying);

        list.Add(SingleSource, Source, C.HighTone, "The noise follows the pictures per second, not the power: loud at 700 in an old game, quiet at full power with 50.", s =>
        {
            s.Work.Idle(14).Menu(24, 720).Game(28, 52).Menu(20, 680).Encode(22).Game(24, 48).Menu(22, 740).Idle(12).Game(20, 55);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.GpuWhine(36, Parts.Coil(s, 4300, 10500) with { Exponent = 0.9 }).QuietFans(20.5);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.Varying | C.LowTone);

        list.Add(PoorQuality, Source, C.HighTone, "A wireless headset with noise suppression lets only the first seconds of each whining phase through completely.", s =>
        {
            s.Pc = Pcs.Small;
            s.Mic = Microphone.Wireless with { SuppressDb = 9, NoiseDba = 28 };
            s.Distance = 0.5;
            s.Work.Idle(12).Repeat(3, w => w.Game(16, 155).Idle(11)).Encode(24).Repeat(3, w => w.Game(15, 148).Browse(12));
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.Fps);
            s.GpuWhine(36, Parts.Coil(s, 2300, 5600)).QuietFans(21);
        }, [GpuElectronics], [GpuElectronics], also: C.Airflow | C.Varying | C.LowTone);

        // ---- voltage regulator of the processor ----------------------------------------------------------------------------
        list.Add(SingleSource, Source, C.HighTone, "Whistling with every compiler run; a game that loads the card much more leaves it faint.", s =>
        {
            s.Pc = Pcs.BigTower with { Gpu = "NVIDIA GeForce RTX 4070 Ti", GpuMaxW = 270 };
            s.Work.Idle(14).Compile(24).Idle(13).Compile(20).Compute(30).Compile(26).Browse(15).Compute(18).Compile(22);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuWhine(20, Parts.Whistle(s, 6700, 0.06)).QuietFans(21.5);
        }, [CpuPowerDelivery], [CpuPowerDelivery], also: C.Airflow | C.LowTone);

        list.Add(SingleSource, Source, C.HighTone, "A fine chirping while the processor sleeps; any work on it, not on the card, makes it stop.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Work.Idle(26).Encode(18).Idle(22).Compute(24).Idle(12).Compile(20).Idle(24).Encode(14).Idle(20);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.Mic = Microphone.Desk;
            s.CpuWhine(24, Parts.Whistle(s, 11200, 0.03) with { PulsesDb = -6, Modes = [(7600, 16, 0), (11800, 20, -2)] }, whenIdle: true, ticks: 64).QuietFans(20.5);
        }, [CpuPowerDelivery], [CpuPowerDelivery], also: C.Airflow | C.RegularClicks);

        list.Add(SingleSource, Source, C.HighTone, "Export jobs of a few seconds follow each other quickly and each one sings; rendering on the card does not.", s =>
        {
            s.Pc = Pcs.Workstation;
            s.Mic = Microphone.Phone with { OpusKbps = 24 };
            s.Distance = 0.6;
            s.Work.Idle(10).Repeat(5, w => w.Encode(8).Idle(6)).Compute(25).Repeat(5, w => w.Encode(9).Idle(7)).Compute(18);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(0.5);
            s.CpuWhine(28, Parts.Whistle(s, 4600, 0.05)).QuietFans(22.5);
        }, [CpuPowerDelivery], [CpuPowerDelivery], also: C.Airflow);

        list.Add(SingleSource, Source, C.HighTone, "Gaming laptop on the mains: thin tone with processor load, silent when only the graphics chip works.", s =>
        {
            s.Pc = Pcs.LaptopGaming with { BatteryStart = 100, CpuFan = new(2200, 3400, 70, 100), GpuFan = new(2100, 3300, 66, 95) };
            s.Mic = Microphone.Laptop;
            s.Distance = 0.3;
            s.Work.Idle(16).Encode(22).Browse(14).Compute(24).Encode(18).Idle(15).Compute(20).Compile(26).Idle(12);
            s.Sensors = SensorPlan.Laptop(s.Pc, graphics: true).With(s.Pc, Ch.CpuFan, Ch.GpuFan);
            s.CpuWhine(24, Parts.Whistle(s, 8300, 0.04)).CpuFan(22, Parts.Blower(s, -16)).GpuFan(21, Parts.Blower(s, -16));
        }, [CpuPowerDelivery], [CpuPowerDelivery], also: C.Airflow);

        list.Add(SingleSource, Source, C.HighTone, "Buzz of the processor supply under load with automatic microphone gain that rises in the pauses.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Mic = Microphone.Webcam with { AutoGainDb = -30, MaxGainDb = 18 };
            s.Work.Office(16).Compile(26).Office(18).Compute(28).Compile(24).Idle(14).Compute(16).Compile(30).Office(15);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuWhine(38, Parts.Coil(s, 2500, 6800) with { Jitter = 0.05 }, ticks: 1000).QuietFans(22.5);
        }, [CpuPowerDelivery], [CpuPowerDelivery], also: C.Airflow | C.Varying | C.LowTone);

        list.Add(SingleSource, Source, C.HighTone, "Guided electrical test with a processor load; the card ran a job before each idle phase without any tone.", s =>
        {
            s.Pc = Pcs.OldTower;
            s.Mic = Microphone.Phone;
            s.Distance = 0.45;
            s.Work.Guided("electrical", 2, ("idle", 30, w => w.Compute(12).Idle(10)), ("load", 45, w => w.Encode(17).Idle(6).Encode(12)));
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.CpuWhine(27, Parts.Whistle(s, 5900, 0.08)).QuietFans(21.5);
        }, [CpuPowerDelivery], [CpuPowerDelivery], also: C.Airflow);

        // ---- power supply ----------------------------------------------------------------------------------------------------
        list.Add(SingleSource, Source, C.HighTone, "The power supply reports its load; it sings with total power, whether the processor or the card takes it.", s =>
        {
            s.Pc = Pcs.BigTower with { GpuMaxW = 290 };
            s.Work.Idle(18).Compute(25).Idle(15).Encode(26).Compute(20).Do(new() { Seconds = 26, Cpu = 1, Gpu = 1 }).Idle(20).Encode(22).Do(new() { Seconds = 20, Cpu = 0.95, Gpu = 0.97 }).Idle(12);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.SystemPower);
            s.PsuWhine(25, Parts.Whistle(s, 4900, 0.12) with { Exponent = 1.1 }, 140, 660).QuietFans(21.5);
        }, [PowerSupplyElectronics], [PowerSupplyElectronics], also: C.Airflow | C.LowTone);

        list.Add(SingleSource, Source, C.HighTone, "Chirping of a supply in its power-saving mode: only at the lowest total power, gone with any load on either part.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Mic = Microphone.Phone;
            s.Work.Idle(22).Compute(20).Idle(20).Encode(18).Idle(24).Compile(17).Idle(18).Compute(19).Idle(20);
            s.Sensors = SensorPlan.Desktop(s.Pc).With(s.Pc, Ch.SystemPower);
            s.PsuWhine(32, Parts.Coil(s, 3600, 8800) with { ToneDb = 0, ToneHz = 7400, ToneJitter = 0.012 }, 92, 150, falling: true).QuietFans(20.5);
        }, [PowerSupplyElectronics], [PowerSupplyElectronics], also: C.Airflow | C.Varying);

        // ---- laptop charger --------------------------------------------------------------------------------------------------
        list.Add(SingleSource, Source, C.HighTone, "Guided charger test: the tone is there exactly while the charger is connected.", s =>
        {
            s.Pc = Pcs.LaptopOffice;
            s.Mic = Microphone.Laptop;
            s.Distance = 0.35;
            s.Work.Guided("charger", 3, ("ac-off", 25, w => w.Plug(false).Idle(15)), ("ac-on", 25, w => w.Plug(true).Idle(15)));
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.Charger(21, Parts.Whistle(s, 7800, 0.03), 0.6).CpuFan(22, Parts.Blower(s, -16));
        }, [ChargerOrAdapter], [ChargerOrAdapter], also: C.Airflow);

        list.Add(SingleSource, Source, C.HighTone, "The charger is pulled and plugged in again several times during office work; its chirping comes and goes with it.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 71 };
            s.Mic = Microphone.Phone;
            s.Distance = 0.5;
            s.Work.Office(22).Plug(false).Office(18).Plug(true).Browse(25).Encode(16).Plug(false).Office(20).Encode(14).Plug(true).Office(24).Plug(false).Browse(16).Plug(true).Office(20);
            s.Sensors = SensorPlan.Laptop(s.Pc, processor: false);
            s.Charger(35, Parts.Coil(s, 4200, 9000) with { ToneDb = 2, ToneHz = 11300 }, 0.4).CpuFan(26, Parts.Blower(s, -14));
        }, [ChargerOrAdapter], [ChargerOrAdapter], also: C.Airflow | C.Varying | C.Hum);

        list.Add(SingleSource, Source, C.HighTone, "Charging a nearly empty gaming laptop makes the adapter whine, most with load and charging together.", s =>
        {
            s.Pc = Pcs.LaptopGaming with { BatteryStart = 12, CpuFan = new(2200, 3300, 72, 100), GpuFan = new(2100, 3200, 70, 96) };
            s.Mic = Microphone.Webcam;
            s.Distance = 0.6;
            s.Work.Idle(20).Plug(false).Idle(17).Encode(15).Plug(true).Encode(18).Idle(20).Plug(false).Browse(22).Plug(true).Idle(18).Compute(16).Plug(false).Compute(14).Idle(12).Plug(true).Idle(20);
            s.Sensors = SensorPlan.Laptop(s.Pc, graphics: true);
            s.Charger(29, Parts.Whistle(s, 9900, 0.06) with { Exponent = 0.8 }, 0.5, 10, 130).CpuFan(23, Parts.Blower(s, -17)).GpuFan(21, Parts.Blower(s, -17));
        }, [ChargerOrAdapter], [ChargerOrAdapter], also: C.Airflow);

        list.Add(SingleSource, Source, C.Hum, "Old adapter with a humming transformer on the desk, unplugged four times.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 40 };
            s.Mic = Microphone.Desk;
            s.Distance = 0.5;
            s.Work.Browse(24).Plug(false).Office(18).Plug(true).Office(22).Plug(false).Browse(17).Plug(true).Browse(20).Plug(false).Office(20).Plug(true).Office(22).Plug(false).Office(15);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.CpuFan(23, Parts.Blower(s, -16));
            s.Charger(33, new CoilSound { PulsesDb = 0, Modes = [(300, 1.2, 4), (900, 3, 0), (2100, 5, -8)], Jitter = 0.0005, Exponent = 0.3 }, 0.35);
        }, [ChargerOrAdapter], [ChargerOrAdapter, MainsHum], also: C.HighTone | C.LowTone | C.Airflow);

        list.Add(SingleSource, Source, C.HighTone, "Compressed phone recording of a guided charger test with street noise.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 63 };
            s.Mic = Microphone.Phone with { OpusKbps = 16 };
            s.Distance = 0.4;
            s.Work.Guided("charger", 3, ("ac-off", 25, w => w.Plug(false).Video(15)), ("ac-on", 25, w => w.Plug(true).Video(15)));
            s.Sensors = SensorPlan.Laptop(s.Pc, processor: false).Every(2);
            s.Charger(31, Parts.Whistle(s, 5200, 0.03), 0.3).CpuFan(24, Parts.Blower(s, -16));
            s.Outside("traffic", 36, new Place(3) { WallHz = 1200 }, c => RoomSounds.Traffic(c, 3)).Tag("noise:outdoors");
        }, [ChargerOrAdapter], [ChargerOrAdapter], also: C.Airflow | C.Varying);

        return list.Drafts;
    }
}
