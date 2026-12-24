using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Clips shown in a scene: which picture is shown when, what follows something in them, and their own sound.</summary>
public sealed class ClipAndFollowTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private const int W = 640, H = 360, Fps = 30;

    /// <summary>Where the ball is in each picture of the test clip, in pixels.</summary>
    private static (double X, double Y) Ball(int i) => (110 + 420 * (0.5 - 0.5 * Math.Cos(Math.PI * Math.Min(1, i / 75.0))), 180 + 90 * Math.Sin(i / 9.0));

    /// <summary>A red ball with a light mark on a busy background: the pictures of the test clip.</summary>
    private static byte[] Picture(int i, Func<int, (double X, double Y)> ball)
    {
        var p = new byte[W * H * 4];
        var (bx, by) = ball(i);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int o = (y * W + x) * 4;
                bool mark = (x / 40 + y / 40) % 2 == 0;
                (double b, double g, double r) = mark ? (150.0, 120.0 + x / 8.0, 90.0) : (70.0, 60.0 + y / 6.0, 50.0 + x / 10.0);
                double d = Math.Sqrt((x - bx) * (x - bx) + (y - by) * (y - by)), inside = Math.Clamp(20.5 - d, 0, 1);
                double light = Math.Clamp(6.5 - Math.Sqrt((x - bx + 5) * (x - bx + 5) + (y - by + 5) * (y - by + 5)), 0, 1);
                (double rb, double rg, double rr) = (20 + 220 * light, 40 + 200 * light, 210 + 40 * light);
                (p[o], p[o + 1], p[o + 2], p[o + 3]) = ((byte)(b + (rb - b) * inside), (byte)(g + (rg - g) * inside), (byte)(r + (rr - r) * inside), 255);
            }
        return p;
    }

    /// <summary>A small orange ball that comes from a plain dark place onto a bright picture and off it again.</summary>
    private static byte[] Plain(int i, Func<int, (double X, double Y)> ball)
    {
        var p = new byte[W * H * 4];
        var (bx, by) = ball(i);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int o = (y * W + x) * 4;
                bool picture = x is > 200 and < 440, tile = picture && (x / 14 + y / 22) % 3 == 0;
                (double b, double g, double r) = tile ? (110.0, 150, 220) : picture ? (200.0, 205, 180) : (46.0, 32, 24);
                double inside = Math.Clamp(14.5 - Math.Sqrt((x - bx) * (x - bx) + (y - by) * (y - by)), 0, 1);
                (p[o], p[o + 1], p[o + 2], p[o + 3]) = ((byte)(b + (12 - b) * inside), (byte)(g + (65 - g) * inside), (byte)(r + (194 - r) * inside), 255);
            }
        return p;
    }

    private async Task<string> Clip(string name, int frames, Func<int, (double X, double Y)> ball, bool plain = false)
    {
        var path = Path.Combine(_dir.Path, name);
        using var fs = File.Create(path);
        await VideoWriter.EncodeMp4Async(fs, W, H, Fps, frames, i => Task.FromResult(plain ? Plain(i, ball) : Picture(i, ball)), null, null, CancellationToken.None);
        return path;
    }

    [Theory]
    [InlineData(false, 0.09)]
    [InlineData(true, 0.05)]
    [InlineData(true, 0.1)] // marked twice as large as it is: much of what is marked is what lies behind it
    public async Task Something_marked_in_a_clip_is_followed_to_within_a_pixel_or_two(bool plain, double size)
    {
        var clip = await Clip("ball.mp4", 90, Ball, plain);
        var (x0, y0) = Ball(0);
        var way = MotionTracker.Follow(clip, new ElementTrack { On = "film", X = x0 / W, Y = y0 / H, Size = size }, 0, 3)!;
        Assert.NotNull(way);
        Assert.Equal(0, way.First);
        double Off(int i, int shift) { var (x, y) = way.At(i, 0); var (bx, by) = Ball(i + shift); return Math.Sqrt(Math.Pow(x * W - bx, 2) + Math.Pow(y * H - by, 2)); }
        foreach (int shift in new[] { -2, -1, 0, 1, 2 })
            output.WriteLine($"shift {shift}: mean {Enumerable.Range(3, 84).Average(i => Off(i, shift)):0.00} px, worst {Enumerable.Range(3, 84).Max(i => Off(i, shift)):0.00} px");
        for (int i = 0; i < 90; i += 6) { var (x, y) = way.At(i, 0); var (bx, by) = Ball(i); output.WriteLine($"{i}: {x * W - bx:0.0}, {y * H - by:0.0} seen {way.Seen[Math.Min(i, way.Seen.Length - 1)]}"); }
        Assert.All(way.Seen, Assert.True);
        Assert.All(Enumerable.Range(0, 90), i => Assert.InRange(Off(i, 0), 0, 1));
    }
}
