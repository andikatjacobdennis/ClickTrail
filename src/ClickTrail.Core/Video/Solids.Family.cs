using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>Solid scenes: things in space, in soft light, that turn and can be walked round.</summary>
public sealed class SolidFamily : SceneFamily<Solid>
{
    public override SceneKind Kind => SceneKind.Solid;
    public override string Summary => N("a picture in 3D with soft light and shadows: shapes (whole, cut open or unfolded), graphs of functions, vectors and planes, crystals, molecules, solids turned from a curve, or the blocks of a system");
    public override string Example => """{ "shapes": [{ "shape": "cube", "label": "a" }, { "shape": "sphere", "label": "b" }], "steps": [{ "turn": { "cube": 90 } }, { "lit": "b" }] }""";
    public override string Guide => """
        solid { … } draws in 3D: x goes to the right, y away from the viewer, z up. Give one of these six, and steps. Everything
        is fitted into the picture by itself, labels stay readable while it turns, and step N comes with sentence N + 1.
        1. shapes [{ shape, name, size, at, turn, color, label, material, clear, edges, hidden: true (the edges at the back, dashed),
           cut, inside, sides }]. shape: cube (size: side), box (width, depth, height), sphere, half-ball (radius), cylinder
           (radius, height), cone (radius, height, top radius), prism and pyramid (side, height; with sides), torus (ring, thickness),
           tube (outer, inner, height), plane, arrow, tetrahedron, octahedron, dodecahedron, icosahedron (edge), point; for
           systems server, rack, disk, cloud, building. Without "at" they stand in a row; at: [x, y] stands on the ground there,
           [x, y, z] hangs with its middle there. links [{ from, to, label, heads: to | both | none }] join them.
           labels [{ text, on (a name or [x, y, z]), place: "top front", "corner", "middle"…, side: near | left | right }]; with
           of: "height" | "width" | "side" | "radius" | "slant"… the label measures it, with a line along it.
           cut: front | right | left | top | quarter opens a shape; inside [{ size: 0.6, color, label }] are its layers.
           model { file: "house.gltf" (or .glb, .obj, .stl, .ply), size (its longest side), up: "y" | "z" } keeps the names of its
           parts: light, move, paint and label them. ClickTrail video model <file> lists them. text { text, size: [height, depth],
           font, bevel, letters: "one by one" } is a title with depth, with the parts "letter 1", "word 1"….
           texture: "wall.jpg", or a pattern (wood, marble, noise, stripes, checks, brick, grid), or { file or pattern, bump or
           normal (pictures of its bumps), strength, tile: [3, 2] or size (of one piece), turn, colors: ["c1", "ink"], soft }.
           glow: 1 gives light of its own; ripples: 1 moves the top of water; shader: "own.hlsl": see the page "shaders".
        2. surface { f: "x^2 - y^2", x: [-2, 2], y, z, color: "height" (with a scale) or one colour, clear, grid, label }, with
           axes { points [{ at: [1, 1] }] } on it. Steps: slice: { "x": 1 } (or y, z) cuts it there; a new number slides it.
        3. axes { x, y, z (ranges), names, every, numbers, grid, vectors [{ name, to: [3, 1, 2], from, color, label, parts: true }],
           points [{ name, at, parts: true }], lines [{ name, from, along | to }], planes [{ name, is: "x + 2y - z = 1" |
           at + normal | through [three places] }] }. Step meet: ["E", "F"] works out where they meet and draws it.
        4. lattice { cell: simple | body | face | diamond | salt | cesium | hexagonal, cells: 2 or [2, 2, 1], balls: small |
           touching, bonds, names, colors }. Step layers: 2 builds it up to its second layer.
        5. revolve { f: "sqrt(x)", from: 0, to: 4, about: x | y, color, label }. Steps: sweep: 360 turns the curve that far;
           volume: true works the volume out under it; discs: 8 shows it as eight discs with their volume; 0 is whole again.
        6. molecule { of: "water" (or "H2O", ethanol, benzene…), or atoms ["C1", "O", "H1"…] with bonds ["C1=O", "C1-H1"] (its
           places are worked out; or at [[x, y, z]…]), style: sticks | filled, letters, legend, label, spin }. Steps: style;
           angle: ["H1", "O", "H2"] measures an angle, two atoms their distance; lit: "O".
        Steps [{ at, seconds, ease, note, show, hide, lit (the rest steps back, for this step), move: { "cube": [2, 0] }, shift (by),
        turn: { "cube": 90 } or [x, y, z] degrees, spin (degrees a second), scale, paint: { "cube": "c2" }, camera, light, cut:
        { "cube": "front" }, close, unfold: "cube", fold, send: "web-data" (along a link), explode: { "house": 1 } (its parts come
        apart; 0: together again), build: "house" (a bright line runs up and builds it), set: { "ball": { "glow": 2 } } (glow,
        ripples, or a value of its shader) }]; what a step shows or builds is hidden before.
        camera { from: "front right" | "top" | [x, y, z], at, lens (degrees: 18; 60 is wide), circle, rise, push: 1.5 (nearer),
        spin, focus (a name) with blur: 0.5 }; light { from: "left top", color, strength, size (0: hard shadows) }, lights (3 more).
        around: "studio" | "window" | "evening", a wide picture ("room.hdr", "sky.jpg") or { file, turn, strength }: light from all
        sides, seen in what shines: metal looks best with it, above all on a dark background. glow (0 to 3) on the scene: how far bright things shine.
        look: drawing | realistic | flat | clay | blueprint | sketch | cartoon. ground: shadow | mirror | grid | none. material:
        plain, metal, glass, frosted, water, plastic, rubber, wood, stone, paper, cloth, hologram (with shine and rough, 0 to 1).
        characters { "ann": { }, "ben": { rig: "sample:kid" }, "rex": { rig: "sample:dog" } } are people (and a dog) among the shapes:
        steps { who, do: walk | sit | hold | point | say | shake-hands …, to, target, prop }: see the page "characters-3d".
        Keep to a few shapes, one change a step, and let the camera move only when something new is to be seen.
        """;

