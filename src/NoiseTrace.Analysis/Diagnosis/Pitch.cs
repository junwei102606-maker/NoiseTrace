namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>What a listener would call a frequency; hardly anybody knows what 8 kHz sounds like.</summary>
public static class Pitch
{
    /// <summary>Last part of the text keys: "deep", "low", "middle", "high" or "shrill".</summary>
    public static string NameOf(double hz) => hz switch { < 160 => "deep", < 800 => "low", < 2500 => "middle", < 7000 => "high", _ => "shrill" };
}