namespace NoiseTrace.Evaluation.Locked.Synthesis;

/// <summary>Where a sound comes from as seen from the microphone.</summary>
/// <param name="Distance">Metres.</param>
/// <param name="CaseDb">Loss of high frequencies through the walls of a case, 0 when the source is in the open.</param>
internal sealed record Place(double Distance, double CaseDb = 0)
{
    /// <summary>Everything above this frequency is lost, for sounds from the next room or from outside. 0 = nothing.</summary>
    public double WallHz { get; init; }
}

/// <summary>A room as a box: first reflections from mirrored sources, then an even decay.</summary>
internal sealed record Room(string Name, double Length, double Width, double Height, double Reverberation)
{
    public static Room Study { get; } = new("normal", 3.8, 3.1, 2.5, 0.38);
    public static Room Living { get; } = new("normal", 6.2, 4.4, 2.6, 0.5);
    public static Room Bedroom { get; } = new("dry", 3.6, 3.3, 2.4, 0.22);
    public static Room Empty { get; } = new("reverberant", 5.1, 4.2, 2.8, 0.95);
    public static Room Office { get; } = new("normal", 8.5, 5.6, 2.8, 0.55);

    public float[] Response(Rand r, Place place)
    {
        const int rate = Rate.Audio;
        const double speed = 343;
        var h = new float[(int)(rate * Math.Clamp(Reverberation * 0.75, 0.12, 0.6))];
        double[] size = [Length, Width, Height];
        double[] mic = [Length * r.In(0.3, 0.6), Width * r.In(0.3, 0.6), r.In(0.75, 1.15)];
        var source = new double[3];
        var distance = Math.Min(place.Distance, Math.Min(Length, Width) * 0.6);
        var angle = r.In(0, 2 * Math.PI);
        source[2] = Math.Clamp(mic[2] - distance * r.In(0.1, 0.5), 0.15, Height - 0.15);
        var flat = Math.Sqrt(Math.Max(0.02, distance * distance - Math.Pow(mic[2] - source[2], 2)));
        source[0] = Math.Clamp(mic[0] + flat * Math.Cos(angle), 0.1, Length - 0.1);
        source[1] = Math.Clamp(mic[1] + flat * Math.Sin(angle), 0.1, Width - 0.1);

        var volume = Length * Width * Height;
        var surface = 2 * (Length * Width + Length * Height + Width * Height);
        var absorbing = 0.161 * volume / Reverberation;
        var reflect = Math.Sqrt(Math.Clamp(1 - absorbing / surface, 0.05, 0.98));
        var direct = double.NaN;
        // Reflections lose their high frequencies at every wall, so they are collected by the number of walls.
        var byWalls = Enumerable.Range(0, 5).Select(_ => new float[h.Length]).ToArray();
        for (var nx = -2; nx <= 2; nx++) for (var ny = -2; ny <= 2; ny++) for (var nz = -2; nz <= 2; nz++)
            for (var flip = 0; flip < 8; flip++)
            {
                int[] n = [nx, ny, nz];
                double d2 = 0;
                var walls = 0;
                for (var a = 0; a < 3; a++)
                {
                    var mirrored = (flip >> a & 1) == 1;
                    var at = 2 * n[a] * size[a] + (mirrored ? -source[a] : source[a]);
                    d2 += Math.Pow(at - mic[a], 2);
                    walls += Math.Abs(2 * n[a] - (mirrored ? 1 : 0));
                }
                var d = Math.Max(0.12, Math.Sqrt(d2));
                if (walls == 0) direct = d;
                if (walls > 6) continue;
                Buffers.AddPulse(byWalls[Math.Min(walls, 4)], 40 + d / speed * rate, Math.Pow(reflect, walls) / d);
            }
        Biquad.Slope(9000).Run(byWalls[1]);
        Biquad.Slope(6500).Run(byWalls[2]);
        Biquad.Slope(5000).Run(byWalls[3]);
        Biquad.Slope(3800).Run(byWalls[4]);
        foreach (var part in byWalls) Buffers.AddTo(h, part);

        // Diffuse decay with the energy that statistical room acoustics gives for this distance.
        var tail = r.White(h.Length);
        Biquad.Slope(3500).Run(tail);
        var energy = 0.0;
        for (var i = 0; i < tail.Length; i++)
        {
            var t = i / (double)rate;
            tail[i] *= (float)(Math.Exp(-6.9 * t / Reverberation) * Math.Clamp((t - 0.012) / 0.025, 0, 1));
            energy += tail[i] * (double)tail[i];
        }
        Buffers.AddTo(h, tail, Math.Sqrt(16 * Math.PI / absorbing / Math.Max(energy, 1e-12)) * 0.8);

        if (place.CaseDb > 0)
        {
            Biquad.HighShelf(1800, -place.CaseDb).Run(h);
            Biquad.Peak(r.In(160, 260), 4, r.In(1, 4)).Run(h);
            Biquad.Peak(r.In(320, 620), 4, r.In(-3, 4)).Run(h);
        }
        if (place.WallHz > 0)
        {
            Biquad.LowPass(place.WallHz).Run(h);
            Biquad.Slope(place.WallHz).Run(h);
        }
        return h;
    }
}
