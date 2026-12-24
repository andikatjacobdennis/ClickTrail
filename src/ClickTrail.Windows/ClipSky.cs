using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Puts another sky into a clip. What is sky is learned from the clip itself: what reaches down from the top edge, smooth and
/// of its own colours. Each picture is then looked at in a small copy, evened out with the ones beside it, and cut finely along
/// its edges; the new sky stands far away and moves as the camera turns, and the rest takes on some of its light.
/// </summary>
internal sealed class ClipSky
{
    /// <summary>Pictures are looked at about this wide.</summary>
    private const int Across = 640;
    /// <summary>The steps of each colour in the table.</summary>
    private const int Steps = 24;

    /// <summary>What was learned.</summary>
    internal sealed class Model
    {
        /// <summary>For each colour how likely it is sky, 0 to 1.</summary>
        public required float[] Sky { get; init; }
        /// <summary>The mean colour of the old sky, in amounts of light: blue, green, red.</summary>
        public required double[] Colour { get; init; }
        /// <summary>The share of the pictures that is sky.</summary>
        public required double Part { get; init; }
        /// <summary>How much of the colours the sky and the rest have in common, 0 to 1.</summary>
        public required double Alike { get; init; }
        /// <summary>The share of it that did not look like it at first: other in colour, or behind an edge.</summary>
        public required double Grown { get; init; }
        /// <summary>The share of the top edge that is sky: where a sky is seen, it is most of it.</summary>
        public required double Top { get; init; }
        /// <summary>How much lighter it is than the rest, in shades (of 255).</summary>
        public required double Lighter { get; init; }
        /// <summary>The region of the sky in the view of the middle picture, in widths from its middle: left, top, right, bottom.</summary>
        public required double[] Room { get; init; }
    }

    /// <summary>A picture in a small copy.</summary>
    private sealed class Small(int w, int h, float[] raw, float[] c, float[] rough)
    {
        public readonly int W = w, H = h;
        /// <summary>Blue, green, red.</summary>
        public readonly float[] Raw = raw;
        /// <summary>Blue, green, red, a little softened.</summary>
        public readonly float[] C = c;
        /// <summary>How much each place differs from those round it.</summary>
        public readonly float[] Rough = rough;
    }

    private readonly ClipFrames _clips;
    private readonly ClipRepairer.Work _work;
    private readonly NewSky _sky;
    private readonly int _seen;
    public Model Learned { get; }

    private ClipSky(ClipFrames clips, ClipRepairer.Work work, NewSky sky, Model learned) => (_clips, _work, _sky, Learned, _seen) = (clips, work, sky, learned, (work.First + work.Last) / 2);

    public static ClipSky? Of(ClipFrames clips, ClipRepairer.Work work)
    {
        if (work.Repair.Sky is not { } sky) return null;
        static string Places(List<double[]>? p) => p is null ? "" : string.Join(";", p.Where(v => v.Length == 2).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v[0]:R},{v[1]:R}")));
        string key = string.Create(CultureInfo.InvariantCulture, $"sky|8|{work.Stamp}|{Places(sky.Keep)}|{Places(sky.Drop)}|{sky.At}|{work.First}|{work.Last}");
        if (WorkedOut.Find(key) is { } bytes && Read(bytes) is { } known) return new(clips, work, sky, known);
        if (Learn(work, sky) is not { } model) return null;
        WorkedOut.Keep(key, Write(model));
        return new(clips, work, sky, model);
    }

    // ------------------------------------------------------------------ learning

