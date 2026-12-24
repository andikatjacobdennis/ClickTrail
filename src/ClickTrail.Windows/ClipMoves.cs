namespace ClickTrail.Windows;

/// <summary>
/// How a whole picture lies in another: moved, turned and larger or smaller. Places are measured from the picture's middle,
/// in widths of the picture, so it is the same at every size.
/// </summary>
internal readonly record struct Shift(double A, double B, double X, double Y)
{
    public static readonly Shift None = new(1, 0, 0, 0);

    public static Shift Of(double x, double y, double angle, double scale) => new(scale * Math.Cos(angle), scale * Math.Sin(angle), x, y);

    public double Angle => Math.Atan2(B, A);
    public double Scale => Math.Sqrt(A * A + B * B);

    public (double X, double Y) At(double x, double y) => (A * x - B * y + X, B * x + A * y + Y);

    /// <summary>This one first, then another.</summary>
    public Shift Then(Shift n) => new(n.A * A - n.B * B, n.B * A + n.A * B, n.A * X - n.B * Y + n.X, n.B * X + n.A * Y + n.Y);

    public Shift Back()
    {
        double d = Math.Max(1e-12, A * A + B * B), a = A / d, b = -B / d;
        return new(a, b, -(a * X - b * Y), -(b * X + a * Y));
    }

    /// <summary>The same for places in pixels of a picture (0 at its corner).</summary>
    public Plane In(int w, int h)
    {
        double cx = w / 2.0, cy = h / 2.0;
        return new(A, -B, cx - A * cx + B * cy + X * w, B, A, cy - B * cx - A * cy + Y * w, 0, 0);
    }

    /// <summary>From a plane that only moves, turns and grows.</summary>
    public static Shift Of(Plane p, int w, int h)
    {
        var (x, y) = p.At(w / 2.0, h / 2.0);
        return new((p.A + p.E) / 2, (p.D - p.B) / 2, (x - w / 2.0) / w, (y - h / 2.0) / w);
    }
}

/// <summary>
/// How the whole picture of a clip moves from one picture to the next, and how its light changes. It is looked at once, in
/// small copies and in runs of pictures one after another, and kept: a long clip never has to be in memory.
/// </summary>
internal sealed class ClipMoves
{
    /// <summary>Pictures are looked at about this wide.</summary>
    internal const int Across = 480;
    /// <summary>How many pictures are looked at in one go; the first of each run is the last of the one before.</summary>
    internal const int Run = 240;
    /// <summary>The light is measured in this many bands from top to bottom: lamps can flicker in bands.</summary>
    internal const int Bands = 12;
    private const int Block = 8;
    private const byte Form = 3;

    public required int First { get; init; }
    /// <summary>From the first picture to each.</summary>
    public required Shift[] To { get; init; }
    /// <summary>How well each one was found again, 0 to 1.</summary>
    public required float[] Sure { get; init; }
    /// <summary>True where another shot starts.</summary>
    public required bool[] Cut { get; init; }
    /// <summary>How light each picture is against the first, for each band and for blue, green and red (as a logarithm).</summary>
    public required float[][] Light { get; init; }

    public int Count => To.Length;

    /// <summary>From one picture of the clip to another.</summary>
    public Shift Between(int from, int to) => To[Math.Clamp(from - First, 0, Count - 1)].Back().Then(To[Math.Clamp(to - First, 0, Count - 1)]);

