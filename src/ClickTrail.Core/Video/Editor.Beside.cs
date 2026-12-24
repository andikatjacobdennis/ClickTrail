namespace ClickTrail.Core.Video;

/// <summary>The small diagrams beside the code: its classes with how much they lean on each other, and what a file of infrastructure makes.</summary>
internal sealed partial class EditorDrawing
{
    private sealed record Node(string Name, string? Kind, string? Icon, IReadOnlyList<string> Members);
    private sealed record Edge(string From, string To, EdgeStyle Style, string? Label);

    private sealed class Small
    {
        public Dictionary<string, Figure> Boxes { get; } = new(StringComparer.Ordinal);
        public Dictionary<Edge, (List<Figure> Parts, Figure? Label)> Lines { get; } = new();
        public HashSet<object> Shown { get; } = new();
        public string? Lit { get; set; }
    }

    private const double NodeText = 25;
    private const int MostNodes = 9;

    private static bool Kind(Edge e) => e.Style is EdgeStyle.Inherits or EdgeStyle.Implements;

    /// <summary>The classes or resources and what goes between them, laid out in both ways: from the top down, and from left to right.</summary>
    private sealed record Graph(IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges)
    {
        public IReadOnlyList<(double W, double H)> Sizes { get; } = Nodes.Select(n => (
            Math.Max(150, Math.Max(n.Name.Length * NodeText * 0.57 + (n.Icon is null ? 0 : 40), Math.Max((n.Kind?.Length ?? 0) * 20 * 0.52 + (n.Icon is null ? 0 : 40), n.Members.Select(m => m.Length * 20 * FigureKit.CodeLetter).DefaultIfEmpty(0).Max())) + 40),
            56.0 + (n.Kind is null ? 0 : 24) + (n.Members.Count > 0 ? 14 + n.Members.Count * 27 : 0))).ToList();

        /// <summary>What a class is made from stands over it; what it uses stands under it.</summary>
        public IReadOnlyList<(int Upper, int Lower)> Pairs { get; } = Edges.Select(e =>
        {
            int from = Nodes.ToList().FindIndex(n => n.Name == e.From), to = Nodes.ToList().FindIndex(n => n.Name == e.To);
            return Kind(e) ? (to, from) : (from, to);
        }).ToList();

        private LayeredLayout? _down, _over;
        public LayeredLayout Lay(bool across) => across ? _over ??= DiagramLayout.Layered(Sizes, Pairs, true, 92, 28, null, null) : _down ??= DiagramLayout.Layered(Sizes, Pairs, false, 84, 28, null, null);

        /// <summary>How high a panel of this width has to be so that everything in it can be read.</summary>
        public double High(double w, double least)
        {
            if (Nodes.Count == 0) return least;
            var ways = new[] { false, true }.Select(a => Lay(a)).Select(l => (Fit: Math.Min(1, (w - 40) / l.Width), l.Height)).ToList();
            var (fit, high) = ways.Where(x => x.Fit >= 0.88).OrderBy(x => x.Height * x.Fit).Append(ways.OrderByDescending(x => x.Fit).First()).First();
            return Math.Clamp(high * fit + Head + 26, least, 620);
        }
    }

