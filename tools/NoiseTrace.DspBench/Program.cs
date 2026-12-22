using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;

// Feeds 10 ms blocks of synthetic audio (pink noise, a harmonic comb and a few clicks) through each analyser as fast as
// possible and reports how much faster than real time it runs, the share of one core it would need live, and how much it
// allocates per second of audio. Run the Release build; a Debug build only shows that the tool works.

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const double audioSeconds = 60;
Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.ProcessArchitecture}, " +
    $"{Environment.ProcessorCount} logical processors, Vector<float> = {System.Numerics.Vector<float>.Count}");
#if DEBUG
Console.WriteLine("Debug build: the numbers below are not representative.");
#endif
Console.WriteLine();
Console.WriteLine($"{"Analyser",-44}{"Rate",8}{"x real time",13}{"% of a core",13}{"bytes/s",10}");

foreach (var rate in new[] { 48000, 96000 })
{
    var signal = Signals.Mix(
        Signals.PinkNoise(rate, audioSeconds, -40, 1),
        Signals.HarmonicComb(rate, audioSeconds, 120, 20, -45),
        Signals.Bursts(rate, audioSeconds, Signals.PeriodicTimes(audioSeconds, 3), 0.002, -20, 2));

    var config = AnalysisConfig.ForSampleRate(rate);
    var extractor = new FeatureExtractor(config, new NullSink());
    Measure($"FeatureExtractor (FFT {config.FftSize})", rate, signal, (block, t) => extractor.Process(block, t));

    foreach (var (size, updates) in new[] { (4096, 30.0), (16384, 30.0), (65536, 60.0) })
    {
        var analyzer = new SpectrumAnalyzer(new SpectrumAnalyzerOptions { FftSize = size, UpdatesPerSecond = updates });
        long version = 0;
        SpectrumFrame live = new(), peak = new();
        Measure($"SpectrumAnalyzer (FFT {size}, {updates} updates/s)", rate, signal, (block, t) =>
        {
            analyzer.Process(block, rate, t);
            analyzer.TryGetLatest(ref version, live, peak);
        });
    }

    var meter = new LevelMeter();
    Measure("LevelMeter", rate, signal, (block, t) => meter.Process(block, rate, t));

    var health = new InputHealthMonitor();
    Measure("InputHealthMonitor", rate, signal, (block, t) => health.Process(block, rate, t));
}

return;

static void Measure(string name, int rate, float[] signal, Action<ReadOnlySpan<float>, double> process)
{
    // The first pass fills buffers and averages and lets the JIT replace its quick first versions of the hot methods.
    var block = rate / 100;
    Pass(0);
    Thread.Sleep(500);

    GC.Collect();
    var allocated = GC.GetAllocatedBytesForCurrentThread();
    var watch = Stopwatch.StartNew();
    Pass(signal.Length / (double)rate);
    watch.Stop();
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

    var seconds = signal.Length / (double)rate;
    var factor = seconds / watch.Elapsed.TotalSeconds;
    Console.WriteLine($"{name,-44}{rate,8}{factor,13:0}{100 / factor,13:0.00}{allocated / seconds,10:0}");

    void Pass(double start)
    {
        for (var i = 0; i + block <= signal.Length; i += block) process(signal.AsSpan(i, block), start + i / (double)rate);
    }
}

internal sealed class NullSink : IFeatureSink
{
    public void OnFrame(FeatureFrame frame, ReadOnlySpan<float> spectrogramDb) { }

    public void OnEnvelope(double time, float broadband, float highBand) { }
}
