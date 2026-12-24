using System.Buffers;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace ClickTrail.Windows;

/// <summary>
/// Grain taken out of a clip's picture by laying the pictures just before and after it over it and taking the middle of
/// what agrees. Each small square is looked for where the camera, or the thing in it, has moved to; whatever does not
/// agree is left out, so nothing that moves is smeared.
/// </summary>
internal static unsafe class ClipClean
{
    /// <summary>A neighbour in time: its pixels, where places of the picture are in it, and what brings each row (blue, green, red) to the picture's light.</summary>
    public sealed record Neighbour(Frame Frame, Shift To, float[]? Rows);

    /// <summary>How much grain there is, as a spread in steps of 255, for eight steps of brightness from dark to light.</summary>
    public sealed record Grain(float[] Spread)
    {
        public double Middle => Spread.OrderBy(v => v).ElementAt(Spread.Length / 2);
        /// <summary>The spread at a brightness, 0 to 255.</summary>
        public double At(double light) => Spread[Math.Clamp((int)(light / 256 * Spread.Length), 0, Spread.Length - 1)];
        public static Grain Of(IEnumerable<Grain> all) { var a = all.ToList(); return new Grain(Enumerable.Range(0, 8).Select(k => a.Select(g => g.Spread[k]).OrderBy(v => v).ElementAt(a.Count / 2)).ToArray()); }
    }

    private const int Block = 16;

    // ------------------------------------------------------------------ how much grain there is

    /// <summary>Measures the grain from two pictures just after one another: what differs where nothing moved.</summary>
    /// <param name="to">Where places of the first are in the second.</param>
    public static Grain Measure(byte[] a, byte[] b, int w, int h, Shift to)
    {
        var plane = to.In(w, h);
        bool still = Off(plane, w, h) < 0.02;
        var other = still ? b : ClipPixels.Placed(b, w, h, w, h, (y, us, vs) => { for (int x = 0; x < w; x++) (us[x], vs[x]) = plane.At(x + 0.5, y + 0.5); });
        // The mean difference of each square of 6 × 6 where the picture itself is even.
        const int side = 6;
        var found = new List<float>[8];
        for (int k = 0; k < 8; k++) found[k] = new();
        for (int y = side; y < h - 2 * side; y += side)
            for (int x = side; x < w - 2 * side; x += side)
            {
                double sum = 0, light = 0, across = 0, down = 0;
                double mb = 0, mg = 0, mr = 0;
                for (int j = 0; j < side; j++)
                    for (int i = 0; i < side; i++)
                    {
                        int o = ((y + j) * w + x + i) * 4;
                        double db = a[o] - other[o], dg = a[o + 1] - other[o + 1], dr = a[o + 2] - other[o + 2], l = (a[o] + 2 * a[o + 1] + a[o + 2]) / 4.0;
                        sum += (db * db + 2 * dg * dg + dr * dr) / 4;
                        mb += db; mg += dg; mr += dr;
                        light += l; across += i < side / 2 ? -l : l; down += j < side / 2 ? -l : l;
                    }
                const double n = side * side;
                light /= n;
                if (Math.Abs(across) + Math.Abs(down) > n * 3 || light is < 3 or > 252) continue;
                // A square that is lighter as a whole is not grain.
                double whole = (mb * mb + 2 * mg * mg + mr * mr) / 4 / (n * n);
                found[Math.Min(7, (int)(light / 32))].Add((float)Math.Max(0, sum / n - whole));
            }
        var all = found.SelectMany(f => f).ToList();
        float usual = all.Count == 0 ? 0 : Low(all);
        return new Grain(found.Select(f => MathF.Sqrt((f.Count < 30 ? usual : Low(f)) / 2 * 1.08f)).ToArray());

        // What moved differs more than grain: the lower part of all squares tells the grain.
        static float Low(List<float> v) { v.Sort(); return v[(int)(v.Count * 0.4)]; }
    }

