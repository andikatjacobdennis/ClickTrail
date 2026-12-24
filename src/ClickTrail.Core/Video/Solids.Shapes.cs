namespace ClickTrail.Core.Video;

/// <summary>A line along which a shape is measured: where its words stand, which way is outside, how long it is, and the lines themselves.</summary>
internal sealed record SolidMeasured(V3 At, V3? Away, double Long, IReadOnlyList<SolidLine> Lines);

/// <summary>The lines that measure a shape: its height, its radius, the slant of a cone.</summary>
internal static class SolidMeasures
{
    public static IReadOnlyList<string> Names(SolidShape s) => new[] { "height", "width", "depth", "side", "edge", "radius", "diameter", "slant" }.Where(n => Of(s, n) is not null).ToList();

    /// <summary>The same shape, half see-through and with the edges at its back.</summary>
    public static SolidShape SeenThrough(SolidShape s) => new()
    {
        Name = s.Name, Shape = s.Shape, Size = s.Size, Sides = s.Sides, At = s.At, Turn = s.Turn, Color = s.Color, Material = s.Material, Clear = 0.5, Shine = s.Shine, Rough = s.Rough, Edges = s.Edges, Hidden = true, Label = s.Label, Cut = s.Cut, Inside = s.Inside,
        File = s.File, Up = s.Up, Text = s.Text, Font = s.Font, Letters = s.Letters, Bevel = s.Bevel, Texture = s.Texture, Glow = s.Glow, Ripples = s.Ripples, Shader = s.Shader,
    };

