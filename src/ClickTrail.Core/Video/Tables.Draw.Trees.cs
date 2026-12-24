using System.Globalization;

namespace ClickTrail.Core.Video;

public sealed partial class TableFamily
{
    // ------------------------------------------------------------------ an index beside its table

    /// <summary>What a lookup looks for, as a query says it.</summary>
    internal static string LookFor(TableScene v)
    {
        static string One(Datum d) => d.Kind == DatumKind.Text ? $"'{d.Text.Replace("'", "''")}'" : d.ToString();
        var x = v.Index!;
        return $"SELECT * FROM {Quoted(v.All[0].Name.Length > 0 ? v.All[0].Name : "t")} WHERE {Quoted(x.Column)} " + (x.To is { IsNull: false } to ? $"BETWEEN {One(x.Find!.Value)} AND {One(to)}" : $"= {One(x.Find!.Value)}");
    }

    private static string Nodes(int n) => $"{n} node{(n == 1 ? "" : "s")}";

    /// <summary>The key a node compares with, on the way that is taken: "4 ≤ 5 &lt; 7".</summary>
    internal static string Compared(IndexNode n, int take, Datum value)
    {
        string said = value.ToString();
        if (take > 0) said = $"{n.Keys[take - 1]} {(Datum.Order(n.Keys[take - 1], value) == 0 ? "=" : "<")} {said}";
        if (take < n.Keys.Count) said += $" {(Datum.Order(n.Keys[take], value) == 0 ? "=" : "<")} {n.Keys[take]}";
        return said;
    }

    private static IndexTree TreeOf(TableScene v)
    {
        var t = v.All[0];
        int column = t.Find(v.Index!.Column);
        return IndexTree.Build(Enumerable.Range(0, t.Rows.Count).Where(r => !t.At(r, column).IsNull).Select(r => (t.At(r, column), r)), v.Index.Keys);
    }

