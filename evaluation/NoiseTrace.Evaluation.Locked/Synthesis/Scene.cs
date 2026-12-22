using NoiseTrace.Core.Analysis;

namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>One audible thing in a scene.</summary>
/// <param name="Driver">The quantity it follows, for the self check. Null when it follows none.</param>
/// <param name="Place">Null for a recording that brings its own room.</param>
internal sealed record Sound(string Name, NoiseSource Source, double Dba, Place? Place, bool Clicks, Ch? Driver, Func<Ctx, float[]> Make)
{
    /// <summary>Further parts that can be heard in the same recording and cannot be separated from it.</summary>
    public IReadOnlyList<(NoiseSource Source, Ch Driver)> With { get; init; } = [];
}

/// <summary>
/// Description of one case: a PC, what it does, what can be heard, who listens and what is read. Setting one up computes nothing;
/// <see cref="Build"/> does.
/// </summary>
internal sealed class Scene
{
    private readonly List<Sound> _sounds = [];
    private readonly List<(Ch Channel, Func<double, double, double> Change)> _changes = [];
    private readonly List<string> _tags = [];

    public Scene(string id)
    {
        R = new Rand(id);
        Work = new Script(R.Fork("work"));
        Mic = R.Fork("which microphone").Pick(Microphone.Desk, Microphone.Desk, Microphone.Webcam, Microphone.Headset, Microphone.Phone, Microphone.Laptop);
    }

    /// <summary>For choices while the scene is set up.</summary>
    public Rand R { get; }
    public Script Work { get; }
    public Machine Pc { get; set; } = new();
    public SensorPlan? Sensors { get; set; }
    public Room Room { get; set; } = Room.Study;
    /// <summary>Any of the usual ones unless the case needs a certain one.</summary>
    public Microphone Mic { get; set; }
    public double Mains { get; set; } = 50;
    /// <summary>Level of the quiet room in dB(A).</summary>
    public double Quiet { get; set; } = 27;
    /// <summary>Metres between the microphone and the PC.</summary>
    public double Distance { get; set; } = 0.7;
    /// <summary>What the walls of the case take from the high frequencies.</summary>
    public double CaseDb { get; set; } = 5;
    public IReadOnlyList<Sound> Sounds => _sounds;

    public Scene Tag(params string[] tags) { _tags.AddRange(tags); return this; }

    /// <summary>An intervention that the script cannot express: (seconds, value) → value.</summary>
    public Scene Change(Ch channel, Func<double, double, double> change) { _changes.Add((channel, change)); return this; }

    // ---- parts of the PC ---------------------------------------------------------------------------------------------------

    private Place Inside => new(Distance, CaseDb);

    private Scene Add(string name, NoiseSource source, double dba, Place? place, Ch? driver, Func<Ctx, float[]> make, bool clicks = false)
    {
        _sounds.Add(new Sound(name, source, dba, place, clicks, driver, make));
        return this;
    }

    /// <param name="idle">Current without load, share of the full one.</param>
    public Scene GpuWhine(double dba, CoilSound sound, double idle = 0.02) => Add("gpu-coil", NoiseSource.GpuElectronics, dba, Inside, Ch.GpuPower, c =>
        sound.Render(c, i => idle + (1 - idle) * Share(c, Ch.GpuPower, i, Pc.GpuIdleW, Pc.GpuMaxW), i => c.Pc[Ch.Fps].Tick(i), i => c.Pc[Ch.GpuLoad].Tick(i) / 100));

    /// <param name="whenIdle">The sound belongs to the sleep states: strong without load, gone under load.</param>
    /// <param name="ticks">Rate of the current pulses, such as 1000 per second from a fast mouse. 0 = only the converter tone.</param>
    public Scene CpuWhine(double dba, CoilSound sound, bool whenIdle = false, double ticks = 0) =>
        Add("cpu-coil", NoiseSource.CpuPowerDelivery, dba, Pc.Laptop ? new Place(Distance, 2) : Inside, Ch.CpuPower, c =>
            sound.Render(c, i => { var s = Share(c, Ch.CpuPower, i, Pc.CpuIdleW, Pc.CpuMaxW); return whenIdle ? Math.Max(0, 1 - 1.6 * s) : 0.03 + 0.97 * s; }, _ => ticks, _ => 0.4));

    public Scene PsuWhine(double dba, CoilSound sound, double fromW, double toW, bool falling = false) =>
        Add("psu-coil", NoiseSource.PowerSupplyElectronics, dba, Inside, Ch.SystemPower, c =>
            sound.Render(c, i => { var s = Share(c, Ch.SystemPower, i, fromW, toW); return falling ? 1 - s : s; }, _ => 2 * Mains, _ => 0.35));

    /// <summary>Charger or charging circuit of a laptop: silent on battery, otherwise by the power it delivers.</summary>
    public Scene Charger(double dba, CoilSound sound, double distance, double fromW = 0, double toW = 65) =>
        Add("charger", NoiseSource.ChargerOrAdapter, dba, new Place(distance), Ch.Ac, c =>
            sound.Render(c, i => c.Pc[Ch.Ac].Tick(i) < 0.5 ? 0 : 0.25 + 0.75 * Share(c, Ch.ChargerPower, i, fromW, toW), _ => 2 * Mains, _ => 0.3));

