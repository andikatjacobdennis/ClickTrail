using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace ClickTrail.Windows;

/// <summary>
/// Draws an SVG picture (the common subset: shapes, paths, text, groups, transforms, solid colours, linear and
/// radial gradients, opacity, dashes, and use) as a bitmap, so videos can carry pictures drawn for them, sharp at any
/// size. Scripts, style sheets, filters, masks and outside references are ignored.
/// </summary>
public static partial class SvgPicture
{
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";

    /// <summary>Reads an SVG file and draws it with its longest side <paramref name="longestSide"/> pixels.</summary>
    public static BitmapSource Load(string path, int longestSide) => Render(File.ReadAllText(path), longestSide);

    public static BitmapSource Render(string svg, int longestSide)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(svg), settings);
        var root = XDocument.Load(reader).Root ?? throw new FormatException("The picture is empty.");
        var box = ViewBox(root);
        double scale = Math.Max(1, longestSide) / Math.Max(box.Width, box.Height);
        int w = Math.Max(1, (int)Math.Round(box.Width * scale)), h = Math.Max(1, (int)Math.Round(box.Height * scale));

        var ids = root.Descendants().Where(e => e.Attribute("id") is not null)
            .GroupBy(e => e.Attribute("id")!.Value).ToDictionary(g => g.Key, g => g.First());
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, -box.X * scale, -box.Y * scale));
            var drawing = new Painter(dc, ids);
            drawing.Children(root, Style.Default, 0);
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static Rect ViewBox(XElement root)
    {
        var numbers = Numbers(root.Attribute("viewBox")?.Value);
        if (numbers.Count == 4 && numbers[2] > 0 && numbers[3] > 0) return new Rect(numbers[0], numbers[1], numbers[2], numbers[3]);
        double w = Length(root.Attribute("width")?.Value, 0, 300), h = Length(root.Attribute("height")?.Value, 0, 150);
        return new Rect(0, 0, w > 0 ? w : 300, h > 0 ? h : 150);
    }

    // ------------------------------------------------------------------ styles

    private sealed record Style(string Fill, string Stroke, double StrokeWidth, double FillOpacity, double StrokeOpacity, string FillRule,
        string LineCap, string LineJoin, string? Dashes, double FontSize, string FontFamily, string FontWeight, string FontStyle, string Anchor)
    {
        public static readonly Style Default = new("black", "none", 1, 1, 1, "nonzero", "butt", "miter", null, 16, "Segoe UI", "normal", "normal", "start");

        public Style With(XElement e)
        {
            var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in e.Attributes()) if (a.Name.Namespace == XNamespace.None) props[a.Name.LocalName] = a.Value.Trim();
            if (e.Attribute("style")?.Value is { } css)
                foreach (var part in css.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    int colon = part.IndexOf(':');
                    if (colon > 0) props[part[..colon].Trim()] = part[(colon + 1)..].Trim();
                }
            string Get(string name, string fallback) => props.TryGetValue(name, out var v) && v.Length > 0 && v != "inherit" ? v : fallback;
            double fontSize = Length(Get("font-size", ""), FontSize, FontSize);
            return new Style(Get("fill", Fill), Get("stroke", Stroke), Length(Get("stroke-width", ""), FontSize, StrokeWidth),
                Fraction(Get("fill-opacity", ""), FillOpacity), Fraction(Get("stroke-opacity", ""), StrokeOpacity), Get("fill-rule", FillRule),
                Get("stroke-linecap", LineCap), Get("stroke-linejoin", LineJoin), props.TryGetValue("stroke-dasharray", out var d) ? (d == "none" ? null : d) : Dashes,
                fontSize, Get("font-family", FontFamily), Get("font-weight", FontWeight), Get("font-style", FontStyle), Get("text-anchor", Anchor));
        }

        public static double Opacity(XElement e)
        {
            string? v = e.Attribute("opacity")?.Value;
            if (v is null && e.Attribute("style")?.Value is { } css)
                foreach (var part in css.Split(';'))
                    if (part.Split(':') is [var k, var val] && k.Trim() == "opacity") v = val;
            return Fraction(v, 1);
        }
    }

    // ------------------------------------------------------------------ drawing

    private sealed class Painter(DrawingContext dc, Dictionary<string, XElement> ids)
    {
        private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal)
        { "defs", "title", "desc", "metadata", "style", "script", "linearGradient", "radialGradient", "clipPath", "mask", "filter", "pattern", "symbol", "marker" };

        public void Children(XElement parent, Style style, int depth)
        {
            if (depth > 40) return;
            foreach (var child in parent.Elements()) Element(child, style, depth + 1);
        }

        private void Element(XElement e, Style inherited, int depth)
        {
            string name = e.Name.LocalName;
            if (Skipped.Contains(name)) return;
            if (e.Attribute("display")?.Value == "none" || e.Attribute("visibility")?.Value == "hidden") return;
            var style = inherited.With(e);
            int pushed = 0;
            if (e.Attribute("transform")?.Value is { } t) { dc.PushTransform(new MatrixTransform(Transform(t))); pushed++; }
            double opacity = Style.Opacity(e);
            if (opacity < 1 && OnePaint(e, style))
            {
                // A shape with only a fill or only an outline looks the same with its colour made fainter, and that
                // is far quicker to draw than a see-through layer of its own (a picture may have hundreds of them).
                style = style with { FillOpacity = style.FillOpacity * opacity, StrokeOpacity = style.StrokeOpacity * opacity };
            }
            else if (opacity < 1) { dc.PushOpacity(opacity); pushed++; }
            try
            {
                switch (name)
                {
                    case "svg":
                    case "g":
                    case "a":
                        Children(e, style, depth);
                        break;
                    case "use":
                        var href = (e.Attribute(Xlink + "href") ?? e.Attribute("href"))?.Value;
                        if (href is { Length: > 1 } && href[0] == '#' && ids.TryGetValue(href[1..], out var target) && !target.AncestorsAndSelf().Contains(e))
                        {
                            dc.PushTransform(new TranslateTransform(Num(e, "x"), Num(e, "y")));
                            if (target.Name.LocalName == "symbol") Children(target, style.With(target), depth);
                            else Element(target, style, depth);
                            dc.Pop();
                        }
                        break;
                    case "text":
                        Text(e, style);
                        break;
                    default:
                        if (Shape(e) is { } geometry)
                        {
                            if (geometry is PathGeometry pg) pg.FillRule = style.FillRule == "evenodd" ? FillRule.EvenOdd : FillRule.Nonzero;
                            dc.DrawGeometry(name == "line" ? null : Paint(style.Fill, style.FillOpacity), Pen(style), geometry);
                        }
                        break;
                }
            }
            finally
            {
                for (int i = 0; i < pushed; i++) dc.Pop();
            }
        }

        /// <summary>A plain shape painted once: a fill and no outline, or an outline and no fill.</summary>
        private bool OnePaint(XElement e, Style style)
        {
            if (e.Name.LocalName is not ("rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon" or "path")) return false;
            bool fill = e.Name.LocalName != "line" && Paint(style.Fill, style.FillOpacity) is not null;
            bool stroke = Pen(style) is not null;
            return fill != stroke;
        }

        private static Geometry? Shape(XElement e)
        {
            switch (e.Name.LocalName)
            {
                case "rect":
                {
                    double w = Num(e, "width"), h = Num(e, "height");
                    if (w <= 0 || h <= 0) return null;
                    double rx = Num(e, "rx", -1), ry = Num(e, "ry", -1);
                    if (rx < 0) rx = Math.Max(0, ry);
                    if (ry < 0) ry = rx;
                    return new RectangleGeometry(new Rect(Num(e, "x"), Num(e, "y"), w, h), Math.Min(rx, w / 2), Math.Min(ry, h / 2));
                }
                case "circle":
                {
                    double r = Num(e, "r");
                    return r > 0 ? new EllipseGeometry(new Point(Num(e, "cx"), Num(e, "cy")), r, r) : null;
                }
                case "ellipse":
                {
                    double rx = Num(e, "rx"), ry = Num(e, "ry");
                    return rx > 0 && ry > 0 ? new EllipseGeometry(new Point(Num(e, "cx"), Num(e, "cy")), rx, ry) : null;
                }
                case "line":
                    return new LineGeometry(new Point(Num(e, "x1"), Num(e, "y1")), new Point(Num(e, "x2"), Num(e, "y2")));
                case "polyline":
                case "polygon":
                {
                    var n = Numbers(e.Attribute("points")?.Value);
                    if (n.Count < 4) return null;
                    var points = new List<Point>();
                    for (int i = 0; i + 1 < n.Count; i += 2) points.Add(new Point(n[i], n[i + 1]));
                    var figure = new PathFigure { StartPoint = points[0], IsClosed = e.Name.LocalName == "polygon" };
                    figure.Segments.Add(new PolyLineSegment(points.Skip(1), true));
                    return new PathGeometry(new[] { figure });
                }
                case "path":
                    return e.Attribute("d")?.Value is { Length: > 0 } d ? PathData(d) : null;
                default:
                    return null;
            }
        }

        private Pen? Pen(Style s)
        {
            if (s.StrokeWidth <= 0 || Paint(s.Stroke, s.StrokeOpacity) is not { } brush) return null;
            var pen = new Pen(brush, s.StrokeWidth)
            {
                StartLineCap = Cap(s.LineCap), EndLineCap = Cap(s.LineCap), DashCap = Cap(s.LineCap),
                LineJoin = s.LineJoin switch { "round" => PenLineJoin.Round, "bevel" => PenLineJoin.Bevel, _ => PenLineJoin.Miter },
            };
            var dashes = Numbers(s.Dashes);
            if (dashes.Count > 0 && dashes.Any(v => v > 0))
                pen.DashStyle = new DashStyle(dashes.Select(v => v / s.StrokeWidth), 0);
            return pen;

            static PenLineCap Cap(string c) => c switch { "round" => PenLineCap.Round, "square" => PenLineCap.Square, _ => PenLineCap.Flat };
        }

        private Brush? Paint(string paint, double opacity)
        {
            if (paint is "none" or "transparent") return null;
            var url = UrlRegex().Match(paint);
            if (url.Success)
            {
                if (ids.TryGetValue(url.Groups[1].Value, out var g) && Gradient(g, opacity) is { } gradient) return gradient;
                string fallback = paint[(url.Index + url.Length)..].Trim();
                return fallback.Length > 0 ? Paint(fallback, opacity) : null;
            }
            if (ParseColour(paint) is not { } c) return null;
            var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * Math.Clamp(opacity, 0, 1)), c.R, c.G, c.B));
            brush.Freeze();
            return brush;
        }

        private Brush? Gradient(XElement g, double opacity)
        {
            var stopsFrom = g;
            for (int hop = 0; hop < 5 && !stopsFrom.Elements().Any(s => s.Name.LocalName == "stop"); hop++)
            {
                var href = (stopsFrom.Attribute(Xlink + "href") ?? stopsFrom.Attribute("href"))?.Value;
                if (href is not { Length: > 1 } || !ids.TryGetValue(href[1..], out var next)) break;
                stopsFrom = next;
            }
            var stops = new GradientStopCollection();
            foreach (var s in stopsFrom.Elements().Where(s => s.Name.LocalName == "stop"))
            {
                string colour = s.Attribute("stop-color")?.Value ?? StyleValue(s, "stop-color") ?? "black";
                double a = Fraction(s.Attribute("stop-opacity")?.Value ?? StyleValue(s, "stop-opacity"), 1) * opacity;
                var c = ParseColour(colour) ?? Colors.Black;
                stops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(c.A * Math.Clamp(a, 0, 1)), c.R, c.G, c.B),
                    Math.Clamp(Fraction(s.Attribute("offset")?.Value, 0), 0, 1)));
            }
            if (stops.Count == 0) return null;
            bool user = g.Attribute("gradientUnits")?.Value == "userSpaceOnUse";
            var mode = user ? BrushMappingMode.Absolute : BrushMappingMode.RelativeToBoundingBox;
            double P(string name, double fallback) => g.Attribute(name)?.Value is { } v ? Length(v, 1, fallback) : fallback;
            GradientBrush brush;
            if (g.Name.LocalName == "linearGradient")
                brush = new LinearGradientBrush(stops, new Point(P("x1", 0), P("y1", 0)), new Point(P("x2", 1), P("y2", 0)));
            else
            {
                double cx = P("cx", 0.5), cy = P("cy", 0.5), r = P("r", 0.5);
                brush = new RadialGradientBrush(stops) { Center = new Point(cx, cy), GradientOrigin = new Point(P("fx", cx), P("fy", cy)), RadiusX = r, RadiusY = r };
            }
            brush.MappingMode = mode;
            if (g.Attribute("gradientTransform")?.Value is { } gt) brush.Transform = new MatrixTransform(Transform(gt));
            brush.Freeze();
            return brush;
        }

        private static string? StyleValue(XElement e, string name)
        {
            if (e.Attribute("style")?.Value is not { } css) return null;
            foreach (var part in css.Split(';'))
                if (part.Split(':', 2) is [var k, var v] && k.Trim() == name) return v.Trim();
            return null;
        }

        private void Text(XElement e, Style style)
        {
            double x = Num(e, "x"), y = Num(e, "y");
            foreach (var node in e.Nodes())
            {
                if (node is XText t) x += Run(t.Value, x, y, style);
                else if (node is XElement span && span.Name.LocalName == "tspan")
                {
                    var s = style.With(span);
                    if (span.Attribute("x") is not null) x = Num(span, "x");
                    if (span.Attribute("y") is not null) y = Num(span, "y");
                    x += Length(span.Attribute("dx")?.Value, s.FontSize, 0);
                    y += Length(span.Attribute("dy")?.Value, s.FontSize, 0);
                    x += Run(span.Value, x, y, s);
                }
            }
        }

        private double Run(string raw, double x, double y, Style s)
        {
            string text = WhitespaceRegex().Replace(raw, " ");
            if (text.Trim().Length == 0) return 0;
            var family = new FontFamily(s.FontFamily.Split(',')[0].Trim().Trim('\'', '"') is { Length: > 0 } f && f is not ("sans-serif" or "serif" or "monospace")
                ? f : s.FontFamily.Contains("monospace") ? "Consolas" : "Segoe UI");
            var weight = s.FontWeight switch
            {
                "bold" or "700" or "800" or "900" or "bolder" => FontWeights.Bold,
                "600" => FontWeights.SemiBold,
                "300" or "200" or "100" or "lighter" => FontWeights.Light,
                _ => FontWeights.Normal,
            };
            var face = new Typeface(family, s.FontStyle == "italic" ? FontStyles.Italic : FontStyles.Normal, weight, FontStretches.Normal);
            var brush = Paint(s.Fill, s.FillOpacity) ?? Brushes.Transparent;
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, Math.Max(1, s.FontSize), brush, 1.0);
            double width = formatted.WidthIncludingTrailingWhitespace;
            double left = s.Anchor switch { "middle" => x - width / 2, "end" => x - width, _ => x };
            dc.DrawText(formatted, new Point(left, y - formatted.Baseline));
            return s.Anchor == "start" ? width : 0;
        }
    }

    // ------------------------------------------------------------------ path data

    /// <summary>SVG path data (M, L, H, V, C, S, Q, T, A, Z, absolute and relative) as a geometry.</summary>
    public static PathGeometry PathData(string d)
    {
        var geometry = new PathGeometry();
        var r = new Reader(d);
        PathFigure? figure = null;
        Point cur = default, start = default, control = default;
        char cmd = ' ', last = ' ';

        void Begin(Point p)
        {
            figure = new PathFigure { StartPoint = p, IsFilled = true };
            geometry.Figures.Add(figure);
        }
        void Ensure() { if (figure is null || figure.IsClosed) Begin(cur); }

        while (r.More())
        {
            if (r.Command() is { } c) cmd = c;
            else if (cmd == ' ') break;
            bool rel = char.IsLower(cmd);
            Point Pt() { double x = r.Number(), y = r.Number(); return rel ? new Point(cur.X + x, cur.Y + y) : new Point(x, y); }
            char upper = char.ToUpperInvariant(cmd);
            switch (upper)
            {
                case 'M':
                    cur = start = Pt();
                    Begin(cur);
                    cmd = rel ? 'l' : 'L';
                    break;
                case 'L':
                {
                    var p = Pt(); Ensure();
                    figure!.Segments.Add(new LineSegment(p, true)); cur = p;
                    break;
                }
                case 'H':
                {
                    double x = r.Number(); Ensure();
                    var p = new Point(rel ? cur.X + x : x, cur.Y);
                    figure!.Segments.Add(new LineSegment(p, true)); cur = p;
                    break;
                }
                case 'V':
                {
                    double y = r.Number(); Ensure();
                    var p = new Point(cur.X, rel ? cur.Y + y : y);
                    figure!.Segments.Add(new LineSegment(p, true)); cur = p;
                    break;
                }
                case 'C':
                {
                    var c1 = Pt(); var c2 = Pt(); var p = Pt(); Ensure();
                    figure!.Segments.Add(new BezierSegment(c1, c2, p, true)); control = c2; cur = p;
                    break;
                }
                case 'S':
                {
                    var c1 = last is 'C' or 'S' ? new Point(2 * cur.X - control.X, 2 * cur.Y - control.Y) : cur;
                    var c2 = Pt(); var p = Pt(); Ensure();
                    figure!.Segments.Add(new BezierSegment(c1, c2, p, true)); control = c2; cur = p;
                    break;
                }
                case 'Q':
                {
                    var c1 = Pt(); var p = Pt(); Ensure();
                    figure!.Segments.Add(new QuadraticBezierSegment(c1, p, true)); control = c1; cur = p;
                    break;
                }
                case 'T':
                {
                    var c1 = last is 'Q' or 'T' ? new Point(2 * cur.X - control.X, 2 * cur.Y - control.Y) : cur;
                    var p = Pt(); Ensure();
                    figure!.Segments.Add(new QuadraticBezierSegment(c1, p, true)); control = c1; cur = p;
                    break;
                }
                case 'A':
                {
                    double rx = Math.Abs(r.Number()), ry = Math.Abs(r.Number()), rotation = r.Number();
                    bool large = r.Flag(), sweep = r.Flag();
                    var p = Pt(); Ensure();
                    figure!.Segments.Add(rx == 0 || ry == 0
                        ? new LineSegment(p, true)
                        : new ArcSegment(p, new Size(rx, ry), rotation, large, sweep ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true));
                    cur = p;
                    break;
                }
                case 'Z':
                    if (figure is not null) figure.IsClosed = true;
                    cur = start;
                    break;
                default:
                    return geometry; // not path data
            }
            last = upper;
        }
        return geometry;
    }

    private sealed class Reader(string text)
    {
        private int _i;

        private void Skip() { while (_i < text.Length && (char.IsWhiteSpace(text[_i]) || text[_i] == ',')) _i++; }

        public bool More() { Skip(); return _i < text.Length; }

        public char? Command()
        {
            Skip();
            if (_i < text.Length && char.IsLetter(text[_i]) && text[_i] is not ('e' or 'E')) return text[_i++];
            return null;
        }

        public bool Flag()
        {
            Skip();
            if (_i < text.Length && text[_i] is '0' or '1') return text[_i++] == '1';
            return Number() != 0;
        }

        public double Number() => TryNumber(out var v) ? v : 0;

        /// <summary>Reads a number; at a stray character, stops reading altogether.</summary>
        public bool TryNumber(out double value)
        {
            value = 0;
            Skip();
            int start = _i;
            if (_i < text.Length && text[_i] is '+' or '-') _i++;
            bool dot = false;
            while (_i < text.Length && (char.IsDigit(text[_i]) || (text[_i] == '.' && !dot)))
            {
                if (text[_i] == '.') dot = true;
                _i++;
            }
            if (_i < text.Length && text[_i] is 'e' or 'E' && _i + 1 < text.Length && (char.IsDigit(text[_i + 1]) || text[_i + 1] is '-' or '+'))
            {
                _i += 2;
                while (_i < text.Length && char.IsDigit(text[_i])) _i++;
            }
            if (_i == start) { _i = text.Length; return false; }
            return double.TryParse(text.AsSpan(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }

    // ------------------------------------------------------------------ values

    /// <summary>An SVG transform list ("translate(10 20) rotate(30 5 5) scale(2)") as one matrix.</summary>
    public static Matrix Transform(string value)
    {
        var result = Matrix.Identity;
        foreach (Match m in TransformRegex().Matches(value))
        {
            var n = Numbers(m.Groups[2].Value);
            double N(int i, double fallback = 0) => i < n.Count ? n[i] : fallback;
            var t = Matrix.Identity;
            switch (m.Groups[1].Value)
            {
                case "matrix" when n.Count == 6: t = new Matrix(n[0], n[1], n[2], n[3], n[4], n[5]); break;
                case "translate": t.Translate(N(0), N(1)); break;
                case "scale": t.Scale(N(0, 1), N(1, N(0, 1))); break;
                case "rotate": t.RotateAt(N(0), N(1), N(2)); break;
                case "skewX": t = new Matrix(1, 0, Math.Tan(N(0) * Math.PI / 180), 1, 0, 0); break;
                case "skewY": t = new Matrix(1, Math.Tan(N(0) * Math.PI / 180), 0, 1, 0, 0); break;
            }
            result = Matrix.Multiply(t, result);
        }
        return result;
    }

    public static Color? ParseColour(string value)
    {
        value = value.Trim();
        if (value.Length == 0 || value == "none") return null;
        var rgb = RgbRegex().Match(value);
        if (rgb.Success)
        {
            var parts = rgb.Groups[2].Value.Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries);
            byte Channel(string p) => (byte)Math.Clamp(Math.Round(p.EndsWith('%') ? Fraction(p, 0) * 255 : double.Parse(p, CultureInfo.InvariantCulture)), 0, 255);
            if (parts.Length < 3) return null;
            byte a = parts.Length > 3 ? (byte)Math.Round(Math.Clamp(Fraction(parts[3], 1), 0, 1) * 255) : (byte)255;
            return Color.FromArgb(a, Channel(parts[0]), Channel(parts[1]), Channel(parts[2]));
        }
        if (value.StartsWith('#') && value.Length == 4)
            value = "#" + string.Concat(value[1..].Select(ch => $"{ch}{ch}"));
        try { return (Color)ColorConverter.ConvertFromString(value); }
        catch (FormatException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    private static double Num(XElement e, string name, double fallback = 0) => Length(e.Attribute(name)?.Value, 16, fallback);

    /// <summary>A length: plain or px, em (of <paramref name="em"/>), or a percentage (of 1, for gradient coordinates).</summary>
    private static double Length(string? value, double em, double fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        value = value.Trim();
        double factor = 1;
        if (value.EndsWith('%')) { factor = 0.01; value = value[..^1]; }
        else if (value.EndsWith("em")) { factor = em; value = value[..^2]; }
        else if (value.EndsWith("px") || value.EndsWith("pt")) value = value[..^2];
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v * factor : fallback;
    }

    private static double Fraction(string? value, double fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback
        : value.Trim().EndsWith('%') ? Length(value, 1, fallback)
        : double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static List<double> Numbers(string? text)
    {
        var list = new List<double>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        var r = new Reader(text);
        while (r.More() && list.Count < 10_000)
            if (r.TryNumber(out var v)) list.Add(v);
        return list;
    }

    [GeneratedRegex(@"url\(\s*['""]?#([^'"")\s]+)['""]?\s*\)")]
    private static partial Regex UrlRegex();
    [GeneratedRegex(@"(matrix|translate|scale|rotate|skewX|skewY)\s*\(([^)]*)\)")]
    private static partial Regex TransformRegex();
    [GeneratedRegex(@"^(rgba?)\(([^)]*)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex RgbRegex();
    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
