using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A 3D scene: shapes in soft light, the graph of a function of two numbers, vectors and planes, a crystal, a molecule, a solid that is turned from a curve.</summary>
    public Solid? Solid { get; set; }
}

/// <summary>What is under the shapes: only their soft shadow, a faint mirror too, a grid too, or nothing.</summary>
public enum SolidFloor { Shadow, Mirror, Grid, None }

/// <summary>The ready-made shapes; the last ones are the blocks of a system.</summary>
public enum SolidForm
{
    Cube, Box, Sphere, Cylinder, Cone, Prism, Pyramid, Torus, Plane, Arrow, HalfBall, Tube, Tetrahedron, Octahedron, Dodecahedron, Icosahedron,
    /// <summary>No shape: a small dot, for a label.</summary>
    Point,
    Server, Rack, Disk, Cloud, Building,
    /// <summary>A 3D model from a file.</summary>
    Model,
    /// <summary>Words as shapes with depth.</summary>
    Text,
}

public sealed class Solid
{
    /// <summary>drawing (soft light and thin edges, the usual), realistic, flat, clay, blueprint, sketch (pencil lines) or cartoon (even steps of light, thick outlines).</summary>
    public SolidLook Look { get; set; }
    /// <summary>Where the picture is seen from.</summary>
    public SolidCamera? Camera { get; set; }
    /// <summary>The main light; without it, one from the upper left.</summary>
    public SolidLight? Light { get; set; }
    /// <summary>Further lights (at most 3).</summary>
    public List<SolidLight> Lights { get; set; } = new();
    /// <summary>What is all round the scene, for light from all sides and for what shiny things mirror: studio, window, evening, or a wide picture of a room or the sky (.hdr, .png, .jpg). It is not seen itself.</summary>
    public SolidAround? Around { get; set; }
    /// <summary>How far bright things shine beyond their edges: 0 (not at all) to 3; without it, 1 when something in the scene glows.</summary>
    public double? Glow { get; set; }
    /// <summary>shadow, mirror, grid or none.</summary>
    public SolidFloor? Ground { get; set; }
    /// <summary>Lines along the edges and round the shapes.</summary>
    public bool? Edges { get; set; }
    /// <summary>What everything is made of, unless a shape says otherwise: plain, metal, glass, water, plastic, rubber, wood, stone, paper, cloth, frosted (glass), hologram.</summary>
    public string? Material { get; set; }
    /// <summary>The shapes of the scene.</summary>
    public List<SolidShape> Shapes { get; set; } = new();
    /// <summary>Connections between shapes.</summary>
    public List<SolidTie> Links { get; set; } = new();
    /// <summary>Words and measures at places of the shapes.</summary>
    public List<SolidLabel> Labels { get; set; } = new();
    /// <summary>The graph of a function of x and y.</summary>
    public SolidSurface? Surface { get; set; }
    /// <summary>Axes with vectors, points, lines and planes.</summary>
    public SolidAxes? Axes { get; set; }
    /// <summary>A crystal: cells that repeat.</summary>
    public SolidLattice? Lattice { get; set; }
    /// <summary>A curve that is turned round an axis.</summary>
    public SolidRevolve? Revolve { get; set; }
    /// <summary>A molecule: one that is known by its name or formula, or atoms and bonds of your own.</summary>
    public SolidMolecule? Molecule { get; set; }
    /// <summary>People (and other figures with a skeleton), by name; the shapes are what they walk round, sit on and hold.</summary>
    public Dictionary<string, SolidCharacter> Characters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What happens, in order.</summary>
    public List<SolidStep> Steps { get; set; } = new();
}

/// <summary>A place: numbers ([2, 0, 1]), or words (a side: "front right", or the name of a shape).</summary>
[JsonConverter(typeof(SolidPlaceConverter))]
public sealed class SolidPlace
{
    public List<double>? Numbers { get; set; }
    public string? Words { get; set; }
}

public sealed class SolidPlaceConverter : JsonConverter<SolidPlace>
{
    private static readonly NumberListConverter Many = new();

