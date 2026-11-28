using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;

namespace ClickTrail.Windows;

/// <summary>
/// Draws arrows, shapes, text callouts, numbered circles and close-ups. Sizes follow the screenshot width, so marks
/// look the same on a small window capture and on a 4K screen. Shared by the image editor's preview and its output.
/// </summary>
public static class ImageMarkDrawing
{
    public static readonly Color MarkColor = Color.FromRgb(0xE8, 0x11, 0x23);
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface NumberFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    /// <summary>Stroke width for an image of this width (3 px at 1280, never thinner than 2).</summary>
    public static double Thickness(int imageWidth) => Math.Max(2, Math.Round(imageWidth / 430.0));
    public static double FontSize(int imageWidth) => Math.Max(13, Math.Round(imageWidth / 85.0));
    public static double NumberDiameter(int imageWidth) => Math.Max(22, Math.Round(imageWidth / 48.0));

    public static void Draw(DrawingContext dc, ImageMark mark, int imageWidth)
    {
        double t = Thickness(imageWidth);
        var brush = Frozen(new SolidColorBrush(MarkColor));
        var pen = Frozen(new Pen(brush, t) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        var a = mark.Area;
        var rect = new Rect(a.X, a.Y, a.Width, a.Height);
        switch (mark.Kind)
        {
            case MarkKind.Box:
                dc.DrawRoundedRectangle(null, pen, rect, t, t);
                break;
            case MarkKind.Ellipse:
                dc.DrawEllipse(null, pen, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), rect.Width / 2, rect.Height / 2);
                break;
            case MarkKind.Highlight:
                dc.DrawRectangle(Frozen(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xE6, 0x00))), null, rect);
                break;
            case MarkKind.Arrow:
                DrawArrow(dc, new Point(mark.From.X, mark.From.Y), new Point(mark.To.X, mark.To.Y), brush, pen, t);
                break;
            case MarkKind.Text when !string.IsNullOrWhiteSpace(mark.Text):
                DrawCallout(dc, mark.Text!, new Point(mark.From.X, mark.From.Y), imageWidth, pen);
                break;
            case MarkKind.Number when mark.Number > 0:
                DrawNumber(dc, mark.Number, new Point(mark.From.X, mark.From.Y), imageWidth, brush);
                break;
        }
    }

    private static void DrawArrow(DrawingContext dc, Point from, Point to, Brush brush, Pen pen, double t)
    {
        var v = to - from;
        double length = v.Length;
        if (length < 1) return;
        v.Normalize();
        double head = Math.Min(length * 0.6, t * 5.5);
        var basePoint = to - v * head;
        var normal = new Vector(-v.Y, v.X) * head * 0.55;
        dc.DrawLine(pen, from, basePoint);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(to, isFilled: true, isClosed: true);
            g.LineTo(basePoint + normal, true, false);
            g.LineTo(basePoint - normal, true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(brush, new Pen(brush, t * 0.6) { LineJoin = PenLineJoin.Round }, geometry);
    }

    private static void DrawCallout(DrawingContext dc, string text, Point at, int imageWidth, Pen border)
    {
        double size = FontSize(imageWidth);
        var ft = new FormattedText(text.Trim(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size,
            Frozen(new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1B))), 1.0)
        { MaxTextWidth = Math.Max(120, imageWidth * 0.35), Trimming = TextTrimming.None };
        double pad = size * 0.45;
        var box = new Rect(at.X, at.Y, ft.Width + pad * 2, ft.Height + pad * 1.4);
        dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xF8, 0xD6))), border, box, pad * 0.6, pad * 0.6);
        dc.DrawText(ft, new Point(box.X + pad, box.Y + pad * 0.7));
    }

    private static void DrawNumber(DrawingContext dc, int number, Point center, int imageWidth, Brush fill)
    {
        double d = NumberDiameter(imageWidth);
        dc.DrawEllipse(fill, Frozen(new Pen(Brushes.White, Math.Max(1.5, d / 14))), center, d / 2, d / 2);
        var ft = new FormattedText(number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            NumberFace, d * (number > 9 ? 0.46 : 0.58), Brushes.White, 1.0);
        dc.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }

    /// <summary>A 2× copy of the source area in its frame, with a marker on the source and a line between them.</summary>
    public static void DrawCloseUp(DrawingContext dc, ImageSource image, CloseUp closeUp, int imageWidth)
    {
        double t = Thickness(imageWidth);
        var s = closeUp.Source;
        var target = new Rect(closeUp.Target.X, closeUp.Target.Y, closeUp.Target.Width, closeUp.Target.Height);
        var source = new Rect(s.X, s.Y, s.Width, s.Height);
        var dark = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0xE0, 0x20, 0x20, 0x20))), t + 2));
        var accent = Frozen(new Pen(Frozen(new SolidColorBrush(MarkColor)), t));

        var line = new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0xB0, MarkColor.R, MarkColor.G, MarkColor.B))), Math.Max(1.5, t / 2))
        { DashStyle = DashStyles.Dash };
        line.Freeze();
        var sc = new Point(source.X + source.Width / 2, source.Y + source.Height / 2);
        var tc = new Point(target.X + target.Width / 2, target.Y + target.Height / 2);
        if (!source.IntersectsWith(target)) dc.DrawLine(line, Exit(source, sc, tc - sc), Exit(target, tc, sc - tc));
        dc.DrawRectangle(null, accent, source);

        var brush = new ImageBrush(image)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(source.X * Dpi(image).X, source.Y * Dpi(image).Y, source.Width * Dpi(image).X, source.Height * Dpi(image).Y),
            Stretch = Stretch.Fill,
        };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        dc.DrawRectangle(Brushes.White, dark, target);
        dc.DrawRectangle(brush, null, target);
        dc.DrawRectangle(null, accent, target);
    }

    /// <summary>Viewbox units are device-independent: scale pixel positions for images not at 96 dpi.</summary>
    private static Vector Dpi(ImageSource image) => image is System.Windows.Media.Imaging.BitmapSource b && b.PixelWidth > 0
        ? new Vector(b.Width / b.PixelWidth, b.Height / b.PixelHeight)
        : new Vector(1, 1);

    /// <summary>Where a ray from the centre of <paramref name="r"/> leaves it: the connector runs edge to edge.</summary>
    private static Point Exit(Rect r, Point center, Vector direction)
    {
        double tx = direction.X == 0 ? double.MaxValue : r.Width / 2 / Math.Abs(direction.X);
        double ty = direction.Y == 0 ? double.MaxValue : r.Height / 2 / Math.Abs(direction.Y);
        return center + direction * Math.Min(tx, ty);
    }

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
}
