namespace ClickTrail.Core.Video;

/// <summary>A label of a 3D scene: its words, the place it belongs to, and when it is there.</summary>
internal sealed class SolidMark
{
    public required string Name { get; init; }
    public required string Text { get; init; }
    /// <summary>The place in the scene it points at.</summary>
    public required Func<double, V3> Place { get; init; }
    /// <summary>The middle of what it belongs to: a label beside its place stands on the side away from there.</summary>
    public required Func<double, V3> Middle { get; init; }
    /// <summary>near: beside its place, without a line; left, right (top, bottom in an upright frame): out there, with a line; null: as fits its length.</summary>
    public string? Side { get; init; }
    /// <summary>Right on its place (a letter on a ball).</summary>
    public bool Upon { get; init; }
    public string Ink { get; init; } = "ink";
    public string Font { get; init; } = "semibold";
    public double Size { get; init; } = 30;
    /// <summary>When it comes and goes.</summary>
    public required IReadOnlyList<(double From, double To)> Shown { get; init; }
    /// <summary>The place is inside the thing, where it is meant to be seen: nothing hides it.</summary>
    public bool Inside { get; init; }
    /// <summary>A name: over the whole of its thing.</summary>
    public bool Over { get; init; }
    /// <summary>It belongs to a line, and stands beside it.</summary>
    public Func<double, (V3 A, V3 B)>? Along { get; init; }
    /// <summary>What the label must not lie on: the points of its thing that stick out.</summary>
    public Func<double, IReadOnlyList<V3>>? Body { get; init; }
    public Func<double, string>? Says { get; init; }
    /// <summary>It stands on a small piece of paper, so that it is read over anything.</summary>
    public bool Paper { get; init; }

    public bool At(double t) => Shown.Any(s => t >= s.From - 1e-9 && t < s.To);
}

/// <summary>
/// Finds places for the labels of a 3D scene. Short ones stand beside the place they name. Longer ones stand in a column at
/// each side (in a row over and under it in an upright frame) and point with a line. While the thing turns, the columns stay
/// where they are and only the lines' ends go along; when two lines would cross, the two labels change places.
/// </summary>
internal sealed class SolidLabelling
{
    private const double Calm = 1.1, Glide = 0.5;
    /// <summary>How far apart the moments are that are looked at.</summary>
    private readonly double Step;

    private readonly FigureSheet _sheet;
    private readonly Func<double, SolidCameraNow> _camera;
    private readonly Func<double, IReadOnlyList<SolidPart>> _parts;
    private readonly double _aspect, _end;
    private readonly bool _tall;
    private readonly double _foot;

    /// <param name="foot">The room kept free at the bottom of the sheet (for a note).</param>
    public SolidLabelling(FigureSheet sheet, Func<double, SolidCameraNow> camera, Func<double, IReadOnlyList<SolidPart>> parts, double end, bool tall, double foot) =>
        (_sheet, _camera, _parts, _aspect, _end, _tall, _foot, Step) = (sheet, camera, parts, sheet.Width / sheet.Height, end, tall, foot, end > 40 ? 0.2 : 0.1);

    /// <summary>All lines of the picture at a moment, which a label should not lie on.</summary>
    public Func<double, IReadOnlyList<SolidLine>>? Lines { get; init; }

    /// <summary>What the author should know: a label whose place is never seen.</summary>
    public List<string> Notes { get; } = new();

    public (double X, double Y) See(V3 p, double t) { var (x, y, _) = _camera(t).See(p, _aspect); return (x * _sheet.Width, y * _sheet.Height); }

    private static bool Short(SolidMark m) => m.Side == "near" || m.Side is null && m.Text.Length <= 5;

    /// <summary>The words' box: about as wide as they are.</summary>
    public static (double W, double H, int Lines) BoxOf(string text, double size, double most)
    {
        double wide = FigureKit.WidthOf(text, size) * 1.04 + 8;
        if (wide <= most) return (wide, size * 1.4, 1);
        int lines = Math.Min(3, (int)Math.Ceiling(wide * 1.12 / most));
        return (most, size * 1.4 * lines, lines);
    }

