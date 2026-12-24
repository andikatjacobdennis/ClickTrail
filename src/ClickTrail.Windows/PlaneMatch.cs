namespace ClickTrail.Windows;

/// <summary>
/// How a flat thing in one picture lies in another: it may be moved, turned, larger or smaller, and tilted away. Places
/// are in pixels, 0 at the corner of the first one (so the middle of the first pixel is at 0.5).
/// </summary>
internal readonly record struct Plane(double A, double B, double C, double D, double E, double F, double G, double H)
{
    public static readonly Plane Same = new(1, 0, 0, 0, 1, 0, 0, 0);

    public static Plane Moved(double x, double y) => new(1, 0, x, 0, 1, y, 0, 0);

    /// <summary>Turned (in radians) and scaled about a place, then moved.</summary>
    public static Plane Turned(double scale, double angle, double x, double y, double cx = 0, double cy = 0)
    {
        double c = scale * Math.Cos(angle), s = scale * Math.Sin(angle);
        return new(c, -s, cx - c * cx + s * cy + x, s, c, cy - s * cx - c * cy + y, 0, 0);
    }

    public (double X, double Y) At(double x, double y)
    {
        double d = G * x + H * y + 1;
        return ((A * x + B * y + C) / d, (D * x + E * y + F) / d);
    }

    /// <summary>False for a place that would be behind the camera.</summary>
    public bool Before(double x, double y) => G * x + H * y + 1 > 1e-6;

    /// <summary>This one first, then another.</summary>
    public Plane Then(Plane n)
    {
        double i = n.G * C + n.H * F + 1;
        if (Math.Abs(i) < 1e-12) i = 1e-12;
        return new((n.A * A + n.B * D + n.C * G) / i, (n.A * B + n.B * E + n.C * H) / i, (n.A * C + n.B * F + n.C) / i,
            (n.D * A + n.E * D + n.F * G) / i, (n.D * B + n.E * E + n.F * H) / i, (n.D * C + n.E * F + n.F) / i,
            (n.G * A + n.H * D + G) / i, (n.G * B + n.H * E + H) / i);
    }

    /// <summary>The way back.</summary>
    public Plane Back()
    {
        double i = A * E - B * D;
        if (Math.Abs(i) < 1e-12) i = i < 0 ? -1e-12 : 1e-12;
        return new((E - F * H) / i, (C * H - B) / i, (B * F - C * E) / i, (F * G - D) / i, (A - C * G) / i, (C * D - A * F) / i, (D * H - E * G) / i, (B * G - A * H) / i);
    }

    /// <summary>The same in pictures <paramref name="k"/> times as large.</summary>
    public Plane Scaled(double k) => new(A, B, C * k, D, E, F * k, G / k, H / k);

    public bool Real => double.IsFinite(A + B + C + D + E + F + G + H);

    /// <summary>The plane that takes four places to four others (each in order round it).</summary>
    public static Plane? Of(IReadOnlyList<(double X, double Y)> from, IReadOnlyList<(double X, double Y)> to)
    {
        var m = new double[8, 9];
        for (int k = 0; k < 4; k++)
        {
            var ((x, y), (u, v)) = (from[k], to[k]);
            double[] one = { x, y, 1, 0, 0, 0, -u * x, -u * y, u }, two = { 0, 0, 0, x, y, 1, -v * x, -v * y, v };
            for (int c = 0; c < 9; c++) (m[2 * k, c], m[2 * k + 1, c]) = (one[c], two[c]);
        }
        for (int c = 0; c < 8; c++)
        {
            int p = c;
            for (int r = c + 1; r < 8; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[p, c])) p = r;
            if (Math.Abs(m[p, c]) < 1e-12) return null;
            if (p != c) for (int k = c; k < 9; k++) (m[p, k], m[c, k]) = (m[c, k], m[p, k]);
            for (int r = 0; r < 8; r++)
            {
                if (r == c || m[r, c] == 0) continue;
                double f = m[r, c] / m[c, c];
                for (int k = c; k < 9; k++) m[r, k] -= f * m[c, k];
            }
        }
        return new(m[0, 8] / m[0, 0], m[1, 8] / m[1, 1], m[2, 8] / m[2, 2], m[3, 8] / m[3, 3], m[4, 8] / m[4, 4], m[5, 8] / m[5, 5], m[6, 8] / m[6, 6], m[7, 8] / m[7, 7]);
    }
}

