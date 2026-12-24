using ClickTrail.Windows;

namespace ClickTrail.Tests.Export;

/// <summary>
/// A drawn town under a sky, larger than what a camera sees of it at once. For every place it is known whether it is sky,
/// and what stands behind the things that stand in it.
/// </summary>
internal sealed class DrawnTown
{
    public const int W = 2400, H = 1350;
    /// <summary>Where the town ends and the sky begins, between the houses.</summary>
    private const double Horizon = 800;

    public DrawnWorld World { get; } = new(W, H, 5, 0);
    /// <summary>How much of each place is sky, 0 to 1.</summary>
    public float[] Sky { get; } = new float[W * H];

    public delegate (double R, double G, double B) Paint(double x, double y);

    /// <param name="white">The sky is evenly white, as on a dull day.</param>
    public DrawnTown(bool white = false)
    {
        Array.Fill(Sky, 1f);
        World.Paint(W / 2.0, H / 2.0, W, (x, y) =>
        {
            double k = Math.Clamp(y / Horizon, 0, 1), cloud = Math.Clamp((DrawnPictures.Rough(x / 260, y / 90, 8) - 0.52) * 4, 0, 1) * 0.75;
            var (r, g, b) = white ? (222 + 10 * k, 226 + 9 * k, 232 + 6 * k) : (66 + 128 * k, 122 + 88 * k, 204 + 34 * k);
            if (!white) (r, g, b) = (r + (250 - r) * cloud, g + (250 - g) * cloud, b + (252 - b) * cloud);
            return (1, r, g, b);
        });
        double Rough(double x, double y, double size, int seed) => DrawnPictures.Rough(x / size, y / size, seed) - 0.5;
        // Hills far away, then the ground.
        Fill((x, y) => y - (Horizon - 60 - 46 * Math.Sin(x / 310) - 30 * Math.Sin(x / 131 + 2)), (x, y) => (112 + 40 * Rough(x, y, 30, 3), 140 + 40 * Rough(x, y, 30, 3), 128 + 26 * Rough(x, y, 30, 3)));
        Fill((x, y) => y - 1010, (x, y) =>
        {
            double v = 118 + 46 * Rough(x, y, 9, 6) + 30 * Rough(x, y, 60, 7);
            bool joint = Math.Abs((y - 1010) % 58) < 2.5 || Math.Abs((x + Math.Floor((y - 1010) / 58) * 61) % 122) < 2.5;
            return joint ? (v * 0.7, v * 0.68, v * 0.66) : (v * 1.04, v, v * 0.94);
        });
        // Houses in a row, each with its own colour, windows and roof.
        var random = new Random(12);
        double left = -40;
        for (int i = 0; left < W; i++)
        {
            double wide = 210 + random.Next(150), top = 520 + random.Next(170), roof = i % 3 == 1 ? 0 : 70 + random.Next(60);
            var (cr, cg, cb) = new[] { (196.0, 118.0, 88.0), (214.0, 196.0, 160.0), (150.0, 166.0, 178.0), (186.0, 150.0, 110.0), (120.0, 138.0, 116.0) }[i % 5];
            double x0 = left, x1 = left + wide, mid = (x0 + x1) / 2;
            int own = i;
            if (roof > 0) Fill((x, y) => Math.Min(top - y + 1, (y - (top - roof) - Math.Abs(x - mid) * roof / (wide / 2 + 14)) * 0.8), (x, y) => { double t = 26 * Rough(x, y * 3, 18, 40 + own); return (118 + t - 14 * ((int)(y / 12) % 2), 66 + t, 58 + t); });
            Fill((x, y) => Math.Min(Math.Min(x - x0, x1 - x), Math.Min(y - top, 1012 - y)), (x, y) =>
            {
                double t = 24 * Rough(x, y, 16, 20 + own) + ((int)((y - top) / 11) % 2 == 0 ? 6 : -4), across = (x - x0 - 26) % 74, down = (y - top - 34) % 92;
                bool window = across is > 0 and < 44 && down is > 0 and < 60 && x < x1 - 26 && y < 1012 - 70;
                if (!window) return (cr + t, cg + t, cb + t);
                bool bar = Math.Abs(across - 22) < 2 || Math.Abs(down - 30) < 2 || across < 3 || across > 41 || down < 3 || down > 57;
                double shine = 40 * Rough(x + y, y, 40, 60 + own);
                return bar ? (236, 234, 226) : (70 + shine, 92 + shine, 112 + shine);
            });
            left += wide + (i % 4 == 2 ? 70 : 6);
        }
        // Trees in front.
        foreach (double at in new[] { 330.0, 1010, 1730, 2210 })
        {
            Fill((x, y) => Math.Min(9 - Math.Abs(x - at) + (y - 900) * 0.02, Math.Min(y - 760, 1040 - y)), (x, y) => { double t = 40 * Rough(x * 3, y, 14, 71); return (92 + t, 70 + t, 52 + t); }, at, 900, 160);
            for (int k = 0; k < 14; k++)
            {
                double cx = at + (random.NextDouble() - 0.5) * 150, cy = 690 + (random.NextDouble() - 0.5) * 150, r = 36 + random.Next(26);
                Fill((x, y) => r - Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) + 26 * Rough(x, y, 13, 80), (x, y) => { double t = 74 * Rough(x, y, 9, 90) - (y - 690) * 0.12; return (74 + t, 116 + t, 56 + t * 0.7); }, cx, cy, r + 20);
            }
        }
    }

    /// <summary>Paints everything that is inside (above 0, in pixels from the edge).</summary>
    public void Fill(Func<double, double, double> inside, Paint colour, double? cx = null, double? cy = null, double reach = W)
    {
        World.Paint(cx ?? W / 2.0, cy ?? H / 2.0, reach, (x, y) =>
        {
            double cover = Math.Clamp(inside(x, y) + 0.5, 0, 1);
            if (cover <= 0) return (0, 0, 0, 0);
            Sky[(int)y * W + (int)x] *= (float)(1 - cover);
            var (r, g, b) = colour(x, y);
            return (cover, r, g, b);
        });
    }

    /// <summary>A sign on a post, standing on the pavement at a place.</summary>
    public void Sign(double at, double top = 700)
    {
        Fill((x, y) => Math.Min(6 - Math.Abs(x - at), Math.Min(y - top, 1060 - y)), (_, _) => (62, 66, 74), at, 880, 260);
        Fill((x, y) => 46 - Math.Sqrt((x - at) * (x - at) + (y - top) * (y - top)), (x, y) => Math.Sqrt((x - at) * (x - at) + (y - top) * (y - top)) > 34 ? (206, 40, 44) : Math.Abs(y - top) < 9 ? (206, 40, 44) : (244, 244, 240), at, top, 60);
    }

    /// <summary>What a camera sees, and how much of each of its pixels is sky.</summary>
    /// <param name="seen">From a place in the world's middle (in widths of the camera's picture) to the camera's picture.</param>
    public (byte[] Pixels, float[] Sky) Look(Shift seen, int w, int h, double light = 1, double noise = 0, int seed = 0, double middle = 0.5, Lens lens = default)
    {
        var place = Place(seen, w, h, middle, lens);
        var sky = new float[w * h];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double sum = 0;
                for (int k = 0; k < 4; k++) { var (u, v) = place(x + 0.25 + 0.5 * (k & 1), y + 0.25 + 0.5 * (k >> 1)); sum += Sky[Math.Clamp((int)v, 0, H - 1) * W + Math.Clamp((int)u, 0, W - 1)]; }
                sky[y * w + x] = (float)(sum / 4);
            }
        });
        return (World.Look(place, w, h, light, noise, seed), sky);
    }

    /// <summary>For each place of the camera's picture where it is in the world.</summary>
    public static Func<double, double, (double X, double Y)> Place(Shift seen, int w, int h, double middle = 0.5, Lens lens = default)
    {
        var back = seen.Back();
        double shape = h / (double)w;
        return (x, y) =>
        {
            var (a, b) = lens.Straightened(x / w - 0.5, (y - h / 2.0) / w, shape);
            (a, b) = back.At(a, b);
            return (W * middle + a * w, H * 0.575 + b * w);
        };
    }

    /// <summary>Where a place of the world is in the camera's picture, in pixels.</summary>
    public static (double X, double Y) Seen(Shift seen, double x, double y, int w, int h, double middle = 0.5, Lens lens = default)
    {
        var (a, b) = seen.At((x - W * middle) / w, (y - H * 0.575) / w);
        (a, b) = lens.Filmed(a, b, h / (double)w);
        return (a * w + w / 2.0, b * w + h / 2.0);
    }
}
