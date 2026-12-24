using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ClickTrail.Core.Video;

/// <summary>
/// A shape that gives like jelly. 4 by 4 by 4 points through its box are tied to each other by springs and keep the room
/// between them; the shape is bent smoothly with them. Where it stands its foot goes where the scene puts it and the rest
/// swings after it; in the air it is held by its middle; the ground (or the top of a box under it) stops it. It is worked
/// out in fixed steps from the start of the scene on, and how it was every half second is kept: a moment is the same
/// however it is reached.
/// </summary>
internal sealed class SolidSoft
{
    /// <summary>Steps a second, each made of so many small ones, and how many steps lie between two states that are kept.</summary>
    internal const int Rate = 60, Fine = 10, Each = 30;
    private const int Side = 4, Many = Side * Side * Side, Feels = 150;
    private const float Small = 1f / (Rate * Fine);

    private readonly SolidStage _stage;
    private readonly Func<double, SolidLocal> _stiff;
    private readonly double _soft;
    private readonly object _one = new();

    private SolidSoft(SolidStage stage, Func<double, SolidLocal> stiff, double soft) => (_stage, _stiff, _soft) = (stage, stiff, soft);

    /// <summary>The thing it is: where that is and how it is turned is where it would be if it were stiff.</summary>
    public SolidThing Thing { get; set; } = null!;

    public static bool Can(SolidForm form) => form is SolidForm.Cube or SolidForm.Box or SolidForm.Sphere or SolidForm.HalfBall or SolidForm.Cylinder or SolidForm.Cone or SolidForm.Prism or SolidForm.Pyramid
        or SolidForm.Torus or SolidForm.Tetrahedron or SolidForm.Octahedron or SolidForm.Dodecahedron or SolidForm.Icosahedron;

    public static SolidSoft? For(SolidShape s, Func<double, SolidLocal> stiff, SolidStage stage) => s.Soft is > 0 and var soft && Can(s.Shape) ? new(stage, stiff, Math.Min(1, soft)) : null;

    public static IEnumerable<string> Problems(SolidShape s, Solid solid, string name, string where)
    {
        if (s.Soft is not { } soft) yield break;
        if (soft is < 0 or > 1 || !double.IsFinite(soft)) yield return $"{where}\"soft\" is how soft it is: from 0 (stiff) to 1 (like jelly); 0.5 is a good start.";
        else if (!Can(s.Shape)) yield return $"{where}{("aeio".Contains(SolidForms.Called(s.Shape)[0]) ? "an" : "a")} {SolidForms.Called(s.Shape)} cannot be soft: \"soft\" is for a cube, box, sphere, half-ball, cylinder, cone, prism, pyramid, torus and the regular solids.";
        bool Named(IEnumerable<string>? names) => names?.Any(n => SolidMaking.Is(n, name, s)) == true;
        string? opened = s.Cut is not null ? "cut" : s.Inside.Count > 0 ? "inside" : s.Hidden ? "hidden" : solid.Steps.Any(x => Named(x.Cut?.Keys)) ? "cut" : solid.Steps.Any(x => Named(x.Unfold)) ? "unfold" : solid.Steps.Any(x => Named(x.Fold)) ? "fold" : null;
        if (soft > 0 && opened is not null) yield return $"{where}a soft shape stays whole: leave out \"{opened}\", or \"soft\".";
    }

    // ── What it is made of ─────────────────────────────────────────────────

    private readonly record struct Tie(int A, int B, float Long, float Share);
    private sealed record Piece(SolidPart Is, SolidMesh Mesh, V3[] At, V3[] Ways, IReadOnlyList<SolidChain> Edges);
    /// <summary>A place on its skin, and how much each of the points counts for it.</summary>
    private sealed record Felt(V3 At, float[] Of, float Square);
    private sealed record Body(V3 Low, V3 Room, Piece[] Pieces, V3[] Own, Felt[] Skin, Tie[] Ties, int[][] Cells, float Full, double Span, double Swings);

    private Body? _body;

