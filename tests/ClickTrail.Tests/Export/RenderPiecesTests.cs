using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Videos made in pieces: pieces joined without coding the picture again, a small change redrawing only its pieces, a
/// stopped render carrying on, the video watched while it is made, and the sound-and-picture check of the finished file.
/// </summary>
public sealed class RenderPiecesTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;

    public RenderPiecesTests(ITestOutputHelper output) => _output = output;

    public void Dispose() => _dir.Dispose();

    private string Cache => Path.Combine(_dir.Path, "cache");

    private static byte[] Solid(int w, int h, byte r, byte g, byte b)
    {
        var p = new byte[w * h * 4];
        for (int i = 0; i < p.Length; i += 4) (p[i], p[i + 1], p[i + 2], p[i + 3]) = (b, g, r, 255);
        return p;
    }

    private static async Task<string> Piece(string path, int w, int h, int fps, int frames, byte r, byte g, byte b)
    {
        var px = Solid(w, h, r, g, b);
        using (var fs = File.Create(path))
            await VideoWriter.EncodeMp4Async(fs, w, h, fps, frames, _ => Task.FromResult(px), null, null, CancellationToken.None);
        return path;
    }

    private static short[] Tone(double seconds, int channels = 1)
    {
        var s = new short[(int)(seconds * SoundTrack.SampleRate) * channels];
        for (int i = 0; i < s.Length; i++) s[i] = (short)(5000 * Math.Sin(2 * Math.PI * 440 * (i / channels) / SoundTrack.SampleRate));
        return s;
    }

    /// <summary>The colour in the middle of the video's picture at <paramref name="seconds"/>, read back by the system's own decoder.</summary>
    private static async Task<(int R, int G, int B)> ColourAt(string mp4, double seconds)
    {
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(mp4);
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        var edit = new global::Windows.Media.Editing.MediaComposition();
        edit.Clips.Add(clip);
        using var thumb = await edit.GetThumbnailAsync(TimeSpan.FromSeconds(seconds), 160, 120, global::Windows.Media.Editing.VideoFramePrecision.NearestFrame);
        using var stream = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(thumb);
        var image = new FormatConvertedBitmap(BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        var px = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(px, image.PixelWidth * 4, 0);
        int at = (image.PixelHeight / 2 * image.PixelWidth + image.PixelWidth / 2) * 4;
        return (px[at + 2], px[at + 1], px[at]);
    }

    private static async Task<double> Seconds(string mp4)
    {
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(mp4);
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        return clip.OriginalDuration.TotalSeconds;
    }

    // ------------------------------------------------------------------ joining

    [Fact]
    public async Task Pieces_are_joined_without_coding_again_and_the_sound_plays_beside_them()
    {
        var a = await Piece(Path.Combine(_dir.Path, "a.mp4"), 320, 240, 15, 45, 220, 40, 40);
        var b = await Piece(Path.Combine(_dir.Path, "b.mp4"), 320, 240, 15, 30, 40, 200, 40);
        var c = await Piece(Path.Combine(_dir.Path, "c.mp4"), 320, 240, 15, 60, 40, 40, 220);
        var sound = Path.Combine(_dir.Path, "sound.m4a");
        using (var fs = File.Create(sound)) await VideoWriter.EncodeSoundAsync(fs, Tone(9), 1, CancellationToken.None);

        var joined = Path.Combine(_dir.Path, "joined.mp4");
        using (var fs = File.Create(joined)) Mp4Pieces.Join(fs, new[] { a, b, c }, sound);

        var tracks = Mp4Pieces.Read(joined);
        var video = tracks.Single(t => t.Handler == "vide");
        var audio = tracks.Single(t => t.Handler == "soun");
        Assert.Equal(135, video.Count);
        Assert.Equal(9.0, video.Seconds, 3);
        Assert.True(video.IsSync(0) && video.IsSync(45) && video.IsSync(75), "each piece starts with a whole picture");
        Assert.InRange(audio.Seconds, 9.0, 9.1);
        // The picture's samples are the pieces' own bytes: nothing was coded again.
        long pieceBytes = new[] { a, b, c }.Sum(p => Mp4Pieces.Read(p).Single().Sizes.Sum(s => (long)s));
        Assert.Equal(pieceBytes, video.Sizes.Sum(s => (long)s));
        Assert.Null(Mp4Pieces.SyncProblem(joined, 135, 15, 9.0));
        // Read back by the system's decoder: each stretch shows its own piece, with the sound beside it.
        Assert.InRange(await Seconds(joined), 8.9, 9.2);
        var red = await ColourAt(joined, 1.5);
        var green = await ColourAt(joined, 4.0);
        var blue = await ColourAt(joined, 7.5);
        _output.WriteLine($"red {red}, green {green}, blue {blue}");
        Assert.True(red.R > 180 && red.G < 90, $"{red}");
        Assert.True(green.G > 160 && green.R < 90, $"{green}");
        Assert.True(blue.B > 180 && blue.R < 90, $"{blue}");
    }

    [Fact]
    public async Task The_final_check_finds_missing_frames_sound_that_would_drift_and_a_damaged_file()
    {
        var a = await Piece(Path.Combine(_dir.Path, "a.mp4"), 320, 240, 15, 60, 90, 90, 90);
        var sound = Path.Combine(_dir.Path, "sound.m4a");
        using (var fs = File.Create(sound)) await VideoWriter.EncodeSoundAsync(fs, Tone(4), 1, CancellationToken.None);
        var joined = Path.Combine(_dir.Path, "joined.mp4");
        using (var fs = File.Create(joined)) Mp4Pieces.Join(fs, new[] { a }, sound);

        Assert.Null(Mp4Pieces.SyncProblem(joined, 60, 15, 4.0));
        Assert.Contains("60 frames; it should have 61", Mp4Pieces.SyncProblem(joined, 61, 15, 4.0));
        Assert.Contains("drift apart", Mp4Pieces.SyncProblem(joined, 60, 15, 5.0));
        Assert.Contains("no sound", Mp4Pieces.SyncProblem(a, 60, 15, 4.0));
        var cut = Path.Combine(_dir.Path, "cut.mp4");
        File.WriteAllBytes(cut, File.ReadAllBytes(joined)[..^2000]);
        var damaged = Mp4Pieces.SyncProblem(cut, 60, 15, 4.0);
        _output.WriteLine(damaged);
        Assert.Contains("cannot be used", damaged);
    }

    [Fact]
    public async Task Pieces_coded_differently_are_not_joined()
    {
        var a = await Piece(Path.Combine(_dir.Path, "a.mp4"), 320, 240, 15, 30, 90, 90, 90);
        var b = await Piece(Path.Combine(_dir.Path, "b.mp4"), 640, 480, 15, 30, 90, 90, 90);
        using var fs = new MemoryStream();
        Assert.Throws<Mp4MismatchException>(() => Mp4Pieces.Join(fs, new[] { a, b }, null));
        Assert.Equal(0, fs.Length); // nothing written before the check
    }

    [Fact]
    public void A_short_last_stretch_joins_the_piece_before_it()
    {
        // Pieces of 12 seconds; a rest of up to four seconds makes the last one longer.
        Assert.Equal(new[] { (0, 180), (180, 360), (360, 540) }, VideoPieces.Ranges(540, 15));
        Assert.Equal(new[] { (0, 180), (180, 400) }, VideoPieces.Ranges(400, 15));
        Assert.Equal(new[] { (0, 50) }, VideoPieces.Ranges(50, 15));
        Assert.Equal(new[] { (0, 360), (360, 800) }, VideoPieces.Ranges(800, 30));
    }

    [Fact]
    public void A_scene_has_pieces_of_its_own_and_a_short_one_joins_the_next()
    {
        // 15 frames a second: a piece is 180 frames, and 15 are enough for one of its own.
        Assert.Equal(new[] { (0, 45), (45, 225), (225, 300) }, VideoPieces.Ranges(300, 15, new[] { 45 }));
        Assert.Equal(new[] { (0, 45), (45, 100), (100, 280), (280, 480) }, VideoPieces.Ranges(480, 15, new[] { 45, 52, 100 })); // 7 frames of a change: part of the next
        Assert.Equal(new[] { (0, 180), (180, 400) }, VideoPieces.Ranges(400, 15, new[] { 395 }));                                // too little is left at the end
        Assert.Equal(new[] { (0, 60) }, VideoPieces.Ranges(60, 15, new[] { 5, 9 }));
        foreach (var cuts in new[] { new[] { 1 }, new[] { 20, 21, 22, 90, 400 }, new[] { 100, 200, 300, 400, 500, 600 } })
        {
            var ranges = VideoPieces.Ranges(700, 15, cuts);
            Assert.Equal(0, ranges[0].Start);
            Assert.Equal(700, ranges[^1].End);
            Assert.All(ranges.Zip(ranges.Skip(1)), p => Assert.Equal(p.First.End, p.Second.Start)); // every frame once
            Assert.All(ranges, r => Assert.InRange(r.End - r.Start, 15, 254));
        }
    }

    [Fact]
    public void A_scene_begins_with_a_frame_of_its_own_and_is_the_same_wherever_it_stands()
    {
        static CompositionTimeline Of(params double[] seconds)
        {
            var c = new VideoComposition { Canvas = new CanvasLayer { Resolution = "VGA", Fps = 30 } };
            foreach (var s in seconds) c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "A card", Seconds = s });
            return new CompositionTimeline(c);
        }
        var t = Of(3.21, 4.017, 2, 5.5);
        Assert.All(t.Starts.Concat(t.Lengths).Append(t.Duration), x => Assert.Equal(Math.Round(x * 30), x * 30, 9));
        Assert.Equal(97 / 30.0, t.Lengths[0]);  // never shorter than it was: up to the next frame
        Assert.Equal(121 / 30.0, t.Lengths[1]);
        Assert.Equal(t.FrameCount, t.Duration * 30, 9);
        // Every frame is in exactly one scene, and the same moment of a scene is the same number in every video.
        foreach (var other in new[] { Of(1.234, 4.017, 7), Of(301.77, 4.017), Of(0.5, 0.7, 4.017) })
        {
            int scene = other.Composition.Scenes.FindIndex(s => s.Seconds == 4.017);
            Assert.Equal(t.Lengths[1], other.Lengths[scene]);
            int first = (int)Math.Round(t.Starts[1] * 30), firstThere = (int)Math.Round(other.Starts[scene] * 30);
            for (int f = 0; f < 121; f++)
            {
                var (here, local) = t.At((first + f) / 30.0);
                var (there, same) = other.At((firstThere + f) / 30.0);
                Assert.Equal((1, scene), (here, there));
                Assert.Equal(local, same); // to the last digit
            }
            Assert.Equal(0, t.At((first - 1) / 30.0).Scene);
            Assert.Equal(scene - 1, other.At((firstThere - 1) / 30.0).Scene);
        }
    }

    [Fact]
    public void The_progress_is_measured_between_the_opening_and_the_closing()
    {
        static CompositionTimeline Of(params (string? Role, double Seconds)[] scenes)
        {
            var c = new VideoComposition { Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15 } };
            foreach (var (role, seconds) in scenes) c.Scenes.Add(new Scene { Kind = SceneKind.Card, Role = role, Title = "A card", Seconds = seconds });
            return new CompositionTimeline(c);
        }
        var t = Of(("intro", 3), (null, 10), (null, 10), ("outro", 5));
        Assert.Equal((3, 23), t.Told);
        Assert.Equal(new[] { 0, 0, 0.5, 1, 1 }, new[] { 1.0, 3, 13, 23, 27 }.Select(t.Progress));
        Assert.Equal((0, 20), Of((null, 10), (null, 10)).Told);
        Assert.Equal((0, 8), Of(("intro", 3), ("outro", 5)).Told); // nothing between them: measured whole
        // Cut where the opening ends, and where each later scene has come in full.
        Assert.Equal(new[] { 45, 53, 203, 353 }, t.PieceCuts());
    }

    // ------------------------------------------------------------------ fingerprints

    [Fact]
    public async Task A_frame_is_known_by_what_it_shows_not_by_where_its_pictures_are_kept()
    {
        var png = Path.Combine(_dir.Path, "screen.png");
        var px = Solid(400, 300, 30, 120, 200);
        for (int i = 0; i < 400 * 4 * 40; i += 4) (px[i], px[i + 1], px[i + 2]) = (255, 255, 255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(400, 300, 96, 96, PixelFormats.Bgra32, null, px, 1600)));
        using (var fs = File.Create(png)) encoder.Save(fs);
        var copy = Path.Combine(_dir.Path, "elsewhere", "copy.png");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(png, copy);
        var other = Path.Combine(_dir.Path, "other.png");
        px[400 * 4 * 150 + 800] ^= 0xFF; // one pixel different
        encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(400, 300, 96, 96, PixelFormats.Bgra32, null, px, 1600)));
        using (var fs = File.Create(other)) encoder.Save(fs);

        async Task<byte[]?> Id(string image, int frame, LookLayer? look = null)
        {
            var c = new VideoComposition
            {
                Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15, ProgressBar = false },
                Look = look,
                Scenes = { new Scene { Kind = SceneKind.Image, Image = image, Seconds = 3 } },
            };
            using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            return await r.DescribeAsync(frame);
        }
        var here = await Id(png, 20);
        Assert.NotNull(here);
        Assert.Equal(here, await Id(copy, 20));                                   // same picture, kept elsewhere
        Assert.NotEqual(here, await Id(other, 20));                               // one pixel different
        Assert.NotEqual(here, await Id(png, 20, new LookLayer { Preset = "warm" })); // the same drawing under a look
        // Moving grain makes each frame its own; a still look does not.
        var grain = new LookLayer { Grain = 0.3 };
        Assert.NotEqual(await Id(png, 30, grain), await Id(png, 31, grain));
        Assert.Equal(await Id(png, 30, new LookLayer { Vignette = 0.3 }), await Id(png, 31, new LookLayer { Vignette = 0.3 }));
    }

    // ------------------------------------------------------------------ rendering

    private static VideoComposition Cards(string resolution, int fps, params string[] titles)
    {
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = resolution, Fps = fps },
            Music = new MusicLayer { Style = "calm" },
        };
        foreach (var t in titles) c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = t, Subtitle = "A short card", Seconds = 6 });
        return c;
    }

    private (ComposedVideo Made, string File, double Seconds) Render(VideoComposition c, string name, string? cache, IProgress<int>? progress = null,
        CancellationToken ct = default, string? watch = null)
    {
        var file = Path.Combine(_dir.Path, name + ".mp4");
        var writer = new VideoWriter { CacheFolder = cache, Drawers = 2 };
        var watchTime = Stopwatch.StartNew();
        ComposedVideo made;
        using (var fs = File.Create(file))
            made = writer.WriteComposition(fs, c, null, new Dictionary<int, string>(), false, progress, ct, watch);
        return (made, file, watchTime.Elapsed.TotalSeconds);
    }

    [Fact]
    public async Task A_small_change_draws_only_the_pieces_it_changes_and_the_video_is_the_same_as_one_made_whole()
    {
        var first = Render(Cards("VGA", 15, "One", "Two", "Three"), "first", Cache);
        Assert.Equal(0, first.Made.ReusedSeconds);
        Assert.Null(Mp4Pieces.SyncProblem(first.File, first.Made.Timeline.FrameCount, 15, first.Made.SoundSeconds));

        var same = Render(Cards("VGA", 15, "One", "Two", "Three"), "same", Cache);
        Assert.Equal(18, same.Made.ReusedSeconds, 1);

        var changed = Render(Cards("VGA", 15, "One", "Two", "Three, changed"), "changed", Cache);
        var whole = Render(Cards("VGA", 15, "One", "Two", "Three, changed"), "whole", null);
        _output.WriteLine($"first {first.Seconds:0.0} s, again unchanged {same.Seconds:0.0} s, with the last card changed {changed.Seconds:0.0} s " +
                          $"({changed.Made.ReusedSeconds:0} s used again), made whole {whole.Seconds:0.0} s");
        // The first card's piece is used again. The last card is drawn, and so is the piece before it: it ends with the change into the last.
        Assert.Equal(6, changed.Made.ReusedSeconds, 1);
        Assert.Null(Mp4Pieces.SyncProblem(changed.File, changed.Made.Timeline.FrameCount, 15, changed.Made.SoundSeconds));
        // The video made from kept pieces matches one made whole, frame for frame (the coder may differ by a level or two).
        foreach (var t in new[] { 3.0, 9.0, 15.5 })
        {
            var a = await ColourAt(changed.File, t);
            var b = await ColourAt(whole.File, t);
            Assert.True(Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= 12, $"at {t} s: {a} and {b}");
        }
        Assert.Equal(new FileInfo(whole.File).Length, new FileInfo(changed.File).Length, (double)new FileInfo(whole.File).Length * 0.05);
    }

    /// <summary>One video of a playlist: the opening and the closing they all share, and scenes of its own.</summary>
    private static VideoComposition Lesson(LookLayer? look, params (string Title, double Seconds)[] scenes)
    {
        var c = new VideoComposition { Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15 }, Look = look };
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Role = "intro", Title = "A course in five parts", Subtitle = "For beginners", Seconds = 3 });
        foreach (var (title, seconds) in scenes) c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = title, Subtitle = "A short card", Seconds = seconds });
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Role = "outro", Title = "Thank you for watching", Seconds = 4 });
        return c;
    }

    [Fact]
    public async Task The_opening_and_the_closing_of_a_playlist_are_drawn_once()
    {
        // Grain moves with every frame, and the progress bar is on: neither may keep the videos apart.
        var look = new LookLayer { Grain = 0.2 };
        Assert.True(Lesson(look).Canvas.ProgressBar);
        var first = Render(Lesson(look, ("Arrays", 5), ("Reading one", 4.3)), "part-1", Cache);
        Assert.Equal(0, first.Made.ReusedSeconds);
        var second = Lesson(look, ("Lists", 7.77), ("Adding one", 3), ("Taking one out", 6));
        var shared = Render(second, "part-2", Cache);
        var whole = Render(second, "part-2-whole", null);
        // The opening whole, and the closing once it has come in full (its change from the scene before is the video's own).
        _output.WriteLine($"the second video: {shared.Made.ReusedSeconds:0.00} s used again; {shared.Seconds:0.0} s, made whole {whole.Seconds:0.0} s");
        Assert.Equal(3 + 4 - 8 / 15.0, shared.Made.ReusedSeconds, 2);
        Assert.Null(Mp4Pieces.SyncProblem(shared.File, shared.Made.Timeline.FrameCount, 15, shared.Made.SoundSeconds));
        double end = shared.Made.Timeline.Duration;
        foreach (var t in new[] { 1.5, 2.9, 3.1, 8.0, end - 3.4, end - 2, end - 0.2 })
        {
            var a = await ColourAt(shared.File, t);
            var b = await ColourAt(whole.File, t);
            Assert.True(Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= 12, $"at {t} s: {a} and {b}");
        }
    }

    [Fact]
    public void Scenes_after_one_that_became_longer_are_used_again()
    {
        VideoComposition Of(double third)
        {
            var c = Lesson(null, ("One", 5), ("Two", third), ("Three", 7), ("Four", 5));
            c.Canvas.ProgressBar = false; // the bar shows how far the whole video is, so with it every later frame changes
            return c;
        }
        Render(Of(4), "short", Cache);
        var longer = Render(Of(6.4), "long", Cache);
        _output.WriteLine($"{longer.Made.ReusedSeconds:0.00} of {longer.Made.Timeline.Duration:0.00} s used again");
        // Only the scene that changed is drawn again, with the change into the next one.
        Assert.True(longer.Made.Timeline.Duration - longer.Made.ReusedSeconds <= 6.4 + 0.6, $"{longer.Made.ReusedSeconds}");
        Assert.Null(Mp4Pieces.SyncProblem(longer.File, longer.Made.Timeline.FrameCount, 15, longer.Made.SoundSeconds));
    }

    [Fact]
    public async Task A_still_picture_repeats_though_the_progress_bar_is_on()
    {
        // Ten minutes at 30 frames a second over 640 pixels: the bar moves a pixel every 28 frames.
        var c = new VideoComposition { Canvas = new CanvasLayer { Resolution = "VGA", Fps = 30 } };
        for (int i = 0; i < 20; i++) c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Card " + i, Seconds = 30 });
        var timeline = new CompositionTimeline(c);
        using var r = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var ids = new List<string>();
        for (int f = 300; f < 600; f++) ids.Add(Convert.ToHexString((await r.DescribeAsync(f))!));
        int different = ids.Zip(ids.Skip(1)).Count(p => p.First != p.Second);
        _output.WriteLine($"{different} of 299 frames differ from the one before");
        Assert.InRange(different, 9, 12);
    }

    [Fact]
    public void A_stopped_render_carries_on_from_the_pieces_it_finished()
    {
        var c = Cards("VGA", 15, "One", "Two", "Three", "Four");
        using var stop = new CancellationTokenSource();
        var progress = new Progress(_ =>
        {
            // Stops as soon as one piece is kept (as a crash or a closed window would).
            if (Directory.Exists(Cache) && Directory.GetFiles(Cache, "*.mp4").Length >= 1) stop.Cancel();
        });
        Assert.ThrowsAny<OperationCanceledException>(() => Render(c, "stopped", Cache, progress, stop.Token));
        int kept = Directory.GetFiles(Cache, "*.mp4").Length;
        Assert.InRange(kept, 1, 3);
        Assert.Empty(Directory.GetFiles(Cache, "*.tmp")); // no half-made piece is left to be used

        var carried = Render(c, "carried", Cache);
        _output.WriteLine($"{kept} pieces kept when stopped; carried on with {carried.Made.ReusedSeconds:0} s already made, in {carried.Seconds:0.0} s");
        Assert.True(carried.Made.ReusedSeconds >= 6 * kept - 0.01, $"{carried.Made.ReusedSeconds}");
        Assert.Null(Mp4Pieces.SyncProblem(carried.File, carried.Made.Timeline.FrameCount, 15, carried.Made.SoundSeconds));
    }

    [Fact]
    public async Task The_video_can_be_watched_while_the_rest_is_made_and_the_watch_file_goes_at_the_end()
    {
        var watch = Path.Combine(_dir.Path, "lesson.so-far.mp4");
        var snapshot = Path.Combine(_dir.Path, "snapshot.mp4");
        bool taken = false;
        var progress = new Progress(done =>
        {
            // Well into the third piece, the first is finished and in the watch file: copy what is there now.
            if (taken || done < 220 || !File.Exists(watch)) return;
            using var src = new FileStream(watch, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var dst = File.Create(snapshot);
            src.CopyTo(dst);
            taken = true;
        });
        var made = Render(Cards("VGA", 15, "One", "Two", "Three", "Four"), "lesson", null, progress, watch: watch);
        Assert.True(taken, "the watch file was there while the video was being made");
        Assert.False(File.Exists(watch), "the watch file is removed when the video is finished");
        double sofar = await Seconds(snapshot);
        _output.WriteLine($"watched {sofar:0.0} s of {made.Made.Timeline.Duration:0.0} s while it was being made");
        Assert.InRange(sofar, 5.9, 18.1);
        var colour = await ColourAt(snapshot, 3);
        Assert.True(colour.R + colour.G + colour.B > 20, $"a picture at 3 s: {colour}");
    }

    [Fact]
    public void Pieces_that_finish_at_the_same_moment_are_all_noted()
    {
        // Pieces are coded side by side, and each notes itself when it is done: none may be lost when they finish together.
        var cache = new RenderCache(Cache);
        string Key(int i) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(BitConverter.GetBytes(i))).ToLowerInvariant();
        Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i => cache.Note("together", i, Key(i)));
        var record = cache.Record("together");
        Assert.Equal(200, record.Count);
        Assert.All(Enumerable.Range(0, 200), i => Assert.Equal(Key(i), record[i]));
    }

    [Fact]
    public async Task Kept_pieces_that_are_damaged_or_coded_differently_are_not_used()
    {
        var c = Cards("VGA", 15, "One", "Two", "Three");
        Render(c, "first", Cache);
        var record = File.ReadAllLines(Directory.GetFiles(Path.Combine(Cache, "renders"), "*.txt").Single())
            .Select(l => l.Split(' ')).ToDictionary(p => int.Parse(p[0]), p => Path.Combine(Cache, p[1] + ".mp4"));

        // A piece cut short (a full disk, say) is drawn again.
        File.WriteAllBytes(record[1], File.ReadAllBytes(record[1])[..1000]);
        var mended = Render(c, "mended", Cache);
        var pieces = VideoPieces.Ranges(270, 15, mended.Made.Timeline.PieceCuts());
        Assert.Equal((270 - (pieces[1].End - pieces[1].Start)) / 15.0, mended.Made.ReusedSeconds, 3);
        Assert.Null(Mp4Pieces.SyncProblem(mended.File, mended.Made.Timeline.FrameCount, 15, mended.Made.SoundSeconds));

        // The computer lost its power before the end of a piece was on the disk: its length and its header are right, but
        // from one page on it has only zeros. It is drawn again. A few zeros at the end of a picture are nothing special.
        var half = File.ReadAllBytes(record[0]);
        var pictures = Mp4Pieces.Read(record[0]).Single();
        Assert.True(Mp4Pieces.HasItsEnd(record[0], pictures));
        int over = Enumerable.Range(0, pictures.Count).Max(i => (int)pictures.Offsets[i] + pictures.Sizes[i]), page = Math.Max((over - 1) / 4096 * 4096, (int)pictures.Offsets.Min());
        int few = Math.Min(16, (over - page) / 2);
        Array.Clear(half, over - few, few);
        File.WriteAllBytes(record[0], half);
        Assert.True(Mp4Pieces.HasItsEnd(record[0], pictures));
        Array.Clear(half, page, over - page);
        File.WriteAllBytes(record[0], half);
        Assert.False(Mp4Pieces.HasItsEnd(record[0], Mp4Pieces.Read(record[0]).Single()));
        var ended = Render(c, "ended", Cache);
        Assert.Equal((270 - (pieces[0].End - pieces[0].Start)) / 15.0, ended.Made.ReusedSeconds, 3);
        Assert.Equal(File.ReadAllBytes(mended.File), File.ReadAllBytes(ended.File));

        // A piece coded differently (as after a system update to the encoder): the video is made again whole.
        await Piece(record[2], 320, 240, 15, pieces[2].End - pieces[2].Start, 200, 0, 0);
        var again = Render(c, "again", Cache);
        Assert.Equal(0, again.Made.ReusedSeconds);
        var video = Mp4Pieces.Read(again.File).Single(t => t.Handler == "vide");
        Assert.Equal(270, video.Count);
        Assert.Null(Mp4Pieces.SyncProblem(again.File, 270, 15, again.Made.SoundSeconds));
        Assert.False(File.Exists(record[2]), "the piece that could not be joined is let go");
    }

    [Fact]
    public void A_small_change_to_a_full_hd_video_is_quick_to_make_again()
    {
        var titles = new[] { "Welcome", "The problem", "A first try", "The fix", "Summary" };
        var first = Render(Cards("Full HD", 30, titles), "hd-first", Cache);
        var same = Render(Cards("Full HD", 30, titles), "hd-same", Cache);
        titles[3] = "The better fix";
        var changed = Render(Cards("Full HD", 30, titles), "hd-changed", Cache);
        _output.WriteLine($"Full HD, 30 s: made {first.Seconds:0.0} s; made again unchanged {same.Seconds:0.0} s; " +
                          $"with one card changed {changed.Seconds:0.0} s ({changed.Made.ReusedSeconds:0} of 30 s used again)");
        Assert.Equal(30, same.Made.ReusedSeconds, 1);
        // The fourth card's piece is drawn again, and so is the fifth's: it opens with a fade from the fourth card.
        Assert.Equal(18, changed.Made.ReusedSeconds, 1);
        // Generous: this computer runs other work too. The numbers above are the measure.
        Assert.True(same.Seconds < first.Seconds * 0.6, $"unchanged {same.Seconds:0.0} s against {first.Seconds:0.0} s");
        Assert.True(changed.Seconds < first.Seconds, $"one change {changed.Seconds:0.0} s against {first.Seconds:0.0} s");
    }

    [Fact]
    public void Kept_pieces_are_tidied_by_age_and_size_but_pieces_in_use_stay()
    {
        var cache = new RenderCache(Cache) { Limit = 1000 };
        string Make(string name, int bytes, TimeSpan age)
        {
            var p = Path.Combine(Cache, name);
            File.WriteAllBytes(p, new byte[bytes]);
            File.SetLastWriteTimeUtc(p, DateTime.UtcNow - age);
            return p;
        }
        var unused = Make("a.mp4", 100, TimeSpan.FromDays(40));
        var crashed = Make("x.tmp", 100, TimeSpan.FromDays(2));
        var making = Make("y.tmp", 100, TimeSpan.FromMinutes(5));
        var oldest = Make("b.mp4", 1000, TimeSpan.FromDays(5));
        var used = Make("c.mp4", 1000, TimeSpan.FromDays(3));
        var older = Make("d.mp4", 1000, TimeSpan.FromHours(2));
        var recent = Make("e.mp4", 1000, TimeSpan.FromMinutes(10));
        var record = Make(Path.Combine("renders", "z.txt"), 10, TimeSpan.FromDays(40));
        Assert.Equal(used, cache.Find("c")); // finding a piece marks it as just used
        cache.Tidy();
        Assert.False(File.Exists(unused), "unused for 30 days");
        Assert.False(File.Exists(crashed), "half made, left by a crash");
        Assert.True(File.Exists(making), "being made now");
        Assert.False(File.Exists(record), "a record unused for 30 days");
        // Over the limit: the least recently used go, but never one used in the last hour.
        Assert.False(File.Exists(oldest));
        Assert.False(File.Exists(older));
        Assert.True(File.Exists(used));
        Assert.True(File.Exists(recent));
        Assert.Null(cache.Find("b"));
    }

    [Fact]
    public async Task Pieces_coded_at_once_share_the_memory_one_encoder_had()
    {
        var c = Cards("VGA", 15, "One", "Two", "Three", "Four", "Five");
        var timeline = new CompositionTimeline(c);
        using var drawers = new FrameWorkers(3, () => new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()));
        var pieces = new VideoPieces(drawers, 15, timeline.FrameCount, Cache, null, null);
        using var video = new MemoryStream();
        await pieces.WriteAsync(video, null, null, CancellationToken.None);
        _output.WriteLine($"at most {pieces.MostWaiting} frames waiting; one encoder alone asks for {drawers.Ahead}");
        Assert.InRange(pieces.MostWaiting, 1, drawers.Ahead + 1);
        Assert.True(video.Length > 10_000);
    }

    /// <summary>Makes the video as it should, then says its sound is two seconds longer than it is.</summary>
    private sealed class MisreportedSound(VideoWriter real) : IVideoWriter, ICompositionWriter
    {
        public IReadOnlyList<string> Voices => real.Voices;

        public VideoPlan Write(Stream destination, RecordingSession session, IReadOnlyDictionary<int, string> screenshots, ExportFormat format,
            VideoOptions options, IProgress<int>? progress, CancellationToken ct) => real.Write(destination, session, screenshots, format, options, progress, ct);

        public ComposedVideo WriteComposition(Stream destination, VideoComposition composition, RecordingSession? session,
            IReadOnlyDictionary<int, string> screenshots, bool soundOnly, IProgress<int>? progress, CancellationToken ct, string? watch = null)
        {
            var made = real.WriteComposition(destination, composition, session, screenshots, soundOnly, progress, ct, watch);
            return made with { SoundSeconds = made.SoundSeconds + 2 };
        }

        public void WriteThumbnail(Stream png, VideoComposition composition, string title, string? subtitle) => real.WriteThumbnail(png, composition, title, subtitle);
    }

    [Fact]
    public async Task A_video_whose_sound_and_picture_do_not_line_up_is_not_saved()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        var c = Cards("VGA", 15, "One", "Two");
        var options = new VideoOptions { Resolution = "VGA", FramesPerSecond = 15 };

        var good = await new RecordingExporter(store, new VideoWriter())
            .ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Good.mp4"), ExportFormat.Mp4, false, options, Composition: c));
        Assert.True(File.Exists(good.OutputPath));
        Assert.Null(Mp4Pieces.SyncProblem(good.OutputPath, 180, 15, null)); // read back with its caption track in it

        var bad = Path.Combine(_dir.Path, "Bad.mp4");
        var ex = await Assert.ThrowsAsync<ExportException>(() => new RecordingExporter(store, new MisreportedSound(new VideoWriter()))
            .ExportAsync(new ExportRequest(session, bad, ExportFormat.Mp4, false, options, Composition: c)));
        _output.WriteLine(ex.Message);
        Assert.Contains("final check", ex.Message);
        Assert.Contains("drift apart", ex.Message);
        Assert.False(File.Exists(bad));
        Assert.Empty(Directory.GetFiles(_dir.Path, "*partial*"));
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.so-far.mp4"));
    }

    private sealed class Progress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}

