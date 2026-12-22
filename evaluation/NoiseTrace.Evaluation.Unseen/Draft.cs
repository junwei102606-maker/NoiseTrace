using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>How well the noise of a case can be heard; decided with the label and tested by the self check.</summary>
internal enum Loudness
{
    /// <summary>Nothing stands out.</summary>
    None,
    /// <summary>A person who pays attention hears it; it hides in the ordinary rush.</summary>
    Weak,
    Clear,
}

/// <summary>A case with its labels before it has a number, and what the self check needs to look behind it.</summary>
internal sealed record Draft
{
    public required string Text { get; init; }
    public required CaseGroup Group { get; init; }
    public EvidenceKind Kind { get; init; } = EvidenceKind.Simulated;
    public ExpectedAnswer Expected { get; init; }
    public NoiseSource[] True { get; init; } = [];
    public NoiseSource[] Accept { get; init; } = [];
    public NoiseSource[] Plausible { get; init; } = [];
    public bool? Unusual { get; init; }
    public SoundCharacter Hear { get; init; }
    public SoundCharacter Also { get; init; }
    public string Mic { get; init; } = "";
    public PhoneChain? Phone { get; init; }
    /// <summary>"steps" for any guided recording, "environment" when it begins with the room.</summary>
    public string? Guided { get; init; }
    public int Sources { get; init; } = 1;
    public string[] Extra { get; init; } = [];
    public string[] Recordings { get; init; } = [];
    public string Reliability { get; init; } = "";
    public Loudness Loudness { get; init; }
    /// <summary>For cases with invented readings.</summary>
    public Func<Scene>? Build { get; init; }
    /// <summary>For recordings that were only made harder.</summary>
    public Func<CaseRecording>? Direct { get; init; }

    public EvaluationCase ToCase(string id) => new()
    {
        Id = id, Group = Group, Kind = Kind, Split = DataSplit.Test, Description = Text, Expected = Expected, TrueSources = True, AcceptableSources = Accept, PlausibleParts = Plausible,
        Unusual = Unusual, Recordings = Recordings, Character = Hear, AlsoAcceptable = Also & ~Hear, LabelReliability = Reliability,
        Conditions = [.. Conditions()], Render = Direct ?? (() => Build!().Render()),
    };

    private IEnumerable<string> Conditions()
    {
        if (Mic != "") yield return "mic:" + Mic.Replace("usb44", "usb");
        if (Sources > 0) yield return "sources:" + Sources;
        foreach (var c in Phone?.Conditions() ?? []) yield return c;
        if (Guided is not null) yield return "guided";
        if (Guided == "environment") yield return "guided:environment";
        if (Loudness != Loudness.None) yield return Loudness == Loudness.Weak ? "loudness:weak" : "loudness:clear";
        foreach (var c in Extra) yield return c;
    }

    private static Func<Rng, Mic> Pick(string name) => name switch
    {
        "laptop" => Unseen.Mic.Laptop, "webcam" => Unseen.Mic.Webcam, "usb" => Unseen.Mic.Usb, "usb44" => Unseen.Mic.Usb44, "headset" => Unseen.Mic.Headset,
        "jack" => Unseen.Mic.Jack, "phone" => Unseen.Mic.Phone, "recorder" => Unseen.Mic.Recorder, _ => throw new ArgumentException(name),
    };

    /// <summary>
    /// A PC that follows a script in a room with a microphone. <paramref name="change"/> alters the PC before it runs, <paramref name="sound"/>
    /// adds what is special about the case after the ordinary sounds are in place.
    /// </summary>
    public static Draft Sim(ulong seed, string mic, double room, Func<Rng, Pc> kind, string script, string text, Action<Pc, Rng>? change = null, Action<Scene, Pc, Rng>? sound = null, PhoneChain? phone = null) => new()
    {
        Text = text, Group = CaseGroup.SingleSource, Mic = mic, Phone = phone,
        Build = () =>
        {
            var s = new Scene(Pc.Length(script), seed, Pick(mic)) { Phone = phone };
            var r = s.R;
            var pc = kind(r.Fork());
            pc.Interval = r.Pick(0.5, 1, 1, 1, 2);
            pc.HasPlayback = r.Chance(0.7);
            // What can be read differs from PC to PC and says nothing about the noise.
            var readable = new Rng(seed ^ 0x5E75);
            (pc.HasSystemPower, pc.HasFrameRate) = (readable.Chance(0.35), readable.Chance(0.4) && pc.GpuName is not null && (script.Contains("game") || script.Contains("capped") || script.Contains("menu")));
            var extra = r.Fork();
            change?.Invoke(pc, extra);
            s.Pc = pc.Run(script, r.Fork());
            if (readable.Chance(0.15))
            {
                // One sensor of no importance falls silent for a while.
                var start = readable.Range(0.2, 0.7) * s.Seconds;
                pc.Gaps.Add((readable.Pick(SensorRole.CpuTemperature, SensorRole.GpuTemperature, SensorRole.MemoryLoad, SensorRole.CpuClock), start, start + readable.Range(5, 12)));
            }
            Around.Room(s, room, r.Fork());
            pc.Sound(s);
            sound?.Invoke(s, pc, extra);
            return s;
        },
    };
}