/// <summary>What a flat thing may do from one picture to the next: only move; also turn and grow; also slant; also tilt.</summary>
internal enum PlaneMoves { Moves = 2, Turns = 4, Slants = 6, Tilts = 8 }

/// <summary>A picture in greys (0 to 255), a little softened, with smaller copies of itself: large movements are found in the small ones first.</summary>
internal sealed class GreyPicture
{
    internal sealed class Level(float[] light, int w, int h)
    {
        public readonly float[] Light = light;
        public readonly int W = w, H = h;
        private float[]? _across, _down;

        /// <summary>How much lighter it gets from left to right, and from top to bottom, a pixel.</summary>
        public (float[] Across, float[] Down) Slopes()
        {
            if (_down is null)
            {
                var (across, down) = (new float[Light.Length], new float[Light.Length]);
                for (int y = 0; y < H; y++)
                {
                    int up = Math.Max(0, y - 1) * W, low = Math.Min(H - 1, y + 1) * W, row = y * W;
                    for (int x = 0; x < W; x++)
                    {
                        across[row + x] = (Light[row + Math.Min(W - 1, x + 1)] - Light[row + Math.Max(0, x - 1)]) * 0.5f;
                        down[row + x] = (Light[low + x] - Light[up + x]) * 0.5f;
                    }
                }
                (_across, _down) = (across, down);
            }
            return (_across!, _down);
        }
    }

    /// <summary>The picture itself, then each half as large as the one before.</summary>
    public IReadOnlyList<Level> Levels { get; }
    public int W => Levels[0].W;
    public int H => Levels[0].H;

    private GreyPicture(List<Level> levels) => Levels = levels;

    /// <param name="pixels">Blue, green, red and a fourth byte for each pixel.</param>
    public static GreyPicture Of(byte[] pixels, int w, int h)
    {
        var light = new float[w * h];
        for (int i = 0, o = 0; i < light.Length; i++, o += 4) light[i] = pixels[o] * 0.114f + pixels[o + 1] * 0.587f + pixels[o + 2] * 0.299f;
        return Of(light, w, h);
    }

    public static GreyPicture Of(float[] light, int w, int h)
    {
        var levels = new List<Level> { new(Soft(light, w, h), w, h) };
        while (levels.Count < 6 && Math.Min(levels[^1].W, levels[^1].H) >= 32) levels.Add(Half(levels[^1]));
        return new GreyPicture(levels);
    }

    /// <summary>Each pixel mixed with those beside it, so that grains count less.</summary>
    private static float[] Soft(float[] from, int w, int h)
    {
        var across = new float[from.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0, row = y * w; x < w; x++) across[row + x] = (from[row + Math.Max(0, x - 1)] + 2 * from[row + x] + from[row + Math.Min(w - 1, x + 1)]) * 0.25f;
        var made = new float[from.Length];
        for (int y = 0; y < h; y++)
        {
            int up = Math.Max(0, y - 1) * w, low = Math.Min(h - 1, y + 1) * w, row = y * w;
            for (int x = 0; x < w; x++) made[row + x] = (across[up + x] + 2 * across[row + x] + across[low + x]) * 0.25f;
        }
        return made;
    }

