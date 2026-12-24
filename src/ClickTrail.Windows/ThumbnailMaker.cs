using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Thumbnails (1280 × 720 PNG) made from a <see cref="ThumbnailSpec"/>: a few big words with a thick outline on one
/// side and a cropped, enlarged screen on the other; and a sheet that shows each thumbnail at the sizes viewers see it
/// at in lists, side by side, to choose between them.
/// </summary>
public static class ThumbnailMaker
{
    public const int Width = 1280, Height = 720;

    /// <summary>The sizes thumbnails are seen at in lists: a grid of videos, and a narrow list beside a playing video.</summary>
    public static readonly IReadOnlyList<(int Width, int Height)> SeenAt = new[] { (320, 180), (168, 94) };

    /// <summary>Below this height (pixels) at the smallest size, letters are hard to read.</summary>
    public const double ReadableAtSmallest = 9;

    /// <summary>
    /// One thumbnail. <paramref name="picture"/> is the screen or picture to show (null: words only);
    /// <paramref name="focus"/> is where to crop it around when the spec gives no crop. <paramref name="note"/> says
    /// when the words will be hard to read at list size.
    /// </summary>
    public static byte[] Make(VideoComposition c, ThumbnailSpec spec, string? picture, PixelPoint? focus, out string? note,
        IReadOnlyList<Rect>? hidden = null)
    {
        string? found = null;
        var png = OnSta(() => Draw(c, spec, picture, focus, hidden, out found));
        note = found;
        return png;
    }

    /// <summary>A sheet with each thumbnail large and at the sizes it is seen at in lists, one row each.</summary>
    public static byte[] CompareSheet(IReadOnlyList<byte[]> thumbnails) => OnSta(() => Sheet(thumbnails));

