using System.Runtime.Intrinsics;

namespace ClickTrail.Windows;

/// <summary>
/// Fills a hole in a picture from what is round it: small squares of the surroundings are laid into it so that they fit one
/// another and the edge, first in a very small copy (where the hole is a few pixels wide) and then finer and finer. The same
/// picture always gives the same filling.
/// </summary>
internal static unsafe class PatchFill
{
    /// <summary>The squares are this many pixels to each side of their middle: 7 by 7.</summary>
    private const int R = 3;
    /// <summary>Round every copy the edge is carried on by this many pixels, so that squares fit in right up to the edge.</summary>
    private const int Rim = 4;

    private sealed class Level(int w, int h)
    {
        public readonly int W = w, H = h;
        /// <summary>Blue, green, red and a byte that is always 0.</summary>
        public readonly byte[] Px = new byte[w * h * 4];
        public readonly bool[] Hole = new bool[w * h], Known = new bool[w * h];
        /// <summary>Middles of squares that lie wholly in what is known: what may be laid.</summary>
        public int[] Sources = Array.Empty<int>();
        public bool[] Source = Array.Empty<bool>();
        /// <summary>Middles of squares that touch the hole: where something has to be laid, and how sure each is (near the edge the most).</summary>
        public int[] Targets = Array.Empty<int>();
        public float[] Sure = Array.Empty<float>();
    }

    /// <param name="pixels">Blue, green, red and a fourth byte for each pixel; what is in the hole does not matter.</param>
    /// <param name="hole">What to fill.</param>
    /// <param name="known">What may be used; neither may be set where there is nothing at all.</param>
    /// <returns>The picture with the hole filled; as it was when there is nothing round it.</returns>
    public static byte[] Fill(byte[] pixels, int w, int h, bool[] hole, bool[] known, CancellationToken ct = default)
    {
        var levels = new List<Level> { First(pixels, w, h, hole, known) };
        // Down to where the hole is hardly wider than one of the squares.
        while (levels.Count < 9 && Deep(levels[^1]) > 4 && Math.Min(levels[^1].W, levels[^1].H) > 24 + 2 * Rim)
        {
            var half = Half(levels[^1]);
            Prepare(half);
            if (half.Sources.Length < 40) break;
            levels.Add(half);
        }
        if (levels[0].Targets.Length == 0) return pixels;
        if (levels[0].Sources.Length == 0) return Even(levels[0], pixels, w, hole);

        int[]? lay = null;
        Level? smaller = null;
        for (int l = levels.Count - 1; l >= 0; l--)
        {
            ct.ThrowIfCancellationRequested();
            var level = levels[l];
            if (level.Sources.Length == 0) continue;
            if (lay is null) { Smooth(level); lay = new int[level.W * level.H]; Array.Fill(lay, -1); }
            else
            {
                lay = Larger(lay, smaller!, level);
                Vote(level, lay, Costs(level, lay), l);
            }
            int rounds = l == levels.Count - 1 ? 12 : l >= 3 ? 8 : l == 2 ? 6 : l == 1 ? 4 : 2;
            double left = Rounds(level, lay, l, rounds, ct);
            // Windows, tiles, fences: often the whole hole can be filled from one place that repeats what is round it. The
            // likeliest of them are tried, and the best is kept when everything fits better so.
            if (l == Math.Min(levels.Count - 1, 1))
                foreach (var (whole, less) in Repeated(level))
                {
                    var before = (byte[])level.Px.Clone();
                    Vote(level, whole, Costs(level, whole), l);
                    double own = Rounds(level, whole, l, 3, ct) * less;
                    if (own < left) (lay, left) = (whole, own);
                    else Buffer.BlockCopy(before, 0, level.Px, 0, before.Length);
                }
            smaller = level;
        }
        return Laid(levels[0], pixels, w, hole);
    }

    private static byte[] Laid(Level top, byte[] pixels, int w, bool[] hole)
    {
        var made = (byte[])pixels.Clone();
        for (int i = 0; i < hole.Length; i++)
            if (hole[i] && ((i / w + Rim) * top.W + i % w + Rim) * 4 is var o) (made[i * 4], made[i * 4 + 1], made[i * 4 + 2]) = (top.Px[o], top.Px[o + 1], top.Px[o + 2]);
        return made;
    }

