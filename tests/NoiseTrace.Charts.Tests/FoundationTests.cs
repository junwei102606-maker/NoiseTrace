using NoiseTrace.Core.Signal;

namespace NoiseTrace.Charts.Tests;

public class FoundationTests
{
    [Theory]
    [InlineData(FrequencyScale.Logarithmic, 20, 20000)]
    [InlineData(FrequencyScale.Linear, 0, 24000)]
    [InlineData(FrequencyScale.Logarithmic, 7900, 8600)]
    public void Frequency_axis_round_trips(FrequencyScale scale, double min, double max)
    {
        var axis = new FrequencyAxis(scale, min, max);
        Assert.Equal(0, axis.ToUnit(axis.MinHz), 12);
        Assert.Equal(1, axis.ToUnit(axis.MaxHz), 12);
        for (var u = -0.2; u <= 1.2; u += 0.05)
            if (axis.FromUnit(u) > 0) Assert.Equal(u, axis.ToUnit(axis.FromUnit(u)), 9);
    }

    [Fact]
    public void Logarithmic_axis_places_the_geometric_mean_in_the_middle()
    {
        Assert.Equal(0.5, FrequencyAxis.Audio.ToUnit(Math.Sqrt(20.0 * 20000)), 12);
    }

    [Fact]
    public void Other_axes_round_trip()
    {
        var db = new DbAxis(-120, -10);
        var time = new TimeAxis(1000.5, 1060.5);
        var value = new ValueAxis(-3, 9);
        for (var u = 0.0; u <= 1; u += 0.125)
        {
            Assert.Equal(u, db.ToUnit(db.FromUnit(u)), 9);
            Assert.Equal(u, time.ToUnit(time.FromUnit(u)), 9);
            Assert.Equal(u, value.ToUnit(value.FromUnit(u)), 9);
        }
    }

    [Theory]
    [InlineData(FrequencyScale.Logarithmic)]
    [InlineData(FrequencyScale.Linear)]
    public void Zoom_keeps_the_frequency_under_the_pointer_and_respects_limits(FrequencyScale scale)
    {
        var limits = new FrequencyAxis(scale, 20, 20000);
        var hz = limits.FromUnit(0.4);
        var zoomed = limits.ZoomAt(0.4, 2, limits);
        Assert.Equal(hz, zoomed.FromUnit(0.4), 6);
        Assert.True(zoomed.ToUnit(20000) > 1 && zoomed.ToUnit(20) < 0);

        var back = zoomed.ZoomAt(0.9, 0.01, limits);
        Assert.Equal(limits.MinHz, back.MinHz, 6);
        Assert.Equal(limits.MaxHz, back.MaxHz, 6);

        var panned = zoomed.PanBy(100, limits);
        Assert.Equal(20000, panned.MaxHz, 6);
        var deep = limits;
        for (var i = 0; i < 200; i++) deep = deep.ZoomAt(0.5, 2, limits);
        Assert.True(deep.MaxHz > deep.MinHz);
    }

    [Fact]
    public void Audio_axis_has_the_usual_labels()
    {
        var ticks = new TickList();
        FrequencyAxis.Audio.GetTicks(ticks, 1000);
        var labels = new List<string>();
        for (var i = 0; i < ticks.Count; i++)
            if (ticks[i].Priority >= 2) labels.Add(ticks.LabelOf(i).ToString());
        Assert.Equal(["20", "50", "100", "200", "500", "1k", "2k", "5k", "10k", "20k"], labels);
    }

    [Fact]
    public void Ticks_are_ordered_inside_the_range_and_not_too_many()
    {
        var random = new Random(7);
        var ticks = new TickList();
        for (var round = 0; round < 400; round++)
        {
            var length = random.Next(60, 2000);
            var a = random.NextDouble() * 20000 + 1;
            var b = a + random.NextDouble() * 5000 + 1;
            switch (round % 4)
            {
                case 0: new FrequencyAxis(FrequencyScale.Logarithmic, a / 50, b).GetTicks(ticks, length); break;
                case 1: new FrequencyAxis(FrequencyScale.Linear, a, b).GetTicks(ticks, length); break;
                case 2: new TimeAxis(a, b).GetTicks(ticks, length, (TimeLabelMode)(round / 4 % 3)); break;
                default: new ValueAxis(-a, b).GetTicks(ticks, length); break;
            }

            var labelled = 0;
            for (var i = 0; i < ticks.Count; i++)
            {
                Assert.InRange(ticks[i].Unit, -1e-6, 1 + 1e-6);
                if (i > 0) Assert.True(ticks[i].Value > ticks[i - 1].Value);
                if (ticks[i].IsMajor && ticks.LabelOf(i).Length > 0) labelled++;
            }

            if (round % 4 != 0) Assert.InRange(labelled, 0, length / 30 + 2);
        }
    }

