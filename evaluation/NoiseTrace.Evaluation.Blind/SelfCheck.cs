using NoiseTrace.Core.Hardware;
using NoiseTrace.Evaluation.Blind.Synthesis;

namespace NoiseTrace.Evaluation.Blind;

/// <summary>
/// Checks the cases themselves, without any part of NoiseTrace's analysis: are they complete, plausible and labelled
/// without contradictions?
/// </summary>
public static class SelfCheck
{
    /// <summary>
    /// Renders every case once, a few at a time. Returns one line per problem; an empty list means everything is in order.
    /// <paramref name="progress"/> may be called from several threads at once.
    /// </summary>
    public static IReadOnlyList<string> Run(Action<string>? progress = null)
    {
        const DataSplit split = DataSplit.Development;
        var problems = new List<string>();
        IReadOnlyList<EvaluationCase> cases = [.. BlindCases.Development(), .. BlindCases.FormerTest()];
        foreach (var g in cases.GroupBy(c => c.Id).Where(g => g.Count() > 1)) problems.Add($"{g.Key}: id used {g.Count()} times");
        var found = new List<string>[cases.Count];
        Parallel.For(0, cases.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 5) }, i =>
        {
            var c = cases[i];
            var own = found[i] = [];
            void Problem(string text) => own.Add($"{c.Id}: {text}");
            CheckLabels(c, split, Problem);
            List<(string Name, float[] Signal)> parts = [];
            Scene.Capture = parts;
            try
            {
                var recording = c.Render();
                CheckRecording(c, recording, Problem);
                if (c.Kind == EvidenceKind.Simulated) CheckAudibility(c, recording, parts, Problem);
                progress?.Invoke($"{c.Id} ({recording.Audio.Length / (double)recording.SampleRate:F0} s)");
            }
            catch (Exception e)
            {
                Problem($"could not be rendered: {e.GetType().Name}: {e.Message}");
            }
            finally
            {
                Scene.Capture = null;
            }
        });
        problems.AddRange(found.SelectMany(p => p));
        return problems;
    }

    private static void CheckLabels(EvaluationCase c, DataSplit split, Action<string> problem)
    {
        if (c.Split != split) problem("belongs to the other split");
        if (string.IsNullOrWhiteSpace(c.Description)) problem("has no description");
        switch (c.Kind)
        {
            case EvidenceKind.RealAudio:
                if (c.Character == SoundCharacter.None) problem("a real recording needs a character");
                if (c.LabelReliability.Length == 0) problem("a real recording needs a label reliability");
                if (c.Expected != ExpectedAnswer.Undetermined) problem("a recording without sensor values cannot have a determined source");
                break;
            default:
                if (c.Expected == ExpectedAnswer.Source && c.AcceptableSources.Count == 0) problem("expects a source but accepts none");
                if (c.Expected == ExpectedAnswer.Source && c.TrueSources.Count == 0) problem("expects a source but none is present");
                if (c.Expected == ExpectedAnswer.Source && !c.TrueSources.Any(c.AcceptableSources.Contains)) problem("does not accept its own true source");
                if (c.Expected == ExpectedAnswer.External && c.TrueSources.Count > 0) problem("external, but lists parts of the PC");
                break;
        }
    }

    private static void CheckRecording(EvaluationCase c, CaseRecording r, Action<string> problem)
    {
        var seconds = r.Audio.Length / (double)r.SampleRate;
        if (r.SampleRate is < 8000 or > 192000) problem($"unusual sample rate {r.SampleRate}");
        if (c.Kind != EvidenceKind.RealAudio && seconds is < 59 or > 361) problem($"unusual length {seconds:F1} s");
        if (r.Audio.Any(v => !float.IsFinite(v))) problem("contains samples that are not numbers");
        if (r.Audio.Any(v => Math.Abs(v) > 1.0001f)) problem("contains samples beyond full scale");
        var level = Dsp.ToDb(Dsp.Rms(r.Audio));
        if (level is < -95 or > -3) problem($"implausible level {level:F0} dBFS");

        var t = r.Telemetry;
        if (c.Kind == EvidenceKind.RealAudio)
        {
            if (t.Sensors.Count > 0) problem("a real recording must not have sensor values");
            return;
        }
        if (t.Sensors.Count == 0) problem("has no sensor values");
        if (t.Values.Length != t.Sensors.Count) problem("number of value rows and of sensors differ");
        if (t.Values.Any(v => v.Length != t.Time.Length)) problem("a value row has another length than the time axis");
        for (var i = 1; i < t.Time.Length; i++)
        {
            if (t.Time[i] > t.Time[i - 1]) continue;
            problem("times do not ascend");
            break;
        }
        if (t.Time.Length > 0 && (t.Time[0] < 0 || t.Time[^1] > seconds + 1)) problem("sensor times lie outside the recording");
        if (t.Sensors.Select(s => s.Id).Distinct().Count() != t.Sensors.Count) problem("sensor id used twice");
        for (var s = 0; s < t.Values.Length; s++)
        {
            var good = t.Values[s].Where(v => !float.IsNaN(v)).ToArray();
            if (good.Length == 0) problem($"sensor {t.Sensors[s].Id} has no reading at all");
            else if (good.Any(float.IsInfinity)) problem($"sensor {t.Sensors[s].Id} has an infinite value");
            else if (t.Sensors[s].Kind == SensorKind.Temperature && (good.Min() < 10 || good.Max() > 112)) problem($"sensor {t.Sensors[s].Id} reads {good.Min()}..{good.Max()} °C");
            else if (t.Sensors[s].Kind == SensorKind.FanRpm && good.Max() > 6500) problem($"sensor {t.Sensors[s].Id} reads {good.Max()} RPM");
        }

        if ((r.GuidedTestId is null) != (r.Segments.Count == 0)) problem("guided test without segments, or the reverse");
        if (r.Segments.Count > 0)
        {
            if (r.Segments.Any(s => s.End <= s.Start || s.Start < 0 || s.End > seconds + 0.01)) problem("a segment lies outside the recording");
            var conditions = r.Segments.GroupBy(s => s.Condition).ToArray();
            if (conditions.Length != 2) problem($"{conditions.Length} conditions instead of 2");
            if (conditions.Any(g => g.Count() is < 2 or > 4)) problem("each condition needs 2 to 4 repeats");
        }
    }

    /// <summary>
    /// A case that expects a named source must contain that source audibly: somewhere in the spectrum it has to stand out from
    /// everything else during its loudest part. A quiet PC must not contain anything that stands out strongly.
    /// </summary>
    private static void CheckAudibility(EvaluationCase c, CaseRecording recording, List<(string Name, float[] Signal)> parts, Action<string> problem)
    {
        if (parts.Count == 0) return;
        foreach (var (name, signal) in parts)
            if (Dsp.Rms(signal) < 1e-9) problem($"'{name}' never makes a sound");
        const int size = 16384;
        var fs = recording.SampleRate;
        var best = double.NegativeInfinity;
        var bestName = "";
        foreach (var (name, signal) in parts)
        {
            if (Dsp.Rms(signal) < 1e-9 || name is "room" || name.StartsWith("quiet", StringComparison.Ordinal)) continue;
            var loud = Dsp.LoudRms(signal, fs);
            bool Loud(double t)
            {
                var i = (int)(t * fs) - size / 2;
                return Dsp.Rms(signal.AsSpan(Math.Max(0, i), size)) > 0.6 * loud;
            }
            var own = Dsp.Spectrum(signal, fs, size, Loud);
            var others = new double[own.Length];
            foreach (var (_, other) in parts.Where(p => p.Name != name))
            {
                var o = Dsp.Spectrum(other, fs, size, Loud);
                for (var i = 0; i < o.Length; i++) others[i] += o[i];
            }
            var floor = Math.Pow(10, -72 / 10.0) * size * 0.375; // about the noise of the microphone, spread over all bins
            for (var i = 20; i < own.Length * 0.8; i++)
            {
                double a = 0, b = 0;
                for (var k = i - 3; k <= i + 3; k++)
                {
                    a += own[k];
                    b += others[k] + floor;
                }
                var margin = 10 * Math.Log10(a / b);
                if (margin > best) (best, bestName) = (margin, name);
            }
        }
        if (c.Expected == ExpectedAnswer.Source && best < 8) problem($"expected source hardly stands out ({bestName}: {best:F0} dB)");
        if (c.Expected == ExpectedAnswer.Nothing && best > 12) problem($"nothing expected, but {bestName} stands out by {best:F0} dB");
    }
}
