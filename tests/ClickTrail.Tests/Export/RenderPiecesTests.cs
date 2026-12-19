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
        Assert.Equal(new[] { (0, 90), (90, 180), (180, 270) }, VideoPieces.Ranges(270, 15));
        Assert.Equal(new[] { (0, 90), (90, 200) }, VideoPieces.Ranges(200, 15));
        Assert.Equal(new[] { (0, 50) }, VideoPieces.Ranges(50, 15));
        Assert.Equal(new[] { (0, 180), (180, 400) }, VideoPieces.Ranges(400, 30));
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
        Assert.Equal(12, changed.Made.ReusedSeconds, 1);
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
        Assert.Equal(12, mended.Made.ReusedSeconds, 1);
        Assert.Null(Mp4Pieces.SyncProblem(mended.File, mended.Made.Timeline.FrameCount, 15, mended.Made.SoundSeconds));

        // A piece coded differently (as after a system update to the encoder): the video is made again whole.
        await Piece(record[2], 320, 240, 15, 90, 200, 0, 0);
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
        await pieces.WriteAsync(video, null, 1, null, CancellationToken.None);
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

