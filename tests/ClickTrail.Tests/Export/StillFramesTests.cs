using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Frames that repeat are put into the video rather than coded, and the video shows the same pictures.</summary>
public sealed class StillFramesTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>Every frame of a video as the system's own decoder gives it (NV12), in order.</summary>
    private static async Task<List<byte[]>> Decoded(string mp4, int w, int h)
    {
        var frames = new List<byte[]>();
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(mp4);
        // Turned into uncompressed video, one frame after another.
        var profile = new global::Windows.Media.MediaProperties.MediaEncodingProfile
        {
            Container = new global::Windows.Media.MediaProperties.ContainerEncodingProperties { Subtype = "AVI" },
            Video = global::Windows.Media.MediaProperties.VideoEncodingProperties.CreateUncompressed(
                global::Windows.Media.MediaProperties.MediaEncodingSubtypes.Nv12, (uint)w, (uint)h),
        };
        profile.Video.FrameRate.Numerator = 15;
        profile.Video.FrameRate.Denominator = 1;
        var prepared = await new global::Windows.Media.Transcoding.MediaTranscoder().PrepareFileTranscodeAsync(file, await Target(Path.ChangeExtension(mp4, ".avi")), profile);
        Assert.True(prepared.CanTranscode, prepared.FailureReason.ToString());
        await prepared.TranscodeAsync();
        var avi = File.ReadAllBytes(Path.ChangeExtension(mp4, ".avi"));
        int size = w * h * 3 / 2;
        // The frames are the "00d?" chunks inside the "movi" lists.
        for (int at = 12; at + 8 <= avi.Length;)
        {
            var id = System.Text.Encoding.ASCII.GetString(avi, at, 4);
            int length = BitConverter.ToInt32(avi, at + 4);
            if (id == "LIST" && System.Text.Encoding.ASCII.GetString(avi, at + 8, 4) is "movi" or "rec ") { at += 12; continue; }
            if (id.StartsWith("00", StringComparison.Ordinal) && length >= size) frames.Add(avi[(at + 8)..(at + 8 + size)]);
            at += 8 + length + (length & 1);
        }
        return frames;
    }

    private static async Task<global::Windows.Storage.StorageFile> Target(string path)
    {
        File.WriteAllBytes(path, Array.Empty<byte>());
        return await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
    }

    private static byte[] Pattern(int w, int h, int n)
    {
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                bool mark = (x / 16 + y / 16 + n) % 5 == 0;
                (p[i], p[i + 1], p[i + 2], p[i + 3]) = mark ? ((byte)230, (byte)(40 + n * 20 % 200), (byte)30, (byte)255) : ((byte)(x / 3), (byte)(y / 3), (byte)90, (byte)255);
            }
        return p;
    }

    /// <summary>Codes the pictures; false when this computer's coder is one repeats cannot be put into.</summary>
    private async Task<bool> Repeated(string path, int w, int h, int[] times, string coded)
    {
        using (var fs = File.Create(coded))
            await VideoWriter.EncodeMp4Async(fs, w, h, 15, times.Length, i => Task.FromResult(Pattern(w, h, i)), null, null, CancellationToken.None);
        using var made = File.Create(path);
        return StillFrames.Repeat(coded, times, made);
    }

    [Theory]
    [InlineData(640, 480, new[] { 1, 40, 1, 1, 3, 90, 2 })]
    [InlineData(640, 480, new[] { 90 })]           // one picture all through
    [InlineData(320, 240, new[] { 300, 1, 200, 2 })] // the picture numbers go round
    [InlineData(1920, 1080, new[] { 5, 1, 30 })]
    public async Task Each_picture_is_shown_as_often_as_asked_and_a_repeat_is_exactly_the_picture_before(int w, int h, int[] times)
    {
        var (path, coded) = (Path.Combine(_dir.Path, "still.mp4"), Path.Combine(_dir.Path, "coded.mp4"));
        if (!await Repeated(path, w, h, times, coded)) { output.WriteLine("This computer's coder is not one repeats can be put into."); return; }
        int total = times.Sum();
        Assert.Null(Mp4Pieces.SyncProblem(path, total, 15, null));
        output.WriteLine($"{total} frames: {new FileInfo(coded).Length} bytes coded, {new FileInfo(path).Length} with the repeats");
        var pictures = await Decoded(coded, w, h);
        var frames = await Decoded(path, w, h);
        Assert.Equal(times.Length, pictures.Count);
        Assert.Equal(total, frames.Count);
        int at = 0;
        for (int i = 0; i < times.Length; i++)
            for (int r = 0; r < times[i]; r++, at++)
                Assert.True(frames[at].AsSpan().SequenceEqual(pictures[i]), $"frame {at} is not picture {i}");
    }

    [Fact]
    public void Frames_that_differ_are_found_and_unknown_ones_count_as_different()
    {
        byte[] a = { 1 }, b = { 2 };
        var (frames, times) = VideoPieces.Different(new byte[]?[] { a, new byte[] { 1 }, b, null, null, b, b, b, a });
        Assert.Equal(new[] { 0, 2, 3, 4, 5, 8 }, frames);
        Assert.Equal(new[] { 2, 1, 1, 1, 3, 1 }, times);
    }

    [Fact]
    public async Task A_video_of_cards_shows_the_same_pictures_as_one_with_every_frame_coded()
    {
        var c = new VideoComposition { Canvas = new CanvasLayer { Width = 640, Height = 480, Fps = 15, ProgressBar = false } };
        foreach (var t in new[] { "One", "Two", "Three" }) c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = t, Subtitle = "A card that stays still", Seconds = 5 });
        var timeline = new CompositionTimeline(c);
        async Task<List<byte[]>> Make(string name, bool every)
        {
            using var drawers = new FrameWorkers(3, () => new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()));
            var path = Path.Combine(_dir.Path, name + ".mp4");
            using (var fs = File.Create(path))
                await new VideoPieces(drawers, 15, timeline.FrameCount, null, null, null) { CodeEveryFrame = every }.WriteAsync(fs, null, 1, null, CancellationToken.None);
            Assert.Null(Mp4Pieces.SyncProblem(path, timeline.FrameCount, 15, null));
            output.WriteLine($"{name}: {new FileInfo(path).Length} bytes");
            return await Decoded(path, 640, 480);
        }
        var fast = await Make("fast", false);
        var whole = await Make("whole", true);
        Assert.Equal(whole.Count, fast.Count);
        double worst = 0;
        for (int i = 0; i < whole.Count; i++)
        {
            double sum = 0;
            for (int k = 0; k < whole[i].Length; k++) { double d = whole[i][k] - fast[i][k]; sum += d * d; }
            worst = Math.Max(worst, sum / whole[i].Length);
        }
        output.WriteLine($"largest mean squared difference of a frame: {worst:0.00}");
        Assert.True(worst < 4, $"{worst}");
    }

    [Fact]
    public async Task A_video_coded_in_another_way_is_left_alone()
    {
        var m4a = Path.Combine(_dir.Path, "sound.m4a");
        using (var fs = File.Create(m4a)) await VideoWriter.EncodeSoundAsync(fs, new short[48_000], 1, CancellationToken.None);
        using var made = new MemoryStream();
        Assert.False(StillFrames.Repeat(m4a, new[] { 2 }, made));
        Assert.Equal(0, made.Length);
    }
}
