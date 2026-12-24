using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A piece of a model or of a word that can be named, lit and moved by itself.</summary>
internal sealed class SolidPiece
{
    public required string Name { get; init; }
    /// <summary>What it is made of, placed round the middle of the whole.</summary>
    public required IReadOnlyList<SolidPart> Parts { get; init; }
    public required V3 Low { get; init; }
    public required V3 High { get; init; }
    /// <summary>The points of it that stick out furthest.</summary>
    public required V3[] Points { get; init; }
    public V3 Middle => (Low + High) / 2;
}

/// <summary>What a model file or a word looks like before anything moves.</summary>
internal sealed record SolidWholeForm(IReadOnlyList<SolidPiece> Pieces, IReadOnlyDictionary<string, IReadOnlyList<int>> Groups, V3 Low, V3 High)
{
    public V3 Size => High - Low;
}

/// <summary>A shape of several parts with names: a model from a file, the letters of a word. Its parts move, are lit and come apart by themselves.</summary>
internal sealed class SolidWhole
{
    public SolidWhole(SolidWholeForm form) { Form = form; Things = new SolidThing?[form.Pieces.Count]; }

    public SolidWholeForm Form { get; }
    /// <summary>For each part the thing that steps mean by its name; null when it has none of its own.</summary>
    public SolidThing?[] Things { get; }
    /// <summary>How far its parts have come apart: 0 not at all, 1 so that each is seen by itself.</summary>
    public NumberTrack Apart { get; } = new(0);
    /// <summary>Its whole thing.</summary>
    public SolidThing Own { get; set; } = null!;

    /// <summary>Which way a part goes when all come apart, and how far.</summary>
    public V3 Outward(int k)
    {
        var p = Form.Pieces[k];
        double reach = Form.Size.Length / 2;
        V3 d = p.Middle - (Form.Low + Form.High) / 2;
        // One in the very middle stays; those a little beside it go their way all the same.
        return d.Length < reach * 0.04 ? V3.Zero : d * 0.95 + d.Unit * (reach * 0.16);
    }

    /// <summary>Where a part is at a moment, in the measures of the whole; the part itself stands round its own middle there.</summary>
    public Placing Where(int k, double t)
    {
        var p = Form.Pieces[k];
        V3 at = p.Middle + Outward(k) * Math.Max(0, Apart.At(t));
        if (Things[k] is not { } own) return Placing.Moved(at);
        double size = Math.Max(1e-4, own.Size.At(t) * own.Grown.At(t));
        return own.TurnedAt(t).After(Placing.Sized(size, size, size)) with { At = at + new V3(own.X.At(t), own.Y.At(t), own.Z.At(t)) };
    }

    /// <summary>All of it as it is at a moment.</summary>
    public SolidLocal At(double t)
    {
        var made = new List<SolidPart>();
        for (int k = 0; k < Form.Pieces.Count; k++)
        {
            var piece = Form.Pieces[k];
            var own = Things[k];
            double seen = Math.Clamp(own?.Seen.At(t) ?? 1, 0, 1);
            if (seen <= 0.004) continue;
            var where = Where(k, t).After(Placing.Moved(-piece.Middle));
            double lit = own is null ? 0 : Math.Clamp(own.Lit.At(t), 0, 1), quiet = own is null ? 0 : Math.Clamp(own.Quiet.At(t), 0, 1);
            var painted = own?.Colour?.At(t);
            foreach (var p in piece.Parts)
            {
                var one = p with { At = where.After(p.At), Opacity = p.Opacity * seen, Lit = lit, Quiet = p.Opacity < 0.6 ? quiet * 0.45 : quiet };
                if (own?.Dressed(p.Dress, t) is { } dress) one = one with { Dress = dress };
                if (painted is { } c && (c.From != "own" || c.To != "own"))
                {
                    string first = p.Color.To == "own" ? Own.Colour?.At(t).To ?? "c1" : p.Color.To;
                    one = one with { Color = (c.From == "own" ? first : c.From, c.To == "own" ? first : c.To, c.Share), Dress = SolidThing.Painted(one.Dress, "own", c) };
                }
                made.Add(one);
            }
        }
        return new(made, Array.Empty<SolidLine>());
    }

    /// <summary>The points it reaches to at a moment.</summary>
    public IEnumerable<V3> Reach(double t)
    {
        bool still = Apart.At(t) <= 0 && Things.All(x => x is null || x.Still && x.Grown.At(t) > 0.999);
        if (still) return _all ??= Few(Form.Pieces.SelectMany(p => p.Points));
        return Few(Enumerable.Range(0, Form.Pieces.Count).SelectMany(k => { var at = Where(k, t).After(Placing.Moved(-Form.Pieces[k].Middle)); return Form.Pieces[k].Points.Select(at.Of); }));
    }

