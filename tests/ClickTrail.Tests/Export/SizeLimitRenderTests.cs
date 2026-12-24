using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Real videos made to fit a size: rendered, coded once more, joined, and read back.</summary>
public sealed class SizeLimitRenderTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;

    public SizeLimitRenderTests(ITestOutputHelper output) => _output = output;
    public void Dispose() => _dir.Dispose();

    private string Cache => Path.Combine(_dir.Path, "cache");
    private string Photo => _photo ??= ModelSamples.Picture(_dir.Path, "photo.png", 1280, 960, (x, y) =>
    {
        double grey = DrawnPictures.Rough(x * 40, y * 30, 3), fine = DrawnPictures.Noise(x * 900, y * 700, 5);
        return (grey * 0.7 + fine * 0.3, grey * 0.6 + fine * 0.35, grey * 0.5 + fine * 0.3 + 0.1);
    });
    private string? _photo;

    /// <summary>A photo that comes nearer, a page of code that types itself, and cards: parts that shrink very differently.</summary>
    private VideoComposition Lesson(double? megabytes, int photos = 2, string more = "") => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "title": "A small file", "description": "How large it may be.", "canvas": { "resolution": "VGA", "fps": 15 }{{more}},
          {{(megabytes is { } m ? $"\"encoding\": {{ \"megabytes\": {System.FormattableString.Invariant($"{m:0.######}")} }}," : "")}}
          "scenes": [
            { "kind": "card", "title": "A small file", "subtitle": "How it is made", "seconds": 2 },
            {{string.Concat(Enumerable.Range(0, photos).Select(i => $$"""{ "kind": "image", "image": {{System.Text.Json.JsonSerializer.Serialize(Photo)}}, "seconds": 2.6, "camera": { "moves": [ { "at": 0, "seconds": {{2.5 - i / 2.0}}, "scale": 1.3, "x": 0.5, "y": 0.5 } ] } }, """))}}
            { "kind": "code", "title": "Counting", "language": "csharp", "code": "int sum = 0;\nfor (int i = 1; i <= 10; i++)\n{\n    sum += i;\n}\nConsole.WriteLine(sum);", "seconds": 3 },
            { "kind": "card", "title": "That is all", "seconds": 2 } ] }
        """);

    private sealed class Steps(Action<string, int>? told = null) : IRenderProgress
    {
        public readonly List<string> Seen = new();
        private string _step = "";
        public void Begin(string step, string unit, int total) { lock (Seen) Seen.Add(_step = step); }
        public void Report(int value) => told?.Invoke(_step, value);
        public TimeSpan? StoppedAt;
        public readonly System.Diagnostics.Stopwatch Since = System.Diagnostics.Stopwatch.StartNew();
        public readonly List<string> Notes = new();
        public void Note(string text) { lock (Seen) Notes.Add(text); }
    }

    private async Task<(ExportResult Result, long Bytes, Steps Steps)> Render(VideoComposition c, string name, string? cache, Steps? steps = null, CancellationToken ct = default)
    {
        steps ??= new Steps();
        var studio = new VideoStudio(new VideoWriter(new ToneNarrator()) { CacheFolder = cache, Drawers = 2 });
        var time = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = await studio.RenderVideoAsync(c, Path.Combine(_dir.Path, name), overwrite: true, steps, ct);
            long bytes = new FileInfo(result.OutputPath).Length;
            _output.WriteLine($"{name}: {bytes:N0} bytes in {time.Elapsed.TotalSeconds:0.0} s. {result.Note}");
            return (result, bytes, steps);
        }
        catch (OperationCanceledException)
        {
            _output.WriteLine($"{name}: stopped after {time.Elapsed.TotalSeconds:0.0} s, {(steps.StoppedAt is { } at ? time.Elapsed - at : TimeSpan.Zero).TotalSeconds:0.0} s after it was asked to.");
            throw;
        }
    }

    [Fact]
    public async Task A_video_that_is_too_large_is_made_to_fit_and_looks_as_drawn()
    {
        var c = Lesson(null);
        Assert.Empty(c.Validate());
        var large = await Render(c, "large.mp4", Cache);
        Assert.DoesNotContain(RenderProgressText.Fitting, large.Steps.Seen);
        Assert.DoesNotContain("The file takes", large.Result.Note ?? "");

        double most = Math.Round(large.Bytes * 0.6 / 1e6, 3);
        var small = await Render(Lesson(most), "small.mp4", Cache);
        Assert.InRange(small.Bytes, most * 1e6 * 0.75, most * 1e6);
        Assert.Contains("To stay within", small.Result.Note);
        Assert.Contains("instead of 90", small.Result.Note);
        Assert.Contains(SizeLimit.Result(small.Bytes, most), small.Result.Note);
        // The pieces that were there at the usual quality were used again; the rest is made in steps of their own.
        Assert.Contains("already made", string.Join(" ", small.Steps.Notes));
        Assert.Contains(RenderProgressText.Fitting, small.Steps.Seen);

        // Every frame is there, and the picture is the one that was drawn.
        var t = new CompositionTimeline(c);
        Assert.Null(Mp4Pieces.SyncProblem(small.Result.OutputPath, t.FrameCount, 15, null));
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        double[] times = { 1.2, 3.5, 6, 9.5, 11.5 };
        var frames = (await VideoFrames.ReadAsync(small.Result.OutputPath, times, 640, 480, CancellationToken.None))!;
        for (int k = 0; k < times.Length; k++)
        {
            var drawn = await r.RenderAsync((int)(times[k] * 15));
            double off = 0;
            var seen = frames[k]!;
            for (int i = 0; i < drawn.Length; i += 4) off += Math.Abs(drawn[i + 1] - seen[i + 1]);
            off /= drawn.Length / 4;
            _output.WriteLine($"at {times[k]} s: {off:0.00} levels off on average");
            Assert.InRange(off, 0, 12);
        }

        // The same once more: nothing is coded, and it is the same video.
        int kept = Directory.GetFiles(Cache, "*.mp4").Length;
        var again = await Render(Lesson(most), "again.mp4", Cache);
        Assert.Equal(kept, Directory.GetFiles(Cache, "*.mp4").Length);
        Assert.Equal(small.Bytes, again.Bytes);
        // One that fits as it is stays as it is.
        var fits = await Render(Lesson(Math.Ceiling(large.Bytes / 1e6) + 1), "fits.mp4", Cache);
        Assert.DoesNotContain("To stay within", fits.Result.Note);
        Assert.Contains(" allowed.", fits.Result.Note);
        Assert.DoesNotContain(RenderProgressText.Fitting, fits.Steps.Seen);
    }

    [Fact]
    public async Task It_fits_without_a_place_to_keep_pieces_and_with_every_sound_track_in_it()
    {
        VideoComposition Spoken(double? megabytes)
        {
            var c = Lesson(megabytes, 1, """, "voice": { "slowTrack": 0.85 }""");
            c.Scenes[0].Narration = "Hello and welcome to this short lesson about files.";
            c.Scenes[2].Narration = "The loop adds the numbers from one to ten.";
            c.Scenes[2].Description = "The code types itself.";
            return c;
        }
        Assert.Empty(Spoken(2).Validate());
        var large = await Render(Spoken(null), "large.mp4", null);
        // Three sound tracks of ten seconds take a third of a megabyte, the picture gets what is left.
        const double most = 1.3;
        var small = await Render(Spoken(most), "small.mp4", null);
        Assert.InRange(small.Bytes, most * 1e6 * 0.75, most * 1e6);
        var (before, after) = (Mp4Pieces.Read(large.Result.OutputPath), Mp4Pieces.Read(small.Result.OutputPath));
        // The narration, the slower one, and the one with descriptions.
        Assert.Equal((3, 3), (before.Count(t => t.Handler == "soun"), after.Count(t => t.Handler == "soun")));
        // The sound tracks took less too, and nothing of them is missing.
        static double Rate(Mp4Track t) => t.Sizes.Sum(s => (long)s) * 8 / t.Seconds;
        _output.WriteLine($"sound {Rate(before.First(t => t.Handler == "soun")):N0} → {Rate(after.First(t => t.Handler == "soun")):N0} bits a second");
        Assert.InRange(Rate(after.First(t => t.Handler == "soun")), 60_000, 112_000);
        Assert.Equal(before.First(t => t.Handler == "soun").Seconds, after.First(t => t.Handler == "soun").Seconds, 1);
        Assert.True(File.Exists(Path.ChangeExtension(small.Result.OutputPath, ".slower-voice.m4a")));
    }

    [Fact]
    public async Task What_cannot_fit_is_saved_as_small_as_it_can_be_and_says_so()
    {
        // Most of a minute of music, which takes nearly all there is.
        var c = Lesson(0.5, 1);
        (c.Scenes[0].Seconds, c.Music) = (45, new MusicLayer { Style = "calm" });
        var made = await Render(c, "tiny.mp4", Cache);
        Assert.True(made.Bytes > 500_000);
        Assert.Contains("Even at quality 25, the lowest at which small text stays clean, the picture is too large for 0.5 MB.", made.Result.Note);
        Assert.Contains("more than the 0.5 MB allowed.", made.Result.Note);
        // It was said before the work began.
        Assert.Contains(made.Steps.Notes, n => n.Contains("its sound alone needs about"));
        Assert.Null(Mp4Pieces.SyncProblem(made.Result.OutputPath, new CompositionTimeline(c).FrameCount, 15, null));
    }

    [Fact]
    public async Task A_stopped_render_carries_on_and_ends_the_same()
    {
        var whole = await Render(Lesson(null, 3), "whole.mp4", Path.Combine(_dir.Path, "other"));
        double most = Math.Round(whole.Bytes * 0.5 / 1e6, 3);
        var straight = await Render(Lesson(most, 3), "straight.mp4", Path.Combine(_dir.Path, "other"));

        // Stopped while it is being made to fit, after the trials.
        using var stop = new CancellationTokenSource();
        Steps steps = null!;
        steps = new Steps((step, done) =>
        {
            if (step != RenderProgressText.Fitting || done <= 45 || stop.IsCancellationRequested) return;
            steps.StoppedAt = steps.Since.Elapsed;
            stop.Cancel();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Render(Lesson(most, 3), "stopped.mp4", Cache, steps, stop.Token));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "stopped.mp4")));
        Assert.True(Directory.GetFiles(Cache, "*.mp4").Length > 0);

        var carried = await Render(Lesson(most, 3), "stopped.mp4", Cache);
        Assert.Equal(straight.Bytes, carried.Bytes, straight.Bytes * 0.02);
        Assert.InRange(carried.Bytes, 0, most * 1e6);
        Assert.Contains("already made", string.Join(" ", carried.Steps.Notes));
    }

    [Fact]
    public async Task The_sound_alone_fits_too_and_the_command_can_ask_for_it()
    {
        var c = Lesson(null, 1);
        c.Scenes[0].Narration = "Hello and welcome. This is a file to listen to on the way.";
        c.Music = new MusicLayer { Style = "calm" };
        var studio = new VideoStudio(new VideoWriter(new ToneNarrator()) { CacheFolder = null });
        // The limit asked for on the command line goes into a copy.
        var asked = studio.ForDelivery(c, new DeliveryChoice(Megabytes: 0.5), out _);
        Assert.Equal((0.5, null), (asked.Encoding!.Megabytes, c.Encoding));
        Assert.Throws<ArgumentException>(() => studio.ForDelivery(c, new DeliveryChoice(Megabytes: 0.1), out _));
        Assert.Equal((18.0, 480), (studio.ForDelivery(c, new DeliveryChoice("email"), out _).Encoding!.Megabytes, studio.ForDelivery(c, new DeliveryChoice("email"), out _).Size.Height));

        var made = await Render(asked, "listen.m4a", null);
        Assert.InRange(made.Bytes, 100_000, 500_000);
        Assert.Contains("of the 0.5 MB allowed.", made.Result.Note);
        // The check says what will be done, and says early when the sound alone is too much.
        Assert.Contains("File size: at most 0.5 MB", studio.Check(asked, measure: false));
        for (int i = 0; i < 4; i++) c.Scenes[i].Seconds = 60;
        Assert.Contains("its sound alone needs about", studio.Check(studio.ForDelivery(c, new DeliveryChoice(Megabytes: 0.5), out _), measure: false));
    }

    [Fact]
    public async Task A_simple_video_of_a_guide_fits_too()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        foreach (var step in session.Steps)
        {
            using (var into = store.CreateScreenshot(session.Id, step.Number, out var name))
            using (var from = File.OpenRead(Photo))
            {
                from.CopyTo(into);
                (step.ScreenshotFile, step.ScreenshotStatus) = (name, ScreenshotStatus.Captured);
            }
            step.ScreenshotBounds = new PixelRect(0, 0, 1280, 960);
        }
        async Task<(long Bytes, string? Note)> Save(double? megabytes, VideoStyle style, string name)
        {
            var made = await new RecordingExporter(store, new VideoWriter(new ToneNarrator()) { CacheFolder = null }).ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, name), ExportFormat.Mp4, true,
                new VideoOptions { Resolution = "VGA", FramesPerSecond = 15, SecondsPerStep = 3, ClickSounds = true, Megabytes = megabytes, Style = style }));
            _output.WriteLine($"{name}: {new FileInfo(made.OutputPath).Length:N0} bytes. {made.Note}");
            return (new FileInfo(made.OutputPath).Length, made.Note);
        }
        foreach (var style in new[] { VideoStyle.Simple, VideoStyle.Tutorial })
        {
            var large = await Save(null, style, $"{style}-large.mp4");
            double most = Math.Max(0.5, Math.Round(large.Bytes * 0.7 / 1e6, 3));
            var small = await Save(most, style, $"{style}-small.mp4");
            Assert.InRange(small.Bytes, 0, most * 1e6);
            Assert.True(small.Bytes < large.Bytes);
            Assert.Contains(SizeLimit.Result(small.Bytes, most), small.Note);
        }
    }
}
