using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Hash tables, heaps and search trees: a table's buckets with their chains (or places, with probing), a heap as its
/// tree and its array together, and a search tree whose nodes glide to their new places as it grows, shrinks and turns.
/// The working of each move is written above, the counts at the top right.
/// </summary>
public sealed partial class CompositionRenderer
{
    private void DrawShapedStructure(DrawingContext dc, Structure st, StructurePlan plan, Rect area, StructureMove? move,
        StructureState before, StructureState after, double p, double e, StructureInk ink)
    {
        double top = area.Y;
        if (plan.Counts)
        {
            var words = plan.CountsSwaps ? $"comparisons {after.Comparisons}   swaps {after.Swaps}" : $"comparisons {after.Comparisons}";
            var t = Text(words, 28 * U, ink.Muted, SemiBold, 600 * U, 1);
            Put(dc, t, new Point(area.Right - t.Width, area.Y));
            top += t.Height + 6 * U;
        }
        if (plan.Moves.Any(m => m.After.Detail is not null))
        {
            // The working: the old line goes in the first half of a move, the new one comes in the second.
            void Line(string? words, double alpha)
            {
                if (words is not { Length: > 0 } || alpha <= 0.01) return;
                // The working of a graph that solves itself is ClickTrail's own.
                var t = Text(st.Type == StructureKind.Graph && st.Solve is not null ? InViewersWay(words) : words, 32 * U, CardText, Regular, area.Width * 0.94, 1);
                dc.PushOpacity(alpha);
                Put(dc, t, new Point(area.X + (area.Width - t.Width) / 2, top));
                dc.Pop();
            }
            if (before.Detail == after.Detail) Line(after.Detail, 1);
            else
            {
                Line(before.Detail, Math.Clamp(1 - e / 0.3, 0, 1));
                Line(after.Detail, Math.Clamp((e - 0.25) / 0.35, 0, 1));
            }
            top += 70 * U;
        }
        bool notes = plan.First.Note is not null || plan.Moves.Any(m => m.After.Note is not null);
        double bottom = area.Bottom - (notes ? 80 * U : 0);
        var room = new Rect(area.X, top, area.Width, Math.Max(80 * U, bottom - top));
        switch (st.Type)
        {
            case StructureKind.Tree: DrawSearchTree(dc, st, plan, room, move, before, after, p, e, ink); break;
            case StructureKind.Heap: DrawHeap(dc, st, plan, room, move, before, after, p, e, ink); break;
            case StructureKind.Table: DrawTable(dc, st, plan, room, move, before, after, p, e, ink); break;
            case StructureKind.Calls: DrawCallTree(dc, st, plan, room, move, before, after, p, e, ink); break;
            case StructureKind.Sets: DrawSets(dc, st, plan, room, move, before, after, p, e, ink); break;
            case StructureKind.Map: DrawMap(dc, st, plan, room, move, before, after, p, e, ink); break;
            case StructureKind.Graph: DrawGraph(dc, st, plan, room, move, before, after, p, e, ink); break;
            default: DrawHashTable(dc, st, plan, room, move, before, after, p, e, ink); break;
        }
        if (after.Note is { Length: > 0 } note)
        {
            var t = Text(note, 32 * U, CardText, Regular, area.Width * 0.9, 2);
            dc.PushOpacity(before.Note == note ? 1 : e);
            Put(dc, t, new Point(area.X + (area.Width - t.Width) / 2, area.Bottom - t.Height));
            dc.Pop();
        }
    }

