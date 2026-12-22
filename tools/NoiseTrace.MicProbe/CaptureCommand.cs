using System.Globalization;
using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.MicProbe;

/// <summary>Parsed command line of "micprobe capture".</summary>
internal sealed record CaptureArguments(string? DeviceId, double Seconds, string? WavPath, AudioCaptureOptions Options, bool Loopback = false)
{
    private const double MaxSeconds = 3600;

    public static bool TryParse(ReadOnlySpan<string> args, out CaptureArguments result, out string error)
    {
        string? device = null, wav = null;
        var seconds = 3.0;
        var loopback = false;
        var options = new AudioCaptureOptions();
        result = new CaptureArguments(null, seconds, null, options);
        error = "";
        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            if (name == "--exclusive")
            {
                options = options with { ExclusiveMode = true };
                continue;
            }

            if (name == "--no-raw")
            {
                options = options with { PreferRaw = false };
                continue;
            }

            if (name == "--loopback")
            {
                loopback = true;
                continue;
            }

            if (name is not ("--device" or "--wav" or "--seconds" or "--rate" or "--channel"))
            {
                error = $"Unknown option '{name}'.";
                return false;
            }

            if (++i >= args.Length)
            {
                error = $"{name} needs a value.";
                return false;
            }

            var value = args[i];
            var ok = true;
            switch (name)
            {
                case "--device":
                    device = value;
                    break;
                case "--wav":
                    wav = value;
                    break;
                case "--seconds":
                    ok = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds is > 0 and <= MaxSeconds;
                    break;
                case "--rate":
                    ok = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var rate) && rate is >= 8000 and <= 768000;
                    options = options with { SampleRate = rate };
                    break;
                case "--channel":
                    ok = int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var channel) && channel >= -1;
                    options = options with { Channel = channel };
                    break;
            }

            if (ok) continue;
            error = $"'{value}' is not a valid value for {name}.";
            return false;
        }

        if (loopback && (device is not null || wav is not null || options.ExclusiveMode || options.SampleRate is not null))
        {
            error = "--loopback checks the capture path on the default playback device; it cannot be combined with --device, --wav, --exclusive or --rate.";
            return false;
        }

        result = new CaptureArguments(device, seconds, wav, options, loopback);
        return true;
    }
}

internal static class CaptureCommand
{
    private const double LoopbackToneHz = 1000;
    private const double LoopbackToneAmplitude = 1e-4; // -80 dBFS: inaudible, but exact in the float audio engine

