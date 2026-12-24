using System.Diagnostics;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Grain taken out of a clip by comparing its pictures. The same pictures are drawn without grain, so what is left can be measured.</summary>
public sealed class ClipCleanTests(ITestOutputHelper output)
{
    /// <summary>How far two pictures are apart, as a spread in steps of 255; only where <paramref name="inside"/> says so.</summary>
    internal static double Apart(byte[] a, byte[] b, int w, int h, Func<int, int, bool>? inside = null)
    {
        double sum = 0;
        long n = 0;
        for (int y = 4; y < h - 4; y++)
            for (int x = 4; x < w - 4; x++)
            {
                if (inside?.Invoke(x, y) == false) continue;
                int o = (y * w + x) * 4;
                for (int c = 0; c < 3; c++) { double d = a[o + c] - b[o + c]; sum += d * d; n++; }
            }
        return Math.Sqrt(sum / Math.Max(1, n));
    }

    /// <summary>A street seen by a hand-held camera, a striped ball crossing it.</summary>
    internal static byte[] Street(DrawnWorld world, int i, int w, int h, double noise, double light = 1, bool ball = true)
    {
        var back = ClipSteadyTests.Shaken(i / 30.0).In(w, h).Back();
        var px = world.Look((x, y) => { var (u, v) = back.At(x, y); return (u + 200, v + 150); }, w, h, light, 0, i);
        if (ball)
        {
            var (bx, by, r) = Ball(i, w, h);
            for (int y = (int)(by - r - 2); y < by + r + 2; y++)
                for (int x = (int)(bx - r - 2); x < bx + r + 2; x++)
                {
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    double d = Math.Sqrt((x + 0.5 - bx) * (x + 0.5 - bx) + (y + 0.5 - by) * (y + 0.5 - by)), k = Math.Clamp(r - d + 0.5, 0, 1);
                    double stripe = Math.Clamp(0.5 + 3 * Math.Sin((x + 0.5 - bx + (y + 0.5 - by) * 0.6) * 0.42), 0, 1);
                    int o = (y * w + x) * 4;
                    (double B, double G, double R) c = (40 + 190 * stripe, 60 + 170 * stripe, 220);
                    px[o] = (byte)(px[o] * (1 - k) + c.B * light * k + 0.5); px[o + 1] = (byte)(px[o + 1] * (1 - k) + c.G * light * k + 0.5); px[o + 2] = (byte)(px[o + 2] * (1 - k) + Math.Min(255, c.R * light) * k + 0.5);
                }
        }
        if (noise > 0)
            Parallel.For(0, h, y =>
            {
                var r = new Random(i * 7919 + y);
                for (int o = y * w * 4, e = o + w * 4; o < e; o++)
                    if ((o & 3) != 3) px[o] = (byte)Math.Clamp(px[o] + noise * Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()) + 0.5, 0, 255);
            });
        return px;
    }

    internal static (double X, double Y, double R) Ball(int i, int w, int h) => (w * (0.2 + 0.011 * i), h * (0.55 + 0.08 * Math.Sin(i * 0.3)), h * 0.11);

    [Theory]
    [InlineData(4.0)]
    [InlineData(9.0)]
    [InlineData(18.0)]
    public void Grain_goes_and_what_moves_stays_sharp(double noise)
    {
        const int w = 960, h = 540;
        var world = new DrawnWorld(1500, 900, 33, 2);
        const int at = 20;
        var clean = Street(world, at, w, h, 0);
        var grainy = Enumerable.Range(at - 4, 9).ToDictionary(i => i, i => Street(world, i, w, h, noise));
        Shift Between(int a, int b) => ClipSteadyTests.Shaken(a / 30.0).Back().Then(ClipSteadyTests.Shaken(b / 30.0));
        var grain = ClipClean.Grain.Of(new[] { at - 4, at, at + 3 }.Select(i => ClipClean.Measure(grainy[i], grainy[i + 1], w, h, Between(i, i + 1))));
        var (bx, by, r) = Ball(at, w, h);
        bool OnBall(int x, int y) => (x - bx) * (x - bx) + (y - by) * (y - by) < (r - 3) * (r - 3);
        bool Rim(int x, int y) => Math.Abs(Math.Sqrt((x - bx) * (x - bx) + (y - by) * (y - by)) - r) < 4;
        double before = Apart(grainy[at], clean, w, h), last = before;
        var frames = grainy.ToDictionary(p => p.Key, p => new ClipClean.Frame(p.Value, w, h));
        output.WriteLine($"grain {noise}: measured {grain.Middle:0.0}; off by {before:0.00} before (ball {Apart(grainy[at], clean, w, h, OnBall):0.00})");
        foreach (var (strength, reach) in new[] { (0.25, 1), (0.5, 2), (1.0, 4) })
        {
            var near = Enumerable.Range(-reach, 2 * reach + 1).Where(d => d != 0).Select(d => new ClipClean.Neighbour(frames[at + d], Between(at, at + d), null)).ToList();
            ClipClean.Clean(frames[at], near, grain, strength);
            var watch = Stopwatch.StartNew();
            var made = ClipClean.Clean(frames[at], near, grain, strength);
            double after = Apart(made, clean, w, h), ball = Apart(made, clean, w, h, OnBall), rim = Apart(made, clean, w, h, Rim);
            output.WriteLine($"  {near.Count} neighbours: {after:0.00} (ball {ball:0.00}, its rim {rim:0.00}), {watch.ElapsedMilliseconds} ms");
            Assert.True(after < last * 0.95, $"{after} {last}");
            Assert.True(ball < Apart(grainy[at], clean, w, h, OnBall), "the ball is worse than before");
            Assert.True(rim < Apart(grainy[at], clean, w, h, Rim) * 1.05, "its rim is smeared");
            last = after;
        }
        Assert.InRange(grain.Middle, noise * 0.75, noise * 1.25);
        Assert.True(last < before * 0.45, $"{before} {last}");
    }

    [Fact]
    public void A_clip_without_grain_stays_as_it_is()
    {
        const int w = 640, h = 360;
        var world = new DrawnWorld(1500, 900, 34, 2);
        var film = Enumerable.Range(18, 5).ToDictionary(i => i, i => Street(world, i, w, h, 0));
        Shift Between(int a, int b) => ClipSteadyTests.Shaken(a / 30.0).Back().Then(ClipSteadyTests.Shaken(b / 30.0));
        var grain = ClipClean.Measure(film[20], film[21], w, h, Between(20, 21));
        var made = ClipClean.Clean(new ClipClean.Frame(film[20], w, h), new[] { 18, 19, 21, 22 }.Select(i => new ClipClean.Neighbour(new ClipClean.Frame(film[i], w, h), Between(20, i), null)).ToList(), grain, 0.5);
        output.WriteLine($"grain measured {grain.Middle:0.00}; changed by {Apart(made, film[20], w, h):0.00}");
        Assert.True(Apart(made, film[20], w, h) < 1);
    }

    [Fact]
    public void Pictures_that_are_darker_or_lighter_still_help_and_every_processor_gives_the_same()
    {
        // A size that is no multiple of the squares, so that the edges are done as well.
        const int w = 499, h = 281, at = 20;
        var world = new DrawnWorld(1500, 900, 35, 2);
        var clean = Street(world, at, w, h, 0);
        double Light(int i) => i == at ? 1 : 1 + 0.12 * Math.Sin(i * 2.1);
        var frames = Enumerable.Range(at - 2, 5).ToDictionary(i => i, i => new ClipClean.Frame(Street(world, i, w, h, 8, Light(i)), w, h));
        Shift Between(int a, int b) => ClipSteadyTests.Shaken(a / 30.0).Back().Then(ClipSteadyTests.Shaken(b / 30.0));
        var grain = new ClipClean.Grain(Enumerable.Repeat(8f, 8).ToArray());
        byte[] Made(bool told) => ClipClean.Clean(frames[at], frames.Keys.Where(i => i != at).Select(i => new ClipClean.Neighbour(frames[i], Between(at, i),
            told ? Enumerable.Repeat((float)(1 / Light(i)), h * 3).ToArray() : null)).ToList(), grain, 0.5);
        var made = Made(true);
        double before = Apart(frames[at].Pixels, clean, w, h), after = Apart(made, clean, w, h), untold = Apart(Made(false), clean, w, h);
        output.WriteLine($"{before:0.00} before; {after:0.00} when the light of each is known, {untold:0.00} when not");
        Assert.True(after < before * 0.52 && after < untold, $"{before} {after} {untold}");
        try
        {
            // Without the processor's wide instructions.
            ClipClean.Plain = true;
            foreach (var f in frames.Values) Assert.Equal(new ClipClean.Frame(f.Pixels, w, h).Light, f.Light);
            Assert.Equal(Made(true), made);
        }
        finally { ClipClean.Plain = false; }
    }
}