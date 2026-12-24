using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>All that is seen round one place, as light: a wide picture (its middle is what lies straight ahead, its sides what is behind), and the same ever softer for surfaces that are ever rougher.</summary>
public sealed class SolidRoom
{
    internal SolidRoom(string key, int width, int height, float[] light) { (Key, Width, Height, Light) = (key, width, height, light); Levels = new(() => SolidSurroundings.Softer(this)); }

    public string Key { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>Red, green and blue for each point, row by row from the top; 1 is white paper in good light.</summary>
    public float[] Light { get; }
    /// <summary>The picture itself and softer ones, each half as wide as the one before.</summary>
    public Lazy<IReadOnlyList<(int Width, int Height, float[] Light)>> Levels { get; }

    /// <summary>The way a point of the picture lies in (0 to 1 across and down).</summary>
    public static V3 Way(double u, double v)
    {
        double a = (u - 0.5) * 2 * Math.PI, up = (0.5 - v) * Math.PI, flat = Math.Cos(up);
        return new(Math.Sin(a) * flat, Math.Cos(a) * flat, Math.Sin(up));
    }

    /// <summary>Where in the picture a way is seen.</summary>
    public static (double U, double V) Of(V3 way) => (0.5 + Math.Atan2(way.X, way.Y) / (2 * Math.PI), 0.5 - Math.Asin(Math.Clamp(way.Z / Math.Max(1e-12, way.Length), -1, 1)) / Math.PI);

    private (V3 Way, string Color, double Share)? _brightest;

    /// <summary>Where most of its light comes from, its colour, and how much of the light of the upper half comes from near there (0 to 1).</summary>
    public (V3 Way, string Color, double Share) Brightest
    {
        get
        {
            if (_brightest is { } known) return known;
            // A small copy is enough, and says more: one bright point is not a lamp.
            const int w = 64, h = 32;
            var small = SolidSurroundings.Sized(Light, Width, Height, w, h);
            double most = -1, all = 0;
            int best = 0;
            double Bright(int k) => small[k * 3] * 0.2126 + small[k * 3 + 1] * 0.7152 + small[k * 3 + 2] * 0.0722;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double at = Bright(y * w + x), up = (0.5 - (y + 0.5) / h) * Math.PI;
                    if (up > 0) all += at * Math.Cos(up);
                    if (at * (up > 0.05 ? 1 : 0.2) > most) (most, best) = (at * (up > 0.05 ? 1 : 0.2), y * w + x);
                }
            V3 middle = Way((best % w + 0.5) / w, (best / w + 0.5) / h), sum = V3.Zero;
            double near = 0, r = 0, g = 0, b = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var way = Way((x + 0.5) / w, (y + 0.5) / h);
                    if (way.Dot(middle) < 0.93) continue;
                    double much = Bright(y * w + x) * Math.Cos((0.5 - (y + 0.5) / h) * Math.PI), strong = much * much;
                    sum += way * strong;
                    if (way.Z > 0) near += much;
                    (r, g, b) = (r + small[(y * w + x) * 3] * much, g + small[(y * w + x) * 3 + 1] * much, b + small[(y * w + x) * 3 + 2] * much);
                }
            double top = Math.Max(1e-9, Math.Max(r, Math.Max(g, b)));
            // Its colour, a little paler: a lamp tints what it lights, it does not dye it.
            static double Pale(double c) => 0.35 + 0.65 * c;
            var made = ((sum.Length > 0 ? sum : middle).Unit, ModelMaker.Hex(Pale(r / top), Pale(g / top), Pale(b / top)), all <= 0 ? 0 : Math.Clamp(near / all, 0, 1));
            _brightest = made;
            return made;
        }
    }
}

/// <summary>The surroundings of 3D scenes: pictures of rooms and skies, and three made by code.</summary>
public static class SolidSurroundings
{
    public static readonly IReadOnlyList<string> Names = new[] { "studio", "window", "evening" };

    /// <summary>Reads a PNG or JPEG: its size, and red, green and blue as light for each point. Set by the part of the program that can.</summary>
    public static Func<byte[], (int Width, int Height, float[] Light)?>? Decode { get; set; }

    private const int Widest = 2048;
    private static readonly Dictionary<string, SolidRoom> Known = new();

