using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Storage.Formats;

namespace NoiseTrace.Storage.Tests;

/// <summary>The envelope is stored as one evenly spaced series: element i must describe the time StartTime + i / Rate.</summary>
public sealed class EnvelopeTests
{
    private const double Period = 1 / 250.0;

    /// <summary>Appends values one at a time, as the recording engine does. The value encodes its own time.</summary>
    private static async Task<(EnvelopeSeries Series, SessionManifest Manifest, long FileBytes)> RecordAsync(IEnumerable<double> times, long refused = 0)
    {
        using var library = new TempLibrary();
        await using var recorder = library.Store.BeginSession(Sample.Manifest(), Sample.Config, [], new RecordingOptions());
        var n = 0;
        foreach (var time in times)
        {
            recorder.AppendEnvelope(time, [(float)time], [(float)-time]);
            if (++n % 10000 == 0) Assert.True(((ISessionRecorderDiagnostics)recorder).WaitForDrain(TimeSpan.FromSeconds(20)));
        }
        var manifest = await recorder.CompleteAsync();
        Assert.Equal(new RecorderLoss(0, 0, refused, 0, 0, 0), ((ISessionRecorderDiagnostics)recorder).Loss);
        return (library.Store.Load(manifest.Id).Envelope!, manifest, new FileInfo(library.FileOf(manifest.Id, "envelope.bin")).Length);
    }

    /// <summary>Every stored value sits within <paramref name="tolerance"/> of the time it was measured at. Returns the number of values.</summary>
    private static int AssertPlaced(EnvelopeSeries series, double tolerance)
    {
        var values = 0;
        for (var i = 0; i < series.Count; i++)
        {
            if (float.IsNaN(series.Broadband[i]))
            {
                Assert.True(float.IsNaN(series.HighBand[i]));
                continue;
            }
            values++;
            Assert.Equal(series.Broadband[i], -series.HighBand[i]);
            var placed = series.StartTime + i / series.Rate;
            if (Math.Abs(placed - series.Broadband[i]) > tolerance) Assert.Fail($"The value measured at {series.Broadband[i]:0.0000} s is placed at {placed:0.0000} s");
        }
        return values;
    }

    private static IEnumerable<double> Run(double start, int count, double period = Period) => Enumerable.Range(0, count).Select(i => start + i * period);

    [Fact]
    public async Task Single_values_without_gaps_become_one_dense_series()
    {
        var (series, manifest, bytes) = await RecordAsync(Run(0.006, 5000));
        Assert.Equal(5000, series.Count);
        Assert.Equal(0.006, series.StartTime);
        Assert.Equal(5000, AssertPlaced(series, 1e-5));
        Assert.Equal(0.006 + 5000 * Period, manifest.DurationSeconds, 6);
        Assert.InRange(bytes, 5000 * 8, 5000 * 8.6); // not one record per value
    }

    [Fact]
    public async Task Values_after_a_gap_keep_their_time()
    {
        // Gaps of 3 s, one value, a fraction of a period and 10 minutes; the third run is shorter than one record.
        double[] starts = [0.006, 0, 0, 0, 0];
        starts[1] = starts[0] + 500 * Period + 3;
        starts[2] = starts[1] + 300 * Period + Period;
        starts[3] = starts[2] + 10 * Period + 0.4 * Period;
        starts[4] = starts[3] + 700 * Period + 600;
        int[] counts = [500, 300, 10, 700, 400];
        var (series, manifest, _) = await RecordAsync(starts.Zip(counts).SelectMany(r => Run(r.First, r.Second)));
        Assert.Equal(counts.Sum(), AssertPlaced(series, 2 * Period));
        Assert.Equal(starts[4] + 400 * Period, manifest.DurationSeconds, 6);
        // The lost 3 seconds are "no reading", neither zero nor skipped.
        Assert.Equal(750, series.Broadband.Skip(500).TakeWhile(float.IsNaN).Count());
    }

    [Fact]
    public async Task Many_short_gaps_do_not_add_up()
    {
        // 0.2 s of sound, then 37 ms lost, two thousand times.
        var (series, _, _) = await RecordAsync(Enumerable.Range(0, 2000).SelectMany(k => Run(k * 0.237, 50)));
        Assert.Equal(100_000, AssertPlaced(series, 2 * Period));
    }

    [Theory]
    [InlineData(300e-6)]
    [InlineData(-300e-6)]
    public async Task A_sample_clock_that_runs_fast_or_slow_does_not_shift_the_series(double drift)
    {
        // 20 minutes on a device clock that is 300 ppm off accumulate to 0.36 s.
        var (series, _, bytes) = await RecordAsync(Run(0.1, 300_000, Period * (1 + drift)));
        var kept = AssertPlaced(series, 6 * Period);
        Assert.InRange(kept, 299_800, 300_000); // values that no longer fit the even spacing: below 0.1 %
        Assert.InRange(bytes, 0, 300_000 * 9);
    }

    [Fact]
    public async Task Jittering_time_stamps_lose_nothing()
    {
        var random = new Random(7);
        var (series, _, _) = await RecordAsync(Enumerable.Range(0, 2000).SelectMany(k => Run(1 + k * 0.02 + (random.NextDouble() - 0.5) * 0.006, 5)));
        Assert.Equal(10_000, AssertPlaced(series, 0.008));
        Assert.InRange(series.Count, 10_000, 10_004);
    }

    [Fact]
    public async Task Values_without_a_usable_time_do_not_move_the_others()
    {
        var (series, _, _) = await RecordAsync(Enumerable.Concat([double.NaN, double.PositiveInfinity], Run(2, 1000)), refused: 2);
        Assert.Equal(2, series.StartTime);
        Assert.Equal(1000, AssertPlaced(series, 1e-4));
    }

    [Fact]
    public async Task A_night_of_sleep_between_two_parts_is_kept()
    {
        var (series, _, _) = await RecordAsync(Run(0, 1000).Concat(Run(10 * 3600, 1000)));
        Assert.Equal(2000, AssertPlaced(series, 2 * Period + 0.005)); // the float test values resolve 4 ms at this magnitude
    }

    [Fact]
    public void A_block_that_cannot_be_placed_is_left_out_instead_of_misplaced()
    {
        var path = Path.Combine(Path.GetTempPath(), "noisetrace-envelope-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var file = File.Create(path))
            {
                file.Write(EnvelopeFormat.BuildHeader(250));
                foreach (var start in new[] { 0, 100 * 24 * 3600.0, 1 })
                {
                    var record = new byte[EnvelopeFormat.RecordSize(EnvelopeFormat.ValuesPerRecord)];
                    EnvelopeFormat.Encode(record, start, [1, 2, 3], [4, 5, 6]);
                    RecordStream.Seal(record);
                    file.Write(record);
                }
            }
            var loader = new EnvelopeFormat.Loader();
            Assert.True(RecordStream.Read(path, RecordStream.EnvelopeKind, loader).IsOk);
            var series = loader.Build()!;
            Assert.Equal(253, series.Count); // the block at 1 s is where it belongs
            Assert.Equal([1f, 2, 3], series.Broadband[..3]);
            Assert.Equal([1f, 2, 3], series.Broadband[250..]);
            Assert.Equal(3, loader.SkippedValues);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
