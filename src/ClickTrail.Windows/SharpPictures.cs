using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;

namespace ClickTrail.Windows;

/// <summary>Pictures taken from a video before it is rendered: stills in full size for articles and slides, and one scene's drawing on its own, sharp at any size.</summary>
public sealed partial class VideoWriter
{
    /// <summary>
    /// The video made ready to be drawn without reading its narration aloud: words read before keep their timing, and the
    /// others are given the time they take to read. <c>Exact</c>: nothing had to be guessed.
    /// </summary>
    private (Ready Ready, bool Exact) PrepareQuietly(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots, List<string> notes, IProgress<int>? progress, CancellationToken ct)
    {
        var quiet = new QuietNarrator(_narrator);
        var ready = new VideoWriter(quiet).Prepare(composition, session, screenshots, soundOnly: false, notes, progress, ct);
        return (ready, quiet.Guessed == 0);
    }

    public StillSet? Pictures(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots,
        Func<CompositionTimeline, IReadOnlyList<double>> choose, int width, bool png, bool exact, List<string> notes, IProgress<int>? progress, CancellationToken ct)
    {
        var (prepared, known) = exact ? (Prepare(composition, session, screenshots, soundOnly: false, notes, progress, ct), true)
            : PrepareQuietly(composition, session, screenshots, notes, progress, ct);
        using var ready = prepared;
        var times = choose(ready.Timeline);
        var (w, h) = ready.Composition.Size;
        int fps = ready.Composition.Canvas.Fps, last = Math.Max(0, ready.Timeline.FrameCount - 1);
        double scale = Math.Min(1, width / (double)w);
        using var drawer = ready.Drawer();
        (progress as IRenderProgress)?.Begin("frames", "pictures", times.Count);
        var made = new List<byte[]>();
        foreach (var time in times)
        {
            ct.ThrowIfCancellationRequested();
            var pixels = drawer.RenderAsync(Math.Clamp((int)Math.Floor(time * fps), 0, last)).GetAwaiter().GetResult();
            BitmapSource picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
            if (scale < 1) picture = new TransformedBitmap(picture, new ScaleTransform(scale, scale));
            BitmapEncoder encoder = png ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 92 };
            encoder.Frames.Add(BitmapFrame.Create(png && ready.Composition.Canvas.Transparent ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0)));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            made.Add(ms.ToArray());
            progress?.Report(made.Count);
        }
        return new StillSet(ready.Timeline, made, known);
    }

    public CompositionTimeline? Timed(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots, List<string> notes, CancellationToken ct)
    {
        using var ready = Prepare(composition, session, screenshots, soundOnly: true, notes, null, ct);
        return ready.Timeline;
    }

    /// <summary>A copy of the video in which its scenes draw only themselves: no chapter sign, captions, bar or presenter, on the background that is wanted.</summary>
    private static VideoComposition Bare(VideoComposition composition, PictureWanted wanted)
    {
        var c = DeliveryPresets.Copy(composition);
        if (wanted.Scene < 1 || wanted.Scene > c.Scenes.Count) throw new ArgumentException($"The scene must be 1 to {c.Scenes.Count}.");
        var canvas = c.Canvas;
        (canvas.ProgressBar, canvas.Captions, canvas.Signpost, canvas.SafeAreas, canvas.Drift, canvas.Transparent) = (false, false, false, false, false, true);
        if (canvas.Progress is ProgressStyle.Ring or ProgressStyle.Chapters) canvas.Progress = ProgressStyle.Bar;
        c.Brand.Logo = null;
        c.Brand.Watermark = null;
        (c.Presenter, c.Look, c.Goals, c.Recap, c.ColdOpen, c.Place, c.Recall, c.Quizzes, c.Exercises, c.Terms) = (null, null, null, null, null, null, null, null, null, null);
        c.Signer = null;
        foreach (var s in c.Scenes) s.Signer = null;
        // The colours of words and lines follow the background, so a light one gives dark ink.
        if (wanted.Background is { } colour)
        {
            if (Colour.Parse(colour) is null) throw new ArgumentException($"\"{colour}\" is not a colour like \"#FFFFFF\".");
            (canvas.Background, canvas.Background2) = (colour, null);
        }
        canvas.Backdrop = Backdrop.Gradient;
        for (int i = 0; i < c.Scenes.Count; i++) c.Scenes[i].Number = composition.Scenes[i].Number ?? i + 1;
        var scene = c.Scenes[wanted.Scene - 1];
        scene.Look = null;
        scene.Caption = null;
        scene.Transition = TransitionKind.Cut;
        return c;
    }

    /// <summary>
    /// One scene's drawing without the video round it (its chapter sign, captions, bar and presenter), cut to what is drawn.
    /// As SVG it is made of shapes; as PNG it is drawn at twice the video's size. A 3D scene can go round in a loop.
    /// </summary>
    public byte[]? SharpPicture(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots, PictureWanted wanted, List<string> notes, CancellationToken ct)
    {
        if (wanted.Loop is { } seconds) return LoopPicture(composition, session, screenshots, wanted, seconds, notes, ct);
        var c = Bare(composition, wanted);
        var canvas = c.Canvas;
        using var ready = PrepareQuietly(c, session, screenshots, notes, null, ct).Ready;
        var t = ready.Timeline;
        int at = wanted.Scene - 1;
        double local = wanted.At is { } asked ? Math.Clamp(asked, 0, t.Lengths[at] - 0.02) : SlideSet.BestMoment(t, at) - t.Starts[at];
        using var drawer = ready.Drawer();
        drawer.GridPictures = false;
        drawer.KeepDrawing = true;
        drawer.ReuseRepeats = false;
        drawer.RenderAsync(Math.Clamp((int)Math.Floor((t.Starts[at] + local) * canvas.Fps), 0, Math.Max(0, t.FrameCount - 1))).GetAwaiter().GetResult();
        if (drawer.LastDrawing is not { } drawing) return null;
        var (w, h) = c.Size;
        var bounds = drawing.Bounds;
        bounds.Intersect(new Rect(0, 0, w, h));
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1) throw new InvalidDataException($"Scene {wanted.Scene} shows nothing to save at that moment.");
        // A little air round it.
        double air = Math.Round(Math.Min(w, h) * 0.02);
        bounds.Inflate(air, air);
        string? behind = wanted.Clear ? null : canvas.Background is { } b && Colour.Parse(b) is { } rgb ? $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}" : null;
        if (wanted.Svg) return new UTF8Encoding(false).GetBytes(DrawingSvg.Write(drawing, bounds, SceneWords.For(composition.Scenes[at]) ?? composition.Scenes[at].Title, behind));
        return ThumbnailMaker.OnSta(() =>
        {
            const double scale = 2;
            int pw = (int)Math.Ceiling(bounds.Width * scale), ph = (int)Math.Ceiling(bounds.Height * scale);
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, -bounds.X * scale, -bounds.Y * scale));
                if (behind is not null) dc.DrawRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(behind)), null, bounds);
                dc.DrawDrawing(drawing);
            }
            return ThumbnailMaker.Png(visual, pw, ph);
        });
    }
}