    private V3[]? _all;
    private static V3[] Few(IEnumerable<V3> points) { var all = points.ToArray(); return all.Length <= 80 ? all : Hulls.Ways.Select(w => all.MaxBy(p => p.Dot(w))).Distinct().ToArray(); }

    /// <summary>How far below its middle it reaches when all of it is turned like this.</summary>
    public double Under(double t, Placing turned)
    {
        double low = double.NegativeInfinity;
        for (int k = 0; k < Form.Pieces.Count; k++)
        {
            var at = turned.After(Where(k, t)).After(Placing.Moved(-Form.Pieces[k].Middle));
            foreach (var p in Form.Pieces[k].Points) low = Math.Max(low, -(at.A.Z * p.X + at.B.Z * p.Y + at.C.Z * p.Z + at.At.Z));
        }
        return double.IsFinite(low) ? low : 0;
    }

    /// <summary>A place on it: where one comes upon it from the side that the words name.</summary>
    public static V3 Spot(IReadOnlyList<SolidPiece> pieces, V3 low, V3 high, string words)
    {
        V3 middle = (low + high) / 2, size = high - low;
        var box = SolidShapes.Box(Math.Max(1e-6, size.X), Math.Max(1e-6, size.Y), Math.Max(1e-6, size.Z));
        V3 on = SolidSpots.On(box, words);
        if (on.Length < 1e-9 || words.Contains("middle", StringComparison.OrdinalIgnoreCase) || words.Contains("cent", StringComparison.OrdinalIgnoreCase)) return middle + on;
        if (words.Contains("corner", StringComparison.OrdinalIgnoreCase) || words.Contains("edge", StringComparison.OrdinalIgnoreCase) || words.Contains("rim", StringComparison.OrdinalIgnoreCase) || words.Contains("apex", StringComparison.OrdinalIgnoreCase))
            return pieces.SelectMany(p => p.Points).DefaultIfEmpty(middle + on).MaxBy(p => (p - middle).Dot(on.Unit));
        V3 from = middle + on.Unit * (size.Length + on.Length), along = -on.Unit;
        double? best = null;
        foreach (var p in pieces.SelectMany(p => p.Parts))
        {
            var back = p.At.Back;
            if (p.Mesh.Hit(back.Of(from), back.Along(along)) is { } far && (best is null || far < best)) best = far;
        }
        // Into an opening (a cup, a pipe) one would come too far: then the middle of the opening is meant.
        double open = (from - (middle + on)).Length + (high - low).Length * 0.14;
        return best is { } there && there < open ? from + along * there : middle + on;
    }
}

/// <summary>Models from files and words in 3D, made into wholes.</summary>
internal static class SolidWholes
{
    public static bool Is(SolidForm form) => form is SolidForm.Model or SolidForm.Text;

    private static readonly Dictionary<string, SolidWholeForm> Known = new();

    /// <summary>What a shape is made of; null (and why) when there is nothing to show.</summary>
    public static SolidWholeForm? Of(SolidShape s, double lines, out string? wrong)
    {
        wrong = null;
        string look = string.Create(CultureInfo.InvariantCulture, $"{s.Color}|{s.Material}|{s.Clear}|{s.Shine}|{s.Rough}|{s.Hidden}|{lines}|{string.Join(",", SolidForms.SizeOf(s))}|{SolidDresses.KeyOf(s)}");
        string key;
        if (s.Shape == SolidForm.Text)
        {
            if (string.IsNullOrWhiteSpace(s.Text)) { wrong = "\"text\" says which words are to be shapes."; return null; }
            key = $"text|{s.Text}|{s.Font}|{s.Bevel}|{SolidLetters.Outlines is not null}|{look}";
            lock (Known) if (Known.TryGetValue(key, out var kept)) return kept;
            return Keep(key, SolidLetters.Of(s, lines));
        }
        if (string.IsNullOrWhiteSpace(s.File)) { wrong = "a model needs its \"file\": OBJ, STL, PLY, GLTF or GLB."; return null; }
        if (SolidModels.Open(s.File, s.Up, out wrong) is not { } model) return null;
        key = $"{model.Parts[0].Pieces[0].Mesh.Key}|{look}";
        lock (Known) if (Known.TryGetValue(key, out var made)) return made;
        double k = SolidForms.SizeOf(s)[0] / Math.Max(1e-12, model.Longest);
        int many = Math.Clamp(9000 / Math.Max(1, model.Parts.Count), 40, 600);
        var pieces = model.Parts.Select(part =>
        {
            var parts = part.Pieces.Select(p => PartOf(s, p, k, lines)).ToList();
            return new SolidPiece { Name = part.Name, Parts = parts, Low = part.Low * k, High = part.High * k, Points = Points(part.Pieces.Select(p => p.Mesh), k, many) };
        }).ToList();
        return Keep(key, new SolidWholeForm(pieces, model.Groups, model.Low * k, model.High * k));
    }

