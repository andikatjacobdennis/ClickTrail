using ClickTrail.Windows;

namespace ClickTrail.Tests.Export;

/// <summary>
/// A large drawn place that a made-up camera looks at: where everything is in each of its pictures is known exactly, so
/// what is found in them can be measured against the truth.
/// </summary>
internal sealed class DrawnWorld
{
    public int W { get; }
    public int H { get; }
    /// <summary>Blue, green and red, one after another.</summary>
    private readonly float[] _px;

    /// <param name="busy">How much there is to see: 1 is a street, 0.2 a nearly empty wall.</param>
    public DrawnWorld(int w, int h, int seed = 1, double busy = 1)
    {
        (W, H, _px) = (w, h, new float[w * h * 3]);
        var r = new Random(seed);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double v = 105 + 60 * DrawnPictures.Rough(x / 170.0, y / 170.0, seed) + 26 * DrawnPictures.Rough(x / 23.0, y / 23.0, seed + 5) - 30 * y / h;
                int o = (y * w + x) * 3;
                (_px[o], _px[o + 1], _px[o + 2]) = ((float)(v * 0.92), (float)v, (float)(v * 1.05));
            }
        });
        int things = (int)(w * (double)h / 9000 * busy);
        for (int i = 0; i < things; i++)
        {
            double cx = r.NextDouble() * w, cy = r.NextDouble() * h, a = 12 + r.NextDouble() * 70, b = 10 + r.NextDouble() * 50, turn = r.NextDouble() * Math.PI;
            var (cr, cg, cb) = (40 + r.Next(190), 40 + r.Next(190), 40 + r.Next(190));
            int kind = r.Next(3);
            double c = Math.Cos(turn), s = Math.Sin(turn), stripe = 6 + r.NextDouble() * 10;
            Paint(cx, cy, Math.Max(a, b) * 1.5, (x, y) =>
            {
                double u = (x - cx) * c + (y - cy) * s, v = (y - cy) * c - (x - cx) * s;
                double edge = kind == 1 ? (1 - Math.Sqrt(u * u / (a * a) + v * v / (b * b))) * Math.Min(a, b) : Math.Min(a - Math.Abs(u), b - Math.Abs(v));
                double dark = kind == 2 && Math.Sin(u / stripe * Math.PI) > 0 ? 0.55 : 1;
                return (Math.Clamp(edge + 0.5, 0, 1), cr * dark, cg * dark, cb * dark);
            });
        }
    }

    /// <summary>Paints something round a place: how much of it covers each pixel, and its red, green and blue.</summary>
    public void Paint(double cx, double cy, double reach, Func<double, double, (double Cover, double R, double G, double B)> thing)
    {
        int x0 = (int)Math.Max(0, cx - reach), x1 = (int)Math.Min(W, cx + reach + 1), y0 = (int)Math.Max(0, cy - reach), y1 = (int)Math.Min(H, cy + reach + 1);
        Parallel.For(y0, Math.Max(y0, y1), y =>
        {
            for (int x = x0; x < x1; x++)
            {
                var (cover, r, g, b) = thing(x + 0.5, y + 0.5);
                if (cover <= 0) continue;
                int o = (y * W + x) * 3;
                float k = (float)Math.Min(1, cover);
                _px[o] += ((float)b - _px[o]) * k; _px[o + 1] += ((float)g - _px[o + 1]) * k; _px[o + 2] += ((float)r - _px[o + 2]) * k;
            }
        });
    }

    /// <summary>What a camera sees: for each pixel, the place in the world that <paramref name="place"/> names, a little averaged as a lens does.</summary>
    /// <param name="noise">Grains, as a spread in steps of 255.</param>
    public byte[] Look(Func<double, double, (double X, double Y)> place, int w, int h, double light = 1, double noise = 0, int seed = 0, int fine = 2)
    {
        var px = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            var grains = new Random(seed * 7919 + y);
            double Grain() => noise <= 0 ? 0 : noise * Math.Sqrt(-2 * Math.Log(1 - grains.NextDouble())) * Math.Cos(2 * Math.PI * grains.NextDouble());
            for (int x = 0; x < w; x++)
            {
                double b = 0, g = 0, r = 0;
                for (int j = 0; j < fine; j++)
                    for (int i = 0; i < fine; i++)
                    {
                        var (u, v) = place(x + (i + 0.5) / fine, y + (j + 0.5) / fine);
                        u = Math.Clamp(u - 0.5, 0, W - 1.001); v = Math.Clamp(v - 0.5, 0, H - 1.001);
                        int iu = (int)u, iv = (int)v, o = (iv * W + iu) * 3, d = W * 3;
                        double fu = u - iu, fv = v - iv, k0 = (1 - fu) * (1 - fv), k1 = fu * (1 - fv), k2 = (1 - fu) * fv, k3 = fu * fv;
                        b += _px[o] * k0 + _px[o + 3] * k1 + _px[o + d] * k2 + _px[o + d + 3] * k3;
                        g += _px[o + 1] * k0 + _px[o + 4] * k1 + _px[o + d + 1] * k2 + _px[o + d + 4] * k3;
                        r += _px[o + 2] * k0 + _px[o + 5] * k1 + _px[o + d + 2] * k2 + _px[o + d + 5] * k3;
                    }
                double n = light / (fine * fine);
                int q = (y * w + x) * 4;
                (px[q], px[q + 1], px[q + 2], px[q + 3]) = (Byte(b * n + Grain()), Byte(g * n + Grain()), Byte(r * n + Grain()), 255);
            }
        });
        return px;
    }

    public byte[] Look(Plane toWorld, int w, int h, double light = 1, double noise = 0, int seed = 0) => Look(toWorld.At, w, h, light, noise, seed);

    private static byte Byte(double v) => (byte)Math.Clamp(v + 0.5, 0, 255);
}