    public override SolidPlace? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String => new SolidPlace { Words = reader.GetString() },
        JsonTokenType.Number or JsonTokenType.StartArray => new SolidPlace { Numbers = Many.Read(ref reader, typeof(List<double>), options) },
        _ => throw new JsonException("Write a place as numbers, [2, 0, 1], or as words: \"front right\", or the name of a shape."),
    };

    public override void Write(Utf8JsonWriter writer, SolidPlace value, JsonSerializerOptions options)
    {
        if (value.Numbers is { Count: 1 } one) writer.WriteNumberValue(one[0]);
        else if (value.Numbers is { } numbers) Many.Write(writer, numbers, options);
        else writer.WriteStringValue(value.Words);
    }
}

/// <summary>Numbers for things by their names: { "cube": 90, "ball": [2, 0] }; a number alone is for all of them.</summary>
public sealed class SolidChangesConverter : JsonConverter<Dictionary<string, List<double>>>
{
    private static readonly NumberListConverter Many = new();

    public override Dictionary<string, List<double>>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType is JsonTokenType.Number or JsonTokenType.StartArray) return new() { ["all"] = Many.Read(ref reader, typeof(List<double>), options)! };
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Write what changes with its numbers: { \"cube\": 90 }.");
        var made = new Dictionary<string, List<double>>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString()!;
            reader.Read();
            if (Many.Read(ref reader, typeof(List<double>), options) is { } numbers) made[name] = numbers;
        }
        return made;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, List<double>> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (name, numbers) in value)
        {
            writer.WritePropertyName(name);
            if (numbers.Count == 1) writer.WriteNumberValue(numbers[0]); else Many.Write(writer, numbers, options);
        }
        writer.WriteEndObject();
    }
}

public sealed class SolidCamera
{
    /// <summary>Where it stands: [x, y, z], or the side it looks from ("front right", "top"); from a side it finds the distance itself.</summary>
    public SolidPlace? From { get; set; }
    /// <summary>What it looks at: [x, y, z] or the name of a shape; without it, the middle of everything.</summary>
    public SolidPlace? At { get; set; }
    /// <summary>The angle its lens sees, in degrees: 8 is far and flat, 18 the usual, 60 close and wide.</summary>
    public double? Lens { get; set; }
    /// <summary>What is sharp: the name of a shape, or how far away.</summary>
    public SolidPlace? Focus { get; set; }
    /// <summary>How soft everything else is: 0 (all sharp) to 1.</summary>
    public double? Blur { get; set; }
    /// <summary>It goes round by this many degrees (in a step).</summary>
    public double? Circle { get; set; }
    /// <summary>It goes up by this many degrees (in a step).</summary>
    public double? Rise { get; set; }
    /// <summary>It comes this many times nearer (in a step): 1.5; 1 is where it began.</summary>
    public double? Push { get; set; }
    /// <summary>It goes round on and on, this many degrees each second.</summary>
    public double? Spin { get; set; }
}

public sealed class SolidLight
{
    /// <summary>Where it shines from: [x, y, z], or the side: "left top".</summary>
    public SolidPlace? From { get; set; }
    /// <summary>The colour of its light; without it, white.</summary>
    public string? Color { get; set; }
    /// <summary>How strong it is; 1 is the usual.</summary>
    public double? Strength { get; set; }
    /// <summary>How large it is: 0 gives hard shadows, 1 the usual soft ones, 3 very soft ones.</summary>
    public double? Size { get; set; }
}

