using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The graphics card's video encoder and the system's own: a video must be right with either, for many computers have
/// only the second. (On a computer without the first, both are the second.) Not beside other tests: which encoder is
/// used is set for the whole program.
/// </summary>
[Collection(nameof(EncoderTests))]
public sealed class EncoderTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly bool _hardware = VideoWriter.UseHardware;

    public void Dispose()
    {
        (VideoWriter.UseHardware, VideoWriter.HardwareFails) = (_hardware, false);
        _dir.Dispose();
    }

    /// <summary>A card with a bar that goes across the picture: every frame is another one.</summary>
    private static async Task<List<byte[]>> Moving(int count, int w, int h)
    {
        var c = new VideoComposition { Canvas = new CanvasLayer { Resolution = "VGA", Fps = 30, ProgressBar = false } };
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Moving", Subtitle = "Every frame is another one", Seconds = 6 });
        using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        Assert.Equal((w, h), (r.Width, r.Height));
        var still = (byte[])(await r.RenderAsync(100)).Clone();
        var frames = new List<byte[]>();
        for (int f = 0; f < count; f++)
        {
            var frame = (byte[])still.Clone();
            for (int y = 40; y < h - 40; y++)
                for (int x = 20 + f * 9; x < 60 + f * 9 && x < w; x++) frame.AsSpan((y * w + x) * 4, 3).Fill(235);
            frames.Add(frame);
        }
        return frames;
    }

    /// <summary>How near the picture is to what was drawn, in decibels (its brightness only).</summary>
    private static double Near(byte[] drawn, byte[] shown)
    {
        double sum = 0;
        for (int i = 0; i < drawn.Length; i += 4)
        {
            double d = 0.0722 * (drawn[i] - shown[i]) + 0.7152 * (drawn[i + 1] - shown[i + 1]) + 0.2126 * (drawn[i + 2] - shown[i + 2]);
            sum += d * d;
        }
        return 10 * Math.Log10(255 * 255 / Math.Max(1e-9, sum / (drawn.Length / 4)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_frame_is_shown_at_its_own_time_and_repeats_can_be_put_in(bool graphics)
    {
        const int w = 640, h = 480, count = 48;
        var frames = await Moving(count, w, h);
        VideoWriter.UseHardware = graphics;
        var file = Path.Combine(_dir.Path, "moving.mp4");
        using (var fs = File.Create(file))
            await VideoWriter.EncodeMp4Async(fs, w, h, 30, count, i => Task.FromResult(frames[i]), null, null, CancellationToken.None);
        // In the order they are shown, none later than its turn: pieces can be joined, and repeats put in.
        var video = Mp4Pieces.Read(file).Single(t => t.Handler == "vide");
        Assert.Equal(count, video.Count);
        Assert.Null(video.Shown);
        Assert.Equal(0, video.Start);
        var times = Enumerable.Range(0, count).Select(k => k % 7 == 3 ? 5 : 1).ToArray();
        var longer = Path.Combine(_dir.Path, "longer.mp4");
        using (var fs = File.Create(longer)) Assert.True(StillFrames.Repeat(file, times, fs));
        // What is seen is the frame that belongs there, sharp: a frame away the bar stands elsewhere.
        foreach (var (path, looked) in new[]
        {
            (file, new[] { 1, 9, 20, 33, 46 }.Select(k => (At: k, Frame: k)).ToArray()),
            (longer, new[] { 2, 3, 6, 7, 30, times.Sum() - 2 }.Select(k => (At: k, Frame: Which(k))).ToArray()),
        })
        {
            var seen = await VideoFrames.ReadAsync(path, looked.Select(k => (k.At + 0.5) / 30).ToList(), w, h, CancellationToken.None);
            for (int i = 0; i < looked.Length; i++)
            {
                double here = Near(frames[looked[i].Frame], seen![i]!), later = Near(frames[Math.Min(count - 1, looked[i].Frame + 1)], seen[i]!), before = Near(frames[Math.Max(0, looked[i].Frame - 1)], seen[i]!);
                output.WriteLine($"{Path.GetFileName(path)}, frame {looked[i].At}: {here:0.0} dB; the one before {before:0.0}, the next {later:0.0}");
                Assert.True(here > 34, $"{here:0.0} dB");
                Assert.True(here > before + 6 && here > later + 6);
            }
        }

        int Which(int shown)
        {
            int k = 0;
            while (shown >= times[k]) shown -= times[k++];
            return k;
        }
    }

    private static VideoComposition Cards(string encoding) => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "canvas": { "resolution": "VGA", "fps": 15 }, {{encoding}}
          "scenes": [ { "kind": "card", "title": "One", "seconds": 3 }, { "kind": "card", "title": "Two", "seconds": 4 } ] }
        """);

    private (ComposedVideo Made, string File, List<string> Notes) Render(VideoComposition c, string name)
    {
        var file = Path.Combine(_dir.Path, name + ".mp4");
        var notes = new Notes();
        using var fs = File.Create(file);
        return (new VideoWriter { CacheFolder = Path.Combine(_dir.Path, "pieces"), Drawers = 2 }.WriteComposition(fs, c, null, new Dictionary<int, string>(), false, notes, CancellationToken.None), file, notes.Said);
    }

    private sealed class Notes : IRenderProgress
    {
        public List<string> Said { get; } = new();
        public void Report(int value) { }
        public void Begin(string step, string unit, int total) { }
        public void Note(string text) { lock (Said) Said.Add(text); }
    }

    [Fact]
    public void A_video_can_leave_the_graphics_cards_encoder_out()
    {
        var plain = Cards("");
        var own = Cards("""  "encoding": { "encoder": "software" }, """);
        Assert.Empty(own.Validate());
        Assert.Equal(VideoEncoder.Software, own.Encoding!.Encoder);
        // It stays so in copies for other places.
        Assert.Equal(VideoEncoder.Software, DeliveryPresets.Apply(own, DeliveryPresets.All.First(p => p.Id == "square")).Encoding!.Encoder);
        var first = Render(plain, "plain");
        var second = Render(own, "own");
        // Pieces of the two encoders do not go together, so none is used again; made again, all are.
        Assert.Equal(0, second.Made.ReusedSeconds);
        Assert.Null(Mp4Pieces.SyncProblem(second.File, second.Made.Timeline.FrameCount, 15, second.Made.SoundSeconds));
        Assert.Equal(7, Render(own, "own-again").Made.ReusedSeconds, 1);
        Assert.Equal(7, Render(plain, "plain-again").Made.ReusedSeconds, 1);
    }

    [Fact]
    public void When_the_graphics_cards_encoder_does_not_start_the_systems_own_makes_the_video()
    {
        VideoWriter.HardwareFails = true;
        var (made, file, notes) = Render(Cards(""), "without");
        Assert.Null(Mp4Pieces.SyncProblem(file, made.Timeline.FrameCount, 15, made.SoundSeconds));
        Assert.False(VideoWriter.UseHardware);
        Assert.Contains(notes, n => n.StartsWith("The graphics card's video encoder could not be started"));
        // It is not tried again, and not spoken of again.
        var again = Render(Cards(""), "again");
        Assert.DoesNotContain(again.Notes, n => n.StartsWith("The graphics card's"));
        Assert.Null(Mp4Pieces.SyncProblem(again.File, again.Made.Timeline.FrameCount, 15, again.Made.SoundSeconds));
    }
}

[CollectionDefinition(nameof(EncoderTests), DisableParallelization = true)]
public sealed class EncoderCollection;
