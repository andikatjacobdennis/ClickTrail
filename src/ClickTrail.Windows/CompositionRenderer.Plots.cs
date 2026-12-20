using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Plot scenes: axes with ticks and a faint grid that draw in, curves traced from left to right with the pen's tip
/// showing, points that pop in with their coordinates (and dashed guides to the axes), tangents growing out from where
/// they touch with their slope, areas filling from left to right with their size, segments and arrows; and number lines
/// with points, jumps arcing from one number to another, and intervals with open or closed ends.
/// </summary>
public sealed partial class CompositionRenderer
{
    private sealed class PlotPaint
    {
        public required PlotPlan Plan;
        public required Rect Box;
        public required bool Light;
        public required Color Back;
        public required Brush Ink, Muted;
        public required Pen Grid, Base;
        public required double Local;
        public required bool Poster;
        /// <summary>Tags waiting to be drawn: they go on last, over every line and fill, so that nothing drawn later crosses them.</summary>
        public readonly List<Action> Tags = new();

        public double X(double v) => Box.X + (v - Plan.X.Min) / (Plan.X.Max - Plan.X.Min) * Box.Width;
        public double Y(double v) => Box.Bottom - (v - Plan.Y.Min) / (Plan.Y.Max - Plan.Y.Min) * Box.Height;
        public Point At(double x, double y) => new(X(x), Y(y));

        /// <summary>How far a step has gone (0 to 1), eased.</summary>
        public double Done(PlotItem i) => Poster ? 1 : VideoPlan.Ease(Math.Clamp((Local - i.Start) / Math.Max(0.01, i.Seconds), 0, 1));
    }

