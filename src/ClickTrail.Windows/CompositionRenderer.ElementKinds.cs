using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>What each kind of element looks like, drawn round its own middle.</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>Draws the element round (0, 0) and gives the box it fills.</summary>
    private Rect DrawKind(DrawingContext dc, ElementNow n) => n.E.Type switch
    {
        ElementType.Text => DrawTextElement(dc, n),
        ElementType.Bubble => DrawBubble(dc, n),
        ElementType.Badge => DrawBadge(dc, n),
        ElementType.Chips => DrawChips(dc, n),
        ElementType.Panel => DrawPanel(dc, n),
        ElementType.Icon => DrawIconElement(dc, n),
        ElementType.Counter => DrawCounter(dc, n),
        ElementType.Timer => DrawTimer(dc, n),
        ElementType.Meter => DrawMeter(dc, n),
        ElementType.Shape => DrawShape(dc, n),
        ElementType.Image => DrawImageElement(dc, n),
        ElementType.Compare => DrawCompare(dc, n),
        ElementType.LowerThird => DrawLowerThird(dc, n),
        ElementType.Reminder => DrawReminder(dc, n),
        ElementType.Sticker => DrawSticker(dc, n),
        ElementType.Logo => DrawLogo(dc, n),
        ElementType.Particles => DrawParticles(dc, n),
        ElementType.Bodies => DrawBodies(dc, n),
        ElementType.Rope => DrawRope(dc, n),
        ElementType.Flag => DrawFlag(dc, n),
        ElementType.Drawing => DrawDrawn(dc, n),
        _ => Rect.Empty,
    };

    private static SolidColorBrush Fill(Color c) => new(c);
    private static Color Faint(Color c, double share) => Color.FromArgb((byte)Math.Clamp(c.A * share, 0, 255), c.R, c.G, c.B);
    private static Pen Line(Color c, double width) => new(new SolidColorBrush(c), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

    private static bool IsLight(Color c) => LookCheck.Contrast(c, Colors.Black) > LookCheck.Contrast(c, Colors.White);

    /// <summary>What an element is filled with: its own colour, or two blended across it; null for "none".</summary>
    private static Brush? FillOf(ElementNow n, Color usual)
    {
        if (n.E.Fill == "none") return null;
        var c = ColourOf(n.E.Fill, usual);
        return n.E.Color2 is { } two ? new LinearGradientBrush(c, ColourOf(two, c), 35) : new SolidColorBrush(c);
    }

    // ------------------------------------------------------------------ icons and lines that draw themselves

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Geometry> IconShapes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A line icon on its 24 by 24 grid.</summary>
    internal static Geometry? IconShape(string name) => Icons.Path(name) is not { } path ? null
        : IconShapes.GetOrAdd(name, _ => { var g = Geometry.Parse(path); g.Freeze(); return g; });

    /// <summary>A line icon in a square, <paramref name="draw"/> of its line drawn.</summary>
    private static void DrawLineIcon(DrawingContext dc, string name, Rect square, Color colour, double draw = 1, double weight = 2, Brush? fill = null)
    {
        if (IconShape(name) is not { } shape || draw <= 0) return;
        double k = square.Width / 24;
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, square.X, square.Y));
        dc.DrawGeometry(fill, Line(colour, weight), draw >= 1 ? shape : Trimmed(shape, 0, draw));
        dc.Pop();
    }

    /// <summary>The part of a shape's line from one share of its length to another.</summary>
    /// <param name="again">The part is worked on further (only what counts as filled can be flattened again).</param>
    internal static Geometry Trimmed(Geometry shape, double from, double to, bool again = false)
    {
        var runs = Runs(shape);
        double whole = runs.Sum(r => Enumerable.Range(1, Math.Max(0, r.Count - 1)).Sum(i => (r[i] - r[i - 1]).Length)), a = whole * from, b = whole * Math.Clamp(to, 0, 1), at = 0;
        var made = new StreamGeometry();
        using (var g = made.Open())
            foreach (var r in runs)
            {
                bool open = false;
                for (int i = 1; i < r.Count; i++)
                {
                    var step = r[i] - r[i - 1];
                    double length = step.Length, x0 = Math.Max(a, at), x1 = Math.Min(b, at + length);
                    if (length > 0 && x1 > x0)
                    {
                        if (!open) { g.BeginFigure(r[i - 1] + step * ((x0 - at) / length), again, false); open = true; }
                        g.LineTo(r[i - 1] + step * ((x1 - at) / length), true, true);
                    }
                    at += length;
                }
            }
        made.Freeze();
        return made;
    }

    private Rect DrawIconElement(DrawingContext dc, ElementNow n)
    {
        double side = 96 * U * n.S.Size;
        var box = new Rect(-side / 2, -side / 2, side, side);
        DrawLineIcon(dc, n.E.Icon!, box, Tone(n, AccentFor(n)), n.Draw, 2 * (n.E.Thickness ?? 8) / 8, n.E.Fill is null or "none" ? null : Fill(ColourOf(n.E.Fill, Accent)));
        return box;
    }

    // ------------------------------------------------------------------ shapes

    /// <summary>A closed shape by its name, filling a box.</summary>
    private static Geometry ShapeOf(string shape, Rect r, double corner)
    {
        Point P(double x, double y) => new(r.X + r.Width * x, r.Y + r.Height * y);
        Geometry Polygon(IEnumerable<Point> points)
        {
            var list = points.ToList();
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(list[0], true, true); c.PolyLineTo(list.Skip(1).ToList(), true, true); }
            g.Freeze();
            return g;
        }
        switch (shape)
        {
            case "circle": return new EllipseGeometry(P(0.5, 0.5), r.Width / 2, r.Height / 2);
            case "round": return new RectangleGeometry(r, corner > 0 ? corner : Math.Min(r.Width, r.Height) * 0.18, corner > 0 ? corner : Math.Min(r.Width, r.Height) * 0.18);
            case "triangle": return Polygon(new[] { P(0.5, 0), P(1, 1), P(0, 1) });
            case "hexagon": return Polygon(new[] { P(0.25, 0), P(0.75, 0), P(1, 0.5), P(0.75, 1), P(0.25, 1), P(0, 0.5) });
            case "star": return Polygon(Enumerable.Range(0, 10).Select(i => { double a = Math.PI * i / 5 - Math.PI / 2, k = i % 2 == 0 ? 0.5 : 0.21; return P(0.5 + Math.Cos(a) * k, 0.525 + Math.Sin(a) * k); }));
            default: return new RectangleGeometry(r, corner, corner);
        }
    }

    private Rect DrawShape(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        string shape = e.Shape ?? "rect";
        var colour = Tone(n, AccentFor(n));
        double line = (e.Thickness ?? (_onSurface > 0 ? 14 : 6)) * U;
        double w = (double.IsFinite(n.S.Width) ? n.S.Width : 0.2) * _width * n.S.Size;
        double h = double.IsFinite(n.S.Height) ? n.S.Height * _height * n.S.Size : shape is "circle" or "star" or "hexagon" or "triangle" or "tick" or "cross" ? w : shape is "underline" or "strike" ? w * 0.05 : shape == "circled" ? w * 0.42 : shape == "bracket" ? w * 2.4 : w * 0.6;
        var box = new Rect(-w / 2, -h / 2, w, h);
        var pen = Line(colour, line);
        if (e.Dashed) pen.DashStyle = new DashStyle(new double[] { 1.6, 2.2 }, -n.Age * 3);
        void Stroke(Geometry g) => dc.DrawGeometry(null, pen, n.Draw >= 1 ? g : Trimmed(g, 0, n.Draw));
        switch (shape)
        {
            case "line" or "arrow":
            {
                double own = e.With is null && e.Track is null or { OnSurface: true } ? 0.5 : 0;
                var to = new Point((e.ToX!.Value - (e.X ?? own)) * _width, (e.ToY!.Value - (e.Y ?? own)) * _height);
                double far = Math.Sqrt(to.X * to.X + to.Y * to.Y);
                var way = Rect.Inflate(new Rect(new Point(), to), line, line);
                if (far < 1 || n.Draw <= 0) return way;
                var u = new Vector(to.X / far, to.Y / far);
                double at = far * n.Draw, head = shape == "arrow" ? Math.Min(line * 4.2, far * 0.5) : 0;
                var tip = new Point(u.X * at, u.Y * at);
                double end = Math.Max(0.5, at - head * 0.75);
                dc.DrawLine(pen, new Point(), new Point(u.X * end, u.Y * end));
                if (head > 0)
                {
                    double grown = Math.Min(1, n.Draw * 4) * head;
                    var side = new Vector(-u.Y, u.X) * grown * 0.55;
                    var foot = tip - u * grown;
                    var g = new StreamGeometry();
                    using (var c = g.Open()) { c.BeginFigure(tip, true, true); c.LineTo(foot + side, true, true); c.LineTo(foot + u * grown * 0.22, true, true); c.LineTo(foot - side, true, true); }
                    g.Freeze();
                    dc.DrawGeometry(Fill(colour), Line(colour, line * 0.4), g);
                }
                return way;
            }
            case "path":
            {
                var points = e.Points!.Select(p => (X: (p[0] - (e.X ?? 0.5)) * _width, Y: (p[1] - (e.Y ?? 0.5)) * _height)).ToList();
                if (e.Smooth) points = new SmoothPath(e.Closed ? points.Append(points[0]).ToList() : points).Points.ToList();
                var g = new StreamGeometry();
                using (var c = g.Open()) { c.BeginFigure(new Point(points[0].X, points[0].Y), e.Closed, e.Closed && !e.Smooth); c.PolyLineTo(points.Skip(1).Select(p => new Point(p.X, p.Y)).ToList(), true, true); }
                g.Freeze();
                if (e.Closed && e.Fill is not null) { dc.PushOpacity(n.Draw); dc.DrawGeometry(FillOf(n, colour), null, g); dc.Pop(); }
                if (e.Fill is null || e.Color is not null) Stroke(g);
                return g.Bounds;
            }
            case "underline" or "strike":
            {
                // Drawn by a hand: a little bent, and thinner where it starts.
                double bend = Math.Min(w * 0.018, 10 * U) * (shape == "strike" ? 0.4 : 1), rise = shape == "strike" ? -h * 0.3 : 0;
                var g = new StreamGeometry();
                using (var c = g.Open()) { c.BeginFigure(new Point(-w / 2, bend * 0.5), false, false); c.BezierTo(new Point(-w * 0.2, -bend), new Point(w * 0.12, bend + rise), new Point(w / 2, -bend * 0.4 + rise), true, true); }
                g.Freeze();
                Stroke(g);
                return Rect.Inflate(new Rect(-w / 2, -bend, w, bend * 2), line, line);
            }
            case "circled":
            {
                // Once round and a little on, as a pen rings a word.
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    var ring = Enumerable.Range(0, 61).Select(i =>
                    {
                        double a = -2.2 + i / 60.0 * Math.PI * 2.16, k = 1 + 0.035 * Math.Sin(a * 1.7 + 0.6) + 0.05 * i / 60.0;
                        return new Point(Math.Cos(a) * w / 2 * k, Math.Sin(a) * h / 2 * k);
                    }).ToList();
                    c.BeginFigure(ring[0], false, false);
                    c.PolyLineTo(ring.Skip(1).ToList(), true, true);
                }
                g.Freeze();
                Stroke(g);
                return box;
            }
            case "bracket":
            {
                double t = Math.Min(w, h * 0.3);
                var g = Geometry.Parse(string.Create(CultureInfo.InvariantCulture, $"M{t / 2:F2},{-h / 2:F2} C{-t * 0.35:F2},{-h / 2:F2} {t * 0.25:F2},{-h * 0.04:F2} {-t / 2:F2},0 C{t * 0.25:F2},{h * 0.04:F2} {-t * 0.35:F2},{h / 2:F2} {t / 2:F2},{h / 2:F2}"));
                g.Freeze();
                Stroke(g);
                return box;
            }
            case "tick" or "cross":
                DrawLineIcon(dc, shape, box, colour, n.Draw, line / (w / 24));
                return box;
            default:
            {
                var g = ShapeOf(shape, box, (e.Radius ?? (shape == "round" ? 24 : 0)) * U);
                if (e.Fill is not null and not "none") { if (n.Draw < 1) dc.PushOpacity(n.Draw); dc.DrawGeometry(FillOf(n, colour), null, g); if (n.Draw < 1) dc.Pop(); }
                if (e.Fill is null or "none" || e.Color is not null) Stroke(g);
                return box;
            }
        }
    }

    // ------------------------------------------------------------------ labels

    private Rect DrawBubble(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        var back = ColourOf(e.Fill, Colors.White);
        var ink = Tone(n, ((SolidColorBrush)ContrastOn(back)).Color);
        double size = 36 * U * n.S.Size, icon = e.Icon is null ? 0 : size * 1.25;
        var laid = Lay(e.Text!, size, (double.IsFinite(n.S.Width) ? n.S.Width : 0.3) * _width, FaceOf(e.Font, SemiBold), e.Align, ink, accent: IsLight(back) ? Mix(Accent, Colors.Black, 0.4) : Accent);
        double padX = size * 0.75, padY = size * 0.5, room = icon > 0 ? icon + size * 0.4 : 0, w = laid.Ink.Width + padX * 2 + room, h = Math.Max(laid.Ink.Height, icon) + padY * 2;
        var box = new Rect(-w / 2, -h / 2, w, h);
        double r = Math.Min(h / 2, (e.Radius ?? 24) * U);
        Geometry shape = new RectangleGeometry(box, r, r);
        if ((e.ToX ?? (e.Track is null ? null : 0)) is { } tx && (e.ToY ?? (e.Track is null ? null : 0)) is { } ty)
        {
            // The tail leaves the side nearest to what it points at, and ends there.
            var to = new Point((tx + n.S.LeadX - n.S.X) * _width, (ty + n.S.LeadY - n.S.Y) * _height);
            bool upright = Math.Abs(to.Y) / h >= Math.Abs(to.X) / w;
            double wide = Math.Min(size * 0.95, (upright ? w : h) - r * 2);
            var foot = upright ? new Point(Math.Clamp(to.X * 0.35, box.X + r + wide / 2, box.Right - r - wide / 2), Math.Sign(to.Y) * (h / 2 - 1)) : new Point(Math.Sign(to.X) * (w / 2 - 1), Math.Clamp(to.Y * 0.35, box.Y + r + wide / 2, box.Bottom - r - wide / 2));
            if (!box.Contains(to) && wide > 4)
            {
                var side = upright ? new Vector(wide / 2, 0) : new Vector(0, wide / 2);
                var bend = foot + (to - foot) * 0.45 + side * 0.25;
                var tail = new StreamGeometry();
                using (var c = tail.Open()) { c.BeginFigure(foot - side, true, true); c.QuadraticBezierTo(bend, to, true, true); c.QuadraticBezierTo(bend + side * 0.7, foot + side, true, true); }
                tail.Freeze();
                shape = Geometry.Combine(shape, tail, GeometryCombineMode.Union, null);
            }
        }
        dc.PushTransform(new TranslateTransform(0, 5 * U));
        dc.DrawGeometry(Fill(Color.FromArgb(0x30, 0, 0, 0)), Line(Color.FromArgb(0x18, 0, 0, 0), 8 * U), shape);
        dc.Pop();
        dc.DrawGeometry(Fill(back), null, shape);
        if (icon > 0) DrawLineIcon(dc, e.Icon!, new Rect(box.X + padX, -icon / 2, icon, icon), IsLight(back) ? Mix(Accent, Colors.Black, 0.35) : Accent);
        dc.PushTransform(new TranslateTransform(room / 2 - laid.Ink.X - laid.Ink.Width / 2, 0));
        DrawLaid(dc, n, laid, ink);
        dc.Pop();
        return box;
    }

    private Rect DrawBadge(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        var back = ColourOf(e.Fill, Tone(n, Accent));
        double d = 76 * U * n.S.Size;
        // With a fill and a colour of its own, the colour is what is written on it.
        Brush ink = e.Fill is not null && e.Color is not null ? Fill(Tone(n, Accent)) : ContrastOn(back);
        var text = e.Text is { Length: > 0 } words ? Text(words, d * (words.Length > 2 ? 0.36 : 0.52), ink, FaceOf(e.Font, Bold), 100_000, 1) : null;
        double w = Math.Max(d, (text?.Width ?? 0) + d * 0.5);
        var box = new Rect(-w / 2, -d / 2, w, d);
        var shape = e.Shape switch { "square" => ShapeOf("round", box, d * 0.22), "hexagon" => ShapeOf("hexagon", box, 0), _ => new RectangleGeometry(box, d / 2, d / 2) };
        dc.PushTransform(new TranslateTransform(0, 3 * U));
        dc.DrawGeometry(Fill(Color.FromArgb(0x38, 0, 0, 0)), null, shape);
        dc.Pop();
        dc.DrawGeometry(e.Color2 is null ? Fill(back) : FillOf(n, back), null, shape);
        if (text is not null) Put(dc, text, new Point(-text.Width / 2, -text.Height / 2));
        else DrawLineIcon(dc, e.Icon!, new Rect(-d * 0.3, -d * 0.3, d * 0.6, d * 0.6), ((SolidColorBrush)ink).Color, 1, 2.4);
        return box;
    }

    private Rect DrawChips(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        double size = 34 * U * n.S.Size, padX = size * 0.8, h = size * 1.95, gap = size * 0.55;
        bool column = e.Style == "column";
        double room = (double.IsFinite(n.S.Width) ? n.S.Width : 0.84) * _width;
        var back = ColourOf(e.Fill, OnPicture(n) || !IsLight(Paper) ? Color.FromRgb(0x24, 0x31, 0x47) : Colors.White);
        var ink = Tone(n, ((SolidColorBrush)ContrastOn(back)).Color);
        var words = e.Items!.Select(i => Text(TitleWords(i), size, Fill(ink), FaceOf(e.Font, SemiBold), 100_000, 1)).ToList();
        // Rows as wide as they may be, each in the middle.
        var rows = new List<List<int>> { new() };
        double used = 0;
        for (int i = 0; i < words.Count; i++)
        {
            double w = words[i].Width + padX * 2;
            if (rows[^1].Count > 0 && (column || used + gap + w > room)) { rows.Add(new()); used = 0; }
            used += (rows[^1].Count > 0 ? gap : 0) + w;
            rows[^1].Add(i);
        }
        double tall = rows.Count * h + (rows.Count - 1) * gap, widest = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            double w = rows[r].Sum(i => words[i].Width + padX * 2) + gap * (rows[r].Count - 1), x = -w / 2, y = -tall / 2 + r * (h + gap);
            widest = Math.Max(widest, w);
            foreach (int i in rows[r])
            {
                double cw = words[i].Width + padX * 2, from = i < n.P.ItemTimes.Count ? n.P.ItemTimes[i] : n.P.Start;
                double p = n.P.EnterSeconds <= 0 ? 1 : (n.T - from) / n.P.EnterSeconds;
                if (p > 0)
                {
                    var pose = Arriving(e.Enter ?? Elements.Usual(e.Type), p, h * 0.6);
                    var c = new Point(x + cw / 2, y + h / 2);
                    var m = Matrix.Identity;
                    m.ScaleAt(pose.Scale, pose.Scale, c.X, c.Y);
                    m.RotateAt(pose.Rotation, c.X, c.Y);
                    m.Translate(pose.Dx, pose.Dy);
                    dc.PushTransform(new MatrixTransform(m));
                    dc.PushOpacity(pose.Opacity);
                    var box = new Rect(x, y, cw, h);
                    // The newest is ringed in the accent colour for a moment.
                    double fresh = Math.Clamp(1 - (n.T - from - 0.5) / 0.6, 0, 1);
                    dc.DrawRoundedRectangle(Fill(Color.FromArgb(0x30, 0, 0, 0)), null, new Rect(x, y + 3 * U, cw, h), h / 2, h / 2);
                    dc.DrawRoundedRectangle(Fill(back), new Pen(Fill(Mix(Faint(ink, 0.22), Accent, fresh)), 2 * U + fresh * U), box, h / 2, h / 2);
                    Put(dc, words[i], new Point(x + padX, y + (h - words[i].Height) / 2));
                    dc.Pop();
                    dc.Pop();
                }
                x += cw + gap;
            }
        }
        return new Rect(-widest / 2, -tall / 2, widest, tall);
    }

    private double PanelRadius(Element e) => (e.Radius ?? 26) * U;

    private Rect DrawPanel(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        bool light = IsLight(Paper) && !OnPicture(n);
        double size = 40 * U * n.S.Size, icon = e.Icon is null ? 0 : size * 1.5, pad = size * 0.9;
        var ink = Tone(n, light ? Ink : Colors.White);
        double w = double.IsFinite(n.S.Width) ? n.S.Width * _width : 0, h = double.IsFinite(n.S.Height) ? n.S.Height * _height : 0;
        var laid = e.Text is { Length: > 0 } text ? Lay(text, size, (w > 0 ? w : 0.6 * _width) - pad * 2 - (icon > 0 ? icon + size * 0.5 : 0), FaceOf(e.Font, SemiBold), e.Align, ink, accent: light ? null : Accent) : null;
        double inner = (laid?.Ink.Width ?? 0) + (icon > 0 ? icon + (laid is null ? 0 : size * 0.5) : 0);
        if (w <= 0) w = laid is null && icon <= 0 ? 0.4 * _width : inner + pad * 2;
        if (h <= 0) h = laid is null && icon <= 0 ? 0.4 * _height : Math.Max(laid?.Ink.Height ?? 0, icon) + pad * 1.5;
        var box = new Rect(-w / 2, -h / 2, w, h);
        double r = PanelRadius(e);
        // Over the softened picture beneath: a light veil, a brighter upper edge as glass has, and a thin line round it.
        var veil = ColourOf(e.Fill, e.Style == "plain" ? light ? Colors.White : Color.FromRgb(0x24, 0x31, 0x47) : light ? Color.FromArgb(0x9C, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x86, 0x14, 0x1C, 0x2C));
        dc.DrawRoundedRectangle(e.Color2 is null ? Fill(veil) : FillOf(n, veil), null, box, r, r);
        if (e.Style != "plain")
        {
            var sheen = new LinearGradientBrush(Color.FromArgb(light ? (byte)0x50 : (byte)0x26, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
            dc.DrawRoundedRectangle(sheen, null, box, r, r);
        }
        dc.DrawRoundedRectangle(null, new Pen(Fill(light ? Color.FromArgb(0x90, 255, 255, 255) : Color.FromArgb(0x40, 255, 255, 255)), 1.5 * U), Rect.Inflate(box, -0.75 * U, -0.75 * U), r, r);
        double x = -inner / 2;
        if (icon > 0)
        {
            DrawLineIcon(dc, e.Icon!, new Rect(x, -icon / 2, icon, icon), AccentFor(n));
            x += icon + size * 0.5;
        }
        if (laid is not null)
        {
            dc.PushTransform(new TranslateTransform(x - laid.Ink.X, 0));
            dc.DrawDrawing(laid.Drawn);
            dc.Pop();
        }
        return box;
    }

    // ------------------------------------------------------------------ numbers

    private NumberStyle Numbers => _numbers ??= C.NumbersShown();
    private NumberStyle? _numbers;

    /// <summary>Digits on tiles of their own, as on a flip board; other signs stand between them.</summary>
    private Rect DrawTiles(DrawingContext dc, string text, double size, Color back, Color ink, Typeface face)
    {
        double w = size * 0.92, h = size * 1.35, gap = size * 0.1, narrow = size * 0.34;
        double wide = text.Sum(c => (char.IsLetterOrDigit(c) ? w : narrow) + gap) - gap, x = -wide / 2;
        foreach (char c in text)
        {
            var t = Text(c.ToString(), size, Fill(ink), face, 100_000, 1);
            if (char.IsLetterOrDigit(c))
            {
                var tile = new Rect(x, -h / 2, w, h);
                dc.DrawRoundedRectangle(Fill(Color.FromArgb(0x40, 0, 0, 0)), null, new Rect(x, -h / 2 + 4 * U, w, h), size * 0.12, size * 0.12);
                dc.DrawRoundedRectangle(new LinearGradientBrush(Mix(back, Colors.White, 0.10), back, 90), null, tile, size * 0.12, size * 0.12);
                Put(dc, t, new Point(x + (w - t.Width) / 2, -t.Height / 2));
                dc.DrawRectangle(Fill(Color.FromArgb(0x66, 0, 0, 0)), null, new Rect(x, -U, w, 2 * U));
                x += w + gap;
            }
            else
            {
                var sign = Text(c.ToString(), size, Fill(Mix(ink, back, 0.2)), face, 100_000, 1);
                Put(dc, sign, new Point(x + (narrow - sign.Width) / 2, -sign.Height / 2));
                x += narrow + gap;
            }
        }
        return new Rect(-wide / 2, -h / 2, wide, h);
    }

    private Rect DrawNumber(DrawingContext dc, ElementNow n, string text, string widest, double size, Color colour)
    {
        var e = n.E;
        if (e.Style == "tile") return DrawTiles(dc, text, size, ColourOf(e.Fill, Color.FromRgb(0x1B, 0x26, 0x3A)), Tone(n, Colors.White), FaceOf(e.Font, Bold));
        var face = FaceOf(e.Font, Bold);
        var laid = Lay(text.Replace("*", "\\*", StringComparison.Ordinal), size, 100_000, face, "left", colour, e.Color2 is { } two ? ColourOf(two, colour) : null, null, OnPicture(n) ? "shadow" : null);
        var room = Text(widest, size, Brushes.White, face, 100_000, 1);
        dc.DrawDrawing(laid.Drawn);
        return new Rect(-room.Width / 2, laid.Ink.Y, room.Width, laid.Ink.Height);
    }

    private Rect DrawCounter(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        double goal = e.Value ?? 0;
        int decimals = e.Decimals ?? (Math.Abs(goal - Math.Round(goal)) < 1e-9 ? 0 : 1);
        string text = Elements.Number(n.S.Value, decimals, e.Prefix, e.Suffix, Numbers), widest = Elements.Number(goal, decimals, e.Prefix, e.Suffix, Numbers);
        return DrawNumber(dc, n, text, widest, 84 * U * n.S.Size, Tone(n, AccentFor(n)));
    }

    private Rect DrawTimer(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        double gone = Math.Min(e.Seconds!.Value, Math.Max(0, n.Age)), left = e.Seconds.Value - gone;
        bool last = !e.Up && left <= 3.001 && left > 0;
        // Counting down, "0:03" shows for the whole of the third second from the end.
        string text = Elements.Clock(e.Up ? gone : Math.Ceiling(left - 1e-6)), widest = Elements.Clock(e.Seconds.Value);
        var colour = Tone(n, last || !e.Up && left <= 0 ? OnPicture(n) || !IsLight(Paper) ? Color.FromRgb(0xF8, 0x71, 0x71) : Color.FromRgb(0xC8, 0x1E, 0x1E) : InkOnPaper is var ink && OnPicture(n) ? Colors.White : ink);
        double beat = last ? 1 + 0.06 * Math.Exp(-(1 - (left - Math.Floor(left - 1e-9))) * 6) : 1;
        dc.PushTransform(new ScaleTransform(beat, beat));
        var box = DrawNumber(dc, n, text, widest, 84 * U * n.S.Size, colour);
        dc.Pop();
        return box;
    }

    private Rect DrawMeter(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        double full = e.Max ?? 1, share = Math.Clamp(n.S.Value / full, 0, 1), k = U * n.S.Size;
        var colour = Tone(n, AccentFor(n));
        var ink = OnPicture(n) ? Colors.White : InkOnPaper;
        var track = Faint(ink, 0.18);
        string number = e.Max is null && e.Suffix is null && e.Prefix is null ? Elements.Number(n.S.Value * 100, e.Decimals ?? 0, null, " %", Numbers) : Elements.Number(n.S.Value, e.Decimals ?? (full <= 1 ? 2 : 0), e.Prefix, e.Suffix, Numbers);
        if (e.Style is "ring" or "gauge")
        {
            double r = (double.IsFinite(n.S.Width) ? n.S.Width * _width / 2 : 110 * k), thick = (e.Thickness ?? 20) * U * Math.Min(1.4, r / (110 * U));
            bool gauge = e.Style == "gauge";
            double from = gauge ? -130 : 0, sweep = gauge ? 260 : 360;
            Point At(double degrees, double far) => new(Math.Sin(degrees * Math.PI / 180) * far, -Math.Cos(degrees * Math.PI / 180) * far);
            Geometry Arc(double a, double b)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(At(a, r), false, false);
                    // In halves, so a whole ring can be drawn too.
                    double middle = (a + b) / 2;
                    c.ArcTo(At(middle, r), new Size(r, r), 0, middle - a > 180, SweepDirection.Clockwise, true, false);
                    c.ArcTo(At(b, r), new Size(r, r), 0, b - middle > 180, SweepDirection.Clockwise, true, false);
                }
                g.Freeze();
                return g;
            }
            dc.DrawGeometry(null, Line(track, thick), Arc(from, from + sweep - (gauge ? 0 : 0.01)));
            if (share > 0.002) dc.DrawGeometry(null, Line(colour, thick), Arc(from, from + sweep * share - (gauge ? 0 : 0.01)));
            if (gauge)
            {
                var tip = At(from + sweep * share, r - thick * 1.4);
                dc.DrawLine(Line(ink, thick * 0.3), new Point(), tip);
                dc.DrawEllipse(Fill(ink), null, new Point(), thick * 0.42, thick * 0.42);
            }
            var value = Text(number, r * (gauge ? 0.3 : 0.46), Fill(ink), Bold, 100_000, 1);
            // Inside the open part of a gauge; a long value is written smaller.
            double most = r * (gauge ? 1.05 : 1.5);
            if (value.Width > most) value = Text(number, r * (gauge ? 0.3 : 0.46) * most / value.Width, Fill(ink), Bold, 100_000, 1);
            Put(dc, value, new Point(-value.Width / 2, gauge ? r * 0.72 - value.Height / 2 : -value.Height / 2));
            double foot = r + thick / 2;
            if (e.Text is { Length: > 0 } name)
            {
                var label = Text(TitleWords(name), 30 * k, Fill(ink), SemiBold, 100_000, 1);
                Put(dc, label, new Point(-label.Width / 2, foot + 14 * k));
                foot += 14 * k + label.Height;
            }
            return new Rect(-r - thick / 2, -r - thick / 2, 2 * r + thick, r + thick / 2 + foot);
        }
        double w = (double.IsFinite(n.S.Width) ? n.S.Width : 0.36) * _width, h = (e.Thickness ?? 24) * k;
        var bar = new Rect(-w / 2, -h / 2, w, h);
        dc.DrawRoundedRectangle(Fill(track), null, bar, h / 2, h / 2);
        if (share > 0) dc.DrawRoundedRectangle(e.Color2 is { } end ? new LinearGradientBrush(colour, ColourOf(end, colour), 0) : Fill(colour), null, new Rect(bar.X, bar.Y, Math.Max(h, w * share), h), h / 2, h / 2);
        var shown = Text(number, 30 * k, Fill(ink), Bold, 100_000, 1);
        double top = bar.Y - shown.Height - 10 * k;
        Put(dc, shown, new Point(bar.Right - shown.Width, top));
        if (e.Text is { Length: > 0 } title) Put(dc, Text(TitleWords(title), 30 * k, Fill(ink), SemiBold, w - shown.Width - 20 * k, 1), new Point(bar.X, top));
        return new Rect(bar.X, top, w, bar.Bottom - top);
    }

    // ------------------------------------------------------------------ pictures

    private readonly List<(BitmapSource From, int Width, BitmapSource Small)> _smaller = new();

    /// <summary>
    /// A picture made smaller once when it is shown much smaller than it is: a moving picture is then drawn quickly, and
    /// as smoothly as a still one.
    /// </summary>
    private BitmapSource SizedFor(BitmapSource picture, double width)
    {
        int w = (int)Math.Ceiling(width / 32) * 32;
        if (picture.PixelWidth < w * 1.7 || w < 8) return picture;
        int found = _smaller.FindIndex(s => ReferenceEquals(s.From, picture) && s.Width == w);
        if (found >= 0) return _smaller[found].Small;
        double k = w / (double)picture.PixelWidth;
        var small = new TransformedBitmap(picture.Format == PixelFormats.Pbgra32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0), new ScaleTransform(k, k));
        var made = new WriteableBitmap(small);
        made.Freeze();
        _smaller.Insert(0, (picture, w, made));
        if (_smaller.Count > 8) _smaller.RemoveAt(8);
        return made;
    }

    /// <summary>A picture to show, and its size (a stand-in for a clip's picture has none of its own).</summary>
    private readonly record struct Shown(BitmapSource Picture, double Width, double Height, bool Moving = false);

    private static Shown? Whole(BitmapSource? picture) => picture is null ? null : new Shown(picture, picture.PixelWidth, picture.PixelHeight);

    /// <summary>The picture an element shows at this moment: a file, a step's screen, or a frame of its clip.</summary>
    private Shown? PictureOf(ElementNow n, bool second = false)
    {
        var e = n.E;
        if (!second && e.Clip is not null) return ClipPicture(n);
        int? step = second ? e.Step2 : e.Step;
        string? file = second ? e.Image2 : e.Image;
        return Whole(step is { } s ? _screenshots.TryGetValue(s, out var path) ? Image(path, fix: e.Fix ?? C.Fix) : null : Image(file, fix: e.Fix));
    }

    private ClipFrames? _ownClips;
    /// <summary>The clips' pictures, shared by the drawers of a video (its own when it draws alone).</summary>
    internal ClipFrames Clips { get => _sharedClips ?? (_ownClips ??= new ClipFrames()); init => _sharedClips = value; }
    private readonly ClipFrames? _sharedClips;

    /// <summary>The widest each clip is ever shown: its pictures are read at that size.</summary>
    private readonly Dictionary<PlannedElement, int> _clipWidths = new(ReferenceEqualityComparer.Instance);

    private Shown? ClipPicture(ElementNow n)
    {
        var e = n.E;
        string path = e.Clip!;
        if (Clips.Facts(path) is not { } facts) return Whole(Image(path));   // a stand-in with the file's name
        if (!_clipWidths.TryGetValue(n.P, out int width))
        {
            double end = double.IsInfinity(n.P.End) ? _timeline.Lengths[n.Scene.Index] : n.P.End, widest = 0, room = facts.Width / (double)facts.Height;
            for (int i = 0; i <= 24; i++)
            {
                var s = StateOf(n.Scene, n.P, n.P.Start + (end - n.P.Start) * i / 24.0);
                double share = e.Style == "full" ? 1 : double.IsFinite(s.Width) ? s.Width : 0.42, w = share * _width * s.Size, h = e.Style == "full" ? _height : double.IsFinite(s.Height) ? s.Height * _height * s.Size : 0;
                widest = Math.Max(widest, Math.Max(w, h * room) * s.Scale * Math.Max(s.ScaleX, s.ScaleY) * (n.Scene.Plan.Camera?.At(n.P.Start + (end - n.P.Start) * i / 24.0).Scale ?? 1));
            }
            _clipWidths[n.P] = width = (int)Math.Clamp(Math.Ceiling(widest / 64) * 64, 64, Math.Min(facts.Width, 3840));
        }
        return ClipAt(path, facts, width, e.Play ?? new ClipPlay(), n.Age, e.Fix, shot: ShotOf(n.Scene.Length, n.P, facts)) is { } shown ? new Shown(shown, facts.Width, facts.Height, true) : Whole(Image(path));
    }

    private readonly List<(string Name, BitmapSource Picture)> _clipShown = new();
    private readonly Dictionary<string, PictureMatch?> _clipMatches = new(StringComparer.Ordinal);

    /// <summary>What brings a clip to the colours of another picture: measured on its middle picture, so it does not flicker.</summary>
    private PictureMatch? ClipMatch(string path, (int Width, int Height, double Seconds, double Rate) facts, int width, PictureFix fix)
    {
        string name = FileName(path) + "|" + width.ToString(CultureInfo.InvariantCulture) + "|" + fix.Signature;
        if (_clipMatches.TryGetValue(name, out var known)) return known;
        PictureMatch? made = null;
        if (Clips.Get(path, (int)(facts.Seconds * facts.Rate / 2), width) is { } middle)
        {
            var (pixels, w, h) = StraightPixels(middle);
            var before = new PictureFix { Denoise = fix.Denoise, Key = fix.Key, KeyFrom = fix.KeyFrom, KeySoft = fix.KeySoft, Auto = fix.Auto };
            PictureFixer.Apply(pixels, w, h, before);
            made = MatchFor(fix, pixels, w, h);
        }
        return _clipMatches[name] = made;
    }

    /// <summary>Fills a box with a picture: all of the box, cut at the sides or the top when the shapes differ.</summary>
    private void DrawCovering(DrawingContext dc, Shown picture, Rect box)
    {
        double k = Math.Max(box.Width / picture.Width, box.Height / picture.Height), w = picture.Width * k, h = picture.Height * k;
        dc.DrawImage(picture.Moving ? picture.Picture : SizedFor(picture.Picture, w), new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
    }

    /// <summary>The box a picture is shown in, in pixels.</summary>
    private (double W, double H) BoxSize(MotionState s, double width, double height)
    {
        double w = (double.IsFinite(s.Width) ? s.Width : 0.42) * _width * s.Size, h = double.IsFinite(s.Height) ? s.Height * _height * s.Size : w * Math.Max(1, height) / width;
        // Without a height of its own it never grows past the frame.
        return !double.IsFinite(s.Height) && h > _height * 0.86 ? (w * _height * 0.86 / h, _height * 0.86) : (w, h);
    }

    /// <summary>The size a whole picture has on the screen: as large as its box, or larger where the box cuts it.</summary>
    private (double W, double H) PictureSize(Element e, MotionState s, double width, double height)
    {
        var (w, h) = e.Style == "full" ? (_width, _height) : BoxSize(s, width, height);
        double k = Math.Max(w / width, h / height);
        return (width * k, height * k);
    }

    private Rect DrawImageElement(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        if (PictureOf(n) is not { } picture) return Rect.Empty;
        if (_onlySubject) return DrawSubjectOf(dc, n, picture);
        if (e.Style == "full")
        {
            // A cut-away: over the whole frame.
            var all = new Rect(-_width / 2.0, -_height / 2.0, _width, _height);
            dc.PushClip(new RectangleGeometry(all));
            DrawWithSurfaces(dc, n, picture, all);
            dc.Pop();
            return all;
        }
        var (w, h) = BoxSize(n.S, picture.Width, picture.Height);
        var box = new Rect(-w / 2, -h / 2, w, h);
        if (e.Frame is { } frame) return DrawDevice(dc, frame, box, e.Title, IsLight(Paper), screen => DrawWithSurfaces(dc, n, picture, screen));
        double r = (e.Radius ?? (LiesOn(e) || e.Image is not null && HasClearParts(picture.Picture) ? 0 : 14)) * U;
        if (r > 0) dc.PushClip(new RectangleGeometry(box, r, r));
        DrawWithSurfaces(dc, n, picture, box);
        if (r > 0) dc.Pop();
        if (e.Color is not null) dc.DrawRoundedRectangle(null, new Pen(Fill(Tone(n, Accent)), (e.Thickness ?? 5) * U), box, r, r);
        return box;
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, object> _clear = new();

    /// <summary>True for a picture with see-through parts (a logo, a cut-out): it gets no rounded corners.</summary>
    private bool HasClearParts(BitmapSource picture) => (bool)_clear.GetValue(picture, static p =>
    {
        if (p.Format == PixelFormats.Bgr32 || p.Format == PixelFormats.Bgr24 || p.Format == PixelFormats.Rgb24 || p.Format == PixelFormats.Gray8) return false;
        var small = new TransformedBitmap(new FormatConvertedBitmap(p, PixelFormats.Pbgra32, null, 0), new ScaleTransform(Math.Min(1, 64.0 / p.PixelWidth), Math.Min(1, 64.0 / p.PixelHeight)));
        var px = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(px, small.PixelWidth * 4, 0);
        int clear = 0;
        for (int i = 3; i < px.Length; i += 4) if (px[i] < 200) clear++;
        return (object)(clear * 50 > px.Length / 4);
    });

    /// <summary>A device or a window round a picture: gives the whole of it; <paramref name="content"/> draws on its screen.</summary>
    private Rect DrawDevice(DrawingContext dc, string frame, Rect box, string? title, bool light, Action<Rect> content)
    {
        double w = box.Width, u = Math.Max(0.35, w / (900 * U)) * U;
        void Screen(Rect r, double corner)
        {
            dc.PushClip(new RectangleGeometry(r, corner, corner));
            content(r);
            dc.Pop();
        }
        var metal = Color.FromRgb(0x2A, 0x30, 0x3C);
        switch (frame)
        {
            case "laptop":
            {
                double edge = 18 * u, foot = 26 * u;
                var lid = new Rect(box.X - edge, box.Y - edge, w + edge * 2, box.Height + edge * 2.1);
                dc.DrawRoundedRectangle(Fill(Color.FromRgb(0x14, 0x18, 0x20)), new Pen(Fill(Color.FromRgb(0x52, 0x5B, 0x6B)), 2 * u), lid, 20 * u, 20 * u);
                Screen(box, 6 * u);
                dc.DrawEllipse(Fill(Color.FromRgb(0x3A, 0x44, 0x55)), null, new Point(box.X + w / 2, box.Y - edge / 2), 3 * u, 3 * u);
                // The keyboard half, seen from the front: wider, with a hollow to open it by.
                double wide = lid.Width * 1.14, top = lid.Bottom - 2 * u, x = -wide / 2;
                var bottom = new StreamGeometry();
                using (var g = bottom.Open())
                {
                    g.BeginFigure(new Point(x, top), true, true);
                    g.LineTo(new Point(x + wide, top), true, false);
                    g.LineTo(new Point(x + wide, top + foot * 0.4), true, false);
                    g.ArcTo(new Point(x + wide - foot * 1.4, top + foot), new Size(foot * 1.4, foot * 0.7), 0, false, SweepDirection.Clockwise, true, false);
                    g.LineTo(new Point(x + foot * 1.4, top + foot), true, false);
                    g.ArcTo(new Point(x, top + foot * 0.4), new Size(foot * 1.4, foot * 0.7), 0, false, SweepDirection.Clockwise, true, false);
                }
                bottom.Freeze();
                dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(0xC3, 0xCA, 0xD6), Color.FromRgb(0x7D, 0x86, 0x96), 90), null, bottom);
                dc.DrawRoundedRectangle(Fill(Color.FromRgb(0x8B, 0x94, 0xA4)), null, new Rect(-wide * 0.07, top, wide * 0.14, foot * 0.36), foot * 0.2, foot * 0.2);
                return new Rect(x, lid.Y, wide, top + foot - lid.Y);
            }
            case "monitor":
            {
                double edge = 14 * u, foot = 96 * u;
                var body = new Rect(box.X - edge, box.Y - edge, w + edge * 2, box.Height + edge * 2.6);
                double neck = w * 0.11, plate = w * 0.3;
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x6B, 0x74, 0x84), Color.FromRgb(0xA5, 0xAD, 0xBB), 90), null, new Rect(-neck / 2, body.Bottom - 2 * u, neck, foot - 12 * u));
                dc.DrawRoundedRectangle(Fill(Color.FromRgb(0xA5, 0xAD, 0xBB)), null, new Rect(-plate / 2, body.Bottom + foot - 18 * u, plate, 16 * u), 8 * u, 8 * u);
                dc.DrawRoundedRectangle(Fill(Color.FromRgb(0x14, 0x18, 0x20)), new Pen(Fill(Color.FromRgb(0x52, 0x5B, 0x6B)), 2 * u), body, 14 * u, 14 * u);
                Screen(box, 4 * u);
                return new Rect(body.X, body.Y, body.Width, body.Height + foot);
            }
            case "phone" or "tablet":
            {
                bool phone = frame == "phone";
                double side = Math.Min(box.Width, box.Height), edge = side * (phone ? 0.045 : 0.055), corner = side * (phone ? 0.13 : 0.05);
                var body = Rect.Inflate(box, edge, edge);
                dc.DrawRoundedRectangle(Fill(Color.FromRgb(0x10, 0x13, 0x1A)), new Pen(Fill(Color.FromRgb(0x5B, 0x64, 0x74)), side * 0.008), body, corner + edge, corner + edge);
                Screen(box, corner);
                if (phone && box.Height > box.Width) dc.DrawRoundedRectangle(Fill(Color.FromRgb(0x10, 0x13, 0x1A)), null, new Rect(-side * 0.14, box.Y + side * 0.03, side * 0.28, side * 0.075), side * 0.04, side * 0.04);
                else dc.DrawEllipse(Fill(Color.FromRgb(0x3A, 0x44, 0x55)), null, new Point(box.X + box.Width / 2, box.Y - edge / 2), edge * 0.14, edge * 0.14);
                return body;
            }
            default:
            {
                bool browser = frame == "browser";
                double bar = (browser ? 58 : 46) * u, corner = 14 * u;
                var whole = new Rect(box.X, box.Y - bar, w, box.Height + bar);
                var (head, line, ink, field) = light ? (Color.FromRgb(0xEC, 0xEF, 0xF4), Color.FromRgb(0xC9, 0xD0, 0xDB), Color.FromRgb(0x47, 0x55, 0x69), Colors.White) : (Color.FromRgb(0x23, 0x2B, 0x3A), Color.FromRgb(0x45, 0x50, 0x63), Color.FromRgb(0xCB, 0xD5, 0xE1), Color.FromRgb(0x14, 0x1A, 0x26));
                dc.PushClip(new RectangleGeometry(whole, corner, corner));
                dc.DrawRectangle(Fill(head), null, new Rect(whole.X, whole.Y, w, bar + 1));
                content(box);
                dc.Pop();
                double middle = whole.Y + bar / 2;
                if (browser)
                {
                    foreach (var (c, i) in new[] { Color.FromRgb(0xF0, 0x6A, 0x6A), Color.FromRgb(0xF2, 0xB9, 0x4B), Color.FromRgb(0x5F, 0xC4, 0x7C) }.Select((c, i) => (c, i)))
                        dc.DrawEllipse(Fill(c), null, new Point(whole.X + (26 + i * 24) * u, middle), 7.5 * u, 7.5 * u);
                    var address = new Rect(whole.X + 112 * u, middle - 17 * u, Math.Max(10, w - 170 * u), 34 * u);
                    dc.DrawRoundedRectangle(Fill(field), null, address, 17 * u, 17 * u);
                    DrawLineIcon(dc, "lock", new Rect(address.X + 12 * u, middle - 9 * u, 18 * u, 18 * u), ink, 1, 2.4);
                    if (title is { Length: > 0 }) { var t = Text(title, 20 * u, Fill(ink), Regular, address.Width - 60 * u, 1); Put(dc, t, new Point(address.X + 38 * u, middle - t.Height / 2)); }
                }
                else
                {
                    if (title is { Length: > 0 }) { var t = Text(title, 21 * u, Fill(ink), SemiBold, w - 190 * u, 1); Put(dc, t, new Point(whole.X + 20 * u, middle - t.Height / 2)); }
                    var pen = Line(ink, 1.8 * u);
                    double x = whole.Right - 30 * u, q = 6.5 * u;
                    dc.DrawLine(pen, new Point(x - q, middle - q), new Point(x + q, middle + q));
                    dc.DrawLine(pen, new Point(x + q, middle - q), new Point(x - q, middle + q));
                    dc.DrawRectangle(null, pen, new Rect(x - 46 * u - q, middle - q, q * 2, q * 2));
                    dc.DrawLine(pen, new Point(x - 92 * u - q, middle), new Point(x - 92 * u + q, middle));
                }
                dc.DrawRoundedRectangle(null, new Pen(Fill(line), 1.5 * u), whole, corner, corner);
                return whole;
            }
        }
    }

    /// <summary>Two pictures of the same thing, with a line between them that slides.</summary>
    private Rect DrawCompare(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        if (PictureOf(n) is not { } before || PictureOf(n, second: true) is not { } after) return Rect.Empty;
        double w = (double.IsFinite(n.S.Width) ? n.S.Width : 0.7) * _width * n.S.Size, h = double.IsFinite(n.S.Height) ? n.S.Height * _height * n.S.Size : w * before.Height / Math.Max(1, before.Width);
        if (h > _height * 0.86 && !double.IsFinite(n.S.Height)) { w *= _height * 0.86 / h; h = _height * 0.86; }
        var box = new Rect(-w / 2, -h / 2, w, h);
        double at = Math.Clamp(n.S.Value, 0, 1), x = box.X + w * at, r = (e.Radius ?? 14) * U;
        dc.PushClip(new RectangleGeometry(box, r, r));
        // Before is on the left of the line, after on its right.
        dc.PushClip(new RectangleGeometry(new Rect(box.X, box.Y, Math.Max(0, x - box.X), h)));
        DrawCovering(dc, before, box);
        dc.Pop();
        dc.PushClip(new RectangleGeometry(new Rect(x, box.Y, Math.Max(0, box.Right - x), h)));
        DrawCovering(dc, after, box);
        dc.Pop();
        var words = e.Labels ?? new() { "Before", "After" };
        for (int side = 0; side < Math.Min(2, words.Count); side++)
        {
            var t = Text(words[side], 28 * U, Brushes.White, SemiBold, w * 0.4, 1);
            double pw = t.Width + 32 * U, ph = t.Height + 14 * U, room = side == 0 ? x - box.X : box.Right - x, shown = Math.Clamp((room - pw - 30 * U) / (40 * U), 0, 1);
            if (shown <= 0) continue;
            var pill = new Rect(side == 0 ? box.X + 20 * U : box.Right - 20 * U - pw, box.Y + 20 * U, pw, ph);
            dc.PushOpacity(shown);
            dc.DrawRoundedRectangle(Fill(Color.FromArgb(0xD0, 0x0B, 0x11, 0x1C)), null, pill, ph / 2, ph / 2);
            Put(dc, t, new Point(pill.X + 16 * U, pill.Y + 7 * U));
            dc.Pop();
        }
        dc.Pop();
        double grip = Math.Min(1, Math.Min(at, 1 - at) / 0.02);
        if (grip > 0)
        {
            dc.PushOpacity(grip);
            dc.DrawLine(new Pen(Fill(Color.FromArgb(0x50, 0, 0, 0)), 9 * U), new Point(x, box.Y), new Point(x, box.Bottom));
            dc.DrawLine(new Pen(Brushes.White, 4 * U), new Point(x, box.Y), new Point(x, box.Bottom));
            dc.DrawEllipse(Fill(Color.FromArgb(0x40, 0, 0, 0)), null, new Point(x, 3 * U), 30 * U, 30 * U);
            dc.DrawEllipse(Brushes.White, null, new Point(x, 0), 27 * U, 27 * U);
            var pen = Line(Ink, 4 * U);
            foreach (int s in new[] { -1, 1 })
            {
                dc.DrawLine(pen, new Point(x + s * 8 * U, -7 * U), new Point(x + s * 15 * U, 0));
                dc.DrawLine(pen, new Point(x + s * 15 * U, 0), new Point(x + s * 8 * U, 7 * U));
            }
            dc.Pop();
        }
        return box;
    }

    // ------------------------------------------------------------------ names, reminders, stickers and the logo

    private Rect DrawLowerThird(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        double k = U * n.S.Size, grow = VideoPlan.Ease(Math.Clamp(n.Age / 0.45, 0, 1)) * (1 - VideoPlan.Ease(Math.Clamp(n.Out * 1.2, 0, 1))), late = VideoPlan.Ease(Math.Clamp((n.Age - 0.2) / 0.45, 0, 1)) * (1 - VideoPlan.Ease(Math.Clamp(n.Out * 2, 0, 1)));
        string? role = e.Items is { Count: > 0 } ? e.Items[0] : null, link = e.Items is { Count: > 1 } ? e.Items[1] : null;
        string style = e.Style ?? "bar";
        bool right = e.Align == "right";
        var accent = Tone(n, Accent);
        var boxed = style == "box";
        var name = Text(TitleWords(e.Text), 46 * k, boxed ? ContrastOn(accent) : Brushes.White, FaceOf(e.Font, Bold), _width * 0.6, 1);
        var second = role is { Length: > 0 } ? Text(role, 30 * k, Fill(Color.FromRgb(0xD5, 0xDC, 0xE6)), SemiBold, _width * 0.6, 1) : null;
        var third = link is { Length: > 0 } ? Text(link, 26 * k, Fill(boxed || style == "line" ? Color.FromRgb(0xD5, 0xDC, 0xE6) : Mix(accent, Colors.White, 0.25)), Regular, _width * 0.6, 1) : null;
        double pad = 24 * k, w = Math.Max(name.Width, Math.Max(second?.Width ?? 0, third?.Width ?? 0)) + pad * 2, low = (second?.Height ?? 0) + (third?.Height ?? 0) + (second is null && third is null ? 0 : 14 * k), h = name.Height + 18 * k + low;
        // Its place is its outer end: the left one, or the right one when it stands on the right.
        var box = new Rect(right ? -w - 10 * k : 0, -h / 2, w + 10 * k, h);
        double x = right ? box.X : box.X + 10 * k;
        var dark = ColourOf(e.Fill, Color.FromArgb(0xE0, 0x0F, 0x17, 0x2A));
        void Row(FormattedText t, double y) => Put(dc, t, new Point(right ? x + w - pad - t.Width : x + pad, y));
        switch (style)
        {
            case "box":
            {
                // Two plates, the second sliding out from under the first.
                double top = name.Height + 18 * k;
                if (low > 0)
                {
                    dc.PushClip(new RectangleGeometry(new Rect(x - 4, box.Y + top - 1, w + 8, low + 8 * k)));
                    dc.PushTransform(new TranslateTransform(0, -(1 - late) * low));
                    dc.DrawRectangle(Fill(dark), null, new Rect(x, box.Y + top, w, low));
                    if (second is not null) Row(second, box.Y + top + 5 * k);
                    if (third is not null) Row(third, box.Y + top + 5 * k + (second?.Height ?? 0));
                    dc.Pop();
                    dc.Pop();
                }
                dc.PushClip(new RectangleGeometry(new Rect(right ? x + w * (1 - grow) : x, box.Y, w * grow, top)));
                dc.DrawRectangle(Fill(accent), null, new Rect(x, box.Y, w, top));
                Row(name, box.Y + 9 * k);
                dc.Pop();
                break;
            }
            case "line":
            {
                double y = box.Y + name.Height + 8 * k;
                dc.PushClip(new RectangleGeometry(new Rect(x, box.Y - 6 * k, w, name.Height + 12 * k)));
                dc.PushOpacity(late);
                dc.PushTransform(new TranslateTransform(0, (1 - late) * name.Height));
                Shadowed(name, box.Y);
                dc.Pop();
                dc.Pop();
                dc.Pop();
                double length = (w - pad) * grow;
                dc.DrawRoundedRectangle(Fill(accent), null, new Rect(right ? x + w - pad - length : x + pad, y, Math.Max(0, length), 5 * k), 2.5 * k, 2.5 * k);
                dc.PushOpacity(late);
                if (second is not null) Shadowed(second, y + 12 * k);
                if (third is not null) Shadowed(third, y + 12 * k + (second?.Height ?? 0));
                dc.Pop();
                break;
            }
            default:
            {
                double tall = h * grow;
                dc.PushClip(new RectangleGeometry(new Rect(right ? x + w * (1 - late) : x, box.Y, w * late, h)));
                dc.DrawRoundedRectangle(Fill(dark), null, new Rect(right ? x : x - 12 * k, box.Y, w + 12 * k, h), 12 * k, 12 * k);
                Row(name, box.Y + 7 * k);
                if (second is not null) Row(second, box.Y + 7 * k + name.Height);
                if (third is not null) Row(third, box.Y + 7 * k + name.Height + (second?.Height ?? 0));
                dc.Pop();
                dc.DrawRoundedRectangle(Fill(accent), null, new Rect(right ? x + w : box.X, box.Y + (h - tall) / 2, 10 * k, tall), 5 * k, 5 * k);
                break;
            }
        }
        return box;

        void Shadowed(FormattedText t, double y)
        {
            double tx = right ? x + w - pad - t.Width : x + pad;
            var shape = t.BuildGeometry(new Point(tx, y + 2 * k));
            dc.DrawGeometry(Fill(Color.FromArgb(0x70, 0, 0, 0)), new Pen(Fill(Color.FromArgb(0x38, 0, 0, 0)), 5 * k) { LineJoin = PenLineJoin.Round }, shape);
            Put(dc, t, new Point(tx, y));
        }
    }

    /// <summary>
    /// A small reminder: a pointer presses the like sign, then the subscribe button, which turns quiet as the bell rings.
    /// </summary>
    private Rect DrawReminder(DrawingContext dc, ElementNow n)
    {
        double k = U * n.S.Size, t = n.Age, press1 = 0.95, press2 = 1.75;
        var accent = Tone(n, Color.FromRgb(0xE1, 0x1D, 0x48));
        string before = n.E.Text is { Length: > 0 } own ? own : "Subscribe", after = n.E.Items is { Count: > 0 } said ? said[0] : before == "Subscribe" ? "Subscribed" : before;
        bool liked = t >= press1, done = t >= press2;
        var words = Text(done ? after : before, 32 * k, done ? Fill(Color.FromRgb(0x33, 0x41, 0x55)) : ContrastOn(accent), Bold, 100_000, 1);
        double widest = Math.Max(Text(before, 32 * k, Brushes.White, Bold, 100_000, 1).Width, Text(after, 32 * k, Brushes.White, Bold, 100_000, 1).Width);
        double h = 92 * k, like = 74 * k, button = widest + 118 * k, w = like + button + 54 * k;
        var box = new Rect(-w / 2, -h / 2, w, h);
        dc.DrawRoundedRectangle(Fill(Color.FromArgb(0x38, 0, 0, 0)), null, new Rect(box.X, box.Y + 5 * k, w, h), h / 2, h / 2);
        dc.DrawRoundedRectangle(Brushes.White, null, box, h / 2, h / 2);
        double Squeeze(double at) => 1 - 0.12 * Math.Exp(-Math.Pow((t - at) / 0.07, 2)) + (t > at ? 0.10 * Math.Exp(-(t - at) * 6) * Math.Sin((t - at) * 22) : 0);
        var hand = new Point(box.X + 18 * k + like / 2, 0);
        double s1 = Squeeze(press1);
        dc.PushTransform(new ScaleTransform(s1, s1, hand.X, hand.Y));
        DrawLineIcon(dc, "like", new Rect(hand.X - 25 * k, -26 * k, 50 * k, 50 * k), liked ? accent : Color.FromRgb(0x47, 0x55, 0x69), 1, 2, liked ? Fill(Faint(accent, 0.25)) : null);
        dc.Pop();
        var plate = new Rect(box.X + like + 32 * k, -31 * k, button, 62 * k);
        var centre = new Point(plate.X + plate.Width / 2, 0);
        double s2 = Squeeze(press2);
        dc.PushTransform(new ScaleTransform(s2, s2, centre.X, centre.Y));
        dc.DrawRoundedRectangle(Fill(done ? Color.FromRgb(0xE2, 0xE8, 0xF0) : accent), null, plate, plate.Height / 2, plate.Height / 2);
        double bell = 34 * k, inner = words.Width + 14 * k + bell, x = centre.X - inner / 2;
        Put(dc, words, new Point(x, -words.Height / 2));
        double ring = done ? 22 * Math.Exp(-(t - press2) * 2.6) * Math.Sin((t - press2) * 26) : 0;
        dc.PushTransform(new RotateTransform(ring, x + words.Width + 14 * k + bell / 2, -bell / 2));
        DrawLineIcon(dc, "bell", new Rect(x + words.Width + 14 * k, -bell / 2, bell, bell), done ? Color.FromRgb(0x33, 0x41, 0x55) : ((SolidColorBrush)ContrastOn(accent)).Color, 1, 2.2);
        dc.Pop();
        dc.Pop();
        // The pointer comes from below, presses both, and goes.
        var start = new Point(box.Right - 20 * k, box.Bottom + 90 * k);
        var one = new Point(hand.X + 10 * k, 12 * k);
        var two = new Point(centre.X + 30 * k, 14 * k);
        double a = Math.Clamp((t - 0.2) / 0.7, 0, 1), b = Math.Clamp((t - press1 - 0.12) / 0.6, 0, 1), c = Math.Clamp((t - press2 - 0.35) / 0.5, 0, 1);
        var tip = start + (one - start) * VideoPlan.Ease(a);
        if (b > 0) tip = one + (two - one) * VideoPlan.Ease(b);
        if (c > 0) tip = two + (start - two) * VideoPlan.Ease(c) * 0.6;
        double seen = Math.Min(1, a * 4) * (1 - c);
        if (seen > 0)
        {
            dc.PushOpacity(seen);
            dc.PushTransform(new MatrixTransform(1.9 * k, 0, 0, 1.9 * k, tip.X, tip.Y));
            dc.DrawGeometry(Brushes.White, Line(Color.FromRgb(0x11, 0x18, 0x27), 1.4), PointerShape);
            dc.Pop();
            dc.Pop();
        }
        return box;
    }

    private static readonly Geometry PointerShape = MadeOnce("M0,0 L0,17 L4.2,13.2 L7,19.6 L9.9,18.4 L7.1,12 L12.6,12 Z");
    private static Geometry MadeOnce(string path) { var g = Geometry.Parse(path); g.Freeze(); return g; }

    /// <summary>Pictures you keep for use as stickers, called by their names.</summary>
    internal static string StickerFolder { get => _stickers ?? Path.Combine(ClickTrail.Core.Storage.AppPaths.Collected, "Stickers"); set => _stickers = value; }
    private static string? _stickers;

    private static string? StickerFile(string name)
    {
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        foreach (var ext in new[] { "", ".png", ".svg", ".jpg", ".jpeg" })
            if (Path.Combine(StickerFolder, name + ext) is var file && File.Exists(file)) return file;
        return null;
    }

    private Rect DrawSticker(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        double side = 150 * U * n.S.Size;
        string? file = e.Image ?? (e.Text is { } name && !EmojiText.HasEmoji(name) ? StickerFile(name) : null);
        if (file is not null && Image(file, side * 1.6) is { } picture)
        {
            double k = side / Math.Max(picture.PixelWidth, picture.PixelHeight), w = picture.PixelWidth * k, h = picture.PixelHeight * k;
            dc.DrawImage(SizedFor(picture, w), new Rect(-w / 2, -h / 2, w, h));
            return new Rect(-w / 2, -h / 2, w, h);
        }
        if (e.Text is { Length: > 0 } icon && Icons.Has(icon))
        {
            DrawLineIcon(dc, icon, new Rect(-side / 2, -side / 2, side, side), Tone(n, AccentFor(n)));
            return new Rect(-side / 2, -side / 2, side, side);
        }
        var laid = Lay(e.Text ?? "", side * 0.8, 100_000, SemiBold, "left", Tone(n, InkOnPaper));
        dc.DrawDrawing(laid.Drawn);
        return laid.Ink;
    }

    /// <summary>The logo as an opening: it lands with a small overshoot, a ring of light runs out from it, and a sheen passes over it.</summary>
    private Rect DrawLogo(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        double w = (double.IsFinite(n.S.Width) ? n.S.Width : 0.28) * _width * n.S.Size;
        if (Image(e.Image ?? C.Brand.Logo, w) is not { } logo) return Rect.Empty;
        double h = w * logo.PixelHeight / Math.Max(1, logo.PixelWidth);
        if (h > _height * 0.5) { w *= _height * 0.5 / h; h = _height * 0.5; }
        var box = new Rect(-w / 2, -h / 2, w, h);
        double t = n.Age, land = new Ease { Name = "back" }.At(Math.Clamp(t / 0.6, 0, 1)), scale = Math.Max(0.01, 0.55 + 0.45 * land), far = Math.Sqrt(w * w + h * h) / 2;
        var c = Tone(n, Accent);
        double out1 = Math.Clamp((t - 0.35) / 0.8, 0, 1);
        if (out1 is > 0 and < 1)
        {
            double r = far * (0.6 + 1.1 * new Ease { Name = "snap" }.At(out1));
            dc.DrawEllipse(null, new Pen(Fill(Faint(c, 0.75 * (1 - out1))), 7 * U * (1 - out1) + 1), new Point(), r, r);
        }
        double glow = Math.Exp(-Math.Pow((t - 0.6) / 0.45, 2)) * 0.55 + 0.12 * Math.Clamp(t / 0.6, 0, 1);
        var light = new RadialGradientBrush(Faint(c, glow), Faint(c, 0)) { RadiusX = 0.5, RadiusY = 0.5 };
        dc.DrawEllipse(light, null, new Point(), far * 1.5, far * 1.5);
        dc.PushTransform(new ScaleTransform(scale, scale));
        double open = VideoPlan.Ease(Math.Clamp(t / 0.55, 0, 1));
        if (open < 1) dc.PushClip(new EllipseGeometry(new Point(), far * 1.05 * open + 1, far * 1.05 * open + 1));
        dc.DrawImage(SizedFor(logo, w), box);
        if (open < 1) dc.Pop();
        double sheen = (t - 0.75) / 0.8;
        if (sheen is > 0 and < 1)
        {
            double band = w * 0.22, x = box.X - band + (w + band * 2) * VideoPlan.Ease(sheen);
            var ray = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(x - band / 2, 0), EndPoint = new Point(x + band / 2, band * 0.4) };
            foreach (var (a, at) in new[] { ((byte)0, 0.0), ((byte)0xA0, 0.5), ((byte)0, 1.0) }) ray.GradientStops.Add(new GradientStop(Color.FromArgb(a, 255, 255, 255), at));
            // Only on the logo itself, not on the clear parts round it.
            dc.PushOpacityMask(new ImageBrush(logo) { ViewportUnits = BrushMappingMode.Absolute, Viewport = box });
            dc.DrawRectangle(ray, null, box);
            dc.Pop();
        }
        dc.Pop();
        return box;
    }

    // ------------------------------------------------------------------ things in the air, and things with weight

    private sealed record Fallen(BodyWorld World, IReadOnlyList<(BodyShape Shape, Geometry? Letter, Color Colour)> Things);
    private readonly Dictionary<BodySettings, Fallen> _fallen = new(ReferenceEqualityComparer.Instance);

    private Rect DrawBodies(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        var b = e.Bodies!;
        double H = _height, w = (e.Width ?? 0.8) * _width, cx = (e.X ?? 0.5) * _width, cy = (e.Y ?? 0.5) * H;
        if (!_fallen.TryGetValue(b, out var fallen))
        {
            var palette = b.Colors is { Count: > 0 } own ? own.Select(c => ColourOf(c, Accent)).ToArray() : new[] { Accent, Color.FromRgb(0x38, 0xBD, 0xF8), Color.FromRgb(0xF4, 0x72, 0xB6), Color.FromRgb(0x4A, 0xDE, 0x80), Color.FromRgb(0xA7, 0x8B, 0xFA) };
            var things = new List<(BodyShape, Geometry?, Color)>();
            var starts = new List<(double, double, double, double)>();
            double left = cx - w / 2, size = 150 * U * (e.Size ?? 1);
            if (b.Kind.Equals("letters", StringComparison.OrdinalIgnoreCase))
            {
                var face = FaceOf(e.Font, Bold);
                var text = b.Text!;
                // The letters fall from where they stand in the word, so the word can still be read as it lands.
                double wide = Text(text, size, Brushes.White, face, 100_000, 1).WidthIncludingTrailingWhitespace;
                if (wide > w * 0.94) { size *= w * 0.94 / wide; wide = w * 0.94; }
                double x = cx - wide / 2;
                int i = 0;
                foreach (char ch in text)
                {
                    var t = Text(ch.ToString(), size, Brushes.White, face, 100_000, 1);
                    double step = t.WidthIncludingTrailingWhitespace;
                    var g = t.BuildGeometry(new Point());
                    var room = g.Bounds;
                    if (!room.IsEmpty && room.Width > 0)
                    {
                        g.Transform = new TranslateTransform(-room.X - room.Width / 2, -room.Y - room.Height / 2);
                        g.Freeze();
                        things.Add((new BodyShape(room.Width / H, room.Height / H, false), g, e.Color is not null || b.Colors is null ? ColourOf(e.Color, InkOnPaper) : palette[i % palette.Length]));
                        starts.Add(((x + room.X + room.Width / 2) / H, -0.12 - room.Height / H / 2 - 0.05 * (i % 2), (ParticleMotion.Pick(b.Seed, i, 1) - 0.5) * 0.5, i * b.Delay));
                        i++;
                    }
                    x += step;
                }
            }
            else
            {
                int count = b.Count ?? 12;
                for (int i = 0; i < count; i++)
                {
                    bool ball = b.Kind.Equals("balls", StringComparison.OrdinalIgnoreCase) || b.Kind.Equals("mixed", StringComparison.OrdinalIgnoreCase) && i % 2 == 1;
                    double k = 0.7 + 0.6 * ParticleMotion.Pick(b.Seed, i, 2), side = size * 0.75 * k / H, tall = ball ? side : side * (0.7 + 0.6 * ParticleMotion.Pick(b.Seed, i, 3));
                    things.Add((new BodyShape(side, tall, ball), null, palette[i % palette.Length]));
                    double at = left + side * H * 0.7 + ParticleMotion.Pick(b.Seed, i, 4) * Math.Max(1, w - side * H * 1.4);
                    starts.Add((at / H, -0.15 - side, (ParticleMotion.Pick(b.Seed, i, 5) - 0.5) * 2.4, i * Math.Max(b.Delay, 0.02)));
                }
            }
            _fallen[b] = fallen = new Fallen(new BodyWorld(things.Select(t => t.Item1).ToList(), starts, b, left / H, (left + w) / H), things);
        }
        var places = fallen.World.At(n.Age);
        for (int i = 0; i < places.Length; i++)
        {
            var (shape, letter, colour) = fallen.Things[i];
            var m = Matrix.Identity;
            m.Rotate(places[i].Turn * 180 / Math.PI);
            m.Translate(places[i].X * H - cx, places[i].Y * H - cy);
            dc.PushTransform(new MatrixTransform(m));
            double bw = shape.Width * H, bh = shape.Height * H;
            if (letter is not null) dc.DrawGeometry(Fill(colour), null, letter);
            else if (shape.Ball)
            {
                dc.DrawEllipse(Fill(colour), null, new Point(), bw / 2, bw / 2);
                dc.DrawEllipse(null, new Pen(Fill(Faint(Colors.White, 0.35)), bw * 0.07), new Point(), bw * 0.33, bw * 0.33);
                dc.DrawLine(new Pen(Fill(Faint(Colors.White, 0.35)), bw * 0.07), new Point(-bw * 0.33, 0), new Point(bw * 0.33, 0));
            }
            else
            {
                dc.DrawRoundedRectangle(Fill(colour), new Pen(Fill(Faint(Colors.Black, 0.22)), 2 * U), new Rect(-bw / 2, -bh / 2, bw, bh), 6 * U, 6 * U);
                dc.DrawRoundedRectangle(Fill(Faint(Colors.White, 0.16)), null, new Rect(-bw / 2 + 5 * U, -bh / 2 + 5 * U, bw - 10 * U, bh * 0.28), 4 * U, 4 * U);
            }
            dc.Pop();
        }
        return new Rect(-w / 2, -cy, w, b.Floor * H);
    }

    private readonly Dictionary<Element, RopeWorld> _ropes = new(ReferenceEqualityComparer.Instance);

    private Rect DrawRope(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        double H = _height, x = (e.X ?? 0.5) * _width / H, y = e.Y ?? 0.5;
        if (!_ropes.TryGetValue(e, out var rope))
        {
            (double, double)? to = e.ToX is { } tx && e.ToY is { } ty ? (tx * _width / H, ty) : null;
            double length = e.Height ?? (to is { } far ? Math.Sqrt(Math.Pow(far.Item1 - x, 2) + Math.Pow(far.Item2 - y, 2)) * 1.12 : 0.4);
            _ropes[e] = rope = new RopeWorld(x, y, to, length, e.Wind ?? 0.25, n.P.Start.GetHashCode() & 0xFF);
        }
        var points = rope.At(n.Age).Select(p => ((p.X - x) * H, (p.Y - y) * H)).ToList();
        var curve = new SmoothPath(points).Points;
        var g = new StreamGeometry();
        using (var c = g.Open()) { c.BeginFigure(new Point(curve[0].X, curve[0].Y), false, false); c.PolyLineTo(curve.Skip(1).Select(p => new Point(p.X, p.Y)).ToList(), true, true); }
        g.Freeze();
        var colour = Tone(n, Color.FromRgb(0xC8, 0x9B, 0x63));
        double thick = (e.Thickness ?? 9) * U;
        dc.DrawGeometry(null, Line(Mix(colour, Colors.Black, 0.35), thick), n.Draw < 1 ? Trimmed(g, 0, n.Draw) : g);
        dc.DrawGeometry(null, Line(colour, thick * 0.62), n.Draw < 1 ? Trimmed(g, 0, n.Draw) : g);
        dc.DrawEllipse(Fill(Mix(colour, Colors.Black, 0.45)), null, new Point(), thick * 0.9, thick * 0.9);
        if (e.ToX is not null) dc.DrawEllipse(Fill(Mix(colour, Colors.Black, 0.45)), null, new Point(points[^1].Item1, points[^1].Item2), thick * 0.9, thick * 0.9);
        else if (e.Text is { Length: > 0 } || e.Icon is not null)
        {
            // Something hung on its free end, turned as the rope is there.
            var (end, last) = (points[^1], points[^3]);
            double turn = Math.Atan2(end.Item1 - last.Item1, end.Item2 - last.Item2) * -180 / Math.PI;
            dc.PushTransform(new TranslateTransform(end.Item1, end.Item2));
            dc.PushTransform(new RotateTransform(turn));
            if (e.Text is { Length: > 0 } words)
            {
                var t = Lay(words, 40 * U * n.S.Size, 0.3 * _width, FaceOf(e.Font, Bold), null, Ink);
                var sign = new Rect(-t.Ink.Width / 2 - 26 * U, 0, t.Ink.Width + 52 * U, t.Ink.Height + 34 * U);
                dc.DrawRoundedRectangle(Fill(ColourOf(e.Fill, Accent)), new Pen(Fill(Faint(Colors.Black, 0.35)), 3 * U), sign, 10 * U, 10 * U);
                dc.PushTransform(new TranslateTransform(0, sign.Height / 2));
                dc.DrawDrawing(t.Drawn);
                dc.Pop();
            }
            else DrawLineIcon(dc, e.Icon!, new Rect(-45 * U * n.S.Size, 0, 90 * U * n.S.Size, 90 * U * n.S.Size), AccentFor(n));
            dc.Pop();
            dc.Pop();
        }
        return new Rect(-thick, -thick, thick * 2, thick * 2);
    }

    /// <summary>Cloth in the wind: a flag held at its left side, or a curtain held along its top ("style": "curtain").</summary>
    private Rect DrawFlag(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        bool curtain = e.Style == "curtain";
        var picture = e.Image is null ? null : Image(e.Image);
        double w = (double.IsFinite(n.S.Width) ? n.S.Width : curtain ? 0.24 : 0.3) * _width, h = double.IsFinite(n.S.Height) ? n.S.Height * _height : picture is not null ? w * picture.PixelHeight / Math.Max(1, picture.PixelWidth) : curtain ? w * 1.5 : w * 0.64;
        var box = new Rect(-w / 2, -h / 2, w, h);
        var flat = new DrawingGroup();
        using (var d = flat.Open())
        {
            if (Whole(picture) is { } printed) DrawCovering(d, printed, box);
            else
            {
                var one = Tone(n, Accent);
                if (e.Color2 is { } two && !curtain)
                {
                    d.DrawRectangle(Fill(one), null, new Rect(box.X, box.Y, w, h / 2 + 1));
                    d.DrawRectangle(Fill(ColourOf(two, one)), null, new Rect(box.X, 0, w, h / 2));
                }
                else d.DrawRectangle(e.Color2 is { } low ? new LinearGradientBrush(one, ColourOf(low, one), 90) : Fill(one), null, box);
                if (e.Text is { Length: > 0 } words)
                {
                    var t = Lay(words, h * 0.26, w * 0.86, FaceOf(e.Font, Bold), null, ((SolidColorBrush)ContrastOn(one)).Color);
                    d.DrawDrawing(t.Drawn);
                }
            }
        }
        double wind = e.Wind ?? 1, at = Math.Round(n.Age, 4), tall = h, wide = w;
        double room = curtain ? w * 0.14 : h * 0.16;
        if (OwnPicture(flat, "flag " + ItemName(n.Scene, n.P), FormattableString.Invariant($"flag|{at:R}|{wind:R}|{curtain}|{w:R}|{h:R}"), room, 1, (px, pw, ph) => Waved(px, pw, ph, (pw - wide) / 2, (ph - tall) / 2, wide, tall, at, wind, curtain)) is { } cloth)
            dc.DrawImage(cloth.Picture, cloth.At);
        if (curtain)
        {
            var rail = new Rect(box.X - w * 0.06, box.Y - 14 * U, w * 1.12, 14 * U);
            dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0xC9, 0xD0, 0xDB), Color.FromRgb(0x7D, 0x86, 0x96), 90), null, rail, 7 * U, 7 * U);
            return Rect.Union(box, rail);
        }
        double pole = 12 * U, foot = h * 0.9;
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0xD5, 0xDB, 0xE4), Color.FromRgb(0x83, 0x8C, 0x9C), 0), null, new Rect(box.X - pole, box.Y - pole, pole, h + foot), pole / 2, pole / 2);
        dc.DrawEllipse(Fill(Color.FromRgb(0xE8, 0xC2, 0x5A)), null, new Point(box.X - pole / 2, box.Y - pole), pole * 0.9, pole * 0.9);
        return new Rect(box.X - pole, box.Y - pole, w + pole, h + foot);
    }

    /// <summary>The flat cloth's pixels moved into waves, with light on the side of each wave turned to it.</summary>
    private static byte[] Waved(byte[] px, int pw, int ph, double x0, double y0, double w, double h, double t, double wind, bool curtain)
    {
        var to = new byte[px.Length];
        Parallel.For(0, ph, y =>
        {
            for (int x = 0; x < pw; x++)
            {
                double u, v, dx, dy, light;
                if (curtain)
                {
                    // Held along the top: folds across it, and a sway that grows towards its foot.
                    u = Math.Clamp((y - y0) / h, 0, 1); v = (x - x0) / w;
                    double sway = Motion.Wander(t * 0.45 * (0.6 + wind), 5) * 0.09 * wind * u * u * w, fold = v * 2 * Math.PI * 4.5;
                    dx = sway + Math.Sin(fold * 0.5 - t * 1.7 * wind + u * 2.2) * 0.012 * w * u * wind; dy = 0;
                    light = 0.55 * Math.Cos(fold + Math.Sin(t * 1.1 * wind + u * 1.7) * 0.7 * u);
                }
                else
                {
                    u = Math.Clamp((x - x0) / w, 0, 1); v = Math.Clamp((y - y0) / h, 0, 1);
                    var (fx, fy, fl) = FlagMotion.At(u, v, t, wind);
                    (dx, dy, light) = (fx * h, fy * h, fl);
                }
                double sx = x - dx, sy = y - dy;
                int ix = (int)Math.Floor(sx), iy = (int)Math.Floor(sy);
                if (ix < 0 || iy < 0 || ix >= pw - 1 || iy >= ph - 1) continue;
                double ax = sx - ix, ay = sy - iy;
                int a = (iy * pw + ix) * 4, b = a + 4, c = a + pw * 4, d = c + 4, o = (y * pw + x) * 4;
                double shade = 1 + light * 0.26, alpha = One(3);
                to[o + 3] = (byte)(alpha + 0.5);
                for (int k = 0; k < 3; k++) to[o + k] = (byte)Math.Clamp(One(k) * shade + Math.Max(0, light - 0.55) * 34 * alpha / 255, 0, alpha + 0.49);
                double One(int k) => (px[a + k] * (1 - ax) + px[b + k] * ax) * (1 - ay) + (px[c + k] * (1 - ax) + px[d + k] * ax) * ay;
            }
        });
        return to;
    }
}
