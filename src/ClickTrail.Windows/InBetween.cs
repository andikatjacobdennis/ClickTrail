using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Windows;

/// <summary>
/// Pictures made in between two pictures of a clip, for slow motion: how each part moved from one to the next is found,
/// and both are moved part of the way to meet. Where no movement fits, the two are mixed.
/// </summary>
internal static class InBetween
{
    /// <summary>The size of the parts whose movement is found, in pixels of the small copies.</summary>
    private const int Block = 8;

    /// <param name="share">How far from the first to the second, 0 to 1.</param>
    public static BitmapSource Make(BitmapSource first, BitmapSource second, double share)
    {
        int w = first.PixelWidth, h = first.PixelHeight;
        if (second.PixelWidth != w || second.PixelHeight != h) return share < 0.5 ? first : second;
        var made = Make(Pixels(first), Pixels(second), w, h, share);
        var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, made, w * 4);
        picture.Freeze();
        return picture;
    }

    private static byte[] Pixels(BitmapSource p)
    {
        var px = new byte[p.PixelWidth * p.PixelHeight * 4];
        p.CopyPixels(px, p.PixelWidth * 4, 0);
        return px;
    }

    public static byte[] Make(byte[] a, byte[] b, int w, int h, double share)
    {
        if (share <= 0) return a;
        if (share >= 1) return b;
        // Movement is looked for on small grey copies: first coarsely, then twice as finely.
        int down = Math.Max(1, (int)Math.Round(w / 480.0));
        int sw = w / down, sh = h / down;
        if (sw < Block * 3 || sh < Block * 3) return PixelEffectWork.Mixed(a, b, share);
        var ga = Grey(a, w, h, down, sw, sh);
        var gb = Grey(b, w, h, down, sw, sh);
        var moves = Moves(ga, gb, sw, sh);
        int across = (sw + Block - 1) / Block, rows = (sh + Block - 1) / Block;
        var to = GC.AllocateUninitializedArray<byte>(a.Length);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                // The movement here, smooth from block to block.
                double bx = Math.Clamp((x / (double)down - Block / 2.0) / Block, 0, across - 1.001), by = Math.Clamp((y / (double)down - Block / 2.0) / Block, 0, rows - 1.001);
                int ix = (int)bx, iy = (int)by;
                double fx = bx - ix, fy = by - iy;
                var (p, q, r, s) = (moves[iy * across + ix], moves[iy * across + Math.Min(across - 1, ix + 1)], moves[Math.Min(rows - 1, iy + 1) * across + ix], moves[Math.Min(rows - 1, iy + 1) * across + Math.Min(across - 1, ix + 1)]);
                double Of(double v0, double v1, double v2, double v3) => (v0 * (1 - fx) + v1 * fx) * (1 - fy) + (v2 * (1 - fx) + v3 * fx) * fy;
                double mx = Of(p.X, q.X, r.X, s.X) * down, my = Of(p.Y, q.Y, r.Y, s.Y) * down;
                int i = (y * w + x) * 4;
                Sample(a, w, h, x - mx * share, y - my * share, out double b0, out double g0, out double r0);
                Sample(b, w, h, x + mx * (1 - share), y + my * (1 - share), out double b1, out double g1, out double r1);
                // The two agree where the movement is right; where they do not, a plain mix shows no torn edges.
                double off = Math.Abs(b0 - b1) + Math.Abs(g0 - g1) + Math.Abs(r0 - r1), right = Math.Clamp(1.4 - off / 90, 0, 1);
                double B = b0 + (b1 - b0) * share, G = g0 + (g1 - g0) * share, R = r0 + (r1 - r0) * share;
                if (right < 1)
                {
                    B = B * right + (a[i] + (b[i] - a[i]) * share) * (1 - right);
                    G = G * right + (a[i + 1] + (b[i + 1] - a[i + 1]) * share) * (1 - right);
                    R = R * right + (a[i + 2] + (b[i + 2] - a[i + 2]) * share) * (1 - right);
                }
                to[i] = (byte)(B + 0.5); to[i + 1] = (byte)(G + 0.5); to[i + 2] = (byte)(R + 0.5); to[i + 3] = 255;
            }
        });
        return to;
    }

    private static void Sample(byte[] px, int w, int h, double x, double y, out double b, out double g, out double r)
    {
        x = Math.Clamp(x, 0, w - 1); y = Math.Clamp(y, 0, h - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(w - 1, x0 + 1), y1 = Math.Min(h - 1, y0 + 1);
        double fx = x - x0, fy = y - y0, k0 = (1 - fx) * (1 - fy), k1 = fx * (1 - fy), k2 = (1 - fx) * fy, k3 = fx * fy;
        int p = (y0 * w + x0) * 4, q = (y0 * w + x1) * 4, u = (y1 * w + x0) * 4, v = (y1 * w + x1) * 4;
        b = px[p] * k0 + px[q] * k1 + px[u] * k2 + px[v] * k3;
        g = px[p + 1] * k0 + px[q + 1] * k1 + px[u + 1] * k2 + px[v + 1] * k3;
        r = px[p + 2] * k0 + px[q + 2] * k1 + px[u + 2] * k2 + px[v + 2] * k3;
    }

    /// <summary>A small grey copy: each pixel the mean of a square of the picture's.</summary>
    internal static byte[] Grey(byte[] px, int w, int h, int down, int sw, int sh)
    {
        var grey = new byte[sw * sh];
        Parallel.For(0, sh, y =>
        {
            for (int x = 0; x < sw; x++)
            {
                int sum = 0, n = 0;
                for (int j = y * down; j < Math.Min(h, (y + 1) * down); j++)
                    for (int i = x * down; i < Math.Min(w, (x + 1) * down); i++) { int o = (j * w + i) * 4; sum += px[o + 2] * 77 + px[o + 1] * 150 + px[o] * 29; n++; }
                grey[y * sw + x] = (byte)(sum / Math.Max(1, n) >> 8);
            }
        });
        return grey;
    }

    /// <summary>How each block of the first picture moved to the second, in pixels of the small copies.</summary>
    private static (double X, double Y)[] Moves(byte[] a, byte[] b, int w, int h)
    {
        int across = (w + Block - 1) / Block, rows = (h + Block - 1) / Block;
        // Half the size first, over a wide reach.
        int hw = w / 2, hh = h / 2;
        byte[] Half(byte[] p)
        {
            var s = new byte[hw * hh];
            for (int y = 0; y < hh; y++) for (int x = 0; x < hw; x++) s[y * hw + x] = (byte)((p[2 * y * w + 2 * x] + p[2 * y * w + 2 * x + 1] + p[(2 * y + 1) * w + 2 * x] + p[(2 * y + 1) * w + 2 * x + 1] + 2) >> 2);
            return s;
        }
        var (ha, hb) = (Half(a), Half(b));
        var found = new (int X, int Y)[across * rows];
        Parallel.For(0, rows, by =>
        {
            for (int bx = 0; bx < across; bx++)
            {
                int x0 = bx * Block / 2, y0 = by * Block / 2, best = int.MaxValue;
                (int, int) at = (0, 0);
                const int reach = 14;
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        // Staying put wins when it is as good: flat parts do not wander.
                        int cost = Difference(ha, hb, hw, hh, x0 - 2, y0 - 2, dx, dy, 8, best) + (Math.Abs(dx) + Math.Abs(dy)) * 3;
                        if (cost < best) (best, at) = (cost, (dx, dy));
                    }
                found[by * across + bx] = (at.Item1 * 2, at.Item2 * 2);
            }
        });
        var fine = new (double X, double Y)[across * rows];
        Parallel.For(0, rows, by =>
        {
            for (int bx = 0; bx < across; bx++)
            {
                // What the blocks round it found is tried too: a moving thing moves as one.
                int best = int.MaxValue;
                (int X, int Y) at = (0, 0);
                var tried = new HashSet<(int, int)> { (0, 0) };
                for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++)
                    if (bx + i >= 0 && bx + i < across && by + j >= 0 && by + j < rows) tried.Add(found[(by + j) * across + bx + i]);
                foreach (var (cx, cy) in tried)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int cost = Difference(a, b, w, h, bx * Block - 4, by * Block - 4, cx + dx, cy + dy, 16, best) + (Math.Abs(cx + dx) + Math.Abs(cy + dy)) * 4;
                            if (cost < best) (best, at) = (cost, (cx + dx, cy + dy));
                        }
                fine[by * across + bx] = at;
            }
        });
        // The middle one of each block and its neighbours: a single wrong one is dropped.
        var smooth = new (double X, double Y)[fine.Length];
        for (int by = 0; by < rows; by++)
            for (int bx = 0; bx < across; bx++)
            {
                var near = new List<(double X, double Y)>();
                for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++)
                    if (bx + i >= 0 && bx + i < across && by + j >= 0 && by + j < rows) near.Add(fine[(by + j) * across + bx + i]);
                smooth[by * across + bx] = near.MinBy(p => near.Sum(q => Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y)));
            }
        return smooth;
    }

    private static int Difference(byte[] a, byte[] b, int w, int h, int x0, int y0, int dx, int dy, int size, int enough)
    {
        int sum = 0;
        for (int y = 0; y < size; y++)
        {
            int ya = Math.Clamp(y0 + y, 0, h - 1) * w, yb = Math.Clamp(y0 + y + dy, 0, h - 1) * w;
            for (int x = 0; x < size; x++) sum += Math.Abs(a[ya + Math.Clamp(x0 + x, 0, w - 1)] - b[yb + Math.Clamp(x0 + x + dx, 0, w - 1)]);
            if (sum > enough) return sum;
        }
        return sum;
    }
}
