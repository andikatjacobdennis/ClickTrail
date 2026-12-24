using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ClickTrail.Core.Video;

/// <summary>How the body of a character goes, step by step, for all that hangs on it.</summary>
/// <param name="around">The things that stand on the stage besides.</param>
internal sealed class FigureTrace(FigureActor actor, FigureBuild? build, IReadOnlyList<SolidThing>? around = null)
{
    internal sealed record Sample(SoftLimb[] Limbs, FigurePlaces At, double Ground, SoftBox[] Boxes)
    {
        /// <summary>What something soft on this body meets.</summary>
        public SoftFrame Meets(V3[] held, V3[]? goals = null, SoftLimb[]? limbs = null) => new(held, limbs ?? Limbs, goals, Ground, Boxes);
    }

    private readonly Lazy<List<(SolidThing Thing, (V3, V3) Round)>> _around = new(() => (around ?? Array.Empty<SolidThing>()).Select(x => (x, SoftBox.Round(x))).Where(x => x.Item2 is not null).Select(x => (x.x, x.Item2!.Value)).ToList());

    /// <summary>Those near enough to be met, but none that it stands in.</summary>
    private SoftBox[] Near(FigurePlaces at, double t)
    {
        if (_around.Value.Count == 0) return Array.Empty<SoftBox>();
        V3 hips = at.Of(FigureBone.Hips);
        double tall = actor.Tall;
        return _around.Value.Where(x => x.Thing.On(t)).Select(x => SoftBox.Of(x.Round, x.Thing.At(t))).Where(b => (b.At - hips).Length < 0.8 * tall + b.Half.Length && !b.Holds(hips, 0.02 * tall)).ToArray();
    }

    private readonly ConcurrentDictionary<int, Sample> _known = new();

    public FigureActor Actor => actor;

    public Sample this[int k] => _known.TryGetValue(k, out var known) ? known : _known[k] = Made(k);

    private Sample Made(int k)
    {
        if (_known.Count > 1200) _known.Clear();
        var now = actor.At((double)k / SoftPoints.Rate);
        return new(build is null || actor.Bones.Box is not null ? Array.Empty<SoftLimb>() : SoftBody.Of(now.Places, build), now.Places, actor.Gait.Ground(now.Carried.At), Near(now.Places, (double)k / SoftPoints.Rate));
    }
}

/// <summary>A piece of cloth: rows of points from the edge that is held down to its hem.</summary>
/// <param name="Across">Points in a row.</param>
/// <param name="Down">Rows; the first is held.</param>
/// <param name="Closed">Its two sides are one: a skirt.</param>
internal sealed record ClothGrid(int Across, int Down, bool Closed)
{
    public int Count => Across * Down;
    public int Of(int i, int j) => j * Across + (Closed ? (i % Across + Across) % Across : i);

