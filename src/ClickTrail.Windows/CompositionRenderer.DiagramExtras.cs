using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Database tables and crow's feet, the line pictures of architecture diagrams, and data on the move: dots that run
/// along the arrows carrying their words.
/// </summary>
public sealed partial class CompositionRenderer
{
    private const double IconSide = 64;

    /// <summary>Room round a zone's boxes, the band at its top for its title, and a provided interface's ball.</summary>
    private const double ZonePad = 26, ZoneTab = 44, Ball = 30, FolderTab = 18;

    /// <summary>How wide a zone must be for its title.</summary>
    private double ZoneTitleWidth(string path, double U) => Text(path[(path.LastIndexOf('/') + 1)..], 24 * U, CardText, Bold, _width * 0.5, 1).Width + 34 * U;

    /// <summary>The first part of a shape's outline, <paramref name="progress"/> of the way round (for dashed lines the pen draws).</summary>
    private static (Geometry Line, Point Tip) Partial(Geometry shape, double progress)
    {
        var flat = shape.GetFlattenedPathGeometry(0.2, ToleranceType.Absolute);
        var points = new List<Point>();
        foreach (var figure in flat.Figures)
        {
            points.Add(figure.StartPoint);
            foreach (var segment in figure.Segments)
                if (segment is PolyLineSegment poly) points.AddRange(poly.Points);
                else if (segment is LineSegment one) points.Add(one.Point);
            if (figure.IsClosed) points.Add(figure.StartPoint);
            break;
        }
        var g = new StreamGeometry();
        if (points.Count < 2) return (g, points.FirstOrDefault());
        double total = 0;
        for (int i = 1; i < points.Count; i++) total += (points[i] - points[i - 1]).Length;
        double want = total * Math.Clamp(progress, 0, 1), done = 0;
        var tip = points[0];
        using (var c = g.Open())
        {
            c.BeginFigure(points[0], false, false);
            for (int i = 1; i < points.Count; i++)
            {
                double length = (points[i] - points[i - 1]).Length;
                if (done + length >= want)
                {
                    tip = points[i - 1] + (points[i] - points[i - 1]) * (length > 0 ? (want - done) / length : 0);
                    c.LineTo(tip, true, false);
                    break;
                }
                c.LineTo(points[i], true, false);
                tip = points[i];
                done += length;
            }
        }
        return (g, tip);
    }