    private static double L(int k, double u) => k switch
    {
        0 => -4.5 * (u - 1 / 3.0) * (u - 2 / 3.0) * (u - 1), 1 => 13.5 * u * (u - 2 / 3.0) * (u - 1), 2 => -13.5 * u * (u - 1 / 3.0) * (u - 1), _ => 4.5 * u * (u - 1 / 3.0) * (u - 2 / 3.0),
    };

    private static double Rises(int k, double u) => k switch
    {
        0 => -4.5 * ((u - 2 / 3.0) * (u - 1) + (u - 1 / 3.0) * (u - 1) + (u - 1 / 3.0) * (u - 2 / 3.0)), 1 => 13.5 * ((u - 2 / 3.0) * (u - 1) + u * (u - 1) + u * (u - 2 / 3.0)),
        2 => -13.5 * ((u - 1 / 3.0) * (u - 1) + u * (u - 1) + u * (u - 1 / 3.0)), _ => 4.5 * ((u - 1 / 3.0) * (u - 2 / 3.0) + u * (u - 2 / 3.0) + u * (u - 1 / 3.0)),
    };

    private Body Made()
    {
        if (_body is not null) return _body;
        var parts = _stiff(0).Parts;
        V3 low = new(double.MaxValue, double.MaxValue, double.MaxValue), high = -low;
        foreach (var p in parts) for (int k = 0; k < p.Mesh.PointCount; k++) { var x = p.At.Of(p.Mesh.Place(k)); (low, high) = (new(Math.Min(low.X, x.X), Math.Min(low.Y, x.Y), Math.Min(low.Z, x.Z)), new(Math.Max(high.X, x.X), Math.Max(high.Y, x.Y), Math.Max(high.Z, x.Z))); }
        V3 room = high - low;
        room = new(Math.Max(1e-4, room.X), Math.Max(1e-4, room.Y), Math.Max(1e-4, room.Z));
        double span = Math.Cbrt(room.X * room.Y * room.Z);
        var pieces = parts.Select(p => Of(p, span)).ToArray();
        var own = Enumerable.Range(0, Many).Select(n => low + new V3(room.X * (n % Side), room.Y * (n / Side % Side), room.Z * (n / Side / Side)) / (Side - 1)).ToArray();
        // How fast a push runs through it tells how fast it swings.
        double swings = 2.4 / Math.Sqrt(_soft), runs = 2.6 * span * swings;
        var ties = new List<Tie>();
        for (int a = 0; a < Many; a++)
            for (int b = a + 1; b < Many; b++)
            {
                int dx = Math.Abs(a % Side - b % Side), dy = Math.Abs(a / Side % Side - b / Side % Side), dz = Math.Abs(a / Side / Side - b / Side / Side);
                if (Math.Max(dx, Math.Max(dy, dz)) != 1) continue;
                double far = (own[a] - own[b]).Length;
                ties.Add(new(a, b, (float)far, (float)(1 / (2 + far * far / (runs * runs) / ((double)Small * Small)))));
            }
        var cells = new List<int[]>();
        for (int z = 0; z < Side - 1; z++) for (int y = 0; y < Side - 1; y++) for (int x = 0; x < Side - 1; x++) cells.Add(Enumerable.Range(0, 8).Select(c => x + (c & 1) + Side * (y + (c >> 1 & 1)) + Side * Side * (z + (c >> 2))).ToArray());
        return _body = new(low, room, pieces, own, Skin(pieces, low, room), ties.ToArray(), cells.ToArray(), (float)(room.X * room.Y * room.Z / cells.Count), span, swings);
    }

    /// <summary>A few places spread over its skin: they feel the ground for all of it.</summary>
    private static Felt[] Skin(Piece[] pieces, V3 low, V3 room)
    {
        var all = pieces.SelectMany(p => p.At).ToArray();
        var chosen = new List<V3>();
        var far = Enumerable.Repeat(double.MaxValue, all.Length).ToArray();
        void Take(int i)
        {
            chosen.Add(all[i]);
            for (int k = 0; k < all.Length; k++) far[k] = Math.Min(far[k], (all[k] - all[i]).Length);
        }
        foreach (var way in new[] { -V3.Up, V3.Up, V3.Right, -V3.Right, V3.Away, -V3.Away }) Take(Enumerable.Range(0, all.Length).MaxBy(k => all[k].Dot(way)));
        while (chosen.Count < Feels && Enumerable.Range(0, all.Length).MaxBy(k => far[k]) is var next && far[next] > 1e-6) Take(next);
        return chosen.Select(x =>
        {
            var of = new float[Many];
            double u = (x.X - low.X) / room.X, v = (x.Y - low.Y) / room.Y, w = (x.Z - low.Z) / room.Z;
            for (int n = 0; n < Many; n++) of[n] = (float)(L(n % Side, u) * L(n / Side % Side, v) * L(n / Side / Side, w));
            return new Felt(x, of, of.Sum(o => o * o));
        }).ToArray();
    }

