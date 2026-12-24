namespace ClickTrail.Core.Video;

/// <summary>Shapes that are cut open: the part towards the viewer is taken away, and the cut is a flat face that shows every layer inside.</summary>
internal static class SolidCuts
{
    public static readonly IReadOnlyList<string> Kinds = new[] { "front", "right", "left", "top", "quarter" };

    /// <summary>What is taken away lies over each of these planes. <paramref name="open"/>: 0 nothing yet, 1 all of it.</summary>
    public static Flat[] Planes(string kind, double open, V3 low, V3 high)
    {
        // Never quite through the middle, where a round shape has corners of its own.
        double small = (high - low).Length * 1.37e-5;
        double At(double outside) => outside + (small - outside) * open;
        return kind.ToLowerInvariant() switch
        {
            "front" => new[] { new Flat(-V3.Away, -At(low.Y)) },
            "right" => new[] { new Flat(V3.Right, At(high.X)) },
            "left" => new[] { new Flat(-V3.Right, -At(low.X)) },
            "top" => new[] { new Flat(V3.Up, At(high.Z)) },
            _ => new[] { new Flat(V3.Right, At(high.X)), new Flat(-V3.Away, -At(low.Y)) },
        };
    }

    private static float[] Mix(float[] a, float[] b, double s) { var made = new float[a.Length]; for (int k = 0; k < a.Length; k++) made[k] = (float)(a[k] + (b[k] - a[k]) * s); return made; }

    /// <summary>The part of a flat piece on one side of a plane.</summary>
    private static List<float[]> Side(List<float[]> piece, Flat f, bool over)
    {
        var made = new List<float[]>();
        for (int k = 0; k < piece.Count; k++)
        {
            float[] a = piece[k], b = piece[(k + 1) % piece.Count];
            double oa = f.Over(new(a[0], a[1], a[2])), ob = f.Over(new(b[0], b[1], b[2]));
            bool ia = over ? oa > 0 : oa <= 0, ib = over ? ob > 0 : ob <= 0;
            if (ia) made.Add(a);
            if (ia != ib) made.Add(Mix(a, b, oa / (oa - ob)));
        }
        return made;
    }

    /// <summary>What is left of a shape's skin.</summary>
    public static SolidMesh Rest(SolidMesh mesh, Flat[] cut, string key) => SolidShapes.Kept(key, _ =>
    {
        var m = new MeshMaker();
        var known = new Dictionary<int, int>();
        float[] Of(int p) => mesh.Points.AsSpan(p * SolidMesh.Stride, SolidMesh.Stride).ToArray();
        int One(int p) { if (!known.TryGetValue(p, out int at)) known[p] = at = m.Raw(Of(p)); return at; }
        void Add(List<float[]> piece)
        {
            if (piece.Count < 3) return;
            var at = piece.Select(p => m.Raw(p)).ToList();
            for (int k = 2; k < at.Count; k++) m.Triangle(at[0], at[k - 1], at[k]);
        }
        for (int i = 0; i < mesh.Faces.Length; i += 3)
        {
            int[] c = { mesh.Faces[i], mesh.Faces[i + 1], mesh.Faces[i + 2] };
            var over = c.Select(p => cut.Select(f => f.Over(mesh.Place(p)) > 0).ToArray()).ToList();
            if (over.All(o => !o[0]) || cut.Length > 1 && over.All(o => !o[1])) { m.Triangle(One(c[0]), One(c[1]), One(c[2])); continue; }
            if (over.All(o => o.All(x => x))) continue;
            var piece = c.Select(Of).ToList();
            Add(Side(piece, cut[0], false));
            if (cut.Length > 1) Add(Side(Side(piece, cut[0], true), cut[1], false));
        }
        foreach (var e in mesh.Edges)
        {
            int n = e.Closed ? e.Points.Count : e.Points.Count - 1;
            List<V3>? now = null;
            void Done() { if (now is { Count: > 1 }) m.Edge(now, guide: e.Guide); now = null; }
            for (int k = 0; k < n; k++)
                foreach (var (a, b) in Left(e.Points[k], e.Points[(k + 1) % e.Points.Count], cut))
                {
                    if (now is not null && (now[^1] - a).Length > 1e-9) Done();
                    now ??= new() { a };
                    now.Add(b);
                }
            Done();
        }
        return m.Done(key, mesh.Bent, sheet: true);
    });