    private static Level Half(Level of)
    {
        // Each new pixel is the middle of four, with a little of those round them.
        int w = of.W / 2, h = of.H / 2;
        var across = new float[w * of.H];
        for (int y = 0; y < of.H; y++)
            for (int x = 0, row = y * of.W; x < w; x++)
                across[y * w + x] = (of.Light[row + Math.Max(0, 2 * x - 1)] + 3 * (of.Light[row + 2 * x] + of.Light[row + 2 * x + 1]) + of.Light[row + Math.Min(of.W - 1, 2 * x + 2)]) * 0.125f;
        var made = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int a = Math.Max(0, 2 * y - 1) * w, b = 2 * y * w, c = (2 * y + 1) * w, d = Math.Min(of.H - 1, 2 * y + 2) * w;
            for (int x = 0; x < w; x++) made[y * w + x] = (across[a + x] + 3 * (across[b + x] + across[c + x]) + across[d + x]) * 0.125f;
        }
        return new Level(made, w, h);
    }

    /// <summary>The grey at a place of a level, between its pixels.</summary>
    internal static float Sample(float[] px, int w, int h, double x, double y)
    {
        x = Math.Clamp(x - 0.5, 0, w - 1.001);
        y = Math.Clamp(y - 0.5, 0, h - 1.001);
        int ix = (int)x, iy = (int)y, i = iy * w + ix;
        float fx = (float)(x - ix), fy = (float)(y - iy);
        return (px[i] * (1 - fx) + px[i + 1] * fx) * (1 - fy) + (px[i + w] * (1 - fx) + px[i + w + 1] * fx) * fy;
    }
}

/// <summary>
/// Lays one picture (or a part of it) over another so that the two agree, to a small part of a pixel: from a guess, first
/// in small copies and then in the pictures themselves, step by step to where the differences are least. What does not go
/// along (something that passes in front) loses its say, and a picture that is lighter or darker as a whole is no matter.
/// </summary>
internal sealed class PlaneMatch
{
    /// <summary>What was found.</summary>
    /// <param name="Plane">Where places of the first picture are in the second.</param>
    /// <param name="Like">How alike the two are there: 1 the same, 0 nothing in common.</param>
    /// <param name="Kept">The share of the points that agree.</param>
    /// <param name="Inside">The share of the points that lie inside the second picture.</param>
    /// <param name="Gain">The second picture's light for the first one's, with <paramref name="Lift"/> added.</param>
    /// <param name="Off">How far off the points that agree still are, in greys.</param>
    public readonly record struct Found(Plane Plane, double Like, double Kept, double Inside, double Gain, double Lift, double Off);

    private sealed record Points(float[] X, float[] Y, float[] Light, float[] Across, float[] Down)
    {
        public int Count => X.Length;
        /// <summary>
        /// How much a difference at each point says: a sharp edge that lies a tenth of a pixel aside differs by many greys,
        /// and is right all the same.
        /// </summary>
        public readonly float[] Trust = Across.Zip(Down, (a, d) => 1 / MathF.Sqrt(1 + 0.0225f * (a * a + d * d))).ToArray();
        /// <summary>How much each point says about where the picture lies: an edge much, a plain place with a little grain next to nothing.</summary>
        public readonly float[] Says = Across.Zip(Down, (a, d) => (a * a + d * d) / (1 + 0.0225f * (a * a + d * d)) + 0.01f).ToArray();
    }

    private readonly List<Points> _levels = new();
    /// <summary>Its middle and half its size, in pixels of the picture: numbers near 1 are kinder to work with.</summary>
    private readonly double _cx, _cy, _size;

    private PlaneMatch(double cx, double cy, double size) => (_cx, _cy, _size) = (cx, cy, size);