    /// <summary>Its threads: along both ways, across the squares, and over two of them so that it does not fold sharply.</summary>
    /// <param name="flat">Where a point lies when the cloth is laid flat: a piece of a ring, or a strip.</param>
    public SoftPoints.Tie[] Ties(Func<int, int, (double X, double Y)> flat, double bends)
    {
        double Far(int i, int j, int m, int n) { var (a, b) = (flat(i, j), flat(m, n)); return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)); }
        var made = new List<SoftPoints.Tie>();
        void Add(int i, int j, int m, int n, double soft, bool slack = false)
        {
            if (n >= Down || n < 0 || !Closed && (m >= Across || m < 0)) return;
            made.Add(new(Of(i, j), Of(m, n), Far(i, j, m, n), soft, slack));
        }
        for (int j = 0; j < Down; j++)
            for (int i = 0; i < Across; i++)
            {
                // No thread is longer than its way from the edge that is held.
                if (j > 1) made.Add(new(Of(i, 0), Of(i, j), Far(i, 0, i, j) * 1.004, 0, true));
                Add(i, j, i, j + 1, 2e-7);
                Add(i, j, i + 1, j, 4e-7);
            }
        for (int j = 0; j < Down; j++)
            for (int i = 0; i < Across; i++)
            {
                Add(i, j, i + 1, j + 1, 8e-5);
                Add(i, j, i - 1, j + 1, 8e-5);
                Add(i, j, i, j + 2, bends);
                Add(i, j, i + 2, j, bends);
            }
        return made.ToArray();
    }

    /// <summary>For each point the way the cloth faces there.</summary>
    public void Faces(V3[] p, V3[] ways)
    {
        for (int j = 0; j < Down; j++)
            for (int i = 0; i < Across; i++)
            {
                int l = Closed ? i - 1 : Math.Max(0, i - 1), r = Closed ? i + 1 : Math.Min(Across - 1, i + 1), u = Math.Max(0, j - 1), d = Math.Min(Down - 1, j + 1);
                ways[Of(i, j)] = (p[Of(i, d)] - p[Of(i, u)]).Cross(p[Of(r, j)] - p[Of(l, j)]).Unit;
            }
    }

    private static double[] Curve(double u) => new[] { ((-u + 2) * u - 1) * u / 2, ((3 * u - 5) * u * u + 2) / 2, ((-3 * u + 4) * u + 1) * u / 2, (u - 1) * u * u / 2 };

    /// <summary>The same cloth with twice as many points each way, on a soft surface through the ones it has.</summary>
    public (ClothGrid Grid, V3[] Points) Finer(V3[] p)
    {
        int across = Closed ? Across * 2 : Across * 2 - 1, down = Down * 2 - 1;
        var half = Curve(0.5);
        var wide = new V3[across * Down];
        V3 Held(int i, int j) => Closed || i >= 0 && i < Across ? p[Of(i, j)] : i < 0 ? p[Of(0, j)] * 2 - p[Of(1, j)] : p[Of(Across - 1, j)] * 2 - p[Of(Across - 2, j)];
        for (int j = 0; j < Down; j++)
            for (int i = 0; i < across; i++)
                wide[j * across + i] = i % 2 == 0 ? p[Of(i / 2, j)] : Held(i / 2 - 1, j) * half[0] + Held(i / 2, j) * half[1] + Held(i / 2 + 1, j) * half[2] + Held(i / 2 + 2, j) * half[3];
        var made = new V3[across * down];
        V3 Row(int i, int j) => j >= 0 && j < Down ? wide[j * across + i] : j < 0 ? wide[i] * 2 - wide[across + i] : wide[(Down - 1) * across + i] * 2 - wide[(Down - 2) * across + i];
        for (int j = 0; j < down; j++)
            for (int i = 0; i < across; i++)
                made[j * across + i] = j % 2 == 0 ? wide[j / 2 * across + i] : Row(i, j / 2 - 1) * half[0] + Row(i, j / 2) * half[1] + Row(i, j / 2 + 1) * half[2] + Row(i, j / 2 + 2) * half[3];
        return (new ClothGrid(across, down, Closed), made);
    }

    private static readonly ConcurrentDictionary<ClothGrid, int[]> Known = new();

    /// <summary>The triangles of a piece that has two sides and an edge.</summary>
    private int[] Triangles => Known.GetOrAdd(this, g =>
    {
        var made = new List<int>();
        int n = g.Count;
        void Quad(int a, int b, int c, int d) => made.AddRange(new[] { a, b, c, a, c, d });
        int last = g.Closed ? g.Across : g.Across - 1;
        for (int j = 0; j + 1 < g.Down; j++)
            for (int i = 0; i < last; i++)
            {
                int a = g.Of(i, j), b = g.Of(i, j + 1), c = g.Of(i + 1, j + 1), d = g.Of(i + 1, j);
                Quad(a, b, c, d);
                Quad(n + a, n + d, n + c, n + b);
            }
        // The edge all round, with points of its own so that it is a clean line.
        for (int i = 0; i < last; i++)
        {
            int a = g.Of(i, g.Down - 1), b = g.Of(i + 1, g.Down - 1), c = g.Of(i, 0), d = g.Of(i + 1, 0);
            Quad(a, n + a, n + b, b);
            Quad(d, n + d, n + c, c);
        }
        if (!g.Closed)
            for (int j = 0; j + 1 < g.Down; j++)
            {
                int a = g.Of(0, j), b = g.Of(0, j + 1), c = g.Of(g.Across - 1, j), d = g.Of(g.Across - 1, j + 1);
                Quad(b, a, n + a, n + b);
                Quad(c, d, n + d, n + c);
            }
        return made.ToArray();
    });

    /// <summary>It as a mesh with a thickness, from a place that is its middle.</summary>
    public SolidMesh Mesh(string name, V3[] points, V3 root, double thick)
    {
        var (g, fine) = Finer(points);
        var ways = new V3[fine.Length];
        g.Faces(fine, ways);
        var all = new float[fine.Length * 2 * SolidMesh.Stride];
        for (int side = 0; side < 2; side++)
            for (int k = 0; k < fine.Length; k++)
            {
                V3 way = side == 0 ? ways[k] : -ways[k], at = fine[k] - root + way * (thick / 2);
                SoftMesh.Point(all, side * fine.Length + k, at, way);
            }
        return SoftMesh.Of(name, all, g.Triangles);
    }
}