    /// <summary>How far the picture's corners move, in pixels.</summary>
    internal static double Off(Plane p, int w, int h) => new[] { (0.0, 0.0), (w, 0.0), (0.0, h), (w, h) }.Max(c => { var (x, y) = p.At(c.Item1, c.Item2); return Math.Max(Math.Abs(x - c.Item1), Math.Abs(y - c.Item2)); });

    // ------------------------------------------------------------------ a picture made ready

    /// <summary>A picture and two softened copies of its brightness, which searches are made in (grain leads them astray).</summary>
    public sealed class Frame
    {
        public byte[] Pixels { get; }
        public int W { get; }
        public int H { get; }
        internal byte[] Light { get; }
        internal byte[] Half { get; }

        public Frame(byte[] pixels, int w, int h)
        {
            (Pixels, W, H) = (pixels, w, h);
            Light = Softened(pixels, w, h);
            Half = Halved(Light, w, h);
        }
    }

    /// <summary>Only for tests: without the processor's wide instructions the same must come out.</summary>
    [ThreadStatic] internal static bool Plain;

    /// <summary>The brightness of each pixel, (blue + 2 green + red) ÷ 4, softened a little with those round it.</summary>
    private static byte[] Softened(byte[] px, int w, int h)
    {
        var soft = GC.AllocateUninitializedArray<byte>(w * h);
        bool wide = Avx2.IsSupported && !Plain;
        Parallel.ForEach(Parts(h), part =>
        {
            // Three rows, each already softened from side to side (4 times as large), one after another.
            var rows = new ushort[3 * (w + 16)];
            var raw = new byte[w + 48];
            for (int y = part.From - 1; y <= part.From; y++) Row(y);
            for (int y = part.From; y < part.To; y++)
            {
                Row(y + 1);
                int a = Slot(y - 1), b = Slot(y), c = Slot(y + 1), x = 0;
                fixed (ushort* r = rows)
                fixed (byte* to = &soft[y * w])
                {
                    if (wide)
                        for (; x + 16 <= w; x += 16)
                        {
                            var v = Vector256.Load(r + a + x) + Vector256.ShiftLeft(Vector256.Load(r + b + x), 1) + Vector256.Load(r + c + x) + Vector256.Create((ushort)8);
                            Vector256.Narrow(Vector256.ShiftRightLogical(v, 4), Vector256<ushort>.Zero).GetLower().Store(to + x);
                        }
                    for (; x < w; x++) to[x] = (byte)((r[a + x] + 2 * r[b + x] + r[c + x] + 8) >> 4);
                }
            }

            int Slot(int y) => (y + 3) % 3 * (w + 16);
            void Row(int y)
            {
                fixed (byte* from = &px[Math.Clamp(y, 0, h - 1) * (long)w * 4], line = raw)
                fixed (ushort* to = &rows[Slot(y)])
                {
                    int x = 0;
                    if (wide)
                    {
                        var weigh = Vector256.Create(0x00010201).AsSByte();
                        for (; x + 16 <= w; x += 16)
                        {
                            var p = Avx2.MultiplyAddAdjacent(Vector256.Load(from + x * 4), weigh);
                            var q = Avx2.MultiplyAddAdjacent(Vector256.Load(from + x * 4 + 32), weigh);
                            var sum = Vector256.ShiftRightLogical(Avx2.HorizontalAdd(p, q).AsUInt16(), 2);
                            // Two halves of the register were worked on side by side: put back in order.
                            Vector256.Narrow(Avx2.Permute4x64(sum.AsUInt64(), 0b11_01_10_00).AsUInt16(), Vector256<ushort>.Zero).GetLower().Store(line + 1 + x);
                        }
                    }
                    for (; x < w; x++) line[1 + x] = (byte)((from[x * 4] + 2 * from[x * 4 + 1] + from[x * 4 + 2]) >> 2);
                    (line[0], line[w + 1]) = (line[1], line[w]);
                    x = 0;
                    if (wide)
                        for (; x + 16 <= w; x += 16)
                            (Vector256.WidenLower(Vector128.Load(line + x).ToVector256Unsafe()) + Vector256.ShiftLeft(Vector256.WidenLower(Vector128.Load(line + x + 1).ToVector256Unsafe()), 1) + Vector256.WidenLower(Vector128.Load(line + x + 2).ToVector256Unsafe())).Store(to + x);
                    for (; x < w; x++) to[x] = (ushort)(line[x] + 2 * line[x + 1] + line[x + 2]);
                }
            }
        });
        return soft;
    }