    protected override Solid? In(Scene s) => s.Solid;

    protected override void Files(Solid s, NameFile name)
    {
        foreach (var x in s.Shapes)
        {
            name(NamedFileKind.Model, "the model", x.File, p => x.File = p);
            if (Path.GetExtension(x.Font ?? "").ToLowerInvariant() is ".ttf" or ".otf" or ".ttc") name(NamedFileKind.Font, "the font of a text", x.Font, p => x.Font = p);
            if (x.Texture is { } t)
            {
                name(NamedFileKind.Picture, "the picture on a shape", t.File, p => t.File = p);
                name(NamedFileKind.Picture, "the bump picture of a shape", t.Bump, p => t.Bump = p);
                name(NamedFileKind.Picture, "the normal map of a shape", t.Normal, p => t.Normal = p);
            }
            CompositionFiles.OfShader(x.Shader, "of a shape", name);
        }
        if (s.Around is { } around) name(NamedFileKind.Picture, "the picture of what is all round", around.File, p => around.File = p);
        foreach (var (who, c) in s.Characters) name(NamedFileKind.Model, $"the model of {who}", c.Rig, p => c.Rig = p);
        foreach (var x in s.Steps) name(NamedFileKind.Model, "a recorded movement", x.File, p => x.File = p);
    }

    protected override IEnumerable<string?> Words(Solid s) =>
        s.Steps.Select(x => x.Note).Concat(s.Shapes.Select(x => x.Text)).Concat(s.Labels.Select(l => l.Text)).Concat(s.Shapes.SelectMany(x => x.Inside.Select(i => i.Label).Prepend(x.Label))).Concat(s.Links.Select(l => l.Label))
            .Concat(s.Axes is { } a ? a.Vectors.Select(v => v.Label).Concat(a.Points.Select(p => p.Label)).Concat(a.Lines.Select(l => l.Label)).Concat(a.Planes.Select(p => p.Label)) : Array.Empty<string?>())
            .Append(s.Surface?.Label).Append(s.Revolve?.Label).Append(s.Molecule?.Label).Concat(s.Characters.Values.Select(c => c.Label));

    private static List<SolidView> Views(Solid s)
    {
        var made = new List<SolidView>();
        if (s.Surface is not null || s.Axes is not null) made.Add(new SolidAxesView());
        if (s.Lattice is not null) made.Add(new SolidLatticeView());
        if (s.Revolve is not null) made.Add(new SolidRevolveView());
        if (s.Molecule is not null) made.Add(new SolidMoleculeView());
        if (s.Shapes.Count > 0) made.Add(new SolidShapesView());
        if (s.Characters.Count > 0) made.Add(new SolidCharactersView());
        return made;
    }

    private sealed class Several(List<SolidView> all) : SolidView
    {
        public override void Build(SolidStage stage) { foreach (var v in all) v.Build(stage); }
        public override double Takes(SolidStage stage, SolidStep step) => all.Select(v => v.Takes(stage, step)).DefaultIfEmpty(0).Max();
        public override void Do(SolidStage stage, SolidStep step, double t, double seconds, Ease ease) { foreach (var v in all) v.Do(stage, step, t, seconds, ease); }
        public override void Finish(SolidStage stage) { foreach (var v in all) v.Finish(stage); }
    }

    protected override IEnumerable<string> Problems(Solid s, Scene scene)
    {
        var found = SolidChecks.Of(s).ToList();
        if (found.Count == 0)
        {
            var stage = new SolidStage(s, PlanInput.Silent);
            stage.Run(new Several(Views(s)));
            found.AddRange(stage.Wrong.Distinct());
        }
        return found.Take(8).Select(f => "\"solid\": " + f);
    }

    protected override ScenePlan Plan(Solid s, Scene scene, PlanInput input) => new SolidStage(s, input, scene.Seconds).Run(new Several(Views(s)));