    /// <summary>The parts of a straight line that are left.</summary>
    private static IEnumerable<(V3 A, V3 B)> Left(V3 a, V3 b, Flat[] cut)
    {
        // The shares of the way that are taken away: where it lies over all the planes.
        double from = 0, to = 1;
        foreach (var f in cut)
        {
            double oa = f.Over(a), ob = f.Over(b);
            if (oa <= 0 && ob <= 0) { yield return (a, b); yield break; }
            if (oa > 0 && ob > 0) continue;
            double s = oa / (oa - ob);
            if (oa > 0) to = Math.Min(to, s); else from = Math.Max(from, s);
        }
        if (from >= to) { yield return (a, b); yield break; }
        if (from > 1e-9) yield return (a, a.To(b, from));
        if (to < 1 - 1e-9) yield return (a.To(b, to), b);
    }

    /// <summary>The lines in which a plane cuts a shape of this size, in two measures along the plane.</summary>
    private static List<((double X, double Y) A, (double X, double Y) B)> Outline(SolidMesh mesh, double size, Flat f, V3 x, V3 y)
    {
        var made = new List<((double, double), (double, double))>();
        double d = f.D / size;
        var cut = new V3[3];
        for (int i = 0; i < mesh.Faces.Length; i += 3)
        {
            V3 a = mesh.Place(mesh.Faces[i]), b = mesh.Place(mesh.Faces[i + 1]), c = mesh.Place(mesh.Faces[i + 2]);
            double oa = f.N.Dot(a) - d, ob = f.N.Dot(b) - d, oc = f.N.Dot(c) - d;
            int n = 0;
            if (oa > 0 != ob > 0) cut[n++] = a.To(b, oa / (oa - ob));
            if (ob > 0 != oc > 0) cut[n++] = b.To(c, ob / (ob - oc));
            if (oc > 0 != oa > 0) cut[n++] = c.To(a, oc / (oc - oa));
            if (n == 2) made.Add(((cut[0].Dot(x) * size, cut[0].Dot(y) * size), (cut[1].Dot(x) * size, cut[1].Dot(y) * size)));
        }
        return made;
    }

