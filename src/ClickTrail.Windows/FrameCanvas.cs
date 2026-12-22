using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Windows;

/// <summary>
/// Paints a video's drawings one after another. A drawing that differs from the one before only in places (a letter
/// typed, a caption changed) is painted again only there; the rest of the picture is already right, because the same
/// instructions made it. The pixels are the same as when it is painted whole: everything that reaches into a place is
/// painted in full, in its order, and only the place's pixels are taken. In the same way, a drawing that begins with a
/// picture of the whole frame (a background, two scenes mixed) starts from that picture's pixels, and only the places
/// with something over it are painted. (A clip around the place would be simpler, but letters, curves and gradients are
/// rounded a little differently inside one.)
/// </summary>
internal sealed class FrameCanvas(int width, int height)
{
    /// <summary>At most this many places are painted apart; more are put together.</summary>
    private const int Places = 4;

    /// <summary>Room around a place for the soft edges of its shapes and letters.</summary>
    private const int Margin = 4;

    /// <summary>When more than this share of the frame differs, it is painted whole.</summary>
    private const double Most = 0.6;

    private readonly RenderTargetBitmap _target = new(width, height, 96, 96, PixelFormats.Pbgra32);
    private DrawingKey? _last;
    private byte[]? _pixels;

    /// <summary>Where the last drawing was painted; null when it was painted whole.</summary>
    internal List<Int32Rect>? LastPlaces { get; private set; }

    /// <summary>How many drawings were painted only in places.</summary>
    public int InPlaces { get; private set; }

    /// <summary>Paints <paramref name="visual"/>, and gives the whole picture's pixels. Read them only: the next picture is made from them.</summary>
    /// <param name="key">What it draws; null when that is not known exactly (it is then painted whole).</param>
    public byte[] Paint(DrawingVisual visual, DrawingKey? key)
    {
        var places = key?.Drawn is not null && _last is not null && _pixels is not null ? Merged(key.ChangedSince(_last)) : null;
        BitmapSource? under = null;
        if (places is null && key?.Drawn is { } drawn && DrawingPart.Over(drawn, width, height) is var (picture, rest) && Merged(rest) is { } over)
            (under, places) = (picture, over);
        var pixels = GC.AllocateUninitializedArray<byte>(width * height * 4);
        _target.Clear();
        if (places is null)
        {
            _target.Render(visual);
            _target.CopyPixels(pixels, width * 4, 0);
        }
        else
        {
            if (under is null) Buffer.BlockCopy(_pixels!, 0, pixels, 0, pixels.Length);
            else under.CopyPixels(pixels, width * 4, 0);
            if (places.Count > 0)
            {
                var part = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(part, RenderOptions.GetBitmapScalingMode(visual));
                using (var dc = part.RenderOpen())
                    if (DrawingPart.Of(key!.Drawn!, places) is { } drawing) dc.DrawDrawing(drawing);
                _target.Render(part);
                foreach (var p in places) _target.CopyPixels(p, pixels, width * 4, (p.Y * width + p.X) * 4);
            }
            InPlaces++;
        }
        (_last, _pixels, LastPlaces) = (key, pixels, places);
        return pixels;
    }

    /// <summary>The places on whole pixels with room around them, those that touch put together; null to paint the whole frame.</summary>
    private List<Int32Rect>? Merged(List<Rect>? changed)
    {
        if (changed is null) return null;
        var places = new List<Int32Rect>();
        foreach (var c in changed)
        {
            double x0 = Math.Max(0, Math.Floor(c.Left) - Margin), y0 = Math.Max(0, Math.Floor(c.Top) - Margin);
            double x1 = Math.Min(width, Math.Ceiling(c.Right) + Margin), y1 = Math.Min(height, Math.Ceiling(c.Bottom) + Margin);
            if (x1 <= x0 || y1 <= y0) continue; // outside the frame
            Put(new Int32Rect((int)x0, (int)y0, (int)(x1 - x0), (int)(y1 - y0)));
        }
        while (places.Count > Places)
        {
            // The two that together add the least.
            (long added, int a, int b) best = (long.MaxValue, 0, 1);
            for (int i = 0; i < places.Count; i++)
                for (int j = i + 1; j < places.Count; j++)
                    if (Area(Both(places[i], places[j])) - Area(places[i]) - Area(places[j]) is var added && added < best.added) best = (added, i, j);
            var both = Both(places[best.a], places[best.b]);
            places.RemoveAt(best.b);
            places.RemoveAt(best.a);
            Put(both);
        }
        return places.Sum(Area) > Most * width * height ? null : places;

        // Places that touch are painted as one.
        void Put(Int32Rect place)
        {
            for (int i = places.FindIndex(p => Touch(p, place)); i >= 0; i = places.FindIndex(p => Touch(p, place)))
            {
                place = Both(place, places[i]);
                places.RemoveAt(i);
            }
            places.Add(place);
        }
    }

    private static long Area(Int32Rect r) => (long)r.Width * r.Height;
    private static bool Touch(Int32Rect a, Int32Rect b) => a.X <= b.X + b.Width && b.X <= a.X + a.Width && a.Y <= b.Y + b.Height && b.Y <= a.Y + a.Height;

    private static Int32Rect Both(Int32Rect a, Int32Rect b)
    {
        int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new Int32Rect(x, y, Math.Max(a.X + a.Width, b.X + b.Width) - x, Math.Max(a.Y + a.Height, b.Y + b.Height) - y);
    }
}