/// <summary>Meshes of what is soft: made new for each moment, and named after how it is then.</summary>
internal static class SoftMesh
{
    public static void Point(float[] all, int k, V3 at, V3 way)
    {
        int o = k * SolidMesh.Stride;
        (all[o], all[o + 1], all[o + 2]) = ((float)Math.Round(at.X, 5), (float)Math.Round(at.Y, 5), (float)Math.Round(at.Z, 5));
        (all[o + 3], all[o + 4], all[o + 5]) = ((float)Math.Round(way.X, 4), (float)Math.Round(way.Y, 4), (float)Math.Round(way.Z, 4));
    }

    public static SolidMesh Of(string name, float[] points, int[] faces) =>
        new($"{name} @{Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes<float>(points))[..12])}", points, faces, Array.Empty<SolidChain>()) { Bent = true };

    private const int Round = 14;
    private static readonly ConcurrentDictionary<int, int[]> Known = new();

    /// <summary>A round body along a line, as thick as said at each of its points, with round ends: hair in a tail.</summary>
    public static SolidMesh Tube(string name, IReadOnlyList<V3> line, Func<double, double> thick, V3 root)
    {
        // A soft line through the points, three pieces from each to the next.
        const int fine = 3;
        int many = (line.Count - 1) * fine + 1;
        V3 P(int k) => k < 0 ? line[0] * 2 - line[1] : k >= line.Count ? line[^1] * 2 - line[^2] : line[k];
        var at = new V3[many];
        for (int k = 0; k < many; k++)
        {
            int i = Math.Min(k / fine, line.Count - 2);
            double u = (double)(k - i * fine) / fine, u2 = u * u, u3 = u2 * u;
            at[k] = (P(i) * 2 + (P(i + 1) - P(i - 1)) * u + (P(i - 1) * 2 - P(i) * 5 + P(i + 1) * 4 - P(i + 2)) * u2 + (P(i) * 3 - P(i - 1) - P(i + 1) * 3 + P(i + 2)) * u3) / 2;
        }
        var all = new float[(many * Round + 2) * SolidMesh.Stride];
        V3 side = V3.Zero;
        for (int k = 0; k < many; k++)
        {
            V3 along = (at[Math.Min(k + 1, many - 1)] - at[Math.Max(k - 1, 0)]).Unit;
            // The rings are not turned against each other along the line.
            side = side == V3.Zero ? along.Aside : (side - along * side.Dot(along)).Unit;
            V3 other = along.Cross(side);
            double u = (double)k / (many - 1), r = thick(u), slope = (thick(Math.Min(1, u + 0.01)) - thick(Math.Max(0, u - 0.01))) / (0.02 * Math.Max(1e-6, (at[^1] - at[0]).Length));
            for (int c = 0; c < Round; c++)
            {
                double a = 2 * Math.PI * c / Round;
                V3 way = side * Math.Cos(a) + other * Math.Sin(a);
                Point(all, k * Round + c, at[k] - root + way * r, (way - along * Math.Clamp(slope, -2, 2)).Unit);
            }
        }
        V3 first = (at[0] - at[1]).Unit, last = (at[^1] - at[^2]).Unit;
        Point(all, many * Round, at[0] - root + first * (thick(0) * 0.4), first);
        Point(all, many * Round + 1, at[^1] - root + last * (thick(1) * 0.8), last);
        return Of(name, all, Known.GetOrAdd(many, Sticks));
    }

    private static int[] Sticks(int many)
    {
        var made = new List<int>();
        for (int c = 0; c < Round; c++)
        {
            int d = (c + 1) % Round, n = many * Round, l = (many - 1) * Round;
            for (int k = 0; k + 1 < many; k++) made.AddRange(new[] { k * Round + c, k * Round + d, (k + 1) * Round + d, k * Round + c, (k + 1) * Round + d, (k + 1) * Round + c });
            made.AddRange(new[] { n, d, c, n + 1, l + c, l + d });
        }
        return made.ToArray();
    }
}

