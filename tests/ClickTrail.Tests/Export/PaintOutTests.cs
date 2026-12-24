using System.Diagnostics;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Things taken out of filmed clips. What really was behind each of them is known here.</summary>
public sealed class PaintOutTests(ITestOutputHelper output)
{
    private const int W = 960, H = 540;

    /// <summary>A van, drawn over a picture; its middle in pixels.</summary>
    internal static void Van(byte[] px, int w, int h, double cx, double cy, double wide)
    {
        double k = wide / 100;
        Over(px, w, h, cx, cy, 56 * k, 40 * k, (x, y) =>
        {
            x /= k; y /= k;
            double wheel = Math.Min(Math.Sqrt((x + 27) * (x + 27) + (y - 21) * (y - 21)), Math.Sqrt((x - 27) * (x - 27) + (y - 21) * (y - 21)));
            if (wheel < 9.5) return wheel < 4 ? (190, 190, 196) : (34, 34, 38);
            double body = Math.Max(Math.Abs(x) - 48, Math.Max(-26 - y, y - 22));
            if (body > 0 || x > 30 && y < -26 + (x - 30) * 0.9) return null;
            bool glass = y is > -20 and < -4 && (x is > -40 and < -14 || x is > -8 and < 12 || x is > 17 and < 36);
            double t = 26 * (DrawnPictures.Rough(x / 7, y / 7, 3) - 0.5);
            return glass ? (150 + t, 186 + t, 204 + t) : y is > 4 and < 9 ? (250, 226, 90) : (38 + t, 92 + t, 170 + t);
        });
    }

    /// <summary>A sign on a post, its disc's middle in pixels.</summary>
    internal static void Sign(byte[] px, int w, int h, double cx, double cy, double wide)
    {
        double k = wide / 100;
        Over(px, w, h, cx, cy + 120 * k, 60 * k, 180 * k, (x, y) =>
        {
            x /= k; y = y / k + 120;
            double r = Math.Sqrt(x * x + y * y);
            if (r < 50) return r > 38 || Math.Abs(y) < 9 ? (206, 40, 44) : (244, 244, 240);
            return Math.Abs(x) < 6 && y is > 0 and < 290 ? (62, 66, 74) : null;
        });
    }

    private static void Over(byte[] px, int w, int h, double cx, double cy, double rx, double ry, Func<double, double, (double R, double G, double B)?> paint)
    {
        for (int y = Math.Max(0, (int)(cy - ry)); y < Math.Min(h, cy + ry); y++)
            for (int x = Math.Max(0, (int)(cx - rx)); x < Math.Min(w, cx + rx); x++)
            {
                double n = 0, r = 0, g = 0, b = 0;
                for (int s = 0; s < 9; s++) if (paint(x + (s % 3 + 0.5) / 3 - cx, y + (s / 3 + 0.5) / 3 - cy) is { } c) { n++; r += c.R; g += c.G; b += c.B; }
                if (n == 0) continue;
                int o = (y * w + x) * 4;
                double a = n / 9;
                (px[o], px[o + 1], px[o + 2]) = ((byte)(px[o] + (b / n - px[o]) * a), (byte)(px[o + 1] + (g / n - px[o + 1]) * a), (byte)(px[o + 2] + (r / n - px[o + 2]) * a));
            }
    }