    [Theory]
    [InlineData(10, 5, 2)]
    [InlineData(1, 4, 0.5)]
    [InlineData(0.003, 3, 0.001)]
    [InlineData(700, 8, 100)]
    public void Nice_step_is_the_smallest_tidy_one(double span, int max, double expected) =>
        Assert.Equal(expected, NiceScale.Step(span, max), 9);

    [Theory]
    [InlineData(60, 8, 10)]
    [InlineData(100, 8, 15)]
    [InlineData(3600, 8, 600)]
    public void Time_steps_follow_the_clock(double span, int max, double expected) =>
        Assert.Equal(expected, NiceScale.TimeStep(span, max), 9);

    [Fact]
    public void Axis_labels_never_overlap()
    {
        var random = new Random(3);
        for (var round = 0; round < 200; round++)
        {
            var n = random.Next(1, 40);
            var centers = new float[n];
            var extents = new float[n];
            var priorities = new byte[n];
            for (var i = 0; i < n; i++)
            {
                centers[i] = random.NextSingle() * 800;
                extents[i] = 10 + random.NextSingle() * 60;
                priorities[i] = (byte)random.Next(0, 4);
            }

            var visible = new bool[n];
            var resolved = new float[n];
            var shown = LabelLayout.ResolveAxis(centers, extents, priorities, 0, 800, 6, visible, resolved);
            Assert.Equal(shown, visible.Count(v => v));
            for (var i = 0; i < n; i++)
            {
                if (!visible[i]) continue;
                Assert.True(priorities[i] > 0);
                Assert.InRange(resolved[i] - extents[i] / 2, -0.6f, 800);
                Assert.InRange(resolved[i] + extents[i] / 2, 0, 800.6f);
                for (var j = i + 1; j < n; j++)
                    if (visible[j])
                        Assert.True(MathF.Abs(resolved[i] - resolved[j]) >= (extents[i] + extents[j]) / 2 + 5.99f);
            }
        }
    }

    [Fact]
    public void Placed_labels_stay_inside_and_apart()
    {
        var random = new Random(5);
        var boxes = new LabelBox[20];
        for (var i = 0; i < boxes.Length; i++)
            boxes[i] = new LabelBox
            {
                AnchorX = random.NextSingle() * 600, AnchorY = random.NextSingle() * 300, Width = 90, Height = 16,
                Priority = i,
            };
        var placed = LabelLayout.Place(boxes, 0, 0, 600, 300, 8, 4);
        Assert.InRange(placed, 5, 20);
        Assert.True(boxes[^1].Visible); // highest priority first
        foreach (var a in boxes.Where(b => b.Visible))
        {
            Assert.InRange(a.X, -0.5f, 510.5f);
            Assert.InRange(a.Y, -0.5f, 284.5f);
            Assert.Single(boxes, b => b.Visible && b.X < a.X + a.Width && b.X + b.Width > a.X && b.Y < a.Y + a.Height && b.Y + b.Height > a.Y);
        }
    }

