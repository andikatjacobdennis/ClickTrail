using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Pictures drawn by the tests themselves, with something standing in front of a background, so that it is known for every
/// point how much of it is the subject.
/// </summary>
internal static class DrawnPictures
{
    /// <param name="Pixels">Blue, green, red and 255, a byte each.</param>
    /// <param name="Solid">How much of each point is the subject, 0 to 1.</param>
    public sealed record Drawn(byte[] Pixels, float[] Solid, int W, int H)
    {
        /// <summary>A box round the subject, with this much room on each side (in shares of the picture).</summary>
        public double[] Box(double room = 0.03)
        {
            int left = W, top = H, right = 0, bottom = 0;
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (Solid[y * W + x] > 0.05f) { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
            double x0 = Math.Max(0, left / (double)W - room), y0 = Math.Max(0, top / (double)H - room), x1 = Math.Min(1, (right + 1) / (double)W + room), y1 = Math.Min(1, (bottom + 1) / (double)H + room);
            return new[] { x0, y0, x1 - x0, y1 - y0 };
        }

        public string Save(string path)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, Pixels, W * 4)));
            using var fs = File.Create(path);
            png.Save(fs);
            return path;
        }

        /// <summary>The subject's shape as a picture: white where it is.</summary>
        public string SaveMask(string path)
        {
            var px = new byte[W * H * 4];
            for (int i = 0; i < Solid.Length; i++) { px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = (byte)Math.Round(Solid[i] * 255); px[i * 4 + 3] = 255; }
            return new Drawn(px, Solid, W, H).Save(path);
        }
    }

    /// <summary>Smooth noise, 0 to 1.</summary>
    public static double Noise(double x, double y, int seed)
    {
        double At(int ix, int iy)
        {
            uint n = unchecked((uint)(ix * 374761393 + iy * 668265263 + seed * 1274126177));
            n = unchecked((n ^ n >> 13) * 1274126177);
            return ((n ^ n >> 16) & 0xffff) / 65535.0;
        }
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = x - x0, fy = y - y0;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        return (At(x0, y0) * (1 - fx) + At(x0 + 1, y0) * fx) * (1 - fy) + (At(x0, y0 + 1) * (1 - fx) + At(x0 + 1, y0 + 1) * fx) * fy;
    }

    public static double Rough(double x, double y, int seed) => Noise(x, y, seed) * 0.5 + Noise(x * 2.1, y * 2.1, seed + 1) * 0.3 + Noise(x * 4.3, y * 4.3, seed + 2) * 0.2;

    private static double Ball(double x, double y, double cx, double cy, double rx, double ry) => (Math.Sqrt((x - cx) * (x - cx) / (rx * rx) + (y - cy) * (y - cy) / (ry * ry)) - 1) * Math.Min(rx, ry);

    /// <summary>How far a place is from a thick line between two places.</summary>
    private static double Limb(double x, double y, double ax, double ay, double bx, double by, double r)
    {
        double dx = bx - ax, dy = by - ay, t = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy), 0, 1);
        return Math.Sqrt((x - ax - t * dx) * (x - ax - t * dx) + (y - ay - t * dy) * (y - ay - t * dy)) - r;
    }

    /// <summary>Draws a picture; places are given in a room 16 wide and 9 high.</summary>
    /// <param name="behind">The background's colour (red, green, blue).</param>
    /// <param name="subject">How far a place is outside the subject (below 0: inside), and the subject's colour there.</param>
    /// <param name="soft">How wide its edge is, in points of the picture; 1 is a clean edge.</param>
    public static Drawn Draw(int w, int h, Func<double, double, (double R, double G, double B)> behind, Func<double, double, (double Away, double R, double G, double B)> subject, double soft = 1, double grain = 3, int seed = 5)
    {
        var px = new byte[w * h * 4];
        var solid = new float[w * h];
        double unit = 16.0 / w;
        Parallel.For(0, h, y =>
        {
            var random = new Random(seed * 100_003 + y);
            for (int x = 0; x < w; x++)
            {
                double u = (x + 0.5) * unit, v = (y + 0.5) * unit;
                var (r, g, b) = behind(u, v);
                var (away, sr, sg, sb) = subject(u, v);
                double a = Math.Clamp(0.5 - away / unit / soft, 0, 1);
                double noise() => grain * (random.NextDouble() + random.NextDouble() + random.NextDouble() - 1.5) * 1.15;
                int i = y * w + x;
                solid[i] = (float)a;
                double n = noise();
                px[i * 4] = (byte)Math.Clamp(b + (sb - b) * a + n + noise() * 0.4, 0, 255);
                px[i * 4 + 1] = (byte)Math.Clamp(g + (sg - g) * a + n + noise() * 0.4, 0, 255);
                px[i * 4 + 2] = (byte)Math.Clamp(r + (sr - r) * a + n + noise() * 0.4, 0, 255);
                px[i * 4 + 3] = 255;
            }
        });
        return new Drawn(px, solid, w, h);
    }

    /// <summary>A drawn hiker with a raised arm and a stick, on a mountain under a cloudy sky.</summary>
    public static Drawn Hiker(int w = 1920, int h = 1080) => Draw(w, h, (x, y) =>
    {
        double ridge = 6.1 - 1.9 * Math.Exp(-(x - 11.5) * (x - 11.5) / 9) - 1.1 * Math.Exp(-(x - 3) * (x - 3) / 5) + 0.35 * Rough(x * 1.7, 3, 11);
        if (y > ridge)
        {
            double rock = Rough(x * 2.2, y * 2.2, 21), snow = Math.Clamp((rock - 0.42) * 6 + (ridge + 1.2 - y) * 0.8, 0, 1);
            double shade = 70 + 60 * Rough(x * 5, y * 5, 31);
            return (shade * 0.95 + (228 - shade * 0.95) * snow, shade + (234 - shade) * snow, shade * 1.1 + (244 - shade * 1.1) * snow);
        }
        double cloud = Math.Clamp((Rough(x * 0.55, y * 0.9, 41) - 0.5) * 4, 0, 1) * 0.8;
        double r = 70 + 10 * y, g = 128 + 10 * y, b = 205 + 4 * y;
        return (r + (245 - r) * cloud, g + (246 - g) * cloud, b + (250 - b) * cloud);
    }, Hiking, 1);

    private static (double, double, double, double) Hiking(double x, double y)
    {
        double head = Ball(x, y, 7.2, 2.75, 0.46, 0.55), hat = Ball(x, y, 7.2, 2.42, 0.56, 0.36), body = Limb(x, y, 7.2, 3.95, 7.25, 5.2, 0.72), pack = Ball(x, y, 6.35, 4.35, 0.62, 0.95);
        double armUp = Limb(x, y, 7.7, 3.75, 8.75, 2.35, 0.23), armDown = Limb(x, y, 6.9, 4.1, 6.35, 5.55, 0.22), stick = Limb(x, y, 6.3, 5.0, 5.75, 8.7, 0.06);
        double left = Limb(x, y, 7.05, 5.6, 6.75, 8.6, 0.33), right = Limb(x, y, 7.45, 5.6, 7.95, 8.6, 0.33);
        double fold = 16 * (Rough(x * 6, y * 6, 51) - 0.5);
        var all = new[] { (hat, 182.0, 38.0, 44.0), (head, 222.0, 170.0, 140.0), (armUp, 206.0, 60.0, 40.0), (body, 214.0, 66.0, 42.0), (armDown, 196.0, 56.0, 38.0), (pack, 236.0, 176.0, 40.0), (stick, 96.0, 70.0, 46.0), (left, 44.0, 48.0, 66.0), (right, 38.0, 42.0, 58.0) };
        double away = double.MaxValue;
        (double, double, double) colour = default;
        foreach (var (d, r, g, b) in all) if (d < away) { away = d; colour = (r + fold, g + fold, b + fold); }
        return (away, colour.Item1, colour.Item2, colour.Item3);
    }

    /// <summary>A drawn blue mug with a handle (a hole in the subject), before striped wood.</summary>
    public static Drawn Mug(int w = 1600, int h = 900) => Draw(w, h, (x, y) =>
    {
        double grainy = Rough(x * 0.7, y * 7, 61), board = Math.Abs(y % 1.8 - 0.9) > 0.86 ? 0.55 : 1;
        return ((150 + 60 * grainy) * board, (102 + 48 * grainy) * board, (62 + 34 * grainy) * board);
    }, (x, y) =>
    {
        double cup = Math.Max(Math.Abs(x - 7.6) - 1.5, Math.Abs(y - 4.9) - 1.9), ring = Math.Abs(Ball(x, y, 9.2, 4.8, 1.05, 1.15)) - 0.2;
        double light = 40 * Math.Exp(-(x - 6.9) * (x - 6.9) / 0.12), shade = 30 * (x - 7.6) / 1.5;
        return (Math.Min(cup, ring), 52 + light - shade * 0.5, 96 + light - shade, 168 + light - shade);
    });

    /// <summary>A drawn furry animal: its outline is uneven and soft.</summary>
    public static Drawn Furry(int w = 1600, int h = 900) => Draw(w, h, (x, y) =>
    {
        double leaf = Rough(x * 1.2, y * 1.2, 71);
        return (50 + 50 * leaf, 96 + 70 * leaf, 52 + 30 * leaf);
    }, (x, y) =>
    {
        double head = Ball(x, y, 8, 3.4, 1.35, 1.2), body = Ball(x, y, 8, 6.4, 1.9, 2.6), ear = Math.Min(Ball(x, y, 6.95, 2.35, 0.42, 0.62), Ball(x, y, 9.05, 2.35, 0.42, 0.62));
        double hair = 0.13 * (Noise(Math.Atan2(y - 5, x - 8) * 60, Math.Sqrt((x - 8) * (x - 8) + (y - 5) * (y - 5)) * 1.5, 81) - 0.5), tone = 46 * (Rough(x * 4, y * 9, 91) - 0.5);
        return (Math.Min(Math.Min(head, body), ear) + hair, 214 + tone, 158 + tone, 96 + tone);
    }, soft: 12);

    /// <summary>A drawn figure in the colours of what is behind it.</summary>
    public static Drawn Hidden(int w = 960, int h = 540) => Draw(w, h, (x, y) =>
    {
        double leaf = Rough(x * 1.9, y * 1.9, 101);
        return (60 + 70 * leaf, 90 + 70 * leaf, 50 + 40 * leaf);
    }, (x, y) =>
    {
        double leaf = Rough(x * 1.9 + 7, y * 1.9 + 3, 111);
        return (Ball(x, y, 8, 5, 2, 2.6), 60 + 70 * leaf, 90 + 70 * leaf, 50 + 40 * leaf);
    });
}