    public static SolidMeasured? Of(SolidShape s, string what)
    {
        var m = SolidForms.SizeOf(s);
        // Out to the side by so much, with a short stroke across at each end.
        SolidMeasured Beside(V3 a, V3 b, V3 out_, double off)
        {
            V3 by = out_ * off, across = out_ * (off * 0.34);
            return new((a + b) / 2 + by, out_, (b - a).Length, new[]
            {
                new SolidLine(new[] { a + by, b + by }, "ink", 2.6), new SolidLine(new[] { a + by - across, a + by + across }, "ink", 2.6), new SolidLine(new[] { b + by - across, b + by + across }, "ink", 2.6),
            });
        }
        SolidMeasured Straight(V3 a, V3 b, V3 away) => new((a + b) / 2, away, (b - a).Length, new[] { new SolidLine(new[] { a, b }, "ink", 3) { Hidden = true } });
        (double W, double D, double H)? box = s.Shape switch
        {
            SolidForm.Cube => (m[0], m[0], m[0]),
            SolidForm.Box or SolidForm.Server or SolidForm.Rack or SolidForm.Building => (m[0], m[1], m[2]),
            SolidForm.Plane => (m[0], m[1], 0),
            SolidForm.Model or SolidForm.Text => SolidWholes.Of(s, 1, out _)?.Size is { } whole ? (whole.X, whole.Y, whole.Z) : null,
            _ => null,
        };
        if (box is { } q)
        {
            double off = Math.Max(q.W, Math.Max(q.D, q.H)) * 0.075;
            switch (what.ToLowerInvariant())
            {
                case "height" when q.H > 0: return Beside(new(-q.W / 2, -q.D / 2, -q.H / 2), new(-q.W / 2, -q.D / 2, q.H / 2), -V3.Right, off);
                case "width": case "side" when s.Shape == SolidForm.Cube: case "edge" when s.Shape == SolidForm.Cube:
                    return Beside(new(-q.W / 2, -q.D / 2, -q.H / 2), new(q.W / 2, -q.D / 2, -q.H / 2), -V3.Away, off);
                case "depth": return Beside(new(q.W / 2, -q.D / 2, -q.H / 2), new(q.W / 2, q.D / 2, -q.H / 2), V3.Right, off);
                default: return null;
            }
        }
        double r = m[0], h = m.Length > 1 ? m[1] : 0;
        string w = what.ToLowerInvariant();
        switch (s.Shape)
        {
            case SolidForm.Cylinder or SolidForm.Disk:
                if (w == "height") return Beside(new(-r, 0, -h / 2), new(-r, 0, h / 2), -V3.Right, Math.Max(r, h) * 0.09);
                if (w == "radius") return Straight(new(0, 0, h / 2), new(r, 0, h / 2), V3.Up);
                return w == "diameter" ? Straight(new(-r, 0, h / 2), new(r, 0, h / 2), V3.Up) : null;
            case SolidForm.Cone:
                if (w == "height") return Straight(new(0, 0, -h / 2), new(0, 0, h / 2), -V3.Right);
                if (w == "radius") return Straight(new(0, 0, -h / 2), new(r, 0, -h / 2), -V3.Up);
                if (w == "diameter") return Straight(new(-r, 0, -h / 2), new(r, 0, -h / 2), -V3.Up);
                return w == "slant" ? Straight(new(r, 0, -h / 2), new(m[2], 0, h / 2), new V3(h, 0, r).Unit) : null;
            case SolidForm.Tube:
                h = m[2];
                if (w == "height") return Beside(new(-r, 0, -h / 2), new(-r, 0, h / 2), -V3.Right, Math.Max(r, h) * 0.09);
                return w == "radius" ? Straight(new(0, 0, h / 2), new(r, 0, h / 2), V3.Up) : null;
            case SolidForm.Sphere:
                return w == "radius" ? Straight(V3.Zero, new(r, 0, 0), V3.Up) : w == "diameter" ? Straight(new(-r, 0, 0), new(r, 0, 0), V3.Up) : null;
            case SolidForm.HalfBall:
                return w == "radius" ? Straight(new(0, 0, -r / 2), new(r, 0, -r / 2), -V3.Up) : null;
            case SolidForm.Torus:
                return w == "radius" ? Straight(V3.Zero, new(r, 0, 0), V3.Up) : null;
            case SolidForm.Prism or SolidForm.Pyramid:
            {
                var corners = SolidBody.Polygon(SolidForms.SidesOf(s), r);
                var front = Enumerable.Range(0, corners.Count).Select(k => (A: corners[k], B: corners[(k + 1) % corners.Count])).MinBy(e => e.A.Y + e.B.Y);
                double y = (front.A.Y + front.B.Y) / 2, left = corners.Min(c => c.X), off = Math.Max(r, h) * 0.085;
                V3 a = new(Math.Min(front.A.X, front.B.X), y, -h / 2), b = new(Math.Max(front.A.X, front.B.X), y, -h / 2);
                if (w is "side" or "edge") return Beside(a, b, -V3.Away, off);
                if (w == "height") return s.Shape == SolidForm.Pyramid ? Straight(new(0, 0, -h / 2), new(0, 0, h / 2), -V3.Right) : Beside(new(left, y, -h / 2), new(left, y, h / 2), -V3.Right, off);
                return w == "slant" && s.Shape == SolidForm.Pyramid ? Straight((a + b) / 2, new(0, 0, h / 2), new V3(1, -1, 0).Unit) : null;
            }
            case SolidForm.Tetrahedron or SolidForm.Octahedron or SolidForm.Dodecahedron or SolidForm.Icosahedron when w is "edge" or "side":
            {
                var body = SolidForms.BodyOf(s)!;
                var (ia, ib, _, _) = body.Edges.MinBy(e => (body.Corners[e.A] + body.Corners[e.B]).Dot(new V3(0.3, 1, 0.5)));
                V3 a = body.Corners[ia], b = body.Corners[ib];
                return Straight(a, b, (a + b).Unit);
            }
            case SolidForm.Arrow when w is "length" or "width":
                return Beside(new(-r / 2, 0, 0), new(r / 2, 0, 0), -V3.Up, r * 0.09);
            default: return null;
        }
    }
}

/// <summary>Shapes that stand on the ground or hang in the air, and the connections between them.</summary>
internal sealed class SolidShapesView : SolidView
{
    private readonly List<(SolidShape Shape, SolidThing Thing)> _all = new();
    private readonly Dictionary<string, (SolidThing A, SolidThing B, bool Back)> _ways = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Its name, for the steps: as given, or what it is ("cube 2"); its label names it too.</summary>
    public static IReadOnlyList<string> NamesOf(IReadOnlyList<SolidShape> shapes)
    {
        var made = new List<string>();
        foreach (var s in shapes)
        {
            string name = s.Name ?? (s.Shape == SolidForm.Model && !string.IsNullOrWhiteSpace(s.File) ? Path.GetFileNameWithoutExtension(s.File) : SolidForms.Called(s.Shape)), one = name;
            for (int k = 2; made.Contains(one, StringComparer.OrdinalIgnoreCase); k++) one = $"{name} {k}";
            made.Add(one);
        }
        return made;
    }

