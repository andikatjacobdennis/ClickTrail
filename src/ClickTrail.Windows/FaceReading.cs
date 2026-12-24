using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The parts of a face that move, laid out flat from a picture as if it looked straight into the camera: each is always in
/// the same place then, however the head is held.
/// </summary>
internal static class FlatFace
{
    /// <summary>A part: where its numbers begin, its upper left place in distances between the eyes, how many places it has across and down, and how far apart they are.</summary>
    internal readonly record struct Part(int At, double X, double Y, int W, int H, double Across, double Down)
    {
        public int Size => W * H;
        /// <summary>The row in which a height of the face is.</summary>
        public double Row(double y) => (y - Y) / Down;
    }

    public static readonly Part EyeL = new(0, -0.82, -0.2, 33, 21, 0.02, 0.02), EyeR = EyeL with { At = EyeL.At + EyeL.Size, X = 0.18 };
    public static readonly Part BrowL = new(EyeR.At + EyeR.Size, -0.77, -0.86, 10, 73, 0.06, 0.0125), BrowR = BrowL with { At = BrowL.At + BrowL.Size, X = 0.23 };
    public static readonly Part Nose = new(BrowR.At + BrowR.Size, -0.3, 0.1, 13, 73, 0.05, 0.0125);
    public static readonly Part Low = new(Nose.At + Nose.Size, -0.24, 0.62, 9, 88, 0.06, 0.02);
    private static readonly int All = Low.At + Low.Size;
    private static readonly (float X, float Y, float Z)[] Places = Of(new[] { EyeL, EyeR, BrowL, BrowR, Nose, Low });

    private static (float, float, float)[] Of(Part[] parts)
    {
        var made = new (float, float, float)[All];
        foreach (var p in parts)
            for (int j = 0; j < p.H; j++)
                for (int i = 0; i < p.W; i++)
                {
                    double x = p.X + i * p.Across, y = p.Y + j * p.Down;
                    made[p.At + j * p.W + i] = ((float)x, (float)y, (float)HeadShape.Depth(x, y));
                }
        return made;
    }

    /// <summary>The greys of all the parts.</summary>
    /// <param name="width">How wide the whole picture is.</param>
    public static unsafe byte[] Of(HeadPicture picture, HeadPose pose, int width)
    {
        double* r = stackalloc double[9];
        pose.Turned(r);
        double far = HeadShape.Far(pose.Size, width);
        var made = new byte[All];
        for (int i = 0; i < made.Length; i++)
        {
            var (x, y, z) = Places[i];
            double near = pose.Size / (1 - (r[6] * x + r[7] * y + r[8] * z) / far);
            made[i] = (byte)Math.Clamp(picture.At(pose.X + near * (r[0] * x + r[1] * y + r[2] * z), pose.Y + near * (r[3] * x + r[4] * y + r[5] * z)) + 0.5f, 0, 255);
        }
        return made;
    }
}

/// <summary>
/// Reads from the flat faces of a whole film what the eyes, the brows and the mouth do: always against how this person
/// usually looks, so that nobody's face has to be known beforehand.
/// </summary>
internal sealed class FaceReading
{
    private const double Degree = 180 / Math.PI;
    private readonly HeadPose[] _poses;
    private readonly byte[]?[] _flats;
    /// <summary>The pictures in which the face is seen, and those of them in which the head is held about as usual.</summary>
    private readonly int[] _known, _calm;
    private readonly byte[] _usual = Array.Empty<byte>();

    /// <summary>How the head is usually held.</summary>
    public HeadPose Usual { get; }
    /// <summary>True when the eyes are seen to shut.</summary>
    public bool Blinks { get; private set; }
    /// <summary>False when the face is seen in too few pictures to tell anything.</summary>
    public bool Enough => _known.Length >= 3;