    /// <summary>How the pictures from <paramref name="first"/> to <paramref name="last"/> move.</summary>
    /// <param name="stamp">The fingerprint of what is in the file.</param>
    public static ClipMoves Of(string path, string stamp, int first, int last, CancellationToken ct = default)
    {
        (first, last) = (Math.Max(0, first), Math.Max(first, last));
        int a = first / Run, b = Math.Max(a, (last - 1) / Run);
        var runs = new ClipMoves[b - a + 1];
        Parallel.For(0, runs.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = ct }, i => runs[i] = Kept(path, stamp, (a + i) * Run, ct));
        int count = last - first + 1;
        var (to, sure, cut, light) = (new Shift[count], new float[count], new bool[count], new float[count][]);
        var (at, lit) = (Shift.None, new float[Bands * 3]);
        for (int r = 0; r < runs.Length; r++)
        {
            var run = runs[r];
            for (int k = 0; k <= Run; k++)
            {
                int i = run.First + k - first;
                if (i < 0 || i >= count) continue;
                int own = Math.Min(k, run.Count - 1);
                to[i] = at.Then(run.To[own]);
                light[i] = run.Light[own].Zip(lit, (p, q) => p + q).ToArray();
                if (k == 0 && r > 0) continue;
                (sure[i], cut[i]) = (run.Sure[own], k == own && run.Cut[own]);
            }
            at = at.Then(run.To[^1]);
            lit = run.Light[^1].Zip(lit, (p, q) => p + q).ToArray();
        }
        return new ClipMoves { First = first, To = to, Sure = sure, Cut = cut, Light = light };
    }

    private static readonly object[] Gates = Enumerable.Range(0, 16).Select(_ => new object()).ToArray();

    private static ClipMoves Kept(string path, string stamp, int first, CancellationToken ct)
    {
        string key = $"moves|{Form}|{stamp}|{first}";
        lock (Gates[(uint)key.GetHashCode() % Gates.Length])
        {
            if (WorkedOut.Find(key) is { } bytes && Read(bytes, first) is { } known) return known;
            var made = Look(path, first, first + Run, ct);
            WorkedOut.Keep(key, made.Write());
            return made;
        }
    }

    private byte[] Write()
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream))
        {
            w.Write(Form);
            w.Write(Count);
            for (int i = 0; i < Count; i++)
            {
                w.Write(To[i].A); w.Write(To[i].B); w.Write(To[i].X); w.Write(To[i].Y); w.Write(Sure[i]); w.Write(Cut[i]);
                foreach (float v in Light[i]) w.Write(v);
            }
        }
        return stream.ToArray();
    }

    private static ClipMoves? Read(byte[] bytes, int first)
    {
        const int each = 4 * 8 + 4 + 1 + Bands * 3 * 4;
        if (bytes.Length < 5 || bytes[0] != Form || BitConverter.ToInt32(bytes, 1) is var n && (n < 1 || bytes.Length != 5 + (long)n * each)) return null;
        using var r = new BinaryReader(new MemoryStream(bytes, 5, bytes.Length - 5));
        var made = new ClipMoves { First = first, To = new Shift[n], Sure = new float[n], Cut = new bool[n], Light = new float[n][] };
        for (int i = 0; i < n; i++)
        {
            made.To[i] = new Shift(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
            (made.Sure[i], made.Cut[i], made.Light[i]) = (r.ReadSingle(), r.ReadBoolean(), new float[Bands * 3]);
            for (int k = 0; k < Bands * 3; k++) made.Light[i][k] = r.ReadSingle();
        }
        return made;
    }

    // ------------------------------------------------------------------ looking at one run

    /// <summary>What is kept of a picture while the next ones are looked at.</summary>
    private sealed record Seen(GreyPicture Grey, float[] Blocks);

    internal static ClipMoves Look(string path, int first, int last, CancellationToken ct = default)
    {
        using var reader = new ClipReader(path, Across);
        int w = reader.Width, h = reader.Height;
        reader.Seek(Math.Max(0, first - 0.5) / reader.Rate);
        IEnumerable<(int Number, byte[] Pixels)> Pictures()
        {
            (int Number, byte[] Pixels)? before = null;
            while (reader.Next() is { } next)
            {
                ct.ThrowIfCancellationRequested();
                int number = (int)Math.Round(next.At * reader.Rate);
                // The one shown at the first moment may have come a little earlier.
                if (number < first) { before = (first, next.Pixels); continue; }
                if (before is { } b && number > first) yield return b;
                before = null;
                if (number > last) yield break;
                yield return (number, next.Pixels);
            }
            if (before is { } only) yield return only;
        }
        return Look(Pictures(), w, h, first);
    }

    /// <summary>Looks at pictures one after another; where a number is missing, the one before is still shown.</summary>
    internal static ClipMoves Look(IEnumerable<(int Number, byte[] Pixels)> pictures, int w, int h, int first)
    {
        var (to, sure, cut, light) = (new List<Shift>(), new List<float>(), new List<bool>(), new List<float[]>());
        PlaneMatch? key = null, older = null;
        var (keyAt, olderAt, last, olderLast) = (Shift.None, Shift.None, Plane.Same, Plane.Same);
        Seen? before = null;
        foreach (var (number, pixels) in pictures)
        {
            int i = number - first;
            if (i < to.Count) continue;
            while (to.Count < i && to.Count > 0) Same();
            var now = new Seen(GreyPicture.Of(pixels, w, h), Blocks(pixels, w, h));
            if (before is null)
            {
                while (to.Count <= i) { to.Add(Shift.None); sure.Add(1); cut.Add(false); light.Add(new float[Bands * 3]); }
                (key, before) = (PlaneMatch.Of(now.Grey), now);
                continue;
            }
            var found = key?.Find(now.Grey, last, PlaneMoves.Turns);
            bool fresh = false;
            if (key is null || found is not { } f || f.Inside < 0.6 || !Good(f))
            {
                // The view has moved on: it is looked for from the picture before, and then from there on.
                var next = PlaneMatch.Of(before.Grey);
                var near = next?.Find(now.Grey, Plane.Same, PlaneMoves.Turns, wide: true);
                if (near is { } n && Good(n)) (key, keyAt, found) = (next, to[^1], n);
                else if (older is not null && older.Find(now.Grey, olderLast, PlaneMoves.Turns, wide: true) is var again && Good(again))
                {
                    // A flash or a blur: it goes on as before it.
                    (key, keyAt, found) = (older, olderAt, again);
                    for (int k = cut.Count - 1; k >= 0; k--) if (cut[k]) { cut[k] = false; for (; k < sure.Count; k++) sure[k] = 0; break; }
                }
                else fresh = next is not null || key is not null || PlaneMatch.Of(now.Grey) is not null;
            }
            if (fresh)
            {
                // Nothing of the picture before is left: another shot starts here.
                if (!cut[^1]) (older, olderAt, olderLast) = (key, keyAt, last);
                (key, keyAt, last) = (PlaneMatch.Of(now.Grey), to[^1], Plane.Same);
                to.Add(to[^1]); sure.Add(0); cut.Add(true); light.Add(light[^1]);
            }
            else if (found is not { } got) Same();
            else
            {
                if (older is not null && !cut[^1]) older = null;
                last = got.Plane;
                to.Add(keyAt.Then(Shift.Of(got.Plane, w, h)));
                sure.Add((float)Math.Clamp(got.Like * got.Kept, 0, 1));
                cut.Add(false);
                light.Add(Lit(before.Blocks, now.Blocks, to[^2].Back().Then(to[^1]).In(w, h).Back(), w, h, light[^1]));
            }
            before = now;
        }
        if (to.Count == 0) { to.Add(Shift.None); sure.Add(0); cut.Add(false); light.Add(new float[Bands * 3]); }
        return new ClipMoves { First = first, To = to.ToArray(), Sure = sure.ToArray(), Cut = cut.ToArray(), Light = light.ToArray() };

        void Same() { to.Add(to[^1]); sure.Add(sure[^1]); cut.Add(false); light.Add(light[^1]); }
        static bool Good(PlaneMatch.Found f) => f.Like > 0.55 && f.Kept > 0.35 && f.Like * f.Kept > 0.35 && f.Plane.A is > 0.6 and < 1.7;
    }

    /// <summary>The mean blue, green and red of each small square of a picture.</summary>
    private static float[] Blocks(byte[] px, int w, int h)
    {
        int across = w / Block, rows = h / Block;
        var made = new float[across * rows * 3];
        for (int y = 0; y < rows * Block; y++)
            for (int x = 0, i = y * w * 4; x < across * Block; x++, i += 4)
            {
                int o = (y / Block * across + x / Block) * 3;
                made[o] += px[i]; made[o + 1] += px[i + 1]; made[o + 2] += px[i + 2];
            }
        for (int i = 0; i < made.Length; i++) made[i] /= Block * Block;
        return made;
    }

    /// <summary>How light a picture is against the first one: what the one before was, and what changed in each band since.</summary>
    /// <param name="back">Where places of this picture were in the one before.</param>
    private static float[] Lit(float[] before, float[] now, Plane back, int w, int h, float[] was)
    {
        int across = w / Block, rows = h / Block;
        var found = new List<float>[Bands * 3];
        for (int i = 0; i < found.Length; i++) found[i] = new();
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < across; x++)
            {
                var (u, v) = back.At((x + 0.5) * Block, (y + 0.5) * Block);
                u = u / Block - 0.5; v = v / Block - 0.5;
                if (u < 0 || v < 0 || u > across - 1 || v > rows - 1) continue;
                int iu = Math.Min(across - 2, (int)u), iv = Math.Min(rows - 2, (int)v), o = (iv * across + iu) * 3, d = across * 3, band = Math.Min(Bands - 1, y * Bands / rows);
                float fu = (float)(u - iu), fv = (float)(v - iv);
                for (int c = 0; c < 3; c++)
                {
                    float p = (before[o + c] * (1 - fu) + before[o + 3 + c] * fu) * (1 - fv) + (before[o + d + c] * (1 - fu) + before[o + d + 3 + c] * fu) * fv, n = now[(y * across + x) * 3 + c];
                    if (p is > 12 and < 246 && n is > 12 and < 246) found[band * 3 + c].Add(MathF.Log((n + 4) / (p + 4)));
                }
            }
        var made = (float[])was.Clone();
        for (int c = 0; c < 3; c++)
        {
            float all = Middle(Enumerable.Range(0, Bands).SelectMany(b => found[b * 3 + c]).ToList());
            for (int b = 0; b < Bands; b++)
            {
                // A band with little to go by is taken for like the whole.
                var own = found[b * 3 + c];
                float share = Math.Clamp(own.Count / 24f, 0, 1);
                made[b * 3 + c] += share * Middle(own) + (1 - share) * all;
            }
        }
        return made;

        static float Middle(List<float> v)
        {
            if (v.Count == 0) return 0;
            v.Sort();
            return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
        }
    }

    // ------------------------------------------------------------------ smoothing

    /// <summary>
    /// A row of values without its quick changes: each is taken from a straight line laid through its neighbours, the near
    /// ones counting most, so that something that moves evenly goes on moving evenly. Never across a cut.
    /// </summary>
    /// <param name="spread">How far it looks to either side, in pictures (most of the weight lies within it).</param>
    public static double[] Smooth(IReadOnlyList<double> v, double spread, IReadOnlyList<bool>? cut = null)
    {
        int n = v.Count, reach = Math.Max(1, (int)Math.Ceiling(spread * 3));
        var made = new double[n];
        if (spread < 0.05) { for (int i = 0; i < n; i++) made[i] = v[i]; return made; }
        var weight = Enumerable.Range(0, reach + 1).Select(d => Math.Exp(-d * (double)d / (2 * spread * spread))).ToArray();
        int from = 0;
        while (from < n)
        {
            int to = from + 1;
            while (to < n && cut?[to] != true) to++;
            for (int i = from; i < to; i++)
            {
                double s0 = 0, s1 = 0, s2 = 0, t0 = 0, t1 = 0;
                for (int j = Math.Max(from, i - reach); j < Math.Min(to, i + reach + 1); j++)
                {
                    double d = j - i, k = weight[Math.Abs(j - i)];
                    s0 += k; s1 += k * d; s2 += k * d * d; t0 += k * v[j]; t1 += k * d * v[j];
                }
                double det = s0 * s2 - s1 * s1;
                made[i] = det > 1e-9 * s0 * s0 ? (s2 * t0 - s1 * t1) / det : t0 / s0;
            }
            from = to;
        }
        return made;
    }
}
