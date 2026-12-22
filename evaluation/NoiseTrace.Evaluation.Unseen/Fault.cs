namespace NoiseTrace.Evaluation.Unseen;

/// <summary>
/// Noises a user would complain about. Every one is set by how well it can be heard (<see cref="Ear"/>) at the moments when it is on, and
/// its cause moves it: a power, a speed, a drive at work. Call after <see cref="Pc.Sound"/>, because the audibility depends on what is around.
/// </summary>
internal static class Fault
{
    /// <summary>0 at the lower and 1 at the upper value, straight in between.</summary>
    public static float[] Between(float[] c, double low, double high) => Curve.Map(c, v => Math.Clamp((v - low) / (high - low), 0, 1));

    private static SoundCharacter Pitch(double hz) => hz > 1000 ? SoundCharacter.HighTone : SoundCharacter.LowTone;

    /// <summary>A tone whose strength follows its cause.</summary>
    /// <param name="drive">0..1; the audibility holds where it is above 0.6.</param>
    /// <param name="rangeDb">How much weaker it is at the lowest end of the drive.</param>
    /// <param name="widthHz">Above 0: a squeal, closer to a narrow noise.</param>
    /// <param name="shiftCents">How much lower it is at the lowest end of the drive.</param>
    public static void Whine(Scene s, double hz, double audibility, float[] drive, Rng r, double rangeDb = 28, double widthHz = 0, double shiftCents = 0, bool target = true, Place place = Place.Pc, SoundCharacter? trait = null)
    {
        var level = s.ToneLevel(hz, audibility, drive, place);
        s.Layers.Add(new ToneLayer
        {
            Name = $"whine {hz:0}", Target = target, Place = place, Trait = trait ?? Pitch(hz), JitterCents = r.Range(0.8, 3), JitterSeconds = r.Range(0.2, 1), WidthHz = widthHz, WobbleDb = r.Range(0.5, 1.2), Seed = r.Next(),
            Hz = Curve.Map(drive, d => hz * Math.Pow(2, shiftCents * (d - 1) / 1200)), Db = Curve.Map(drive, d => d < 0.02 ? -120 : level + rangeDb * (d - 1)),
        });
    }

    /// <summary>A row of partials on a common base, strongest where the part resonates.</summary>
    public static void Comb(Scene s, float[] baseHz, int[] orders, double resonance, double slope, double audibility, float[] drive, Rng r, double rangeDb = 25, SoundCharacter? trait = null, double jitterCents = 4)
    {
        var on = drive.Select((d, i) => (d, i)).Where(p => p.d > 0.6).Select(p => baseHz[p.i]).ToArray();
        var usual = Curve.Quantile(on, 0.5);
        var weights = orders.Select(o => -slope * Math.Abs(Math.Log2(usual * o / resonance)) + r.Range(-3, 0)).ToArray();
        var most = weights.Max();
        for (var k = 0; k < orders.Length; k++)
        {
            int order = orders[k];
            double w = weights[k] - most, hz = usual * order;
            var level = s.ToneLevel(hz, audibility, drive) + w;
            s.Layers.Add(new ToneLayer
            {
                Name = $"comb {hz:0}", Target = true, Place = Place.Pc, Trait = trait ?? Pitch(hz), JitterCents = jitterCents, WobbleDb = 0.9, Seed = r.Next(),
                Hz = Curve.Map(baseHz, h => float.IsNaN((float)h) ? usual * order : h * order), Db = Curve.Map(drive, d => d < 0.02 ? -120 : level + rangeDb * (d - 1)),
            });
        }
    }

