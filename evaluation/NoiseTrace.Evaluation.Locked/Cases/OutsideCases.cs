using NoiseTrace.Evaluation.Locked.Synthesis;
using static NoiseTrace.Core.Analysis.NoiseSource;
using static NoiseTrace.Evaluation.CaseGroup;
using static NoiseTrace.Evaluation.ExpectedAnswer;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>Sounds from outside the PC, some of which happen to change when the load does.</summary>
internal static class OutsideCases
{
    private static readonly Place Beside = new(1.2), Across = new(2.4);

    public static IEnumerable<Draft> All()
    {
        var list = new CaseList(601);

        list.Add(CaseGroup.Environment, External, C.Hum | C.LowTone, "A refrigerator switches on and off next door while the PC idles or works at other times.", s =>
        {
            s.Work.Office(45).Encode(22).Idle(40).Compute(24).Browse(45).Encode(20).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(20.5).Outside("fridge", 34, new Place(2.4) { WallHz = 1500 }, c => RoomSounds.Compressor(c, 0.972, (24, 88), (133, 197))).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, MainsHum], also: C.Airflow | C.Varying | C.IrregularClicks);

        list.Add(CaseGroup.Environment, External, C.Varying, "Bass from the neighbours' party; the PC is only used for writing.", s =>
        {
            s.Pc = Pcs.Office;
            s.Mic = Microphone.Phone;
            s.Work.Office(130).Encode(18).Office(40);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(21.5).Outside("neighbour", 36, new Place(3) { WallHz = 420 }, c => RoomSounds.Neighbour(c, 126, RoomSounds.During(1, (0, 72), (81, 140), (149, 999)))).Tag("noise:outdoors");
        }, [], [EnvironmentOrExternal], also: C.LowTone | C.Hum | C.RegularClicks | C.Airflow | C.IrregularClicks);

        list.Add(CaseGroup.Environment, External, C.Varying, "A busy street under the open window.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Room = Room.Living;
            s.Quiet = 31;
            s.Work.Browse(50).Game(40, 60, 0.5).Idle(40).Compile(20).Office(30);
            s.Sensors = SensorPlan.Plain(s.Pc).Every(2);
            s.QuietFans(20.5).Outside("traffic", 45, Across, c => RoomSounds.Traffic(c, 7)).Tag("noise:outdoors");
        }, [], [EnvironmentOrExternal, Airflow], also: C.Airflow | C.LowTone);

        list.Add(CaseGroup.Environment, External, C.Varying, "Two people talk in the room while the PC does this and that.", s =>
        {
            s.Pc = Pcs.Small;
            s.Mic = Microphone.Webcam;
            s.Work.Browse(35).Encode(25).Idle(35).Compute(25).Video(40);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(21.5).Outside("voices", 52, Beside, c => RoomSounds.Voices(c, 0.5, RoomSounds.Always)).Tag("noise:voices");
        }, [], [EnvironmentOrExternal], also: C.LowTone | C.HighTone | C.Airflow);

