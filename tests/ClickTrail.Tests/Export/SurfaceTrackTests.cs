using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;
using Camera = ClickTrail.Tests.Export.DrawnSign.Camera;

namespace ClickTrail.Tests.Export;

/// <summary>Flat surfaces in filmed clips, followed picture by picture: how far off the corners are, in pixels of a clip 640 wide.</summary>
public sealed class SurfaceTrackTests(ITestOutputHelper output)
{
    private const int W = 640, H = 360;

    private static Task<string> Film(TempDir dir, string name, int count, Func<int, byte[]> picture) => DrawnFilms.SaveAsync(Path.Combine(dir.Path, name), W, H, 30, count, picture);

    private SurfaceWay Way(string film, ElementTrack track, double from, double to)
    {
        return SurfaceTracker.Of(film, WorkedOut.Stamp(film)!, track, from, to, (W, H, to, 30))!;
    }

    private static ElementTrack Marked((double X, double Y)[] corners, double? at = null) => new() { On = "film", At = at, Corners = corners.Select(c => new[] { c.X / W, c.Y / H }).ToList() };

    /// <summary>How far off the surface is where it is seen, in pixels: at the worst of its places that lie in the picture, for the pictures in which it is known.</summary>
    private (double Mean, double Most, int Known) Off(SurfaceWay way, Func<int, (double X, double Y)[]> truth, int count, string what, int first = 0)
    {
        double sum = 0, most = 0;
        int known = 0;
        for (int n = first; n < count; n++)
        {
            if (way.At(n) is SurfaceWay.State.Lost or SurfaceWay.State.Outside) continue;
            var (is_, was) = (way.Corners(n), truth(n));
            double off = Apart(is_, was);
            (sum, most, known) = (sum + off, Math.Max(most, off), known + 1);
        }
        double mean = sum / Math.Max(1, known);
        output.WriteLine($"{what}: its worst place in the picture {mean:0.000} px off on average, {most:0.000} at most; known in {known} of {count - first}; shape {way.Shape:0.000}, held by {way.Held}");
        return (mean, most, known);
    }

    private static readonly (double X, double Y)[] Whole = { (0, 0), (1, 0), (1, 1), (0, 1) };

    /// <summary>How far apart two surfaces are at the worst place that is seen, in pixels.</summary>
    private static double Apart((double X, double Y)[] found, (double X, double Y)[] truth)
    {
        var (a, b) = (Plane.Of(Whole, found.Select(c => (c.X * W + W / 2.0, c.Y * W + H / 2.0)).ToArray())!.Value, Plane.Of(Whole, truth)!.Value);
        double most = 0;
        for (int j = 0; j <= 10; j++)
            for (int i = 0; i <= 10; i++)
                if (b.At(i / 10.0, j / 10.0) is var (x, y) && x is >= 0 and <= W && y is >= 0 and <= H && a.At(i / 10.0, j / 10.0) is var (u, v)) most = Math.Max(most, Math.Sqrt((u - x) * (u - x) + (v - y) * (v - y)));
        return most;
    }

    /// <summary>A person walking and looking round: sideways, nearer, turning, with the tremble of the hand.</summary>
    private static Camera Walk(int i)
    {
        double t = i / 30.0;
        return new(-0.5 + 0.42 * t, 0.06 * Math.Sin(t * 2.2), 0.25 * t, -9 + 7 * t + 0.35 * Math.Sin(t * 19), 1.5 * Math.Sin(t * 1.3) + 0.3 * Math.Sin(t * 23 + 1), 1.2 * Math.Sin(t * 1.7) + 0.2 * Math.Sin(t * 17));
    }

