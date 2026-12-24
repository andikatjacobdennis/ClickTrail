using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Paints what was drawn by hand (<see cref="DrawnFilm"/>), in the units of its paper: in a video, on the paper of the
/// video editor, and in the small pictures beside it, so a drawing looks the same everywhere.
/// </summary>
public static class DrawnPainter
{
    /// <summary>The shapes of a stroke, kept as long as the stroke is.</summary>
    private sealed class Shapes
    {
        /// <summary>The line as a line, when it is equally wide all along.</summary>
        public Geometry? Line { get; init; }
        /// <summary>The line as an area, when it is wider where the pen was pressed.</summary>
        public Geometry? Area { get; init; }
        public Geometry? Fill { get; init; }
    }

    private static readonly ConditionalWeakTable<DrawnStroke, Shapes> Known = new();
    private static readonly ConditionalWeakTable<DrawnFrame, Dictionary<uint, Drawing>> Whole = new();

    /// <summary>A whole drawing, ready to be put anywhere.</summary>
    /// <param name="ink">The colour of the lines that have none of their own.</param>
    public static Drawing Of(DrawnFrame frame, Color ink)
    {
        var made = Whole.GetValue(frame, static _ => new());
        uint key = (uint)(ink.A << 24 | ink.R << 16 | ink.G << 8 | ink.B);
        lock (made)
        {
            if (made.TryGetValue(key, out var kept)) return kept;
            if (made.Count > 8) made.Clear();                                             // its colour is moving to another one
            var group = new DrawingGroup();
            using (var dc = group.Open()) foreach (var s in frame.Strokes ?? new()) Paint(dc, s, ink);
            group.Freeze();
            return made[key] = group;
        }
    }