    /// <summary>A round node with its value; a new value rises in as the old one goes.</summary>
    private void DrawNode(DrawingContext dc, Point centre, double radius, double alpha, string value, string? was, double e, CellLook look, StructureInk ink)
    {
        if (alpha <= 0.01) return;
        dc.PushOpacity(alpha);
        var (fill, edge, width) = look switch
        {
            CellLook.Compared => (Mix(ink.Cell, ink.Compared, 0.28), ink.Compared, 4 * U),
            CellLook.Lit => (Mix(ink.Cell, ink.Accent, 0.28), ink.Accent, 4 * U),
            CellLook.Moving => (Mix(ink.Cell, ink.Accent, 0.18), ink.Accent, 3.5 * U),
            CellLook.Done => (ink.Placed, ink.Placed, 2 * U),
            _ => (ink.Cell, ink.Edge, 2.5 * U),
        };
        // Solid under the fill, so that edges behind never show through.
        dc.DrawEllipse(new SolidColorBrush(ink.Back), null, centre, radius, radius);
        dc.DrawEllipse(new SolidColorBrush(fill), new Pen(new SolidColorBrush(edge), width), centre, radius, radius);
        var text = look == CellLook.Done ? ContrastOn(fill) : ink.Text;
        double inner = radius * 1.5;
        void Value(string v, double shift, double opacity)
        {
            double size = Math.Clamp(radius * 0.8, 22 * U, 46 * U);
            var t = Text(v, size, text, SemiBold, 100000, 1);
            if (t.Width > inner) t = Text(v, Math.Max(16 * U, size * inner / t.Width), text, SemiBold, 100000, 1);
            dc.PushOpacity(opacity);
            Put(dc, t, new Point(centre.X - t.Width / 2, centre.Y - t.Height / 2 + shift));
            dc.Pop();
        }
        if (was is not null && e < 1)
        {
            dc.PushClip(new EllipseGeometry(centre, radius, radius));
            Value(was, -e * radius, 1 - e);
            Value(value, (1 - e) * radius, e);
            dc.Pop();
        }
        else Value(value, 0, 1);
        dc.Pop();
    }

    /// <summary>A line between two nodes, stopping at their rims.</summary>
    private static void DrawEdge(DrawingContext dc, Pen pen, Point a, Point b, double radius, double alpha)
    {
        if (alpha <= 0.01) return;
        var way = b - a;
        if (way.Length <= radius * 2) return;
        way.Normalize();
        dc.PushOpacity(alpha);
        dc.DrawLine(pen, a + way * radius, b - way * radius);
        dc.Pop();
    }

    /// <summary>Where an item is now, between its place before and after; items coming in fall in from above, items going drop away.</summary>
    private static (Point At, double Alpha)? Between(Point? from, Point? to, double e, double fall)
    {
        if (from is { } a && to is { } b) return (a + (b - a) * e, 1);
        if (to is { } c) return (c + new Vector(0, -fall * (1 - e)), Math.Clamp(e * 1.6, 0, 1));
        if (from is { } d) return (d + new Vector(0, fall * e), 1 - e);
        return null;
    }

    // ------------------------------------------------------------------ search trees

    /// <summary>Each node's depth: the root 0, its children 1, and so on.</summary>
    internal static Dictionary<int, int> TreeDepths(StructureState s)
    {
        var depths = new Dictionary<int, int>();
        var queue = new Queue<(int Id, int Depth)>();
        if (s.Head >= 0) queue.Enqueue((s.Head, 0));
        while (queue.Count > 0 && depths.Count <= s.Items.Count)
        {
            var (id, depth) = queue.Dequeue();
            if (id < 0 || !depths.TryAdd(id, depth)) continue;
            if (s.Links.TryGetValue(id, out var kids))
            {
                queue.Enqueue((kids.Left, depth + 1));
                queue.Enqueue((kids.Right, depth + 1));
            }
        }
        return depths;
    }

    private static int TreeHeight(StructureState s, int id, int guard = 0) =>
        id < 0 || guard > 40 || !s.Links.TryGetValue(id, out var k) ? 0 : 1 + Math.Max(TreeHeight(s, k.Left, guard + 1), TreeHeight(s, k.Right, guard + 1));

