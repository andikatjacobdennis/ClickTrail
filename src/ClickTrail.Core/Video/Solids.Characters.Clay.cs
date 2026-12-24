namespace ClickTrail.Core.Video;

/// <summary>The points and triangles of a surface before it becomes a part of a figure.</summary>
internal sealed class ClaySurface
{
    public List<V3> Points { get; } = new();
    /// <summary>For each point the way its surface faces.</summary>
    public List<V3> Ways { get; } = new();
    /// <summary>Three numbers of points for each triangle, against the clock seen from outside.</summary>
    public List<int> Faces { get; } = new();

    public int Add(V3 p, V3 way) { Points.Add(p); Ways.Add(way); return Points.Count - 1; }

    /// <summary>A flat piece with four corners, against the clock seen from outside; it is cut along its shorter way across.</summary>
    public void Quad(int a, int b, int c, int d)
    {
        if ((Points[a] - Points[c]).Length <= (Points[b] - Points[d]).Length) Faces.AddRange(new[] { a, b, c, a, c, d });
        else Faces.AddRange(new[] { a, b, d, b, c, d });
    }

    /// <summary>Takes a piece out of it: every triangle that reaches into the place; the edge of the hole, all round, to sew something else to.</summary>
    /// <param name="inside">Less than 0 where nothing is to be left.</param>
    public IReadOnlyList<int> Open(Func<V3, double> inside)
    {
        var gone = Enumerable.Range(0, Points.Count).Where(k => inside(Points[k]) < 0).ToHashSet();
        if (gone.Count == 0) return Array.Empty<int>();
        for (int go = 0; go < 20; go++)
        {
            var edges = new HashSet<(int, int)>();
            var hole = new HashSet<(int, int)>();
            for (int i = 0; i < Faces.Count; i += 3)
            {
                bool cut = gone.Contains(Faces[i]) || gone.Contains(Faces[i + 1]) || gone.Contains(Faces[i + 2]);
                for (int k = 0; k < 3; k++) (cut ? hole : edges).Add((Faces[i + k], Faces[i + (k + 1) % 3]));
            }
            // The edge of the hole: sides of pieces that stay whose other side goes.
            var rim = edges.Where(e => hole.Contains((e.Item2, e.Item1))).ToList();
            var twice = rim.GroupBy(e => e.Item1).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            // Two pieces of the edge that touch in one point: that point goes too.
            if (twice.Count > 0) { foreach (int k in twice) gone.Add(k); continue; }
            for (int i = Faces.Count - 3; i >= 0; i -= 3) if (gone.Contains(Faces[i]) || gone.Contains(Faces[i + 1]) || gone.Contains(Faces[i + 2])) Faces.RemoveRange(i, 3);
            var next = rim.ToDictionary(e => e.Item1, e => e.Item2);
            var loops = new List<List<int>>();
            while (next.Count > 0)
            {
                var loop = new List<int>();
                for (int at = next.Keys.First(); next.Remove(at, out int to); at = to) loop.Add(at);
                loops.Add(loop);
            }
            return loops.MaxBy(l => l.Count) ?? new();
        }
        return Array.Empty<int>();
    }
}

/// <summary>
/// Round shapes that flow into one another like clay: balls, eggs, limbs that get thinner, rings. Whether a place is inside
/// is one sum over all of them, and <see cref="Skin"/> lays one smooth surface over the whole.
/// </summary>
internal sealed class SolidClay
{
    private readonly List<(Func<V3, double> Far, double Soft, char How)> _all = new();
    private V3 _low = new(double.MaxValue, double.MaxValue, double.MaxValue), _high = new(double.MinValue, double.MinValue, double.MinValue);

    private SolidClay With(Func<V3, double> far, double soft, V3 low, V3 high)
    {
        _all.Add((far, soft, '+'));
        _low = new(Math.Min(_low.X, low.X), Math.Min(_low.Y, low.Y), Math.Min(_low.Z, low.Z));
        _high = new(Math.Max(_high.X, high.X), Math.Max(_high.Y, high.Y), Math.Max(_high.Z, high.Z));
        return this;
    }

    /// <param name="soft">How widely it flows into what is there already; 0: they only meet.</param>
    public SolidClay Ball(V3 at, double r, double soft = 0) { V3 all = new(r, r, r); return With(p => (p - at).Length - r, soft, at - all, at + all); }

    public SolidClay Egg(V3 at, V3 r, double soft = 0, SolidTurn? turn = null)
    {
        var back = turn?.Back;
        double most = Math.Max(r.X, Math.Max(r.Y, r.Z));
        V3 all = turn is null ? r : new(most, most, most);
        return With(EggOf(at, r, back), soft, at - all, at + all);
    }

