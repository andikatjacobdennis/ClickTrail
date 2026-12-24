using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A line that belongs to a shape: an edge of it, or a guide that only helps to see its form (the belt of a ball).</summary>
public sealed record SolidChain(IReadOnlyList<V3> Points, bool Closed = false, bool Guide = false);

/// <summary>
/// A shape made of triangles, as the painter takes it: for every point its place, the direction its surface faces, its place
/// on a texture (0 to 1) and a colour of its own with how much of it counts. Made once and never changed; the same key is
/// always the same shape. A model file, a letter with depth or a figure's arm would come in as one of these too.
/// </summary>
public sealed class SolidMesh
{
    /// <summary>Numbers for each point: place 3, direction 3, texture place 2, own colour 3 and its share.</summary>
    public const int Stride = 12;

    internal SolidMesh(string key, float[] points, int[] faces, IReadOnlyList<SolidChain> edges) => (Key, _points, Faces, Edges) = (key, points, faces, edges);

    /// <summary>A mesh whose points are only worked out when somebody asks for them: a frame that is known by its key needs none.</summary>
    private SolidMesh(string key, Func<float[]> points, SolidMesh rest, IReadOnlyList<SolidChain>? edges = null) => (Key, _make, _rest, Faces, Edges) = (key, points, rest, rest.Faces, edges ?? Array.Empty<SolidChain>());

    /// <summary>The same triangles with their points elsewhere, which are only worked out when somebody asks for them.</summary>
    internal static SolidMesh Moved(string key, Func<float[]> points, SolidMesh rest, IReadOnlyList<SolidChain> edges) => new(key, points, rest, edges) { Bent = true };

    private readonly Func<float[]>? _make;
    private float[]? _points;
    private V3[]? _ends;

    private V3[] Ends => _ends ??= EndsOf(Points);

    private static V3[] EndsOf(float[] points)
    {
        double lx = 0, ly = 0, lz = 0, hx = 0, hy = 0, hz = 0;
        for (int i = 0; i < points.Length; i += Stride)
        {
            if (i == 0) (lx, ly, lz, hx, hy, hz) = (points[0], points[1], points[2], points[0], points[1], points[2]);
            (lx, hx) = (Math.Min(lx, points[i]), Math.Max(hx, points[i]));
            (ly, hy) = (Math.Min(ly, points[i + 1]), Math.Max(hy, points[i + 1]));
            (lz, hz) = (Math.Min(lz, points[i + 2]), Math.Max(hz, points[i + 2]));
        }
        return new V3[] { new(lx, ly, lz), new(hx, hy, hz) };
    }

    public string Key { get; }
    public float[] Points => _points ??= _make!();
    /// <summary>Three numbers of points for each triangle, against the clock seen from outside.</summary>
    public int[] Faces { get; }
    public IReadOnlyList<SolidChain> Edges { get; }
    public V3 Low => Ends[0];
    public V3 High => Ends[1];
    /// <summary>A ball of size 1: its outline is a circle, which needs no looking for.</summary>
    public bool Ball { get; init; }
    /// <summary>It is bent somewhere, so it has an outline that is not one of its edges.</summary>
    public bool Bent { get; init; }
    /// <summary>A sheet without a thickness, seen from both sides.</summary>
    public bool Sheet { get; init; }
    /// <summary>How it hangs on a skeleton, when it does.</summary>
    public SolidSkin? Skin { get; init; }

    /// <summary>The same mesh when the joints of its skeleton are like this (see <see cref="SolidSkeleton.Pose"/>); itself when it hangs on none.</summary>
    /// <param name="pose">Where every joint is.</param>
    /// <param name="key">A name for this pose: the same one has to be the same pose always.</param>
    /// <param name="shapes">How much of its shapes (see <see cref="SolidSkin.Shapes"/>) is mixed in, by their numbers.</param>
    public SolidMesh Posed(IReadOnlyList<Placing> pose, string key, IReadOnlyList<(int Shape, double Share)>? shapes = null) =>
        Skin is { } skin ? new SolidMesh(key, () => skin.Bent(pose, shapes), _rest ?? this) { Bent = true, Skin = skin, _pose = pose } : this;

    private readonly Dictionary<int, SolidMesh> _coarser = new();
    /// <summary>The mesh as it was made, and how its joints are now, when it was posed.</summary>
    private readonly SolidMesh? _rest;
    private IReadOnlyList<Placing>? _pose;

    /// <summary>
    /// A coarser copy, for soft shade, where fine detail is not seen: points that lie near each other become one, in their middle.
    /// Itself when it has few triangles. Of one that hangs on a skeleton there is one coarse copy, which bends with the joints.
    /// </summary>
    /// <param name="cells">How many steps its longest side is counted in.</param>
    public SolidMesh Coarser(int cells)
    {
        if (_rest is { } rest && _pose is { } pose)
        {
            lock (_coarser)
            {
                if (_coarser.TryGetValue(cells, out var made)) return made;
                return _coarser[cells] = rest.CoarseSkin(cells) is { } coarse ? coarse.Posed(pose, $"{Key} coarser {cells}") : this;
            }
        }
        double side = Math.Max(High.X - Low.X, Math.Max(High.Y - Low.Y, High.Z - Low.Z));
        if (Faces.Length < 3 * 12000 || !(side > 0)) return this;
        lock (_coarser)
        {
            if (_coarser.TryGetValue(cells, out var known)) return known;
            double step = side / cells;
            var cell = new Dictionary<(int, int, int), int>();
            var of = new int[PointCount];
            for (int k = 0; k < of.Length; k++)
            {
                var p = Place(k) - Low;
                var at = ((int)(p.X / step), (int)(p.Y / step), (int)(p.Z / step));
                if (!cell.TryGetValue(at, out of[k])) cell[at] = of[k] = cell.Count;
            }
            var sum = new double[cell.Count * Stride];
            var many = new int[cell.Count];
            for (int k = 0; k < of.Length; k++)
            {
                many[of[k]]++;
                for (int i = 0; i < Stride; i++) sum[of[k] * Stride + i] += Points[k * Stride + i];
            }
            var points = new float[sum.Length];
            for (int c = 0; c < many.Length; c++)
            {
                for (int i = 0; i < Stride; i++) points[c * Stride + i] = (float)(sum[c * Stride + i] / many[c]);
                var way = new V3(points[c * Stride + 3], points[c * Stride + 4], points[c * Stride + 5]);
                way = way.Length > 1e-6 ? way.Unit : new V3(0, 0, 1);
                (points[c * Stride + 3], points[c * Stride + 4], points[c * Stride + 5]) = ((float)way.X, (float)way.Y, (float)way.Z);
            }
            var faces = new List<int>();
            for (int i = 0; i < Faces.Length; i += 3)
            {
                int a = of[Faces[i]], b = of[Faces[i + 1]], c = of[Faces[i + 2]];
                if (a == b || b == c || a == c) continue;
                faces.Add(a); faces.Add(b); faces.Add(c);
            }
            // Points that lie far apart gain nothing.
            return _coarser[cells] = faces.Count > Faces.Length * 0.6 ? this : new SolidMesh($"{Key} coarser {cells}", points, faces.ToArray(), Array.Empty<SolidChain>()) { Bent = Bent, Sheet = Sheet };
        }
    }

