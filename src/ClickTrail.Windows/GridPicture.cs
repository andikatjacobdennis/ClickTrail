using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Windows;

/// <summary>
/// A picture made ready to be drawn at any size and sub-pixel position straight onto the frame's own pixel grid.
/// Each frame pixel is the average of the picture pixels under it, weighted by how much of each one it covers.
/// Drawn larger than its own pixels, every picture pixel stays a hard-edged block, so letters stay crisp at any zoom.
/// Drawn smaller, all the pixels under a frame pixel are counted, so nothing shimmers. The result has exactly the
/// frame's pixels, so it is drawn one to one and is not scaled again.
/// </summary>
internal sealed class GridPicture
{
    private readonly int[] _pixels; // premultiplied BGRA, one int a pixel
    public int Width { get; }
    public int Height { get; }

    public GridPicture(BitmapSource image)
    {
        var src = image.Format == PixelFormats.Pbgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        Width = src.PixelWidth;
        Height = src.PixelHeight;
        _pixels = new int[Width * Height];
        src.CopyPixels(_pixels, Width * 4, 0);
    }

    /// <summary>
    /// The frame pixels the picture covers when its whole area is placed at <paramref name="placed"/> (in frame pixels),
    /// cut to <paramref name="within"/>: a picture to draw one to one at the returned position, or null when nothing shows.
    /// </summary>
    public (BitmapSource Picture, Int32Rect At)? Draw(Rect placed, Rect within)
    {
        var show = Rect.Intersect(placed, within);
        if (show.IsEmpty || placed.Width <= 0 || placed.Height <= 0) return null;
        int x0 = (int)Math.Floor(show.Left), x1 = (int)Math.Ceiling(show.Right);
        int y0 = (int)Math.Floor(show.Top), y1 = (int)Math.Ceiling(show.Bottom);
        int w = x1 - x0, h = y1 - y0;
        if (w <= 0 || h <= 0) return null;

        var cols = Weights(x0, w, placed.X, placed.Width / Width, Width);
        var rows = Weights(y0, h, placed.Y, placed.Height / Height, Height);
        int c0 = cols.First, cn = cols.Last - cols.First + 1;
        var output = new int[w * h];
        var pixels = _pixels;
        int stride = Width;
        Parallel.For(0, h, () => new float[cn * 4], (y, _, line) =>
        {
            // Down: the picture rows under this frame row, summed by how much of each is covered.
            Array.Clear(line);
            for (int k = rows.Start[y], end = rows.Start[y + 1]; k < end; k++)
            {
                float wt = rows.Weight[k];
                int from = rows.Index[k] * stride + c0;
                for (int c = 0; c < cn; c++)
                {
                    int p = pixels[from + c];
                    if (p == 0) continue;
                    int o = c * 4;
                    line[o] += wt * (p & 0xFF);
                    line[o + 1] += wt * ((p >> 8) & 0xFF);
                    line[o + 2] += wt * ((p >> 16) & 0xFF);
                    line[o + 3] += wt * ((p >>> 24) & 0xFF);
                }
            }
            // Across: the same for the columns.
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                float b = 0, g = 0, r = 0, a = 0;
                for (int k = cols.Start[x], end = cols.Start[x + 1]; k < end; k++)
                {
                    float wt = cols.Weight[k];
                    int o = (cols.Index[k] - c0) * 4;
                    b += wt * line[o];
                    g += wt * line[o + 1];
                    r += wt * line[o + 2];
                    a += wt * line[o + 3];
                }
                int A = Byte(a);
                output[row + x] = Math.Min(Byte(b), A) | (Math.Min(Byte(g), A) << 8) | (Math.Min(Byte(r), A) << 16) | (A << 24);
            }
            return line;
        }, _ => { });
        var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, output, w * 4);
        picture.Freeze();
        return (picture, new Int32Rect(x0, y0, w, h));
    }

    private static int Byte(float v) => v <= 0 ? 0 : v >= 254.5f ? 255 : (int)(v + 0.5f);

    /// <summary>For each frame pixel along one direction: which picture pixels it covers, and how much of each.</summary>
    private sealed class Spans
    {
        public required int[] Start;   // where each frame pixel's list begins (one more entry at the end)
        public required int[] Index;   // picture pixel
        public required float[] Weight; // share of the frame pixel it covers
        public int First, Last;        // the lowest and highest picture pixel used
    }

    private static Spans Weights(int from, int count, double origin, double scale, int size)
    {
        var start = new int[count + 1];
        var index = new List<int>(count * 3);
        var weight = new List<float>(count * 3);
        int first = int.MaxValue, last = int.MinValue;
        for (int i = 0; i < count; i++)
        {
            start[i] = index.Count;
            // The frame pixel [p, p + 1) in picture pixels.
            double u0 = (from + i - origin) / scale, u1 = (from + i + 1 - origin) / scale;
            double lo = Math.Max(0, u0), hi = Math.Min(size, u1);
            for (int s = (int)Math.Floor(lo); s < hi && s < size; s++)
            {
                double cover = Math.Min(hi, s + 1) - Math.Max(lo, s);
                if (cover <= 1e-9) continue;
                index.Add(s);
                weight.Add((float)(cover * scale));
                first = Math.Min(first, s);
                last = Math.Max(last, s);
            }
        }
        start[count] = index.Count;
        if (first > last) first = last = 0;
        return new Spans { Start = start, Index = index.ToArray(), Weight = weight.ToArray(), First = first, Last = last };
    }
}