    private static SolidWholeForm Keep(string key, SolidWholeForm made) { lock (Known) { if (Known.Count > 24) Known.Clear(); return Known[key] = made; } }

    private static V3[] Points(IEnumerable<SolidMesh> meshes, double k, int many)
    {
        var all = meshes.SelectMany(m => m.Corners).ToArray();
        if (all.Length > many)
        {
            var found = new HashSet<V3>();
            for (int w = 0; w < many; w++)
            {
                double z = 1 - (w + 0.5) * 2 / many, r = Math.Sqrt(1 - z * z), a = w * 2.399963229728653;
                V3 way = new(r * Math.Cos(a), r * Math.Sin(a), z), best = all[0];
                double most = double.NegativeInfinity;
                foreach (var p in all) if (p.Dot(way) is var far && far > most) (most, best) = (far, p);
                found.Add(best);
            }
            all = found.ToArray();
        }
        return all.Select(p => p * k).ToArray();
    }

    /// <summary>One piece of a model as the painter takes it: with the file's materials, or with those that are given.</summary>
    internal static SolidPart PartOf(SolidShape s, SolidModelPiece p, double k, double lines)
    {
        var m = p.Material;
        var given = SolidMaterial.Named(s.Material);
        var material = given ?? new SolidMaterial(m.Glass ? "glass" : "plain", Math.Clamp(m.Rough, 0.03, 1), Math.Clamp(m.Metal, 0, 1), Math.Clamp(m.Coat, 0, 1), m.Glass ? 0.92 : 0);
        material = SolidDresses.Changed(material, s);
        bool own = s.Color is not null || given?.Color is not null;
        var dress = SolidDresses.Of(s, material);
        var mesh = SolidDresses.Laid(p.Mesh, s, k);
        if (dress is null && (m.Pictures.Any() || Shines(m)))
            dress = new SolidDress
            {
                Picture = own ? null : m.Picture, ColorA = own || m.Picture is null ? "own" : m.Color, Normal = m.Normal, Bump = m.Bump, Strength = m.Strength, RoughMetal = given is null ? m.RoughMetal : null,
                Holes = own ? 0 : m.Holes, Glow = m.GlowPicture is not null && !Shines(m) ? "#FFFFFF" : m.Glow, GlowPicture = m.GlowPicture, GlowStrength = Shines(m) ? m.GlowStrength : 0,
            };
        return new SolidPart(mesh, Placing.Sized(k, k, k))
        {
            Color = own ? ("own", "own", 1) : (m.Color, m.Color, 1), Material = material, Opacity = Math.Clamp(m.Holes < 0 && m.Picture is not null ? 1 : m.Opacity, 0.05, 1) * (1 - Math.Clamp(s.Clear ?? 0, 0, 0.95)), Lines = lines, Hidden = s.Hidden, Even = m.Even ? 0.9 : 0, Dress = dress,
        };
        static bool Shines(SolidModelMaterial m) => m.Glow != "#000000" && m.GlowStrength > 0;
    }

    /// <summary>A box as large as it is: enough to give it its place among others.</summary>
    public static SolidMesh Room(SolidShape s)
    {
        var size = Of(s, 1, out _)?.Size ?? new V3(2, 2, 2);
        return SolidShapes.Box(Math.Max(1e-3, size.X), Math.Max(1e-3, size.Y), Math.Max(1e-3, size.Z));
    }

    public static bool OneByOne(SolidShape s) => s.Shape == SolidForm.Text && s.Letters?.Trim().ToLowerInvariant() is "one by one" or "one-by-one";