    public void Lay(IReadOnlyList<SolidMark> marks)
    {
        if (marks.Count == 0) return;
        int count = Math.Max(2, (int)Math.Ceiling(_end / Step) + 1);
        var all = marks.Select(m => new Track(m, count)).ToList();
        for (int k = 0; k < count; k++)
        {
            double t = k * Step;
            foreach (var a in all) { a.Anchor[k] = See(a.Mark.Place(t), t); a.Middle[k] = See(a.Mark.Middle(t), t); }
        }
        // Whether the place itself is seen, or lies behind something: looked up a little less often.
        for (int k = 0; k < count; k += 2)
        {
            double t = k * Step;
            if (!all.Any(a => a.Mark.At(t))) { foreach (var a in all) a.Clear[k] = 1; continue; }
            var eye = _camera(t).Eye;
            var parts = _parts(t).Where(p => p.Opacity > 0.75 && p.Material.Glass < 0.02).Select(p => (Part: p, Back: p.At.Back)).ToList();
            foreach (var a in all) a.Clear[k] = a.Mark.Inside || !a.Mark.At(t) || Sees(eye, a.Mark.Place(t), parts) ? 1 : 0;
        }
        for (int k = 1; k < count; k += 2) foreach (var a in all) a.Clear[k] = (a.Clear[k - 1] + (k + 1 < count ? a.Clear[k + 1] : a.Clear[k - 1])) / 2;
        foreach (var a in all) Soften(a.Clear, 2);

        var beside = all.Where(a => !a.Mark.Upon && a.Mark.Along is not null && Short(a.Mark)).ToList();
        LayBeside(beside, count);
        LayNear(all.Where(a => !a.Mark.Upon && Short(a.Mark)).Except(beside).ToList(), count);
        LayOut(all.Where(a => !a.Mark.Upon && !Short(a.Mark)).ToList(), count);
        foreach (var a in all)
        {
            Draw(a);
            if (!a.Mark.Inside && Enumerable.Range(0, count).Where(k => a.Mark.At(k * Step)).Select(k => a.Clear[k]).DefaultIfEmpty(1).Max() < 0.3)
                Notes.Add($"The label \"{a.Mark.Text}\" points at a place on the far side that is never seen: give it another \"place\", or let the camera go round.");
        }
    }

    private static bool Sees(V3 eye, V3 at, List<(SolidPart Part, Placing Back)> parts)
    {
        var way = at - eye;
        foreach (var (part, back) in parts)
        {
            // In the shape's own measures shares of the way stay the same.
            if (part.Mesh.Hit(back.Of(eye), back.Along(way)) is { } share && share < 0.985) return false;
        }
        return true;
    }

    private sealed class Track(SolidMark mark, int count)
    {
        public readonly SolidMark Mark = mark;
        public readonly (double X, double Y)[] Anchor = new (double, double)[count], Middle = new (double, double)[count];
        public readonly double[] Clear = new double[count];
        /// <summary>Beside its place: how far from it, across and down.</summary>
        public (double X, double Y)[]? Offset;
        /// <summary>Out in a column: where it stands from when on, and whether it goes there (or is simply there next).</summary>
        public readonly List<(double At, double X, double Y, int Side, bool Jumps)> Stands = new();
    }

    private static void Soften(double[] v, int reach)
    {
        var old = (double[])v.Clone();
        for (int k = 0; k < v.Length; k++)
        {
            double sum = 0;
            for (int j = -reach; j <= reach; j++) sum += old[Math.Clamp(k + j, 0, v.Length - 1)];
            v[k] = sum / (reach * 2 + 1);
        }
    }

    private T Between<T>(T[] list, double t, Func<T, T, double, T> mix)
    {
        double at = Math.Clamp(t / Step, 0, list.Length - 1);
        int k = Math.Min((int)at, list.Length - 2);
        return mix(list[k], list[k + 1], at - k);
    }

    // ------------------------------------------------------------------ beside a line