    private static FigurePlan PlanIndex(TableScene v, PlanInput input)
    {
        var t = v.All[0];
        var x = v.Index!;
        int column = t.Find(x.Column), count = t.Rows.Count;
        Datum from = x.Find!.Value, to = x.To is { IsNull: false } end ? end : from;
        var tree = TreeOf(v);
        var (way, leaves, found) = tree.Look(from, to);
        var rows = found.Select(f => f.Leaf.Rows[f.Key]).ToList();
        var (sheet, w, h) = Board(input);
        var keys = new TypedKeys();
        string N(int i) => i.ToString(CultureInfo.InvariantCulture);
        // The nodes that are read: those on the way down, and further leaves for more values.
        int nodes = way.Count + leaves.Count - 1;

        string text = LookFor(v);
        var bar = sheet.Area(0, 6, w, 60, "", "window", "line");
        (bar.Corner, bar.Shadow, bar.Name) = (12, true, "query");
        var line = sheet.Code(28, 36, w - 56, text, "sql", Math.Min(28, (w - 56) / (text.Length * FigureKit.CodeLetter)));
        (line.Ink, line.Layer, line.Name) = ("#E2E8F0", 2, "query text");
        double typing = TypeFor(input, text.Length);
        keys.Type(new[] { line }, 0.15, typing);

        // The tree beside the table; in an upright frame over it. Both with letters of one size.
        var bottomNodes = tree.Levels[^1];
        double unit = Math.Max(1.75, bottomNodes.SelectMany(n => n.Keys).Max(k => GridFit.Long(k.ToString())) * 0.53 + 0.95), split = input.Tall ? 40 : 44, lanes = 74 + 11 * Math.Min(rows.Count, 8);
        var heads = HeadsOf(t, t.Numbers, types: false);
        var cells = Enumerable.Range(0, count).Select(r => (IReadOnlyList<Datum>)Enumerable.Range(0, t.Columns.Count).Select(c => t.At(r, c)).ToList()).ToList();
        double needTree = bottomNodes.Sum(n => n.Keys.Count) * unit, gaps = (bottomNodes.Count - 1) * split;
        double size = 27, top = 92, bottom = h - (input.Tall ? 172 : 176), treeHigh = 0;
        GridFit fit;
        if (input.Tall)
        {
            treeHigh = (tree.Levels.Count - 1) * 112 + 54 + 30 + 11 * Math.Min(rows.Count, 8);
            size = Math.Min(size, (w - 30 - gaps) / needTree);
            fit = GridFit.One(heads, cells, count, w - lanes - GridFit.SignsOf(size) - 20, bottom - top - treeHigh - 24 - GridFit.Title(size), size);
            size = fit.Size;
        }
        else
        {
            double wide = GridFit.One(heads, cells, count, 99999, 99999, 1).Width / 1.0;
            for (int pass = 0; pass < 3; pass++) size = Math.Min(size, (w - gaps - lanes - GridFit.SignsOf(size) - 20) / (needTree + wide));
            fit = GridFit.One(heads, cells, count, w - lanes - gaps - needTree * size - GridFit.SignsOf(size) - 20, bottom - top - GridFit.Title(size), size, 1.15);
            size = Math.Min(size, fit.Size);
        }
        double treeWide = needTree * size + gaps, tableWide = fit.Width + fit.Signs;
        double tableLeft = input.Tall ? (w - tableWide + lanes) / 2 : w - tableWide - Math.Max(0, (w - treeWide - lanes - tableWide) / 2.6);
        double tableTop = input.Tall ? top + treeHigh + 24 : top + Math.Max(0, Math.Min(46, (bottom - top - fit.High(count) - GridFit.Title(size)) / 2));
        var grid = new Grid(sheet, t.Name.Length > 0 ? t.Name : "table", tableLeft, tableTop, fit, heads, t.Name.Length > 0 ? t.Name : null, signsRight: true);
        for (int r = 0; r < count; r++) grid.Row(N(r), cells[r], r);
        double treeRoom = input.Tall ? w : tableLeft - lanes, treeLeft = Math.Max(4, (treeRoom - treeWide) / 2);

        double scan = 0.5 + count * 0.22 + 0.5, build = 0.5 + tree.Levels.Sum(l => l.Count) * 0.14 + 0.4, walk = way.Count * 1.0 + (leaves.Count - 1) * 0.6 + rows.Count * 0.3 + 0.9;
        var takes = new List<double> { scan, build, walk };
        if (x.Scale is not null) takes.Add(1.2);
        var times = Stages(v, input, takes, typing + 0.6);
        var note = NoteLine(sheet, w, h - 40);
        string[] said =
        {
            "Without an index, every row has to be read.",
            $"An index keeps the values of {x.Column} in order, each with the place of its row.",
            rows.Count == 0 ? $"The way down ends where {from} would be: it is not there." : nodes + rows.Count < count ? "The way down leads straight to the place of the row." : "For so many rows, reading the whole table is no more work.",
            x.Scale is { } big ? $"With {input.Numbers.Write(big.Rows, 0)} rows and {input.Numbers.Write(big.Keys, 0)} keys in a node, the way down has {IndexTree.Height(big.Rows, big.Keys)} steps." : "",
        };
        if (rows.Count > 1 && nodes + rows.Count < count) said[2] = "The values stand in order, so all of them are found side by side.";
        for (int s = 0; s < times.Length; s++) note.Say(times[s], NoteOf(v, s, said[s]));

        // What each way has read, counted while it reads.
        double countY = h - 118, half = input.Tall ? w / 2 : 0;
        Figure Counter(double cx, double wide, string icon, string name)
        {
            var f = sheet.Box(cx, countY, wide, 58, "", "panel", "line", "ink", input.Tall ? 23 : 25);
            (f.Icon, f.IconSize, f.Font, f.Name, f.Corner) = (icon, 28, "semibold", name, 14);
            return f;
        }
        double counterWide = input.Tall ? w / 2 - 12 : 560;
        var every = Counter(input.Tall ? half / 2 : Math.Min(w - counterWide / 2, tableLeft + tableWide / 2), input.Tall ? counterWide : 480, "list", "every row");
        var looked = Counter(input.Tall ? w - counterWide / 2 : Math.Max(counterWide / 2, treeLeft + treeWide / 2 - 20), counterWide, "search", "with the index");
        every.Show(times[0] + 0.2, "rise");
        looked.Show(times[2] - 0.1, "rise");

        // Without an index: row after row.
        double t0 = times[0];
        var eye = sheet.Icon(grid.SignX, grid.Y(0), size * 1.3, "search", "info");
        (eye.Name, eye.Layer) = ("reading", 4);
        eye.Show(t0 + 0.3, "pop");
        for (int r = 0; r < count; r++)
        {
            double at = t0 + 0.4 + r * 0.22;
            if (r > 0) eye.Move(at, y: grid.Y(r), seconds: 0.16);
            var row = grid.Rows[N(r)];
            row.Tint(at, "info", 0.12);
            every.Say(at, $"Every row: {Rows(r + 1)} read", 0.05);
        }
        double read = t0 + 0.4 + count * 0.22;
        eye.Hide(read + 0.1);
        for (int r = 0; r < count; r++)
        {
            var row = grid.Rows[N(r)];
            if (rows.Contains(r)) { row.Tint(read + 0.2, "good"); row.Sign(read + 0.2, times[1], "tick", "good"); }
            else row.Tint(read + 0.2, null);
            if (rows.Contains(r)) row.Tint(times[1], null);
        }

        // The tree: the values in order at the bottom, the nodes over them say where to go on.
        var boxes = new Dictionary<int, Figure>();
        var middle = new Dictionary<int, double>();
        var links = new Dictionary<int, Figure>();
        double kw = unit * size, high = size * 1.9, levels = tree.Levels.Count;
        double rootY = input.Tall ? top + 30 : top + 66, pitch = input.Tall ? 112 : Math.Min(170, (bottom - top - 66 - high - 40 - 11 * Math.Min(rows.Count, 8)) / Math.Max(1, levels - 1));
        double YOf(IndexNode n) => rootY + (levels - 1 - n.Level) * pitch;
        double xx = treeLeft;
        foreach (var leaf in bottomNodes) { middle[leaf.Id] = xx + leaf.Keys.Count * kw / 2; xx += leaf.Keys.Count * kw + split; }
        for (int l = (int)levels - 2; l >= 0; l--) foreach (var n in tree.Levels[l]) middle[n.Id] = (middle[n.Under[0].Id] + middle[n.Under[^1].Id]) / 2;
        var texts = new Dictionary<(int Node, int Key), Figure>();
        int born = 0;
        for (int l = (int)levels - 1; l >= 0; l--)
            foreach (var n in tree.Levels[l])
            {
                double at = times[1] + 0.4 + born++ * 0.14, wide = n.Keys.Count * kw, y = YOf(n);
                var box = sheet.Box(middle[n.Id], y, wide, high, "", n.Leaf ? "panel" : "head", n.Leaf ? "line" : "soft");
                (box.Corner, box.Name, box.Thick) = (9, "node " + n.Id, 2);
                box.Show(at, "drop");
                boxes[n.Id] = box;
                for (int k = 0; k < n.Keys.Count; k++)
                {
                    var key = sheet.Box(middle[n.Id] - wide / 2 + (k + 0.5) * kw, y, kw - 4, high - 6, n.Keys[k].ToString(), "none", "none", "ink", size).On(box);
                    (key.Shape, key.Pad, key.Font, key.Layer, key.Name) = ("none", 2, n.Leaf ? "regular" : "semibold", 2, $"key {n.Keys[k]} of node {n.Id}");
                    texts[(n.Id, k)] = key;
                    if (k > 0) sheet.Line(middle[n.Id] - wide / 2 + k * kw, y - high / 2 + 5, middle[n.Id] - wide / 2 + k * kw, y + high / 2 - 5, "line", 1.5).On(box);
                }
                for (int u = 0; u < n.Under.Count; u++)
                {
                    // Each way down starts between the two keys it lies between.
                    var link = sheet.Link(box, boxes[n.Under[u].Id], "straight", "soft", 2.5);
                    (link.FromSide, link.ToSide, link.Name) = ("bottom", "top", "way " + n.Under[u].Id);
                    link.FromShift = n.Keys.Count == 0 ? 0 : (u * 2.0 / n.Keys.Count - 1) * 0.96;
                    link.Show(at + 0.1, "draw", 0.35);
                    links[n.Under[u].Id] = link;
                }
            }
        for (int k = 0; k + 1 < bottomNodes.Count; k++)
        {
            var link = sheet.Link(boxes[bottomNodes[k].Id], boxes[bottomNodes[k + 1].Id], "straight", "soft", 2);
            link.Name = "next " + bottomNodes[k + 1].Id;
            link.Show(times[1] + 0.4 + born * 0.14, "draw", 0.3);
            links[-bottomNodes[k + 1].Id - 1] = link;
        }

        // Down it goes.
        double t2 = times[2];
        int seen = 0;
        string With(int gone) => $"With the index: {Nodes(seen)}{(gone > 0 ? " and " + Rows(gone) : "")} read";
        void Read(IndexNode n, double at)
        {
            seen++;
            boxes[n.Id].Paint(at, "accent-soft", "accent", thick: 3.5);
            looked.Say(at, With(0), 0.1);
        }
        for (int k = 0; k < way.Count; k++)
        {
            var (node, take) = way[k];
            double at = t2 + 0.2 + k * 1.0;
            Read(node, at);
            if (take < 0) continue;
            var link = links[node.Under[take].Id];
            link.Paint(at + 0.35, edge: "accent", thick: 5);
            var why = sheet.On(link, Compared(node, take, from), Math.Max(22, size * 0.9), 0.5, 260, "ink");
            (why.Font, why.Name) = ("semibold", "because " + node.Id);
            why.Show(at + 0.35, "pop");
        }
        double after = t2 + 0.2 + (way.Count - 1) * 1.0 + 0.6;
        for (int k = 1; k < leaves.Count; k++, after += 0.6)
        {
            links[-leaves[k].Id - 1].Paint(after, edge: "accent", thick: 5);
            Read(leaves[k], after + 0.15);
        }
        // From each value that fits to its row.
        for (int k = 0; k < found.Count; k++)
        {
            var (leaf, key) = found[k];
            int row = leaf.Rows[key];
            double at = after + k * 0.3, kx = texts[(leaf.Id, key)].X, leafBottom = YOf(leaf) + high / 2, lane = leafBottom + 22 + (found.Count - 1 - k) * 11, side = tableLeft - 34 - k * 11, y = grid.Y(row);
            texts[(leaf.Id, key)].Paint(at, "accent", ink: "on-accent");
            texts[(leaf.Id, key)].Shape = "box";
            var path = sheet.Lines(FormattableString.Invariant($"M{kx:0.#},{leafBottom + 3:0.#} L{kx:0.#},{lane:0.#} L{side:0.#},{lane:0.#} L{side:0.#},{y:0.#} L{tableLeft - 12:0.#},{y:0.#}"), "accent", "none", 3.5);
            (path.Name, path.Layer) = ("place " + row, 1);
            path.Show(at + 0.1, "draw", 0.5);
            var tip = sheet.Box(tableLeft - 9, y, 16, 16, "", "accent", "none");
            (tip.Shape, tip.Turn, tip.Layer) = ("triangle", 90, 1);
            tip.Show(at + 0.5, "fade", 0.1);
            grid.Rows[N(row)].Tint(at + 0.55, "accent");
            grid.Rows[N(row)].Sign(at + 0.55, null, "tick", "good");
            looked.Say(at + 0.55, With(k + 1), 0.1);
        }
        double done = after + found.Count * 0.3 + 0.6;
        if (found.Count == 0)
        {
            var not = sheet.Label(middle[leaves[0].Id], YOf(leaves[0]) + high / 2 + size, 340, $"{from} is not here", Math.Max(22, size * 0.9), "bad", "center", "semibold");
            not.Name = "not here";
            not.Show(after, "pop");
        }
        // The one that reads less gets a tick beside its colour.
        var less = nodes + rows.Count < count ? looked : nodes + rows.Count > count ? every : null;
        if (less is not null) Better(sheet, less, done);
        if (x.Scale is { } scale)
        {
            double at = times[3];
            int down = IndexTree.Height(scale.Rows, scale.Keys);
            every.Say(at, $"Every row: {input.Numbers.Write(scale.Rows, 0)} rows read").Pulse(at);
            looked.Say(at, $"With the index: {Nodes(down)} and {Rows(rows.Count)} read").Pulse(at);
        }
        return new FigurePlan(sheet) { Steps = times, Keys = keys.Keys, OtherKeys = keys.OtherKeys, End = Math.Max(done + 0.4, x.Scale is null ? 0 : times[3] + 1.0) };
    }