    /// <summary>What to look for: points of a picture that have something to hold on to. Null for a plain area.</summary>
    /// <param name="inside">Which places count; all without one.</param>
    /// <param name="most">About how many points at the finest level.</param>
    public static PlaneMatch? Of(GreyPicture from, Func<double, double, bool>? inside = null, int most = 5000)
    {
        double left = double.MaxValue, top = double.MaxValue, right = 0, bottom = 0;
        PlaneMatch? made = null;
        for (int l = 0; l < from.Levels.Count; l++)
        {
            var level = from.Levels[l];
            var (across, down) = level.Slopes();
            double k = 1 << l;
            int margin = l == 0 ? 2 : 1;
            var free = new List<int>();
            for (int y = margin; y < level.H - margin; y++)
                for (int x = margin; x < level.W - margin; x++)
                    if (inside is null || inside((x + 0.5) * k, (y + 0.5) * k)) free.Add(y * level.W + x);
            if (free.Count < 24) break;
            if (l == 0)
            {
                foreach (int i in free) { double x = i % level.W + 0.5, y = i / level.W + 0.5; (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y)); }
                made = new((left + right) / 2, (top + bottom) / 2, Math.Max(4, Math.Max(right - left, bottom - top) / 2));
            }
            // From each small field, the point where the picture changes most.
            int cell = Math.Max(1, (int)Math.Round(Math.Sqrt(free.Count / (double)most)));
            var best = new Dictionary<int, (int At, float Much)>();
            foreach (int i in free)
            {
                int field = i / level.W / cell * 65536 + i % level.W / cell;
                float much = across[i] * across[i] + down[i] * down[i];
                if (!best.TryGetValue(field, out var has) || much > has.Much) best[field] = (i, much);
            }
            // In a plain place there is only grain: what stands out from it says where the picture lies.
            var slopes = new List<float>();
            for (int k2 = 0; k2 < free.Count; k2 += 1 + free.Count / 4000) { int i = free[k2]; slopes.Add(across[i] * across[i] + down[i] * down[i]); }
            slopes.Sort();
            float least = Math.Clamp(6 * slopes[slopes.Count / 2], 0.4f, 16);
            var chosen = best.Values.Where(b => b.Much > least).Select(b => b.At).ToArray();
            if (chosen.Length < Math.Max(60, best.Count / 20)) chosen = best.Values.Where(b => b.Much > 0.4f).Select(b => b.At).ToArray();
            if (l == 0 && chosen.Length < 24) return null;
            if (chosen.Length < 24) break;
            Array.Sort(chosen);
            made!._levels.Add(new Points(Array.ConvertAll(chosen, i => i % level.W + 0.5f), Array.ConvertAll(chosen, i => i / level.W + 0.5f), Array.ConvertAll(chosen, i => level.Light[i]),
                Array.ConvertAll(chosen, i => across[i]), Array.ConvertAll(chosen, i => down[i])));
        }
        return made;
    }

    /// <summary>Finds it in another picture.</summary>
    /// <param name="guess">About where it is.</param>
    /// <param name="wide">Also looked for in a wide area round the guess, in the smallest copy first.</param>
    /// <param name="from">The largest level that is looked at at first; all of them without one.</param>
    public Found Find(GreyPicture picture, Plane guess, PlaneMoves moves, bool wide = false, int? from = null)
    {
        int start = Math.Min(Math.Min(_levels.Count, picture.Levels.Count) - 1, from ?? int.MaxValue);
        var best = Refined(picture, guess, moves, start);
        // Something in front can lead the small copies astray: then the larger ones are tried from the guess at once. Where that
        // leads to the same place, it is the right one, however little the pictures are alike.
        bool settled = false;
        for (int s = Math.Min(start - 1, 2); s >= 0 && !settled && !Good(best); s--) Try(Refined(picture, guess, moves, s));
        if (wide && !settled && !Good(best)) Try(Refined(picture, Searched(picture, guess, start), moves, start));
        return best;

        static bool Good(Found f) => f.Like > 0.9 && f.Kept > 0.6;
        void Try(Found f)
        {
            settled = f.Like * f.Kept > 0.35 && best.Like * best.Kept > 0.35 && Enumerable.Range(0, 4).All(k =>
            {
                double x = _cx + (k % 2 * 2 - 1) * _size * 0.7, y = _cy + (k / 2 * 2 - 1) * _size * 0.7;
                var ((a, b), (c, d)) = (f.Plane.At(x, y), best.Plane.At(x, y));
                return Math.Abs(a - c) < 0.5 && Math.Abs(b - d) < 0.5;
            });
            if (f.Like * f.Kept > best.Like * best.Kept) best = f;
        }
    }

    private Found Refined(GreyPicture picture, Plane plane, PlaneMoves moves, int start)
    {
        (double gain, double lift) = (1, 0);
        var found = new Found(plane, 0, 0, 0, 1, 0, 0);
        for (int l = start; l >= 0; l--)
        {
            // In the small copies it is enough to know how it moved and turned; tilt is seen in the finer ones.
            var how = l > 1 && moves > PlaneMoves.Turns ? PlaneMoves.Turns : moves;
            if (_levels[l].Count < 12 * (int)how) how = _levels[l].Count < 48 ? PlaneMoves.Moves : PlaneMoves.Turns;
            if (how > moves) how = moves;
            if (l == start && how > PlaneMoves.Moves) found = AtLevel(picture.Levels[l], _levels[l], 1 << l, found.Plane, PlaneMoves.Moves, true, false, _cx, _cy, _size, ref gain, ref lift);
            found = AtLevel(picture.Levels[l], _levels[l], 1 << l, found.Plane, how, l == start, l == 0, _cx, _cy, _size, ref gain, ref lift);
        }
        return found;
    }

    /// <summary>The movement that fits best in the smallest copy, tried at every step up to a third of the picture.</summary>
    private Plane Searched(GreyPicture picture, Plane guess, int level)
    {
        var (points, to) = (_levels[level], picture.Levels[level]);
        double k = 1 << level;
        var at = guess.Scaled(1 / k);
        int reach = Math.Max(3, Math.Max(to.W, to.H) / 3), step = Math.Max(1, points.Count / 500);
        var places = new List<(double X, double Y, float Light)>();
        for (int i = 0; i < points.Count; i += step) { var (x, y) = at.At(points.X[i], points.Y[i]); places.Add((x, y, points.Light[i])); }
        var (best, bx, by) = (double.MinValue, 0, 0);
        for (int dy = -reach; dy <= reach; dy++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                double n = 0, a = 0, b = 0, aa = 0, bb = 0, ab = 0;
                foreach (var (x, y, light) in places)
                {
                    int px = (int)(x + dx), py = (int)(y + dy);
                    if (x + dx < 0 || y + dy < 0 || px >= to.W || py >= to.H) continue;
                    double v = to.Light[py * to.W + px];
                    n++; a += light; b += v; aa += light * light; bb += v * v; ab += light * v;
                }
                if (n < places.Count * 0.4) continue;
                double va = aa - a * a / n, vb = bb - b * b / n, like = va > 1 && vb > 1 ? (ab - a * b / n) / Math.Sqrt(va * vb) * Math.Sqrt(n / places.Count) : 0;
                if (like > best) (best, bx, by) = (like, dx, dy);
            }
        return best == double.MinValue ? guess : guess.Then(Plane.Moved(bx * k, by * k));
    }

    private static unsafe Found AtLevel(GreyPicture.Level to, Points p, double k, Plane plane, PlaneMoves moves, bool first, bool last, double cx, double cy, double size, ref double gain, ref double lift)
    {
        int n = p.Count, dof = (int)moves, all = dof + 2;
        var h = plane.Scaled(1 / k);
        (cx, cy, size) = (cx / k, cy / k, size / k);
        var off = new float[n];
        const int fields = 1024;
        float* spread = stackalloc float[fields];
        double* m = stackalloc double[all * all], b = stackalloc double[all], j = stackalloc double[all], step = stackalloc double[all];
        var (across, down) = to.Slopes();
        double damp = 1e-4, scale = 0, cost = double.MaxValue;
        var (was, wasGain, wasLift) = (h, gain, lift);
        int rounds = last ? 14 : 9, refused = 0, inside = 0;
        for (int round = 0; ; round++)
        {
            // How far each point is off, where it lies now.
            inside = 0;
            for (int i = 0; i < n; i++)
            {
                double x = p.X[i], y = p.Y[i], d = h.G * x + h.H * y + 1;
                double u = (h.A * x + h.B * y + h.C) / d, v = (h.D * x + h.E * y + h.F) / d;
                if (d < 1e-6 || !(u >= 0.5 && v >= 0.5 && u <= to.W - 0.5 && v <= to.H - 0.5)) { off[i] = float.NaN; continue; }
                float e = (float)(GreyPicture.Sample(to.Light, to.W, to.H, u, v) - gain * p.Light[i] - lift) * p.Trust[i];
                off[i] = e;
                inside++;
            }
            bool enough = inside >= Math.Max(12, Math.Min(60, n / 10));
            if (round == 0 && !enough) return new Found(plane, 0, 0, inside / (double)n, gain, lift, 99);
            if (round > 0 && (!enough || Cost(off, scale) > cost * 1.0005))
            {
                // Worse than before: back, and a smaller step.
                (h, gain, lift) = (was, wasGain, wasLift);
                if (++refused > 4) { rounds = round; cost = double.MaxValue; continue; }
                damp *= 12;
                Solve(m, b, all, damp, step);
                if (!Step(step, moves, size, cx, cy, 0, ref h, ref gain, ref lift)) { rounds = round; cost = double.MaxValue; }
                continue;
            }
            // At the end what is near enough decides alone, so that the rim of something in front draws at nothing.
            double fresh = Math.Max(0.6, last && round > 2 ? Usual(off, p.Says, spread, 0.35) * 2.2 : Usual(off, p.Says, spread, 0.5) * 1.4826) * (first && round < 2 ? 5 : 2.6);
            scale = round == 0 ? fresh : Math.Min(scale, fresh);
            (cost, was, wasGain, wasLift, refused) = (Cost(off, scale), h, gain, lift, 0);
            damp = Math.Max(1e-6, damp / 4);
            if (round >= rounds) break;

            for (int i = 0; i < all * all; i++) m[i] = 0;
            for (int i = 0; i < all; i++) b[i] = 0;
            double fine = 1 / (scale * scale);
            for (int i = 0; i < n; i++)
            {
                float e = off[i];
                if (float.IsNaN(e)) continue;
                double weight = 1 / (1 + e * (double)e * fine), trust = p.Trust[i];
                weight *= weight;
                if (weight < 1e-3) continue;
                double x = p.X[i], y = p.Y[i], d = h.G * x + h.H * y + 1, u = (h.A * x + h.B * y + h.C) / d, v = (h.D * x + h.E * y + h.F) / d;
                double gx = GreyPicture.Sample(across, to.W, to.H, u, v), gy = GreyPicture.Sample(down, to.W, to.H, u, v);
                // The slopes of the second picture as the first one sees them, and the first one's own: their middle leads straight to the place.
                double ax = (gx * (h.A - u * h.G) + gy * (h.D - v * h.G)) / d, ay = (gx * (h.B - u * h.H) + gy * (h.E - v * h.H)) / d;
                ax = 0.5 * size * trust * (ax + gain * p.Across[i]);
                ay = 0.5 * size * trust * (ay + gain * p.Down[i]);
                double nx = (x - cx) / size, ny = (y - cy) / size;
                j[0] = ax; j[1] = ay;
                if (moves == PlaneMoves.Turns) { j[2] = ax * nx + ay * ny; j[3] = ay * nx - ax * ny; }
                else if (dof >= 6)
                {
                    j[2] = ax * nx; j[3] = ax * ny; j[4] = ay * nx; j[5] = ay * ny;
                    if (dof == 8) { double along = ax * nx + ay * ny; j[6] = along * nx; j[7] = along * ny; }
                }
                j[dof] = -p.Light[i] * 0.01 * trust; j[dof + 1] = -trust;
                for (int r = 0; r < all; r++)
                {
                    double wr = weight * j[r];
                    b[r] -= wr * e;
                    for (int c = r; c < all; c++) m[r * all + c] += wr * j[c];
                }
            }
            for (int r = 0; r < all; r++) for (int c = 0; c < r; c++) m[r * all + c] = m[c * all + r];
            Solve(m, b, all, damp, step);
            if (!Step(step, moves, size, cx, cy, last ? 0.002 : 0.02, ref h, ref gain, ref lift)) break;
        }

        // How well it fits in the end.
        double count = 0, a1 = 0, b1 = 0, a2 = 0, b2 = 0, ab = 0, kept = 0, left = 0, near = Math.Max(5, scale * 1.2);
        for (int i = 0; i < n; i++)
        {
            float e = off[i];
            if (float.IsNaN(e)) continue;
            if (Math.Abs(e) < near) { kept++; left += e * e; }
            // What differs by more than that counts no more than that: one bright thing passing by is not the whole picture.
            double t = p.Light[i], v = gain * t + lift + Math.Clamp(e, -3 * near, 3 * near) / p.Trust[i];
            count++; a1 += t; b1 += v; a2 += t * t; b2 += v * v; ab += t * v;
        }
        double va = a2 - a1 * a1 / count, vb = b2 - b1 * b1 / count;
        return new Found(h.Scaled(k), va > 1e-6 && vb > 1e-6 ? (ab - a1 * b1 / count) / Math.Sqrt(va * vb) : 0, kept / count, inside / (double)n, gain, lift, Math.Sqrt(left / Math.Max(1, kept)));

        // How far off points usually are: a share of all that is said about where the picture lies comes from points nearer than that.
        static double Usual(float[] off, float[] says, float* spread, double share)
        {
            for (int i = 0; i < fields; i++) spread[i] = 0;
            double all = 0, sum = 0;
            for (int i = 0; i < off.Length; i++)
            {
                if (float.IsNaN(off[i])) continue;
                spread[(int)Math.Min(fields - 1, Math.Abs(off[i]) * 16)] += says[i];
                all += says[i];
            }
            int at = 0;
            while (at < fields - 1 && (sum += spread[at]) < all * share) at++;
            return (at + 0.5) / 16;
        }

        static double Cost(float[] off, double scale)
        {
            double sum = 0, fine = 1 / (scale * scale);
            int n = 0;
            foreach (float e in off)
            {
                if (float.IsNaN(e)) continue;
                double r = e * (double)e * fine;
                sum += r / (1 + r);
                n++;
            }
            return sum / Math.Max(1, n);
        }
    }

    /// <summary>Makes a step; false when it was smaller than what matters (in pixels), or makes no sense.</summary>
    private static unsafe bool Step(double* s, PlaneMoves moves, double size, double cx, double cy, double matters, ref Plane h, ref double gain, ref double lift)
    {
        int dof = (int)moves;
        double most = 0;
        for (int i = 0; i < dof + 2; i++) if (!double.IsFinite(s[i])) return false;
        for (int i = 0; i < dof; i++) most = Math.Max(most, Math.Abs(s[i]) * size);
        // In numbers near 1: x' = x + s0 + …, and back to pixels.
        var (a, b, c, d) = moves switch
        {
            PlaneMoves.Moves => (0.0, 0.0, 0.0, 0.0),
            PlaneMoves.Turns => (s[2], -s[3], s[3], s[2]),
            _ => (s[2], s[3], s[4], s[5]),
        };
        var change = new Plane(1 + a, b, s[0], c, 1 + d, s[1], dof == 8 ? -s[6] : 0, dof == 8 ? -s[7] : 0);
        var next = new Plane(1 / size, 0, -cx / size, 0, 1 / size, -cy / size, 0, 0).Then(change).Then(new Plane(size, 0, cx, 0, size, cy, 0, 0)).Then(h);
        if (!next.Real) return false;
        // A picture may be darker or lighter, but not flat: else everything would look like everything.
        (h, gain, lift) = (next, Math.Clamp(gain + s[dof] * 0.01, 0.4, 2.5), lift + s[dof + 1]);
        return most > matters;
    }

    /// <summary>Solves the balance of all points, a little held back; what cannot be told stays as it is.</summary>
    internal static unsafe void Solve(double* m, double* b, int n, double damp, double* x)
    {
        double* a = stackalloc double[n * n];
        for (int i = 0; i < n * n; i++) a[i] = m[i];
        for (int i = 0; i < n; i++) { a[i * n + i] += damp * m[i * n + i] + 1e-9; x[i] = b[i]; }
        // The balance is symmetric: a square root of it, then forward and back.
        for (int c = 0; c < n; c++)
        {
            double d = a[c * n + c];
            for (int k = 0; k < c; k++) d -= a[c * n + k] * a[c * n + k];
            d = Math.Sqrt(Math.Max(1e-12, d));
            a[c * n + c] = d;
            for (int r = c + 1; r < n; r++)
            {
                double v = a[r * n + c];
                for (int k = 0; k < c; k++) v -= a[r * n + k] * a[c * n + k];
                a[r * n + c] = v / d;
            }
        }
        for (int r = 0; r < n; r++) { for (int k = 0; k < r; k++) x[r] -= a[r * n + k] * x[k]; x[r] /= a[r * n + r]; }
        for (int r = n - 1; r >= 0; r--) { for (int k = r + 1; k < n; k++) x[r] -= a[k * n + r] * x[k]; x[r] /= a[r * n + r]; }
    }
}