    private void DrawPlot(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Plot is not { } plot || _timeline.Lesson(index)?.Plot is not { } plan) return;
        var area = LessonArea(index);
        if (s.Title is { Length: > 0 } heading)
        {
            var t = Text(TitleMarks.Plain(heading), 40 * U, CardText, Bold, area.Width, 1);
            dc.DrawText(t, new Point(area.X + (area.Width - t.Width) / 2, area.Y));
            area = new Rect(area.X, area.Y + t.Height + 24 * U, area.Width, Math.Max(40 * U, area.Height - t.Height - 24 * U));
        }
        var back = ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        bool light = Luminance(back) > 0.5;
        var muted = new SolidColorBrush(light ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0x94, 0xA3, 0xB8));

        // The note of the latest step that has one, under the plot.
        var started = plan.Items.Where(i => _poster || local >= i.Start).ToList();
        var noted = started.LastOrDefault(i => i.Step.Note is not null);
        bool notes = plan.Items.Any(i => i.Step.Note is not null);
        if (notes) area = new Rect(area.X, area.Y, area.Width, Math.Max(40 * U, area.Height - 76 * U));
        if (noted?.Step.Note is { Length: > 0 } note)
        {
            var t = Text(note, 32 * U, CardText, Regular, area.Width * 0.9, 2);
            dc.PushOpacity(_poster ? 1 : Math.Clamp((local - noted.Start) / 0.3, 0, 1));
            dc.DrawText(t, new Point(area.X + (area.Width - t.Width) / 2, area.Bottom + 76 * U - t.Height));
            dc.Pop();
        }

        double tick = 26 * U;
        Rect box;
        if (plot.Type == PlotKind.Line) box = new Rect(area.X + 60 * U, area.Y, Math.Max(40 * U, area.Width - 120 * U), area.Height);
        else
        {
            // Room for the tick labels on the left and below, the axes' names, and the curves' labels on the right.
            double left = Plots.Ticks(plan.Y.Min, plan.Y.Max, plan.YStep).Select(v => Text(Plots.Show(v), tick, muted, Regular, 400 * U, 1).Width).DefaultIfEmpty(0).Max() + 24 * U;
            double right = plan.Items.Where(i => i.Step.Curve is not null).Select(i => Text(CurveLabel(i), 28 * U, CardText, SemiBold, 500 * U, 1).Width + 56 * U)
                .Append(50 * U).Max();
            box = new Rect(area.X + left, area.Y + 44 * U, Math.Max(40 * U, area.Width - left - right), Math.Max(40 * U, area.Height - 44 * U - tick - 24 * U));
        }
        var p = new PlotPaint
        {
            Plan = plan, Box = box, Light = light, Back = back, Ink = CardText, Muted = muted, Local = local, Poster = _poster,
            Grid = new Pen(new SolidColorBrush(light ? Color.FromRgb(0xE2, 0xE8, 0xF0) : Color.FromRgb(0x33, 0x41, 0x55)), 1.5 * U),
            Base = new Pen(new SolidColorBrush(light ? Color.FromRgb(0x64, 0x74, 0x8B) : Color.FromRgb(0x94, 0xA3, 0xB8)), 3 * U),
        };
        double axes = _poster ? 1 : VideoPlan.Ease(Math.Clamp(local / PlotPlan.AxesSeconds, 0, 1));
        if (plot.Type == PlotKind.Line)
        {
            DrawNumberLine(dc, p, axes);
            foreach (var item in started) DrawLineStep(dc, p, item);
            foreach (var tag in p.Tags) tag();
        }
        else
        {
            DrawAxes(dc, p, plot, axes);
            foreach (var item in started) DrawPlotStep(dc, p, item);
            foreach (var tag in p.Tags) tag();
        }
    }

    /// <summary>A curve's label: as given, or its formula written as it reads (x², ·, π).</summary>
    private static string CurveLabel(PlotItem item) => item.Step.Label ?? "y = " + item.Step.Curve!.Replace("^2", "²").Replace("^3", "³").Replace("*", "·").Replace("pi", "π").Replace("-", "−");

    private Color PlotColour(PlotPaint p, PlotItem item, bool own) =>
        item.Step.Color is { } c ? ColourOf(c, Accent)
        : own || item.Curve is not null ? ColourOf((p.Light ? Charts.LightPalette : Charts.Palette)[item.Colour % Charts.Palette.Count], Accent)
        : Accent;

    /// <summary>Words on a small tag of the background colour, so that they read over the grid.</summary>
    private void PlotTag(DrawingContext dc, PlotPaint p, string words, Point at, double alpha, double size, bool centred = false)
    {
        if (alpha <= 0.01) return;
        p.Tags.Add(() => DrawPlotTag(dc, p, words, at, alpha, size, centred));
    }

    private void DrawPlotTag(DrawingContext dc, PlotPaint p, string words, Point at, double alpha, double size, bool centred)
    {
        var t = Text(words, size, p.Ink, SemiBold, 700 * U, 1);
        var r = new Rect(centred ? at.X - t.Width / 2 - 8 * U : at.X, at.Y - t.Height / 2 - 3 * U, t.Width + 16 * U, t.Height + 6 * U);
        // Kept inside the plot.
        r.X = Math.Clamp(r.X, p.Box.X - 40 * U, Math.Max(p.Box.X - 40 * U, p.Box.Right + 40 * U - r.Width));
        r.Y = Math.Clamp(r.Y, p.Box.Y - 30 * U, Math.Max(p.Box.Y - 30 * U, p.Box.Bottom - r.Height));
        dc.PushOpacity(alpha);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, p.Back.R, p.Back.G, p.Back.B)), null, r, 6 * U, 6 * U);
        dc.DrawText(t, new Point(r.X + 8 * U, r.Y + 3 * U));
        dc.Pop();
    }

    private void DrawAxes(DrawingContext dc, PlotPaint p, Plot plot, double grown)
    {
        var plan = p.Plan;
        var box = p.Box;
        var xs = Plots.Ticks(plan.X.Min, plan.X.Max, plan.XStep);
        var ys = Plots.Ticks(plan.Y.Min, plan.Y.Max, plan.YStep);
        // The axes cross at 0 when it is inside; else they run along the bottom and the left.
        double ax = plan.Y.Min <= 0 && plan.Y.Max >= 0 ? p.Y(0) : box.Bottom;
        double ay = plan.X.Min <= 0 && plan.X.Max >= 0 ? p.X(0) : box.X;
        if (plot.Grid)
        {
            dc.PushOpacity(grown);
            foreach (double v in xs) dc.DrawLine(p.Grid, new Point(p.X(v), box.Y), new Point(p.X(v), box.Bottom));
            foreach (double v in ys) dc.DrawLine(p.Grid, new Point(box.X, p.Y(v)), new Point(box.Right, p.Y(v)));
            dc.Pop();
        }
        // The axes grow out from where they cross.
        dc.DrawLine(p.Base, new Point(ay - (ay - box.X) * grown, ax), new Point(ay + (box.Right + 16 * U - ay) * grown, ax));
        dc.DrawLine(p.Base, new Point(ay, ax + (box.Bottom - ax) * grown), new Point(ay, ax - (ax - box.Y + 16 * U) * grown));
        if (grown >= 0.99)
        {
            DrawHead(dc, p.Base.Brush, new Point(box.Right + 22 * U, ax), new Vector(1, 0), 16 * U);
            DrawHead(dc, p.Base.Brush, new Point(ay, box.Y - 22 * U), new Vector(0, -1), 16 * U);
        }
        dc.PushOpacity(grown);
        double size = 26 * U;
        // Tick labels: every one that fits without touching the one before.
        double lastRight = double.MinValue;
        foreach (double v in xs)
        {
            if (Math.Abs(v) < 1e-9 && ay > box.X + 1) continue;
            var t = Text(Plots.Show(v), size, p.Muted, Regular, 300 * U, 1);
            double x = p.X(v) - t.Width / 2;
            if (x < lastRight + 10 * U) continue;
            dc.DrawLine(p.Base, new Point(p.X(v), ax - 6 * U), new Point(p.X(v), ax + 6 * U));
            dc.DrawText(t, new Point(x, Math.Min(ax + 10 * U, box.Bottom + 8 * U)));
            lastRight = x + t.Width;
        }
        double lastTop = double.MaxValue;
        foreach (double v in ys)
        {
            if (Math.Abs(v) < 1e-9 && ax < box.Bottom - 1) continue;
            var t = Text(Plots.Show(v), size, p.Muted, Regular, 300 * U, 1);
            double y = p.Y(v) - t.Height / 2;
            if (y + t.Height > lastTop - 4 * U) continue;
            dc.DrawLine(p.Base, new Point(ay - 6 * U, p.Y(v)), new Point(ay + 6 * U, p.Y(v)));
            dc.DrawText(t, new Point(Math.Max(box.X - t.Width - 12 * U, ay - t.Width - 12 * U), y));
            lastTop = y;
        }
        if (ay > box.X + 1 && ax < box.Bottom - 1)
        {
            var zero = Text("0", size, p.Muted, Regular, 100 * U, 1);
            dc.DrawText(zero, new Point(ay - zero.Width - 10 * U, ax + 6 * U));
        }
        // The axes' names at their ends: the curves' letter when not given.
        char letter = plan.Items.Select(i => i.Curve?.Variable).FirstOrDefault(v => v is not null) ?? 'x';
        var xName = Text(plot.XTitle ?? letter.ToString(), 28 * U, p.Ink, SemiBold, 600 * U, 1);
        dc.DrawText(xName, new Point(box.Right + 30 * U, ax - xName.Height / 2));
        var yName = Text(plot.YTitle ?? "y", 28 * U, p.Ink, SemiBold, 600 * U, 1);
        dc.DrawText(yName, new Point(ay + 16 * U, box.Y - 30 * U - yName.Height / 2));
        dc.Pop();
    }

    /// <summary>A curve's points across the plot, in pieces: it breaks where it has no value or leaps off the plot (1/x at 0).</summary>
    private static List<List<Point>> CurvePieces(PlotPaint p, Formula f, double toX, int samples = 600)
    {
        var pieces = new List<List<Point>>();
        List<Point>? piece = null;
        double hi = Math.Min(p.Plan.X.Max, toX);
        double reach = p.Box.Height * 3;
        Point? last = null;
        for (int i = 0; i <= samples; i++)
        {
            double x = p.Plan.X.Min + (p.Plan.X.Max - p.Plan.X.Min) * i / samples;
            bool end = x >= hi;
            if (end) x = hi;
            double y = f.At(x);
            if (!double.IsFinite(y) || Math.Abs(p.Y(y) - p.Box.Y - p.Box.Height / 2) > reach * 4)
            {
                piece = null;
                last = null;
            }
            else
            {
                var q = new Point(p.X(x), Math.Clamp(p.Y(y), p.Box.Y - reach, p.Box.Bottom + reach));
                if (last is { } before && Math.Abs(q.Y - before.Y) > reach) piece = null;
                if (piece is null) pieces.Add(piece = new List<Point>());
                piece.Add(q);
                last = q;
            }
            if (end) break;
        }
        return pieces;
    }

    private void DrawPlotStep(DrawingContext dc, PlotPaint p, PlotItem item)
    {
        var s = item.Step;
        double g = p.Done(item);
        var box = p.Box;
        var colour = PlotColour(p, item, s.Curve is not null);
        var brush = new SolidColorBrush(colour);
        if (s.Curve is not null && item.Curve is { } f)
        {
            double toX = p.Plan.X.Min + (p.Plan.X.Max - p.Plan.X.Min) * g;
            var pieces = CurvePieces(p, f, toX);
            var pen = new Pen(brush, 4.5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.PushClip(new RectangleGeometry(new Rect(box.X - 4 * U, box.Y - 4 * U, box.Width + 8 * U, box.Height + 8 * U)));
            foreach (var piece in pieces.Where(x => x.Count > 1))
            {
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(piece[0], false, false);
                    ctx.PolyLineTo(piece.Skip(1).ToList(), true, true);
                }
                geo.Freeze();
                dc.DrawGeometry(null, pen, geo);
            }
            // The pen's tip while it draws.
            if (g < 1 && pieces.LastOrDefault()?.LastOrDefault() is { } tip && box.Contains(tip))
                dc.DrawEllipse(brush, new Pen(p.Ink, 2.5 * U), tip, 8 * U, 8 * U);
            dc.Pop();
            // Its label at its right end, where it is still on the plot, once it is drawn.
            var visible = pieces.SelectMany(x => x).Where(q => q.Y >= box.Y - 1 && q.Y <= box.Bottom + 1).ToList();
            if (visible.Count > 0 && g > 0.85)
            {
                var end = visible[^1];
                var t = Text(CurveLabel(item), 28 * U, p.Ink, SemiBold, 500 * U, 1);
                double alpha = Math.Clamp((g - 0.85) / 0.15, 0, 1);
                double x = end.X + 14 * U, y = end.Y - t.Height / 2;
                if (end.Y <= box.Y + 2) y = box.Y - t.Height - 4 * U;   // it leaves the top: the label just above
                // Ending on the x axis: the label goes above it, clear of the axis's arrow and name.
                double axis = p.Plan.Y.Min <= 0 && p.Plan.Y.Max >= 0 ? p.Y(0) : box.Bottom;
                if (Math.Abs(end.Y - axis) < 40 * U) y = axis - 46 * U - t.Height / 2;
                dc.PushOpacity(alpha);
                dc.DrawLine(new Pen(brush, 5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(x, y + t.Height / 2), new Point(x + 22 * U, y + t.Height / 2));
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, p.Back.R, p.Back.G, p.Back.B)), null, new Rect(x + 28 * U, y, t.Width + 8 * U, t.Height), 6 * U, 6 * U);
                dc.DrawText(t, new Point(x + 32 * U, y));
                dc.Pop();
            }
            return;
        }
        if (s.Point is { Count: >= 1 } point)
        {
            double px = point[0], py = point.Count == 2 ? point[1] : item.Curve?.At(px) ?? 0;
            if (!double.IsFinite(py)) return;
            var at = p.At(px, py);
            if (s.Guides)
            {
                // Dashed lines down to the x axis and across to the y axis, so that x and y can be read off.
                double ax = p.Plan.Y.Min <= 0 && p.Plan.Y.Max >= 0 ? p.Y(0) : box.Bottom;
                double ay = p.Plan.X.Min <= 0 && p.Plan.X.Max >= 0 ? p.X(0) : box.X;
                var dash = new Pen(brush, 2.5 * U) { DashStyle = new DashStyle(new[] { 3.0, 2.5 }, 0) };
                dc.DrawLine(dash, at, new Point(at.X, at.Y + (ax - at.Y) * g));
                dc.DrawLine(dash, at, new Point(at.X + (ay - at.X) * g, at.Y));
            }
            double r = 10 * U * Math.Min(1, g * 1.4) * (g < 0.7 ? 1 + 0.25 * Math.Sin(Math.PI * g / 0.7) : 1);
            dc.DrawEllipse(brush, new Pen(new SolidColorBrush(p.Back), 3 * U), at, r, r);
            PlotTag(dc, p, s.Label ?? $"({Plots.Show(px)}, {Plots.Show(py)})", new Point(at.X + 16 * U, at.Y - 26 * U), Math.Clamp((g - 0.4) / 0.4, 0, 1), 26 * U);
            return;
        }
        if (s.Tangent is { } a && item.Curve is { } curve)
        {
            double y0 = curve.At(a), m = curve.Slope(a);
            if (!double.IsFinite(y0) || !double.IsFinite(m)) return;
            // The tangent grows out both ways from where it touches, as far as a third of the plot each way.
            double reach = (p.Plan.X.Max - p.Plan.X.Min) * 0.3 * g;
            var tangentColour = s.Color is { } own ? ColourOf(own, Accent) : (p.Light ? Colors.Black : Colors.White);
            var pen = new Pen(new SolidColorBrush(tangentColour), 3.5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.PushClip(new RectangleGeometry(box));
            dc.DrawLine(pen, p.At(a - reach, y0 - m * reach), p.At(a + reach, y0 + m * reach));
            dc.Pop();
            var touch = p.At(a, y0);
            dc.DrawEllipse(new SolidColorBrush(tangentColour), new Pen(new SolidColorBrush(p.Back), 3 * U), touch, 8 * U, 8 * U);
            // The slope, beside the line on its upper side.
            var way = new Vector(1, -m * box.Height / (p.Plan.Y.Max - p.Plan.Y.Min) / (box.Width / (p.Plan.X.Max - p.Plan.X.Min)));
            way.Normalize();
            // Along the line a little, on the side away from the curve there (a curve that bends up lies above its
            // tangent, so the words go below it), far enough out that the whole tag clears the line.
            var words = s.Label ?? $"slope {Plots.Show(m)}";
            var size = Text(words, 26 * U, p.Ink, SemiBold, 700 * U, 1);
            var normal = new Vector(way.Y, -way.X);
            if (normal.Y > 0) normal = -normal;
            double along = 70 * U, perX = (p.Plan.X.Max - p.Plan.X.Min) / box.Width;
            double ax = a + way.X * along * perX, gap = curve.At(ax) - (y0 + m * (ax - a));
            if (double.IsFinite(gap) && gap > 0) normal = -normal;
            double clear = (size.Width / 2 + 8 * U) * Math.Abs(normal.X) + (size.Height / 2 + 3 * U) * Math.Abs(normal.Y) + 12 * U;
            PlotTag(dc, p, words, touch + way * along + normal * clear, Math.Clamp((g - 0.5) / 0.4, 0, 1), 26 * U, centred: true);
            return;
        }
        if (s.Area is [var from, var to] && item.Curve is { } under)
        {
            // Filled from left to right, between the curve and the x axis.
            double reached = from + (to - from) * g;
            double baseY = p.Y(Math.Clamp(0, p.Plan.Y.Min, p.Plan.Y.Max));
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(p.X(from), baseY), true, true);
                const int Steps = 160;
                for (int i = 0; i <= Steps; i++)
                {
                    double x = from + (reached - from) * i / Steps, y = under.At(x);
                    ctx.LineTo(new Point(p.X(x), Math.Clamp(p.Y(double.IsFinite(y) ? y : 0), box.Y, box.Bottom)), true, true);
                }
                ctx.LineTo(new Point(p.X(reached), baseY), true, true);
            }
            geo.Freeze();
            dc.PushClip(new RectangleGeometry(box));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x55, colour.R, colour.G, colour.B)), new Pen(brush, 2 * U), geo);
            dc.Pop();
            double mid = (from + to) / 2, high = under.At(mid);
            if (double.IsFinite(high))
                PlotTag(dc, p, s.Label ?? $"area ≈ {Plots.Show(under.Area(from, to))}", new Point(p.X(mid), (baseY + Math.Clamp(p.Y(high), box.Y, box.Bottom)) / 2),
                    Math.Clamp((g - 0.8) / 0.2, 0, 1), 26 * U, centred: true);
            return;
        }
        if (s.Segment is [[var x1, var y1], [var x2, var y2]])
        {
            var a1 = p.At(x1, y1);
            var b1 = p.At(x2, y2);
            var end = a1 + (b1 - a1) * g;
            var segColour = s.Color is { } own ? ColourOf(own, Accent) : Accent;
            var segBrush = new SolidColorBrush(segColour);
            var way = b1 - a1;
            if (way.Length < 1) return;
            way.Normalize();
            double head = 20 * U;
            var pen = new Pen(segBrush, 5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, a1, s.Arrow && g > 0.99 ? end - way * head * 0.8 : end);
            if (s.Arrow && g > 0.99) DrawHead(dc, segBrush, b1, way, head);
            if (!s.Arrow) { dc.DrawEllipse(segBrush, null, a1, 7 * U, 7 * U); if (g > 0.99) dc.DrawEllipse(segBrush, null, b1, 7 * U, 7 * U); }
            if (s.Label is { } label)
            {
                var normal = new Vector(way.Y, -way.X);
                if (normal.Y > 0) normal = -normal;
                PlotTag(dc, p, label, a1 + (b1 - a1) / 2 + normal * 30 * U, Math.Clamp((g - 0.6) / 0.4, 0, 1), 28 * U, centred: true);
            }
        }
    }

    // ------------------------------------------------------------------ number lines

    private static double LineY(PlotPaint p) => p.Box.Y + p.Box.Height * 0.62;

    private void DrawNumberLine(DrawingContext dc, PlotPaint p, double grown)
    {
        var box = p.Box;
        double y = LineY(p), mid = box.X + box.Width / 2;
        // The line grows out from the middle; arrows at both ends, as it goes on.
        dc.DrawLine(p.Base, new Point(mid - (mid - box.X + 30 * U) * grown, y), new Point(mid + (box.Right + 30 * U - mid) * grown, y));
        if (grown >= 0.99)
        {
            DrawHead(dc, p.Base.Brush, new Point(box.Right + 40 * U, y), new Vector(1, 0), 18 * U);
            DrawHead(dc, p.Base.Brush, new Point(box.X - 40 * U, y), new Vector(-1, 0), 18 * U);
        }
        dc.PushOpacity(grown);
        double lastRight = double.MinValue;
        foreach (double v in Plots.Ticks(p.Plan.X.Min, p.Plan.X.Max, p.Plan.XStep))
        {
            bool whole = Math.Abs(v - Math.Round(v)) < 1e-9;
            dc.DrawLine(p.Base, new Point(p.X(v), y - (whole ? 12 : 7) * U), new Point(p.X(v), y + (whole ? 12 : 7) * U));
            var t = Text(Plots.Show(v), 28 * U, p.Muted, Regular, 300 * U, 1);
            double x = p.X(v) - t.Width / 2;
            if (x < lastRight + 10 * U) continue;
            dc.DrawText(t, new Point(x, y + 20 * U));
            lastRight = x + t.Width;
        }
        dc.Pop();
    }

    private void DrawLineStep(DrawingContext dc, PlotPaint p, PlotItem item)
    {
        var s = item.Step;
        double g = p.Done(item), y = LineY(p);
        var colour = s.Color is { } own ? ColourOf(own, Accent) : Accent;
        var brush = new SolidColorBrush(colour);
        if (s.Point is [var v, ..])
        {
            var at = new Point(p.X(v), y);
            double r = 11 * U * Math.Min(1, g * 1.4) * (g < 0.7 ? 1 + 0.25 * Math.Sin(Math.PI * g / 0.7) : 1);
            dc.DrawEllipse(brush, new Pen(new SolidColorBrush(p.Back), 3 * U), at, r, r);
            // Above the point; to the side away from a jump that starts or lands there, so that its arc stays clear.
            var other = p.Plan.Items.Select(i => i.Step.Jump).OfType<List<double>>().Where(j => j.Count == 2)
                .SelectMany(j => Math.Abs(j[1] - v) < 1e-9 ? new[] { j[0] } : Math.Abs(j[0] - v) < 1e-9 ? new[] { j[1] } : Array.Empty<double>()).ToList();
            var words = s.Label ?? Plots.Show(v);
            double alpha = Math.Clamp((g - 0.4) / 0.4, 0, 1);
            if (other.Count == 0) PlotTag(dc, p, words, new Point(at.X, y - 46 * U), alpha, 28 * U, centred: true);
            else if (other[0] < v) PlotTag(dc, p, words, new Point(at.X + 18 * U, y - 40 * U), alpha, 28 * U);
            else PlotTag(dc, p, words, new Point(at.X - 18 * U - Text(words, 28 * U, p.Ink, SemiBold, 700 * U, 1).Width - 16 * U, y - 40 * U), alpha, 28 * U);
        }
        else if (s.Jump is [var from, var to])
        {
            // An arc over the line from one number to the other, drawn as it goes, the size of the jump above it.
            Point a = new(p.X(from), y - 6 * U), b = new(p.X(to), y - 6 * U);
            double height = Math.Min(p.Box.Height * 0.5, Math.Abs(b.X - a.X) * 0.45 + 30 * U);
            var c = new Point((a.X + b.X) / 2, y - height * 2);
            Point On(double u) => new((1 - u) * (1 - u) * a.X + 2 * (1 - u) * u * c.X + u * u * b.X, (1 - u) * (1 - u) * a.Y + 2 * (1 - u) * u * c.Y + u * u * b.Y);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(a, false, false);
                const int Steps = 40;
                // When done, the arc stops where the arrowhead starts.
                double stop = 1;
                if (g > 0.99) while (stop > 0.5 && (On(stop) - b).Length < 18 * U * 0.8) stop -= 0.005;
                for (int i = 1; i <= Steps; i++) ctx.LineTo(On(g * stop * i / Steps), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(brush, 4.5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, geo);
            if (g > 0.99) DrawHead(dc, brush, b, b - On(0.97), 18 * U);
            double size = to - from;
            PlotTag(dc, p, s.Label ?? (size > 0 ? "+" : "−") + Plots.Show(Math.Abs(size)), new Point((a.X + b.X) / 2, y - height - 26 * U), Math.Clamp((g - 0.5) / 0.4, 0, 1), 28 * U, centred: true);
        }
        else if (s.Interval is [var lo, var hi])
        {
            bool openLeft = s.Open is [true, _], openRight = s.Open is [_, true];
            double left = lo is { } l ? p.X(l) : p.Box.X - 30 * U, right = hi is { } h ? p.X(h) : p.Box.Right + 30 * U;
            double reached = left + (right - left) * g;
            var bar = new Pen(brush, 9 * U) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
            dc.DrawLine(bar, new Point(left, y), new Point(reached, y));
            if (hi is null && g > 0.99) DrawHead(dc, brush, new Point(right + 16 * U, y), new Vector(1, 0), 22 * U);
            if (lo is null && g > 0.99) DrawHead(dc, brush, new Point(left - 16 * U, y), new Vector(-1, 0), 22 * U);
            // Ends: filled when the number is in, hollow when it is left out.
            void End(double x, bool open)
            {
                dc.DrawEllipse(open ? new SolidColorBrush(p.Back) : brush, new Pen(brush, 4 * U), new Point(x, y), 11 * U, 11 * U);
            }
            if (lo is not null) End(left, openLeft);
            if (hi is not null && g > 0.99) End(right, openRight);
            string Words()
            {
                if (lo is { } a && hi is { } b) return $"{Plots.Show(a)} {(openLeft ? "<" : "≤")} x {(openRight ? "<" : "≤")} {Plots.Show(b)}";
                if (lo is { } only) return $"x {(openLeft ? ">" : "≥")} {Plots.Show(only)}";
                return $"x {(openRight ? "<" : "≤")} {Plots.Show(hi!.Value)}";
            }
            PlotTag(dc, p, s.Label ?? Words(), new Point(Math.Clamp((left + right) / 2, p.Box.X + 60 * U, p.Box.Right - 60 * U), y - 52 * U), Math.Clamp((g - 0.5) / 0.4, 0, 1), 28 * U, centred: true);
        }
    }
}