    private static byte[] Halved(byte[] of, int w, int h)
    {
        int hw = w / 2, hh = h / 2;
        var made = GC.AllocateUninitializedArray<byte>(hw * hh);
        Parallel.For(0, hh, y => { for (int x = 0, a = 2 * y * w, o = y * hw; x < hw; x++, a += 2) made[o + x] = (byte)((of[a] + of[a + 1] + of[a + w] + of[a + w + 1] + 2) >> 2); });
        return made;
    }

    private static IEnumerable<(int From, int To)> Parts(int h)
    {
        int count = Math.Clamp(Environment.ProcessorCount * 2, 1, Math.Max(1, h / 24)), each = (h + count - 1) / count;
        for (int y = 0; y < h; y += each) yield return (y, Math.Min(h, y + each));
    }

    // ------------------------------------------------------------------ cleaning

    /// <summary>How much the picture itself counts, and at most each neighbour: nine of them still fit into 16 bits.</summary>
    private const int Whole = 28;

    /// <summary>The picture with its grain taken out.</summary>
    /// <param name="near">The pictures before and after it, at most eight.</param>
    /// <param name="strength">0 to 1: how much may differ and still be taken for grain, and how much the grain that stays is smoothed.</param>
    public static byte[] Clean(Frame frame, IReadOnlyList<Neighbour> near, Grain grain, double strength)
    {
        int w = frame.W, h = frame.H, n = w * h;
        var px = frame.Pixels;
        if (grain.Spread.Max() < 0.15) return px;
        // How much two squares differ by grain alone, by brightness.
        var usual = new float[256];
        for (int v = 0; v < 256; v++)
        {
            double at = Math.Clamp(v / 32.0 - 0.5, 0, 7), s = grain.Spread[(int)at] + (grain.Spread[Math.Min(7, (int)at + 1)] - grain.Spread[(int)at]) * (at - (int)at);
            usual[v] = (float)(1 / Math.Max(0.3, 2 * s * s));
        }
        var sum = ArrayPool<ushort>.Shared.Rent(n * 4);
        var all = ArrayPool<byte>.Shared.Rent(n);
        var moved = ArrayPool<byte>.Shared.Rent(n * 4);
        try
        {
            Parallel.For(0, h, y =>
            {
                for (int i = y * w * 4, e = i + w * 4; i < e; i++) sum[i] = (ushort)(px[i] * Whole);
                all.AsSpan(y * w, w).Fill(Whole);
            });
            float give = (float)(0.75 + 0.5 * strength);
            foreach (var other in near.Take(8))
            {
                Lay(frame, other, grain, moved);
                Add(px, moved, frame.Light, w, h, usual, give, sum, all);
            }
            var made = GC.AllocateUninitializedArray<byte>(n * 4);
            var share = Enumerable.Range(0, 256).Select(v => v == 0 ? 0f : 1f / v).ToArray();
            Parallel.For(0, h, y =>
            {
                fixed (ushort* from = &sum[y * w * 4])
                fixed (byte* to = &made[y * w * 4], count = &all[y * w])
                    for (int x = 0; x < w; x++)
                    {
                        var v = Vector128.ConvertToInt32(Vector128.ConvertToSingle(Vector128.WidenLower(Vector64.Load(from + x * 4).ToVector128()).AsInt32()) * share[count[x]] + Vector128.Create(0.5f));
                        *(uint*)(to + x * 4) = (uint)(v[0] | v[1] << 8 | v[2] << 16) | 0xFF000000u;
                    }
            });
            Soften(made, w, h, all, near.Count + 1, usual, strength);
            return made;
        }
        finally { ArrayPool<ushort>.Shared.Return(sum); ArrayPool<byte>.Shared.Return(all); ArrayPool<byte>.Shared.Return(moved); }
    }

