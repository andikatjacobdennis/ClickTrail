using System.Windows;
using System.Windows.Media;

namespace ClickTrail.Windows;

/// <summary>
/// The hand-drawn look: something is drawn as usual into a recording, then every shape in the recording is drawn
/// again by hand. A filled shape gets a light wash of its colour, pencil strokes across it at a slant, and a wobbly
/// outline drawn twice; a line is drawn twice, a little wobbly. Text and pictures are kept as they are. The wobble
/// depends only on where a point is on the screen, so lines that stay still stay still, and a bar that grows does not
/// flicker as it grows.
/// </summary>
public sealed partial class CompositionRenderer
{
    private void DrawSketched(DrawingContext dc, Action<DrawingContext> draw)
    {
        var recorded = new DrawingGroup();
        using (var into = recorded.Open()) draw(into);
        Sketch(dc, recorded);
    }

    private void Sketch(DrawingContext dc, Drawing d)
    {
        switch (d)
        {
            case DrawingGroup g:
            {
                int pushed = 0;
                if (g.Transform is { } t && !t.Value.IsIdentity) { dc.PushTransform(t); pushed++; }
                if (g.ClipGeometry is { } clip) { dc.PushClip(clip); pushed++; }
                if (g.Opacity < 1) { dc.PushOpacity(g.Opacity); pushed++; }
                if (g.OpacityMask is { } mask) { dc.PushOpacityMask(mask); pushed++; }
                foreach (var child in g.Children) Sketch(dc, child);
                for (int k = 0; k < pushed; k++) dc.Pop();
                break;
            }
            case GeometryDrawing shape when shape.Geometry is { } geometry:
                SketchShape(dc, geometry, shape.Brush, shape.Pen);
                break;
            default:
                dc.DrawDrawing(d);
                break;
        }
    }

    private static Color ColourOfBrush(Brush brush) => brush switch
    {
        SolidColorBrush solid => solid.Color,
        GradientBrush { GradientStops.Count: > 0 } gradient => gradient.GradientStops[gradient.GradientStops.Count / 2].Color,
        _ => Colors.Gray,
    };

