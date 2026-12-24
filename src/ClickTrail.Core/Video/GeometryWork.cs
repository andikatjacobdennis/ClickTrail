using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A place on the plane, its height counted upwards.</summary>
internal readonly record struct GeoPoint(double X, double Y)
{
    public static GeoPoint operator +(GeoPoint a, GeoPoint b) => new(a.X + b.X, a.Y + b.Y);
    public static GeoPoint operator -(GeoPoint a, GeoPoint b) => new(a.X - b.X, a.Y - b.Y);
    public static GeoPoint operator *(GeoPoint a, double k) => new(a.X * k, a.Y * k);
    public double Length => Math.Sqrt(X * X + Y * Y);
    public GeoPoint Unit => Length < 1e-12 ? new GeoPoint(1, 0) : this * (1 / Length);
    /// <summary>Turned a quarter to the left.</summary>
    public GeoPoint Left => new(-Y, X);
    public double Dot(GeoPoint o) => X * o.X + Y * o.Y;
    public double Cross(GeoPoint o) => X * o.Y - Y * o.X;
    /// <summary>Its direction in degrees, from 0 to 360, counted from the right and upwards.</summary>
    public double Degrees => (Math.Atan2(Y, X) * 180 / Math.PI + 360) % 360;
    public static GeoPoint At(double degrees) => new(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
}

internal enum GeoShape { Point, Segment, Line, Ray, Circle, Arc, Polygon, Angle, Length, Radius, Ticks, Arrows, Fact, Light }

internal enum GeoMeasure { None, Length, Angle, Area }

/// <summary>One thing of the drawing, worked out.</summary>
internal sealed class GeoItem
{
    public required GeoShape Shape { get; init; }
    public int Step { get; set; }
    /// <summary>"A", "g", "k", or nothing.</summary>
    public string Name { get; set; } = "";
    /// <summary>Its points: two for a line, the corners of a polygon, the three of an angle (its corner in the middle), the middle of a circle.</summary>
    public IReadOnlyList<GeoPoint> At { get; init; } = Array.Empty<GeoPoint>();
    /// <summary>The names of those points, where they have one.</summary>
    public IReadOnlyList<string> Names { get; init; } = Array.Empty<string>();
    public double Radius { get; init; }
    /// <summary>An arc's two directions in degrees.</summary>
    public double From { get; init; }
    public double To { get; init; }
    public GeoMeasure Measure { get; init; }
    public double Value { get; init; }
    /// <summary>What is written beside it: "{}" is its measure.</summary>
    public string? Text { get; set; }
    /// <summary>How many strokes mark lines that are equally long.</summary>
    public int Count { get; init; } = 1;
    public bool Square { get; init; }
    public bool Dashed { get; set; }
    public bool Filled { get; set; }
    public bool Faint { get; set; }
    public bool Thick { get; set; }
    public bool Hidden { get; set; }
    public string? Colour { get; set; }
    /// <summary>What it is, in words: "the midpoint M of AB".</summary>
    public string Says { get; set; } = "";
}

/// <summary>
/// Reads the lines of a drawing ("M = midpoint of A B", "circle M through A") and works each out from those before it: where
/// it is, how long, how wide, how large. What cannot be is said, never drawn a little wrong.
/// </summary>
internal sealed partial class GeometryWork
{
    /// <summary>A thing that cannot be read or cannot be.</summary>
    private sealed class Wrong(string message) : Exception(message);

    private readonly Dictionary<string, GeoPoint> _points = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GeoItem> _named = new(StringComparer.Ordinal);
    private int _equal, _parallel;

    public List<GeoItem> Items { get; } = new();
    public List<string> Problems { get; } = new();
    public IReadOnlyDictionary<string, GeoPoint> Points => _points;

    public GeometryWork(IReadOnlyList<string> steps)
    {
        for (int k = 0; k < steps.Count; k++)
            foreach (var line in steps[k].Split(';', '\n').Select(l => l.Trim()).Where(l => l.Length > 0))
            {
                int before = Items.Count;
                try { Read(line); }
                catch (Wrong wrong) { Problems.Add($"step {k + 1}, \"{line}\": {wrong.Message}"); }
                for (int i = before; i < Items.Count; i++) Items[i].Step = k;
            }
    }

    // ------------------------------------------------------------------ reading

    [GeneratedRegex(@"^\s*(?<names>(?:[A-Z]\d*'*|[a-z]\d*)(?:\s*,\s*(?:[A-Z]\d*'*|[a-z]\d*))*)\s*[=:]\s*(?<rest>.+)$")]
    private static partial Regex Given();
    [GeneratedRegex(@"^\s*(?<name>[A-Z]\d*'*)\s*\(\s*(?<x>[-+]?\d+(?:\.\d+)?)\s*[,;|]\s*(?<y>[-+]?\d+(?:\.\d+)?)\s*\)(?<looks>[\sa-z]*)$")]
    private static partial Regex Placed();
    [GeneratedRegex(@"^\s*\(\s*(?<x>[-+]?\d+(?:\.\d+)?)\s*[,;|]\s*(?<y>[-+]?\d+(?:\.\d+)?)\s*\)\s*$")]
    private static partial Regex Place();
    [GeneratedRegex(@"\s+as\s+(?<text>.+)$")]
    private static partial Regex Called();
    [GeneratedRegex(@"[A-Z]\d*'*")]
    private static partial Regex PointName();
    [GeneratedRegex(@"^(?:[A-Z]\d*'*)+$")]
    private static partial Regex PointNames();
    [GeneratedRegex(@"^[a-z]\d*$")]
    private static partial Regex ThingName();
    [GeneratedRegex(@"\(|\)|[^\s,()=]+")]
    private static partial Regex Pieces();

    private static readonly Dictionary<string, string> Colours = new(StringComparer.Ordinal)
    {
        ["red"] = "bad", ["green"] = "good", ["blue"] = "info", ["orange"] = "orange", ["violet"] = "violet", ["purple"] = "violet", ["teal"] = "teal", ["pink"] = "pink", ["yellow"] = "warn", ["grey"] = "soft", ["gray"] = "soft",
    };

    /// <summary>The words a line can start with, for "did you mean".</summary>
    private static readonly string[] Starts =
    {
        "segment", "line", "ray", "circle", "arc", "triangle", "polygon", "square", "midpoint", "point", "intersection", "foot", "reflection", "rotation", "centroid", "circumcentre", "incentre", "orthocentre", "centre",
        "perpendicular", "parallel", "bisector", "tangent", "tangents", "circumcircle", "incircle", "right", "equal", "angle", "length", "area", "perimeter", "radius", "circumference", "light", "regular",
    };

    private static readonly HashSet<string> Turns = new(StringComparer.Ordinal) { "through", "at", "from", "on", "radius", "around", "by", "in", "upper", "lower", "left", "right", "second" };
    private static readonly HashSet<string> Fillers = new(StringComparer.Ordinal) { "of", "the", "and", "with", "to", "is", "between", "an", "angle", "corners", "corner", "sides", "middle" };

    /// <summary>What stands behind a word such as "through": points, names of other things and numbers.</summary>
    private sealed class Part
    {
        public List<(string Name, GeoPoint At)> Points { get; } = new();
        public List<string> Things { get; } = new();
        public List<double> Numbers { get; } = new();
        /// <summary>Points and names in the order they are written: a name, or two points for a line.</summary>
        public List<(string? Thing, (string Name, GeoPoint At)? Point)> All { get; } = new();
        public bool Any => All.Count > 0 || Numbers.Count > 0;
    }

    /// <summary>How a thing looks: the words at its end.</summary>
    private sealed class Looks
    {
        private bool _dashed, _filled, _faint, _thick, _hidden;
        private string? _colour;

        /// <summary>Whether the word says how a thing looks.</summary>
        public bool Take(string word)
        {
            switch (word)
            {
                case "dashed" or "dotted": _dashed = true; return true;
                case "filled": _filled = true; return true;
                case "faint" or "thin": _faint = true; return true;
                case "thick" or "bold": _thick = true; return true;
                case "hidden": _hidden = true; return true;
                default: if (!Colours.TryGetValue(word, out var ink)) return false; _colour = ink; return true;
            }
        }

        public void Give(IEnumerable<GeoItem> items)
        {
            foreach (var item in items)
                (item.Dashed, item.Filled, item.Faint, item.Thick, item.Hidden, item.Colour) = (item.Dashed || _dashed, item.Filled || _filled, item.Faint || _faint, _thick, _hidden, _colour ?? item.Colour);
        }
    }

    private void Read(string line)
    {
        string? text = null;
        var looks = new Looks();
        int made = Items.Count;
        if (Called().Match(line) is { Success: true } called) { text = called.Groups["text"].Value.Trim(); line = line[..called.Index]; }
        if (Placed().Match(line) is { Success: true } placed)
        {
            foreach (var word in placed.Groups["looks"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (!looks.Take(word)) throw new Wrong($"\"{word}\" is not known here{Near(word, Colours.Keys.Concat(LookWords))}.");
            Point(placed.Groups["name"].Value, At(placed), $"the point {placed.Groups["name"].Value}", text);
            looks.Give(Items.Skip(made));
            return;
        }
        var names = new List<string>();
        if (Given().Match(line) is { Success: true } given)
        {
            names = given.Groups["names"].Value.Split(',').Select(n => n.Trim()).ToList();
            line = given.Groups["rest"].Value;
            if (Place().Match(line) is { Success: true } place)
            {
                if (names.Count != 1 || !char.IsUpper(names[0][0])) throw new Wrong("a point has one capital letter as its name: A (2, 1).");
                Point(names[0], At(place), $"the point {names[0]}", text);
                return;
            }
        }
        var pieces = Pieces().Matches(line).Select(m => m.Value).Where(p => p is not ("(" or ")")).ToList();
        if (pieces.Count == 0) throw new Wrong("says nothing.");
        string first = pieces[0].ToLowerInvariant();
        if (PointNames().IsMatch(pieces[0]) || ThingName().IsMatch(pieces[0])) throw new Wrong($"say what is drawn first: \"segment {line.Trim()}\", \"line …\", \"circle …\".");
        var parts = new Dictionary<string, Part>(StringComparer.Ordinal) { [""] = new() };
        string into = "";
        foreach (var piece in pieces.Skip(1))
        {
            string word = piece.ToLowerInvariant();
            var now = parts[into];
            if (PointNames().IsMatch(piece))
            {
                foreach (Match m in PointName().Matches(piece))
                {
                    if (!_points.TryGetValue(m.Value, out var p)) throw new Wrong($"there is no point {m.Value} yet: write {m.Value} (2, 1), or how it is found, before it.");
                    now.Points.Add((m.Value, p));
                    now.All.Add((null, (m.Value, p)));
                }
            }
            else if (ThingName().IsMatch(piece)) { now.Things.Add(piece); now.All.Add((piece, null)); }
            else if (double.TryParse(piece.TrimEnd('°'), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) now.Numbers.Add(number);
            else if (Turns.Contains(word) && !(word == "radius" && first == "radius")) { into = word; if (!parts.ContainsKey(into)) parts[into] = new Part(); }
            else if (looks.Take(word)) { }
            else if (word is "bisector" or "circle" or "line" or "segment" or "triangle" or "polygon" or "meets") now.Things.Add(word);
            else if (!Fillers.Contains(word)) throw new Wrong($"\"{piece}\" is not known here{Near(word, Turns.Concat(Colours.Keys).Concat(LookWords))}.");
        }
        Draw(first, parts, names, text);
        looks.Give(Items.Skip(made));
    }

    private static readonly string[] LookWords = { "dashed", "filled", "faint", "thick", "hidden" };

    private static string Near(string word, IEnumerable<string> known) => UnknownNames.Nearest(word, known.ToList()) is { } near ? $" (did you mean \"{near}\"?)" : "";
    private static GeoPoint At(Match m) => new(double.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture));

    // ------------------------------------------------------------------ adding things

    /// <summary>What is not more than this is nothing, for a drawing of this size.</summary>
    private double Small => 1e-7 * Math.Max(1, _points.Values.Select(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y))).DefaultIfEmpty(1).Max());

    private void Point(string name, GeoPoint at, string says, string? text = null)
    {
        if (name.Length > 0)
        {
            if (_points.ContainsKey(name)) throw new Wrong($"there is a point {name} already.");
            _points[name] = at;
        }
        Items.Add(new GeoItem { Shape = GeoShape.Point, Name = name, At = new[] { at }, Names = new[] { name }, Says = says, Text = text });
    }

    private void Add(GeoItem item, string? name)
    {
        if (name is not null)
        {
            if (char.IsUpper(name[0])) throw new Wrong($"capital letters are for points: call it {name.ToLowerInvariant()}.");
            if (_named.ContainsKey(name)) throw new Wrong($"there is a {name} already.");
            _named[name] = item;
            item.Name = name;
        }
        Items.Add(item);
    }

    private static string? One(List<string> names) => names.Count switch { 0 => null, 1 => names[0], _ => throw new Wrong("it makes one thing: give it one name.") };

    private GeoItem Thing(string name) => _named.TryGetValue(name, out var item) ? item : throw new Wrong($"there is no {name} yet: write \"{name} = line A B\" or \"{name} = circle M radius 2\" before it.");

    // ------------------------------------------------------------------ what a line of the drawing says

    private void Draw(string first, Dictionary<string, Part> parts, List<string> names, string? text)
    {
        var main = parts[""];
        Part Of(string word) => parts.GetValueOrDefault(word) ?? new Part();
        switch (first)
        {
            case "segment" or "line" or "ray" when main.Points.Count != 2:
                throw new Wrong($"a {first} needs two points: \"{first} A B\".");
            case "segment" or "line" or "ray":
            {
                Apart(main.Points[0], main.Points[1]);
                Add(Straight(first switch { "segment" => GeoShape.Segment, "line" => GeoShape.Line, _ => GeoShape.Ray }, main.Points[0].At, main.Points[1].At, $"the {first} {main.Points[0].Name}{main.Points[1].Name}", main.Points.Select(p => p.Name).ToList(), text), One(names));
                break;
            }
            case "triangle" or "polygon":
            {
                if (main.Points.Count < 3 || first == "triangle" && main.Points.Count != 3) throw new Wrong(first == "triangle" ? "a triangle needs three points: \"triangle A B C\"." : "a polygon needs three points or more: \"polygon A B C D\".");
                AddPolygon(main.Points.Select(p => p.At).ToList(), main.Points.Select(p => p.Name).ToList(), $"the {(main.Points.Count == 3 ? "triangle" : "polygon")} {string.Concat(main.Points.Select(p => p.Name))}", One(names), text);
                break;
            }
            case "square" or "regular":
            {
                var side = Of("on").Points.Count > 0 ? Of("on") : main;
                int corners = first == "square" ? 4 : main.Numbers.Count == 1 && main.Numbers[0] is >= 3 and <= 12 && main.Numbers[0] % 1 == 0 ? (int)main.Numbers[0] : throw new Wrong("say how many corners it has, 3 to 12: \"regular 6 on A B\".");
                if (side.Points.Count != 2) throw new Wrong($"it stands on a side of two points: \"{first}{(first == "square" ? "" : $" {corners}")} on A B\".");
                Apart(side.Points[0], side.Points[1]);
                if (names.Count > corners - 2) throw new Wrong($"only {corners - 2} new corners are made: give at most that many names.");
                var all = side.Points.Select(p => p.At).ToList();
                double turn = 2 * Math.PI / corners;
                while (all.Count < corners)
                {
                    var last = all[^1] - all[^2];
                    all.Add(all[^1] + new GeoPoint(last.X * Math.Cos(turn) - last.Y * Math.Sin(turn), last.X * Math.Sin(turn) + last.Y * Math.Cos(turn)));
                }
                var called = side.Points.Select(p => p.Name).Concat(names).Concat(Enumerable.Repeat("", corners)).Take(corners).ToList();
                for (int k = 2; k < corners; k++) if (called[k].Length > 0) Point(called[k], all[k], $"the corner {called[k]}");
                AddPolygon(all, called, first == "square" ? $"the square on {side.Points[0].Name}{side.Points[1].Name}" : $"the regular polygon with {corners} corners on {side.Points[0].Name}{side.Points[1].Name}", null, text);
                break;
            }
            case "midpoint":
            {
                var (a, b, told) = Ends(main);
                Point(PointName(names, true), (a + b) * 0.5, $"the midpoint{Called(names)} of {told}", text);
                break;
            }
            case "point":
            {
                var on = Of("on");
                double? place = Of("at").Numbers.Count == 1 ? Of("at").Numbers[0] : null;
                if (on.Things.Count == 1 && ThingName().IsMatch(on.Things[0]) && Thing(on.Things[0]) is { Shape: GeoShape.Circle or GeoShape.Arc } round)
                    Point(PointName(names, true), round.At[0] + GeoPoint.At(place ?? 60) * round.Radius, $"a point{Called(names)} on the circle {round.Name}", text);
                else
                {
                    var (a, b, told) = Ends(on);
                    Point(PointName(names, true), a + (b - a) * (place ?? 0.5), $"a point{Called(names)} on {told}", text);
                }
                break;
            }
            case "intersection": Meet(main, parts, names, text); break;
            case "foot":
            {
                if (main.Points.Count != 1) throw new Wrong("say from which point: \"foot of C on A B\".");
                var (a, b, told) = Ends(Of("on"));
                Point(PointName(names, true), Foot(main.Points[0].At, a, b), $"the foot{Called(names)} of {main.Points[0].Name} on {told}", text);
                break;
            }
            case "reflection":
            {
                if (main.Points.Count != 1) throw new Wrong("say which point: \"reflection of C in A B\".");
                var mirror = Of("in").Any ? Of("in") : Of("on");
                bool dot = mirror.Points.Count == 1 && mirror.Things.Count == 0;
                var (a, b, told) = dot ? (mirror.Points[0].At, mirror.Points[0].At, mirror.Points[0].Name) : Ends(mirror);
                var middle = dot ? a : Foot(main.Points[0].At, a, b);
                Point(PointName(names, true), middle * 2 - main.Points[0].At, $"the reflection{Called(names)} of {main.Points[0].Name} in {told}", text);
                break;
            }
            case "rotation":
            {
                if (main.Points.Count != 1 || Of("around").Points.Count != 1 || Of("by").Numbers.Count != 1) throw new Wrong("say which point, around what and how far: \"rotation of B around A by 60\".");
                var middle = Of("around").Points[0];
                double angle = Of("by").Numbers[0] * Math.PI / 180;
                var arm = main.Points[0].At - middle.At;
                Point(PointName(names, true), middle.At + new GeoPoint(arm.X * Math.Cos(angle) - arm.Y * Math.Sin(angle), arm.X * Math.Sin(angle) + arm.Y * Math.Cos(angle)), $"{main.Points[0].Name} turned by {N(Of("by").Numbers[0])}° around {middle.Name}", text);
                break;
            }
            case "centroid" or "circumcentre" or "circumcenter" or "incentre" or "incenter" or "orthocentre" or "orthocenter":
            {
                var (a, b, c, told) = Three(main);
                var at = first[..3] switch { "cen" => (a + b + c) * (1 / 3.0), "cir" => Around(a, b, c, told), "inc" => Inside(a, b, c).Middle, _ => a + b + c - Around(a, b, c, told) * 2 };
                Point(PointName(names, true), at, $"the {first}{Called(names)} of the triangle {told}", text);
                break;
            }
            case "centre" or "center":
                Point(PointName(names, true), Round(main).At[0], $"the centre{Called(names)} of the circle {Round(main).Name}".TrimEnd(), text);
                break;
            case "perpendicular":
            {
                bool half = main.Things.Remove("bisector");
                var (a, b, told) = Ends(main);
                var through = Of("through").Points.Count == 1 ? Of("through").Points[0] : ("", (a + b) * 0.5);
                if (!half && Of("through").Points.Count != 1) throw new Wrong("say through which point it goes: \"perpendicular to A B through C\" (or \"perpendicular bisector of A B\").");
                var along = (b - a).Unit.Left * ((b - a).Length / 2);
                var start = half ? (a + b) * 0.5 : Foot(through.Item2, a, b);
                // Through a point beside the line it runs from there down to it; else up from it.
                if (!half && (through.Item2 - start).Length > Small) along = through.Item2 - start;
                Add(Straight(GeoShape.Line, start, start + along, half ? $"the perpendicular bisector of {told}" : $"the perpendicular to {told} through {through.Item1}", new[] { "", through.Item1 }, text), One(names));
                break;
            }
            case "parallel" when Of("through").Points.Count == 1:
            {
                var (a, b, told) = Ends(main);
                var through = Of("through").Points[0];
                if ((Foot(through.At, a, b) - through.At).Length < Small) throw new Wrong($"{through.Name} lies on {told}: the parallel through it is the same line.");
                Add(Straight(GeoShape.Line, through.At, through.At + (b - a), $"the parallel to {told} through {through.Name}", new[] { through.Name, "" }, text), One(names));
                break;
            }
            case "bisector":
            {
                var (a, corner, b, told) = Corner(main, Of("at"));
                var way = (a - corner).Unit + (b - corner).Unit;
                if (way.Length < 1e-9) way = (a - corner).Unit.Left;
                double far = Math.Min((a - corner).Length, (b - corner).Length);
                Add(Straight(GeoShape.Ray, corner, corner + way.Unit * far, $"the bisector of the angle {told}", new[] { "", "" }, text), One(names));
                break;
            }
            case "tangent" or "tangents": Touch(first, main, Of("at"), Of("from"), names, text); break;
            case "circle" or "circumcircle" or "incircle":
            {
                var through = Of("through");
                var size = Of("radius");
                var middle = main.Points.Count == 0 ? Of("around") : main;
                GeoItem made;
                if (first == "incircle")
                {
                    var (a, b, c, told) = Three(main);
                    var (at, radius) = Inside(a, b, c);
                    made = Ring(at, radius, $"the circle inside the triangle {told}, which touches its sides", "", text);
                }
                else if (first == "circumcircle" || through.Points.Count == 3 && middle.Points.Count == 0 || middle.Points.Count == 3)
                {
                    var (a, b, c, told) = Three(first == "circumcircle" || middle.Points.Count == 3 ? middle : through);
                    var at = Around(a, b, c, told);
                    made = Ring(at, (a - at).Length, $"the circle through {told[0]}, {string.Join(" and ", PointName().Matches(told).Select(m => m.Value).Skip(1))}", "", text);
                }
                else if (middle.Points.Count == 1 && (size.Numbers.Count == 1 || through.Points.Count == 1 || main.Numbers.Count == 1 || size.Points.Count == 2))
                {
                    double radius = size.Points.Count == 2 ? (size.Points[0].At - size.Points[1].At).Length : size.Numbers.Count == 1 ? size.Numbers[0] : main.Numbers.Count == 1 ? main.Numbers[0] : (through.Points[0].At - middle.Points[0].At).Length;
                    if (radius <= Small) throw new Wrong("its radius has to be more than 0.");
                    made = Ring(middle.Points[0].At, radius, $"the circle around {middle.Points[0].Name} {(through.Points.Count == 1 ? $"through {through.Points[0].Name}" : $"with radius {N(radius)}")}", middle.Points[0].Name, text);
                }
                else throw new Wrong("say its middle and how large it is: \"circle M radius 3\", \"circle M through A\", or three points: \"circle through A B C\".");
                Add(made, One(names));
                break;
            }
            case "arc":
            {
                var middle = main.Points.Count >= 1 ? main.Points[0] : Of("around").Points.Count == 1 ? Of("around").Points[0] : throw new Wrong("say around which point: \"arc around A from B to C\".");
                var ends = Of("from");
                double radius, start, stop;
                if (ends.Points.Count == 2) (radius, start, stop) = ((ends.Points[0].At - middle.At).Length, (ends.Points[0].At - middle.At).Degrees, (ends.Points[1].At - middle.At).Degrees);
                else if (ends.Numbers.Count == 2 && (Of("radius").Numbers.Count == 1 || Of("through").Points.Count == 1))
                    (radius, start, stop) = (Of("radius").Numbers.Count == 1 ? Of("radius").Numbers[0] : (Of("through").Points[0].At - middle.At).Length, ends.Numbers[0], ends.Numbers[1]);
                else throw new Wrong("say where it starts and ends: \"arc around A from B to C\", or \"arc around A radius 4 from 20 to 70\" (degrees).");
                if (radius <= Small) throw new Wrong("its radius has to be more than 0.");
                while (stop <= start + 1e-9) stop += 360;
                Add(new GeoItem { Shape = GeoShape.Arc, At = new[] { middle.At }, Names = new[] { middle.Name }, Radius = radius, From = start, To = stop, Text = text, Says = $"an arc around {middle.Name}" }, One(names));
                break;
            }
            case "right":
            {
                var (a, corner, b, told) = Corner(main.Points.Count == 0 && parts.TryGetValue("right", out var more) ? more : main, Of("at"));
                double wide = Wide(a - corner, b - corner);
                if (Math.Abs(wide - 90) > 0.5) throw new Wrong($"the angle {told} is {N(wide)}°, not a right angle.");
                Items.Add(new GeoItem { Shape = GeoShape.Angle, Square = true, At = new[] { a, corner, b }, Text = text ?? "", Says = $"a right angle at {told[Math.Min(1, told.Length - 1)]}" });
                break;
            }
            case "angle":
            {
                var (a, corner, b, told) = Corner(main, Of("at"));
                double wide = Wide(a - corner, b - corner);
                Items.Add(new GeoItem { Shape = GeoShape.Angle, Square = Math.Abs(wide - 90) < 1e-6, At = new[] { a, corner, b }, Measure = GeoMeasure.Angle, Value = wide, Text = text, Says = $"the angle {told} is {{}}" });
                break;
            }
            case "length":
            {
                var (a, b, told) = Ends(main);
                Items.Add(new GeoItem { Shape = GeoShape.Length, At = new[] { a, b }, Measure = GeoMeasure.Length, Value = (b - a).Length, Text = text, Says = $"{told} is {{}} long" });
                break;
            }
            case "radius":
            {
                var round = Round(main);
                Items.Add(new GeoItem { Shape = GeoShape.Radius, At = round.At, Radius = round.Radius, From = 35, Measure = GeoMeasure.Length, Value = round.Radius, Text = text ?? "r = {}", Says = $"the radius of the circle{(round.Name.Length > 0 ? " " + round.Name : "")} is {{}}" });
                break;
            }
            case "area" or "perimeter" or "circumference":
            {
                bool round = first == "circumference" || main.Points.Count == 0 && main.Things.Count > 0 && (main.Things[^1] == "circle" || ThingName().IsMatch(main.Things[^1]) && Thing(main.Things[^1]).Shape == GeoShape.Circle);
                double value;
                string told;
                if (round)
                {
                    var ring = Round(main);
                    value = first == "area" ? Math.PI * ring.Radius * ring.Radius : 2 * Math.PI * ring.Radius;
                    told = "the circle" + (ring.Name.Length > 0 ? " " + ring.Name : "");
                }
                else
                {
                    var corners = main.Points.Count >= 3 ? main.Points.Select(p => p.At).ToList() : main.Points.Count == 0 && Items.LastOrDefault(i => i.Shape == GeoShape.Polygon && (main.Things.Count == 0 || main.Things[^1] is "triangle" or "polygon" || i.Name == main.Things[^1])) is { } last ? last.At.ToList()
                        : throw new Wrong($"say of what: \"{first} of A B C\", or draw a polygon before it.");
                    told = main.Points.Count >= 3 ? string.Concat(main.Points.Select(p => p.Name)) : string.Concat(Items.Last(i => i.Shape == GeoShape.Polygon).Names);
                    value = first == "area" ? Math.Abs(Signed(corners)) : corners.Select((p, i) => (corners[(i + 1) % corners.Count] - p).Length).Sum();
                }
                Items.Add(new GeoItem { Shape = GeoShape.Fact, Measure = first == "area" ? GeoMeasure.Area : GeoMeasure.Length, Value = value, Text = text ?? $"{char.ToUpperInvariant(first[0])}{first[1..]} of {told} = {{}}", Says = $"the {first} of {told} is {{}}" });
                break;
            }
            case "equal" or "parallel":
            {
                var lines = Lines(main);
                if (lines.Count < 2) throw new Wrong(first == "equal" ? "it marks two lines or more that are equally long: \"equal A B, C D\"." : "say through which point it goes (\"parallel to A B through C\"), or which lines are marked as parallel (\"parallel A B, C D\").");
                foreach (var (a, b, told) in lines.Skip(1))
                {
                    double one = (lines[0].B - lines[0].A).Length, two = (b - a).Length;
                    if (first == "equal" && Math.Abs(one - two) > 0.005 * Math.Max(one, two)) throw new Wrong($"{lines[0].Told} is {N(one)} and {told} is {N(two)}: they are not equally long.");
                    if (first == "parallel" && Math.Abs((lines[0].B - lines[0].A).Unit.Cross((b - a).Unit)) > 0.005) throw new Wrong($"{lines[0].Told} and {told} are not parallel.");
                }
                int count = first == "equal" ? ++_equal : ++_parallel;
                foreach (var (a, b, told) in lines)
                    // Parallel lines point the same way, however they are written.
                    Items.Add(new GeoItem { Shape = first == "equal" ? GeoShape.Ticks : GeoShape.Arrows, At = first == "parallel" && (b - a).Dot(lines[0].B - lines[0].A) < 0 ? new[] { b, a } : new[] { a, b }, Count = count, Says = told == lines[0].Told ? $"{LanesFamily.Listed(lines.Select(l => l.Told).ToList())} are {(first == "equal" ? "equally long" : "parallel")}" : "" });
                break;
            }
            case "light":
            {
                if (!main.Any) throw new Wrong("say what is lit: \"light A B\", \"light k\", \"light triangle A B C\".");
                Items.Add(new GeoItem { Shape = GeoShape.Light, At = main.Points.Select(p => p.At).ToList(), Names = main.Points.Select(p => p.Name).Concat(main.Things.Where(t => ThingName().IsMatch(t))).ToList() });
                break;
            }
            default:
                throw new Wrong($"\"{first}\" is not something that can be drawn{Near(first, Starts)}. Begin with one of: {string.Join(", ", Starts.Take(12))} …");
        }
    }

    /// <summary>The name for a point that is found; none when its author gives none.</summary>
    private static string PointName(List<string> names, bool one)
    {
        if (names.Count == 0) return "";
        if (one && names.Count > 1) throw new Wrong("it makes one point: give it one name.");
        return char.IsUpper(names[0][0]) ? names[0] : throw new Wrong($"points have capital letters: write {names[0].ToUpperInvariant()} = …");
    }

    private static string Called(List<string> names) => names.Count == 0 ? "" : " " + names[0];
    private static string N(double value) => LaneThreads.Number(Math.Round(value, 2), NumberStyle.Plain);

    private static GeoItem Straight(GeoShape shape, GeoPoint a, GeoPoint b, string says, IReadOnlyList<string> names, string? text) => new() { Shape = shape, At = new[] { a, b }, Names = names, Says = says, Text = text };
    private static GeoItem Ring(GeoPoint at, double radius, string says, string middle, string? text) => new() { Shape = GeoShape.Circle, At = new[] { at }, Names = new[] { middle }, Radius = radius, Says = says, Text = text };

    private void AddPolygon(IReadOnlyList<GeoPoint> corners, IReadOnlyList<string> names, string says, string? name, string? text)
    {
        if (Math.Abs(Signed(corners)) < Small * Small * 10 + 1e-9) throw new Wrong($"{LanesFamily.Listed(names)} lie on one line: they make no {(corners.Count == 3 ? "triangle" : "polygon")}.");
        Add(new GeoItem { Shape = GeoShape.Polygon, At = corners, Names = names, Says = says, Text = text }, name);
    }

    private void Apart((string Name, GeoPoint At) a, (string Name, GeoPoint At) b)
    {
        if ((a.At - b.At).Length <= Small) throw new Wrong($"{a.Name} and {b.Name} are the same place: no line goes through them alone.");
    }

    // ------------------------------------------------------------------ what a line is told by

    /// <summary>A line told by two points, or by its name.</summary>
    private (GeoPoint A, GeoPoint B, string Told) Ends(Part part)
    {
        var lines = Lines(part);
        return lines.Count == 1 ? lines[0] : throw new Wrong(lines.Count == 0 ? "say which line: two points (A B) or its name (g)." : "it takes one line: two points (A B) or a name (g).");
    }

    /// <summary>Every line that is told: two points each, or names.</summary>
    private List<(GeoPoint A, GeoPoint B, string Told)> Lines(Part part)
    {
        var made = new List<(GeoPoint, GeoPoint, string)>();
        (string Name, GeoPoint At)? waiting = null;
        foreach (var (thing, point) in part.All)
        {
            if (thing is not null)
            {
                if (waiting is { } alone) throw new Wrong($"a line needs two points: {alone.Name} is alone.");
                var item = Thing(thing);
                if (item.Shape is not (GeoShape.Segment or GeoShape.Line or GeoShape.Ray)) throw new Wrong($"{thing} is not a line.");
                made.Add((item.At[0], item.At[1], thing));
            }
            else if (waiting is { } start) { Apart(start, point!.Value); made.Add((start.At, point.Value.At, start.Name + point.Value.Name)); waiting = null; }
            else waiting = point;
        }
        return waiting is { } left ? throw new Wrong($"a line needs two points: {left.Name} is alone.") : made;
    }

    /// <summary>A circle told by its name; the last one when it has none.</summary>
    private GeoItem Round(Part part)
    {
        var name = part.Things.LastOrDefault(t => ThingName().IsMatch(t));
        if (name is not null) return Thing(name) is { Shape: GeoShape.Circle or GeoShape.Arc } round ? round : throw new Wrong($"{name} is not a circle.");
        return Items.LastOrDefault(i => i.Shape == GeoShape.Circle) ?? throw new Wrong("there is no circle yet: draw it before this.");
    }

    private (GeoPoint A, GeoPoint B, GeoPoint C, string Told) Three(Part part)
    {
        if (part.Points.Count == 3) return (part.Points[0].At, part.Points[1].At, part.Points[2].At, string.Concat(part.Points.Select(p => p.Name)));
        if (part.Points.Count == 0 && Items.LastOrDefault(i => i.Shape == GeoShape.Polygon && i.At.Count == 3) is { } last) return (last.At[0], last.At[1], last.At[2], string.Concat(last.Names));
        throw new Wrong("it takes a triangle: write its three points (A B C).");
    }

    /// <summary>An angle told by three points (its corner in the middle), or by its corner in a polygon that is there.</summary>
    private (GeoPoint A, GeoPoint Corner, GeoPoint B, string Told) Corner(Part main, Part at)
    {
        if (main.Points.Count == 3)
        {
            Apart(main.Points[1], main.Points[0]);
            Apart(main.Points[1], main.Points[2]);
            return (main.Points[0].At, main.Points[1].At, main.Points[2].At, string.Concat(main.Points.Select(p => p.Name)));
        }
        var one = main.Points.Count == 1 ? main.Points[0] : at.Points.Count == 1 ? at.Points[0] : throw new Wrong("an angle takes three points, its corner in the middle (\"angle A B C\"), or its corner in a polygon (\"angle at B\").");
        var in_ = Items.LastOrDefault(i => i.Shape == GeoShape.Polygon && i.Names.Contains(one.Name)) ?? throw new Wrong($"no polygon has the corner {one.Name}: write three points, \"angle A {one.Name} C\".");
        int k = in_.Names.ToList().IndexOf(one.Name), n = in_.At.Count;
        return (in_.At[(k + n - 1) % n], one.At, in_.At[(k + 1) % n], in_.Names[(k + n - 1) % n] + one.Name + in_.Names[(k + 1) % n]);
    }

    // ------------------------------------------------------------------ working out

    /// <summary>The angle between two directions, 0 to 180 degrees.</summary>
    public static double Wide(GeoPoint a, GeoPoint b) => Math.Abs(Math.Atan2(a.Cross(b), a.Dot(b))) * 180 / Math.PI;

    /// <summary>A polygon's area; below 0 when its corners go round clockwise.</summary>
    public static double Signed(IReadOnlyList<GeoPoint> corners) => corners.Select((p, i) => p.Cross(corners[(i + 1) % corners.Count])).Sum() / 2;

    private static GeoPoint Foot(GeoPoint p, GeoPoint a, GeoPoint b)
    {
        var way = b - a;
        return a + way * ((p - a).Dot(way) / way.Dot(way));
    }

    /// <summary>The place that is as far from each of the three.</summary>
    private GeoPoint Around(GeoPoint a, GeoPoint b, GeoPoint c, string told)
    {
        double d = 2 * (b - a).Cross(c - a);
        if (Math.Abs(d) < 1e-9 * Math.Max(1, (b - a).Length * (c - a).Length)) throw new Wrong($"{LanesFamily.Listed(PointName().Matches(told).Select(m => m.Value).ToList())} lie on one line: no circle goes through all three.");
        var (u, v) = (b - a, c - a);
        return a + new GeoPoint((v.Y * u.Dot(u) - u.Y * v.Dot(v)) / d, (u.X * v.Dot(v) - v.X * u.Dot(u)) / d);
    }

    /// <summary>The middle of the circle that touches a triangle's sides from inside, and its radius.</summary>
    private static (GeoPoint Middle, double Radius) Inside(GeoPoint a, GeoPoint b, GeoPoint c)
    {
        double x = (b - c).Length, y = (c - a).Length, z = (a - b).Length, all = x + y + z;
        if (Math.Abs((b - a).Cross(c - a)) < 1e-9 * Math.Max(1, y * z)) throw new Wrong("the three lie on one line: they make no triangle.");
        return ((a * x + b * y + c * z) * (1 / all), Math.Abs((b - a).Cross(c - a)) / all);
    }

    private void Meet(Part main, Dictionary<string, Part> parts, List<string> names, string? text)
    {
        // Two of them: lines by two points or a name, circles by a name.
        var things = new List<(GeoItem? Round, GeoPoint A, GeoPoint B, GeoShape Shape, string Told)>();
        (string Name, GeoPoint At)? waiting = null;
        foreach (var (thing, point) in main.All)
        {
            if (thing is not null)
            {
                var item = Thing(thing);
                if (item.Shape is GeoShape.Circle or GeoShape.Arc) things.Add((item, default, default, item.Shape, thing));
                else if (item.Shape is GeoShape.Segment or GeoShape.Line or GeoShape.Ray) things.Add((null, item.At[0], item.At[1], item.Shape, thing));
                else throw new Wrong($"{thing} is not a line or a circle.");
            }
            else if (waiting is { } start) { Apart(start, point!.Value); things.Add((null, start.At, point.Value.At, GeoShape.Line, start.Name + point.Value.Name)); waiting = null; }
            else waiting = point;
        }
        if (things.Count != 2 || waiting is not null) throw new Wrong("say which two meet: \"intersection of g and k\", or \"intersection of A B and C D\".");
        var (p, q) = (things[0], things[1]);
        if (p.Round is null && q.Round is not null) (p, q) = (q, p);
        List<GeoPoint> found;
        if (p.Round is null)
        {
            var (u, v) = (p.B - p.A, q.B - q.A);
            double cross = u.Cross(v);
            if (Math.Abs(cross) < 1e-9 * u.Length * v.Length) throw new Wrong($"{p.Told} and {q.Told} are parallel: they do not meet.");
            found = new() { p.A + u * ((q.A - p.A).Cross(v) / cross) };
        }
        else if (q.Round is null)
        {
            var foot = Foot(p.Round.At[0], q.A, q.B);
            double away = (foot - p.Round.At[0]).Length, r = p.Round.Radius;
            if (away > r * (1 + 1e-9)) throw new Wrong($"{q.Told} passes {p.Told} at a distance of {N(away)} from its middle, and its radius is only {N(r)}: they do not meet.");
            var half = (q.B - q.A).Unit * Math.Sqrt(Math.Max(0, r * r - away * away));
            found = half.Length < 1e-6 * r ? new() { foot } : new() { foot + half, foot - half };
        }
        else
        {
            var way = q.Round.At[0] - p.Round.At[0];
            double d = way.Length, r1 = p.Round.Radius, r2 = q.Round.Radius;
            if (d < Small) throw new Wrong($"{p.Told} and {q.Told} have the same middle: they do not meet.");
            if (d > (r1 + r2) * (1 + 1e-9)) throw new Wrong($"{p.Told} and {q.Told} do not meet: their middles are {N(d)} apart, and their radii are {N(r1)} and {N(r2)}, {N(r1 + r2)} together.");
            if (d < Math.Abs(r1 - r2) * (1 - 1e-9)) throw new Wrong($"{p.Told} and {q.Told} do not meet: one lies inside the other (their middles are {N(d)} apart, their radii {N(r1)} and {N(r2)}).");
            double along = (d * d + r1 * r1 - r2 * r2) / (2 * d);
            var foot = p.Round.At[0] + way.Unit * along;
            var half = way.Unit.Left * Math.Sqrt(Math.Max(0, r1 * r1 - along * along));
            found = half.Length < 1e-6 * r1 ? new() { foot } : new() { foot + half, foot - half };
        }
        // What is only a part of a line has to reach the place.
        var reached = found.Where(x => things.All(t => Reaches(t.Round, t.A, t.B, t.Shape, x))).ToList();
        if (reached.Count == 0) throw new Wrong($"{p.Told} and {q.Told} do not reach each other: they would meet at ({N(found[0].X)}, {N(found[0].Y)}). Draw a \"line\", which goes on.");
        // The upper one first; at the same height the left one.
        reached = reached.OrderByDescending(x => Math.Round(x.Y, 6)).ThenBy(x => x.X).ToList();
        if (names.Count > reached.Count) throw new Wrong(reached.Count == 1 ? "they meet once: give one name." : "they meet twice: give two names at most.");
        if (names.Count < 2 && reached.Count == 2)
        {
            if (parts.ContainsKey("second") || parts.ContainsKey("lower")) reached.Reverse();
            else if (parts.ContainsKey("left")) reached = reached.OrderBy(x => x.X).ToList();
            else if (parts.ContainsKey("right")) reached = reached.OrderByDescending(x => x.X).ToList();
            reached.RemoveAt(1);
        }
        for (int k = 0; k < reached.Count; k++)
            Point(names.Count > k ? PointName(names.GetRange(k, 1), true) : "", reached[k], k == 0 ? $"the point{(reached.Count > 1 ? "s" : "")} {string.Join(" and ", names)} where {p.Told} and {q.Told} meet".Replace("  ", " ") : "", text);
    }

    private bool Reaches(GeoItem? round, GeoPoint a, GeoPoint b, GeoShape shape, GeoPoint x)
    {
        double near = 1e-6;
        if (round is { Shape: GeoShape.Arc })
        {
            double at = (x - round.At[0]).Degrees;
            while (at < round.From - 0.01) at += 360;
            return at <= round.To + 0.01;
        }
        if (round is not null || shape == GeoShape.Line) return true;
        double share = (x - a).Dot(b - a) / (b - a).Dot(b - a);
        return share >= -near && (shape == GeoShape.Ray || share <= 1 + near);
    }

    private void Touch(string first, Part main, Part at, Part from, List<string> names, string? text)
    {
        var round = Round(main);
        var middle = round.At[0];
        string told = "the circle" + (round.Name.Length > 0 ? " " + round.Name : "");
        if (at.Points.Count == 1)
        {
            var p = at.Points[0];
            double away = (p.At - middle).Length;
            if (Math.Abs(away - round.Radius) > 0.01 * round.Radius) throw new Wrong($"{p.Name} is not on {told}: it is {N(away)} from its middle, and the radius is {N(round.Radius)}.");
            Add(Straight(GeoShape.Line, p.At, p.At + (p.At - middle).Left, $"the tangent to {told} at {p.Name}", new[] { p.Name, "" }, text), One(names));
            return;
        }
        if (from.Points.Count != 1) throw new Wrong("say where: \"tangent to k at P\" (a point on it), or \"tangents to k from P\" (a point outside).");
        var outside = from.Points[0];
        var arm = outside.At - middle;
        if (arm.Length < round.Radius * (1 - 1e-9)) throw new Wrong($"{outside.Name} is inside {told}: no tangent goes through it.");
        if (arm.Length < round.Radius * (1 + 1e-6)) throw new Wrong($"{outside.Name} is on {told}: write \"tangent to {(round.Name.Length > 0 ? round.Name : "circle")} at {outside.Name}\".");
        double turn = Math.Acos(round.Radius / arm.Length) * 180 / Math.PI, way = arm.Degrees;
        var ends = new[] { middle + GeoPoint.At(way + turn) * round.Radius, middle + GeoPoint.At(way - turn) * round.Radius }.OrderByDescending(p => Math.Round(p.Y, 6)).ThenBy(p => p.X).ToList();
        if (names.Count > 2) throw new Wrong("there are two of them: give the places where they touch at most two names.");
        int count = first == "tangent" ? 1 : 2;
        for (int k = 0; k < count; k++)
        {
            string name = names.Count > k ? PointName(names.GetRange(k, 1), true) : "";
            if (name.Length > 0) Point(name, ends[k], $"the point {name} where it touches");
            Add(Straight(GeoShape.Segment, outside.At, ends[k], k == 0 ? $"the tangent{(count > 1 ? "s" : "")} to {told} from {outside.Name}" : "", new[] { outside.Name, name }, k == 0 ? text : null), null);
        }
    }
}