    private readonly Dictionary<int, SolidMesh?> _coarseSkins = new();

    /// <summary>The same with fewer points, still hanging on its joints; null when it has few triangles anyhow. Only points that follow the same joint first of all become one, so that a hand never grows together with the hip beside it.</summary>
    private SolidMesh? CoarseSkin(int cells)
    {
        if (Skin is not { } skin || Faces.Length < 3 * 700) return null;
        lock (_coarseSkins)
        {
            if (!_coarseSkins.TryGetValue(cells, out var known)) _coarseSkins[cells] = known = skin.Coarser(cells, Faces) is { } made ? new SolidMesh($"{Key} coarser {cells}", made.Skin.Points, made.Faces, Array.Empty<SolidChain>()) { Bent = true, Skin = made.Skin } : null;
            return known;
        }
    }

    public int PointCount => (_points is null && Skin is { } skin ? skin.Points.Length : Points.Length) / Stride;
    public V3 Place(int point) => new(Points[point * Stride], Points[point * Stride + 1], Points[point * Stride + 2]);
    public V3 Faces3(int point) => new(Points[point * Stride + 3], Points[point * Stride + 4], Points[point * Stride + 5]);

    /// <summary>The eight corners of the box round it: enough to know what room it takes.</summary>
    public IEnumerable<V3> Box
    {
        get { for (int k = 0; k < 8; k++) yield return new((k & 1) == 0 ? Low.X : High.X, (k & 2) == 0 ? Low.Y : High.Y, (k & 4) == 0 ? Low.Z : High.Z); }
    }

    private double? _lowest;
    private V3[]? _corners;

    /// <summary>Points enough to know how low it reaches however it is turned: all of them, or of a large mesh those that stick out furthest, in 600 directions.</summary>
    internal V3[] Corners => _corners ??= PointCount <= 3000 ? Enumerable.Range(0, PointCount).Select(Place).Distinct().ToArray() : Furthest(600);

    private V3[] Furthest(int ways)
    {
        var found = new int[ways];
        Parallel.For(0, ways, w =>
        {
            double z = 1 - (w + 0.5) * 2 / ways, r = Math.Sqrt(1 - z * z), a = w * 2.399963229728653;
            float x = (float)(r * Math.Cos(a)), y = (float)(r * Math.Sin(a)), h = (float)z, most = float.NegativeInfinity;
            var p = Points;
            for (int k = 0; k + 2 < p.Length; k += Stride) if (p[k] * x + p[k + 1] * y + p[k + 2] * h is var far && far > most) (most, found[w]) = (far, k / Stride);
        });
        return found.Distinct().Select(Place).ToArray();
    }

    /// <summary>How far below its middle it reaches when it is turned like this.</summary>
    public double Under(Placing turned)
    {
        if (Ball) return turned.A.Length;
        if (turned == Placing.Same) return _lowest ??= -Low.Z;
        double low = double.NegativeInfinity;
        foreach (var p in Corners) low = Math.Max(low, -(turned.A.Z * p.X + turned.B.Z * p.Y + turned.C.Z * p.Z));
        return low;
    }

    /// <summary>The volume inside it (its triangles have to close it all round).</summary>
    public double Volume
    {
        get
        {
            double sum = 0;
            for (int i = 0; i < Faces.Length; i += 3) sum += Place(Faces[i]).Dot(Place(Faces[i + 1]).Cross(Place(Faces[i + 2])));
            return sum / 6;
        }
    }

    /// <summary>The size of its surface.</summary>
    public double Surface
    {
        get
        {
            double sum = 0;
            for (int i = 0; i < Faces.Length; i += 3) { var a = Place(Faces[i]); sum += (Place(Faces[i + 1]) - a).Cross(Place(Faces[i + 2]) - a).Length / 2; }
            return sum;
        }
    }

    /// <summary>How far along a way (in its own coordinates) it is first met; null when it is missed.</summary>
    public double? Hit(V3 from, V3 along, double nearest = 1e-6)
    {
        if (Ball)
        {
            double a = along.Dot(along), b = from.Dot(along), c = from.Dot(from) - 1, under = b * b - a * c;
            if (under < 0) return null;
            double root = Math.Sqrt(under), first = (-b - root) / a, second = (-b + root) / a;
            return first > nearest ? first : second > nearest ? second : null;
        }
        // The box round it first: most ways miss it.
        double near = nearest, far = double.PositiveInfinity;
        for (int k = 0; k < 3; k++)
        {
            double at = from[k], d = along[k], low = Low[k] - 1e-9, high = High[k] + 1e-9;
            if (Math.Abs(d) < 1e-300) { if (at < low || at > high) return null; continue; }
            double x = (low - at) / d, y = (high - at) / d;
            (near, far) = (Math.Max(near, Math.Min(x, y)), Math.Min(far, Math.Max(x, y)));
            if (near > far) return null;
        }
        if (Faces.Length > 3000) return (_tree ??= new SolidTree(this)).Hit(from, along, nearest);
        double? best = null;
        for (int i = 0; i < Faces.Length; i += 3) if (Meets(i, from, along, nearest) is { } t && (best is null || t < best)) best = t;
        return best;
    }

    private SolidTree? _tree;

    /// <summary>How far along a way one triangle is met (its first corner's place in <see cref="Faces"/>), or null.</summary>
    internal double? Meets(int i, V3 from, V3 along, double nearest)
    {
        V3 a = Place(Faces[i]), e1 = Place(Faces[i + 1]) - a, e2 = Place(Faces[i + 2]) - a, p = along.Cross(e2);
        double d = e1.Dot(p);
        if (Math.Abs(d) < 1e-14) return null;
        var s = from - a;
        double u = s.Dot(p) / d;
        if (u < -1e-9 || u > 1 + 1e-9) return null;
        var q = s.Cross(e1);
        double v = along.Dot(q) / d;
        if (v < -1e-9 || u + v > 1 + 1e-9) return null;
        double t = e2.Dot(q) / d;
        return t > nearest ? t : null;
    }