    private void SketchShape(DrawingContext dc, Geometry geometry, Brush? brush, Pen? pen)
    {
        var bounds = geometry.Bounds;
        if (bounds.IsEmpty) return;
        var figures = Figures(geometry);
        if (brush is not null)
        {
            var colour = ColourOfBrush(brush);
            // Thin slivers (gaps between bars, ticks) are too small to shade, and grey, dark or white panels (a call-out
            // behind its words, the floor of a 3D chart) are not data: kept as they are, so their words stay readable.
            bool grey = Math.Max(colour.R, Math.Max(colour.G, colour.B)) - Math.Min(colour.R, Math.Min(colour.G, colour.B)) < 26;
            if (bounds.Width < 5 * U || bounds.Height < 5 * U || colour.A < 40 || grey)
            {
                dc.DrawGeometry(brush, pen, geometry);
                return;
            }
            // A small shape (a dot on a line) is filled whole: pencil strokes would not show in it.
            bool small = Math.Min(bounds.Width, bounds.Height) < 18 * U;
            dc.DrawGeometry(small ? brush : Frozen(new SolidColorBrush(Color.FromArgb((byte)(colour.A * 0.28), colour.R, colour.G, colour.B))), null, geometry);
            // Pencil strokes across it, at a slant, on a grid fixed to the screen so they stay put as it grows.
            dc.PushClip(small ? Geometry.Empty : geometry);
            var stroke = FrozenPen(new Pen(Frozen(new SolidColorBrush(colour)), 2.6 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            double gap = 11 * U, h = bounds.Height + 2 * U;
            for (double c = Math.Floor((bounds.Left - h) / gap) * gap; c < bounds.Right + gap; c += gap)
            {
                var a = new Point(c, bounds.Bottom + U);
                var b = new Point(c + h, bounds.Top - U);
                DrawRough(dc, new List<Point> { a, b }, false, stroke, 1.1 * U, 0);
            }
            dc.Pop();
            var edge = pen is { Brush: { } penBrush } ? ColourOfBrush(penBrush) : Mix(colour, Colors.Black, 0.35);
            var outline = FrozenPen(new Pen(Frozen(new SolidColorBrush(edge)), 1.7 * U) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            var again = FrozenPen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb((byte)(edge.A * 0.55), edge.R, edge.G, edge.B))), 1.2 * U) { LineJoin = PenLineJoin.Round });
            foreach (var (points, closed) in figures)
            {
                DrawRough(dc, points, closed, outline, 1.8 * U, 0);
                DrawRough(dc, points, closed, again, 2.2 * U, 1);
            }
            return;
        }
        if (pen is { Brush: { } lineBrush })
        {
            var colour = ColourOfBrush(lineBrush);
            var first = FrozenPen(new Pen(lineBrush, Math.Max(1.4 * U, pen.Thickness * 0.9)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, DashStyle = pen.DashStyle });
            var second = FrozenPen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb((byte)(colour.A * 0.5), colour.R, colour.G, colour.B))), Math.Max(1 * U, pen.Thickness * 0.55)) { LineJoin = PenLineJoin.Round, DashStyle = pen.DashStyle });
            foreach (var (points, closed) in figures)
            {
                DrawRough(dc, points, closed, first, 1.9 * U, 0);
                DrawRough(dc, points, closed, second, 2.4 * U, 1);
            }
        }
    }

    /// <summary>
    /// A geometry's outlines as lines of points (curves broken into short straight pieces). Each figure is broken up on
    /// its own and as if filled: a line drawn without a fill would otherwise be left out.
    /// </summary>
    private static List<(List<Point> Points, bool Closed)> Figures(Geometry geometry)
    {
        var list = new List<(List<Point>, bool)>();
        var whole = PathGeometry.CreateFromGeometry(geometry);
        foreach (var figure in whole.Figures)
        {
            var copy = figure.Clone();
            copy.IsFilled = true;
            var one = new PathGeometry(new[] { copy }) { Transform = whole.Transform };
            foreach (var flat in one.GetFlattenedPathGeometry(0.5, ToleranceType.Absolute).Figures)
            {
                var points = new List<Point> { flat.StartPoint };
                foreach (var segment in flat.Segments)
                    switch (segment)
                    {
                        case LineSegment line: points.Add(line.Point); break;
                        case PolyLineSegment poly: points.AddRange(poly.Points); break;
                    }
                if (points.Count > 1) list.Add((points, figure.IsClosed));
            }
        }
        return list;
    }

    /// <summary>
    /// A line through the points, drawn by hand: points every few pixels along it, each moved a little to one side by a
    /// smooth wave that depends only on where it is (a second pass uses another wave).
    /// </summary>
    private void DrawRough(DrawingContext dc, List<Point> points, bool closed, Pen pen, double amount, int pass)
    {
        var path = closed ? points.Append(points[0]).ToList() : points;
        var rough = new List<Point>();
        double step = 9 * U;
        for (int k = 0; k + 1 < path.Count; k++)
        {
            var a = path[k]; var b = path[k + 1];
            var along = b - a;
            double length = along.Length;
            if (length < 1e-6) continue;
            var side = new Vector(-along.Y / length, along.X / length);
            int pieces = Math.Max(1, (int)Math.Ceiling(length / step));
            for (int i = k == 0 ? 0 : 1; i <= pieces; i++)
            {
                var p = a + along * ((double)i / pieces);
                double ox = p.X / U + pass * 37, oy = p.Y / U + pass * 11;
                double wave = Math.Sin(ox * 0.071 + oy * 0.113) * 0.55 + Math.Sin(ox * 0.029 - oy * 0.047 + 1.3) * 0.45;
                rough.Add(p + side * wave * amount);
            }
        }
        if (rough.Count < 2) return;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(rough[0], false, false);
            ctx.PolyLineTo(rough.Skip(1).ToList(), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }
}