    public Scene CpuFan(double dba, RotorSound sound) => Rotor("cpu-fan", NoiseSource.CpuFan, Ch.CpuFan, dba, sound);
    public Scene GpuFan(double dba, RotorSound sound) => Rotor("gpu-fan", NoiseSource.GpuFan, Ch.GpuFan, dba, sound);
    public Scene CaseFan(double dba, RotorSound sound) => Rotor("case-fan", NoiseSource.CaseFan, Ch.CaseFan, dba, sound);
    public Scene CaseFan2(double dba, RotorSound sound) => Rotor("case-fan-2", NoiseSource.CaseFan, Ch.CaseFan2, dba, sound);
    public Scene PsuFan(double dba, RotorSound sound) => Rotor("psu-fan", NoiseSource.PowerSupplyFan, Ch.PsuFan, dba, sound);
    public Scene Pump(double dba, RotorSound sound) => Rotor("pump", NoiseSource.Pump, Ch.Pump, dba, sound);

    private Scene Rotor(string name, NoiseSource source, Ch speed, double dba, RotorSound sound) =>
        Add(name, source, dba, Pc.Laptop ? new Place(Distance, 1.5) : Inside, speed, c => sound.Render(c, c.Pc[speed]));

    public Scene Bubbles(double dba, double perSecond) =>
        Add("bubbles", NoiseSource.Pump, dba, Inside, Ch.Pump, c => RoomSounds.Gurgle(c, perSecond, RoomSounds.Always), clicks: true);

    public Scene Disk(double dba, DiskSound sound, bool second = false) =>
        Add(second ? "disk-2" : "disk", NoiseSource.HardDisk, dba, Inside, second ? Ch.Disk2 : Ch.Disk, c =>
            sound.Render(c, c.Pc[second ? Ch.Spin2 : Ch.Spin], c.Pc[second ? Ch.Seeks2 : Ch.Seeks]), clicks: !double.IsNaN(sound.SeekDb));

    /// <summary>A panel that is shaken by a rotor.</summary>
    public Scene Panel(double dba, Ch rotor, double orders, double resonanceHz, double width = 0.07) =>
        Add("panel", NoiseSource.MechanicalContactOrResonance, dba, new Place(Distance, 1), rotor, c => RoomSounds.LoosePanel(c, c.Pc[rotor], orders, resonanceHz, width));

    /// <summary>Hum of a transformer in the PC or next to it.</summary>
    /// <param name="distance">Null = inside the PC.</param>
    /// <param name="follows">Quantity the hum grows with, and the range in which it does.</param>
    public Scene Hum(NoiseSource source, double dba, double[] partials, double buzz = 0, double? distance = null, Func<int, double>? level = null,
        (Ch Channel, double Low, double High)? follows = null) =>
        Add("hum", source, dba, new Place(distance ?? Distance, distance is null ? CaseDb : 0), follows?.Channel, c => RoomSounds.Hum(c, partials, buzz,
            follows is { } f ? i => 0.15 + 0.85 * Share(c, f.Channel, i, f.Low, f.High) : level ?? RoomSounds.Always));

    /// <summary>Something loose on the PC that knocks at random.</summary>
    public Scene Loose(double dba, double perMinute, double hz) =>
        Add("loose", NoiseSource.MechanicalContactOrResonance, dba, new Place(Distance, 2), null, c => RoomSounds.Knocks(c, perMinute, hz, RoomSounds.Always), clicks: true);
    /// <summary>Anything that is no part of the PC.</summary>
    public Scene Outside(string name, double dba, Place place, Func<Ctx, float[]> make, bool clicks = false) =>
        Add(name, NoiseSource.EnvironmentOrExternal, dba, place, null, make, clicks);

    /// <summary>
    /// A real recording as one of the sounds, for hybrid cases. It is brought to the length of the scene and follows a reading if
    /// asked to.
    /// </summary>
    /// <param name="samples">Loads the recording, see <see cref="Recordings.Load"/>.</param>
    /// <param name="follows">Quantity that turns the sound up, and the range in which it does. Null = always the same.</param>
    /// <param name="place">Null = the room of the recording is enough.</param>
    public Scene Recording(string name, NoiseSource source, double dba, Func<float[]> samples, (Ch Channel, double Low, double High)? follows = null,
        Place? place = null, bool clicks = false) => Add(name, source, dba, place, follows?.Channel, c =>
        {
            var x = Recordings.Stretch(samples(), c.Pc.Seconds, c.R);
            Array.Resize(ref x, c.Samples);
            return follows is { } f ? Recordings.Follow(x, i => Math.Min(1, Share(c, f.Channel, i, f.Low, f.High))) : x;
        }, clicks);