    /// <summary>
    /// The outline of its bent parts seen from a place (in its own coordinates): the pieces of line where the surface turns
    /// away from the eye, found inside each triangle from the directions at its corners, so the line is as smooth as the shape.
    /// </summary>
    public void Outline(V3 eye, List<(V3 A, V3 B)> into)
    {
        if (Ball)
        {
            double far = eye.Length;
            if (far <= 1.0001) return;
            V3 way = eye / far, x = way.Aside, y = way.Cross(x);
            double middle = 1 / far, r = Math.Sqrt(1 - middle * middle);
            V3 One(int k) { double a = k * Math.PI / 48; return way * middle + x * (Math.Cos(a) * r) + y * (Math.Sin(a) * r); }
            for (int k = 0; k < 96; k++) into.Add((One(k), One(k + 1)));
            return;
        }
        if (!Bent) return;
        var toEye = new double[PointCount];
        for (int i = 0, k = 0; k < toEye.Length; i += Stride, k++)
            toEye[k] = Points[i + 3] * (eye.X - Points[i]) + Points[i + 4] * (eye.Y - Points[i + 1]) + Points[i + 5] * (eye.Z - Points[i + 2]);
        Span<V3> cut = stackalloc V3[2];
        for (int i = 0; i < Faces.Length; i += 3)
        {
            int a = Faces[i], b = Faces[i + 1], c = Faces[i + 2];
            bool pa = toEye[a] >= 0, pb = toEye[b] >= 0, pc = toEye[c] >= 0;
            if (pa == pb && pb == pc) continue;
            int n = 0;
            if (pa != pb) cut[n++] = Place(a).To(Place(b), toEye[a] / (toEye[a] - toEye[b]));
            if (pb != pc) cut[n++] = Place(b).To(Place(c), toEye[b] / (toEye[b] - toEye[c]));
            if (pc != pa && n < 2) cut[n++] = Place(c).To(Place(a), toEye[c] / (toEye[c] - toEye[a]));
            if (n == 2 && (cut[0] - cut[1]).Length > 1e-9) into.Add((cut[0], cut[1]));
        }
    }
}

/// <summary>Finds what a way meets first in a mesh of many triangles, box by box, without looking at all of them.</summary>
internal sealed class SolidTree
{
    private struct Node { public float Lx, Ly, Lz, Hx, Hy, Hz; public int First, Count, Second; }

    private readonly SolidMesh _mesh;
    private readonly int[] _order;
    private readonly List<Node> _nodes = new();

    public SolidTree(SolidMesh mesh)
    {
        _mesh = mesh;
        int n = mesh.Faces.Length / 3;
        _order = new int[n];
        var middle = new float[n * 3];
        float[] p = mesh.Points;
        for (int k = 0; k < n; k++)
        {
            _order[k] = k;
            for (int c = 0; c < 3; c++) middle[k * 3 + c] = (p[mesh.Faces[k * 3] * SolidMesh.Stride + c] + p[mesh.Faces[k * 3 + 1] * SolidMesh.Stride + c] + p[mesh.Faces[k * 3 + 2] * SolidMesh.Stride + c]) / 3;
        }
        Split(0, n, middle, 0);
    }

    private int Split(int first, int count, float[] middle, int deep)
    {
        float[] p = _mesh.Points;
        var node = new Node { Lx = float.MaxValue, Ly = float.MaxValue, Lz = float.MaxValue, Hx = float.MinValue, Hy = float.MinValue, Hz = float.MinValue, First = first, Count = count };
        for (int k = first; k < first + count; k++)
            for (int c = 0; c < 3; c++)
            {
                int at = _mesh.Faces[_order[k] * 3 + c] * SolidMesh.Stride;
                (node.Lx, node.Hx) = (Math.Min(node.Lx, p[at]), Math.Max(node.Hx, p[at]));
                (node.Ly, node.Hy) = (Math.Min(node.Ly, p[at + 1]), Math.Max(node.Hy, p[at + 1]));
                (node.Lz, node.Hz) = (Math.Min(node.Lz, p[at + 2]), Math.Max(node.Hz, p[at + 2]));
            }
        int own = _nodes.Count;
        _nodes.Add(node);
        if (count <= 8 || deep > 40) return own;
        float wx = node.Hx - node.Lx, wy = node.Hy - node.Ly, wz = node.Hz - node.Lz;
        int axis = wx >= wy && wx >= wz ? 0 : wy >= wz ? 1 : 2;
        float at_ = axis == 0 ? (node.Lx + node.Hx) / 2 : axis == 1 ? (node.Ly + node.Hy) / 2 : (node.Lz + node.Hz) / 2;
        int i = first, j = first + count - 1;
        while (i <= j) { if (middle[_order[i] * 3 + axis] < at_) i++; else { (_order[i], _order[j]) = (_order[j], _order[i]); j--; } }
        if (i == first || i == first + count)
        {
            // All on one side: then half of them each, in their order along it.
            Array.Sort(_order, first, count, Comparer<int>.Create((a, b) => middle[a * 3 + axis].CompareTo(middle[b * 3 + axis]) is var c && c != 0 ? c : a.CompareTo(b)));
            i = first + count / 2;
        }
        Split(first, i - first, middle, deep + 1);
        int second = Split(i, first + count - i, middle, deep + 1);
        node.Second = second;
        node.Count = 0;
        _nodes[own] = node;
        return own;
    }

    public double? Hit(V3 from, V3 along, double nearest)
    {
        double? best = null;
        var next = new Stack<int>(64);
        next.Push(0);
        while (next.TryPop(out int at))
        {
            var n = _nodes[at];
            double near = nearest, far = best ?? double.PositiveInfinity;
            bool Within(double low, double high, double f, double a)
            {
                if (Math.Abs(a) < 1e-300) return f >= low - 1e-9 && f <= high + 1e-9;
                double x = (low - 1e-6 - f) / a, y = (high + 1e-6 - f) / a;
                (near, far) = (Math.Max(near, Math.Min(x, y)), Math.Min(far, Math.Max(x, y)));
                return near <= far;
            }
            if (!Within(n.Lx, n.Hx, from.X, along.X) || !Within(n.Ly, n.Hy, from.Y, along.Y) || !Within(n.Lz, n.Hz, from.Z, along.Z)) continue;
            if (n.Count == 0) { next.Push(n.Second); next.Push(at + 1); continue; }
            for (int k = n.First; k < n.First + n.Count; k++) if (_mesh.Meets(_order[k] * 3, from, along, nearest) is { } t && (best is null || t < best)) best = t;
        }
        return best;
    }
}

/// <summary>Collects the points, triangles and edges of a shape.</summary>
public sealed class MeshMaker
{
    private readonly List<float> _points = new();
    private readonly List<int> _faces = new();
    private readonly List<SolidChain> _edges = new();
    private (float R, float G, float B, float Share) _own;
    private Placing? _place;

