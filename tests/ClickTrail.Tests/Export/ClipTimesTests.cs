using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Clips that have no picture where nothing new came: each of theirs is seen from its own moment until the next one's.</summary>
public sealed class ClipTimesTests : IDisposable
{
    private const int Width = 320, Height = 240, Rate = 30;
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>A clip as it is recorded, with pictures at these moments only, each lighter than the one before.</summary>
    private async Task<string> Clip(int[] moments, bool hardware)
    {
        var path = Path.Combine(_dir.Path, "clip.mp4");
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, Width, Height);
        (input.FrameRate.Numerator, input.FrameRate.Denominator) = (Rate, 1);
        var source = new MediaStreamSource(new VideoStreamDescriptor(input)) { BufferTime = TimeSpan.Zero, CanSeek = false, IsLive = true };
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto);
        profile.Audio = null;
        (profile.Video.Width, profile.Video.Height, profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator, profile.Video.Bitrate) = (Width, Height, Rate, 1, 2_000_000);
        VideoWriter.ToQuality(profile, VideoOptions.Defaults.Quality.Level());
        using var times = new PictureTimes(path);
        int given = 0;
        source.SampleRequested += (_, e) =>
        {
            if (given == moments.Length) { e.Request.Sample = null; return; }
            if (given > 0 && moments[given] > moments[given - 1] + 1) times.Add(given, TimeSpan.FromTicks(moments[given] * TimeSpan.TicksPerSecond / Rate));
            var pixels = new byte[Width * Height * 4];
            Array.Fill(pixels, Lightness(given));
            var sample = MediaStreamSample.CreateFromBuffer(pixels.AsBuffer(), TimeSpan.FromTicks(given++ * TimeSpan.TicksPerSecond / Rate));
            sample.Duration = TimeSpan.FromSeconds(1.0 / Rate);
            e.Request.Sample = sample;
        };
        using (var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read)) await RecordedFile.CodeAsync(source, file.AsRandomAccessStream(), profile, hardware);
        Assert.Equal((moments[^1] + 1) / (double)Rate, RecordedFile.Finish(path, times)!.Value, 3);
        Assert.Equal(moments.Length, Mp4Pieces.Read(path)[0].Count);
        return path;
    }

    private static byte Lightness(int which) => (byte)(30 + which * 15);
    private static int Which(double lightness) => (int)Math.Round((lightness - 30) / 15);

    private static readonly (int[] Moments, int Looks)[] Clips =
    {
        (new[] { 0, 1, 2, 17, 18, 40, 41, 43, 75, 76, 77, 140, 141 }, 150),
        (new[] { 0, 9, 22, 25, 48, 61, 90, 124, 150 }, 160),                      // never two right after each other
        (new[] { 0, 1, 2, 972_000, 972_001, 972_010, 972_011 }, 40),             // the computer slept for nine hours
        (new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }, 12),                    // one for each moment
    };

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public async Task Each_picture_is_seen_from_its_moment_until_the_next_one(int which, bool hardware)
    {
        var (moments, looks) = Clips[which];
        var path = await Clip(moments, hardware);
        foreach (bool grey in new[] { false, true })
        {
            using var clip = new ClipReader(path, Width, grey);
            Assert.Equal(Rate, clip.Rate, 3);
            Assert.Equal((moments[^1] + 1) / (double)Rate, clip.Seconds, 2);
            var seen = new List<(int Moment, int Which)>();
            while (clip.Next() is { } next)
            {
                // Shades are as they are in the file, where black is 16 and white 235.
                double lightness = clip.Grey ? (next.Pixels[100 * Width + 100] - 16) * 255 / 219.0 : next.Pixels[(100 * Width + 100) * 4];
                seen.Add(((int)Math.Round(next.At * clip.Rate), Which(lightness)));
            }
            Assert.Equal(moments.Select((m, i) => (m, i)), seen);
        }

        // Asked for in any order, one after another, and backward.
        using var frames = new ClipFrames();
        Assert.Equal(Rate, frames.Facts(path)!.Value.Rate, 3);
        var random = new Random(3);
        var some = Enumerable.Range(0, looks).Select(i => i < looks / 2 ? i : moments[^1] + 1 + i - looks).ToArray();
        random.Shuffle(some);
        var one = new byte[4];
        foreach (int number in some.Concat(some.Order()).Concat(some.OrderDescending()).Where(n => n >= 0))
        {
            frames.Get(path, number, Width)!.CopyPixels(new Int32Rect(100, 100, 1, 1), one, 4, 0);
            Assert.True(Which(one[0]) == Array.FindLastIndex(moments, m => m <= number), $"picture {Which(one[0])} at moment {number}");
        }
    }
}