    public static async Task<int> RunAsync(CaptureArguments arguments)
    {
        using var service = new WasapiDeviceService();
        var statistics = new CaptureStatistics(arguments.Seconds);
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        WavWriter? wav = null;
        NoiseTrace.Audio.AudioBlockQueue? queue = null;
        Task? writing = null;
        var finished = false;
        QuietTone? tone = null;
        IAudioSource source;
        if (arguments.Loopback)
        {
            if (LoopbackBackend.DefaultOutput() is not { } output)
            {
                Console.Error.WriteLine("There is no default playback device.");
                return 1;
            }

            Console.WriteLine("LOOPBACK VERIFICATION: the signal is what this PC plays plus a -80 dBFS test tone at 1 kHz, not a microphone.");
            Console.WriteLine("Nothing is stored. Windows stamps loopback packets with their future play time, so the latency is meaningless here.");
            tone = new QuietTone(output, LoopbackToneHz, LoopbackToneAmplitude);
            source = new WasapiAudioSource(new LoopbackBackend(output), null, arguments.Options, null, CaptureTiming.Default);
        }
        else
        {
            source = service.Open(arguments.DeviceId, arguments.Options);
        }

        try
        {
            source.StatusChanged += status =>
                Console.WriteLine($"  [{status.State}{(status.Issue == AudioIssue.None ? "" : ", " + status.Issue)}] {status.Detail}".TrimEnd());
            source.BlockAvailable += statistics.Add;
            if (arguments.WavPath is { } path)
            {
                queue = new NoiseTrace.Audio.AudioBlockQueue(1 << 20);
                var target = queue;
                source.BlockAvailable += (in AudioBlock block) => target.TryEnqueue(block);
                writing = Task.Run(() =>
                {
                    while (true)
                    {
                        var more = target.WaitForData(200);
                        while (target.TryDequeue(out var block))
                        {
                            if (wav is null || wav.SampleRate == block.SampleRate)
                                (wav ??= new WavWriter(path, block.SampleRate, 32)).Write(block.Samples.Span);
                        }

                        if (!more && Volatile.Read(ref finished)) return;
                    }
                });
            }

            Console.WriteLine($"Opening {(arguments.Loopback ? "the default playback device" : arguments.DeviceId ?? "the default device")} ...");
            await source.StartAsync(cancel.Token);
            if (source.Status.State == AudioSourceState.Running)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(arguments.Seconds), cancel.Token);
                }
                catch (OperationCanceledException)
                {
                }
            }

            var status = source.Status;
            var device = source.Device;
            await source.StopAsync();
            Volatile.Write(ref finished, true);
            if (writing is not null) await writing;

            Console.WriteLine();
            Print("Device", device.Name.Length == 0 ? "none" : device.Name);
            Print("Result", $"{status.State}, issue: {status.Issue}{(status.Detail is null ? "" : $" ({status.Detail})")}");
            Print("Format", status.Format?.ToString() ?? "not negotiated");
            Print("RAW active", status.RawModeActive);
            Print("System effects", status.SystemEffectsEnabled);
            Print("Input level", $"{Number(status.EndpointVolume * 100, "0")} % / {Number(status.EndpointVolumeDb, "0.0")} dB, muted: {status.EndpointMuted?.ToString() ?? "unknown"}");
            Print("Latency", $"{Number(status.LatencyMs, "0.0")} ms");
            Print("Glitches", $"{status.Glitches} (reconnects: {status.Reconnects})");
            statistics.Print(Print);
            if (wav is not null)
                Print("WAV", $"{wav.SamplesWritten} samples written to {arguments.WavPath} ({queue!.DroppedSamples} dropped)");
            return statistics.Blocks > 0 ? 0 : 1;
        }
        finally
        {
            await source.DisposeAsync();
            tone?.Dispose();
            Volatile.Write(ref finished, true);
            if (writing is not null) await writing;
            wav?.Dispose();
            queue?.Dispose();
        }
    }

    private static string Number(double? value, string format) =>
        value is { } v ? v.ToString(format, CultureInfo.InvariantCulture) : "unknown";

    private static void Print(string label, object value) => Console.WriteLine($"{label,-17}{value}");
}

/// <summary>Collects statistics on the capture thread into preallocated arrays; everything is computed afterwards.</summary>
internal sealed class CaptureStatistics
{
    private readonly double[] _timestamps;
    private readonly double[] _arrivals;
    private readonly long[] _indices;
    private readonly int[] _counts;
    private double _sumOfSquares;
    private double _sum;
    private long _samples;
    private long _clipped;
    private float _peak;
    private int _estimated;
    private int _silent;
    private int _discontinuities;
    private int _sampleRate;
    private long _allocatedAtStart = -1;
    private long _allocatedAtEnd;

    public CaptureStatistics(double seconds)
    {
        var capacity = (int)Math.Min(4_000_000, seconds * 1000 + 1000); // enough for 1 ms packets
        _timestamps = new double[capacity];
        _arrivals = new double[capacity];
        _indices = new long[capacity];
        _counts = new int[capacity];
    }

    public int Blocks { get; private set; }

