using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ClickTrail.Core.Video;

/// <summary>One piece of a figure with one colour: its skin, its hair, its shirt.</summary>
/// <param name="Slot">The colour it has: "skin", "hair", "shirt", "trousers", "shoes"…; or a colour of its own ("#FFFFFF", or "own" for what its points have).</param>
internal sealed record FigurePart(string Slot, SolidMesh Mesh, SolidMaterial Material)
{
    public SolidDress? Dress { get; init; }
    /// <summary>What it has on when it is given another colour: no picture hides that then.</summary>
    public SolidDress? Painted { get; init; }
    /// <summary>How much of its colour is there without light and shade.</summary>
    public double Even { get; init; }
    public double Opacity { get; init; } = 1;
    public bool Casts { get; init; } = true;
    /// <summary>A line goes round it where the look of the scene has lines: not round what lies in the middle of a face.</summary>
    public bool Outlined { get; init; } = true;
}

/// <summary>A figure that can be posed: its bones, and the meshes that hang on them.</summary>
internal sealed class SolidFigure
{
    public required string Key { get; init; }
    public required FigureBones Bones { get; init; }
    public required IReadOnlyList<FigurePart> Parts { get; init; }
    /// <summary>The movements that came with it.</summary>
    public IReadOnlyList<SolidMotion> Motions { get; init; } = Array.Empty<SolidMotion>();
    /// <summary>The colours it has when none are given, by slot.</summary>
    public IReadOnlyDictionary<string, string> Colours { get; init; } = new Dictionary<string, string>();
    /// <summary>The slot that takes the colour a scene paints the whole figure with: what it wears.</summary>
    public string Wears { get; init; } = "shirt";
    /// <summary>Its skeleton is not that of a human being: it moves only as its file says.</summary>
    public bool Own { get; init; }
    /// <summary>Why not: the joints that are not told, and how to name them.</summary>
    public string? Why { get; init; }
    /// <summary>How its face is moved.</summary>
    public FigureFaces Faces { get; init; } = new();
    /// <summary>How it was built, when it is a person of our own.</summary>
    public FigureBuild? Build { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    /// <summary>The names of all shapes its meshes can be mixed with.</summary>
    public IEnumerable<string> ShapeNames => Parts.SelectMany(p => p.Mesh.Skin?.Shapes ?? Array.Empty<SolidTarget>()).Select(s => s.Name).Distinct();

    /// <summary>Its meshes in a pose. Each is named after how its joints are, so that the same pose is always the same mesh.</summary>
    public IReadOnlyList<SolidMesh> Posed(Placing[] joints, IReadOnlyDictionary<string, double>? shapes = null)
    {
        var made = new SolidMesh[Parts.Count];
        for (int k = 0; k < made.Length; k++)
        {
            var mesh = Parts[k].Mesh;
            if (mesh.Skin is not { } skin) { made[k] = mesh; continue; }
            List<(int, double)>? mixed = null;
            if (shapes is { Count: > 0 })
                for (int s = 0; s < skin.Shapes.Count; s++) if (shapes.TryGetValue(skin.Shapes[s].Name, out double share) && Math.Abs(share) > 0.0005) (mixed ??= new()).Add((s, Math.Round(share, 4)));
            made[k] = mesh.Posed(joints, $"{mesh.Key} @{Signed(joints, skin, mixed)}", mixed);
        }
        return made;
    }

    private static string Signed(Placing[] joints, SolidSkin skin, List<(int Shape, double Share)>? mixed)
    {
        var all = new List<float>(skin.Bones.Count * 12 + 16);
        // A tenth of a thousandth of the figure is more than fine enough to be the same.
        double k = 1e-5 * Math.Max(1e-6, joints[skin.Bones[0]].Size * Math.Max(skin.Whole, 1e-6));
        foreach (int b in skin.Bones)
        {
            var p = joints[b];
            foreach (var v in new[] { p.A, p.B, p.C }) { all.Add((float)Math.Round(v.X, 5)); all.Add((float)Math.Round(v.Y, 5)); all.Add((float)Math.Round(v.Z, 5)); }
            all.Add((float)Math.Round(p.At.X / k)); all.Add((float)Math.Round(p.At.Y / k)); all.Add((float)Math.Round(p.At.Z / k));
        }
        foreach (var (shape, share) in mixed ?? new()) { all.Add(shape); all.Add((float)share); }
        return Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(all)))[..12]);
    }
}

/// <summary>Collects the points of a mesh that hangs on joints, with the shapes it can be mixed with.</summary>
internal sealed class SkinMaker
{
    private readonly List<float> _points = new();
    private readonly List<int> _follows = new();
    private readonly List<float> _shares = new();
    private readonly List<int> _faces = new();
    private readonly Dictionary<string, Dictionary<int, V3>> _shapes = new(StringComparer.Ordinal);

    public int Count => _points.Count / SolidMesh.Stride;

    /// <param name="follow">The joints it follows and how much of each; the strongest four count.</param>
    /// <param name="own">A colour of its own ("#RRGGBB" in linear light) and how much of it.</param>
    public int Add(V3 p, V3 way, IReadOnlyList<(int Joint, double Share)> follow, (V3 Colour, double Share)? own = null)
    {
        foreach (double v in new[] { p.X, p.Y, p.Z, way.X, way.Y, way.Z, 0, 0, own?.Colour.X ?? 0, own?.Colour.Y ?? 0, own?.Colour.Z ?? 0, own?.Share ?? 0 }) _points.Add((float)v);
        var four = follow.GroupBy(f => f.Joint).Select(g => (Joint: g.Key, Share: g.Sum(x => x.Share))).Where(f => f.Share > 1e-4).OrderByDescending(f => f.Share).ThenBy(f => f.Joint).Take(4).ToList();
        double all = four.Sum(f => f.Share);
        for (int k = 0; k < 4; k++) { _follows.Add(k < four.Count ? four[k].Joint : 0); _shares.Add(k < four.Count ? (float)(four[k].Share / all) : 0); }
        return Count - 1;
    }

