using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Locked.Synthesis;
using C = NoiseTrace.Evaluation.SoundCharacter;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>
/// Locked recordings that went through one or two more things that happen to recordings in practice. The labels say what is left
/// afterwards, not what the original contained.
/// </summary>
internal static class ProcessedCases
{
    /// <summary>Adds nothing of its own, so that only the intended change is made.</summary>
    private static readonly Microphone Clean = new("clean") { FromHz = 25, ToHz = 22000, PresenceDb = 0, NoiseDba = -10, FullScaleSpl = 94 };

    private static Microphone Opus(int kbps) => Clean with { OpusKbps = kbps };
    /// <summary>What a telephone line lets through.</summary>
    private static readonly Microphone Line = Clean with { FromHz = 300, ToHz = 3400, SampleRate = 8000 };

    public static IReadOnlyList<Draft> All(Material m)
    {
        var list = new RecordedList(m, 901, EvidenceKind.ProcessedAudio);

        // The main sound has 60 dB(A) in all of them; only its relation to the rest matters.
        void Case(string id, double from, double until, string what, C character, C also, string[] tags, Action<Scene> treat, Place? place = null, bool clicks = false,
            (string Id, double From, double Until, double Relative)? second = null)
        {
            var recordings = second is { } o ? id + " " + o.Id : id;
            var added = list.Add(recordings, second is null ? CaseGroup.PoorQuality : CaseGroup.MixedSources, ExpectedAnswer.Undetermined, character, what, s =>
            {
                s.Quiet = 0;
                s.Mic = Clean;
                s.Work.Do(new() { Seconds = until - from }, exact: true);
                treat(s);
                Func<Ctx, float[]> Whole(string name, double a, double b) => c =>
                {
                    var x = Recordings.Stretch(m.Cut(name, a, b)(), c.Pc.Seconds, c.R);
                    Array.Resize(ref x, c.Samples);
                    return x;
                };
                s.Untouched("main", 60, Whole(id, from, until), place, clicks);
                if (second is { } other) s.Untouched("second", 60 + other.Relative, Whole(other.Id, other.From, other.Until), place, false);
            }, also: also);
            if (!added) return;
            var known = m.Entry(id);
            list.Change(c => c with
            {
                TrueSources = Array.ConvertAll(known.Sources, Enum.Parse<NoiseSource>),
                Conditions = tags,
            });
        }

        // ---- compressed ----------------------------------------------------------------------------------------------------------
        void Compressed(int kbps, string id, double from, double until, C character, C also, bool clicks = false) =>
            Case(id, from, until, $"Sent through an Opus connection with {kbps} kbit/s.", character, also, ["codec:opus" + kbps], s => s.Mic = Opus(kbps), clicks: clicks);

        Compressed(12, RecordedDisk.Id, 60, 118, C.IrregularClicks | C.LowTone, C.Airflow | C.Hum | C.HighTone | C.Varying | C.RegularClicks, clicks: true);
        Compressed(12, "transformer-campus", 5, 45, C.Hum | C.LowTone, C.HighTone | C.Airflow);
        Compressed(12, "industrial-pump-2", 0, 10, C.HighTone | C.LowTone, C.Airflow);
        Compressed(12, "ventilator-bakery", 4, 60, C.Airflow, C.LowTone | C.Varying);
        Compressed(16, "server-supermicro", 1, 31, C.LowTone | C.Airflow, C.HighTone);
        Compressed(16, "floppy-scratching", 5, 45, C.RegularClicks, C.IrregularClicks | C.HighTone | C.Airflow | C.LowTone | C.Varying, clicks: true);
        Compressed(16, "converter-box-buzz", 10, 60, C.Hum | C.HighTone, C.LowTone | C.Airflow | C.Varying | C.RegularClicks);
        Compressed(24, "disk-external-turned", 5, 55, C.HighTone | C.Varying, C.Airflow | C.LowTone | C.IrregularClicks | C.Hum | C.RegularClicks);
        Compressed(24, "transformer-street-60hz", 40, 90, C.HighTone, C.Hum | C.Airflow | C.LowTone | C.Varying | C.RegularClicks);
        Compressed(24, "office-enter-and-type", 0, 26, C.IrregularClicks | C.Varying, C.Airflow | C.HighTone | C.LowTone, clicks: true);
        Compressed(32, "halogen-lamp-buzz", 2, 32, C.HighTone, C.Hum | C.LowTone | C.Varying | C.Airflow | C.IrregularClicks);
        Compressed(32, "phone-charging-1", 5, 50, C.Airflow | C.Hum, C.HighTone | C.LowTone);
        Compressed(32, "typing-and-pc-fans-1", 0, 19, C.IrregularClicks | C.Varying, C.LowTone | C.Airflow | C.HighTone | C.RegularClicks | C.Hum, clicks: true);

        // ---- telephone -----------------------------------------------------------------------------------------------------------
        void Telephone(string id, double from, double until, C character, C also, bool clicks = false) =>
            Case(id, from, until, "Heard over a telephone line, 300 to 3400 Hz.", character, also, ["processing:telephone"], s => s.Mic = Line, clicks: clicks);

        Telephone("server-room-fans", 10, 60, C.Airflow | C.LowTone, C.HighTone);
        Telephone("disk-ipod-dead", 0, 21, C.RegularClicks, C.IrregularClicks | C.HighTone | C.Varying | C.Airflow, clicks: true);
        Telephone("transformer-house-hum", 36, 86, C.Hum | C.LowTone, C.HighTone);
        Telephone("ventilator-changing", 0, 60, C.LowTone | C.Airflow, C.Varying | C.HighTone | C.Hum | C.IrregularClicks);
        Telephone("fridge-flat-strange", 5, 65, C.Hum | C.LowTone, C.HighTone | C.Airflow | C.Varying);

        // ---- from far away ---------------------------------------------------------------------------------------------------------
        void Far(string id, double from, double until, Room room, double noise, C character, C also, bool clicks = false) =>
            Case(id, from, until, $"Heard again from the other side of a {(room.Name == "reverberant" ? "bare" : "furnished")} room with noise of its own.", character, also, ["distance:far"], s =>
            {
                s.Room = room;
                s.Quiet = 60 - noise;
            }, new Place(3.2), clicks);

        Far("computer-rack-bearing", 10, 60, Room.Living, 9, C.Airflow, C.LowTone | C.HighTone);
        Far(RecordedDisk.Id, 200, 250, Room.Empty, 14, C.IrregularClicks, C.LowTone | C.Airflow | C.Hum | C.HighTone | C.Varying | C.RegularClicks, clicks: true);
        Far("transformer-alley", 20, 70, Room.Empty, 10, C.Hum | C.LowTone, C.HighTone | C.Airflow);
        Far("industrial-pump-fault-2", 0, 10, Room.Living, 10, C.HighTone, C.Airflow | C.LowTone | C.IrregularClicks);
        Far("small-fan-three-speeds", 14, 28.5, Room.Office, 8, C.LowTone, C.Airflow | C.HighTone | C.Hum | C.Varying);

        // ---- weak microphone --------------------------------------------------------------------------------------------------------
        void Weak(string id, double from, double until, double noise, C character, C also, bool clicks = false) =>
            Case(id, from, until, "Recorded again with a cheap microphone whose own hiss covers the quieter parts.", character, also, ["noise:microphone"], s =>
                s.Mic = Clean with { NoiseDba = 60 - noise }, clicks: clicks);

        Weak("transformer-quiet-hum", 34, 72, 7, C.Hum | C.LowTone | C.Airflow, C.Varying | C.HighTone | C.IrregularClicks);
        Weak("laptop-work-apartment", 210, 268, 18, C.IrregularClicks, C.Airflow | C.Hum | C.Varying | C.LowTone, clicks: true);
        Weak("water-pump-industrial-hum", 10, 60, 8, C.LowTone | C.Airflow, C.Hum | C.HighTone);
        Weak("fluorescent-light-ticking", 5, 55, 12, C.IrregularClicks | C.Airflow, C.RegularClicks | C.HighTone, clicks: true);

        // ---- overdriven --------------------------------------------------------------------------------------------------------------
        void Overdriven(string id, double from, double until, double limit, C character, C also, bool clicks = false) =>
            Case(id, from, until, "The input was set far too high, the peaks are cut off.", character, also, ["processing:clipping"], s =>
                s.Mic = Clean with { FullScaleSpl = 60 + limit }, clicks: clicks);

        Overdriven("air-conditioner-garage", 0, 16, 14, C.LowTone | C.Airflow, C.HighTone | C.Hum | C.Varying);
        Overdriven("printer-in-office", 0, 28, 6, C.Varying | C.IrregularClicks, C.LowTone | C.Airflow | C.HighTone | C.RegularClicks);
        Overdriven("transformer-dockyard", 0, 28, 13, C.Hum | C.LowTone, C.Airflow | C.Varying | C.IrregularClicks | C.HighTone);
        Overdriven("table-fan-and-typing", 1, 26, 9, C.Airflow | C.IrregularClicks, C.LowTone | C.Varying | C.Hum);

        // ---- noise suppression --------------------------------------------------------------------------------------------------------
        void Suppressed(string id, double from, double until, double db, C character, C also, bool clicks = false) =>
            Case(id, from, until, "Recorded by a conference program that takes even noise away.", character, also, ["processing:suppression"], s =>
                s.Mic = Clean with { SuppressDb = db }, clicks: clicks);

        Suppressed("cooling-cabinet-rattling", 130, 180, 12, C.LowTone | C.Airflow, C.HighTone | C.Varying | C.IrregularClicks | C.RegularClicks | C.Hum);
        Suppressed("library-study-room-2", 55, 115, 16, C.IrregularClicks | C.Varying, C.Airflow | C.LowTone | C.Hum, clicks: true);
        Suppressed("typing-and-laptop-fan-2", 0, 26, 16, C.IrregularClicks | C.Varying, C.Airflow | C.HighTone | C.LowTone | C.RegularClicks, clicks: true);
        Suppressed("neon-light-street", 24, 74, 10, C.Airflow | C.Hum, C.LowTone | C.HighTone | C.Varying | C.IrregularClicks);

        // ---- two recordings at once ---------------------------------------------------------------------------------------------------
        void Together(string id, double from, double until, string second, double otherFrom, double otherUntil, double relative, string tag, string what, C character, C also, bool clicks = false) =>
            Case(id, from, until, $"Together with {what}, {Math.Abs(relative):0} dB {(relative < 0 ? "weaker" : "stronger")}.", character, also, [tag, "sources:2"], _ => { }, clicks: clicks,
                second: (second, otherFrom, otherUntil, relative));

        Together("laptop-fan-worn-out", 5, 55, "library-study-room-2", 60, 118, 4, "noise:voices", "people in a reading room", C.Airflow | C.Varying, C.IrregularClicks | C.LowTone | C.HighTone | C.RegularClicks | C.Hum);
        Together("disk-ipod-dead", 0, 21, "computer-lab-typing", 195, 230, -14, "noise:voices", "a computer room with many people", C.RegularClicks | C.Airflow, C.IrregularClicks | C.HighTone | C.Varying | C.LowTone, clicks: true);
        Together("halogen-lamp-buzz", 2, 32, "typing-and-laptop-fan-3", 0, 17.4, 0, "noise:voices", "a phone that rings while someone types", C.HighTone | C.Varying | C.LowTone, C.Hum | C.IrregularClicks | C.Airflow | C.RegularClicks);
        Together(RecordedDisk.Id, 72, 122, "transformer-street-60hz", 86, 160, -12, "noise:street", "a street with a buzzing device", C.IrregularClicks | C.HighTone, C.LowTone | C.Airflow | C.Hum | C.Varying | C.RegularClicks, clicks: true);
        Together("industrial-fan-ok", 0, 10, "neon-light-street", 80, 90, 0, "noise:street", "the noise of a street", C.Airflow, C.LowTone | C.HighTone | C.Hum | C.Varying | C.IrregularClicks);
        Together("transformer-campus", 30, 75, "converter-box-buzz", 80, 120, -3, "noise:street", "another buzzing box while cars pass", C.Hum | C.LowTone, C.HighTone | C.Airflow | C.Varying | C.RegularClicks);
        Together("server-supermicro", 1, 31, "industrial-pump-2", 0, 10, -5, "noise:machine", "a whining pump", C.LowTone | C.Airflow | C.HighTone, C.Varying);
        Together("industrial-fan-fault-1", 0, 10, "industrial-pump-fault-1", 0, 10, 0, "noise:machine", "a second machine", C.Airflow, C.LowTone | C.HighTone | C.Hum);
        Together("mine-water-pump-6", 6, 60, "water-pump-industrial-hum", 10, 100, -4, "noise:machine", "a second pump", C.Airflow, C.LowTone | C.Hum | C.Varying | C.IrregularClicks | C.HighTone);

        return list.Drafts;
    }
}