    /// <summary>What is added from now on has this colour of its own ("#RRGGBB"); null: the shape's.</summary>
    public MeshMaker Paint(string? hex, double share = 1)
    {
        if (hex is null) { _own = default; return this; }
        var (r, g, b) = FigureInks.Parts(hex);
        _own = ((float)Looks.ToLinear(r / 255.0), (float)Looks.ToLinear(g / 255.0), (float)Looks.ToLinear(b / 255.0), (float)share);
        return this;
    }

    /// <summary>What is added from now on is placed like this first.</summary>
    public MeshMaker At(Placing? place) { _place = place; return this; }

    public int Point(V3 p, V3 n, double u = 0, double v = 0)
    {
        if (_place is { } at) (p, n) = (at.Of(p), at.Facing(n));
        _points.Add((float)p.X); _points.Add((float)p.Y); _points.Add((float)p.Z);
        _points.Add((float)n.X); _points.Add((float)n.Y); _points.Add((float)n.Z);
        _points.Add((float)u); _points.Add((float)v);
        _points.Add(_own.R); _points.Add(_own.G); _points.Add(_own.B); _points.Add(_own.Share);
        return _points.Count / SolidMesh.Stride - 1;
    }

    /// <summary>A point with everything it has, as it is kept in a mesh.</summary>
    public int Raw(float[] all) { _points.AddRange(all); return _points.Count / SolidMesh.Stride - 1; }

    /// <summary>A whole mesh, placed; where it has no colours of its own it gets the colour of now.</summary>
    /// <param name="guide">Its edges are thin helping lines here.</param>
    public MeshMaker Add(SolidMesh mesh, Placing place, bool guide = false)
    {
        int first = _points.Count / SolidMesh.Stride;
        for (int k = 0; k < mesh.Points.Length; k += SolidMesh.Stride)
        {
            var p = mesh.Points.AsSpan(k, SolidMesh.Stride);
            int at = Point(place.Of(new(p[0], p[1], p[2])), place.Facing(new(p[3], p[4], p[5])), p[6], p[7]);
            if (p[11] > 0) for (int c = 8; c < 12; c++) _points[at * SolidMesh.Stride + c] = p[c];
        }
        foreach (int f in mesh.Faces) _faces.Add(first + f);
        foreach (var e in mesh.Edges) Edge(e.Points.Select(place.Of).ToList(), e.Closed, e.Guide || guide);
        return this;
    }

    public void Triangle(int a, int b, int c) { _faces.Add(a); _faces.Add(b); _faces.Add(c); }
    public void Quad(int a, int b, int c, int d) { Triangle(a, b, c); Triangle(a, c, d); }

    /// <summary>A flat face with corners that all point outwards, against the clock seen from outside.</summary>
    public void Face(IReadOnlyList<V3> corners, V3 n)
    {
        var x = (corners[1] - corners[0]).Unit;
        var y = n.Cross(x);
        double lu = corners.Min(p => p.Dot(x)), hu = corners.Max(p => p.Dot(x)), lv = corners.Min(p => p.Dot(y)), hv = corners.Max(p => p.Dot(y));
        int first = -1;
        foreach (var p in corners)
        {
            int at = Point(p, n, (p.Dot(x) - lu) / Math.Max(1e-9, hu - lu), (p.Dot(y) - lv) / Math.Max(1e-9, hv - lv));
            if (first < 0) first = at;
        }
        for (int k = 2; k < corners.Count; k++) Triangle(first, first + k - 1, first + k);
    }

    public void Edge(IReadOnlyList<V3> points, bool closed = false, bool guide = false) =>
        _edges.Add(new SolidChain(_place is { } at ? points.Select(at.Of).ToList() : points, closed, guide));

    /// <summary>
    /// A line turned round the z axis. The line is given in pieces, from the axis at the bottom, out, up and back to the axis;
    /// each piece is smooth in itself, and where two pieces meet at an angle there is an edge.
    /// </summary>
    /// <param name="round">How many flat strips stand for a whole turn.</param>
    /// <param name="sweep">How far it is turned, in degrees; less than 360 leaves it open, closed with two flat faces unless <paramref name="open"/>.</param>
    public void Lathe(IReadOnlyList<IReadOnlyList<Rim>> pieces, int round = 96, double sweep = 360, bool open = false, bool edges = true)
    {
        bool whole = sweep >= 360 - 1e-9;
        int steps = Math.Max(1, (int)Math.Ceiling(round * Math.Min(360, sweep) / 360));
        // Close to a tip one more ring, so that the outline runs right up to it.
        pieces = pieces.Select(piece =>
        {
            if (piece.Count != 2 || piece[0].R > 1e-9 == piece[1].R > 1e-9 || Math.Abs(piece[0].Z - piece[1].Z) < 1e-9) return piece;
            double share = piece[1].R <= 1e-9 ? 0.985 : 0.015;
            return new[] { piece[0], new Rim(piece[0].R + (piece[1].R - piece[0].R) * share, piece[0].Z + (piece[1].Z - piece[0].Z) * share), piece[1] };
        }).ToList();
        double Angle(int k) => Math.Min(360, sweep) * k / steps * Math.PI / 180;
        V3 On(Rim r, double a) => new(r.R * Math.Cos(a), r.R * Math.Sin(a), r.Z);
        double all = pieces.Sum(Long), done = 0;
        var directions = new List<(double R, double Z)[]>();
        foreach (var piece in pieces)
        {
            var n = Directions(piece);
            directions.Add(n);
            int first = _points.Count / SolidMesh.Stride;
            double along = done;
            for (int i = 0; i < piece.Count; i++)
            {
                if (i > 0) along += Far(piece[i - 1], piece[i]);
                for (int k = 0; k <= steps; k++)
                {
                    double a = Angle(k);
                    Point(On(piece[i], a), new V3(n[i].R * Math.Cos(a), n[i].R * Math.Sin(a), n[i].Z), k / (double)steps * sweep / 360, all > 0 ? along / all : 0);
                }
            }
            done += Long(piece);
            int wide = steps + 1;
            for (int i = 0; i + 1 < piece.Count; i++)
                for (int k = 0; k < steps; k++)
                {
                    int a = first + i * wide + k, b = a + 1, c = a + wide + 1, d = a + wide;
                    if (piece[i].R > 1e-9) Triangle(a, b, c);
                    if (piece[i + 1].R > 1e-9) Triangle(a, c, d);
                }
        }
        if (edges)
            for (int p = 0; p < pieces.Count; p++)
            {
                // Where a piece ends and the next begins: an edge when the surface breaks there (or when it simply ends).
                var end = pieces[p][^1];
                int next = p + 1 < pieces.Count ? p + 1 : Far(end, pieces[0][0]) < 1e-9 ? 0 : -1;
                double turn = next < 0 ? 90 : Math.Acos(Math.Clamp(directions[p][^1].R * directions[next][0].R + directions[p][^1].Z * directions[next][0].Z, -1, 1)) * 180 / Math.PI;
                if (end.R > 1e-6 && turn > 12) Ring(end, steps, Angle, whole);
            }
        if (whole || open) return;
        // The two flat faces that close it.
        var outline = new List<((double X, double Y) A, (double X, double Y) B)>();
        foreach (var piece in pieces) for (int i = 0; i + 1 < piece.Count; i++) outline.Add(((piece[i].R, piece[i].Z), (piece[i + 1].R, piece[i + 1].Z)));
        if (pieces[0][0] is { R: > 1e-9 } bottom && Far(pieces[^1][^1], bottom) > 1e-9) outline.Add(((bottom.R, bottom.Z), (0, bottom.Z)));
        if (pieces[^1][^1] is { R: > 1e-9 } top && Far(top, pieces[0][0]) > 1e-9) outline.Add(((0, top.Z), (top.R, top.Z)));
        double low = pieces.SelectMany(p => p).Min(r => r.Z), high = pieces.SelectMany(p => p).Max(r => r.Z);
        if (Far(pieces[^1][^1], pieces[0][0]) > 1e-9) outline.Add(((0, high), (0, low)));
        var fill = Filling.Of(outline);
        foreach (bool last in new[] { false, true })
        {
            double a = last ? Angle(steps) : 0;
            V3 way = new(Math.Cos(a), Math.Sin(a), 0), n = new V3(-Math.Sin(a), Math.Cos(a), 0) * (last ? 1 : -1);
            V3 At((double X, double Y) q) => way * q.X + V3.Up * q.Y;
            foreach (var (x, y, z) in fill)
            {
                int one = Point(At(x), n, x.X, x.Y), two = Point(At(y), n, y.X, y.Y), three = Point(At(z), n, z.X, z.Y);
                if (last) Triangle(one, three, two); else Triangle(one, two, three);
            }
            if (!edges) continue;
            foreach (var piece in pieces) Edge(piece.Select(r => way * r.R + V3.Up * r.Z).ToList());
            if (last && outline.Count > 0 && Far(pieces[^1][^1], pieces[0][0]) > 1e-9) Edge(new[] { V3.Up * low, V3.Up * high });
        }
    }

