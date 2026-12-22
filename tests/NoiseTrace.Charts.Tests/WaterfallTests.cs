using NoiseTrace.Core.Signal;

namespace NoiseTrace.Charts.Tests;

/// <summary>The scrolling picture against a direct, history-based reference.</summary>
public class WaterfallTests
{
    private const double BinHz = 50;
    private const int Bins = 241;
    private const int Width = 97;
    private const int Height = 61;
    private const double SecondsPerPixel = 0.05;
    private const float Floor = -100;
    private const float Ceiling = -20;
    private static readonly FrequencyAxis Axis = new(FrequencyScale.Logarithmic, 60, 14000);

    /// <summary>What each pixel must show according to the documentation, computed from scratch.</summary>
    private static uint Expected(List<(double Time, float[] Db)> data, List<bool> gapBefore, int column, int row, FrequencyAxis axis)
    {
        var newest = (long)Math.Floor(data[^1].Time / SecondsPerPixel);
        var pixel = newest - Width + 1 + column;
        var members = new List<float[]>();
        var next = -1;
        for (var i = 0; i < data.Count; i++)
        {
            var p = (long)Math.Floor(data[i].Time / SecondsPerPixel);
            if (p == pixel) members.Add(data[i].Db);
            if (p > pixel && next < 0) next = i;
        }

        if (members.Count == 0)
        {
            if (next <= 0 || gapBefore[next]) return 0;
            members.Add(data[next].Db);
        }

        var high = axis.FromUnit(1 - row / (double)Height) / BinHz;
        var low = axis.FromUnit(1 - (row + 1) / (double)Height) / BinHz;
        var best = float.NaN;
        foreach (var db in members)
        {
            var value = float.NaN;
            for (var b = 0; b < Bins; b++)
                if (b >= low && b < high) value = float.IsNaN(value) ? db[b] : Math.Max(value, db[b]);
            var any = Enumerable.Range(0, Bins + 40).Any(b => b >= low && b < high);
            if (!any)
            {
                var centre = (low + high) / 2;
                var k = (int)Math.Floor(centre);
                if (k + 1 < Bins) value = (float)(db[k] + (db[k + 1] - db[k]) * (centre - k));
                else if (k < Bins) value = db[k];
            }

            if (!float.IsNaN(value)) best = float.IsNaN(best) ? value : Math.Max(best, value);
        }

        if (float.IsNaN(best)) return 0;
        var index = (int)Math.Clamp((best - Floor) / (Ceiling - Floor) * 255f, 0f, 255f);
        return Colormap.Get(ColormapKind.Magma)[index];
    }

    private static void AssertPicture(WaterfallImage image, List<(double, float[])> data, List<bool> gaps, FrequencyAxis axis)
    {
        var wrong = 0;
        for (var c = 0; c < Width; c++)
        for (var r = 0; r < Height; r++)
        {
            var expected = Expected(data, gaps, c, r, axis);
            var actual = image.ReadPixel(c, r);
            if (expected == actual) continue;
            // Levels are stored in 0.01 dB steps, so a value next to a colour boundary may land one entry off.
            var map = Colormap.Get(ColormapKind.Magma).Table;
            var e = map.IndexOf(expected);
            if (expected != 0 && actual != 0 && (map[Math.Max(0, e - 1)] == actual || map[Math.Min(255, e + 1)] == actual)) continue;
            wrong++;
        }

        Assert.Equal(0, wrong);
    }