    public static SolidMaking Making(SolidShape s, SolidStage stage, string name)
    {
        double lines = stage.LinesOf(s.Edges);
        if (Of(s, lines, out var wrong) is not { } form)
        {
            stage.Wrong.Add(wrong!);
            return new SolidMaking { Local = _ => SolidLocal.Nothing, Spot = (_, _) => V3.Zero };
        }
        var whole = new SolidWhole(form);
        // Something inside of it moves when a step says so of one of its parts, or takes it apart.
        var inner = form.Pieces.Select(p => p.Name).Concat(form.Groups.Keys).SelectMany(n => new[] { n, $"{name} {n}", Spaced(n), $"{name} {Spaced(n)}" }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Inner(IEnumerable<string>? names) => names?.Any(n => inner.Contains(n.Trim())) == true;
        bool alive = OneByOne(s) || stage.Solid.Steps.Any(x => x.Explode is not null || Inner(x.Move?.Keys) || Inner(x.Shift?.Keys) || Inner(x.Turn?.Keys) || Inner(x.Spin?.Keys) || Inner(x.Scale?.Keys) || Inner(x.Show) || Inner(x.Hide));
        SolidLocal? still = null;
        bool Changes() => alive || stage.Solid.Steps.Any(x => x.Lit is not null || x.Paint is not null || x.Set is not null);
        bool changes = Changes();
        return new SolidMaking
        {
            Whole = whole, Alive = alive, Local = t => changes ? whole.At(t) : still ??= whole.At(0), Reach = whole.Reach, Lowest = whole.Under,
            Spot = (words, _) => SolidWhole.Spot(form.Pieces, form.Low, form.High, words),
            Build = (on, thing) => Parts(on, thing, whole, name, s),
            Do = (on, step, t, _, _) => { if (OneByOne(s) && (step.Show ?? new()).Any(n => SolidMaking.Is(n, name, s))) Letters(on, whole, t); },
        };
    }

    private static string Spaced(string name) => name.Replace('_', ' ').Replace('.', ' ').Trim();

    private static void Parts(SolidStage stage, SolidThing thing, SolidWhole whole, string name, SolidShape s)
    {
        whole.Own = thing;
        var pieces = whole.Form.Pieces;
        if (pieces.Count > 1)
            for (int i = 0; i < pieces.Count; i++)
            {
                int k = i;
                var piece = pieces[k];
                var round = piece.Parts.Select(p => p with { At = Placing.Moved(-piece.Middle).After(p.At) }).ToList();
                var local = new SolidLocal(round, Array.Empty<SolidLine>());
                var part = new SolidThing
                {
                    // One that is called like the whole thing is asked for as a part.
                    Name = piece.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ? piece.Name + " part" : piece.Name, Said = "part", Whole = thing, Counts = false, Local = _ => local,
                    Placed = t => thing.At(t).After(whole.Where(k, t)), Spot = (words, _) => SolidWhole.Spot(new[] { piece }, piece.Low, piece.High, words) - piece.Middle,
                };
                whole.Things[k] = part;
                stage.Things.Add(part);
                stage.Groups.TryAdd($"{name} {piece.Name}", new() { part });
                if (Spaced(piece.Name) is var spaced && spaced != piece.Name) { stage.Groups.TryAdd(spaced, new() { part }); stage.Groups.TryAdd($"{name} {spaced}", new() { part }); }
            }
        foreach (var (group, parts) in whole.Form.Groups)
        {
            var those = parts.Select(k => whole.Things[k]).OfType<SolidThing>().ToList();
            if (those.Count == 0) continue;
            stage.Groups.TryAdd(group, those);
            stage.Groups.TryAdd($"{name} {group}", those);
            stage.Groups.TryAdd(Spaced(group), those);
        }
        if (!OneByOne(s)) return;
        foreach (var letter in whole.Things) letter?.Later();
        // Without a step that shows it, the letters come at the beginning.
        if (!stage.Solid.Steps.Any(x => (x.Show ?? new()).Any(n => SolidMaking.Is(n, name, s)))) Letters(stage, whole, 0.25);
    }

    /// <summary>One letter after another comes in; many of them come more quickly.</summary>
    private static void Letters(SolidStage stage, SolidWhole whole, double from)
    {
        var all = whole.Things.OfType<SolidThing>().ToList();
        double each = Math.Min(0.14, 2.4 / Math.Max(1, all.Count));
        for (int k = 0; k < all.Count; k++)
        {
            all[k].Show(from + k * each, 0.55);
            all[k].Z.First = -whole.Form.Size.Z * 0.35;
            all[k].Z.Set(from + k * each, 0, 0.55, Ease.Out);
        }
        stage.End = Math.Max(stage.End, from + all.Count * each + 0.6);
    }
}

/// <summary>What lies on a shape, from its settings.</summary>
internal static class SolidDresses
{
    /// <summary>All settings that have to do with it, in one line.</summary>
    public static string KeyOf(SolidShape s)
    {
        var x = s.Texture;
        string Stamp(string? file) => file is null ? "" : SolidFiles.Stamp(file) ?? "?";
        return string.Create(CultureInfo.InvariantCulture, $"{(x is null ? "" : $"{x.Pattern}~{Stamp(x.File)}~{Stamp(x.Bump)}~{Stamp(x.Normal)}~{x.Strength}~{(x.Tile is null ? "" : string.Join(",", x.Tile))}~{x.Size}~{x.Turn}~{(x.Colors is null ? "" : string.Join(",", x.Colors))}~{x.Soft}~{x.Seed}")}|{s.Glow}|{s.Ripples}|{Stamp(s.Shader?.File)}|{string.Join(",", (s.Shader?.Pictures ?? new()).Select(Stamp))}|{string.Join(",", (s.Shader?.Values ?? new()).Select(v => v.Key + "=" + (v.Value.Words ?? string.Join(" ", v.Value.Numbers ?? new()))))}");
    }