    /// <summary>A tone locked to a speed: a blade or shaft tone that stands out, strongest where something resonates.</summary>
    public static void Howl(Scene s, float[] rpm, double order, double audibility, Rng r, double resonance = 0, double q = 6, double exponent = 45, bool target = true, SoundCharacter? trait = null)
    {
        double Resonant(double hz) => resonance <= 0 ? 0 : -10 * Math.Log10(1 + q * q * Math.Pow(hz / resonance - resonance / hz, 2));
        var top = Curve.Quantile(rpm, 0.95);
        var strongest = resonance > 0 ? Math.Clamp(resonance / order * 60, Curve.Quantile(rpm, 0.05), top) : top;
        var when = Curve.Map(rpm, v => v > 200 && Math.Abs(v / strongest - 1) < 0.1 ? 1 : 0);
        var hz = strongest / 60 * order;
        var level = s.ToneLevel(hz, audibility, when) - Resonant(hz);
        s.Layers.Add(new ToneLayer
        {
            Name = $"howl order {order:0.#}", Target = target, Place = Place.Pc, Trait = trait ?? Pitch(hz), JitterCents = 2.5, WobbleDb = 1, Seed = r.Next(),
            Hz = Curve.Map(rpm, v => v / 60 * order), Db = Curve.Map(rpm, v => v < 200 ? -120 : level + exponent * Math.Log10(v / strongest) + Resonant(v / 60 * order)),
        });
    }

    /// <summary>
    /// Clicks at a rate that may change over time: one or more per turn of a fan, or the retries of a drive. Weak ones fall out now and then.
    /// </summary>
    /// <param name="rate">Clicks per second.</param>
    /// <param name="drive">Louder and softer with its cause; null = always the same.</param>
    public static void Ticks(Scene s, string name, float[] rate, double audibility, Grain grain, Rng r, float[]? drive = null, double uneven = 0.02, double spread = 1.6, double missing = 0.02, double rangeDb = 24, bool target = true, Place place = Place.Pc, SoundCharacter trait = SoundCharacter.RegularClicks, double[]? pattern = null)
    {
        var seed = r.Next();
        var when = drive ?? Curve.Map(rate, v => v > 0.05 ? 1 : 0);
        var level = s.ClickLevel(grain, seed, audibility, when);
        var events = new List<(double, double)>();
        double phase = r.Unit();
        var count = 0;
        const double dt = 0.0005;
        for (double t = 0; t < s.Seconds; t += dt)
        {
            var now = Curve.At(rate, t);
            phase += now * dt;
            if (phase < 1) continue;
            phase -= 1;
            count++;
            if (r.Chance(missing)) continue;
            var d = drive is null ? 1 : Curve.At(drive, t);
            if (d < 0.03) continue;
            events.Add((t + uneven * r.Gauss() / now, level + spread * r.Gauss() + rangeDb * (Math.Min(d, 1) - 1) + (pattern is null ? 0 : pattern[count % pattern.Length])));
        }
        s.Layers.Add(new ClickLayer { Name = name, Target = target, Place = place, Trait = trait, Grain = grain, Events = events, Seed = seed });
    }

    /// <summary>A click at every given moment, for example whenever a drive has to start again.</summary>
    public static void Knocks(Scene s, string name, IEnumerable<double> times, double audibility, Grain grain, Rng r, SoundCharacter trait, float[]? when = null, double spread = 2, Place place = Place.Pc, bool target = true)
    {
        var seed = r.Next();
        var level = s.ClickLevel(grain, seed, audibility, when);
        s.Layers.Add(new ClickLayer { Name = name, Target = target, Place = place, Trait = trait, Grain = grain, Seed = seed, Events = [.. times.Where(t => t > 0 && t < s.Seconds).Select(t => (t, level + spread * r.Gauss()))] });
    }

    // Contacts and small parts, each with its own ring.
    public static Grain Blade(Rng r) => new(r.Range(2200, 3800), 1.5, -2, (r.Around(1350, 0.25), 2.6, -3), (r.Around(3100, 0.25), 1.6, -4));
    public static Grain Bearing(Rng r) => new(r.Range(1200, 2200), 2.5, -1, (r.Around(520, 0.25), 4.5, -4), (r.Around(1700, 0.2), 2.2, -5));
    public static Grain Cable(Rng r) => new(r.Range(3500, 5600), 1, 0, (r.Around(2300, 0.2), 2, -3));
    public static Grain Head(Rng r) => new(1500, 2.2, -2, (r.Around(420, 0.2), 6.5, -1), (r.Around(1150, 0.2), 3.5, -3), (r.Around(2700, 0.2), 2, -6));
}