public sealed class SolidShape
{
    /// <summary>The name that steps, labels and links use for it; without it, the name of its shape.</summary>
    public string? Name { get; set; }
    /// <summary>cube, box, sphere, half-ball, cylinder, cone, prism, pyramid, torus, tube, plane, arrow, tetrahedron, octahedron, dodecahedron, icosahedron or point; for systems server, rack, disk, cloud or building; model (from a "file"); text (words with depth).</summary>
    public SolidForm Shape { get; set; }
    /// <summary>The file of a model: OBJ, STL, PLY, GLTF or GLB. Its parts keep their names, so that steps can light, move and paint them.</summary>
    public string? File { get; set; }
    /// <summary>Which way is up in the model's file: "y" or "z"; without it, as is usual for its kind.</summary>
    public string? Up { get; set; }
    /// <summary>The words of a "text".</summary>
    public string? Text { get; set; }
    /// <summary>The font of a "text"; without it, a bold plain one.</summary>
    public string? Font { get; set; }
    /// <summary>How the letters of a "text" come: "together" (the usual) or "one by one".</summary>
    public string? Letters { get; set; }
    /// <summary>How much is taken off the edges of a "text": 0 (sharp) to 0.06 of its height; 0.02 is the usual.</summary>
    public double? Bevel { get; set; }
    /// <summary>What lies on it: a picture ("wall.png"), or a pattern: wood, marble, noise, stripes, checks, brick, grid.</summary>
    public SolidTexture? Texture { get; set; }
    /// <summary>How strongly it shines by itself: 0 to 5; 1 glows softly.</summary>
    public double? Glow { get; set; }
    /// <summary>How high small waves run over it: 0 to 1. For water.</summary>
    public double? Ripples { get; set; }
    /// <summary>How soft it is: 0 (stiff, the usual) to 1 (like jelly). It swings on when it stops, sags by its weight and flattens where it lands.</summary>
    public double? Soft { get; set; }
    /// <summary>A shader file of your own (HLSL) for its surface.</summary>
    public OwnShader? Shader { get; set; }
    /// <summary>Its measures: see the guide for each shape (a cube has one, a box width, depth and height).</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Size { get; set; }
    /// <summary>How many sides a prism's or a pyramid's base has.</summary>
    public int? Sides { get; set; }
    /// <summary>[x, y]: it stands on the ground there; [x, y, z]: its middle is there. Without it, the shapes stand in a row.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? At { get; set; }
    /// <summary>How it is turned at first: degrees about the upright axis, or about [x, y, z].</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Turn { get; set; }
    /// <summary>Its colour; without it, that of its material, or the next of the usual colours.</summary>
    public string? Color { get; set; }
    /// <summary>What it is made of: plain, metal, glass, water, plastic, rubber, wood, stone, paper or cloth.</summary>
    public string? Material { get; set; }
    /// <summary>How see-through it is: 0 (solid) to 0.9.</summary>
    public double? Clear { get; set; }
    /// <summary>Shine (0 to 1) and roughness (0 to 1) instead of the material's own.</summary>
    public double? Shine { get; set; }
    /// <summary>How rough it is, from 0 (mirrors) to 1 (dull), instead of the material's own.</summary>
    public double? Rough { get; set; }
    /// <summary>Lines along its edges; without it, as the scene has them.</summary>
    public bool? Edges { get; set; }
    /// <summary>The edges at the back are drawn too, dashed.</summary>
    public bool Hidden { get; set; }
    /// <summary>Its name beside it.</summary>
    public string? Label { get; set; }
    /// <summary>Cut open: front, right, left, top, or quarter (a quarter is taken out).</summary>
    public string? Cut { get; set; }
    /// <summary>What is inside, from the outside in: each with its size (a share of the shape's), its colour and a label.</summary>
    public List<SolidInner> Inside { get; set; } = new();
}

/// <summary>A layer inside a shape that is cut open.</summary>
public sealed class SolidInner
{
    /// <summary>How large it is, as a share of the whole shape (0.6).</summary>
    public double Size { get; set; } = 0.6;
    /// <summary>Its colour.</summary>
    public string? Color { get; set; }
    /// <summary>Its name beside it.</summary>
    public string? Label { get; set; }
}

/// <summary>A connection between two shapes.</summary>
public sealed class SolidTie
{
    /// <summary>The name that steps use for it; without it, its label, or both ends: "web-data".</summary>
    public string? Name { get; set; }
    /// <summary>The shape it starts at.</summary>
    public string From { get; set; } = "";
    /// <summary>The shape it goes to.</summary>
    public string To { get; set; } = "";
    /// <summary>Words on it.</summary>
    public string? Label { get; set; }
    /// <summary>Its colour.</summary>
    public string? Color { get; set; }
    /// <summary>Arrow heads: "to" (the usual), "both" or "none".</summary>
    public string? Heads { get; set; }
}