    /// <summary>The material with the shape's own shine and roughness.</summary>
    public static SolidMaterial Changed(SolidMaterial material, SolidShape s)
    {
        if (s.Rough is { } rough) material = material with { Rough = Math.Clamp(rough, 0.02, 1) };
        if (s.Shine is { } shine) material = material with { Coat = Math.Clamp(shine, 0, 1), Rough = s.Rough is null ? Math.Min(material.Rough, 1 - 0.7 * shine) : material.Rough };
        return material;
    }

    /// <summary>The pattern or the picture, the glow, the waves and the shader of a shape; null when it has none of them.</summary>
    public static SolidDress? Of(SolidShape s, SolidMaterial material)
    {
        SolidDress? d = null;
        if (s.Texture is { } x)
        {
            var pattern = SolidPatterns.Named(x.Pattern);
            d = new SolidDress { Picture = SolidPicture.FromFile(x.File), Bump = SolidPicture.FromFile(x.Bump), Normal = SolidPicture.FromFile(x.Normal), Strength = Math.Clamp(x.Strength ?? pattern?.Strength ?? 1, 0, 3) };
            if (pattern is not null)
            {
                double large = SolidForms.SizeOf(s).Take(3).DefaultIfEmpty(1).Max() * (s.Shape is SolidForm.Sphere or SolidForm.HalfBall or SolidForm.Cylinder or SolidForm.Cone or SolidForm.Tube or SolidForm.Torus or SolidForm.Disk ? 2 : 1);
                string first = x.Colors is { Count: > 0 } c ? c[0] : s.Color is not null ? "own" : pattern.Colors.A;
                d = d with
                {
                    Pattern = pattern.Number, Size = x.Size ?? (pattern.Through && x.Tile is { Count: > 0 } tile ? large / Math.Max(0.01, tile[0]) : pattern.Size), Turn = x.Turn ?? 0, Soft = Math.Clamp(x.Soft ?? 0, 0, 1), Seed = x.Seed ?? 1,
                    ColorA = first, ColorB = x.Colors is { Count: > 1 } two ? two[1] : pattern.Colors.B,
                };
            }
        }
        if (s.Glow is > 0) d = (d ?? new()) with { GlowStrength = s.Glow.Value };
        if (s.Ripples is > 0) d = (d ?? new()) with { Ripples = s.Ripples.Value, Moves = true };
        if (material.Name == "hologram") d = (d ?? new()) with { Moves = true };
        if (s.Shader is { File: { Length: > 0 } file } own && ShaderFile.Open(file, out _) is { } shader)
            d = (d ?? new()) with { Own = new SolidOwn(shader, shader.Values.Select(v => First(v, own.Values?.FirstOrDefault(g => g.Key.Trim().Equals(v.Name, StringComparison.OrdinalIgnoreCase)).Value)).ToList(), (own.Pictures ?? new()).Select(SolidPicture.FromFile).OfType<SolidPicture>().ToList()), Moves = shader.Moves || d?.Moves == true };
        return d;
    }

    /// <summary>What a value is at first.</summary>
    public static ShaderNow First(ShaderValue v, SolidPlace? given) => given?.Words is { } word ? new(v.Usual, word, word) : new(ShaderFile.Numbers(v, given));

