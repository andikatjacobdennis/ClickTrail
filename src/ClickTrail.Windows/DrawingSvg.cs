using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Windows;

/// <summary>
/// Writes a drawing as SVG: shapes, lines, letters (as outlines, so no font is needed to show them), blends of colours,
/// clips, transforms and opacity as they are; pictures are put inside. It stays sharp at any size.
/// </summary>
internal sealed class DrawingSvg
{
    private readonly StringBuilder _body = new(), _defs = new();
    private readonly Dictionary<string, string> _known = new(StringComparer.Ordinal);
    private int _ids;

    /// <param name="part">The part of the drawing to show.</param>
    /// <param name="described">What it shows, in words, for people who cannot see it.</param>
    /// <param name="behind">A colour behind everything ("#RRGGBB"), or null for none.</param>
    public static string Write(Drawing drawing, Rect part, string? described, string? behind)
    {
        var svg = new DrawingSvg();
        svg.Draw(drawing);
        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" viewBox=\"").Append(N(part.X)).Append(' ').Append(N(part.Y)).Append(' ').Append(N(part.Width)).Append(' ').Append(N(part.Height))
          .Append("\" width=\"").Append(N(part.Width)).Append("\" height=\"").Append(N(part.Height)).Append("\" role=\"img\">\n");
        if (described is { Length: > 0 }) sb.Append("<title>").Append(WebUtility.HtmlEncode(described)).Append("</title>\n");
        if (svg._defs.Length > 0) sb.Append("<defs>\n").Append(svg._defs).Append("</defs>\n");
        if (behind is not null) sb.Append($"<rect x=\"{N(part.X)}\" y=\"{N(part.Y)}\" width=\"{N(part.Width)}\" height=\"{N(part.Height)}\" fill=\"{behind}\"/>\n");
        return sb.Append(svg._body).Append("</svg>\n").ToString();
    }

    private static string N(double v) => (Math.Abs(v) < 5e-4 ? 0 : v).ToString("0.###", CultureInfo.InvariantCulture);

    private static string Matrix(Matrix m) => $"matrix({F(m.M11)} {F(m.M12)} {F(m.M21)} {F(m.M22)} {N(m.OffsetX)} {N(m.OffsetY)})";
    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    private string Id(string kind) => kind + (++_ids).ToString(CultureInfo.InvariantCulture);

    /// <summary>A definition, written once however often it is used.</summary>
    private string Defined(string kind, string body, Func<string, string> write)
    {
        if (_known.TryGetValue(body, out var id)) return id;
        id = Id(kind);
        _defs.Append(write(id)).Append('\n');
        return _known[body] = id;
    }

    private void Draw(Drawing drawing)
    {
        switch (drawing)
        {
            case DrawingGroup g: Group(g); break;
            case GeometryDrawing { Geometry: { } geometry } d: Shape(geometry, d.Brush, d.Pen); break;
            case GlyphRunDrawing { GlyphRun: { } run } text: Shape(run.BuildGeometry(), text.ForegroundBrush, null); break;
            case ImageDrawing { ImageSource: { } source } image: Picture(source, image.Rect); break;
        }
    }

    private void Group(DrawingGroup g)
    {
        if (g.Children.Count == 0 || g.Opacity <= 0) return;
        // A mask over a group (a band of light, a soft edge) is drawn as a picture: few viewers show such masks alike.
        if (g.OpacityMask is not null and not SolidColorBrush) { Painted(g); return; }
        double opacity = g.Opacity * (g.OpacityMask is SolidColorBrush mask ? mask.Color.ScA * mask.Opacity : 1);
        var attributes = new StringBuilder();
        if (g.Transform is { } t && !t.Value.IsIdentity) attributes.Append(" transform=\"").Append(Matrix(t.Value)).Append('"');
        if (opacity < 0.999) attributes.Append(" opacity=\"").Append(F(opacity)).Append('"');
        if (g.ClipGeometry is { } clip)
        {
            string path = PathOf(clip, out string move);
            string id = Defined("clip", "clip|" + path + move, i => $"<clipPath id=\"{i}\"><path d=\"{path}\"{move}/></clipPath>");
            attributes.Append(" clip-path=\"url(#").Append(id).Append(")\"");
        }
        if (attributes.Length > 0) _body.Append("<g").Append(attributes).Append(">\n");
        foreach (var child in g.Children) Draw(child);
        if (attributes.Length > 0) _body.Append("</g>\n");
    }

    /// <summary>A shape's outline as path data, and the transform it still needs.</summary>
    private static string PathOf(Geometry geometry, out string move)
    {
        var path = PathGeometry.CreateFromGeometry(geometry);
        var text = path.ToString(CultureInfo.InvariantCulture);
        // "F1" says how overlaps are filled; SVG has a word of its own for that.
        bool nonzero = text.StartsWith("F1", StringComparison.Ordinal);
        if (text.StartsWith("F0", StringComparison.Ordinal) || nonzero) text = text[2..];
        move = (path.Transform is { } t && !t.Value.IsIdentity ? " transform=\"" + Matrix(t.Value) + "\"" : "") + (nonzero || path.FillRule == FillRule.Nonzero ? "" : " fill-rule=\"evenodd\"");
        return Rounded(text.Trim());
    }

    /// <summary>Path data with its numbers cut to thousandths: small files that look the same.</summary>
    private static string Rounded(string path)
    {
        var sb = new StringBuilder(path.Length);
        for (int i = 0; i < path.Length;)
        {
            char c = path[i];
            if (char.IsDigit(c) || c is '-' or '.' && i + 1 < path.Length && (char.IsDigit(path[i + 1]) || path[i + 1] == '.'))
            {
                int start = i++;
                while (i < path.Length && (char.IsDigit(path[i]) || path[i] is '.' or 'E' or 'e' || path[i] is '-' or '+' && path[i - 1] is 'E' or 'e')) i++;
                sb.Append(double.TryParse(path[start..i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? N(v) : path[start..i]);
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private void Shape(Geometry geometry, Brush? brush, Pen? pen)
    {
        if (geometry.IsEmpty() || brush is null && pen?.Brush is null) return;
        // A picture used as a paint is put in as a picture, cut to the shape.
        if (brush is TileBrush)
        {
            var part = new DrawingGroup { ClipGeometry = geometry };
            using (var dc = part.Open()) dc.DrawRectangle(brush, null, geometry.Bounds);
            Painted(new GeometryDrawing(brush, null, geometry));
            brush = null;
            if (pen?.Brush is null) return;
        }
        string path = PathOf(geometry, out string move);
        if (path.Length == 0) return;
        _body.Append("<path d=\"").Append(path).Append('"').Append(move).Append(Paint("fill", brush, geometry.Bounds));
        if (pen is { Brush: not null, Thickness: > 0 })
        {
            _body.Append(Paint("stroke", pen.Brush, geometry.Bounds)).Append(" stroke-width=\"").Append(N(pen.Thickness)).Append('"');
            if (pen.StartLineCap == PenLineCap.Round || pen.EndLineCap == PenLineCap.Round || pen.DashCap == PenLineCap.Round) _body.Append(" stroke-linecap=\"round\"");
            else if (pen.StartLineCap == PenLineCap.Square) _body.Append(" stroke-linecap=\"square\"");
            if (pen.LineJoin != PenLineJoin.Miter) _body.Append(" stroke-linejoin=\"").Append(pen.LineJoin == PenLineJoin.Round ? "round" : "bevel").Append('"');
            else if (Math.Abs(pen.MiterLimit - 4) > 0.01) _body.Append(" stroke-miterlimit=\"").Append(N(pen.MiterLimit)).Append('"');
            if (pen.DashStyle?.Dashes is { Count: > 0 } dashes)
            {
                _body.Append(" stroke-dasharray=\"").Append(string.Join(" ", dashes.Select(d => N(Math.Max(d, 0.001) * pen.Thickness)))).Append('"');
                if (pen.DashStyle.Offset != 0) _body.Append(" stroke-dashoffset=\"").Append(N(pen.DashStyle.Offset * pen.Thickness)).Append('"');
            }
        }
        _body.Append("/>\n");
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private string Paint(string what, Brush? brush, Rect bounds)
    {
        switch (brush)
        {
            case SolidColorBrush s:
            {
                double a = s.Color.ScA * s.Opacity;
                return $" {what}=\"{Hex(s.Color)}\"" + (a < 0.999 ? $" {what}-opacity=\"{F(a)}\"" : "");
            }
            case GradientBrush g:
            {
                bool box = g.MappingMode == BrushMappingMode.RelativeToBoundingBox;
                var stops = string.Concat(g.GradientStops.OrderBy(x => x.Offset).Select(x => $"<stop offset=\"{F(Math.Clamp(x.Offset, 0, 1))}\" stop-color=\"{Hex(x.Color)}\"{(x.Color.A < 255 ? $" stop-opacity=\"{F(x.Color.ScA)}\"" : "")}/>"));
                // A share of the shape's box as places in the drawing: a flat shape has no box to take shares of.
                double X(double x) => box ? bounds.X + x * bounds.Width : x;
                double Y(double y) => box ? bounds.Y + y * bounds.Height : y;
                string more = " gradientUnits=\"userSpaceOnUse\"" + (g.Transform is { } t && !t.Value.IsIdentity ? $" gradientTransform=\"{Matrix(t.Value)}\"" : "") + (g.SpreadMethod == GradientSpreadMethod.Reflect ? " spreadMethod=\"reflect\"" : g.SpreadMethod == GradientSpreadMethod.Repeat ? " spreadMethod=\"repeat\"" : "");
                string kind, places;
                if (g is LinearGradientBrush l) (kind, places) = ("linearGradient", $"x1=\"{N(X(l.StartPoint.X))}\" y1=\"{N(Y(l.StartPoint.Y))}\" x2=\"{N(X(l.EndPoint.X))}\" y2=\"{N(Y(l.EndPoint.Y))}\"");
                else
                {
                    var r = (RadialGradientBrush)g;
                    double rx = box ? r.RadiusX * bounds.Width : r.RadiusX, ry = box ? r.RadiusY * bounds.Height : r.RadiusY, cx = X(r.Center.X), cy = Y(r.Center.Y);
                    // An oval blend is a round one, squeezed.
                    double squeeze = rx > 0 ? ry / rx : 1;
                    (kind, places) = ("radialGradient", $"cx=\"{N(cx)}\" cy=\"{N(cy)}\" r=\"{N(Math.Max(0.001, rx))}\" fx=\"{N(X(r.GradientOrigin.X))}\" fy=\"{N(cy + (Y(r.GradientOrigin.Y) - cy) / Math.Max(1e-6, squeeze))}\"");
                    if (Math.Abs(squeeze - 1) > 0.001 && g.Transform is null or { Value.IsIdentity: true }) more += $" gradientTransform=\"matrix(1 0 0 {F(squeeze)} 0 {N(cy - cy * squeeze)})\"";
                }
                string id = Defined("paint", kind + places + more + stops, i => $"<{kind} id=\"{i}\" {places}{more}>{stops}</{kind}>");
                return $" {what}=\"url(#{id})\"" + (g.Opacity < 0.999 ? $" {what}-opacity=\"{F(g.Opacity)}\"" : "");
            }
            default: return $" {what}=\"none\"";
        }
    }

    private void Picture(ImageSource source, Rect at)
    {
        if (at.IsEmpty || at.Width <= 0 || at.Height <= 0) return;
        if (source is DrawingImage { Drawing: { } drawn } && drawn.Bounds is { IsEmpty: false, Width: > 0, Height: > 0 } b)
        {
            var move = new Matrix(at.Width / b.Width, 0, 0, at.Height / b.Height, at.X - b.X * at.Width / b.Width, at.Y - b.Y * at.Height / b.Height);
            _body.Append("<g transform=\"").Append(Matrix(move)).Append("\">\n");
            Draw(drawn);
            _body.Append("</g>\n");
            return;
        }
        if (source is BitmapSource bitmap) Put(bitmap, at);
    }

    private void Put(BitmapSource bitmap, Rect at)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        _body.Append($"<image x=\"{N(at.X)}\" y=\"{N(at.Y)}\" width=\"{N(at.Width)}\" height=\"{N(at.Height)}\" preserveAspectRatio=\"none\" xlink:href=\"data:image/png;base64,").Append(Convert.ToBase64String(ms.GetBuffer(), 0, (int)ms.Length)).Append("\"/>\n");
    }

    /// <summary>A part no viewer would show alike, as a picture at twice its size.</summary>
    private void Painted(Drawing part)
    {
        var bounds = part.Bounds;
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return;
        double scale = Math.Min(2, Math.Min(6000 / bounds.Width, 6000 / bounds.Height));
        int w = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale)), h = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, -bounds.X * scale, -bounds.Y * scale));
            dc.DrawDrawing(part);
        }
        var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        Put(target, new Rect(bounds.X, bounds.Y, w / scale, h / scale));
    }
}