    public void Add(in AudioBlock block)
    {
        if (_allocatedAtStart < 0 && Blocks == 10) _allocatedAtStart = GC.GetAllocatedBytesForCurrentThread();
        if (_allocatedAtStart >= 0) _allocatedAtEnd = GC.GetAllocatedBytesForCurrentThread();
        _sampleRate = block.SampleRate;
        if (Blocks < _timestamps.Length)
        {
            _timestamps[Blocks] = block.Timestamp;
            _arrivals[Blocks] = MonotonicClock.Shared.Now;
            _indices[Blocks] = block.SampleIndex;
            _counts[Blocks] = block.Count;
            Blocks++;
        }

        if ((block.Flags & AudioBlockFlags.TimestampEstimated) != 0) _estimated++;
        if ((block.Flags & AudioBlockFlags.Silent) != 0) _silent++;
        if ((block.Flags & AudioBlockFlags.Discontinuity) != 0) _discontinuities++;
        foreach (var x in block.Samples.Span)
        {
            var magnitude = Math.Abs(x);
            if (magnitude > _peak) _peak = magnitude;
            if (magnitude >= 0.9999f) _clipped++; // at most one 16-bit step below full scale
            _sum += x;
            _sumOfSquares += (double)x * x;
        }

        _samples += block.Count;
    }

    public void Print(Action<string, object> print)
    {
        print("Blocks", $"{Blocks} ({_silent} silent, {_discontinuities} discontinuities, {_estimated} with estimated timestamp)");
        if (Blocks < 2) return;

        var sizes = _counts.AsSpan(0, Blocks);
        int min = int.MaxValue, max = 0;
        foreach (var size in sizes)
        {
            min = Math.Min(min, size);
            max = Math.Max(max, size);
        }

        print("Block size", min == max ? $"{min} samples ({1000.0 * min / _sampleRate:0.00} ms)" : $"{min} to {max} samples");
        print("Captured", $"{_samples} samples = {_samples / (double)_sampleRate:0.000} s");
        print("Block interval", Intervals(_timestamps) + " (device timestamps)");
        print("Arrival interval", Intervals(_arrivals) + " (capture thread)");

        // Straight line through (sample index, timestamp): the slope is the true sample rate on our clock, the
        // residual is the timestamp jitter.
        double meanX = 0, meanY = 0;
        for (var i = 0; i < Blocks; i++)
        {
            meanX += _indices[i] / (double)Blocks;
            meanY += (_timestamps[i] - _timestamps[0]) / Blocks;
        }

        double sxx = 0, sxy = 0;
        for (var i = 0; i < Blocks; i++)
        {
            var dx = _indices[i] - meanX;
            sxx += dx * dx;
            sxy += dx * (_timestamps[i] - _timestamps[0] - meanY);
        }

        var slope = sxy / sxx;
        double squares = 0, worst = 0;
        for (var i = 0; i < Blocks; i++)
        {
            var residual = _timestamps[i] - _timestamps[0] - meanY - slope * (_indices[i] - meanX);
            squares += residual * residual;
            worst = Math.Max(worst, Math.Abs(residual));
        }

        print("Timestamp jitter", $"{1e6 * Math.Sqrt(squares / Blocks):0.0} us RMS, {1e6 * worst:0.0} us max, versus sample count");
        print("Measured rate", $"{1.0 / slope:0.0} Hz ({1e6 * (1.0 / slope / _sampleRate - 1):+0;-0;0} ppm; needs a minute or more to be meaningful)");

        var rms = Math.Sqrt(_sumOfSquares / _samples);
        print("RMS", $"{Level(rms * Math.Sqrt(2))} dBFS (full-scale sine = 0)");
        print("Peak", $"{Level(_peak)} dBFS");
        print("DC offset", $"{_sum / _samples:0.000000}");
        print("Clipped samples", _clipped);
        if (_allocatedAtStart >= 0)
            print("Allocations", $"{_allocatedAtEnd - _allocatedAtStart} bytes on the capture thread over {Blocks - 11} blocks");
    }

    private string Intervals(double[] times)
    {
        double sum = 0, max = 0, min = double.MaxValue;
        for (var i = 1; i < Blocks; i++)
        {
            var interval = times[i] - times[i - 1];
            sum += interval;
            max = Math.Max(max, interval);
            min = Math.Min(min, interval);
        }

        return $"mean {1000 * sum / (Blocks - 1):0.000} ms, min {1000 * min:0.000} ms, max {1000 * max:0.000} ms";
    }

    private static string Level(double amplitude) => Db.FromAmplitude(amplitude).ToString("0.0", CultureInfo.InvariantCulture);
}