    [Fact]
    public void Decimation_keeps_every_columns_extremes()
    {
        var random = new Random(11);
        var values = new float[50_000];
        for (var i = 0; i < values.Length; i++)
            values[i] = i % 977 < 3 ? float.NaN : (float)(Math.Sin(i * 0.01) + random.NextDouble() * 0.2);
        const double step = 800.0 / 50_000;
        var x = new float[MinMaxDecimator.RequiredCapacity(800)];
        var y = new float[x.Length];
        var n = MinMaxDecimator.Reduce(values, 0, step, x, y);
        Assert.InRange(n, 800, x.Length - 1);

        var min = Enumerable.Repeat(float.PositiveInfinity, 800).ToArray();
        var max = Enumerable.Repeat(float.NegativeInfinity, 800).ToArray();
        for (var i = 0; i < values.Length; i++)
        {
            if (float.IsNaN(values[i])) continue;
            var c = (int)MathF.Floor((float)(i * step));
            min[c] = Math.Min(min[c], values[i]);
            max[c] = Math.Max(max[c], values[i]);
        }

        var gotMin = Enumerable.Repeat(float.PositiveInfinity, 800).ToArray();
        var gotMax = Enumerable.Repeat(float.NegativeInfinity, 800).ToArray();
        for (var i = 0; i < n; i++)
        {
            if (float.IsNaN(y[i])) continue;
            var c = (int)MathF.Floor(x[i]);
            gotMin[c] = Math.Min(gotMin[c], y[i]);
            gotMax[c] = Math.Max(gotMax[c], y[i]);
        }

        Assert.Equal(min, gotMin);
        Assert.Equal(max, gotMax);
    }

    [Fact]
    public void Envelope_matches_a_direct_computation_and_breaks_at_gaps()
    {
        float[] pixels = [0.2f, 0.7f, 1.5f, 2.1f, 2.2f, 2.9f, 5f];
        float[] values = [3, 1, 7, 2, 9, float.NaN, 4];
        var x = new float[40];
        var min = new float[40];
        var max = new float[40];
        var n = MinMaxDecimator.Envelope(pixels, values, x, min, max);
        Assert.Equal(5, n);
        Assert.Equal([0.5f, 1.5f, 2.5f, float.NaN, 5f], x[..n]);
        Assert.Equal([1f, 7f, 2f, float.NaN, 4f], min[..n]);
        Assert.Equal([3f, 7f, 9f, float.NaN, 4f], max[..n]);
    }

    [Fact]
    public void Sequential_colour_maps_get_steadily_lighter()
    {
        foreach (var map in Colormap.All)
        {
            Assert.Equal(Colormap.Size, map.Table.Length);
            foreach (var entry in map.Table) Assert.Equal(0xFFu, entry >> 24);
            if (!map.IsSequential)
            {
                Assert.Equal("turbo", map.Name);
                continue;
            }

            for (var i = 1; i < Colormap.Size; i++)
                Assert.True(Luminance(map[i]) >= Luminance(map[i - 1]) - 0.004, $"{map.Name} {i}");
            Assert.True(Luminance(map[255]) - Luminance(map[0]) > 0.5, map.Name);
        }

        // Relative luminance (Rec. 709 weights), computed independently of the OKLab code that built the tables.
        static double Luminance(uint c) =>
            0.2126 * Linear((c >> 16) & 255) + 0.7152 * Linear((c >> 8) & 255) + 0.0722 * Linear(c & 255);

        static double Linear(uint v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
    }

    [Fact]
    public void Numbers_are_formatted_for_reading()
    {
        Assert.Equal("8.42 kHz", ChartFormat.Hertz(8421));
        Assert.Equal("440 Hz", ChartFormat.Hertz(440));
        Assert.Equal("12.5k", ChartFormat.HertzTick(12500));
        Assert.Equal("\u221241.3 dBFS", ChartFormat.Decibels(-41.28));
        Assert.Equal("\u2014", ChartFormat.Decibels(double.NaN));
        Assert.Equal("0.0", ChartFormat.Number(-0.01, 1));
        Assert.Equal("1:02:03", ChartFormat.Duration(3723));
        Assert.Equal("14:03:20", ChartFormat.Clock(14 * 3600 + 3 * 60 + 20));
    }

    [Fact]
    public void String_tables_have_the_same_keys_and_cover_every_key_used()
    {
        var localizer = ChartStrings.Register(new Core.Localization.JsonLocalizer());
        var en = localizer.Keys("en").Where(k => k.StartsWith("charts.", StringComparison.Ordinal)).Order().ToArray();
        var zh = localizer.Keys("zh-CN").Where(k => k.StartsWith("charts.", StringComparison.Ordinal)).Order().ToArray();
        Assert.Equal(en, zh);
        var used = typeof(ChartStringKeys).GetFields().Select(f => (string)f.GetValue(null)!).Order().ToArray();
        Assert.Equal(used, en);
    }
}
