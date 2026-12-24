using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>One picture with every effect on the same sample scene, each with its name and its settings.</summary>
internal static class EffectSheet
{
    private const int TileWidth = 400, TileHeight = 225, Columns = 7, Gap = 20, Margin = 36, Label = 76, Head = 62;

    public static byte[] Make(IProgress<int>? progress, CancellationToken ct)
    {
        // The sample is drawn by the program itself, and only needed while the sheet is made.
        var folder = Path.Combine(Path.GetTempPath(), "clicktrail-effects-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var picture = Path.Combine(folder, "sample.png");
            File.WriteAllBytes(picture, ThumbnailMaker.OnSta(() =>
            {
                using var kept = new MemoryStream();
                new PngBitmapEncoder { Frames = { BitmapFrame.Create(SamplePicture.Lake(1280, 720)) } }.Save(kept);
                return kept.ToArray();
            }));
            var shader = Path.Combine(folder, "own.hlsl");
            File.WriteAllText(shader, ShaderFile.Sample);
            var (video, samples) = EffectGallery.Make(picture.Replace('\\', '/'), shader.Replace('\\', '/'));
            var timeline = new CompositionTimeline(video);
            var (w, h) = video.Size;
            var small = new List<BitmapSource>();
            using (var drawer = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()))
                foreach (var s in samples)
                {
                    ct.ThrowIfCancellationRequested();
                    var full = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, drawer.RenderAsync((int)Math.Round((timeline.Starts[s.Scene] + s.At) * video.Canvas.Fps)).GetAwaiter().GetResult(), w * 4);
                    // Copied at its small size at once: no full frame is kept.
                    var made = new WriteableBitmap(new FormatConvertedBitmap(new TransformedBitmap(full, new ScaleTransform(TileWidth / (double)w, TileHeight / (double)h)), PixelFormats.Pbgra32, null, 0));
                    made.Freeze();
                    small.Add(made);
                    progress?.Report(small.Count * 100 / samples.Count);
                }
            return ThumbnailMaker.OnSta(() => Sheet(samples, small));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static byte[] Sheet(IReadOnlyList<EffectSample> samples, List<BitmapSource> pictures)
    {
        var groups = samples.Select((s, i) => (Sample: s, Picture: pictures[i])).GroupBy(x => x.Sample.Group).ToList();
        int width = Margin * 2 + Columns * (TileWidth + Gap) - Gap, height = Margin * 2 + 64 + groups.Sum(g => Head + (g.Count() + Columns - 1) / Columns * (TileHeight + Label + Gap));
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        var bold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var plain = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        FormattedText Text(string text, double size, Color colour, Typeface face, double max, int lines = 1) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, new SolidColorBrush(colour), 1) { MaxTextWidth = Math.Max(20, max), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis };
        Color white = Colors.White, soft = Color.FromRgb(0xB4, 0xBB, 0xC7), accent = Color.FromRgb(0xF5, 0xC2, 0x3D);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1B)), null, new Rect(0, 0, width, height));
            dc.DrawText(Text("Effects", 34, white, bold, 400), new Point(Margin, Margin - 8));
            dc.DrawText(Text("Each on the same scene, with the settings under it. An effect is shown in full (\"value\": 1).", 20, soft, plain, width - 460), new Point(Margin + 170, Margin + 6));
            double y = Margin + 64;
            foreach (var g in groups)
            {
                dc.DrawText(Text(g.Key, 24, accent, bold, width - Margin * 2), new Point(Margin, y + 6));
                y += Head;
                int i = 0;
                foreach (var (sample, picture) in g)
                {
                    double x = Margin + i % Columns * (TileWidth + Gap), top = y + i / Columns * (TileHeight + Label + Gap);
                    dc.DrawImage(picture, new Rect(x, top, TileWidth, TileHeight));
                    dc.DrawText(Text(sample.Name, 20, white, bold, TileWidth), new Point(x, top + TileHeight + 5));
                    if (sample.Settings.Length > 0) dc.DrawText(Text(sample.Settings, 15, soft, plain, TileWidth, 2), new Point(x, top + TileHeight + 32));
                    i++;
                }
                y += (i + Columns - 1) / Columns * (TileHeight + Label + Gap);
            }
        }
        return ThumbnailMaker.Png(visual, width, height);
    }
}