    /// <summary>
    /// Words that measure a line stand beside its middle; when other lines run there, a little further along or at its other
    /// side. The place is chosen once, for the whole time they are there.
    /// </summary>
    private void LayBeside(List<Track> list, int count)
    {
        var taken = new List<(double X, double Y, double W, double H)[]>();
        foreach (var a in list)
        {
            var (w, h, _) = BoxOf(a.Mark.Text, a.Mark.Size, 340);
            var looked = Enumerable.Range(0, count).Where(k => a.Mark.At(k * Step)).ToList();
            if (looked.Count == 0) looked.Add(0);
            looked = looked.Where((_, i) => i % Math.Max(1, looked.Count / 12) == 0).ToList();
            var lines = looked.Select(k => Lines?.Invoke(k * Step).Select(l => l.Points.Select(p => See(p, k * Step)).ToList()).ToList() ?? new()).ToList();
            (double X, double Y) Beside(int k, double share, int side)
            {
                var (from, to) = a.Mark.Along!(k * Step);
                var (p, q, at) = (See(from, k * Step), See(to, k * Step), See(from.To(to, share), k * Step));
                double dx = q.X - p.X, dy = q.Y - p.Y, l = Math.Max(1, Math.Sqrt(dx * dx + dy * dy)), nx = -dy / l * side, ny = dx / l * side, off = 12 + Math.Abs(nx) * w / 2 + Math.Abs(ny) * h * 0.4;
                return (at.X + nx * off, at.Y + ny * off);
            }
            double Cost(double share, int side)
            {
                double sum = Math.Abs(share - 0.5) * 24;
                for (int i = 0; i < looked.Count; i++)
                {
                    var (x, y) = Beside(looked[i], share, side);
                    foreach (var line in lines[i])
                        for (int j = 0; j + 1 < line.Count; j++) sum += Inside(line[j], line[j + 1], x, y, w / 2 + 3, h * 0.36) * 40.0 / looked.Count / Math.Max(w, 40);
                    foreach (var other in taken) { var o = other[looked[i]]; if (Math.Abs(o.X - x) < (o.W + w) / 2 + 4 && Math.Abs(o.Y - y) < (o.H + h) * 0.4) sum += 60.0 / looked.Count; }
                    if (x < w / 2 || x > _sheet.Width - w / 2 || y < h / 2 || y > _sheet.Height - _foot - h / 2) sum += 80.0 / looked.Count;
                }
                // The side away from the middle of its thing, when both are as good.
                var (mx, my) = Beside(looked[0], share, side);
                var (ox, oy) = Beside(looked[0], share, -side);
                var m = a.Middle[looked[0]];
                return sum + ((mx - m.X) * (mx - m.X) + (my - m.Y) * (my - m.Y) < (ox - m.X) * (ox - m.X) + (oy - m.Y) * (oy - m.Y) ? 0 : 1.5);
            }
            var best = new[] { 0.5, 0.42, 0.58, 0.34, 0.66, 0.26, 0.74 }.SelectMany(share => new[] { -1, 1 }.Select(side => (share, side))).MinBy(c => Cost(c.share, c.side));
            var set = new (double, double, double, double)[count];
            a.Offset = new (double, double)[count];
            for (int k = 0; k < count; k++)
            {
                var (x, y) = Beside(k, best.share, best.side);
                a.Offset[k] = (x - a.Anchor[k].X, y - a.Anchor[k].Y);
                set[k] = (x, y, w, h);
            }
            taken.Add(set);
        }
    }

    /// <summary>How long the part of a line is that lies in a box.</summary>
    internal static double Inside((double X, double Y) a, (double X, double Y) b, double x, double y, double w, double h)
    {
        double from = 0, to = 1, dx = b.X - a.X, dy = b.Y - a.Y;
        foreach (var (at, d, low, high) in new[] { (a.X, dx, x - w, x + w), (a.Y, dy, y - h, y + h) })
        {
            if (Math.Abs(d) < 1e-9) { if (at < low || at > high) return 0; continue; }
            double p = (low - at) / d, q = (high - at) / d;
            (from, to) = (Math.Max(from, Math.Min(p, q)), Math.Min(to, Math.Max(p, q)));
            if (from >= to) return 0;
        }
        return (to - from) * Math.Sqrt(dx * dx + dy * dy);
    }

    // ------------------------------------------------------------------ beside the place