    /// <summary>A part with triangles small enough to bend, in the measures of the whole.</summary>
    private static Piece Of(SolidPart p, double span)
    {
        var mesh = p.Mesh;
        double longest = 0;
        for (int i = 0; i < mesh.Faces.Length; i += 3)
            for (int k = 0; k < 3; k++) longest = Math.Max(longest, (p.At.Of(mesh.Place(mesh.Faces[i + k])) - p.At.Of(mesh.Place(mesh.Faces[i + (k + 1) % 3]))).Length);
        int fine = Math.Clamp((int)Math.Ceiling(longest / (span / 8)), 1, 12);
        while (fine > 1 && mesh.Faces.Length / 3 * fine * fine > 11900) fine--;
        if (fine > 1) mesh = Finer(mesh, fine);
        var at = new V3[mesh.PointCount];
        var ways = new V3[at.Length];
        for (int k = 0; k < at.Length; k++)
        {
            at[k] = p.At.Of(mesh.Place(k));
            var n = mesh.Faces3(k);
            ways[k] = (p.At.B.Cross(p.At.C) * n.X + p.At.C.Cross(p.At.A) * n.Y + p.At.A.Cross(p.At.B) * n.Z).Unit;
        }
        var edges = p.Mesh.Edges.Select(e =>
        {
            var points = e.Points.Select(p.At.Of).ToList();
            if (e.Closed && points.Count > 0) points.Add(points[0]);
            var bent = new List<V3>();
            for (int k = 0; k + 1 < points.Count; k++)
            {
                int pieces = Math.Clamp((int)Math.Ceiling((points[k + 1] - points[k]).Length / (span / 9)), 1, 16);
                for (int i = 0; i < pieces; i++) bent.Add(points[k].To(points[k + 1], (double)i / pieces));
            }
            if (!e.Closed && points.Count > 0) bent.Add(points[^1]);
            return e with { Points = bent };
        }).ToList();
        return new(p, mesh, at, ways, edges);
    }

