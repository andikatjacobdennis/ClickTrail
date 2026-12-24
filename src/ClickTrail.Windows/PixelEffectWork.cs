using System.Globalization;
using System.Runtime.CompilerServices;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The work behind <see cref="PixelEffects"/>: each takes a frame's pixels (premultiplied BGRA) and gives new ones. The
/// same pixels, settings and time always give the same result.
/// </summary>
internal static partial class PixelEffectWork
{
    /// <summary>What an effect is made with.</summary>
    /// <param name="Much">How much of it, 0 to 1 (some go on past 1).</param>
    /// <param name="U">A pixel at full HD, in this frame's pixels.</param>
    /// <param name="Seconds">The time of an effect that moves on its own.</param>
    /// <param name="Run">How far an effect with a speed has run since it began: its time times its speed.</param>
    /// <param name="Tint">The colour of its light (null: its own).</param>
    public sealed record Recipe(string Effect, double Much, int Width, int Height, double U, double Seconds, double Run, Func<string, double> Setting, ColourLut? Table = null, (byte R, byte G, byte B)? Tint = null)
    {
        public string Name(IEnumerable<string> settings) => string.Create(CultureInfo.InvariantCulture, $"{Effect}|{Much:R}|{U:R}|{Seconds:R}|{Run:R}|{Tint}|") + string.Join(",", settings.Select(s => Setting(s).ToString("R", CultureInfo.InvariantCulture)));

        /// <summary>Its colour as shares of light, or the usual one.</summary>
        internal (double R, double G, double B) Light(double r, double g, double b) => Tint is { } t ? (t.R / 255.0, t.G / 255.0, t.B / 255.0) : (r, g, b);
    }

    /// <summary>True for the effects that move on their own from frame to frame.</summary>
    public static bool Moves(string effect) => effect is "ripple" or "heat" or "glitch" or "film" or "tape" or "tv" or "grain";

    public static byte[] Apply(byte[] px, Recipe r)
    {
        int w = r.Width, h = r.Height;
        double much = r.Much, m1 = Math.Min(1, much);
        double S(string name) => r.Setting(name);
        switch (r.Effect)
        {
            case "blur": return PixelBlur.Blur(px, w, h, S("size") * much * r.U);
            case "motion-blur": { double a = S("angle") * Math.PI / 180, far = S("size") * much * r.U; return Along(px, w, h, Math.Cos(a) * far, Math.Sin(a) * far); }
            case "spin-blur": return Spun(px, w, h, S("x") * w, S("y") * h, S("angle") * much, 0);
            case "rush": return Spun(px, w, h, S("x") * w, S("y") * h, 0, S("size") * much);
            case "tilt-shift": return TiltShift(px, w, h, S("y") * h, S("band") * h, S("angle"), S("size") * much * r.U);
            case "zoom": { double k = 1 + (S("scale") - 1) * m1; return Zoomed(px, w, h, S("x"), S("y"), k); }
            case "lens": return Lens(px, w, h, S("x") * w, S("y") * h, S("size") * h * m1, S("scale"), r.U);
            case "dim": { int k = (int)Math.Round(256 * (1 + (S("to") - 1) * m1)); return Each(px, w, h, (ref byte b, ref byte g, ref byte red, byte a) => { b = (byte)(b * k >> 8); g = (byte)(g * k >> 8); red = (byte)(red * k >> 8); }); }
            case "look": return r.Table is { } table ? Mixed(px, Graded(px, table), m1) : px;
            case "grey": { double kr = S("red"), kg = S("green"), kb = S("blue"); return Matrix3(px, w, h, m1, kr, kg, kb, kr, kg, kb, kr, kg, kb); }
            case "sepia": return Matrix3(px, w, h, m1, 0.393, 0.769, 0.189, 0.349, 0.686, 0.168, 0.272, 0.534, 0.131);
            case "warm": return Matrix3(px, w, h, m1, 1.08, 0.03, 0, 0, 1.0, 0, 0, 0, 0.8);
            case "cool": return Matrix3(px, w, h, m1, 0.84, 0, 0, 0, 0.98, 0.02, 0, 0.03, 1.1);
            case "negative": { int k = (int)Math.Round(256 * m1); return Each(px, w, h, (ref byte b, ref byte g, ref byte red, byte a) => { b += (byte)((a - 2 * b) * k >> 8); g += (byte)((a - 2 * g) * k >> 8); red += (byte)((a - 2 * red) * k >> 8); }); }
            case "posterize": return Posterized(px, w, h, Math.Clamp(S("levels"), 2, 64), m1);
            case "pixelate": return Blocks(px, w, h, Math.Max(1, (int)Math.Round(S("size") * much * r.U)));
            case "glow": return Glow(px, w, h, S("from"), S("size") * r.U, much);
            case "ripple": return Ripple(px, w, h, S("x") * w, S("y") * h, S("size") * much * r.U, r.Run, r.U);
            case "heat": return Heat(px, w, h, S("size") * much * r.U, r.Run, r.U);
            case "frost": return Frost(px, w, h, S("size") * m1 * r.U, S("grain") * m1, r.U);
            case "fisheye": return Fisheye(px, w, h, S("x") * w, S("y") * h, much);
            case "mirror": return Mirror(px, w, h, S("angle"), m1);
            case "kaleidoscope": return Kaleidoscope(px, w, h, Math.Clamp((int)Math.Round(S("parts")), 2, 24), S("angle"), m1);
            case "split": { double a = S("angle") * Math.PI / 180, far = S("size") * much * r.U; return Split(px, w, h, Math.Cos(a) * far, Math.Sin(a) * far); }
            case "glitch": return Glitch(px, w, h, S("size") * much * r.U, S("split"), r.Run, r.Seconds, (int)S("seed"), r.U);
            case "film": return Film(px, r);
            case "tape": return Tape(px, w, h, m1, r.Seconds, (int)S("seed"), r.U, Math.Clamp(S("bleed"), 0, 4), Math.Clamp(S("soft"), 0, 4), Math.Clamp(S("noise"), 0, 3));
            case "tv": return Tv(px, w, h, m1, r.Seconds, r.U, Math.Clamp(S("lines"), 0, 2), Math.Clamp(S("curve"), 0, 3), Math.Clamp(S("glow"), 0, 3));
            case "grain": return Grain(px, w, h, much, S("size"), S("color"), r.Seconds, (int)S("seed"), r.U);
            case "vignette": return Vignette(px, w, h, much);
            case "sketch": return Sketch(px, w, h, m1, r.U);
            case "flare": return Flare(px, w, h, S("x") * w, S("y") * h, much, r.U, r.Light(1, 1, 1));
            case "streaks": return Streaks(px, w, h, S("x") * w, S("y") * h, much, Math.Clamp((int)Math.Round(S("count")), 1, 8), Math.Clamp(S("size"), 0, 3), S("angle"), r.U, r.Light(1, 0.94, 0.82));
            default: return px;
        }
    }