    /// <summary>The mesh with its places on the picture or the pattern, when it needs them.</summary>
    public static SolidMesh Laid(SolidMesh mesh, SolidShape s, double scale)
    {
        var x = s.Texture;
        var pattern = SolidPatterns.Named(x?.Pattern);
        bool flat = x is not null && (pattern is { Through: false } || x.File is not null || x.Bump is not null || x.Normal is not null);
        if (!flat && s.Shader is null) return mesh;
        // A model that says itself where its pictures lie keeps that.
        if (s.Shape == SolidForm.Model && pattern is null && x?.Tile is null && x?.Size is null && x?.Turn is null && Told(mesh)) return mesh;
        double aspect = pattern?.Name == "brick" ? 0.36 : x?.Size is not null && SolidPicture.FromFile(x.File ?? x.Bump ?? x.Normal) is { } picture && SolidMapping.SizeOf(picture) is { } wide ? wide.H / (double)wide.W : 1;
        var tile = x?.Tile is { Count: > 1 } two ? (two[0], two[1]) : x?.Tile is { Count: 1 } one ? (one[0], one[0]) : (1.0, 1.0);
        double? size = x?.Tile is { Count: > 0 } ? null : x?.Size ?? (pattern is { Through: false } ? pattern.Size : null);
        return SolidMapping.Of(mesh, SolidWholes.Is(s.Shape) ? SolidForm.Box : s.Shape, scale, tile, size, x?.Turn ?? 0, aspect);
    }

    /// <summary>Its corners have places on a picture.</summary>
    public static bool Told(SolidMesh mesh) { for (int k = 6; k < mesh.Points.Length; k += SolidMesh.Stride) if (mesh.Points[k] != 0 || mesh.Points[k + 1] != 0) return true; return false; }
}

/// <summary>A shader of the author's on a part: the file, its values now, and its pictures.</summary>
public sealed record SolidOwn(ShaderFile Shader, IReadOnlyList<ShaderNow> Values, IReadOnlyList<SolidPicture> Pictures)
{
    /// <summary>A shader as an effect or a change of scene: its values as they are at one moment; null when its file cannot be read.</summary>
    /// <param name="own">The setting.</param>
    /// <param name="number">Each number by its name ("Speed", "Second.x"); without it, as they are written.</param>
    public static SolidOwn? From(OwnShader own, Func<string, double>? number = null)
    {
        if (own.File is not { Length: > 0 } path || ShaderFile.Open(path, out _) is not { } file) return null;
        var values = file.Values.Select(v =>
        {
            var first = SolidDresses.First(v, own.Values?.FirstOrDefault(g => g.Key.Trim().Equals(v.Name, StringComparison.OrdinalIgnoreCase)).Value);
            if (number is null || v.Usual.Count > 4) return first;
            var now = v.Usual.Select((_, k) => Math.Round(number(v.Usual.Count == 1 ? v.Name : $"{v.Name}.{"xyzw"[k]}"), 6)).ToList();
            // A colour that is named stays the theme's colour as long as nothing changes one of its numbers.
            return first.To is not null && now.Select((n, k) => Math.Abs(n - v.Usual[k])).All(d => d < 1e-6) ? first : new ShaderNow(now);
        }).ToList();
        return new SolidOwn(file, values, (own.Pictures ?? new()).Select(SolidPicture.FromFile).OfType<SolidPicture>().ToList());
    }

    public string Signature => $"{Shader.Key}|{string.Join(";", Values)}|{string.Join(";", Pictures.Select(p => p.Key))}";
}

/// <summary>The outline of one letter (or of a word whose letters are joined): closed lines, x to the right, y up, in heights of a capital letter.</summary>
public sealed record LetterForm(string Text, int Word, int Line, IReadOnlyList<IReadOnlyList<(double X, double Y)>> Rings);

/// <summary>Words as shapes with depth: the outlines of a font, pushed back and with their edges taken off.</summary>
public static class SolidLetters
{
    /// <summary>Asks the system's fonts for the outlines of words: the words, and the font ("" for the usual one). Set by the part of the program that can; null when the font is not there.</summary>
    public static Func<string, string, IReadOnlyList<LetterForm>?>? Outlines { get; set; }

    /// <summary>Whether a font is there; true when that cannot be asked.</summary>
    public static bool Has(string font) => Outlines is null || Outlines("a", font) is not null;