    private static void Better(FigureSheet sheet, Figure box, double at)
    {
        box.Paint(at, "good-soft", "good", thick: 3);
        var tick = sheet.Box(box.X + box.W / 2 - 10, box.Y - box.H / 2 + 4, 34, 34, "", "good", "none", "on-good");
        (tick.Shape, tick.Icon, tick.IconAt, tick.IconSize, tick.Layer, tick.Name) = ("circle", "tick", "only", 22, 5, "less " + box.Name);
        tick.Show(at, "pop");
    }

    // ------------------------------------------------------------------ a query's plan

    internal static PlanNode PlanFor(TableScene v) => v.Plan is { } own ? PlanNode.Given(own) : PlanNode.Of(SqlReader.Query(v.Query), v.All, v.Habits, v.Indexes ?? new List<string>());

    /// <summary>What a step does, in one sentence.</summary>
    private static string Doing(PlanNode n, NumberStyle style)
    {
        string s = n.Step;
        string cost = $"{style.Write(n.Cost, 0)} row{(n.Cost == 1 ? "" : "s")}";
        if (s.StartsWith("Read all of ", StringComparison.Ordinal)) return n.Detail is null ? $"{s}: {cost}." : $"{s}: {cost}, and {style.Write(n.Rows, 0)} {(n.Rows == 1 ? "is" : "are")} kept.";
        if (s.StartsWith("Look up", StringComparison.Ordinal)) return n.Detail?.StartsWith("once for each", StringComparison.Ordinal) == true ? "The index is asked once for each row of the other side." : "The index leads straight to the rows.";
        if (s.EndsWith("with a hash table", StringComparison.Ordinal)) return "One side is kept by its value, so that the other side finds its match at once.";
        if (s.EndsWith("row by row", StringComparison.Ordinal)) return "Every row is compared with every row of the other side.";
        if (s.Contains("oin", StringComparison.Ordinal)) return "Each row is put together with the rows the index has found.";
        return s switch
        {
            "Filter" => "The condition is checked for every row.",
            "Group" => "Rows with the same value are added up together.",
            "Add up" => "All the rows are added up.",
            "Filter the groups" => "The condition is checked for every group.",
            "Remove doubles" => "Rows that are there already are left out.",
            "Sort" => "A sort compares rows again and again, so it costs more than their number.",
            _ => s.StartsWith("Keep", StringComparison.Ordinal) ? "Only the first rows are given on." : "",
        };
    }