    private void Ring(Rim r, int steps, Func<int, double> angle, bool whole)
    {
        var points = Enumerable.Range(0, whole ? steps : steps + 1).Select(k => new V3(r.R * Math.Cos(angle(k)), r.R * Math.Sin(angle(k)), r.Z)).ToList();
        Edge(points, whole);
    }

    private static double Far(Rim a, Rim b) => Math.Sqrt((a.R - b.R) * (a.R - b.R) + (a.Z - b.Z) * (a.Z - b.Z));
    private static double Long(IReadOnlyList<Rim> piece) => Enumerable.Range(1, Math.Max(0, piece.Count - 1)).Sum(i => Far(piece[i - 1], piece[i]));

    /// <summary>Where the surface faces at each point of a piece: out to the right of the way it goes.</summary>
    private static (double R, double Z)[] Directions(IReadOnlyList<Rim> piece)
    {
        var made = new (double, double)[piece.Count];
        (double R, double Z) Of(int i) // of the stretch that ends at point i
        {
            double dr = piece[i].R - piece[i - 1].R, dz = piece[i].Z - piece[i - 1].Z, l = Math.Sqrt(dr * dr + dz * dz);
            return l < 1e-12 ? (0, 0) : (dz / l, -dr / l);
        }
        for (int i = 0; i < piece.Count; i++)
        {
            if (piece[i].Facing is { } given) { made[i] = given; continue; }
            var before = i > 0 ? Of(i) : Of(1);
            var after = i + 1 < piece.Count ? Of(i + 1) : before;
            double r = before.R + after.R, z = before.Z + after.Z, l = Math.Sqrt(r * r + z * z);
            made[i] = l < 1e-12 ? before : (r / l, z / l);
        }
        return made;
    }

    public SolidMesh Done(string key, bool bent = false, bool sheet = false, bool ball = false) => new(key, _points.ToArray(), _faces.ToArray(), _edges) { Bent = bent, Sheet = sheet, Ball = ball };
}

/// <summary>A point of a line that is turned round an axis: how far out and how high; and, where it is known better than from its neighbours, where the surface faces.</summary>
public readonly record struct Rim(double R, double Z, (double R, double Z)? Facing = null)
{
    /// <summary>A piece of a circle, from one angle to another (0 is straight out, 90 straight up).</summary>
    public static IReadOnlyList<Rim> Arc(double r, double z, double size, double from, double to, int parts) =>
        Enumerable.Range(0, parts + 1).Select(k =>
        {
            double a = (from + (to - from) * k / parts) * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
            return new Rim(Math.Max(0, r + cos * size), z + sin * size, (cos, sin));
        }).ToList();
}

/// <summary>Fills what a set of line pieces shuts in, holes left out: cut into flat strips, so it needs no tidy order of the pieces.</summary>
public static class Filling
{
    /// <summary>Triangles against the clock (x to the right, y up).</summary>
    public static IReadOnlyList<((double X, double Y) A, (double X, double Y) B, (double X, double Y) C)> Of(IReadOnlyList<((double X, double Y) A, (double X, double Y) B)> outline)
    {
        var made = new List<((double, double), (double, double), (double, double))>();
        if (outline.Count == 0) return made;
        double low = outline.Min(s => Math.Min(s.A.Y, s.B.Y)), high = outline.Max(s => Math.Max(s.A.Y, s.B.Y)), least = Math.Max(1e-12, (high - low) * 1e-7);
        var levels = new List<double>();
        foreach (double y in outline.SelectMany(s => new[] { s.A.Y, s.B.Y }).Order()) if (levels.Count == 0 || y - levels[^1] > least) levels.Add(y);
        var across = new List<(double Middle, double Low, double High)>();
        for (int k = 0; k + 1 < levels.Count; k++)
        {
            double y0 = levels[k], y1 = levels[k + 1], middle = (y0 + y1) / 2;
            across.Clear();
            foreach (var (a, b) in outline)
            {
                if (Math.Min(a.Y, b.Y) > middle || Math.Max(a.Y, b.Y) <= middle) continue;
                double X(double y) => a.X + (b.X - a.X) * (y - a.Y) / (b.Y - a.Y);
                across.Add((X(middle), X(y0), X(y1)));
            }
            across.Sort((p, q) => p.Middle.CompareTo(q.Middle));
            for (int i = 0; i + 1 < across.Count; i += 2)
            {
                var (l, r) = (across[i], across[i + 1]);
                if (r.Low - l.Low > 1e-12) made.Add(((l.Low, y0), (r.Low, y0), (r.High, y1)));
                if (r.High - l.High > 1e-12) made.Add(((l.Low, y0), (r.High, y1), (l.High, y1)));
            }
        }
        return made;
    }