    protected override string? Describe(Solid s, Scene scene)
    {
        static string List(IEnumerable<string> all) { var l = all.ToList(); return l.Count < 2 ? string.Concat(l) : string.Join(", ", l.Take(l.Count - 1)) + " and " + l[^1]; }
        static string A(string what) => ("aeiou".Contains(what[0]) ? "an " : "a ") + what;
        static string Number(double v) => Solids.Number(v);
        if (s.Molecule is { } m)
        {
            if (SolidStructure.Of(m, new List<string>()) is not { } known) return null;
            var atoms = known.Atoms.GroupBy(a => a.Element).Select(g => $"{g.Count()} {g.Key.Name}").ToList();
            return $"A molecule{(known.Name is { } called ? $" of {called}" : "")} in 3D, {known.Formula}: {List(atoms)} atom{(known.Atoms.Count == 1 ? "" : "s")}, {(m.Style?.Trim().ToLowerInvariant() == "filled" ? "drawn as large as they are" : "as balls joined by sticks")}.";
        }
        if (s.Lattice is { } l)
        {
            var (x, y, z) = SolidLatticeView.Cells(l);
            string how = (l.Cell ?? "simple").Trim().ToLowerInvariant() switch
            {
                "body" => "an atom at each corner of a cube and one in its middle", "face" => "an atom at each corner of a cube and one in the middle of each side", "diamond" => "each atom bound to four others, as in diamond",
                "salt" => "two kinds of atoms that take turns along the edges of cubes, as in table salt", "cesium" => "one kind of atom at the corners of a cube and the other in its middle", "hexagonal" => "layers of balls in sixes, every second layer in the hollows of the one before",
                _ => "an atom at each corner of a cube",
            };
            return $"A crystal in 3D: {how}{(x * y * z > 1 ? $", {x} by {y} by {z} cells" : "")}.";
        }
        if (s.Revolve is { } r)
            return Formula.TryParse(r.F, out var f, out _) && r.To > r.From
                ? $"The curve y = {SolidFunction.Tidy(r.F!)} from {Number(r.From)} to {Number(r.To)}, turned round the {(r.About?.Trim().ToLowerInvariant() == "y" ? "y" : "x")} axis into a solid{(s.Steps.Any(x => x.Volume) ? $" with a volume of about {Solids.Number(SolidVolumes.Of(f!, r.From, r.To, r.About?.Trim().ToLowerInvariant() == "y"), 2)}" : "")}."
                : null;
        if (s.Surface is { } u)
        {
            if (SolidFunction.Read(u.F, out _) is not { } over) return null;
            var at = SolidMeasure.Of(u, over, s.Axes);
            string slices = List(s.Steps.SelectMany(x => x.Slice ?? new()).Where(p => p.Value.Count > 0).Select(p => $"{p.Key} = {Number(p.Value[0])}").Distinct().Take(6));
            return $"A surface in 3D, {over.Written}, for x from {Number(at.Low.X)} to {Number(at.High.X)} and y from {Number(at.Low.Y)} to {Number(at.High.Y)}; its heights go from {Number(at.Low.Z)} to {Number(at.High.Z)}.{(slices.Length > 0 ? $" It is cut at {slices}." : "")}";
        }
        if (s.Axes is { } a)
        {
            static string At(List<double>? n) => n is null ? "" : $" ({string.Join(", ", n.Select(v => Solids.Number(v)))})";
            var parts = new List<string>();
            if (a.Vectors.Count > 0) parts.Add((a.Vectors.Count == 1 ? "the vector " : "the vectors ") + List(a.Vectors.Take(6).Select((v, k) => (v.Name ?? ((char)('a' + k)).ToString()) + At(v.To))));
            if (a.Points.Count > 0) parts.Add((a.Points.Count == 1 ? "the point " : "the points ") + List(a.Points.Take(6).Select((p, k) => (p.Name ?? ((char)('A' + k)).ToString()) + At(p.At))));
            if (a.Lines.Count > 0) parts.Add(a.Lines.Count == 1 ? "a line" : $"{a.Lines.Count} lines");
            if (a.Planes.Count > 0) parts.Add((a.Planes.Count == 1 ? "the plane " : "the planes ") + List(a.Planes.Take(4).Select((p, k) => (p.Name ?? ((char)('E' + k)).ToString()) + (p.Is is { } text ? $" ({SolidFunction.Tidy(text)})" : ""))));
            return $"Axes in 3D{(parts.Count > 0 ? " with " + List(parts) : "")}.";
        }
        static string Thing(SolidShape x)
        {
            if (x.Shape == SolidForm.Text) return $"the words \"{x.Text?.Trim().ReplaceLineEndings(" ")}\" as letters with depth";
            if (x.Shape != SolidForm.Model) return A((x.Soft is > 0 ? "soft " : "") + SolidForms.Called(x.Shape)) + (x.Texture is { Pattern: { } pattern } && SolidPatterns.Named(pattern) is { } known ? known.Name switch { "stripes" => " with stripes", "checks" => " with a pattern of squares", "grid" => " with a grid on it", "noise" => " with soft clouds of colour", _ => " of " + known.Name } : "");
            var parts = string.IsNullOrWhiteSpace(x.File) || SolidModels.Open(x.File, x.Up, out _) is not { } model || model.Parts.Count < 2 ? new() : model.Parts.Select(p => p.Name.Replace('_', ' ')).ToList();
            return $"a model of {x.Name ?? Path.GetFileNameWithoutExtension(x.File ?? "")}" + (parts.Count == 0 ? "" : $" with {(parts.Count > 8 ? $"{parts.Count} parts" : "the parts " + List(parts))}");
        }
        var things = s.Shapes.Where(x => x.Shape != SolidForm.Point).Select(x => Thing(x) + (x.Label is { Length: > 0 } t ? $" ({t})" : "") + (x.Cut is not null ? ", cut open" : "")).ToList();
        if (s.Characters.Count > 0) return CastTold.Of(s, things);
        if (things.Count == 0) return null;
        string layers = List(s.Shapes.SelectMany(x => x.Inside).Select(x => x.Label).Where(x => x is { Length: > 0 }).Select(x => x!));
        string links = List(s.Links.Take(6).Select(x => $"{x.From} to {x.To}"));
        return $"In 3D: {List(things.Take(8))}{(things.Count > 8 ? " and more" : "")}.{(layers.Length > 0 ? $" Inside, from the outside in: {layers}." : "")}{(links.Length > 0 ? $" Joined: {links}." : "")}";
    }
}

/// <summary>What can be wrong with a 3D scene as it is written, each with what to write instead.</summary>
internal static class SolidChecks
{
    /// <summary>Whether a step changes anything.</summary>
    public static bool Does(SolidStep x) => x.Show is not null || x.Hide is not null || x.Lit is not null || x.Move is not null || x.Shift is not null || x.Turn is not null || x.Spin is not null || x.Scale is not null || x.Paint is not null || x.Camera is not null || x.Light is not null
        || x.Do is not null || x.Explode is not null || x.Build is not null || x.Set is not null || x.Cut is not null || x.Close is not null || x.Unfold is not null || x.Fold is not null || x.Send is not null || x.Slice is not null || x.Layers is not null || x.Sweep is not null || x.Discs is not null || x.Volume || x.Style is not null || x.Angle is not null || x.Meet is not null || x.Note is not null;