    /// <summary>
    /// The flat face of a cut: from the line of one layer in to that of the next. Its own lines are edges; one that has
    /// nothing inside is hatched, as in a technical drawing.
    /// </summary>
    public static SolidMesh Face(SolidMesh mesh, double size, double? inner, Flat[] cut, int which, bool hatch, double pale, string key) => SolidShapes.Kept(key, _ =>
    {
        var f = cut[which];
        Flat? other = cut.Length > 1 ? cut[1 - which] : null;
        V3 x = f.N.Aside, y = f.N.Cross(x), on = f.N * f.D;
        V3 At((double X, double Y) p) => on + x * p.X + y * p.Y;
        var m = new MeshMaker();
        if (pale > 0) m.Paint("#FFFFFF", pale);
        var outer = Outline(mesh, size, f, x, y);
        var all = inner is { } less ? outer.Concat(Outline(mesh, less, f, x, y)).ToList() : outer;
        double Over(V3 p) => other is { } o ? o.Over(p) : 1;
        foreach (var (a, b, c) in Filling.Of(all))
        {
            var piece = new List<V3> { At(a), At(b), At(c) };
            if (other is not null)
            {
                var kept = new List<V3>();
                for (int k = 0; k < 3; k++)
                {
                    V3 p = piece[k], q = piece[(k + 1) % 3];
                    double op = Over(p), oq = Over(q);
                    if (op >= 0) kept.Add(p);
                    if (op >= 0 != oq >= 0) kept.Add(p.To(q, op / (op - oq)));
                }
                piece = kept;
            }
            if (piece.Count < 3) continue;
            var at = piece.Select(p => m.Point(p, f.N)).ToList();
            for (int k = 2; k < at.Count; k++) m.Triangle(at[0], at[k - 1], at[k]);
        }
        void Line(V3 a, V3 b, bool guide)
        {
            double oa = Over(a), ob = Over(b);
            if (oa < 0 && ob < 0) return;
            if (oa < 0) a = a.To(b, oa / (oa - ob)); else if (ob < 0) b = a.To(b, oa / (oa - ob));
            if ((a - b).Length > 1e-9) m.Edge(new[] { a, b }, guide: guide);
        }
        foreach (var (a, b) in outer) Line(At(a), At(b), false);
        // Straight lines through the outline: pairs of places where they go in and out.
        void Through((double X, double Y) from, (double X, double Y) way, bool guide)
        {
            var hits = new List<double>();
            foreach (var (a, b) in outer)
            {
                double Off((double X, double Y) p) => (p.X - from.X) * way.Y - (p.Y - from.Y) * way.X;
                double oa = Off(a), ob = Off(b);
                if (oa > 0 == ob > 0) continue;
                double s = oa / (oa - ob), px = a.X + (b.X - a.X) * s, py = a.Y + (b.Y - a.Y) * s;
                hits.Add((px - from.X) * way.X + (py - from.Y) * way.Y);
            }
            hits.Sort();
            for (int k = 0; k + 1 < hits.Count; k += 2) Line(At((from.X + way.X * hits[k], from.Y + way.Y * hits[k])), At((from.X + way.X * hits[k + 1], from.Y + way.Y * hits[k + 1])), guide);
        }
        if (other is { } two && which == 0 && inner is null | size >= 1 - 1e-9)
        {
            // The inner corner, where the two faces meet.
            var along = f.N.Cross(two.N).Unit;
            var at = f.N * f.D + two.N * two.D;
            Through((at.Dot(x) + two.N.Dot(x) * 1e-7, at.Dot(y) + two.N.Dot(y) * 1e-7), (along.Dot(x), along.Dot(y)), false);
        }
        if (hatch && outer.Count > 0)
        {
            double wide = (mesh.High - mesh.Low).Length * size, gap = wide / 34, s = Math.Sqrt(0.5);
            for (double d = -wide; d <= wide; d += gap) Through((d * s + gap * 0.13, -d * s), (s, s), true);
        }
        return m.Done(key, sheet: true);
    });