public sealed class SolidLabel
{
    /// <summary>The name that steps use for it; without it, its words.</summary>
    public string? Name { get; set; }
    /// <summary>Its words; with "of" and no words, what it measures and how long that is ("height 2.2").</summary>
    public string? Text { get; set; }
    /// <summary>What it belongs to: the name of a shape, or a place: [x, y, z].</summary>
    public SolidPlace? On { get; set; }
    /// <summary>Where on it: top, bottom, left, right, front, back (or several: "top front"), corner, edge, rim, apex, middle.</summary>
    public string? Place { get; set; }
    /// <summary>near (beside its place), left or right (at the side, with a line).</summary>
    public string? Side { get; set; }
    /// <summary>It measures this, with a line drawn along it: height, width, depth, side, radius, diameter, slant.</summary>
    public string? Of { get; set; }
    /// <summary>Its colour.</summary>
    public string? Color { get; set; }
}

public sealed partial class SolidStep
{
    /// <summary>When it happens: seconds into the scene, or a word that is said.</summary>
    public Moment? At { get; set; }
    /// <summary>How long its movements take (1.2 s; 2 s for the camera).</summary>
    public double? Seconds { get; set; }
    /// <summary>How its movements begin and end.</summary>
    public Ease? Ease { get; set; }
    /// <summary>What comes in: shapes, links, labels and other parts, by their names.</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Show { get; set; }
    /// <summary>What goes away, by its names.</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Hide { get; set; }
    /// <summary>What is talked about: it is lit and the rest steps back, for this step.</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Lit { get; set; }
    /// <summary>To a place: { "cube": [2, 0] }.</summary>
    [JsonConverter(typeof(SolidChangesConverter))] public Dictionary<string, List<double>>? Move { get; set; }
    /// <summary>By so much from where it is: { "cube": [0, 0, 1] }.</summary>
    [JsonConverter(typeof(SolidChangesConverter))] public Dictionary<string, List<double>>? Shift { get; set; }
    /// <summary>By degrees: { "cube": 90 } about the upright axis, { "cube": [90, 0, 0] } about x, y and z.</summary>
    [JsonConverter(typeof(SolidChangesConverter))] public Dictionary<string, List<double>>? Turn { get; set; }
    /// <summary>On and on, by degrees each second; 0 stops it.</summary>
    [JsonConverter(typeof(SolidChangesConverter))] public Dictionary<string, List<double>>? Spin { get; set; }
    /// <summary>To this many times its first size.</summary>
    [JsonConverter(typeof(SolidChangesConverter))] public Dictionary<string, List<double>>? Scale { get; set; }
    /// <summary>The parts of a model (or the letters of a text) come apart: { "house": 1 }; 0 puts them together again.</summary>
    [JsonConverter(typeof(SolidChangesConverter))] public Dictionary<string, List<double>>? Explode { get; set; }
    /// <summary>A bright line runs up and builds these shapes; before that they are not there.</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Build { get; set; }
    /// <summary>Settings of a shape move to other values: "glow", "ripples", or a value of its shader: { "ball": { "glow": 2 } }.</summary>
    public Dictionary<string, Dictionary<string, SolidPlace>>? Set { get; set; }
    /// <summary>To another colour: { "cube": "c2" }.</summary>
    public Dictionary<string, string>? Paint { get; set; }
    /// <summary>The camera moves: to a place, round, up or nearer.</summary>
    public SolidCamera? Camera { get; set; }
    /// <summary>The main light changes: its place, colour, strength or size.</summary>
    public SolidLight? Light { get; set; }
    /// <summary>A shape is cut open: { "earth": "quarter" }.</summary>
    public Dictionary<string, string>? Cut { get; set; }
    /// <summary>Shapes that were cut open are whole again.</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Close { get; set; }
    /// <summary>A shape opens into its flat net.</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Unfold { get; set; }
    /// <summary>The net folds back into the shape.</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Fold { get; set; }
    /// <summary>Something runs along a link, from its start to its end ("back: name" the other way).</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Send { get; set; }
    /// <summary>A surface is cut at x, y or z: { "x": 1 }.</summary>
    [JsonConverter(typeof(SolidChangesConverter))] public Dictionary<string, List<double>>? Slice { get; set; }
    /// <summary>A lattice grows to this many layers.</summary>
    public int? Layers { get; set; }
    /// <summary>A curve has been turned this far, in degrees.</summary>
    public double? Sweep { get; set; }
    /// <summary>A turned solid is cut into this many discs; 0: whole again.</summary>
    public int? Discs { get; set; }
    /// <summary>The volume of the turned solid is worked out under it.</summary>
    public bool Volume { get; set; }
    /// <summary>A molecule is drawn as "sticks" or "filled".</summary>
    public string? Style { get; set; }
    /// <summary>An angle is measured, at the middle one of three: ["H1", "O", "H2"].</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Angle { get; set; }
    /// <summary>Where two planes, or a line and a plane, meet: ["E", "F"].</summary>
    [JsonConverter(typeof(OneOrMoreConverter))] public List<string>? Meet { get; set; }
    /// <summary>The words shown with this step.</summary>
    public string? Note { get; set; }
}