    private void DrawSearchTree(DrawingContext dc, Structure st, StructurePlan plan, Rect room, StructureMove? move,
        StructureState before, StructureState after, double p, double e, StructureInk ink)
    {
        var states = new[] { plan.First }.Concat(plan.Moves.Select(m => m.After)).ToList();
        int levels = Math.Max(1, states.Max(s => TreeDepths(s).Values.DefaultIfEmpty(0).Max() + 1));
        int most = Math.Max(1, states.Max(s => s.Items.Count));
        double column = Math.Min(room.Width / most, 200 * U);
        double d = Math.Min(Math.Min(100 * U, column * 0.8), room.Height / levels * 0.75);
        double gap = levels > 1 ? Math.Min(160 * U, (room.Height - d) / (levels - 1)) : 0;
        double y0 = room.Y + (room.Height - (d + (levels - 1) * gap)) / 2 + d / 2;
        Dictionary<int, Point> Places(StructureState s)
        {
            var depths = TreeDepths(s);
            var places = new Dictionary<int, Point>();
            for (int k = 0; k < s.Items.Count; k++)
                if (depths.TryGetValue(s.Items[k].Id, out int depth))
                    places[s.Items[k].Id] = new Point(room.X + room.Width / 2 + (k - (s.Items.Count - 1) / 2.0) * column, y0 + depth * gap);
            return places;
        }
        var was = Places(before);
        var now = Places(after);
        var at = new Dictionary<int, (Point At, double Alpha)>();
        foreach (int id in was.Keys.Union(now.Keys))
            if (Between(was.TryGetValue(id, out var a) ? a : null, now.TryGetValue(id, out var b) ? b : null, e, d * 0.9) is { } here) at[id] = here;

        // Edges: kept ones stay, old ones fade as new ones come, each following its nodes.
        static IEnumerable<(int, int)> Edges(StructureState s) => s.Links.SelectMany(l => new[] { (l.Key, l.Value.Left), (l.Key, l.Value.Right) }).Where(x => x.Item2 >= 0);
        var old = Edges(before).ToHashSet();
        var fresh = Edges(after).ToHashSet();
        var pen = new Pen(new SolidColorBrush(ink.Edge), 3 * U);
        foreach (var edge in old.Union(fresh))
        {
            if (!at.TryGetValue(edge.Item1, out var parent) || !at.TryGetValue(edge.Item2, out var child)) continue;
            double alpha = (old.Contains(edge) ? fresh.Contains(edge) ? 1 : 1 - e : e) * Math.Min(parent.Alpha, child.Alpha);
            DrawEdge(dc, pen, parent.At, child.At, d / 2, alpha);
        }
        foreach (var (id, (point, alpha)) in at)
        {
            int k = after.PlaceOf(id), j = before.PlaceOf(id);
            string value = k >= 0 ? after.Items[k].Value : before.Items[j].Value;
            string? previous = k >= 0 && j >= 0 && before.Items[j].Value != value ? before.Items[j].Value : null;
            DrawNode(dc, point, d / 2, alpha, value, previous, e, CellState(move, before, after, id, p), ink);
        }
        if (st.Balance)
        {
            // Each node's lean (how much taller its right side is), amber where it is out of balance.
            foreach (var item in after.Items)
            {
                if (!at.TryGetValue(item.Id, out var here) || !after.Links.TryGetValue(item.Id, out var kids)) continue;
                int lean = TreeHeight(after, kids.Right) - TreeHeight(after, kids.Left);
                var t = Text(lean > 0 ? "+" + lean.ToString(CultureInfo.InvariantCulture) : lean.ToString(CultureInfo.InvariantCulture), 26 * U,
                    Math.Abs(lean) > 1 ? new SolidColorBrush(ink.Compared) : ink.Muted, SemiBold, 100 * U, 1);
                dc.PushOpacity(here.Alpha);
                Put(dc, t, new Point(here.At.X + d * 0.42, here.At.Y - d * 0.5 - t.Height * 0.6));
                dc.Pop();
            }
        }
        if (st.Name is { Length: > 0 } name && at.TryGetValue(after.Head >= 0 ? after.Head : before.Head, out var root))
        {
            var t = Text(name, 28 * U, ink.Muted, Code, 400 * U, 1);
            Put(dc, t, new Point(root.At.X - d / 2 - 24 * U - t.Width, root.At.Y - t.Height / 2));
        }
    }

    // ------------------------------------------------------------------ heaps