    /// <summary>A shape that is, or will be, cut open.</summary>
    public static SolidMaking Making(SolidShape s, SolidStage stage, SolidMaterial material, string name)
    {
        var mesh = SolidForms.MeshOf(s, stage.Soft && s.Inside.Count == 0);
        double size = SolidForms.Scaled(s);
        string? Of(SolidStep step) => step.Cut?.FirstOrDefault(c => SolidMaking.Is(c.Key, name, s)).Value;
        string kind = (s.Cut ?? stage.Solid.Steps.Select(Of).FirstOrDefault(c => c is not null) ?? "front").Trim().ToLowerInvariant();
        var open = new NumberTrack(s.Cut is null ? 0 : 1);
        var layers = s.Inside.Where(l => l.Size is > 0 and < 1).OrderByDescending(l => l.Size).ToList();
        double lines = stage.LinesOf(s.Edges), solid = 1 - Math.Clamp(s.Clear ?? 0, 0, 0.95);
        const int steps = 48;
        SolidPart Whole(SolidMesh m) => new(m, Placing.Sized(size, size, size)) { Color = ("own", "own", 1), Material = material, Opacity = solid, Lines = lines, Hidden = s.Hidden };
        var whole = new SolidLocal(new[] { Whole(mesh) }, Array.Empty<SolidLine>());
        var made = new Dictionary<int, SolidLocal>();
        // A layer that is lit: the others step back. The first is what is outside.
        var quiet = Enumerable.Range(0, layers.Count + 1).Select(_ => new NumberTrack(0)).ToArray();
        SolidLocal Local(double t)
        {
            var all = Opened(t);
            var now = quiet.Select(q => q.At(t)).ToArray();
            return now.All(q => q <= 0) ? all : new(all.Parts.Select((p, i) => p with { Quiet = now[i == 0 ? 0 : (i - 1) % now.Length] }).ToList(), all.Lines);
        }
        SolidLocal Opened(double t)
        {
            int far = (int)Math.Round(open.At(t) * steps);
            if (far <= 0) return whole;
            lock (made)
            {
                if (made.TryGetValue(far, out var known)) return known;
                var cut = Planes(kind, far / (double)steps, mesh.Low, mesh.High);
                string key = $"{mesh.Key} | {kind} {far}";
                var parts = new List<SolidPart> { Whole(Rest(mesh, cut, "rest " + key)) with { Hidden = false } };
                for (int which = 0; which < cut.Length; which++)
                    for (int k = -1; k < layers.Count; k++)
                    {
                        double outer = k < 0 ? 1 : layers[k].Size;
                        double? inner = k + 1 < layers.Count ? layers[k + 1].Size : null;
                        var face = Face(mesh, outer, inner, cut, which, layers.Count == 0, k >= 0 ? 0 : layers.Count == 0 ? 0.42 : 0.12, FormattableString.Invariant($"face {key} {which} {outer:R} {inner:R}"));
                        parts.Add(new SolidPart(face, Placing.Sized(size, size, size)) { Color = k < 0 ? ("own", "own", 1) : (layers[k].Color ?? $"c{(k + 1) % 8 + 1}", layers[k].Color ?? $"c{(k + 1) % 8 + 1}", 1), Material = SolidMaterial.Plain with { Rough = 0.8, Coat = 0 }, Lines = lines, Even = 0.5 });
                    }
                return made[far] = new(parts, Array.Empty<SolidLine>());
            }
        }
        var tags = new List<SolidTag>();
        return new SolidMaking
        {
            Local = Local, Alive = layers.Count > 0 && stage.Solid.Steps.Any(x => x.Lit is not null) || stage.Solid.Steps.Any(x => Of(x) is not null || (x.Close ?? new()).Any(c => SolidMaking.Is(c, name, s))), Spot = (words, _) => SolidSpots.On(mesh, words) * size, Reach = _ => Hulls.Of(mesh).Select(p => p * size),
            Build = (at, thing) =>
            {
                // The cut is seen from its own side.
                if (kind is "right" or "left" && Math.Abs(at.View.Around) < 30) at.View = (kind == "right" ? 40 : -40, at.View.Above);
                // Each layer's name points at its ring on the cut face, one under the other so that their lines stay apart.
                for (int k = 0; k < layers.Count; k++)
                {
                    if (layers[k].Label is not { Length: > 0 } label) continue;
                    // In an upright picture the names stand over and under the shape: then their places lie apart from left to right.
                    double turn = (layers.Count == 1 ? 20 : at.Tall ? 82 - 142.0 * k / (layers.Count - 1) : 58 - 100.0 * k / (layers.Count - 1)) * Math.PI / 180, ring = (layers[k].Size + (k + 1 < layers.Count ? layers[k + 1].Size : 0)) / 2;
                    V3 way = kind switch { "right" => new(0, -Math.Cos(turn), Math.Sin(turn)), "left" => new(0, -Math.Cos(turn), Math.Sin(turn)), "top" => new(Math.Cos(turn), Math.Sin(turn), 0), _ => new(Math.Cos(turn), 0, Math.Sin(turn)) };
                    double far = mesh.Ball ? 1 : mesh.Hit(way * (mesh.High - mesh.Low).Length * 2, -way) is { } hit ? (mesh.High - mesh.Low).Length * 2 - hit : 1;
                    if (k == layers.Count - 1) ring = Math.Min(ring, 0.25 * layers[k].Size);
                    V3 place = (way * (far * ring) + (kind switch { "right" => V3.Right, "left" => -V3.Right, "top" => V3.Up, _ => -V3.Away }) * (far * 0.004)) * size;
                    var tag = new SolidTag { Name = label, Text = label, Thing = thing, Side = at.Tall ? null : "right", Inside = true, Ink = at.LabelInk, Place = t => thing.At(t).Of(place), Middle = t => thing.At(t).At, First = s.Cut is not null };
                    at.Tags.Add(tag);
                    tags.Add(tag);
                }
            },
            Takes = (_, step) => Of(step) is not null || (step.Close ?? new()).Any(c => SolidMaking.Is(c, name, s)) ? step.Seconds ?? 1.6 : 0,
            Do = (_, step, t, _, ease) =>
            {
                double takes = step.Seconds ?? 1.6;
                var lit = (step.Lit ?? new()).Select(n => layers.FindIndex(l => n.Trim().Equals(l.Label, StringComparison.OrdinalIgnoreCase))).Where(k => k >= 0).Select(k => k + 1).ToHashSet();
                for (int k = 0; k < quiet.Length; k++) { double to = lit.Count > 0 && !lit.Contains(k) ? 1 : 0; if (quiet[k].Last != to) quiet[k].Set(t, to, 0.4, Ease.Smooth); }
                if (Of(step) is not null) { open.Set(t, 1, takes, ease); foreach (var tag in tags) tag.Switches.Add((t + takes * 0.85, true)); }
                if ((step.Close ?? new()).Any(c => SolidMaking.Is(c, name, s))) { foreach (var tag in tags) tag.Switches.Add((t, false)); open.Set(t, 0, takes, ease); }
            },
        };
    }
}

