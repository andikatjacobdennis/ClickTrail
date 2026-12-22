using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Windows;

/// <summary>The part of a drawing that reaches into some places of the frame: the same shapes, letters and pictures, whole and in order.</summary>
internal static class DrawingPart
{
    /// <summary>Room around each shape for its soft edges.</summary>
    private const double Edge = 2;

    /// <summary>
    /// What of <paramref name="drawing"/> reaches into <paramref name="places"/>, or null when nothing does. In the
    /// places it looks exactly as the whole drawing; outside them it may not.
    /// </summary>
    public static Drawing? Of(Drawing drawing, List<Int32Rect> places) => Of(drawing, Matrix.Identity, false, places);

    private static Drawing? Of(Drawing drawing, Matrix to, bool nearest, List<Int32Rect> places)
    {
        if (drawing is not DrawingGroup group)
        {
            var bounds = drawing.Bounds;
            if (bounds.IsEmpty || !Reaches(bounds, to, places)) return null;
            return drawing switch
            {
                ImageDrawing image when nearest => Cut(image, to, places),
                GeometryDrawing { Pen: null, Brush: SolidColorBrush, Geometry: RectangleGeometry { RadiusX: 0, RadiusY: 0 } box } fill
                    when box.Transform is null || box.Transform.Value.IsIdentity => Trimmed(fill, box.Rect, to, places),
                _ => drawing,
            };
        }
        // A mask is laid over the group's own size, so a group with one stays whole.
        if (group.OpacityMask is not null) return group;
        if (group.ClipGeometry is { } clip)
        {
            var bounds = clip.Bounds;
            if (bounds.IsEmpty || !Reaches(bounds, group.Transform is { } own ? own.Value * to : to, places)) return null;
        }
        if (group.Transform is { } t) to = t.Value * to;
        nearest = RenderOptions.GetBitmapScalingMode(group) switch
        {
            BitmapScalingMode.NearestNeighbor => true, BitmapScalingMode.Unspecified => nearest, _ => false,
        };
        var parts = new List<Drawing>();
        bool whole = true;
        foreach (var child in group.Children)
        {
            var part = Of(child, to, nearest, places);
            whole &= ReferenceEquals(part, child);
            if (part is not null) parts.Add(part);
        }
        if (whole) return group;
        if (parts.Count == 0) return null;
        // Every setting a group has (the ones its key is made from: see DrawingKey).
        var some = new DrawingGroup { Transform = group.Transform, Opacity = group.Opacity, ClipGeometry = group.ClipGeometry, GuidelineSet = group.GuidelineSet };
        RenderOptions.SetBitmapScalingMode(some, RenderOptions.GetBitmapScalingMode(group));
        RenderOptions.SetEdgeMode(some, RenderOptions.GetEdgeMode(group));
        RenderOptions.SetClearTypeHint(some, RenderOptions.GetClearTypeHint(group));
        RenderOptions.SetCachingHint(some, RenderOptions.GetCachingHint(group));
        TextOptions.SetTextFormattingMode(some, TextOptions.GetTextFormattingMode(group));
        TextOptions.SetTextRenderingMode(some, TextOptions.GetTextRenderingMode(group));
        TextOptions.SetTextHintingMode(some, TextOptions.GetTextHintingMode(group));
        foreach (var part in parts) some.Children.Add(part);
        return some;
    }

    /// <summary>At most this many parts are looked at one by one.</summary>
    private const int Parts = 24;

