using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// Which way a laid-out diagram's layers run: down the frame (parents above, flows from top to bottom), across it
/// (left to right), up it (parents below) or across it from right to left.
/// </summary>
public enum DiagramDirection { Down, Right, Up, Left }

/// <summary>How a diagram scene is laid out and drawn, and diagrams written as short lines of text.</summary>
public sealed class DiagramOptions
{
    /// <summary>
    /// What the text describes: boxes and arrows, a sequence diagram (participants and their messages in order), a
    /// state machine, a flow (an activity diagram or flowchart, in swim lanes if wanted), or use cases.
    /// </summary>
    public DiagramType Type { get; set; } = DiagramType.Boxes;
    /// <summary>Use cases: the name of the system drawn round them ("system Shop" in the text does the same).</summary>
    public string? System { get; set; }
    /// <summary>
    /// Which way the layers run when the boxes are laid out for you. Up and left are down and right seen in a mirror
    /// (the words still read the right way); diagrams in swim lanes, zones or packages, and use cases, run down or right.
    /// </summary>
    public DiagramDirection Direction { get; set; } = DiagramDirection.Down;

    /// <summary>Whether the layers run across the frame (right or left) rather than down or up it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Across => Direction is DiagramDirection.Right or DiagramDirection.Left;

    /// <summary>Whether the layout is the mirror of down (for up) or of right (for left).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Mirrored => Direction is DiagramDirection.Up or DiagramDirection.Left;
    /// <summary>
    /// Drawn as a tutor draws: each box's outline traced by the pen, its words written in, then each arrow drawn from
    /// end to end. Null: on for diagrams laid out for you or written as text, off for diagrams placed with x and y.
    /// </summary>
    public bool? Pen { get; set; }
    /// <summary>The diagram as short lines: "Order -> Payment: pays", "Dog --|> Animal", "Order: + total: decimal", "interface Shape".</summary>
    [JsonConverter(typeof(LinesConverter))]
    public List<string>? Text { get; set; }
    /// <summary>
    /// Data on the move, once the diagram is drawn: "Browser -> Api: GET /orders", then "Api -> Browser: 200 OK". A dot
    /// runs along the arrow between the two (either way), carrying its words, one after another or when its words are said.
    /// </summary>
    [JsonConverter(typeof(LinesConverter))]
    public List<string>? Moves { get; set; }
    /// <summary>How the zones are drawn: as a dashed boundary (a network, a region, a team) or as a package (a folder), and in what colour.</summary>
    public List<DiagramZone>? Zones { get; set; }
    /// <summary>
    /// This diagram is what is inside a box of the diagram before (its id): the picture zooms into that box until it
    /// fills the frame, and this diagram is drawn there. The system, then its parts, then one part's insides.
    /// </summary>
    public string? Inside { get; set; }
    /// <summary>
    /// The diagram before was what is inside this box of this diagram (its id): it shrinks back into the box as the
    /// picture zooms out, and this diagram is already drawn round it.
    /// </summary>
    public string? OutOf { get; set; }
    /// <summary>
    /// A new version of the diagram before: the boxes in both glide to their new places, the boxes and arrows that are
    /// gone fade away, and the new ones are drawn.
    /// </summary>
    public bool Changes { get; set; }
}

/// <summary>Lines written as one text (split at line breaks) or as a list.</summary>
public sealed class LinesConverter : JsonConverter<List<string>>
{
    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String) return reader.GetString()!.Replace("\r\n", "\n").Split('\n').ToList();
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("\"text\" is a line of text, or a list of lines.");
        var lines = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            lines.Add(reader.TokenType == JsonTokenType.String ? reader.GetString()! : throw new JsonException("Each line of \"text\" is text."));
        return lines;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var l in value) writer.WriteStringValue(l);
        writer.WriteEndArray();
    }
}

/// <summary>When each box and arrow of a diagram scene starts to be drawn, and whether the pen draws them.</summary>
public sealed record DiagramTimes(IReadOnlyList<double> Nodes, IReadOnlyList<double> Edges, bool Pen, double End)
{
    /// <summary>A walk through a state machine or a flow: from when each box is the current one (lit), in time order.</summary>
    public IReadOnlyList<(double At, int Node)> Walk { get; init; } = Array.Empty<(double, int)>();
    /// <summary>Data on the move: when each dot starts, along which arrow (and whether against it), and its words.</summary>
    public IReadOnlyList<DiagramMove> Moves { get; init; } = Array.Empty<DiagramMove>();
    /// <summary>A sequence diagram: when each row (message, note, frame line) is drawn. Nodes are then its participants.</summary>
    public IReadOnlyList<double> Rows { get; init; } = Array.Empty<double>();
}

/// <summary>How a zone of a diagram is drawn: a dashed boundary or a package (a folder with a tab), and its colour.</summary>
public sealed class DiagramZone
{
    /// <summary>The zone's name, as written in the boxes' "zone" (one part of the path).</summary>
    public string Name { get; set; } = "";
    public ZoneKind Kind { get; set; } = ZoneKind.Zone;
    public string? Color { get; set; }
}

/// <summary>A dashed boundary round boxes, or a package: a folder with its name on a tab.</summary>
public enum ZoneKind { Zone, Package }

/// <summary>A dot running along an arrow: when it starts, the arrow, whether it runs against the arrow, the box it reaches, and its words.</summary>
public sealed record DiagramMove(double At, int Edge, bool Backward, int To, string? Label);

/// <summary>Diagram scenes: their boxes and arrows (given and written as text), and when each is drawn.</summary>
public static partial class Diagrams
{
    /// <summary>How long the pen takes over a box (its outline, then its words) and an arrow.</summary>
    public const double BoxSeconds = 0.9, ArrowSeconds = 0.6;
    public const int MostBoxes = 30;

    /// <summary>A box with neither x nor y: it is laid out for you.</summary>
    public static bool Free(DiagramNode n) => n.X is null && n.Y is null;

    /// <summary>The boxes and arrows of a diagram scene: those given, then those its text adds (a box given with the same id wins).</summary>
    public static (List<DiagramNode> Nodes, List<DiagramEdge> Edges, List<string> Problems) Expand(Scene s)
    {
        var nodes = new List<DiagramNode>(s.Nodes);
        var edges = new List<DiagramEdge>(s.Edges);
        if (s.Diagram?.Text is not { Count: > 0 } text) return (nodes, edges, new List<string>());
        if (s.Diagram.Type == DiagramType.Sequence) return (nodes, edges, Sequences.Parse(text).Problems.ToList());
        var (more, links, problems) = Parse(text, s.Diagram.Type);
        var known = new HashSet<string>(nodes.Select(n => n.Id), StringComparer.Ordinal);
        nodes.AddRange(more.Where(n => !known.Contains(n.Id)));
        edges.AddRange(links);
        return (nodes, edges, problems);
    }

    /// <summary>Whether any box is laid out for you.</summary>
    public static bool LaidOut(IReadOnlyList<DiagramNode> nodes) => nodes.Any(Free);

    /// <summary>Whether the pen draws the diagram.</summary>
    public static bool Pen(Scene s, IReadOnlyList<DiagramNode> nodes) => s.Diagram?.Pen ?? (s.Diagram?.Text is { Count: > 0 } || LaidOut(nodes));

