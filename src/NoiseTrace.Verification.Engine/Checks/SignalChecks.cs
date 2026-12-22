using System.Diagnostics;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Verification.Engine;

/// <summary>The analysis is given computed sounds whose pitch and level are known. Needs no microphone; a wrong answer means a broken program or processor.</summary>
internal sealed class SpectrumCheck(CheckInfo info) : EngineCheck(info)
{
    /// <summary>
    /// The recorded analysis has bins of 2.9 Hz and finds the pitch between them. A third of a bin is far more than it is ever off for a clean
    /// tone, and still less than what would send a search for a fan speed the wrong way (1 Hz is 60 turns a minute).
    /// </summary>
    private const double MaxHz = 1;
    /// <summary>Half a decibel is less than anybody hears, and ten times what computing alone causes.</summary>
    private const double MaxDb = 0.5;
    private const double LevelDb = -30;

    /// <summary>Hum, the middle, and the range of coil whine; none of them on a bin of the analysis.</summary>
    private static readonly double[] Tones = [101.3, 1000.7, 12345.6];

    public override Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        var rates = new List<int> { 44100, 48000 };
        if (context.Get<ShortTake>(ShortTake.Key)?.Sound.Timeline.SampleRate is { } own && own >= 8000 && !rates.Contains(own)) rates.Add(own);
        double worstHz = 0, worstDb = 0, energyDb = 0;
        var missed = 0;
        var tested = 0;
        for (var r = 0; r < rates.Count; r++)
        {
            var rate = rates[r];
            foreach (var hz in Tones.Where(t => t < rate * 0.45))
            {
                cancellationToken.ThrowIfCancellationRequested();
                context.Report((r + tested / 9.0) / (rates.Count + 1), Doing("compute"));
                var sine = Signals.Sine(rate, 1.5, hz, LevelDb);
                var frames = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(rate), sine).Frames;
                tested++;
                if (frames.Count == 0 || frames[^1].Tones.Length == 0)
                {
                    missed++;
                    continue;
                }
                var tone = frames[^1].Tones[0];
                worstHz = Math.Max(worstHz, Math.Abs(tone.FrequencyHz - hz));
                worstDb = Math.Max(worstDb, Math.Max(Math.Abs(tone.LevelDb - LevelDb), Math.Abs(DisplayLevel(sine, rate) - LevelDb)));
            }
            energyDb = Math.Max(energyDb, EnergyError(rate));
        }
        var verdict = new Verdict();
        if (missed > 0) verdict.Failed(Say("missed"), Why("programDamaged"), Do("reinstall"));
        else if (worstHz > MaxHz || worstDb > MaxDb || energyDb > MaxDb) verdict.Failed(Say("wrong"), Why("programDamaged"), Do("reinstall"));
        return Task.FromResult(context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", tested)),
            new Measured().Add("tones_tested", tested).Add("frequency_error", worstHz, "Hz").Add("level_error", worstDb, "dB").Add("energy_error", energyDb, "dB"),
            verdict.Causes, verdict.Advice, new Dictionary<string, string> { ["test_data"] = "computed", ["sample_rates"] = string.Join(", ", rates) }));
    }

    /// <summary>Highest point of the live display. Its flat-top window shows the level of a tone correctly wherever it lies between two bins.</summary>
    private static double DisplayLevel(float[] samples, int rate)
    {
        var analyzer = new SpectrumAnalyzer(new SpectrumAnalyzerOptions { Window = WindowKind.FlatTop, FftSize = 8192, AveragingSeconds = 0 });
        analyzer.Process(samples, rate, 0);
        long version = 0;
        var frame = new SpectrumFrame();
        return analyzer.TryGetLatest(ref version, frame) ? frame.MagnitudeDb.Max() : double.NaN;
    }

    /// <summary>The transform must neither lose nor add energy: the sum over all frequencies equals the sum over all samples (Parseval).</summary>
    private static double EnergyError(int rate)
    {
        const int size = 4096;
        var noise = Signals.WhiteNoise(rate, size / (double)rate + 0.01, LevelDb, 12)[..size];
        var fft = new Fft(size);
        var re = new float[fft.BinCount];
        var im = new float[fft.BinCount];
        fft.Forward(noise, re, im);
        double spectrum = 0;
        for (var k = 0; k < re.Length; k++) spectrum += (k == 0 || k == re.Length - 1 ? 1 : 2) * ((double)re[k] * re[k] + (double)im[k] * im[k]);
        return Math.Abs(10 * Math.Log10(spectrum / size / noise.Sum(x => (double)x * x)));
    }
}