    /// <param name="crooked">How far a head that is held upright was found tilted.</param>
    public FaceReading(HeadPose[] poses, byte[]?[] flats, double crooked = 0)
    {
        (_poses, _flats) = (poses, flats);
        _known = Enumerable.Range(0, poses.Length).Where(i => flats[i] is not null).ToArray();
        _calm = Array.Empty<int>();
        if (!Enough) return;
        double Of(Func<HeadPose, double> what) => Share(_known.Select(i => what(poses[i])), 0.5);
        double nod = Of(p => p.Nod);
        nod += Of(p => p.CountedFrom(nod).Nod);
        _poses = poses = Array.ConvertAll(poses, p => p.Size > 0 ? p.CountedFrom(nod) is var c ? c with { Tilt = c.Tilt - crooked } : p : p);
        Usual = new HeadPose(Of(p => p.X), Of(p => p.Y), Of(p => p.Size), Of(p => p.Tilt), Of(p => p.Turn), Of(p => p.Nod));
        var near = _known.OrderBy(i => Math.Abs(poses[i].Turn - Usual.Turn) + Math.Abs(poses[i].Nod - Usual.Nod)).Take(Math.Max(3, _known.Length * 6 / 10)).OrderBy(i => i).ToArray();
        _calm = Thin(near, 120);
        _usual = Middle(_calm);
    }

    private static double Share(IEnumerable<double> values, double share)
    {
        var v = values.ToArray();
        Array.Sort(v);
        return v[(int)Math.Clamp(share * v.Length, 0, v.Length - 1)];
    }

    private static int[] Thin(int[] from, int most) => from.Length <= most ? from : Enumerable.Range(0, most).Select(i => from[(int)((i + 0.5) * from.Length / most)]).ToArray();

    /// <summary>What is usual in each place, from some pictures.</summary>
    private byte[] Middle(IReadOnlyList<int> pictures)
    {
        var made = new byte[_flats[pictures[0]]!.Length];
        var some = new byte[pictures.Count];
        for (int k = 0; k < made.Length; k++)
        {
            for (int i = 0; i < some.Length; i++) some[i] = _flats[pictures[i]]![k];
            Array.Sort(some);
            made[k] = some[some.Length / 2];
        }
        return made;
    }

    /// <summary>What the face does in each picture; a picture in which it is not seen stays as the one before it, not seen.</summary>
    public FaceMove[] Read()
    {
        int n = _poses.Length;
        var made = new FaceMove[n];
        double wide = 2 * HeadShape.A * Usual.Size;
        // The nose moves only with the head: where it is not quite where it should be, the head was found a little too high or low.
        var nose = Each(f => Moved(f, FlatFace.Nose, 0.32, 0.8, 0.12, 0.002));
        var (highL, highR) = (Height(FlatFace.BrowL), Height(FlatFace.BrowR));
        var (browL, browR) = (Each(f => Moved(f, FlatFace.BrowL, highL - 0.22, highL + 0.22, 0.24, 0.0006)), Each(f => Moved(f, FlatFace.BrowR, highR - 0.22, highR + 0.22, 0.24, 0.0006)));
        for (int i = 0; i < n; i++) { browL[i] -= 0.8 * nose[i]; browR[i] -= 0.8 * nose[i]; }
        var (edgeL, darkL) = Eyes(FlatFace.EyeL);
        var (edgeR, darkR) = Eyes(FlatFace.EyeR);
        var mouth = Mouths(nose);
        double Usually(double[] v) => Share(_known.Select(i => v[i]), 0.5);
        var (bl, br) = (Usually(browL), Usually(browR));
        var (el, er, dl, dr) = (Range(edgeL), Range(edgeR), Range(darkL), Range(darkR));
        Blinks = el.Blinks || er.Blinks;

        (double Shut, double Open, bool Blinks) Range(double[] v)
        {
            double open = Usually(v), low = Share(_known.Select(i => v[i]), 0.012);
            return low < 0.55 * open ? (low, open, true) : (0.3 * open, open, false);
        }
        double Open(double edge, double dark, (double Shut, double Open, bool Blinks) e, (double Shut, double Open, bool Blinks) d)
        {
            double One(double v, (double Shut, double Open, bool Blinks) r) => Math.Clamp((v - r.Shut) / Math.Max(1e-6, r.Open - r.Shut), 0, 1.5);
            double open = 0.65 * One(edge, e) + 0.35 * One(dark, d);
            // A little more or less is how the light falls; shut is shut.
            return open < 0.28 ? 0 : open > 0.8 ? Math.Min(1.3, 1 + Math.Max(0, open - 1.15) * 0.8) : (open - 0.28) / 0.52;
        }

        var last = FaceMove.None;
        for (int i = 0; i < n; i++)
        {
            if (_flats[i] is null) { made[i] = last with { Seen = 0, EyeL = 1, EyeR = 1, Mouth = 0 }; continue; }
            var p = _poses[i];
            double l = Open(edgeL[i], darkL[i], el, dl), r = Open(edgeR[i], darkR[i], er, dr), turn = p.Turn - Usual.Turn;
            // With the head turned far, the eye on the far side is hardly seen: it does what the near one does.
            if (turn > 0.42) r = l; else if (turn < -0.42) l = r;
            // Eyes shut together; that one of them alone is shut has to be plain to see.
            if (Math.Abs(l - r) < 0.45) l = r = Math.Min(1.3, (l + r) / 2);
            double Brow(double at, double own) => own - at is var up && up > 0 ? Math.Min(1.4, up / 0.13) : Math.Max(-1.2, up / 0.07);
            made[i] = last = new(1, (p.X - Usual.X) / wide, (p.Y - Usual.Y) / wide, p.Size / Usual.Size, p.Tilt * Degree, turn * Degree, (p.Nod - Usual.Nod) * Degree,
                l, r, Brow(browL[i], bl), Brow(browR[i], br), Math.Clamp((mouth[i] - 0.015) / 0.31, 0, 1));
        }
        return made;
    }

