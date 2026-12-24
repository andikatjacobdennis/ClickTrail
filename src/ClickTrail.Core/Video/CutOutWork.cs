namespace ClickTrail.Core.Video;

/// <summary>
/// Cuts the subject out of a picture. On a small copy every point is given to the subject or to the background: by the
/// colours of both (a few groups of like colours each, learned from inside and outside the box) and by where the edges are,
/// with the cheapest outline found as the smallest cut through a net of points. The outline is then found again on a finer
/// copy, and in a narrow band along it every point of the full picture is told how much of it is the subject. The same
/// picture and settings always give the same cut.
/// </summary>
public static class SubjectCutter
{
    /// <summary>The longest side of the copy the subject is found on, and of the one its outline is drawn on.</summary>
    private const int Small = 400, Fine = 1400;
    /// <summary>How much it costs to cut between two points of one colour, against what their own colours say.</summary>
    private const double Hold = 50, Units = 64, MostLean = 30;

    /// <summary>The subject in a box, cut out.</summary>
    /// <param name="px">The picture: blue, green, red and how solid, a byte each.</param>
    public static CutOut Cut(byte[] px, int w, int h, PictureSubject s)
    {
        var box = s.Box ?? throw new ArgumentException("A subject without a box is cut by its mask.");
        double k = Math.Min(1, Small / (double)Math.Max(w, h));
        int sw = Math.Max(8, (int)Math.Round(w * k)), sh = Math.Max(8, (int)Math.Round(h * k));
        var small = Colours(px, w, h, sw, sh);
        var found = Find(small, sw, sh, box, s);
        var facts = Facts(found.Front, sw, sh, box, found.Alike, () => Find(small, sw, sh, Shrunk(box), s).Front);

        // The outline again, on a finer copy: only near the one just found.
        double f = Math.Min(1, Fine / (double)Math.Max(w, h));
        int fw = Math.Max(8, (int)Math.Round(w * f)), fh = Math.Max(8, (int)Math.Round(h * f));
        var front = found.Front;
        if (fw > sw * 1.3) front = Finer(px, w, h, fw, fh, found, sw, sh, s);
        else (fw, fh) = (sw, sh);
        return Edged(px, w, h, front, fw, fh, s, facts);
    }

    /// <summary>The subject given by a mask as large as the picture: 255 where it is.</summary>
    public static CutOut Masked(byte[] px, int w, int h, byte[] mask, PictureSubject s)
    {
        double soft = s.Soft * 0.012 * Math.Max(w, h);
        if (soft >= 0.5) mask = Softened(mask, w, h, soft);
        long white = 0;
        foreach (byte v in mask) white += v;
        var alpha = new float[w * h];
        for (int i = 0; i < alpha.Length; i++) alpha[i] = mask[i] < 6 ? 0 : mask[i] > 249 ? 1 : mask[i] / 255f;
        var state = new byte[w * h];
        for (int i = 0; i < state.Length; i++) state[i] = alpha[i] <= 0 ? Back : alpha[i] >= 1 ? Front : Open;
        var room = new Room(0, 0, w, h);
        var pairs = Pairs(px, w, h, room, state, Math.Max(4, soft * 2.5));
        return Whole(px, w, h, room, alpha, pairs, new CutOutFacts(white / 255.0 / (w * (double)h), Array.Empty<double>(), 0, 0));
    }

    // ------------------------------------------------------------------ on a small copy