    /// <summary>Every triangle in so many times so many; neighbours share the points on their edge.</summary>
    private static SolidMesh Finer(SolidMesh mesh, int fine)
    {
        const int stride = SolidMesh.Stride;
        var points = mesh.Points.ToList();
        var faces = new List<int>();
        var shared = new Dictionary<(int, int, int), int>();
        int Mix(int a, int b, int c, double u, double v)
        {
            double w = 1 - u - v;
            var one = new float[stride];
            for (int i = 0; i < stride; i++) one[i] = (float)(mesh.Points[a * stride + i] * w + mesh.Points[b * stride + i] * u + mesh.Points[c * stride + i] * v);
            var way = new V3(one[3], one[4], one[5]);
            if (way.Length > 1e-6) { way = way.Unit; (one[3], one[4], one[5]) = ((float)way.X, (float)way.Y, (float)way.Z); }
            points.AddRange(one);
            return points.Count / stride - 1;
        }
        int Edge(int a, int b, int i)
        {
            if (i == 0) return a;
            if (i == fine) return b;
            var key = a < b ? (a, b, i) : (b, a, fine - i);
            return shared.TryGetValue(key, out int known) ? known : shared[key] = Mix(key.Item1, key.Item2, key.Item1, (double)key.Item3 / fine, 0);
        }
        for (int f = 0; f < mesh.Faces.Length; f += 3)
        {
            int a = mesh.Faces[f], b = mesh.Faces[f + 1], c = mesh.Faces[f + 2];
            var grid = new int[fine + 1, fine + 1];
            for (int i = 0; i <= fine; i++)
                for (int j = 0; i + j <= fine; j++)
                    grid[i, j] = j == 0 ? Edge(a, b, i) : i == 0 ? Edge(a, c, j) : i + j == fine ? Edge(b, c, j) : Mix(a, b, c, (double)i / fine, (double)j / fine);
            for (int i = 0; i < fine; i++)
                for (int j = 0; i + j < fine; j++)
                {
                    faces.AddRange(new[] { grid[i, j], grid[i + 1, j], grid[i, j + 1] });
                    if (i + j + 1 < fine) faces.AddRange(new[] { grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1] });
                }
        }
        return new SolidMesh($"{mesh.Key} fine {fine}", points.ToArray(), faces.ToArray(), Array.Empty<SolidChain>()) { Bent = true };
    }

    // ── How it swings ──────────────────────────────────────────────────────

    /// <summary>What it is put to at a step of the scene: where its points would be if it were stiff, what it stands on, and how far it is carried through the air (0 to 1).</summary>
    private sealed record Put(Placing At, double Size, double Level, double Carried, double Low);
    private sealed record State(int K, V3[] P, V3[] V);
    private readonly List<State> _kept = new();
    private State? _now, _before;
    private (int K, Put Is)? _put;

    private Put PutAt(int k)
    {
        if (_put is { } known && known.K == k) return known.Is;
        var body = Made();
        double t = (double)k / Rate;
        var at = Thing.At(t);
        double size = at.A.Length, low = double.MaxValue, high = double.MinValue;
        V3 middle = at.Of(body.Low + body.Room / 2);
        foreach (var x in body.Skin) { double z = at.Of(x.At).Z; (low, high) = (Math.Min(low, z), Math.Max(high, z)); }
        double level = _stage.Level, tall = Math.Max(1e-6, high - low);
        foreach (var (thing, room) in Under())
        {
            if (!thing.On(t)) continue;
            var box = SoftBox.Of(room, thing.At(t));
            if (Math.Abs(box.Z.Z) < 0.999) continue;
            var d = box.In(middle with { Z = box.At.Z });
            if (Math.Abs(d.X) < box.Half.X && Math.Abs(d.Y) < box.Half.Y && box.At.Z + box.Half.Z is var top && top < low + 0.1 * tall && top > level) level = top;
        }
        double over = Math.Clamp((low - level) / (0.04 * tall), 0, 1);
        var made = new Put(at, size, level, over * over * (3 - 2 * over), low);
        _put = (k, made);
        return made;
    }

    private IReadOnlyList<(SolidThing Thing, (V3 Middle, V3 Half) Room)>? _under;
    /// <summary>Boxes it can stand on.</summary>
    private IReadOnlyList<(SolidThing Thing, (V3 Middle, V3 Half) Room)> Under() => _under ??= _stage.Things
        .Where(x => x != Thing && x.Whole is null && _stage.Measures.TryGetValue(x, out var s) && s.Shape is SolidForm.Box or SolidForm.Cube && s.Soft is not > 0)
        .Select(x => (x, SoftBox.Round(x)!.Value)).ToList();

    /// <summary>Where its points are at a moment of the scene.</summary>
    internal V3[] PointsAt(double t)
    {
        double steps = Math.Max(0, t) * Rate;
        int k = (int)Math.Floor(steps + 1e-7);
        double u = Math.Max(0, steps - k);
        lock (_one)
        {
            var a = StateOf(k);
            if (u < 1e-6) return a.P;
            var b = StateOf(k + 1);
            return a.P.Zip(b.P, (x, y) => x.To(y, u)).ToArray();
        }
    }

    private State StateOf(int k)
    {
        if (_now?.K == k) return _now;
        if (_before?.K == k) return _before;
        if (_kept.Count == 0) _kept.Add(Settled());
        var at = _kept[Math.Min(k / Each, _kept.Count - 1)];
        if (_now is { } now && now.K < k && now.K > at.K) at = now;
        while (at.K < k)
        {
            var next = Step(at, PutAt(at.K), PutAt(at.K + 1), at.K + 1, 1);
            if (next.K % Each == 0 && next.K / Each == _kept.Count) _kept.Add(next);
            (_before, _now, at) = (at, next, next);
        }
        return at;
    }

    /// <summary>It has stood there for a while when the scene begins.</summary>
    private State Settled()
    {
        var still = PutAt(0);
        var at = new State(0, Made().Own.Select(still.At.Of).ToArray(), new V3[Many]);
        for (int k = 0; k < 4 * Rate; k++) at = Step(at, still, still, 0, 5);
        return at with { V = new V3[Many] };
    }

    private static Vector3 Of(V3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    /// <summary>A place of the scene in the shape's own measures.</summary>
    private static V3 Own(Placing at, V3 x) { V3 d = x - at.At; return new V3(d.Dot(at.A), d.Dot(at.B), d.Dot(at.C)) / at.A.Dot(at.A); }

    private static readonly (int A, int B, int C, int D)[] Tents = { (0, 1, 3, 7), (0, 3, 2, 7), (0, 2, 6, 7), (0, 6, 4, 7), (0, 4, 5, 7), (0, 5, 1, 7) };

    private State Step(State was, Put a, Put b, int number, double calmer)
    {
        var body = Made();
        // As it comes in or is made larger, it grows as it is, with its bends.
        if (Math.Abs(b.Size / a.Size - 1) > 1e-6)
        {
            double grows = b.Size / a.Size;
            was = was with { P = was.P.Select(x => b.At.Of(Own(a.At, x))).ToArray(), V = was.V.Select(x => x * grows).ToArray() };
            a = b;
        }
        // It is reckoned from a place near it, so that the numbers stay small wherever it is.
        V3 from = a.At.At;
        var p = new Vector3[Many];
        var v = new Vector3[Many];
        var q = new Vector3[Many];
        var to = new Vector3[Many];
        var goes = new Vector3[Many];
        var up = new Vector3[8];
        for (int i = 0; i < Many; i++)
        {
            (p[i], v[i]) = (Of(was.P[i] - from), Of(was.V[i]));
            V3 first = a.At.Of(body.Own[i]);
            (to[i], goes[i]) = (Of(first - from), Of((b.At.Of(body.Own[i]) - first) * Rate));
        }
        double tall = body.Span * a.Size;
        float level = (float)(b.Level - from.Z), carried = (float)a.Carried, falls = (float)(7.4 * tall * (1 - a.Carried)) * Small, most = (float)(18 * tall);
        double quick = 2 * Math.PI * body.Swings;
        // Which places of its skin can meet the ground in this step, and which are its feet.
        var near = new List<Felt>();
        var feet = new List<(Felt Of, Vector2 At, Vector2 Goes)>();
        foreach (var x in body.Skin)
        {
            Vector3 now = Vector3.Zero, fast = Vector3.Zero;
            for (int n = 0; n < Many; n++) { now += p[n] * x.Of[n]; fast += v[n] * x.Of[n]; }
            if (now.Z < level + 0.02 * tall + (Math.Abs(fast.Z) + tall) / Rate) near.Add(x);
            V3 first = a.At.Of(x.At), last = b.At.Of(x.At);
            if (carried < 0.999f && first.Z < a.Low + 0.03 * tall) feet.Add((x, new((float)(first.X - from.X), (float)(first.Y - from.Y)), new((float)((last.X - first.X) * Rate), (float)((last.Y - first.Y) * Rate))));
        }
        for (int s = 0; s < Fine; s++)
        {
            float u = (s + 1f) / Fine, at = u / Rate, size = (float)(a.Size + (b.Size - a.Size) * u);
            for (int i = 0; i < Many; i++)
            {
                q[i] = p[i];
                bool middle = i % Side is 1 or 2 && i / Side % Side is 1 or 2 && i / Side / Side is 1 or 2;
                // In the air its middle is held, and the rest hangs on that; on the ground it is only kept from leaning more and more.
                float pull = 12 + ((middle ? 500 : 30) - 12) * carried, calm = (float)(0.2 * quick * calmer) * (1 + (middle ? 2.2f : 0) * carried);
                var go = v[i];
                go.Z -= falls;
                go = (go + ((to[i] + goes[i] * at - p[i]) * pull + goes[i] * calm) * Small) / (1 + calm * Small);
                float fast = go.Length();
                if (fast > most) go *= most / fast;
                p[i] += go * Small;
            }
            // To and fro, and each room seen from the other side the next time: so that no side is served first.
            bool back = s % 2 == 1;
            for (int k = 0; k < body.Ties.Length; k++)
            {
                ref readonly var tie = ref body.Ties[back ? body.Ties.Length - 1 - k : k];
                var d = p[tie.B] - p[tie.A];
                float far = d.Length();
                if (far < 1e-7f) continue;
                d *= (far - tie.Long * size) / far * tie.Share;
                p[tie.A] += d;
                p[tie.B] -= d;
            }
            for (int k = 0; k < body.Cells.Length; k++)
            {
                var cell = body.Cells[back ? body.Cells.Length - 1 - k : k];
                Array.Clear(up);
                float room = 0;
                int other = back ? 3 : 0;
                foreach (var (fa, fb, fc, fd) in Tents)
                {
                    int ka = fa ^ other, kb = fb ^ other, kc = fc ^ other, kd = fd ^ other;
                    Vector3 o = p[cell[ka]], x = p[cell[kb]] - o, y = p[cell[kc]] - o, z = p[cell[kd]] - o, gx = Vector3.Cross(y, z), gy = Vector3.Cross(z, x), gz = Vector3.Cross(x, y);
                    room += Vector3.Dot(gz, z);
                    up[kb] += gx; up[kc] += gy; up[kd] += gz; up[ka] -= gx + gy + gz;
                }
                float all = 0;
                foreach (var g in up) all += g.LengthSquared();
                if (all < 1e-20f) continue;
                float off = (room - 6 * body.Full * size * size * size) / all * 0.5f;
                for (int c = 0; c < 8; c++) p[cell[c]] -= up[c] * off;
            }
            if (back) near.Reverse();
            foreach (var x in near)
            {
                float z = 0;
                for (int n = 0; n < Many; n++) z += p[n].Z * x.Of[n];
                if (z >= level) continue;
                float up1 = (level - z) / x.Square;
                for (int n = 0; n < Many; n++) p[n].Z += up1 * x.Of[n];
            }
            foreach (var (x, first, way) in feet)
            {
                Vector3 now = Vector3.Zero;
                for (int n = 0; n < Many; n++) now += p[n] * x.Of[n];
                if (now.Z > level + 0.03f * (float)tall) continue;
                // It sticks to what it stands on: it leans and swings, but does not tip over.
                var put = new Vector3(first.X + way.X * at - now.X, first.Y + way.Y * at - now.Y, level - now.Z) * ((1 - carried) / x.Square);
                for (int n = 0; n < Many; n++) p[n] += put * x.Of[n];
            }
            for (int i = 0; i < Many; i++) v[i] = (p[i] - q[i]) / Small;
        }
        return new State(number, p.Select(x => from + new V3(x.X, x.Y, x.Z)).ToArray(), v.Select(x => new V3(x.X, x.Y, x.Z)).ToArray());
    }

    // ── How it is seen ─────────────────────────────────────────────────────

    /// <summary>How far each point is from where it would be, in the shape's own measures, and what has to be known to keep it over the ground.</summary>
    private sealed record Bend(V3[] Off, V3 Up, double High);

    private Bend BendAt(double t)
    {
        var body = Made();
        var at = Thing.At(t);
        var put = PutNear(t);
        double k = at.A.Length, k2 = k * k, unit = 1e-5 * body.Span;
        double Whole(double x) => Math.Round(x / unit) * unit;
        var off = PointsAt(t).Select((x, n) => { V3 own = Own(at, x) - body.Own[n]; return new V3(Whole(own.X), Whole(own.Y), Whole(own.Z)); }).ToArray();
        return new(off, new(Math.Round(at.A.Z / k2, 7), Math.Round(at.B.Z / k2, 7), Math.Round(at.C.Z / k2, 7)), Math.Round((at.At.Z - put) / k2, 7));
    }

    private double PutNear(double t) { lock (_one) return PutAt((int)Math.Round(Math.Max(0, t) * Rate)).Level; }

    /// <summary>Where a place of the shape is now, and how the surface faces there.</summary>
    private V3 Bent(Bend b, V3 x, V3? way, out V3 faces)
    {
        var body = Made();
        double u = (x.X - body.Low.X) / body.Room.X, v = (x.Y - body.Low.Y) / body.Room.Y, w = (x.Z - body.Low.Z) / body.Room.Z;
        Span<double> lx = stackalloc double[Side], ly = stackalloc double[Side], lz = stackalloc double[Side], rx = stackalloc double[Side], ry = stackalloc double[Side], rz = stackalloc double[Side];
        for (int k = 0; k < Side; k++) (lx[k], ly[k], lz[k], rx[k], ry[k], rz[k]) = (L(k, u), L(k, v), L(k, w), Rises(k, u) / body.Room.X, Rises(k, v) / body.Room.Y, Rises(k, w) / body.Room.Z);
        V3 to = x, ax = V3.Right, ay = V3.Away, az = V3.Up;
        for (int n = 0; n < Many; n++)
        {
            int i = n % Side, j = n / Side % Side, k = n / Side / Side;
            var off = b.Off[n];
            to += off * (lx[i] * ly[j] * lz[k]);
            if (way is null) continue;
            ax += off * (rx[i] * ly[j] * lz[k]);
            ay += off * (lx[i] * ry[j] * lz[k]);
            az += off * (lx[i] * ly[j] * rz[k]);
        }
        faces = way is { } n0 ? (ay.Cross(az) * n0.X + az.Cross(ax) * n0.Y + ax.Cross(ay) * n0.Z).Unit : V3.Zero;
        // What still reaches a little below the ground lies flat on it.
        double high = to.Dot(b.Up) + b.High;
        return high < 0 ? to - b.Up * (high / b.Up.Dot(b.Up)) : to;
    }

    public SolidLocal Local(double t)
    {
        var stiff = _stiff(t);
        // While the scene is still being laid out, nobody knows yet where it goes.
        if (_stage.Until <= 0 || Thing is null) return stiff;
        var body = Made();
        var b = BendAt(t);
        var known = new double[Many * 3 + 4];
        for (int n = 0; n < Many; n++) (known[n * 3], known[n * 3 + 1], known[n * 3 + 2]) = (b.Off[n].X, b.Off[n].Y, b.Off[n].Z);
        (known[^4], known[^3], known[^2], known[^1]) = (b.Up.X, b.Up.Y, b.Up.Z, b.High);
        string key = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes<double>(known))[..12]);
        return new(body.Pieces.Select(p =>
        {
            float[] Points()
            {
                var made = p.Mesh.Points.ToArray();
                for (int k = 0; k < p.At.Length; k++) SoftMesh.Point(made, k, Bent(b, p.At[k], p.Ways[k], out var faces), faces);
                return made;
            }
            var edges = p.Edges.Select(e => e with { Points = e.Points.Select(x => Bent(b, x, null, out _)).ToList() }).ToList();
            return p.Is with { At = Placing.Same, Mesh = SolidMesh.Moved($"{p.Mesh.Key} soft {key}", Points, p.Mesh, edges) };
        }).ToList(), stiff.Lines);
    }

    /// <summary>The places on it, by their words: they go where the soft shape is.</summary>
    public Func<string, double, V3?> Spots(Func<string, double, V3?> stiff) => (words, t) => stiff(words, t) is not { } own ? null : _stage.Until <= 0 ? own : Bent(BendAt(t), own, null, out _);

    /// <summary>The room it takes, as it is counted for the size of the picture: that of the stiff shape. So the picture is laid out before it is known how it swings.</summary>
    public Func<double, IEnumerable<V3>> Reach(Func<double, IEnumerable<V3>>? stiff)
    {
        List<V3>? corners = null;
        return t => stiff is not null ? stiff(t) : corners ??= _stiff(0).Parts.SelectMany(p => Hulls.Of(p.Mesh).Select(p.At.Of)).ToList();
    }

    /// <summary>How far it reaches below its middle when it is turned like this and stiff: from there on it is worked out how it sags.</summary>
    public double Lowest(double t, Placing turned) => _stiff(t).Parts.Select(p => SolidThing.Under(turned, p)).DefaultIfEmpty(0).Max();

}