    private double[] Each(Func<byte[], double> what)
    {
        var made = new double[_flats.Length];
        Parallel.For(0, made.Length, i => { if (_flats[i] is { } f) made[i] = what(f); });
        return made;
    }

    // ------------------------------------------------------------------ eyes

    /// <summary>
    /// How much an eye shows: the edges to the left and right of what is dark in it (as high as the eye is open), and how much
    /// is dark. Both are nearly nothing when the lid is down.
    /// </summary>
    private (double[] Edge, double[] Dark) Eyes(FlatFace.Part p)
    {
        var all = _usual.AsSpan(p.At, p.Size).ToArray();
        Array.Sort(all);
        double usual = Math.Max(12.0, all[all.Length * 7 / 10]);
        var (edges, darks) = (new double[_flats.Length], new double[_flats.Length]);
        Parallel.For(0, _flats.Length, i =>
        {
            if (_flats[i] is not { } f) return;
            var v = f.AsSpan(p.At, p.Size).ToArray();
            Array.Sort(v);
            double skin = Math.Clamp(v[v.Length * 7 / 10], 0.6 * usual, 1.5 * usual), least = 0.05 * skin + 1.5, edge = 0, dark = 0;
            for (int y = 1; y < p.H - 1; y++)
                for (int x = 1; x < p.W - 1; x++)
                {
                    int o = p.At + y * p.W + x;
                    edge += Math.Max(0, Math.Abs(f[o + 1] - f[o - 1]) - least);
                    dark += Math.Max(0, 0.72 * skin - f[o]);
                }
            (edges[i], darks[i]) = (edge / skin, dark / skin);
        });
        return (edges, darks);
    }

    // ------------------------------------------------------------------ brows and nose

    /// <summary>How high a brow usually is: a dark band above the eye.</summary>
    private double Height(FlatFace.Part p)
    {
        var row = new double[p.H];
        for (int y = 0; y < p.H; y++) for (int x = 0; x < p.W; x++) row[y] += _usual[p.At + y * p.W + x] / (double)p.W;
        double Mean(int from, int to) { double sum = 0; int n = 0; for (int y = Math.Max(0, from); y <= Math.Min(p.H - 1, to); y++) { sum += row[y]; n++; } return n == 0 ? 0 : sum / n; }
        var (high, most) = (-0.42, 0.0);
        for (int y = (int)p.Row(-0.7); y <= (int)p.Row(-0.22); y++)
        {
            double at = p.Y + y * p.Down, dark = (Math.Min(Mean(y - 15, y - 8), Mean(y + 7, y + 11)) - Mean(y - 2, y + 2)) * Math.Exp(-Math.Pow((at + 0.42) / 0.2, 2));
            if (dark > most) (most, high) = (dark, at);
        }
        return high;
    }

