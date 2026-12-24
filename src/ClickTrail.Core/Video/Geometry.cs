using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A geometry scene: points, lines, circles and polygons that are worked out from each other and drawn in order, with their measures.</summary>
    public PlaneGeometry? Geometry { get; set; }
}

public sealed class PlaneGeometry
{
    /// <summary>What is drawn, step by step: "A (0, 0); B (6, 0); C (2, 4); triangle A B C", then "M = midpoint of A B".</summary>
    public List<GeometryStep> Steps { get; set; } = new();
    /// <summary>"cm": what lengths are counted in.</summary>
    public string? Unit { get; set; }
    /// <summary>How many places after the decimal mark a measure has at most.</summary>
    public int Digits { get; set; } = 2;
    /// <summary>Squared paper behind the drawing, a square for each unit.</summary>
    public bool Grid { get; set; }
}

/// <summary>One step of a drawing: what is drawn in it, one thing after another; written as text, or with when it comes and a note.</summary>
[JsonConverter(typeof(GeometryStepConverter))]
public sealed class GeometryStep
{
    /// <summary>When it happens: seconds into the scene, or a word that is said.</summary>
    public Moment? At { get; set; }
    /// <summary>One thing or more, with ";" between them: "g = line A B; F = foot of C on A B".</summary>
    public string? Draw { get; set; }
    /// <summary>The words shown with this step.</summary>
    public string? Note { get; set; }
}

/// <summary>Reads a step written as text or as an object.</summary>
public sealed class GeometryStepConverter : JsonConverter<GeometryStep>
{
    public override GeometryStep? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String) return new GeometryStep { Draw = reader.GetString() };
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("A step of a drawing is text (\"segment A B\") or { \"draw\": \"segment A B\", \"at\": …, \"note\": \"…\" }.");
        var made = new GeometryStep();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = (reader.GetString() ?? "").ToLowerInvariant();
            reader.Read();
            switch (name)
            {
                case "at": made.At = JsonSerializer.Deserialize<Moment>(ref reader, options); break;
                case "note": made.Note = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip(); break;
                case "draw":
                    // One text, or a list of them.
                    if (reader.TokenType == JsonTokenType.StartArray)
                    {
                        var all = new StringBuilder();
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                            if (reader.TokenType == JsonTokenType.String) all.Append(all.Length > 0 ? "; " : "").Append(reader.GetString());
                            else throw new JsonException("\"draw\" is text, or a list of texts.");
                        made.Draw = all.ToString();
                    }
                    else made.Draw = reader.TokenType switch { JsonTokenType.String => reader.GetString(), JsonTokenType.Null => null, _ => throw new JsonException("\"draw\" is text, or a list of texts.") };
                    break;
                default: reader.Skip(); break;
            }
        }
        return made;
    }

    public override void Write(Utf8JsonWriter writer, GeometryStep value, JsonSerializerOptions options)
    {
        if (value.At is null && value.Note is null && value.Draw is not null) { writer.WriteStringValue(value.Draw); return; }
        writer.WriteStartObject();
        if (value.At is not null) { writer.WritePropertyName("at"); JsonSerializer.Serialize(writer, value.At, options); }
        if (value.Draw is not null) writer.WriteString("draw", value.Draw);
        if (value.Note is not null) writer.WriteString("note", value.Note);
        writer.WriteEndObject();
    }
}

/// <summary>Geometry scenes: a drawing as it is made with ruler and compasses, every measure worked out.</summary>
public sealed partial class GeometryFamily : SceneFamily<PlaneGeometry>
{
    public override SceneKind Kind => SceneKind.Geometry;
    public override string Summary => Text.AppWords.N("points, lines, angles, circles and polygons worked out from each other and drawn in order, with their lengths, angles and areas");
    public override string Example => """{ "steps": ["A (0, 0); B (6, 0); C (2, 4); triangle A B C", "M = midpoint of A B; segment C M"] }""";
    public override string Guide => """
        geometry { steps ["A (0, 0); B (6, 0); C (2, 4); triangle A B C", "M = midpoint of A B; segment C M", { draw: "length C M", note, at }], unit: "cm", digits: 2, grid }.
        Each step is a line of text with one thing or more (";" between them). Everything is worked out from what stands before it; step N comes with sentence N. The newest is lit, the rest is quiet.
        Points have capital letters (A, B2), other things small ones (g, k). You only give the places of the first points; never work out the others yourself.
        Points: "A (2, 1)", "M = midpoint of A B", "P = point on A B at 0.3" (a share of the way), "P = point on k at 40" (degrees), "X = intersection of g and h" ("P, Q = intersection of g and k" when they meet
        twice; the upper one first), "F = foot of C on A B", "D = reflection of C in A B", "D = rotation of B around A by 60", "S = centroid of A B C" (or circumcentre, incentre, orthocentre), "M = centre of k".
        Lines: "segment A B", "g = line A B", "ray A B", "perpendicular to A B through C", "perpendicular bisector of A B", "parallel to g through C", "bisector of A B C" (B is the corner), "tangent to k at P",
        "T, U = tangents to k from P". A line is told by two points or by its name.
        Circles: "k = circle M radius 3", "k = circle M through A", "circle through A B C", "incircle of A B C", "arc around A from B to C" (against the clock), "arc around A radius 4 from 20 to 70".
        Polygons: "triangle A B C", "polygon A B C D", "C, D = square on A B", "regular 6 on A B".
        Measures: "length A B", "angle A B C" (or "angle at B" in a polygon), "area of A B C", "perimeter", "radius k", "circumference k". The number is worked out; "as" says what is written: "angle A B C as α", "length A B as c = {}".
        Marks: "right angle A C B", "equal A B, C D" (ticks), "parallel A B, C D" (arrows): each is checked, and what is not true is said. "light A B" or "light k" shows a thing again.
        At the end of a thing: dashed, filled, faint, thick, hidden (worked out, not drawn), or a colour (red, green, blue, orange, violet, teal, pink, yellow, grey).
        With "write": "pen" (or "chalk", "crayon", "brush") on the scene a pen draws it, and "board": "chalkboard" puts it on a board.
        """;

