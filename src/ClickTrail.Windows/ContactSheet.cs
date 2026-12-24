using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// One picture with a frame of every scene, each with its number, its time and its title, so the look of a whole
/// video (its colours, its rhythm, a scene that does not belong) can be seen at a glance.
/// </summary>
internal static class ContactSheet
{
    /// <summary>How wide each frame is on the sheet.</summary>
    public const int FrameWidth = 384;

    /// <summary>
    /// The moment of each scene that shows it best: near its end, when everything on it has arrived, before the next
    /// scene comes in.
    /// </summary>
    public static IReadOnlyList<int> Frames(CompositionTimeline timeline)
    {
        int fps = timeline.Composition.Canvas.Fps;
        return Enumerable.Range(0, timeline.Starts.Count)
            .Select(i => Math.Clamp((int)((timeline.Starts[i] + Math.Max(timeline.Lengths[i] * 0.5, timeline.Lengths[i] - 0.4)) * fps), 0, Math.Max(0, timeline.FrameCount - 1))).ToList();
    }

    /// <summary>The sheet as a PNG. <paramref name="draw"/> gives a frame's pixels (premultiplied BGRA, the video's size).</summary>
    public static byte[] Make(CompositionTimeline timeline, Func<int, byte[]> draw, CancellationToken ct)
    {
        var c = timeline.Composition;
        var (w, h) = c.Size;
        double scale = FrameWidth / (double)w;
        int fw = FrameWidth, fh = Math.Max(1, (int)Math.Round(h * scale));
        var small = new List<BitmapSource>();
        foreach (var f in Frames(timeline))
        {
            ct.ThrowIfCancellationRequested();
            var full = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, draw(f), w * 4);
            // Copied at its small size at once: no full frame is kept.
            var made = new WriteableBitmap(new FormatConvertedBitmap(new TransformedBitmap(full, new ScaleTransform(fw / (double)w, fh / (double)h)), PixelFormats.Pbgra32, null, 0));
            made.Freeze();
            small.Add(made);
        }
        return ThumbnailMaker.OnSta(() => Sheet(timeline, small, fw, fh));
    }

    private static byte[] Sheet(CompositionTimeline timeline, List<BitmapSource> frames, int fw, int fh)
    {
        const int gap = 20, margin = 32, label = 52, head = 64;
        var c = timeline.Composition;
        // As close to the shape of a screen as whole columns allow.
        int columns = Math.Clamp((int)Math.Round(Math.Sqrt(frames.Count * (fh + label) * 1.6 / fw)), 1, 12);
        int rows = (frames.Count + columns - 1) / columns;
        int width = margin * 2 + columns * (fw + gap) - gap, height = margin * 2 + head + rows * (fh + label + gap) - gap;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        var bold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var plain = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        FormattedText Text(string text, double size, Color colour, Typeface face, double max) =>
            new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, new SolidColorBrush(colour), 1) { MaxTextWidth = Math.Max(20, max), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        string Clock(double s) => s >= 3600 ? TimeSpan.FromSeconds(s).ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : string.Create(CultureInfo.InvariantCulture, $"{(int)(s / 60)}:{(int)(s % 60):00}");
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1B)), null, new Rect(0, 0, width, height));
            var title = Text(c.PlainTitle is { Length: > 0 } t ? t : "Video", 30, Colors.White, bold, width - margin * 2 - 260);
            dc.DrawText(title, new Point(margin, margin - 6));
            var facts = Text($"{frames.Count} scenes, {Clock(timeline.Duration)}", 20, Color.FromRgb(0xA0, 0xA7, 0xB4), plain, 250);
            dc.DrawText(facts, new Point(width - margin - facts.Width, margin + 3));
            for (int i = 0; i < frames.Count; i++)
            {
                double x = margin + i % columns * (fw + gap), y = margin + head + i / columns * (fh + label + gap);
                dc.DrawImage(frames[i], new Rect(x, y, fw, fh));
                var s = c.Scenes[i];
                var number = Text($"{i + 1}", 20, Color.FromRgb(0xF5, 0xC2, 0x3D), bold, 80);
                dc.DrawText(number, new Point(x, y + fh + 6));
                var at = Text(Clock(timeline.Starts[i]), 17, Color.FromRgb(0xA0, 0xA7, 0xB4), plain, 100);
                dc.DrawText(at, new Point(x + fw - at.Width, y + fh + 8));
                string name = s.Chapter is { Length: > 0 } chapter ? chapter : CompositionDiff.Name(s);
                dc.DrawText(Text(name, 17, Color.FromRgb(0xE5, 0xE9, 0xF0), plain, fw - number.Width - at.Width - 28), new Point(x + number.Width + 12, y + fh + 8));
            }
        }
        return ThumbnailMaker.Png(visual, width, height);
    }
}