    private void DrawHeap(DrawingContext dc, Structure st, StructurePlan plan, Rect room, StructureMove? move,
        StructureState before, StructureState after, double p, double e, StructureInk ink)
    {
        var states = new[] { plan.First }.Concat(plan.Moves.Select(m => m.After)).ToList();
        int most = Math.Max(1, states.Max(s => s.Items.Count));
        int levels = (int)Math.Floor(Math.Log2(most)) + 1;

        // The array along the bottom, the tree above it.
        double cell = Math.Min(100 * U, room.Width * 0.92 / (most * 1.12));
        double band = cell + 60 * U;
        var tree = new Rect(room.X, room.Y, room.Width, Math.Max(60 * U, room.Height - band - 40 * U));
        double d = Math.Min(Math.Min(92 * U, tree.Width / (1 << (levels - 1)) * 0.8), tree.Height / levels * 0.75);
        double gap = levels > 1 ? Math.Min(150 * U, (tree.Height - d) / (levels - 1)) : 0;
        double y0 = tree.Y + (tree.Height - (d + (levels - 1) * gap)) / 2 + d / 2;
        Point Node(int k)
        {
            int level = (int)Math.Floor(Math.Log2(k + 1));
            int i = k + 1 - (1 << level);
            return new Point(tree.X + (i + 0.5) * tree.Width / (1 << level), y0 + level * gap);
        }

        int countBefore = before.Items.Count, countAfter = after.Items.Count;
        var pen = new Pen(new SolidColorBrush(ink.Edge), 3 * U);
        for (int k = 1; k < Math.Max(countBefore, countAfter); k++)
            DrawEdge(dc, pen, Node((k - 1) / 2), Node(k), d / 2, k < Math.Min(countBefore, countAfter) ? 1 : k < countAfter ? e : 1 - e);

        var lay = new StructureLayout(StructureKind.Array, new Rect(room.X, room.Bottom - band, room.Width, band), cell, cell, cell * 0.12, room.Bottom - band, 0);
        if (st.Indexes) DrawIndexes(dc, lay, countBefore, countAfter, e, ink);
        var ids = before.Items.Select(x => x.Id).Union(after.Items.Select(x => x.Id)).ToList();
        foreach (int id in ids)
        {
            int from = before.PlaceOf(id), to = after.PlaceOf(id);
            var look = CellState(move, before, after, id, p);
            string value = to >= 0 ? after.Items[to].Value : before.Items[from].Value;
            // In the tree: along the edges; the top lifting out when it is popped.
            var here = Between(from >= 0 ? Node(from) : null, to >= 0 ? Node(to) : null, e, to < 0 ? -d * 1.2 : d * 0.9);
            if (here is { } h)
            {
                // A swapped pair passes side by side, each bowing out to its own side of the edge.
                var centre = h.At;
                if (from >= 0 && to >= 0 && from != to && move?.Action == StructureAction.Swap)
                {
                    var way = Node(to) - Node(from);
                    if (way.Length > 1)
                    {
                        var side = new Vector(-way.Y, way.X);
                        side.Normalize();
                        centre += side * (move.Ids.Count > 1 && move.Ids[1] == id ? -1 : 1) * d * 0.65 * Math.Sin(Math.PI * e);
                    }
                }
                DrawNode(dc, centre, d / 2, h.Alpha, value, null, e, look, ink);
            }

            // In the array: a swapped pair arcs past each other, and an item that jumps far arcs over.
            Rect boxA = from >= 0 ? lay.Slot(from, countBefore) : Rect.Empty, boxB = to >= 0 ? lay.Slot(to, countAfter) : Rect.Empty;
            Rect box;
            double alpha = 1;
            if (from >= 0 && to >= 0)
            {
                box = new Rect(boxA.X + (boxB.X - boxA.X) * e, boxA.Y, cell, cell);
                if (from != to)
                {
                    bool under = move?.Action == StructureAction.Swap && move.Ids.Count > 1 && move.Ids[1] == id;
                    double lift = Math.Min(cell * 1.1, Math.Abs(boxB.X - boxA.X) * 0.35 + cell * 0.4) * Math.Sin(Math.PI * e);
                    box.Y += under ? lift : -lift;
                }
            }
            else if (to >= 0) { box = boxB; box.Offset(0, -cell * 1.3 * (1 - e)); alpha = Math.Clamp(e * 1.6, 0, 1); }
            else { box = boxA; box.Offset(0, -cell * 1.3 * e); alpha = 1 - e; }
            DrawStructureCell(dc, st, lay, box, alpha, value, null, e, look, ink, false);
        }
        DrawPointers(dc, st, lay, before, after, e, ink);
        if (st.Name is { Length: > 0 } name)
        {
            var t = Text(name, 28 * U, ink.Muted, Code, 400 * U, 1);
            var first = lay.Slot(0, Math.Max(1, countAfter));
            Put(dc, t, new Point(Math.Max(room.X, first.X - t.Width - 30 * U), first.Y + (first.Height - t.Height) / 2));
        }
    }

    // ------------------------------------------------------------------ hash tables

