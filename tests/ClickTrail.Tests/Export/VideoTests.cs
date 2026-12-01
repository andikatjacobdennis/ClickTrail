using System.Windows.Media.Imaging;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Videos made from the steps: the timeline, chapters, and real MP4 and GIF files.</summary>
public sealed partial class VideoTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingSession _session;

    public VideoTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _session = SampleSessions.ThreeSteps();
        _session.Id = Guid.NewGuid();
        _store.Create(_session);
        // 4:3 screenshots, red on top and blue below, so orientation can be checked in the encoded video.
        for (int step = 1; step <= 2; step++)
        {
            using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, 400, 300));
            for (int y = 0; y < 300; y++)
            for (int x = 0; x < 400; x++)
            {
                int i = y * frame.Stride + x * 4;
                bool top = y < 150;
                frame.Pixels[i] = (byte)(top ? 20 : 220); frame.Pixels[i + 1] = 30; frame.Pixels[i + 2] = (byte)(top ? 220 : 20); frame.Pixels[i + 3] = 255;
            }
            using var s = _store.CreateScreenshot(_session.Id, step, out var rel);
            new WicPngEncoder().EncodePng(frame, s);
            _session.Steps[step - 1].ScreenshotFile = rel;
        }
        _session.Steps[0].ScreenshotBounds = new PixelRect(0, 0, 400, 300);
        _session.Steps[0].Pointer = new PixelPoint(300, 200);
        _store.Save(_session);
    }

    public void Dispose() => _dir.Dispose();

    private static readonly VideoOptions Small = new() { Resolution = "VGA", FramesPerSecond = 15, SecondsPerStep = 2 };

    private VideoPlan Plan(VideoOptions o) => VideoPlan.Build(_session, o, s => s.HasScreenshot ? (400, 300) : null);

    [Fact]
    public void The_timeline_holds_each_step_zooms_to_the_click_and_fades()
    {
        var plan = Plan(Small);
        Assert.Equal(3, plan.Segments.Count); // step 3 has no screenshot: a title card
        Assert.True(plan.Segments[2].IsCard);
        Assert.Equal(2 + 2 + 2, plan.Duration, 3);
        Assert.Equal(90, plan.FrameCount);

        var first = plan.Segments[0];
        Assert.Equal(new ViewRect(0, 0, 400, 300), plan.Camera(first, 0));            // starts on the whole screenshot
        var zoomed = plan.Camera(first, 1.0);                                           // half way: close to the click
        Assert.Equal(400 / VideoPlan.ZoomFactor, zoomed.Width, 3);
        Assert.InRange(300, zoomed.X, zoomed.X + zoomed.Width);
        Assert.InRange(200, zoomed.Y, zoomed.Y + zoomed.Height);
        Assert.True(zoomed.X + zoomed.Width <= 400 + 1e-9 && zoomed.Y + zoomed.Height <= 300 + 1e-9); // never outside the image
        Assert.Equal(new ViewRect(0, 0, 400, 300), plan.Camera(first, 2.0));          // back out at the end
        Assert.Equal(new ViewRect(0, 0, 400, 300), plan.Camera(plan.Segments[1], 1.0)); // no click: no zoom

        var cut = plan.Frame(30);  // the first frame of step 2
        Assert.Same(plan.Segments[1], cut.Segment);
        Assert.Same(first, cut.FadingFrom);
        Assert.Equal(0, cut.FadeIn, 3);
        Assert.Null(plan.Frame(40).FadingFrom);
        Assert.True(plan.Frame(15).Ripple > 0);  // half way through step 1
        Assert.Equal(0, plan.Frame(2).Ripple);
        Assert.Equal(0, plan.Frame(0).TitleOpacity);
        Assert.Equal(1, plan.Frame(15).TitleOpacity, 3);

        Assert.Equal(new ViewRect(0, 0, 400, 300), VideoPlan.Build(_session, Small with { ZoomToClick = false }, s => s.HasScreenshot ? (400, 300) : null).Camera(first, 1.0));
        Assert.Equal(2, VideoPlan.Build(_session, Small with { NoteCards = false }, s => s.HasScreenshot ? (400, 300) : null).Segments.Count);
        _session.Steps[1].ExcludeFromExport = true;
        Assert.DoesNotContain(Plan(Small).Segments, s => s.StepNumber == 2);
    }

    [Theory]
    [InlineData(400, 300, 640, 480, 0, 0, 640, 480)]       // same shape: fills
    [InlineData(1920, 1080, 1024, 768, 0, 96, 1024, 576)]  // wide into 4:3: bars above and below
    [InlineData(1280, 1024, 1920, 1080, 285, 0, 1350, 1080)] // 5:4 into 16:9: bars at the sides
    public void Screenshots_are_letterboxed_not_stretched(double cw, double ch, int fw, int fh, double x, double y, double w, double h)
    {
        var r = VideoPlan.Letterbox(cw, ch, fw, fh);
        Assert.Equal((x, y, w, h), (Math.Round(r.X), Math.Round(r.Y), Math.Round(r.Width), Math.Round(r.Height)));
    }

    [Fact]
    public void Presets_cover_vga_to_8k_and_options_are_checked()
    {
        Assert.Equal(new[] { "VGA", "XGA", "WXGA", "SXGA", "HD", "Full HD", "QHD", "4K UHD", "8K UHD" }, VideoResolution.Presets.Select(p => p.Name));
        Assert.Equal((7680, 4320), (VideoResolution.Find("8k uhd").Width, VideoResolution.Find("8k uhd").Height));
        Assert.Equal("Full HD", VideoResolution.Find("nonsense").Name);
        Assert.Empty(VideoOptions.Defaults.Validate());
        Assert.NotEmpty((VideoOptions.Defaults with { FramesPerSecond = 25 }).Validate());
        Assert.NotEmpty((VideoOptions.Defaults with { SecondsPerStep = 0.5 }).Validate());
        Assert.NotEmpty((VideoOptions.Defaults with { Resolution = "Huge" }).Validate());
    }

    [Fact]
    public void Chapters_captions_and_timestamps_follow_the_steps()
    {
        var plan = Plan(Small);
        var vtt = VideoText.Chapters(plan);
        Assert.StartsWith("WEBVTT\n\nStep 1\n00:00:00.000 --> 00:00:02.000\nClick “File”", vtt);
        Assert.Contains("00:00:04.000 --> 00:00:06.000\nPress Ctrl+S", vtt);
        Assert.StartsWith("1\n00:00:00,000 --> 00:00:02,000\n", VideoText.Captions(plan));
        Assert.Equal("0:00 Step 1 — Click “File”\n0:02 Step 2 — ", VideoText.Timestamps(plan)[..41]);
    }

    [Fact]
    public async Task A_gif_animates_the_steps_at_a_shareable_size()
    {
        var exporter = new RecordingExporter(_store, new VideoWriter());
        var result = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "Guide.gif"), ExportFormat.Gif, false, Small));
        using var fs = File.OpenRead(result.OutputPath);
        var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Assert.True(decoder.Frames.Count > 5, $"{decoder.Frames.Count} frames");
        Assert.Equal(640, decoder.Frames[0].PixelWidth);
        Assert.Equal(480, decoder.Frames[0].PixelHeight);
        Assert.True(new FileInfo(result.OutputPath).Length < 3 * 1024 * 1024);
        Keep(result.OutputPath);
    }

    [Fact]
    public async Task An_mp4_is_encoded_the_right_way_up_with_chapters_and_captions_beside_it()
    {
        var exporter = new RecordingExporter(_store, new VideoWriter());
        var path = Path.Combine(_dir.Path, "Guide.mp4");
        var result = await exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.Mp4, false, Small));
        var bytes = File.ReadAllBytes(result.OutputPath);
        Assert.True(bytes.Length > 2000);
        Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(bytes, 4, 4));
        Assert.True(File.Exists(Path.Combine(_dir.Path, "Guide.chapters.vtt")));
        Assert.True(File.Exists(Path.Combine(_dir.Path, "Guide.srt")));
        Assert.True(File.Exists(Path.Combine(_dir.Path, "Guide.chapters.txt")));
        Keep(result.OutputPath);

        // Read the first frame back: red must be at the top and blue at the bottom.
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(result.OutputPath);
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        Assert.InRange(clip.OriginalDuration.TotalSeconds, 5.5, 6.5);
        var composition = new global::Windows.Media.Editing.MediaComposition();
        composition.Clips.Add(clip);
        using var thumb = await composition.GetThumbnailAsync(TimeSpan.FromMilliseconds(30), 640, 480, global::Windows.Media.Editing.VideoFramePrecision.NearestFrame);
        using var stream = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(thumb);
        var image = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var converted = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var px = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(px, converted.PixelWidth * 4, 0);
        (int B, int R) At(int x, int y) { int i = (y * converted.PixelWidth + x) * 4; return (px[i], px[i + 2]); }
        var top = At(converted.PixelWidth / 2, converted.PixelHeight / 8);
        var bottom = At(converted.PixelWidth / 2, converted.PixelHeight * 5 / 8);
        Assert.True(top.R > 150 && top.B < 100, $"top {top}");
        Assert.True(bottom.B > 150 && bottom.R < 100, $"bottom {bottom}");
    }

    [Fact]
    public async Task A_frame_shows_the_zoomed_screenshot_with_title_bar_ripple_and_keys()
    {
        var shots = new Dictionary<int, string>();
        foreach (var s in _session.Steps.Where(s => s.HasScreenshot)) shots[s.Number] = _store.ResolveScreenshot(_session.Id, s.ScreenshotFile)!;
        var plan = VideoPlan.Build(_session, VideoOptions.Defaults, s => s.HasScreenshot ? (400, 300) : null);
        using var renderer = new VideoWriter.FrameRenderer(shots);
        var px = await renderer.RenderAsync(plan, (int)(1.5 * 30), 1280, 720);
        (int B, int G, int R) At(int x, int y) { int i = (y * 1280 + x) * 4; return (px[i], px[i + 1], px[i + 2]); }
        Assert.Equal((0x1E, 0x1E, 0x1E), At(20, 360));            // letterbox bar (4:3 inside 16:9)
        var bar = At(1280 / 20 + 30, 720 - 60);
        Assert.True(bar.R < 60 && bar.B < 60, $"title bar {bar}"); // dark title bar over the blue half
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 1280 * 4)));
            using var fs = File.Create(Path.Combine(dir, "video-frame.png"));
            enc.Save(fs);
            var card = await renderer.RenderAsync(plan, (int)(4.5 * 30), 1280, 720);
            var enc2 = new PngBitmapEncoder();
            enc2.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, card, 1280 * 4)));
            using var fs2 = File.Create(Path.Combine(dir, "video-card.png"));
            enc2.Save(fs2);
        }
    }

    private static void Keep(string path)
    {
        var d = Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(d)) return;
        Directory.CreateDirectory(d);
        File.Copy(path, Path.Combine(d, Path.GetFileName(path)), true);
    }
}
