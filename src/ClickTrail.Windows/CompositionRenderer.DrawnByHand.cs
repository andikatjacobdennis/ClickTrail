using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Diagrams, and the arrows, boxes, marks and labels over a picture, drawn by hand. A diagram is made as it is printed, and every
/// line, shape and word of it is then drawn again with what the hand holds.
/// </summary>
public sealed partial class CompositionRenderer
{
    // ------------------------------------------------------------------ diagrams

    /// <summary>True while the pictures are only checked: handwriting is printed then, as the words and sizes of print can be read.</summary>
    internal bool PrintHands { get; set; }

    /// <summary>Where the tool's point is in the diagram that is being made for a hand to draw; null while diagrams are printed.</summary>
    private List<Point>? _tips;

    /// <summary>Where the point was at each moment of a diagram scene, worked out when it is asked for (for the dust).</summary>
    private readonly Dictionary<(int Scene, int Moment), Point?> _tipThen = new();

    private const double TipSeconds = 0.03;

    private void DrawDiagramByHand(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Board is not null) DrawBoard(dc, s.Board);
        Color? surface = s.Board switch { "chalkboard" => ChalkboardSurface, "whiteboard" => WhiteboardSurface, _ => null };
        var ink = BoardInk(s.Board, CardText);
        var (printed, tip) = PrintedDiagram(index, s, local);
        Redraw(dc, printed, s.Write!, ink, surface);
        DrawToolAt(dc, s.Write!, t => t > local - 1e-6 ? tip : TipThen(index, s, (int)Math.Round(t / TipSeconds)), local, ink, index * 17 + 3);
    }

    private (DrawingGroup Drawing, Point? Tip) PrintedDiagram(int index, Scene s, double local)
    {
        var made = new DrawingGroup();
        var tips = _tips = new List<Point>();
        try
        {
            using var dc = made.Open();
            DrawDiagramCore(dc, index, s, local);
        }
        finally { _tips = null; }
        return (made, tips.Count is > 0 and <= HandsFull ? tips[0] : null);
    }

    private Point? TipThen(int index, Scene s, int moment)
    {
        if (moment < 0) return null;
        if (_tipThen.TryGetValue((index, moment), out var known)) return known;
        double t = moment * TipSeconds;
        Point? tip = null;
        if (_timeline.Lesson(index)?.Diagram is { } d && (d.Nodes.Any(a => t >= a && t <= a + Diagrams.BoxSeconds) || d.Edges.Any(a => t >= a && t <= a + Diagrams.ArrowSeconds)
            || d.Rows.Any(a => t >= a && t <= a + 1.2)))
        {
            var (last, glide) = (LastDiagram, _glide);
            _glide = null;
            tip = PrintedDiagram(index, s, t).Tip;
            (LastDiagram, _glide) = (last, glide);
        }
        return _tipThen[(index, moment)] = tip;
    }

    /// <summary>The tool where it works, its dust, and the hand leaving a moment after the last stroke.</summary>
    /// <param name="tip">Where its point is at a moment; null when it does not write.</param>
    private void DrawToolAt(DrawingContext dc, string how, Func<double, Point?> tip, double local, Color ink, int seed)
    {
        if (_poster) return;
        double em = 46 * U, since = 0;
        if (how == "chalk") DrawFallingDust(dc, tip, local, ink, em, seed);
        var at = tip(local);
        for (int k = 1; at is null && k < 10; k++) at = tip(local - (since = k * TipSeconds));
        if (at is { } p) DrawWritingTool(dc, how, p, em * 1.1, ink, 1 - since / 0.3);
    }

    // ------------------------------------------------------------------ a printed drawing, drawn again by hand

    /// <summary>Something filled that hides the lines drawn before it.</summary>
    private sealed record Cover(Geometry Shape, Rect Bounds, int Order);

    /// <summary>
    /// Draws a printed drawing again: its lines in the grain of the tool and not quite straight, its words in handwriting at
    /// their places. Panels are left out, as there are none on a board, but what they hid stays hidden; tints are rubbed in.
    /// </summary>
    private void Redraw(DrawingContext dc, DrawingGroup drawing, string how, Color ink, Color? surface)
    {
        string look = how == "pen" ? "plain" : how;
        double em = 46 * U;
        var page = surface ?? Color.FromRgb(Paper.R, Paper.G, Paper.B);
        var covers = new List<Cover>();
        int order = 0;
        Find(drawing, Matrix.Identity, 1);
        order = 0;
        Again(drawing, Matrix.Identity);

        static bool Grey(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= 60;
        static Color Solid(Color c) => Color.FromRgb(c.R, c.G, c.B);
        static (Color Colour, double Seen)? Paint(Brush? b) => b switch
        {
            SolidColorBrush { Color: var c } => (Solid(c), c.A / 255.0 * b.Opacity),
            GradientBrush { GradientStops: { Count: > 0 } stops } => (Solid(stops[stops.Count / 2].Color), stops[stops.Count / 2].Color.A / 255.0 * b.Opacity),
            _ => null,
        };

        void Find(DrawingGroup g, Matrix m, double seen)
        {
            if (g.Transform is { } t) m = t.Value * m;
            seen *= g.Opacity;
            foreach (var d in g.Children)
            {
                if (d is DrawingGroup inner) { Find(inner, m, seen); continue; }
                order++;
                if (d is not GeometryDrawing { Geometry: { } shape, Brush: { } fill } || Paint(fill) is not { } p || p.Seen * seen < 0.5) continue;
                if (shape.Bounds is var b && (b.IsEmpty || Math.Min(b.Width, b.Height) < 14 * U)) continue;
                var copy = shape.Clone();
                copy.Transform = new MatrixTransform(copy.Transform.Value * m);
                copy.Freeze();
                covers.Add(new(copy, copy.Bounds, order));
            }
        }

        void Again(DrawingGroup g, Matrix m)
        {
            int pushed = 0;
            if (g.Transform is { } t && !t.Value.IsIdentity) { dc.PushTransform(t); m = t.Value * m; pushed++; }
            if (g.ClipGeometry is { } clip) { dc.PushClip(clip); pushed++; }
            if (g.Opacity < 1) { dc.PushOpacity(g.Opacity); pushed++; }
            if (g.OpacityMask is { } mask) { dc.PushOpacityMask(mask); pushed++; }
            foreach (var d in g.Children)
            {
                if (d is DrawingGroup inner) { Again(inner, m); continue; }
                order++;
                if (d is GlyphRunDrawing { GlyphRun: { } run } words) Words(run, words.ForegroundBrush);
                else if (d is GeometryDrawing { Geometry: { } shape } drawn) Shape(shape, drawn.Brush, drawn.Pen, m);
                else dc.DrawDrawing(d);
            }
            while (pushed-- > 0) dc.Pop();
        }

        void Words(GlyphRun run, Brush brush)
        {
            var letters = run.Characters is { Count: > 0 } c ? new string(c.ToArray()) : "";
            var text = letters.Trim();
            if (text.Length == 0) return;
            var steps = run.AdvanceWidths;
            double all = steps.Sum(), before = steps.Take(letters.Length - letters.TrimStart().Length).Sum(), after = steps.Reverse().Take(letters.Length - letters.TrimEnd().Length).Sum();
            double wide = Math.Max(1, all - before - after), left = ((run.BidiLevel & 1) == 1 ? run.BaselineOrigin.X - all + after : run.BaselineOrigin.X + before);
            var (colour, seen) = Paint(brush) ?? (ink, 1);
            var laid = HandWords(text, run.FontRenderingEmSize * 1.1, 1e5, 1, Grey(colour) ? ink : Readable(colour, 4.5, surface, ink), how, ByHand.Seed(text), "left");
            // As wide as the printed words were at most, so that nothing leaves its box.
            double fit = Math.Min(1, wide * 1.03 / Math.Max(1, laid.Width));
            dc.PushOpacity(seen);
            dc.PushTransform(new MatrixTransform(fit, 0, 0, fit, left + (wide - laid.Width * fit) / 2, run.BaselineOrigin.Y - (laid.Rows.Count > 0 ? laid.Rows[0].Height : laid.Height) * 0.72 * fit));
            dc.DrawDrawing(laid.Drawing);
            dc.Pop();
            dc.Pop();
        }

        void Shape(Geometry shape, Brush? fill, Pen? pen, Matrix m)
        {
            // A line that is not filled has no bounds of its own, only those of its stroke.
            var b = shape.Bounds is { IsEmpty: false } own ? own : pen is null ? Rect.Empty : shape.GetRenderBounds(pen);
            if (b.IsEmpty) return;
            double thin = Math.Min(b.Width, b.Height);
            // Small filled things (an arrow's head, a dot, a letter of a formula) go where the lines beside them went.
            bool small = fill is not null && Math.Max(b.Width, b.Height) <= 44 * U;
            if (small) { var by = Stray(new Point(b.X + b.Width / 2, b.Y + b.Height / 2)); dc.PushTransform(new TranslateTransform(by.X, by.Y)); }
            var way = small ? shape : Strayed(shape);
            if (Paint(fill) is { } f && f.Seen > 0.04)
            {
                bool mark = pen is null && shape is not RectangleGeometry;
                if (!Grey(f.Colour)) Rub(way, Readable(f.Colour, 3, surface, ink), small || thin <= 14 * U ? f.Seen : thin < 60 * U ? Math.Min(f.Seen, 0.3) : f.Seen * 0.3);
                else if (thin < 44 * U && (mark || LookCheck.Contrast(f.Colour, Color.FromRgb(Paper.R, Paper.G, Paper.B)) >= 3)) Rub(way, ink, f.Seen);
            }
            if (pen is { Thickness: > 0 } && Paint(pen.Brush) is { } line && line.Seen > 0.04 && (!Grey(line.Colour) || LookCheck.Contrast(line.Colour, Color.FromRgb(Paper.R, Paper.G, Paper.B)) >= 1.5))
            {
                double width = Math.Max(pen.Thickness, 2.8 * U);
                var dashes = pen.DashStyle is { Dashes.Count: > 0 } d ? new DashStyle(d.Dashes.Select(x => x * pen.Thickness / (width * 1.2)), d.Offset) : null;
                var seenAt = Rect.Transform(Rect.Inflate(b, width, width), m);
                var over = covers.Where(c => c.Order > order && c.Bounds.IntersectsWith(seenAt)).ToList();
                if (over.Count > 0) dc.PushClip(Except(over, m));
                dc.PushOpacity(Math.Max(0.6, line.Seen));
                PutMark(dc, look, way, width, Grey(line.Colour) ? ink : Readable(line.Colour, 3, surface, ink), em, dashes);
                dc.Pop();
                if (over.Count > 0) dc.Pop();
            }
            if (small) dc.Pop();
        }

        void Rub(Geometry shape, Color colour, double seen)
        {
            dc.PushOpacity(seen);
            PutMark(dc, look, shape, 0, colour, em);
            dc.Pop();
        }

        static Geometry Except(List<Cover> over, Matrix m)
        {
            if (m.HasInverse) m.Invert();
            var all = new GeometryGroup { FillRule = FillRule.Nonzero };
            foreach (var c in over)
            {
                var shape = c.Shape.Clone();
                shape.Transform = new MatrixTransform(shape.Transform.Value * m);
                all.Children.Add(shape);
            }
            var free = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(-1e5, -1e5, 2e5, 2e5)), all);
            free.Freeze();
            return free;
        }
    }

    /// <summary>How far a hand strays at a place: the same for every line there, so lines that meet still meet.</summary>
    private Vector Stray(Point p)
    {
        double x = p.X / (95 * U), y = p.Y / (95 * U), by = 5 * U;
        return new Vector(by * (Soft(71, x, y) - 0.5), by * (Soft(72, x, y) - 0.5));

        static double Soft(int seed, double x, double y)
        {
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
            double u = x - i, v = y - j;
            (u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
            double At(int a, int b) => ByHand.Noise(seed, (a + 500) * 1000 + b + 500);
            return (At(i, j) * (1 - u) + At(i + 1, j) * u) * (1 - v) + (At(i, j + 1) * (1 - u) + At(i + 1, j + 1) * u) * v;
        }
    }

    private Geometry Strayed(Geometry shape)
    {
        var made = new StreamGeometry();
        using (var g = made.Open())
            foreach (var run in Runs(shape))
            {
                if (run.Count < 2) continue;
                var points = new List<Point>();
                for (int i = 1; i < run.Count; i++)
                {
                    int cuts = Math.Max(1, (int)Math.Ceiling((run[i] - run[i - 1]).Length / (12 * U)));
                    for (int k = i == 1 ? 0 : 1; k <= cuts; k++)
                    {
                        var p = run[i - 1] + (run[i] - run[i - 1]) * (k / (double)cuts);
                        points.Add(p + Stray(p));
                    }
                }
                g.BeginFigure(points[0], true, run.Count > 2 && (run[0] - run[^1]).Length < 1e-6);
                g.PolyLineTo(points.Skip(1).ToList(), true, true);
            }
        made.Freeze();
        return made;
    }

    // ------------------------------------------------------------------ over a picture

    /// <summary>One stroke of the hand and which part of the time it takes.</summary>
    private sealed record HandLine(List<Point> Points, double From, double To);

    /// <summary>An arrow, a box or a mark over the picture, drawn by hand; false when the overlay is none of these.</summary>
    private bool DrawOverlayByHand(DrawingContext dc, Overlay o, Rect rect, Func<double, double, Point> map, Color colour, double seen, double local)
    {
        double width = 6.5 * U;
        List<HandLine> lines;
        switch (o.Type)
        {
            case OverlayType.Arrow when o.ToX is { } tx && o.ToY is { } ty: lines = ArrowLines(map(o.X ?? 0, o.Y ?? 0), map(tx, ty)); break;
            case OverlayType.Box: lines = new() { new(LoopOf(rect), 0, 1) }; break;
            case OverlayType.Highlight:
                int rows = Math.Max(1, (int)Math.Round(rect.Height / (46 * U)));
                width = rect.Height / rows;
                lines = Enumerable.Range(0, rows).Select(r => new HandLine(Between(new Point(rect.X + width * 0.3, rect.Y + width * (r + 0.5)), new Point(rect.Right - width * 0.3, rect.Y + width * (r + 0.5))),
                    r / (double)rows, (r + 1.0) / rows)).ToList();
                break;
            default: return false;
        }
        double Share(double t) => HandShare(o, t);
        dc.PushOpacity(HandSeen(o, seen, local));
        if (o.Type == OverlayType.Highlight)
        {
            // One mark, however many strokes it takes: it is not darker where two of them meet.
            var broad = new Pen(Brushes.Black, width * 1.06) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var wet = new GeometryGroup { FillRule = FillRule.Nonzero };
            foreach (var l in lines.Where(l => Share(local) > l.From)) wet.Children.Add(PartOf(l.Points, Math.Min(1, (Share(local) - l.From) / (l.To - l.From))).Line.GetWidenedPathGeometry(broad));
            var mark = wet.GetOutlinedPathGeometry();
            mark.Freeze();
            dc.PushOpacity(0.42);
            PutMark(dc, o.Write == "pen" ? "plain" : o.Write!, mark, 0, colour, 70 * U);
            dc.Pop();
        }
        else PutLines(dc, lines, Share(local), o.Write!, colour, width, halo: true);
        DrawToolAt(dc, o.Write!, t => Share(t) is > 0 and < 1 and var s ? TipOf(lines, s) : null, local, colour, ByHand.Seed(o.Type.ToString()) + (int)rect.X);
        dc.Pop();
        return true;

        List<Point> Between(Point a, Point b) => Enumerable.Range(0, 25).Select(i => a + (b - a) * (i / 24.0)).Select(p => p + Stray(p)).ToList();
    }

    private double HandShare(Overlay o, double t) => _poster ? 1 : Math.Clamp((t - o.Start) / HandOverlays.Takes(o), 0, 1);

    /// <summary>What a hand draws is there as it is drawn: it does not fade in, only out.</summary>
    private static double HandSeen(Overlay o, double seen, double local) => local - o.Start < 0.5 && (o.End is null || o.End - local > 0.5) ? 1 : seen;

    private List<HandLine> ArrowLines(Point from, Point to)
    {
        var d = to - from;
        double length = Math.Max(1, d.Length);
        var bend = from + d * 0.5 + new Vector(-d.Y, d.X) / length * Math.Min(0.1 * length, 60 * U);
        var shaft = Enumerable.Range(0, 41).Select(i =>
        {
            double t = i / 40.0;
            var p = new Point((1 - t) * (1 - t) * from.X + 2 * t * (1 - t) * bend.X + t * t * to.X, (1 - t) * (1 - t) * from.Y + 2 * t * (1 - t) * bend.Y + t * t * to.Y);
            return p + Stray(p) * (1 - t);
        }).ToList();
        var back = shaft[^5] - to;
        if (back.Length > 0) back.Normalize();
        return new() { new(shaft, 0, 0.7), new(Wing(-29), 0.72, 0.85), new(Wing(27), 0.87, 1) };

        List<Point> Wing(double turn)
        {
            var m = Matrix.Identity;
            m.Rotate(turn);
            var v = m.Transform(back * Math.Min(40 * U, 0.4 * length));
            return Enumerable.Range(0, 9).Select(i => to + v * (i / 8.0) + new Vector(-v.Y, v.X) * (0.06 * Math.Sin(Math.PI * i / 8.0))).ToList();
        }
    }

    /// <summary>Round a box once and a little further, as a hand does it: the end misses the beginning.</summary>
    private List<Point> LoopOf(Rect r)
    {
        var way = new RectangleGeometry(r, Math.Min(14 * U, r.Width / 3), Math.Min(14 * U, r.Height / 3)).GetFlattenedPathGeometry();
        var middle = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        return Enumerable.Range(0, 121).Select(i =>
        {
            double t = i / 120.0 * 1.045;
            way.GetPointAtFractionLength(t % 1, out var p, out _);
            var outward = p - middle;
            if (outward.Length > 1) outward.Normalize();
            return p + Stray(p) + outward * (7 * U * t);
        }).ToList();
    }

    private void PutLines(DrawingContext dc, List<HandLine> lines, double share, string how, Color colour, double width, bool halo)
    {
        var parts = lines.Where(l => share > l.From).Select(l => PartOf(l.Points, share >= l.To ? 1 : (share - l.From) / (l.To - l.From)).Line).ToList();
        if (halo)
        {
            // A soft edge of the other shade, so that the line is seen on any picture.
            var round = new Pen(IsLight(colour) ? Brushes.Black : Brushes.White, width * 2.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.PushOpacity(0.35);
            foreach (var part in parts) dc.DrawGeometry(null, round, part);
            dc.Pop();
        }
        foreach (var part in parts) PutMark(dc, how == "pen" ? "plain" : how, part, width, colour, 46 * U);
    }

    private static Point? TipOf(List<HandLine> lines, double share) =>
        lines.FirstOrDefault(l => share >= l.From && share < l.To) is { } l ? PartOf(l.Points, (share - l.From) / (l.To - l.From)).Tip : null;

    /// <summary>The first part of a line, and where it ends.</summary>
    private static (Geometry Line, Point Tip) PartOf(List<Point> points, double share)
    {
        double left = share >= 1 ? double.MaxValue : Length(points) * share;
        var seen = new List<Point>();
        var tip = points[0];
        for (int i = 1; i < points.Count && left > 0; i++)
        {
            var step = points[i] - points[i - 1];
            tip = left >= step.Length ? points[i] : points[i - 1] + step * (left / step.Length);
            seen.Add(tip);
            left -= step.Length;
        }
        var made = new StreamGeometry();
        using (var g = made.Open()) { g.BeginFigure(points[0], true, false); g.PolyLineTo(seen, true, true); }
        made.Freeze();
        return (made, tip);
    }

    /// <summary>A label over the picture: its frame drawn round, then its words written in (first the line to what it points at).</summary>
    private void DrawLabelByHand(DrawingContext dc, Rect box, LaidWords words, Color colour, Overlay o, double local, (Point From, Point To)? line = null)
    {
        const double framed = 0.34;
        var lines = new List<HandLine> { new(LoopOf(box), line is null ? 0 : 0.1, framed) };
        if (line is { } l) lines.Insert(0, new(new() { l.From, l.To }, 0, 0.1));
        double share = HandShare(o, local);
        var at = new Point(box.X + (box.Width - words.Width) / 2, box.Y + (box.Height - words.Height) / 2);
        dc.PushOpacity(Math.Clamp(share / 0.15, 0, 1));
        dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C))), null, box, 14 * U, 14 * U);
        dc.Pop();
        PutLines(dc, lines, share, o.Write!, colour, 4.5 * U, halo: false);
        if (line is { } points && share > 0) PutMark(dc, o.Write == "pen" ? "plain" : o.Write!, new EllipseGeometry(points.From, 7 * U, 7 * U), 0, colour, 46 * U);
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        DrawWordsSoFar(dc, words, (share - framed) / (1 - framed));
        dc.Pop();
        DrawToolAt(dc, o.Write!, t => HandShare(o, t) is not (> 0 and < 1 and var s) ? null : s < framed ? TipOf(lines, s) : at + (Vector)WordsTip(words, (s - framed) / (1 - framed)), local, colour, ByHand.Seed(o.Text ?? ""));
    }

    /// <summary>The words of a label over the picture, in the hand that writes it.</summary>
    private LaidWords LabelWords(Overlay o, double size, double room) =>
        HandWords(o.Text ?? "", size, room, 3, o.Write == "chalk" ? ChalkInk : Colors.White, o.Write!, ByHand.Seed(o.Text ?? ""));

    /// <summary>Where the point is, from the top left of the words, when a share of them is written: from letter to letter, up and down.</summary>
    private static Point WordsTip(LaidWords words, double share)
    {
        double far = words.Rows.Sum(r => r.Width) * Math.Clamp(share, 0, 1);
        for (int i = 0; i < words.Rows.Count; i++)
        {
            var r = words.Rows[i];
            if (far <= r.Width || i == words.Rows.Count - 1)
                return new Point(r.X + Math.Min(far, r.Width), r.Y + r.Height * (0.58 + 0.11 * Math.Sin(far / Math.Max(1, r.Height) * 9)));
            far -= r.Width;
        }
        return new Point();
    }
}