    private void DrawHashTable(DrawingContext dc, Structure st, StructurePlan plan, Rect room, StructureMove? move,
        StructureState before, StructureState after, double p, double e, StructureInk ink)
    {
        int n = Math.Clamp(st.Buckets ?? Structures.DefaultBuckets, Structures.FewestBuckets, Structures.MostBuckets);
        bool chain = st.Probe == ProbeKind.Chain;
        var states = new[] { plan.First }.Concat(plan.Moves.Select(m => m.After)).ToList();
        static int ChainAt(StructureState s, int id)
        {
            int bucket = s.Buckets.GetValueOrDefault(id, -1), k = 0;
            foreach (var item in s.Items)
            {
                if (item.Id == id) return k;
                if (s.Buckets.GetValueOrDefault(item.Id, -1) == bucket) k++;
            }
            return -1;
        }
        int longest = Math.Max(1, states.Max(s => s.Items.GroupBy(x => s.Buckets.GetValueOrDefault(x.Id, -1)).Select(g => g.Count()).DefaultIfEmpty(0).Max()));

        double row = Math.Min(104 * U, room.Height / n);
        double h = row * 0.8;
        double label = 56 * U;
        double box = chain ? h : Math.Min(260 * U, h * 3.2);
        double arrow = chain ? Math.Max(36 * U, h * 0.6) : 0;
        double node = chain ? Math.Min(h * 2.4, (room.Width * 0.9 - label - box - longest * arrow) / longest) : 0;
        double width = label + box + (chain ? longest * (arrow + node) : 0);
        double x0 = room.X + (room.Width - width) / 2;
        double boxX = x0 + label;
        double y0 = room.Y + (room.Height - n * row) / 2;
        Rect Bucket(int b) => new(boxX, y0 + b * row + (row - h) / 2, box, h);
        Rect? Place(StructureState s, int id)
        {
            if (!s.Buckets.TryGetValue(id, out int b)) return null;
            var slot = Bucket(b);
            if (!chain) return slot;
            int k = ChainAt(s, id);
            return new Rect(slot.Right + arrow + k * (arrow + node), slot.Y, node, h);
        }
        var lay = new StructureLayout(StructureKind.Hash, room, h, chain ? node : box, arrow, 0, 0);

        // The buckets: index, box, and the one being looked at lit.
        double Lit(int b) => (before.Slot == b ? 1 - e : 0) + (after.Slot == b ? e : 0);
        for (int b = 0; b < n; b++)
        {
            var r = Bucket(b);
            double lit = Math.Clamp(Lit(b), 0, 1);
            var t = Text(b.ToString(CultureInfo.InvariantCulture), 28 * U, lit > 0.5 ? new SolidColorBrush(ink.Accent) : ink.Muted, SemiBold, label, 1);
            Put(dc, t, new Point(r.X - 18 * U - t.Width, r.Y + (r.Height - t.Height) / 2));
            dc.DrawRoundedRectangle(new SolidColorBrush(Mix(ink.Back, ink.Cell, 0.6)), new Pen(new SolidColorBrush(ink.Edge), 2 * U), r, 8 * U, 8 * U);
            if (lit > 0.01)
            {
                dc.PushOpacity(lit);
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(ink.Accent), 4 * U), r, 8 * U, 8 * U);
                dc.Pop();
            }
            if (chain)
            {
                // A dot with an arrow to the first key, or a slash when the bucket is empty.
                double Full(StructureState s) => s.Items.Any(x => s.Buckets.GetValueOrDefault(x.Id, -1) == b) ? 1 : 0;
                double filled = Full(before) + (Full(after) - Full(before)) * e;
                var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                dc.PushOpacity(1 - filled);
                dc.DrawLine(new Pen(ink.Muted, 3 * U), new Point(r.X + r.Width * 0.25, r.Bottom - r.Height * 0.25), new Point(r.Right - r.Width * 0.25, r.Y + r.Height * 0.25));
                dc.Pop();
                dc.PushOpacity(filled);
                dc.DrawEllipse(ink.Text, null, c, 6 * U, 6 * U);
                dc.Pop();
            }
        }

        // Where each key is now; a new one comes down from the working above, one taken out drops away.
        var ids = before.Items.Select(x => x.Id).Union(after.Items.Select(x => x.Id)).ToList();
        var at = new Dictionary<int, (Rect Box, double Alpha)>();
        foreach (int id in ids)
        {
            Rect? a = Place(before, id), b = Place(after, id);
            if (a is { } ra && b is { } rb) at[id] = (new Rect(ra.X + (rb.X - ra.X) * e, ra.Y + (rb.Y - ra.Y) * e, ra.Width, ra.Height), 1);
            else if (b is { } comes)
            {
                var start = new Rect(room.X + (room.Width - comes.Width) / 2, room.Y - comes.Height * 1.2, comes.Width, comes.Height);
                at[id] = (new Rect(start.X + (comes.X - start.X) * e, start.Y + (comes.Y - start.Y) * e, comes.Width, comes.Height), Math.Clamp(e * 2.5, 0, 1));
            }
            else if (a is { } goes)
            {
                goes.Offset(goes.Width * 0.3 * e, h * 0.9 * e);
                at[id] = (goes, 1 - e);
            }
        }
        if (chain)
        {
            // Arrows from each bucket to its first key and from each key to the next, fading as they change.
            static IEnumerable<(int, int)> Links(StructureState s) => s.Items.GroupBy(x => s.Buckets.GetValueOrDefault(x.Id, -1)).Where(g => g.Key >= 0)
                .SelectMany(g => g.Select((x, k) => (k == 0 ? -1 - g.Key : g.ElementAt(k - 1).Id, x.Id)));
            var old = Links(before).ToHashSet();
            var fresh = Links(after).ToHashSet();
            var pen = new Pen(new SolidColorBrush(ink.Edge), 2.5 * U);
            foreach (var link in old.Union(fresh))
            {
                if (!at.TryGetValue(link.Item2, out var to)) continue;
                Point start;
                double alpha = old.Contains(link) ? fresh.Contains(link) ? 1 : 1 - e : e;
                if (link.Item1 < 0) { var r = Bucket(-1 - link.Item1); start = new Point(r.X + r.Width / 2 + 8 * U, r.Y + r.Height / 2); }
                else if (at.TryGetValue(link.Item1, out var from)) { start = new Point(from.Box.Right, from.Box.Y + from.Box.Height / 2); alpha *= from.Alpha; }
                else continue;
                var end = new Point(to.Box.X, to.Box.Y + to.Box.Height / 2);
                if ((end - start).Length < 12 * U) continue;
                dc.PushOpacity(alpha * to.Alpha);
                dc.DrawLine(pen, start, end - new Vector(10 * U, 0));
                DrawHead(dc, pen.Brush, end, end - start, 14 * U);
                dc.Pop();
            }
        }
        foreach (var (id, (r, alpha)) in at)
        {
            int k = after.PlaceOf(id), j = before.PlaceOf(id);
            string value = k >= 0 ? after.Items[k].Value : before.Items[j].Value;
            var look = CellState(move, before, after, id, p);
            bool goneBefore = before.Gone.Contains(id), goneAfter = after.Gone.Contains(id);
            double gone = goneBefore && goneAfter ? 1 : goneAfter ? e : goneBefore ? 1 - e : 0;
            if (gone < 1) DrawStructureCell(dc, st, lay, r, alpha * (1 - gone), value, null, e, look, ink, false);
            if (gone > 0)
            {
                // A key taken out with probing: its place marked, the key struck through.
                dc.PushOpacity(alpha * gone);
                var dashed = new Pen(new SolidColorBrush(ink.Edge), 2 * U) { DashStyle = new DashStyle(new[] { 3.0, 2.0 }, 0) };
                dc.DrawRoundedRectangle(new SolidColorBrush(Mix(ink.Back, ink.Cell, 0.5)), dashed, r, 8 * U, 8 * U);
                var t = Text(value, Math.Clamp(h * 0.42, 22 * U, 40 * U), ink.Muted, SemiBold, r.Width * 0.9, 1);
                var where = new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2);
                Put(dc, t, where);
                dc.DrawLine(new Pen(ink.Muted, 3 * U), new Point(where.X - 6 * U, r.Y + r.Height / 2), new Point(where.X + t.Width + 6 * U, r.Y + r.Height / 2));
                dc.Pop();
            }
        }
        if (st.Name is { Length: > 0 } name)
        {
            var t = Text(name, 28 * U, ink.Muted, Code, 400 * U, 1);
            var first = Bucket(0);
            Put(dc, t, new Point(first.X, first.Y - t.Height - 14 * U));
        }
    }
}
