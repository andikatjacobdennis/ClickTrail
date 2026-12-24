using System.Collections.Concurrent;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>The effects of light and of old pictures: flares and rays at a light, film and its grain, bursts of a glitch, few levels of colour.</summary>
internal static partial class PixelEffectWork
{
    /// <summary>How much of a light at a point is seen: all of it inside the frame, less and less as it goes out, none a little past the edge.</summary>
    private static double Seen(double x, double y, int w, int h)
    {
        double past = Math.Max(Math.Max(-x, x - w), Math.Max(-y, y - h));
        return past <= 0 ? 1 : Math.Pow(Math.Clamp(1 - past / (h * 0.16), 0, 1), 2);
    }

    private static byte Lit(byte v, double k) => (byte)(255.5 - (255 - v) * (1 - Math.Clamp(k, 0, 1)));

    // ------------------------------------------------------------------ at a light

    private static byte[] Flare(byte[] px, int w, int h, double lx, double ly, double much, double u, (double R, double G, double B) tint)
    {
        much *= Seen(lx, ly, w, h);
        if (much <= 0.002) return px;
        double cx = w / 2.0, cy = h / 2.0;
        // Rings and discs along the line from the light through the middle: how far along, how large, how strong, their colour.
        var ghosts = new (double At, double R, double K, double Red, double Green, double Blue, bool Ring)[]
        {
            (0.35, 26, 0.16, 1.0, 0.8, 0.5, false), (0.62, 46, 0.09, 0.5, 0.9, 1.0, true), (0.9, 20, 0.14, 0.6, 1.0, 0.7, false), (1.25, 70, 0.07, 1.0, 0.6, 0.8, true), (1.6, 120, 0.05, 0.5, 0.7, 1.0, false), (1.9, 38, 0.10, 1.0, 0.85, 0.55, true),
        };
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double dx = (x - lx) / u, dy = (y - ly) / u, d = Math.Sqrt(dx * dx + dy * dy);
                double core = Math.Exp(-d * d / 900) * 0.95 + 0.34 * Math.Exp(-d / 130) + 0.12 * Math.Exp(-d / 420);
                double streak = 0.36 * Math.Exp(-Math.Abs(dy) / 3.2) * Math.Exp(-Math.Abs(dx) / 420);
                double angle = Math.Atan2(dy, dx), rays = 0.10 * Math.Pow(Math.Abs(Math.Cos(angle * 4 + 0.3)), 24) * Math.Exp(-d / 170);
                double red = core + streak * 0.7 + rays, green = core * 0.93 + streak * 0.85 + rays, blue = core * 0.78 + streak + rays;
                foreach (var g in ghosts)
                {
                    double gx = lx + (cx - lx) * g.At, gy = ly + (cy - ly) * g.At;
                    double q = Math.Sqrt((x - gx) * (x - gx) + (y - gy) * (y - gy)) / (g.R * u);
                    if (q > 1.15) continue;
                    double k = g.K * (g.Ring ? Math.Exp(-Math.Pow((q - 0.9) * 9, 2)) + 0.25 * Math.Clamp((1 - q) * 6, 0, 1) : Math.Clamp((1 - q) * 5, 0, 1));
                    red += k * g.Red; green += k * g.Green; blue += k * g.Blue;
                }
                int i = (y * w + x) * 4;
                to[i] = Lit(px[i], blue * much * tint.B); to[i + 1] = Lit(px[i + 1], green * much * tint.G); to[i + 2] = Lit(px[i + 2], red * much * tint.R); to[i + 3] = px[i + 3];
            }
        });
        return to;
    }

    /// <summary>Long thin rays that cross in a light: bright and wide at it, thinner and fainter on their way out.</summary>
    private static byte[] Streaks(byte[] px, int w, int h, double lx, double ly, double much, int count, double size, double angle, double u, (double R, double G, double B) tint)
    {
        much *= Seen(lx, ly, w, h);
        double far = size * w;
        if (much <= 0.002 || far < 2) return px;
        var ways = Enumerable.Range(0, count).Select(i => (angle + 180.0 * i / count) * Math.PI / 180).Select(a => (Cos: Math.Cos(a), Sin: Math.Sin(a))).ToArray();
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double dx = x + 0.5 - lx, dy = y + 0.5 - ly, d = Math.Sqrt(dx * dx + dy * dy) / u;
                double light = Math.Exp(-d * d / 420) + 0.22 * Math.Exp(-d / 60);
                foreach (var (cos, sin) in ways)
                {
                    double along = Math.Abs(dx * cos + dy * sin) / far, across = Math.Abs(dy * cos - dx * sin) / u;
                    if (along >= 1 || across > 46) continue;
                    double left = 1 - along, wide = 0.7 + 3.2 * left * left;
                    light += 0.85 * left * left * Math.Exp(-across * across / (wide * wide)) + 0.13 * left * left * left * Math.Exp(-across / 11);
                }
                int i = (y * w + x) * 4;
                light *= much;
                to[i] = Lit(px[i], light * tint.B); to[i + 1] = Lit(px[i + 1], light * tint.G); to[i + 2] = Lit(px[i + 2], light * tint.R); to[i + 3] = px[i + 3];
            }
        });
        return to;
    }

    // ------------------------------------------------------------------ film

    /// <summary>A square of soft noise that fits onto itself on every side, -127 to 127, by how large its grains are.</summary>
    private static readonly ConcurrentDictionary<(int Size, int Seed), sbyte[]> Noises = new();
    private const int NoiseSide = 512;

    private static sbyte[] NoiseOf(double size, int seed) => Noises.GetOrAdd(((int)Math.Round(Math.Clamp(size, 0.5, 16) * 8), seed), key =>
    {
        // Two layers: grains of the size asked for, and finer ones among them.
        var sum = new double[NoiseSide * NoiseSide];
        double size1 = key.Size / 8.0;
        foreach (var (grain, share, which) in new[] { (size1, 0.75, 1u), (Math.Max(1, size1 / 2), 0.45, 2u) })
        {
            int cells = Math.Max(4, (int)Math.Round(NoiseSide / grain));
            double step = cells / (double)NoiseSide;
            for (int y = 0; y < NoiseSide; y++)
                for (int x = 0; x < NoiseSide; x++)
                {
                    double fx = x * step, fy = y * step;
                    int x0 = (int)fx, y0 = (int)fy;
                    fx -= x0; fy -= y0;
                    double At(int cx, int cy) => Chance((uint)(cx % cells), (uint)(cy % cells), (uint)key.Seed * 31 + which) * 2 - 1;
                    double top = At(x0, y0) + (At(x0 + 1, y0) - At(x0, y0)) * fx, low = At(x0, y0 + 1) + (At(x0 + 1, y0 + 1) - At(x0, y0 + 1)) * fx;
                    sum[y * NoiseSide + x] += (top + (low - top) * fy) * share;
                }
        }
        double spread = Math.Sqrt(sum.Sum(v => v * v) / sum.Length);
        return sum.Select(v => (sbyte)Math.Clamp(Math.Round(v / Math.Max(1e-6, spread) * 42), -127, 127)).ToArray();
    });

    /// <summary>Fine grain, strongest in the middle tones, a new one 24 times a second.</summary>
    private static byte[] Grain(byte[] px, int w, int h, double much, double size, double colour, double t, int seed, double u)
    {
        uint shot = (uint)Math.Max(0, Math.Floor(t * 24 + 1e-6)), s = (uint)seed * 53;
        var noise = NoiseOf(size * u, seed);
        // The square is laid somewhere else for every picture, and turned over for half of them.
        (int X, int Y, bool Over) Laid(uint what) => ((int)(Chance(shot, what, s) * NoiseSide), (int)(Chance(shot, what + 1, s) * NoiseSide), Chance(shot, what + 2, s) < 0.5);
        var (all, red, blue) = (Laid(1), Laid(5), Laid(9));
        // In a small picture several grains fall into one pixel and even out, as they do when a large picture is made small.
        double strong = 15 * much / 42 * Math.Min(1, size * u);
        colour = Math.Clamp(colour, 0, 1);
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4, l = (px[i + 2] * 77 + px[i + 1] * 150 + px[i] * 29) >> 8;
                double k = strong * (1 - Math.Pow(l / 127.5 - 1, 2) * 0.72) * px[i + 3] / 255, n = At(all);
                double r = n, b = n;
                if (colour > 0) { r += (At(red) - n) * colour; b += (At(blue) - n) * colour; }
                to[i] = (byte)Math.Clamp(Math.Round(px[i] + b * k), 0, px[i + 3]);
                to[i + 1] = (byte)Math.Clamp(Math.Round(px[i + 1] + n * k), 0, px[i + 3]);
                to[i + 2] = (byte)Math.Clamp(Math.Round(px[i + 2] + r * k), 0, px[i + 3]);
                to[i + 3] = px[i + 3];
                int At((int X, int Y, bool Over) laid) => noise[((y + laid.Y) & (NoiseSide - 1)) * NoiseSide + (((laid.Over ? w - x : x) + laid.X) & (NoiseSide - 1))];
            }
        });
        return to;
    }

    /// <summary>
    /// The warm light round bright edges: what is very bright shines through the film, back from behind it, and colours what
    /// is beside it. Only what is around the bright parts, not they themselves.
    /// </summary>
    private static byte[] WarmLight(byte[] px, int w, int h, double much, double u)
    {
        if (much <= 0.01) return px;
        var bright = Each(px, w, h, (ref byte b, ref byte g, ref byte r, byte a) =>
        {
            int l = (r * 77 + g * 150 + b * 29) >> 8, k = Math.Clamp((l - 168) * 255 / 70, 0, 255);
            (b, g, r) = ((byte)k, (byte)k, (byte)k);
        });
        var near = PixelBlur.Blur(bright, w, h, Math.Max(1, 7 * u));
        var wide = PixelBlur.Blur(bright, w, h, Math.Max(1, 26 * u));
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            for (int i = y * w * 4, end = i + w * 4; i < end; i += 4)
            {
                double k = Math.Max(0, (near[i] * 0.75 + wide[i] * 0.55 - bright[i]) / 255.0) * much;
                to[i] = Lit(px[i], k * 0.10); to[i + 1] = Lit(px[i + 1], k * 0.38); to[i + 2] = Lit(px[i + 2], k * 1.05); to[i + 3] = px[i + 3];
            }
        });
        return to;
    }

    private static byte[] Film(byte[] px, Recipe r)
    {
        int w = r.Width, h = r.Height, seed = (int)r.Setting("seed");
        double much = Math.Min(1, r.Much), t = r.Seconds, u = r.U;
        double Much(string name, double most) => much * Math.Clamp(r.Setting(name), 0, most);
        // An old film runs at 18 pictures a second: its marks change that often.
        uint shot = (uint)Math.Floor(t * 18), s = (uint)seed * 97;
        double weaveX = (Chance(shot, 1, s) - 0.5) * 3.2 * u * Much("wobble", 5), weaveY = (Chance(shot, 2, s) - 0.5) * 2.4 * u * Much("wobble", 5);
        double light = 1 - Much("flicker", 3) * (0.03 + 0.10 * Chance(shot, 3, s)), grains = Much("grain", 3), brown = Much("brown", 1);
        var to = WarmLight(px, w, h, Much("glow", 2), u);
        if (brown > 0) to = Matrix3(to, w, h, brown * 0.55, 0.5, 0.42, 0.12, 0.32, 0.55, 0.12, 0.25, 0.42, 0.22);
        if (Math.Abs(weaveX) + Math.Abs(weaveY) > 0.05) { var from = to; to = Moved(from, w, h, (x, y) => (x + weaveX, y + weaveY)); }
        else if (ReferenceEquals(to, px)) to = (byte[])px.Clone();
        double rx = w / 2.0, ry = h / 2.0;
        int cell = Math.Max(1, (int)Math.Round(1.9 * u));
        double fine = 0.11 * grains * Math.Min(1, 1.9 * u);
        Parallel.For(0, h, y =>
        {
            double dy = (y - ry) / ry;
            for (int x = 0; x < w; x++)
            {
                // Darker corners that begin so softly that no edge is seen.
                double dx = (x - rx) / rx, dark = Math.Clamp(((dx * dx + dy * dy) / 2 - 0.12) / 0.88, 0, 1);
                int i = (y * w + x) * 4, k = (int)(256 * light * (1 - much * 0.4 * dark * dark));
                // Grain: coarse, a new one on every picture.
                int grain = (int)(((int)(Hash((uint)(x / cell), (uint)(y / cell), shot + s) & 0xFF) - 127) * fine);
                for (int c = 0; c < 3; c++) to[i + c] = (byte)Math.Clamp((to[i + c] * k >> 8) + grain * to[i + 3] / 255, 0, to[i + 3]);
            }
        });
        // Dust: specks, and now and then a hair that has got into the gate.
        double dust = Much("dust", 3);
        int specks = (int)(dust * (3 + 9 * Chance(shot, 4, s)));
        for (uint n = 0; n < specks; n++)
        {
            double x = Chance(shot, 10 + n * 4, s) * w, y = Chance(shot, 11 + n * 4, s) * h, size = (1 + 4.5 * Math.Pow(Chance(shot, 12 + n * 4, s), 3)) * u;
            int tone = Chance(shot, 13 + n * 4, s) < 0.7 ? 20 : 235;
            Spot(to, w, h, x, y, size, tone, 0.75 * Math.Min(1, dust));
            // Not round: a second, smaller piece beside the first.
            if (size > 1.8 * u) Spot(to, w, h, x + size * (Chance(shot, 14 + n * 4, s) - 0.5) * 2, y + size * 0.7, size * 0.6, tone, 0.75 * Math.Min(1, dust));
        }
        uint gate = (uint)Math.Floor(t * 2.2);
        if (Chance(gate, 40, s) < 0.35 * dust)
        {
            double x = Chance(gate, 41, s) * w, y = Chance(gate, 42, s) * h, turn = Chance(gate, 43, s) * 2 * Math.PI, bend = (Chance(gate, 44, s) - 0.5) * 0.09, far = (30 + 90 * Chance(gate, 45, s)) * u;
            for (double gone = 0; gone < far; gone += Math.Max(0.8, u)) { Spot(to, w, h, x, y, 0.75 * u, 24, 0.7 * Math.Min(1, dust)); x += Math.Cos(turn) * Math.Max(0.8, u); y += Math.Sin(turn) * Math.Max(0.8, u); turn += bend; }
        }
        // And scratches, some way down the picture or all of it.
        double scratches = Much("scratches", 3);
        int thick = Math.Max(1, (int)Math.Round(1.2 * u));
        double seen = 0.4 * Math.Min(1, scratches) * Math.Min(1, 1.2 * u);
        for (uint n = 0; n < (int)Math.Ceiling(2 * scratches - 1e-9); n++)
        {
            uint lasts = (uint)Math.Floor(t * 1.3 + n * 0.5);
            if (Chance(lasts, 60 + n * 9, s) > 0.45) continue;
            double x = Chance(lasts, 62 + n * 9, s) * w + Motion.Wander(t * 2, seed + (int)n) * 6 * u;
            int at = (int)x, tone = Chance(lasts, 64 + n * 9, s) < 0.5 ? 235 : 30;
            if (at < 1 || at >= w - thick) continue;
            for (int y = 0; y < h; y++)
            {
                if (Chance((uint)(y / Math.Max(1, (int)(9 * u))), lasts, s + 5) < 0.18) continue;
                for (int a = 0; a < thick; a++)
                {
                    int i = (y * w + at + a) * 4;
                    for (int c = 0; c < 3; c++) to[i + c] = (byte)(to[i + c] + (tone - to[i + c]) * seen);
                }
            }
        }
        return to;
    }

    // ------------------------------------------------------------------ a glitch, and few levels

    /// <param name="run">How many bursts have started since it began.</param>
    private static byte[] Glitch(byte[] px, int w, int h, double size, double split, double run, double seconds, int seed, double u)
    {
        double strong = GlitchBursts.At(run, seed);
        if (strong <= 0 || size < 1) return px;
        // Within a burst the strips change twelve times a second.
        uint tick = (uint)Math.Max(0, Math.Floor(seconds * 12));
        var shift = new int[h];
        for (int y = 0; y < h;)
        {
            int tall = Math.Max(2, (int)((4 + 90 * Math.Pow(Chance((uint)(y / u), tick, (uint)seed + 3), 2)) * u));
            int by = Chance((uint)(y / u), tick, (uint)seed + 4) < 0.42 ? (int)((Chance((uint)(y / u), tick, (uint)seed + 5) - 0.5) * 2 * size * strong) : 0;
            for (int k = 0; k < tall && y < h; k++, y++) shift[y] = by;
        }
        int apart = (int)Math.Round(size * 0.22 * strong * Math.Clamp(split, 0, 6));
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = (row + x) * 4, at = x - shift[y];
                int g = (row + Math.Clamp(at, 0, w - 1)) * 4, r = (row + Math.Clamp(at - apart, 0, w - 1)) * 4, b = (row + Math.Clamp(at + apart, 0, w - 1)) * 4;
                to[i] = px[b]; to[i + 1] = px[g + 1]; to[i + 2] = px[r + 2]; to[i + 3] = px[g + 3];
            }
        });
        return to;
    }

    /// <param name="levels">How many levels each colour has; between two whole numbers it is on its way from one to the other.</param>
    private static byte[] Posterized(byte[] px, int w, int h, double levels, double much)
    {
        // In shares of the pixel's strength, so see-through parts keep their steps.
        var map = new byte[256];
        int few = (int)Math.Floor(levels), many = few + 1;
        double part = levels - few;
        static double Step(double v, int n) => Math.Round(v * (n - 1)) / (n - 1);
        for (int v = 0; v < 256; v++) { double x = v / 255.0; map[v] = (byte)Math.Round(v + ((Step(x, few) * (1 - part) + Step(x, many) * part) * 255 - v) * much); }
        return Each(px, w, h, (ref byte b, ref byte g, ref byte r, byte a) =>
        {
            if (a == 255) { b = map[b]; g = map[g]; r = map[r]; }
            else if (a > 0) { b = (byte)(map[Math.Min(255, b * 255 / a)] * a / 255); g = (byte)(map[Math.Min(255, g * 255 / a)] * a / 255); r = (byte)(map[Math.Min(255, r * 255 / a)] * a / 255); }
        });
    }
}
