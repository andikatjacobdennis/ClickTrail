namespace ClickTrail.Core.Video;

/// <summary>What is heard at a board: a stick of chalk that taps and scratches, a marker that rubs.</summary>
internal static class HandSounds
{
    /// <summary>Chalk that touches the board: a small dry knock with a click on top, gone in a twentieth of a second.</summary>
    public static float[] Tap(int rate)
    {
        int n = (int)(rate * 0.06);
        var samples = new float[n];
        var random = new Random(41);
        var low = Biquad.LowPass(rate, 5200);
        var high = Biquad.HighPass(rate, 900);
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate, end = Math.Min(1, (n - k) / (rate * 0.006));
            double knock = Math.Sin(2 * Math.PI * 410 * t) * Math.Exp(-t * 95) * 0.55 + Math.Sin(2 * Math.PI * 1130 * t) * Math.Exp(-t * 150) * 0.3;
            double grit = high.Next(low.Next(random.NextDouble() * 2 - 1)) * Math.Exp(-t * 190) * 1.5;
            samples[k] = (float)((knock + grit) * Math.Min(1, t / 0.0008) * end);
        }
        return Loud(samples, 2600);
    }

    /// <summary>As loud as it should be at its loudest.</summary>
    private static float[] Loud(float[] samples, float peak)
    {
        float most = samples.Max(Math.Abs), k = most > 0 ? peak / most : 0;
        for (int i = 0; i < samples.Length; i++) samples[i] *= k;
        return samples;
    }

    /// <summary>Chalk that is drawn along: a dry, grainy hiss that comes and goes with the stroke.</summary>
    public static float[] Scratch(int rate) => Rub(rate, 0.19, 2300, 6400, 43, 0.55, 1700);

    /// <summary>A felt marker that rubs over the board: lower and much softer than chalk.</summary>
    public static float[] Marker(int rate) => Rub(rate, 0.19, 700, 2300, 47, 0.25, 1100);

    private static float[] Rub(int rate, double seconds, double from, double to, int seed, double grain, float level)
    {
        int n = (int)(rate * seconds);
        var samples = new float[n];
        var random = new Random(seed);
        var low = Biquad.LowPass(rate, to);
        var high = Biquad.HighPass(rate, from);
        double rough = 1, next = 1;
        int hold = Math.Max(1, (int)(rate * 0.004));
        for (int k = 0; k < n; k++)
        {
            // The grain of the board: how hard it catches changes a few hundred times a second.
            if (k % hold == 0) next = 1 - grain + grain * 2 * random.NextDouble();
            rough += (next - rough) * (6.0 / hold);
            double u = k / (double)n, envelope = Math.Min(1, u / 0.18) * Math.Min(1, (1 - u) / 0.35);
            samples[k] = (float)(high.Next(low.Next(random.NextDouble() * 2 - 1)) * rough * envelope);
        }
        return Loud(samples, level);
    }
}