    public override void Build(SolidStage stage)
    {
        var shapes = stage.Solid.Shapes;
        var names = NamesOf(shapes);
        var places = Row(stage, shapes, out bool row);
        if (row && shapes.Count(s => s.Shape != SolidForm.Point) > 1) stage.View = (0, stage.Tall && shapes.Count > 2 ? Steep : 21);
        int colours = 0;
        for (int i = 0; i < shapes.Count; i++)
        {
            var s = shapes[i];
            // Measured inside: it is seen through, so that the line in it can be followed.
            if (s.Clear is null && stage.Solid.Labels.Any(l => l.Of is { } of && (l.On?.Words ?? names[0]) is var on && (on.Equals(names[i], StringComparison.OrdinalIgnoreCase) || on.Equals(s.Label, StringComparison.OrdinalIgnoreCase)) && SolidMeasures.Of(s, of) is { Lines: [{ Hidden: true }] }))
                s = SolidMeasures.SeenThrough(s);
            var material = SolidMaterial.Named(s.Material ?? stage.Solid.Material) ?? SolidMaterial.Plain;
            if (SolidWholes.Is(s.Shape) && s.Material is null && stage.Solid.Material is { } common && (s = SolidMeasures.SeenThrough(shapes[i])) is { } like) (like.Material, like.Clear, like.Hidden) = (common, shapes[i].Clear, shapes[i].Hidden);
            material = SolidDresses.Changed(material, s);
            string colour = s.Shape == SolidForm.Model ? s.Color ?? (s.Material is null ? "own" : material.Color ?? "own") : s.Color ?? (s.Texture?.File is not null ? "#FFFFFF" : null) ?? material.Color ?? (s.Shape == SolidForm.Point ? stage.LabelInk : Usual(s.Shape) ?? $"c{colours++ % 8 + 1}");
            bool stands = s.At is not { Count: 3 } && s.Shape != SolidForm.Point;
            var make = SolidMaking.Of(s, stage, material, names[i]);
            var soft = SolidSoft.For(s, make.Local, stage);
            var thing = new SolidThing
            {
                Lives = soft is not null,
                Name = names[i], Said = SolidForms.Called(s.Shape), Local = soft is null ? make.Local : soft.Local, Alive = make.Alive || soft is not null, Stands = stands, Level = stage.Level, Spot = soft is null ? make.Spot : soft.Spots(make.Spot), Reach = soft is null ? make.Reach : soft.Reach(make.Reach), Lowest = make.Lowest ?? (soft is null ? null : soft.Lowest), Holds = make.Whole, Grows = !SolidWholes.OneByOne(s),
                First = SolidStage.Turned(s.Turn is { Count: > 0 } turn ? turn : new List<double> { row && shapes.Count > 1 && SolidForms.BodyOf(s) is not null ? -28 : 0 }),
                Colour = new WordTrack(colour),
            };
            (thing.X.First, thing.Y.First, thing.Z.First) = (places[i].X, places[i].Y, stands ? 0 : places[i].Z);
            if (soft is not null) soft.Thing = thing;
            stage.Things.Add(thing);
            stage.Measures[thing] = s;
            if (s.Label is { Length: > 0 } also) stage.Groups.TryAdd(also, new() { thing });
            _all.Add((s, thing));
            if (s.Label is { Length: > 0 } label)
                stage.Tags.Add(new SolidTag
                {
                    Name = label, Text = label, Thing = thing, Side = "near", Ink = stage.LabelInk, Inside = s.Shape == SolidForm.Point, Over = s.Shape != SolidForm.Point,
                    Place = t => thing.At(t).Of(thing.Spot(s.Shape == SolidForm.Point ? "middle" : "top", t) ?? V3.Zero),
                    Middle = s.Shape == SolidForm.Point ? _ => stage.Middle : t => thing.At(t).At,
                });
            make.Build(stage, thing);
            _makes.Add(make);
        }
        // Some hang in the air: the ground lies under the lowest of them.
        if (_all.Count > 0 && _all.All(a => !a.Thing.Stands && a.Shape.Soft is not > 0) && stage.Level == 0 && stage.Solid.Characters.Count == 0)
            stage.Level = _all.SelectMany(a => a.Thing.Room(0)).Min(p => p.Z) - 0.25 * Math.Max(0.5, _all.Max(a => a.Thing.Room(0).Max(p => p.Z)) - _all.SelectMany(a => a.Thing.Room(0)).Min(p => p.Z));
        foreach (var (tie, k) in stage.Solid.Links.Select((l, k) => (l, k))) Tie(stage, tie, $"link {k + 1}: ");
    }

