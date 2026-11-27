using System.Globalization;
using System.Windows;
using System.Windows.Media;
using StepsRecorder.Core.Imaging;

namespace StepsRecorder.Windows;

/// <summary>
/// The single drawing routine for click markers, used for saved screenshots, the Settings preview and the live
/// overlay, so all three look identical. Shapes differ per action (one ring, two rings, labelled badge, arrow),
/// so meaning never depends on colour alone. A thin white under-stroke keeps markers visible on dark content,
/// and the translucent fill keeps the clicked control readable.
/// </summary>
public static class ClickMarkerDrawing
{
    private static readonly Typeface BadgeFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public static Color Base(MarkerStyle s) => Color.FromRgb(s.R, s.G, s.B);

    /// <summary>A darker shade of the marker colour for outlines, badges and arrows.</summary>
    public static Color Dark(MarkerStyle s) => Color.FromRgb((byte)(s.R * 0.62), (byte)(s.G * 0.62), (byte)(s.B * 0.62));

    public static Brush FillBrush(MarkerStyle s)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(s.Opacity, 0, 1) * 255), s.R, s.G, s.B));
        b.Freeze();
        return b;
    }

    public static Pen OutlinePen(MarkerStyle s, double radius)
    {
        var c = Dark(s);
        var p = new Pen(new SolidColorBrush(Color.FromArgb(230, c.R, c.G, c.B)), Math.Max(1.5, radius * 0.08));
        p.Freeze();
        return p;
    }

    private static Pen ContrastPen(double thickness)
    {
        var p = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), thickness + 2);
        p.Freeze();
        return p;
    }

    public static void Draw(DrawingContext dc, AnnotationPlan plan)
    {
        double radius = plan.Markers.Count > 0 ? plan.Markers[0].Radius : 12;
        if (plan.Arrow is { } a) DrawArrow(dc, a, plan.Style, radius);
        foreach (var m in plan.Markers) DrawMarker(dc, m, plan.Style, dpi: 1.0);
    }

    public static void DrawMarker(DrawingContext dc, ClickMarker m, MarkerStyle style, double dpi)
    {
        var center = new Point(m.X, m.Y);
        double r = m.Radius;
        var outline = OutlinePen(style, r);
        var contrast = ContrastPen(outline.Thickness);

        if (m.Kind == ClickMarkerKind.DragStart)
        {
            // Drag start: hollow dashed ring, so start and end are distinguishable without colour.
            var dashed = outline.Clone();
            dashed.DashStyle = new DashStyle(new[] { 2.0, 1.5 }, 0);
            dashed.Freeze();
            dc.DrawEllipse(null, contrast, center, r, r);
            dc.DrawEllipse(FillBrush(style with { Opacity = style.Opacity * 0.5 }), dashed, center, r, r);
        }
        else
        {
            dc.DrawEllipse(null, contrast, center, r, r);
            dc.DrawEllipse(FillBrush(style), outline, center, r, r);
        }

        if (m.Kind == ClickMarkerKind.Double)
        {
            double r2 = r * 1.38;
            dc.DrawEllipse(null, contrast, center, r2, r2);
            dc.DrawEllipse(null, outline, center, r2, r2);
        }

        // Exact click point.
        double dot = Math.Max(1.5, r * 0.11);
        dc.DrawEllipse(new SolidColorBrush(Dark(style)), null, center, dot, dot);

        if (m.Label is { } label) DrawBadge(dc, center, r, label, style, dpi);
    }

    /// <summary>Small rounded badge with a letter ("R", "M") at the lower right of the circle.</summary>
    public static void DrawBadge(DrawingContext dc, Point center, double r, string label, MarkerStyle style, double dpi)
    {
        double size = Math.Max(12, r * 0.95);
        var rect = new Rect(center.X + r * 0.45, center.Y + r * 0.45, size, size);
        var back = new SolidColorBrush(Dark(style));
        dc.DrawRoundedRectangle(back, ContrastPen(0.5), rect, size * 0.25, size * 0.25);
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, BadgeFace,
            size * 0.72, Brushes.White, dpi <= 0 ? 1.0 : dpi);
        dc.DrawText(text, new Point(rect.X + (size - text.Width) / 2, rect.Y + (size - text.Height) / 2));
    }

    public static void DrawArrow(DrawingContext dc, DragArrow a, MarkerStyle style, double radius)
    {
        var from = new Point(a.X1, a.Y1);
        var to = new Point(a.X2, a.Y2);
        var v = to - from;
        if (v.Length < 1) return;
        v.Normalize();
        double thickness = Math.Max(2, radius * 0.12);
        double head = Math.Max(8, radius * 0.6);
        var basePoint = to - v * head;
        var normal = new Vector(-v.Y, v.X) * (head * 0.5);
        var headGeometry = new StreamGeometry();
        using (var g = headGeometry.Open())
        {
            g.BeginFigure(to, isFilled: true, isClosed: true);
            g.LineTo(basePoint + normal, true, false);
            g.LineTo(basePoint - normal, true, false);
        }
        headGeometry.Freeze();

        var dark = new SolidColorBrush(Dark(style));
        var pen = new Pen(dark, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Flat };
        dc.DrawLine(ContrastPen(thickness), from, basePoint);
        dc.DrawLine(pen, from, basePoint);
        dc.DrawGeometry(dark, ContrastPen(0.5), headGeometry);
    }
}