/// <summary>Something a character wears that moves of itself: a cape, a skirt, a scarf, hair in a tail.</summary>
internal abstract class FigureWear
{
    /// <summary>What can be worn, and what colour it has when none is given.</summary>
    public static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["cape"] = "#A63A3A", ["scarf"] = "#D9A441", ["skirt"] = "#3F5E9A", ["wings"] = "#F1EEE6" };
    /// <summary>Hair that swings.</summary>
    public static readonly IReadOnlyList<string> Tails = new[] { "ponytail", "pigtails" };

    internal static readonly SolidMaterial Cloth = new("cloth", 0.92), Hair = new("plain", 0.75);

    /// <summary>All that a character has on, as it hangs on this body.</summary>
    public static IReadOnlyList<FigureWear> Of(SolidCharacter c, FigureActor actor, IReadOnlyList<SolidThing>? around = null)
    {
        if (actor.Figure.Build is not { } b) return Array.Empty<FigureWear>();
        var trace = new FigureTrace(actor, b, around);
        var made = new List<FigureWear>();
        foreach (var kind in (c.Wears ?? new()).Select(w => w.Trim().ToLowerInvariant()).Distinct())
            if (kind == "cape") made.Add(new FigureCape(trace, b));
            else if (kind == "skirt") made.Add(new FigureSkirt(trace, b));
            else if (kind == "scarf") made.Add(new FigureScarf(trace, b));
            else if (kind == "wings") made.Add(new FigureWings(trace, b));
        string hair = (c.Hair ?? "").Trim().ToLowerInvariant();
        if (hair == "ponytail") made.Add(new FigureTail(trace, b, 0));
        else if (hair == "pigtails") foreach (int side in new[] { 1, -1 }) made.Add(new FigureTail(trace, b, side));
        return made;
    }

    /// <summary>Its pieces at a moment, from the place the character stands on; "slot" is the colour each has.</summary>
    public abstract IEnumerable<(string Slot, SolidMesh Mesh, SolidMaterial Material)> Parts(double t, V3 root);

    /// <summary>What hangs in it, for tests.</summary>
    internal abstract IReadOnlyList<SoftPoints> Soft { get; }

    /// <summary>Angles round an oval that lie equally far from each other along it.</summary>
    protected static double[] Even(int many, Func<double, V3> edge)
    {
        const int fine = 720;
        var far = new double[fine + 1];
        for (int k = 1; k <= fine; k++) far[k] = far[k - 1] + (edge(2 * Math.PI * k / fine) - edge(2 * Math.PI * (k - 1) / fine)).Length;
        return Enumerable.Range(0, many).Select(i =>
        {
            double to = far[fine] * i / many;
            int k = Math.Max(1, Array.FindIndex(far, f => f >= to));
            return 2 * Math.PI * (k - 1 + (to - far[k - 1]) / (far[k] - far[k - 1])) / fine;
        }).ToArray();
    }

    /// <summary>A ring that lies round the body: a collar, a waistband.</summary>
    protected static SolidMesh Band(string name, IReadOnlyList<V3> ring, double thick, V3 root)
    {
        int many = ring.Count;
        const int round = 10;
        V3 middle = ring.Aggregate(V3.Zero, (sum, p) => sum + p) / many;
        var all = new float[many * round * SolidMesh.Stride];
        var faces = new List<int>();
        for (int k = 0; k < many; k++)
        {
            V3 along = (ring[(k + 1) % many] - ring[(k + many - 1) % many]).Unit, outward = ring[k] - middle;
            outward = (outward - along * outward.Dot(along)).Unit;
            V3 up = along.Cross(outward);
            for (int c = 0; c < round; c++)
            {
                double a = 2 * Math.PI * c / round;
                V3 way = outward * Math.Cos(a) + up * Math.Sin(a);
                SoftMesh.Point(all, k * round + c, ring[k] - root + way * thick, way);
                int d = (c + 1) % round, n = (k + 1) % many;
                faces.AddRange(new[] { k * round + c, n * round + c, n * round + d, k * round + c, n * round + d, k * round + d });
            }
        }
        // The way round depends on which way the ring goes: against the clock or with it.
        V3 one = At(all, faces[0]), two = At(all, faces[1]), three = At(all, faces[2]);
        if ((two - one).Cross(three - one).Dot(new(all[faces[0] * SolidMesh.Stride + 3], all[faces[0] * SolidMesh.Stride + 4], all[faces[0] * SolidMesh.Stride + 5])) < 0)
            for (int k = 0; k < faces.Count; k += 3) (faces[k + 1], faces[k + 2]) = (faces[k + 2], faces[k + 1]);
        return SoftMesh.Of(name, all, faces.ToArray());
    }

    private static V3 At(float[] all, int k) => new(all[k * SolidMesh.Stride], all[k * SolidMesh.Stride + 1], all[k * SolidMesh.Stride + 2]);
}