    /// <summary>Lays a neighbour over the picture: each of its squares where the picture has it, in the picture's light.</summary>
    private static void Lay(Frame frame, Neighbour other, Grain grain, byte[] to)
    {
        int w = frame.W, h = frame.H, across = (w + Block - 1) / Block, rows = (h + Block - 1) / Block, hw = w / 2, hh = h / 2;
        var plane = other.To.In(w, h);
        var (light, half, theirs, small) = (frame.Light, frame.Half, other.Frame.Light, other.Frame.Half);
        // A square of the softened pictures differs by this much when there is only grain.
        double spread = Math.Max(0.5, grain.Middle * 0.5), fine = Block * Block * (spread * 1.13 * 1.35 + 0.8);
        Parallel.For(0, rows, () => new float[(Block + 3) * (Block * 4 + 8)], (by, _, work) =>
        {
            for (int bx = 0; bx < across; bx++)
            {
                int x = Math.Max(0, Math.Min(bx * Block, w - Block)), y = Math.Max(0, Math.Min(by * Block, h - Block));
                var (cx, cy) = plane.At(x + Block / 2.0, y + Block / 2.0);
                double dx = cx - x - Block / 2.0, dy = cy - y - Block / 2.0;
                int ix = (int)Math.Round(dx), iy = (int)Math.Round(dy), gain = Gain(other.Rows, y + Block / 2);
                int start = Differs(light, theirs, w, h, x, y, ix, iy, gain);
                if (start > fine)
                {
                    // It does not move with the camera: looked for round about, in the small copies first.
                    int sx = x / 2, sy = y / 2, hx = ix / 2, hy = iy / 2, best = DiffersHalf(half, small, hw, hh, sx, sy, hx, hy, gain);
                    for (int step = 6; step >= 1; step = step == 1 ? 0 : step / 2)
                    {
                        bool better = true;
                        for (int go = 0; better && go < 6; go++)
                        {
                            better = false;
                            int ox = hx, oy = hy;
                            for (int d = 0; d < 8; d++)
                            {
                                int tx = ox + Ways[d * 2] * step, ty = oy + Ways[d * 2 + 1] * step;
                                if (Math.Abs(tx - ix / 2) > 24 || Math.Abs(ty - iy / 2) > 24) continue;
                                int s = DiffersHalf(half, small, hw, hh, sx, sy, tx, ty, gain) + (Math.Abs(tx - ix / 2) + Math.Abs(ty - iy / 2)) / 2;
                                if (s < best) (best, hx, hy, better) = (s, tx, ty, true);
                            }
                        }
                    }
                    int fx = hx * 2, fy = hy * 2, least = Differs(light, theirs, w, h, x, y, fx, fy, gain);
                    for (int go = 0; go < 3; go++)
                    {
                        int ox = fx, oy = fy;
                        for (int d = 0; d < 8; d++)
                        {
                            int s = Differs(light, theirs, w, h, x, y, ox + Ways[d * 2], oy + Ways[d * 2 + 1], gain);
                            if (s < least) (least, fx, fy) = (s, ox + Ways[d * 2], oy + Ways[d * 2 + 1]);
                        }
                        if (fx == ox && fy == oy) break;
                    }
                    if (least < start * 0.8)
                    {
                        // Between the pixels: the lowest point of a bow through three.
                        double Between(int before, int after) => (long)before + after - 2L * least is var bow && bow > 0 ? Math.Clamp(0.5 * ((double)before - after) / bow, -0.5, 0.5) : 0;
                        dx = fx + Between(Differs(light, theirs, w, h, x, y, fx - 1, fy, gain), Differs(light, theirs, w, h, x, y, fx + 1, fy, gain));
                        dy = fy + Between(Differs(light, theirs, w, h, x, y, fx, fy - 1, gain), Differs(light, theirs, w, h, x, y, fx, fy + 1, gain));
                    }
                }
                ClipPixels.Square(other.Frame.Pixels, w, h, bx * Block, by * Block, Math.Min(Block, w - bx * Block), Math.Min(Block, h - by * Block), dx, dy, other.Rows, to, work);
            }
            return work;
        }, _ => { });
    }