/// <summary>What each ready-made shape is measured by.</summary>
internal static class SolidForms
{
    /// <summary>The names of a shape's measures, and what they are when they are not given.</summary>
    public static (string[] Names, double[] Usual) Measures(SolidForm form) => form switch
    {
        SolidForm.Cube => (new[] { "side" }, new[] { 2.0 }),
        SolidForm.Box => (new[] { "width", "depth", "height" }, new[] { 3, 2, 1.5 }),
        SolidForm.Sphere => (new[] { "radius" }, new[] { 1.1 }),
        SolidForm.HalfBall => (new[] { "radius" }, new[] { 1.3 }),
        SolidForm.Cylinder => (new[] { "radius", "height" }, new[] { 1, 2.2 }),
        SolidForm.Cone => (new[] { "radius", "height", "top radius" }, new[] { 1.15, 2.3, 0 }),
        SolidForm.Prism => (new[] { "side", "height" }, new[] { 1.8, 2.2 }),
        SolidForm.Pyramid => (new[] { "side", "height" }, new[] { 2.1, 2.1 }),
        SolidForm.Torus => (new[] { "ring radius", "thickness" }, new[] { 1.05, 0.4 }),
        SolidForm.Tube => (new[] { "outer radius", "inner radius", "height" }, new[] { 1.1, 0.7, 2 }),
        SolidForm.Plane => (new[] { "width", "depth" }, new[] { 3.0, 3 }),
        SolidForm.Arrow => (new[] { "length", "thickness" }, new[] { 2.6, 0.09 }),
        SolidForm.Tetrahedron => (new[] { "edge" }, new[] { 2.4 }),
        SolidForm.Octahedron => (new[] { "edge" }, new[] { 1.8 }),
        SolidForm.Dodecahedron => (new[] { "edge" }, new[] { 0.9 }),
        SolidForm.Icosahedron => (new[] { "edge" }, new[] { 1.3 }),
        SolidForm.Point => (new[] { "radius" }, new[] { 0.06 }),
        SolidForm.Server => (new[] { "width", "depth", "height" }, new[] { 1.5, 1.7, 0.5 }),
        SolidForm.Rack => (new[] { "width", "depth", "height" }, new[] { 1.5, 1.7, 3.2 }),
        SolidForm.Disk => (new[] { "radius", "height" }, new[] { 0.85, 1.3 }),
        SolidForm.Cloud => (new[] { "width" }, new[] { 2.8 }),
        SolidForm.Model => (new[] { "longest side" }, new[] { 2.6 }),
        SolidForm.Text => (new[] { "height", "depth" }, new[] { 1.2, 0.3 }),
        _ => (new[] { "width", "depth", "height" }, new[] { 1.8, 1.8, 3.4 }),
    };