    /// <summary>How far down the rows of a part are against where they usually are, in distances between the eyes.</summary>
    /// <param name="most">How far they can have moved.</param>
    /// <param name="hold">How much more alike a place farther away has to be.</param>
    private double Moved(byte[] f, FlatFace.Part p, double top, double bottom, double most, double hold)
    {
        int a = Math.Max(0, (int)Math.Round(p.Row(top))), b = Math.Min(p.H - 1, (int)Math.Round(p.Row(bottom))), reach = (int)Math.Round(most / p.Down), count = b - a + 1;
        var off = new double[2 * reach + 1];
        for (int s = -reach; s <= reach; s++)
        {
            double all = 0, weights = 0;
            // Three places side by side together, so that grain says little.
            for (int x = 0; x + 2 < p.W; x += 2)
            {
                double sa = 0, sb = 0;
                int n = 0;
                for (int y = a; y <= b; y++) { int to = y + s; if (to < 0 || to >= p.H) continue; sa += Three(_usual, x, y); sb += Three(f, x, to); n++; }
                if (n < count / 2) continue;
                (sa, sb) = (sa / n, sb / n);
                double sum = 0;
                for (int y = a; y <= b; y++) { int to = y + s; if (to < 0 || to >= p.H) continue; double d = Three(_usual, x, y) - sa - (Three(f, x, to) - sb); sum += Math.Min(d * d, 900); }
                all += sum / n; weights++;
            }
            off[s + reach] = weights > 0 ? all / weights : double.MaxValue;
        }
        double usual = off.Where(v => v < double.MaxValue).DefaultIfEmpty(1).Average() + 1e-9, least = double.MaxValue;
        int best = reach;
        for (int i = 0; i < off.Length; i++)
        {
            if (off[i] == double.MaxValue) continue;
            double v = off[i] / usual + hold * (i - reach) * (i - reach);
            if (v < least) (least, best) = (v, i);
        }
        double part = 0;
        if (best > 0 && best < off.Length - 1 && off[best - 1] < double.MaxValue && off[best + 1] < double.MaxValue && off[best - 1] - 2 * off[best] + off[best + 1] is > 1e-9 and var bend)
            part = Math.Clamp((off[best - 1] - off[best + 1]) / (2 * bend), -0.5, 0.5);
        return (best - reach + part) * p.Down;

        double Three(byte[] v, int x, int y) { int o = p.At + y * p.W + x; return (v[o] + v[o + 1] + v[o + 2]) / 3.0; }
    }

    // ------------------------------------------------------------------ mouth