    /// <summary>A copy of the picture of another size, in colours that differ by as much as they look different (lightness 0 to 100).</summary>
    internal static float[] Colours(byte[] px, int w, int h, int sw, int sh)
    {
        var made = new float[sw * sh * 3];
        Parallel.For(0, sh, y =>
        {
            int y0 = (int)((long)y * h / sh), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * h / sh));
            for (int x = 0; x < sw; x++)
            {
                int x0 = (int)((long)x * w / sw), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * w / sw));
                float b = 0, g = 0, r = 0;
                for (int yy = y0; yy < y1; yy++)
                    for (int xx = x0, i = (yy * w + x0) * 4; xx < x1; xx++, i += 4) { b += Lit[px[i]]; g += Lit[px[i + 1]]; r += Lit[px[i + 2]]; }
                float n = (y1 - y0) * (x1 - x0);
                Seen(r / n, g / n, b / n, out made[(y * sw + x) * 3], out made[(y * sw + x) * 3 + 1], out made[(y * sw + x) * 3 + 2]);
            }
        });
        return made;
    }

    private static readonly float[] Lit = Enumerable.Range(0, 256).Select(v => { double c = v / 255.0; return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)); }).ToArray();

    private static void Seen(float r, float g, float b, out float light, out float a, out float c)
    {
        float l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b), m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b), s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);
        light = 100 * (0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s);
        a = 100 * (1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s);
        c = 100 * (0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }

    private sealed record Found(bool[] Front, Palette? Own, Palette? Behind, double Alike);

    private static double[] Shrunk(double[] b)
    {
        double left = b[0] < 0.004 ? 0 : b[2] * 0.03, top = b[1] < 0.004 ? 0 : b[3] * 0.03, right = b[0] + b[2] > 0.996 ? 0 : b[2] * 0.03, bottom = b[1] + b[3] > 0.996 ? 0 : b[3] * 0.03;
        return new[] { b[0] + left, b[1] + top, b[2] - left - right, b[3] - top - bottom };
    }

    private const byte Open = 0, Front = 1, Back = 2;

    private static void Discs(byte[] state, int w, int h, List<double[]>? places, byte what)
    {
        foreach (var p in places ?? new())
        {
            double cx = p[0] * w, cy = p[1] * h, r = Math.Max(1.5, 0.012 * Math.Max(w, h));
            for (int y = Math.Max(0, (int)(cy - r)); y <= Math.Min(h - 1, (int)(cy + r)); y++)
                for (int x = Math.Max(0, (int)(cx - r)); x <= Math.Min(w - 1, (int)(cx + r)); x++)
                    if ((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy) <= r * r) state[y * w + x] = what;
        }
    }

    private static Found Find(float[] c, int w, int h, double[] box, PictureSubject s)
    {
        int x0 = Math.Clamp((int)Math.Floor(box[0] * w + 0.25), 0, w - 1), y0 = Math.Clamp((int)Math.Floor(box[1] * h + 0.25), 0, h - 1);
        int x1 = Math.Clamp((int)Math.Ceiling((box[0] + box[2]) * w - 0.25), x0 + 1, w), y1 = Math.Clamp((int)Math.Ceiling((box[1] + box[3]) * h - 0.25), y0 + 1, h);
        var state = new byte[w * h];
        Array.Fill(state, Back);
        for (int y = y0; y < y1; y++) Array.Fill(state, Open, y * w + x0, x1 - x0);
        Discs(state, w, h, s.Keep, Front);
        Discs(state, w, h, s.Drop, Back);

        // What the background is like is learned near the box: what is far away says little about it.
        int far = (int)(0.6 * Math.Max(x1 - x0, y1 - y0)) + 4;
        var outside = new List<int>();
        for (int y = Math.Max(0, y0 - far); y < Math.Min(h, y1 + far); y++)
            for (int x = Math.Max(0, x0 - far); x < Math.Min(w, x1 + far); x++)
                if (state[y * w + x] == Back) outside.Add(y * w + x);
        var front = new bool[w * h];
        for (int i = 0; i < front.Length; i++) front[i] = state[i] != Back;
        if (outside.Count < (x1 - x0) * (y1 - y0) * 0.03)
        {
            // The box is nearly the whole picture: its outermost ring is taken for background at first.
            int ring = Math.Max(2, Math.Min(x1 - x0, y1 - y0) / 25);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                    if ((x < x0 + ring || y < y0 + ring || x >= x1 - ring) && state[y * w + x] == Open) front[y * w + x] = false;
        }
        // A place that is pointed at stands for all that has its colours and hangs together with it.
        foreach (var (places, belongs) in new[] { (s.Drop, false), (s.Keep, true) })
            foreach (var p in places ?? new())
                foreach (int i in Alike(c, state, w, h, p, belongs ? Front : Back)) front[i] = belongs;
        double sharp = Sharpness(c, w, h, x0, y0, x1, y1);
        Palette? own = null, behind = null;
        var lean = new float[w * h];
        for (int turn = 0; turn < 7; turn++)
        {
            var mine = new List<int>();
            var theirs = new List<int>(outside);
            for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { int i = y * w + x; if (front[i]) mine.Add(i); else if (state[i] == Open) theirs.Add(i); }
            if (mine.Count < 12 || theirs.Count < 12) break;
            (own, behind) = (Palette.Learn(c, mine), Palette.Learn(c, theirs));
            Lean(c, state, own, behind, lean, w, h);
            var next = Outline(c, w, h, state, lean, sharp);
            int changed = 0;
            for (int i = 0; i < next.Length; i++) if (next[i] != front[i]) changed++;
            front = next;
            if (changed <= (x1 - x0) * (y1 - y0) / 2000) break;
        }
        Tidied(front, state, w, h);
        double alike = 0;
        if (own is not null && behind is not null)
        {
            int all = 0, same = 0;
            for (int i = 0; i < front.Length; i++)
                if (front[i]) { all++; if (behind.Far(c, i * 3) <= own.Far(c, i * 3) + 0.7f) same++; }
            alike = all == 0 ? 0 : same / (double)all;
        }
        return new Found(front, own, behind, alike);
    }

    /// <summary>The open points of the same colours as those round a place, as far as they hang together with it.</summary>
    private static List<int> Alike(float[] c, byte[] state, int w, int h, double[] place, byte told)
    {
        double cx = place[0] * w, cy = place[1] * h, r = Math.Max(1.5, 0.012 * Math.Max(w, h));
        var disc = new List<int>();
        for (int y = Math.Max(0, (int)(cy - r)); y <= Math.Min(h - 1, (int)(cy + r)); y++)
            for (int x = Math.Max(0, (int)(cx - r)); x <= Math.Min(w - 1, (int)(cx + r)); x++)
                if ((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy) <= r * r && state[y * w + x] == told) disc.Add(y * w + x);
        var found = new List<int>();
        if (disc.Count == 0) return found;
        float a = disc.Average(i => c[i * 3]), b = disc.Average(i => c[i * 3 + 1]), d = disc.Average(i => c[i * 3 + 2]);
        float Off(int i) => MathF.Sqrt((c[i * 3] - a) * (c[i * 3] - a) + (c[i * 3 + 1] - b) * (c[i * 3 + 1] - b) + (c[i * 3 + 2] - d) * (c[i * 3 + 2] - d));
        float near = Math.Min(14, 5 + 2.5f * disc.Average(Off));
        var seen = new HashSet<int>(disc);
        var next = new Stack<int>(disc);
        while (next.Count > 0)
        {
            int i = next.Pop(), x = i % w, y = i / w;
            foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
            {
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int j = ny * w + nx;
                if (state[j] != Open || Off(j) > near || !seen.Add(j)) continue;
                found.Add(j);
                next.Push(j);
            }
        }
        return found;
    }

    /// <summary>How fast the cost of a cut falls with the difference of two colours: by how much neighbours usually differ here.</summary>
    private static double Sharpness(float[] c, int w, int h, int x0, int y0, int x1, int y1)
    {
        double sum = 0;
        long n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = (y * w + x) * 3;
                if (x + 1 < w) { sum += Apart(c, i, i + 3); n++; }
                if (y + 1 < h) { sum += Apart(c, i, i + w * 3); n++; }
            }
        return 1 / (2 * Math.Max(0.4, sum / Math.Max(1, n)));
    }

    private static float Apart(float[] c, int i, int j)
    {
        float a = c[i] - c[j], b = c[i + 1] - c[j + 1], d = c[i + 2] - c[j + 2];
        return a * a + b * b + d * d;
    }

    /// <summary>How much each open point's own colour speaks for the subject (above 0) or for the background (below).</summary>
    private static void Lean(float[] c, byte[] state, Palette own, Palette behind, float[] lean, int w, int h) => Parallel.For(0, h, y =>
    {
        for (int i = y * w; i < (y + 1) * w; i++)
            if (state[i] == Open) lean[i] = Math.Clamp(behind.Far(c, i * 3) - own.Far(c, i * 3), -(float)MostLean, (float)MostLean);
    });

    /// <summary>The cheapest outline: which points are in front.</summary>
    private static bool[] Outline(float[] c, int w, int h, byte[] state, float[] lean, double sharp)
    {
        var id = new int[w * h];
        int n = 0;
        for (int i = 0; i < id.Length; i++) id[i] = state[i] == Open ? n++ : -1;
        var front = new bool[w * h];
        if (n > 0)
        {
            var net = new SmallestCut(n);
            ReadOnlySpan<int> dx = stackalloc[] { 1, 0, 1, -1 }, dy = stackalloc[] { 0, 1, 1, 1 };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (id[i] >= 0) net.Lean(id[i], (int)(lean[i] * Units));
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + dx[d], ny = y + dy[d];
                        if (nx < 0 || nx >= w || ny >= h) continue;
                        int j = ny * w + nx;
                        if (id[i] < 0 && id[j] < 0) continue;
                        int much = 1 + (int)(Units * Hold * Math.Exp(-sharp * Apart(c, i * 3, j * 3)) * (d < 2 ? 1 : 0.70710678));
                        if (id[i] >= 0 && id[j] >= 0) net.Join(id[i], id[j], d, much);
                        else if (id[i] >= 0) net.Lean(id[i], state[j] == Front ? much : -much);
                        else net.Lean(id[j], state[i] == Front ? much : -much);
                    }
                }
            var made = net.Solve();
            for (int i = 0; i < id.Length; i++) if (id[i] >= 0) front[i] = made[id[i]];
        }
        for (int i = 0; i < id.Length; i++) if (state[i] == Front) front[i] = true;
        return front;
    }

    /// <summary>Lost specks are left out, and pinholes filled.</summary>
    private static void Tidied(bool[] front, byte[] state, int w, int h)
    {
        var parts = Parts(front, w, h, true);
        if (parts.Count == 0) return;
        int most = parts.Max(p => p.Count);
        foreach (var p in parts)
            if (p.Count < most * 0.04 && !p.Any(i => state[i] == Front)) foreach (int i in p) front[i] = false;
        foreach (var p in Parts(front, w, h, false))
            if (p.Count < Math.Max(3, most * 0.0015) && !p.Any(i => state[i] == Back)) foreach (int i in p) front[i] = true;
    }

    private static List<List<int>> Parts(bool[] front, int w, int h, bool which)
    {
        var parts = new List<List<int>>();
        var seen = new bool[w * h];
        var next = new Stack<int>();
        for (int i = 0; i < seen.Length; i++)
        {
            if (seen[i] || front[i] != which) continue;
            var part = new List<int>();
            next.Push(i);
            seen[i] = true;
            while (next.Count > 0)
            {
                int at = next.Pop(), x = at % w, y = at / w;
                part.Add(at);
                if (x > 0 && !seen[at - 1] && front[at - 1] == which) { seen[at - 1] = true; next.Push(at - 1); }
                if (x < w - 1 && !seen[at + 1] && front[at + 1] == which) { seen[at + 1] = true; next.Push(at + 1); }
                if (y > 0 && !seen[at - w] && front[at - w] == which) { seen[at - w] = true; next.Push(at - w); }
                if (y < h - 1 && !seen[at + w] && front[at + w] == which) { seen[at + w] = true; next.Push(at + w); }
            }
            parts.Add(part);
        }
        return parts;
    }

    private static CutOutFacts Facts(bool[] front, int w, int h, double[] box, double alike, Func<bool[]> less)
    {
        int x0 = Math.Clamp((int)Math.Floor(box[0] * w + 0.25), 0, w - 1), y0 = Math.Clamp((int)Math.Floor(box[1] * h + 0.25), 0, h - 1);
        int x1 = Math.Clamp((int)Math.Ceiling((box[0] + box[2]) * w - 0.25), x0 + 1, w), y1 = Math.Clamp((int)Math.Ceiling((box[1] + box[3]) * h - 0.25), y0 + 1, h);
        int count = front.Count(v => v);
        double Along(int from, int step, int n) { int on = 0; for (int i = 0; i < n; i++) if (front[from + i * step]) on++; return on / (double)n; }
        var sides = new[]
        {
            x0 <= 1 ? -1 : Along(y0 * w + x0, w, y1 - y0), y0 <= 1 ? -1 : Along(y0 * w + x0, 1, x1 - x0),
            x1 >= w - 1 ? -1 : Along(y0 * w + x1 - 1, w, y1 - y0), y1 >= h - 1 ? -1 : Along((y1 - 1) * w + x0, 1, x1 - x0),
        };
        var other = less();
        int both = 0, any = 0;
        for (int i = 0; i < front.Length; i++) { if (front[i] && other[i]) both++; if (front[i] || other[i]) any++; }
        return new CutOutFacts(count / (double)Math.Max(1, (x1 - x0) * (y1 - y0)), sides, alike, any == 0 ? 0 : 1 - both / (double)any);
    }

    // ------------------------------------------------------------------ on a finer copy

    private static bool[] Finer(byte[] px, int w, int h, int fw, int fh, Found found, int sw, int sh, PictureSubject s)
    {
        var rough = new bool[fw * fh];
        for (int y = 0; y < fh; y++)
        {
            int from = Math.Min(sh - 1, (int)((y + 0.5) * sh / fh)) * sw;
            for (int x = 0; x < fw; x++) rough[y * fw + x] = found.Front[from + Math.Min(sw - 1, (int)((x + 0.5) * sw / fw))];
        }
        if (found.Own is not { } own || found.Behind is not { } behind) return rough;
        double wide = 1.9 * fw / sw + 1.5;
        var away = Depth(rough, fw, fh);
        var state = new byte[fw * fh];
        for (int i = 0; i < state.Length; i++) state[i] = Math.Abs(away[i]) <= wide ? Open : rough[i] ? Front : Back;
        Discs(state, fw, fh, s.Keep, Front);
        Discs(state, fw, fh, s.Drop, Back);
        var c = Colours(px, w, h, fw, fh);
        var lean = new float[fw * fh];
        Lean(c, state, own, behind, lean, fw, fh);
        double sum = 0;
        long n = 0;
        for (int y = 0; y < fh - 1; y++)
            for (int x = 0; x < fw - 1; x++)
                if (state[y * fw + x] == Open) { sum += Apart(c, (y * fw + x) * 3, (y * fw + x + 1) * 3) + Apart(c, (y * fw + x) * 3, ((y + 1) * fw + x) * 3); n += 2; }
        return Outline(c, fw, fh, state, lean, 1 / (2 * Math.Max(0.4, sum / Math.Max(1, n))));
    }

    /// <summary>How far each point is from the outline: above 0 in the subject, below 0 outside of it.</summary>
    internal static float[] Depth(bool[] front, int w, int h)
    {
        var d = new float[w * h];
        for (int i = 0; i < d.Length; i++)
        {
            int x = i % w, y = i / w;
            bool edge = x > 0 && front[i - 1] != front[i] || x < w - 1 && front[i + 1] != front[i] || y > 0 && front[i - w] != front[i] || y < h - 1 && front[i + w] != front[i];
            d[i] = edge ? 0.5f : 1e9f;
        }
        const float slant = 1.41421356f;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                float v = d[i];
                if (x > 0) v = Math.Min(v, d[i - 1] + 1);
                if (y > 0) { v = Math.Min(v, d[i - w] + 1); if (x > 0) v = Math.Min(v, d[i - w - 1] + slant); if (x < w - 1) v = Math.Min(v, d[i - w + 1] + slant); }
                d[i] = v;
            }
        for (int y = h - 1; y >= 0; y--)
            for (int x = w - 1; x >= 0; x--)
            {
                int i = y * w + x;
                float v = d[i];
                if (x < w - 1) v = Math.Min(v, d[i + 1] + 1);
                if (y < h - 1) { v = Math.Min(v, d[i + w] + 1); if (x < w - 1) v = Math.Min(v, d[i + w + 1] + slant); if (x > 0) v = Math.Min(v, d[i + w - 1] + slant); }
                d[i] = v;
            }
        for (int i = 0; i < d.Length; i++) if (!front[i]) d[i] = -d[i];
        return d;
    }

    // ------------------------------------------------------------------ the edge, on the picture itself

    /// <summary>A part of the picture.</summary>
    private readonly record struct Room(int X, int Y, int W, int H);

    /// <summary>What a point in the band is made of: a colour of the subject and one of the background nearby, and how well they explain it.</summary>
    private struct Pair { public float Fb, Fg, Fr, Bb, Bg, Br, Cost, Away; public bool Any; }

    private static CutOut Edged(byte[] px, int w, int h, bool[] front, int fw, int fh, PictureSubject s, CutOutFacts facts)
    {
        double scale = w / (double)fw, soft = Math.Clamp(s.Soft, 0, 1), size = Math.Max(w, h);
        double band = Math.Max(2.2, 1.4 * scale + 1) + soft * 0.028 * size;
        double slack = scale + 0.8 + soft * band, edge = Math.Max(0.8, 0.45 * scale) + soft * band * 0.5;
        int left = fw, top = fh, right = -1, bottom = -1;
        for (int y = 0; y < fh; y++) for (int x = 0; x < fw; x++) if (front[y * fw + x]) { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        if (right < 0) return new CutOut(w, h, 0, 0, 1, 1, new byte[4], facts);
        int more = (int)Math.Ceiling(band * 2.2 + 8);
        int rx = Math.Max(0, (int)(left * scale) - more), ry = Math.Max(0, (int)(top * h / (double)fh) - more);
        var room = new Room(rx, ry, Math.Min(w, (int)((right + 1) * scale) + more + 1) - rx, Math.Min(h, (int)((bottom + 1) * h / (double)fh) + more + 1) - ry);
        var depth = Depth(front, fw, fh);
        var state = new byte[room.W * room.H];
        var near = new float[room.W * room.H];
        Parallel.For(0, room.H, y =>
        {
            double v = Math.Clamp((room.Y + y + 0.5) * fh / h - 0.5, 0, fh - 1);
            int v0 = (int)v, v1 = Math.Min(fh - 1, v0 + 1);
            float fv = (float)(v - v0);
            for (int x = 0; x < room.W; x++)
            {
                double u = Math.Clamp((room.X + x + 0.5) * fw / w - 0.5, 0, fw - 1);
                int u0 = (int)u, u1 = Math.Min(fw - 1, u0 + 1);
                float fu = (float)(u - u0);
                float d = (depth[v0 * fw + u0] * (1 - fu) + depth[v0 * fw + u1] * fu) * (1 - fv) + (depth[v1 * fw + u0] * (1 - fu) + depth[v1 * fw + u1] * fu) * fv;
                d *= (float)scale;
                int i = y * room.W + x;
                near[i] = d;
                state[i] = d > band ? Front : d < -band ? Back : Open;
            }
        });
        var pairs = Pairs(px, w, h, room, state, band);
        var guess = new float[room.W * room.H];
        var trust = new float[room.W * room.H];
        float e2 = (float)(2 * edge), slip = (float)slack;
        Parallel.For(0, room.H, y =>
        {
            for (int x = 0; x < room.W; x++)
            {
                int i = y * room.W + x;
                if (state[i] == Front) { guess[i] = 1; trust[i] = 1; continue; }
                if (state[i] == Back) { trust[i] = 1; continue; }
                float usual = Math.Clamp(0.5f + near[i] / e2, 0, 1);
                var p = pairs[i];
                if (!p.Any) { guess[i] = usual; trust[i] = 0.1f; continue; }
                int at = ((room.Y + y) * w + room.X + x) * 4;
                var (share, apart, off) = Shared(p, px[at], px[at + 1], px[at + 2]);
                // Where subject and background have one colour the outline alone can tell; elsewhere the colours do, near the outline.
                float sure = Step(10, 38, apart) * MathF.Exp(-off / (2 * 14 * 14));
                float least = Math.Clamp(0.5f + (near[i] - slip) / e2, 0, 1), most = Math.Clamp(0.5f + (near[i] + slip) / e2, 0, 1);
                guess[i] = usual + (Math.Clamp(share, least, most) - usual) * sure;
                trust[i] = 0.05f + sure;
            }
        });
        // Neighbours of one colour belong together: each is told by those it looks like.
        var alpha = new float[room.W * room.H];
        Parallel.For(0, room.H, y =>
        {
            for (int x = 0; x < room.W; x++)
            {
                int i = y * room.W + x;
                if (state[i] != Open) { alpha[i] = guess[i]; continue; }
                int at = ((room.Y + y) * w + room.X + x) * 4;
                float sum = 0, all = 0;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= room.W || ny >= room.H) continue;
                        int j = ny * room.W + nx, to = at + (dy * w + dx) * 4;
                        float b = px[at] - px[to], g = px[at + 1] - px[to + 1], r = px[at + 2] - px[to + 2];
                        float k = trust[j] * MathF.Exp(-(b * b + g * g + r * r) / (2 * 11 * 11) - (dx * dx + dy * dy) / 3.2f);
                        sum += k * guess[j];
                        all += k;
                    }
                float v = all > 1e-6f ? sum / all : guess[i];
                alpha[i] = v < 0.03f ? 0 : v > 0.97f ? 1 : v;
            }
        });
        return Whole(px, w, h, room, alpha, pairs, facts);
    }

    private static float Step(float from, float to, float v)
    {
        float t = Math.Clamp((v - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>How much of a colour is the subject's, how far apart the two colours are, and how far the mix is from it (squared).</summary>
    private static (float Share, float Apart, float Off) Shared(in Pair p, float b, float g, float r)
    {
        float db = p.Fb - p.Bb, dg = p.Fg - p.Bg, dr = p.Fr - p.Br, len = db * db + dg * dg + dr * dr;
        float a = len < 1 ? 0.5f : Math.Clamp(((b - p.Bb) * db + (g - p.Bg) * dg + (r - p.Br) * dr) / len, 0, 1);
        float eb = b - p.Bb - a * db, eg = g - p.Bg - a * dg, er = r - p.Br - a * dr;
        return (a, MathF.Sqrt(len), eb * eb + eg * eg + er * er);
    }

    private static readonly (float X, float Y)[] Ways = Enumerable.Range(0, 64).Select(k => ((float)Math.Cos(k * Math.PI / 32), (float)Math.Sin(k * Math.PI / 32))).ToArray();

    /// <summary>
    /// For every open point, the colour of the subject and the colour of the background nearby whose mix it most likely is:
    /// looked for along eight lines, then compared with what its neighbours found.
    /// </summary>
    private static Pair[] Pairs(byte[] px, int w, int h, Room room, byte[] state, double band)
    {
        var first = new Pair[room.W * room.H];
        float reach = (float)(band * 2.2 + 6), step = (float)Math.Max(1, band / 16), wide = (float)band;
        Parallel.For(0, room.H, y =>
        {
            Span<float> f = stackalloc float[8 * 4], b = stackalloc float[8 * 4];
            for (int x = 0; x < room.W; x++)
            {
                int i = y * room.W + x;
                if (state[i] != Open) continue;
                int nf = 0, nb = 0, turn = (x * 5 + y * 3) & 7;
                for (int k = 0; k < 8; k++)
                {
                    var (dx, dy) = Ways[turn + k * 8];
                    bool own = false, back = false;
                    for (float t = 1; t <= reach && !(own && back); t += step)
                    {
                        int qx = (int)MathF.Round(x + dx * t), qy = (int)MathF.Round(y + dy * t);
                        if (qx < 0 || qy < 0 || qx >= room.W || qy >= room.H) break;
                        byte m = state[qy * room.W + qx];
                        if (m == Front && !own) { own = true; Around(px, w, room, state, qx, qy, dx, dy, Front, t, f[(nf++ * 4)..]); }
                        else if (m == Back && !back) { back = true; Around(px, w, room, state, qx, qy, dx, dy, Back, t, b[(nb++ * 4)..]); }
                    }
                }
                if (nf == 0 || nb == 0) continue;
                int at = ((room.Y + y) * w + room.X + x) * 4;
                var best = new Pair { Cost = float.MaxValue };
                for (int p = 0; p < nf; p++)
                    for (int q = 0; q < nb; q++)
                    {
                        var made = new Pair { Fb = f[p * 4], Fg = f[p * 4 + 1], Fr = f[p * 4 + 2], Bb = b[q * 4], Bg = b[q * 4 + 1], Br = b[q * 4 + 2], Away = (f[p * 4 + 3] + b[q * 4 + 3]) / wide, Any = true };
                        made.Cost = Cost(made, px[at], px[at + 1], px[at + 2]);
                        if (made.Cost < best.Cost) best = made;
                    }
                first[i] = best;
            }
        });
        // A neighbour may have met a better pair: the three that explain this point best are mixed.
        var shared = new Pair[room.W * room.H];
        int s = Math.Max(1, (int)Math.Round(band / 3));
        var beside = new (int X, int Y)[] { (0, 0), (s, 0), (-s, 0), (0, s), (0, -s), (s, s), (-s, s), (s, -s), (-s, -s), (2 * s, 0), (-2 * s, 0), (0, 2 * s), (0, -2 * s) };
        Parallel.For(0, room.H, y =>
        {
            Span<Pair> best = stackalloc Pair[3];
            for (int x = 0; x < room.W; x++)
            {
                int i = y * room.W + x;
                if (state[i] != Open) continue;
                int n = 0, at = ((room.Y + y) * w + room.X + x) * 4;
                foreach (var (dx, dy) in beside)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= room.W || ny >= room.H) continue;
                    var p = first[ny * room.W + nx];
                    if (!p.Any) continue;
                    p.Cost = Cost(p, px[at], px[at + 1], px[at + 2]);
                    int k = n < 3 ? n++ : best[2].Cost > p.Cost ? 2 : -1;
                    if (k < 0) continue;
                    for (; k > 0 && best[k - 1].Cost > p.Cost; k--) best[k] = best[k - 1];
                    best[k] = p;
                }
                if (n == 0) continue;
                var mix = new Pair { Any = true };
                float all = 0;
                for (int k = 0; k < n; k++)
                {
                    float m = 1 / (0.05f + best[k].Cost);
                    all += m;
                    mix.Fb += best[k].Fb * m; mix.Fg += best[k].Fg * m; mix.Fr += best[k].Fr * m;
                    mix.Bb += best[k].Bb * m; mix.Bg += best[k].Bg * m; mix.Br += best[k].Br * m;
                    mix.Cost += best[k].Cost * m; mix.Away += best[k].Away * m;
                }
                float o = 1 / all;
                shared[i] = new Pair { Fb = mix.Fb * o, Fg = mix.Fg * o, Fr = mix.Fr * o, Bb = mix.Bb * o, Bg = mix.Bg * o, Br = mix.Br * o, Cost = mix.Cost * o, Away = mix.Away * o, Any = true };
            }
        });
        return shared;
    }

    private static float Cost(in Pair p, float b, float g, float r)
    {
        var (_, apart, off) = Shared(p, b, g, r);
        return off / (2 * 7 * 7) + 0.6f * p.Away + 30 / (apart + 1);
    }

    /// <summary>The colour round a place, a step further in, of the points that are the same (subject or background).</summary>
    private static void Around(byte[] px, int w, Room room, byte[] state, int x, int y, float dx, float dy, byte what, float away, Span<float> into)
    {
        int cx = Math.Clamp((int)MathF.Round(x + dx), 0, room.W - 1), cy = Math.Clamp((int)MathF.Round(y + dy), 0, room.H - 1);
        if (state[cy * room.W + cx] != what) (cx, cy) = (x, y);
        float b = 0, g = 0, r = 0, n = 0;
        for (int yy = Math.Max(0, cy - 1); yy <= Math.Min(room.H - 1, cy + 1); yy++)
            for (int xx = Math.Max(0, cx - 1); xx <= Math.Min(room.W - 1, cx + 1); xx++)
            {
                if (state[yy * room.W + xx] != what) continue;
                int at = ((room.Y + yy) * w + room.X + xx) * 4;
                b += px[at]; g += px[at + 1]; r += px[at + 2]; n++;
            }
        (into[0], into[1], into[2], into[3]) = (b / n, g / n, r / n, away);
    }

    /// <summary>The cut-out with its own colours, as small as it can be.</summary>
    private static CutOut Whole(byte[] px, int w, int h, Room room, float[] alpha, Pair[] pairs, CutOutFacts facts)
    {
        int left = room.W, top = room.H, right = -1, bottom = -1;
        for (int y = 0; y < room.H; y++)
            for (int x = 0; x < room.W; x++)
                if (alpha[y * room.W + x] > 0) { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        if (right < 0) return new CutOut(w, h, 0, 0, 1, 1, new byte[4], facts);
        int cw = right - left + 1, ch = bottom - top + 1;
        var made = new byte[cw * ch * 4];
        Parallel.For(0, ch, y =>
        {
            for (int x = 0; x < cw; x++)
            {
                int i = (top + y) * room.W + left + x, at = ((room.Y + top + y) * w + room.X + left + x) * 4, o = (y * cw + x) * 4;
                float a = alpha[i];
                if (a <= 0) continue;
                (made[o], made[o + 1], made[o + 2]) = (px[at], px[at + 1], px[at + 2]);
                if (a < 1 && pairs[i].Any)
                {
                    // What is left when the background's part is taken out; where little is left, the colour met nearby.
                    var p = pairs[i];
                    float own = Step(0.25f, 0.85f, a);
                    made[o] = Byte(p.Fb + (p.Bb + (px[at] - p.Bb) / a - p.Fb) * own);
                    made[o + 1] = Byte(p.Fg + (p.Bg + (px[at + 1] - p.Bg) / a - p.Fg) * own);
                    made[o + 2] = Byte(p.Fr + (p.Br + (px[at + 2] - p.Br) / a - p.Fr) * own);
                }
                // What is clear in the picture itself stays clear.
                made[o + 3] = Byte(a * px[at + 3]);
            }
        });
        return new CutOut(w, h, room.X + left, room.Y + top, cw, ch, made, facts);
    }

    private static byte Byte(float v) => (byte)Math.Clamp((int)(v + 0.5f), 0, 255);

    /// <summary>A mask with its edges made soft: three passes of an even mean, each <paramref name="r"/> wide to both sides.</summary>
    internal static byte[] Softened(byte[] mask, int w, int h, double r)
    {
        int half = Math.Max(1, (int)Math.Round(r * 0.65));
        var from = (byte[])mask.Clone();
        var to = new byte[mask.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            var (a, b) = (from, to);
            Parallel.For(0, h, y =>
            {
                int sum = 0, n = half * 2 + 1;
                for (int x = -half; x <= half; x++) sum += a[y * w + Math.Clamp(x, 0, w - 1)];
                for (int x = 0; x < w; x++) { b[y * w + x] = (byte)((sum + n / 2) / n); sum += a[y * w + Math.Min(w - 1, x + half + 1)] - a[y * w + Math.Max(0, x - half)]; }
            });
            Parallel.For(0, w, x =>
            {
                int sum = 0, n = half * 2 + 1;
                for (int y = -half; y <= half; y++) sum += b[Math.Clamp(y, 0, h - 1) * w + x];
                for (int y = 0; y < h; y++) { a[y * w + x] = (byte)((sum + n / 2) / n); sum += b[Math.Min(h - 1, y + half + 1) * w + x] - b[Math.Max(0, y - half) * w + x]; }
            });
        }
        return from;
    }

    // ------------------------------------------------------------------ groups of like colours

    /// <summary>A few groups of like colours, each with how much its colours vary: how far a colour is from all of them.</summary>
    private sealed class Palette
    {
        private const int Groups = 5, Most = 24_000;
        private readonly float[] _mean = new float[Groups * 3], _turn = new float[Groups * 6], _own = new float[Groups];
        private int _n;

        public static Palette Learn(float[] c, List<int> points)
        {
            int step = Math.Max(1, points.Count / Most), n = (points.Count + step - 1) / step;
            var x = new float[n * 3];
            for (int i = 0; i < n; i++) Array.Copy(c, points[i * step] * 3, x, i * 3, 3);
            var group = new int[n];
            int groups = 1;
            Span<double> m = stackalloc double[Groups * 10];
            // The most spread group is cut in two, across the way it is spread, until there are enough.
            for (; groups < Groups; groups++)
            {
                Sums(x, group, n, m);
                int widest = -1;
                double most = 0;
                (double A, double B, double C) along = default;
                for (int g = 0; g < groups; g++)
                {
                    if (m[g * 10] < 12) continue;
                    var (value, way) = Spread(m[(g * 10)..]);
                    if (value * m[g * 10] > most) (most, widest, along) = (value * m[g * 10], g, way);
                }
                if (widest < 0 || most / Math.Max(1, m[widest * 10]) < 0.5) break;
                double k = m[widest * 10], cut = (m[widest * 10 + 1] * along.A + m[widest * 10 + 2] * along.B + m[widest * 10 + 3] * along.C) / k;
                for (int i = 0; i < n; i++) if (group[i] == widest && x[i * 3] * along.A + x[i * 3 + 1] * along.B + x[i * 3 + 2] * along.C > cut) group[i] = groups;
            }
            // Each colour to the nearest group, a few times over.
            for (int turn = 0; turn < 4; turn++)
            {
                Sums(x, group, n, m);
                for (int i = 0; i < n; i++)
                {
                    double best = double.MaxValue;
                    for (int g = 0; g < groups; g++)
                    {
                        double k = m[g * 10];
                        if (k < 1) continue;
                        double a = x[i * 3] - m[g * 10 + 1] / k, b = x[i * 3 + 1] - m[g * 10 + 2] / k, d = x[i * 3 + 2] - m[g * 10 + 3] / k, far = a * a + b * b + d * d;
                        if (far < best) (best, group[i]) = (far, g);
                    }
                }
            }
            Sums(x, group, n, m);
            var made = new Palette();
            for (int g = 0; g < groups; g++)
            {
                double k = m[g * 10];
                if (k < Math.Max(2, n * 0.002)) continue;
                double a = m[g * 10 + 1] / k, b = m[g * 10 + 2] / k, d = m[g * 10 + 3] / k;
                // A little of every colour's own noise is added, or one flat colour would be believed too much.
                double aa = m[g * 10 + 4] / k - a * a + 1.6, ab = m[g * 10 + 5] / k - a * b, ad = m[g * 10 + 6] / k - a * d, bb = m[g * 10 + 7] / k - b * b + 1.0, bd = m[g * 10 + 8] / k - b * d, dd = m[g * 10 + 9] / k - d * d + 1.0;
                double c0 = bb * dd - bd * bd, c1 = ad * bd - ab * dd, c2 = ab * bd - ad * bb, det = aa * c0 + ab * c1 + ad * c2;
                if (det < 1e-9) continue;
                int o = made._n++;
                (made._mean[o * 3], made._mean[o * 3 + 1], made._mean[o * 3 + 2]) = ((float)a, (float)b, (float)d);
                (made._turn[o * 6], made._turn[o * 6 + 1], made._turn[o * 6 + 2]) = ((float)(c0 / det), (float)(c1 / det), (float)(c2 / det));
                (made._turn[o * 6 + 3], made._turn[o * 6 + 4], made._turn[o * 6 + 5]) = ((float)((aa * dd - ad * ad) / det), (float)((ab * ad - aa * bd) / det), (float)((aa * bb - ab * ab) / det));
                made._own[o] = (float)(0.5 * Math.Log(det) - Math.Log(k / n));
            }
            return made;
        }

        /// <summary>How unlikely the colour at a place is for these groups (smaller: more likely).</summary>
        public float Far(float[] c, int at)
        {
            float best = 1e6f;
            for (int g = 0; g < _n; g++)
            {
                float a = c[at] - _mean[g * 3], b = c[at + 1] - _mean[g * 3 + 1], d = c[at + 2] - _mean[g * 3 + 2];
                float v = _own[g] + 0.5f * (a * (a * _turn[g * 6] + 2 * (b * _turn[g * 6 + 1] + d * _turn[g * 6 + 2])) + b * (b * _turn[g * 6 + 3] + 2 * d * _turn[g * 6 + 4]) + d * d * _turn[g * 6 + 5]);
                if (v < best) best = v;
            }
            return best;
        }

        /// <summary>For each group: how many, the sums of the three values, and of their products.</summary>
        private static void Sums(float[] x, int[] group, int n, Span<double> m)
        {
            m.Clear();
            for (int i = 0; i < n; i++)
            {
                var s = m.Slice(group[i] * 10, 10);
                double a = x[i * 3], b = x[i * 3 + 1], c = x[i * 3 + 2];
                s[0]++; s[1] += a; s[2] += b; s[3] += c; s[4] += a * a; s[5] += a * b; s[6] += a * c; s[7] += b * b; s[8] += b * c; s[9] += c * c;
            }
        }

        /// <summary>How far a group is spread, and which way it is spread most.</summary>
        private static (double Value, (double, double, double) Way) Spread(Span<double> s)
        {
            double k = s[0], a = s[1] / k, b = s[2] / k, c = s[3] / k;
            double aa = s[4] / k - a * a, ab = s[5] / k - a * b, ac = s[6] / k - a * c, bb = s[7] / k - b * b, bc = s[8] / k - b * c, cc = s[9] / k - c * c;
            double x = 1, y = 0.31, z = 0.17, value = 0;
            for (int i = 0; i < 24; i++)
            {
                double nx = aa * x + ab * y + ac * z, ny = ab * x + bb * y + bc * z, nz = ac * x + bc * y + cc * z;
                value = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (value < 1e-12) return (0, (1, 0, 0));
                (x, y, z) = (nx / value, ny / value, nz / value);
            }
            return (value, (x, y, z));
        }
    }
}

/// <summary>
/// The smallest cut through a net: each point leans to one of two sides, and is joined to up to eight others; the cheapest way
/// to part them all is found by sending as much as fits from one side to the other (two trees that grow towards each other).
/// </summary>
internal sealed class SmallestCut
{
    private const byte None = 255, Root = 254, Lost = 253;
    private readonly int _n;
    /// <summary>For each point its eight neighbours, and how much still fits through to them. Way e leads to a neighbour, e ^ 1 back.</summary>
    private readonly int[] _to, _left;
    /// <summary>What still fits from the front (above 0) or to the back (below 0).</summary>
    private readonly int[] _end;
    private readonly byte[] _parent;
    private readonly bool[] _back;
    private readonly int[] _time, _far, _next;
    private readonly Queue<int> _lost = new();
    private int _first = -1, _last = -1, _now;

    public SmallestCut(int n)
    {
        _n = n;
        _to = new int[n * 8];
        Array.Fill(_to, -1);
        _left = new int[n * 8];
        _end = new int[n];
        _parent = new byte[n];
        _back = new bool[n];
        _time = new int[n];
        _far = new int[n];
        _next = new int[n];
    }

    /// <summary>A point leans to the front (above 0) or to the back.</summary>
    public void Lean(int p, int much) => _end[p] += much;

    /// <summary>Two points are joined; the way (0 to 3) must be free at both.</summary>
    public void Join(int a, int b, int way, int much)
    {
        (_to[a * 8 + way * 2], _left[a * 8 + way * 2]) = (b, much);
        (_to[b * 8 + way * 2 + 1], _left[b * 8 + way * 2 + 1]) = (a, much);
    }

    private void Wake(int p)
    {
        if (_next[p] >= 0) return;
        if (_last >= 0) _next[_last] = p; else _first = p;
        _last = p;
        _next[p] = p;      // the last one points to itself
    }

    private int Woken()
    {
        while (_first >= 0)
        {
            int p = _first;
            if (_next[p] == p) (_first, _last) = (-1, -1); else _first = _next[p];
            _next[p] = -1;
            if (_parent[p] != None) return p;
        }
        return -1;
    }

    /// <summary>Which points are in front.</summary>
    public bool[] Solve()
    {
        Array.Fill(_next, -1);
        for (int p = 0; p < _n; p++)
        {
            if (_end[p] == 0) { _parent[p] = None; continue; }
            (_parent[p], _back[p], _far[p]) = (Root, _end[p] < 0, 1);
            Wake(p);
        }
        int at = -1;
        while (true)
        {
            if (at < 0 || _parent[at] == None) { at = Woken(); if (at < 0) break; }
            int from = -1, way = 0;
            if (!_back[at])
            {
                for (int e = 0; e < 8; e++)
                {
                    if (_left[at * 8 + e] <= 0) continue;
                    int q = _to[at * 8 + e];
                    if (_parent[q] == None) { (_back[q], _parent[q], _time[q], _far[q]) = (false, (byte)(e ^ 1), _time[at], _far[at] + 1); Wake(q); }
                    else if (_back[q]) { (from, way) = (at, e); break; }
                    else if (_time[q] <= _time[at] && _far[q] > _far[at] + 1) (_parent[q], _time[q], _far[q]) = ((byte)(e ^ 1), _time[at], _far[at] + 1);
                }
            }
            else
            {
                for (int e = 0; e < 8; e++)
                {
                    int q = _to[at * 8 + e];
                    if (q < 0 || _left[q * 8 + (e ^ 1)] <= 0) continue;
                    if (_parent[q] == None) { (_back[q], _parent[q], _time[q], _far[q]) = (true, (byte)(e ^ 1), _time[at], _far[at] + 1); Wake(q); }
                    else if (!_back[q]) { (from, way) = (q, e ^ 1); break; }
                    else if (_time[q] <= _time[at] && _far[q] > _far[at] + 1) (_parent[q], _time[q], _far[q]) = ((byte)(e ^ 1), _time[at], _far[at] + 1);
                }
            }
            _now++;
            if (from < 0) { at = -1; continue; }
            Send(from, way);
            while (_lost.Count > 0) Adopt(_lost.Dequeue());
        }
        var front = new bool[_n];
        for (int p = 0; p < _n; p++) front[p] = _parent[p] != None && !_back[p];
        return front;
    }

    /// <summary>As much as fits goes along the way that was found; points whose way is full are lost.</summary>
    private void Send(int from, int way)
    {
        int to = _to[from * 8 + way], fits = _left[from * 8 + way], p;
        for (p = from; _parent[p] != Root;) { int e = _parent[p], q = _to[p * 8 + e]; fits = Math.Min(fits, _left[q * 8 + (e ^ 1)]); p = q; }
        fits = Math.Min(fits, _end[p]);
        for (p = to; _parent[p] != Root;) { int e = _parent[p]; fits = Math.Min(fits, _left[p * 8 + e]); p = _to[p * 8 + e]; }
        fits = Math.Min(fits, -_end[p]);

        _left[from * 8 + way] -= fits;
        _left[to * 8 + (way ^ 1)] += fits;
        for (p = from; _parent[p] != Root;)
        {
            int e = _parent[p], q = _to[p * 8 + e];
            _left[p * 8 + e] += fits;
            if ((_left[q * 8 + (e ^ 1)] -= fits) == 0) { _parent[p] = Lost; _lost.Enqueue(p); }
            p = q;
        }
        if ((_end[p] -= fits) == 0) { _parent[p] = Lost; _lost.Enqueue(p); }
        for (p = to; _parent[p] != Root;)
        {
            int e = _parent[p], q = _to[p * 8 + e];
            _left[q * 8 + (e ^ 1)] += fits;
            if ((_left[p * 8 + e] -= fits) == 0) { _parent[p] = Lost; _lost.Enqueue(p); }
            p = q;
        }
        if ((_end[p] += fits) == 0) { _parent[p] = Lost; _lost.Enqueue(p); }
    }

    /// <summary>A lost point looks for another parent in its own tree; without one it is free, and its children are lost.</summary>
    private void Adopt(int p)
    {
        const int never = int.MaxValue;
        bool back = _back[p];
        int best = -1, nearest = never;
        for (int e = 0; e < 8; e++)
        {
            int q = _to[p * 8 + e];
            if (q < 0 || (back ? _left[p * 8 + e] : _left[q * 8 + (e ^ 1)]) <= 0 || _back[q] != back || _parent[q] == None) continue;
            // Does it still hang on a root?
            int far = 0, k = q;
            while (true)
            {
                if (_time[k] == _now) { far += _far[k]; break; }
                int up = _parent[k];
                far++;
                if (up == Root) { _time[k] = _now; _far[k] = 1; break; }
                if (up is Lost or None) { far = never; break; }
                k = _to[k * 8 + up];
            }
            if (far == never) continue;
            if (far < nearest) (best, nearest) = (e, far);
            for (k = q; _time[k] != _now; k = _to[k * 8 + _parent[k]]) { _time[k] = _now; _far[k] = far--; }
        }
        if (best >= 0) { (_parent[p], _time[p], _far[p]) = ((byte)best, _now, nearest + 1); return; }
        _parent[p] = None;
        for (int e = 0; e < 8; e++)
        {
            int q = _to[p * 8 + e];
            if (q < 0 || _back[q] != back || _parent[q] == None) continue;
            if ((back ? _left[p * 8 + e] : _left[q * 8 + (e ^ 1)]) > 0) Wake(q);
            if (_parent[q] == (e ^ 1)) { _parent[q] = Lost; _lost.Enqueue(q); }
        }
    }
}