    /// <summary>
    /// For a drawing that begins with a picture of the whole frame, copied into it pixel for pixel: that picture, and
    /// where the rest of the drawing is. Null for any other drawing.
    /// </summary>
    public static (BitmapSource Picture, List<Rect> Others)? Over(Drawing drawing, int width, int height)
    {
        if (drawing is not DrawingGroup { Transform: null, ClipGeometry: null, OpacityMask: null, Opacity: 1, Children: { Count: > 0 } parts }) return null;
        if (parts[0] is not DrawingGroup { Transform: null, ClipGeometry: null, OpacityMask: null, Opacity: 1, Children: { Count: 1 } only } first
            || RenderOptions.GetBitmapScalingMode(first) != BitmapScalingMode.NearestNeighbor
            || only[0] is not ImageDrawing { ImageSource: BitmapSource picture } image || picture.Format != PixelFormats.Pbgra32
            || image.Rect != new Rect(0, 0, width, height) || picture.PixelWidth != width || picture.PixelHeight != height) return null;
        var rest = new List<Rect>();
        for (int i = 1; i < parts.Count; i++)
        {
            var bounds = parts[i].Bounds;
            if (bounds.IsEmpty) continue;
            if (!double.IsFinite(bounds.X + bounds.Y + bounds.Width + bounds.Height)) return null;
            // Past the first few, a part is counted with the one before it.
            if (rest.Count < Parts) rest.Add(bounds);
            else rest[^1] = Rect.Union(rest[^1], bounds);
        }
        return (picture, rest);
    }

    /// <summary>
    /// A picture copied into the frame pixel for pixel (a background, a shadow) is most of the work of a small place:
    /// only the pixels of the places are copied. Any other picture stays whole.
    /// </summary>
    private static Drawing Cut(ImageDrawing image, Matrix to, List<Int32Rect> places)
    {
        if (to.M11 != 1 || to.M22 != 1 || to.M12 != 0 || to.M21 != 0 || image.ImageSource is not BitmapSource picture
            || picture.Format != PixelFormats.Pbgra32 && picture.Format != PixelFormats.Bgr32) return image;
        double x = image.Rect.X + to.OffsetX, y = image.Rect.Y + to.OffsetY;
        if (x != Math.Round(x) || y != Math.Round(y) || image.Rect.Width != picture.PixelWidth || image.Rect.Height != picture.PixelHeight) return image;
        var pieces = new DrawingGroup();
        foreach (var p in places)
        {
            int x0 = Math.Max(p.X, (int)x), y0 = Math.Max(p.Y, (int)y);
            int w = Math.Min(p.X + p.Width, (int)x + picture.PixelWidth) - x0, h = Math.Min(p.Y + p.Height, (int)y + picture.PixelHeight) - y0;
            if (w <= 0 || h <= 0) continue;
            var pixels = GC.AllocateUninitializedArray<byte>(w * h * 4);
            picture.CopyPixels(new Int32Rect(x0 - (int)x, y0 - (int)y, w, h), pixels, w * 4, 0);
            var piece = BitmapSource.Create(w, h, 96, 96, picture.Format, null, pixels, w * 4);
            piece.Freeze();
            pieces.Children.Add(new ImageDrawing(piece, new Rect(x0 - to.OffsetX, y0 - to.OffsetY, w, h)));
        }
        return pieces;
    }

    /// <summary>
    /// A plain box of one colour (a window's paper, say) without most of what lies outside the places: its edges that are
    /// in or near them stay exactly where they are, and those further away come nearer.
    /// </summary>
    private static Drawing Trimmed(GeometryDrawing fill, Rect box, Matrix to, List<Int32Rect> places)
    {
        if (to.M11 != 1 || to.M22 != 1 || to.M12 != 0 || to.M21 != 0) return fill;
        var near = Rect.Empty;
        foreach (var p in places) near.Union(new Rect(p.X, p.Y, p.Width, p.Height));
        near.Offset(-to.OffsetX, -to.OffsetY);
        near.Inflate(4, 4);
        double x0 = Math.Max(box.Left, near.Left), y0 = Math.Max(box.Top, near.Top), x1 = Math.Min(box.Right, near.Right), y1 = Math.Min(box.Bottom, near.Bottom);
        if (x1 <= x0 || y1 <= y0 || (x1 - x0) * (y1 - y0) > box.Width * box.Height / 2) return fill;
        return new GeometryDrawing(fill.Brush, null, new RectangleGeometry(new Rect(new Point(x0, y0), new Point(x1, y1))));
    }

    private static bool Reaches(Rect bounds, Matrix to, List<Int32Rect> places)
    {
        bounds.Transform(to);
        bounds.Inflate(Edge, Edge);
        return places.Exists(p => bounds.IntersectsWith(new Rect(p.X, p.Y, p.Width, p.Height)));
    }
}