/// <summary>A cape: it lies on the shoulders, is held round the neck, and falls down the back, behind the arms.</summary>
internal sealed class FigureCape : FigureWear
{
    private readonly ClothGrid _grid = new(17, 18, false);
    private readonly SoftPoints _soft;
    private readonly FigureTrace _trace;
    private readonly FigureBuild _b;
    private readonly double _k;

    public FigureCape(FigureTrace trace, FigureBuild b)
    {
        (_trace, _b, _k) = (trace, b, trace.Actor.Scale);
        double tall = trace.Actor.Tall, lasts = 0.52 * tall, inner = Enumerable.Range(0, _grid.Across - 1).Sum(k => (Held(k) - Held(k + 1)).Length) * _k, outer = 0.52 * tall;
        // Laid flat it is a piece of a ring.
        double angle = (outer - inner) / lasts, hole = inner / angle;
        (double, double) Flat(int i, int j) { double a = angle * i / (_grid.Across - 1), r = hole + lasts * j / (_grid.Down - 1); return (r * Math.Cos(a), r * Math.Sin(a)); }
        var first = new V3[_grid.Count];
        var at = trace[0].At;
        for (int i = 0; i < _grid.Across; i++)
        {
            double a = 2.0 * i / (_grid.Across - 1) - 1;
            V3 top = Place(at, Held(i));
            for (int j = 0; j < _grid.Down; j++)
            {
                double down = lasts * j / (_grid.Down - 1);
                // It begins as a wide fan behind the back, with a hint of folds.
                first[_grid.Of(i, j)] = top + at.ChestTurn.Of(new V3(0.30 * a * down, 0.75 * down + 0.012 * tall * Math.Sin(8.1 * a + 0.8) * j / _grid.Down, -0.62 * down));
            }
        }
        _soft = new SoftPoints
        {
            First = first, Rounds = 2, Holds = Enumerable.Range(0, _grid.Across).ToArray(), Ties = _grid.Ties(Flat, 5e-3), Thick = Enumerable.Repeat(0.007 * _k, _grid.Count).ToArray(), Faces = _grid.Faces,
            Meets = k => { var s = trace[k]; return s.Meets(Enumerable.Range(0, _grid.Across).Select(i => Place(s.At, Held(i))).ToArray()); },
        };
    }

    private V3[]? _held;

    /// <summary>The points of its upper edge as the figure stands upright: from one shoulder behind the neck to the other, equally far from each other.</summary>
    private V3 Held(int i)
    {
        if (_held is not null) return _held[i];
        // Over the shoulder it lies on the arm's root, which goes down to the outside.
        V3 On(double a) => Edge(a);
        var line = new List<V3>();
        double side = 80 * Math.PI / 180, limb = _b.Limb, over = 0.043 * limb + 0.014;
        V3 near = new(0.040 * _b.Girth, 0.012 * _b.Girth, _b.Neck - 0.016 * limb), far = new(_b.ShoulderX, 0.006 * _b.Girth, _b.Shoulder), way = (far - near).Unit, up = (V3.Up - way * way.Z).Unit;
        V3 Shoulder(double u) => near.To(far, u) + (up + V3.Away * 0.35).Unit * over;
        for (int k = 0; k <= 20; k++) line.Add(Shoulder(0.86 - 0.52 * k / 20));
        for (int k = 0; k <= 40; k++) line.Add(On(side * (1 - k / 20.0)));
        for (int k = 20; k >= 0; k--) line.Add(Shoulder(0.86 - 0.52 * k / 20) is var s ? s with { X = -s.X } : default);
        // The corner between shoulder and neck is rounded.
        for (int go = 0; go < 12; go++) for (int k = 1; k + 1 < line.Count; k++) line[k] = (line[k - 1] + line[k] * 2 + line[k + 1]) / 4;
        var made = new double[line.Count];
        for (int k = 1; k < made.Length; k++) made[k] = made[k - 1] + (line[k] - line[k - 1]).Length;
        _held = Enumerable.Range(0, _grid.Across).Select(n =>
        {
            double to = made[^1] * n / (_grid.Across - 1);
            int k = Math.Clamp(Array.FindIndex(made, m => m >= to - 1e-12), 1, made.Length - 1);
            return line[k - 1].To(line[k], Math.Clamp((to - made[k - 1]) / Math.Max(1e-12, made[k] - made[k - 1]), 0, 1));
        }).ToArray();
        return _held[i];
    }