    private static readonly string[] Heads = { "to", "both", "none" }, Sides = { "near", "left", "right", "top", "bottom" }, Styles = { "sticks", "filled" }, Balls = { "small", "touching" };

    private static string Or(IEnumerable<string> all) { var l = all.ToList(); return string.Join(", ", l.Take(l.Count - 1)) + " or " + l[^1]; }
    private static bool In(string? word, IEnumerable<string> all) => word is null || all.Contains(word.Trim(), StringComparer.OrdinalIgnoreCase);
    private static string Plain(double v) => Solids.Number(v);

    public static IEnumerable<string> Of(Solid s)
    {
        var shown = new List<string>();
        if (s.Shapes.Count > 0 || s.Characters.Count > 0) shown.Add("shapes");
        if (s.Surface is not null || s.Axes is not null) shown.Add(s.Surface is not null ? "surface" : "axes");
        if (s.Lattice is not null) shown.Add("lattice");
        if (s.Revolve is not null) shown.Add("revolve");
        if (s.Molecule is not null) shown.Add("molecule");
        if (shown.Count == 0) { yield return "it shows nothing: give it \"shapes\", \"characters\", a \"surface\", \"axes\", a \"lattice\", a \"revolve\" or a \"molecule\"."; yield break; }
        if (shown.Count > 1) { yield return $"it has {Or(shown.Select(x => $"\"{x}\"")).Replace(" or ", " and ", StringComparison.Ordinal)}, which are measured differently: show one of them, and the other in a scene of its own."; yield break; }

        foreach (var p in CastChecks.Of(s)) yield return p;

        // ---------------------------------------------------------------- colours, light, camera
        string? Odd(string? colour) => colour is null || FigureInks.Has(colour) ? null : $"\"{colour}\" is not a colour: write a name (accent, good, bad, c1 to c8) or \"#RRGGBB\".";
        var colours = s.Shapes.Select(x => x.Color).Concat(s.Shapes.SelectMany(x => x.Inside.Select(i => i.Color))).Concat(s.Links.Select(x => x.Color)).Concat(s.Labels.Select(x => x.Color)).Append(s.Light?.Color).Concat(s.Lights.Select(x => x.Color))
            .Append(s.Surface?.Color is { } sc && !sc.Equals("height", StringComparison.OrdinalIgnoreCase) ? sc : null).Append(s.Revolve?.Color).Concat(s.Lattice?.Colors ?? new())
            .Concat(s.Axes is { } on ? on.Vectors.Select(x => x.Color).Concat(on.Points.Select(x => x.Color)).Concat(on.Lines.Select(x => x.Color)).Concat(on.Planes.Select(x => x.Color)) : Array.Empty<string?>());
        foreach (var odd in colours.Select(Odd).Where(x => x is not null).Distinct()) yield return odd!;
        if (s.Lights.Count > 3) yield return $"it has {s.Lights.Count} more lights: the main \"light\" and at most 3 in \"lights\" are enough.";
        foreach (var l in s.Lights.Append(s.Light).Concat(s.Steps.Select(x => x.Light)))
        {
            if (l?.Strength is < 0 or > 4) yield return $"a light's \"strength\" is {Plain(l.Strength!.Value)}: 1 is the usual, 0 is off, 4 is the most.";
            if (l?.Size is < 0 or > 6) yield return $"a light's \"size\" is {Plain(l.Size!.Value)}: 0 gives hard shadows, 1 the usual ones, 6 the softest.";
        }
        foreach (var c in s.Steps.Select(x => x.Camera).Prepend(s.Camera))
        {
            if (c is null) continue;
            if (c.Lens is < 3 or > 120) yield return $"the camera's \"lens\" sees {Plain(c.Lens!.Value)} degrees: 8 is far and flat, 18 the usual, 60 close and wide (3 to 120).";
            if (c.Blur is < 0 or > 1) yield return $"the camera's \"blur\" is {Plain(c.Blur!.Value)}: it goes from 0 (all sharp) to 1.";
            if (c.Push is < 0.2 or > 12) yield return $"the camera's \"push\" is {Plain(c.Push!.Value)}: 1 is where it began, 2 twice as near (0.2 to 12).";
            if (c.Spin is < -90 or > 90) yield return $"the camera spins {Plain(c.Spin!.Value)} degrees each second: 10 to 20 is calm, 90 the most.";
            foreach (var (place, what) in new[] { (c.From, "from"), (c.At, "at") }) if (place?.Numbers is { } n && n.Count != 3) yield return $"the camera's \"{what}\" has {n.Count} numbers: a place is [x, y, z].";
        }
        if (s.Camera is { Circle: not null } or { Rise: not null } or { Push: not null }) yield return "\"circle\", \"rise\" and \"push\" are movements of the camera: write them in a step.";

        // ---------------------------------------------------------------- shapes
        var materials = SolidMaterial.All.Select(m => m.Name).ToList();
        if (s.Material is { } all && SolidMaterial.Named(all) is null) yield return $"\"{all}\" is no material: use {Or(materials)}.";
        if (s.Shapes.Count > 40) yield return $"it has {s.Shapes.Count} shapes: more than 40 are not told apart; show the important ones.";
        foreach (var twice in s.Shapes.Where(x => x.Name is not null).GroupBy(x => x.Name!, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) yield return $"two shapes are called \"{twice.Key}\": give each its own name.";
        foreach (var (x, k) in s.Shapes.Select((x, k) => (x, k)))
        {
            string who = $"shape {k + 1} ({SolidForms.Called(x.Shape)}): ";
            foreach (var wrong in SolidSoft.Problems(x, s, x.Name ?? SolidForms.Called(x.Shape), who)) yield return wrong;
            foreach (var p in OfSurface(x, s.Material)) yield return who + p;
            var (names, _) = SolidForms.Measures(x.Shape);
            if (x.Size is { } size)
            {
                string given = $"\"size\" is {(names.Length == 1 ? $"its {names[0]}, one number" : $"[{string.Join(", ", names)}]")}";
                if (size.Count == 0 || size.Count > names.Length) yield return $"{who}{given}; {size.Count} numbers are given.";
                else if (size.Where((_, i) => names[i] != "top radius").Any(v => v <= 0) || size.Any(v => v < 0)) yield return $"{who}{given}, each more than 0.";
                else if (x.Shape == SolidForm.Tube && SolidForms.SizeOf(x) is var t && t[1] >= t[0]) yield return $"{who}its inner radius ({Plain(t[1])}) has to be smaller than its outer one ({Plain(t[0])}).";
                else if (x.Shape == SolidForm.Torus && SolidForms.SizeOf(x) is var o && o[1] >= o[0]) yield return $"{who}its thickness ({Plain(o[1])}) has to be smaller than the ring's radius ({Plain(o[0])}).";
            }
            if (x.Sides is { } sides && x.Shape is not (SolidForm.Prism or SolidForm.Pyramid)) yield return $"{who}\"sides\" is for a prism or a pyramid.";
            else if (x.Sides is < 3 or > 24) yield return $"{who}its base has {x.Sides} sides: use 3 to 24 (more look like a cylinder or a cone).";
            if (x.At is { Count: not (2 or 3) } at) yield return $"{who}\"at\" is [x, y] on the ground or [x, y, z]; {at.Count} numbers are given.";
            if (x.Turn is { Count: not (1 or 3) } turn) yield return $"{who}\"turn\" is one number of degrees (about the upright axis) or three, [x, y, z]; {turn.Count} are given.";
            if (x.Material is { } m && SolidMaterial.Named(m) is null) yield return $"{who}\"{m}\" is no material{(UnknownNames.Nearest(m, materials) is { } near ? $" (did you mean \"{near}\"?)" : "")}: use {Or(materials)}.";
            foreach (var (value, name, high) in new[] { (x.Clear, "clear", 0.95), (x.Shine, "shine", 1), (x.Rough, "rough", 1) }) if (value < 0 || value > high) yield return $"{who}\"{name}\" is {Plain(value!.Value)}: it goes from 0 to {Plain(high)}.";
            if (!In(x.Cut, SolidCuts.Kinds)) yield return $"{who}\"cut\" is {Or(SolidCuts.Kinds)}; \"{x.Cut}\" is none of them.";
            if (x.Inside.Count > 0)
            {
                if (x.Inside.Any(i => i.Size is <= 0 or >= 1)) yield return $"{who}each layer in \"inside\" has a \"size\" between 0 and 1, as a share of the whole: 0.6.";
                else if (x.Inside.Zip(x.Inside.Skip(1)).Any(p => p.Second.Size >= p.First.Size)) yield return $"{who}the layers in \"inside\" go from the outside in: each \"size\" is smaller than the one before.";
                if (x.Inside.Count > 6) yield return $"{who}it has {x.Inside.Count} layers: 6 are the most that can be told apart.";
                if (x.Cut is null && !s.Steps.Any(y => y.Cut is { Count: > 0 })) yield return $"{who}what is \"inside\" is only seen when it is cut open: add \"cut\": \"quarter\", or a step with \"cut\".";
            }
        }
        foreach (var (l, k) in s.Links.Select((l, k) => (l, k)))
        {
            if (l.From.Length == 0 || l.To.Length == 0) yield return $"link {k + 1}: it goes \"from\" one shape \"to\" another: give both names.";
            else if (l.From.Equals(l.To, StringComparison.OrdinalIgnoreCase)) yield return $"link {k + 1}: it goes from \"{l.From}\" to itself: name two shapes.";
            if (!In(l.Heads, Heads)) yield return $"link {k + 1}: \"heads\" is {Or(Heads)}; \"{l.Heads}\" is none of them.";
        }
        if (s.Links.Count > 0 && s.Shapes.Count == 0) yield return "\"links\" join \"shapes\", and there are none.";
        foreach (var (l, k) in s.Labels.Select((l, k) => (l, k)))
        {
            if (string.IsNullOrWhiteSpace(l.Text) && string.IsNullOrWhiteSpace(l.Of)) yield return $"label {k + 1}: it needs \"text\", or \"of\" (what it measures: \"height\").";
            if (!In(l.Side, Sides)) yield return $"label {k + 1}: \"side\" is near, left or right (top or bottom in an upright video); \"{l.Side}\" is none of them.";
        }

        // ---------------------------------------------------------------- graphs
        IEnumerable<string> Ranges(IEnumerable<(List<double>? Range, string Name)> ranges, string who)
        {
            foreach (var (range, name) in ranges) if (range is not null && (range.Count != 2 || !(range[1] > range[0]))) yield return $"{who}\"{name}\" goes from one number to a larger one: [-2, 2].";
        }
        if (s.Surface is { } u)
        {
            foreach (var p in Ranges(new[] { (u.X, "x"), (u.Y, "y"), (u.Z, "z") }, "the surface's ")) yield return p;
            var f = SolidFunction.Read(u.F, out var why);
            if (f is null) yield return "the surface: " + why;
            else
            {
                var m = SolidMeasure.Of(u, f, s.Axes);
                bool any = false;
                for (int j = 0; j <= 40 && !any; j++) for (int i = 0; i <= 40 && !any; i++) any = f.At(m.Low.X + (m.High.X - m.Low.X) * i / 40, m.Low.Y + (m.High.Y - m.Low.Y) * j / 40) is var z && z >= m.Low.Z && z <= m.High.Z;
                if (!any) yield return $"the surface has no height that is shown for x from {Plain(m.Low.X)} to {Plain(m.High.X)} and y from {Plain(m.Low.Y)} to {Plain(m.High.Y)}: change \"x\", \"y\" or \"z\".";
            }
            if (u.Clear is < 0 or > 0.9) yield return $"the surface's \"clear\" is {Plain(u.Clear!.Value)}: it goes from 0 to 0.9.";
        }
        if (s.Axes is { } a)
        {
            foreach (var p in Ranges(new[] { (a.X, "x"), (a.Y, "y"), (a.Z, "z") }, "the axes' ")) yield return p;
            if (a.Names.Count > 3) yield return $"\"names\" are the names of the three axes: {a.Names.Count} are given.";
            if (a.Every is <= 0) yield return "\"every\" is the step from one number on the axes to the next: more than 0.";
            else if (a.Every is { } every && new[] { a.X, a.Y, a.Z }.Any(r => r is { Count: 2 } && (r[1] - r[0]) / every > 24)) yield return $"numbers every {Plain(every)} are too many on these axes: use a larger \"every\".";
            foreach (var (v, k) in a.Vectors.Select((v, k) => (v, k)))
            {
                if (v.To is not { Count: 3 } || v.To.All(n => n == 0)) yield return $"vector {k + 1}: \"to\" is how far it goes along x, y and z: [2, 1, 3], and not all 0.";
                if (v.From is { Count: not 3 }) yield return $"vector {k + 1}: \"from\" is where it begins: [x, y, z].";
            }
            foreach (var (p, k) in a.Points.Select((p, k) => (p, k)))
                if (p.At is not { Count: 2 or 3 } || p.At.Count == 2 && s.Surface is null) yield return $"point {k + 1}: \"at\" is its place, [x, y, z]{(s.Surface is null ? "" : "; on the surface [x, y] is enough")}.";
            foreach (var (l, k) in a.Lines.Select((l, k) => (l, k))) if (l.Way() is null) yield return $"line {k + 1}: give a place on it in \"from\" and either \"along\" (its direction) or \"to\" (another place), each [x, y, z].";
            foreach (var (p, k) in a.Planes.Select((p, k) => (p, k)))
                if (p.Flat() is null) yield return p.Is is { Length: > 0 } text ? $"plane {k + 1}: \"{text}\" is not read as a plane: write it like \"x + 2y - z = 4\"." : $"plane {k + 1}: write \"is\": \"x + 2y - z = 4\", or \"at\" with \"normal\", or \"through\" with three places that are not in one line.";
            foreach (var twice in a.Vectors.Select(x => x.Name).Concat(a.Points.Select(x => x.Name)).Concat(a.Lines.Select(x => x.Name)).Concat(a.Planes.Select(x => x.Name)).Where(n => n is not null).GroupBy(n => n!, StringComparer.Ordinal).Where(g => g.Count() > 1)) yield return $"two things on the axes are called \"{twice.Key}\": give each its own name.";
            if (a.Vectors.Count + a.Points.Count + a.Lines.Count + a.Planes.Count > 12) yield return "there are more than 12 things on the axes: show fewer, or in two scenes.";
        }

        // ---------------------------------------------------------------- crystals, turned curves, molecules
        if (s.Lattice is { } c_)
        {
            if (!In(c_.Cell, SolidLattices.Kinds)) yield return $"the lattice's \"cell\" is {Or(SolidLattices.Kinds)}; \"{c_.Cell}\" is none of them.";
            if (c_.Cells is { } n && (n.Count is 0 or > 3 || n.Any(v => v < 1 || v > 6 || v != Math.Floor(v)))) yield return "the lattice's \"cells\" is how many there are in each direction: 2, or [2, 2, 1], each from 1 to 6.";
            if (!In(c_.Balls, Balls)) yield return $"the lattice's \"balls\" are {Or(Balls)}; \"{c_.Balls}\" is neither.";
        }
        if (s.Revolve is { } r)
        {
            bool y = r.About?.Trim().ToLowerInvariant() == "y";
            if (!In(r.About, new[] { "x", "y" })) yield return $"the curve is turned \"about\" x or y; \"{r.About}\" is neither.";
            if (!(r.To > r.From)) yield return $"the curve goes \"from\" {Plain(r.From)} \"to\" {Plain(r.To)}: \"to\" has to be larger.";
            else if (string.IsNullOrWhiteSpace(r.F)) yield return "\"revolve\" needs \"f\", the curve: \"sqrt(x)\".";
            else if (!Formula.TryParse(r.F, out var f, out var why)) yield return $"the curve \"{r.F}\" cannot be read: {why}";
            else if (Enumerable.Range(0, 101).Any(k => !double.IsFinite(f!.At(r.From + (r.To - r.From) * k / 100)))) yield return $"the curve \"{r.F}\" has no value somewhere between {Plain(r.From)} and {Plain(r.To)}: change \"from\" or \"to\".";
            else if (y && r.From < 0) yield return "a curve that is turned about y starts at 0 or to the right of it: change \"from\".";
            else if (Enumerable.Range(0, 101).All(k => Math.Abs(f!.At(r.From + (r.To - r.From) * k / 100)) < 1e-12)) yield return "the curve lies on the axis all along, so it makes no solid.";
            if (y && s.Steps.Any(x => x.Discs is > 0)) yield return "\"discs\" stand along the x axis: use them with a curve that is turned about x.";
        }
        if (s.Molecule is { } mo)
        {
            if (mo.Of is { Length: > 0 } && mo.Atoms.Count > 0) yield return "the molecule has both \"of\" and \"atoms\": use the name of a known one, or its atoms and bonds.";
            foreach (var style in s.Steps.Select(x => x.Style).Prepend(mo.Style)) if (!In(style, Styles)) yield return $"a molecule's \"style\" is {Or(Styles)}; \"{style}\" is neither.";
            if (mo.Spin is < -60 or > 60) yield return $"the molecule turns {Plain(mo.Spin!.Value)} degrees each second: 10 is calm, 60 the most, 0 stands still.";
        }

        // ---------------------------------------------------------------- steps
        foreach (var (x, k) in s.Steps.Select((x, k) => (x, k)))
        {
            string who = $"step {k + 1}: ";
            if (!Does(x)) yield return $"{who}it changes nothing: give it \"turn\", \"show\", \"lit\", \"camera\" or another change.";
            if (x.Seconds is <= 0 or > 60) yield return $"{who}\"seconds\" is how long its movement takes: more than 0, at most 60.";
            foreach (var (what, given, needs) in new[]
            {
                ("explode", x.Explode is not null, "shapes"), ("build", x.Build is not null, "shapes"), ("set", x.Set is not null, "shapes"), ("cut", x.Cut is not null, "shapes"), ("close", x.Close is not null, "shapes"), ("unfold", x.Unfold is not null, "shapes"), ("fold", x.Fold is not null, "shapes"), ("send", x.Send is not null, "shapes"), ("slice", x.Slice is not null, "surface"), ("layers", x.Layers is not null, "lattice"),
                ("sweep", x.Sweep is not null, "revolve"), ("discs", x.Discs is not null, "revolve"), ("volume", x.Volume, "revolve"), ("style", x.Style is not null, "molecule"), ("angle", x.Angle is not null, "molecule"), ("meet", x.Meet is not null, "axes"),
            })
                if (given && !(shown[0] == needs || needs == "axes" && shown[0] == "surface" && s.Axes is not null)) yield return $"{who}\"{what}\" is for a scene with \"{needs}\"; this one shows \"{shown[0]}\".";
            foreach (var (name, how) in x.Cut ?? new()) if (!In(how, SolidCuts.Kinds)) yield return $"{who}\"{name}\" can be cut {Or(SolidCuts.Kinds)}; \"{how}\" is none of them.";
            if (x.Sweep is < 0 or > 360) yield return $"{who}\"sweep\" is how far the curve is turned: 0 to 360 degrees.";
            if (x.Discs is < 0 or > 60) yield return $"{who}\"discs\" is how many there are: 1 to 60, or 0 for the whole solid.";
            if ((x.Scale ?? new()).Any(p => p.Value.Count != 1 || p.Value[0] <= 0)) yield return $"{who}\"scale\" is one number more than 0: {{ \"cube\": 1.5 }}.";
            foreach (var (what, given) in new[] { ("turn", x.Turn), ("spin", x.Spin) }) if ((given ?? new()).Any(p => p.Value.Count is not (1 or 3))) yield return $"{who}\"{what}\" is one number of degrees (about the upright axis) or three, [x, y, z].";
            if ((x.Shift ?? new()).Any(p => p.Value.Count is 0 or > 3)) yield return $"{who}\"shift\" is how far it goes: [x, y] or [x, y, z].";
            if ((x.Explode ?? new()).Any(p => p.Value.Count != 1 || p.Value[0] is < 0 or > 5)) yield return $"{who}\"explode\" is one number: 1 takes the parts so far apart that each is seen by itself, 0 puts them together again (5 is the most).";
        }

        // ---------------------------------------------------------------- what is all round
        if (s.Glow is < 0 or > 3) yield return $"\"glow\" is {Plain(s.Glow!.Value)}: it goes from 0 (none) to 3.";
        if (s.Around is { } round)
        {
            if (round.File is not null && round.Room is not null) yield return "\"around\" has both a \"room\" and a \"file\": give one of them.";
            if (round.Strength is < 0 or > 4) yield return $"the \"strength\" of \"around\" is {Plain(round.Strength!.Value)}: 1 is the usual, 4 the most.";
            if (SolidSurroundings.Of(round, out var why) is null) yield return why!;
            if (s.Look is SolidLook.Flat or SolidLook.Blueprint) yield return $"\"around\" lights things from all sides, and the look \"{s.Look.ToString().ToLowerInvariant()}\" has no such light: use drawing, realistic, clay or cartoon.";
        }
    }

    /// <summary>What can be wrong with a file, a text, a texture, a glow or a shader of a shape.</summary>
    private static IEnumerable<string> OfSurface(SolidShape x, string? material)
    {
        bool model = x.Shape == SolidForm.Model, text = x.Shape == SolidForm.Text;
        foreach (var (given, name, right, only) in new[] { (x.File is not null, "file", model, "a model"), (x.Up is not null, "up", model, "a model"), (x.Text is not null, "text", text, "a text"), (x.Font is not null, "font", text, "a text"), (x.Letters is not null, "letters", text, "a text"), (x.Bevel is not null, "bevel", text, "a text") })
            if (given && !right) yield return $"\"{name}\" is for {only}{(name == "file" ? "; a picture on a shape is its \"texture\"" : name == "text" ? ": words beside a shape are its \"label\"" : "")}.";
        if ((model || text) && (x.Cut is not null || x.Inside.Count > 0)) yield return $"a {(model ? "model" : "text")} cannot be cut open: \"cut\" and \"inside\" are for the ready-made shapes.{(model ? " Its parts can come apart: a step with \"explode\"." : "")}";
        if (model)
        {
            if (!In(x.Up, new[] { "y", "z" })) yield return $"\"up\" is \"y\" or \"z\": the way that is up in the file; \"{x.Up}\" is neither.";
            if (string.IsNullOrWhiteSpace(x.File)) yield return "it needs its \"file\": OBJ, STL, PLY, GLTF or GLB.";
            else if (SolidModels.Open(x.File, x.Up, out var why) is null) yield return why!;
        }
        if (text)
        {
            if (string.IsNullOrWhiteSpace(x.Text)) yield return "\"text\" says which words are to be shapes.";
            else if (x.Text.Trim().Length > 60) yield return $"its \"text\" has {x.Text.Trim().Length} letters: more than 60 are too small to read as shapes.";
            if (!In(x.Letters, new[] { "together", "one by one", "one-by-one" })) yield return $"\"letters\" come \"together\" or \"one by one\"; \"{x.Letters}\" is neither.";
            if (x.Bevel is < 0 or > 0.06) yield return $"\"bevel\" is {Plain(x.Bevel!.Value)}: it goes from 0 (sharp edges) to 0.06 of the height.";
            if (x.Font is { Length: > 0 } font && !SolidLetters.Has(font)) yield return $"the font \"{font}\" is not on this computer: name one that is, or leave \"font\" out.";
        }
        if (x.Glow is < 0 or > 5) yield return $"\"glow\" is {Plain(x.Glow!.Value)}: 1 glows softly, 5 is the most.";
        if (x.Ripples is < 0 or > 1) yield return $"\"ripples\" are {Plain(x.Ripples!.Value)}: they go from 0 (still) to 1.";
        if (x.Texture is { } t)
        {
            if (t.Pattern is { } p && SolidPatterns.Named(p) is null) yield return $"\"{p}\" is no pattern{(UnknownNames.Nearest(p, SolidPatterns.Names) is { } near ? $" (did you mean \"{near}\"?)" : "")}: use {Or(SolidPatterns.Names)}, or a picture file (.png, .jpg).";
            if (t.Pattern is not null && t.File is not null) yield return "its texture has both a \"pattern\" and a \"file\": give one of them.";
            if (t.Pattern is null && t.File is null && t.Bump is null && t.Normal is null) yield return $"its texture is empty: give it a \"pattern\" ({Or(SolidPatterns.Names)}) or a \"file\".";
            if (t.Bump is not null && t.Normal is not null) yield return "its texture has both \"bump\" and \"normal\": they say the same in two ways; give one of them.";
            foreach (var file in new[] { t.File, t.Bump, t.Normal })
            {
                if (string.IsNullOrWhiteSpace(file)) continue;
                if (SolidPicture.FromFile(file) is not { } picture) { yield return $"the picture of its texture was not found: {file}"; continue; }
                string? odd = null;
                try { if (SolidPicture.KindOf(picture.Bytes()) is not ("PNG" or "JPEG")) odd = $"\"{picture.Name}\" is no PNG or JPEG picture: save it as one of these."; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { odd = $"\"{picture.Name}\" cannot be opened: {ex.Message}"; }
                if (odd is not null) yield return odd;
            }
            if (t.Strength is < 0 or > 3) yield return $"the \"strength\" of its texture is {Plain(t.Strength!.Value)}: it goes from 0 (flat) to 3.";
            if (t.Tile is { } tile && (tile.Count is 0 or > 2 || tile.Any(v => v is <= 0 or > 200))) yield return "\"tile\" is how often its texture is repeated on each side: 3, or across and up, [4, 2]; more than 0, at most 200.";
            if (t.Size is <= 0 or > 1000) yield return "the \"size\" of its texture is how large one repeat of it is: more than 0.";
            if (t.Tile is not null && t.Size is not null) yield return "its texture has both \"tile\" (how often) and \"size\" (how large): give one of them.";
            if (t.Colors is { } colours) foreach (var c in colours.Take(2)) if (c != "own" && !FigureInks.Has(c)) yield return $"\"{c}\" is not a colour: write a name (accent, good, bad, c1 to c8) or \"#RRGGBB\".";
            if (t.Colors is { Count: > 2 }) yield return "a pattern has two \"colors\": the main one, and that between.";
            if (t.Soft is < 0 or > 1) yield return "\"soft\" goes from 0 (sharp) to 1.";
            bool through = SolidPatterns.Named(t.Pattern) is { Through: true } && t.Bump is null && t.Normal is null;
            if (!through && (x.Cut is not null || SolidBlocks.Is(x.Shape) || x.Shape == SolidForm.Point)) yield return $"{(t.File is not null ? "a picture" : $"\"{t.Pattern}\"")} cannot be laid on {(x.Cut is not null ? "a shape that is cut open" : $"a {SolidForms.Called(x.Shape)}")}; wood, marble and noise go through all of it.";
        }
        if (x.Shader is { } own)
        {
            if (x.Texture is not null) yield return "it has both a \"shader\" and a \"texture\": the shader makes the colours itself; give it the picture in \"pictures\".";
            if (SolidMaterial.Named(x.Material ?? material) is { Glass: > 0 } or { Name: "hologram" }) yield return $"a shader makes the colours of a surface, and {(x.Material ?? material)!.ToLowerInvariant()} has none of its own: use another material.";
            foreach (var p in ShaderFile.Problems(ShaderUse.Surface, own)) yield return p;
        }
    }
}
