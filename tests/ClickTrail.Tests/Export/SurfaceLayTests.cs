using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;
using Camera = ClickTrail.Tests.Export.DrawnSign.Camera;

namespace ClickTrail.Tests.Export;

/// <summary>What lies on a surface in a clip, in the finished picture: on its corners, in every way the clip can be shown.</summary>
public sealed class SurfaceLayTests(ITestOutputHelper output)
{
    private const int W = 640, H = 360, N = 60;

    /// <summary>A green sign with a light rim: what lies on it has to cover the green, and nothing else.</summary>
    private static (double, double, double) Green(double u, double v) => Math.Min(Math.Min(u, 1 - u), Math.Min(v, 1 - v)) < 0.05 ? (235, 235, 230) : (0, 190, 60);
    private static readonly DrawnSign Sign = new(turn: 24, face: Green);
    private static Camera Walk(int i) => new(-0.35 + 0.012 * i, 0.05 * Math.Sin(i / 14.0), 0.008 * i, -6 + 0.2 * i, Math.Sin(i / 20.0), 1.2 * Math.Sin(i / 17.0));

    private static async Task<string> FilmAsync(TempDir dir, string name = "street.mp4", Func<int, Camera>? camera = null, DrawnSign? sign = null) =>
        await DrawnFilms.SaveAsync(Path.Combine(dir.Path, name), W, H, 30, N, i => (sign ?? Sign).Look((camera ?? Walk)(i), W, H, noise: 2, seed: i + 1));