    /// <summary>A place on its collar: 0 is behind the neck.</summary>
    private V3 Edge(double a)
    {
        double r = 0.084 * _b.Limb;
        return new(r * Math.Sin(a), 0.013 * _b.Girth + r * Math.Cos(a), _b.Neck + 0.026 * _b.Limb + 0.16 * r * Math.Cos(a));
    }

    private V3 Place(FigurePlaces p, V3 at) => p.Chest + p.ChestTurn.Of((at - new V3(0, 0.006 * _b.Girth, _b.Chest)) * _k);

    internal override IReadOnlyList<SoftPoints> Soft => new[] { _soft };

    public override IEnumerable<(string, SolidMesh, SolidMaterial)> Parts(double t, V3 root)
    {
        yield return ("cape", _grid.Mesh("cape", _soft.At(t), root, 0.006 * _k), Cloth);
        var p = _trace.Actor.At(t).Places;
        yield return ("cape", Band("cape collar", Enumerable.Range(0, 40).Select(k => Place(p, Edge(k * Math.PI / 20))).ToList(), 0.0125 * _b.Limb * _k, root), Cloth);
    }
}

/// <summary>A skirt: it hangs on the hips, and the legs move it.</summary>
internal sealed class FigureSkirt : FigureWear
{
    private readonly ClothGrid _grid = new(34, 10, true);
    private readonly SoftPoints _soft;
    private readonly FigureTrace _trace;
    private readonly FigureBuild _b;
    private readonly double _k;

    public FigureSkirt(FigureTrace trace, FigureBuild b)
    {
        (_trace, _b, _k) = (trace, b, trace.Actor.Scale);
        double top = High, lasts = (top - b.Knee * 1.06) * _k, tall = trace.Actor.Tall;
        var angles = Even(_grid.Across, a => Edge(0, a));
        double inner = Enumerable.Range(0, _grid.Across).Sum(k => (Edge(0, angles[k]) - Edge(0, angles[(k + 1) % _grid.Across])).Length) * _k, outer = inner + 0.44 * tall, angle = (outer - inner) / lasts, hole = inner / angle;
        (double, double) Flat(int i, int j) { double a = angle * i / _grid.Across, r = hole + lasts * j / (_grid.Down - 1); return (r * Math.Cos(a), r * Math.Sin(a)); }
        var first = new V3[_grid.Count];
        var at = trace[0].At;
        for (int i = 0; i < _grid.Across; i++)
            for (int j = 0; j < _grid.Down; j++)
            {
                double a = angles[i], down = lasts * j / (_grid.Down - 1), wide = 0.10 * down + 0.013 * tall * Math.Sin(9 * a + 1) * j / _grid.Down;
                // It begins narrow and in folds, inside of the hands that hang beside it, and opens from there.
                first[_grid.Of(i, j)] = Place(at, Edge(0, a)) + at.TurnOf(FigureBone.Hips).Of(new V3(Math.Sin(a) * wide, Math.Cos(a) * wide, -0.98 * down));
            }
        _soft = new SoftPoints
        {
            First = first, Rounds = 2, Holds = Enumerable.Range(0, _grid.Across).ToArray(), Ties = _grid.Ties(Flat, 4e-3), Thick = Enumerable.Repeat(0.008 * _k, _grid.Count).ToArray(), Faces = _grid.Faces, Rubs = 0.2,
            Meets = k => { var s = trace[k]; return s.Meets(Enumerable.Range(0, _grid.Across).Select(i => Place(s.At, Edge(0, angles[i]))).ToArray(), null, SoftBody.Legs(s.Limbs)); },
        };
    }

    /// <summary>Just under the hem of the shirt.</summary>
    private double High => _b.HipJoint + 0.040 * (_b.Shoulder - _b.HipJoint);

    /// <summary>A place round its waist, as the figure stands upright: 0 is behind.</summary>
    private V3 Edge(double more, double a) => new((0.170 * _b.Girth + more) * Math.Sin(a), 0.004 + (0.131 * _b.Girth + more) * Math.Cos(a), High);

