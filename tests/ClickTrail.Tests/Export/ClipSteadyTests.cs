using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>A shaky shot made steady, and lines that a lens bent made straight. The clips are drawn here, so each picture's true place is known.</summary>
public sealed class ClipSteadyTests(ITestOutputHelper output)
{
    /// <summary>How a hand shakes: a slow sway, a tremble, and a step now and then (in widths, and radians).</summary>
    internal static Shift Shaken(double t, double much = 1, double pan = 0)
    {
        double W(double f, double p) => Math.Sin(2 * Math.PI * (f * t + p));
        double x = 0.006 * W(1.3, 0.1) + 0.004 * W(3.1, 0.7) + 0.0022 * W(7.3, 0.35), y = 0.005 * W(1.7, 0.55) + 0.004 * W(2.6, 0.2) + 0.003 * W(6.1, 0.9);
        double turn = 0.007 * W(1.1, 0.4) + 0.004 * W(3.7, 0.15), grow = 0.006 * W(0.9, 0.3);
        return Shift.Of(x * much - pan * t, y * much, turn * much, 1 + grow * much);
    }

    /// <summary>How much something trembles: how far each value is from the middle of its neighbours, as a spread.</summary>
    private static double Tremble(IReadOnlyList<(double X, double Y)> way)
    {
        double sum = 0;
        int n = 0;
        for (int i = 2; i < way.Count - 2; i++)
        {
            double x = way[i].X - (way[i - 2].X + way[i - 1].X + way[i + 1].X + way[i + 2].X) / 4, y = way[i].Y - (way[i - 2].Y + way[i - 1].Y + way[i + 1].Y + way[i + 2].Y) / 4;
            sum += x * x + y * y;
            n++;
        }
        return Math.Sqrt(sum / n);
    }

    [Fact]
    public void Pixels_between_pixels_are_the_same_on_every_processor_and_a_place_of_its_own_stays()
    {
        const int w = 97, h = 61;
        var px = new byte[w * h * 4];
        new Random(4).NextBytes(px);
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        byte[] Made(double dx, double turn) => ClipPixels.Placed(px, w, h, w, h, (y, us, vs) => { for (int x = 0; x < w; x++) (us[x], vs[x]) = (x + 0.5 + dx + turn * y, y + 0.5 - turn * x + dx / 3); });
        Assert.Equal(px, Made(0, 0));
        var quick = Made(0.37, 0.05);
        try { ClipPixels.Plain = true; Assert.Equal(Made(0.37, 0.05), quick); }
        finally { ClipPixels.Plain = false; }
    }

    [Theory]
    [InlineData(0.0, 1.0)]
    [InlineData(0.09, 1.0)]
    [InlineData(0.0, 0.0)]
    public async Task A_shaky_shot_becomes_steady_and_a_pan_stays_a_pan(double pan, double much)
    {
        const int w = 960, h = 540, n = 120;
        const double rate = 30;
        using var dir = new TempDir();
        var world = new DrawnWorld(2000, 1100, 21, 2);
        // From the world (its middle at the camera's middle) to each picture.
        var truth = Enumerable.Range(0, n).Select(i => Shaken(i / rate, much, pan)).ToArray();
        var film = await DrawnFilms.SaveAsync(Path.Combine(dir.Path, "shaky.mp4"), w, h, (int)rate, n, i =>
        {
            var back = truth[i].In(w, h).Back();
            return world.Look((x, y) => { var (u, v) = back.At(x, y); return (u + 400, v + 250); }, w, h, 1, 2.5, i);
        });
        var moves = ClipMoves.Look(film, 0, n - 1);
        Assert.Equal(n, moves.Count);
        Assert.DoesNotContain(true, moves.Cut);
        double worst = 0;
        for (int i = 0; i < n; i++)
        {
            Shift real = truth[0].Back().Then(truth[i]), found = moves.To[i];
            foreach (var (x, y) in new[] { (0.0, 0.0), (-0.5, -0.28), (0.5, 0.28) })
            {
                var (a, b) = (real.At(x, y), found.At(x, y));
                worst = Math.Max(worst, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) * w);
            }
        }
        var steady = ClipSteady.Of(moves, rate, h / (double)w, 0.5, false, 0.2, default);
        // Where a few places of the world are on the screen, before and after.
        double before = 0, after = 0;
        foreach (var (x, y) in new[] { (0.0, 0.0), (-0.3, -0.15), (0.3, 0.2) })
        {
            before = Math.Max(before, Tremble(truth.Select(s => s.At(x, y)).Select(p => (p.X * w, p.Y * w)).ToList()));
            after = Math.Max(after, Tremble(Enumerable.Range(0, n).Select(i => { var p = truth[i].At(x, y); return steady.Shown(i, p.X, p.Y); }).Select(p => (p.X * w, p.Y * w)).ToList()));
        }
        output.WriteLine($"pan {pan}: movement found to {worst:0.00} pixels of {w}; tremble {before:0.00} before, {after:0.00} after; {steady.Cost:P1} cut off, shown {steady.Zoom:0.000} times as large");
        Assert.True(worst < 1.2, $"{worst}");
        if (much == 0) { Assert.True(after < 0.03 && steady.Cost < 0.01, $"{after} {steady.Cost}"); return; }
        Assert.True(before > 1.2 && after < before / 12, $"{before} {after}");
        Assert.True(steady.Cost < 0.1);
        // No edge ever comes into view.
        for (int i = 0; i < n; i++)
            foreach (var (x, y) in new[] { (-0.5, -0.28125), (0.5, -0.28125), (0.5, 0.28125), (-0.5, 0.28125) })
            {
                var (u, v) = steady.Filmed(i, x, y);
                Assert.True(Math.Abs(u) <= 0.5001 && Math.Abs(v) <= 0.2814, $"{i}: {u} {v}");
            }
        if (pan > 0)
        {
            // It still goes from one side to the other, at the same speed.
            double moved = steady.Shown(10, truth[10].X, truth[10].Y).X - steady.Shown(n - 11, truth[n - 11].X, truth[n - 11].Y).X;
            Assert.Equal(pan * (n - 21) / rate, moved / steady.Zoom, 2);
        }
    }
}