    private static Model? Learn(ClipRepairer.Work work, NewSky sky)
    {
        // A few pictures through the whole clip, and the one the author's places are seen in.
        int marked = Math.Clamp((int)Math.Round((sky.At ?? work.Shot.From) * work.Facts.Rate), work.First, work.Last), many = Math.Min(9, work.Last - work.First + 1);
        var numbers = Enumerable.Range(0, many).Select(i => many == 1 ? work.First : work.First + (int)Math.Round((work.Last - work.First) * i / (double)(many - 1))).Append(marked).Distinct().Order().ToArray();
        var pictures = new List<(int Number, Small Picture, List<(int X, int Y)> Keep, List<(int X, int Y)> Drop)>();
        using (var own = new ClipFrames())
            foreach (int n in numbers)
            {
                if (own.Get(work.Shot.Path, n, Across) is not { } p) continue;
                var px = new byte[p.PixelWidth * p.PixelHeight * 4];
                p.CopyPixels(px, p.PixelWidth * 4, 0);
                // In the light of the pictures round it: where the light jumps, a pale wall would else have the sky's colour now and then.
                var small = Shrunk(px, p.PixelWidth, p.PixelHeight, 1, work.Evened(n, p.PixelHeight, calm: true));
                // Where the author's places are in this picture: they stay where they are in what is filmed.
                var plane = work.Moves.Between(marked, n).In(small.W, small.H);
                List<(int, int)> Here(List<double[]>? places) => (places ?? new()).Where(q => q.Length == 2).Select(q => plane.At(q[0] * small.W, q[1] * small.H)).Where(q => q.X >= 0 && q.Y >= 0 && q.X < small.W && q.Y < small.H).Select(q => ((int)q.X, (int)q.Y)).ToList();
                pictures.Add((n, small, Here(sky.Keep), Here(sky.Drop)));
            }
        if (pictures.Count == 0) return null;

        var labels = pictures.Select(p => Start(p.Picture, p.Keep, p.Drop)).ToArray();
        var atFirst = labels.ToArray();
        float[] table = Array.Empty<float>();
        double alike = 1;
        for (int round = 0; round < 4; round++)
        {
            (table, alike) = Table(pictures.Select(p => p.Picture).ToArray(), labels);
            var t = table;
            Parallel.For(0, pictures.Count, i =>
            {
                var found = Found(pictures[i].Picture, Likely(t, pictures[i].Picture), pictures[i].Keep, pictures[i].Drop);
                labels[i] = Array.ConvertAll(found, v => v > 0.5f ? (sbyte)1 : (sbyte)-1);
            });
        }

        // Its mean colour, its share, and how far down it goes.
        double n1 = 0, all = 0, b = 0, g = 0, r = 0, low = double.MinValue, top1 = 0, edge = 0, sky1 = 0, rest1 = 0, grown = 0;
        int middle = (work.First + work.Last) / 2;
        for (int i = 0; i < pictures.Count; i++)
        {
            var (number, p, _, _) = pictures[i];
            var back = work.Moves.Between(number, middle);
            all += p.W * p.H;
            for (int y = 0; y < p.H; y++)
            {
                int row = 0;
                for (int x = 0; x < p.W; x++)
                {
                    int o = y * p.W + x;
                    float shade = p.C[o * 3] * 0.114f + p.C[o * 3 + 1] * 0.587f + p.C[o * 3 + 2] * 0.299f;
                    if (y == 1) { edge++; if (labels[i][o] > 0) top1++; }
                    if (labels[i][o] <= 0) { rest1 += shade; continue; }
                    sky1 += shade;
                    row++;
                    if (atFirst[i][o] < 0) grown++;
                    b += Light(p.C[o * 3]); g += Light(p.C[o * 3 + 1]); r += Light(p.C[o * 3 + 2]);
                }
                n1 += row;
                if (row > p.W * 0.02) low = Math.Max(low, back.At(0, (y + 1.0 - p.H / 2.0) / p.W).Y);
            }
        }
        // The whole of what is seen in all pictures from edge to edge.
        double left = double.MaxValue, right = double.MinValue, top = double.MaxValue, half = work.Height / 2;
        for (int n = work.First; n <= work.Last; n++)
        {
            var back = work.Moves.Between(n, middle);
            foreach (var (x, y) in new[] { back.At(-0.5, -half), back.At(0.5, -half), back.At(-0.5, half), back.At(0.5, half) }) (left, right, top) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y));
        }
        if (n1 == 0) low = 0;
        n1 = Math.Max(1, n1);
        return new Model
        {
            Sky = table, Colour = new[] { b / n1, g / n1, r / n1 }, Part = n1 <= 1 ? 0 : n1 / all, Alike = alike, Grown = grown / n1, Room = new[] { left, top, right, Math.Max(low + 0.02, top + 0.05) },
            Top = top1 / Math.Max(1, edge), Lighter = sky1 / n1 - rest1 / Math.Max(1, all - n1),
        };
    }

    private static double Light(double v) => Math.Pow(Math.Clamp(v / 255, 0, 1), 2.2);

    /// <param name="rows">What each row is multiplied by (blue, green, red), or null.</param>
    private static Small Shrunk(byte[] px, int w, int h, int by, float[]? rows)
    {
        int sw = w / by, sh = h / by;
        var raw = new float[sw * sh * 3];
        Parallel.For(0, sh, y =>
        {
            for (int x = 0; x < sw; x++)
            {
                int b = 0, g = 0, r = 0;
                for (int dy = 0; dy < by; dy++) for (int o = ((y * by + dy) * w + x * by) * 4, e = o + by * 4; o < e; o += 4) { b += px[o]; g += px[o + 1]; r += px[o + 2]; }
                float k = 1f / (by * by);
                int i = (y * sw + x) * 3;
                (raw[i], raw[i + 1], raw[i + 2]) = (b * k, g * k, r * k);
                if (rows is null) continue;
                int own = (y * by + by / 2) * 3;
                (raw[i], raw[i + 1], raw[i + 2]) = (Math.Min(255, raw[i] * rows[own]), Math.Min(255, raw[i + 1] * rows[own + 1]), Math.Min(255, raw[i + 2] * rows[own + 2]));
            }
        });
        var c = new float[raw.Length];
        var rough = new float[sw * sh];
        Parallel.For(0, sh, y =>
        {
            int up = Math.Max(0, y - 1) * sw, mid = y * sw, low = Math.Min(sh - 1, y + 1) * sw;
            for (int x = 0; x < sw; x++)
            {
                int l = Math.Max(0, x - 1), e = Math.Min(sw - 1, x + 1);
                float off = 0;
                for (int k = 0; k < 3; k++)
                {
                    float soft = (raw[(up + l) * 3 + k] + 2 * raw[(up + x) * 3 + k] + raw[(up + e) * 3 + k] + 2 * raw[(mid + l) * 3 + k] + 4 * raw[(mid + x) * 3 + k] + 2 * raw[(mid + e) * 3 + k] + raw[(low + l) * 3 + k] + 2 * raw[(low + x) * 3 + k] + raw[(low + e) * 3 + k]) / 16;
                    c[(mid + x) * 3 + k] = soft;
                    off += Math.Abs(raw[(mid + x) * 3 + k] - soft);
                }
                rough[mid + x] = off / 3;
            }
        });
        return new Small(sw, sh, raw, c, Blurred(rough, sw, sh, 3));
    }

    /// <summary>How likely each place of a small copy is sky by its colour alone: looked up for every pixel in it, so that a narrow gap between two houses is not lost.</summary>
    private static float[] Likely(float[] table, byte[] px, int w, int sw, int sh, int by, float[]? rows)
    {
        var made = new float[sw * sh];
        Parallel.For(0, sh, y =>
        {
            int own = (y * by + by / 2) * 3;
            var (kb, kg, kr) = rows is null ? (1f, 1f, 1f) : (rows[own], rows[own + 1], rows[own + 2]);
            for (int x = 0; x < sw; x++)
            {
                float sum = 0;
                for (int dy = 0; dy < by; dy++) for (int o = ((y * by + dy) * w + x * by) * 4, e = o + by * 4; o < e; o += 4) sum += Of(table, px[o] * kb, px[o + 1] * kg, px[o + 2] * kr);
                made[y * sw + x] = sum / (by * by);
            }
        });
        return made;
    }

    private static float[] Likely(float[] table, Small p)
    {
        var made = new float[p.W * p.H];
        for (int i = 0; i < made.Length; i++) made[i] = Of(table, p.Raw[i * 3], p.Raw[i * 3 + 1], p.Raw[i * 3 + 2]);
        return made;
    }

    /// <summary>The mean of a square round each place.</summary>
    private static float[] Blurred(float[] v, int w, int h, int r)
    {
        var across = new float[v.Length];
        Parallel.For(0, h, y =>
        {
            float sum = 0;
            int row = y * w;
            for (int x = -r; x <= r; x++) sum += v[row + Math.Clamp(x, 0, w - 1)];
            for (int x = 0; x < w; x++) { across[row + x] = sum / (2 * r + 1); sum += v[row + Math.Min(w - 1, x + r + 1)] - v[row + Math.Max(0, x - r)]; }
        });
        var made = new float[v.Length];
        const int part = 32;
        Parallel.For(0, (w + part - 1) / part, k =>
        {
            int from = k * part, to = Math.Min(w, from + part);
            Span<float> sum = stackalloc float[part];
            for (int y = -r; y <= r; y++) for (int x = from; x < to; x++) sum[x - from] += across[Math.Clamp(y, 0, h - 1) * w + x];
            for (int y = 0; y < h; y++)
                for (int x = from, add = Math.Min(h - 1, y + r + 1) * w, less = Math.Max(0, y - r) * w; x < to; x++) { made[y * w + x] = sum[x - from] / (2 * r + 1); sum[x - from] += across[add + x] - across[less + x]; }
        });
        return made;
    }

    /// <summary>A first guess: 1 sky, -1 not, 0 not said.</summary>
    private static sbyte[] Start(Small p, List<(int X, int Y)> keep, List<(int X, int Y)> drop)
    {
        int w = p.W, h = p.H;
        var sorted = (float[])p.Rough.Clone();
        Array.Sort(sorted);
        float calm = sorted[sorted.Length / 10], still = Math.Max(1.2f, calm * 2.2f), step = 2.2f + calm * 2;
        // Even regions that reach the top edge, each grown from place to place as long as the colour hardly changes.
        var region = new int[w * h];
        var parts = new List<(int Id, int Size, double B, double G, double R, bool Said)>();
        var queue = new Queue<int>();
        void Grow(int from, bool said)
        {
            if (region[from] != 0) { if (said && region[from] > 0) parts[region[from] - 1] = parts[region[from] - 1] with { Said = true }; return; }
            int id = parts.Count + 1, size = 0;
            double b = 0, g = 0, r = 0;
            region[from] = id;
            queue.Enqueue(from);
            while (queue.TryDequeue(out int i))
            {
                size++; b += p.C[i * 3]; g += p.C[i * 3 + 1]; r += p.C[i * 3 + 2];
                int x = i % w, y = i / w;
                if (x > 0) To(i, i - 1);
                if (x < w - 1) To(i, i + 1);
                if (y > 0) To(i, i - w);
                if (y < h - 1) To(i, i + w);
            }
            parts.Add((id, size, b / size, g / size, r / size, said));
            void To(int i, int j)
            {
                if (region[j] != 0 || p.Rough[j] > still && !said) return;
                float d = Math.Max(Math.Abs(p.C[i * 3] - p.C[j * 3]), Math.Max(Math.Abs(p.C[i * 3 + 1] - p.C[j * 3 + 1]), Math.Abs(p.C[i * 3 + 2] - p.C[j * 3 + 2])));
                if (d > step) return;
                region[j] = id;
                queue.Enqueue(j);
            }
        }
        foreach (var (x, y) in keep) Grow(y * w + x, true);
        for (int x = 0; x < w; x++) if (p.Rough[w + x] <= still) Grow(w + x, false);
        // The picture as a whole, to know what is light here.
        double mean = 0;
        for (int i = 0; i < w * h; i++) mean += p.C[i * 3] * 0.114 + p.C[i * 3 + 1] * 0.587 + p.C[i * 3 + 2] * 0.299;
        mean /= w * h;
        double Like((int Id, int Size, double B, double G, double R, bool Said) t)
        {
            if (t.Said) return double.MaxValue;
            double light = t.B * 0.114 + t.G * 0.587 + t.R * 0.299, blue = t.B - Math.Max(t.R, t.G * 0.9), green = t.G - Math.Max(t.R, t.B);
            // A sky is lighter than the rest, or blue; hardly ever green or brown.
            return t.Size * Math.Clamp(0.35 + (light - mean) / 90 + blue / 80 - Math.Max(0, green) / 25 - Math.Max(0, t.R - t.B - 25) / 90 * (light < mean + 30 ? 1 : 0.2), 0.02, 2);
        }
        var made = new sbyte[w * h];
        var wrong = drop.Select(q => region[q.Y * w + q.X]).Where(v => v > 0).ToHashSet();
        var best = parts.Where(t => !wrong.Contains(t.Id)).OrderByDescending(Like).ToList();
        if (best.Count == 0) { Array.Fill(made, (sbyte)-1); return made; }
        // The likeliest one, and those that look like it.
        var sky = best.Where(t => t.Said || Like(t) > 0.12 * w * h * 0.05 && Math.Abs(t.B - best[0].B) + Math.Abs(t.G - best[0].G) + Math.Abs(t.R - best[0].R) < 110 && Like(t) > 0.2 * t.Size).Select(t => t.Id).ToHashSet();
        if (sky.Count == 0) sky.Add(best[0].Id);
        double skyLight = parts.Where(t => sky.Contains(t.Id)).Average(t => t.B * 0.114 + t.G * 0.587 + t.R * 0.299);
        var bottom = new int[w];
        for (int x = 0; x < w; x++) for (int y = h - 1; y >= 0; y--) if (sky.Contains(region[y * w + x])) { bottom[x] = y; break; }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (sky.Contains(region[i])) { made[i] = 1; continue; }
                made[i] = -1;
                if (y >= bottom[x] || wrong.Contains(region[i])) continue;
                // In the midst of the sky: a cloud is even and pale; anything else stands in front of it.
                double b = p.C[i * 3], g = p.C[i * 3 + 1], r = p.C[i * 3 + 2], light = b * 0.114 + g * 0.587 + r * 0.299, colourful = Math.Max(b, Math.Max(g, r)) - Math.Min(b, Math.Min(g, r));
                made[i] = p.Rough[i] < still * 1.6f && light > skyLight * 0.8 && (colourful < 70 || b > r) ? (sbyte)1 : p.Rough[i] < still * 1.6f && light > skyLight * 0.6 ? (sbyte)0 : (sbyte)-1;
            }
        foreach (var (x, y) in drop) Disc(made, w, h, x, y, -1);
        foreach (var (x, y) in keep) Disc(made, w, h, x, y, 1);
        return made;
    }

    private static void Disc(sbyte[] map, int w, int h, int cx, int cy, sbyte what)
    {
        for (int y = Math.Max(0, cy - 4); y <= Math.Min(h - 1, cy + 4); y++) for (int x = Math.Max(0, cx - 4); x <= Math.Min(w - 1, cx + 4); x++) map[y * w + x] = what;
    }

    /// <summary>How likely each colour is sky, from what is known to be and what is known not to be; and how much the two overlap.</summary>
    private static (float[] Table, double Alike) Table(Small[] pictures, sbyte[][] labels)
    {
        const int size = Steps * Steps * Steps;
        var (sky, rest) = (new double[size], new double[size]);
        for (int k = 0; k < pictures.Length; k++)
        {
            var p = pictures[k];
            for (int i = 0; i < labels[k].Length; i++)
            {
                if (labels[k][i] == 0) continue;
                var to = labels[k][i] > 0 ? sky : rest;
                to[At(p.C[i * 3], p.C[i * 3 + 1], p.C[i * 3 + 2])]++;
            }
        }
        double ns = Math.Max(1, sky.Sum()), nr = Math.Max(1, rest.Sum());
        for (int i = 0; i < size; i++) { sky[i] /= ns; rest[i] /= nr; }
        double alike = 0;
        for (int i = 0; i < size; i++) alike += Math.Min(sky[i], rest[i]);
        // Colours beside those that were seen are likely too.
        sky = Spread(Spread(sky)); rest = Spread(Spread(rest));
        var made = new float[size];
        const double none = 2e-6;
        for (int i = 0; i < size; i++) made[i] = (float)((sky[i] + none * 0.35) / (sky[i] + rest[i] + none));
        return (made, alike);

        static double[] Spread(double[] v)
        {
            foreach (int step in new[] { 1, Steps, Steps * Steps })
            {
                var to = new double[v.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    int at = i / step % Steps;
                    to[i] = 0.5 * v[i] + 0.25 * v[at > 0 ? i - step : i] + 0.25 * v[at < Steps - 1 ? i + step : i];
                }
                v = to;
            }
            return v;
        }
    }

    private static int At(float b, float g, float r) => (Math.Clamp((int)(r * (Steps / 256f)), 0, Steps - 1) * Steps + Math.Clamp((int)(g * (Steps / 256f)), 0, Steps - 1)) * Steps + Math.Clamp((int)(b * (Steps / 256f)), 0, Steps - 1);

    /// <summary>The table's value for a colour, between its steps.</summary>
    private static float Of(float[] table, float b, float g, float r)
    {
        const float k = Steps / 256f;
        float x = Math.Clamp(b * k - 0.5f, 0, Steps - 1.001f), y = Math.Clamp(g * k - 0.5f, 0, Steps - 1.001f), z = Math.Clamp(r * k - 0.5f, 0, Steps - 1.001f);
        int ix = (int)x, iy = (int)y, iz = (int)z, i = (iz * Steps + iy) * Steps + ix;
        float fx = x - ix, fy = y - iy, fz = z - iz;
        float Row(int o) => table[o] * (1 - fx) + table[o + 1] * fx;
        return (Row(i) * (1 - fy) + Row(i + Steps) * fy) * (1 - fz) + (Row(i + Steps * Steps) * (1 - fy) + Row(i + Steps * Steps + Steps) * fy) * fz;
    }

    /// <summary>How much of each place of a picture is sky: what has its colours and reaches down from the top, and what is seen of it through leaves.</summary>
    /// <param name="like">How likely each place is sky by its colour.</param>
    private static float[] Found(Small p, float[] like, List<(int X, int Y)> keep, List<(int X, int Y)> drop)
    {
        int w = p.W, h = p.H;
        var reached = new byte[w * h];
        var queue = new Queue<int>();
        void Start(int i) { if (reached[i] == 0 && like[i] > 0.45f) { reached[i] = 1; queue.Enqueue(i); } }
        foreach (var (x, y) in drop) for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++) if (x + dx >= 0 && y + dy >= 0 && x + dx < w && y + dy < h) reached[(y + dy) * w + x + dx] = 9;
        // What was said not to be sky, and all of the same colour round it.
        foreach (var (x, y) in drop)
        {
            var stack = new Stack<int>();
            stack.Push(y * w + x);
            int c0 = (y * w + x) * 3;
            while (stack.TryPop(out int i))
                foreach (int j in Beside(i))
                    if (reached[j] == 0 && Math.Abs(p.C[j * 3] - p.C[i * 3]) + Math.Abs(p.C[j * 3 + 1] - p.C[i * 3 + 1]) + Math.Abs(p.C[j * 3 + 2] - p.C[i * 3 + 2]) < 9 && Math.Abs(p.C[j * 3] - p.C[c0]) + Math.Abs(p.C[j * 3 + 1] - p.C[c0 + 1]) + Math.Abs(p.C[j * 3 + 2] - p.C[c0 + 2]) < 60) { reached[j] = 9; stack.Push(j); }
        }
        for (int x = 0; x < w; x++) Start(x);
        foreach (var (x, y) in keep) Start(y * w + x);
        while (queue.TryDequeue(out int i)) foreach (int j in Beside(i)) Start(j);
        IEnumerable<int> Beside(int i)
        {
            int x = i % w, y = i / w;
            if (x > 0) yield return i - 1;
            if (x < w - 1) yield return i + 1;
            if (y > 0) yield return i - w;
            if (y < h - 1) yield return i + w;
        }
        // The lowest sky near each column, and how near the next sky is.
        var lowest = new int[w];
        for (int x = 0; x < w; x++) for (int y = h - 1; y >= 0; y--) if (reached[y * w + x] == 1) { lowest[x] = y; break; }
        int wide = w / 12;
        var near = Enumerable.Range(0, w).Select(x => Enumerable.Range(Math.Max(0, x - wide), Math.Min(w, x + wide + 1) - Math.Max(0, x - wide)).Max(k => lowest[k])).ToArray();
        var round = Blurred(Array.ConvertAll(reached, v => v == 1 ? 1f : 0f), w, h, 3);
        bool Open(int cx, int cy)
        {
            // Sky on most sides, not far away: to the left and to the right at its own height too.
            var (sides, left, right) = (0, false, false);
            for (int k = 0; k < 8; k++)
            {
                int dx = k is 0 or 1 or 7 ? 1 : k is 3 or 4 or 5 ? -1 : 0, dy = k is 1 or 2 or 3 ? 1 : k is 5 or 6 or 7 ? -1 : 0;
                for (int s = 1; s <= w / 18; s++)
                {
                    int x = cx + dx * s, y = cy + dy * s;
                    if (x < 0 || y < 0 || x >= w || y >= h) break;
                    if (reached[y * w + x] == 1) { sides++; left |= k is 3 or 4; right |= k is 0 or 1; break; }
                }
            }
            return sides >= 4 && left && right;
        }
        // Small patches of it in the midst of something: right beside the open sky, or with sky all round; never below it. A
        // white window frame is neither.
        var looked = new bool[w * h];
        for (int start = 0; start < w * h; start++)
        {
            if (looked[start] || reached[start] != 0 || like[start] < 0.8f) continue;
            var part = new List<int> { start };
            looked[start] = true;
            double sum = 0, sx = 0, sy = 0;
            bool close = false, below = false;
            for (int k = 0; k < part.Count; k++)
            {
                int i = part[k];
                sum += like[i]; sx += i % w; sy += i / w; close |= round[i] > 0.001f; below |= i / w > near[i % w];
                foreach (int j in Beside(i)) if (!looked[j] && reached[j] == 0 && like[j] > 0.6f) { looked[j] = true; part.Add(j); }
            }
            if (!below && sum / part.Count > 0.8 && part.Count < w * h / 60 && (close || Open((int)(sx / part.Count), (int)(sy / part.Count)))) foreach (int i in part) reached[i] = 2;
        }
        for (int i = 0; i < like.Length; i++) like[i] = reached[i] is 1 or 2 ? Math.Clamp((like[i] - 0.3f) / 0.4f, 0, 1) : 0;
        return like;
    }

    // ------------------------------------------------------------------ each picture

    private readonly ConcurrentDictionary<(int Number, int Width), Lazy<(float[] Map, Small Picture)?>> _maps = new();
    private readonly ConcurrentQueue<(int Number, int Width)> _mapOrder = new();

    /// <summary>Which part of a picture is sky, by itself.</summary>
    private (float[] Map, Small Picture)? Map(int number, int width)
    {
        var key = (number, width);
        if (!_maps.TryGetValue(key, out var one))
        {
            one = _maps.GetOrAdd(key, _ => new(() =>
            {
                if (_work.FrameOf(number, width) is not { } f) return null;
                int by = Math.Max(1, (int)Math.Round(f.W / (double)Across));
                // Its colours as they are painted on, and told apart in the light of the pictures round it.
                var small = Shrunk(f.Pixels, f.W, f.H, by, _work.Evened(number, f.H, calm: false));
                int marked = (int)Math.Round((_sky.At ?? _work.Shot.From) * _work.Facts.Rate);
                var plane = _work.Moves.Between(marked, number).In(small.W, small.H);
                List<(int, int)> Here(List<double[]>? places) => (places ?? new()).Where(q => q.Length == 2).Select(q => plane.At(q[0] * small.W, q[1] * small.H)).Where(q => q.X >= 0 && q.Y >= 0 && q.X < small.W && q.Y < small.H).Select(q => ((int)q.X, (int)q.Y)).ToList();
                return (Found(small, Likely(Learned.Sky, f.Pixels, f.W, small.W, small.H, by, _work.Evened(number, f.H, calm: true)), Here(_sky.Keep), Here(_sky.Drop)), small);
            }));
            _mapOrder.Enqueue(key);
            while (_mapOrder.Count > 48 && _mapOrder.TryDequeue(out var old)) _maps.TryRemove(old, out var _);
        }
        return one.Value;
    }

    /// <summary>Puts the new sky into a picture.</summary>
    /// <param name="px">The picture, cleaned and even; it is changed.</param>
    /// <param name="share">When given, how much of each pixel is sky is written into it (0 to 1): for tests.</param>
    public void Paint(byte[] px, int w, int h, int number, int width, float[]? share = null)
    {
        if (Learned.Part < 0.002 || Map(number, width) is not { } own) return;
        var small = own.Picture;
        int sw = small.W, sh = small.H, by = Math.Max(1, (int)Math.Round(w / (double)Across));
        // Evened out with the pictures just before and after it, laid over it as the camera moves.
        var map = (float[])own.Map.Clone();
        var weight = new float[map.Length];
        Array.Fill(weight, 1f);
        for (int d = 1; d <= 3; d++)
            foreach (int n in new[] { number - d, number + d })
            {
                if (n < _work.First || n > _work.Last || _work.Apart(number, n) || Map(n, width) is not { } other || other.Map.Length != map.Length) continue;
                var plane = _work.Moves.Between(number, n).In(sw, sh);
                float much = d == 1 ? 0.8f : d == 2 ? 0.5f : 0.3f;
                Parallel.For(0, sh, y =>
                {
                    for (int x = 0; x < sw; x++)
                    {
                        var (u, v) = plane.At(x + 0.5, y + 0.5);
                        if (u < 0.5 || v < 0.5 || u > sw - 0.5 || v > sh - 0.5) continue;
                        int i = y * sw + x, iu = Math.Min(sw - 1, (int)u), iv = Math.Min(sh - 1, (int)v), o = (iv * sw + iu) * 3;
                        // Only where it looks the same: something that passes in front is not evened away.
                        float off = Math.Abs(small.C[i * 3] - other.Picture.C[o]) + Math.Abs(small.C[i * 3 + 1] - other.Picture.C[o + 1]) + Math.Abs(small.C[i * 3 + 2] - other.Picture.C[o + 2]), k = much / (1 + off * off / 900);
                        map[i] += k * GreyPicture.Sample(other.Map, sw, sh, u, v);
                        weight[i] += k;
                    }
                });
            }
        for (int i = 0; i < map.Length; i++) map[i] /= weight[i];

        // The colours of the sky and of what stands before it, near each place: only from where it is sure which it is.
        var wide = Blurred(map, sw, sh, 1);
        var (inSky, inRest) = (new float[sw * sh], new float[sw * sh]);
        for (int i = 0; i < map.Length; i++) (inSky[i], inRest[i]) = (wide[i] > 0.97f ? 1 : 0, wide[i] < 0.03f ? 1 : 0);
        var skyNear = Near(small.C, inSky, sw, sh, Learned.Colour);
        var restNear = Near(small.C, inRest, sw, sh, null);
        var zone = Blurred(map, sw, sh, 2);

        var gain = Gain();
        var paint = NewPicture(number, w, h);
        var (calm, lit) = (_work.Evened(number, h, calm: true), _work.Evened(number, h, calm: false));
        Parallel.For(0, h, y =>
        {
            // From the light of the picture to the light in which the colours were learned.
            var (kb, kg, kr) = calm is null ? (1f, 1f, 1f) : lit is null ? (calm[y * 3], calm[y * 3 + 1], calm[y * 3 + 2]) : (calm[y * 3] / lit[y * 3], calm[y * 3 + 1] / lit[y * 3 + 1], calm[y * 3 + 2] / lit[y * 3 + 2]);
            double qy = (y + 0.5 - h / 2.0) / w;
            float vy = Math.Clamp((y + 0.5f) / by - 0.5f, 0, sh - 1.001f);
            int iy = (int)vy;
            float fy = vy - iy;
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                float vx = Math.Clamp((x + 0.5f) / by - 0.5f, 0, sw - 1.001f);
                int ix = (int)vx, i = iy * sw + ix;
                float fx = vx - ix, m = Between(zone, i, sw, fx, fy), b = px[o], g = px[o + 1], r = px[o + 2], a, sb = 0, sg = 0, sr = 0;
                if (m <= 0.01f) a = 0;
                else
                {
                    (sb, sg, sr) = (Between3(skyNear.Colour, i, sw, fx, fy, 0), Between3(skyNear.Colour, i, sw, fx, fy, 1), Between3(skyNear.Colour, i, sw, fx, fy, 2));
                    float off = Math.Abs(b - sb) + Math.Abs(g - sg) + Math.Abs(r - sr);
                    if (m >= 0.99f)
                        // In the open sky only something thin and of another colour is not sky: a wire, a bird.
                        a = off < 60 ? 1 : Math.Clamp((Of(Learned.Sky, b * kb, g * kg, r * kr) - 0.1f) / 0.25f, 0, 1);
                    else
                    {
                        float fb = Between3(restNear.Colour, i, sw, fx, fy, 0), fg = Between3(restNear.Colour, i, sw, fx, fy, 1), fr = Between3(restNear.Colour, i, sw, fx, fy, 2);
                        float db = sb - fb, dg = sg - fg, dr = sr - fr, length = db * db + dg * dg + dr * dr, here = Between(map, i, sw, fx, fy);
                        // How far its colour is on the way from what stands there to the sky.
                        float t = length < 1 ? here : Math.Clamp((((b - fb) * db + (g - fg) * dg + (r - fr) * dr) / length - 0.06f) / 0.88f, 0, 1);
                        float clear = Math.Clamp((length - 300) / 900, 0, 1), colour = Of(Learned.Sky, b * kb, g * kg, r * kr);
                        // Neither the one nor the other: its own colour says which it is.
                        float line = Math.Abs(b - fb - t * db) + Math.Abs(g - fg - t * dg) + Math.Abs(r - fr - t * dr), strange = Math.Clamp((line - 36) / 60, 0, 1);
                        t += (Math.Clamp((colour - 0.25f) / 0.5f, 0, 1) - t) * strange;
                        a = here + (t - here) * clear;
                        a *= Math.Clamp(m / 0.06f, 0, 1);
                    }
                }
                if (share is not null) share[y * w + x] = a;
                if (a <= 0) { (px[o], px[o + 1], px[o + 2]) = (gain[0][px[o]], gain[1][px[o + 1]], gain[2][px[o + 2]]); continue; }
                uint n = paint((x + 0.5) / w - 0.5, qy, x, y);
                if (a >= 1) { (px[o], px[o + 1], px[o + 2]) = ((byte)n, (byte)(n >> 8), (byte)(n >> 16)); continue; }
                // What stands there without the old sky in it, in the new light, and the new sky behind it.
                float rest = Math.Clamp((1 - a) / 0.12f, 0, 1);
                px[o] = Mixed(b, sb, n & 255, a, rest, gain[0]);
                px[o + 1] = Mixed(g, sg, n >> 8 & 255, a, rest, gain[1]);
                px[o + 2] = Mixed(r, sr, n >> 16 & 255, a, rest, gain[2]);
            }
        });

        static byte Mixed(float c, float old, float fresh, float a, float rest, byte[] gain)
        {
            float own = Math.Clamp(c - a * old, 0, 255) / Math.Max(0.02f, 1 - a);
            return (byte)Math.Clamp(a * fresh + (1 - a) * gain[(int)Math.Clamp(own, 0, 255)] * rest + (1 - a) * (1 - rest) * fresh + 0.5f, 0, 255);
        }
    }

    private static float Between(float[] v, int i, int w, float fx, float fy) => (v[i] * (1 - fx) + v[i + 1] * fx) * (1 - fy) + (v[i + w] * (1 - fx) + v[i + w + 1] * fx) * fy;
    private static float Between3(float[] v, int i, int w, float fx, float fy, int c) => (v[i * 3 + c] * (1 - fx) + v[i * 3 + 3 + c] * fx) * (1 - fy) + (v[(i + w) * 3 + c] * (1 - fx) + v[(i + w) * 3 + 3 + c] * fx) * fy;

    /// <summary>For each place the mean colour of the places near it that count: from close by, else from further away.</summary>
    private static (float[] Colour, bool Any) Near(float[] c, float[] counts, int w, int h, double[]? else_)
    {
        var made = new float[c.Length];
        var found = new bool[w * h];
        bool any = false;
        foreach (int r in new[] { 3, 9, 27, 81 })
        {
            var n = Blurred(counts, w, h, r);
            var one = new float[3][];
            for (int k = 0; k < 3; k++)
            {
                var v = new float[w * h];
                for (int i = 0; i < v.Length; i++) v[i] = c[i * 3 + k] * counts[i];
                one[k] = Blurred(v, w, h, r);
            }
            bool all = true;
            float least = r == 3 ? 0.06f : 0.004f;
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i]) continue;
                if (n[i] < least) { all = false; continue; }
                (made[i * 3], made[i * 3 + 1], made[i * 3 + 2], found[i], any) = (one[0][i] / n[i], one[1][i] / n[i], one[2][i] / n[i], true, true);
            }
            if (all) break;
        }
        for (int i = 0; i < found.Length; i++)
            if (!found[i]) for (int k = 0; k < 3; k++) made[i * 3 + k] = else_ is null ? c[i * 3 + k] : (float)(255 * Math.Pow(else_[k], 1 / 2.2));
        return (made, any);
    }

    // ------------------------------------------------------------------ the new sky

    private readonly object _gate = new();
    private (byte[] Px, int W, int H)? _picture;
    private double[]? _fresh;
    private byte[][]? _gain;

    /// <summary>For blue, green and red: what each value becomes in the light of the new sky.</summary>
    private byte[][] Gain()
    {
        lock (_gate)
        {
            if (_gain is not null) return _gain;
            var fresh = Fresh();
            return _gain = Enumerable.Range(0, 3).Select(c =>
            {
                double k = Math.Clamp(Math.Pow((fresh[c] + 0.01) / (Learned.Colour[c] + 0.01), 0.7 * _sky.Light), 0.3, 1.5), own = Math.Pow(k, 1 / 2.2);
                return Enumerable.Range(0, 256).Select(v => (byte)Math.Clamp(own <= 1 ? v * own + 0.5 : 255 * (1 - Math.Pow(1 - v / 255.0, own)) + 0.5, 0, 255)).ToArray();
            }).ToArray();
        }
    }

    /// <summary>The mean colour of the new sky, in amounts of light.</summary>
    private double[] Fresh()
    {
        if (_fresh is not null) return _fresh;
        if (_sky.Colors is { Count: > 0 } colours)
        {
            var all = Enumerable.Range(0, 33).Select(i => Blend(colours, i / 32.0)).ToList();
            return _fresh = Enumerable.Range(0, 3).Select(c => all.Average(v => Light(v[c]))).ToArray();
        }
        var (px, w, h) = Load(0, 256) ?? (Array.Empty<byte>(), 0, 0);
        if (w == 0) return _fresh = Learned.Colour;
        double b = 0, g = 0, r = 0;
        for (int i = 0; i < w * h * 4; i += 4) { b += Light(px[i]); g += Light(px[i + 1]); r += Light(px[i + 2]); }
        return _fresh = new[] { b / (w * h), g / (w * h), r / (w * h) };
    }

    private (byte[] Px, int W, int H)? Load(int number, int width)
    {
        BitmapSource? p;
        if (_sky.Clip is { } clip)
        {
            if (_clips.Facts(clip) is not { } facts) return null;
            int all = Math.Max(1, (int)Math.Floor(facts.Seconds * facts.Rate));
            p = _clips.Get(clip, ((number % all) + all) % all, Math.Min(width, facts.Width));
        }
        else
        {
            if (string.IsNullOrWhiteSpace(_sky.Image)) return null;
            try
            {
                var size = BitmapFrame.Create(new Uri(Path.GetFullPath(_sky.Image)), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var made = new BitmapImage();
                made.BeginInit();
                made.CacheOption = BitmapCacheOption.OnLoad;
                made.UriSource = new Uri(Path.GetFullPath(_sky.Image));
                if (size.PixelWidth > width) made.DecodePixelWidth = width;
                made.EndInit();
                p = made;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or FileFormatException) { return null; }
        }
        if (p is null) return null;
        if (p.Format != PixelFormats.Bgr32 && p.Format != PixelFormats.Bgra32) p = new FormatConvertedBitmap(p, PixelFormats.Bgr32, null, 0);
        var px = new byte[p.PixelWidth * p.PixelHeight * 4];
        p.CopyPixels(px, p.PixelWidth * 4, 0);
        return (px, p.PixelWidth, p.PixelHeight);
    }

    /// <summary>A colour on the way from the first (0) to the last (1): blue, green, red.</summary>
    private static double[] Blend(List<string> colours, double at)
    {
        double p = Math.Clamp(at, 0, 1) * (colours.Count - 1);
        int i = Math.Min(colours.Count - 1, (int)p), j = Math.Min(colours.Count - 1, i + 1);
        var (a, b) = (Colour.Parse(colours[i]) ?? (255, 0, 0, 0), Colour.Parse(colours[j]) ?? (255, 0, 0, 0));
        double k = p - i;
        return new[] { a.B + (b.B - a.B) * k, a.G + (b.G - a.G) * k, a.R + (b.R - a.R) * k };
    }

    /// <summary>The new sky as it is seen in one picture: for a place (from the middle, in widths; and its pixel) the colour there.</summary>
    private Func<double, double, int, int, uint> NewPicture(int number, int w, int h)
    {
        var room = Learned.Room;
        var to = _work.Moves.Between(number, _seen);
        double seconds = (number - _work.First) / _work.Facts.Rate, length = (_work.Last - _work.First + 1) / _work.Facts.Rate;
        if (_sky.Colors is { Count: > 0 } colours)
        {
            var table = Enumerable.Range(0, 1025).Select(i => Blend(colours, i / 1024.0)).ToArray();
            return (x, y, ix, iy) =>
            {
                var c = table[(int)Math.Clamp((to.At(x, y).Y - room[1]) / (room[3] - room[1]) * 1024, 0, 1024)];
                // A little unevenness, so that no steps are seen in it.
                uint n = (uint)(ix * 374761393 + iy * 668265263);
                n = (n ^ n >> 13) * 1274126177u;
                double d = ((n ^ n >> 16) & 1023) / 1024.0;
                return (uint)Math.Clamp(c[0] + d, 0, 255) | (uint)Math.Clamp(c[1] + d, 0, 255) << 8 | (uint)Math.Clamp(c[2] + d, 0, 255) << 16;
            };
        }
        double more = Math.Abs(_sky.Drift) * length, across = room[2] - room[0] + more;
        int wanted = (int)Math.Min(8192, Math.Ceiling(across * _sky.Zoom * w / 64) * 64);
        (byte[] Px, int W, int H)? picture;
        if (_sky.Clip is { } clip)
        {
            double rate = _clips.Facts(clip)?.Rate ?? 30;
            picture = Load((int)Math.Floor(seconds * rate + 1e-3), wanted);
        }
        else lock (_gate) picture = _picture ??= Load(0, wanted);
        if (picture is not { } p) return (_, _, _, _) => (uint)(255 * Math.Pow(Learned.Colour[0], 1 / 2.2)) | (uint)(255 * Math.Pow(Learned.Colour[1], 1 / 2.2)) << 8 | (uint)(255 * Math.Pow(Learned.Colour[2], 1 / 2.2)) << 16;
        // Just large enough to cover all that is ever seen of it, its lowest place where the sky ends.
        double scale = Math.Max(across / p.W, (room[3] - room[1]) / p.H) * _sky.Zoom, cx = (room[0] + room[2]) / 2 + _sky.Drift * (seconds - length / 2);
        return (x, y, _, _) =>
        {
            var (u, v) = to.At(x, y);
            return ClipPixels.Taken(p.Px, p.W, p.H, (u - cx) / scale + p.W / 2.0, (v - room[3]) / scale + p.H);
        };
    }

    // ------------------------------------------------------------------ keeping it

    private static byte[] Write(Model m)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream))
        {
            w.Write(m.Part); w.Write(m.Alike); w.Write(m.Top); w.Write(m.Lighter); w.Write(m.Grown);
            foreach (double v in m.Colour.Concat(m.Room)) w.Write(v);
            foreach (float v in m.Sky) w.Write(v);
        }
        return stream.ToArray();
    }

    private static Model? Read(byte[] bytes)
    {
        const int size = Steps * Steps * Steps;
        if (bytes.Length != 12 * 8 + size * 4) return null;
        using var r = new BinaryReader(new MemoryStream(bytes));
        double part = r.ReadDouble(), alike = r.ReadDouble(), top = r.ReadDouble(), lighter = r.ReadDouble(), grown = r.ReadDouble();
        return new Model { Part = part, Alike = alike, Top = top, Lighter = lighter, Grown = grown, Colour = Enumerable.Range(0, 3).Select(_ => r.ReadDouble()).ToArray(), Room = Enumerable.Range(0, 4).Select(_ => r.ReadDouble()).ToArray(), Sky = Enumerable.Range(0, size).Select(_ => r.ReadSingle()).ToArray() };
    }
}