    // ------------------------------------------------------------------ one pixel at a time

    private delegate void OnPixel(ref byte b, ref byte g, ref byte r, byte a);

    private static byte[] Each(byte[] px, int w, int h, OnPixel change)
    {
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            int from = y * w * 4;
            Buffer.BlockCopy(px, from, to, from, w * 4);
            for (int i = from, end = from + w * 4; i < end; i += 4) change(ref to[i], ref to[i + 1], ref to[i + 2], to[i + 3]);
        });
        return to;
    }

    /// <summary>Each colour made of the three it was, mixed with what was there by <paramref name="much"/> (rows: red, green, blue of the new from red, green, blue of the old).</summary>
    private static byte[] Matrix3(byte[] px, int w, int h, double much, double rr, double rg, double rb, double gr, double gg, double gb, double br, double bg, double bb)
    {
        static int K(double own, double v, double much) => (int)Math.Round(4096 * (own + (v - own) * much));
        int a = K(1, rr, much), b = K(0, rg, much), c = K(0, rb, much), d = K(0, gr, much), e = K(1, gg, much), f = K(0, gb, much), g = K(0, br, much), i = K(0, bg, much), j = K(1, bb, much);
        return Each(px, w, h, (ref byte blue, ref byte green, ref byte red, byte alpha) =>
        {
            int R = red, G = green, B = blue;
            red = Clip(R * a + G * b + B * c, alpha); green = Clip(R * d + G * e + B * f, alpha); blue = Clip(R * g + G * i + B * j, alpha);
        });
        static byte Clip(int v, byte alpha) => (byte)Math.Clamp((v + 2048) >> 12, 0, alpha);
    }

    /// <summary>Two pictures mixed: the second <paramref name="share"/> of the way in.</summary>
    public static byte[] Mixed(byte[] a, byte[] b, double share)
    {
        if (share >= 1) return b;
        if (share <= 0) return a;
        int k = (int)Math.Round(share * 256);
        var to = GC.AllocateUninitializedArray<byte>(a.Length);
        const int part = 1 << 16;
        Parallel.For(0, (a.Length + part - 1) / part, n =>
        {
            for (int i = n * part, end = Math.Min(a.Length, i + part); i < end; i++) to[i] = (byte)(a[i] + (((b[i] - a[i]) * k + 128) >> 8));
        });
        return to;
    }

    private static byte[] Graded(byte[] px, ColourLut table)
    {
        var to = (byte[])px.Clone();
        new FrameGrader().Apply(to, table);
        return to;
    }

    /// <summary>The picture's shape in one colour: its strength (alpha), times <paramref name="strength"/>.</summary>
    public static byte[] Tinted(byte[] px, byte r, byte g, byte b, double strength)
    {
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        int k = (int)Math.Round(strength * 256);
        for (int i = 0; i < px.Length; i += 4)
        {
            int a = Math.Min(255, px[i + 3] * k >> 8);
            to[i] = (byte)(b * a / 255); to[i + 1] = (byte)(g * a / 255); to[i + 2] = (byte)(r * a / 255); to[i + 3] = (byte)a;
        }
        return to;
    }

    private static byte[] Vignette(byte[] px, int w, int h, double much)
    {
        double rx = w / 2.0, ry = h / 2.0;
        var across = new double[w];
        for (int x = 0; x < w; x++) across[x] = Math.Pow((x + 0.5 - rx) / rx, 2);
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            double dy = Math.Pow((y + 0.5 - ry) / ry, 2);
            for (int x = 0; x < w; x++)
            {
                double d = (across[x] + dy) / 2, dark = Math.Clamp((d - 0.28) / 0.72, 0, 1);
                int k = (int)(256 * (1 - Math.Min(1, much) * 0.85 * dark * dark * (3 - 2 * dark))), i = (y * w + x) * 4;
                to[i] = (byte)(px[i] * k >> 8); to[i + 1] = (byte)(px[i + 1] * k >> 8); to[i + 2] = (byte)(px[i + 2] * k >> 8); to[i + 3] = px[i + 3];
            }
        });
        return to;
    }

    // ------------------------------------------------------------------ one picture on another

    /// <summary>A picture put on another by a blend mode; both are whole frames, premultiplied.</summary>
    public static byte[] Blended(byte[] under, byte[] over, ElementBlend mode)
    {
        var to = GC.AllocateUninitializedArray<byte>(under.Length);
        const int part = 1 << 16;
        Parallel.For(0, (under.Length + part - 1) / part, n =>
        {
            for (int i = n * part, end = Math.Min(under.Length, i + part); i < end; i += 4)
            {
                int a = over[i + 3];
                if (a == 0) { Unsafe.WriteUnaligned(ref to[i], Unsafe.ReadUnaligned<int>(ref under[i])); continue; }
                int back = under[i + 3];
                for (int c = 0; c < 3; c++)
                {
                    // The colours without their strength, 0 to 255.
                    double s = Math.Min(255.0, over[i + c] * 255.0 / a), b = back == 0 ? 0 : Math.Min(255.0, under[i + c] * 255.0 / back);
                    double mixed = Blend(b / 255, s / 255, mode) * 255;
                    // Where nothing is beneath, the colour itself shows.
                    double shown = s + (mixed - s) * back / 255.0;
                    to[i + c] = (byte)Math.Clamp(under[i + c] * (255 - a) / 255.0 + shown * a / 255.0 + 0.5, 0, 255);
                }
                to[i + 3] = (byte)(back + a - back * a / 255);
            }
        });
        return to;
    }

    private static double Blend(double b, double s, ElementBlend mode) => mode switch
    {
        ElementBlend.Screen => 1 - (1 - b) * (1 - s),
        ElementBlend.Multiply => b * s,
        ElementBlend.Overlay => b <= 0.5 ? 2 * b * s : 1 - 2 * (1 - b) * (1 - s),
        ElementBlend.Add => Math.Min(1, b + s),
        ElementBlend.Darken => Math.Min(b, s),
        ElementBlend.Lighten => Math.Max(b, s),
        ElementBlend.Difference => Math.Abs(b - s),
        ElementBlend.SoftLight => s <= 0.5 ? b - (1 - 2 * s) * b * (1 - b) : b + (2 * s - 1) * ((b <= 0.25 ? ((16 * b - 12) * b + 4) * b : Math.Sqrt(b)) - b),
        _ => s,
    };

    // ------------------------------------------------------------------ pixels taken from other places

    /// <summary>Each pixel taken from another place of the picture, given in pixels; between pixels they are mixed, past the edge the edge is used.</summary>
    private static byte[] Moved(byte[] px, int w, int h, Func<int, int, (double X, double Y)> from)
    {
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                var (sx, sy) = from(x, y);
                Take(px, w, h, sx, sy, to, (y * w + x) * 4);
            }
        });
        return to;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Take(byte[] px, int w, int h, double sx, double sy, byte[] to, int o)
    {
        sx = Math.Clamp(sx, 0, w - 1); sy = Math.Clamp(sy, 0, h - 1);
        int x0 = (int)sx, y0 = (int)sy, x1 = Math.Min(w - 1, x0 + 1), y1 = Math.Min(h - 1, y0 + 1);
        int fx = (int)((sx - x0) * 256), fy = (int)((sy - y0) * 256);
        int a = (y0 * w + x0) * 4, b = (y0 * w + x1) * 4, c = (y1 * w + x0) * 4, d = (y1 * w + x1) * 4;
        for (int k = 0; k < 4; k++)
        {
            int top = px[a + k] * (256 - fx) + px[b + k] * fx, low = px[c + k] * (256 - fx) + px[d + k] * fx;
            to[o + k] = (byte)((top * (256 - fy) + low * fy + 32768) >> 16);
        }
    }

    private static byte[] Zoomed(byte[] px, int w, int h, double x, double y, double k)
    {
        if (Math.Abs(k - 1) < 1e-6) return px;
        double half = 0.5 / Math.Max(1, k), cx = Math.Clamp(x, half, 1 - half) * w, cy = Math.Clamp(y, half, 1 - half) * h;
        return Moved(px, w, h, (px1, py1) => (cx + (px1 + 0.5 - w / 2.0) / k - 0.5, cy + (py1 + 0.5 - h / 2.0) / k - 0.5));
    }

    /// <summary>The mean of the picture along a straight way: halved step by step, so a long blur costs a handful of passes.</summary>
    private static byte[] Along(byte[] px, int w, int h, double dx, double dy)
    {
        double far = Math.Sqrt(dx * dx + dy * dy);
        if (far < 1) return px;
        int passes = Math.Clamp((int)Math.Ceiling(Math.Log2(far)), 1, 8);
        for (int p = 0; p < passes; p++)
        {
            double k = 0.5 / (1 << (p + 1));
            double ox = dx * k, oy = dy * k;
            px = Two(px, w, h, (x, y) => (x - ox, y - oy), (x, y) => (x + ox, y + oy));
        }
        return px;
    }

    /// <summary>The mean of two pictures taken from the same one.</summary>
    private static byte[] Two(byte[] px, int w, int h, Func<int, int, (double X, double Y)> one, Func<int, int, (double X, double Y)> other)
    {
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, () => new byte[8], (y, _, two) =>
        {
            for (int x = 0; x < w; x++)
            {
                var (ax, ay) = one(x, y);
                var (bx, by) = other(x, y);
                Take(px, w, h, ax, ay, two, 0);
                Take(px, w, h, bx, by, two, 4);
                int o = (y * w + x) * 4;
                for (int k = 0; k < 4; k++) to[o + k] = (byte)((two[k] + two[4 + k] + 1) >> 1);
            }
            return two;
        }, _ => { });
        return to;
    }

    /// <summary>Blurred round a point (degrees), or toward it (a share of the way).</summary>
    private static byte[] Spun(byte[] px, int w, int h, double cx, double cy, double degrees, double toward)
    {
        double reach = Math.Sqrt(w * (double)w + h * (double)h) / 2, far = Math.Max(Math.Abs(degrees) * Math.PI / 180 * reach, toward * reach);
        if (far < 1) return px;
        int passes = Math.Clamp((int)Math.Ceiling(Math.Log2(far)), 1, 8);
        for (int p = 0; p < passes; p++)
        {
            double k = 0.5 / (1 << (p + 1)), a = degrees * k * Math.PI / 180, s = toward * k;
            double cos = Math.Cos(a), sin = Math.Sin(a);
            px = Two(px, w, h, (x, y) => At(x, y, sin, 1 - s), (x, y) => At(x, y, -sin, 1 + s));
            (double, double) At(int x, int y, double sine, double grow)
            {
                double dx = (x - cx) * grow, dy = (y - cy) * grow;
                return (cx + dx * cos - dy * sine, cy + dx * sine + dy * cos);
            }
        }
        return px;
    }

    private static byte[] TiltShift(byte[] px, int w, int h, double middle, double band, double angle, double size)
    {
        if (size < 1) return px;
        // Two steps of softness, so what is nearly sharp is nearly sharp.
        var some = PixelBlur.Blur(px, w, h, size * 0.45);
        var all = PixelBlur.Blur(px, w, h, size);
        double tan = Math.Tan(Math.Clamp(angle, -60, 60) * Math.PI / 180), ramp = h * 0.28;
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double off = Math.Max(0, Math.Abs(y - middle - (x - w / 2.0) * tan) - band / 2) / ramp;
                double k = Math.Clamp(off, 0, 1) * 2;
                int i = (y * w + x) * 4, share = (int)((k <= 1 ? k : k - 1) * 256);
                var (a, b) = k <= 1 ? (px, some) : (some, all);
                for (int c = 0; c < 4; c++) to[i + c] = (byte)(a[i + c] + (((b[i + c] - a[i + c]) * share + 128) >> 8));
            }
        });
        return to;
    }

    private static byte[] Lens(byte[] px, int w, int h, double cx, double cy, double radius, double scale, double u)
    {
        if (radius < 2) return px;
        var to = (byte[])px.Clone();
        double rim = Math.Max(2, 7 * u), shade = 26 * u;
        int y0 = Math.Max(0, (int)(cy - radius - rim - shade)), y1 = Math.Min(h, (int)(cy + radius + rim + shade * 1.6) + 1), x0 = Math.Max(0, (int)(cx - radius - rim - shade)), x1 = Math.Min(w, (int)(cx + radius + rim + shade) + 1);
        Parallel.For(y0, Math.Max(y0, y1), y =>
        {
            for (int x = x0; x < x1; x++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy, d = Math.Sqrt(dx * dx + dy * dy);
                int i = (y * w + x) * 4;
                if (d < radius)
                {
                    // Flat in the middle, bending in towards the rim.
                    double q = d / radius, k = scale + (1 - scale) * Math.Pow(q, 8) * 0.6;
                    Take(px, w, h, cx + dx / k - 0.5, cy + dy / k - 0.5, to, i);
                    double light = Math.Pow(Math.Max(0, 1 - Math.Sqrt(Math.Pow(dx + radius * 0.35, 2) + Math.Pow(dy + radius * 0.45, 2)) / (radius * 0.8)), 2) * 0.12;
                    for (int c = 0; c < 3; c++) to[i + c] = (byte)(to[i + c] + (255 - to[i + c]) * light);
                }
                double edge = Math.Clamp(rim / 2 + 0.5 - Math.Abs(d - radius - rim / 2), 0, 1);
                if (d >= radius + rim * 0.5)
                {
                    double sdy = dy - 9 * u, sd = Math.Sqrt(dx * dx + sdy * sdy) - radius - rim, dark = Math.Clamp(1 - Math.Max(0, sd) / shade, 0, 1);
                    int k = (int)(256 * (1 - 0.34 * dark * dark * (1 - edge)));
                    for (int c = 0; c < 3; c++) to[i + c] = (byte)(to[i + c] * k >> 8);
                }
                if (edge > 0)
                {
                    double tone = 200 + 50 * Math.Sin(Math.Atan2(dy, dx) * 2 - 0.8);
                    for (int c = 0; c < 3; c++) to[i + c] = (byte)(to[i + c] + (tone - to[i + c]) * edge);
                }
            }
        });
        return to;
    }

    private static byte[] Blocks(byte[] px, int w, int h, int size)
    {
        if (size < 2) return px;
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        // Blocks lie evenly about the middle, so nothing jumps as they grow.
        int ox = ((w / 2) % size) - size, oy = ((h / 2) % size) - size;
        Parallel.For(0, (h - oy + size - 1) / size, row =>
        {
            int y0 = Math.Max(0, oy + row * size), y1 = Math.Min(h, oy + (row + 1) * size);
            if (y1 <= y0) return;
            for (int bx = ox; bx < w; bx += size)
            {
                int x0 = Math.Max(0, bx), x1 = Math.Min(w, bx + size);
                if (x1 <= x0) continue;
                long b = 0, g = 0, r = 0, a = 0;
                for (int y = y0; y < y1; y++)
                    for (int i = (y * w + x0) * 4, end = (y * w + x1) * 4; i < end; i += 4) { b += px[i]; g += px[i + 1]; r += px[i + 2]; a += px[i + 3]; }
                int n = (y1 - y0) * (x1 - x0);
                byte cb = (byte)(b / n), cg = (byte)(g / n), cr = (byte)(r / n), ca = (byte)(a / n);
                for (int y = y0; y < y1; y++)
                    for (int i = (y * w + x0) * 4, end = (y * w + x1) * 4; i < end; i += 4) { to[i] = cb; to[i + 1] = cg; to[i + 2] = cr; to[i + 3] = ca; }
            }
        });
        return to;
    }

    private static byte[] Glow(byte[] px, int w, int h, double from, double size, double much)
    {
        int low = (int)(Math.Clamp(from, 0, 0.98) * 255);
        var bright = Each(px, w, h, (ref byte b, ref byte g, ref byte r, byte a) =>
        {
            int l = (r * 77 + g * 150 + b * 29) >> 8, k = l <= low ? 0 : Math.Min(256, (l - low) * 512 / (255 - low));
            b = (byte)(b * k >> 8); g = (byte)(g * k >> 8); r = (byte)(r * k >> 8);
        });
        var wide = PixelBlur.Blur(bright, w, h, Math.Max(1, size));
        var near = PixelBlur.Blur(bright, w, h, Math.Max(1, size * 0.35));
        int s = (int)Math.Round(much * 256);
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            for (int i = y * w * 4, end = i + w * 4; i < end; i += 4)
            {
                for (int c = 0; c < 3; c++)
                {
                    int add = Math.Min(255, (wide[i + c] + near[i + c]) * s >> 9), v = px[i + c];
                    to[i + c] = (byte)Math.Min(px[i + 3], 255 - (255 - v) * (255 - add) / 255);
                }
                to[i + 3] = px[i + 3];
            }
        });
        return to;
    }

    private static byte[] Ripple(byte[] px, int w, int h, double cx, double cy, double size, double t, double u)
    {
        double length = 90 * u, reach = 760 * u;
        return Moved(px, w, h, (x, y) =>
        {
            double dx = x - cx, dy = y - cy, d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 1e-6) return (x, y);
            double off = size * Math.Exp(-d / reach) * Math.Sin(d / length * 2 * Math.PI - t * 6.5) * Math.Min(1, d / (length * 0.4));
            return (x + dx / d * off, y + dy / d * off);
        });
    }

    private static byte[] Heat(byte[] px, int w, int h, double size, double t, double u)
    {
        // Waves of three lengths rising through the picture: the same all along each row's phase, so quick to work out.
        double a = 2 * Math.PI / (170 * u), b = 2 * Math.PI / (61 * u), c = 2 * Math.PI / (290 * u);
        var across = new double[w];
        for (int x = 0; x < w; x++) across[x] = Math.Sin(x * c + t * 0.9);
        return Moved(px, w, h, (x, y) =>
        {
            double wave = Math.Sin(y * a + t * 5.1 + across[x] * 1.7) * 0.6 + Math.Sin(y * b + t * 8.3 + across[x] * 2.9) * 0.4;
            return (x + wave * size, y + Math.Sin(y * b * 0.7 + t * 6 + across[x]) * size * 0.5);
        });
    }

    private static byte[] Frost(byte[] px, int w, int h, double size, double grain, double u)
    {
        var soft = PixelBlur.Blur(px, w, h, size);
        if (grain <= 0.01) return soft;
        double far = grain * 16 * u;
        int cell = Math.Max(1, (int)Math.Round(1.6 * u));
        return Moved(soft, w, h, (x, y) =>
        {
            uint n = Hash((uint)(x / cell), (uint)(y / cell), 7);
            return (x + ((n & 0xFFFF) / 65535.0 - 0.5) * 2 * far, y + ((n >> 16) / 65535.0 - 0.5) * 2 * far);
        });
    }

    private static byte[] Fisheye(byte[] px, int w, int h, double cx, double cy, double much)
    {
        double radius = Math.Min(w, h) * 0.62, power = 1 + 0.9 * Math.Min(1.5, much);
        return Moved(px, w, h, (x, y) =>
        {
            double dx = x - cx, dy = y - cy, d = Math.Sqrt(dx * dx + dy * dy) / radius;
            if (d >= 1 || d < 1e-9) return (x, y);
            double k = Math.Pow(d, power - 1) * (1 - d) + d;
            return (cx + dx * k, cy + dy * k);
        });
    }

    private static byte[] Mirror(byte[] px, int w, int h, double angle, double much)
    {
        // The line of the mirror goes through the middle; what is past it shows what is before it.
        double a = angle * Math.PI / 180, nx = Math.Cos(a), ny = Math.Sin(a), cx = (w - 1) / 2.0, cy = (h - 1) / 2.0;
        var made = Moved(px, w, h, (x, y) =>
        {
            double d = (x - cx) * nx + (y - cy) * ny;
            // Past the picture's edge it turns back into it.
            return d <= 0 ? (x, y) : (Fold(x - 2 * d * nx, w), Fold(y - 2 * d * ny, h));
        });
        return Mixed(px, made, much);
    }

    /// <summary>A place outside the picture, taken as if it went on as its own mirror picture.</summary>
    private static double Fold(double v, int size)
    {
        double m = size - 1, q = Math.Abs(v) % (2 * m);
        return q > m ? 2 * m - q : q;
    }

    private static byte[] Kaleidoscope(byte[] px, int w, int h, int parts, double angle, double much)
    {
        double slice = 2 * Math.PI / parts, from = angle * Math.PI / 180, cx = w / 2.0, cy = h / 2.0;
        var made = Moved(px, w, h, (x, y) =>
        {
            double dx = x - cx, dy = y - cy, d = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dy, dx) + Math.PI / 2;
            a = a / slice - Math.Floor(a / slice);
            a = (a > 0.5 ? 1 - a : a) * slice + from;
            // Past the picture's edge it turns back into it.
            return (Fold(cx + Math.Cos(a) * d, w), Fold(cy + Math.Sin(a) * d, h));
        });
        return Mixed(px, made, much);
    }

    private static byte[] Split(byte[] px, int w, int h, double dx, double dy)
    {
        int ox = (int)Math.Round(dx), oy = (int)Math.Round(dy);
        if (ox == 0 && oy == 0) return px;
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, y =>
        {
            int yr = Math.Clamp(y - oy, 0, h - 1) * w, yb = Math.Clamp(y + oy, 0, h - 1) * w;
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4, r = (yr + Math.Clamp(x - ox, 0, w - 1)) * 4, b = (yb + Math.Clamp(x + ox, 0, w - 1)) * 4;
                to[i] = px[b]; to[i + 1] = px[i + 1]; to[i + 2] = px[r + 2];
                to[i + 3] = Math.Max(px[i + 3], Math.Max(px[b + 3], px[r + 3]));
            }
        });
        return to;
    }

    // ------------------------------------------------------------------ old films, tapes and screens

    private static uint Hash(uint x, uint y, uint seed)
    {
        uint n = x * 374761393u + y * 668265263u + seed * 2246822519u;
        n = (n ^ (n >> 13)) * 1274126177u;
        n = (n ^ (n >> 16)) * 2654435761u;
        return n ^ (n >> 15);
    }

    private static double Chance(uint x, uint y, uint seed) => Hash(x, y, seed) / (double)uint.MaxValue;

    private static void Spot(byte[] px, int w, int h, double cx, double cy, double r, double tone, double strength)
    {
        for (int y = Math.Max(0, (int)(cy - r - 1)); y <= Math.Min(h - 1, (int)(cy + r + 1)); y++)
            for (int x = Math.Max(0, (int)(cx - r - 1)); x <= Math.Min(w - 1, (int)(cx + r + 1)); x++)
            {
                double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)), k = Math.Clamp(r + 0.5 - d, 0, 1) * strength;
                if (k <= 0) continue;
                int i = (y * w + x) * 4;
                for (int c = 0; c < 3; c++) px[i + c] = (byte)(px[i + c] + (tone - px[i + c]) * k);
            }
    }

    private static byte[] Tape(byte[] px, int w, int h, double much, double t, int seed, double u, double run, double dull, double noisy)
    {
        uint shot = (uint)Math.Floor(t * 25), s = (uint)seed * 131;
        int bleed = run <= 0 ? 0 : Math.Max(1, (int)Math.Round(9 * u * much * run)), soft = dull <= 0 ? 0 : Math.Max(1, (int)Math.Round(1.6 * u * much * dull));
        // The tracking band creeps up the picture.
        double band = h * (1.15 - (t * 0.11 + 0.1 * seed) % 1.35), tall = 34 * u;
        // What is smaller than a pixel is fainter instead, so a small picture shows what the large one will.
        double snow = 0.35 * much * Math.Min(1, 1.5 * u), strip = Math.Max(1, 3 * u);
        uint wide = (uint)Math.Max(1, (int)Math.Round(2 * u));
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, () => (Luma: new int[w], Blue: new int[w], Red: new int[w]), (y, _, line) =>
        {
            double jitter = (Chance((uint)y, shot, s) - 0.5) * 1.6 * u * much, near = Math.Min(1, noisy) * Math.Exp(-Math.Pow((y - band) / (tall * Math.Max(1, noisy)), 2));
            double tear = near * (Chance((uint)(y / strip), shot, s + 1) - 0.35) * 70 * u * much * Math.Max(1, noisy);
            int row = y * w, by = (int)Math.Round(jitter + tear);
            for (int x = 0; x < w; x++)
            {
                int i = (row + Math.Clamp(x - by, 0, w - 1)) * 4, b = px[i], g = px[i + 1], r = px[i + 2];
                int l = (r * 77 + g * 150 + b * 29) >> 8;
                (line.Luma[x], line.Blue[x], line.Red[x]) = (l, b - l, r - l);
            }
            Smooth(line.Luma, soft); Smooth(line.Blue, bleed); Smooth(line.Red, bleed);
            int noise = (int)(near * 255 * much);
            for (int x = 0; x < w; x++)
            {
                int i = (row + x) * 4, a = px[i + 3], late = Math.Max(0, x - bleed / 2);
                int l = line.Luma[x] + (int)Math.Round(((int)(Hash((uint)x / wide, (uint)y, shot + s) & 0x1F) - 15.5) * snow);
                if (noise > 8 && Chance((uint)(x / Math.Max(1, (int)(14 * u))), (uint)y, shot + s + 9) < near * 0.5 * much) l += noise;
                int cb = (int)(line.Blue[late] * (1 + 0.12 * much)), cr = (int)(line.Red[late] * (1 + 0.12 * much));
                int r = l + cr, b = l + cb, g = l - (cr * 77 + cb * 29) / 150;
                to[i] = Clip(px[i], b); to[i + 1] = Clip(px[i + 1], g); to[i + 2] = Clip(px[i + 2], r); to[i + 3] = (byte)a;
                byte Clip(int was, int v) => (byte)Math.Clamp(was + (int)((v - was) * Math.Min(1, much * 1.2)), 0, a);
            }
            return line;
        }, _ => { });
        return to;

        static void Smooth(int[] v, int r)
        {
            if (r < 1) return;
            int n = v.Length, sum = 0, div = 2 * r + 1;
            var was = (int[])v.Clone();
            for (int k = -r; k <= r; k++) sum += was[Math.Clamp(k, 0, n - 1)];
            for (int x = 0; x < n; x++)
            {
                v[x] = sum / div;
                sum += was[Math.Min(n - 1, x + r + 1)] - was[Math.Max(0, x - r)];
            }
        }
    }

    private static byte[] Tv(byte[] px, int w, int h, double much, double t, double u, double lines, double curve, double shine)
    {
        double bend = 0.075 * much * curve, pitch = Math.Max(2, 4.2 * u), roll = (t * 0.12) % 1.4 - 0.2;
        var glow = shine <= 0 ? px : Glow(px, w, h, 0.45, 9 * u, 0.55 * much * shine);
        // Lines and dots closer together than pixels can show fade, as they do when a large picture is made small.
        double dots = 0.10 * much * Math.Clamp(3 * u - 1, 0, 1), deep = 0.30 * much * lines * Math.Clamp((4.2 * u - 1) / 1.5, 0, 1), even = 1 - 0.15 * much * lines;
        double[] mask = { 1 - dots, 1, 1 + dots };
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        Parallel.For(0, h, () => new byte[4], (y, _, one) =>
        {
            for (int x = 0; x < w; x++)
            {
                double nx = (x + 0.5) / w * 2 - 1, ny = (y + 0.5) / h * 2 - 1;
                double sx = nx * (1 + bend * ny * ny), sy = ny * (1 + bend * 1.2 * nx * nx);
                int i = (y * w + x) * 4;
                double out1 = Math.Max(Math.Abs(sx), Math.Abs(sy)), inside = Math.Clamp((1 - out1) * w * 0.12 / u, 0, 1);
                if (inside <= 0) { to[i] = to[i + 1] = to[i + 2] = 0; to[i + 3] = px[i + 3]; continue; }
                Take(glow, w, h, (sx + 1) / 2 * w - 0.5, (sy + 1) / 2 * h - 0.5, one, 0);
                double line = even - deep * 0.5 * Math.Cos((sy + 1) / 2 * h / pitch * 2 * Math.PI), bar = 1 + much * 0.05 * Math.Exp(-Math.Pow(((y / (double)h) - roll) * 9, 2));
                double corner = 1 - much * 0.38 * Math.Pow((sx * sx + sy * sy) / 2, 2);
                int third = (int)(x / Math.Max(1, u)) % 3;
                double k = line * bar * corner * inside * 1.1;
                to[i] = (byte)Math.Clamp(one[0] * k * mask[third], 0, 255); to[i + 1] = (byte)Math.Clamp(one[1] * k * mask[(third + 1) % 3], 0, 255); to[i + 2] = (byte)Math.Clamp(one[2] * k * mask[(third + 2) % 3], 0, 255);
                to[i + 3] = px[i + 3];
            }
            return one;
        }, _ => { });
        return to;
    }

    private static byte[] Sketch(byte[] px, int w, int h, double much, double u)
    {
        // Lines where the picture's light changes; the darkest parts keep a light pencil shade.
        var soft = PixelBlur.Blur(px, w, h, Math.Max(1.2, 1.3 * u));
        var light = new byte[w * h];
        Parallel.For(0, h, y => { for (int x = 0, i = y * w * 4; x < w; x++, i += 4) light[y * w + x] = (byte)((soft[i + 2] * 77 + soft[i + 1] * 150 + soft[i] * 29) >> 8); });
        var to = GC.AllocateUninitializedArray<byte>(px.Length);
        int step = Math.Max(1, (int)Math.Round(u));
        Parallel.For(0, h, y =>
        {
            int up = Math.Max(0, y - step) * w, mid = y * w, low = Math.Min(h - 1, y + step) * w;
            for (int x = 0; x < w; x++)
            {
                int l = Math.Max(0, x - step), r = Math.Min(w - 1, x + step);
                int gx = light[up + r] + 2 * light[mid + r] + light[low + r] - light[up + l] - 2 * light[mid + l] - light[low + l];
                int gy = light[low + l] + 2 * light[low + x] + light[low + r] - light[up + l] - 2 * light[up + x] - light[up + r];
                double edge = Math.Clamp(Math.Sqrt(gx * (double)gx + gy * (double)gy) / 210 - 0.06, 0, 1);
                double hatch = light[mid + x] < 90 && ((x + y) / Math.Max(1, (int)(3 * u))) % 3 == 0 ? 0.22 * (1 - light[mid + x] / 90.0) : 0;
                double paper = 246 - (Hash((uint)x, (uint)y, 3) & 7), tone = paper * (1 - Math.Min(1, edge * 0.92 + hatch)) + 38 * Math.Min(1, edge * 0.92 + hatch);
                int i = (mid + x) * 4;
                for (int c = 0; c < 3; c++) to[i + c] = (byte)(px[i + c] + (tone * px[i + 3] / 255 * (c == 0 ? 0.965 : 1) - px[i + c]) * much);
                to[i + 3] = px[i + 3];
            }
        });
        return to;
    }

}