    private V3 Place(FigurePlaces p, V3 at) => p.On(FigureBone.Hips, (at - new V3(0, 0, _b.Hips)) * _k);

    internal override IReadOnlyList<SoftPoints> Soft => new[] { _soft };

    public override IEnumerable<(string, SolidMesh, SolidMaterial)> Parts(double t, V3 root)
    {
        yield return ("skirt", _grid.Mesh("skirt", _soft.At(t), root, 0.006 * _k), Cloth);
        var p = _trace.Actor.At(t).Places;
        yield return ("skirt", Band("waistband", Enumerable.Range(0, 48).Select(k => Place(p, Edge(0, k * Math.PI / 24))).ToList(), 0.013 * _b.Girth * _k, root), Cloth);
    }
}

/// <summary>A scarf: a soft ring round the neck, one end in front and one behind.</summary>
internal sealed class FigureScarf : FigureWear
{
    private readonly ClothGrid _grid = new(5, 13, false);
    private readonly SoftPoints[] _ends = new SoftPoints[2];
    private readonly FigureTrace _trace;
    private readonly FigureBuild _b;
    private readonly double _k;

    public FigureScarf(FigureTrace trace, FigureBuild b)
    {
        (_trace, _b, _k) = (trace, b, trace.Actor.Scale);
        double wide = 0.095 * b.Limb * _k, lasts = 0.235 * trace.Actor.Tall;
        (double, double) Flat(int i, int j) => (wide * i / (_grid.Across - 1), lasts * j / (_grid.Down - 1));
        var at = trace[0].At;
        for (int e = 0; e < 2; e++)
        {
            int one = e;
            double outward = one == 0 ? -1 : 1;
            var first = new V3[_grid.Count];
            for (int i = 0; i < _grid.Across; i++)
                for (int j = 0; j < _grid.Down; j++)
                    first[_grid.Of(i, j)] = End(at, one, i) + at.ChestTurn.Of(new V3(0, outward * 0.6, -0.8) * (lasts * j / (_grid.Down - 1)));
            _ends[e] = new SoftPoints
            {
                First = first, Holds = Enumerable.Range(0, _grid.Across).ToArray(), Ties = _grid.Ties(Flat, 2e-3), Thick = Enumerable.Repeat(0.010 * _k, _grid.Count).ToArray(), Faces = _grid.Faces,
                Meets = k => { var s = trace[k]; return s.Meets(Enumerable.Range(0, _grid.Across).Select(i => End(s.At, one, i)).ToArray()); },
            };
        }
    }

    /// <summary>A place on the ring round the neck, as the figure stands upright: 0 is behind.</summary>
    private V3 Edge(FigurePlaces p, double a, double r, double low)
    {
        r *= _b.Limb;
        V3 at = new(r * Math.Sin(a), 0.013 * _b.Girth + r * Math.Cos(a), _b.Neck + (0.022 - low) * _b.Limb + 0.20 * r * Math.Cos(a)), chest = new(0, 0.006 * _b.Girth, _b.Chest);
        return p.Chest + p.ChestTurn.Of((at - chest) * _k);
    }

    private V3 End(FigurePlaces p, int end, int i)
    {
        // Side by side along the ring: in front a little to the left, behind a little to the right.
        double middle = (end == 0 ? 150 : -28) * Math.PI / 180, step = 0.095 / (_grid.Across - 1) / 0.105;
        return Edge(p, middle + (i - (_grid.Across - 1) / 2.0) * step * (end == 0 ? 1 : 1), 0.102, 0.012);
    }

    internal override IReadOnlyList<SoftPoints> Soft => _ends;

    public override IEnumerable<(string, SolidMesh, SolidMaterial)> Parts(double t, V3 root)
    {
        for (int e = 0; e < 2; e++) yield return ("scarf", _grid.Mesh($"scarf {e}", _ends[e].At(t), root, 0.012 * _k), Cloth);
        var p = _trace.Actor.At(t).Places;
        // Wound round twice: two soft rings that lie on each other.
        yield return ("scarf", Band("scarf ring", Enumerable.Range(0, 40).Select(k => Edge(p, k * Math.PI / 20, 0.080 + 0.004 * Math.Cos(3 * k * Math.PI / 20), 0.004)).ToList(), 0.029 * _b.Limb * _k, root), Cloth);
        yield return ("scarf", Band("scarf ring over it", Enumerable.Range(0, 40).Select(k => Edge(p, k * Math.PI / 20, 0.074 + 0.004 * Math.Cos(2 * k * Math.PI / 20 + 1), -0.030)).ToList(), 0.024 * _b.Limb * _k, root), Cloth);
    }
}