    [Theory]
    [InlineData(0.021)] // several spectra per pixel
    [InlineData(0.05)]
    [InlineData(0.18)] // several pixels per spectrum
    public void Scrolling_picture_matches_the_reference(double hop)
    {
        var random = new Random(4);
        var history = new WaterfallHistory { SlotSeconds = 0 };
        using var image = new WaterfallImage();
        var data = new List<(double, float[])>();
        var gaps = new List<bool>();
        var time = 12.3;
        var steps = (int)(Width * SecondsPerPixel * 2.6 / hop);
        for (var i = 0; i < steps; i++)
        {
            var gap = i == steps * 3 / 4;
            time += gap ? 1.1 : hop;
            var db = new float[Bins];
            for (var b = 0; b < Bins; b++) db[b] = -110 + 100 * random.NextSingle();
            data.Add((time, db));
            gaps.Add(gap);
            var slot = history.Add(db, BinHz, time);
            image.Configure(Width, Height, Axis, BinHz, Bins, SecondsPerPixel, Colormap.Get(ColormapKind.Magma), Floor, Ceiling);
            image.Update(history, slot);
            if (i is 0 or 1 || i % 23 == 0) AssertPicture(image, data, gaps, Axis);
        }

        AssertPicture(image, data, gaps, Axis);

        // Changing the axis re-maps the stored history instead of losing it.
        var zoomed = new FrequencyAxis(FrequencyScale.Linear, 900, 3100);
        image.Configure(Width, Height, zoomed, BinHz, Bins, SecondsPerPixel, Colormap.Get(ColormapKind.Magma), Floor, Ceiling);
        image.Update(history, history.End);
        AssertPicture(image, data, gaps, zoomed);
    }

    [Fact]
    public void Incremental_and_rebuilt_pictures_are_identical_at_high_rates()
    {
        var random = new Random(9);
        var history = new WaterfallHistory { SlotSeconds = Width * SecondsPerPixel / WaterfallHistory.Capacity };
        using var live = new WaterfallImage();
        for (var i = 0; i < 9000; i++)
        {
            var db = new float[Bins];
            for (var b = 0; b < Bins; b++) db[b] = -90 + 60 * random.NextSingle();
            var slot = history.Add(db, BinHz, 5 + i * 0.0011);
            live.Configure(Width, Height, Axis, BinHz, Bins, SecondsPerPixel, Colormap.Get(ColormapKind.Ice), Floor, Ceiling);
            live.Update(history, slot);
        }

        Assert.True(history.End - history.First <= WaterfallHistory.Capacity);
        using var rebuilt = new WaterfallImage();
        rebuilt.Configure(Width, Height, Axis, BinHz, Bins, SecondsPerPixel, Colormap.Get(ColormapKind.Ice), Floor, Ceiling);
        rebuilt.Update(history, history.End);
        Assert.Equal(live.Newest, rebuilt.Newest);
        for (var c = 1; c < Width; c++)
        for (var r = 0; r < Height; r++)
            Assert.Equal(live.ReadPixel(c, r), rebuilt.ReadPixel(c, r));
    }

    [Fact]
    public void Level_codes_round_trip_and_keep_missing_values_missing()
    {
        for (var db = -200f; db < 20; db += 0.37f) Assert.Equal(db, LevelCode.ToDb(LevelCode.FromDb(db)), 0.0051f);
        Assert.True(float.IsNaN(LevelCode.ToDb(LevelCode.FromDb(float.NaN))));
        Assert.Equal(-399.99f, LevelCode.ToDb(LevelCode.FromDb(float.NegativeInfinity)), 0.001f);
    }

    [Fact]
    public void View_follows_the_store_and_survives_a_new_bin_layout()
    {
        var store = new SpectrumStore(64);
        var view = new WaterfallView { Source = store, WindowSeconds = 4, FloorDb = -100, CeilingDb = -20 };
        using (var empty = Draw.ToBitmap(view)) Assert.True(Draw.Colors(empty) > 3); // axes and the empty-state text
        for (var i = 0; i < 100; i++)
        {
            store.Publish(Draw.Spectrum(513, -100, (100, -20)), 46.875, 10 + i * 0.05);
            if (i % 30 == 0) Draw.ToBitmap(view).Dispose();
        }

        using (var picture = Draw.ToBitmap(view))
        {
            var plot = view.Scene.Plot;
            var brightest = Colormap.Get(ColormapKind.Magma).ColorAt(1);
            var y = (int)(plot.Bottom - view.Scene.Axis.ToUnit(100 * 46.875) * plot.Height);
            Assert.True(Draw.Near(picture.GetPixel((int)plot.Right - 5, y), brightest, 3));
        }

        store.Publish(Draw.Spectrum(1025, -60), 23.4375, 15.2);
        Draw.ToBitmap(view).Dispose();
        Assert.Equal(1, view.History.End - view.History.First);
        store.Clear();
        Draw.ToBitmap(view).Dispose();
        Assert.True(view.History.IsEmpty);
    }
}