/// <summary>Solids that open into their flat net, and fold back.</summary>
internal sealed class SolidNet
{
    private readonly int[] _parent;
    private readonly Placing[] _to, _from;
    private readonly V3[] _about;
    private readonly double[] _degrees;

    public SolidBody Body { get; }

    /// <param name="tall">The net is to be long away from the viewer, not across.</param>
    public SolidNet(SolidBody body, bool tall)
    {
        Body = body;
        int n = body.Faces.Count;
        (_parent, _to, _from, _about, _degrees) = (new int[n], new Placing[n], new Placing[n], new V3[n], new double[n]);
        Array.Fill(_parent, -2);
        _parent[0] = -1;
        var next = new Queue<int>(new[] { 0 });
        while (next.TryDequeue(out int f))
            foreach (var (a, b, one, other) in body.Edges.Where(e => e.Face == f || e.Other == f).OrderBy(e => tall ? -body.Middle(e.Face == f ? e.Other : e.Face).Y : -body.Middle(e.Face == f ? e.Other : e.Face).X))
            {
                int g = one == f ? other : one;
                if (_parent[g] != -2) continue;
                _parent[g] = f;
                V3 p = body.Corners[a], way = (body.Corners[b] - p).Unit, here = body.Facing(f), there = body.Facing(g);
                double fold = here.AngleTo(there);
                if ((Placing.Turned(way, fold).Along(there) - here).Length > (Placing.Turned(way, -fold).Along(there) - here).Length) fold = -fold;
                (_about[g], _degrees[g], _from[g], _to[g]) = (way, fold, Placing.Moved(-p), Placing.Moved(p));
                next.Enqueue(g);
            }
    }

    /// <summary>The face it hangs on; −1 for the one that stays where it is.</summary>
    public int Parent(int face) => _parent[face];

    /// <summary>Where a face is when the net is so far open (0 folded, 1 flat).</summary>
    public Placing Of(int face, double open) => _parent[face] < 0 ? Placing.Same : Of(_parent[face], open).After(_to[face]).After(Placing.Turned(_about[face], _degrees[face] * open)).After(_from[face]);

    // ------------------------------------------------------------------ round ones