    /// <summary>Where each step stands, in steps' widths from the last one; and from where to where all of them reach.</summary>
    private static (Dictionary<PlanNode, (double X, int Level)> Places, double Left, double Right) Lay(PlanNode root)
    {
        var places = new Dictionary<PlanNode, (double, int)>(ReferenceEqualityComparer.Instance);
        // Side by side as close as every level allows.
        List<(double L, double R)> Of(PlanNode n, List<(PlanNode Node, double X, int Level)> made)
        {
            var edges = new List<(double L, double R)>();
            var offsets = new List<double>();
            var parts = new List<List<(PlanNode, double, int)>>();
            foreach (var f in n.From)
            {
                var part = new List<(PlanNode, double, int)>();
                var mine = Of(f, part);
                double off = 0;
                for (int l = 0; l < Math.Min(edges.Count, mine.Count); l++) off = Math.Max(off, edges[l].R - mine[l].L + 1);
                for (int l = 0; l < mine.Count; l++)
                    if (l < edges.Count) edges[l] = (edges[l].L, mine[l].R + off); else edges.Add((mine[l].L + off, mine[l].R + off));
                offsets.Add(off);
                parts.Add(part);
            }
            double middle = offsets.Count == 0 ? 0 : (offsets[0] + offsets[^1]) / 2;
            for (int p = 0; p < parts.Count; p++) foreach (var (node, x, level) in parts[p]) made.Add((node, x + offsets[p] - middle, level + 1));
            made.Add((n, 0, 0));
            return edges.Select(e => (e.L - middle, e.R - middle)).Prepend((0.0, 0.0)).ToList();
        }
        var all = new List<(PlanNode Node, double X, int Level)>();
        Of(root, all);
        foreach (var (node, x, level) in all) places[node] = (x, level);
        return (places, all.Min(a => a.X), all.Max(a => a.X));
    }

