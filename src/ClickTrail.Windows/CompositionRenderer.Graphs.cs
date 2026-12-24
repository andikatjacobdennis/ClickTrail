using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Graphs: nodes in circles and edges between them (arrows when they go one way, weights in small tags), the edge looked
/// at lit as it is followed, the tree taken drawn green, labels such as distances that change in place, the way found
/// drawn thick from its start, and the queue, stack or list beside the graph with the next one out at the top.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>Each graph's layout, worked out once.</summary>
    private readonly ConditionalWeakTable<Structure, IReadOnlyList<(double X, double Y)>> _graphLayouts = new();

    private void DrawGraph(DrawingContext dc, Structure st, StructurePlan plan, Rect room, StructureMove? move,
        StructureState before, StructureState after, double p, double e, StructureInk ink)
    {
        int n = st.Items.Count;
        if (n == 0) return;
        var layout = _graphLayouts.GetValue(st, Structures.GraphLayout);
        var edges = Structures.GraphEdges(st);
        bool beside = plan.First.Waiting.Count > 0 || plan.Moves.Any(m => m.After.Waiting.Count > 0);
        var area = beside ? new Rect(room.X, room.Y, room.Width * 0.76, room.Height) : room;

        // Nodes as large as read well, smaller when they come close; room left round them for labels.
        double radius = Math.Clamp(Math.Min(area.Width, area.Height) * 0.065, 28 * U, 46 * U);
        Point Place(int i, double r)
        {
            double mx = r * 1.8, my = r * 1.6;
            return new Point(area.X + mx + layout[i].X * Math.Max(0, area.Width - 2 * mx), area.Y + my + layout[i].Y * Math.Max(0, area.Height - 2 * my));
        }
        double nearest = double.MaxValue;
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++) nearest = Math.Min(nearest, (Place(i, radius) - Place(j, radius)).Length);
        if (nearest < radius * 2.8) radius = Math.Max(20 * U, nearest / 2.8);
        var at = Enumerable.Range(0, n).Select(i => Place(i, radius)).ToArray();
        double small = Math.Clamp(radius * 0.58, 20 * U, 28 * U);

        // Each edge as a curve from rim to rim; a pair of edges each way between two nodes bow apart.
        var curves = new (Point S, Point C, Point E, bool Ok)[edges.Count];
        for (int k = 0; k < edges.Count; k++)
        {
            var (f, t, _) = edges[k];
            if (f < 0 || t < 0 || f == t) continue;
            var d = at[t] - at[f];
            if (d.Length < radius * 2.2) continue;
            bool twin = st.Directed && edges.Any(o => o.From == t && o.To == f);
            var normal = new Vector(-d.Y, d.X) / d.Length;
            var c = at[f] + d / 2 + normal * (twin ? d.Length * 0.16 : 0);
            Vector ws = c - at[f], we = c - at[t];
            ws.Normalize();
            we.Normalize();
            Point s = at[f] + ws * radius, end = at[t] + we * radius;
            curves[k] = (s, twin ? c : s + (end - s) / 2, end, true);
        }
        Point On(int k, double u)
        {
            var (s, c, end, _) = curves[k];
            double a = (1 - u) * (1 - u), b = 2 * (1 - u) * u, z = u * u;
            return new Point(a * s.X + b * c.X + z * end.X, a * s.Y + b * c.Y + z * end.Y);
        }
        double head = Math.Max(14 * U, radius * 0.42);
        // Part of an edge, from one share of its length to another, and its arrowhead when it reaches the end.
        void Stroke(int k, Color colour, double width, double from, double to, double alpha)
        {
            if (!curves[k].Ok || alpha <= 0.01 || to - from <= 0.001) return;
            bool arrow = st.Directed && to >= 0.999;
            var tip = curves[k].E;
            var way = tip - curves[k].C;
            if (way.Length < 1e-6) way = tip - curves[k].S;
            way.Normalize();
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                const int Steps = 24;
                ctx.BeginFigure(On(k, from), false, false);
                for (int j = 1; j <= Steps; j++)
                {
                    var q = On(k, from + (to - from) * j / Steps);
                    if (arrow && j == Steps) q = tip - way * head * 0.8;
                    ctx.LineTo(q, true, true);
                }
            }
            g.Freeze();
            var brush = new SolidColorBrush(colour);
            dc.PushOpacity(alpha);
            dc.DrawGeometry(null, new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
            if (arrow) DrawHead(dc, brush, tip, way, head);
            dc.Pop();
        }
        for (int k = 0; k < edges.Count; k++) Stroke(k, ink.Edge, 3 * U, 0, 1, 1);

        // The tree taken so far: green, coming in once the edge has been followed.
        foreach (int k in before.Taken.Union(after.Taken))
        {
            bool was = before.Taken.Contains(k), now = after.Taken.Contains(k);
            double alpha = was && now ? 1 : now ? Math.Clamp((e - 0.35) / 0.4, 0, 1) : 1 - e;
            Stroke(k, ink.Placed, 6 * U, 0, 1, alpha);
        }

        // The way found: thick, swept along from its start, one edge after another.
        var route = RouteOrder(st, after.Route, edges);
        for (int j = 0; j < route.Count; j++)
        {
            var (k, forward) = route[j];
            double grow = before.Route.Contains(k) ? 1 : Math.Clamp(e * route.Count - j, 0, 1);
            if (forward) Stroke(k, ink.Accent, 9 * U, 0, grow, 1);
            else Stroke(k, ink.Accent, 9 * U, 1 - grow, 1, 1);
        }
        foreach (int k in before.Route.Where(k => !after.Route.Contains(k))) Stroke(k, ink.Accent, 9 * U, 0, 1, 1 - e);

        // The edge looked at: lit, followed out from the node it is looked at from.
        var far = new HashSet<int>();
        foreach (int k in after.Tried)
        {
            if (!curves[k].Ok) continue;
            var (f, t, _) = edges[k];
            bool fromEnd = before.Head == t || (before.Head != f && before.Done.Contains(t) && !before.Done.Contains(f));
            far.Add(fromEnd ? f : t);
            double grow = before.Tried.Contains(k) ? 1 : Math.Clamp(e * 1.8, 0, 1);
            if (fromEnd) Stroke(k, ink.Compared, 7 * U, 1 - grow, 1, 1);
            else Stroke(k, ink.Compared, 7 * U, 0, grow, 1);
        }

        // Weights, in tags on their edges: in the middle, or moved along the edge off crossings, nodes and other tags.
        var tagTexts = edges.Select(e => e.Weight is { } w ? Text(w, small, ink.Text, SemiBold, 400 * U, 1) : null).ToArray();
        var tagPlaces = Structures.TagPlaces(
            curves.Select(c => c.Ok ? new EdgeCurve(c.S.X, c.S.Y, c.C.X, c.C.Y, c.E.X, c.E.Y) : (EdgeCurve?)null).ToList(),
            tagTexts.Select(t => t is null ? ((double W, double H)?)null : (t.Width + 18 * U, t.Height + 6 * U)).ToList(),
            at.Select(q => (q.X, q.Y)).ToList(), radius);
        for (int k = 0; k < edges.Count; k++)
        {
            if (tagTexts[k] is not { } t || !curves[k].Ok) continue;
            var mid = On(k, tagPlaces[k]);
            var box = new Rect(mid.X - t.Width / 2 - 9 * U, mid.Y - t.Height / 2 - 3 * U, t.Width + 18 * U, t.Height + 6 * U);
            bool lit = after.Tried.Contains(k);
            dc.DrawRoundedRectangle(new SolidColorBrush(ink.Back), new Pen(new SolidColorBrush(lit ? ink.Compared : ink.Edge), lit ? 3 * U : 1.5 * U), box, box.Height / 2, box.Height / 2);
            Put(dc, t, new Point(box.X + 9 * U, box.Y + 3 * U));
        }

        // Nodes: the one under way in the accent, the one looked at in amber, those visited green.
        for (int i = 0; i < n; i++)
        {
            bool current = (e < 0.5 ? before.Head : after.Head) == i;
            bool visited = after.Done.Contains(i);
            var look = current ? CellLook.Lit : far.Contains(i) ? CellLook.Compared : after.Lit.Contains(i) ? CellLook.Lit : visited ? CellLook.Done : CellLook.Plain;
            if (look == CellLook.Done && !before.Done.Contains(i))
            {
                DrawNode(dc, at[i], radius, 1, st.Items[i], null, e, CellLook.Plain, ink);
                DrawNode(dc, at[i], radius, Math.Clamp(e * 1.5, 0, 1), st.Items[i], null, e, CellLook.Done, ink);
            }
            else DrawNode(dc, at[i], radius, 1, st.Items[i], null, e, look, ink);
        }

        // Labels at each node's top right; a new one comes in as the old one goes, its tag lit while it changes.
        for (int i = 0; i < n; i++)
        {
            string? a = before.Labels.GetValueOrDefault(i), b = after.Labels.GetValueOrDefault(i);
            if (a is null && b is null) continue;
            var corner = at[i] + new Vector(radius * 0.62, -radius * 0.78);
            void Tag(string words, double alpha, bool changed)
            {
                if (alpha <= 0.01) return;
                var t = Text(st.Solve is not null ? InViewersWay(words) : words, small, ink.Text, Bold, 400 * U, 1);
                double w = Math.Max(t.Height, t.Width + 16 * U), h = t.Height + 4 * U;
                var box = new Rect(corner.X, corner.Y - h, w, h);
                dc.PushOpacity(alpha);
                dc.DrawRoundedRectangle(new SolidColorBrush(Mix(ink.Back, ink.Cell, 0.9)), new Pen(new SolidColorBrush(changed ? ink.Compared : ink.Edge), changed ? 3 * U : 1.5 * U),
                    box, h / 2, h / 2);
                Put(dc, t, new Point(box.X + (w - t.Width) / 2, box.Y + 2 * U));
                dc.Pop();
            }
            if (a == b) Tag(b!, 1, false);
            else
            {
                if (a is not null) Tag(a, Math.Clamp(1 - e / 0.35, 0, 1), false);
                if (b is not null) Tag(b, Math.Clamp((e - 0.3) / 0.35, 0, 1), true);
            }
        }

        if (beside) DrawWaiting(dc, new Rect(room.Right - room.Width * 0.2, room.Y, room.Width * 0.2, room.Height), st, plan, before, after, e, ink);
    }

    /// <summary>The edges of the way found, in order from its start, each with the way it is drawn (from its first node or its second).</summary>
    private static List<(int Edge, bool Forward)> RouteOrder(Structure st, IReadOnlySet<int> route, IReadOnlyList<(int From, int To, string? Weight)> edges)
    {
        var order = new List<(int, bool)>();
        if (route.Count == 0) return order;
        var ends = route.SelectMany(k => new[] { edges[k].From, edges[k].To }).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        int start = st.From is { } from && ends.ContainsKey(st.Items.IndexOf(from)) ? st.Items.IndexOf(from)
            : ends.Where(x => x.Value == 1).Select(x => x.Key).DefaultIfEmpty(edges[route.First()].From).Min();
        var left = route.ToHashSet();
        for (int node = start; left.Count > 0;)
        {
            int k = left.FirstOrDefault(x => edges[x].From == node || edges[x].To == node, -1);
            if (k < 0) break;
            left.Remove(k);
            bool forward = edges[k].From == node;
            order.Add((k, forward));
            node = forward ? edges[k].To : edges[k].From;
        }
        foreach (int k in left) order.Add((k, true));
        return order;
    }

    /// <summary>The list beside a graph: a queue, a stack or a list kept in order, the next one out at the top.</summary>
    private void DrawWaiting(DrawingContext dc, Rect area, Structure st, StructurePlan plan, StructureState before, StructureState after, double e, StructureInk ink)
    {
        string title = st.Solve switch
        {
            SolveKind.Bfs => "queue",
            SolveKind.Dfs => "stack",
            SolveKind.Dijkstra => "nearest first",
            SolveKind.Prim => "cheapest first",
            _ => st.Steps.Any(x => x.Push is not null || x.Pop) ? "stack" : "queue",
        };
        bool stack = title == "stack";
        List<StructureItem> Shown(StructureState s) => stack ? s.Waiting.Reverse().ToList() : s.Waiting.ToList();
        var was = Shown(before);
        var now = Shown(after);
        int most = Math.Max(4, plan.Moves.Select(m => m.After.Waiting.Count).Append(plan.First.Waiting.Count).Max());
        var heading = Text(title, 26 * U, ink.Muted, SemiBold, area.Width, 1);
        double rowH = Math.Clamp((area.Height - heading.Height - 24 * U) / most - 6 * U, 30 * U, 58 * U);
        double rowW = area.Width * 0.86;
        double height = heading.Height + 14 * U + most * (rowH + 6 * U);
        double top = area.Y + Math.Max(0, (area.Height - height) / 2);
        double x = area.X + (area.Width - rowW) / 2;
        Put(dc, heading, new Point(area.X + (area.Width - heading.Width) / 2, top));
        double y0 = top + heading.Height + 14 * U;
        Rect Row(int k) => new(x, y0 + k * (rowH + 6 * U), rowW, rowH);
        double size = Math.Min(26 * U, rowH * 0.5);
        // When the next one out leaves, the rest move up once it has mostly gone.
        bool frontGoes = was.Count > 0 && now.All(v => v.Id != was[0].Id);
        double shift = frontGoes ? Math.Clamp((e - 0.3) / 0.7, 0, 1) : e;
        foreach (int id in was.Select(v => v.Id).Union(now.Select(v => v.Id)))
        {
            int a = was.FindIndex(v => v.Id == id), b = now.FindIndex(v => v.Id == id);
            Rect r;
            double alpha = 1;
            if (a >= 0 && b >= 0) { Rect p = Row(a), q = Row(b); r = new Rect(p.X, p.Y + (q.Y - p.Y) * shift, rowW, rowH); }
            else if (b >= 0)
            {
                // Joining: a queue at its back (from below), a stack on its top (from above), a kept list in its place (from the side).
                r = Row(b);
                bool back = !stack && b == now.Count - 1 && title == "queue", onTop = stack && b == 0;
                r.Offset(back || onTop ? 0 : rowW * 0.25 * (1 - e), back ? rowH * 0.8 * (1 - e) : onTop ? -rowH * 0.8 * (1 - e) : 0);
                alpha = Math.Clamp(e * 1.6, 0, 1);
            }
            else
            {
                // Leaving: the next one out goes up and away; one taken from the middle goes to the side.
                r = Row(a);
                r.Offset(a == 0 ? 0 : rowW * 0.25 * e, a == 0 ? -rowH * 0.6 * e : 0);
                alpha = Math.Clamp(1 - e * 1.6, 0, 1);
            }
            bool next = (e < 0.5 ? a : b) == 0;
            dc.PushOpacity(alpha);
            dc.DrawRoundedRectangle(new SolidColorBrush(next ? Mix(ink.Cell, ink.Accent, 0.2) : ink.Cell),
                new Pen(new SolidColorBrush(next ? ink.Accent : ink.Edge), next ? 3.5 * U : 1.5 * U), r, 8 * U, 8 * U);
            // An entry whose words change (a shorter distance found) shows the new words as the old ones go.
            string? old = a >= 0 ? was[a].Value : null, words = b >= 0 ? now[b].Value : null;
            void Words(string v, double o)
            {
                var t = Text(v, size, ink.Text, SemiBold, rowW * 0.92, 1);
                dc.PushOpacity(o);
                Put(dc, t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2));
                dc.Pop();
            }
            if (old is not null && words is not null && old != words) { Words(old, Math.Clamp(1 - e * 2, 0, 1)); Words(words, Math.Clamp(e * 2 - 1, 0, 1)); }
            else Words(words ?? old!, 1);
            dc.Pop();
        }
    }
}