    /// <summary>The side of a cylinder, rolled off so far: a strip whose front line stays where it is.</summary>
    public static SolidMesh Strip(double r, double h, double open, int parts = 72) => SolidShapes.Kept(SolidShapes.Key("strip", r, h, Math.Round(open, 4)), key =>
    {
        double curl = 1 - open, all = 2 * Math.PI * r;
        (V3 At, V3 N) Of(int k, double z)
        {
            double s = all * (k / (double)parts - 0.5);
            if (curl < 1e-6) return (new(s, -r, z), -V3.Away);
            double bow = r / curl, a = s / bow;
            return (new(bow * Math.Sin(a), -bow * Math.Cos(a) + bow - r, z), new(Math.Sin(a), -Math.Cos(a), 0));
        }
        var m = new MeshMaker();
        for (int k = 0; k <= parts; k++) foreach (double z in new[] { -h / 2, h / 2 }) { var (at, n) = Of(k, z); m.Point(at, n, k / (double)parts, z > 0 ? 1 : 0); }
        for (int k = 0; k < parts; k++) m.Quad(k * 2, k * 2 + 2, k * 2 + 3, k * 2 + 1);
        foreach (double z in new[] { -h / 2, h / 2 }) m.Edge(Enumerable.Range(0, parts + 1).Select(k => Of(k, z).At).ToList());
        foreach (int k in new[] { 0, parts }) m.Edge(new[] { Of(k, -h / 2).At, Of(k, h / 2).At });
        return m.Done(key, bent: open < 0.999, sheet: true);
    });

    /// <summary>The side of a cone, rolled off so far: a piece of a disc whose front line stays where it is.</summary>
    public static SolidMesh Fan(double r, double h, double open, int parts = 72) => SolidShapes.Kept(SolidShapes.Key("fan", r, h, Math.Round(open, 4)), key =>
    {
        double slant = Math.Sqrt(r * r + h * h), all = 2 * Math.PI * r / slant, first = Math.Asin(r / slant), half = first + (Math.PI / 2 - first) * open;
        V3 tip = new(0, 0, h / 2), front = new(0, -Math.Sin(first), -Math.Cos(first));
        // The axis of the wider cone, and square to it: both in the upright plane through the front line.
        V3 axis = Placing.Turned(V3.Right, half * 180 / Math.PI).Along(front), out_ = (front - axis * Math.Cos(half)) / Math.Max(1e-9, Math.Sin(half));
        (V3 Way, V3 N) Of(int k)
        {
            double a = all * (k / (double)parts - 0.5) / Math.Sin(half);
            V3 side = out_ * Math.Cos(a) + V3.Right * Math.Sin(a);
            return (axis * Math.Cos(half) + side * Math.Sin(half), (side * Math.Cos(half) - axis * Math.Sin(half)).Unit);
        }
        var m = new MeshMaker();
        const int rings = 6;
        for (int k = 0; k <= parts; k++) { var (way, n) = Of(k); for (int i = 0; i <= rings; i++) m.Point(tip + way * (slant * i / rings), n, k / (double)parts, i / (double)rings); }
        for (int k = 0; k < parts; k++) for (int i = 0; i < rings; i++) { int a = k * (rings + 1) + i, b = a + rings + 1; if (i == 0) m.Triangle(a, a + 1, b + 1); else m.Quad(a, a + 1, b + 1, b); }
        m.Edge(Enumerable.Range(0, parts + 1).Select(k => tip + Of(k).Way * slant).ToList());
        foreach (int k in new[] { 0, parts }) m.Edge(new[] { tip, tip + Of(k).Way * slant });
        return m.Done(key, bent: open < 0.999, sheet: true);
    });

    private static SolidMesh Disc(double r) => SolidShapes.Kept(SolidShapes.Key("disc", r), key => SolidShapes.Sheet(key + "'", Enumerable.Range(0, 96).Select(k => new V3(r * Math.Cos(k * Math.PI / 48), r * Math.Sin(k * Math.PI / 48), 0)).ToList()));

    /// <summary>Turned about a line through a place.</summary>
    private static Placing About(V3 at, V3 way, double degrees) => Placing.Moved(at).After(Placing.Turned(way, degrees)).After(Placing.Moved(-at));