    private static readonly int[] Ways = { 1, 0, -1, 0, 0, 1, 0, -1, 1, 1, -1, 1, 1, -1, -1, -1 };

    /// <summary>What brings a neighbour's green to the picture's, in 256ths.</summary>
    private static int Gain(float[]? rows, int y) => rows is null ? 256 : Math.Clamp((int)(rows[Math.Min(y, rows.Length / 3 - 1) * 3 + 1] * 256 + 0.5f), 128, 384);

    private static int Differs(byte[] a, byte[] b, int w, int h, int x, int y, int dx, int dy, int gain)
    {
        int u = x + dx, v = y + dy;
        if (x + Block > w || y + Block > h || u < 0 || v < 0 || u + Block > w || v + Block > h) return int.MaxValue / 4;
        int sum = 0;
        fixed (byte* pa = &a[y * w + x], pb = &b[v * w + u])
            for (int j = 0; j < Block; j++)
            {
                var (la, ha) = Vector128.Widen(Vector128.Load(pa + j * (long)w));
                var (lb, hb) = Vector128.Widen(Vector128.Load(pb + j * (long)w));
                if (gain != 256)
                {
                    // (value × gain) ÷ 256 in 16 bits: the gain is near 1, so its part above 1 is worked out alone.
                    var g = Vector128.Create((short)((gain - 256) >> 1));
                    lb = (lb.AsInt16() + Vector128.ShiftRightArithmetic(Vector128.ShiftLeft(lb.AsInt16(), 1) * g, 8)).AsUInt16();
                    hb = (hb.AsInt16() + Vector128.ShiftRightArithmetic(Vector128.ShiftLeft(hb.AsInt16(), 1) * g, 8)).AsUInt16();
                }
                sum += Vector128.Sum(Vector128.Abs(la.AsInt16() - lb.AsInt16()) + Vector128.Abs(ha.AsInt16() - hb.AsInt16()));
            }
        return sum;
    }

    private static int DiffersHalf(byte[] a, byte[] b, int w, int h, int x, int y, int dx, int dy, int gain)
    {
        const int side = Block / 2;
        int u = x + dx, v = y + dy;
        if (x + side > w || y + side > h || u < 0 || v < 0 || u + side > w || v + side > h) return int.MaxValue / 4;
        int sum = 0;
        for (int j = 0; j < side; j++)
        {
            int p = (y + j) * w + x, q = (v + j) * w + u;
            for (int i = 0; i < side; i++) sum += Math.Abs(a[p + i] - (b[q + i] * gain >> 8));
        }
        return sum * 4;
    }

