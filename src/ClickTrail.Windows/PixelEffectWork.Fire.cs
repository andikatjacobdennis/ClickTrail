namespace ClickTrail.Windows;

/// <summary>Flames, worked out from numbers alone: the same at the same moment on every render.</summary>
internal static partial class PixelEffectWork
{
    private static double Hash(int x, int y, int seed)
    {
        uint h = unchecked((uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2246822519u);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215.0;
    }

    /// <summary>Smooth noise from 0 to 1.</summary>
    private static double Cloudy(double x, double y, int seed)
    {
        int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
        double fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        double a = Hash(ix, iy, seed), b = Hash(ix + 1, iy, seed), c = Hash(ix, iy + 1, seed), d = Hash(ix + 1, iy + 1, seed);
        double top = a + (b - a) * fx, low = c + (d - c) * fx;
        return top + (low - top) * fy;
    }

    /// <summary>
    /// Flames that fill a picture from its lower edge: tongues that rise, thin out and break off, from the hottest colour at
    /// their heart to the coolest at their tips. Clear where there is none; made ready to lay over a scene.
    /// </summary>
    /// <param name="t">Seconds, at the pace of the fire.</param>
    /// <param name="tall">How high they reach (1: about the whole picture).</param>
    /// <param name="lean">How far the wind bends them, in half widths at their tips.</param>
    /// <param name="inks">From the hottest to the coolest.</param>
    public static byte[] Flames(int w, int h, double t, double tall, double lean, int seed, (double R, double G, double B)[] inks)
    {
        var made = new byte[w * h * 4];
        // Tongues are as wide as they are for their height, however wide the fire is.
        double across = w / (double)h * 2.4;
        Parallel.For(0, h, y =>
        {
            double v = 1 - (y + 0.5) / h;                                      // 0 at the foot, 1 at the top
            double sway = (Cloudy(v * 1.5 - t * 1.05, 3.7, seed) - 0.5) * 0.5 * v, low = Math.Max(0, 1 - v / 0.24);
            double foot = 0.3 + 0.7 * Math.Sqrt(1 - low * low);
            for (int x = 0; x < w; x++)
            {
                // It stands on a narrower foot, and is widest a little above it.
                double wide = ((x + 0.5) / w * 2 - 1) - sway - lean * v * v, u = wide / foot, off = Math.Abs(u);
                if (off >= 1) continue;
                double px = wide * across / 2;
                // Two layers that rise at different speeds; the finer the grain, the faster it goes.
                double n = 0.52 * Cloudy(px * 2.1 + 9, v * 1.9 - t * 2.0, seed) + 0.27 * Cloudy(px * 4.4 - 5, v * 3.6 - t * 3.6, seed + 1) + 0.14 * Cloudy(px * 9.1, v * 7.0 - t * 6.2, seed + 2) + 0.07 * Cloudy(px * 18, v * 13 - t * 10, seed + 3);
                double reach = tall * (0.5 + 0.72 * Cloudy(px * 2.1 + 31, t * 1.3, seed + 4)) * (1 - Math.Pow(off, 2.2));
                double up = v / Math.Max(0.02, reach);
                double q = 1.02 - up - 0.85 * off * off * (0.55 + v) + (n - 0.5) * (0.95 + 1.35 * Math.Min(1.2, up));
                q -= Math.Max(0, 0.035 - v) * 14;
                // A tongue that reaches the picture's upper edge thins out before it.
                q -= Math.Pow(Math.Max(0, v - 0.76) / 0.24, 2) * 1.5;
                if (q <= 0) continue;
                double alpha = Smooth(q / 0.24) * Smooth((1 - off) / 0.12), heat = Math.Clamp(q * 0.92 - 0.1, 0, 1);
                double at = (1 - Math.Pow(heat, 0.9)) * (inks.Length - 1);
                int i = Math.Min(inks.Length - 2, (int)at);
                double k = at - i;
                int o = (y * w + x) * 4;
                made[o] = (byte)((inks[i].B + (inks[i + 1].B - inks[i].B) * k) * alpha + 0.5);
                made[o + 1] = (byte)((inks[i].G + (inks[i + 1].G - inks[i].G) * k) * alpha + 0.5);
                made[o + 2] = (byte)((inks[i].R + (inks[i + 1].R - inks[i].R) * k) * alpha + 0.5);
                made[o + 3] = (byte)(alpha * 255 + 0.5);
            }
        });
        return made;
    }
}