        list.Add(CaseGroup.Environment, External, C.IrregularClicks, "Fast typing on a mechanical keyboard with pauses for thought.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 100 };
            s.Mic = Microphone.Laptop;
            s.Distance = 0.3;
            s.Work.Office(150);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            s.CpuFan(24, Parts.Blower(s, -17)).Outside("keyboard", 55, new Place(0.4), c => RoomSounds.Keyboard(c, 0.45, RoomSounds.Always), clicks: true).Tag("noise:desk");
        }, [], [EnvironmentOrExternal, MechanicalContactOrResonance], also: C.Airflow | C.Varying | C.RegularClicks);

        list.Add(CaseGroup.Environment, External, C.Airflow, "A shower of rain passes over the roof window; the readings go their own way.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Room = Room.Bedroom;
            s.Mic = Microphone.Phone;
            s.Work.Idle(40).Encode(25).Idle(35).Compute(25).Browse(40).Encode(20).Idle(20);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(19.5).Outside("rain", 42, Across, c => RoomSounds.Rain(c, RoomSounds.During(18, (30, 88), (108, 178)))).Tag("noise:outdoors");
        }, [], [EnvironmentOrExternal, Airflow], also: C.Varying | C.IrregularClicks);

        list.Add(CaseGroup.Environment, External, C.HighTone | C.Hum, "A dimmed lamp buzzes whenever it is on; it is switched several times while the PC rests in one state.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Work.Idle(75).Encode(26).Idle(75);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(19.5).Outside("lamp", 31, Beside, c => RoomSounds.Lamp(c, 5400, RoomSounds.During((12, 31), (47, 70), (112, 133), (149, 170)))).Tag("noise:electronics");
        }, [], [EnvironmentOrExternal, MainsHum], also: C.Airflow | C.LowTone);

        list.Add(CaseGroup.Environment, External, C.Airflow, "The ventilation of an office block switches between two stages by the clock.", s =>
        {
            s.Pc = Pcs.Office;
            s.Room = Room.Office;
            s.Mic = Microphone.Webcam;
            s.Work.Office(50).Encode(22).Office(48).Idle(40).Compile(20).Office(40);
            s.Sensors = SensorPlan.Desktop(s.Pc).Every(3);
            s.QuietFans(20.5).Outside("ventilation", 41, new Place(2.6), c =>
            {
                var high = RoomSounds.During(3, (37, 95), (139, 181));
                return RoomSounds.Ventilation(c, 0, i => 0.3 + 0.7 * high(i));
            }).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, Airflow, UnspecifiedFan], also: C.LowTone | C.Varying);

        list.Add(CaseGroup.Environment, External, C.HighTone, "A phone charger on the desk chirps and falls silent at random; the PC changes at other moments.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Mic = Microphone.Desk;
            s.Work.Idle(28).Compute(22).Browse(30).Encode(24).Idle(26).Compute(22).Office(28);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            var on = RoomSounds.During((0, 19), (36, 63), (71, 84), (103, 140), (147, 163));
            s.QuietFans(19.5).Outside("charger", 25, new Place(0.5), c => RoomSounds.Converter(c, 9700, 22, on)).Tag("noise:electronics");
        }, [], [EnvironmentOrExternal], also: C.Airflow | C.Varying);

        list.Add(CaseGroup.Environment, External, C.Airflow | C.LowTone, "Someone vacuums in the hall; once this overlaps with a rendering job.", s =>
        {
            s.Pc = Pcs.Workstation;
            s.Mic = Microphone.Headset;
            s.Work.Browse(40).Compute(35).Idle(30).Encode(25).Idle(30).Office(25);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(22.5).Outside("vacuum", 48, new Place(2.6) { WallHz = 2600 }, c => RoomSounds.Motor(c, 316, RoomSounds.During(0.7, (22, 58), (83, 101), (131, 152)))).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, Airflow, UnspecifiedFan], also: C.Varying | C.HighTone);

        list.Add(CaseGroup.Environment, External, C.LowTone | C.Varying, "The washing machine below runs a spin cycle: a deep tone that climbs, holds and falls while the PC is idle.", s =>
        {
            s.Pc = Pcs.OldTower;
            s.Mic = Microphone.Phone;
            s.Work.Idle(180);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(20.5).Outside("washer", 40, new Place(3) { WallHz = 700 }, c =>
            {
                double Speed(int i) { var t = i / 50.0; return t < 25 ? 0.05 : t < 60 ? 0.05 + 0.95 * (t - 25) / 35 : t < 118 ? 1 : Math.Max(0.05, 1 - (t - 118) / 22); }
                var x = RoomSounds.Ventilation(c, 0, i => 0.35 * Speed(i));
                Tones.Series(x, c.R, i => 23.3 * Speed(i), i => Math.Pow(Speed(i), 1.5), [0.6, 0.5, 0.35, 0.5, 0.3, 0.35, 0.2, 0.25, 0.2, 0.15, 0.12, 0.1]);
                return x;
            }).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, Airflow, UnspecifiedFan], also: C.Airflow | C.Hum);

        list.Add(CaseGroup.Environment, External, C.RegularClicks, "A desk clock ticks once per second next to the microphone.", s =>
        {
            s.Pc = Pcs.AmdTower;
            s.Mic = Microphone.Desk;
            s.Room = Room.Bedroom;
            s.Work.Idle(35).Encode(25).Browse(30).Compute(25).Idle(30);
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(19.5).Outside("clock", 38, new Place(0.5), c => RoomSounds.Clock(c, 1), clicks: true).Tag("noise:desk");
        }, [], [EnvironmentOrExternal, MechanicalContactOrResonance], also: C.Airflow);

        list.Add(CaseGroup.Environment, External, C.Varying, "The players only talk during the matches, so the voices come and go with the load of the card.", s =>
        {
            s.Pc = Pcs.Small;
            s.Mic = Microphone.Headset with { SampleRate = 48000, OpusKbps = 24, SuppressDb = 14, FullScaleSpl = 70 };
            s.Work.Idle(20).Game(32, 60, 0.6).Idle(22).Game(34, 60, 0.6).Browse(20).Game(30, 60, 0.6).Idle(18);
            s.Sensors = SensorPlan.Plain(s.Pc).With(s.Pc, Ch.Fps);
            s.QuietFans(21.5).Outside("voices", 62, new Place(0.35), c => RoomSounds.Voices(c, 0.65, i => c.Pc[Ch.Fps].Tick(i) > 5 ? 1 : 0)).Tag("noise:voices", "processing:clipping");
        }, [], [EnvironmentOrExternal], also: C.LowTone | C.HighTone | C.Airflow);

        list.Add(SeveralChanges, Undetermined, C.Hum | C.LowTone, "A cooling unit happens to start almost together with two of three jobs; humming compressor, no reading for it.", s =>
        {
            s.Pc = Pcs.Tower;
            s.Work.Idle(24).Encode(34).Idle(26).Encode(30).Idle(24);
            var first = s.Work.Steps[0].Seconds;
            var second = first + s.Work.Steps[1].Seconds + s.Work.Steps[2].Seconds;
            s.Sensors = SensorPlan.Desktop(s.Pc);
            s.QuietFans(20.5).Outside("cooler", 37, new Place(1.8), c => RoomSounds.Compressor(c, 0.965, (first + 1.5, first + 36), (second + 2, second + 33))).Tag("noise:appliance");
        }, [], [MainsHum, EnvironmentOrExternal, UnspecifiedFan, Airflow], [PowerSupplyElectronics, CpuFan, PowerSupplyFan], also: C.Airflow | C.Varying | C.IrregularClicks);

        list.Add(CaseGroup.Environment, External, C.Varying | C.IrregularClicks, "Someone moves the microphone and things on the desk again and again.", s =>
        {
            s.Pc = Pcs.Mini;
            s.Mic = Microphone.Phone with { FullScaleSpl = 60 };
            s.Distance = 0.4;
            s.Work.Browse(110);
            s.Sensors = SensorPlan.Basic(s.Pc);
            s.CpuFan(25, Parts.Blower(s, -17)).Outside("handling", 58, new Place(0.2), c => RoomSounds.Handling(c, 22), clicks: true).Tag("noise:desk", "processing:clipping");
        }, [], [EnvironmentOrExternal, MechanicalContactOrResonance, CaptureArtifact], also: C.Airflow | C.LowTone);

        list.Add(CaseGroup.Environment, External, C.Hum | C.Airflow, "An air conditioner cools in intervals; the PC runs one even job for the whole time.", s =>
        {
            s.Pc = Pcs.BigTower;
            s.Room = Room.Living;
            s.Mic = Microphone.Laptop;
            s.Mains = 60;
            s.Work.Do(new() { Seconds = 230, Cpu = 0.35, Gpu = 0.3, Unrest = 0.02, Bursts = 0.03 });
            s.Sensors = SensorPlan.Plain(s.Pc).Every(5);
            s.QuietFans(21.5).Outside("conditioner", 42, Across, c =>
            {
                (double, double)[] on = [(26, 79), (122, 171), (206, 999)];
                var x = RoomSounds.Compressor(c, 0.97, on);
                Buffers.AddTo(x, RoomSounds.Ventilation(c, 0, i => 1.6 * RoomSounds.During(2, on)(i)));
                return x;
            }).Tag("noise:appliance");
        }, [], [EnvironmentOrExternal, MainsHum, Airflow, UnspecifiedFan], also: C.LowTone | C.Varying | C.IrregularClicks);

        list.Add(CaseGroup.Environment, External, C.HighTone, "A network box on the shelf whistles in bursts that have nothing to do with the PC.", s =>
        {
            s.Pc = Pcs.LaptopOffice with { BatteryStart = 77 };
            s.Mic = Microphone.Phone;
            s.Distance = 0.5;
            s.Work.Browse(30).Plug(false).Browse(28).Plug(true).Encode(20).Idle(30).Plug(false).Office(26).Plug(true).Idle(30);
            s.Sensors = SensorPlan.Laptop(s.Pc);
            var on = RoomSounds.During(0.05, (4, 9), (14, 23), (33, 47), (52, 54), (66, 81), (88, 97), (111, 115), (120, 138), (149, 153), (158, 170));
            s.CpuFan(27, Parts.Blower(s, -15)).Outside("router", 27, Beside, c => RoomSounds.Converter(c, 7350, 8, on)).Tag("noise:electronics");
        }, [], [EnvironmentOrExternal], also: C.Airflow | C.Varying);

        return list.Drafts;
    }
}