    internal static byte[] Grainy(byte[] px, double noise, int seed)
    {
        if (noise <= 0) return px;
        var r = new Random(seed);
        for (int i = 0; i < px.Length; i++) if ((i & 3) != 3) px[i] = (byte)Math.Clamp(px[i] + noise * Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()) + 0.5, 0, 255);
        return px;
    }

    /// <summary>Makes the clip, takes the thing out of some of its pictures and says how far they are from what was behind it.</summary>
    private async Task<(double Before, double After, double Beside, ClipPaintOut Out)> Taken(string name, int n, int[] look, RemovedThing thing, Func<int, byte[]> behind, Action<byte[], int> draw, Func<int, (double X, double Y, double W, double H)> at, double noise = 3)
    {
        using var dir = new TempDir();
        var film = await DrawnFilms.SaveAsync(Path.Combine(dir.Path, "street.mp4"), W, H, 30, n, i => { var px = (byte[])behind(i).Clone(); draw(px, i); return Grainy(px, noise, i + 1); });
        using var clips = new ClipFrames();
        var work = clips.Repairs.Of(new ClipRepairer.Shot(film, new ClipRepair { Remove = new() { thing } }, 0, n / 30.0))!;
        var watch = Stopwatch.StartNew();
        var removed = work.Removed(W)!;
        double first = watch.Elapsed.TotalMilliseconds;
        work.GrainAt(W);
        double before = 0, after = 0, beside = 0, time = 0;
        foreach (int i in look)
        {
            var raw = ClipRepairTests.Pixels(clips.Get(film, i, W)!);
            watch.Restart();
            var made = ClipRepairTests.Pixels(work.Picture(i, W)!);
            time += watch.Elapsed.TotalMilliseconds;
            var truth = behind(i);
            var (x, y, w, h) = at(i);
            bool Inside(int a, int b) => a >= x * W && a < (x + w) * W && b >= y * W && b < (y + h) * W;
            before += Math.Pow(ClipCleanTests.Apart(raw, truth, W, H, Inside), 2);
            after += Math.Pow(ClipCleanTests.Apart(made, truth, W, H, Inside), 2);
            // Just beside it nothing of the picture may have changed much.
            beside = Math.Max(beside, ClipCleanTests.Apart(made, raw, W, H, (a, b) => !Inside(a, b)));
            if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } folder)
            {
                new DrawnPictures.Drawn(raw, new float[W * H], W, H).Save(Path.Combine(folder, $"{name}-{i:000}-a.png"));
                new DrawnPictures.Drawn(made, new float[W * H], W, H).Save(Path.Combine(folder, $"{name}-{i:000}-b.png"));
            }
        }
        var b0 = removed.Things[0].Behinds;
        output.WriteLine($"{name}: off by {Math.Sqrt(before / look.Length):0.0} before, {Math.Sqrt(after / look.Length):0.0} after (grain {noise}); beside it {beside:0.00}; {b0.Count} stretches, made up {string.Join(", ", b0.Select(b => $"{b.MadeUp:P0}"))}, {string.Join(", ", b0.Select(b => $"{b.Moments:0.0}"))} moments; worked out in {first:0} ms, then {time / look.Length:0} ms a picture");
        return (Math.Sqrt(before / look.Length), Math.Sqrt(after / look.Length), beside, removed);
    }

    private static readonly Lazy<DrawnTown> Town = new(() => new DrawnTown());

    [Fact]
    public async Task What_drives_by_is_followed_and_what_was_behind_it_is_shown()
    {
        // A van drives through a shot held by hand.
        (double X, double Y) At(int i) => (0.12 + 0.0085 * i, 0.462);
        Shift Seen(int i) => ClipSteadyTests.Shaken(i / 30.0, 0.6);
        var r = await Taken("van", 90, new[] { 5, 24, 45, 70, 88 }, new RemovedThing { Box = new[] { 0.12 + 0.0085 * 30 - 0.075, (0.462 - 0.05) / 0.5625, 0.15, 0.098 / 0.5625 }, At = 1 },
            i => Town.Value.Look(Seen(i), W, H).Pixels, (px, i) => { var (x, y) = At(i); Van(px, W, H, x * W, y * W, 0.14 * W); }, i => { var (x, y) = At(i); return (x - 0.072, y - 0.045, 0.144, 0.09); });
        Assert.True(r.After < 6 && r.After < r.Before / 6, $"{r.Before} {r.After}");
        Assert.All(r.Out.Things[0].Found, Assert.True);
        Assert.True(r.Out.Things[0].Behinds.Max(b => b.MadeUp) < 0.01);
        Assert.True(r.Beside < 2, $"{r.Beside}");
    }

    [Fact]
    public async Task What_stands_near_the_camera_moves_faster_than_what_is_behind_it_and_so_that_is_seen()
    {
        // The camera goes along the street; the sign is nearer, and so it goes by faster.
        Shift Seen(int i) => Shift.Of(-0.0032 * i + 0.14, 0.004 * Math.Sin(i * 0.21), 0, 1);
        (double X, double Y) At(int i) => (0.75 - 0.0060 * i, 0.27 + 0.004 * Math.Sin(i * 0.21));
        var r = await Taken("sign", 90, new[] { 3, 30, 60, 86 }, new RemovedThing { Box = new[] { 0.75 - 0.006 * 40 - 0.04, 0.23 / 0.5625, 0.08, 0.30 / 0.5625 }, At = 40 / 30.0 },
            i => Town.Value.Look(Seen(i), W, H).Pixels, (px, i) => { var (x, y) = At(i); Sign(px, W, H, x * W, y * W, 0.07 * W); }, i => { var (x, y) = At(i); return (x - 0.036, y - 0.036, 0.072, 0.036 + 0.07 * 2.9); });
        Assert.True(r.After < 8 && r.After < r.Before / 5, $"{r.Before} {r.After}");
        Assert.True(r.Out.Things[0].Behinds.Max(b => b.MadeUp) < 0.05);
    }

    [Fact]
    public async Task What_was_never_seen_is_made_up_from_what_is_round_it_and_stays_the_same()
    {
        // Nothing moves: what is behind the sign is not known, and this is said.
        var still = Town.Value.Look(Shift.None, W, H).Pixels;
        var r = await Taken("still", 45, new[] { 2, 22, 42 }, new RemovedThing { Box = new[] { 0.47, 0.30 / 0.5625, 0.08, 0.24 / 0.5625 } },
            _ => still, (px, _) => Sign(px, W, H, 0.51 * W, 0.34 * W, 0.065 * W), _ => (0.474, 0.305, 0.072, 0.225));
        Assert.True(r.After < r.Before * 0.75, $"{r.Before} {r.After}");
        Assert.True(Assert.Single(r.Out.Things[0].Behinds).MadeUp > 0.95);
        Assert.Equal(1.0, r.Out.Things[0].Behinds[0].Moments, 1);
    }

    [Fact]
    public async Task A_spot_on_the_lens_stands_still_in_the_picture_and_is_taken_out_of_a_moving_shot()
    {
        Shift Seen(int i) => Shift.Of(0.10 - 0.0028 * i, 0.03 * Math.Sin(i * 0.05), 0.02 * Math.Sin(i * 0.04), 1 + 0.0008 * i);
        var r = await Taken("spot", 75, new[] { 4, 37, 70 }, new RemovedThing { Box = new[] { 0.60, 0.42, 0.09, 0.16 }, Follow = false },
            i => Town.Value.Look(Seen(i), W, H).Pixels, (px, _) => Over(px, W, H, 0.645 * W, 0.5 * H, 40, 40, (x, y) => x * x + y * y < 38 * 38 ? (52, 50, 48) : null), _ => (0.605, 0.281 - 0.04, 0.08, 0.08));
        Assert.True(r.After < 8 && r.After < r.Before / 5, $"{r.Before} {r.After}");
    }

    [Fact]
    public async Task Something_plain_is_painted_out_where_it_is_said_to_be()
    {
        // An even ball has nothing to hold on to; three places of it are given.
        (double X, double Y) At(int i) => (0.2 + 0.006 * i, 0.30 - 0.11 * Math.Sin(i / 74.0 * Math.PI));
        double[] Box(int i) { var (x, y) = At(i); return new[] { x - 0.042, (y - 0.042) / 0.5625, 0.084, 0.084 / 0.5625 }; }
        var thing = new RemovedThing { Box = Box(0), At = 0, Also = new[] { 15, 30, 44, 59, 74 }.Select(i => new RemovedPlace { At = i / 30.0, Box = Box(i) }).ToList() };
        var r = await Taken("ball", 75, new[] { 7, 37, 70 }, thing, i => Town.Value.Look(ClipSteadyTests.Shaken(i / 30.0, 0.3), W, H).Pixels,
            (px, i) => { var (x, y) = At(i); Over(px, W, H, x * W, y * W, 36, 36, (a, b) => a * a + b * b < 34 * 34 ? (236, 120, 24) : null); }, i => { var (x, y) = At(i); return (x - 0.037, y - 0.037, 0.074, 0.074); });
        Assert.True(r.After < 6 && r.After < r.Before / 6, $"{r.Before} {r.After}");
    }
}