    private void LayNear(List<Track> list, int count)
    {
        foreach (var a in list)
        {
            var (w, h, _) = BoxOf(a.Mark.Text, a.Mark.Size, 340);
            a.Offset = new (double, double)[count];
            for (int k = 0; k < count; k++)
            {
                double dx = a.Anchor[k].X - a.Middle[k].X, dy = a.Anchor[k].Y - a.Middle[k].Y, far = Math.Sqrt(dx * dx + dy * dy);
                // Right in the middle there is no side to stand on: over it.
                double sure = Math.Clamp((far - 8) / 40, 0, 1);
                (dx, dy) = far < 1e-6 ? (0, -1) : (dx / far * sure, dy / far * sure - (1 - sure));
                double l = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
                (dx, dy) = (dx / l, dy / l);
                double off = 15 + Math.Abs(dx) * w / 2 + Math.Abs(dy) * h * 0.42;
                if (a.Mark.Body is { } body && a.Mark.At(k * Step))
                {
                    var shape = Around(body(k * Step).Select(p => See(p, k * Step)).ToList());
                    if (a.Mark.Over)
                    {
                        double left = shape.Min(p => p.X), right = shape.Max(p => p.X), top = shape.Min(p => p.Y);
                        a.Offset[k] = ((left + right) / 2 - a.Anchor[k].X, top - 12 - h * 0.42 - a.Anchor[k].Y);
                        continue;
                    }
                    // Out along its way until it lies on nothing of its thing; when that is too far, it stays at its place.
                    for (double more = 0; more <= 110; more += 6)
                    {
                        double x = a.Anchor[k].X + dx * (off + more), y = a.Anchor[k].Y + dy * (off + more);
                        if (Lies(shape, x, y, w / 2 + 6, h * 0.36 + 4)) continue;
                        off += more;
                        break;
                    }
                }
                a.Offset[k] = (dx * off, dy * off);
            }
        }
        // Those that would lie on each other push each other away.
        for (int k = 0; k < count; k++)
        {
            double t = k * Step;
            for (int go = 0; go < 12; go++)
            {
                bool moved = false;
                for (int i = 0; i < list.Count; i++)
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        var (a, b) = (list[i], list[j]);
                        if (!a.Mark.At(t) || !b.Mark.At(t)) continue;
                        var (aw, ah, _) = BoxOf(a.Mark.Text, a.Mark.Size, 340);
                        var (bw, bh, _) = BoxOf(b.Mark.Text, b.Mark.Size, 340);
                        double dx = b.Anchor[k].X + b.Offset![k].X - a.Anchor[k].X - a.Offset![k].X, dy = b.Anchor[k].Y + b.Offset[k].Y - a.Anchor[k].Y - a.Offset[k].Y;
                        double ox = (aw + bw) / 2 + 6 - Math.Abs(dx), oy = (ah + bh) * 0.42 + 4 - Math.Abs(dy);
                        if (ox <= 0 || oy <= 0) continue;
                        moved = true;
                        if (ox < oy) { double s = (dx < 0 ? -ox : ox) / 2; a.Offset[k].X -= s; b.Offset[k].X += s; }
                        else { double s = (dy < 0 ? -oy : oy) / 2; a.Offset[k].Y -= s; b.Offset[k].Y += s; }
                    }
                if (!moved) break;
            }
        }
        foreach (var a in list)
        {
            double[] x = a.Offset!.Select(o => o.X).ToArray(), y = a.Offset!.Select(o => o.Y).ToArray();
            Soften(x, 3);
            Soften(y, 3);
            for (int k = 0; k < count; k++) a.Offset![k] = (x[k], y[k]);
        }
    }

    /// <summary>The line round a cloud of points (the smallest one without dents).</summary>
    internal static List<(double X, double Y)> Around(List<(double X, double Y)> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (sorted.Count < 3) return sorted;
        var made = new List<(double X, double Y)>();
        for (int way = 0; way < 2; way++)
        {
            int first = made.Count;
            foreach (var p in way == 0 ? sorted : Enumerable.Reverse(sorted))
            {
                while (made.Count >= first + 2 && (made[^1].X - made[^2].X) * (p.Y - made[^2].Y) - (made[^1].Y - made[^2].Y) * (p.X - made[^2].X) <= 0) made.RemoveAt(made.Count - 1);
                made.Add(p);
            }
            made.RemoveAt(made.Count - 1);
        }
        return made;
    }

    /// <summary>A box (its middle and half its size) lies on a shape that has no dents.</summary>
    internal static bool Lies(List<(double X, double Y)> shape, double x, double y, double w, double h)
    {
        if (shape.Count == 0) return false;
        if (shape.All(p => p.X <= x - w) || shape.All(p => p.X >= x + w) || shape.All(p => p.Y <= y - h) || shape.All(p => p.Y >= y + h)) return false;
        for (int i = 0; i < shape.Count && shape.Count > 2; i++)
        {
            // A side of the shape with the whole box outside of it.
            var (a, b) = (shape[i], shape[(i + 1) % shape.Count]);
            double nx = b.Y - a.Y, ny = a.X - b.X, far = (x - a.X) * nx + (y - a.Y) * ny - Math.Abs(nx) * w - Math.Abs(ny) * h;
            if (far >= 0) return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ in columns, with a line

    /// <summary>How wide a label at the side may be, and where its middle stands.</summary>
    internal static double ColumnWidth(bool tall) => tall ? 270 : 300;

    private void LayOut(List<Track> list, int count)
    {
        if (list.Count == 0) return;
        double most = ColumnWidth(_tall), W = _sheet.Width, H = _sheet.Height;
        var box = list.ToDictionary(a => a, a => BoxOf(a.Mark.Text, a.Mark.Size, most));
        List<Track>? before = null;
        double last = double.NegativeInfinity;
        for (int k = 0; k < count; k++)
        {
            double t = k * Step;
            var here = list.Where(a => a.Mark.At(t)).ToList();
            bool changed = before is null || here.Count != before.Count || here.Except(before).Any();
            bool wrong = !changed && here.Count > 0 && t - last > Calm && (Crossed(here, k) || here.Any(a => Astray(a, k)));
            if (!changed && !wrong || here.Count == 0) { before = here; continue; }
            // Where the places are on the whole over the next moments.
            int to = Math.Min(count - 1, k + 12);
            for (int j = k + 1; j <= to; j++) if (list.Count(a => a.Mark.At(j * Step)) != here.Count) { to = Math.Max(k + 3, j - 1); break; }
            to = Math.Min(to, count - 1);
            Arrange(here, k, to, box, W, H, before);
            last = t;
            before = here;
        }
    }

    private (double X, double Y) Mean(Track a, int from, int to)
    {
        double x = 0, y = 0;
        for (int k = from; k <= to; k++) { x += a.Anchor[k].X; y += a.Anchor[k].Y; }
        return (x / (to - from + 1), y / (to - from + 1));
    }

    private void Arrange(List<Track> here, int k, int to, Dictionary<Track, (double W, double H, int Lines)> box, double W, double H, List<Track>? before)
    {
        double t = k * Step, middle = here.Average(a => _tall ? a.Middle[k].Y : a.Middle[k].X), most = ColumnWidth(_tall);
        var at = here.ToDictionary(a => a, a => Mean(a, k, to));
        double Across(Track a) => _tall ? at[a].Y : at[a].X;
        var side = new Dictionary<Track, int>();
        foreach (var a in here)
        {
            int? wish = a.Mark.Side switch { "left" or "top" => 0, "right" or "bottom" => 1, _ => null };
            // One that stands already stays at its side unless its place has clearly gone over to the other.
            int now = a.Stands.Count > 0 && before is not null && before.Contains(a) ? a.Stands[^1].Side : -1;
            double lean = (Across(a) - middle) / (_tall ? H : W);
            side[a] = wish ?? (now >= 0 ? now == 0 ? lean > 0.06 ? 1 : 0 : lean < -0.06 ? 0 : 1 : lean < 0 ? 0 : 1);
        }
        // Not all on one side while the other is empty.
        for (int go = 0; go < here.Count; go++)
        {
            int left = side.Count(s => s.Value == 0), right = here.Count - left, room = _tall ? 2 : 4;
            int full = left > right + 2 || left > room && left > right + 1 ? 0 : right > left + 2 || right > room && right > left + 1 ? 1 : -1;
            if (full < 0) break;
            var free = here.Where(a => side[a] == full && a.Mark.Side is null).OrderBy(a => full == 0 ? middle - Across(a) : Across(a) - middle).FirstOrDefault();
            if (free is null) break;
            side[free] = 1 - full;
        }
        for (int s = 0; s < 2; s++)
        {
            var column = here.Where(a => side[a] == s).OrderBy(a => _tall ? at[a].X : at[a].Y).ToList();
            if (column.Count == 0) continue;
            // As near to the height of its place as the others let it stand.
            double low = _tall ? 16 : 26, high = _tall ? W - 16 : H - _foot - 26, gap = _tall ? 24 : 22;
            double Long(Track a) => _tall ? box[a].W : box[a].H;
            var want = column.Select(a => _tall ? at[a].X : at[a].Y).ToArray();
            var place = Spread(want, column.Select(Long).ToArray(), low, high, gap);
            Uncross(column, place, at, s, W, H, box);
            for (int i = 0; i < column.Count; i++)
            {
                var a = column[i];
                var (w, h, _) = box[a];
                double x = _tall ? place[i] : s == 0 ? 20 + most - w / 2 : W - 20 - most + w / 2, y = _tall ? s == 0 ? 18 + h / 2 : H - _foot - 18 - h / 2 : place[i];
                bool there = before is not null && before.Contains(a) && a.Stands.Count > 0;
                bool over = there && a.Stands[^1].Side != s;
                if (there && !over && Math.Abs(a.Stands[^1].X - x) + Math.Abs(a.Stands[^1].Y - y) < 4) continue;
                a.Stands.Add((there ? t : Math.Max(0, t - Step), x, y, s, over || !there));
            }
        }
    }

    /// <summary>Places along a line as near as can be to the wished ones, in the same order, each with its room.</summary>
    internal static double[] Spread(double[] want, double[] size, double low, double high, double gap)
    {
        int n = want.Length;
        double all = size.Sum() + gap * (n - 1);
        if (all > high - low) gap = Math.Max(2, (high - low - size.Sum()) / Math.Max(1, n - 1));
        // Groups that touch are pushed as one; each group stands where its members want it on the whole.
        var groups = new List<(double Sum, int Count, double Before, List<int> Who)>();
        for (int i = 0; i < n; i++)
        {
            groups.Add((want[i], 1, 0, new List<int> { i }));
            while (groups.Count > 1)
            {
                var (b, a) = (groups[^1], groups[^2]);
                double Long(List<int> who) => who.Sum(w => size[w]) + gap * (who.Count - 1);
                double Top((double Sum, int Count, double Before, List<int> Who) g) => Math.Clamp(g.Sum / g.Count - size[g.Who[0]] / 2, low, Math.Max(low, high - Long(g.Who)));
                if (Top(a) + Long(a.Who) + gap <= Top(b) + 1e-9) break;
                // Counted from the first of the group: where that one would stand if each member had its wish.
                double shift = Long(a.Who) + gap + size[b.Who[0]] / 2 - size[a.Who[0]] / 2;
                groups.RemoveAt(groups.Count - 1);
                groups[^1] = (a.Sum + b.Sum - b.Count * shift, a.Count + b.Count, 0, a.Who.Concat(b.Who).ToList());
            }
        }
        var made = new double[n];
        foreach (var g in groups)
        {
            double longest = g.Who.Sum(w => size[w]) + gap * (g.Who.Count - 1), top = Math.Clamp(g.Sum / g.Count - size[g.Who[0]] / 2, low, Math.Max(low, high - longest));
            foreach (int w in g.Who) { made[w] = top + size[w] / 2; top += size[w] + gap; }
        }
        return made;
    }

    private (double X, double Y) Port(int side, double along, double w, double h, double W, double H)
    {
        double most = ColumnWidth(_tall);
        return _tall ? (along, side == 0 ? 18 + h : H - _foot - 18 - h) : (side == 0 ? 20 + most : W - 20 - most, along);
    }

    /// <summary>While two lines of a column cross, their labels change places: every change makes the lines shorter, so it ends.</summary>
    private void Uncross(List<Track> column, double[] place, Dictionary<Track, (double X, double Y)> at, int side, double W, double H, Dictionary<Track, (double W, double H, int Lines)> box)
    {
        for (int go = 0; go < 40; go++)
        {
            bool any = false;
            for (int i = 0; i < column.Count && !any; i++)
                for (int j = i + 1; j < column.Count && !any; j++)
                {
                    var (a, b) = (column[i], column[j]);
                    if (!Cross(Port(side, place[i], box[a].W, box[a].H, W, H), at[a], Port(side, place[j], box[b].W, box[b].H, W, H), at[b])) continue;
                    (column[i], column[j]) = (b, a);
                    double low = _tall ? 16 : 26, high = _tall ? W - 16 : H - _foot - 26;
                    // The two may differ in size: everything is set again in the new order round the same places.
                    var set = Spread(place, column.Select(c => _tall ? box[c].W : box[c].H).ToArray(), low, high, _tall ? 24 : 22);
                    set.CopyTo(place, 0);
                    any = true;
                }
            if (!any) return;
        }
    }

    internal static bool Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        static double Side((double X, double Y) p, (double X, double Y) q, (double X, double Y) r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        double e = Side(a, b, c), f = Side(a, b, d), g = Side(c, d, a), h = Side(c, d, b);
        return e * f < 0 && g * h < 0;
    }

    private static ((double X, double Y) Port, int Side) Now(Track a, double w, double h, bool tall)
    {
        var s = a.Stands[^1];
        return (tall ? (s.X, s.Side == 0 ? s.Y + h / 2 : s.Y - h / 2) : (s.Side == 0 ? s.X + w / 2 : s.X - w / 2, s.Y), s.Side);
    }

    private bool Crossed(List<Track> here, int k)
    {
        for (int i = 0; i < here.Count; i++)
            for (int j = i + 1; j < here.Count; j++)
            {
                if (here[i].Stands.Count == 0 || here[j].Stands.Count == 0) continue;
                var (aw, ah, _) = BoxOf(here[i].Mark.Text, here[i].Mark.Size, ColumnWidth(_tall));
                var (bw, bh, _) = BoxOf(here[j].Mark.Text, here[j].Mark.Size, ColumnWidth(_tall));
                if (Cross(Now(here[i], aw, ah, _tall).Port, here[i].Anchor[k], Now(here[j], bw, bh, _tall).Port, here[j].Anchor[k])) return true;
            }
        return false;
    }

    /// <summary>Its place has gone far over to the other side.</summary>
    private bool Astray(Track a, int k)
    {
        if (a.Stands.Count == 0 || a.Mark.Side is not null) return false;
        double lean = _tall ? (a.Anchor[k].Y - a.Middle[k].Y) / _sheet.Height : (a.Anchor[k].X - a.Middle[k].X) / _sheet.Width;
        return a.Stands[^1].Side == 0 ? lean > 0.10 : lean < -0.10;
    }

    // ------------------------------------------------------------------ the figures

    private void Draw(Track a)
    {
        var m = a.Mark;
        double most = Short(m) || m.Upon ? 340 : ColumnWidth(_tall);
        var (w, h, lines) = BoxOf(m.Text, m.Size, most);
        var label = _sheet.Box(0, 0, w + 14, h, m.Text, "none", "none", m.Ink, m.Size);
        (label.Shape, label.Font, label.Pad, label.Lines, label.Name, label.Layer, label.Words) = ("none", m.Font, 0, lines, "label " + m.Name, 6, m.Says);
        void Paper() => (label.Shape, label.Fill, label.Pad, label.W, label.H) = ("snug", "back", 9, w + 34, h + 14);
        if (m.Paper) Paper();
        Appear(label, m);
        (double, double) Mix((double X, double Y) p, (double X, double Y) q, double s) => (p.X + (q.X - p.X) * s, p.Y + (q.Y - p.Y) * s);
        if (m.Upon || a.Offset is not null)
        {
            label.Place = t =>
            {
                var (x, y) = See(m.Place(t), t);
                if (a.Offset is not { } offset) return (x, y);
                var (dx, dy) = Between(offset, t, Mix);
                return (x + dx, y + dy);
            };
            if (!m.Upon && !m.Paper && Covers(label.Place, m, w, h)) Paper();
            // Behind the thing it is only faint; a letter on a ball is not seen at all.
            label.Faint = t => { double clear = Between(a.Clear, t, (p, q, s) => p + (q - p) * s); return m.Upon ? clear : 0.28 + 0.72 * clear; };
            return;
        }
        if (a.Stands.Count == 0) return;
        (double X, double Y, int Side, double Seen) At(double t)
        {
            int k = 0;
            while (k + 1 < a.Stands.Count && a.Stands[k + 1].At <= t) k++;
            var now = a.Stands[k];
            double age = t - now.At;
            if (k == 0 || age >= Glide) return (now.X, now.Y, now.Side, 1);
            var old = At(now.At - 1e-6);
            if (!now.Jumps) { double s = Ease.Smooth.At(age / Glide); return (old.X + (now.X - old.X) * s, old.Y + (now.Y - old.Y) * s, now.Side, 1); }
            // Over to the other side: it goes there unseen.
            return age < Glide / 2 ? (old.X, old.Y, old.Side, 1 - age / (Glide / 2)) : (now.X, now.Y, now.Side, (age - Glide / 2) / (Glide / 2));
        }
        label.Place = t => { var s = At(t); return (s.X, s.Y); };
        label.Faint = t => At(t).Seen;
        var port = _sheet.Box(0, 0, 0.02, 0.02, "", "none", "none");
        (port.Shape, port.Name) = ("none", "end of " + m.Name);
        port.Place = t => { var s = At(t); return _tall ? (s.X, s.Side == 0 ? s.Y + h / 2 - 2 : s.Y - h / 2 + 2) : (s.Side == 0 ? s.X + w / 2 + 6 : s.X - w / 2 - 6, s.Y); };
        port.Faint = t => At(t).Seen;
        Appear(port, m);
        var dot = _sheet.Box(0, 0, 10, 10, "", "ink", "back", "ink");
        (dot.Shape, dot.Thick, dot.Name, dot.Layer) = ("circle", 2, "place of " + m.Name, 5);
        dot.Place = t => See(m.Place(t), t);
        dot.Faint = t => 0.35 + 0.65 * Between(a.Clear, t, (p, q, s) => p + (q - p) * s);
        Appear(dot, m);
        var line = _sheet.Link(port, dot, "straight", "soft", 2.2, "none");
        (line.Gap, line.Layer, line.Name) = (0, 4, "line of " + m.Name);
    }

    /// <summary>Whether a label lies over something in the picture now and then: then it gets a small piece of paper under it.</summary>
    private bool Covers(Func<double, (double X, double Y)> place, SolidMark m, double w, double h)
    {
        int looks = 0;
        double each = Math.Max(0.5, _end / 24);
        foreach (var (from, to) in m.Shown)
            for (double t = from + 0.05; t <= Math.Min(to, _end) && looks < 40; t += each, looks++)
            {
                var (x, y) = place(t);
                var cam = _camera(t);
                var ways = new[] { (-0.42, 0.0), (0, 0), (0.42, 0), (-0.42, 0.3), (0.42, 0.3), (-0.42, -0.3), (0.42, -0.3) }.Select(d => cam.Ray((x + d.Item1 * w) / _sheet.Width, (y + d.Item2 * h) / _sheet.Height, _aspect)).ToList();
                foreach (var part in _parts(t))
                {
                    if (part.Opacity < 0.3) continue;
                    var back = part.At.Back;
                    V3 eye = back.Of(cam.Eye);
                    foreach (var way in ways) if (part.Mesh.Hit(eye, back.Along(way)) is not null) return true;
                }
            }
        return false;
    }

    private static void Appear(Figure f, SolidMark m)
    {
        bool first = true;
        foreach (var (from, to) in m.Shown)
        {
            if (from > 0.01) { if (first) f.Show(from, "fade", 0.35); else f.Fade(from, 1, 0.3); }
            if (!double.IsInfinity(to)) f.Hide(to, 0.25);
            first = false;
        }
    }
}