    /// <summary>The pieces of a cylinder that is so far open: it tips over on its back as it rolls off, until it all lies flat.</summary>
    public static IReadOnlyList<(SolidMesh Mesh, Placing At)> Cylinder(double r, double h, double open)
    {
        var whole = Placing.Turned(V3.Right, -90 * open);
        return new[]
        {
            (Strip(r, h, open), whole),
            (Disc(r), whole.After(About(new(0, -r, h / 2), V3.Right, 90 * open)).After(Placing.Moved(new(0, 0, h / 2)))),
            (Disc(r), whole.After(About(new(0, -r, -h / 2), V3.Right, -90 * open)).After(Placing.Moved(new(0, 0, -h / 2)))),
        };
    }

    public static IReadOnlyList<(SolidMesh Mesh, Placing At)> Cone(double r, double h, double open)
    {
        double half = Math.Atan2(r, h) * 180 / Math.PI;
        var whole = Placing.Turned(V3.Right, -(90 - half) * open);
        return new[] { (Fan(r, h, open), whole), (Disc(r), whole.After(About(new(0, -r, -h / 2), V3.Right, -(90 + half) * open)).After(Placing.Moved(new(0, 0, -h / 2)))) };
    }

    public static bool Can(SolidShape s) => SolidForms.BodyOf(s) is not null || s.Shape == SolidForm.Cylinder || s.Shape == SolidForm.Cone && SolidForms.SizeOf(s)[2] <= 0;

    public static SolidMaking Making(SolidShape s, SolidStage stage, SolidMaterial material, string name)
    {
        var size = SolidForms.SizeOf(s);
        var mesh = SolidForms.MeshOf(s, false);
        var net = SolidForms.BodyOf(s) is { } body ? new SolidNet(body, stage.Tall) : null;
        var open = new NumberTrack(0);
        bool Opens(SolidStep step) => (step.Unfold ?? new()).Any(x => SolidMaking.Is(x, name, s));
        bool Folds(SolidStep step) => (step.Fold ?? new()).Any(x => SolidMaking.Is(x, name, s));
        var faces = net?.Body.Faces.Select((f, k) => SolidShapes.Sheet($"side {k} of {mesh.Key}", f.Select(c => net.Body.Corners[c]).ToList())).ToList();
        SolidPart Part(SolidMesh m, Placing at) => new(m, at) { Color = ("own", "own", 1), Material = material, Opacity = 1 - Math.Clamp(s.Clear ?? 0, 0, 0.95), Lines = stage.LinesOf(s.Edges) > 0 ? 1 : 0.6, Hidden = s.Hidden };
        double Far(double t) => Math.Round(open.At(t), 3);
        return new SolidMaking
        {
            Alive = true,
            Local = t => new((net is not null ? faces!.Select((f, k) => Part(f, net.Of(k, Far(t)))) : (s.Shape == SolidForm.Cylinder ? Cylinder(size[0], size[1], Far(t)) : Cone(size[0], size[1], Far(t))).Select(p => Part(p.Mesh, p.At))).ToList(), Array.Empty<SolidLine>()),
            Spot = (words, t) =>
            {
                V3 at = SolidSpots.On(mesh, words);
                if (net is null || words.Contains("middle", StringComparison.OrdinalIgnoreCase)) return at;
                // The face it lies on takes it along.
                int face = Enumerable.Range(0, net.Body.Faces.Count).MaxBy(k => net.Body.Facing(k).Dot(at - net.Body.Middle(k)) + (words.Contains("bottom", StringComparison.OrdinalIgnoreCase) && k == 0 ? 1e-6 : 0));
                return net.Of(face, Far(t)).Of(at);
            },
            Takes = (_, step) => Opens(step) || Folds(step) ? step.Seconds ?? 2.6 : 0,
            Do = (_, step, t, _, ease) => { if (Opens(step)) open.Set(t, 1, step.Seconds ?? 2.6, ease); if (Folds(step)) open.Set(t, 0, step.Seconds ?? 2.6, ease); },
        };
    }
}