    /// <summary>A folder: its tab at the top left, then its body.</summary>
    private static Geometry Folder(Rect box, double tabW, double tabH)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(box.X, box.Y + tabH), true, true);
            c.LineTo(new Point(box.X, box.Y), true, true);
            c.LineTo(new Point(box.X + tabW, box.Y), true, true);
            c.LineTo(new Point(box.X + tabW, box.Y + tabH), true, true);
            c.LineTo(new Point(box.Right, box.Y + tabH), true, true);
            c.LineTo(box.BottomRight, true, true);
            c.LineTo(box.BottomLeft, true, true);
        }
        return g;
    }

    /// <summary>
    /// The zones round boxes, outer ones first: a dashed boundary with its title on a tab in its top-left corner, or a
    /// package (a folder, its name on the tab). Each comes just before its first box, the pen tracing it.
    /// </summary>
    private void DrawZones(DrawingContext dc, IReadOnlyList<ZoneBox> zones, Dictionary<string, DiagramZone> styles, IReadOnlyList<DiagramNode> nodes,
        Func<int, double> nodeAt, bool pen, double local, double U, double notBefore = 0)
    {
        if (zones.Count == 0) return;
        bool light = Luminance(ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B))) > 0.5;
        var palette = light
            ? new[] { Color.FromRgb(0x25, 0x63, 0xEB), Color.FromRgb(0x05, 0x96, 0x69), Color.FromRgb(0xDB, 0x27, 0x77), Color.FromRgb(0x7C, 0x3A, 0xED) }
            : new[] { Color.FromRgb(0x60, 0xA5, 0xFA), Color.FromRgb(0x34, 0xD3, 0x99), Color.FromRgb(0xF4, 0x72, 0xB6), Color.FromRgb(0xA7, 0x8B, 0xFA) };
        foreach (var z in zones)
        {
            var members = Enumerable.Range(0, nodes.Count).Where(i =>
            {
                var p = Diagrams.ZonePath(nodes[i].Zone);
                return p == z.Path || p.StartsWith(z.Path + "/", StringComparison.Ordinal);
            }).ToList();
            double start = Math.Max(notBefore, members.Count == 0 ? 0 : Math.Max(0, members.Min(nodeAt) - 0.35));
            double t = Math.Clamp((local - start) / (pen ? 0.7 : 0.4), 0, 1);
            if (t <= 0) continue;
            styles.TryGetValue(z.Title, out var style);
            var colour = ColourOf(style?.Color, palette[(z.Depth - 1) % palette.Length]);
            var box = new Rect(z.X, z.Y, z.W, z.H);
            var title = Text(z.Title, 24 * U, light ? new SolidColorBrush(Mix(colour, Colors.Black, 0.45)) : CardText, Bold, _width * 0.5, 1);
            double tabW = Math.Min(box.Width, title.Width + 28 * U), tabH = ZoneTab * U;
            bool package = style?.Kind == ZoneKind.Package;
            var shape = package ? Folder(box, tabW, tabH) : new RectangleGeometry(box, 14 * U, 14 * U);
            double filled = pen ? VideoPlan.Ease(t) : t;
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)((light ? 0x16 : 0x12) * filled), colour.R, colour.G, colour.B)), null, shape);
            // The title's tab: in the corner of a zone, or the folder's own tab.
            var tab = package ? new RectangleGeometry(new Rect(box.X, box.Y, tabW, tabH)) : (Geometry)new RectangleGeometry(new Rect(box.X, box.Y, tabW, tabH), 14 * U, 14 * U);
            dc.PushClip(shape);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(0x40 * filled), colour.R, colour.G, colour.B)), null, tab);
            dc.Pop();
            var stroke = new Pen(new SolidColorBrush(colour), 2.2 * U)
            {
                DashStyle = package ? DashStyles.Solid : new DashStyle(new double[] { 4, 3 }, 0), LineJoin = PenLineJoin.Round,
            };
            if (pen && t < 1)
            {
                var (part, tip) = Partial(shape, VideoPlan.Ease(t));
                dc.DrawGeometry(null, stroke, part);
                dc.DrawEllipse(stroke.Brush, null, tip, 4 * U, 4 * U);
            }
            else dc.DrawGeometry(null, stroke, shape);
            Reveal(dc, title, new Point(box.X + 14 * U, box.Y + (tabH - title.Height) / 2), pen ? Math.Clamp(t * 1.6 - 0.4, 0, 1) : 1);
        }
    }

    /// <summary>The component mark: a small box with two tabs on its left side, in a component's top-right corner.</summary>
    private static void ComponentMark(DrawingContext dc, Rect box, Color colour, double U, double show)
    {
        if (show <= 0) return;
        dc.PushOpacity(Math.Clamp(show, 0, 1));
        var pen = new Pen(new SolidColorBrush(colour), 1.8 * U);
        var body = new Rect(box.Right - 32 * U, box.Y + 12 * U, 20 * U, 24 * U);
        dc.DrawRectangle(null, pen, body);
        dc.DrawRectangle(new SolidColorBrush(NodeBack), pen, new Rect(body.X - 5 * U, body.Y + 4.5 * U, 10 * U, 5 * U));
        dc.DrawRectangle(new SolidColorBrush(NodeBack), pen, new Rect(body.X - 5 * U, body.Y + 14.5 * U, 10 * U, 5 * U));
        dc.Pop();
    }

    /// <summary>A provided interface's ball in the middle of its box, its name above and to the right.</summary>
    private static Rect BallOf(Rect box, double U) => new(box.X + box.Width / 2 - Ball * U / 2, box.Y + box.Height / 2 - Ball * U / 2, Ball * U, Ball * U);

    /// <summary>
    /// A required interface's socket: half a ring round the ball, open towards it, on the side the line comes from.
    /// <paramref name="towards"/> points from the line into the ball.
    /// </summary>
    private static void Socket(DrawingContext dc, Point ball, Vector towards, Brush brush, double U, double grow)
    {
        if (grow <= 0) return;
        double r = Ball * U / 2 + 8 * U, a0 = Math.Atan2(-towards.Y, -towards.X);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            double from = a0 - Math.PI / 2 * grow, to = a0 + Math.PI / 2 * grow;
            c.BeginFigure(ball + new Vector(Math.Cos(from), Math.Sin(from)) * r, false, false);
            c.ArcTo(ball + new Vector(Math.Cos(to), Math.Sin(to)) * r, new Size(r, r), 0, grow > 1, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen(brush, 2.4 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
    }

    /// <summary>A port: a small square where a component's line to an interface leaves it.</summary>
    private static void Port(DrawingContext dc, Point at, Color colour, double U) =>
        dc.DrawRectangle(new SolidColorBrush(NodeBack), new Pen(new SolidColorBrush(colour), 2 * U), new Rect(at.X - 6 * U, at.Y - 6 * U, 12 * U, 12 * U));

    /// <summary>A table's size: its name in a band, then a row for each column (key, name, type).</summary>
    private (double W, double H) TableSize(DiagramNode n, double U)
    {
        var title = Text(n.Title, 26 * U, Brushes.Black, Bold, _width * 0.3, 1);
        var columns = n.Lines.Select(Diagrams.Column).ToList();
        double nameW = columns.Select(c => Text(c.Name, 21 * U, Brushes.White, Code, _width * 0.3, 1).Width).DefaultIfEmpty(0).Max();
        double typeW = columns.Select(c => Text(c.Type, 21 * U, Brushes.White, Code, _width * 0.3, 1).Width).DefaultIfEmpty(0).Max();
        double badge = columns.Any(c => c.Key is not null) ? 44 * U : 0;
        double w = Math.Max(Math.Max(190 * U, title.Width + 44 * U), 16 * U + badge + nameW + 26 * U + typeW + 16 * U);
        double h = title.Height + 20 * U + columns.Count * 32 * U + (columns.Count > 0 ? 12 * U : 0);
        return (w, h);
    }

    /// <summary>
    /// A table: its name in a coloured band, and its columns, each with its key (PK, FK) in a badge, its name and its
    /// type. With the pen: the outline traced, the band filled, then each row written in.
    /// </summary>
    private void DrawTable(DrawingContext dc, DiagramNode n, Rect box, Color colour, bool pen, double outline, double words, double U, double tint)
    {
        double filled = pen ? VideoPlan.Ease(outline) : 1;
        var title = Text(n.Title, 26 * U, new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)), Bold, box.Width - 20 * U, 1);
        double band = title.Height + 20 * U;
        var shape = new RectangleGeometry(box, 10 * U, 10 * U);
        var shadow = box;
        shadow.Offset(0, 6 * U);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(0x55 * filled), 0, 0, 0)), null, shadow, 10 * U, 10 * U);
        var back = Mix(NodeBack, colour, 0.2 * tint);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(255 * filled), back.R, back.G, back.B)), null, shape);
        // The band: the top of the table, its corners rounded like the table's.
        dc.PushClip(shape);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(255 * filled), colour.R, colour.G, colour.B)), null, new Rect(box.X, box.Y, box.Width, band));
        dc.Pop();
        if (pen) Trace(dc, shape, new SolidColorBrush(colour), 2.5 * U, outline);
        else dc.DrawGeometry(null, new Pen(new SolidColorBrush(colour), 2.5 * U), shape);

        var columns = n.Lines.Select(Diagrams.Column).ToList();
        int lines = 1 + columns.Count, written = 0;
        double Share() => pen ? Math.Clamp(words * lines - written++, 0, 1) : 1;
        Reveal(dc, title, new Point(box.X + (box.Width - title.Width) / 2, box.Y + 10 * U), Share());
        bool badges = columns.Any(c => c.Key is not null);
        double y = box.Y + band + 6 * U;
        var muted = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
        for (int i = 0; i < columns.Count; i++)
        {
            var (name, type, key) = columns[i];
            double share = Share();
            if (i > 0)
            {
                dc.PushOpacity(Math.Min(1, share * 3));
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0x40, colour.R, colour.G, colour.B)), 1 * U), new Point(box.X + 10 * U, y), new Point(box.Right - 10 * U, y));
                dc.Pop();
            }
            double x = box.X + 16 * U;
            if (key is not null && share > 0)
            {
                // The key in a badge: primary in the accent, foreign in blue, unique in violet.
                var chip = key switch { "PK" => colour, "FK" => NodeInterface, _ => NodeAbstract };
                var k = Text(key, 15 * U, new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)), Bold, 60 * U, 1);
                var r = new Rect(x, y + 16 * U - k.Height / 2 - 2 * U, k.Width + 10 * U, k.Height + 4 * U);
                dc.PushOpacity(Math.Min(1, share * 2));
                dc.DrawRoundedRectangle(new SolidColorBrush(chip), null, r, 5 * U, 5 * U);
                dc.DrawText(k, new Point(r.X + 5 * U, r.Y + 2 * U));
                dc.Pop();
            }
            if (badges) x += 44 * U;
            var nameText = Text(name, 21 * U, new SolidColorBrush(CodeText), key == "PK" ? new Typeface(Mono, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal) : Code, box.Width, 1);
            if (key == "PK") nameText.SetTextDecorations(TextDecorations.Underline);
            Reveal(dc, nameText, new Point(x, y + 16 * U - nameText.Height / 2), share);
            var typeText = Text(type, 21 * U, muted, Code, box.Width, 1);
            Reveal(dc, typeText, new Point(box.Right - 16 * U - typeText.Width, y + 16 * U - typeText.Height / 2), share);
            y += 32 * U;
        }
    }

    /// <summary>
    /// A crow's foot at the end of a relationship: two bars for exactly one, a bar and a ring for none or one, the foot
    /// and a bar for one or many, the foot and a ring for none or many. <paramref name="inward"/> points into the table.
    /// </summary>
    private void CrowsFoot(DrawingContext dc, Point end, Vector inward, string? multiplicity, Brush brush, Brush back, double U)
    {
        if (multiplicity is null) return;
        var o = -inward;
        var side = new Vector(-o.Y, o.X);
        var pen = new Pen(brush, 2.2 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        void Bar(double d) => dc.DrawLine(pen, end + o * d + side * 10 * U, end + o * d - side * 10 * U);
        void Ring(double d) => dc.DrawEllipse(back, pen, end + o * d, 7 * U, 7 * U);
        void Foot(double d)
        {
            var apex = end + o * d;
            dc.DrawLine(pen, apex, end + side * 11 * U);
            dc.DrawLine(pen, apex, end - side * 11 * U);
        }
        switch (multiplicity)
        {
            case "1": Bar(10 * U); Bar(18 * U); break;
            case "0..1": Bar(10 * U); Ring(27 * U); break;
            case "1..*": Foot(18 * U); Bar(26 * U); break;
            case "0..*": Foot(18 * U); Ring(31 * U); break;
        }
    }

    /// <summary>A line picture in a square: a person, a browser, a phone, a server, a service, a function, a database, a
    /// queue, a cache, storage, a cloud, a load balancer or a gateway. Drawn with round ends, as one stroke weight.</summary>
    private static Geometry IconGeometry(string icon, Rect r)
    {
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        void Path(string data) => g.Children.Add(Geometry.Parse(data));
        void Circle(double x, double y, double radius) => g.Children.Add(new EllipseGeometry(new Point(x, y), radius, radius));
        void Box(double x0, double y0, double x1, double y1, double round) => g.Children.Add(new RectangleGeometry(new Rect(x0, y0, x1 - x0, y1 - y0), round, round));
        switch (icon)
        {
            case "user": Circle(0.5, 0.3, 0.16); Path("M 0.16 0.92 Q 0.16 0.56 0.5 0.56 Q 0.84 0.56 0.84 0.92 Z"); break;
            case "browser": Box(0.08, 0.16, 0.92, 0.84, 0.06); Path("M 0.08 0.32 L 0.92 0.32"); Circle(0.16, 0.24, 0.02); Circle(0.23, 0.24, 0.02); Circle(0.3, 0.24, 0.02); break;
            case "phone": Box(0.3, 0.06, 0.7, 0.94, 0.07); Path("M 0.44 0.82 L 0.56 0.82"); break;
            case "server": Box(0.12, 0.14, 0.88, 0.46, 0.05); Box(0.12, 0.54, 0.88, 0.86, 0.05); Circle(0.24, 0.3, 0.03); Circle(0.24, 0.7, 0.03); Path("M 0.5 0.3 L 0.76 0.3 M 0.5 0.7 L 0.76 0.7"); break;
            case "service": Path("M 0.5 0.1 L 0.85 0.3 L 0.85 0.7 L 0.5 0.9 L 0.15 0.7 L 0.15 0.3 Z"); Circle(0.5, 0.5, 0.14); break;
            case "function": Box(0.12, 0.12, 0.88, 0.88, 0.12); Path("M 0.34 0.24 L 0.42 0.24 L 0.66 0.78 M 0.52 0.48 L 0.34 0.78"); break;
            case "database": Path("M 0.16 0.22 A 0.34 0.1 0 1 0 0.84 0.22 A 0.34 0.1 0 1 0 0.16 0.22 Z M 0.16 0.22 L 0.16 0.78 A 0.34 0.1 0 0 0 0.84 0.78 L 0.84 0.22 M 0.16 0.5 A 0.34 0.1 0 0 0 0.84 0.5"); break;
            case "queue": Box(0.08, 0.3, 0.92, 0.7, 0.04); Path("M 0.3 0.3 L 0.3 0.7 M 0.5 0.3 L 0.5 0.7 M 0.7 0.3 L 0.7 0.7"); break;
            case "cache": Circle(0.5, 0.5, 0.4); Path("M 0.56 0.2 L 0.38 0.54 L 0.54 0.54 L 0.44 0.82"); break;
            case "storage": Path("M 0.16 0.24 L 0.26 0.86 L 0.74 0.86 L 0.84 0.24 M 0.16 0.24 A 0.34 0.08 0 1 0 0.84 0.24 A 0.34 0.08 0 1 0 0.16 0.24 Z"); break;
            case "cloud": Path("M 0.24 0.74 A 0.15 0.15 0 0 1 0.26 0.45 A 0.22 0.22 0 0 1 0.68 0.38 A 0.18 0.18 0 0 1 0.78 0.74 Z"); break;
            case "balancer": Circle(0.2, 0.5, 0.1); Path("M 0.3 0.5 L 0.76 0.2 M 0.3 0.5 L 0.76 0.5 M 0.3 0.5 L 0.76 0.8"); Circle(0.82, 0.2, 0.06); Circle(0.82, 0.5, 0.06); Circle(0.82, 0.8, 0.06); break;
            case "gateway": Path("M 0.2 0.88 L 0.2 0.42 A 0.3 0.3 0 0 1 0.8 0.42 L 0.8 0.88 M 0.06 0.66 L 0.94 0.66 M 0.84 0.57 L 0.94 0.66 L 0.84 0.75"); break;
        }
        var t = new TransformGroup();
        t.Children.Add(new ScaleTransform(r.Width, r.Height));
        t.Children.Add(new TranslateTransform(r.X, r.Y));
        g.Transform = t;
        return g;
    }

    /// <summary>The picture of a box with one, above its name.</summary>
    private void DrawIcon(DrawingContext dc, string icon, Rect square, Color colour, double show, double U)
    {
        if (show <= 0) return;
        dc.PushOpacity(Math.Clamp(show, 0, 1));
        var pen = new Pen(new SolidColorBrush(colour), 3.2 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, pen, IconGeometry(icon, square));
        dc.Pop();
    }

    /// <summary>
    /// Data on the move: each dot runs along its arrow (against it for a reply), its words on a tag above it, and leaves
    /// a short trail behind.
    /// </summary>
    private void DrawMoves(DrawingContext dc, IReadOnlyList<DiagramMove> moves, Dictionary<int, List<Point>> paths, double local, double U)
    {
        foreach (var m in moves)
        {
            double t = (local - m.At) / Diagrams.MoveSeconds;
            if (t < 0 || t > 1 || !paths.TryGetValue(m.Edge, out var path) || path.Count < 2) continue;
            var way = m.Backward ? Enumerable.Reverse(path).ToList() : path;
            double eased = VideoPlan.Ease(t);
            var tip = Along(way, eased)[^1];
            var accent = Accent;
            // A short trail: where the dot was a moment ago, fading.
            for (int k = 1; k <= 4; k++)
            {
                var back = Along(way, Math.Max(0, eased - k * 0.035))[^1];
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(0x50 - k * 0x10), accent.R, accent.G, accent.B)), null, back, (8 - k) * U, (8 - k) * U);
            }
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B)), null, tip, 15 * U, 15 * U);
            dc.DrawEllipse(new SolidColorBrush(accent), new Pen(Brushes.White, 2 * U), tip, 8 * U, 8 * U);
            if (m.Label is { Length: > 0 } label)
            {
                var text = Text(label, 22 * U, new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)), SemiBold, _width * 0.3, 1);
                var tag = new Rect(tip.X - text.Width / 2 - 8 * U, tip.Y - 24 * U - text.Height - 6 * U, text.Width + 16 * U, text.Height + 6 * U);
                dc.PushOpacity(Math.Clamp(Math.Min(t, 1 - t) * 8, 0, 1));
                dc.DrawRoundedRectangle(new SolidColorBrush(accent), null, tag, 6 * U, 6 * U);
                dc.DrawText(text, new Point(tag.X + 8 * U, tag.Y + 3 * U));
                dc.Pop();
            }
        }
    }
}