/// <summary>Whether this PC is fast enough, and what NoiseTrace costs it.</summary>
internal sealed class BasicPerformanceCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    /// <summary>
    /// The analysis has to keep up with the sound next to a game that uses all cores. With ten times real time there is enough left even then;
    /// below twice, sound is lost as soon as anything else happens.
    /// </summary>
    private const double Comfortable = 10, TooSlow = 2;
    /// <summary>NoiseTrace normally uses 200 to 400 MB. Above this something else is going on.</summary>
    private const double MuchMemory = 1500;

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        const int rate = 48000;
        var noise = Signals.WhiteNoise(rate, 1, -40, 7);
        var config = AnalysisConfig.ForSampleRate(rate);
        var extractor = new FeatureExtractor(config, new FeatureCollector(config));
        var spectrum = new SpectrumAnalyzer();
        var health = new InputHealthMonitor();
        var meter = new LevelMeter();
        extractor.Process(noise, 0); // the first round also compiles the code
        var watch = Stopwatch.StartNew();
        var seconds = 0;
        // Everything that runs while recording, on one thread, as in the program.
        while (watch.Elapsed.TotalSeconds < options.SpeedSeconds || seconds < 3)
        {
            cancellationToken.ThrowIfCancellationRequested();
            seconds++;
            for (var i = 0; i + 480 <= noise.Length; i += 480)
            {
                var block = new AudioBlock(noise.AsMemory(i, 480), rate, seconds + i / (double)rate, 0);
                meter.Process(block);
                spectrum.Process(block);
                health.Process(block);
                extractor.Process(block);
            }
            context.Report(watch.Elapsed.TotalSeconds / options.SpeedSeconds, Doing("speed"));
        }
        var speed = seconds / watch.Elapsed.TotalSeconds;
        var usage = ProcessUsage.Read();
        var cpu = Numbers.Median(context.Run.Performance.Select(p => p.CpuPercent));
        return Judge(context, speed, usage.MemoryMegabytes, cpu);
    }

    internal CheckResult Judge(CheckContext context, double speed, double memory, double cpu)
    {
        var verdict = new Verdict();
        if (speed < TooSlow) verdict.Failed(Say("tooSlow"), Why("slowPc"), Do("closePrograms"));
        else if (speed < Comfortable) verdict.Attention(Say("slow", N(speed, "0.0")), Why("slowPc"), Do("closePrograms"));
        if (memory > MuchMemory) verdict.Attention(Say("memory", N(memory)), Why("longSession"), Do("restart"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", N(speed))),
            new Measured().Add("speed", speed, "x").Add("cpu_own", cpu, "%").Add("memory_own", memory, "MB"), verdict.Causes, verdict.Advice);
    }
}

/// <summary>Opens and closes the microphone again and again. What is left behind each time would add up over months of use.</summary>
internal sealed class MemoryCheck(CheckInfo info, EngineCheckOptions options) : EngineCheck(info)
{
    private const int WarmUp = 3;
    /// <summary>Three handles per opening are noise of the runtime (threads, timers); a forgotten device holds more, every time.</summary>
    private const double HandlesPerCycle = 3;
    /// <summary>Two megabytes per opening: a hundred openings would cost 200 MB, about as much as the whole program.</summary>
    private const double MegabytesPerCycle = 2;

    public override async Task<CheckResult> RunAsync(CheckContext context, CancellationToken cancellationToken)
    {
        await context.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        var before = default(ProcessUsage);
        var cycles = Math.Max(2, options.OpenCloseCycles);
        for (var i = 0; i < WarmUp + cycles; i++)
        {
            if (i == WarmUp) before = Settled();
            context.Report(i / (double)(WarmUp + cycles), Doing("openClose", i + 1, WarmUp + cycles));
            await using var microphone = await OpenMicrophone.OpenAsync(context, context.Request.MicrophoneId, new AudioCaptureOptions(), cancellationToken).ConfigureAwait(false);
            var sound = await microphone.WaitForSoundAsync(options.OpenSeconds, cancellationToken).ConfigureAwait(false);
            if (Microphones.Trouble(this, context, microphone.Status, sound) is { } trouble) return trouble;
            await Waiting.UntilAsync(context.Host.Clock, 0.3, null, cancellationToken).ConfigureAwait(false);
        }
        var after = Settled();
        return Judge(context, cycles, after.MemoryMegabytes - before.MemoryMegabytes, after.Handles - before.Handles);
    }

    internal CheckResult Judge(CheckContext context, int cycles, double megabytes, int handles)
    {
        var verdict = new Verdict();
        if (handles > HandlesPerCycle * cycles) verdict.Attention(Say("handles"), Why("soundDriver"), Do("restartSometimes"));
        if (megabytes > MegabytesPerCycle * cycles) verdict.Attention(Say("memory", N(megabytes)), Why("soundDriver"), Do("restartSometimes"));
        return context.Result(this, verdict.Outcome, verdict.Summary(Say("ok", cycles)),
            new Measured().Add("openings", cycles).Add("memory_growth", megabytes, "MB").Add("handle_growth", handles), verdict.Causes, verdict.Advice);
    }

    /// <summary>After collecting what is only waiting to be collected.</summary>
    private static ProcessUsage Settled()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return ProcessUsage.Read();
    }
}