    /// <summary>The size of the filled part.</summary>
    public static double Area(IReadOnlyList<((double X, double Y) A, (double X, double Y) B, (double X, double Y) C)> fill) =>
        fill.Sum(t => Math.Abs((t.B.X - t.A.X) * (t.C.Y - t.A.Y) - (t.C.X - t.A.X) * (t.B.Y - t.A.Y)) / 2);
}

/// <summary>A body with flat faces: its corners, and each face as the numbers of its corners, against the clock seen from outside.</summary>
public sealed class SolidBody
{
    private SolidBody(IReadOnlyList<V3> corners, IReadOnlyList<int[]> faces) => (Corners, Faces) = (corners, faces);

    public IReadOnlyList<V3> Corners { get; }
    public IReadOnlyList<int[]> Faces { get; }

    /// <summary>The body that these corners stretch: the smallest one without dents that has them all.</summary>
    public static SolidBody Of(IReadOnlyList<V3> corners)
    {
        double size = corners.Max(p => (p - corners[0]).Length), least = size * 1e-7;
        var faces = new List<int[]>();
        var known = new HashSet<string>();
        int n = corners.Count;
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
                for (int k = j + 1; k < n; k++)
                {
                    var cross = (corners[j] - corners[i]).Cross(corners[k] - corners[i]);
                    if (cross.Length < size * size * 1e-9) continue;
                    var face = Flat.Through(corners[i], cross);
                    bool over = false, under = false;
                    foreach (var p in corners) { double d = face.Over(p); over |= d > least; under |= d < -least; }
                    if (over && under) continue;
                    var on = Enumerable.Range(0, n).Where(c => Math.Abs(face.Over(corners[c])) <= least).ToArray();
                    if (!known.Add(string.Join(",", on))) continue;
                    var outside = over ? -face.N : face.N;
                    var middle = on.Aggregate(V3.Zero, (s, c) => s + corners[c]) / on.Length;
                    V3 x = (corners[on[0]] - middle).Unit, y = outside.Cross(x);
                    faces.Add(on.OrderBy(c => Math.Atan2((corners[c] - middle).Dot(y), (corners[c] - middle).Dot(x))).ToArray());
                }
        // The face it stands on first, then from below upwards: the order a net is unfolded in.
        var ordered = faces.OrderBy(f => Math.Round(f.Average(c => corners[c].Z), 6)).ThenBy(f => Math.Round(Math.Atan2(f.Average(c => corners[c].Y), f.Average(c => corners[c].X)), 6)).ToList();
        return new(corners, ordered);
    }

    public V3 Facing(int face) { var f = Faces[face]; return (Corners[f[1]] - Corners[f[0]]).Cross(Corners[f[2]] - Corners[f[1]]).Unit; }
    public V3 Middle(int face) => Faces[face].Aggregate(V3.Zero, (s, c) => s + Corners[c]) / Faces[face].Length;

    /// <summary>Each edge once: its two corners, the face that goes along it from A to B, and the face on its other side.</summary>
    public IReadOnlyList<(int A, int B, int Face, int Other)> Edges
    {
        get
        {
            var by = new Dictionary<(int, int), int>();
            for (int f = 0; f < Faces.Count; f++) for (int k = 0; k < Faces[f].Length; k++) by[(Faces[f][k], Faces[f][(k + 1) % Faces[f].Length])] = f;
            return by.Where(e => e.Key.Item1 < e.Key.Item2 && by.ContainsKey((e.Key.Item2, e.Key.Item1))).Select(e => (e.Key.Item1, e.Key.Item2, e.Value, by[(e.Key.Item2, e.Key.Item1)])).ToList();
        }
    }

    // ------------------------------------------------------------------ the ones every book has

    public static SolidBody Box(double w, double d, double h) =>
        Of(Enumerable.Range(0, 8).Select(k => new V3((k & 1) == 0 ? -w / 2 : w / 2, (k & 2) == 0 ? -d / 2 : d / 2, (k & 4) == 0 ? -h / 2 : h / 2)).ToList());

    /// <summary>The corners of an even polygon with sides that long; one side is towards the viewer.</summary>
    public static IReadOnlyList<(double X, double Y)> Polygon(int sides, double side)
    {
        double r = side / (2 * Math.Sin(Math.PI / sides));
        return Enumerable.Range(0, sides).Select(k => { double a = -Math.PI / 2 + Math.PI / sides + 2 * Math.PI * k / sides; return (r * Math.Cos(a), r * Math.Sin(a)); }).ToList();
    }

    public static SolidBody Prism(int sides, double side, double h) =>
        Of(Polygon(sides, side).SelectMany(p => new[] { new V3(p.X, p.Y, -h / 2), new V3(p.X, p.Y, h / 2) }).ToList());

    public static SolidBody Pyramid(int sides, double side, double h) =>
        Of(Polygon(sides, side).Select(p => new V3(p.X, p.Y, -h / 2)).Append(new V3(0, 0, h / 2)).ToList());

    /// <summary>The five bodies whose faces are all the same, by the length of their edges; each stands on a face.</summary>
    public static SolidBody? Regular(string name, double edge)
    {
        double g = (1 + Math.Sqrt(5)) / 2;
        var corners = new List<V3>();
        switch (name)
        {
            case "tetrahedron": corners.AddRange(new V3[] { new(1, 1, 1), new(1, -1, -1), new(-1, 1, -1), new(-1, -1, 1) }); break;
            case "octahedron": foreach (int s in new[] { -1, 1 }) corners.AddRange(new V3[] { new(s, 0, 0), new(0, s, 0), new(0, 0, s) }); break;
            case "icosahedron": foreach (int s in new[] { -1, 1 }) foreach (int t in new[] { -1, 1 }) corners.AddRange(new V3[] { new(0, s, t * g), new(s, t * g, 0), new(t * g, 0, s) }); break;
            case "dodecahedron":
                foreach (int s in new[] { -1, 1 }) foreach (int t in new[] { -1, 1 })
                {
                    corners.AddRange(new V3[] { new(0, s / g, t * g), new(s / g, t * g, 0), new(t * g, 0, s / g) });
                    corners.AddRange(new V3[] { new(s, t, 1), new(s, t, -1) });
                }
                break;
            default: return null;
        }
        double now = corners.SelectMany((a, i) => corners.Skip(i + 1).Select(b => (a - b).Length)).Min();
        var body = Of(corners.Select(p => p * (edge / now)).ToList());
        // Turned until a face lies flat below.
        var down = Placing.Pointing(-body.Facing(0)).Back;
        var turned = body.Corners.Select(down.Of).ToList();
        double low = turned.Min(p => p.Z), high = turned.Max(p => p.Z);
        return Of(turned.Select(p => p with { Z = p.Z - (low + high) / 2 }).ToList());
    }