    /// <summary>A whole surface; the number of its first point.</summary>
    public int Add(ClaySurface s, Func<V3, IReadOnlyList<(int Joint, double Share)>> follow, Func<V3, V3, (V3, double)?>? own = null, Func<V3, V3>? to = null, Func<V3, V3>? toWay = null)
    {
        int first = Count;
        for (int k = 0; k < s.Points.Count; k++) Add(to?.Invoke(s.Points[k]) ?? s.Points[k], toWay?.Invoke(s.Ways[k]) ?? s.Ways[k], follow(s.Points[k]), own?.Invoke(s.Points[k], s.Ways[k]));
        foreach (int f in s.Faces) _faces.Add(first + f);
        return first;
    }

    private V3 WayOf(int p) => new(_points[p * SolidMesh.Stride + 3], _points[p * SolidMesh.Stride + 4], _points[p * SolidMesh.Stride + 5]);

    /// <summary>Sews two edges that go round the same hole together, so that the skin is whole.</summary>
    public void Sew(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        V3 Round(IReadOnlyList<int> of) { V3 sum = V3.Zero, o = Place(of[0]); for (int k = 0; k < of.Count; k++) sum += (Place(of[k]) - o).Cross(Place(of[(k + 1) % of.Count]) - o); return sum; }
        if (Round(a).Dot(Round(b)) < 0) b = b.Reverse().ToList();
        int start = Enumerable.Range(0, b.Count).MinBy(k => (Place(b[k]) - Place(a[0])).Length), i = 0, j = 0;
        int A(int k) => a[k % a.Count];
        int B(int k) => b[(start + k) % b.Count];
        while (i < a.Count || j < b.Count)
        {
            bool first = j >= b.Count || i < a.Count && (Place(A(i + 1)) - Place(B(j))).Length <= (Place(A(i)) - Place(B(j + 1))).Length;
            var (x, y, z) = first ? (A(i), A(i + 1), B(j)) : (A(i), B(j + 1), B(j));
            if (first) i++; else j++;
            Triangle(x, y, z);
        }
    }

    /// <summary>A flat piece between three points; it is put the way round that its points face.</summary>
    public void Triangle(int a, int b, int c)
    {
        bool over = (Place(b) - Place(a)).Cross(Place(c) - Place(a)).Dot(WayOf(a) + WayOf(b) + WayOf(c)) < 0;
        _faces.Add(a); _faces.Add(over ? c : b); _faces.Add(over ? b : c);
    }

    public void Quad(int a, int b, int c, int d) { Triangle(a, b, c); Triangle(a, c, d); }

    /// <summary>In a shape this point goes that far.</summary>
    public void Shape(string name, int point, V3 by)
    {
        if (by.Length < 1e-7) return;
        if (!_shapes.TryGetValue(name, out var shape)) _shapes[name] = shape = new();
        shape[point] = shape.GetValueOrDefault(point) + by;
    }

    private V3 Place(int p) => new(_points[p * SolidMesh.Stride], _points[p * SolidMesh.Stride + 1], _points[p * SolidMesh.Stride + 2]);

    /// <summary>The mesh, hanging on the joints as they are when it was made.</summary>
    public SolidMesh Done(string key, SolidSkeleton skeleton, double whole)
    {
        var points = _points.ToArray();
        int[] faces = _faces.ToArray();
        var rest = skeleton.Pose();
        // Which way the surface faces in a shape: how far the triangles round each point turn.
        var near = new List<int>?[Count];
        if (_shapes.Count > 0) for (int i = 0; i < faces.Length; i += 3) for (int c = 0; c < 3; c++) (near[faces[i + c]] ??= new()).Add(i);
        var shapes = _shapes.Select(s =>
        {
            V3 Now(int p) => Place(p) + s.Value.GetValueOrDefault(p);
            V3 Facing(int p, Func<int, V3> at) => (near[p] ?? new()).Aggregate(V3.Zero, (sum, i) => sum + (at(faces[i + 1]) - at(faces[i])).Cross(at(faces[i + 2]) - at(faces[i]))).Unit;
            var moved = s.Value.Keys.Concat(s.Value.Keys.SelectMany(p => (near[p] ?? new()).SelectMany(i => new[] { faces[i], faces[i + 1], faces[i + 2] }))).Distinct().Order().ToArray();
            var by = new float[moved.Length * 6];
            for (int k = 0; k < moved.Length; k++)
            {
                V3 go = s.Value.GetValueOrDefault(moved[k]), turn = Facing(moved[k], Now) - Facing(moved[k], Place);
                foreach (var (v, c) in new[] { go.X, go.Y, go.Z, turn.X, turn.Y, turn.Z }.Select((v, c) => (v, c))) by[k * 6 + c] = (float)v;
            }
            return new SolidTarget(s.Key, moved, by);
        }).ToList();
        int[] used = _follows.Distinct().Order().ToArray();
        var number = used.Select((j, k) => (j, k)).ToDictionary(x => x.j, x => x.k);
        return new SolidMesh(key, points, faces, Array.Empty<SolidChain>())
        {
            Bent = true,
            Skin = new SolidSkin { Points = points, Follows = _follows.Select(j => number[j]).ToArray(), Shares = _shares.ToArray(), Bones = used, Back = used.Select(j => rest[j].Back).ToList(), Shapes = shapes, Whole = whole, Full = true },
        };
    }
}