    /// <summary>Boxes and lines laid out in a panel.</summary>
    private Small Laid(Side side, Figure panel, Graph graph, string what)
    {
        var made = new Small();
        var (nodes, edges) = graph;
        if (nodes.Count == 0) return made;
        double left = side.Left + 20, top = side.Top + Head + 4, w = side.W - 40, h = side.H - Head - 22;
        var sizes = graph.Sizes;
        var pairs = graph.Pairs;
        double Fit(LayeredLayout l) => Math.Min(1.45, Math.Min(w / l.Width, h / l.Height));
        LayeredLayout down = graph.Lay(false), over = graph.Lay(true);
        bool across = Fit(over) > Fit(down) * 1.12;
        var laid = across ? over : down;
        double k = Fit(laid);
        if (k * 20 < 16.5) _notes.Add($"The {what} beside the code are too many to read ({nodes.Count}): show fewer.");
        double x0 = left + (w - laid.Width * k) / 2, y0 = top + (h - laid.Height * k) / 2;
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            double x = x0 + laid.Centres[i].X * k, y = y0 + laid.Centres[i].Y * k, bw = sizes[i].W * k, bh = sizes[i].H * k;
            var box = _sheet.Box(x, y, bw, bh, "", "head", "line").On(panel);
            (box.Corner, box.Layer, box.Name) = (8 * k, 2, $"{(what == "classes" ? "class" : "resource")} {n.Name}");
            double inner = x + (n.Icon is null ? 0 : 20 * k), wide = bw - 20 - (n.Icon is null ? 0 : 40 * k), line = y - bh / 2 + (n.Kind is null ? 28 : 21) * k;
            if (n.Icon is { } icon)
            {
                var sign = _sheet.Icon(x - bw / 2 + 32 * k, y - bh / 2 + (n.Kind is null ? 28 : 40) * k, 32 * k, icon, "ink").On(box);
                sign.Layer = 3;
            }
            if (n.Kind is { } kind)
            {
                var small = _sheet.Label(inner, line, wide, what == "classes" ? $"«{kind}»" : kind, 20 * k, "ink").On(box);
                small.Layer = 3;
                line += 30 * k;
            }
            var name = _sheet.Label(inner, line, wide, n.Name, NodeText * k, "ink", "center", "semibold").On(box);
            (name.Layer, name.Name) = (3, box.Name + " name");
            line += 27 * k;
            if (n.Members.Count > 0)
            {
                var rule = _sheet.Line(x - bw / 2, line - 2 * k, x + bw / 2, line - 2 * k, "line", 1.5).On(box);
                rule.Layer = 3;
                for (int m = 0; m < n.Members.Count; m++)
                {
                    var member = _sheet.Label(x - bw / 2 + 12 * k, line + (m + 0.75) * 27 * k, bw - 20 * k, n.Members[m], 20 * k, "ink", "left", "code").On(box);
                    member.Layer = 3;
                }
            }
            made.Boxes[n.Name] = box;
        }
        for (int e = 0; e < edges.Count; e++)
        {
            var edge = edges[e];
            var (upper, lower) = pairs[e];
            Figure from = made.Boxes[edge.From], to = made.Boxes[edge.To];
            var parts = new List<Figure>();
            string head = edge.Style switch { EdgeStyle.Inherits or EdgeStyle.Implements => "triangle", EdgeStyle.Line => "none", _ => "open" };
            var stops = new List<Figure>();
            // A long line goes through the layers between its ends where the layout keeps room for it.
            if (laid.Passes.TryGetValue((upper, lower), out var passes))
                for (int j = 0; j < passes.Count; j++)
                {
                    var band = laid.Bands[laid.LayerOf[upper] + 1 + j];
                    double along = (band.From + band.To) / 2;
                    var stop = _sheet.Box(x0 + (across ? along : passes[j]) * k, y0 + (across ? passes[j] : along) * k, 0.1, 0.1, "", "none", "none").On(panel);
                    stop.Shape = "none";
                    stops.Add(stop);
                }
            if (Kind(edge)) stops.Reverse();
            bool back = laid.LayerOf[upper] >= laid.LayerOf[lower], both = edges.Any(o => o != edge && o.From == edge.To && o.To == edge.From || o != edge && o.From == edge.From && o.To == edge.To);
            var way = new List<Figure> { from };
            way.AddRange(stops);
            way.Add(to);
            for (int j = 0; j + 1 < way.Count; j++)
            {
                bool tip = j + 2 == way.Count;
                var link = _sheet.Link(way[j], way[j + 1], back || both ? "arc" : Kind(edge) && stops.Count == 0 ? "elbow" : "straight", Kind(edge) ? "soft" : "ink", 2.6, tip ? head : "none").On(panel);
                (link.Dashed, link.Layer, link.Bend) = (edge.Style is EdgeStyle.Implements or EdgeStyle.Depends, 1, back ? 0.35 : 0.16);
                if (j == 0 && edge.Style is EdgeStyle.Contains) link.Tail = "diamond";
                if (j == 0 && edge.Style is EdgeStyle.Aggregates) link.Tail = "hollow";
                if (Kind(edge) && !back && !both && stops.Count == 0) (link.FromSide, link.ToSide) = across ? ("left", "right") : ("top", "bottom");
                if (stops.Count > 0) link.Gap = 0;
                link.Name = $"{(what == "classes" ? "link" : "needs")} {edge.From} {edge.To}" + (Kind(edge) ? " kind" : "");
                parts.Add(link);
            }
            Figure? label = null;
            if (edge.Label is not null)
            {
                // In the middle of the way: on its middle part, or where two of its parts meet.
                label = _sheet.On(parts[(parts.Count - 1) / 2], edge.Label, 20, parts.Count % 2 == 1 ? 0.5 : 1, 130).On(panel);
                (label.Fill, label.H, label.Name) = ("panel", 36, $"count {edge.From} {edge.To}");
            }
            made.Lines[edge] = (parts, label);
        }
        return made;
    }

    private static void Shown(Small d, object key, IEnumerable<Figure?> figures, bool wanted, double at, bool start)
    {
        if (d.Shown.Contains(key) == wanted) { if (start && !wanted) foreach (var f in figures) if (f is not null) f.Opacity = 0; return; }
        foreach (var f in figures)
        {
            if (f is null) continue;
            if (start) f.Opacity = wanted ? 1 : 0;
            else f.Fade(at, wanted ? 1 : 0, 0.35);
        }
        if (wanted) d.Shown.Add(key); else d.Shown.Remove(key);
    }

    private static void Light(Small d, string? name, double at)
    {
        if (d.Lit == name) return;
        if (d.Lit is { } old && d.Boxes.TryGetValue(old, out var was)) was.Paint(at, "head", "line", thick: 2);
        if (name is not null && d.Boxes.TryGetValue(name, out var now)) now.Paint(at, "accent-soft", "accent", thick: 4);
        d.Lit = name;
    }

    // ------------------------------------------------------------------ classes

    private Small? _drawnClasses;
    private Graph? _classGraph, _resourceGraph;
    private readonly HashSet<string> _given = new(StringComparer.Ordinal);

    private Graph ClassGraph()
    {
        var nodes = new List<Node>();
        var edges = new List<Edge>();
        if (_e.Classes is { Count: > 0 } lines)
        {
            var (boxes, links, _) = Diagrams.Parse(lines);
            foreach (var b in boxes)
            {
                var members = b.Lines.Concat(b.Attributes ?? new()).Concat(b.Operations ?? new()).Take(4).ToList();
                nodes.Add(new Node(b.Title.Length > 0 ? b.Title : b.Id, b.Kind == NodeKind.Interface ? "interface" : b.Kind == NodeKind.Abstract ? "abstract" : null, null, members));
                _given.Add(nodes[^1].Name);
            }
            string Name(string id) => boxes.FirstOrDefault(b => b.Id == id) is { } b ? b.Title.Length > 0 ? b.Title : b.Id : id;
            foreach (var l in links)
            {
                string from = Name(l.From), to = Name(l.To);
                bool counted = l.Style is not (EdgeStyle.Inherits or EdgeStyle.Implements) && _walk.Readers.Any(r => r.Uses.Any(u => u.Style == EdgeStyle.Uses && u.From == from && u.To == to));
                if (from != to) edges.Add(new Edge(from, to, l.Style, counted ? "" : l.Label));
            }
        }
        else
        {
            // Every class there is at any time has its place from the start, so that none moves when another comes.
            foreach (var r in _walk.Readers)
            {
                foreach (var c in r.Classes) if (nodes.All(n => n.Name != c.Name)) nodes.Add(new Node(c.Name, c.Kind is "interface" or "enum" or "record" ? c.Kind : c.Abstract ? "abstract" : null, null, Array.Empty<string>()));
                foreach (var u in r.Uses) if (u.From != u.To && edges.All(e => e.From != u.From || e.To != u.To || e.Style != u.Style)) edges.Add(new Edge(u.From, u.To, u.Style, u.Style == EdgeStyle.Uses ? "" : null));
            }
            if (nodes.Count > MostNodes)
            {
                _notes.Add($"There are {nodes.Count} classes in the code; the first {MostNodes} are drawn. Give \"classes\" as lines to choose them.");
                nodes.RemoveRange(MostNodes, nodes.Count - MostNodes);
                edges.RemoveAll(e => nodes.All(n => n.Name != e.From) || nodes.All(n => n.Name != e.To));
            }
        }
        return new Graph(nodes, edges);
    }

    private void ClassesPanel(Side side)
    {
        _drawnClasses = Laid(side, PanelBox(side, "Classes", "box"), _classGraph!, "classes");
        ClassesAt(null, _walk.States[0], 0);
    }

    private void ClassesNow(EditorState before, EditorState after, double at)
    {
        if (_drawnClasses is null) return;
        ClassesAt(before, after, at);
        LitClass(after, at);
    }

    /// <summary>
    /// The classes and their lines as the code has them now: a line is as thick as the uses are many. Each changes when the line
    /// of code that changes it is done; without a state before, it is how they are at the start.
    /// </summary>
    private void ClassesAt(EditorState? before, EditorState s, double end)
    {
        if (_drawnClasses is not { } d) return;
        bool start = before is null;
        CodeReader reader = _walk.ReaderOf(s), old = before is null ? reader : _walk.ReaderOf(before);
        double When(EditorState? state, IEnumerable<(int File, int Line)> lines) =>
            state is null ? -1 : lines.Select(l => _doneAt.GetValueOrDefault(state.Files[l.File][l.Line - 1].Id, -1)).DefaultIfEmpty(-1).Max();
        var times = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (name, box) in d.Boxes)
        {
            CodeClass? now = reader.Classes.FirstOrDefault(c => c.Name == name), was = old.Classes.FirstOrDefault(c => c.Name == name);
            double when = now is not null && was is null ? When(s, new[] { (now.File, now.From) }) : was is not null && now is null ? When(before, new[] { (was.File, was.From) }) : -1;
            times[name] = when < 0 ? end : when;
            Shown(d, name, new[] { box }, _given.Contains(name) || now is not null, times[name], start);
        }
        foreach (var (edge, (parts, label)) in d.Lines)
        {
            CodeUse? Of(CodeReader r) => r.Uses.FirstOrDefault(u => u.From == edge.From && u.To == edge.To && (u.Style == edge.Style || _given.Count > 0 && u.Style == EdgeStyle.Uses && edge.Style is not (EdgeStyle.Inherits or EdgeStyle.Implements)));
            CodeUse? use = Of(reader), had = Of(old);
            bool there = use is not null || _given.Contains(edge.From) && _given.Contains(edge.To);
            double at = Math.Max(When(s, use?.Places.Select(p => (p.File, p.Line)) ?? Array.Empty<(int, int)>()), When(before, had?.Places.Select(p => (p.File, p.Line)) ?? Array.Empty<(int, int)>()));
            if (at < 0) at = end;
            // A line does not come before the boxes it goes between.
            if (there && !d.Shown.Contains(edge)) foreach (var name in new[] { edge.From, edge.To }) if (old.Classes.All(c => c.Name != name)) at = Math.Max(at, times[name] + 0.1);
            Shown(d, edge, parts.Append(label), there, at, start);
            if (label is null || edge.Label is { Length: > 0 }) continue;
            string says = use is null ? "" : use.Count == 1 ? "1 use" : $"{use.Count} uses";
            double thick = use is null ? 2.6 : Thick(use.Count);
            if (start)
            {
                label.Text = says;
                foreach (var p in parts) p.Thick = thick;
            }
            else if (there && label.LastText != says)
            {
                label.Say(at, says, 0.2).Pulse(at, 1.15);
                foreach (var p in parts) p.Paint(at, thick: thick, seconds: 0.5);
            }
        }
    }

    /// <summary>The class whose code is talked about: that of the arrow, of the lines that are lit or changed, or the only one of the file.</summary>
    private void LitClass(EditorState s, double at)
    {
        if (_drawnClasses is not { } d) return;
        var reader = _walk.ReaderOf(s);
        string? name = null;
        var rows = s.Arrow is { } a ? new List<int> { a } : s.Lit.ToList();
        if (rows.Count == 0 && _typedLast is { } typed) rows.Add(typed);
        foreach (int row in rows)
            if (s.Place(row) is var (f, n) && f == s.Front && reader.ClassAt(f, n) is { } c) { name = c.Name; break; }
        if (name is null && reader.Classes.Where(c => c.File == s.Front).Select(c => c.Name).Distinct().ToList() is { Count: 1 } only && s.Files.Count > 1) name = only[0];
        Light(d, name, at);
    }

    /// <summary>While lines are typed, the class each of them is in is lit.</summary>
    private void LitClassOf(int row, EditorState s, double at)
    {
        if (_drawnClasses is { } d && s.Place(row) is var (f, n) && _walk.ReaderOf(s).ClassAt(f, n) is { } c) Light(d, c.Name, at);
    }

    /// <summary>The row that was typed or changed last.</summary>
    private int? _typedLast;

    // ------------------------------------------------------------------ resources

    private Small? _drawnResources;
    private IReadOnlyList<CodeResource> _made = Array.Empty<CodeResource>();

    private Graph ResourceGraph()
    {
        _made = Editors.Resources(_e, _walk.Readers[^1]);
        string? IconOf(CodeResource r) => _e.Resources.FirstOrDefault(x => x.Name == r.Name)?.Icon ?? IconFor(r.Kind + " " + r.Name);
        var nodes = _made.GroupBy(r => r.Name).Select(g => g.First()).Take(MostNodes).Select(r => new Node(r.Name, r.Kind.Length > 0 ? r.Kind.Length > 24 ? r.Kind[..23] + "…" : r.Kind : null, IconOf(r), Array.Empty<string>())).ToList();
        if (_made.Count > MostNodes) _notes.Add($"There are {_made.Count} resources in the file; the first {MostNodes} are drawn.");
        var edges = _made.SelectMany(r => r.Needs.Select(n => new Edge(r.Name, n, EdgeStyle.Uses, null))).Where(e => nodes.Any(n => n.Name == e.From) && nodes.Any(n => n.Name == e.To) && e.From != e.To).Distinct().ToList();
        if (edges.Count > 0) edges[0] = edges[0] with { Label = "needs" };
        return new Graph(nodes, edges);
    }

    private void ResourcesPanel(Side side)
    {
        _drawnResources = Laid(side, PanelBox(side, "What it makes", "cloud"), _resourceGraph!, "resources");
        foreach (var (name, box) in _drawnResources.Boxes) Shown(_drawnResources, name, new[] { box }, false, 0, true);
        foreach (var (edge, (parts, label)) in _drawnResources.Lines) Shown(_drawnResources, edge, parts.Append(label), false, 0, true);
    }

    /// <summary>A picture for a kind of resource, by the words in its name.</summary>
    private static string IconFor(string kind)
    {
        string k = kind.ToLowerInvariant();
        foreach (var (words, icon) in new[]
        {
            ("database sql postgres mysql mongo table cache redis", "database"), ("bucket storage volume disk blob file", "folder"), ("queue topic event message mail", "mail"), ("network subnet vpc dns domain gateway ingress route cdn", "globe"),
            ("balancer", "arrow-right"), ("secret key vault", "key"), ("firewall policy role security", "shield"), ("function lambda job", "bolt"), ("monitor alert log metric", "chart"),
            ("cluster container deployment pod image app service worker", "box"), ("server vm instance machine web host compute", "server"),
        })
            if (words.Split(' ').Any(k.Contains)) return icon;
        return "box";
    }

    /// <summary>What a block makes appears while the block is read.</summary>
    private void LitResource(EditorState s, double at)
    {
        if (_drawnResources is not { } d) return;
        var rows = s.Arrow is { } a ? new List<int> { a } : s.Lit.ToList();
        var numbers = rows.Select(r => s.Place(r)).Where(p => p is not null && p.Value.File == s.Front).Select(p => p!.Value.Number).ToList();
        string? lit = null;
        foreach (var r in _made.Where(r => r.File == s.Front && numbers.Any(n => n >= r.From && n <= r.To)))
        {
            if (!d.Boxes.TryGetValue(r.Name, out var box)) continue;
            Shown(d, r.Name, new[] { box }, true, at + 0.3, false);
            lit ??= r.Name;
        }
        foreach (var (edge, (parts, label)) in d.Lines) if (d.Shown.Contains(edge.From) && d.Shown.Contains(edge.To)) Shown(d, edge, parts.Append(label), true, at + 0.5, false);
        Light(d, lit, at + 0.3);
    }
}