    /// <summary>Its triangles and edges. With a bevel its edges are a little round, as those of real things are.</summary>
    public SolidMesh Mesh(string key, double bevel = 0)
    {
        var m = new MeshMaker();
        if (bevel <= 0)
        {
            for (int f = 0; f < Faces.Count; f++) m.Face(Faces[f].Select(c => Corners[c]).ToList(), Facing(f));
            foreach (var (a, b, _, _) in Edges) m.Edge(new[] { Corners[a], Corners[b] });
            return m.Done(key);
        }
        // Each face a little smaller, strips where the edges were and small faces at the corners; the directions run on
        // from one face to the next, so the strips look round.
        var inner = new Dictionary<(int Face, int Corner), V3>();
        for (int f = 0; f < Faces.Count; f++)
        {
            var face = Faces[f];
            var n = Facing(f);
            for (int k = 0; k < face.Length; k++)
            {
                V3 p = Corners[face[k]], a = (Corners[face[(k + face.Length - 1) % face.Length]] - p).Unit, b = (Corners[face[(k + 1) % face.Length]] - p).Unit;
                double half = Math.Max(0.1, Math.Sin(a.AngleTo(b) * Math.PI / 360));
                inner[(f, face[k])] = p + (a + b).Unit * (bevel / half);
            }
            m.Face(face.Select(c => inner[(f, c)]).ToList(), n);
        }
        foreach (var (a, b, f, g) in Edges)
        {
            V3 n = Facing(f), o = Facing(g);
            m.Quad(m.Point(inner[(f, b)], n, 0, 1), m.Point(inner[(f, a)], n), m.Point(inner[(g, a)], o, 1), m.Point(inner[(g, b)], o, 1, 1));
        }
        var middles = new V3[Corners.Count];
        for (int c = 0; c < Corners.Count; c++)
        {
            var round = Enumerable.Range(0, Faces.Count).Where(f => Faces[f].Contains(c)).ToList();
            var way = round.Aggregate(V3.Zero, (s, f) => s + Facing(f)).Unit;
            V3 x = way.Aside, y = way.Cross(x);
            var sorted = round.OrderBy(f => Math.Atan2(Facing(f).Dot(y), Facing(f).Dot(x))).ToList();
            var at = sorted.Select(f => m.Point(inner[(f, c)], Facing(f))).ToList();
            for (int k = 2; k < at.Count; k++) m.Triangle(at[0], at[k - 1], at[k]);
            middles[c] = sorted.Aggregate(V3.Zero, (s, f) => s + inner[(f, c)]) / sorted.Count + way * (bevel * 0.12);
        }
        foreach (var (a, b, _, _) in Edges) m.Edge(new[] { middles[a], middles[b] });
        return m.Done(key);
    }
}

/// <summary>The ready-made shapes, each round its own middle. The same measures always give the very same mesh.</summary>
public static class SolidShapes
{
    private static readonly Dictionary<string, SolidMesh> Made = new();
    private static readonly LinkedList<string> Order = new();

    /// <summary>A mesh by its key, made only the first time (the last few hundred are kept).</summary>
    public static SolidMesh Kept(string key, Func<string, SolidMesh> make)
    {
        lock (Made)
            if (Made.TryGetValue(key, out var known)) return known;
        var mesh = make(key);
        lock (Made)
        {
            if (Made.TryGetValue(key, out var known)) return known;
            Made[key] = mesh;
            Order.AddLast(key);
            if (Order.Count > 400) { Made.Remove(Order.First!.Value); Order.RemoveFirst(); }
            return mesh;
        }
    }

    internal static string Key(string name, params double[] sizes) => name + " " + string.Join(" ", sizes.Select(s => s.ToString("R", CultureInfo.InvariantCulture)));

    /// <summary>A ball of size 1. Where there are hundreds of them, each is made of fewer pieces.</summary>
    public static SolidMesh Ball(int round = 96) => Kept(Key("ball", round), key =>
    {
        var m = new MeshMaker();
        m.Lathe(new[] { Rim.Arc(0, 0, 1, -90, 90, round / 2) }, round);
        // Its belt, which shows that it is round when it is only drawn in lines.
        if (round >= 48) m.Edge(Enumerable.Range(0, 96).Select(k => new V3(Math.Cos(k * Math.PI / 48), Math.Sin(k * Math.PI / 48), 0)).ToList(), closed: true, guide: true);
        return m.Done(key, bent: true, ball: true);
    });

    /// <summary>A round stick along z, of radius 1 and length 1, open at its ends unless <paramref name="closed"/>.</summary>
    public static SolidMesh Stick(int round = 32, bool closed = true) => Kept(Key("stick", round, closed ? 1 : 0), key =>
    {
        var m = new MeshMaker();
        var side = new Rim[] { new(1, -0.5), new(1, 0.5) };
        m.Lathe(closed ? new IReadOnlyList<Rim>[] { new Rim[] { new(0, -0.5), new(1, -0.5) }, side, new Rim[] { new(1, 0.5), new(0, 0.5) } } : new IReadOnlyList<Rim>[] { side }, round);
        return m.Done(key, bent: true);
    });

    /// <summary>An arrow's head along z: its tip is at 1, its foot at 0, its foot's radius 1.</summary>
    public static SolidMesh Head(int round = 40) => Kept(Key("head", round), key =>
    {
        var m = new MeshMaker();
        m.Lathe(new IReadOnlyList<Rim>[] { new Rim[] { new(0, 0), new(1, 0) }, new Rim[] { new(1, 0), new(0, 1) } }, round);
        return m.Done(key, bent: true);
    });