    /// <summary>
    /// How far the mouth is open in each picture. A shut mouth is known; an open one looks like it above the gap, and what is
    /// below the gap is the same as before, farther down. So the gap is searched that explains the picture best. Which picture
    /// shows the mouth shut is found the same way: the others are openings of it, and not the other way round.
    /// </summary>
    private double[] Mouths(double[] nose)
    {
        var p = FlatFace.Low;
        int count = _flats.Length;
        // The rows of the part from the middle of the mouth, light made equal by the nose, and put where the nose says.
        double own = Light(_usual);
        var rows = new float[count][];
        Parallel.For(0, count, i =>
        {
            if (_flats[i] is not { } f) return;
            double gain = Math.Clamp(own / Math.Max(1, Light(f)), 0.5, 2), down = nose[i] / p.Down;
            var made = new float[p.Size];
            for (int y = 0; y < p.H; y++)
            {
                double at = Math.Clamp(y + down, 0, p.H - 1.001);
                int k = (int)at;
                for (int x = 0; x < p.W; x++) { int o = p.At + k * p.W + x; made[y * p.W + x] = (float)((f[o] + (f[o + p.W] - f[o]) * (at - k)) * gain); }
            }
            rows[i] = made;
        });
        float[] shut = Array.Empty<float>();
        int line = 0;
        double best = double.MaxValue;
        var some = Thin(_calm, 40);
        var sums = new (double Sum, int Line)[Math.Min(24, some.Length)];
        var tried = Thin(some, sums.Length);
        Parallel.For(0, tried.Length, k =>
        {
            var one = rows[tried[k]];
            int at = Line(one);
            double sum = 0;
            foreach (int i in some) sum += Gap(rows[i], one, at).Cost;
            sums[k] = (sum, at);
        });
        for (int k = 0; k < tried.Length; k++) if (sums[k].Sum < best) (best, line, shut) = (sums[k].Sum, sums[k].Line, rows[tried[k]]);
        // From all pictures in which it is shut, it is known without grain.
        for (int round = 0; round < 2; round++)
        {
            var closed = _calm.Where(i => Gap(rows[i], shut, line).Open < 0.03).ToArray();
            if (closed.Length < 3) break;
            var made = new float[p.Size];
            var v = new float[closed.Length];
            for (int o = 0; o < made.Length; o++) { for (int i = 0; i < v.Length; i++) v[i] = rows[closed[i]][o]; Array.Sort(v); made[o] = v[v.Length / 2]; }
            (shut, line) = (made, Line(made));
        }
        var open = new double[count];
        Parallel.For(0, count, i => { if (rows[i] is { } r) open[i] = Gap(r, shut, line).Open; });
        return open;

        double Light(byte[] f) { double sum = 0; var q = FlatFace.Nose; for (int i = 0; i < q.Size; i++) sum += f[q.At + i]; return sum / q.Size; }

        // The row between the lips: a dark line across, about as far below the eyes as mouths are.
        int Line(float[] f)
        {
            var row = new double[p.H];
            for (int y = 0; y < p.H; y++) for (int x = 0; x < p.W; x++) row[y] += f[y * p.W + x] / p.W;
            var (at, most) = ((int)p.Row(1.08), double.MinValue);
            for (int y = (int)p.Row(0.82); y <= (int)p.Row(1.4); y++)
            {
                double round = 0;
                for (int d = 4; d <= 8; d++) round += (row[y - d] + row[y + d]) / 10;
                double dark = (round - row[y]) * Math.Exp(-Math.Pow((p.Y + y * p.Down - 1.08) / 0.3, 2));
                if (dark > most) (most, at) = (dark, y);
            }
            return at;
        }

        (double Open, double Cost) Gap(float[] f, float[] shut, int line)
        {
            const int most = 26;
            double far = Math.Max(6, 0.14 * own), dark = 0.5 * own, skin = 1 / (far * far);
            int top = Math.Max(0, line - 12), tall = Math.Min(p.H - most - line, 30);
            Span<double> cost = stackalloc double[most + 1];
            // Above the lips nothing changes; between them it is mostly dark, sometimes teeth or tongue; below, all has gone down.
            double above = 0;
            for (int y = top; y < line; y++) above += Row(y, y);
            double between = 0;
            for (int g = 0; g <= most; g++)
            {
                double below = 0;
                for (int y = line; y < line + tall; y++) below += Row(y + g, y);
                cost[g] = above + between + below;
                double seen = 0;
                for (int x = 0; x < p.W; x++) seen += f[(line + g) * p.W + x] / p.W;
                between += p.W * (seen < dark ? 0.12 : 0.45);
            }
            int best = 0;
            for (int g = 1; g <= most; g++) if (cost[g] < cost[best]) best = g;
            double part = 0;
            if (best > 0 && best < most && cost[best - 1] - 2 * cost[best] + cost[best + 1] is > 1e-9 and var bend) part = Math.Clamp((cost[best - 1] - cost[best + 1]) / (2 * bend), -0.5, 0.5);
            return ((best + part) * p.Down, cost[best]);

            double Row(int now, int then)
            {
                double sum = 0;
                for (int x = 0; x < p.W; x++) { double d = f[now * p.W + x] - shut[then * p.W + x]; sum += Math.Min(1, d * d * skin); }
                return sum;
            }
        }
    }
}