    /// <summary>Lays and looks again a few times.</summary>
    /// <returns>How much the squares still differ from what is laid, on average.</returns>
    private static double Rounds(Level level, int[] lay, int l, int rounds, CancellationToken ct)
    {
        int[] cost = Array.Empty<int>();
        for (int round = 0; round < rounds; round++)
        {
            ct.ThrowIfCancellationRequested();
            cost = level.Targets.Length * (long)level.Sources.Length < 6_000_000 ? Every(level, lay) : Near(level, lay, l * 100 + round);
            Vote(level, lay, cost, l);
        }
        return level.Targets.Average(t => Math.Min(cost[t], 49 * 3 * 60 * 60.0));
    }

    /// <summary>
    /// The places that could fill the whole hole at once: where all round it things look as they do round the hole. With each
    /// how much its differences count: more for one that is higher or lower, as what is on the ground seldom repeats above it.
    /// </summary>
    private static IEnumerable<(int[] Lay, double Less)> Repeated(Level l)
    {
        int w = l.W, h = l.H;
        var away = Distance(Array.ConvertAll(l.Hole, v => !v), w, h);
        var rim = Enumerable.Range(0, away.Length).Where(i => l.Known[i] && away[i] <= 7).ToArray();
        var inside = l.Targets;
        if (rim.Length < 40) return Array.Empty<(int[], double)>();
        rim = rim.Where((_, i) => i % Math.Max(1, rim.Length / 900) == 0).ToArray();
        var probe = inside.Where((_, i) => i % Math.Max(1, inside.Length / 300) == 0).ToArray();
        int x0 = inside.Min(i => i % w), x1 = inside.Max(i => i % w), y0 = inside.Min(i => i / w), y1 = inside.Max(i => i / w);
        var found = new List<(double Cost, int Dx, int Dy)>[h * 2];
        Parallel.For(-h + 1, h, dy =>
        {
            var row = found[dy + h - 1] = new();
            if (y0 + dy >= R && y1 + dy < h - R)
                for (int dx = R - x0; dx + x1 < w - R - 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    bool fits = true;
                    foreach (int i in probe) if (!l.Source[i + dy * w + dx]) { fits = false; break; }
                    if (!fits) continue;
                    double sum = 0;
                    int n = 0;
                    foreach (int i in rim)
                    {
                        int x = i % w + dx, y = i / w + dy, o = (y * w + x) * 4, a = i * 4;
                        if (x < 0 || y < 0 || x >= w || y >= h || !l.Known[y * w + x]) continue;
                        double b = l.Px[o] - l.Px[a], g = l.Px[o + 1] - l.Px[a + 1], r = l.Px[o + 2] - l.Px[a + 2];
                        sum += Math.Min(3 * 70 * 70, b * b + g * g + r * r);
                        n++;
                    }
                    if (n < rim.Length * 0.7) continue;
                    row.Add(((sum / n + 30) * (1 + 1.5 * Math.Abs(dy) / h + 0.3 * Math.Abs(dx) / w), dx, dy));
                    if (row.Count > 200) { row.Sort(); row.RemoveRange(24, row.Count - 24); }
                }
        });
        var likely = new List<(double Cost, int Dx, int Dy)>();
        foreach (var f in found.Where(f => f is not null).SelectMany(f => f).Order())
        {
            if (likely.All(o => Math.Abs(o.Dx - f.Dx) > 3 || Math.Abs(o.Dy - f.Dy) > 3)) likely.Add(f);
            if (likely.Count == 5) break;
        }
        return likely.Select(one =>
        {
            var lay = new int[w * h];
            Array.Fill(lay, -1);
            foreach (int i in inside) { int s = i + one.Dy * w + one.Dx; lay[i] = l.Source[s] ? s : -1; }
            return (lay, 0.55 * (1 + 1.5 * Math.Abs(one.Dy) / h));
        });
    }