    internal static SolidWholeForm Of(SolidShape s, double lines)
    {
        var m = SolidForms.SizeOf(s);
        double high = m[0], deep = m[1], bevel = Math.Clamp(s.Bevel ?? 0.02, 0, 0.06) * high;
        bevel = Math.Min(bevel, deep * 0.35);
        string text = s.Text!.Trim(), font = s.Font?.Trim() ?? "";
        var letters = Outlines?.Invoke(text, font) ?? Outlines?.Invoke(text, "") ?? Blocks(text);
        letters = letters.Where(l => l.Rings.Count > 0).ToList();
        var all = letters.SelectMany(l => l.Rings).SelectMany(r => r).ToList();
        double x0 = all.Count == 0 ? 0 : all.Min(p => p.X), x1 = all.Count == 0 ? 1 : all.Max(p => p.X), y0 = all.Count == 0 ? 0 : all.Min(p => p.Y), y1 = all.Count == 0 ? 1 : all.Max(p => p.Y);
        var material = SolidDresses.Changed(SolidMaterial.Named(s.Material) ?? SolidMaterial.Plain, s);
        var dress = SolidDresses.Of(s, material);
        string origin = Outlines is null ? "plain" : "font";
        var pieces = new List<SolidPiece>();
        foreach (var (l, k) in letters.Select((l, k) => (l, k)))
        {
            string key = string.Create(CultureInfo.InvariantCulture, $"letter {origin} {font}|{text}|{k}|{high:R}|{deep:R}|{bevel:R}");
            var mesh = SolidShapes.Kept(key, made => Mesh(made, l.Rings.Select(r => (IReadOnlyList<(double X, double Y)>)r.Select(p => ((p.X - (x0 + x1) / 2) * high, (p.Y - (y0 + y1) / 2) * high)).ToList()).ToList(), deep, bevel));
            if (mesh.Faces.Length == 0) continue;
            mesh = SolidDresses.Laid(mesh, s, 1);
            pieces.Add(new SolidPiece
            {
                Name = $"letter {pieces.Count + 1}", Low = mesh.Low, High = mesh.High, Points = Hulls.Of(mesh),
                Parts = new[] { new SolidPart(mesh, Placing.Same) { Color = ("own", "own", 1), Material = material, Opacity = 1 - Math.Clamp(s.Clear ?? 0, 0, 0.95), Lines = lines, Hidden = s.Hidden, Dress = dress } },
            });
        }
        var groups = new Dictionary<string, IReadOnlyList<int>>(StringComparer.OrdinalIgnoreCase);
        var shown = letters.Where(l => l.Rings.Count > 0).ToList();
        if (shown.Count == pieces.Count)
        {
            var words = shown.Select((l, k) => (l, k)).GroupBy(x => x.l.Word).ToList();
            foreach (var word in words)
            {
                var those = word.Select(x => x.k).ToList();
                if (words.Count > 1) groups.TryAdd($"word {word.Key + 1}", those);
                groups.TryAdd(string.Concat(word.Select(x => x.l.Text)), those);
            }
            groups.TryAdd(text, Enumerable.Range(0, pieces.Count).ToList());
        }
        V3 half = new((x1 - x0) / 2 * high, deep / 2, (y1 - y0) / 2 * high);
        return new SolidWholeForm(pieces, groups, -half, half);
    }

    /// <summary>Plain blocks in place of letters, where no font can be asked.</summary>
    private static IReadOnlyList<LetterForm> Blocks(string text)
    {
        var made = new List<LetterForm>();
        double x = 0, y = 0;
        int word = 0, line = 0;
        foreach (char c in text)
        {
            if (c == '\n') { (x, y) = (0, y - 1.5); word++; line++; continue; }
            if (char.IsWhiteSpace(c)) { x += 0.4; word++; continue; }
            made.Add(new LetterForm(c.ToString(), word, line, new[] { new[] { (x, y), (x + 0.6, y), (x + 0.6, y + 1), (x, y + 1) } }));
            x += 0.75;
        }
        return made;
    }