    private readonly List<SolidMaking> _makes = new();
    /// <summary>From how high several rows are seen.</summary>
    private const double Steep = 38;

    /// <summary>The colour some blocks have when none is given.</summary>
    private static string? Usual(SolidForm form) => form switch { SolidForm.Cloud => "#E8F0FA", SolidForm.Rack or SolidForm.Server => "#4B5A70", SolidForm.Building => "#C9D3E0", _ => null };

    /// <summary>Where they stand when it is not said: side by side; in an upright frame at most two in a row.</summary>
    private static IReadOnlyList<V3> Row(SolidStage stage, IReadOnlyList<SolidShape> shapes, out bool row)
    {
        row = shapes.Count > 0 && shapes.All(s => s.At is not { Count: > 1 });
        var made = shapes.Select(s => s.At switch { { Count: 2 } p => new V3(p[0], p[1], 0), { Count: 3 } p => new V3(p[0], p[1], p[2]), _ => V3.Zero }).ToArray();
        var free = Enumerable.Range(0, shapes.Count).Where(i => shapes[i].At is not { Count: > 1 }).ToList();
        if (free.Count == 0) return made;
        (double W, double D) Of(int i)
        {
            var mesh = SolidForms.MeshOf(shapes[i], false);
            double k = SolidForms.Scaled(shapes[i]);
            var turn = SolidStage.Turned(shapes[i].Turn is { Count: > 0 } t ? t : new List<double> { free.Count > 1 && SolidForms.BodyOf(shapes[i]) is not null ? -28 : 0 });
            var points = Hulls.Of(mesh).Select(p => turn.Of(p * k)).ToList();
            return (points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
        }
        var sizes = free.ToDictionary(i => i, Of);
        int across = stage.Tall && free.Count > 2 ? 2 : free.Count;
        // In more than one row the front ones must not stand before the back ones (and their names).
        double tallest = free.Max(i => Hulls.Of(SolidForms.MeshOf(shapes[i], false)).Max(p => p.Z) * 2 * SolidForms.Scaled(shapes[i]));
        double gap = Math.Max(0.35, sizes.Values.Average(s => s.W) * (free.Count > 4 ? 0.32 : 0.45)), deep = sizes.Values.Max(s => s.D) * 1.05 + tallest * 1.25 / Math.Tan(Steep * Math.PI / 180);
        int rows = (free.Count + across - 1) / across;
        // Given places keep theirs: the row stands in front of them.
        double front = shapes.Count == free.Count ? 0 : made.Min(p => p.Y) - deep;
        for (int r = 0; r < rows; r++)
        {
            var line = free.Skip(r * across).Take(across).ToList();
            double x = -(line.Sum(i => sizes[i].W) + gap * (line.Count - 1)) / 2;
            foreach (int i in line) { made[i] = new(x + sizes[i].W / 2, front + ((rows - 1) / 2.0 - r) * deep, 0); x += sizes[i].W + gap; }
        }
        return made;
    }

    // ------------------------------------------------------------------ connections

    private void Tie(SolidStage stage, SolidTie tie, string where)
    {
        if (stage.One(tie.From, where) is not { } a || stage.One(tie.To, where) is not { } b) return;
        string pair = $"{tie.From}-{tie.To}", name = tie.Name ?? tie.Label ?? pair;
        double thick = Math.Clamp(_all.Average(x => (Hulls.Of(SolidForms.MeshOf(x.Shape, false)).Max(p => p.Length)) * SolidForms.Scaled(x.Shape)) * 0.022, 0.012, 0.2);
        string heads = tie.Heads ?? "to", colour = tie.Color ?? "soft";
        var thing = new SolidThing
        {
            Name = name, Said = "link", Alive = true, Counts = false,
            Local = t =>
            {
                var (from, to) = Ends(a, b, t);
                double far = (to - from).Length, head = Math.Min(thick * 7, far * 0.35);
                if (far < thick) return SolidLocal.Nothing;
                V3 way = (to - from) / far;
                double start = heads == "both" ? head * 0.9 : 0, end = heads is "to" or "both" ? head * 0.9 : 0;
                var parts = new List<SolidPart> { Stick(from + way * start, to - way * end, thick) with { Color = ("own", "own", 1), Lines = 0 } };
                if (end > 0) parts.Add(Tip(to, way, head) with { Color = ("own", "own", 1), Lines = 0 });
                if (start > 0) parts.Add(Tip(from, -way, head) with { Color = ("own", "own", 1), Lines = 0 });
                return new(parts, Array.Empty<SolidLine>());
            },
            Colour = new WordTrack(colour),
            Spot = (_, t) => { var (from, to) = Ends(a, b, t); return (from + to) / 2; },
        };
        stage.Things.Add(thing);
        _ways[name] = _ways[pair] = (a, b, false);
        _ways[$"{tie.To}-{tie.From}"] = (a, b, true);
        if (tie.Name is not null || tie.Label is not null) stage.Groups.TryAdd(pair, new() { thing });
        if (tie.Label is { Length: > 0 } label)
            stage.Tags.Add(new SolidTag { Name = label, Text = label, Thing = thing, Side = "near", Ink = stage.LabelInk, Size = 27, Inside = true, Place = t => { var (from, to) = Ends(a, b, t); return (from + to) / 2; }, Middle = t => { var (from, to) = Ends(a, b, t); return (from + to) / 2 - V3.Up; } });
    }

    /// <summary>Where a connection leaves the one shape and reaches the other.</summary>
    private static (V3 From, V3 To) Ends(SolidThing a, SolidThing b, double t)
    {
        V3 from = SolidStage.MiddleOf(a, t), to = SolidStage.MiddleOf(b, t), way = to - from;
        double Out(SolidThing x, V3 at, V3 along)
        {
            var place = x.At(t);
            double most = 0;
            foreach (var p in x.Local(t).Parts)
            {
                var back = place.After(p.At).Back;
                if (p.Mesh.Hit(back.Of(at), back.Along(along)) is { } share && share < 1) most = Math.Max(most, share);
            }
            return most;
        }
        double first = Out(a, from, way), last = Out(b, to, -way), rest = 0.05 / Math.Max(0.05, way.Length);
        return first + last + rest * 2 >= 1 ? (from, from) : (from + way * (first + rest), to - way * (last + rest));
    }

    /// <summary>A round stick from one place to another.</summary>
    public static SolidPart Stick(V3 a, V3 b, double r, int round = 24)
    {
        var way = b - a;
        return new(SolidShapes.Stick(round), (Placing.Pointing(way) with { At = (a + b) / 2 }).After(Placing.Sized(r, r, Math.Max(1e-6, way.Length))));
    }

    /// <summary>An arrow's head whose tip is there.</summary>
    public static SolidPart Tip(V3 tip, V3 way, double size) =>
        new(SolidShapes.Head(), (Placing.Pointing(way) with { At = tip - way.Unit * size }).After(Placing.Sized(size * 0.42, size * 0.42, size)));

    // ------------------------------------------------------------------ steps

    public override double Takes(SolidStage stage, SolidStep step) => _makes.Select(m => m.Takes(stage, step)).DefaultIfEmpty(0).Max();

    public override void Do(SolidStage stage, SolidStep step, double t, double seconds, Ease ease)
    {
        foreach (var m in _makes) m.Do(stage, step, t, seconds, ease);
        double at = t;
        foreach (var name in step.Send ?? new())
        {
            if (!_ways.TryGetValue(name.Trim(), out var way) && !_ways.TryGetValue(name.Replace(" -> ", "-", StringComparison.Ordinal).Replace(" to ", "-", StringComparison.Ordinal).Trim(), out way))
            {
                stage.Wrong.Add($"step {stage.Times.ToList().IndexOf(t) + 1}: there is no link \"{name}\" to send along{(_ways.Count > 0 ? $": use {SolidStage.Few(_ways.Keys)}" : ": add one to \"links\"")}.");
                continue;
            }
            double begins = at, takes = step.Seconds ?? 1.4;
            var ball = new SolidThing
            {
                Name = "", Quiets = false, Counts = false, Alive = true, Colour = new WordTrack("accent"),
                Local = now =>
                {
                    var (from, to) = Ends(way.A, way.B, now);
                    double share = Ease.Smooth.At(Math.Clamp((now - begins) / takes, 0, 1)), size = Math.Max(0.02, stage.Wide * 0.028);
                    return new(new[] { new SolidPart(SolidShapes.Ball(), Placing.Moved(way.Back ? to.To(from, share) : from.To(to, share)).After(Placing.Sized(size, size, size))) { Color = ("own", "own", 1), Lines = 0 } }, Array.Empty<SolidLine>());
                },
            };
            ball.Later();
            ball.Show(begins, 0.15);
            ball.Hide(begins + takes, 0.15);
            stage.Things.Add(ball);
            at += takes * 0.5;
        }
    }
}