    [Theory]
    [InlineData(0, 0, 0.2, 0.7)]
    [InlineData(28, 0, 0.2, 0.7)]
    [InlineData(-35, 14, 0.2, 0.7)]
    [InlineData(8, 62, 0.25, 1)]   // the floor, seen flat
    public async Task A_surface_is_followed_moved_turned_and_tilted(double turn, double lean, double mean, double most)
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(turn: turn, lean: lean, y: lean > 40 ? 0.5 : 0);
        const int n = 90;
        var film = await Film(dir, "walk.mp4", n, i => sign.Look(Walk(i), W, H, noise: 3, seed: i + 1));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var way = Way(film, Marked(sign.Corners(Walk(0), W, H)), 0, n / 30.0);
        output.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s for {n} pictures");
        var off = Off(way, i => sign.Corners(Walk(i), W, H), n, $"turned {turn}, leaning {lean}");
        Assert.Equal(n, off.Known);
        Assert.InRange(off.Mean, 0, mean);
        Assert.InRange(off.Most, 0, most);
        Assert.InRange(way.Shape, 1.6 * 0.94, 1.6 * 1.06);
    }

    [Fact]
    public async Task Marked_in_the_middle_it_is_followed_back_as_well()
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(turn: 20);
        const int n = 130, mark = 104;
        Camera At(int i) => Walk(i * 2 / 3);
        var film = await Film(dir, "back.mp4", n, i => sign.Look(At(i), W, H, noise: 3, seed: i + 1));
        var way = Way(film, Marked(sign.Corners(At(mark), W, H), mark / 30.0), 0, n / 30.0);
        var off = Off(way, i => sign.Corners(At(i), W, H), n, "from picture 104 to both sides");
        Assert.Equal(n, off.Known);
        Assert.InRange(off.Mean, 0, 0.25);
        Assert.InRange(off.Most, 0, 0.7);
    }

    [Fact]
    public async Task A_hard_shake_grain_and_changing_light_do_not_shake_it_off()
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(turn: 15);
        const int n = 75;
        Camera At(int i)
        {
            double t = i / 30.0;
            return new(0.3 * t, 0, 0, 1.6 * Math.Sin(i * 2.1) + 0.7 * Math.Sin(i * 0.9), 1.3 * Math.Sin(i * 1.7 + 1), 1.0 * Math.Sin(i * 1.3 + 2));
        }
        var film = await Film(dir, "shake.mp4", n, i => sign.Look(At(i), W, H, light: 0.8 + 0.25 * Math.Sin(i / 9.0) + (i % 2 == 0 ? 0.06 : 0), noise: 9, seed: i + 1));
        double far = Enumerable.Range(1, n - 1).Average(i => Math.Abs(sign.Corners(At(i), W, H)[0].X - sign.Corners(At(i - 1), W, H)[0].X));
        var off = Off(Way(film, Marked(sign.Corners(At(0), W, H)), 0, n / 30.0), i => sign.Corners(At(i), W, H), n, $"shaking by {far:0.0} px from picture to picture");
        Assert.Equal(n, off.Known);
        Assert.InRange(off.Mean, 0, 0.3);
        Assert.InRange(off.Most, 0, 0.9);
    }

    [Fact]
    public async Task What_passes_in_front_of_a_part_of_it_does_not_take_it_along()
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(turn: 12);
        const int n = 80;
        var film = await Film(dir, "pass.mp4", n, i => sign.Look(Walk(i), W, H, noise: 3, seed: i + 1, before: DrawnSign.Passing(W, H, -0.2 + i * 0.016, -0.2 + i * 0.016 + 0.16)));
        var off = Off(Way(film, Marked(sign.Corners(Walk(0), W, H)), 0, n / 30.0), i => sign.Corners(Walk(i), W, H), n, "someone passes in front");
        Assert.Equal(n, off.Known);
        Assert.InRange(off.Mean, 0, 0.2);
        Assert.InRange(off.Most, 0, 1);
    }

    [Fact]
    public async Task Covered_it_is_lost_and_found_again()
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(turn: 12);
        const int n = 110;
        // From picture 30 to 65 nothing of it is seen.
        var film = await Film(dir, "covered.mp4", n, i => sign.Look(Walk(i), W, H, noise: 3, seed: i + 1, before: i is >= 30 and < 65 ? DrawnSign.Passing(W, H, 0.05, 0.98) : null));
        var way = Way(film, Marked(sign.Corners(Walk(0), W, H)), 0, n / 30.0);
        var off = Off(way, i => sign.Corners(Walk(i), W, H), n, "covered for a second");
        Assert.All(Enumerable.Range(30, 35), i => Assert.Equal(SurfaceWay.State.Lost, way.At(i)));
        // In the end it leaves the picture on the left.
        Assert.All(Enumerable.Range(66, 30), i => Assert.Equal(SurfaceWay.State.Found, way.At(i)));
        Assert.All(Enumerable.Range(0, 30), i => Assert.Equal(SurfaceWay.State.Found, way.At(i)));
        Assert.InRange(Enumerable.Range(66, 30).Max(i => Apart(way.Corners(i), sign.Corners(Walk(i), W, H))), 0, 0.6);
        Assert.InRange(off.Mean, 0, 1);
        // What lies on it goes away softly, and comes back softly.
        Assert.Equal(1, way.Seen(20));
        Assert.InRange(way.Seen(28), 0.2, 0.5);
        Assert.Equal(0, way.Seen(40));
        Assert.InRange(way.Seen(67), 0.2, 0.7);
    }

    [Fact]
    public async Task It_leaves_the_picture_and_comes_back()
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(turn: 10);
        const int n = 130;
        // The camera turns away, and back again.
        Camera At(int i) => new(0.1, 0, 0, 62 * Math.Sin(Math.PI * i / (n - 1)), 1.5 * Math.Sin(i / 9.0), 0);
        var film = await Film(dir, "away.mp4", n, i => sign.Look(At(i), W, H, noise: 3, seed: i + 1));
        var way = Way(film, Marked(sign.Corners(At(0), W, H)), 0, n / 30.0);
        output.WriteLine(string.Concat(Enumerable.Range(0, n).Select(i => "LFCO"[(int)way.At(i)])));
        Off(way, i => sign.Corners(At(i), W, H), n, "leaves and comes back");
        double Inside(int i) => sign.Corners(At(i), W, H).Count(c => c.X is > 0 and < W) / 4.0;
        for (int i = 0; i < n; i++)
        {
            if (Inside(i) == 1) { Assert.Equal(SurfaceWay.State.Found, way.At(i)); Assert.InRange(Apart(i), 0, 0.8); }
            else if (sign.Corners(At(i), W, H).All(c => c.X < -8)) Assert.Equal(0, way.Seen(i));
            else if (way.Seen(i) > 0) Assert.InRange(Apart(i), 0, 6);   // nearly outside, a little off is not seen
        }
        double Apart(int i) => SurfaceTrackTests.Apart(way.Corners(i), sign.Corners(At(i), W, H));
    }

    [Fact]
    public async Task A_screen_that_is_off_is_held_by_its_rim_and_a_bare_wall_by_what_is_round_it()
    {
        using var dir = new TempDir();
        var screen = new DrawnSign(turn: -22, face: DrawnSign.Off);
        const int n = 75;
        var film = await Film(dir, "screen.mp4", n, i => screen.Look(Walk(i), W, H, noise: 3, seed: i + 1));
        // Marked when all of it is seen: a rim outside the picture could not say anything.
        var way = Way(film, Marked(screen.Corners(Walk(36), W, H), 36 / 30.0), 0, n / 30.0);
        var off = Off(way, i => screen.Corners(Walk(i), W, H), n, "a dark screen");
        Assert.Equal(n, off.Known);
        // While its whole rim is seen it is followed as well as any; with one side outside, how wide it is cannot be seen.
        bool Rim(int i) => screen.Corners(Walk(i), W, H).All(c => c.X is > 4 and < W - 4 && c.Y is > 4 and < H - 4);
        double worst = Enumerable.Range(0, n).Where(Rim).Max(i => Apart(way.Corners(i), screen.Corners(Walk(i), W, H)));
        output.WriteLine($"with its whole rim in the picture ({Enumerable.Range(0, n).Count(Rim)} pictures) {worst:0.000} px at most");
        Assert.InRange(worst, 0, 0.5);
        Assert.InRange(off.Most, 0, 16);
        Assert.InRange(way.Held, 1, 1.2);

        // A plain part in the middle of a painted wall: what is round it in the same plane holds it.
        (double, double, double) Bare(double u, double v) => u is > 0.3 and < 0.7 && v is > 0.3 and < 0.7 ? (188, 180, 166) : ((int)(u * 14) + (int)(v * 9)) % 2 == 0 ? (188, 150, 120) : (140 + 60 * u, 96, 80 + 60 * v);
        var wall = new DrawnSign(width: 3, height: 1.9, turn: 16, face: Bare);
        (double X, double Y)[] Part(int i)
        {
            var c = wall.Corners(Walk(i), W, H);
            var p = Plane.Of(new[] { (0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0) }, c)!.Value;
            return new[] { p.At(0.36, 0.36), p.At(0.64, 0.36), p.At(0.64, 0.64), p.At(0.36, 0.64) };
        }
        film = await Film(dir, "wall.mp4", n, i => wall.Look(Walk(i), W, H, noise: 3, seed: i + 1));
        way = Way(film, Marked(Part(0)), 0, n / 30.0);
        off = Off(way, Part, n, "a bare part of a wall");
        Assert.Equal(n, off.Known);
        Assert.InRange(off.Mean, 0, 0.3);
        Assert.InRange(way.Held, 1.5, 4);
    }

    [Fact]
    public async Task A_box_far_away_is_moved_turned_and_scaled_and_a_cut_ends_it()
    {
        using var dir = new TempDir();
        var sign = new DrawnSign(width: 1.2, height: 0.8);
        const int n = 80, cut = 50;
        Camera At(int i) => new(0, 0, 0.012 * i, 0.06 * i, 0, 0.3 * i);
        var film = await Film(dir, "box.mp4", n, i => i < cut ? sign.Look(At(i), W, H, noise: 3, seed: i + 1) : PaintOutTests.Grainy(DrawnFilms.Sea(W, H, i / 30.0), 3, i));
        var c = sign.Corners(At(0), W, H);
        var way = Way(film, new ElementTrack { On = "film", Box = new[] { c[0].X / W, c[0].Y / H, (c[1].X - c[0].X) / W, (c[2].Y - c[1].Y) / H } }, 0, n / 30.0);
        var off = Off(way, i => sign.Corners(At(i), W, H), cut, "a box");
        Assert.Equal(cut, off.Known);
        // A box is never tilted, though the sign is seen a little from the side.
        Assert.InRange(off.Mean, 0, 1.1);
        Assert.Equal(1.5, way.Shape, 2);
        Assert.All(Enumerable.Range(cut, n - cut), i => Assert.Equal(0, way.Seen(i)));
    }

    [Theory]
    [InlineData(1.6, 0, 0)]
    [InlineData(1.6, 48, 0)]
    [InlineData(0.6, -40, 10)]
    [InlineData(3, 10, 60)]
    public void The_shape_of_a_surface_is_found_from_its_corners(double shape, double turn, double lean)
    {
        var sign = new DrawnSign(width: shape, height: 1, turn: turn, lean: lean, z: 4.5);
        double found = SurfaceTracker.ShapeOf(sign.Corners(new Camera(0.3, 0.1, 0, 4, 2, 5), W, H), W, H);
        output.WriteLine($"{shape} is found as {found:0.000}");
        Assert.InRange(found, shape * 0.96, shape * 1.04);
    }

    [Theory]
    [InlineData("""{ "on": "film", "corners": [[0.2, 0.2], [0.5, 0.2], [0.5, 0.5]] }""", "are the four corners")]
    [InlineData("""{ "on": "film", "corners": [[200, 200], [500, 200], [500, 500], [200, 500]] }""", "in shares of the clip's picture")]
    [InlineData("""{ "on": "film", "corners": [[0.2, 0.2], [0.2, 0.5], [0.5, 0.5], [0.5, 0.2]] }""", "clockwise")]
    [InlineData("""{ "on": "film", "corners": [[0.2, 0.2], [0.5, 0.5], [0.5, 0.2], [0.2, 0.5]] }""", "clockwise")]
    [InlineData("""{ "on": "film", "corners": [[0.2, 0.2], [0.21, 0.2], [0.21, 0.21], [0.2, 0.21]] }""", "too small")]
    [InlineData("""{ "on": "film", "box": [0.2, 0.2, 0.3] }""", "\"box\" is [x, y, width, height]")]
    [InlineData("""{ "on": "film", "box": [0.2, 0.2, 0.3, 0.3], "corners": [[0.2, 0.2], [0.5, 0.2], [0.5, 0.5], [0.2, 0.5]] }""", "not both")]
    [InlineData("""{ "on": "film", "box": [0.9, 0.2, 0.4, 0.3] }""", "outside the picture")]
    [InlineData("""{ "on": "film", "box": [0.2, 0.2, 0.3, 0.3], "size": 0.2 }""", "leave them out")]
    [InlineData("""{ "on": "nothing", "box": [0.2, 0.2, 0.3, 0.3] }""", "no element with a \"clip\"")]
    public void What_is_wrong_with_a_surface_is_said(string track, string said)
    {
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "-", "elements": [ { "id": "film", "type": "image", "clip": "a.mp4", "style": "full" }, { "type": "text", "text": "Open", "track": {{track}} } ] } ] }
            """);
        var problem = Assert.Single(c.Validate(), p => !p.Contains("a.mp4"));
        output.WriteLine(problem);
        Assert.Contains(said, problem);
    }

    [Fact]
    public void What_cannot_lie_on_a_surface_is_said()
    {
        const string track = """ "track": { "on": "film", "box": [0.2, 0.2, 0.3, 0.3] } """;
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "-", "elements": [
              { "id": "film", "type": "image", "clip": "a.mp4", "style": "full" },
              { "id": "sign", "type": "text", "text": "Open", {{track}} },
              { "type": "icon", "icon": "star", "with": "sign" },
              { "type": "bubble", "text": "Hello", {{track}} },
              { "type": "text", "text": "Behind", "behind": true, {{track}} },
              { "id": "a", "type": "image", "clip": "b.mp4", "track": { "on": "b", "box": [0.2, 0.2, 0.3, 0.3] } },
              { "id": "b", "type": "image", "clip": "b.mp4", "track": { "on": "a", "box": [0.2, 0.2, 0.3, 0.3] } } ] } ] }
            """);
        var problems = c.Validate().Where(p => !p.Contains(".mp4")).ToList();
        foreach (var p in problems) output.WriteLine(p);
        Assert.Contains(problems, p => p.Contains("\"with\": \"sign\" lies on a surface"));
        Assert.Contains(problems, p => p.Contains("(bubble): it cannot lie on a surface"));
        Assert.Contains(problems, p => p.Contains("cannot be \"behind\" something"));
        Assert.Equal(2, problems.Count(p => p.Contains("in a circle")));
        Assert.Equal(5, problems.Count);
    }
}
