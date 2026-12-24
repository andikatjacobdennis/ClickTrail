using System.Diagnostics;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Another sky in a filmed clip. How much of every pixel is sky is known here.</summary>
public sealed class NewSkyTests(ITestOutputHelper output)
{
    private const int W = 1280, H = 720;
    private static readonly Lazy<DrawnTown> Fair = new(() => new DrawnTown()), Dull = new(() => new DrawnTown(white: true));

    private static void Keep(string name, byte[] px)
    {
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } folder) new DrawnPictures.Drawn(px, new float[W * H], W, H).Save(Path.Combine(folder, name + ".png"));
    }

    /// <summary>A drawn evening sky: orange below, violet above, with long clouds.</summary>
    private static string Evening(string folder)
    {
        const int w = 1600, h = 700;
        var px = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double k = y / (double)h, c = Math.Clamp((DrawnPictures.Rough(x / 210.0, y / 34.0, 21) - 0.5) * 4, 0, 1) * 0.7;
                double r = 74 + 180 * k, g = 48 + 120 * k * k + 30 * k, b = 108 - 30 * k;
                int o = (y * w + x) * 4;
                (px[o], px[o + 1], px[o + 2], px[o + 3]) = ((byte)(b + (118 - b) * c), (byte)(g + (110 - g) * c), (byte)(r + (232 - r) * c), 255);
            }
        });
        string path = Path.Combine(folder, "evening.png");
        new DrawnPictures.Drawn(px, new float[w * h], w, h).Save(path);
        return path;
    }

    private async Task<(double Same, double Edge, double Wrong, double Missed)> Cut(string name, DrawnTown town, NewSky sky, Func<int, Shift> seen, int[] look, double noise = 4, Action<byte[], float[], int>? draw = null, Action<ClipRepairer.Work, string>? also = null, Func<int, double>? light = null, bool even = false)
    {
        using var dir = new TempDir();
        const int n = 48;
        (byte[] Pixels, float[] Sky) Seen(int i) { var s = town.Look(seen(i), W, H, light?.Invoke(i) ?? 1); draw?.Invoke(s.Pixels, s.Sky, i); return s; }
        var film = await DrawnFilms.SaveAsync(Path.Combine(dir.Path, "roofs.mp4"), W, H, 30, n, i => PaintOutTests.Grainy(Seen(i).Pixels, noise, i + 1));
        if (sky.Image == "evening") sky.Image = Evening(dir.Path);
        using var clips = new ClipFrames();
        var work = clips.Repairs.Of(new ClipRepairer.Shot(film, new ClipRepair { Sky = sky, Even = even ? new(1) : null }, 0, n / 30.0))!;
        var watch = Stopwatch.StartNew();
        var found = work.Sky!;
        double first = watch.Elapsed.TotalMilliseconds, both = 0, either = 0, edge = 0, edges = 0, wrong = 0, rest = 0, missed = 0, open = 0, time = 0;
        foreach (int i in look)
        {
            byte[] Shown()
            {
                var px = ClipRepairTests.Pixels(clips.Get(film, i, W)!);
                if (work.Evened(i, H, calm: false) is { } rows) for (int o = 0; o < px.Length; o++) if (o % 4 < 3) px[o] = (byte)Math.Min(255, px[o] * rows[o / (W * 4) * 3 + o % 4] + 0.5f);
                return px;
            }
            var px = Shown();
            Keep($"{name}-{i:00}-a", px);
            var share = new float[W * H];
            found.Paint(px, W, H, i, W, share);
            watch.Restart();
            found.Paint(Shown(), W, H, i, W);
            time += watch.Elapsed.TotalMilliseconds;
            Keep($"{name}-{i:00}-b", px);
            var truth = Seen(i).Sky;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int o = y * W + x;
                    float a = share[o], t = truth[o];
                    if (a > 0.5f && t > 0.5f) both++;
                    if (a > 0.5f || t > 0.5f) either++;
                    if (t < 0.01f) { rest++; if (a > 0.5f) wrong++; }
                    if (t > 0.99f) { open++; if (a < 0.5f) missed++; }
                    if (x is > 3 and < W - 4 && y is > 3 and < H - 4 && (Math.Abs(truth[o - 3] - truth[o + 3]) > 0.5f || Math.Abs(truth[o - 3 * W] - truth[o + 3 * W]) > 0.5f)) { edges++; edge += Math.Abs(a - t); }
                }
        }
        var m = found.Learned;
        output.WriteLine($"{name}: the same in {both / either:0.0000}; {edge / edges:0.000} off along the edges; {wrong / rest:P2} of the rest taken for sky, {missed / open:P2} of the sky missed; sky {m.Part:P0} of the picture, colours alike {m.Alike:0.00}, {m.Grown:P1} not at first; light jumps by {work.Flicker:P1}; learned in {first:0} ms, then {time / look.Length:0} ms a picture");
        also?.Invoke(work, film);
        return (both / either, edge / edges, wrong / rest, missed / open);
    }

    [Fact]
    public async Task A_fair_sky_with_clouds_is_cut_along_roofs_and_leaves()
    {
        var r = await Cut("fair", Fair.Value, new NewSky { Image = "evening" }, i => ClipSteadyTests.Shaken(i / 30.0, 0.8), new[] { 3, 24, 44 });
        Assert.True(r.Same > 0.98 && r.Edge < 0.12 && r.Wrong < 0.002 && r.Missed < 0.01, $"{r}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Where_the_light_jumps_a_pale_wall_is_not_taken_for_sky(bool even)
    {
        // In a darker picture the sky has the colours that the pale blue house has in a lighter one.
        var r = await Cut(even ? "jumps, made even" : "jumps, left so", Fair.Value, new NewSky { Image = "evening" }, i => ClipSteadyTests.Shaken(i / 30.0, 0.8), new[] { 3, 24, 44 }, light: i => 1 + 0.13 * Math.Sin(i * 2.4) + 0.05 * Math.Cos(i * 1.1), even: even);
        Assert.True(r.Same > 0.98 && r.Edge < 0.13 && r.Wrong < 0.002 && r.Missed < 0.012, $"{r}");
    }

    [Fact]
    public async Task A_dull_white_sky_is_told_from_white_window_frames()
    {
        Shift Seen(int i) => Shift.Of(0.05 - 0.002 * i, 0.01, 0, 1);
        var r = await Cut("dull", Dull.Value, new NewSky { Colors = new() { "#1E3A8A", "#7C9BD6", "#FDBA74" } }, Seen, new[] { 3, 24, 44 });
        Assert.True(r.Same > 0.98 && r.Edge < 0.10 && r.Wrong < 0.002 && r.Missed < 0.01, $"{r}");
        // A strip between two houses that a tree hides from the open sky is not found by itself, but when it is pointed at.
        var (x, y) = DrawnTown.Seen(Seen(24), 1126.5, 765, W, H);
        var told = await Cut("told", Dull.Value, new NewSky { Colors = new() { "#1E3A8A", "#7C9BD6", "#FDBA74" }, Keep = new() { new[] { x / W, y / H } }, At = 24 / 30.0 }, Seen, new[] { 3, 24, 44 });
        Assert.True(told.Missed < r.Missed && told.Same > r.Same, $"{told}");
    }

    [Fact]
    public async Task What_passes_in_front_of_the_sky_stays_in_front_of_it()
    {
        // A balloon rises before the sky.
        (double X, double Y) At(int i) => (0.55 * W + i, 0.30 * H - 2.4 * i);
        var r = await Cut("balloon", Fair.Value, new NewSky { Image = "evening", Light = 0.8 }, i => Shift.Of(0.01, 0.012, 0, 1), new[] { 4, 24, 44 }, 4, (px, sky, i) =>
        {
            var (cx, cy) = At(i);
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
            {
                double d = Math.Sqrt((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy)), a = Math.Clamp(34.5 - d, 0, 1);
                if (a <= 0) continue;
                int o = (y * W + x) * 4;
                (px[o], px[o + 1], px[o + 2]) = ((byte)(px[o] + (40 - px[o]) * a), (byte)(px[o + 1] + (50 - px[o + 1]) * a), (byte)(px[o + 2] + (214 - px[o + 2]) * a));
                sky[y * W + x] *= (float)(1 - a);
            }
        });
        Assert.True(r.Same > 0.97 && r.Wrong < 0.01, $"{r}");
    }

    [Fact]
    public async Task The_new_sky_turns_with_the_camera_and_the_rest_takes_on_its_light()
    {
        Shift Seen(int i) => Shift.Of(0.06 - 0.003 * i, 0.01 * Math.Sin(i * 0.2), 0, 1);
        await Cut("turn", Fair.Value, new NewSky { Image = "evening", Light = 1 }, Seen, new[] { 4, 40 }, 3, null, (work, film) =>
        {
            using var clips = new ClipFrames();
            byte[] Made(int i) { var px = ClipRepairTests.Pixels(clips.Get(film, i, W)!); work.Sky!.Paint(px, W, H, i, W); return px; }
            var (a, b) = (Made(4), Made(40));
            // The same place high up in the new sky, in the first and in a later picture.
            var to = Seen(4).Back().Then(Seen(40));
            double off = 0, moved = 0;
            int n = 0;
            for (int y = 20; y < 120; y += 5)
                for (int x = 560; x < 900; x += 5)
                {
                    var (u, v) = to.At((x + 0.5) / W - 0.5, (y + 0.5 - H / 2.0) / W);
                    int q = ((int)(v * W + H / 2.0) * W + (int)((u + 0.5) * W)) * 4, p = (y * W + x) * 4;
                    off += Math.Abs(a[p] - b[q]) + Math.Abs(a[p + 1] - b[q + 1]) + Math.Abs(a[p + 2] - b[q + 2]);
                    moved += Math.Abs(a[p] - b[p]) + Math.Abs(a[p + 1] - b[p + 1]) + Math.Abs(a[p + 2] - b[p + 2]);
                    n += 3;
                }
            // A pale house: before it was even in red and blue, now it is warm.
            double Warm(byte[] px) { double r = 0, bl = 0; for (int y = 430; y < 500; y++) for (int x = 60; x < 130; x++) { int o = (y * W + x) * 4; r += px[o + 2]; bl += px[o]; } return r / bl; }
            double was = Warm(ClipRepairTests.Pixels(clips.Get(film, 4, W)!)), now = Warm(a);
            output.WriteLine($"a place of the new sky differs by {off / n:0.0} where the camera has turned to, by {moved / n:0.0} where it was; red to blue {was:0.00} before, {now:0.00} in the evening light");
            Assert.True(off / n < 2 && moved / n > 2 * off / n, $"{off / n} {moved / n}");
            Assert.True(now > was * 1.15, $"{was} {now}");
        });
    }
}