    /// <summary>How far a place is outside an egg (less than 0 inside).</summary>
    public static Func<V3, double> EggOf(V3 at, V3 r, SolidTurn? back = null) => p =>
    {
        var q = p - at;
        if (back is { } turned) q = turned.Of(q);
        V3 a = new(q.X / r.X, q.Y / r.Y, q.Z / r.Z), b = new(a.X / r.X, a.Y / r.Y, a.Z / r.Z);
        double near = a.Length, slope = b.Length;
        return slope < 1e-12 ? -Math.Min(r.X, Math.Min(r.Y, r.Z)) : near * (near - 1) / slope;
    };

    /// <summary>A round limb from one place to another, as thick as said at each end.</summary>
    public SolidClay Limb(V3 a, V3 b, double ra, double rb, double soft = 0)
    {
        double most = Math.Max(ra, rb);
        V3 all = new(most, most, most), low = new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)), high = new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
        return With(LimbOf(a, b, ra, rb), soft, low - all, high + all);
    }

    public static Func<V3, double> LimbOf(V3 a, V3 b, double ra, double rb)
    {
        var ba = b - a;
        double l2 = ba.Dot(ba), rr = ra - rb, a2 = l2 - rr * rr, il2 = 1 / l2;
        return p =>
        {
            var pa = p - a;
            double y = pa.Dot(ba), z = y - l2;
            var side = pa * l2 - ba * y;
            double x2 = side.Dot(side), y2 = y * y * l2, z2 = z * z * l2, k = Math.Sign(rr) * rr * rr * x2;
            if (Math.Sign(z) * a2 * z2 > k) return Math.Sqrt(x2 + z2) * il2 - rb;
            if (Math.Sign(y) * a2 * y2 < k) return Math.Sqrt(x2 + y2) * il2 - ra;
            return (Math.Sqrt(x2 * a2 * il2) + y * rr) * il2 - ra;
        };
    }

    /// <summary>A round ring: a collar, a cuff.</summary>
    /// <param name="wide">How far it reaches from its middle in its own x and y directions.</param>
    public SolidClay Ring(V3 at, V3 axis, (double X, double Y) wide, double thick, double soft = 0)
    {
        var back = Placing.Pointing(axis).Back;
        double most = Math.Max(wide.X, wide.Y) + thick;
        V3 all = new(most, most, most);
        return With(p =>
        {
            var q = back.Of(p - at);
            // Where an oval ring runs, seen from its middle.
            double a = Math.Atan2(q.Y / wide.Y, q.X / wide.X), x = q.X - wide.X * Math.Cos(a), y = q.Y - wide.Y * Math.Sin(a);
            return Math.Sqrt(x * x + y * y + q.Z * q.Z) - thick;
        }, soft, at - all, at + all);
    }

    /// <summary>Takes away what lies inside of something.</summary>
    public SolidClay Cut(Func<V3, double> of, double soft = 0) { _all.Add((of, soft, '-')); return this; }

    /// <summary>Keeps only what lies inside of something.</summary>
    public SolidClay Within(Func<V3, double> of, double soft = 0) { _all.Add((of, soft, '=')); return this; }

    /// <summary>How far a place is outside (less than 0 inside); right near the surface.</summary>
    public double At(V3 p)
    {
        double far = double.PositiveInfinity;
        foreach (var (of, soft, how) in _all)
        {
            double one = of(p);
            far = how switch { '+' => Least(far, one, soft), '-' => -Least(-far, one, soft), _ => -Least(-far, -one, soft) };
        }
        return far;
    }

    private static double Least(double a, double b, double soft)
    {
        if (soft <= 0 || double.IsInfinity(a)) return Math.Min(a, b);
        double h = Math.Max(soft - Math.Abs(a - b), 0) / soft;
        return Math.Min(a, b) - h * h * soft / 4;
    }

    /// <summary>The way out of it from a place: that way its surface faces there.</summary>
    public V3 Way(V3 p)
    {
        const double e = 2e-4;
        return new V3(At(p + V3.Right * e) - At(p - V3.Right * e), At(p + V3.Away * e) - At(p - V3.Away * e), At(p + V3.Up * e) - At(p - V3.Up * e)) / (2 * e);
    }

    /// <summary>The place of its surface nearest to one that is close to it.</summary>
    public V3 Onto(V3 p, int goes = 5, double most = 0.02)
    {
        for (int k = 0; k < goes; k++)
        {
            double far = At(p);
            if (Math.Abs(far) < 1e-7) break;
            var way = Way(p);
            double slope = way.Dot(way);
            if (slope < 1e-9) break;
            var step = way * (far / slope);
            p -= step.Length > most ? step.Unit * most : step;
        }
        return p;
    }

    /// <summary>Where one that comes from outside first meets it; null when it passes by.</summary>
    public V3? Meet(V3 from, V3 along, double most = 2)
    {
        var way = along.Unit;
        double t = 0;
        for (int k = 0; k < 400 && t < most; k++)
        {
            double far = At(from + way * t);
            if (far < 1e-6) return from + way * t;
            t += Math.Max(1e-5, far * 0.7);
        }
        return null;
    }

    /// <summary>
    /// One smooth surface over all of it. Space is cut into boxes; where the surface runs through one, it gets a point, which
    /// is then moved right onto the surface.
    /// </summary>
    /// <param name="step">How large the boxes are at a place along x, y or z (0, 1, 2).</param>
    public ClaySurface Skin(Func<int, double, double> step)
    {
        double[] Steps(int axis)
        {
            double at = _low[axis], end = _high[axis], edge = step(axis, at) * 1.6;
            var made = new List<double> { at - edge };
            while (made[^1] < end + edge) made.Add(made[^1] + step(axis, made[^1]));
            return made.ToArray();
        }
        double[] xs = Steps(0), ys = Steps(1), zs = Steps(2);
        int nx = xs.Length, ny = ys.Length, nz = zs.Length;
        var far = new float[nx * ny * nz];
        Parallel.For(0, nz, k => { for (int j = 0, at = k * nx * ny; j < ny; j++) for (int i = 0; i < nx; i++, at++) far[at] = (float)At(new(xs[i], ys[j], zs[k])); });
        int Of(int i, int j, int k) => (k * ny + j) * nx + i;
        var number = new int[far.Length];
        Array.Fill(number, -1);
        var first = new List<V3>();
        Span<double> f = stackalloc double[8];
        for (int k = 0; k + 1 < nz; k++)
            for (int j = 0; j + 1 < ny; j++)
                for (int i = 0; i + 1 < nx; i++)
                {
                    int inside = 0;
                    for (int c = 0; c < 8; c++) { f[c] = far[Of(i + (c & 1), j + (c >> 1 & 1), k + (c >> 2))]; if (f[c] < 0) inside++; }
                    if (inside is 0 or 8) continue;
                    V3 sum = V3.Zero;
                    int many = 0;
                    V3 Corner(int c) => new(xs[i + (c & 1)], ys[j + (c >> 1 & 1)], zs[k + (c >> 2)]);
                    for (int a = 0; a < 8; a++)
                        foreach (int bit in Bits)
                        {
                            int b = a | bit;
                            if (b == a || f[a] < 0 == f[b] < 0) continue;
                            sum += Corner(a).To(Corner(b), f[a] / (f[a] - f[b]));
                            many++;
                        }
                    number[Of(i, j, k)] = first.Count;
                    first.Add(sum / many);
                }
        var points = new V3[first.Count];
        var ways = new V3[first.Count];
        Parallel.For(0, points.Length, p => { points[p] = Onto(first[p]); var way = Way(points[p]); ways[p] = way.Length > 1e-9 ? way.Unit : V3.Up; });
        var made = new ClaySurface();
        made.Points.AddRange(points);
        made.Ways.AddRange(ways);
        // Where two neighbours lie on different sides, the four boxes round the line between them share a piece of surface.
        for (int k = 1; k + 1 < nz; k++)
            for (int j = 1; j + 1 < ny; j++)
                for (int i = 1; i + 1 < nx; i++)
                {
                    bool here = far[Of(i, j, k)] < 0;
                    void Piece(bool there, int a, int b, int c, int d)
                    {
                        if (here == there || a < 0 || b < 0 || c < 0 || d < 0) return;
                        if (here) made.Quad(a, b, c, d); else made.Quad(a, d, c, b);
                    }
                    Piece(far[Of(i + 1, j, k)] < 0, number[Of(i, j - 1, k - 1)], number[Of(i, j, k - 1)], number[Of(i, j, k)], number[Of(i, j - 1, k)]);
                    Piece(far[Of(i, j + 1, k)] < 0, number[Of(i - 1, j, k - 1)], number[Of(i - 1, j, k)], number[Of(i, j, k)], number[Of(i, j, k - 1)]);
                    Piece(far[Of(i, j, k + 1)] < 0, number[Of(i - 1, j - 1, k)], number[Of(i, j - 1, k)], number[Of(i, j, k)], number[Of(i - 1, j, k)]);
                }
        return made;
    }

    private static readonly int[] Bits = { 1, 2, 4 };
}