    /// <summary>An outline with depth. It stands upright and faces the viewer: x to the right, z up, its front at the lower y.</summary>
    internal static SolidMesh Mesh(string key, IReadOnlyList<IReadOnlyList<(double X, double Y)>> rings, double deep, double bevel)
    {
        var m = new MeshMaker();
        static double Area(IReadOnlyList<(double X, double Y)> r) { double a = 0; for (int k = 0; k < r.Count; k++) { var (p, q) = (r[k], r[(k + 1) % r.Count]); a += p.X * q.Y - q.X * p.Y; } return a / 2; }
        static bool In((double X, double Y) p, IReadOnlyList<(double X, double Y)> r)
        {
            bool on = false;
            for (int i = 0, j = r.Count - 1; i < r.Count; j = i++) if (r[i].Y > p.Y != r[j].Y > p.Y && p.X < (r[j].X - r[i].X) * (p.Y - r[i].Y) / (r[j].Y - r[i].Y) + r[i].X) on = !on;
            return on;
        }
        var tidy = rings.Select(r =>
        {
            var one = new List<(double X, double Y)>();
            foreach (var p in r) if (one.Count == 0 || Math.Abs(p.X - one[^1].X) + Math.Abs(p.Y - one[^1].Y) > 1e-7) one.Add(p);
            while (one.Count > 1 && Math.Abs(one[0].X - one[^1].X) + Math.Abs(one[0].Y - one[^1].Y) <= 1e-7) one.RemoveAt(one.Count - 1);
            return one;
        }).Where(r => r.Count > 2 && Math.Abs(Area(r)) > 1e-9).ToList();
        // Round what is solid the line goes against the clock, round a hole with it: then outside is always to its right.
        for (int k = 0; k < tidy.Count; k++)
        {
            int inside = tidy.Where((r, j) => j != k && In(tidy[k][0], r)).Count();
            if (Area(tidy[k]) > 0 != (inside % 2 == 0)) tidy[k].Reverse();
        }
        double front = -deep / 2, back = deep / 2;
        var outline = new List<((double X, double Y) A, (double X, double Y) B)>();
        foreach (var r in tidy)
        {
            int n = r.Count;
            var ways = new (double X, double Y)[n];
            for (int k = 0; k < n; k++) { var (p, q) = (r[k], r[(k + 1) % n]); double dx = q.X - p.X, dy = q.Y - p.Y, d = Math.Sqrt(dx * dx + dy * dy); ways[k] = (dy / d, -dx / d); }
            var inner = new (double X, double Y)[n];
            var sharp = new bool[n];
            for (int k = 0; k < n; k++)
            {
                var (a, b) = (ways[(k + n - 1) % n], ways[k]);
                double cos = a.X * b.X + a.Y * b.Y, sx = a.X + b.X, sy = a.Y + b.Y, d = Math.Max(1e-9, Math.Sqrt(sx * sx + sy * sy)), more = Math.Min(2.2, 1 / Math.Max(0.2, Math.Sqrt(Math.Max(0, (1 + cos) / 2))));
                sharp[k] = cos < 0.80;
                inner[k] = (r[k].X - sx / d * bevel * more, r[k].Y - sy / d * bevel * more);
            }
            for (int k = 0; k < n; k++)
            {
                int j = (k + 1) % n;
                (double X, double Y) One(int c, int side) => sharp[c] ? ways[side] : Mean(ways[(c + n - 1) % n], ways[c]);
                var (na, nb) = (One(k, k), One(j, k));
                void Strip((double X, double Y) a0, (double X, double Y) b0, double y0, (double X, double Y) a1, (double X, double Y) b1, double y1, double lean)
                {
                    // Lean: how much the strip faces to the front (−) or the back (+).
                    double flat = Math.Sqrt(1 - lean * lean);
                    V3 u = new(na.X * flat, lean, na.Y * flat), v = new(nb.X * flat, lean, nb.Y * flat);
                    int p = m.Point(new(a0.X, y0, a0.Y), u), q = m.Point(new(b0.X, y0, b0.Y), v), s = m.Point(new(b1.X, y1, b1.Y), v), t = m.Point(new(a1.X, y1, a1.Y), u);
                    m.Quad(p, t, s, q);
                }
                if (bevel > 0) Strip(inner[k], inner[j], front, r[k], r[j], front + bevel, -0.7071);
                Strip(r[k], r[j], front + bevel, r[k], r[j], back - bevel, 0);
                if (bevel > 0) Strip(r[k], r[j], back - bevel, inner[k], inner[j], back, 0.7071);
                outline.Add((inner[k], inner[j]));
                if (sharp[k]) m.Edge(new[] { new V3(r[k].X, front + bevel, r[k].Y), new V3(r[k].X, back - bevel, r[k].Y) });
            }
            m.Edge(r.Select((p, k) => new V3((p.X + inner[k].X) / 2, front + bevel * 0.35, (p.Y + inner[k].Y) / 2)).ToList(), closed: true);
            m.Edge(r.Select((p, k) => new V3((p.X + inner[k].X) / 2, back - bevel * 0.35, (p.Y + inner[k].Y) / 2)).ToList(), closed: true);
        }
        foreach (var (a, b, c) in Filling.Of(outline))
            foreach (bool far in new[] { false, true })
            {
                double y = far ? back : front;
                V3 n = far ? V3.Away : -V3.Away;
                int p = m.Point(new(a.X, y, a.Y), n), q = m.Point(new(b.X, y, b.Y), n), t = m.Point(new(c.X, y, c.Y), n);
                if (far) m.Triangle(p, t, q); else m.Triangle(p, q, t);
            }
        return m.Done(key);
        static (double X, double Y) Mean((double X, double Y) a, (double X, double Y) b) { double x = a.X + b.X, y = a.Y + b.Y, d = Math.Max(1e-9, Math.Sqrt(x * x + y * y)); return (x / d, y / d); }
    }
}