    private static CompositionRenderer Renderer(string film, string elements, string scene = "", string clip = "\"style\": \"full\"", string canvas = "\"background\": \"#202632\", \"progressBar\": false")
    {
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "canvas": { "width": 640, "height": 360, "fps": 30, {{canvas}} }, "scenes": [ { "kind": "card", "title": "-", "seconds": 2{{scene}}, "elements": [
              { "id": "film", "type": "image", "clip": "{{film.Replace('\\', '/')}}", "enter": { "kind": "none" }, {{clip}} }{{elements}} ] } ] }
            """);
        Assert.Empty(c.Validate());
        return new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
    }

    private static string Lies(string corners, string more = "\"type\": \"shape\", \"fill\": \"#FF00C8\"", string track = "") => $$""", { {{more}}, "enter": { "kind": "none" }, "track": { "on": "film", "corners": {{corners}}{{track}} } }""";

    /// <summary>How many pixels are green, and how many have the colour of what lies on it.</summary>
    private static (int Green, int Laid) Count(byte[] px)
    {
        int green = 0, laid = 0;
        for (int o = 0; o < px.Length; o += 4)
        {
            if (px[o + 1] > 150 && px[o + 2] < 60 && px[o] < 110) green++;
            else if (px[o + 2] > 190 && px[o + 1] < 90 && px[o] > 140) laid++;
        }
        return (green, laid);
    }

    [Fact]
    public async Task What_lies_on_a_surface_covers_it_to_its_edges()
    {
        using var dir = new TempDir();
        var film = await FilmAsync(dir);
        using var renderer = Renderer(film, Lies(Sign.Marked(Walk(0))));
        double sum = 0, most = 0;
        for (int i = 0; i < N; i += 4)
        {
            var px = await renderer.RenderAsync(i);
            // Against the true corners: what is covered and should not be, or the other way round, for each pixel of the edge.
            var corners = Sign.Corners(Walk(i), W, H);
            var whole = PerspectiveWarp.Into(Enumerable.Repeat((byte)255, 64 * 64 * 4).ToArray(), 64, 64, corners, W, H);
            double off = 0, edge = 0;
            for (int o = 0; o < px.Length; o += 4) off += Math.Abs(whole[o + 3] / 255.0 - (px[o + 2] > 190 && px[o + 1] < 90 && px[o] > 140 ? 1 : 0)) is var d && d > 0.5 ? 1 : 0;
            for (int k = 0; k < 4; k++) edge += Math.Sqrt(Math.Pow(corners[k].X - corners[(k + 1) % 4].X, 2) + Math.Pow(corners[k].Y - corners[(k + 1) % 4].Y, 2));
            (sum, most) = (sum + off / edge, Math.Max(most, off / edge));
            Assert.InRange(Count(px).Green, 0, 3);
        }
        output.WriteLine($"its edge is {sum / 15:0.000} px off on average, {most:0.000} at most");
        Assert.InRange(sum / 15, 0, 0.35);
    }

    [Theory]
    [InlineData("\"style\": \"full\"", "")]
    [InlineData("\"width\": 0.6, \"x\": 0.4, \"y\": 0.55", "")]
    [InlineData("\"width\": 0.7, \"frame\": \"browser\", \"title\": \"A street\"", "")]
    [InlineData("\"width\": 0.5, \"height\": 0.8, \"rotation\": 12", "")]
    [InlineData("\"width\": 0.7, \"tilt\": 28", "")]
    [InlineData("\"style\": \"full\"", ", \"camera\": { \"moves\": [ { \"at\": 0, \"seconds\": 1.5, \"x\": 0.55, \"y\": 0.45, \"scale\": 1.6 } ] }")]
    [InlineData("\"style\": \"full\", \"play\": { \"play\": \"reverse\" }", "")]
    [InlineData("\"style\": \"full\", \"play\": { \"speed\": 0.4, \"from\": 0.4 }", "")]
    [InlineData("\"style\": \"full\", \"play\": { \"play\": \"loop\", \"from\": 0.5, \"to\": 1.1 }", "")]
    [InlineData("\"style\": \"full\", \"repair\": \"steady\"", "")]
    [InlineData("\"style\": \"full\", \"repair\": \"stand clean\"", "")]
    public async Task It_stays_on_it_however_the_clip_is_shown(string clip, string scene)
    {
        using var dir = new TempDir();
        bool shaken = clip.Contains("repair");
        Camera At(int i) => shaken ? new(0, 0, 0, 0.8 * Math.Sin(i * 1.7), 0.7 * Math.Sin(i * 2.3 + 1), 0.6 * Math.Sin(i * 1.1)) : Walk(i);
        var film = await FilmAsync(dir, camera: At);
        // Marked in a picture that is played, wherever it starts.
        const int mark = 24;
        using var bare = Renderer(film, "", scene, clip);
        using var with = Renderer(film, Lies(Sign.Marked(At(mark)), track: $", \"at\": {FormattableString.Invariant($"{mark / 30.0:0.0###}")}"), scene, clip);
        foreach (int i in new[] { 3, 17, 31, 44, 58 })
        {
            var (before, _) = Count(await bare.RenderAsync(i));
            var (green, laid) = Count(await with.RenderAsync(i));
            output.WriteLine($"picture {i}: {before} green before, {green} left, {laid} covered");
            Assert.True(before > 1500);
            Assert.InRange(green, 0, before * 0.012);
            // The rim is covered too: 5 % on each side.
            Assert.InRange(laid / (double)before, 1.1, 1.32);
            var (described, drawn) = await with.BothAsync(i);
            Assert.Equal(described, drawn);
        }
    }

    [Fact]
    public async Task Every_kind_of_thing_can_lie_on_a_surface()
    {
        using var dir = new TempDir();
        var film = await FilmAsync(dir);
        string marked = Sign.Marked(Walk(0)), picture = Path.Combine(dir.Path, "p.png").Replace('\\', '/');
        DrawnPictures.Hiker(320, 200).Save(picture);
        foreach (var thing in new[]
        {
            "\"type\": \"text\", \"text\": \"Open\"", "\"type\": \"text\", \"text\": \"Open all day, also on Sunday\", \"style\": \"panel\"", $"\"type\": \"image\", \"image\": \"{picture}\"", "\"type\": \"shape\", \"shape\": \"circled\"",
            "\"type\": \"shape\", \"shape\": \"arrow\", \"x\": 0.2, \"y\": 0.5, \"toX\": 0.8, \"toY\": 0.5", "\"type\": \"icon\", \"icon\": \"star\"", "\"type\": \"badge\", \"text\": \"7\"", "\"type\": \"chips\", \"items\": [\"one\", \"two\"]",
            "\"type\": \"panel\", \"text\": \"Open\"", "\"type\": \"counter\", \"value\": 1250", "\"type\": \"timer\", \"seconds\": 90", "\"type\": \"meter\", \"value\": 0.7", $"\"type\": \"compare\", \"image\": \"{picture}\", \"image2\": \"{picture}\"",
            "\"type\": \"sticker\", \"text\": \"⭐\"", $"\"type\": \"logo\", \"image\": \"{picture}\"", "\"type\": \"text\", \"text\": \"Painted\", \"blend\": \"multiply\", \"color\": \"#103050\"",
        })
        {
            using var bare = Renderer(film, "");
            using var with = Renderer(film, Lies(marked, thing));
            foreach (int i in new[] { 20, 50 })
            {
                var (before, after) = (await bare.RenderAsync(i), await with.RenderAsync(i));
                var corners = Sign.Corners(Walk(i), W, H);
                var whole = PerspectiveWarp.Into(Enumerable.Repeat((byte)255, 64 * 64 * 4).ToArray(), 64, 64, corners, W, H);
                int inside = 0, changed = 0, beside = 0;
                for (int o = 0; o < before.Length; o += 4)
                {
                    bool other = Math.Abs(before[o] - after[o]) + Math.Abs(before[o + 1] - after[o + 1]) + Math.Abs(before[o + 2] - after[o + 2]) > 30;
                    if (whole[o + 3] > 0) { inside++; if (other) changed++; } else if (other) beside++;
                }
                output.WriteLine($"{thing}: {changed * 100 / inside}% of the surface, {beside} pixels beside it");
                Assert.True(changed > inside * (thing.Contains("arrow") ? 0.01 : 0.03), thing);
                // The ring round a logo that appears goes past the surface, in its plane.
                if (!thing.Contains("logo")) Assert.InRange(beside, 0, 40);
                var (described, drawn) = await with.BothAsync(i);
                Assert.Equal(described, drawn);
            }
        }
    }

    [Fact]
    public async Task Text_is_as_large_as_fits_and_reads_on_the_surface()
    {
        using var dir = new TempDir();
        foreach (bool dark in new[] { true, false })
        {
            var sign = new DrawnSign(turn: 10, face: (u, v) => Math.Min(Math.Min(u, 1 - u), Math.Min(v, 1 - v)) < 0.04 ? (120, 124, 128) : dark ? (24, 30, 44) : (236, 230, 214));
            var film = await FilmAsync(dir, dark ? "dark.mp4" : "light.mp4", sign: sign);
            var corners = sign.Corners(Walk(30), W, H);
            double wide = corners[1].X - corners[0].X;
            foreach (var (text, size) in new[] { ("OPEN", 1.0), ("OPEN", 0.5), ("Fresh bread every morning from seven", 1.0) })
            {
                using var renderer = Renderer(film, Lies(sign.Marked(Walk(0)), $"\"type\": \"text\", \"text\": \"{text}\", \"size\": {FormattableString.Invariant($"{size}")}"));
                var px = await renderer.RenderAsync(30);
                // Where the letters are: far lighter or darker than the sign.
                double left = W, right = 0, top = H, bottom = 0;
                for (int y = (int)corners.Min(c => c.Y) + 12; y < corners.Max(c => c.Y) - 12; y++)
                    for (int x = (int)corners.Min(c => c.X) + 12; x < corners.Max(c => c.X) - 12; x++)
                        if (px[(y * W + x) * 4 + 1] is var g && (dark ? g > 190 : g < 60)) (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
                double across = (right - left) / wide, down = (bottom - top) / (corners[3].Y - corners[0].Y);
                output.WriteLine($"{(dark ? "dark" : "light")}, \"{text}\" × {size}: {across:0.00} of the width, {down:0.00} of the height, letters {renderer.LettersSeen.Values.Single():0} px");
                Assert.InRange(Math.Max(across, down), 0.66 * size, 0.95 * size);
            }
        }
    }

    [Fact]
    public async Task One_clip_lies_on_a_surface_in_another_with_something_on_it()
    {
        using var dir = new TempDir();
        var (street, room) = (await FilmAsync(dir), await FilmAsync(dir, "room.mp4", i => new(0, 0, 0.3, 0.2 * i, 0, 0)));
        using var renderer = Renderer(street, $$""", { "id": "inner", "type": "image", "clip": "{{room.Replace('\\', '/')}}", "enter": { "kind": "none" }, "track": { "on": "film", "corners": {{Sign.Marked(Walk(0))}} } }""" +
            Lies(Sign.Marked(new(0, 0, 0.3, 0, 0, 0))).Replace("\"on\": \"film\"", "\"on\": \"inner\""));
        foreach (int i in new[] { 5, 30, 55 })
        {
            var (green, laid) = Count(await renderer.RenderAsync(i));
            output.WriteLine($"picture {i}: {green} green, {laid} covered");
            Assert.InRange(green, 0, 40);
            Assert.True(laid > 1500);
            var (described, drawn) = await renderer.BothAsync(i);
            Assert.Equal(described, drawn);
        }
    }
}