    /// <summary>The surroundings of a scene; null (and why) when they cannot be had.</summary>
    public static SolidRoom? Of(SolidAround around, out string? wrong)
    {
        wrong = null;
        if (around.File is { Length: > 0 } path)
        {
            if (SolidFiles.Stamp(path) is not { } stamp) { wrong = $"\"around\": the picture was not found: {path}"; return null; }
            string name = Path.GetFileName(path);
            bool can = Decode is not null;
            string key = $"room {stamp}{(can ? "" : " unseen")}";
            lock (Known) if (Known.TryGetValue(key, out var kept)) return kept;
            (int W, int H, float[] Light)? read;
            try
            {
                if (new FileInfo(path).Length > 400L * 1024 * 1024) { wrong = $"\"around\": \"{name}\" is too large; use one that is at most 8192 points wide."; return null; }
                var bytes = File.ReadAllBytes(path);
                string? kind = SolidPicture.KindOf(bytes);
                if (kind == "HDR") read = Radiance(bytes);
                else if (kind is null) { wrong = $"\"around\": \"{name}\" is no picture that is read here: use HDR (Radiance), PNG or JPEG."; return null; }
                else read = can ? Decode!(bytes) : (16, 8, Enumerable.Repeat(0.6f, 16 * 8 * 3).ToArray());
            }
            catch (SolidModelException ex) { wrong = $"\"around\": \"{name}\" cannot be used: {ex.Message}"; return null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { wrong = $"\"around\": \"{name}\" cannot be opened: {ex.Message}"; return null; }
            if (read is not { } r) { wrong = $"\"around\": \"{name}\" cannot be read as a picture."; return null; }
            if (r.W < r.H * 1.6 || r.W > r.H * 2.4) { wrong = $"\"around\": \"{name}\" is {r.W} × {r.H}. A picture of all that is round a place is twice as wide as it is high."; return null; }
            return Kept(key, () => Evened(key, r.W, r.H, r.Light));
        }
        string word = around.Room?.Trim().ToLowerInvariant() ?? "studio";
        if (!Names.Contains(word)) { wrong = $"\"around\" is {string.Join(", ", Names)}, or a picture file (.hdr, .png, .jpg); \"{around.Room}\" is none of them{(UnknownNames.Nearest(word, Names) is { } near ? $" (did you mean \"{near}\"?)" : "")}."; return null; }
        return Kept("room " + word, () => new SolidRoom("room " + word, 1024, 512, Made(word, 1024, 512)));
    }

    private static SolidRoom Kept(string key, Func<SolidRoom> make)
    {
        lock (Known)
        {
            if (Known.TryGetValue(key, out var known)) return known;
            if (Known.Count > 12) Known.Clear();
            return Known[key] = make();
        }
    }

    /// <summary>A picture at a size that is worked with, as bright on the whole as the other rooms are.</summary>
    private static SolidRoom Evened(string key, int w, int h, float[] light)
    {
        int width = 512;
        while (width * 2 <= Math.Min(w, Widest)) width *= 2;
        var made = Sized(light, w, h, width, width / 2);
        double sum = 0, much = 0;
        for (int y = 0; y < width / 2; y++)
        {
            double flat = Math.Cos((0.5 - (y + 0.5) / (width / 2)) * Math.PI);
            for (int x = 0; x < width; x++)
            {
                int k = (y * width + x) * 3;
                sum += Math.Min(8, made[k] * 0.2126 + made[k + 1] * 0.7152 + made[k + 2] * 0.0722) * flat;
                much += flat;
            }
        }
        // Dark and bright pictures light a scene alike; a night stays a little darker than a day.
        double mean = Math.Max(1e-6, sum / much), k_ = Math.Pow(0.62 / mean, 0.85);
        for (int k = 0; k < made.Length; k++) made[k] = (float)Math.Min(60, Math.Max(0, made[k] * k_));
        return new SolidRoom(key, width, width / 2, made);
    }

    /// <summary>A picture made smaller (each point the mean of all it stands for) or a little larger.</summary>
    internal static float[] Sized(float[] from, int w, int h, int width, int height)
    {
        if (w == width && h == height) return (float[])from.Clone();
        var made = new float[width * height * 3];
        Parallel.For(0, height, y =>
        {
            double y0 = y * (double)h / height, y1 = (y + 1) * (double)h / height;
            for (int x = 0; x < width; x++)
            {
                double x0 = x * (double)w / width, x1 = (x + 1) * (double)w / width, r = 0, g = 0, b = 0, all = 0;
                for (int j = (int)y0; j < Math.Min(h, Math.Ceiling(y1)); j++)
                {
                    double wy = Math.Min(y1, j + 1) - Math.Max(y0, j);
                    for (int i = (int)x0; i < Math.Min(w, Math.Ceiling(x1)); i++)
                    {
                        double k = wy * (Math.Min(x1, i + 1) - Math.Max(x0, i));
                        int at = (j * w + i) * 3;
                        (r, g, b, all) = (r + from[at] * k, g + from[at + 1] * k, b + from[at + 2] * k, all + k);
                    }
                }
                int to = (y * width + x) * 3;
                if (all > 0) (made[to], made[to + 1], made[to + 2]) = ((float)(r / all), (float)(g / all), (float)(b / all));
            }
        });
        return made;
    }

    /// <summary>How rough a surface is that sees the softer pictures: the first is sharp, the last is only light from a side.</summary>
    public const int Soft = 7;

    /// <summary>The picture as ever rougher surfaces see it.</summary>
    internal static IReadOnlyList<(int, int, float[])> Softer(SolidRoom room)
    {
        // What is looked up: the picture at every smaller size.
        var small = new List<(int W, int H, float[] L)> { (room.Width, room.Height, room.Light) };
        while (small[^1].W > 8) { var (w, h, l) = small[^1]; small.Add((w / 2, h / 2, Sized(l, w, h, w / 2, h / 2))); }
        (double R, double G, double B) At(V3 way, double level)
        {
            var (w, h, l) = small[Math.Clamp((int)Math.Round(level), 0, small.Count - 1)];
            var (u, v) = SolidRoom.Of(way);
            double x = u * w - 0.5, y = Math.Clamp(v * h - 0.5, 0, h - 1);
            int x0 = (int)Math.Floor(x), y0 = (int)y, y1 = Math.Min(h - 1, y0 + 1);
            double fx = x - x0, fy = y - y0;
            int a = ((x0 % w) + w) % w, b = (a + 1) % w;
            double One(int c) => (l[(y0 * w + a) * 3 + c] * (1 - fx) + l[(y0 * w + b) * 3 + c] * fx) * (1 - fy) + (l[(y1 * w + a) * 3 + c] * (1 - fx) + l[(y1 * w + b) * 3 + c] * fx) * fy;
            return (One(0), One(1), One(2));
        }
        var made = new List<(int, int, float[])> { (room.Width, room.Height, room.Light) };
        const int tries = 56;
        double texel = 4 * Math.PI / ((double)room.Width * room.Height);
        for (int level = 1; level < Soft; level++)
        {
            int w = Math.Max(8, room.Width >> level), h = w / 2;
            double rough = level / (double)(Soft - 1), a = rough * rough, a2 = a * a;
            var to = new float[w * h * 3];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    var n = SolidRoom.Way((x + 0.5) / w, (y + 0.5) / h);
                    V3 s = n.Aside, t = n.Cross(s);
                    double r = 0, g = 0, b = 0, all = 0;
                    for (int k = 0; k < tries; k++)
                    {
                        double e = (k + 0.5) / tries, phi = k * 2.399963229728653, cos = Math.Sqrt((1 - e) / (1 + (a2 - 1) * e)), sin = Math.Sqrt(1 - cos * cos);
                        var half = s * (sin * Math.Cos(phi)) + t * (sin * Math.Sin(phi)) + n * cos;
                        var way = half * (2 * cos) - n;
                        double nl = way.Dot(n);
                        if (nl <= 0) continue;
                        double d = cos * cos * (a2 - 1) + 1, chance = a2 / (Math.PI * d * d) / 4, wide = 1 / (tries * chance + 1e-9);
                        var (pr, pg, pb) = At(way, Math.Max(0, 0.5 * Math.Log2(wide / texel) + 0.5));
                        (r, g, b, all) = (r + pr * nl, g + pg * nl, b + pb * nl, all + nl);
                    }
                    int at = (y * w + x) * 3;
                    (to[at], to[at + 1], to[at + 2]) = ((float)(r / all), (float)(g / all), (float)(b / all));
                }
            });
            made.Add((w, h, to));
        }
        return made;
    }

    // ------------------------------------------------------------------ made by code

    private static float[] Made(string name, int w, int h)
    {
        var made = new float[w * h * 3];
        static double Step(double from, double to, double v) { double s = Math.Clamp((v - from) / (to - from), 0, 1); return s * s * (3 - 2 * s); }
        // How far inside a lit square a way goes: the square faces the scene from a side, so wide and so high.
        static double Panel(V3 d, V3 middle, double wide, double high, double soft)
        {
            V3 m = middle.Unit, x = m.Cross(V3.Up).Unit, y = x.Cross(m);
            double f = d.Dot(m);
            if (f <= 0.05) return 0;
            double a = Math.Abs(d.Dot(x) / f), b = Math.Abs(d.Dot(y) / f);
            return (1 - Step(wide - soft, wide + soft, a)) * (1 - Step(high - soft, high + soft, b));
        }
        (double, double, double) Studio(V3 d)
        {
            double wall = 0.34 + 0.30 * Step(-0.25, 0.7, d.Z), floor = Step(0.05, -0.12, d.Z), c = wall * (1 - floor) + (0.42 - 0.12 * -d.Z) * floor;
            double key = Panel(d, new V3(-0.85, -0.75, 0.75), 0.62, 0.50, 0.03) * 9, fill = Panel(d, new V3(1.1, -0.25, 0.25), 0.22, 0.95, 0.03) * 3.4, top = Panel(d, new V3(0.05, 0.1, 1), 0.9, 0.28, 0.04) * 3;
            // A wide, soft light from the viewer's side: without it the front of polished letters is dark.
            top += Step(0.1, 0.98, d.Dot(new V3(-0.2, -1, -0.12).Unit)) * 0.8;
            return (c + key * 1.0 + fill * 0.96 + top, c * 1.01 + key * 0.985 + fill + top, c * 1.04 + key * 0.95 + fill * 1.05 + top);
        }
        (double, double, double) Window(V3 d)
        {
            // A room with warm walls and a wooden floor; one tall window with two bars at the left.
            double up = Step(-0.02, 0.02, d.Z + 0.12), high = Step(0.72, 0.78, d.Z), r = 0.30, g = 0.275, b = 0.245;
            (r, g, b) = (r + (0.17 - r) * (1 - up), g + (0.115 - g) * (1 - up), b + (0.075 - b) * (1 - up));
            (r, g, b) = (r + (0.40 - r) * high, g + (0.385 - g) * high, b + (0.36 - b) * high);
            var m = new V3(-1, -0.42, 0.42).Unit;
            V3 x = m.Cross(V3.Up).Unit, y = x.Cross(m);
            double f = d.Dot(m), pane = 0;
            if (f > 0.05)
            {
                double a = d.Dot(x) / f, e = d.Dot(y) / f;
                pane = (1 - Step(0.47, 0.49, Math.Abs(a))) * (1 - Step(0.67, 0.69, Math.Abs(e))) * Step(0.014, 0.022, Math.Abs(a)) * Step(0.012, 0.020, Math.Abs(e - 0.16));
                // Its light lies on the wall round it.
                double glow = Math.Exp(-3.2 * Math.Max(0, Math.Sqrt(a * a + e * e * 0.6) - 0.45));
                (r, g, b) = (r + glow * 0.32, g + glow * 0.33, b + glow * 0.34);
            }
            double sky = 0.75 + 0.25 * Step(-0.2, 0.6, d.Z);
            return (r + pane * 10.5 * sky, g + pane * 11.5 * sky, b + pane * 12.6 * sky);
        }
        (double, double, double) Evening(V3 d)
        {
            var sun = new V3(-0.94, -0.42, 0.22).Unit;
            double near = Math.Max(0, d.Dot(sun)), z = d.Z, low = Math.Exp(-Math.Max(0, z) * 5.5);
            double r = 0.10 + 0.62 * low, g = 0.17 + 0.32 * low, b = 0.40 - 0.02 * low;
            double glow = Math.Pow(near, 6) * 0.9 + Math.Pow(near, 60) * 2.6, disc = Step(0.9962, 0.9985, near) * 42;
            (r, g, b) = (r + glow * 1.15 + disc, g + glow * 0.56 + disc * 0.62, b + glow * 0.20 + disc * 0.30);
            // Long thin clouds that catch the light, and dark land under it all.
            double band = Step(0.35, 0.75, Math.Sin(z * 34 + Math.Sin(Math.Atan2(d.X, d.Y) * 3) * 1.4) * 0.5 + 0.5) * Step(0.03, 0.12, z) * (1 - Step(0.30, 0.5, z)) * 0.5;
            (r, g, b) = (r + band * (0.35 + 0.5 * near), g + band * (0.14 + 0.18 * near), b + band * 0.06);
            double land = Step(0.012, -0.012, z);
            return (r + (0.085 + 0.05 * near - r) * land, g + (0.075 - g) * land, b + (0.080 - b) * land);
        }
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                var d = SolidRoom.Way((x + 0.5) / w, (y + 0.5) / h);
                var (r, g, b) = name switch { "window" => Window(d), "evening" => Evening(d), _ => Studio(d) };
                int at = (y * w + x) * 3;
                (made[at], made[at + 1], made[at + 2]) = ((float)r, (float)g, (float)b);
            }
        });
        return made;
    }

    // ------------------------------------------------------------------ Radiance pictures

    /// <summary>Reads a Radiance picture (.hdr): colours with one common exponent, packed row by row or not.</summary>
    internal static (int, int, float[]) Radiance(byte[] b)
    {
        int at = 0;
        string Line()
        {
            int from = at;
            while (at < b.Length && b[at] != '\n') at++;
            var text = Encoding.Latin1.GetString(b, from, at - from).TrimEnd('\r');
            at++;
            return text;
        }
        if (!Line().StartsWith("#?", StringComparison.Ordinal)) throw new SolidModelException("it is no Radiance picture.");
        double more = 1;
        for (string line = Line(); line.Length > 0; line = Line())
        {
            if (at >= b.Length) throw new SolidModelException("its head has no end: it is damaged.");
            if (line.StartsWith("FORMAT=", StringComparison.Ordinal) && !line.Contains("rgbe", StringComparison.OrdinalIgnoreCase)) throw new SolidModelException($"its colours are kept in a way that is not read here ({line[7..]}).");
            if (line.StartsWith("EXPOSURE=", StringComparison.Ordinal) && double.TryParse(line[9..], NumberStyles.Float, CultureInfo.InvariantCulture, out double e) && e > 0) more /= e;
        }
        var size = Line().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (size.Length != 4 || !size[0].EndsWith('Y') || !size[2].EndsWith('X') || !int.TryParse(size[1], out int h) || !int.TryParse(size[3], out int w) || w < 1 || h < 1) throw new SolidModelException("its size is not said in the usual way (\"-Y 512 +X 1024\").");
        if (w > 16384 || h > 8192) throw new SolidModelException($"it is {w} × {h} points; up to 16384 × 8192 are read.");
        bool under = size[0][0] == '+', back = size[2][0] == '-';
        var made = new float[(long)w * h * 3];
        var row = new byte[w * 4];
        for (int y = 0; y < h; y++)
        {
            if (at + 4 > b.Length) throw new SolidModelException("it ends too early: it is not complete.");
            if (w is >= 8 and < 32768 && b[at] == 2 && b[at + 1] == 2 && b[at + 2] < 128)
            {
                if ((b[at + 2] << 8 | b[at + 3]) != w) throw new SolidModelException("one of its rows is damaged.");
                at += 4;
                for (int c = 0; c < 4; c++)
                    for (int x = 0; x < w;)
                    {
                        if (at + 1 >= b.Length) throw new SolidModelException("it ends too early: it is not complete.");
                        int n = b[at++];
                        bool same = n > 128;
                        if (same) n -= 128;
                        if (n == 0 || x + n > w || !same && at + n > b.Length) throw new SolidModelException("one of its rows is damaged.");
                        for (int k = 0; k < n; k++) row[(x + k) * 4 + c] = b[same ? at : at + k];
                        at += same ? 1 : n;
                        x += n;
                    }
            }
            else
            {
                // Not packed, or in the oldest way: a point of (1, 1, 1, n) repeats the one before.
                for (int x = 0, shift = 0; x < w;)
                {
                    if (at + 4 > b.Length) throw new SolidModelException("it ends too early: it is not complete.");
                    if (b[at] == 1 && b[at + 1] == 1 && b[at + 2] == 1 && x > 0)
                    {
                        for (int n = b[at + 3] << shift; n > 0 && x < w; n--, x++) Array.Copy(row, (x - 1) * 4, row, x * 4, 4);
                        shift += 8;
                    }
                    else { Array.Copy(b, at, row, x * 4, 4); x++; shift = 0; }
                    at += 4;
                }
            }
            int to = under ? h - 1 - y : y;
            for (int x = 0; x < w; x++)
            {
                int e = row[x * 4 + 3], o = (to * w + (back ? w - 1 - x : x)) * 3;
                if (e == 0) continue;
                double k = Math.ScaleB(more, e - 136);
                (made[o], made[o + 1], made[o + 2]) = ((float)((row[x * 4] + 0.5) * k), (float)((row[x * 4 + 1] + 0.5) * k), (float)((row[x * 4 + 2] + 0.5) * k));
            }
        }
        return (w, h, made);
    }
}
