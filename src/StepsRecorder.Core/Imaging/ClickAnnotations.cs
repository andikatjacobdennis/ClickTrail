using StepsRecorder.Core.Model;
using StepsRecorder.Core.Settings;

namespace StepsRecorder.Core.Imaging;

/// <summary>Shape vocabulary shared by saved annotations, the settings preview and the live overlay.
/// Each kind differs in shape, not only colour: one ring, two rings, a labelled badge, or an arrow.</summary>
public enum ClickMarkerKind
{
    Left,
    Double,
    Right,
    Middle,
    DragStart,
    DragEnd,
}

/// <summary>A marker centred on (X, Y) in the target coordinate space (image pixels or DIPs).</summary>
public sealed record ClickMarker(ClickMarkerKind Kind, double X, double Y, double Radius)
{
    /// <summary>Short text for labelled indicators ("R", "M"), else null.</summary>
    public string? Label => Kind switch
    {
        ClickMarkerKind.Right => "R",
        ClickMarkerKind.Middle => "M",
        _ => null,
    };
}

public sealed record DragArrow(double X1, double Y1, double X2, double Y2);

public sealed record MarkerStyle(byte R, byte G, byte B, double Opacity)
{
    public static MarkerStyle From(ClickVisualizationSettings s)
    {
        var (r, g, b) = s.Rgb;
        return new MarkerStyle(r, g, b, s.Opacity);
    }
}

/// <summary>What to draw on one screenshot. Coordinates are image pixels.</summary>
public sealed record AnnotationPlan(IReadOnlyList<ClickMarker> Markers, DragArrow? Arrow, MarkerStyle Style)
{
    /// <summary>Bounding box (image pixels) including outline and badge, used to limit rendering work.</summary>
    public PixelRect Bounds(int imageWidth, int imageHeight)
    {
        double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
        void Add(double x, double y, double pad)
        {
            x1 = Math.Min(x1, x - pad); y1 = Math.Min(y1, y - pad);
            x2 = Math.Max(x2, x + pad); y2 = Math.Max(y2, y + pad);
        }
        foreach (var m in Markers) Add(m.X, m.Y, m.Radius * 2 + 8); // room for ring, badge and outline
        if (Arrow is { } a)
        {
            Add(a.X1, a.Y1, 12);
            Add(a.X2, a.Y2, 12);
        }
        if (x1 > x2) return default;
        var r = new PixelRect((int)Math.Floor(x1), (int)Math.Floor(y1), (int)Math.Ceiling(x2 - x1) + 1, (int)Math.Ceiling(y2 - y1) + 1);
        return r.Intersect(new PixelRect(0, 0, imageWidth, imageHeight));
    }
}

/// <summary>Renders an <see cref="AnnotationPlan"/> onto a frame (implemented with WPF in StepsRecorder.Windows).</summary>
public interface IClickAnnotationRenderer
{
    void Render(CapturedFrame frame, AnnotationPlan plan);
}

/// <summary>Pure placement logic for saved click annotations (unit-tested).</summary>
public static class ClickAnnotationPlanner
{
    /// <summary>
    /// Plans the static click marker for a step's screenshot. Returns null when annotations are off, the step is not
    /// a click or drag, or nothing would be visible on this frame.
    /// </summary>
    public static AnnotationPlan? Plan(ActionKind kind, PixelPoint? pointer, PixelPoint? dragEnd, PixelRect frameBounds,
        double frameScale, ClickVisualizationSettings settings)
    {
        if (!settings.AnnotateScreenshots || pointer is not { } p) return null;
        double radius = Math.Max(4, settings.Size / 2 * (frameScale > 0 ? frameScale : 1));
        var style = MarkerStyle.From(settings);

        ClickMarkerKind? single = kind switch
        {
            ActionKind.LeftClick => ClickMarkerKind.Left,
            ActionKind.DoubleClick => ClickMarkerKind.Double,
            ActionKind.RightClick => ClickMarkerKind.Right,
            ActionKind.MiddleClick => ClickMarkerKind.Middle,
            _ => null,
        };
        if (single is { } k)
        {
            if (!frameBounds.Contains(p)) return null;
            var (x, y) = ToImage(p, frameBounds);
            return new AnnotationPlan(new[] { new ClickMarker(k, x, y, radius) }, null, style);
        }

        if (kind != ActionKind.Drag || dragEnd is not { } e) return null;
        bool startInside = frameBounds.Contains(p), endInside = frameBounds.Contains(e);
        if (!startInside && !endInside) return null;
        var (sx, sy) = ToImage(p, frameBounds);
        var (ex, ey) = ToImage(e, frameBounds);
        var markers = new List<ClickMarker>(2);
        if (startInside) markers.Add(new ClickMarker(ClickMarkerKind.DragStart, sx, sy, radius));
        if (endInside) markers.Add(new ClickMarker(ClickMarkerKind.DragEnd, ex, ey, radius));

        // Clip the arrow to the frame when one end lies on another monitor.
        var clipped = ClipSegment(sx, sy, ex, ey, frameBounds.Width, frameBounds.Height);
        DragArrow? arrow = null;
        if (clipped is { } c)
        {
            // Start and end the arrow at the circle edges so the endpoints stay visible.
            double dx = c.X2 - c.X1, dy = c.Y2 - c.Y1, len = Math.Sqrt(dx * dx + dy * dy);
            if (len > radius * 2.2)
            {
                double ux = dx / len, uy = dy / len;
                double a1 = startInside ? radius : 0, a2 = endInside ? radius : 0;
                arrow = new DragArrow(c.X1 + ux * a1, c.Y1 + uy * a1, c.X2 - ux * a2, c.Y2 - uy * a2);
            }
        }
        return new AnnotationPlan(markers, arrow, style);
    }

    /// <summary>Physical virtual-desktop point → image pixel (centre of the pixel).</summary>
    public static (double X, double Y) ToImage(PixelPoint p, PixelRect frameBounds) =>
        (p.X - frameBounds.X + 0.5, p.Y - frameBounds.Y + 0.5);

    /// <summary>Liang–Barsky clipping of a segment to [0,w]×[0,h].</summary>
    internal static DragArrow? ClipSegment(double x1, double y1, double x2, double y2, double w, double h)
    {
        double t0 = 0, t1 = 1, dx = x2 - x1, dy = y2 - y1;
        bool Clip(double pp, double q)
        {
            if (pp == 0) return q >= 0;
            double r = q / pp;
            if (pp < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }
        if (Clip(-dx, x1) && Clip(dx, w - x1) && Clip(-dy, y1) && Clip(dy, h - y1))
            return new DragArrow(x1 + t0 * dx, y1 + t0 * dy, x1 + t1 * dx, y1 + t1 * dy);
        return null;
    }
}

/// <summary>Converts physical virtual-desktop pixels to a monitor overlay's local device-independent units.</summary>
public static class OverlayCoordinates
{
    /// <param name="monitor">The monitor rectangle in physical pixels (may have negative origin).</param>
    /// <param name="scale">That monitor's DPI / 96 (the overlay window's DPI scale).</param>
    public static (double X, double Y) PhysicalToLocalDip(PixelPoint p, PixelRect monitor, double scale)
    {
        if (scale <= 0) scale = 1;
        return ((p.X - monitor.X + 0.5) / scale, (p.Y - monitor.Y + 0.5) / scale);
    }
}

/// <summary>Live click notifications raised by the recording pipeline (after the screenshot was taken).</summary>
public enum LiveClickKind { Left, Double, Right, Middle, DragEnd }

public sealed record LiveClick(LiveClickKind Kind, PixelPoint Point, PixelPoint? From = null);