/// <summary>How one shape is made at each moment: whole, cut open, unfolded, or a block of several parts.</summary>
internal class SolidMaking
{
    public required Func<double, SolidLocal> Local { get; init; }
    public required Func<string, double, V3?> Spot { get; init; }
    public Func<double, IEnumerable<V3>>? Reach { get; init; }
    public Func<double, Placing, double>? Lowest { get; init; }
    public SolidWhole? Whole { get; init; }
    public bool Alive { get; init; }
    public Action<SolidStage, SolidThing> Build { get; init; } = (_, _) => { };
    public Func<SolidStage, SolidStep, double> Takes { get; init; } = (_, _) => 0;
    public Action<SolidStage, SolidStep, double, double, Ease> Do { get; init; } = (_, _, _, _, _) => { };

    /// <summary>A step's name means this shape: its own name, or what is written at it.</summary>
    public static bool Is(string given, string name, SolidShape s) => given.Trim() is var g && (g.Equals(name, StringComparison.OrdinalIgnoreCase) || g.Equals(s.Label, StringComparison.OrdinalIgnoreCase) || g.Equals("all", StringComparison.OrdinalIgnoreCase));

    public static SolidMaking Of(SolidShape s, SolidStage stage, SolidMaterial material, string name)
    {
        if (SolidWholes.Is(s.Shape)) return SolidWholes.Making(s, stage, name);
        var made = Bare(s, stage, material, name);
        if (SolidDresses.Of(s, material) is not { } dress) return made;
        // The shape's own surface is dressed; what has a colour of its own (a layer inside, a window) stays as it is.
        double k = SolidForms.Scaled(s);
        SolidLocal? last = null, now = null;
        SolidLocal Local(double t)
        {
            var local = made.Local(t);
            if (ReferenceEquals(local, last)) return now!;
            now = new(local.Parts.Select(p => p.Color.To != "own" ? p : p with { Dress = dress, Mesh = SolidDresses.Laid(p.Mesh, s, k) }).ToList(), local.Lines);
            last = local;
            return now;
        }
        return new SolidMaking { Local = Local, Spot = made.Spot, Reach = made.Reach, Alive = made.Alive, Build = made.Build, Takes = made.Takes, Do = made.Do };
    }

