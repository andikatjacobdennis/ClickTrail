using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Tables that fill cell by cell with arrows from the cells each value comes from, call trees that grow as calls are
/// made (the call stack beside them) and pass answers back up, set diagrams with regions lit, and maps of keys and values.
/// </summary>
public sealed partial class CompositionRenderer
{
    // ------------------------------------------------------------------ tables

    private void DrawTable(DrawingContext dc, Structure st, StructurePlan plan, Rect room, StructureMove? move,
        StructureState before, StructureState after, double p, double e, StructureInk ink)
    {
        var (rows, columns) = Structures.TableShape(st);
        if (rows.Count == 0 || columns.Count == 0) return;
        bool rowLabels = rows.Any(x => x.Length > 0), columnLabels = columns.Any(x => x.Length > 0);
        double label = rowLabels ? Math.Min(120 * U, Math.Max(60 * U, rows.Max(x => x.Length) * 18 * U + 30 * U)) : 0;
        double top = columnLabels ? 56 * U : 0;
        double h = Math.Min(88 * U, (room.Height - top) / rows.Count);
        double w = Math.Min(Math.Max(h, 140 * U), (room.Width - label) / columns.Count);
        h = Math.Min(h, w * 1.1);
        double x0 = room.X + (room.Width - (label + columns.Count * w)) / 2 + label;
        double y0 = room.Y + (room.Height - (top + rows.Count * h)) / 2 + top;
        Rect Cell(int r, int c) => new(x0 + c * w, y0 + r * h, w, h);
        Point Middle(int id) { var r = Cell(id / columns.Count, id % columns.Count); return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }

        int target = move?.Action == StructureAction.Fill ? move.Ids[0] : -1;
        var from = move?.Action == StructureAction.Fill ? move.Ids.Skip(1).ToHashSet() : new HashSet<int>();
        int targetRow = target >= 0 ? target / columns.Count : -1, targetColumn = target >= 0 ? target % columns.Count : -1;

        // The labels: the row and column of the cell being filled lit.
        double size = Math.Clamp(h * 0.4, 24 * U, 40 * U);
        for (int c = 0; c < columns.Count && columnLabels; c++)
        {
            var t = Text(columns[c], size, c == targetColumn ? new SolidColorBrush(ink.Accent) : ink.Muted, SemiBold, w, 1);
            var r = Cell(0, c);
            dc.DrawText(t, new Point(r.X + (w - t.Width) / 2, y0 - top + (top - t.Height) / 2));
        }
        for (int row = 0; row < rows.Count && rowLabels; row++)
        {
            var t = Text(rows[row], size, row == targetRow ? new SolidColorBrush(ink.Accent) : ink.Muted, SemiBold, label, 1);
            var r = Cell(row, 0);
            dc.DrawText(t, new Point(r.X - 20 * U - t.Width, r.Y + (h - t.Height) / 2));
        }

        // The cells: the one being filled, the ones it comes from, the answer's cells lit.
        var edge = new Pen(new SolidColorBrush(ink.Edge), 1.5 * U);
        for (int id = 0; id < after.Items.Count; id++)
        {
            var r = Cell(id / columns.Count, id % columns.Count);
            string value = after.Items[id].Value, was = id < before.Items.Count ? before.Items[id].Value : value;
            var (fill, line, width) = id == target ? (Mix(ink.Cell, ink.Accent, 0.22 * Math.Min(1, e * 3)), ink.Accent, 3.5 * U)
                : from.Contains(id) ? (Mix(ink.Cell, ink.Compared, 0.3), ink.Compared, 3.5 * U)
                : after.Lit.Contains(id) ? (Mix(ink.Cell, ink.Accent, 0.32), ink.Accent, 3.5 * U)
                : (value.Length > 0 ? ink.Cell : Mix(ink.Back, ink.Cell, 0.5), ink.Edge, 1.5 * U);
            dc.DrawRectangle(new SolidColorBrush(fill), edge, r);
            if (width > 2 * U)
            {
                var inner = r;
                inner.Inflate(-width / 2, -width / 2);
                dc.DrawRectangle(null, new Pen(new SolidColorBrush(line), width), inner);
            }
            void Value(string v, double alpha, double shift)
            {
                if (v.Length == 0 || alpha <= 0.01) return;
                var t = Text(v, size, ink.Text, SemiBold, 100000, 1);
                if (t.Width > w * 0.86) t = Text(v, Math.Max(16 * U, size * w * 0.86 / t.Width), ink.Text, SemiBold, 100000, 1);
                dc.PushOpacity(alpha);
                dc.DrawText(t, new Point(r.X + (w - t.Width) / 2, r.Y + (h - t.Height) / 2 + shift));
                dc.Pop();
            }
            if (was != value && e < 1)
            {
                dc.PushClip(new RectangleGeometry(r));
                Value(was, 1 - e, -e * h * 0.5);
                Value(value, Math.Clamp(e * 1.4, 0, 1), (1 - e) * h * 0.5);
                dc.Pop();
            }
            else Value(value, 1, 0);
        }

        // Arrows from the cells the value comes from to the cell being filled.
        if (target >= 0)
        {
            var pen = new Pen(new SolidColorBrush(ink.Compared), 3.5 * U) { StartLineCap = PenLineCap.Round };
            dc.PushOpacity(Math.Clamp(e * 3, 0, 1));
            foreach (int id in from)
            {
                Point a = Middle(id), b = Middle(target);
                var way = b - a;
                if (way.Length < 1) continue;
                way.Normalize();
                a += way * Math.Min(w, h) * 0.28;
                b -= way * Math.Min(w, h) * 0.3;
                dc.DrawLine(pen, a, b - way * 8 * U);
                DrawHead(dc, pen.Brush, b, way, 16 * U);
            }
            dc.Pop();
        }
        if (st.Name is { Length: > 0 } name)
        {
            var t = Text(name, 28 * U, ink.Muted, Code, 400 * U, 1);
            dc.DrawText(t, new Point(x0 - label, y0 - top - t.Height - 10 * U));
        }
    }