/// <summary>Hair in a tail that swings: one behind, or one on each side.</summary>
internal sealed class FigureTail : FigureWear
{
    private const int Many = 10;
    private readonly SoftPoints _soft;
    private readonly FigureTrace _trace;
    private readonly FigureBuild _b;
    private readonly double _k;
    private readonly int _side;
    private readonly V3[] _rest;

    /// <param name="side">0 behind, 1 on its left, −1 on its right.</param>
    public FigureTail(FigureTrace trace, FigureBuild b, int side)
    {
        (_trace, _b, _side, _k) = (trace, b, side, trace.Actor.Scale);
        double h = b.HeadSize, lasts = (side == 0 ? 0.30 : 0.22) * h;
        V3 from = side == 0 ? new(0, 0.140, 0.075) : new(0.128 * side, 0.045, 0.012), outward = side == 0 ? new V3(0, 1, 0.15).Unit : new V3(side, 0.25, 0.1).Unit;
        // It leaves the head outward and then falls.
        _rest = new V3[Many];
        V3 at = from * h, way = outward;
        for (int k = 0; k < Many; k++)
        {
            _rest[k] = at;
            double u = (double)k / (Many - 1);
            way = outward * Math.Exp(-u * (side == 0 ? 3.4 : 4.5)) - V3.Up * (1 - Math.Exp(-u * 5));
            at += way.Unit * (lasts / (Many - 1));
        }
        var ties = new List<SoftPoints.Tie>();
        double each = lasts / (Many - 1) * _k;
        for (int k = 0; k + 1 < Many; k++) ties.Add(new(k, k + 1, each));
        for (int k = 0; k + 2 < Many; k++) ties.Add(new(k, k + 2, (_rest[k + 2] - _rest[k]).Length * _k, 6e-4));
        _soft = new SoftPoints
        {
            Rounds = 4, First = Goals(trace[0].At), Holds = new[] { 0, 1 }, Ties = ties.ToArray(), Thick = Enumerable.Range(0, Many).Select(k => k < 2 ? 0 : Thick((double)k / (Many - 1)) * 0.8).ToArray(),
            Pull = Enumerable.Range(0, Many).Select(k => 260 * Math.Exp(-4.2 * k / (Many - 1)) + 5).ToArray(), Air = 1.6,
            Meets = k => { var s = trace[k]; var goals = Goals(s.At); return new SoftFrame(goals[..2], s.Limbs, goals, s.Ground); },
        };
    }

    private double Thick(double u) => (_side == 0 ? 0.034 : 0.029) * _b.HeadSize * _k * (0.55 + 0.45 * Math.Sin(Math.PI * Math.Min(1, 0.12 + 1.25 * u) / 1.35)) * (u > 0.6 ? Math.Sqrt(Math.Max(0.02, 1 - Math.Pow((u - 0.6) / 0.42, 2))) : 1);

    private V3[] Goals(FigurePlaces p) => _rest.Select(r => Head(p, r)).ToArray();

    private V3 Head(FigurePlaces p, V3 r) => p.On(FigureBone.Head, (new V3(r.X, r.Y, _b.Skull + r.Z) - new V3(0, 0.010 * _b.Girth, _b.Head)) * _k);

    internal override IReadOnlyList<SoftPoints> Soft => new[] { _soft };

    public override IEnumerable<(string, SolidMesh, SolidMaterial)> Parts(double t, V3 root)
    {
        var line = _soft.At(t);
        yield return ("hair", SoftMesh.Tube($"hair tail {_side}", line, Thick, root), Hair);
        // What holds it together.
        V3 along = (line[1] - line[0]).Unit, a = along.Aside, b = along.Cross(a);
        double r = Thick(0.06) * 0.92;
        yield return ("shirt", Band($"hair band {_side}", Enumerable.Range(0, 24).Select(k => line[0].To(line[1], 0.45) + a * (r * Math.Cos(k * Math.PI / 12)) + b * (r * Math.Sin(k * Math.PI / 12))).ToList(), 0.0085 * _b.HeadSize * _k, root), Cloth);
    }
}