    /// <summary>
    /// When each box and arrow starts. With the pen and no times given, a box is drawn when its name is said, or else
    /// after the one before; an arrow once both its boxes are drawn (or when its label is said, if later).
    /// </summary>
    /// <summary>How long the picture takes to zoom into a box or out of it, and how long boxes take to glide to a new version.</summary>
    public const double ZoomSeconds = 1.2, ChangeSeconds = 1.2;

    /// <summary>When a box or an arrow that is already there (from the diagram before) was drawn.</summary>
    public const double Already = -10;

    /// <summary>Whether a scene's diagram follows on from the scene before: it zooms in or out of it, or changes it.</summary>
    public static bool FollowsOn(Scene s, Scene? before) =>
        before is { Kind: SceneKind.Diagram } && before.Diagram?.Type != DiagramType.Sequence && s.Diagram is { Type: not DiagramType.Sequence } o
        && (o.Inside is { Length: > 0 } || o.OutOf is { Length: > 0 } || o.Changes);

    public static DiagramTimes Times(Scene s, IReadOnlyList<TimedWord> words, Scene? before = null)
    {
        if (s.Diagram is { Type: DiagramType.Sequence, Text: { Count: > 0 } lines })
        {
            var plan = Sequences.Parse(lines);
            var rows = Sequences.Times(plan, LessonSchedule.SentenceStarts(words));
            var people = Enumerable.Range(0, plan.Participants.Count).Select(Sequences.ParticipantAt).ToList();
            double last = rows.DefaultIfEmpty(0).Max() + Sequences.MessageSeconds + 0.4;
            return new DiagramTimes(people, Array.Empty<double>(), true, Math.Max(last, people.DefaultIfEmpty(0).Max() + Sequences.ParticipantSeconds)) { Rows = rows };
        }
        var (nodes, edges, _) = Expand(s);
        bool pen = Pen(s, nodes);
        var nodeAt = new double[nodes.Count];
        var edgeAt = new double[edges.Count];
        double? Given(Moment? at, double appear) => LessonSchedule.Time(at, words) ?? (!pen || appear > 0 ? appear : null);
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < nodes.Count; i++) index.TryAdd(nodes[i].Id, i);
        var done = new bool[edges.Count];
        double cursor = 0.3;
        // Following on from the diagram before: after the zoom into a box; with all of it there already, when zooming
        // out of one; or, for a new version, with the boxes and arrows it shares already there and the new ones after.
        var kept = new HashSet<string>(StringComparer.Ordinal);
        var keptEdges = new HashSet<(string, string)>();
        bool outOf = false;
        if (FollowsOn(s, before))
        {
            var o = s.Diagram!;
            if (o.Inside is { Length: > 0 }) cursor += ZoomSeconds;
            else if (o.OutOf is { Length: > 0 }) outOf = true;
            else
            {
                var (was, wasEdges, _) = Expand(before!);
                kept.UnionWith(was.Select(n => n.Id));
                keptEdges.UnionWith(wasEdges.Select(e => (e.From, e.To)));
                cursor += ChangeSeconds;
            }
        }
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            bool there = (outOf || kept.Contains(n.Id)) && Given(n.At, n.Appear) is null;
            double start = Given(n.At, n.Appear) ?? Said(words, n.Title) ?? cursor;
            nodeAt[i] = there ? Already : Math.Max(0, start);
            if (pen && !there) cursor = Math.Max(cursor, nodeAt[i] + BoxSeconds);
            // The arrows whose boxes are both drawn now.
            for (int k = 0; k < edges.Count; k++)
            {
                var e = edges[k];
                if (done[k] || !index.TryGetValue(e.From, out int a) || !index.TryGetValue(e.To, out int b) || a > i || b > i) continue;
                done[k] = true;
                if (Given(e.At, e.Appear) is { } given) { edgeAt[k] = Math.Max(0, given); continue; }
                // Already there; or kept from the version before, all drawn again together once the boxes are in place.
                if (outOf) { edgeAt[k] = Already; continue; }
                if (keptEdges.Contains((e.From, e.To)) && kept.Contains(e.From) && kept.Contains(e.To)) { edgeAt[k] = ChangeSeconds; continue; }
                double ready = Math.Max(nodeAt[a], nodeAt[b]) + BoxSeconds;
                if (e.Label is { Length: > 0 } label && LessonSchedule.WordTime(words, label) is { } said) ready = Math.Max(ready, said);
                edgeAt[k] = Math.Max(ready, cursor);
                cursor = edgeAt[k] + ArrowSeconds;
            }
        }
        for (int k = 0; k < edges.Count; k++) if (!done[k]) edgeAt[k] = Math.Max(0, Given(edges[k].At, edges[k].Appear) ?? cursor);
        double end = nodeAt.Select(t => t + (pen ? BoxSeconds : 0)).Concat(edgeAt.Select(t => t + (pen ? ArrowSeconds : 0))).DefaultIfEmpty(0).Max();
        if (FollowsOn(s, before)) end = Math.Max(end, s.Diagram!.Changes ? ChangeSeconds : ZoomSeconds);
        var moves = Moves(s, nodes, edges, end, words).Moves;
        if (moves.Count > 0) end = Math.Max(end, moves[^1].At + MoveSeconds);
        return new DiagramTimes(nodeAt, edgeAt, pen, end) { Walk = Walk(s, nodes, nodeAt, words), Moves = moves };
    }

    /// <summary>
    /// A walk through a state machine or a flow: each time a box's name is said again after it is drawn, it becomes the
    /// current one (lit) until the next is said. In time order: when, and which box.
    /// </summary>
    public static List<(double At, int Node)> Walk(Scene s, IReadOnlyList<DiagramNode> nodes, IReadOnlyList<double> drawnAt, IReadOnlyList<TimedWord> words)
    {
        var walk = new List<(double At, int Node)>();
        if (s.Diagram?.Type is not (DiagramType.State or DiagramType.Flow) || words.Count == 0) return walk;
        for (int i = 0; i < nodes.Count && i < drawnAt.Count; i++)
        {
            if (nodes[i].Title is not { Length: > 0 } title || nodes[i].Kind is NodeKind.Note) continue;
            for (int k = 1; k <= 50 && LessonSchedule.WordTime(words, title, k) is { } t; k++)
                if (t >= drawnAt[i] + BoxSeconds) walk.Add((t, i));
        }
        return walk.OrderBy(w => w.At).ThenBy(w => w.Node).ToList();
    }

    /// <summary>Use cases: the name of the system round them, from "system" or a "system Shop" line.</summary>
    public static string? SystemOf(Scene s)
    {
        if (s.Diagram?.System is { Length: > 0 } given) return given;
        foreach (var line in s.Diagram?.Text ?? new List<string>())
            if (SystemLine().Match(line.Trim()) is { Success: true } m) return Unquote(m.Groups["a"].Value.Trim());
        return null;
    }

    /// <summary>When a box's name is first said (as written, or with an s: "orders" for Order).</summary>
    private static double? Said(IReadOnlyList<TimedWord> words, string title) =>
        title.Length == 0 ? null : LessonSchedule.WordTime(words, title) ?? LessonSchedule.WordTime(words, title + "s");

    // ------------------------------------------------------------------ diagrams from text

    private const string Name = @"(?:""[^""]+""|[\p{L}_][\p{L}\p{N}_.]*)";

    [GeneratedRegex(@"^(?<a>" + Name + @")", RegexOptions.CultureInvariant)]
    private static partial Regex FirstName();

    /// <summary>One link of a line: an arrow and the box it leads to, with multiplicities in quotes at either end.</summary>
    [GeneratedRegex(@"\G\s*(?:""(?<am>[^""]*)""\s*)?(?<arrow><\|--|--\|>|<\|\.\.|\.\.\|>|\*--|--\*|(?<=\s)o--|--o(?=\s)|<\.\.|\.\.>|<--|-->|<-|->|--)\s*(?:""(?<bm>[^""]*)""\s*)?(?<b>" + Name + @")", RegexOptions.CultureInvariant)]
    private static partial Regex LinkStep();

    [GeneratedRegex(@"\G\s*(?::\s*(?<label>.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex LinkEnd();

    /// <summary>A line of links, "A -> B -> C: label": its first box, each link, and the label of the last link.</summary>
    private static (string First, List<Match> Steps, string Label)? Links(string line)
    {
        var first = FirstName().Match(line);
        if (!first.Success) return null;
        int at = first.Length;
        var steps = new List<Match>();
        for (var m = LinkStep().Match(line, at); m.Success && m.Index == at; m = LinkStep().Match(line, at))
        {
            steps.Add(m);
            at += m.Length;
        }
        if (steps.Count == 0 || LinkEnd().Match(line, at) is not { Success: true } end || end.Index != at) return null;
        return (first.Groups["a"].Value, steps, end.Groups["label"].Value.Trim());
    }

    [GeneratedRegex(@"^(?<a>" + Name + @")\s*:\s*(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Member();

    [GeneratedRegex(@"^(?<kind>[a-z]+)\s+(?<a>" + Name + @")(?:\s+as\s+(?<title>.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Declare();

    [GeneratedRegex(@"^" + Name + @"$", RegexOptions.CultureInvariant)]
    private static partial Regex Lone();

    private static readonly Dictionary<string, NodeKind> Kinds = new(StringComparer.Ordinal)
    {
        ["class"] = NodeKind.Class, ["interface"] = NodeKind.Interface, ["abstract"] = NodeKind.Abstract,
        ["object"] = NodeKind.Object, ["note"] = NodeKind.Note, ["box"] = NodeKind.Box,
        ["component"] = NodeKind.Component, ["package"] = NodeKind.Package,
    };

    private static string Unquote(string name) => name.Length > 1 && name[0] == '"' ? name[1..^1].Trim() : name;

    /// <summary>
    /// Reads a diagram written as lines: "A -> B: label" (an arrow), "A --|> B" (A inherits B), "A ..|> B" (A implements
    /// B), "A *-- B" (A is made of B), "A o-- B" (A has B), "A ..> B" (A depends on B), "A -- B" (a plain line), each
    /// turned round when written the other way ("B <|-- A"); "A "1" -> "*" B" for multiplicities; "A: + total: decimal"
    /// (a member); "interface A", "box A as "Long name"" (a box of a kind); and "A" alone (a box). Blank lines and
    /// lines starting with // are skipped.
    /// </summary>
    public static (List<DiagramNode> Nodes, List<DiagramEdge> Edges, List<string> Problems) Parse(IReadOnlyList<string> lines, DiagramType type = DiagramType.Boxes)
    {
        if (type is DiagramType.State or DiagramType.Flow or DiagramType.UseCase) return ParseSteps(lines, type);
        if (type == DiagramType.Er) return ParseEr(lines);
        var nodes = new List<DiagramNode>();
        var byId = new Dictionary<string, DiagramNode>(StringComparer.Ordinal);
        var declared = new HashSet<string>(StringComparer.Ordinal);
        var edges = new List<DiagramEdge>();
        var problems = new List<string>();
        bool uml = false;
        var packaged = new HashSet<string>(StringComparer.Ordinal);
        var zonePaths = new Dictionary<string, string>(StringComparer.Ordinal);
        DiagramNode Box(string name)
        {
            var id = Unquote(name);
            if (!byId.TryGetValue(id, out var n))
            {
                n = new DiagramNode { Id = id, Title = id, X = null, Y = null };
                byId[id] = n;
                nodes.Add(n);
            }
            return n;
        }
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (ReadZone(line, li, Box, zonePaths, problems))
            {
                // What a package holds is UML: the boxes it names are classes (boxes in other zones stay boxes).
                if (line.StartsWith("package ", StringComparison.Ordinal) && line.IndexOf(':') is > 0 and var colon)
                    foreach (var item in line[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        packaged.Add(Unquote(item));
                continue;
            }
            if (ReadInterface(line, Box, declared, edges)) continue;
            if (Member().Match(line) is { Success: true } m && Links(line) is null)
            {
                var n = Box(m.Groups["a"].Value);
                var text = m.Groups["text"].Value.Trim();
                // Operations have brackets; the rest are attributes.
                if (text.Contains('(')) (n.Operations ??= new()).Add(text);
                else (n.Attributes ??= new()).Add(text);
                uml = true;
                continue;
            }
            if (Links(line) is { } chain)
            {
                var a = Box(chain.First);
                for (int si = 0; si < chain.Steps.Count; si++)
                {
                var l = chain.Steps[si];
                var (style, back) = l.Groups["arrow"].Value switch
                {
                    "->" or "-->" => (EdgeStyle.Uses, false),
                    "<-" or "<--" => (EdgeStyle.Uses, true),
                    "..>" => (EdgeStyle.Depends, false),
                    "<.." => (EdgeStyle.Depends, true),
                    "--|>" => (EdgeStyle.Inherits, false),
                    "<|--" => (EdgeStyle.Inherits, true),
                    "..|>" => (EdgeStyle.Implements, false),
                    "<|.." => (EdgeStyle.Implements, true),
                    "*--" => (EdgeStyle.Contains, false),
                    "--*" => (EdgeStyle.Contains, true),
                    "o--" => (EdgeStyle.Aggregates, false),
                    "--o" => (EdgeStyle.Aggregates, true),
                    _ => (EdgeStyle.Line, false),
                };
                if (style is EdgeStyle.Inherits or EdgeStyle.Implements or EdgeStyle.Contains or EdgeStyle.Aggregates) uml = true;
                var b = Box(l.Groups["b"].Value);
                string? am = l.Groups["am"].Success ? l.Groups["am"].Value : null, bm = l.Groups["bm"].Success ? l.Groups["bm"].Value : null;
                var label = si == chain.Steps.Count - 1 ? chain.Label : "";
                edges.Add(new DiagramEdge
                {
                    From = back ? b.Id : a.Id, To = back ? a.Id : b.Id, Style = style, Label = label.Length > 0 ? label : null,
                    FromMultiplicity = back ? bm : am, ToMultiplicity = back ? am : bm,
                });
                a = b;
                }
                continue;
            }
            if (Declare().Match(line) is { Success: true } d)
            {
                // A kind of box, or a picture: "database Orders" is a box with a database drawn above its name.
                string? icon = Icons.Contains(d.Groups["kind"].Value) ? d.Groups["kind"].Value : null;
                if (!Kinds.TryGetValue(d.Groups["kind"].Value, out var kind) && icon is null)
                {
                    problems.Add($"line {li + 1} of \"text\": \"{d.Groups["kind"].Value}\" is not a kind of box it knows. Use {string.Join(", ", Kinds.Keys)}, or a picture: {string.Join(", ", Icons)}.");
                    continue;
                }
                var n = Box(d.Groups["a"].Value);
                n.Kind = icon is null ? kind : NodeKind.Box;
                n.Icon = icon ?? n.Icon;
                if (d.Groups["title"].Success) n.Title = Unquote(d.Groups["title"].Value.Trim());
                declared.Add(n.Id);
                if (kind is not (NodeKind.Box or NodeKind.Note or NodeKind.Component or NodeKind.Package)) uml = true;
                continue;
            }
            if (Lone().IsMatch(line))
            {
                Box(line);
                continue;
            }
            problems.Add($"line {li + 1} of \"text\": \"{line}\" could not be read. Write \"A -> B: label\", \"A: a member\", \"interface A\", \"zone Cloud: A, B\", \"A provides I\" or \"A\".");
        }
        // Boxes with members or class relationships are classes; plain flows are plain boxes.
        foreach (var n in nodes.Where(n => !declared.Contains(n.Id))) n.Kind = uml || packaged.Contains(n.Id) ? NodeKind.Class : NodeKind.Box;
        return (nodes, edges, problems);
    }
}

/// <summary>A box of a diagram: its left, top, width and height.</summary>
public readonly record struct DiagramBox(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CX => X + W / 2;
    public double CY => Y + H / 2;
}

/// <summary>
/// Lays boxes out in layers, as people draw diagrams: each box below the ones that lead to it (a parent above its
/// children, a step above the next), the order in each layer chosen so that the fewest lines cross, and each box pulled
/// under the boxes it links to so that the lines run straight.
/// </summary>
public static partial class DiagramLayout
{
    /// <summary>The centre of each box, in a drawing whose top left is (0, 0), and the drawing's size.</summary>
    /// <param name="links">Pairs (upper, lower): the first is drawn in an earlier layer than the second.</param>
    /// <param name="across">Layers run from left to right instead of from top to bottom.</param>
    public static (List<(double X, double Y)> Centres, double Width, double Height) Layers(IReadOnlyList<(double W, double H)> sizes,
        IReadOnlyList<(int Upper, int Lower)> links, bool across, double layerGap, double gap)
    {
        var (centres, width, height, _) = Layers(sizes, links, across, layerGap, gap, null, null);
        return (centres, width, height);
    }

    /// <summary>
    /// The same, in swim lanes: <paramref name="lanes"/> gives each box's lane (0, 1, …), and the lanes are side by side
    /// across the layers (columns when the layers run down), each at least as wide as <paramref name="laneSpans"/> asks.
    /// Also returns where each lane starts and ends across the layers.
    /// </summary>
    public static (List<(double X, double Y)> Centres, double Width, double Height, List<(double From, double To)> Lanes) Layers(
        IReadOnlyList<(double W, double H)> sizes, IReadOnlyList<(int Upper, int Lower)> links, bool across, double layerGap, double gap,
        IReadOnlyList<int>? lanes, IReadOnlyList<double>? laneSpans)
    {
        var laid = Layered(sizes, links, across, layerGap, gap, lanes, laneSpans);
        return (laid.Centres, laid.Width, laid.Height, laid.Lanes);
    }

    /// <summary>
    /// The same, with what a router needs to draw the lines layer by layer: each box's layer, where each layer runs,
    /// the places a long line passes through the layers between its ends, and the lines that lead back up a long way
    /// (they go round the outside instead, so that they do not push the boxes of the main line apart).
    /// </summary>
    public static LayeredLayout Layered(
        IReadOnlyList<(double W, double H)> sizes, IReadOnlyList<(int Upper, int Lower)> links, bool across, double layerGap, double gap,
        IReadOnlyList<int>? lanes, IReadOnlyList<double>? laneSpans)
    {
        // A line back up goes round the outside only when both its boxes are at the same edge of their layers; the
        // others pass through the layers like any long line.
        var kept = new HashSet<(int, int)>();
        for (int attempt = 0; ; attempt++)
        {
            var laid = LayeredOnce(sizes, links, across, layerGap, gap, lanes, laneSpans, kept);
            var inside = laid.Loops.Where(l => OutsideSide(laid, sizes, across, l) == 0).ToList();
            if (inside.Count == 0 || attempt >= 3) return inside.Count == 0 ? laid : LayeredOnce(sizes, links, across, layerGap, gap, lanes, laneSpans, null);
            foreach (var l in inside) kept.Add(l);
        }
    }

    /// <summary>
    /// Which edge of the layers a line back up can go round: -1 the start of each layer, 1 the end, 0 neither (one of its
    /// boxes has another box or a long line beyond it in its layer). The shorter way round when both will do.
    /// </summary>
    internal static int OutsideSide(LayeredLayout laid, IReadOnlyList<(double W, double H)> sizes, bool across, (int Upper, int Lower) loop)
    {
        double Lo(int b) => (across ? laid.Centres[b].Y : laid.Centres[b].X) - (across ? sizes[b].H : sizes[b].W) / 2;
        double Hi(int b) => (across ? laid.Centres[b].Y : laid.Centres[b].X) + (across ? sizes[b].H : sizes[b].W) / 2;
        var along = new List<(int Layer, double Lo, double Hi)>();
        for (int b = 0; b < laid.Centres.Count; b++) along.Add((laid.LayerOf[b], Lo(b), Hi(b)));
        foreach (var (key, places) in laid.Passes)
            for (int j = 0; j < places.Count; j++) along.Add((laid.LayerOf[key.Upper] + 1 + j, places[j], places[j]));
        int a = loop.Upper, b2 = loop.Lower;
        int top = Math.Min(laid.LayerOf[a], laid.LayerOf[b2]), bottom = Math.Max(laid.LayerOf[a], laid.LayerOf[b2]);
        bool FirstIn(int box) => along.Where(x => x.Layer == laid.LayerOf[box]).All(x => x.Lo >= Lo(box) - 1e-6);
        bool LastIn(int box) => along.Where(x => x.Layer == laid.LayerOf[box]).All(x => x.Hi <= Hi(box) + 1e-6);
        var span = along.Where(x => x.Layer >= top && x.Layer <= bottom).ToList();
        double low = span.Min(x => x.Lo), high = span.Max(x => x.Hi);
        bool canLow = FirstIn(a) && FirstIn(b2), canHigh = LastIn(a) && LastIn(b2);
        if (!canLow && !canHigh) return 0;
        if (!canLow) return 1;
        if (!canHigh) return -1;
        double viaLow = Lo(a) - low + Lo(b2) - low, viaHigh = high - Hi(a) + high - Hi(b2);
        return viaHigh < viaLow - 1e-6 ? 1 : -1;
    }

    private static LayeredLayout LayeredOnce(
        IReadOnlyList<(double W, double H)> sizes, IReadOnlyList<(int Upper, int Lower)> links, bool across, double layerGap, double gap,
        IReadOnlyList<int>? lanes, IReadOnlyList<double>? laneSpans, HashSet<(int, int)>? kept)
    {
        int n = sizes.Count;
        if (n == 0) return new LayeredLayout(new(), 0, 0, new(), Array.Empty<int>(), Array.Empty<(double, double)>(),
            new Dictionary<(int, int), List<double>>(), Array.Empty<(int, int)>());
        var laneOf = Enumerable.Range(0, n).Select(i => lanes is not null && i < lanes.Count ? Math.Max(0, lanes[i]) : 0).ToList();
        int laneCount = lanes is null ? 1 : Math.Max(laneOf.Max() + 1, laneSpans?.Count ?? 0);
        var span = new List<double>(sizes.Select(s => across ? s.H : s.W));
        var thick = new List<double>(sizes.Select(s => across ? s.W : s.H));
        var pairs = links.Where(l => l.Upper != l.Lower && l.Upper >= 0 && l.Lower >= 0 && l.Upper < n && l.Lower < n).Distinct().ToList();

        // Cycles are broken by turning round the links that lead back to a box being walked from.
        var outs = Enumerable.Range(0, n).Select(_ => new List<int>()).ToList();
        foreach (var (u, v) in pairs) outs[u].Add(v);
        var state = new int[n];
        var back = new HashSet<(int, int)>();
        void Walk(int u)
        {
            state[u] = 1;
            foreach (int v in outs[u])
            {
                if (state[v] == 1) back.Add((u, v));
                else if (state[v] == 0) Walk(v);
            }
            state[u] = 2;
        }
        for (int i = 0; i < n; i++) if (state[i] == 0) Walk(i);
        var dag = pairs.Select(p => back.Contains(p) ? (p.Lower, p.Upper) : (p.Upper, p.Lower)).Distinct().ToList();
        // Two lines between the same boxes pull them together twice as hard.
        var weightOf = new Dictionary<(int, int), int>();
        foreach (var l in links)
        {
            if (l.Upper == l.Lower || l.Upper < 0 || l.Lower < 0 || l.Upper >= n || l.Lower >= n) continue;
            var key = back.Contains(l) ? (l.Lower, l.Upper) : (l.Upper, l.Lower);
            weightOf[key] = weightOf.GetValueOrDefault(key) + 1;
        }

        // Layers: each box one below the lowest box that leads to it.
        var preds = Enumerable.Range(0, n).Select(_ => new List<int>()).ToList();
        var succs = Enumerable.Range(0, n).Select(_ => new List<int>()).ToList();
        foreach (var (u, v) in dag) { succs[u].Add(v); preds[v].Add(u); }
        var rank = new int[n];
        var order = new List<int>();
        var waiting = Enumerable.Range(0, n).Select(i => preds[i].Count).ToArray();
        var ready = new Queue<int>(Enumerable.Range(0, n).Where(i => waiting[i] == 0));
        while (ready.Count > 0)
        {
            int u = ready.Dequeue();
            order.Add(u);
            foreach (int v in succs[u])
            {
                rank[v] = Math.Max(rank[v], rank[u] + 1);
                if (--waiting[v] == 0) ready.Enqueue(v);
            }
        }
        // A box that only leads to others sits just above the highest of them, not at the top.
        for (int k = order.Count - 1; k >= 0; k--)
        {
            int u = order[k];
            if (preds[u].Count == 0 && succs[u].Count > 0) rank[u] = succs[u].Min(v => rank[v]) - 1;
        }

        // Long links pass through a point in each layer they cross, so that the order keeps room for them.
        var layerOf = new List<int>(rank);
        var up = Enumerable.Range(0, n).Select(_ => new List<int>()).ToList();
        var down = Enumerable.Range(0, n).Select(_ => new List<int>()).ToList();
        int Add(int layer, int lane)
        {
            layerOf.Add(layer);
            laneOf.Add(lane);
            span.Add(0);
            thick.Add(0);
            up.Add(new());
            down.Add(new());
            return layerOf.Count - 1;
        }
        var chains = new Dictionary<(int Upper, int Lower), List<int>>();
        var loops = new List<(int Upper, int Lower)>();
        foreach (var (u, v) in dag)
        {
            // A line turned round to break a loop, leading back up more than one layer, goes round the outside: it
            // takes no places in the layers between, so the boxes of the main line stay in a straight line.
            if (kept is not null && lanes is null && back.Contains((v, u)) && !pairs.Contains((u, v)) && rank[v] - rank[u] >= 2 && !kept.Contains((v, u)))
            {
                loops.Add((v, u));
                continue;
            }
            int last = u, weight = Math.Max(1, weightOf.GetValueOrDefault((u, v)));
            var chain = new List<int>();
            for (int r = rank[u] + 1; r < rank[v]; r++)
            {
                int d = Add(r, laneOf[u]);
                for (int w = 0; w < weight; w++) { down[last].Add(d); up[d].Add(last); }
                last = d;
                chain.Add(d);
            }
            for (int w = 0; w < weight; w++) { down[last].Add(v); up[v].Add(last); }
            chains[(u, v)] = chain;
        }
        int total = layerOf.Count, layerCount = layerOf.Max() + 1;
        var layers = Enumerable.Range(0, layerCount).Select(_ => new List<int>()).ToList();
        // First order: as they are met walking down from the top boxes in the order given, so that chains stay together.
        var met = new bool[total];
        void Meet(int u)
        {
            if (met[u]) return;
            met[u] = true;
            layers[layerOf[u]].Add(u);
            foreach (int v in down[u]) Meet(v);
        }
        for (int i = 0; i < n; i++) if (up[i].Count == 0) Meet(i);
        for (int i = 0; i < total; i++) Meet(i);
        // In lanes: each layer in lane order, keeping the order met within a lane.
        for (int l = 0; l < layerCount; l++) layers[l] = layers[l].OrderBy(v => laneOf[v]).ToList();

        // Fewer crossings: each box moved to the average place of its links in the layer before, down and up in turn.
        int Crossings(List<List<int>> ls)
        {
            int count = 0;
            for (int l = 0; l + 1 < ls.Count; l++)
            {
                var at = new Dictionary<int, int>();
                for (int k = 0; k < ls[l + 1].Count; k++) at[ls[l + 1][k]] = k;
                var es = new List<(int A, int B)>();
                for (int k = 0; k < ls[l].Count; k++) foreach (int v in down[ls[l][k]]) if (at.TryGetValue(v, out int b)) es.Add((k, b));
                for (int x = 0; x < es.Count; x++)
                    for (int y = x + 1; y < es.Count; y++)
                        if ((es[x].A - es[y].A) * (es[x].B - es[y].B) < 0) count++;
            }
            return count;
        }
        var best = layers.Select(l => l.ToList()).ToList();
        int fewest = Crossings(layers);
        for (int sweep = 0; sweep < 16 && fewest > 0; sweep++)
        {
            bool goingDown = sweep % 2 == 0;
            for (int step = 1; step < layerCount; step++)
            {
                int l = goingDown ? step : layerCount - 1 - step;
                var near = layers[goingDown ? l - 1 : l + 1];
                var place = new Dictionary<int, int>();
                for (int k = 0; k < near.Count; k++) place[near[k]] = k;
                var current = layers[l];
                var keyed = current.Select((v, k) =>
                {
                    var linked = (goingDown ? up[v] : down[v]).Where(place.ContainsKey).ToList();
                    return (v, key: linked.Count == 0 ? k : linked.Average(x => (double)place[x]), k);
                }).OrderBy(x => laneOf[x.v]).ThenBy(x => x.key).ThenBy(x => x.k).Select(x => x.v).ToList();
                layers[l] = keyed;
            }
            int c = Crossings(layers);
            if (c < fewest)
            {
                fewest = c;
                best = layers.Select(x => x.ToList()).ToList();
            }
        }
        layers = best;
        // Then two neighbours in a layer swapped wherever that alone takes a crossing away.
        for (int round = 0; round < 12 && fewest > 0; round++)
        {
            bool better = false;
            foreach (var l in layers)
                for (int k = 0; k + 1 < l.Count; k++)
                {
                    if (laneOf[l[k]] != laneOf[l[k + 1]]) continue;
                    (l[k], l[k + 1]) = (l[k + 1], l[k]);
                    int c = Crossings(layers);
                    if (c < fewest) { fewest = c; better = true; }
                    else (l[k], l[k + 1]) = (l[k + 1], l[k]);
                }
            if (!better) break;
        }

        // Places along each layer: packed in order, then each box pulled towards its links, keeping the order and gaps.
        var pos = new double[total];
        double Separation(int a, int b) => (span[a] + span[b]) / 2 + (a < n && b < n ? gap : a < n || b < n ? gap * 0.5 : gap * 0.35);
        // Each lane on its own: its boxes pulled only towards boxes in the same lane.
        for (int lane = 0; lane < laneCount; lane++)
        {
        int thisLane = lane;
        var rows = layers.Select(l => l.Where(v => laneOf[v] == thisLane).ToList()).ToList();
        foreach (var l in rows)
        {
            double x = 0;
            for (int k = 0; k < l.Count; k++)
            {
                if (k > 0) x += Separation(l[k - 1], l[k]);
                pos[l[k]] = x;
            }
            double mid = x / 2;
            foreach (int v in l) pos[v] -= mid;
        }
        // The last round goes down, so that a box with one link above sits straight under it.
        for (int round = 0; round < 9; round++)
        {
            bool goingDown = round % 2 == 0, both = round == 8;
            for (int step = 0; step < layerCount; step++)
            {
                int l = goingDown ? step : layerCount - 1 - step;
                var row = rows[l];
                var wanted = new double[row.Count];
                var weight = new double[row.Count];
                for (int k = 0; k < row.Count; k++)
                {
                    int v = row[k];
                    var linked = (both ? up[v].Concat(down[v]) : goingDown ? up[v] : down[v]).Where(x => laneOf[x] == thisLane).ToList();
                    wanted[k] = linked.Count == 0 ? pos[v] : linked.Average(x => pos[x]);
                    weight[k] = v < n ? 1 : 2;
                }
                var offsets = new double[row.Count];
                for (int k = 1; k < row.Count; k++) offsets[k] = offsets[k - 1] + Separation(row[k - 1], row[k]);
                var fit = Increasing(wanted.Select((w, k) => w - offsets[k]).ToArray(), weight);
                for (int k = 0; k < row.Count; k++) pos[row[k]] = fit[k] + offsets[k];
            }
        }

        // Then straight where there is room, as people draw: a long line runs straight down through the layers it
        // crosses, and a box with one link stronger than its others sits square to the box at its other end.
        var rowOf = new Dictionary<int, (List<int> Row, int At)>();
        foreach (var row in rows) for (int k = 0; k < row.Count; k++) rowOf[row[k]] = (row, k);
        bool Room(int v, double p)
        {
            var (row, k) = rowOf[v];
            return (k == 0 || pos[row[k - 1]] + Separation(row[k - 1], v) <= p + 1e-6)
                && (k == row.Count - 1 || pos[row[k + 1]] - Separation(v, row[k + 1]) >= p - 1e-6);
        }
        foreach (var chain in chains.Values.Where(c => c.Count > 0 && c.All(d => laneOf[d] == thisLane)).OrderByDescending(c => c.Count))
        {
            int upper = up[chain[0]][0], lower = down[chain[^1]][0];
            var tries = new List<double>();
            if (laneOf[upper] == thisLane) tries.Add(pos[upper]);
            if (laneOf[lower] == thisLane) tries.Add(pos[lower]);
            tries.Add(chain.Average(d => pos[d]));
            foreach (double p in tries)
                if (chain.All(d => Room(d, p))) { foreach (int d in chain) pos[d] = p; break; }
        }
        var square = new HashSet<int>();
        var strongest = new Dictionary<int, int>();
        for (int v = 0; v < n; v++)
        {
            if (laneOf[v] != thisLane) continue;
            var counts = up[v].Concat(down[v]).Where(x => laneOf[x] == thisLane).GroupBy(x => x).Select(g => (Other: g.Key, Count: g.Count()))
                .OrderByDescending(x => x.Count).ToList();
            if (counts.Count > 0 && (counts.Count == 1 || counts[0].Count > counts[1].Count)) strongest[v] = counts[0].Other;
        }
        foreach (var (v, other) in strongest.OrderByDescending(x => up[x.Key].Concat(down[x.Key]).Count(o => o == x.Value)).ThenBy(x => x.Key))
        {
            if (Math.Abs(pos[v] - pos[other]) < 1e-6) { square.Add(v); square.Add(other); continue; }
            // Only the box whose strongest link this is moves: a box linked to many stays where they balance it.
            if (!square.Contains(v) && Room(v, pos[other])) pos[v] = pos[other];
            else continue;
            square.Add(v);
            square.Add(other);
        }
        // A box with a single link to the layer above sits straight under the box (or line) it comes from; then one with
        // a single link to the layer below straight over it; where there is room, and never to suit a fork or a join
        // bar, whose lines spread along it.
        bool BarLike(int x) => x < n && (across ? sizes[x].H > 6 * sizes[x].W : sizes[x].W > 6 * sizes[x].H);
        foreach (bool fromAbove in new[] { true, false })
            foreach (var row in fromAbove ? rows : Enumerable.Reverse(rows))
                foreach (int v in row)
                {
                    if (v >= n || laneOf[v] != thisLane || square.Contains(v)) continue;
                    var near = (fromAbove ? up[v] : down[v]).Distinct().ToList();
                    if (near.Count != 1 || laneOf[near[0]] != thisLane || BarLike(near[0])) continue;
                    double p = pos[near[0]];
                    if (Math.Abs(pos[v] - p) > 1e-6 && Room(v, p))
                    {
                        pos[v] = p;
                        square.Add(v);
                    }
                }
        }

        // The lanes side by side, each as wide as its boxes need (or its name asks), its boxes in its middle.
        var laneBounds = new List<(double From, double To)>();
        if (lanes is not null)
        {
            double at = 0;
            for (int lane = 0; lane < laneCount; lane++)
            {
                var members = Enumerable.Range(0, total).Where(v => laneOf[v] == lane).ToList();
                double lo = members.Count > 0 ? members.Min(v => pos[v] - span[v] / 2) : 0;
                double hi = members.Count > 0 ? members.Max(v => pos[v] + span[v] / 2) : 0;
                double width = Math.Max(hi - lo + gap, laneSpans is not null && lane < laneSpans.Count ? laneSpans[lane] : 0);
                double shift = at + (width - (hi - lo)) / 2 - lo;
                foreach (int v in members) pos[v] += shift;
                laneBounds.Add((at, at + width));
                at += width;
            }
        }

        // Layer by layer: each as thick as its thickest box.
        var layerThick = layers.Select(l => l.Select(v => thick[v]).DefaultIfEmpty(0).Max()).ToList();
        var layerTop = new double[layerCount];
        for (int l = 1; l < layerCount; l++) layerTop[l] = layerTop[l - 1] + layerThick[l - 1] + layerGap;
        double minAlong = lanes is not null ? 0 : Enumerable.Range(0, total).Min(v => pos[v] - span[v] / 2);
        double maxAlong = lanes is not null ? laneBounds[^1].To : Enumerable.Range(0, total).Max(v => pos[v] + span[v] / 2);
        double depth = layerTop[^1] + layerThick[^1];
        var centres = new List<(double X, double Y)>();
        for (int i = 0; i < n; i++)
        {
            double along = pos[i] - minAlong, layer = layerTop[layerOf[i]] + layerThick[layerOf[i]] / 2;
            centres.Add(across ? (layer, along) : (along, layer));
        }
        var bands = Enumerable.Range(0, layerCount).Select(l => (layerTop[l], layerTop[l] + layerThick[l])).ToList();
        var passes = chains.ToDictionary(c => c.Key, c => c.Value.Select(d => pos[d] - minAlong).ToList());
        var layerOfBox = layerOf.Take(n).ToList();
        return across
            ? new LayeredLayout(centres, depth, maxAlong - minAlong, laneBounds, layerOfBox, bands, passes, loops)
            : new LayeredLayout(centres, maxAlong - minAlong, depth, laneBounds, layerOfBox, bands, passes, loops);
    }

    /// <summary>The non-decreasing values nearest to <paramref name="values"/> (least squares, weighted): pooled neighbours.</summary>
    public static double[] Increasing(double[] values, double[] weights)
    {
        var blocks = new List<(double Mean, double Weight, int Count)>();
        for (int i = 0; i < values.Length; i++)
        {
            var b = (Mean: values[i], Weight: weights[i], Count: 1);
            while (blocks.Count > 0 && blocks[^1].Mean > b.Mean)
            {
                var p = blocks[^1];
                blocks.RemoveAt(blocks.Count - 1);
                double w = p.Weight + b.Weight;
                b = ((p.Mean * p.Weight + b.Mean * b.Weight) / w, w, p.Count + b.Count);
            }
            blocks.Add(b);
        }
        var result = new double[values.Length];
        int at = 0;
        foreach (var b in blocks) for (int k = 0; k < b.Count; k++) result[at++] = b.Mean;
        return result;
    }
}

/// <summary>
/// Right-angled lines between diagram boxes that go round the other boxes: the shortest way through the channels between
/// them, with as few bends as it can, leaving and arriving square to a side, and not running along a line drawn before.
/// </summary>
public sealed class DiagramRouter
{
    private readonly IReadOnlyList<DiagramBox> _boxes;
    private readonly double _margin, _bend, _reach;
    private readonly double[] _xs, _ys;
    private readonly bool[] _blockedH, _blockedV;
    // What earlier lines took, and by which group: lines of one group (the children of one parent, say) may share.
    private readonly Dictionary<long, List<int>> _usedEdges = new();
    private readonly Dictionary<(int Box, int Side, int Slot), List<int>> _usedPorts = new();
    private readonly int[] _crossH, _crossV;
    private int _groups = -10;
    /// <summary>
    /// The places on a side where lines may meet it: the middle, and one each side of it at the same distance on every
    /// box (so that boxes in a line share them and lines between them run straight); closer on a small box.
    /// </summary>
    private static readonly double[] Slots = { 0, -1, 1 };
    private double SlotAt(double start, double length, int slot) => start + length / 2 + Slots[slot] * Math.Min(_bend * 0.6, length * 0.3);

    /// <param name="reach">
    /// How far a line runs straight out of a box (or into it) before it may turn: at least the margin, and room for an
    /// arrowhead when that is more, so that no arrow bends right at its head.
    /// </param>
    public DiagramRouter(IReadOnlyList<DiagramBox> boxes, double margin, double bend, double reach = 0)
    {
        _boxes = boxes;
        _margin = margin;
        _bend = bend;
        _reach = Math.Max(margin, reach);
        var xs = new SortedSet<double>();
        var ys = new SortedSet<double>();
        static double R(double v) => Math.Round(v, 2);
        foreach (var b in boxes)
        {
            xs.Add(R(b.X - margin)); xs.Add(R(b.Right + margin));
            ys.Add(R(b.Y - margin)); ys.Add(R(b.Bottom + margin));
            xs.Add(R(b.X - _reach)); xs.Add(R(b.Right + _reach));
            ys.Add(R(b.Y - _reach)); ys.Add(R(b.Bottom + _reach));
            for (int slot = 0; slot < Slots.Length; slot++) { xs.Add(R(SlotAt(b.X, b.W, slot))); ys.Add(R(SlotAt(b.Y, b.H, slot))); }
        }
        if (boxes.Count > 0)
        {
            xs.Add(R(boxes.Min(b => b.X) - margin * 3)); xs.Add(R(boxes.Max(b => b.Right) + margin * 3));
            ys.Add(R(boxes.Min(b => b.Y) - margin * 3)); ys.Add(R(boxes.Max(b => b.Bottom) + margin * 3));
        }
        // Lines down the middle of each channel, so that a line between two boxes keeps clear of both.
        static double[] WithMiddles(SortedSet<double> set)
        {
            var list = set.ToList();
            var all = new SortedSet<double>(list);
            for (int i = 1; i < list.Count; i++) if (list[i] - list[i - 1] > 4) all.Add(R((list[i] + list[i - 1]) / 2));
            return all.ToArray();
        }
        _xs = WithMiddles(xs);
        _ys = WithMiddles(ys);
        int nx = _xs.Length, ny = _ys.Length;
        _blockedH = new bool[nx * ny];
        _blockedV = new bool[nx * ny];
        _crossH = new int[nx * ny];
        _crossV = new int[nx * ny];
        Array.Fill(_crossH, -1);
        Array.Fill(_crossV, -1);
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                if (i + 1 < nx) _blockedH[j * nx + i] = boxes.Any(b => Inside(b, _ys[j], _xs[i], _xs[i + 1], horizontal: true));
                if (j + 1 < ny) _blockedV[j * nx + i] = boxes.Any(b => Inside(b, _xs[i], _ys[j], _ys[j + 1], horizontal: false));
            }
    }

    private bool Inside(DiagramBox b, double at, double from, double to, bool horizontal)
    {
        const double E = 0.01;
        double lo = (horizontal ? b.Y : b.X) - _margin, hi = (horizontal ? b.Bottom : b.Right) + _margin;
        double start = (horizontal ? b.X : b.Y) - _margin, end = (horizontal ? b.Right : b.Bottom) + _margin;
        return at > lo + E && at < hi - E && from < end - E && to > start + E;
    }

    /// <summary>Sides: 0 top, 1 right, 2 bottom, 3 left. Where a port is on the box, and where it meets the channel outside.</summary>
    private ((double X, double Y) On, (double X, double Y) Out, int Dir) Port(int box, int side, int slot)
    {
        var b = _boxes[box];
        double x = Math.Round(SlotAt(b.X, b.W, slot), 2), y = Math.Round(SlotAt(b.Y, b.H, slot), 2);
        return side switch
        {
            0 => ((x, b.Y), (x, b.Y - _reach), 3),
            1 => ((b.Right, y), (b.Right + _reach, y), 0),
            2 => ((x, b.Bottom), (x, b.Bottom + _reach), 2),
            _ => ((b.X, y), (b.X - _reach, y), 1),
        };
    }

    // Directions: 0 +x, 1 -x, 2 +y, 3 -y.
    private static readonly (int Dx, int Dy)[] Steps = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    /// <summary>A route from one box to another: its points, from a side of the first to a side of the second.</summary>
    /// <param name="fromSide">The side the line should leave by (0 top, 1 right, 2 bottom, 3 left), or -1 for any: another costs as much as a bend or so.</param>
    /// <param name="toSide">The side it should arrive by.</param>
    /// <param name="group">Lines of the same group (0 or more) may share ports and channels: a parent's children joining one trunk. -1: a group of its own.</param>
    public List<(double X, double Y)> Route(int from, int to, int fromSide = -1, int toSide = -1, int group = -1)
    {
        if (group < 0) group = _groups--;
        int nx = _xs.Length, ny = _ys.Length;
        int Find(double[] a, double v) { int k = Array.BinarySearch(a, Math.Round(v, 2)); return k >= 0 ? k : -1; }
        var g = new double[nx * ny * 4];
        Array.Fill(g, double.PositiveInfinity);
        var parent = new int[nx * ny * 4];
        Array.Fill(parent, -1);
        var queue = new PriorityQueue<int, double>();
        var goals = new List<(int Node, int Inward, double Cost, (double X, double Y) On, (int Side, int Slot) Port)>();
        var starts = new Dictionary<int, ((double X, double Y) On, (int Side, int Slot) Port)>();
        for (int side = 0; side < 4; side++)
            for (int slot = 0; slot < Slots.Length; slot++)
            {
                double extra = (slot == 0 ? 0 : _bend * 0.15) + (toSide >= 0 && side != toSide ? _bend * 1.2 : 0);
                var (on, outside, dir) = Port(to, side, slot);
                int ti = Find(_xs, outside.X), tj = Find(_ys, outside.Y);
                if (ti >= 0 && tj >= 0)
                {
                    int inward = dir ^ 1;
                    goals.Add((tj * nx + ti, inward, extra + _reach + (Taken(_usedPorts, (to, side, slot), group) ? _bend * 2 : 0), on, (side, slot)));
                }
            }
        double H(int node)
        {
            double x = _xs[node % nx], y = _ys[node / nx], h = double.PositiveInfinity;
            foreach (var goal in goals) h = Math.Min(h, Math.Abs(x - _xs[goal.Node % nx]) + Math.Abs(y - _ys[goal.Node / nx]));
            return h;
        }
        if (goals.Count == 0) return Straight(from, to);
        for (int side = 0; side < 4; side++)
            for (int slot = 0; slot < Slots.Length; slot++)
            {
                var (on, outside, dir) = Port(from, side, slot);
                int si = Find(_xs, outside.X), sj = Find(_ys, outside.Y);
                if (si < 0 || sj < 0) continue;
                int node = sj * nx + si, state = node * 4 + dir;
                double cost = _reach + (slot == 0 ? 0 : _bend * 0.15) + (Taken(_usedPorts, (from, side, slot), group) ? _bend * 2 : 0)
                    + (fromSide >= 0 && side != fromSide ? _bend * 1.2 : 0);
                if (cost < g[state])
                {
                    g[state] = cost;
                    starts[state] = (on, (side, slot));
                    queue.Enqueue(state, cost + H(node));
                }
            }
        double bestCost = double.PositiveInfinity;
        int bestState = -1, bestGoal = -1;
        while (queue.TryDequeue(out int state, out double f))
        {
            if (f >= bestCost) break;
            double cost = g[state];
            if (f > cost + H(state / 4) + 1e-6) continue;
            int node = state / 4, dir = state % 4, i = node % nx, j = node / nx;
            for (int k = 0; k < goals.Count; k++)
            {
                if (goals[k].Node != node) continue;
                double total = cost + goals[k].Cost + (dir == goals[k].Inward ? 0 : _bend);
                if (total < bestCost) { bestCost = total; bestState = state; bestGoal = k; }
            }
            for (int d = 0; d < 4; d++)
            {
                if (d == (dir ^ 1)) continue;
                int ni = i + Steps[d].Dx, nj = j + Steps[d].Dy;
                if (ni < 0 || nj < 0 || ni >= nx || nj >= ny) continue;
                bool horizontal = d < 2;
                int segment = horizontal ? j * nx + Math.Min(i, ni) : Math.Min(j, nj) * nx + i;
                if (horizontal ? _blockedH[segment] : _blockedV[segment]) continue;
                double length = horizontal ? Math.Abs(_xs[ni] - _xs[i]) : Math.Abs(_ys[nj] - _ys[j]);
                int next = nj * nx + ni;
                double step = length + (d == dir ? 0 : _bend);
                if (_usedEdges.TryGetValue(Key(segment, horizontal), out var users) && users.Any(u => u != group)) step += length * 2 * users.Count(u => u != group) + _bend * 0.3;
                int crossing = horizontal ? _crossV[next] : _crossH[next];
                if (crossing != -1 && crossing != group) step += _bend * 0.3;
                int ns = next * 4 + d;
                if (cost + step < g[ns])
                {
                    g[ns] = cost + step;
                    parent[ns] = state;
                    queue.Enqueue(ns, g[ns] + H(next));
                }
            }
        }
        if (bestState < 0) return Straight(from, to);
        // Back from the end, then the points where the line turns.
        var states = new List<int>();
        for (int s = bestState; s >= 0; s = parent[s]) states.Add(s);
        states.Reverse();
        var start = starts[states[0]];
        var points = new List<(double X, double Y)> { start.On };
        foreach (int s in states) points.Add((_xs[s / 4 % nx], _ys[s / 4 / nx]));
        points.Add(goals[bestGoal].On);
        // Remember the way taken, so that later lines keep off it.
        Use(_usedPorts, (from, start.Port.Side, start.Port.Slot), group);
        Use(_usedPorts, (to, goals[bestGoal].Port.Side, goals[bestGoal].Port.Slot), group);
        for (int k = 1; k < states.Count; k++)
        {
            int a = states[k - 1] / 4, b = states[k] / 4;
            bool horizontal = a / nx == b / nx;
            int segment = horizontal ? a / nx * nx + Math.Min(a % nx, b % nx) : Math.Min(a / nx, b / nx) * nx + a % nx;
            var key = Key(segment, horizontal);
            Use(_usedEdges, key, group);
            var marks = horizontal ? _crossH : _crossV;
            marks[a] = marks[a] == -1 || marks[a] == group ? group : int.MinValue;
            marks[b] = marks[b] == -1 || marks[b] == group ? group : int.MinValue;
        }
        return Simplify(points);
    }

    private static long Key(int segment, bool horizontal) => segment * 2L + (horizontal ? 1 : 0);

    private static bool Taken<TKey>(Dictionary<TKey, List<int>> used, TKey key, int group) where TKey : notnull =>
        used.TryGetValue(key, out var users) && users.Any(u => u != group);

    private static void Use<TKey>(Dictionary<TKey, List<int>> used, TKey key, int group) where TKey : notnull
    {
        if (!used.TryGetValue(key, out var users)) used[key] = users = new List<int>();
        if (!users.Contains(group)) users.Add(group);
    }

    /// <summary>When there is no way round: straight from the side of one box facing the other.</summary>
    private List<(double X, double Y)> Straight(int from, int to)
    {
        var a = _boxes[from];
        var b = _boxes[to];
        return new() { (a.CX, a.CY), (b.CX, b.CY) };
    }

    /// <summary>Only the points where the line turns.</summary>
    internal static List<(double X, double Y)> Simplify(List<(double X, double Y)> points)
    {
        var kept = new List<(double X, double Y)>();
        foreach (var p in points)
        {
            if (kept.Count > 0 && Math.Abs(kept[^1].X - p.X) < 0.01 && Math.Abs(kept[^1].Y - p.Y) < 0.01) continue;
            if (kept.Count >= 2)
            {
                var a = kept[^2];
                var b = kept[^1];
                bool straight = (Math.Abs(a.X - b.X) < 0.01 && Math.Abs(b.X - p.X) < 0.01) || (Math.Abs(a.Y - b.Y) < 0.01 && Math.Abs(b.Y - p.Y) < 0.01);
                if (straight) kept[^1] = p;
                else kept.Add(p);
            }
            else kept.Add(p);
        }
        return kept;
    }
}