    private static byte[] Draw(VideoComposition c, ThumbnailSpec spec, string? picturePath, PixelPoint? focus, IReadOnlyList<Rect>? hidden, out string? note)
    {
        note = null;
        var background = Colour(c.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        var background2 = Colour(c.Canvas.Background2, Darker(background));
        var accent = Colour(c.Brand.Accent, Color.FromRgb(0xF5, 0xC2, 0x3D));
        var ink = Colour(spec.Color, Colors.White);
        var outline = Colour(spec.Outline, Color.FromRgb(0x0B, 0x0F, 0x19));
        var picture = picturePath is null ? null : Load(picturePath);
        // What the video blurs, the thumbnail blurs too: it is the picture most people see.
        if (picture is not null && hidden is { Count: > 0 }) picture = Hidden(picture, hidden);

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(background, background2, 45), null, new Rect(0, 0, Width, Height));
            // A soft glow of the accent colour behind the words.
            bool left = spec.Side == ThumbnailSide.Left;
            var glow = new RadialGradientBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B), Color.FromArgb(0, accent.R, accent.G, accent.B));
            dc.DrawEllipse(glow, null, new Point(left ? Width * 0.22 : Width * 0.78, Height * 0.55), Width * 0.4, Height * 0.6);

            Rect words = new(60, 70, Width - 120, Height - 140);
            if (picture is not null)
            {
                // The screen on one side, cropped round what matters and enlarged so its text can be read.
                var frame = left ? new Rect(Width * 0.47, 56, Width * 0.53 - 44, Height - 112) : new Rect(44, 56, Width * 0.53 - 44, Height - 112);
                var crop = Crop(picture, spec.Crop, focus, frame.Width / frame.Height);
                var shadow = frame;
                shadow.Offset(10, 14);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), null, shadow, 22, 22);
                dc.PushClip(new RectangleGeometry(frame, 18, 18));
                var cropped = new CroppedBitmap(picture, crop);
                cropped.Freeze();
                dc.DrawImage(cropped, frame);
                dc.Pop();
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(accent), 8), frame, 18, 18);
                words = left ? new Rect(56, 70, Width * 0.47 - 90, Height - 140) : new Rect(Width * 0.53 + 34, 70, Width * 0.47 - 90, Height - 140);
            }

            string text = (spec.Text is { Length: > 0 } t ? t : c.PlainTitle ?? "").Trim();
            if (text.Length == 0) text = " ";
            var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
            var semi = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            FormattedText? sub = spec.Subtitle is { Length: > 0 } s
                ? new FormattedText(s.Trim(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, semi, 40, new SolidColorBrush(accent), 1)
                  { MaxTextWidth = words.Width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis }
                : null;
            double room = words.Height - (sub is null ? 0 : sub.Height + 18) - 40;
            // The largest size at which the words fit in three lines (four for many words).
            int lines = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 6 ? 4 : 3;
            FormattedText big = Big(text, face, ink, 168, words.Width);
            for (double size = 168; size >= 44; size -= 4)
            {
                big = Big(text, face, ink, size, words.Width);
                if (big.Height <= room && big.Height <= size * 1.08 * lines + 1 && !Breaks(text, face, size, words.Width)) break;
            }
            double block = (sub is null ? 0 : sub.Height + 18) + big.Height + 40;
            double y = words.Y + (words.Height - block) / 2;
            double x = words.X;
            if (sub is not null)
            {
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(outline), 6) { LineJoin = PenLineJoin.Round }, sub.BuildGeometry(new Point(x, y)));
                dc.DrawText(sub, new Point(x, y));
                y += sub.Height + 18;
            }
            var shape = big.BuildGeometry(new Point(x, y));
            double thickness = Math.Max(6, big.LineHeight * 0.14);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), thickness) { LineJoin = PenLineJoin.Round }, Moved(shape, 5, 7));
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(outline), thickness) { LineJoin = PenLineJoin.Round }, shape);
            dc.DrawGeometry(new SolidColorBrush(ink), null, shape);
            dc.DrawRoundedRectangle(new SolidColorBrush(accent), null, new Rect(x, y + big.Height + 18, Math.Min(180, words.Width * 0.4), 12), 6, 6);

            // How tall the capital letters are at the smallest list size (about 0.7 of the type size).
            double capital = BigSize(big) * 0.7 * SeenAt[^1].Width / Width;
            if (capital < ReadableAtSmallest)
                note = string.Create(CultureInfo.InvariantCulture,
                    $"The big words are about {capital:0} pixels tall when the thumbnail is {SeenAt[^1].Width} pixels wide in a list: use fewer words so they can be larger.");
        }
        return Png(visual, Width, Height);
    }

    private static double BigSize(FormattedText t) => t.LineHeight / 1.08;

    private static FormattedText Big(string text, Typeface face, Color ink, double size, double width) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, new SolidColorBrush(ink), 1)
        {
            MaxTextWidth = width, LineHeight = size * 1.08, TextAlignment = TextAlignment.Left,
        };

    /// <summary>Whether a single word is wider than the room (it would be broken in the middle).</summary>
    private static bool Breaks(string text, Typeface face, double size, double width) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w =>
            new FormattedText(w, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.White, 1).WidthIncludingTrailingWhitespace > width);

    private static Geometry Moved(Geometry g, double dx, double dy)
    {
        var copy = g.Clone();
        copy.Transform = new TranslateTransform(dx, dy);
        return copy;
    }

    /// <summary>The part of the picture to show: the spec's crop, or half the picture's width round the focus, in the frame's shape.</summary>
    internal static Int32Rect Crop(BitmapSource picture, CropBox? box, PixelPoint? focus, double aspect)
    {
        int iw = picture.PixelWidth, ih = picture.PixelHeight;
        double x, y, w, h;
        if (box is { Width: > 0, Height: > 0 })
        {
            (x, y, w, h) = (box.X, box.Y, box.Width, box.Height);
            // Widened to the frame's shape round its middle, so nothing is stretched.
            double cx = x + w / 2, cy = y + h / 2;
            if (w / h < aspect) w = h * aspect; else h = w / aspect;
            (x, y) = (cx - w / 2, cy - h / 2);
        }
        else
        {
            w = iw * 0.5;
            h = w / aspect;
            if (h > ih) (h, w) = (ih, ih * aspect);
            var f = focus ?? new PixelPoint(iw / 2, ih / 2);
            (x, y) = (f.X - w / 2, f.Y - h / 2);
        }
        double k = Math.Min(1, Math.Min(iw / w, ih / h));
        (w, h) = (w * k, h * k);
        x = Math.Clamp(x, 0, iw - w);
        y = Math.Clamp(y, 0, ih - h);
        int rx = (int)Math.Round(x), ry = (int)Math.Round(y);
        return new Int32Rect(rx, ry, Math.Clamp((int)Math.Round(w), 1, iw - rx), Math.Clamp((int)Math.Round(h), 1, ih - ry));
    }

    private static byte[] Sheet(IReadOnlyList<byte[]> thumbnails)
    {
        const int big = 640, gap = 32, label = 44, margin = 40;
        int width = margin * 2 + big + SeenAt.Sum(s => s.Width + gap);
        int row = big * 9 / 16 + label + gap;
        int height = margin * 2 + Math.Max(1, thumbnails.Count) * row - gap;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0F, 0x0F, 0x12)), null, new Rect(0, 0, width, height));
            for (int i = 0; i < thumbnails.Count; i++)
            {
                var image = Decode(thumbnails[i]);
                double top = margin + i * row, x = margin;
                dc.DrawText(new FormattedText($"Thumbnail {i + 1}", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 24, Brushes.White, 1), new Point(x, top));
                foreach (var (w, h) in new[] { (big, big * 9 / 16) }.Concat(SeenAt))
                {
                    if (w != big)
                        dc.DrawText(new FormattedText($"{w} × {h}", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 18,
                            new SolidColorBrush(Color.FromRgb(0xA0, 0xA4, 0xAE)), 1), new Point(x, top + 4));
                    var at = new Rect(x, top + label, w, h);
                    dc.PushClip(new RectangleGeometry(at, Math.Max(4, w / 40.0), Math.Max(4, w / 40.0)));
                    dc.DrawImage(image, at);
                    dc.Pop();
                    x += w + gap;
                }
            }
        }
        return Png(visual, width, height);
    }

    private static BitmapSource Decode(byte[] png)
    {
        using var ms = new MemoryStream(png);
        var frame = BitmapFrame.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    /// <summary>
    /// The picture with each area (in its pixels) made into blocks of about 14 pixels, as the video's blur shows it.
    /// </summary>
    internal static BitmapSource Hidden(BitmapSource picture, IReadOnlyList<Rect> areas)
    {
        int w = picture.PixelWidth, h = picture.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(picture, new Rect(0, 0, w, h));
            foreach (var a in areas)
            {
                int x = (int)Math.Clamp(Math.Floor(a.X), 0, w), y = (int)Math.Clamp(Math.Floor(a.Y), 0, h);
                int aw = (int)Math.Min(w - x, Math.Ceiling(a.Right) - x), ah = (int)Math.Min(h - y, Math.Ceiling(a.Bottom) - y);
                if (aw < 1 || ah < 1) continue;
                double k = Math.Max(1.0 / Math.Max(aw, ah), 1.0 / 14);
                var small = new TransformedBitmap(new CroppedBitmap(picture, new Int32Rect(x, y, aw, ah)),
                    new ScaleTransform(Math.Max(k, 1.0 / aw), Math.Max(k, 1.0 / ah)));
                var group = new DrawingGroup();
                RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
                using (var g = group.Open()) g.DrawImage(small, new Rect(x, y, aw, ah));
                dc.DrawDrawing(group);
            }
        }
        var made = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        made.Render(visual);
        made.Freeze();
        return made;
    }

    private static BitmapSource? Load(string path)
    {
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".bmp")) return null;
            using var fs = File.OpenRead(path);
            var frame = BitmapFrame.Create(fs, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            BitmapSource picture = frame.Format == PixelFormats.Pbgra32 || frame.Format == PixelFormats.Bgra32 ? frame : new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
            picture.Freeze();
            return picture;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException)
        {
            return null;
        }
    }

    internal static byte[] Png(Visual visual, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static Color Colour(string? text, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        try { return (Color)ColorConverter.ConvertFromString(text.Trim()); }
        catch (Exception ex) when (ex is FormatException or NotSupportedException) { return fallback; }
    }

    private static Color Darker(Color c) => Color.FromRgb((byte)(c.R * 0.6), (byte)(c.G * 0.6), (byte)(c.B * 0.6));

    /// <summary>Runs WPF drawing on a thread of its own (it needs one) and waits for the result.</summary>
    internal static T OnSta<T>(Func<T> work)
    {
        T result = default!;
        Exception? failed = null;
        using var queue = new BlockingCollection<Action>();
        queue.Add(() =>
        {
            try { result = work(); }
            catch (Exception ex) { failed = ex; }
        });
        queue.CompleteAdding();
        StaThreads.Start(queue, "ClickTrail thumbnail").Join();
        if (failed is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
        return result;
    }
}