    /// <summary>All its measures: what is not given keeps its usual share of the first one.</summary>
    public static double[] SizeOf(SolidShape s)
    {
        var (_, usual) = Measures(s.Shape);
        var made = (double[])usual.Clone();
        if (s.Size is not { Count: > 0 } given) return made;
        double k = given[0] / usual[0];
        for (int i = 0; i < made.Length; i++) made[i] = i < given.Count ? given[i] : usual[i] * k;
        if (s.Shape == SolidForm.Arrow && given.Count < 2) made[1] = Math.Min(0.11, given[0] * 0.05);
        return made;
    }

    public static int SidesOf(SolidShape s) => s.Sides ?? (s.Shape == SolidForm.Prism ? 3 : 4);

    /// <summary>The flat-faced body behind a shape, or null when it is bent.</summary>
    public static SolidBody? BodyOf(SolidShape s)
    {
        var m = SizeOf(s);
        return s.Shape switch
        {
            SolidForm.Cube => SolidBody.Box(m[0], m[0], m[0]),
            SolidForm.Box => SolidBody.Box(m[0], m[1], m[2]),
            SolidForm.Prism => SolidBody.Prism(SidesOf(s), m[0], m[1]),
            SolidForm.Pyramid => SolidBody.Pyramid(SidesOf(s), m[0], m[1]),
            SolidForm.Tetrahedron or SolidForm.Octahedron or SolidForm.Dodecahedron or SolidForm.Icosahedron => SolidBody.Regular(s.Shape.ToString().ToLowerInvariant(), m[0]),
            _ => null,
        };
    }

    /// <summary>Its mesh, round its own middle. <paramref name="soft"/>: its edges are a little round, as real ones are.</summary>
    public static SolidMesh MeshOf(SolidShape s, bool soft)
    {
        var m = SizeOf(s);
        double bevel = soft ? m.Where(v => v > 0).Min() * 0.035 : 0;
        return s.Shape switch
        {
            SolidForm.Cube => SolidShapes.Box(m[0], m[0], m[0], bevel),
            SolidForm.Box => SolidShapes.Box(m[0], m[1], m[2], bevel),
            SolidForm.Sphere or SolidForm.Point => SolidShapes.Ball(),
            SolidForm.HalfBall => SolidShapes.HalfBall(m[0]),
            SolidForm.Cylinder => SolidShapes.Cylinder(m[0], m[1], bevel),
            SolidForm.Cone => SolidShapes.Cone(m[0], m[1], m[2], m[2] > 0 ? Math.Min(bevel, m[2] * 0.1) : soft ? m[0] * 0.03 : 0),
            SolidForm.Prism => SolidShapes.Prism(SidesOf(s), m[0], m[1], bevel),
            SolidForm.Pyramid => SolidShapes.Pyramid(SidesOf(s), m[0], m[1], bevel * 0.8),
            SolidForm.Torus => SolidShapes.Torus(m[0], m[1]),
            SolidForm.Tube => SolidShapes.Tube(m[0], m[1], m[2], bevel),
            SolidForm.Plane => SolidShapes.Plane(m[0], m[1]),
            SolidForm.Arrow => SolidShapes.Arrow(m[0], m[1]),
            _ when SolidBlocks.Is(s.Shape) => SolidBlocks.Room(s.Shape, m),
            _ when SolidWholes.Is(s.Shape) => SolidWholes.Room(s),
            _ => SolidShapes.Regular(s.Shape.ToString().ToLowerInvariant(), m[0], bevel),
        };
    }

    /// <summary>A ball is kept once, of radius 1; every other mesh has its real measures.</summary>
    public static double Scaled(SolidShape s) => s.Shape is SolidForm.Sphere or SolidForm.Point ? SizeOf(s)[0] : 1;

    public static string Called(SolidForm form) => form switch { SolidForm.HalfBall => "half ball", _ => form.ToString().ToLowerInvariant() };
}
