using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>The small pictures and the sound of a video while it is edited.</summary>
public sealed class PreviewTests(ITestOutputHelper output)
{
    /// <summary>A voice of tones: 0.3 seconds a word.</summary>
    private sealed class Tones : INarrator
    {
        public int Asked;
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Asked);
            int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            var x = new short[(int)(24_000 * 0.3 * words)];
            for (int k = 0; k < x.Length; k++) x[k] = (short)(9000 * Math.Sin(k * 0.05) * (k % 7200 < 6000 ? 1 : 0));
            return Task.FromResult<PcmAudio?>(new PcmAudio(24_000, x));
        }
    }

    private static VideoComposition Read(string json)
    {
        var c = VideoComposition.FromJson(json);
        Assert.Empty(c.Validate());
        return c;
    }

    public static TheoryData<string> Scenes() { var all = new TheoryData<string>(); foreach (var g in SceneGallery.All) all.Add(g.Name); return all; }

    [Theory, MemberData(nameof(Scenes))]
    public async Task A_small_preview_shows_what_the_video_will(string name)
    {
        var c = SceneEdits.Read(CompositionDocument.New().Text);
        ((System.Text.Json.Nodes.JsonArray)c["scenes"]!)[0] = SceneGallery.All.Single(g => g.Name == name).Scene();
        var made = Read(SceneEdits.Write(c));
        using var previewer = new Previewer(new VideoWriter(new Tones()));
        using var small = await previewer.MakeAsync(made, 360, speak: false);
        using var full = await previewer.MakeAsync(made, 1080, speak: false);
        Assert.Equal((640, 360, 1920, 1080), (small.Width, small.Height, full.Width, full.Height));
        Assert.Equal(full.Timeline.Duration, small.Timeline.Duration, 3);
        foreach (double share in new[] { 0.5, 0.93 })
        {
            double t = full.Timeline.Duration * share;
            var (a, b) = (await small.FrameAsync(t), Smaller(await full.FrameAsync(t), 1920, 1080, 640, 360));
            double off = Enumerable.Range(0, a.Length).Average(k => (double)Math.Abs(a[k] - b[k]));
            output.WriteLine($"{name} {share}: {off:0.00}");
            Assert.InRange(off, 0, 5);
        }
    }

    private static byte[] Smaller(byte[] pixels, int w, int h, int width, int height)
    {
        var small = new TransformedBitmap(BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4), new ScaleTransform(width / (double)w, height / (double)h));
        var made = new byte[width * height * 4];
        small.CopyPixels(made, width * 4, 0);
        return made;
    }

    private const string Two = """
        { "schema": "clicktrail.video.v1", "title": "T", "canvas": { "resolution": "Full HD" }, "voice": { "pause": 0.5 }, "scenes": [
          { "kind": "card", "title": "A", "narration": "One two three four five." }, { "kind": "card", "title": "B", "narration": "Six seven eight." } ] }
        """;

    [Fact]
    public async Task What_was_said_before_keeps_its_time_in_a_quick_preview()
    {
        var voice = new Tones();
        using var previewer = new Previewer(new VideoWriter(voice));
        using var spoken = await previewer.MakeAsync(Read(Two), 180, speak: true);
        Assert.True(spoken.Spoken);
        Assert.Equal(new[] { 1.5, 0.9 }, spoken.Timeline.NarrationSeconds.OrderBy(x => x.Key).Select(x => Math.Round(x.Value, 2)));
        int asked = voice.Asked;
        using var quick = await previewer.MakeAsync(Read(Two.Replace("eight.", "eight nine ten eleven.", StringComparison.Ordinal)), 180, speak: false);
        Assert.False(quick.Spoken);
        Assert.Equal(asked, voice.Asked);
        Assert.Equal(spoken.Timeline.Lengths[0], quick.Timeline.Lengths[0], 3);
        Assert.InRange(quick.Timeline.NarrationSeconds[1], 1.2, 4);
        Assert.Empty(quick.Voices);
        var sound = spoken.Sound();
        Assert.InRange(sound.Samples.Length / (double)sound.Channels / sound.Rate - spoken.Timeline.Duration, -0.01, 0.15);   // it may ring out a little longer than the picture
        Assert.Contains(sound.Samples, x => Math.Abs((int)x) > 2000);
        Assert.Equal(spoken.Width * spoken.Height * 4, (await spoken.StillAsync(1)).Length);
    }

    [Fact]
    public async Task An_upright_video_and_a_small_one_keep_their_shape()
    {
        Assert.Equal((202, 360), Previewer.Small(Read(Two.Replace("\"resolution\": \"Full HD\"", "\"width\": 1080, \"height\": 1920", StringComparison.Ordinal)), 202).Size);
        Assert.Equal((640, 480), Previewer.Small(Read(Two.Replace("Full HD", "VGA", StringComparison.Ordinal)), 720).Size);
        var c = Read(Two);
        Previewer.Small(c, 360);
        Assert.Equal((1920, 1080), c.Size);          // the video itself is not changed
        using var previewer = new Previewer(new VideoWriter(new Tones()));
        await Assert.ThrowsAnyAsync<Exception>(() => previewer.MakeAsync(VideoComposition.FromJson(Two.Replace("\"title\": \"A\", ", "", StringComparison.Ordinal)), 180, false));
        // A preview that was closed says so, and the next one works.
        var one = await previewer.MakeAsync(c, 180, false);
        one.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => one.FrameAsync(0));
        using var next = await previewer.MakeAsync(c, 180, false);
        Assert.NotEmpty(await next.FrameAsync(0.5));
    }

    [Fact]
    public async Task A_paused_render_of_the_queue_goes_on_where_it_was()
    {
        using var folder = new Core.StudioFolder();
        File.WriteAllText(folder.File("a.video.json"), Two.Replace("Full HD", "VGA", StringComparison.Ordinal));
        var queue = new RenderQueue(folder.File("queue.json"));
        queue.Add(folder.File("a.video.json"), folder.File("a.mp4"));
        var studio = new VideoStudio(new VideoWriter(new Tones()));
        bool paused = false;
        await queue.WorkAsync(async (job, progress, ct) =>
        {
            var result = await studio.RenderVideoAsync(VideoComposition.FromFile(job.File), job.Output, true, new Direct(n =>
            {
                if (paused || n < 30) return;
                paused = true;
                queue.Pause();
                _ = Task.Delay(700).ContinueWith(_ => queue.Resume());
            }), ct);
            return null;
        }).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(paused);
        Assert.Equal(RenderState.Done, Assert.Single(queue.Jobs).State);
        Assert.True(new FileInfo(folder.File("a.mp4")).Length > 5000);
    }

    private sealed class Direct(Action<int> told) : IProgress<int> { public void Report(int value) => told(value); }
}
