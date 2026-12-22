namespace NoiseTrace.Audio.Tests;

public sealed class RateConverterTests
{
    [Theory]
    [InlineData(384000, 192000)]
    [InlineData(352800, 176400)]
    [InlineData(768000, 192000)]
    [InlineData(6000, 12000)]
    [InlineData(4000, 8000)]
    [InlineData(5512, 11024)]
    public void Tones_keep_frequency_level_and_position(int source, int target)
    {
        var hz = source / 10.0;
        var input = new float[source * 2];
        for (var i = 0; i < input.Length; i++) input[i] = 0.5f * (float)Math.Sin(2 * Math.PI * hz * i / source);
        var converter = new RateConverter(source);
        Assert.Equal(target, converter.Rate);
        var output = new List<float>();
        for (var i = 0; i < input.Length; i += 1001) output.AddRange(converter.Process(input.AsSpan(i, Math.Min(1001, input.Length - i)), i + 1001 >= input.Length));
        if (source > target) hz = Math.Min(hz, target / 4.0);
        Assert.InRange(output.Count, target * 2 - 1, target * 2 + 1);
        for (var i = target / 2; i < target; i++) Assert.Equal(0.5 * Math.Sin(2 * Math.PI * source / 10.0 * i / target), output[i], 0.002);
    }

    [Fact]
    public void Frequencies_that_no_longer_fit_disappear_instead_of_folding_back()
    {
        var converter = new RateConverter(384000);
        var output = converter.Process([.. Enumerable.Range(0, 384000).Select(i => 0.5f * MathF.Sin((float)(2 * Math.PI * 120000 * (double)i / 384000 % (2 * Math.PI))))], true);
        Assert.All(output[2000..^2000], x => Assert.InRange(x, -0.0005f, 0.0005f));
    }

    [Fact]
    public void Interpolated_sound_is_empty_above_its_original_range()
    {
        var random = new Random(3);
        var output = new RateConverter(4000).Process([.. Enumerable.Range(0, 40000).Select(_ => (float)(random.NextDouble() - 0.5))], true);
        double Power(double hz)
        {
            double re = 0, im = 0;
            for (var i = 0; i < 65536; i++)
            {
                var (sin, cos) = Math.SinCos(2 * Math.PI * hz * i / 8000);
                var w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / 65536);
                re += w * output[i + 2000] * cos;
                im += w * output[i + 2000] * sin;
            }
            return re * re + im * im;
        }
        var below = Enumerable.Range(0, 40).Average(i => Power(200 + i * 35.3));
        var above = Enumerable.Range(0, 40).Average(i => Power(2300 + i * 35.3));
        Assert.True(10 * Math.Log10(above / below) < -60, $"{10 * Math.Log10(above / below):0} dB");
    }
}
