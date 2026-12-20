using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Structure scenes: an array, stack, queue or linked list drawn as cells or nodes, each step moving from the state
/// before to the state after. Items keep their identity, so a swapped pair arcs past each other, a pushed item drops in,
/// a popped one lifts out, and a list's arrows fade from where they pointed to where they point now.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>Where a structure's places are: cells in a row (or a column, for a stack), sized for the most items it ever holds.</summary>
    private sealed record StructureLayout(StructureKind Kind, Rect Area, double Size, double Width, double Gap, double RowY, double BarRoom)
    {
        /// <summary>Place <paramref name="k"/> of <paramref name="count"/> (places past either end follow on, for arrows to null or one past the end).</summary>
        public Rect Slot(int k, int count)
        {
            if (Kind == StructureKind.Stack)
            {
                double bottom = RowY;
                return new Rect(Area.X + (Area.Width - Width) / 2, bottom - (k + 1) * Size - k * Gap, Width, Size);
            }
            double total = Math.Max(0, count * Width + (count - 1) * Gap);
            double x0 = Area.X + (Area.Width - total) / 2;
            return new Rect(x0 + k * (Width + Gap), RowY, Width, Size);
        }
    }

    private StructureLayout LayOutStructure(Structure st, StructurePlan plan, Rect area)
    {
        int most = Math.Max(1, new[] { plan.First.Items.Count }.Concat(plan.Moves.Select(m => m.After.Items.Count)).Max());
        if (st.Type == StructureKind.Stack)
        {
            // Room above the column for an item dropping in, and below for the stack's name.
            double size = Math.Min(110 * U, (area.Height - 150 * U) / (most + 1.4));
            double width = Math.Min(area.Width * 0.5, Math.Max(size * 2.4, 220 * U));
            double gap = size * 0.08;
            double used = (most + 1) * (size + gap);
            double bottom = area.Y + (area.Height + used) / 2 - 40 * U;
            return new StructureLayout(st.Type, area, size, width, gap, bottom, 0);
        }
        bool list = st.Type == StructureKind.List;
        double nodeShare = list ? 1.5 : 1, gapShare = list ? 0.75 : 0.12;
        double avail = area.Width * 0.92;
        double cell = Math.Min(130 * U, avail / (most * nodeShare + (most - 1) * gapShare + (list ? 0.6 : 0)));
        double barRoom = st.Bars ? Math.Min(area.Height * 0.42, 360 * U) : 0;
        // The row sits so that pointers (above), indexes and notes (below) and the bars all fit, centred together.
        double above = (st.Bars ? 30 * U : 110 * U) + barRoom, below = st.Bars ? 230 * U : 130 * U;
        double y = area.Y + (area.Height - (above + cell + below)) / 2 + above;
        return new StructureLayout(st.Type, area, cell, cell * nodeShare, cell * gapShare, y, barRoom);
    }

    private void DrawStructure(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Structure is not { } st || _timeline.Lesson(index)?.Structure is not { } plan) return;
        var area = LessonArea(index);
        if (s.Title is { Length: > 0 } heading)
        {
            var t = Text(TitleMarks.Plain(heading), 40 * U, CardText, Bold, area.Width, 1);
            dc.DrawText(t, new Point(area.X + (area.Width - t.Width) / 2, area.Y));
            area = new Rect(area.X, area.Y + t.Height + 20 * U, area.Width, Math.Max(40 * U, area.Height - t.Height - 20 * U));
        }
        var now = _poster ? (plan.Moves.Count > 0 ? (plan.Moves[^1], 1.0) : ((StructureMove, double)?)null) : plan.At(local);
        var move = now?.Item1;
        var before = move?.Before ?? plan.First;
        var after = move?.After ?? plan.First;
        double p = now?.Item2 ?? 1, e = VideoPlan.Ease(p);
        var lay = LayOutStructure(st, plan, area);
        var back = ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        var ink = new StructureInk(Luminance(back) > 0.5, back, Accent, CardText);
        if (st.Type is not (StructureKind.Array or StructureKind.Stack or StructureKind.Queue or StructureKind.List))
        {
            DrawShapedStructure(dc, st, plan, area, move, before, after, p, e, ink);
            return;
        }

        // Where each item is now: between its place before and its place after, a swapped pair arcing past each other,
        // an item coming in from outside, one going out to outside.
        var places = new Dictionary<int, (Rect Box, double Alpha, string Value, string? Was)>();
        var ids = before.Items.Select(x => x.Id).Union(after.Items.Select(x => x.Id)).ToList();
        foreach (int id in ids)
        {
            int from = before.PlaceOf(id), to = after.PlaceOf(id);
            Rect a = from >= 0 ? lay.Slot(from, before.Items.Count) : Rect.Empty, b = to >= 0 ? lay.Slot(to, after.Items.Count) : Rect.Empty;
            string value = to >= 0 ? after.Items[to].Value : before.Items[from].Value;
            string? was = from >= 0 && to >= 0 && before.Items[from].Value != value ? before.Items[from].Value : null;
            if (from >= 0 && to >= 0)
            {
                var box = new Rect(a.X + (b.X - a.X) * e, a.Y + (b.Y - a.Y) * e, a.Width, a.Height);
                if (move?.Action == StructureAction.Swap && move.Ids.Contains(id) && st.Type != StructureKind.Stack)
                {
                    // One arcs over, the other under, higher the further they go.
                    double lift = Math.Min(lay.Size * 1.1, Math.Abs(b.X - a.X) * 0.35 + lay.Size * 0.4) * Math.Sin(Math.PI * e);
                    box.Y += (move.Ids[0] == id ? -1 : 1) * lift;
                }
                places[id] = (box, 1, value, was);
            }
            else if (to >= 0)
            {
                // Coming in: pushed from above, enqueued from the right, inserted from below.
                var offset = move?.Action switch
                {
                    StructureAction.Push => new Vector(0, -lay.Size * 1.6),
                    StructureAction.Enqueue => new Vector(lay.Width * 1.8, 0),
                    _ => new Vector(0, lay.Size * 1.3),
                };
                var box = b;
                box.Offset(offset * (1 - e));
                places[id] = (box, Math.Clamp(e * 1.6, 0, 1), value, null);
            }
            else
            {
                // Going out: popped up, dequeued to the left, deleted downward.
                var offset = move?.Action switch
                {
                    StructureAction.Pop => new Vector(0, -lay.Size * 1.6),
                    StructureAction.Dequeue => new Vector(-lay.Width * 1.8, 0),
                    _ => new Vector(0, lay.Size * 1.3),
                };
                var box = a;
                box.Offset(offset * e);
                places[id] = (box, 1 - e, value, null);
            }
        }

        if (st.Type == StructureKind.Stack) DrawStackFrame(dc, lay, plan, ink);
        if (st.Type == StructureKind.Queue) DrawQueueFrame(dc, lay, after.Items.Count, plan, ink);
        if (st.Type == StructureKind.Array && st.Indexes) DrawIndexes(dc, lay, before.Items.Count, after.Items.Count, e, ink);
        if (st.Bars) DrawStructureBars(dc, st, plan, lay, places, move, after, ink);
        if (st.Type == StructureKind.List) DrawListArrows(dc, lay, before, after, places, e, ink);
        foreach (int id in ids)
        {
            var (box, alpha, value, was) = places[id];
            DrawStructureCell(dc, st, lay, box, alpha, value, was, e, CellState(move, before, after, id, p), ink, after.Next.GetValueOrDefault(id, -2) == -1);
        }
        DrawPointers(dc, st, lay, before, after, e, ink);
        if (st.Name is { Length: > 0 } name)
        {
            var t = Text(name, 28 * U, ink.Muted, Code, 400 * U, 1);
            if (st.Type == StructureKind.Stack)
                dc.DrawText(t, new Point(lay.Area.X + (lay.Area.Width - t.Width) / 2, lay.RowY + 16 * U));
            else
            {
                // Beside the first item where it is drawn now, so that the name keeps clear as the row moves.
                var first = lay.Slot(0, Math.Max(1, after.Items.Count));
                double left = places.Values.Where(v => v.Alpha > 0.5 && Math.Abs(v.Box.Y - first.Y) < first.Height / 2).Select(v => v.Box.X).DefaultIfEmpty(first.X).Min();
                dc.DrawText(t, new Point(Math.Max(lay.Area.X, left - t.Width - 30 * U), first.Y + (first.Height - t.Height) / 2));
            }
        }
        if (plan.Counts)
        {
            // The counts so far, at the top right, ticking as they go up.
            var words = plan.CountsSwaps ? $"comparisons {after.Comparisons}   swaps {after.Swaps}" : $"comparisons {after.Comparisons}";
            var t = Text(words, 28 * U, ink.Muted, SemiBold, 600 * U, 1);
            dc.DrawText(t, new Point(lay.Area.Right - t.Width, lay.Area.Y));
        }
        if (after.Note is { Length: > 0 } note)
        {
            var t = Text(note, 32 * U, CardText, Regular, lay.Area.Width * 0.9, 2);
            double y = st.Type == StructureKind.Stack ? lay.Area.Bottom - t.Height
                : lay.RowY + lay.Size + (st.Bars ? 170 * U : st.Indexes && st.Type == StructureKind.Array ? 70 * U : 44 * U);
            bool same = before.Note == note;
            dc.PushOpacity(same ? 1 : e);
            dc.DrawText(t, new Point(lay.Area.X + (lay.Area.Width - t.Width) / 2, Math.Min(y, lay.Area.Bottom - t.Height)));
            dc.Pop();
        }
    }

    /// <summary>The inks of a structure: on a light or a dark background.</summary>
    private sealed record StructureInk(bool Light, Color Back, Color Accent, Brush Text)
    {
        public Color Cell => Light ? Mix(Back, Colors.Black, 0.05) : Mix(Back, Colors.White, 0.08);
        public Color Edge => Light ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0x64, 0x74, 0x8B);
        public Brush Muted => new SolidColorBrush(Light ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0x94, 0xA3, 0xB8));
        public Color Compared => Light ? Color.FromRgb(0xF2, 0xA6, 0x00) : Color.FromRgb(0xD2, 0x8E, 0x05);
        public Color Placed => Light ? Color.FromRgb(0x00, 0x8A, 0x17) : Color.FromRgb(0x0A, 0xAC, 0x23);
        public Color Bar => Light ? Color.FromRgb(0x25, 0x7D, 0xE0) : Color.FromRgb(0x33, 0x8C, 0xED);
    }

    private enum CellLook { Plain, Compared, Lit, Moving, Done }

    /// <summary>How an item is drawn in this move: compared, marked, moving, done or plain.</summary>
    private static CellLook CellState(StructureMove? move, StructureState before, StructureState after, int id, double p)
    {
        if (move is not null && move.Action == StructureAction.Compare && move.Ids.Contains(id)) return CellLook.Compared;
        if (move is not null && move.Action is StructureAction.Swap or StructureAction.Set or StructureAction.Flip or StructureAction.Link && move.Ids.Contains(id) && p < 1) return CellLook.Moving;
        if (after.Lit.Contains(id)) return CellLook.Lit;
        if (after.Done.Contains(id)) return CellLook.Done;
        if (move?.Action == StructureAction.Swap && move.Ids.Contains(id)) return CellLook.Moving;
        return CellLook.Plain;
    }

    private void DrawStructureCell(DrawingContext dc, Structure st, StructureLayout lay, Rect box, double alpha, string value, string? was, double e,
        CellLook look, StructureInk ink, bool nullNext)
    {
        if (alpha <= 0.01) return;
        dc.PushOpacity(alpha);
        double r = 10 * U;
        var (fill, edge, width) = look switch
        {
            CellLook.Compared => (Mix(ink.Cell, ink.Compared, 0.28), ink.Compared, 4 * U),
            CellLook.Lit => (Mix(ink.Cell, ink.Accent, 0.28), ink.Accent, 4 * U),
            CellLook.Moving => (Mix(ink.Cell, ink.Accent, 0.18), ink.Accent, 3.5 * U),
            CellLook.Done => (ink.Placed, ink.Placed, 2 * U),
            _ => (ink.Cell, ink.Edge, 2 * U),
        };
        var text = look == CellLook.Done ? ContrastOn(fill) : ink.Text;
        bool list = st.Type == StructureKind.List;
        var valueBox = list ? new Rect(box.X, box.Y, box.Width * (1 / 1.5), box.Height) : box;
        dc.DrawRoundedRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(edge), width), box, r, r);
        if (list)
        {
            // The node's "next" part: a dot where its arrow starts, or a slash for null.
            var next = new Rect(valueBox.Right, box.Y, box.Width - valueBox.Width, box.Height);
            var line = new Pen(new SolidColorBrush(edge), Math.Max(2 * U, width * 0.75));
            dc.DrawLine(line, new Point(next.X, next.Y + 4 * U), new Point(next.X, next.Bottom - 4 * U));
            if (nullNext) dc.DrawLine(new Pen(ink.Muted, 3 * U), new Point(next.X + next.Width * 0.22, next.Bottom - next.Height * 0.25), new Point(next.Right - next.Width * 0.22, next.Y + next.Height * 0.25));
            else dc.DrawEllipse(ink.Text, null, new Point(next.X + next.Width / 2, next.Y + next.Height / 2), 6 * U, 6 * U);
        }
        // The value, as large as reads well and fits; a new value rises in as the old one goes.
        void Value(string v, double shift, double opacity)
        {
            double size = Math.Clamp(lay.Size * 0.42, 22 * U, 52 * U);
            var t = Text(v, size, text, SemiBold, 100000, 1);
            if (t.Width > valueBox.Width * 0.86) t = Text(v, Math.Max(16 * U, size * valueBox.Width * 0.86 / t.Width), text, SemiBold, 100000, 1);
            dc.PushOpacity(opacity);
            dc.DrawText(t, new Point(valueBox.X + (valueBox.Width - t.Width) / 2, valueBox.Y + (valueBox.Height - t.Height) / 2 + shift));
            dc.Pop();
        }
        if (was is not null && e < 1)
        {
            dc.PushClip(new RectangleGeometry(valueBox));
            Value(was, -e * valueBox.Height * 0.5, 1 - e);
            Value(value, (1 - e) * valueBox.Height * 0.5, e);
            dc.Pop();
        }
        else Value(value, 0, 1);
        dc.Pop();
    }

    /// <summary>An array's indexes under its cells; places that come or go fade.</summary>
    private void DrawIndexes(DrawingContext dc, StructureLayout lay, int countBefore, int countAfter, double e, StructureInk ink)
    {
        int most = Math.Max(countBefore, countAfter);
        for (int k = 0; k < most; k++)
        {
            double alpha = k >= countAfter ? 1 - e : k >= countBefore ? e : 1;
            var a = lay.Slot(k, countBefore);
            var b = lay.Slot(k, countAfter);
            double x = a.X + (b.X - a.X) * e + lay.Width / 2;
            var t = Text(k.ToString(CultureInfo.InvariantCulture), 26 * U, ink.Muted, Regular, 200 * U, 1);
            dc.PushOpacity(alpha);
            dc.DrawText(t, new Point(x - t.Width / 2, lay.RowY + lay.Size + 10 * U));
            dc.Pop();
        }
    }

    /// <summary>Each value as a bar above its cell, moving with it, in the colour of how the cell is drawn.</summary>
    private void DrawStructureBars(DrawingContext dc, Structure st, StructurePlan plan, StructureLayout lay,
        Dictionary<int, (Rect Box, double Alpha, string Value, string? Was)> places, StructureMove? move, StructureState after, StructureInk ink)
    {
        double most = new[] { plan.First }.Concat(plan.Moves.Select(m => m.After)).SelectMany(x => x.Items)
            .Select(x => Structures.Number(x.Value, out var n) ? Math.Abs(n) : 0).DefaultIfEmpty(1).Max();
        if (most <= 0) most = 1;
        foreach (var (id, (box, alpha, value, _)) in places)
        {
            if (!Structures.Number(value, out var n)) continue;
            double h = Math.Max(4 * U, Math.Abs(n) / most * (lay.BarRoom - 20 * U));
            var look = CellState(move, move?.Before ?? after, after, id, 1);
            var colour = look switch
            {
                CellLook.Compared => ink.Compared,
                CellLook.Lit or CellLook.Moving => ink.Accent,
                CellLook.Done => ink.Placed,
                _ => ink.Bar,
            };
            double w = box.Width * 0.62;
            var bar = new Rect(box.X + (box.Width - w) / 2, box.Y - 14 * U - h, w, h);
            dc.PushOpacity(alpha);
            dc.DrawRoundedRectangle(new SolidColorBrush(colour), null, bar, 5 * U, 5 * U);
            dc.Pop();
        }
    }

    /// <summary>A stack's frame: a box open at the top, as tall as the most it holds.</summary>
    private void DrawStackFrame(DrawingContext dc, StructureLayout lay, StructurePlan plan, StructureInk ink)
    {
        int most = Math.Max(1, new[] { plan.First.Items.Count }.Concat(plan.Moves.Select(m => m.After.Items.Count)).Max());
        var low = lay.Slot(0, 1);
        var high = lay.Slot(most, 1);
        double pad = 12 * U;
        var pen = new Pen(new SolidColorBrush(ink.Edge), 4 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(low.X - pad, high.Y + high.Height * 0.5), false, false);
            ctx.LineTo(new Point(low.X - pad, low.Bottom + pad), true, true);
            ctx.LineTo(new Point(low.Right + pad, low.Bottom + pad), true, true);
            ctx.LineTo(new Point(low.Right + pad, high.Y + high.Height * 0.5), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    /// <summary>A queue's frame: rails above and below, open at both ends, with the way in and the way out marked.</summary>
    private void DrawQueueFrame(DrawingContext dc, StructureLayout lay, int count, StructurePlan plan, StructureInk ink)
    {
        int most = Math.Max(1, new[] { plan.First.Items.Count }.Concat(plan.Moves.Select(m => m.After.Items.Count)).Max());
        var first = lay.Slot(0, most);
        var last = lay.Slot(most - 1, most);
        double pad = 14 * U;
        var pen = new Pen(new SolidColorBrush(ink.Edge), 4 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        double left = first.X - lay.Gap - 30 * U, right = last.Right + lay.Gap + 30 * U;
        dc.DrawLine(pen, new Point(left, first.Y - pad), new Point(right, first.Y - pad));
        dc.DrawLine(pen, new Point(left, first.Bottom + pad), new Point(right, first.Bottom + pad));
        var outWord = Text("out", 26 * U, ink.Muted, SemiBold, 200 * U, 1);
        var inWord = Text("in", 26 * U, ink.Muted, SemiBold, 200 * U, 1);
        double mid = first.Y + first.Height / 2;
        dc.DrawText(outWord, new Point(left - 16 * U - outWord.Width, mid - outWord.Height / 2));
        dc.DrawText(inWord, new Point(right + 16 * U, mid - inWord.Height / 2));
    }

    /// <summary>
    /// A list's arrows, from each node's dot to the node it points to: straight to the next node on the right, curving
    /// over a node it skips, curving under to a node on the left. An arrow kept from the state before stays; one that goes
    /// fades out as its new one fades in.
    /// </summary>
    private void DrawListArrows(DrawingContext dc, StructureLayout lay, StructureState before, StructureState after,
        Dictionary<int, (Rect Box, double Alpha, string Value, string? Was)> places, double e, StructureInk ink)
    {
        var old = before.Next.Where(x => x.Value >= 0).Select(x => (x.Key, x.Value)).ToHashSet();
        var now = after.Next.Where(x => x.Value >= 0).Select(x => (x.Key, x.Value)).ToHashSet();
        foreach (var arrow in old.Union(now))
        {
            if (!places.TryGetValue(arrow.Key, out var from) || !places.TryGetValue(arrow.Value, out var to)) continue;
            double alpha = (old.Contains(arrow) ? 1 : e) * (now.Contains(arrow) ? 1 : 1 - e) * Math.Min(from.Alpha, to.Alpha);
            if (alpha <= 0.01) continue;
            var dot = new Point(from.Box.Right - from.Box.Width / 6, from.Box.Y + from.Box.Height / 2);
            var colour = new SolidColorBrush(Mix(ink.Edge, ink.Light ? Colors.Black : Colors.White, 0.45));
            var pen = new Pen(colour, 3.5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var g = new StreamGeometry();
            Point tip;
            Vector way;
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(dot, false, false);
                if (to.Box.X > from.Box.Right - 1 && to.Box.X - from.Box.Right < lay.Gap * 1.6)
                {
                    tip = new Point(to.Box.X - 3 * U, to.Box.Y + to.Box.Height / 2);
                    ctx.LineTo(tip, true, true);
                    way = new Vector(1, 0);
                }
                else
                {
                    bool back = to.Box.X <= from.Box.X;
                    double y = back ? Math.Max(from.Box.Bottom, to.Box.Bottom) + lay.Size * 0.7 : Math.Min(from.Box.Y, to.Box.Y) - lay.Size * 0.7;
                    var start = new Point(dot.X, back ? from.Box.Bottom : from.Box.Y);
                    tip = new Point(to.Box.X + to.Box.Width / 3, back ? to.Box.Bottom + 3 * U : to.Box.Y - 3 * U);
                    ctx.LineTo(start, true, true);
                    ctx.BezierTo(new Point(start.X, y), new Point(tip.X, y), tip, true, true);
                    way = new Vector(0, back ? -1 : 1);
                }
            }
            g.Freeze();
            dc.PushOpacity(alpha);
            dc.DrawGeometry(null, pen, g);
            DrawHead(dc, colour, tip, way, 14 * U);
            dc.Pop();
        }
    }

    /// <summary>An arrowhead at <paramref name="tip"/> pointing along <paramref name="way"/>.</summary>
    private static void DrawHead(DrawingContext dc, Brush brush, Point tip, Vector way, double size)
    {
        way.Normalize();
        var side = new Vector(-way.Y, way.X);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(tip, true, true);
            ctx.LineTo(tip - way * size + side * size * 0.55, true, true);
            ctx.LineTo(tip - way * size - side * size * 0.55, true, true);
        }
        g.Freeze();
        dc.DrawGeometry(brush, null, g);
    }

    /// <summary>
    /// The named arrows (i, j, low, high; a stack's top, a queue's front and back, a list's head), each sliding from its
    /// place before to its place after; names at one place share one label.
    /// </summary>
    private void DrawPointers(DrawingContext dc, Structure st, StructureLayout lay, StructureState before, StructureState after, double e, StructureInk ink)
    {
        Dictionary<string, int> Named(StructureState x)
        {
            var named = new Dictionary<string, int>(x.Pointers, StringComparer.Ordinal);
            int n = x.Items.Count;
            switch (st.Type)
            {
                case StructureKind.Stack when n > 0 && !named.ContainsKey("top"): named["top"] = n - 1; break;
                case StructureKind.Queue when n > 0:
                    if (!named.ContainsKey("front")) named["front"] = 0;
                    if (!named.ContainsKey("back")) named["back"] = n - 1;
                    break;
                case StructureKind.List when !named.ContainsKey("head"): named["head"] = x.Head >= 0 ? x.PlaceOf(x.Head) : -1; break;
            }
            return named;
        }
        bool under = st.Bars && st.Type == StructureKind.Array;
        var was = Named(before);
        var will = Named(after);
        // Each name's place now, and how much it shows.
        var spots = new List<(string Name, Point At, double Alpha)>();
        foreach (var name in was.Keys.Union(will.Keys))
        {
            bool from = was.TryGetValue(name, out int a), to = will.TryGetValue(name, out int b);
            var pa = Anchor(from ? a : b, before.Items.Count);
            var pb = Anchor(to ? b : a, after.Items.Count);
            var at = new Point(pa.X + (pb.X - pa.X) * e, pa.Y + (pb.Y - pa.Y) * e);
            spots.Add((name, at, from && to ? 1 : from ? 1 - e : e));
        }
        Point Anchor(int place, int count)
        {
            var box = lay.Slot(place, Math.Max(count, 1));
            if (st.Type == StructureKind.List && place < 0) box = lay.Slot(-1, Math.Max(count, 1));
            return st.Type == StructureKind.Stack ? new Point(box.Right + 18 * U, box.Y + box.Height / 2)
                : st.Type == StructureKind.List ? new Point(box.X + box.Width / 3, box.Y - 14 * U)
                : under ? new Point(box.X + box.Width / 2, box.Bottom + (st.Indexes ? 48 * U : 14 * U))
                : new Point(box.X + box.Width / 2, box.Y - 14 * U);
        }
        // Names near one another share a label: "i, j".
        var groups = new List<List<(string Name, Point At, double Alpha)>>();
        foreach (var spot in spots.OrderBy(x => x.At.X).ThenBy(x => x.At.Y))
        {
            var near = groups.FirstOrDefault(g => (g[0].At - spot.At).Length < lay.Width * 0.3);
            if (near is null) groups.Add(new() { spot }); else near.Add(spot);
        }
        bool upright = st.Type != StructureKind.Stack;
        double reach = upright ? 56 * U : 70 * U;
        // Pointers in the text's colour: the accent marks cells lit, amber those compared.
        var colour = ink.Text;
        var pen = new Pen(colour, 3.5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        foreach (var g in groups)
        {
            double alpha = g.Max(x => x.Alpha);
            if (alpha <= 0.01) continue;
            var at = new Point(g.Average(x => x.At.X), g.Average(x => x.At.Y));
            var label = Text(string.Join(", ", g.OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => x.Name)), 28 * U, colour, Bold, 400 * U, 1);
            dc.PushOpacity(alpha);
            if (upright && under)
            {
                // Under the cells when bars stand over them, pointing up.
                var foot = new Point(at.X, at.Y + reach);
                dc.DrawLine(pen, foot, at + new Vector(0, 4 * U));
                DrawHead(dc, colour, at, new Vector(0, -1), 14 * U);
                dc.DrawText(label, new Point(at.X - label.Width / 2, foot.Y + 2 * U));
            }
            else if (upright)
            {
                // Over the bars when there are bars, so the arrow points down past them to the cell.
                var top = new Point(at.X, at.Y - reach);
                dc.DrawLine(pen, top, at - new Vector(0, 4 * U));
                DrawHead(dc, colour, at, new Vector(0, 1), 14 * U);
                dc.DrawText(label, new Point(at.X - label.Width / 2, top.Y - label.Height - 2 * U));
            }
            else
            {
                var end = new Point(at.X + reach, at.Y);
                dc.DrawLine(pen, end, at + new Vector(4 * U, 0));
                DrawHead(dc, colour, at, new Vector(-1, 0), 14 * U);
                dc.DrawText(label, new Point(end.X + 10 * U, at.Y - label.Height / 2));
            }
            dc.Pop();
        }
    }
}