    /// <summary>Adds what agrees of a neighbour to the sums: for each pixel, how much the 5 × 5 round it differ says how far it counts.</summary>
    private static void Add(byte[] px, byte[] moved, byte[] light, int w, int h, float[] usual, float give, ushort[] sum, byte[] all)
    {
        const int reach = 2, high = 2 * reach + 1;
        bool wide = Avx2.IsSupported && !Plain;
        float top = 2.9f * give, slope = Whole / (1.5f * give);
        Parallel.ForEach(Parts(h), part =>
        {
            int pitch = w + 2 * reach + 16;
            var ring = new int[high * pitch];
            var down = new int[pitch];
            var per = new float[w + 8];
            for (int y = part.From - reach; y < part.From + reach; y++) { Row(y); Sum(y, 1); }
            for (int y = part.From; y < part.To; y++)
            {
                Row(y + reach);
                Sum(y + reach, 1);
                // Past the sides, the edge goes on.
                for (int e = 0; e < reach; e++) (down[e], down[w + reach + e]) = (down[reach], down[w + reach - 1]);
                for (int x = 0, i = y * w; x < w; x++, i++) per[x] = usual[light[i]] * 0.01f;
                fixed (int* d = down)
                fixed (float* f = per)
                fixed (byte* m = &moved[y * w * 4], count = &all[y * w])
                fixed (ushort* s = &sum[y * w * 4])
                {
                    int x = 0;
                    if (wide)
                    {
                        var (vt, vs, none, most) = (Vector256.Create(top), Vector256.Create(slope), Vector256<float>.Zero, Vector256.Create((float)Whole));
                        for (; x + 8 <= w; x += 8)
                        {
                            var five = Vector256.Load(d + x) + Vector256.Load(d + x + 1) + Vector256.Load(d + x + 2) + Vector256.Load(d + x + 3) + Vector256.Load(d + x + 4);
                            var k = Vector256.ConvertToInt32(Vector256.Min(Vector256.Max((vt - Vector256.ConvertToSingle(five) * Vector256.Load(f + x)) * vs, none), most));
                            if (Vector256.EqualsAll(k, Vector256<int>.Zero)) continue;
                            // Each pixel's share, once for each of its four bytes.
                            var kl = Avx2.Shuffle(Vector256.Create(Vector128.WidenLower(Vector128.Create(k.GetLower().GetLower(), Vector64<int>.Zero).AsUInt32()).AsByte(), Vector128.WidenLower(Vector128.Create(k.GetLower().GetUpper(), Vector64<int>.Zero).AsUInt32()).AsByte()), Pairs).AsUInt16();
                            var kh = Avx2.Shuffle(Vector256.Create(Vector128.WidenLower(Vector128.Create(k.GetUpper().GetLower(), Vector64<int>.Zero).AsUInt32()).AsByte(), Vector128.WidenLower(Vector128.Create(k.GetUpper().GetUpper(), Vector64<int>.Zero).AsUInt32()).AsByte()), Pairs).AsUInt16();
                            var colours = Vector256.Load(m + x * 4);
                            (Vector256.Load(s + x * 4) + Vector256.WidenLower(colours) * kl).Store(s + x * 4);
                            (Vector256.Load(s + x * 4 + 16) + Vector256.WidenUpper(colours) * kh).Store(s + x * 4 + 16);
                            for (int c = 0; c < 8; c++) count[x + c] += (byte)k[c];
                        }
                    }
                    for (; x < w; x++)
                    {
                        int k = (int)Math.Min(Math.Max((top - (d[x] + d[x + 1] + d[x + 2] + d[x + 3] + d[x + 4]) * f[x]) * slope, 0), Whole);
                        if (k == 0) continue;
                        for (int c = 0; c < 4; c++) s[x * 4 + c] += (ushort)(m[x * 4 + c] * k);
                        count[x] += (byte)k;
                    }
                }
                Sum(y - reach, -1);
            }

            int Slot(int y) => (y + 2 * high) % high * pitch;
            void Sum(int y, int sign)
            {
                fixed (int* from = &ring[Slot(y)], to = down)
                {
                    int x = reach, end = w + reach;
                    if (sign > 0) { if (wide) for (; x + 8 <= end; x += 8) (Vector256.Load(to + x) + Vector256.Load(from + x)).Store(to + x); for (; x < end; x++) to[x] += from[x]; }
                    else { if (wide) for (; x + 8 <= end; x += 8) (Vector256.Load(to + x) - Vector256.Load(from + x)).Store(to + x); for (; x < end; x++) to[x] -= from[x]; }
                }
            }
            void Row(int y)
            {
                long at = Math.Clamp(y, 0, h - 1) * (long)w * 4;
                fixed (byte* a = &px[at], b = &moved[at])
                fixed (int* to = &ring[Slot(y) + reach])
                {
                    int x = 0;
                    if (wide)
                    {
                        // blue² + 2 green² + red²
                        var weigh = Vector256.Create(1, 2, 1, 0, 1, 2, 1, 0, 1, 2, 1, 0, 1, 2, 1, (short)0);
                        for (; x + 8 <= w; x += 8)
                        {
                            var (p, q) = (Vector256.Load(a + x * 4), Vector256.Load(b + x * 4));
                            var low = Vector256.WidenLower(p).AsInt16() - Vector256.WidenLower(q).AsInt16();
                            var up = Vector256.WidenUpper(p).AsInt16() - Vector256.WidenUpper(q).AsInt16();
                            var s = Avx2.HorizontalAdd(Avx2.MultiplyAddAdjacent(low, low * weigh), Avx2.MultiplyAddAdjacent(up, up * weigh));
                            Avx2.Permute4x64(s.AsInt64(), 0b11_01_10_00).AsInt32().Store(to + x);
                        }
                    }
                    for (; x < w; x++)
                    {
                        int db = a[x * 4] - b[x * 4], dg = a[x * 4 + 1] - b[x * 4 + 1], dr = a[x * 4 + 2] - b[x * 4 + 2];
                        to[x] = db * db + 2 * dg * dg + dr * dr;
                    }
                }
            }
        });
    }