    /// <summary>A drawing in one colour, to draw another against: its lines, and what they enclose only as a breath of colour.</summary>
    public static Drawing Faint(DrawnFrame frame, Color tint)
    {
        var made = Faints.GetValue(frame, static _ => new());
        uint key = (uint)(tint.A << 24 | tint.R << 16 | tint.G << 8 | tint.B);
        lock (made)
        {
            if (made.TryGetValue(key, out var kept)) return kept;
            if (made.Count > 8) made.Clear();
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                foreach (var s in frame.Strokes ?? new())
                    if (s.Fill is not (null or "none")) dc.DrawGeometry(Brush(Color.FromArgb((byte)(tint.A / 5), tint.R, tint.G, tint.B)), null, FillOf(s.Ways()));
                foreach (var s in frame.Strokes ?? new())
                    if (!s.IsPatch) Paint(dc, s with { Color = $"#{tint.A:X2}{tint.R:X2}{tint.G:X2}{tint.B:X2}", Fill = null }, tint);
            }
            group.Freeze();
            return made[key] = group;
        }
    }

    private static readonly ConditionalWeakTable<DrawnFrame, Dictionary<uint, Drawing>> Faints = new();

    /// <summary>One stroke: what is inside it, then its line.</summary>
    public static void Paint(DrawingContext dc, DrawnStroke s, Color ink)
    {
        var shapes = Known.GetValue(s, static x => new Shapes
        {
            Line = x.IsPatch || x.Width <= 0 || Pressed(x) ? null : LineOf(x.Ways()),
            Area = x.IsPatch || x.Width <= 0 || !Pressed(x) ? null : AreaOf(x.Ways(), x.Width),
            Fill = x.Fill is null or "none" ? null : FillOf(x.Ways()),
        });
        if (shapes.Fill is { } fill) dc.DrawGeometry(Brush(ColourOf(s.Fill, ink)), null, fill);
        if (shapes.Line is { } line) dc.DrawGeometry(null, PenOf(ColourOf(s.Color, ink), s.Width), line);
        if (shapes.Area is { } area) dc.DrawGeometry(Brush(ColourOf(s.Color, ink)), null, area);
    }

    /// <summary>A drawing as far as a hand has drawn it: line after line, each patch of colour once its turn has come.</summary>
    /// <param name="share">0 for an empty paper, 1 for the whole drawing.</param>
    public static void PaintPart(DrawingContext dc, DrawnFrame frame, Color ink, double share, double paper)
    {
        var strokes = frame.Strokes ?? new();
        // The pen needs a moment from one line to the next, and a patch of colour a moment of its own.
        double lift = paper * 0.03;
        var takes = strokes.Select(s => lift + (s.IsPatch ? lift * 2 : s.Ways().Sum(w => DrawnLines.Length(w.Points, w.Closed)))).ToList();
        double at = takes.Sum() * Math.Clamp(share, 0, 1);
        for (int i = 0; i < strokes.Count && at > 0; at -= takes[i++])
        {
            var s = strokes[i];
            if (at >= takes[i]) { Paint(dc, s, ink); continue; }
            double drawn = at - lift;
            if (drawn <= 0) return;
            if (s.IsPatch)
            {
                dc.PushOpacity(Math.Clamp(drawn / (takes[i] - lift), 0, 1));
                Paint(dc, s, ink);
                dc.Pop();
                return;
            }
            var part = new List<PenRun>();
            foreach (var way in s.Ways())
            {
                double length = DrawnLines.Length(way.Points, way.Closed);
                if (drawn >= length) { part.Add(way); drawn -= length; continue; }
                part.Add(new PenRun(Cut(way, drawn), false));
                break;
            }
            var colour = ColourOf(s.Color, ink);
            if (Pressed(s)) dc.DrawGeometry(Brush(colour), null, AreaOf(part, s.Width)); else dc.DrawGeometry(null, PenOf(colour, s.Width), LineOf(part));
            return;
        }
    }

    /// <summary>The first part of a way, so long.</summary>
    private static List<PenPoint> Cut(PenRun run, double length)
    {
        var way = run.Closed && run.Points.Count > 0 ? run.Points.Append(run.Points[0]).ToList() : run.Points;
        var made = new List<PenPoint> { way[0] };
        for (int i = 1; i < way.Count && length > 0; i++)
        {
            double step = DrawnLines.Far(way[i - 1], way[i]), t = step <= 0 ? 1 : Math.Min(1, length / step);
            made.Add(new PenPoint(way[i - 1].X + (way[i].X - way[i - 1].X) * t, way[i - 1].Y + (way[i].Y - way[i - 1].Y) * t, way[i - 1].Press + (way[i].Press - way[i - 1].Press) * t));
            length -= step;
        }
        return made;
    }

    // ------------------------------------------------------------------ colours and pens

    private static Color ColourOf(string? value, Color usual) => Colour.Parse(value) is { } c ? Color.FromArgb(c.A, c.R, c.G, c.B) : usual;

    private static SolidColorBrush Brush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private static Pen PenOf(Color c, double width)
    {
        var pen = new Pen(Brush(c), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    // ------------------------------------------------------------------ shapes

    private static bool Pressed(DrawnStroke s) => s.Ways().Any(w => w.Points.Any(p => Math.Abs(p.Press - 1) > 0.005));

    private static Geometry LineOf(IEnumerable<PenRun> ways)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
            foreach (var way in ways)
            {
                if (way.Points.Count == 0) continue;
                var first = At(way.Points[0]);
                g.BeginFigure(first, false, way.Closed && way.Points.Count > 2);
                // The pen only touched the paper: a line to where it is, so its round ends make a dot.
                if (way.Points.Count == 1) g.LineTo(new Point(first.X + 0.01, first.Y), true, true);
                else g.PolyLineTo(way.Points.Skip(1).Select(At).ToList(), true, true);
            }
        shape.Freeze();
        return shape;
    }

    private static Geometry FillOf(IEnumerable<PenRun> ways)
    {
        var shape = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var g = shape.Open())
            foreach (var way in ways)
            {
                if (way.Points.Count < 3) continue;
                g.BeginFigure(At(way.Points[0]), true, true);
                g.PolyLineTo(way.Points.Skip(1).Select(At).ToList(), false, false);
            }
        shape.Freeze();
        return shape;
    }

    /// <summary>
    /// A line that is wider in one place than in another: a round spot wherever the way bends or ends, and between two
    /// points what their spots sweep over. All of it goes round the same way, so where parts lie on each other nothing shows.
    /// </summary>
    private static Geometry AreaOf(IEnumerable<PenRun> ways, double width)
    {
        var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var g = shape.Open())
            foreach (var way in ways)
            {
                var p = way.Closed && way.Points.Count > 2 ? way.Points.Append(way.Points[0]).ToList() : way.Points;
                double R(int i) => Math.Max(0.05, p[i].Press * width / 2);
                // Where the spots at its two ends differ in size, the line touches both a little further back or forth.
                double Lean(int i) => Math.Clamp((R(i - 1) - R(i)) / Math.Max(1e-6, (At(p[i]) - At(p[i - 1])).Length), -0.95, 0.95);
                for (int i = 0; i < p.Count; i++)
                {
                    bool end = i == 0 || i == p.Count - 1;
                    if (!end)
                    {
                        Vector a = At(p[i]) - At(p[i - 1]), b = At(p[i + 1]) - At(p[i]);
                        double turn = Math.Abs(Vector.AngleBetween(a, b)) * Math.PI / 180;
                        end = R(i) * (1 - Math.Cos(turn / 2)) > 0.03 || R(i) * Math.Abs(Lean(i) - Lean(i + 1)) > 0.02;
                    }
                    if (end) Spot(g, At(p[i]), R(i));
                    if (i == 0) continue;
                    Point from = At(p[i - 1]), to = At(p[i]);
                    var along = to - from;
                    if (along.Length < 1e-6) continue;
                    along.Normalize();
                    double lean = Lean(i), up = Math.Sqrt(1 - lean * lean);
                    Vector side = new(-along.Y, along.X), left = side * up + along * lean, right = -side * up + along * lean;
                    g.BeginFigure(from + left * R(i - 1), true, true);
                    g.PolyLineTo(new[] { to + left * R(i), to + right * R(i), from + right * R(i - 1) }, false, false);
                }
            }
        shape.Freeze();
        return shape;
    }

    private static void Spot(StreamGeometryContext g, Point at, double r)
    {
        var size = new Size(r, r);
        g.BeginFigure(new Point(at.X - r, at.Y), true, true);
        g.ArcTo(new Point(at.X + r, at.Y), size, 0, false, SweepDirection.Counterclockwise, false, false);
        g.ArcTo(new Point(at.X - r, at.Y), size, 0, false, SweepDirection.Counterclockwise, false, false);
    }

    private static Point At(PenPoint p) => new(p.X, p.Y);
}