    private static Level First(byte[] pixels, int w, int h, bool[] hole, bool[] known)
    {
        var made = new Level(w + 2 * Rim, h + 2 * Rim);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x, o = (y + Rim) * made.W + x + Rim;
                made.Hole[o] = hole[i];
                made.Known[o] = known[i] && !hole[i];
                if (made.Known[o]) for (int c = 0; c < 3; c++) made.Px[o * 4 + c] = pixels[i * 4 + c];
            }
        Carry(made);
        Prepare(made);
        return made;
    }

    /// <summary>Carries the edge on into the rim.</summary>
    private static void Carry(Level l)
    {
        for (int y = 0; y < l.H; y++)
            for (int x = 0; x < l.W; x++)
            {
                int i = y * l.W + x, o = Math.Clamp(y, Rim, l.H - Rim - 1) * l.W + Math.Clamp(x, Rim, l.W - Rim - 1);
                if (i == o) continue;
                (l.Hole[i], l.Known[i]) = (l.Hole[o], l.Known[o]);
                for (int c = 0; c < 3; c++) l.Px[i * 4 + c] = l.Px[o * 4 + c];
            }
    }

    /// <summary>How far the innermost pixel of the hole is from its edge.</summary>
    private static int Deep(Level l) => Distance(l.Hole, l.W, l.H).Max();

    /// <summary>For each pixel that is set, how many steps it is to the nearest one that is not.</summary>
    private static int[] Distance(bool[] set, int w, int h)
    {
        var d = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0, i = y * w; x < w; x++, i++)
                d[i] = !set[i] ? 0 : 1 + Math.Min(Math.Min(x > 0 ? d[i - 1] : 9999, y > 0 ? d[i - w] : 9999), Math.Min(x > 0 && y > 0 ? d[i - w - 1] : 9999, x < w - 1 && y > 0 ? d[i - w + 1] : 9999));
        for (int y = h - 1; y >= 0; y--)
            for (int x = w - 1, i = y * w + x; x >= 0; x--, i--)
                if (set[i]) d[i] = Math.Min(d[i], 1 + Math.Min(Math.Min(x < w - 1 ? d[i + 1] : 9999, y < h - 1 ? d[i + w] : 9999), Math.Min(x < w - 1 && y < h - 1 ? d[i + w + 1] : 9999, x > 0 && y < h - 1 ? d[i + w - 1] : 9999)));
        return d;
    }

    private static Level Half(Level of)
    {
        var made = new Level((of.W - 2 * Rim + 1) / 2 + 2 * Rim, (of.H - 2 * Rim + 1) / 2 + 2 * Rim);
        for (int y = Rim; y < made.H - Rim; y++)
            for (int x = Rim; x < made.W - Rim; x++)
            {
                int n = 0, b = 0, g = 0, r = 0, holes = 0, o = y * made.W + x;
                for (int k = 0; k < 4; k++)
                {
                    int fx = Math.Min(of.W - Rim - 1, 2 * x - Rim + (k & 1)), fy = Math.Min(of.H - Rim - 1, 2 * y - Rim + (k >> 1)), i = fy * of.W + fx;
                    if (of.Hole[i]) holes++;
                    if (!of.Known[i]) continue;
                    n++; b += of.Px[i * 4]; g += of.Px[i * 4 + 1]; r += of.Px[i * 4 + 2];
                }
                // Anything of the hole in it makes it one: what is known stays free of what is not.
                made.Hole[o] = holes > 0;
                made.Known[o] = holes == 0 && n > 0;
                if (made.Known[o]) (made.Px[o * 4], made.Px[o * 4 + 1], made.Px[o * 4 + 2]) = ((byte)((b + n / 2) / n), (byte)((g + n / 2) / n), (byte)((r + n / 2) / n));
            }
        Carry(made);
        return made;
    }

    private static void Prepare(Level l)
    {
        int w = l.W, h = l.H;
        l.Source = new bool[w * h];
        // Counted in a table of sums, so that each square is looked at once.
        var free = Sums(l.Known, w, h);
        var open = Sums(l.Hole, w, h);
        var (sources, targets) = (new List<int>(), new List<int>());
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                bool whole = x >= R && y >= R && x < w - R - 1 && y < h - R;   // one more to the right: eight pixels are read at once
                if (whole && Count(free, w, x - R, y - R, x + R, y + R) == (2 * R + 1) * (2 * R + 1)) { l.Source[i] = true; sources.Add(i); }
                if (Count(open, w, Math.Max(0, x - R), Math.Max(0, y - R), Math.Min(w - 1, x + R), Math.Min(h - 1, y + R)) > 0 && (l.Hole[i] || l.Known[i])) targets.Add(i);
            }
        (l.Sources, l.Targets) = (sources.ToArray(), targets.ToArray());
        var deep = Distance(l.Hole, w, h);
        l.Sure = Array.ConvertAll(deep, d => MathF.Pow(1.3f, -Math.Min(40, d)));
    }

    private static int[] Sums(bool[] set, int w, int h)
    {
        var made = new int[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
            for (int x = 0, row = 0; x < w; x++)
            {
                row += set[y * w + x] ? 1 : 0;
                made[(y + 1) * (w + 1) + x + 1] = made[y * (w + 1) + x + 1] + row;
            }
        return made;
    }

    private static int Count(int[] sums, int w, int x0, int y0, int x1, int y1) =>
        sums[(y1 + 1) * (w + 1) + x1 + 1] - sums[y0 * (w + 1) + x1 + 1] - sums[(y1 + 1) * (w + 1) + x0] + sums[y0 * (w + 1) + x0];

    /// <summary>A first filling: the colours of the edge, growing together from outside to inside.</summary>
    private static void Smooth(Level l)
    {
        int w = l.W, h = l.H;
        var deep = Distance(l.Hole, w, h);
        foreach (int i in Enumerable.Range(0, deep.Length).Where(i => deep[i] > 0).OrderBy(i => deep[i]).ThenBy(i => i))
        {
            double n = 0, b = 0, g = 0, r = 0;
            int x = i % w, y = i / w;
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int u = x + dx, v = y + dy, o = v * w + u;
                    if (u < 0 || v < 0 || u >= w || v >= h || !(l.Known[o] || l.Hole[o] && deep[o] < deep[i])) continue;
                    double k = 1.0 / (dx * dx + dy * dy);
                    n += k; b += k * l.Px[o * 4]; g += k * l.Px[o * 4 + 1]; r += k * l.Px[o * 4 + 2];
                }
            if (n > 0) (l.Px[i * 4], l.Px[i * 4 + 1], l.Px[i * 4 + 2]) = ((byte)(b / n + 0.5), (byte)(g / n + 0.5), (byte)(r / n + 0.5));
        }
    }

    private static byte[] Even(Level l, byte[] pixels, int w, bool[] hole)
    {
        if (!l.Known.Contains(true)) return pixels;
        Smooth(l);
        return Laid(l, pixels, w, hole);
    }

    // ------------------------------------------------------------------ finding what fits

    private static readonly Vector256<byte> Seven = Vector256.Create(0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0u).AsByte();

    /// <summary>How much two squares differ (the sum of the squares of all differences); it stops once it is more than <paramref name="most"/>.</summary>
    private static int Apart(byte* px, int w, byte* mine, int source, int most)
    {
        int sum = 0;
        byte* b = px + (source - R * w - R) * 4L;
        for (int row = 0; row < 2 * R + 1; row++, b += w * 4L, mine += 32)
        {
            var (p, q) = (Vector256.Load(mine), Vector256.Load(b) & Seven);
            var d = Vector256.Max(p, q) - Vector256.Min(p, q);
            var (low, high) = (Vector256.WidenLower(d), Vector256.WidenUpper(d));
            var (a, c) = (low * low, high * high);
            sum += (int)Vector256.Sum(Vector256.WidenLower(a) + Vector256.WidenUpper(a) + Vector256.WidenLower(c) + Vector256.WidenUpper(c));
            if (sum >= most) return int.MaxValue;
        }
        return sum;
    }

    /// <summary>The square round a place, laid out row after row; past the picture's edge the edge goes on.</summary>
    private static void Take(byte* px, int w, int h, int at, byte* to)
    {
        int x = at % w, y = at / w;
        for (int dy = -R; dy <= R; dy++, to += 32)
        {
            uint* row = (uint*)px + Math.Clamp(y + dy, 0, h - 1) * (long)w, put = (uint*)to;
            for (int dx = -R; dx <= R; dx++) put[dx + R] = row[Math.Clamp(x + dx, 0, w - 1)];
            put[7] = 0;
        }
    }

    /// <summary>What it costs to take something from far away or from another height: of two that fit alike, the nearer one is laid.</summary>
    private static int Far(int from, int to, int w)
    {
        int dx = to % w - from % w, dy = to / w - from / w;
        return (int)Math.Min(4000, 49 * (0.6 * Math.Sqrt(dx * dx + dy * dy) + 1.2 * Math.Abs(dy)) * 640 / Math.Max(64, w) * 0.2);
    }

    private static int[] Costs(Level l, int[] lay)
    {
        var cost = new int[lay.Length];
        fixed (byte* px = l.Px)
        {
            byte* p = px;
            Parallel.For(0, l.H, y =>
            {
                byte* mine = stackalloc byte[32 * 7];
                foreach (int at in Row(l.Targets, y, l.W))
                {
                    if (lay[at] < 0) { cost[at] = int.MaxValue / 2; continue; }
                    Take(p, l.W, l.H, at, mine);
                    cost[at] = Apart(p, l.W, mine, lay[at], int.MaxValue);
                }
            });
        }
        return cost;
    }

    /// <summary>The places of a row, out of all in order.</summary>
    private static ArraySegment<int> Row(int[] sorted, int y, int w)
    {
        int a = Array.BinarySearch(sorted, y * w), b = Array.BinarySearch(sorted, (y + 1) * w);
        if (a < 0) a = ~a;
        if (b < 0) b = ~b;
        return new(sorted, a, b - a);
    }

    /// <summary>Every place there is, tried for every square: for the small copies.</summary>
    private static int[] Every(Level l, int[] lay)
    {
        var cost = new int[lay.Length];
        fixed (byte* px = l.Px)
        {
            byte* p = px;
            Parallel.For(0, l.H, y =>
            {
                byte* mine = stackalloc byte[32 * 7];
                foreach (int at in Row(l.Targets, y, l.W))
                {
                    Take(p, l.W, l.H, at, mine);
                    var (best, least, own) = (-1, int.MaxValue, 0);
                    foreach (int s in l.Sources)
                    {
                        int far = Far(at, s, l.W), d = Apart(p, l.W, mine, s, least - far);
                        if (d != int.MaxValue && d + far < least) (best, least, own) = (s, d + far, d);
                    }
                    (lay[at], cost[at]) = (best, own);
                }
            });
        }
        return cost;
    }

    /// <summary>What fits next to a square's neighbours is tried for it too, and a few places round its best one, further and nearer.</summary>
    private static int[] Near(Level l, int[] lay, int seed)
    {
        int w = l.W, h = l.H;
        var cost = Costs(l, lay);
        var (next, nextCost) = (new int[lay.Length], new int[lay.Length]);
        int[] steps = { 8, 3, 1, 2, 1 };
        for (int pass = 0; pass < steps.Length; pass++)
        {
            int step = steps[pass], turn = pass;
            var (from, fromCost, to, toCost) = (lay, cost, next, nextCost);
            fixed (byte* px = l.Px)
            {
                byte* p = px;
                Parallel.For(0, h, y =>
                {
                    byte* mine = stackalloc byte[32 * 7];
                    foreach (int at in Row(l.Targets, y, w))
                    {
                        Take(p, w, h, at, mine);
                        int x = at % w, best = from[at], own = fromCost[at], least = best < 0 ? int.MaxValue : own + Far(at, best, w);
                        void Try(int sx, int sy)
                        {
                            if (sx < 0 || sy < 0 || sx >= w || sy >= h) return;
                            int s = sy * w + sx;
                            if (s == best || !l.Source[s]) return;
                            int far = Far(at, s, w), d = Apart(p, w, mine, s, least - far);
                            if (d != int.MaxValue && d + far < least) (best, own, least) = (s, d, d + far);
                        }
                        for (int k = 0; k < 4; k++)
                        {
                            int nx = x + (k == 0 ? -step : k == 1 ? step : 0), ny = y + (k == 2 ? -step : k == 3 ? step : 0);
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h || from[ny * w + nx] is var s && s < 0) continue;
                            Try(s % w + x - nx, s / w + y - ny);
                        }
                        uint random = (uint)(at * 2654435761u ^ (uint)(seed * 31 + turn) * 2246822519u);
                        for (double reach = Math.Max(w, h) * 0.5; reach >= 1; reach *= 0.45)
                        {
                            random ^= random << 13; random ^= random >> 17; random ^= random << 5;
                            double a = (random & 0xFFFF) / 32768.0 - 1, b = (random >> 16) / 32768.0 - 1;
                            int c = best < 0 ? at : best;
                            Try(c % w + (int)Math.Round(a * reach), c / w + (int)Math.Round(b * reach));
                        }
                        (to[at], toCost[at]) = (best, own);
                    }
                });
            }
            foreach (int at in l.Targets) (lay[at], cost[at]) = (next[at], nextCost[at]);
        }
        return cost;
    }

    /// <summary>What was laid in a copy half the size, in this one.</summary>
    private static int[] Larger(int[] lay, Level small, Level l)
    {
        var made = new int[l.W * l.H];
        Array.Fill(made, -1);
        int fallback = l.Sources[l.Sources.Length / 2];
        foreach (int at in l.Targets)
        {
            int x = at % l.W, y = at / l.W, s, o = Math.Clamp((y + Rim) / 2, 0, small.H - 1) * small.W + Math.Clamp((x + Rim) / 2, 0, small.W - 1);
            s = lay[o];
            if (s < 0)
            {
                // Its neighbours in the small copy know.
                for (int d = 1; d < 4 && s < 0; d++)
                    for (int k = 0; k < 8 && s < 0; k++)
                    {
                        int u = o % small.W + d * (k is 0 or 3 or 5 ? -1 : k is 2 or 4 or 7 ? 1 : 0), v = o / small.W + d * (k < 3 ? -1 : k > 4 ? 1 : 0);
                        if (u >= 0 && v >= 0 && u < small.W && v < small.H) s = lay[v * small.W + u];
                    }
            }
            if (s < 0) { made[at] = fallback; continue; }
            // As far from it as there: twice the distance in the copy.
            int sx = Math.Clamp(x + 2 * (s % small.W - o % small.W), R, l.W - R - 2), sy = Math.Clamp(y + 2 * (s / small.W - o / small.W), R, l.H - R - 1), best = sy * l.W + sx;
            // The nearest place that may be laid.
            for (int d = 1; d < 6 && !l.Source[best]; d++)
                for (int k = 0; k < 8; k++)
                {
                    int u = sx + d * (k is 0 or 3 or 5 ? -1 : k is 2 or 4 or 7 ? 1 : 0), v = sy + d * (k < 3 ? -1 : k > 4 ? 1 : 0);
                    if (u >= 0 && v >= 0 && u < l.W && v < l.H && l.Source[v * l.W + u]) { best = v * l.W + u; break; }
                }
            made[at] = l.Source[best] ? best : fallback;
        }
        return made;
    }

    /// <summary>Each pixel of the hole gets the colour that the squares over it agree on.</summary>
    private static void Vote(Level l, int[] lay, int[] cost, int level)
    {
        int w = l.W, h = l.H;
        var sorted = l.Targets.Where(t => l.Hole[t]).Select(t => cost[t]).Order().ToArray();
        if (sorted.Length == 0) return;
        double width = Math.Max(49 * 12, sorted[Math.Min(sorted.Length - 1, sorted.Length * 3 / 4)] * (level == 0 ? 0.5 : 0.9));
        var worth = new float[w * h];
        foreach (int t in l.Targets) worth[t] = lay[t] < 0 ? 0 : (float)(l.Sure[t] * Math.Exp(-Math.Min(60, cost[t] / width)) + 1e-12);
        var made = (byte[])l.Px.Clone();
        Parallel.For(0, h, y =>
        {
            Span<float> weight = stackalloc float[49], blue = stackalloc float[49], green = stackalloc float[49], red = stackalloc float[49];
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x, n = 0;
                if (!l.Hole[i]) continue;
                double all = 0, b = 0, g = 0, r = 0;
                for (int dy = -R; dy <= R; dy++)
                    for (int dx = -R; dx <= R; dx++)
                    {
                        int u = x + dx, v = y + dy;
                        if (u < 0 || v < 0 || u >= w || v >= h || worth[v * w + u] is var k && k <= 0) continue;
                        int s = (lay[v * w + u] - dy * w - dx) * 4;
                        (weight[n], blue[n], green[n], red[n]) = (k, l.Px[s], l.Px[s + 1], l.Px[s + 2]);
                        all += k; b += k * blue[n]; g += k * green[n]; r += k * red[n];
                        n++;
                    }
                if (all <= 0) continue;
                (b, g, r) = (b / all, g / all, r / all);
                // Those far from what most say do not count: else everything turns to mud.
                for (int round = 0; round < 2; round++)
                {
                    double wide = round == 0 ? 900 : 300, sum = 0, nb = 0, ng = 0, nr = 0;
                    for (int k = 0; k < n; k++)
                    {
                        double db = blue[k] - b, dg = green[k] - g, dr = red[k] - r, own = weight[k] / (1 + (db * db + dg * dg + dr * dr) / wide);
                        sum += own; nb += own * blue[k]; ng += own * green[k]; nr += own * red[k];
                    }
                    if (sum > 0) (b, g, r) = (nb / sum, ng / sum, nr / sum);
                }
                (made[i * 4], made[i * 4 + 1], made[i * 4 + 2]) = ((byte)(b + 0.5), (byte)(g + 0.5), (byte)(r + 0.5));
            }
        });
        Buffer.BlockCopy(made, 0, l.Px, 0, made.Length);
    }
}