    /// <summary>The room a plan's boxes have: how wide each is, how high, and how far one level is from the next.</summary>
    private static (double Wide, double High, double Pitch) PlanBoxes(PlanNode root, double room, double high)
    {
        var (_, left, right) = Lay(root);
        double wide = Math.Min(540, (room - (right - left) * 36) / (right - left + 1)), pitch = Math.Min(156, high / root.Depth);
        return (wide, Math.Min(108, pitch - 26), pitch);
    }

    private static FigurePlan PlanSteps(TableScene v, PlanInput input)
    {
        var root = PlanFor(v);
        var (sheet, w, h) = Board(input);
        var keys = new TypedKeys();
        double left = 0, top = 8, bottom = h - 92, typing = 0;
        if (v.Query is not null)
        {
            var q = SqlReader.Query(v.Query);
            double codeSize = input.Tall ? 24 : 25, codeW = input.Tall ? w : 610;
            var window = new QueryWindow(sheet, q, 0, input.Tall ? 6 : 64, codeW, codeSize, (int)((codeW - 40) / (codeSize * FigureKit.CodeLetter)));
            typing = TypeFor(input, q.Text.Length);
            keys.Type(window.Panel.Lines, 0.15, typing);
            if (input.Tall) top = window.Bottom + 30; else left = codeW + 44;
        }
        var (places, from, to) = Lay(root);
        double room = w - left;
        var (wide, high, pitch) = PlanBoxes(root, room, bottom - top);
        double step = wide + 36, all = (to - from) * step + wide, x0 = left + (room - all) / 2 + wide / 2 - from * step, y0 = top + (bottom - top - root.Depth * pitch) / 2 + pitch / 2;
        string Number(double n) => input.Numbers.Write(n, n == Math.Floor(n) ? 0 : 2);
        string RowsOf(PlanNode n) => $"{Number(n.Rows)} row{(n.Rows == 1 ? "" : "s")}";
        string CostOf(PlanNode n) => $"cost {Number(n.Cost)}";
        var steps = root.All.ToList();
        double small = high < 90 ? 21 : 23, side = Math.Max(steps.Max(n => GridFit.Wide(RowsOf(n))) * small * 1.08, steps.Max(n => GridFit.Wide(CostOf(n))) * small) + 26;
        double nameSize = Math.Min(high < 90 ? 25 : 28, (wide - side - 30) / (steps.Max(n => GridFit.Wide(n.Step)) * 1.08));
        var times = Stages(v, input, steps.Select(_ => 1.0).Append(1.2).ToList(), Math.Max(0.8, typing + 0.6));
        var boxes = new Dictionary<PlanNode, Figure>(ReferenceEqualityComparer.Instance);
        foreach (var n in steps)
        {
            var (px, level) = places[n];
            var box = sheet.Box(x0 + px * step, y0 + level * pitch, wide, high, "", "panel", "line");
            (box.Corner, box.Thick, box.Name) = (12, 2, "step " + n.Step);
            boxes[n] = box;
            double textW = wide - side - 8, tx = box.X - wide / 2 + 6 + textW / 2;
            bool detail = !string.IsNullOrWhiteSpace(n.Detail);
            var name = sheet.Box(tx, detail ? box.Y - high * 0.22 : box.Y, textW, high * (detail ? 0.46 : 0.8), n.Step, "none", "none", "ink", nameSize).On(box);
            (name.Shape, name.Font, name.Align, name.Pad, name.Layer, name.Lines) = ("none", "semibold", "left", 10, 2, detail ? 1 : 2);
            if (detail)
            {
                // A long condition takes two lines, with smaller letters.
                double letters = GridFit.Wide(n.Detail!) * small < textW - 20 ? small : 20;
                var more = sheet.Box(tx, box.Y + high * 0.22, textW, high * 0.52, n.Detail!, "none", "none", "ink", letters).On(box);
                (more.Shape, more.Align, more.Pad, more.Layer, more.Lines, more.Name) = ("none", "left", 10, 2, 2, "detail of " + n.Step);
            }
        }
        for (int s = 0; s < steps.Count; s++)
        {
            var n = steps[s];
            var box = boxes[n];
            double t = times[s];
            box.Paint(t, "accent-soft", "accent", thick: 3.5).Paint(times[s + 1], "panel", "line", thick: 2);
            double sx = box.X + wide / 2 - side / 2 - 4;
            var rows = sheet.Box(sx, box.Y - high * 0.2, side, high * 0.44, RowsOf(n), "none", "none", "ink", small).On(box);
            (rows.Shape, rows.Font, rows.Align, rows.Pad, rows.Layer, rows.Name) = ("none", "semibold", "right", 10, 2, "rows of " + n.Step);
            var cost = sheet.Box(sx, box.Y + high * 0.22, side, high * 0.44, CostOf(n), "none", "none", "ink", small).On(box);
            (cost.Shape, cost.Align, cost.Pad, cost.Layer, cost.Name) = ("none", "right", 10, 2, "cost of " + n.Step);
            rows.Show(t + 0.2, "pop");
            cost.Show(t + 0.35, "pop");
            var link = steps.FirstOrDefault(p => p.From.Contains(n, ReferenceEqualityComparer.Instance)) is { } parent ? sheet.Link(box, boxes[parent], "elbow", "soft", 2.5) : null;
            if (link is not null)
            {
                (link.FromSide, link.ToSide, link.Name) = ("top", "bottom", "rows on " + n.Step);
                // The more rows go on, the thicker.
                link.Paint(t + 0.45, edge: "accent", thick: 3 + Math.Min(5, Math.Log2(1 + Math.Max(0, n.Rows)) * 0.9));
            }
        }
        // At the end: which step costs most, and what all of them cost.
        double last = times[^1], total = steps.Sum(n => n.Cost);
        var most = steps.MaxBy(n => n.Cost)!;
        var mark = boxes[most];
        mark.Paint(last + 0.01, "warn-soft", "warn", thick: 3.5);
        var flag = sheet.Box(mark.X + wide / 2 - 90, mark.Y - high / 2 - 3, 158, 34, "costs most", "warn", "none", "on-warn", 22);
        (flag.Shape, flag.Font, flag.Layer, flag.Pad, flag.Name) = ("pill", "bold", 5, 8, "costs most");
        flag.Show(last + 0.1, "pop");
        var note = NoteLine(sheet, w, h - 42);
        for (int s = 0; s < steps.Count; s++) if (NoteOf(v, s, v.Plan is null ? Doing(steps[s], input.Numbers) : "") is var said && (said.Length > 0 || note.LastText.Length > 0)) note.Say(times[s], said);
        string end = $"All the steps together cost {Number(total)}.";
        if (v.Plan is null && v.Indexes is { Count: > 0 })
        {
            double without = PlanNode.Of(SqlReader.Query(v.Query), v.All, v.Habits, Array.Empty<string>()).All.Sum(n => n.Cost);
            if (without > total) end = $"All the steps together cost {Number(total)}. Without the index it would be {Number(without)}.";
        }
        note.Say(last, NoteOf(v, steps.Count, end));
        return new FigurePlan(sheet) { Steps = times, Keys = keys.Keys, OtherKeys = keys.OtherKeys, End = last + 0.9 };
    }
}
