using StepsRecorder.Core.Model;

namespace StepsRecorder.Core.Imaging;

/// <summary>Draws the highlight rectangle that marks the action target (or comment region) on a screenshot.</summary>
public static class FrameAnnotator
{
    /// <summary>Highlight colour (BGRA). Assumption: green outline as in the reference review screenshots.</summary>
    public static readonly (byte B, byte G, byte R) HighlightColor = (0x00, 0xC0, 0x00);
    public const int HighlightThickness = 3;
    public const int PointMarkerSize = 28;

    /// <summary>
    /// Chooses what to highlight: the element bounds when they are plausible (contain the pointer and do not cover
    /// most of the screenshot), otherwise a small square centred on the pointer.
    /// </summary>
    public static PixelRect? ChooseHighlight(PixelRect frameBounds, PixelPoint? pointer, PixelRect? target)
    {
        if (target is { IsEmpty: false } t)
        {
            var clipped = t.Intersect(frameBounds);
            long frameArea = (long)frameBounds.Width * frameBounds.Height;
            long area = (long)clipped.Width * clipped.Height;
            bool containsPointer = pointer is null || t.Contains(pointer.Value);
            if (!clipped.IsEmpty && containsPointer && area < frameArea * 6 / 10)
                return clipped;
        }
        if (pointer is { } p && frameBounds.Contains(p))
        {
            int h = PointMarkerSize / 2;
            return new PixelRect(p.X - h, p.Y - h, PointMarkerSize, PointMarkerSize).Intersect(frameBounds);
        }
        return null;
    }

    /// <summary>Draws a rectangle outline. <paramref name="screenRect"/> is in virtual-desktop pixels.</summary>
    public static void DrawRectangle(CapturedFrame frame, PixelRect screenRect, int thickness = HighlightThickness)
    {
        var r = screenRect.RelativeTo(frame.Bounds).Intersect(new PixelRect(0, 0, frame.Width, frame.Height));
        if (r.IsEmpty) return;
        thickness = Math.Max(1, Math.Min(thickness, Math.Min(r.Width, r.Height) / 2 + 1));
        Fill(frame, new PixelRect(r.X, r.Y, r.Width, thickness));
        Fill(frame, new PixelRect(r.X, r.Bottom - thickness, r.Width, thickness));
        Fill(frame, new PixelRect(r.X, r.Y, thickness, r.Height));
        Fill(frame, new PixelRect(r.Right - thickness, r.Y, thickness, r.Height));
    }

    private static void Fill(CapturedFrame frame, PixelRect r)
    {
        r = r.Intersect(new PixelRect(0, 0, frame.Width, frame.Height));
        if (r.IsEmpty) return;
        var px = frame.Pixels;
        for (int y = r.Y; y < r.Bottom; y++)
        {
            int row = y * frame.Stride;
            for (int x = r.X; x < r.Right; x++)
            {
                int i = row + x * 4;
                px[i] = HighlightColor.B;
                px[i + 1] = HighlightColor.G;
                px[i + 2] = HighlightColor.R;
                px[i + 3] = 0xFF;
            }
        }
    }
}