    /// <summary>A body turned from a round line, with edges that are a little round when it has a bevel.</summary>
    private static SolidMesh Turned(string key, IReadOnlyList<(double R, double Z)> corners, double bevel, int round = 112, bool closed = false)
    {
        var m = new MeshMaker();
        int n = corners.Count;
        if (bevel <= 0)
        {
            var straight = new List<IReadOnlyList<Rim>>();
            for (int i = 0; i + 1 < n; i++) straight.Add(new Rim[] { new(corners[i].R, corners[i].Z), new(corners[i + 1].R, corners[i + 1].Z) });
            if (closed) straight.Add(new Rim[] { new(corners[^1].R, corners[^1].Z), new(corners[0].R, corners[0].Z) });
            m.Lathe(straight, round);
            return m.Done(key, bent: true);
        }
        // Every corner away from the axis is replaced by a small bow.
        var line = new List<Rim>();
        void Corner((double R, double Z) p, (double R, double Z) before, (double R, double Z) after)
        {
            double ar = before.R - p.R, az = before.Z - p.Z, br = after.R - p.R, bz = after.Z - p.Z, al = Math.Sqrt(ar * ar + az * az), bl = Math.Sqrt(br * br + bz * bz);
            (ar, az, br, bz) = (ar / al, az / al, br / bl, bz / bl);
            double angle = Math.Acos(Math.Clamp(ar * br + az * bz, -1, 1)), cut = Math.Min(bevel, Math.Min(al, bl) * 0.4);
            // Outside is to the right of the way the line goes.
            (double R, double Z) from = (-az, ar), to = (bz, -br);
            for (int k = 0; k <= 5; k++)
            {
                double s = k / 5.0, q = 1 - s, r = p.R + ar * cut * q * q + br * cut * s * s, z = p.Z + az * cut * q * q + bz * cut * s * s;
                double nr = from.R * q + to.R * s, nz = from.Z * q + to.Z * s, l = Math.Sqrt(nr * nr + nz * nz);
                line.Add(new Rim(r, z, (nr / l, nz / l)));
            }
            _ = angle;
        }
        for (int i = 0; i < n; i++)
        {
            bool first = i == 0, last = i == n - 1;
            if (!closed && (first || last))
            {
                var (o, p) = first ? (corners[1], corners[0]) : (corners[^2], corners[^1]);
                double dr = first ? o.R - p.R : p.R - o.R, dz = first ? o.Z - p.Z : p.Z - o.Z, l = Math.Sqrt(dr * dr + dz * dz);
                line.Add(new Rim(p.R, p.Z, (dz / l, -dr / l)));
            }
            else Corner(corners[i], corners[(i + n - 1) % n], corners[(i + 1) % n]);
        }
        if (closed) line.Add(line[0]);
        m.Lathe(new[] { line }, round, edges: false);
        // The edges as they would be drawn: along the middle of each bow.
        foreach (var p in corners) if (p.R > 1e-6) m.Edge(Enumerable.Range(0, 96).Select(k => new V3(p.R * Math.Cos(k * Math.PI / 48), p.R * Math.Sin(k * Math.PI / 48), p.Z)).ToList(), closed: true);
        return m.Done(key, bent: true);
    }

    public static SolidMesh Cylinder(double r, double h, double bevel = 0) =>
        Kept(Key("cylinder", r, h, bevel), key => Turned(key, new[] { (0, -h / 2), (r, -h / 2), (r, h / 2), (0.0, h / 2) }, bevel));

    /// <summary>A cone, or with a top one that is cut off flat.</summary>
    public static SolidMesh Cone(double r, double h, double top = 0, double bevel = 0) =>
        Kept(Key("cone", r, h, top, bevel), key => Turned(key, top > 1e-9 ? new[] { (0, -h / 2), (r, -h / 2), (top, h / 2), (0.0, h / 2) } : new[] { (0, -h / 2), (r, -h / 2), (0.0, h / 2) }, bevel));

    public static SolidMesh Tube(double outer, double inner, double h, double bevel = 0) =>
        Kept(Key("tube", outer, inner, h, bevel), key => Turned(key, new[] { (inner, -h / 2), (outer, -h / 2), (outer, h / 2), (inner, h / 2) }, Math.Min(bevel, (outer - inner) * 0.3), closed: true));

    public static SolidMesh HalfBall(double r) => Kept(Key("half-ball", r), key =>
    {
        var m = new MeshMaker();
        m.Lathe(new IReadOnlyList<Rim>[] { new Rim[] { new(0, -r / 2), new(r, -r / 2) }, Rim.Arc(0, -r / 2, r, 0, 90, 32) }, 112);
        return m.Done(key, bent: true);
    });

    /// <summary>A ring: how far its middle line is from the axis, and how thick it is.</summary>
    public static SolidMesh Torus(double ring, double thick) => Kept(Key("torus", ring, thick), key =>
    {
        var m = new MeshMaker();
        m.Lathe(new[] { Rim.Arc(ring, 0, thick, -180, 180, 56) }, 128, edges: false);
        return m.Done(key, bent: true);
    });

    public static SolidMesh Plane(double w, double d) => Kept(Key("plane", w, d), key =>
    {
        var m = new MeshMaker();
        var corners = new V3[] { new(-w / 2, -d / 2, 0), new(w / 2, -d / 2, 0), new(w / 2, d / 2, 0), new(-w / 2, d / 2, 0) };
        m.Face(corners, V3.Up);
        m.Edge(corners, closed: true);
        return m.Done(key, sheet: true);
    });

    /// <summary>A flat piece with any corners (all in one flat face), seen from both sides.</summary>
    public static SolidMesh Sheet(string key, IReadOnlyList<V3> corners) => Kept(key, _ =>
    {
        var m = new MeshMaker();
        m.Face(corners, (corners[1] - corners[0]).Cross(corners[2] - corners[0]).Unit);
        m.Edge(corners, closed: true);
        return m.Done(key, sheet: true);
    });

    /// <summary>An arrow that lies along x: its whole length, how thick its shaft is and how large its head.</summary>
    public static SolidMesh Arrow(double length, double thick) => Kept(Key("arrow", length, thick), key =>
    {
        double head = Math.Min(length * 0.45, thick * 6), l = length / 2;
        var m = new MeshMaker().At(Placing.Turned(V3.Away, 90));
        m.Lathe(new IReadOnlyList<Rim>[]
        {
            new Rim[] { new(0, -l), new(thick, -l) }, new Rim[] { new(thick, -l), new(thick, l - head) },
            new Rim[] { new(thick, l - head), new(thick * 2.3, l - head) }, new Rim[] { new(thick * 2.3, l - head), new(0, l) },
        }, 72);
        return m.Done(key, bent: true);
    });

    public static SolidMesh Box(double w, double d, double h, double bevel = 0) => Kept(Key("box", w, d, h, bevel), key => SolidBody.Box(w, d, h).Mesh(key, Math.Min(bevel, Math.Min(w, Math.Min(d, h)) * 0.3)));
    public static SolidMesh Prism(int sides, double side, double h, double bevel = 0) => Kept(Key("prism", sides, side, h, bevel), key => SolidBody.Prism(sides, side, h).Mesh(key, bevel));
    public static SolidMesh Pyramid(int sides, double side, double h, double bevel = 0) => Kept(Key("pyramid", sides, side, h, bevel), key => SolidBody.Pyramid(sides, side, h).Mesh(key, bevel));
    public static SolidMesh Regular(string name, double edge, double bevel = 0) => Kept(Key(name, edge, bevel), key => SolidBody.Regular(name, edge)!.Mesh(key, bevel));
}
