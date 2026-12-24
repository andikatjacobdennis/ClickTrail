using System.Diagnostics;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Filmed clips put right, from the settings to the pictures. The clips are drawn here: how each was shaken, lit and bent is known.</summary>
public sealed class ClipRepairTests(ITestOutputHelper output)
{
    private static VideoComposition One(string element, string more = "") => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "title": "T", "canvas": { "width": 1280, "height": 720, "fps": 30, "progressBar": false },
          "scenes": [ { "kind": "card", "title": "A", "seconds": 4, "elements": [ {{element}} ] {{more}} } ] }
        """);

    internal static byte[] Pixels(BitmapSource p)
    {
        var px = new byte[p.PixelWidth * p.PixelHeight * 4];
        p.CopyPixels(px, p.PixelWidth * 4, 0);
        return px;
    }

    private static string Named(string file) => file.Replace('\\', '/');

    // ------------------------------------------------------------------ settings

    [Fact]
    public void A_repair_is_known_wherever_a_clip_plays()
    {
        static VideoComposition Of(string more, string scene = "") => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1"{{more}}, "scenes": [ { "kind": "card", "layout": "centered", "title": "SEA"{{scene}} } ] }""");
        var signer = Of(", \"signer\": { \"clip\": \"sign.mp4\", \"repair\": { \"sky\": \"evening.jpg\" } }");
        Assert.Empty(signer.Validate());
        Assert.Equal(new[] { "evening.jpg", "sign.mp4" }, CompositionFiles.Of(signer).Select(f => f.Path).Order());
        var letters = Of("", ", \"titleFill\": { \"clip\": \"waves.mp4\", \"repair\": { \"steady\": true, \"sky\": { \"clip\": \"clouds.mp4\" } } }");
        Assert.Empty(letters.Validate());
        Assert.Equal(new[] { "clouds.mp4", "waves.mp4" }, CompositionFiles.Of(letters).Select(f => f.Path).Order());
        Assert.Contains(Of(", \"signer\": { \"clip\": \"sign.mp4\", \"repair\": { \"crop\": 3 } }").Validate(), p => p.Contains("signer.repair") && p.Contains("crop"));
        Assert.Contains(Of("", ", \"titleFill\": { \"clip\": \"waves.mp4\", \"repair\": { \"clean\": 7 } }").Validate(), p => p.StartsWith("Scene 1", StringComparison.Ordinal) && p.Contains("clean"));
        // A still picture has nothing to steady.
        Assert.Contains(Of("", ", \"titleFill\": { \"image\": \"waves.jpg\", \"repair\": \"steady\" }").Validate(), p => p.Contains("repair"));
    }

    [Fact]
    public void Words_are_enough_and_the_rest_is_said_when_wanted()
    {
        var words = One("""{ "type": "image", "clip": "a.mp4", "repair": "steady clean even" }""").Scenes[0].Elements![0].Repair!;
        Assert.True(words.Steadies && words.Clean!.Usual && words.Even!.Usual && words.Lens is null);
        var stand = One("""{ "type": "image", "clip": "a.mp4", "repair": "stand" }""").Scenes[0].Elements![0].Repair!;
        Assert.True(stand.Steady!.Stand);
        var full = One("""
            { "type": "image", "clip": "a.mp4", "repair": { "steady": 0.8, "crop": 0.1, "clean": true, "lens": 0.2,
              "remove": [[0.4, 0.3, 0.1, 0.2], { "box": [0.1, 0.1, 0.1, 0.1], "at": 2, "follow": false }], "sky": ["#1E3A8A", "#FDBA74"] } }
            """);
        Assert.Empty(full.Validate());
        Assert.Empty(full.Unknown);
        var r = full.Scenes[0].Elements![0].Repair!;
        Assert.Equal(0.8, r.Steady!.Value);
        Assert.Equal(0.2, r.Lens!.Bend);
        Assert.Equal(2, r.Remove!.Count);
        Assert.False(r.Remove[1].Follow);
        Assert.Equal(2, r.Sky!.Colors!.Count);
        // One thing, one place and one file may be written on their own.
        var short_ = One("""{ "type": "image", "clip": "a.mp4", "repair": { "remove": [0.4, 0.3, 0.1, 0.2], "sky": { "image": "s.jpg", "drop": [0.5, 0.9] } } }""").Scenes[0].Elements![0].Repair!;
        Assert.Equal(0.4, Assert.Single(short_.Remove!).Box![0]);
        Assert.Equal(0.9, Assert.Single(short_.Sky!.Drop!)[1]);
        Assert.Equal("s.mp4", One("""{ "type": "image", "clip": "a.mp4", "repair": { "sky": "s.mp4" } }""").Scenes[0].Elements![0].Repair!.Sky!.Clip);
        // Written and read again it says the same.
        foreach (var c in new[] { full, One("""{ "type": "image", "clip": "a.mp4", "repair": "steady clean" }"""), One("""{ "type": "image", "clip": "a.mp4", "repair": { "lens": { "lines": [[[0.1, 0.2], [0.5, 0.17], [0.9, 0.2]]], "at": 1 } } }""") })
        {
            var again = VideoComposition.FromJson(c.ToJson());
            Assert.Equal(c.ToJson(), again.ToJson());
            Assert.Equal(c.Scenes[0].Elements![0].Repair!.Signature, again.Scenes[0].Elements![0].Repair!.Signature);
        }
        Assert.Contains("\"repair\": \"steady clean\"", One("""{ "type": "image", "clip": "a.mp4", "repair": "clean, steady" }""").ToJson());
        Assert.Contains(CompositionFiles.Of(One("""{ "type": "image", "clip": "C:/a.mp4", "repair": { "sky": "C:/s.jpg" } }""")), f => f.What == "the picture of the new sky");
    }

    [Theory]
    [InlineData("""{ "type": "image", "image": "a.png", "repair": "steady" }""", "put right with \"fix\"")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "steady": 3 } }""", "0 (nothing) to 1")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "clean": "stand" } }""", "\"repair.clean\" is true, or a number")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "crop": 0.1 } }""", "write \"steady\": true as well")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "steady": true, "crop": 0.9 } }""", "0.02 to 0.5")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "lens": 2 } }""", "-0.25 (lines bend inwards) to 0.6")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "lens": { "lines": [[[0.1, 0.2], [0.9, 0.2]]] } } }""", "two places say nothing about a bend")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "lens": { "lines": [[[0.1, 0.2], [0.12, 0.2], [0.14, 0.2]]] } } }""", "too short to show a bend")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "remove": [{ "at": 2 }] } }""", "needs a \"box\"")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "remove": [400, 300, 100, 80] } }""", "not in pixels")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "remove": [0.05, 0.05, 0.9, 0.9] } }""", "more than half of the picture")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "remove": [{ "box": [0.1, 0.1, 0.1, 0.1], "follow": false, "also": [{ "at": 2, "box": [0.2, 0.1, 0.1, 0.1] }] }] } }""", "leave out \"follow\": false")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "sky": {} } }""", "needs the new sky")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "sky": ["blue-ish"] } }""", "is not a colour")]
    [InlineData("""{ "type": "image", "clip": "a.mp4", "repair": { "sky": { "image": "a.jpg", "at": 2 } } }""", "goes with \"keep\" or \"drop\"")]
    public void What_is_wrong_is_said_with_what_to_write(string element, string said) =>
        Assert.Contains(One(element).Validate(), p => p.Contains(said, StringComparison.Ordinal) && p.Contains("Scene 1: element 1 (image)", StringComparison.Ordinal));

    [Theory]
    [InlineData("\"shaky\"", "\"steady\", \"stand\", \"clean\" and \"even\"")]
    [InlineData("{ \"stabilise\": true }", "\"stabilise\" is not known")]
    [InlineData("{ \"remove\": [{ \"rect\": [0, 0, 1, 1] }] }", "\"rect\"")]
    [InlineData("{ \"sky\": { \"picture\": \"a.jpg\" } }", "\"picture\" is not known")]
    [InlineData("{ \"steady\": \"very\" }", "true or a number from 0 to 1")]
    public void Names_that_are_not_known_are_said_at_once(string repair, string said)
    {
        var ex = Assert.ThrowsAny<Exception>(() => One($$"""{ "type": "image", "clip": "a.mp4", "repair": {{repair}} }"""));
        Assert.Contains(said, ex.ToString());
    }

    // ------------------------------------------------------------------ light

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Light_that_jumps_is_made_even_and_a_slow_change_stays(bool bands)
    {
        using var dir = new TempDir();
        const int w = 640, h = 360, n = 75;
        var world = new DrawnWorld(1100, 700, 51, 2);
        var random = new Random(8);
        var jumps = Enumerable.Range(0, n).Select(_ => 0.22 * (random.NextDouble() - 0.5)).ToArray();
        // A slow darkening is no flicker: it stays.
        double Slow(int i) => 1 - 0.25 * i / n;
        double Lit(int i, double y) => Slow(i) * (1 + (bands ? 0.11 * Math.Sin(2 * Math.PI * (y / h * 1.5 + i * 0.37)) : jumps[i]));
        var film = await DrawnFilms.SaveAsync(Path.Combine(dir.Path, "lamp.mp4"), w, h, 30, n, i =>
        {
            var px = ClipCleanTests.Street(world, i, w, h, 2);
            for (int y = 0; y < h; y++) for (int o = y * w * 4, e = o + w * 4; o < e; o++) if ((o & 3) != 3) px[o] = (byte)Math.Clamp(px[o] * Lit(i, y + 0.5) * 0.9 + 0.5, 0, 255);
            return px;
        });
        using var clips = new ClipFrames();
        var facts = clips.Facts(film)!.Value;
        var work = clips.Repairs.Of(new ClipRepairer.Shot(film, new ClipRepair { Even = true }, 0, facts.Seconds))!;
        // The light of the ground at the four corners and the middle, before and after, against the slow change alone.
        double Jumps(Func<int, byte[]> picture)
        {
            double sum = 0;
            foreach (var (cx, cy) in new[] { (80, 50), (560, 50), (320, 100), (80, 320), (560, 320) })
            {
                var seen = new double[n];
                for (int i = 0; i < n; i++)
                {
                    var px = picture(i);
                    var truth = ClipCleanTests.Street(world, i, w, h, 0);
                    double a = 0, b = 0;
                    for (int y = cy - 25; y < cy + 25; y++) for (int x = cx - 40; x < cx + 40; x++) { int o = (y * w + x) * 4; a += px[o + 1]; b += truth[o + 1]; }
                    seen[i] = Math.Log(a / b / Slow(i));
                }
                double mean = seen.Average();
                sum += seen.Average(v => (v - mean) * (v - mean));
            }
            return Math.Sqrt(sum / 5);
        }
        double before = Jumps(i => Pixels(clips.Get(film, i, w)!)), after = Jumps(i => Pixels(work.Picture(i, w)!));
        output.WriteLine($"{(bands ? "bands" : "whole picture")}: the light differs by {before:P1} before and {after:P1} after; measured flicker {work.Flicker:P1}");
        Assert.True(before > 0.05 && after < before / 5, $"{before} {after}");
    }

    // ------------------------------------------------------------------ the lens

    [Theory]
    [InlineData(0.22)]
    [InlineData(0.05)]
    [InlineData(-0.12)]
    public async Task A_bent_lens_is_worked_out_from_lines_and_put_right(double bend)
    {
        using var dir = new TempDir();
        const int w = 1280, h = 720;
        var town = new DrawnTown();
        var lens = new Lens(bend);
        var seen = Shift.Of(0.02, -0.01, 0.01, 1);
        var film = await DrawnFilms.SaveAsync(Path.Combine(dir.Path, "wide.mp4"), w, h, 30, 8, i => town.Look(seen, w, h, 1, 4, i, 0.5, lens).Pixels);
        // Two lines an author would name: where the pavement begins, and the side of the first house. Said by eye, a few pixels off.
        double[] Place(double x, double y, double dx, double dy) { var (u, v) = DrawnTown.Seen(seen, x, y, w, h, 0.5, lens); return new[] { (u + dx) / w, (v + dy) / h }; }
        var lines = new List<List<double[]>>
        {
            new() { Place(620, 1011, 2, -4), Place(980, 1011, 0, 3), Place(1330, 1011, 1, 4), Place(1770, 1011, -3, -3) },
            new() { Place(774, 590, -4, 0), Place(774, 800, 3, 0), Place(774, 1000, -2, 2) },
        };
        using var clips = new ClipFrames();
        var work = clips.Repairs.Of(new ClipRepairer.Shot(film, new ClipRepair { Lens = new LensBend { Lines = lines } }, 0, 0.2))!;
        var steady = work.Steady!;
        // How far the lines are from straight, before and after.
        double Bow(Func<double, double, (double X, double Y)> show)
        {
            double worst = 0;
            foreach (var (x0, y0, x1, y1) in new[] { (620.0, 1011.0, 1770.0, 1011.0), (1470, 590, 1470, 1000), (900, 560, 1500, 560) })
            {
                var p = Enumerable.Range(0, 21).Select(k => show(x0 + (x1 - x0) * k / 20, y0 + (y1 - y0) * k / 20)).ToArray();
                double dx = p[^1].X - p[0].X, dy = p[^1].Y - p[0].Y, l = Math.Sqrt(dx * dx + dy * dy);
                worst = Math.Max(worst, p.Max(q => Math.Abs((q.Y - p[0].Y) * dx - (q.X - p[0].X) * dy) / l));
            }
            return worst;
        }
        double before = Bow((x, y) => DrawnTown.Seen(seen, x, y, w, h, 0.5, lens));
        double after = Bow((x, y) => { var (u, v) = DrawnTown.Seen(seen, x, y, w, h, 0.5, lens); var (a, b) = steady.Shown(0, (u - w / 2.0) / w, (v - h / 2.0) / w); return (a * w, b * w); });
        output.WriteLine($"bend {bend}: found {work.Lens.Bend:0.000}; the lines bow by {before:0.0} pixels before, {after:0.0} after; {steady.Cost:P1} cut off, shown {steady.Zoom:0.00} times as large");
        Assert.Equal(bend, work.Lens.Bend, 0.015);
        Assert.True(after < 1.2 && after < before / 3, $"{before} {after}");
        // What is shown is all picture, up to the corners.
        foreach (double x in new[] { -0.5, 0, 0.5 }) foreach (double y in new[] { -0.28125, 0, 0.28125 }) { var (u, v) = steady.Filmed(0, x, y); Assert.True(Math.Abs(u) <= 0.5001 && Math.Abs(v) <= 0.2814); }
        Assert.Equal(bend, new Lens(bend).Bend);
        var (rx, ry) = lens.Straightened(0.31, 0.2, 0.5625);
        var (fx, fy) = lens.Filmed(rx, ry, 0.5625);
        Assert.Equal(0.31, fx, 9);
        Assert.Equal(0.2, fy, 9);
    }

    // ------------------------------------------------------------------ the whole way

    [Fact]
    public async Task A_shaky_grainy_clip_is_put_right_on_the_screen_and_described_the_same()
    {
        using var dir = new TempDir();
        const int w = 1280, h = 720, n = 60;
        var town = new DrawnTown();
        var film = await DrawnFilms.SaveAsync(Path.Combine(dir.Path, "walk.mp4"), w, h, 30, n, i => town.Look(ClipSteadyTests.Shaken(i / 30.0), w, h, 1, 6, i).Pixels);
        var c = One($$"""{ "type": "image", "clip": "{{Named(film)}}", "style": "full", "repair": "stand clean" }""");
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        var watch = Stopwatch.StartNew();
        await r.RenderAsync(0);
        output.WriteLine($"the first picture, with looking at the clip: {watch.ElapsedMilliseconds} ms");
        // From the moment everything has come in.
        await r.RenderAsync(39);
        watch.Restart();
        var shown = new List<byte[]>();
        for (int i = 40; i < 52; i++) shown.Add((await r.RenderAsync(i)).ToArray());
        output.WriteLine($"the next ones: {watch.ElapsedMilliseconds / 12.0:0} ms each");
        foreach (int f in new[] { 20, 45 }) { var both = await r.BothAsync(f); Assert.Equal(both.Described, both.Drawn); }
        // Two pictures after one another are nearly the same now: the camera stands still.
        double apart = ClipCleanTests.Apart(shown[4], shown[5], w, h), raw = ClipCleanTests.Apart(town.Look(ClipSteadyTests.Shaken(44 / 30.0), w, h, 1, 6, 44).Pixels, town.Look(ClipSteadyTests.Shaken(45 / 30.0), w, h, 1, 6, 45).Pixels, w, h);
        output.WriteLine($"from one picture to the next {raw:0.0} differs before, {apart:0.0} after; from the first to the last {ClipCleanTests.Apart(shown[0], shown[^1], w, h):0.0}");
        Assert.True(apart < raw / 4 && ClipCleanTests.Apart(shown[0], shown[^1], w, h) < raw / 4, $"{raw} {apart}");
    }
}
