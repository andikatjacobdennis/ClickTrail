using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Formats and delivery: shapes and their layouts, presets per destination, shorts cut from a long video, HEVC and
/// quality coding, details written into the MP4, thumbnails to compare, and the description, card times and credits.
/// </summary>
public sealed class FormatsAndDeliveryTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;

    public FormatsAndDeliveryTests(ITestOutputHelper output) => _output = output;

    public void Dispose() => _dir.Dispose();

    /// <summary>A 1600 × 900 "screen": a white window with a title bar, grey lines and a green button at the right.</summary>
    private string Screen(string name = "screen.png")
    {
        var path = Path.Combine(_dir.Path, name);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1600, 900));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0x57, 0x9A)), null, new Rect(0, 0, 1600, 40));
            for (int r = 0; r < 12; r++) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)), null, new Rect(60, 140 + r * 50, 900 - r % 4 * 120, 18));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10)), null, new Rect(1300, 400, 200, 60));
        }
        var bitmap = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(path);
        encoder.Save(fs);
        return path;
    }

    /// <summary>A lesson in three chapters: a title card, two screens and a code scene, and a closing end-screen card.</summary>
    private VideoComposition Lesson(string screen, int width = 1920, int height = 1080, int fps = 15) => new()
    {
        Title = "Saving your work in three easy steps",
        Description = "Saving your work, for beginners: three easy steps with the keyboard and the mouse.",
        Tags = new List<string> { "saving", "beginners" },
        Canvas = new CanvasLayer { Width = width, Height = height, Fps = fps, Captions = true, Signpost = true },
        Brand = new BrandLayer { Watermark = "Learn with ClickTrail" },
        Presenter = new PresenterLayer { Style = "mascot" },
        Scenes =
        {
            new Scene { Kind = SceneKind.Card, Title = "Saving your work", Subtitle = "A beginner's guide", Seconds = 10, Chapter = "Welcome" },
            new Scene { Kind = SceneKind.Image, Image = screen, Seconds = 12, Chapter = "The button", Caption = "Click Save changes",
                        Zooms = { new Zoom { Target = ZoomTarget.Region, X = 1250, Y = 350, Width = 300, Height = 160, Start = 1, End = 5, Scale = 2 } } },
            new Scene { Kind = SceneKind.Image, Image = screen, Seconds = 11, Caption = "It is saved" },
            new Scene { Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Seconds = 12, Chapter = "The code",
                        Code = "var file = File.Open(path);\nfile.Save();" },
            new Scene { Kind = SceneKind.Card, Title = "Thanks for watching", Seconds = 10, Layout = CardLayout.EndScreen },
        },
    };

    // ------------------------------------------------------------------ shapes and presets (250-253)

    [Theory]
    [InlineData(1920, 1080, VideoShape.Wide)]
    [InlineData(1280, 720, VideoShape.Wide)]
    [InlineData(2560, 1080, VideoShape.Wide)]
    [InlineData(1080, 1080, VideoShape.Square)]
    [InlineData(1080, 1350, VideoShape.Portrait)]
    [InlineData(1080, 1920, VideoShape.Vertical)]
    public void A_frame_size_has_its_shape(int w, int h, VideoShape shape) => Assert.Equal(shape, VideoShapes.Of(w, h));

    [Fact]
    public void Shapes_have_their_sizes_and_names()
    {
        Assert.Equal((1920, 1080), VideoShapes.Size(VideoShape.Wide));
        Assert.Equal((1080, 1080), VideoShapes.Size(VideoShape.Square));
        Assert.Equal((1080, 1350), VideoShapes.Size(VideoShape.Portrait));
        Assert.Equal((1080, 1920), VideoShapes.Size(VideoShape.Vertical));
        Assert.Equal((3840, 2160), VideoShapes.Size(VideoShape.Wide, 2160));
        Assert.Equal(VideoShape.Vertical, VideoShapes.Parse("9:16"));
        Assert.Equal(VideoShape.Portrait, VideoShapes.Parse("Portrait"));
        Assert.Null(VideoShapes.Parse("round"));
        // Text on the shapes watched on a phone held upright is larger; wide videos keep their layout.
        Assert.Equal(1, VideoShapes.TextScale(VideoShape.Wide));
        Assert.True(VideoShapes.TextScale(VideoShape.Vertical) > 1 && VideoShapes.CaptionScale(VideoShape.Vertical) > 1);
    }

    [Fact]
    public void Presets_make_a_copy_for_each_destination_and_leave_the_original_alone()
    {
        var original = Lesson(Screen());
        var expected = new Dictionary<string, (int W, int H, VideoCodec Codec, int? Quality, bool Captions)>
        {
            ["long"] = (1920, 1080, VideoCodec.H264, null, true),
            ["short"] = (1080, 1920, VideoCodec.H264, null, true),
            ["square"] = (1080, 1080, VideoCodec.H264, null, true),
            ["portrait"] = (1080, 1350, VideoCodec.H264, null, true),
            ["master"] = (3840, 2160, VideoCodec.Hevc, 90, true),
            // Copies for viewers who need them (Access.cs) keep the video's own size and quality.
            ["high-contrast"] = (1920, 1080, VideoCodec.H264, null, true),
            ["slower"] = (1920, 1080, VideoCodec.H264, null, true),
            ["email"] = (1280, 720, VideoCodec.H264, null, true),
        };
        foreach (var preset in DeliveryPresets.All)
        {
            var c = DeliveryPresets.Apply(original, preset);
            var want = expected[preset.Id];
            Assert.Equal((want.W, want.H), c.Size);
            Assert.Equal(want.Codec, c.Encoding?.Codec ?? VideoCodec.H264);
            Assert.Equal(want.Quality, c.Encoding?.Quality);
            Assert.Empty(c.Validate());
            // Only wide videos keep the end-screen layout: other shapes end on a plain closing card.
            Assert.Equal(preset.Shape == VideoShape.Wide, c.Scenes[^1].Layout == CardLayout.EndScreen);
        }
        Assert.True(DeliveryPresets.Apply(original, DeliveryPresets.Find("short")!).Canvas.CaptionWords);
        Assert.Equal((1920, 1080), original.Size);
        Assert.Null(original.Encoding);
        Assert.Equal(CardLayout.EndScreen, original.Scenes[^1].Layout);
        Assert.Same(DeliveryPresets.Find("4K master"), DeliveryPresets.Find("MASTER"));
    }

    [Fact]
    public void A_short_is_cut_from_a_chapter_scenes_or_a_stretch_of_time()
    {
        var lesson = Lesson(Screen());
        var byChapter = Shorts.Cut(lesson, new ShortCut { Chapter = "the button" }, out var notes);
        Assert.Equal((1080, 1920), byChapter.Size);
        Assert.True(byChapter.Canvas.Captions && byChapter.Canvas.CaptionWords);
        // The chapter's two screens, then a closing card pointing to the long video.
        Assert.Equal(3, byChapter.Scenes.Count);
        Assert.Equal("The button", byChapter.Scenes[0].Chapter);
        Assert.Equal("Watch the full lesson", byChapter.Scenes[^1].Title);
        Assert.Null(byChapter.Scenes[^1].Subtitle); // the short keeps the long video's title
        Assert.Contains(notes, n => n.Contains("scenes 2–3"));
        Assert.Empty(byChapter.Validate());

        var byScenes = Shorts.Cut(lesson, new ShortCut { FirstScene = 3, LastScene = 4, Title = "Save in one click", Closing = "" }, out _);
        Assert.Equal(2, byScenes.Scenes.Count);
        Assert.Equal("Save in one click", byScenes.Title);
        Assert.Equal("The button", byScenes.Scenes[0].Chapter); // the chapter it sits in carries on

        // By time, measured with the narration as heard: scenes 2 (10–22 s) and 3 (22–33 s) have their middles inside 12–34 s.
        var byTime = Shorts.Cut(lesson, new ShortCut { From = 12, To = 34 }, out _, new Dictionary<int, double>());
        Assert.Equal(new[] { SceneKind.Image, SceneKind.Image, SceneKind.Card }, byTime.Scenes.Select(s => s.Kind));

        // The closing end screen of the long video is left out of a short: the code scene, then the short's own closing card.
        var tail = Shorts.Cut(lesson, new ShortCut { FirstScene = 4, LastScene = 5 }, out _);
        Assert.Equal(new[] { "Program.cs", "Watch the full lesson" }, tail.Scenes.Select(s => s.Title));
    }

    [Fact]
    public void A_short_that_cannot_be_cut_says_why()
    {
        var lesson = Lesson(Screen());
        var unknown = Assert.Throws<InvalidDataException>(() => Shorts.Cut(lesson, new ShortCut { Chapter = "Nowhere" }, out _));
        Assert.Contains("Welcome, The button, The code", unknown.Message);
        Assert.Throws<InvalidDataException>(() => Shorts.Cut(lesson, new ShortCut { FirstScene = 4, LastScene = 2 }, out _));
        Assert.Throws<InvalidDataException>(() => Shorts.Cut(lesson, new ShortCut { From = 20, To = 10 }, out _));
        Assert.Throws<InvalidDataException>(() => Shorts.Cut(lesson, new ShortCut(), out _));
        Assert.Throws<InvalidDataException>(() => Shorts.Cut(lesson, new ShortCut { FirstScene = 5, LastScene = 5 }, out _)); // only the closing card

        // Longer than video sites take for a vertical short: a note says so.
        lesson.Scenes[1].Seconds = 200;
        Shorts.Cut(lesson, new ShortCut { Chapter = "The button" }, out var notes);
        Assert.Contains(notes, n => n.Contains("up to 3 min"));
    }

    [Fact]
    public void A_screen_cut_to_a_narrower_frame_shows_the_part_round_the_focus_and_zooms_keep_its_shape()
    {
        var c = Lesson(Screen());
        var t = new CompositionTimeline(c);
        // The image's own shape: exactly as before.
        Assert.Equal(t.Camera(1, 2.0, 1600, 900, null), t.Camera(1, 2.0, 1600, 900, null, null));
        // Before the zoom, a square cut is centred on the zoom's region (1400, 430), kept inside the picture.
        var before = t.Camera(1, 0.2, 1600, 900, null, 1.0);
        Assert.Equal(900, before.Width, 3);
        Assert.Equal(900, before.Height, 3);
        Assert.Equal(700, before.X, 3); // 1400 - 450, then kept inside: 1600 - 900
        // Fully zoomed: the region widened to the square shape, not stretched.
        var zoomed = t.Camera(1, 3.0, 1600, 900, null, 1.0);
        Assert.Equal(1.0, zoomed.Width / zoomed.Height, 3);
        Assert.True(zoomed.Width < 400);
        // A click is the focus of a step scene.
        Assert.Equal(new PixelPoint(300, 200), t.Focus(1, new ViewRect(0, 0, 1600, 900), new PixelPoint(300, 200)));
        Assert.Equal(new ViewRect(0, 0, 900, 900), CompositionTimeline.Cropped(new ViewRect(0, 0, 1600, 900), 1.0, new PixelPoint(100, 450)));
    }

    /// <summary>The share of the frame showing the screenshot's white.</summary>
    private static double White(byte[] px)
    {
        long white = 0;
        for (int i = 0; i < px.Length; i += 4) if (px[i] > 245 && px[i + 1] > 245 && px[i + 2] > 245) white++;
        return white / (px.Length / 4.0);
    }

    [Fact]
    public async Task On_a_vertical_video_text_stays_clear_of_what_video_sites_cover_and_the_screen_fills_the_frame()
    {
        var screen = Screen();
        var c = Lesson(screen, 1080, 1920);
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var problems = SafeAreaCheck.Find(t, r);
        foreach (var p in problems) _output.WriteLine($"{p.Scene} {p.Time:0.0} \"{p.Text}\" {p.Why}");
        Assert.DoesNotContain(problems, p => p.Why.Contains("cover"));

        // The same screen cut to the frame's shape covers far more of an upright frame than the whole screenshot would.
        var frame = (int)((t.Starts[2] + 5) * 15);
        double cut = White(await r.RenderAsync(frame));
        c.Canvas.Reframe = false;
        using var whole = new CompositionRenderer(new CompositionTimeline(c, new Dictionary<int, double>()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        double letterboxed = White(await whole.RenderAsync(frame));
        _output.WriteLine($"screen white: cut {cut:P0}, whole {letterboxed:P0}");
        Assert.True(cut > letterboxed * 1.4, $"cut {cut:P1}, whole {letterboxed:P1}");
    }

    [Fact]
    public async Task Every_shape_renders_its_frames_quickly()
    {
        var screen = Screen();
        foreach (var shape in new[] { VideoShape.Wide, VideoShape.Square, VideoShape.Portrait, VideoShape.Vertical })
        {
            var (w, h) = VideoShapes.Size(shape);
            var c = Lesson(screen, w, h);
            var t = new CompositionTimeline(c, new Dictionary<int, double>());
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            await r.RenderAsync(0); // fonts and pictures loaded
            var watch = Stopwatch.StartNew();
            for (int f = 0; f < t.FrameCount; f += 45) Assert.Equal(w * h * 4, (await r.RenderAsync(f)).Length);
            int drawn = (t.FrameCount + 44) / 45;
            _output.WriteLine($"{shape}: {watch.Elapsed.TotalMilliseconds / drawn:0} ms a frame");
            Assert.True(watch.Elapsed.TotalMilliseconds / drawn < 1000, shape + " is slow to draw");
        }
    }

    /// <summary>"Speaks" a 440 Hz tone, a second per ten characters.</summary>
    private sealed class ToneNarrator : INarrator
    {
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            var s = new short[22050 * Math.Max(1, text.Length / 10)];
            for (int i = 0; i < s.Length; i++) s[i] = (short)(4000 * Math.Sin(2 * Math.PI * 440 * i / 22050.0));
            return Task.FromResult<PcmAudio?>(new PcmAudio(22050, s));
        }
    }

    [Fact]
    public void The_studio_makes_the_video_asked_for_a_preset_a_shape_or_a_short_timed_by_its_voice()
    {
        var writer = new VideoWriter(new ToneNarrator());
        var studio = new VideoStudio(writer);
        var lesson = Lesson(Screen());
        Assert.Equal((1080, 1080), studio.ForDelivery(lesson, new DeliveryChoice("square", null, null), out _).Size);
        Assert.Equal((3840, 2160), studio.ForDelivery(lesson, new DeliveryChoice("master", null, null), out _).Size);
        Assert.Equal((1080, 1350), studio.ForDelivery(lesson, new DeliveryChoice(null, VideoShape.Portrait, null), out _).Size);
        // A short from a preset other than "short" takes that preset's shape.
        var squareShort = studio.ForDelivery(lesson, new DeliveryChoice("square", null, new ShortCut { Chapter = "The code" }), out var notes);
        Assert.Equal((1080, 1080), squareShort.Size);
        Assert.Contains(notes, n => n.StartsWith("Cut from scenes 4–5")); // the chapter runs to the end; its end-screen card is left out
        Assert.Contains("one of: long, short", Assert.Throws<ArgumentException>(() => studio.ForDelivery(lesson, new DeliveryChoice("cinema", null, null), out _)).Message);

        // By time, with the voice as it will be heard: the first scene's 30 s narration (one long "word", so a guess
        // from its words would say well under a second) pushes the screens later.
        lesson.Scenes[0].Narration = new string('x', 300);
        var heard = new CompositionTimeline(lesson, writer.NarrationSeconds(lesson, CancellationToken.None)!);
        Assert.True(heard.Starts[1] > 25, $"the screens start at {heard.Starts[1]:0.0} s");
        var stretch = new ShortCut { From = heard.Starts[1] + 0.1, To = heard.Starts[3] };
        var timed = studio.ForDelivery(lesson, new DeliveryChoice(null, null, stretch), out _);
        Assert.Equal(new[] { SceneKind.Image, SceneKind.Image, SceneKind.Card }, timed.Scenes.Select(s => s.Kind));
        Assert.NotEqual(timed.Scenes.Count, Shorts.Cut(lesson, stretch, out _).Scenes.Count); // a guess would cut elsewhere
        Assert.Equal((1920, 1080), lesson.Size); // the original is left as it was
    }

    [Fact]
    public void Times_for_a_cut_are_read_as_seconds_minutes_or_hours()
    {
        Assert.Equal(80, Shorts.Time("80"));
        Assert.Equal(80, Shorts.Time(" 1:20 "));
        Assert.Equal(3723.5, Shorts.Time("1:02:03.5"));
        Assert.Null(Shorts.Time("soon"));
        Assert.Null(Shorts.Time("-3"));
        Assert.Null(Shorts.Time("1:2:3:4"));
        Assert.Null(Shorts.Time("Infinity"));
        Assert.Throws<InvalidDataException>(() => Shorts.Cut(Lesson(Screen()), new ShortCut { From = double.NaN, To = 30 }, out _));
    }

    // ------------------------------------------------------------------ coding (254-255)

    private static byte[] Gradient(int w, int h, int frame)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                px[i] = (byte)(x * 255 / w); px[i + 1] = (byte)(y * 255 / h); px[i + 2] = (byte)((x + frame * 4) & 255); px[i + 3] = 255;
            }
        return px;
    }

    private static async Task<long> Encode(string path, EncodingLayer? coding)
    {
        var frames = Enumerable.Range(0, 30).Select(f => Gradient(640, 360, f)).ToArray();
        using (var fs = File.Create(path))
            await VideoWriter.EncodeMp4Async(fs, 640, 360, 15, frames.Length, f => Task.FromResult(frames[f]), null, null, CancellationToken.None, coding: coding);
        return new FileInfo(path).Length;
    }

    /// <summary>The first sample description's codec ("avc1", "hvc1", …).</summary>
    private static string Codec(string mp4)
    {
        var bytes = File.ReadAllBytes(mp4);
        int at = bytes.AsSpan().IndexOf("stsd"u8);
        return System.Text.Encoding.ASCII.GetString(bytes, at + 16, 4);
    }

    [Fact]
    public async Task A_video_can_be_coded_as_hevc_or_to_a_quality()
    {
        var h264 = Path.Combine(_dir.Path, "h264.mp4");
        var watch = Stopwatch.StartNew();
        long plain = await Encode(h264, null);
        var h264Time = watch.Elapsed;
        Assert.Equal("avc1", Codec(h264));
        Assert.Null(Mp4Pieces.SyncProblem(h264, 30, 15, null));

        if (VideoWriter.HasHevcEncoder)
        {
            var hevc = Path.Combine(_dir.Path, "hevc.mp4");
            watch.Restart();
            await Encode(hevc, new EncodingLayer { Codec = VideoCodec.Hevc });
            _output.WriteLine($"30 frames 640 × 360: H.264 {h264Time.TotalMilliseconds:0} ms, HEVC {watch.Elapsed.TotalMilliseconds:0} ms");
            Assert.Equal("hvc1", Codec(hevc));
            Assert.Null(Mp4Pieces.SyncProblem(hevc, 30, 15, null));
        }
        else _output.WriteLine("No HEVC encoder on this computer.");

        // Coded to a quality: a low quality makes a smaller file than a high one, and both play whole.
        long low = await Encode(Path.Combine(_dir.Path, "q20.mp4"), new EncodingLayer { Quality = 20 });
        long high = await Encode(Path.Combine(_dir.Path, "q95.mp4"), new EncodingLayer { Quality = 95 });
        _output.WriteLine($"bit rate {plain / 1024} KB, quality 20 {low / 1024} KB, quality 95 {high / 1024} KB");
        Assert.True(low < high, $"quality 20: {low} bytes, quality 95: {high} bytes");
        Assert.Null(Mp4Pieces.SyncProblem(Path.Combine(_dir.Path, "q95.mp4"), 30, 15, null));
    }

    [Fact]
    public void Without_an_hevc_encoder_the_video_is_coded_as_h264_with_a_note()
    {
        bool had = VideoWriter.HasHevcEncoder;
        try
        {
            var c = new VideoComposition { Encoding = new EncodingLayer { Codec = VideoCodec.Hevc, Quality = 80 } };
            VideoWriter.HasHevcEncoder = false;
            var (coding, note) = VideoWriter.Coding(c);
            Assert.Equal(VideoCodec.H264, coding!.Codec);
            Assert.Equal(80, coding.Quality);
            Assert.Contains("H.264", note);
            VideoWriter.HasHevcEncoder = true;
            Assert.Equal((c.Encoding, (string?)null), VideoWriter.Coding(c));
            Assert.Equal((null, (string?)null), VideoWriter.Coding(new VideoComposition()));
        }
        finally { VideoWriter.HasHevcEncoder = had; }
    }

    // ------------------------------------------------------------------ details in the MP4 (256)

    private static byte[] Png(int w, int h, Color colour)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(colour), null, new Rect(0, 0, w, h));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static Mp4Info Details(string title, byte[] cover) => new()
    {
        Title = title,
        Description = "How to save your work.\n\nChapters\n0:00 Welcome\n0:01 The button\n\n" + new string('x', 400),
        Keywords = new[] { "saving", "beginners" },
        Chapters = new[] { (0.0, "Welcome"), (1.0, "The button – ünïcode") },
        Cover = cover,
        Tool = "ClickTrail",
    };

    /// <summary>The title of a video as the system's own reader sees it. On a very busy computer that one can give up after half a minute, so it is asked again.</summary>
    private static async Task<string> TitleBySystemAsync(string path)
    {
        for (int k = 1; ; k++)
        {
            try
            {
                var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                return (await file.Properties.GetVideoPropertiesAsync()).Title;
            }
            catch (System.Runtime.InteropServices.COMException) when (k < 5) { await Task.Delay(500); }
        }
    }

    [Fact]
    public async Task Details_are_written_into_the_mp4_and_read_back_by_the_system()
    {
        var mp4 = Path.Combine(_dir.Path, "details.mp4");
        await Encode(mp4, null);
        var cover = Png(1280, 720, Colors.Orange);
        Mp4Details.Write(mp4, Details("Saving your work", cover));

        var read = Mp4Details.Read(mp4);
        Assert.Equal("Saving your work", read.Title);
        Assert.StartsWith("How to save your work.", read.Description);
        Assert.EndsWith(new string('x', 400), read.Description);
        Assert.Equal(new[] { "saving", "beginners" }, read.Keywords);
        Assert.Equal(new[] { (0.0, "Welcome"), (1.0, "The button – ünïcode") }, read.Chapters);
        Assert.Equal(cover, read.Cover);
        Assert.Equal("ClickTrail", read.Tool);
        // The video still plays whole, and the system's own reader sees the title.
        Assert.Null(Mp4Pieces.SyncProblem(mp4, 30, 15, null));
        Assert.Equal("Saving your work", await TitleBySystemAsync(mp4));

        // Written again, the details are replaced, not added.
        Mp4Details.Write(mp4, Details("Saved again", cover));
        Assert.Equal("Saved again", Mp4Details.Read(mp4).Title);
        Assert.Equal(1, System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(mp4)).Split("ilst").Length - 1);
        Assert.Null(Mp4Pieces.SyncProblem(mp4, 30, 15, null));
    }

    [Fact]
    public async Task Details_go_into_a_large_file_in_place_without_copying_it()
    {
        var mp4 = Path.Combine(_dir.Path, "large.mp4");
        await Encode(mp4, null);
        long before = new FileInfo(mp4).Length;
        long was = Mp4Captions.RewriteUpTo;
        try
        {
            Mp4Captions.RewriteUpTo = 0; // treat it as a large file
            var watch = Stopwatch.StartNew();
            Mp4Details.Write(mp4, Details("In place", Png(64, 36, Colors.Teal)));
            _output.WriteLine($"in place: {watch.Elapsed.TotalMilliseconds:0} ms");
        }
        finally { Mp4Captions.RewriteUpTo = was; }
        Assert.Equal("In place", Mp4Details.Read(mp4).Title);
        Assert.Null(Mp4Pieces.SyncProblem(mp4, 30, 15, null));
        // Only the new movie header was added at the end: the picture was not copied.
        long grew = new FileInfo(mp4).Length - before;
        Assert.InRange(grew, 1, 64 * 1024);
    }

    [Fact]
    public void A_file_that_is_not_an_mp4_is_left_as_it_was()
    {
        var path = Path.Combine(_dir.Path, "not.mp4");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 });
        Assert.Throws<InvalidDataException>(() => Mp4Details.Write(path, new Mp4Info { Title = "x" }));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(_dir.Path, ".not.mp4*"));
    }

    // ------------------------------------------------------------------ thumbnails (257-258)

    private static BitmapSource Decode(byte[] png) => BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

    [Fact]
    public void Thumbnails_show_big_outlined_words_beside_a_cropped_screen_and_compare_at_list_sizes()
    {
        var screen = Screen();
        var c = Lesson(screen);
        var watch = Stopwatch.StartNew();
        var one = ThumbnailMaker.Make(c, new ThumbnailSpec { Text = "SAVE IT", Scene = 2 }, screen, new PixelPoint(1400, 430), out var note);
        _output.WriteLine($"one thumbnail: {watch.Elapsed.TotalMilliseconds:0} ms");
        Assert.Null(note);
        var image = Decode(one);
        Assert.Equal((1280, 720), (image.PixelWidth, image.PixelHeight));

        // The words on the left are white letters with a dark outline; the green button is in the cropped screen on the right.
        var px = new byte[1280 * 720 * 4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(px, 1280 * 4, 0);
        int white = 0, dark = 0, green = 0;
        for (int y = 0; y < 720; y++)
            for (int x = 0; x < 1280; x++)
            {
                int i = (y * 1280 + x) * 4;
                var (b, g, r) = (px[i], px[i + 1], px[i + 2]);
                if (x < 560 && r > 240 && g > 240 && b > 240) white++;
                if (x < 560 && r < 20 && g < 25 && b < 35) dark++;
                if (x > 600 && g > 100 && r < 40 && b < 40) green++;
            }
        Assert.True(white > 20_000 && dark > 5_000, $"white {white}, outline {dark}");
        Assert.True(green > 5_000, $"green {green}");

        // Many words are too small to read at list size: a note says so.
        ThumbnailMaker.Make(c, new ThumbnailSpec { Text = "How to save every kind of file you have ever made on this computer in three quick and easy steps" }, null, null, out var crowded);
        Assert.Contains("fewer words", crowded);

        // A picture that cannot be read leaves the words on their own rather than stopping the thumbnail.
        var broken = Path.Combine(_dir.Path, "broken.png");
        File.WriteAllBytes(broken, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 });
        Assert.Equal(1280, Decode(ThumbnailMaker.Make(c, new ThumbnailSpec { Text = "Still here" }, broken, null, out _)).PixelWidth);

        // The sheet shows each thumbnail large and at the list sizes, one row each.
        var two = ThumbnailMaker.Make(c, new ThumbnailSpec { Text = "One click", Side = ThumbnailSide.Right, Color = "#FFD400" }, screen, null, out _);
        var sheet = Decode(ThumbnailMaker.CompareSheet(new[] { one, two }));
        Assert.Equal(40 * 2 + 640 + ThumbnailMaker.SeenAt.Sum(s => s.Width + 32), sheet.PixelWidth);
        Assert.True(sheet.PixelHeight > 2 * 360);
    }

    [Fact]
    public void A_crop_keeps_the_frame_s_shape_inside_the_picture()
    {
        var picture = BitmapSource.Create(1600, 900, 96, 96, PixelFormats.Bgra32, null, new byte[1600 * 900 * 4], 1600 * 4);
        var round = ThumbnailMaker.Crop(picture, null, new PixelPoint(1550, 50), 1.2);
        Assert.Equal(800, round.Width);
        Assert.Equal(667, round.Height);
        Assert.Equal(800, round.X);  // kept inside on the right
        Assert.Equal(0, round.Y);    // and at the top
        var given = ThumbnailMaker.Crop(picture, new CropBox { X = 100, Y = 100, Width = 200, Height = 300 }, null, 1.0);
        Assert.Equal((50, 100, 300, 300), (given.X, given.Y, given.Width, given.Height)); // widened round its middle
        var tooBig = ThumbnailMaker.Crop(picture, new CropBox { X = 0, Y = 0, Width = 5000, Height = 100 }, null, 2.0);
        Assert.True(tooBig.Width <= 1600 && tooBig.Height <= 900);
    }

    // ------------------------------------------------------------------ description, cards and credits (259-261)

    [Fact]
    public void The_description_has_its_opening_links_chapters_credits_and_hashtags()
    {
        var c = Lesson(Screen());
        c.Links = new List<VideoLink> { new() { Text = "Part 2", Url = "https://example.com/part-2" } };
        c.Music = new MusicLayer { File = Path.Combine(_dir.Path, "song.wav"), Credit = "\"Morning\" by A. Player (CC BY 4.0)" };
        c.Scenes[1].Credit = "Screen by the author";
        c.Credits = new List<string> { "Thanks to the testers." };
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        var d = PublishSheet.Description(c, t);
        _output.WriteLine(d);
        Assert.StartsWith("Saving your work, for beginners", d);
        Assert.Contains("Links\nPart 2: https://example.com/part-2\n", d);
        Assert.Contains("Chapters\n0:00 Welcome\n0:10 The button\n0:33 The code\n", d);
        Assert.Contains("Credits\nMusic: \"Morning\" by A. Player (CC BY 4.0)\nPicture: Screen by the author\nThanks to the testers.\n", d);
        Assert.EndsWith("#saving #beginners\n", d);
    }

    [Fact]
    public void Credits_list_what_needs_one_and_leave_out_what_ClickTrail_made()
    {
        var c = new VideoComposition
        {
            Music = new MusicLayer { File = @"C:\music\song.wav" },
            Scenes =
            {
                new Scene { Kind = SceneKind.Image, Image = @"C:\pics\a.png" },
                new Scene { Kind = SceneKind.Image, Image = @"C:\pics\a.png" },  // the same picture once
                new Scene { Kind = SceneKind.Card, Title = "x", Sounds = { new SceneSound { Effect = "pop" }, new SceneSound { File = @"C:\fx\boom.wav", Credit = "Boom by Someone" } },
                            Overlays = { new Overlay { Type = OverlayType.Image, Image = @"C:\pics\logo.png", Credit = "Logo by Us" } } },
            },
        };
        var credits = PublishSheet.Credits(c);
        Assert.Equal(new[]
        {
            "Music: song.wav (no credit given: add one if its licence asks for it)",
            "Picture: a.png (no credit given: add one if its licence asks for it)",
            "Picture: Logo by Us",
            "Sound: Boom by Someone",
        }, credits);
        Assert.Empty(PublishSheet.Credits(new VideoComposition { Music = new MusicLayer { Style = "calm" }, Scenes = { new Scene { Kind = SceneKind.Card } } }));
    }

    [Fact]
    public void Checks_follow_video_sites_limits()
    {
        var c = Lesson(Screen());
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        var good = PublishSheet.Checks(c, t, PublishSheet.Description(c, t));
        foreach (var (ok, text) in good) _output.WriteLine((ok ? "OK " : "!! ") + text);
        Assert.All(good, g => Assert.True(g.Ok, g.Text));

        c.Title = new string('a', 101);
        Assert.Contains(PublishSheet.Checks(c, t, ""), x => !x.Ok && x.Text.Contains("100 at most"));
        c.Title = "A title with more than seventy characters in it, which lists will cut short";
        Assert.Contains(PublishSheet.Checks(c, t, ""), x => !x.Ok && x.Text.Contains("may cut it"));
        c.Title = "Saving <fast>";
        Assert.Contains(PublishSheet.Checks(c, t, ""), x => !x.Ok && x.Text.Contains("< or >"));
        c.Title = "Saving";
        Assert.Contains(PublishSheet.Checks(c, t, "Nothing useful up here. " + new string('.', 200) + " saving beginners"), x => !x.Ok && x.Text.Contains("saving, beginners"));
        Assert.Contains(PublishSheet.Checks(c, t, new string('d', 5001)), x => !x.Ok && x.Text.Contains("5000 at most"));

        c.Tags = Enumerable.Range(0, 16).Select(i => "tag" + i).ToList();
        Assert.Contains(PublishSheet.Checks(c, t, ""), x => !x.Ok && x.Text.Contains("first 15"));
        c.Tags = new List<string> { new('t', 501) };
        Assert.Contains(PublishSheet.Checks(c, t, ""), x => !x.Ok && x.Text.Contains("500 at most"));
        c.Links = new List<VideoLink> { new() { Url = "example.com" } };
        Assert.Contains(PublishSheet.Checks(c, t, ""), x => !x.Ok && x.Text.Contains("not a full web address"));

        // Chapters: at least three, each at least 10 seconds.
        var two = Lesson(Screen());
        two.Scenes[3].Chapter = null;
        Assert.Contains(PublishSheet.Checks(two, new CompositionTimeline(two), ""), x => !x.Ok && x.Text.Contains("from 3"));
        var brief = Lesson(Screen());
        brief.Scenes[0].Seconds = 2;
        Assert.Contains(PublishSheet.Checks(brief, new CompositionTimeline(brief), ""), x => !x.Ok && x.Text.Contains("\"Welcome\" is 2"));
    }

    [Fact]
    public void Card_and_end_screen_times_are_written_out_and_checked()
    {
        var c = Lesson(Screen());
        c.Cards = new List<CardCue>
        {
            new() { Scene = 4, At = 2, Text = "Part 2: undoing changes", Link = "https://example.com/2" },
            new() { At = 5, Text = "The shortcut list" },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        var times = PublishSheet.CardTimes(c, t);
        Assert.Equal(new[] { 5.0, t.Starts[3] + 2 }, times.Select(x => x.At));
        var end = PublishSheet.EndScreen(c, t)!.Value;
        Assert.Equal(t.Duration, end.End, 3);
        Assert.Equal(10, end.End - end.Start, 3);

        var sheet = PublishSheet.Sheet(c, t, PublishSheet.Description(c, t), "Lesson.description.txt");
        _output.WriteLine(sheet);
        Assert.Contains("0:05  The shortcut list", sheet);
        Assert.Contains("0:35  Part 2: undoing changes (https://example.com/2)", sheet);
        Assert.Contains("From 0:45 to the end (0:55, 10 s)", sheet);
        Assert.Contains("Lesson.description.txt", sheet);

        // A card in the end screen, one outside the video, too many cards, and an end screen too short.
        c.Cards.Add(new CardCue { At = t.Duration - 2, Text = "Late" });
        c.Cards.Add(new CardCue { At = 999, Text = "Gone" });
        c.Cards.AddRange(Enumerable.Range(0, 3).Select(i => new CardCue { At = i, Text = "More " + i }));
        c.Scenes[^1].Seconds = 25;
        var checks = PublishSheet.Checks(c, new CompositionTimeline(c, new Dictionary<int, double>()), "");
        Assert.Contains(checks, x => !x.Ok && x.Text.Contains("\"Late\"") && x.Text.Contains("end screen"));
        Assert.Contains(checks, x => !x.Ok && x.Text.Contains("\"Gone\"") && x.Text.Contains("outside the video"));
        Assert.Contains(checks, x => !x.Ok && x.Text.Contains("7 cards"));
        Assert.Contains(checks, x => !x.Ok && x.Text.Contains("end screen lasts 25 s"));
        // A short end-screen card is held for 8 s, long enough for the site's end screen.
        c.Scenes[^1].Seconds = 3;
        var held = new CompositionTimeline(c, new Dictionary<int, double>());
        Assert.Equal(8, held.Duration - held.Starts[^1], 1);
    }

    // ------------------------------------------------------------------ all of it together

    [Fact]
    public async Task An_exported_video_carries_its_details_thumbnails_and_publishing_files()
    {
        var screen = Screen();
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = new RecordingSession { Id = Guid.NewGuid(), StartedAt = DateTimeOffset.Now, Title = "Lesson" };
        store.Create(session);
        var c = Lesson(screen, 640, 360, 15);
        c.Presenter = null;
        foreach (var (scene, seconds) in c.Scenes.Zip(new[] { 2.0, 3, 2, 3, 8 })) scene.Seconds = seconds;
        c.Scenes[1].Zooms.Clear();
        c.Thumbnails = new List<ThumbnailSpec> { new() { Text = "SAVE IT", Scene = 2 }, new() { Text = "One click", Side = ThumbnailSide.Right } };
        c.Cards = new List<CardCue> { new() { Scene = 4, At = 1, Text = "Part 2" } };
        var options = new VideoOptions { Resolution = "VGA", FramesPerSecond = 15 };
        var watch = Stopwatch.StartNew();
        var result = await new RecordingExporter(store, new VideoWriter())
            .ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Lesson.mp4"), ExportFormat.Mp4, false, options, Composition: c));
        _output.WriteLine($"exported in {watch.Elapsed.TotalSeconds:0.0} s; note: {result.Note}");
        var stem = Path.Combine(_dir.Path, "Lesson");
        foreach (var extra in new[] { ".description.txt", ".publish.txt", ".thumbnail.png", ".thumbnail-2.png", ".thumbnails.png" })
            Assert.True(File.Exists(stem + extra), extra);
        Assert.False(File.Exists(stem + ".thumbnail-3.png"));

        var inside = Mp4Details.Read(result.OutputPath);
        Assert.Equal(c.Title, inside.Title);
        Assert.Equal(File.ReadAllText(stem + ".description.txt"), inside.Description + (inside.Description!.EndsWith('\n') ? "" : "\n"));
        Assert.Equal(new[] { "Welcome", "The button", "The code" }, inside.Chapters!.Select(x => x.Title));
        Assert.Equal(File.ReadAllBytes(stem + ".thumbnail.png"), inside.Cover);
        var timeline = new CompositionTimeline(c, new Dictionary<int, double>());
        Assert.Contains(PublishSheet.Clock(timeline.Starts[3] + 1) + "  Part 2", File.ReadAllText(stem + ".publish.txt"));
        Assert.Null(Mp4Pieces.SyncProblem(result.OutputPath, timeline.FrameCount, 15, null));
    }

    [Fact]
    public async Task A_short_renders_as_a_vertical_video_with_its_files()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = new RecordingSession { Id = Guid.NewGuid(), StartedAt = DateTimeOffset.Now, Title = "Lesson" };
        store.Create(session);
        var lesson = Lesson(Screen(), 1920, 1080, 15);
        lesson.Presenter = null;
        lesson.Scenes[1].Seconds = 3;
        var c = Shorts.Cut(lesson, new ShortCut { FirstScene = 2, LastScene = 2 }, out _);
        var options = new VideoOptions { Resolution = "VGA", FramesPerSecond = 15 };
        var watch = Stopwatch.StartNew();
        var result = await new RecordingExporter(store, new VideoWriter())
            .ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Short.mp4"), ExportFormat.Mp4, false, options, Composition: c));
        _output.WriteLine($"a {new CompositionTimeline(c).Duration:0.0} s short at 1080 × 1920 in {watch.Elapsed.TotalSeconds:0.0} s");
        var bytes = File.ReadAllBytes(result.OutputPath);
        int tkhd = bytes.AsSpan().IndexOf("tkhd"u8);
        bool v1 = bytes[tkhd + 4] == 1;
        int size = tkhd + 4 + (v1 ? 88 : 76);
        Assert.Equal((1080, 1920), (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(size)) >> 16,
                                    System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(size + 4)) >> 16));
        Assert.Null(Mp4Pieces.SyncProblem(result.OutputPath, new CompositionTimeline(c).FrameCount, 15, null));
    }
}