    private static SolidMaking Bare(SolidShape s, SolidStage stage, SolidMaterial material, string name)
    {
        bool Any(Func<SolidStep, IEnumerable<string>?> of) => stage.Solid.Steps.Any(x => of(x)?.Any(n => Is(n, name, s)) == true);
        bool opens = Any(x => x.Unfold) || Any(x => x.Fold), cut = s.Cut is not null || Any(x => x.Cut?.Keys) || Any(x => x.Close);
        if (opens && !SolidNet.Can(s)) stage.Wrong.Add($"a {SolidForms.Called(s.Shape)} has no flat net: \"unfold\" takes a cube, box, prism, pyramid, cylinder, a pointed cone, or one of the regular solids.");
        else if (opens) return SolidNet.Making(s, stage, material, name);
        if (cut && s.Shape is not (SolidForm.Plane or SolidForm.Point)) return SolidCuts.Making(s, stage, material, name);
        var room = SolidForms.MeshOf(s, stage.Soft);
        var mesh = SolidBlocks.Is(s.Shape) ? SolidBlocks.Of(s.Shape, SolidForms.SizeOf(s), stage.Soft) : room;
        double k = SolidForms.Scaled(s);
        var part = new SolidPart(mesh, Placing.Sized(k, k, k))
        {
            Color = ("own", "own", 1), Material = material, Opacity = 1 - Math.Clamp(s.Clear ?? 0, 0, 0.95), Lines = s.Shape == SolidForm.Point ? 0 : stage.LinesOf(s.Edges), Hidden = s.Hidden,
        };
        var local = new SolidLocal(new[] { part }, Array.Empty<SolidLine>());
        return new SolidMaking { Local = _ => local, Spot = (words, _) => part.At.Of(SolidSpots.On(room, words)) };
    }
}