    /// <summary>Two 64-bit numbers a half, each made into the same 16 bits four times over.</summary>
    private static readonly Vector256<byte> Pairs = Vector256.Create((byte)0, 1, 0, 1, 0, 1, 0, 1, 8, 9, 8, 9, 8, 9, 8, 9, 0, 1, 0, 1, 0, 1, 0, 1, 8, 9, 8, 9, 8, 9, 8, 9);

    /// <summary>
    /// Where few neighbours agreed (something moves there), grain is left: it is smoothed among the pixels round it that
    /// are nearly the same, so that edges stay.
    /// </summary>
    private static void Soften(byte[] px, int w, int h, byte[] all, int most, float[] usual, double strength)
    {
        float want = Math.Min(most, 2 + (float)(3 * strength)), part = (float)Math.Min(1, 0.4 + strength);
        var lacks = Enumerable.Range(0, 256).Select(v => Math.Clamp((want - v / (float)Whole) / (want - 1), 0, 1)).ToArray();
        byte[]? from = null;
        var gate = new object();
        Parallel.For(0, h, y =>
        {
            for (int x = 0, i = y * w; x < w; x++, i++)
            {
                float lack = lacks[all[i]];
                if (lack < 0.05f) continue;
                byte[] old = Volatile.Read(ref from) ?? Copy();
                int o = i * 4;
                float b0 = old[o], g0 = old[o + 1], r0 = old[o + 2], per = usual[(int)(b0 + 2 * g0 + r0) >> 2] / 2.2f, sb = 0, sg = 0, sr = 0, sum = 0;
                for (int dy = -2; dy <= 2; dy++)
                {
                    int row = Math.Clamp(y + dy, 0, h - 1) * w;
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int q = (row + Math.Clamp(x + dx, 0, w - 1)) * 4;
                        float b = old[q], g = old[q + 1], r = old[q + 2], db = b - b0, dg = g - g0, dr = r - r0, off = (db * db + 2 * dg * dg + dr * dr) * 0.25f * per;
                        float k = Near[(dy + 2) * 5 + dx + 2] / (1 + off * off);
                        sb += k * b; sg += k * g; sr += k * r; sum += k;
                    }
                }
                float share = lack * part / sum, stay = 1 - lack * part;
                px[o] = (byte)(b0 * stay + sb * share + 0.5f); px[o + 1] = (byte)(g0 * stay + sg * share + 0.5f); px[o + 2] = (byte)(r0 * stay + sr * share + 0.5f);
            }
        });

        // Before the first pixel is changed: whoever comes first copies, the others wait.
        byte[] Copy() { lock (gate) { if (from is null) Volatile.Write(ref from, (byte[])px.Clone()); return from!; } }
    }

    private static readonly float[] Near = Enumerable.Range(0, 25).Select(i => (float)Math.Exp(-((i % 5 - 2) * (i % 5 - 2) + (i / 5 - 2) * (i / 5 - 2)) / 4.5)).ToArray();
}
