using System.Diagnostics;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>How one picture lies over another: found again to a small part of a pixel, whatever passes in front.</summary>
public sealed class PlaneMatchTests(ITestOutputHelper output)
{
    private const int W = 480, H = 270;

    /// <summary>How far off a found plane is at its worst over an area, in pixels.</summary>
    internal static double Off(Plane found, Plane truth, double x0 = 0, double y0 = 0, double x1 = W, double y1 = H)
    {
        double most = 0;
        foreach (double x in new[] { x0, (x0 + x1) / 2, x1 })
            foreach (double y in new[] { y0, (y0 + y1) / 2, y1 })
            {
                var (a, b) = (found.At(x, y), truth.At(x, y));
                most = Math.Max(most, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)));
            }
        return most;
    }

    [Fact]
    public void Planes_are_joined_turned_back_and_scaled()
    {
        var a = Plane.Turned(1.1, 0.2, 5, -3, 100, 50);
        var b = new Plane(1.02, 0.03, 4, -0.02, 0.98, 7, 1e-4, -2e-4);
        var (x, y) = a.Then(b).At(37, 81);
        var (mx, my) = a.At(37, 81);
        var (ex, ey) = b.At(mx, my);
        Assert.Equal(ex, x, 9);
        Assert.Equal(ey, y, 9);
        var (bx, by) = b.Back().At(ex, ey);
        Assert.Equal(mx, bx, 9);
        Assert.Equal(my, by, 9);
        var (sx, sy) = b.Scaled(4).At(4 * 37, 4 * 81);
        Assert.Equal(b.At(37, 81).X * 4, sx, 8);
        Assert.Equal(b.At(37, 81).Y * 4, sy, 8);
        (double, double)[] from = { (0, 0), (10, 0), (10, 8), (0, 8) }, to = from.Select(p => b.At(p.Item1, p.Item2)).ToArray();
        Assert.True(Off(Plane.Of(from, to)!.Value, b, 0, 0, 10, 8) < 1e-9);
        Assert.Null(Plane.Of(new[] { (0.0, 0.0), (1, 1), (2, 2), (3, 3) }, from));
    }

    [Fact]
    public void A_picture_that_moved_turned_and_grew_is_laid_over_to_a_small_part_of_a_pixel()
    {
        var world = new DrawnWorld(1000, 700, 3);
        var r = new Random(4);
        double worst = 0, sum = 0;
        var watch = new Stopwatch();
        const int tries = 24;
        for (int i = 0; i < tries; i++)
        {
            var first = Plane.Moved(250, 200);
            // How the camera moved: up to 14 pixels, 1.5 degrees and 2 in a hundred.
            var moved = Plane.Turned(1 + (r.NextDouble() - 0.5) * 0.04, (r.NextDouble() - 0.5) * 0.05, (r.NextDouble() - 0.5) * 28, (r.NextDouble() - 0.5) * 20, W / 2.0, H / 2.0);
            var (a, b) = (world.Look(first, W, H, 1, 3, i * 2), world.Look(moved.Back().Then(first), W, H, i % 3 == 0 ? 0.85 : 1, 3, i * 2 + 1));
            watch.Start();
            var match = PlaneMatch.Of(GreyPicture.Of(a, W, H))!;
            var found = match.Find(GreyPicture.Of(b, W, H), Plane.Same, PlaneMoves.Turns);
            watch.Stop();
            double off = Off(found.Plane, moved);
            worst = Math.Max(worst, off);
            sum += off;
            Assert.True(found.Like > 0.97, $"{i}: like {found.Like}");
        }
        output.WriteLine($"moved and turned: {sum / tries:0.000} pixels off on average at the worst corner, {worst:0.000} at most; {watch.ElapsedMilliseconds / (double)tries:0.0} ms each");
        Assert.True(worst < 0.12, $"{worst}");
    }

    [Fact]
    public void A_surface_is_found_again_in_perspective_with_something_in_front()
    {
        var world = new DrawnWorld(1000, 700, 9, 3);
        var r = new Random(5);
        double worst = 0, sum = 0;
        var watch = new Stopwatch();
        const int tries = 24;
        for (int i = 0; i < tries; i++)
        {
            var first = Plane.Moved(260, 210);
            (double X, double Y)[] corners = { (150, 80), (330, 80), (330, 190), (150, 190) }, to = corners.Select(c => (c.X + (r.NextDouble() - 0.5) * 18 + 6, c.Y + (r.NextDouble() - 0.5) * 18 - 4)).ToArray();
            var moved = Plane.Of(corners, to)!.Value;
            var b = world.Look(moved.Back().Then(first), W, H, 1, 3, i + 90);
            // A dark thing covers about a fifth of it.
            var a = world.Look(first, W, H, 1, 3, i);
            for (int y = 60; y < 150; y++) for (int x = 200 + i; x < 245 + i; x++) for (int c = 0; c < 3; c++) b[(y * W + x) * 4 + c] = (byte)(30 + c * 10);
            watch.Start();
            var match = PlaneMatch.Of(GreyPicture.Of(a, W, H), (x, y) => x is > 150 and < 330 && y is > 80 and < 190)!;
            var found = match.Find(GreyPicture.Of(b, W, H), Plane.Same, PlaneMoves.Tilts);
            watch.Stop();
            double off = Off(found.Plane, moved, 150, 80, 330, 190);
            if (off > 0.2) output.WriteLine($"{i}: off {off:0.0}, like {found.Like:0.00}, kept {found.Kept:0.00}, inside {found.Inside:0.00}, gain {found.Gain:0.00}, lift {found.Lift:0}, left {found.Off:0.0}; moved {string.Join(" ", corners.Zip(to).Select(p => $"({p.Second.Item1 - p.First.Item1:0},{p.Second.Item2 - p.First.Item2:0})"))}");
            worst = Math.Max(worst, off);
            sum += off;
        }
        output.WriteLine($"in perspective: {sum / tries:0.000} pixels off on average at the worst corner, {worst:0.000} at most; {watch.ElapsedMilliseconds / (double)tries:0.0} ms each");
        Assert.True(worst < 0.4, $"{worst}");
    }

    [Fact]
    public void Something_far_away_is_found_by_a_wide_look_and_a_plain_area_is_not_followed()
    {
        var world = new DrawnWorld(1200, 900, 11);
        var moved = Plane.Turned(1.03, 0.04, 120, -60, W / 2.0, H / 2.0);
        var first = Plane.Moved(400, 300);
        var match = PlaneMatch.Of(GreyPicture.Of(world.Look(first, W, H), W, H), (x, y) => x is > 160 and < 320 && y is > 90 and < 200)!;
        var picture = GreyPicture.Of(world.Look(moved.Back().Then(first), W, H), W, H);
        var found = match.Find(picture, Plane.Same, PlaneMoves.Turns, wide: true);
        Assert.True(Off(found.Plane, moved, 160, 90, 320, 200) < 0.3, $"{Off(found.Plane, moved, 160, 90, 320, 200)}");
        var other = GreyPicture.Of(new DrawnWorld(600, 400, 77).Look(Plane.Same, W, H), W, H);
        var nothing = match.Find(other, Plane.Same, PlaneMoves.Turns, wide: true);
        output.WriteLine($"in a picture where it is not: like {nothing.Like:0.00}, kept {nothing.Kept:0.00}; where it is: like {found.Like:0.00}, kept {found.Kept:0.00}");
        Assert.True(nothing.Like * nothing.Kept < 0.6 * found.Like * found.Kept);
        Assert.Null(PlaneMatch.Of(GreyPicture.Of(Enumerable.Repeat((byte)120, W * H * 4).ToArray(), W, H)));
    }
}