    public override bool DrawnByHand => true;
    protected override PlaneGeometry? In(Scene s) => s.Geometry;
    protected override IEnumerable<string?> Words(PlaneGeometry g) => g.Steps.Select(s => s.Note);

    private static GeometryWork WorkOf(PlaneGeometry g) => new(g.Steps.Select(s => s.Draw ?? "").ToList());

    protected override IEnumerable<string> Problems(PlaneGeometry g, Scene s)
    {
        if (g.Steps.All(x => string.IsNullOrWhiteSpace(x.Draw))) { yield return "\"geometry\": say what is drawn: \"steps\": [\"A (0, 0); B (6, 0); segment A B\"]."; yield break; }
        if (g.Digits is < 0 or > 6) yield return "\"geometry\": \"digits\" is 0 to 6.";
        for (int k = 0; k < g.Steps.Count; k++)
            if (string.IsNullOrWhiteSpace(g.Steps[k].Draw) && string.IsNullOrWhiteSpace(g.Steps[k].Note)) yield return $"\"geometry\": step {k + 1} says nothing: give it \"draw\" or a \"note\".";
        var work = WorkOf(g);
        foreach (var wrong in work.Problems) yield return "\"geometry\": " + wrong;
        if (work.Problems.Count > 0) yield break;
        foreach (var light in work.Items.Where(i => i.Shape == GeoShape.Light))
            if (!work.Items.Any(i => Lit(light, i))) yield return $"\"geometry\": step {light.Step + 1}: there is nothing drawn that \"light {string.Join(' ', light.Names)}\" could show.";
        if (work.Items.Count(i => i is { Hidden: false, Shape: not GeoShape.Light }) is > 60 and var many) yield return $"\"geometry\": {many} things are more than can be followed: draw at most 60.";
        if (work.Items.All(i => i.Hidden || i.Shape is GeoShape.Light or GeoShape.Fact)) yield return "\"geometry\": nothing of it is seen.";
    }

    /// <summary>Whether a "light" means this thing: by its name, or by the points it is made of.</summary>
    private static bool Lit(GeoItem light, GeoItem item)
    {
        if (item.Hidden || item.Shape is GeoShape.Light or GeoShape.Fact || item == light) return false;
        if (light.Names.Count == 1 && item.Name.Length > 0 && item.Name == light.Names[0]) return true;
        if (light.At.Count < 2 || item.Shape is not (GeoShape.Segment or GeoShape.Line or GeoShape.Ray or GeoShape.Polygon)) return false;
        return item.Names.Count == light.At.Count && item.Names.All(n => n.Length > 0) && item.Names.ToHashSet().SetEquals(light.Names);
    }

    /// <summary>A measure as it is written: "5 cm", "36.9°", "12 cm²".</summary>
    private static string Measured(PlaneGeometry g, GeoItem item, NumberStyle numbers)
    {
        string number = Units.Number(item.Value, item.Measure == GeoMeasure.Angle ? Math.Min(g.Digits, 1) : g.Digits, numbers);
        return item.Measure switch
        {
            GeoMeasure.Angle => number + "°",
            GeoMeasure.Area => Units.After(number, Units.Squared(g.Unit)),
            GeoMeasure.Length => Units.After(number, g.Unit),
            _ => "",
        };
    }

    private static string Written(PlaneGeometry g, GeoItem item, NumberStyle numbers) =>
        item.Text is { } text ? text.Replace("{}", Measured(g, item, numbers), StringComparison.Ordinal) : Measured(g, item, numbers);

    protected override string? Describe(PlaneGeometry g, Scene s)
    {
        var work = WorkOf(g);
        if (work.Problems.Count > 0) return null;
        var seen = work.Items.Where(i => i.Says.Length > 0 && !i.Hidden).ToList();
        var free = seen.Where(i => i.Shape == GeoShape.Point && i.Says == $"the point {i.Name}").Select(i => i.Name).ToList();
        var things = new List<string>();
        if (free.Count > 0) things.Add(free.Count == 1 ? $"the point {free[0]}" : $"the points {LanesFamily.Listed(free)}");
        things.AddRange(seen.Where(i => i.Measure == GeoMeasure.None && !(i.Shape == GeoShape.Point && free.Contains(i.Name)) && i.Shape is not (GeoShape.Ticks or GeoShape.Arrows)).Select(i => i.Says));
        var told = seen.Where(i => i.Measure != GeoMeasure.None || i.Shape is GeoShape.Ticks or GeoShape.Arrows).Select(i => i.Says.Replace("{}", Measured(g, i, NumberStyle.Plain), StringComparison.Ordinal)).Distinct().ToList();
        static string Sentence(string t) => t.Length == 0 ? "" : char.ToUpperInvariant(t[0]) + t[1..] + ".";
        return $"A drawing with {LanesFamily.Listed(things)}." + string.Concat(told.Select(t => " " + Sentence(t)));
    }
}