    /// <summary>A recording of a rotor that is played faster and slower with a speed of this PC.</summary>
    /// <param name="nominal">Speed of the PC at which the recording is played as it is.</param>
    public Scene RecordedRotor(string name, NoiseSource source, double dba, Func<float[]> samples, Ch speed, double nominal, double power = 5, Place? place = null) =>
        Add(name, source, dba, place ?? Inside, speed, c => Recordings.Turn(samples(), c, i => c.Pc[speed].Tick(i) / nominal, power));

    /// <summary>A recording that is arranged by the case itself.</summary>
    public Scene Recorded(string name, NoiseSource source, double dba, Ch? driver, Func<Ctx, float[]> make, Place? place = null, bool clicks = false,
        params (NoiseSource, Ch)[] with)
    {
        Add(name, source, dba, place ?? Inside, driver, make, clicks);
        _sounds[^1] = _sounds[^1] with { With = with };
        return this;
    }

    /// <summary>A recording without a PC around it, for cases that only have a sound.</summary>
    /// <param name="place">Null = the room of the recording is enough.</param>
    public Scene Untouched(string name, double dba, Func<Ctx, float[]> make, Place? place, bool clicks) =>
        Add(name, NoiseSource.Unknown, dba, place, null, make, clicks);

    public static double Share(Ctx c, Ch channel, int tick, double low, double high) => Math.Clamp((c.Pc[channel].Tick(tick) - low) / (high - low), 0, 1.2);

    // ---- result ------------------------------------------------------------------------------------------------------------

    /// <summary>Circumstances for separate counting. Taken from the set-up, so that they cannot differ from it.</summary>
    public IReadOnlyList<string> Conditions(int parts)
    {
        var list = new List<string> { "mic:" + Mic.Name };
        if (Distance >= 1.4) list.Add("distance:far");
        if (Distance <= 0.35) list.Add("distance:near");
        if (Room.Name != "normal") list.Add("room:" + Room.Name);
        if (Mic.OpusKbps > 0) list.Add("codec:opus" + Mic.OpusKbps);
        if (Mic.SuppressDb > 0) list.Add("processing:suppression");
        if (!double.IsNaN(Mic.AutoGainDb)) list.Add("processing:autogain");
        if (parts >= 2) list.Add("sources:" + parts);
        if (Sensors is { } s)
        {
            list.Add("sensors:" + s.SetName);
            if (s.SetName == "full" && s.Readings.All(r => r.Channel is not (Ch.CpuFan or Ch.CaseFan or Ch.GpuFan or Ch.GpuFanPct))) list.Add("sensors:no-fans");
            if (s.Readings.All(r => r.Channel is not (Ch.Disk or Ch.Disk2))) list.Add("sensors:no-disk");
            if (s.Interval >= 3) list.Add("interval:slow");
            if (s.Interval <= 0.5) list.Add("interval:fast");
            if (s.Delayed) list.Add("readings:late");
            if (s.Troubles.Contains(Trouble.Gap)) list.Add("readings:gaps");
            if (s.Troubles.Any(t => t is Trouble.Frozen or Trouble.Zero)) list.Add("readings:wrong");
        }
        if (Work.Test is not null) list.Add("guided");
        if (Mains > 55) list.Add("mains:60");
        list.AddRange(_tags);
        return [.. list.Distinct()];
    }

    public Built Build()
    {
        var random = R.Fork("render");
        var pc = PcState.Run(Pc, Work, _changes, random);
        Ctx Context(string name) => new(pc, random.Fork(name), Mains);
        var quiet = RoomSounds.Quiet(Context("quiet"));
        Loudness.SetLevel(quiet, Quiet);
        var stems = new float[_sounds.Count][];
        for (var i = 0; i < stems.Length; i++)
        {
            var s = _sounds[i];
            var c = Context($"{i}/{s.Name}");
            var dry = s.Make(c);
            stems[i] = s.Place is null ? dry : Fft.Convolve(dry, Room.Response(c.R.Fork("place"), s.Place));
            Loudness.SetLevel(stems[i], s.Dba, s.Clicks);
        }
        return new Built(this, pc, quiet, stems, random);
    }

    public CaseRecording Render()
    {
        var b = Build();
        return new CaseRecording
        {
            Audio = b.Capture(), SampleRate = Mic.SampleRate, Telemetry = Sensors?.Read(b.Pc, b.Random) ?? new(),
            Segments = Work.Segments(), GuidedTestId = Work.Test,
        };
    }
}

/// <summary>A computed scene with its sounds still apart, as sound pressure at the microphone.</summary>
internal sealed record Built(Scene Scene, PcState Pc, float[] Quiet, float[][] Stems, Rand Random)
{
    /// <summary>The finished recording, on request without some of the sounds.</summary>
    public float[] Capture(Func<int, bool>? keep = null)
    {
        var sum = (float[])Quiet.Clone();
        for (var i = 0; i < Stems.Length; i++) if (keep?.Invoke(i) ?? true) Buffers.AddTo(sum, Stems[i]);
        return Scene.Mic.Capture(sum, Random, Scene.Mains);
    }
}