    // ------------------------------------------------------------------ call trees

    private void DrawCallTree(DrawingContext dc, Structure st, StructurePlan plan, Rect room, StructureMove? move,
        StructureState before, StructureState after, double p, double e, StructureInk ink)
    {
        // Laid out once, from every call ever made, so that nothing moves as the tree grows.
        var whole = plan.Moves.Count > 0 ? plan.Moves[^1].After : plan.First;
        var callers = whole.Callers;
        var kids = whole.Items.ToDictionary(x => x.Id, _ => new List<int>());
        var roots = new List<int>();
        foreach (var item in whole.Items)
            if (callers.GetValueOrDefault(item.Id, -1) is int c && c >= 0 && kids.ContainsKey(c)) kids[c].Add(item.Id);
            else roots.Add(item.Id);
        var slot = new Dictionary<int, double>();
        var depth = new Dictionary<int, int>();
        double next = 0;
        void Place(int id, int d)
        {
            depth[id] = d;
            if (kids[id].Count == 0) { slot[id] = next++; return; }
            foreach (int k in kids[id]) Place(k, d + 1);
            slot[id] = (slot[kids[id][0]] + slot[kids[id][^1]]) / 2;
        }
        foreach (int r in roots) Place(r, 0);
        if (slot.Count == 0) return;
        int levels = depth.Values.Max() + 1;

        var stackArea = new Rect(room.Right - room.Width * 0.2, room.Y, room.Width * 0.2, room.Height);
        var area = new Rect(room.X, room.Y, room.Width * 0.76, room.Height);
        double column = area.Width / Math.Max(1, next);
        double size = Math.Clamp(column * 0.17, 20 * U, 30 * U);
        double longest = whole.Items.Max(x => Text(x.Value, size, ink.Text, SemiBold, 100000, 1).Width);
        double boxW = Math.Min(column * 0.94, longest + 26 * U);
        if (longest > boxW - 12 * U) size *= Math.Max(0.6, (boxW - 12 * U) / longest);
        double boxH = Math.Min(size * 2.9, area.Height / levels * 0.8);
        double gap = levels > 1 ? Math.Min(150 * U, (area.Height - boxH) / (levels - 1)) : 0;
        double y0 = area.Y + (area.Height - (boxH + (levels - 1) * gap)) / 2;
        Rect Box(int id) => new(area.X + (slot[id] + 0.5) * column - boxW / 2, y0 + depth[id] * gap, boxW, boxH);

        bool Shown(StructureState s, int id) => s.Items.Any(x => x.Id == id);
        var pen = new Pen(new SolidColorBrush(ink.Edge), 2.5 * U);
        foreach (var item in whole.Items)
        {
            int caller = callers.GetValueOrDefault(item.Id, -1);
            if (caller < 0 || !Shown(after, item.Id)) continue;
            Rect a = Box(caller), b = Box(item.Id);
            Point start = new(a.X + a.Width / 2, a.Bottom), end = new(b.X + b.Width / 2, b.Y);
            // A new call's line grows down from its caller.
            double grow = Shown(before, item.Id) ? 1 : Math.Clamp(e * 1.5, 0, 1);
            dc.DrawLine(pen, start, start + (end - start) * grow);
        }
        foreach (var item in whole.Items)
        {
            if (!Shown(after, item.Id) && !Shown(before, item.Id)) continue;
            var r = Box(item.Id);
            double alpha = Shown(before, item.Id) ? 1 : Math.Clamp(e * 2, 0, 1);
            // The call under way changes half way through a move, as the new call shows or the returning one fades.
            bool current = (e < 0.5 ? before.Head : after.Head) == item.Id, done = after.Done.Contains(item.Id), remembered = after.Remembered.Contains(item.Id);
            var (fill, line, width) = current ? (Mix(ink.Cell, ink.Accent, 0.28), ink.Accent, 4 * U)
                : remembered ? (Mix(ink.Back, ink.Cell, 0.6), ink.Compared, 2.5 * U)
                : done ? (Mix(ink.Back, ink.Cell, 0.55), ink.Edge, 1.5 * U)
                : (ink.Cell, ink.Edge, 2.5 * U);
            dc.PushOpacity(alpha);
            var linePen = new Pen(new SolidColorBrush(line), width);
            if (remembered) linePen.DashStyle = new DashStyle(new[] { 2.5, 1.5 }, 0);
            dc.DrawRoundedRectangle(new SolidColorBrush(fill), linePen, r, 10 * U, 10 * U);
            var t = Text(item.Value, size, done && !current ? ink.Muted : ink.Text, SemiBold, boxW, 1);
            dc.DrawText(t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + r.Height * 0.3 - t.Height / 2));
            // The answer, once the call returns: under its name.
            if (after.Results.TryGetValue(item.Id, out var result))
            {
                bool now = !before.Results.ContainsKey(item.Id);
                var v = Text("= " + result, size, new SolidColorBrush(ink.Light ? Mix(ink.Placed, Colors.Black, 0.3) : Mix(ink.Placed, Colors.White, 0.4)), Bold, boxW, 1);
                dc.PushOpacity(now ? Math.Clamp(e * 2, 0, 1) : 1);
                dc.DrawText(v, new Point(r.X + (r.Width - v.Width) / 2, r.Y + r.Height * 0.72 - v.Height / 2));
                dc.Pop();
            }
            dc.Pop();
        }
        // A returned value travels up the line to its caller.
        if (move?.Action == StructureAction.Return && after.Results.TryGetValue(move.Ids[0], out var back)
            && callers.GetValueOrDefault(move.Ids[0], -1) is int up && up >= 0)
        {
            Rect a = Box(move.Ids[0]), b = Box(up);
            var from = new Point(a.X + a.Width / 2, a.Y);
            var to = new Point(b.X + b.Width / 2, b.Bottom);
            var at = from + (to - from) * e;
            var v = Text(back, size, ContrastOn(ink.Placed), Bold, 400 * U, 1);
            var pill = new Rect(at.X - v.Width / 2 - 12 * U, at.Y - v.Height / 2 - 4 * U, v.Width + 24 * U, v.Height + 8 * U);
            dc.PushOpacity(Math.Clamp(Math.Min(e * 4, (1 - e) * 4), 0, 1));
            dc.DrawRoundedRectangle(new SolidColorBrush(ink.Placed), null, pill, pill.Height / 2, pill.Height / 2);
            dc.DrawText(v, new Point(pill.X + 12 * U, pill.Y + 4 * U));
            dc.Pop();
        }
        DrawCallStack(dc, stackArea, before, after, e, ink, Math.Max(size, 26 * U));
    }

    /// <summary>The call stack: the calls under way, from the first at the bottom to the one running at the top.</summary>
    private void DrawCallStack(DrawingContext dc, Rect area, StructureState before, StructureState after, double e, StructureInk ink, double size)
    {
        static List<int> Path(StructureState s)
        {
            var path = new List<int>();
            for (int id = s.Head; id >= 0 && path.Count <= s.Items.Count; id = s.Callers.GetValueOrDefault(id, -1)) path.Insert(0, id);
            return path;
        }
        var was = Path(before);
        var now = Path(after);
        int most = Math.Max(4, Math.Max(was.Count, now.Count));
        var title = Text("call stack", 26 * U, ink.Muted, SemiBold, area.Width, 1);
        double frameH = Math.Min(64 * U, (area.Height - title.Height - 40 * U) / (most + 1));
        double frameW = area.Width * 0.84;
        double bottom = area.Y + (area.Height + most * (frameH + 6 * U)) / 2;
        double x = area.X + (area.Width - frameW) / 2;
        dc.DrawText(title, new Point(area.X + (area.Width - title.Width) / 2, bottom + 12 * U));
        var floor = new Pen(new SolidColorBrush(ink.Edge), 2.5 * U);
        dc.DrawLine(floor, new Point(x - 8 * U, bottom + 4 * U), new Point(x + frameW + 8 * U, bottom + 4 * U));
        Rect Frame(int k) => new(x, bottom - (k + 1) * (frameH + 6 * U), frameW, frameH);
        foreach (int id in was.Union(now))
        {
            int a = was.IndexOf(id), b = now.IndexOf(id);
            Rect r;
            double alpha = 1;
            if (a >= 0 && b >= 0) r = Frame(b);
            else if (b >= 0) { r = Frame(b); r.Offset(0, -frameH * (1 - e)); alpha = e; }
            else { r = Frame(a); r.Offset(0, -frameH * e); alpha = 1 - e; }
            var item = (after.Items.FirstOrDefault(i => i.Id == id) ?? before.Items.First(i => i.Id == id)).Value;
            bool top = e < 0.5 ? a == was.Count - 1 && a >= 0 : b == now.Count - 1 && b >= 0;
            dc.PushOpacity(alpha);
            dc.DrawRoundedRectangle(new SolidColorBrush(top ? Mix(ink.Cell, ink.Accent, 0.28) : ink.Cell),
                new Pen(new SolidColorBrush(top ? ink.Accent : ink.Edge), top ? 3.5 * U : 1.5 * U), r, 8 * U, 8 * U);
            var t = Text(item, Math.Min(size, frameH * 0.5), ink.Text, SemiBold, frameW * 0.9, 1);
            dc.DrawText(t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2));
            dc.Pop();
        }
    }

    // ------------------------------------------------------------------ sets

    private void DrawSets(DrawingContext dc, Structure st, StructurePlan plan, Rect room, StructureMove? move,
        StructureState before, StructureState after, double p, double e, StructureInk ink)
    {
        var sets = st.Sets ?? new();
        int n = sets.Count;
        if (n is < 2 or > 3) return;
        // Sized so that the circles and the names outside them fit: two side by side, or three in a triangle.
        double names = 52 * U;
        double radius = n == 2 ? Math.Min((room.Height - names) / 2, room.Width * 0.22) : Math.Min((room.Height - 2 * names) / 3, room.Width * 0.19);
        var centre = new Point(room.X + room.Width / 2, n == 2 ? room.Y + names + (room.Height - names) / 2 : room.Y + names + radius * 1.38);
        var centres = n == 2
            ? new[] { centre + new Vector(-radius * 0.58, 0), centre + new Vector(radius * 0.58, 0) }
            : new[] { centre + new Vector(-radius * 0.58, -radius * 0.38), centre + new Vector(radius * 0.58, -radius * 0.38), centre + new Vector(0, radius * 0.62) };
        var circles = centres.Select(c => new EllipseGeometry(c, radius, radius)).ToArray();
        Geometry Region(int code)
        {
            Geometry? shape = null;
            for (int k = 0; k < n; k++)
                if ((code & (1 << k)) != 0) shape = shape is null ? circles[k] : new CombinedGeometry(GeometryCombineMode.Intersect, shape, circles[k]);
            for (int k = 0; k < n; k++)
                if ((code & (1 << k)) == 0) shape = new CombinedGeometry(GeometryCombineMode.Exclude, shape!, circles[k]);
            return shape!;
        }

        // Each set in its own colour, faint; the regions lit in the accent.
        var hues = ink.Light ? new[] { Color.FromRgb(0x25, 0x7D, 0xE0), Color.FromRgb(0xF4, 0x72, 0x30), Color.FromRgb(0x00, 0xB8, 0x94) }
            : new[] { Color.FromRgb(0x33, 0x8C, 0xED), Color.FromRgb(0xE7, 0x66, 0x24), Color.FromRgb(0x00, 0xA8, 0x88) };
        for (int k = 0; k < n; k++) dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(28, hues[k].R, hues[k].G, hues[k].B)), null, circles[k]);
        for (int code = 1; code < 1 << n; code++)
        {
            bool was = (before.Regions & (1 << code)) != 0, lit = (after.Regions & (1 << code)) != 0;
            double alpha = was && lit ? 1 : lit ? e : was ? 1 - e : 0;
            if (alpha <= 0.01) continue;
            dc.PushOpacity(alpha);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(110, ink.Accent.R, ink.Accent.G, ink.Accent.B)), null, Region(code));
            dc.Pop();
        }
        for (int k = 0; k < n; k++) dc.DrawGeometry(null, new Pen(new SolidColorBrush(hues[k]), 3 * U), circles[k]);

        // The names outside, the items inside their regions.
        for (int k = 0; k < n; k++)
        {
            var t = Text(sets[k].Name, 34 * U, CardText, Bold, 400 * U, 1);
            var c = centres[k];
            var away = n == 3 && k == 2 ? new Vector(0, 1) : new Vector(k == 0 ? -0.62 : 0.62, -0.78);
            var at = c + away * (radius + 14 * U);
            dc.DrawText(t, new Point(at.X - t.Width / 2 + away.X * t.Width * 0.5, at.Y - (away.Y < 0 ? t.Height : 0)));
        }
        var byRegion = after.Items.GroupBy(x => Structures.RegionOf(st, x.Value)).ToList();
        foreach (var group in byRegion)
        {
            int code = group.Key;
            if (code == 0) continue;
            var inside = Enumerable.Range(0, n).Where(k => (code & (1 << k)) != 0).ToList();
            var outside = Enumerable.Range(0, n).Where(k => (code & (1 << k)) == 0).ToList();
            var anchor = new Point(inside.Average(k => centres[k].X), inside.Average(k => centres[k].Y));
            if (outside.Count > 0)
            {
                var away = anchor - new Point(outside.Average(k => centres[k].X), outside.Average(k => centres[k].Y));
                if (away.Length > 1) { away.Normalize(); anchor += away * radius * (n == 2 ? 0.42 : 0.36); }
            }
            var items = group.ToList();
            int across = items.Count <= 2 ? items.Count : items.Count <= 4 ? 2 : 3;
            int down = (items.Count + across - 1) / across;
            double dx = radius * (n == 2 ? 0.26 : 0.22), dy = 44 * U;
            for (int i = 0; i < items.Count; i++)
            {
                int row = i / across, col = i % across;
                int inRow = Math.Min(across, items.Count - row * across);
                var at = anchor + new Vector((col - (inRow - 1) / 2.0) * dx, (row - (down - 1) / 2.0) * dy);
                bool lit = after.Lit.Contains(items[i].Id);
                var t = Text(items[i].Value, 32 * U, lit ? ContrastOn(Mix(ink.Back, ink.Accent, 0.43)) : ink.Text, lit ? Bold : Regular, 300 * U, 1);
                dc.DrawText(t, new Point(at.X - t.Width / 2, at.Y - t.Height / 2));
            }
        }
    }

    // ------------------------------------------------------------------ maps

    private void DrawMap(DrawingContext dc, Structure st, StructurePlan plan, Rect room, StructureMove? move,
        StructureState before, StructureState after, double p, double e, StructureInk ink)
    {
        var states = new[] { plan.First }.Concat(plan.Moves.Select(m => m.After)).ToList();
        int most = Math.Max(1, states.Max(s => s.Items.Count));
        double row = Math.Min(100 * U, room.Height / (most + 1.2));
        double size = Math.Clamp(row * 0.42, 26 * U, 40 * U);
        double Widest(IEnumerable<string> words) => words.Select(x => Text(x, size, ink.Text, SemiBold, 100000, 1).Width).DefaultIfEmpty(0).Max();
        double keyW = Math.Max(160 * U, Widest(states.SelectMany(s => s.Keys.Values)) + 50 * U);
        double valueW = Math.Max(160 * U, Widest(states.SelectMany(s => s.Items.Select(x => x.Value))) + 50 * U);
        double arrow = 70 * U;
        double width = keyW + arrow + valueW;
        double x0 = room.X + (room.Width - width) / 2;
        double y0 = room.Y + (room.Height - (most + 1) * row) / 2;
        var headKey = Text("key", 26 * U, ink.Muted, SemiBold, keyW, 1);
        var headValue = Text("value", 26 * U, ink.Muted, SemiBold, valueW, 1);
        dc.DrawText(headKey, new Point(x0 + (keyW - headKey.Width) / 2, y0 + row - headKey.Height - 10 * U));
        dc.DrawText(headValue, new Point(x0 + keyW + arrow + (valueW - headValue.Width) / 2, y0 + row - headValue.Height - 10 * U));
        if (st.Name is { Length: > 0 } name)
        {
            var t = Text(name, 28 * U, ink.Muted, Code, 400 * U, 1);
            dc.DrawText(t, new Point(x0 - t.Width - 30 * U, y0 + row - t.Height - 10 * U));
        }
        double RowY(int k) => y0 + (k + 1) * row;
        var ids = before.Items.Select(x => x.Id).Union(after.Items.Select(x => x.Id)).ToList();
        foreach (int id in ids)
        {
            int a = before.PlaceOf(id), b = after.PlaceOf(id);
            double y, alpha = 1, slide = 0;
            if (a >= 0 && b >= 0) y = RowY(a) + (RowY(b) - RowY(a)) * e;
            else if (b >= 0) { y = RowY(b); alpha = Math.Clamp(e * 1.6, 0, 1); slide = (1 - e) * 60 * U; }
            else { y = RowY(a); alpha = 1 - e; slide = -e * 60 * U; }
            string key = after.Keys.GetValueOrDefault(id) ?? before.Keys.GetValueOrDefault(id) ?? "";
            string value = b >= 0 ? after.Items[b].Value : before.Items[a].Value;
            string? was = a >= 0 && b >= 0 && before.Items[a].Value != value ? before.Items[a].Value : null;
            bool lit = after.Lit.Contains(id) || (move is not null && move.Ids.Contains(id) && move.Action != StructureAction.Delete && p < 1);
            var fill = lit ? Mix(ink.Cell, ink.Accent, 0.28) : ink.Cell;
            var line = new Pen(new SolidColorBrush(lit ? ink.Accent : ink.Edge), lit ? 3.5 * U : 1.5 * U);
            var keyBox = new Rect(x0 + slide, y + row * 0.08, keyW, row * 0.84);
            var valueBox = new Rect(x0 + keyW + arrow + slide, y + row * 0.08, valueW, row * 0.84);
            dc.PushOpacity(alpha);
            dc.DrawRoundedRectangle(new SolidColorBrush(fill), line, keyBox, 8 * U, 8 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(fill), line, valueBox, 8 * U, 8 * U);
            var arrowPen = new Pen(new SolidColorBrush(ink.Edge), 2.5 * U);
            var start = new Point(keyBox.Right + 10 * U, keyBox.Y + keyBox.Height / 2);
            var end = new Point(valueBox.X - 10 * U, start.Y);
            dc.DrawLine(arrowPen, start, end - new Vector(10 * U, 0));
            DrawHead(dc, arrowPen.Brush, end, new Vector(1, 0), 14 * U);
            var k = Text(key, size, ink.Text, SemiBold, keyW, 1);
            dc.DrawText(k, new Point(keyBox.X + (keyW - k.Width) / 2, keyBox.Y + (keyBox.Height - k.Height) / 2));
            void Value(string v, double opacity, double shift)
            {
                var t = Text(v, size, ink.Text, SemiBold, valueW, 1);
                dc.PushOpacity(opacity);
                dc.DrawText(t, new Point(valueBox.X + (valueW - t.Width) / 2, valueBox.Y + (valueBox.Height - t.Height) / 2 + shift));
                dc.Pop();
            }
            if (was is not null && e < 1)
            {
                dc.PushClip(new RectangleGeometry(valueBox));
                Value(was, 1 - e, -e * valueBox.Height * 0.5);
                Value(value, e, (1 - e) * valueBox.Height * 0.5);
                dc.Pop();
            }
            else Value(value, 1, 0);
            dc.Pop();
        }
    }
}
