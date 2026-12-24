using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// What stands in front in a picture, cut out: measured against pictures the tests draw themselves, where the true shape is
/// known for every point.
/// </summary>
public sealed class CutOutTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string Name(string file) => Path.Combine(_dir.Path, file).Replace('\\', '/');

    // ------------------------------------------------------------------ the smallest cut

    [Fact]
    public void The_smallest_cut_is_the_cheapest_of_all_there_are()
    {
        var random = new Random(4);
        int[] dx = { 1, 0, 1, -1 }, dy = { 0, 1, 1, 1 };
        for (int round = 0; round < 300; round++)
        {
            int w = random.Next(2, 5), h = random.Next(2, 4), n = w * h;
            var net = new SmallestCut(n);
            var lean = new int[n];
            for (int i = 0; i < n; i++) { lean[i] = random.Next(-9, 10); net.Lean(i, lean[i]); }
            var joins = new List<(int A, int B, int Much)>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + dx[d], ny = y + dy[d];
                        if (nx < 0 || nx >= w || ny >= h) continue;
                        int much = random.Next(0, 7);
                        joins.Add((y * w + x, ny * w + nx, much));
                        net.Join(y * w + x, ny * w + nx, d, much);
                    }
            long Cost(Func<int, bool> front) => Enumerable.Range(0, n).Sum(i => (long)(front(i) ? Math.Max(0, -lean[i]) : Math.Max(0, lean[i]))) + joins.Sum(j => front(j.A) != front(j.B) ? j.Much : 0L);
            long least = Enumerable.Range(0, 1 << n).Min(all => Cost(i => (all >> i & 1) != 0));
            var made = net.Solve();
            Assert.Equal(least, Cost(i => made[i]));
        }
    }

    // ------------------------------------------------------------------ against the true shape

    /// <summary>How well a cut fits the truth: what both have of what either has, and how far off a point near the edge is on average.</summary>
    private static (double Overlap, double Edge) Fits(CutOut cut, DrawnPictures.Drawn truth, int near = 6)
    {
        int w = truth.W, h = truth.H;
        var mine = new float[w * h];
        for (int y = 0; y < cut.H; y++) for (int x = 0; x < cut.W; x++) mine[(cut.Y + y) * w + cut.X + x] = cut.Points[(y * cut.W + x) * 4 + 3] / 255f;
        double both = 0, any = 0, off = 0;
        long edges = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                both += Math.Min(mine[i], truth.Solid[i]);
                any += Math.Max(mine[i], truth.Solid[i]);
                bool edge = false;
                foreach (var (dx, dy) in new[] { (near, 0), (-near, 0), (0, near), (0, -near), (0, 0) })
                {
                    int nx = Math.Clamp(x + dx, 0, w - 1), ny = Math.Clamp(y + dy, 0, h - 1);
                    if (truth.Solid[ny * w + nx] is > 0.02f and < 0.98f || truth.Solid[ny * w + nx] > 0.5f != truth.Solid[i] > 0.5f) { edge = true; break; }
                }
                if (edge) { off += Math.Abs(mine[i] - truth.Solid[i]); edges++; }
            }
        return (both / any, off / Math.Max(1, edges));
    }

    [Fact]
    public void A_box_is_enough_to_cut_out_a_figure()
    {
        // The jit has seen the code before the time is taken.
        var warm = DrawnPictures.Hiker(480, 270);
        SubjectCutter.Cut(warm.Pixels, warm.W, warm.H, new PictureSubject { Box = warm.Box() });
        var wrong = new List<string>();
        foreach (var (name, drawn, soft, overlap, edge) in new[]
        {
            ("hiker", DrawnPictures.Hiker(), 0.0, 0.98, 0.07),
            ("hiker, small", DrawnPictures.Hiker(640, 360), 0.0, 0.96, 0.09),
            ("mug", DrawnPictures.Mug(), 0.0, 0.985, 0.05),
            ("furry", DrawnPictures.Furry(), 0.35, 0.97, 0.09),
        })
        {
            var watch = Stopwatch.StartNew();
            var cut = SubjectCutter.Cut(drawn.Pixels, drawn.W, drawn.H, new PictureSubject { Box = drawn.Box(), Soft = soft });
            watch.Stop();
            var (over, off) = Fits(cut, drawn);
            output.WriteLine($"{name} ({drawn.W}x{drawn.H}): overlap {over:0.0000}, off at the edge {off:0.000}, {watch.ElapsedMilliseconds} ms; alike {cut.Facts.Alike:0.00}, loose {cut.Facts.Loose:0.000}, share {cut.Facts.Share:0.00}, sides {string.Join(' ', cut.Facts.Sides.Select(v => v.ToString("0.00")))}");
            if (over < overlap || off > edge) wrong.Add($"{name}: {over:0.0000} and {off:0.000}");
            wrong.AddRange(cut.Facts.Doubts(name));
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void A_box_drawn_loosely_and_places_that_are_pointed_at_help()
    {
        var drawn = DrawnPictures.Hiker(960, 540);
        // Far more background than needed all round.
        var loose = SubjectCutter.Cut(drawn.Pixels, drawn.W, drawn.H, new PictureSubject { Box = drawn.Box(0.12) });
        Assert.True(Fits(loose, drawn).Overlap > 0.95, $"{Fits(loose, drawn)}");
        // The dark trousers are told not to belong to it: only what is above them stays.
        var less = SubjectCutter.Cut(drawn.Pixels, drawn.W, drawn.H, new PictureSubject { Box = drawn.Box(), Drop = new() { new[] { 0.43, 0.75 }, new[] { 0.485, 0.75 }, new[] { 0.43, 0.88 }, new[] { 0.49, 0.88 } } });
        double Solid(CutOut c, double u, double v)
        {
            int x = (int)(u * c.Width) - c.X, y = (int)(v * c.Height) - c.Y;
            return x < 0 || y < 0 || x >= c.W || y >= c.H ? 0 : c.Points[(y * c.W + x) * 4 + 3] / 255.0;
        }
        Assert.Equal((0, 1), (Solid(less, 0.43, 0.8), Solid(less, 0.45, 0.48)));
        Assert.Equal(1, Solid(loose, 0.43, 0.8));
        // The same picture and settings give the same cut, to the last point.
        var again = SubjectCutter.Cut(drawn.Pixels, drawn.W, drawn.H, new PictureSubject { Box = drawn.Box(0.12) });
        Assert.Equal(loose.Points, again.Points);
    }

    [Fact]
    public void Nothing_of_the_background_is_left_in_its_edge()
    {
        // A pale figure before a dark, even ground: put on white, no dark line is seen round it.
        var drawn = DrawnPictures.Draw(640, 360, (_, _) => (20, 40, 90), (x, y) => (Math.Sqrt((x - 8) * (x - 8) + (y - 4.5) * (y - 4.5)) - 2.5, 240, 226, 200), soft: 3, grain: 0);
        var cut = SubjectCutter.Cut(drawn.Pixels, 640, 360, new PictureSubject { Box = drawn.Box() });
        var edge = Enumerable.Range(0, cut.W * cut.H).Where(i => cut.Points[i * 4 + 3] is > 20 and < 250).ToList();
        Assert.True(edge.Count > 200);
        Assert.All(edge, i => Assert.True(cut.Points[i * 4 + 2] > 214 && cut.Points[i * 4] > 172, $"red {cut.Points[i * 4 + 2]}, blue {cut.Points[i * 4]} where it is {cut.Points[i * 4 + 3]} solid"));
    }

    [Fact]
    public void A_mask_is_followed_exactly_and_can_be_made_soft()
    {
        var drawn = DrawnPictures.Mug(800, 450);
        var mask = drawn.Solid.Select(v => (byte)Math.Round(v * 255)).ToArray();
        var cut = SubjectCutter.Masked(drawn.Pixels, 800, 450, mask, new PictureSubject { Mask = "m.png" });
        Assert.True(Fits(cut, drawn).Overlap > 0.999);
        int Half(CutOut c) => Enumerable.Range(0, c.W * c.H).Count(i => c.Points[i * 4 + 3] is > 20 and < 235);
        var soft = SubjectCutter.Masked(drawn.Pixels, 800, 450, mask, new PictureSubject { Mask = "m.png", Soft = 0.6 });
        Assert.True(Half(soft) > Half(cut) * 4, $"{Half(soft)} {Half(cut)}");
        Assert.Contains("nothing white in it", Assert.Single(SubjectCutter.Masked(drawn.Pixels, 800, 450, new byte[mask.Length], new PictureSubject { Mask = "m.png" }).Facts.Doubts("mug.png", mask: true)));
        Assert.Contains("white all over", Assert.Single(SubjectCutter.Masked(drawn.Pixels, 800, 450, Enumerable.Repeat((byte)255, mask.Length).ToArray(), new PictureSubject { Mask = "m.png" }).Facts.Doubts("mug.png", mask: true)));
    }

    [Fact]
    public void A_doubtful_cut_is_said_with_what_to_do()
    {
        string Said(DrawnPictures.Drawn d, double[] box)
        {
            var facts = SubjectCutter.Cut(d.Pixels, d.W, d.H, new PictureSubject { Box = box }).Facts;
            output.WriteLine($"share {facts.Share:0.00}, sides {string.Join(' ', facts.Sides.Select(v => v.ToString("0.00")))}, alike {facts.Alike:0.00}, loose {facts.Loose:0.00}: {string.Join(" ", facts.Doubts("photo.jpg"))}");
            return string.Join("\n", facts.Doubts("photo.jpg"));
        }
        // Its colours are those of the leaves behind it.
        var hidden = DrawnPictures.Hidden();
        Assert.Matches("same colours as the background|is not clear|nothing was found", Said(hidden, hidden.Box()));
        // A box that takes a little off the mug on every side, and one that lies wholly inside it.
        Assert.Contains("make the \"box\" larger", Said(DrawnPictures.Mug(800, 450), DrawnPictures.Mug(800, 450).Box(-0.012)));
        Assert.Contains("round the whole subject", Said(DrawnPictures.Mug(800, 450), new[] { 0.4, 0.4, 0.13, 0.25 }));
        // A wall with nothing on it.
        var wall = DrawnPictures.Draw(640, 360, (_, _) => (150, 150, 146), (_, _) => (9, 0, 0, 0), grain: 4);
        Assert.NotEqual("", Said(wall, new[] { 0.3, 0.3, 0.4, 0.4 }));
    }

    // ------------------------------------------------------------------ how it is written

    private static VideoComposition Read(string scene) => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { "width": 640, "height": 360, "fps": 15, "progressBar": false }, "scenes": [ {{scene}} ] }""");

    [Fact]
    public void A_subject_is_a_box_a_mask_or_both_in_full()
    {
        var c = Read("""{ "kind": "image", "image": "a.png", "subject": [0.3, 0.1, 0.4, 0.8] }, { "kind": "image", "image": "a.png", "subject": "shape.png" }, { "kind": "image", "image": "a.png", "subject": { "box": [0.3, 0.1, 0.4, 0.8], "keep": [0.5, 0.5], "drop": [[0.35, 0.2], [0.4, 0.2]], "soft": 0.4, "shadow": 0.5 } }""");
        Assert.Empty(c.Unknown);
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { 0.3, 0.1, 0.4, 0.8 }, c.Scenes[0].Subject!.Box);
        Assert.Equal("shape.png", c.Scenes[1].Subject!.Mask);
        var full = c.Scenes[2].Subject!;
        Assert.Equal((1, 2, 0.4, 0.5), (full.Keep!.Count, full.Drop!.Count, full.Soft, full.Shadow));
        // Written again, it reads the same; the short forms stay short.
        var json = c.ToJson();
        Assert.Contains("\"subject\": \"shape.png\"", json);
        var again = VideoComposition.FromJson(json);
        Assert.Equal(c.Scenes.Select(s => s.Subject!.Signature), again.Scenes.Select(s => s.Subject!.Signature));
        Assert.Equal(0.5, again.Scenes[2].Subject!.Shadow);
        Assert.Contains("\"feather\" is not known", Assert.ThrowsAny<Exception>(() => Read("""{ "kind": "image", "image": "a.png", "subject": { "box": [0, 0, 1, 1], "feather": 2 } }""")).Message);
        // The files a video names: the mask is one.
        Assert.Contains(CompositionFiles.Of(c), f => f.Path.EndsWith("shape.png", StringComparison.Ordinal) && f.Kind == NamedFileKind.Picture);
    }

    [Theory]
    [InlineData("""{ "kind": "image", "image": "a.png", "subject": [30, 10, 40, 80] }""", "in shares of the picture (0 to 1), not in pixels")]
    [InlineData("""{ "kind": "image", "image": "a.png", "subject": [0.5, 0.1, 0.6, 0.8] }""", "past the edge of the picture")]
    [InlineData("""{ "kind": "image", "image": "a.png", "subject": { "soft": 1 } }""", "needs a \"box\"")]
    [InlineData("""{ "kind": "image", "image": "a.png", "subject": { "box": [0.3, 0.1, 0.4, 0.8], "keep": [0.1, 0.5] } }""", "outside the \"box\"")]
    [InlineData("""{ "kind": "image", "image": "a.png", "subject": { "mask": "m.png", "keep": [0.1, 0.5] } }""", "a \"mask\" says itself")]
    [InlineData("""{ "kind": "code", "code": "x", "subject": [0.3, 0.1, 0.4, 0.8] }""", "give an image element its own \"subject\"")]
    [InlineData("""{ "kind": "card", "layout": "behind", "title": "Up", "image": "a.png" }""", "needs \"subject\"")]
    [InlineData("""{ "kind": "card", "layout": "behind", "title": "Up", "subject": [0.3, 0.1, 0.4, 0.8] }""", "needs \"image\"")]
    [InlineData("""{ "kind": "image", "image": "a.png", "elements": [ { "type": "text", "text": "Up", "behind": "subject" } ] }""", "needs the scene's \"subject\"")]
    [InlineData("""{ "kind": "card", "title": "Up", "elements": [ { "type": "text", "text": "Up", "behind": "photo" } ] }""", "there is no element \"photo\"")]
    [InlineData("""{ "kind": "card", "title": "Up", "elements": [ { "type": "image", "id": "photo", "image": "a.png" }, { "type": "text", "text": "Up", "behind": "photo" } ] }""", "that element has no \"subject\"")]
    [InlineData("""{ "kind": "card", "title": "Up", "elements": [ { "type": "text", "text": "Up", "subject": [0.3, 0.1, 0.4, 0.8] } ] }""", "it is for an \"image\" element")]
    [InlineData("""{ "kind": "image", "image": "a.png", "subject": [0.3, 0.1, 0.4, 0.8], "elements": [ { "type": "text", "text": "Up", "behind": "subject", "blend": "screen" } ] }""", "leave out \"blend\"")]
    public void What_is_wrong_is_said_with_what_to_write(string scene, string said) =>
        Assert.Contains(Read(scene).Validate(), p => p.Contains(said, StringComparison.Ordinal));

    [Fact]
    public void Behind_all_of_a_scene_is_written_as_before()
    {
        var c = Read("""{ "kind": "card", "title": "Up", "elements": [ { "type": "text", "text": "Up", "behind": true }, { "type": "text", "text": "Up" } ] }""");
        Assert.True(c.Scenes[0].Elements![0].Behind);
        Assert.False(c.Scenes[0].Elements![1].Behind);
        Assert.Contains("\"behind\": true", c.ToJson());
        Assert.Contains("\"behind\": false", c.ToJson());
    }

    // ------------------------------------------------------------------ as it is drawn

    private static CompositionRenderer Drawer(VideoComposition c) => new(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };

    private static (int R, int G, int B) At(byte[] frame, int w, double x, double y) { int i = ((int)(y * 360) * w + (int)(x * w)) * 4; return (frame[i + 2], frame[i + 1], frame[i]); }

    [Fact]
    public async Task Text_stands_between_the_background_and_the_subject()
    {
        // A red ball in the middle of an even green ground.
        var ball = DrawnPictures.Draw(640, 360, (_, _) => (40, 130, 70), (x, y) => (Math.Sqrt((x - 8) * (x - 8) + (y - 4.5) * (y - 4.5)) - 2, 200, 40, 40), grain: 2);
        string photo = ball.Save(Name("ball.png")).Replace('\\', '/');
        string box = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[{string.Join(", ", ball.Box())}]");
        const string bar = """{ "type": "shape", "shape": "rect", "width": 0.7, "height": 0.1, "fill": "#FFFFFF", "enter": "none" """;
        var scenes = new (string Name, string Scene, (double X, double Y) Middle, (double X, double Y) Side)[]
        {
            ("scene", $$"""{ "kind": "image", "image": "{{photo}}", "subject": {{box}}, "seconds": 2, "elements": [ {{bar}}, "x": 0.5, "y": 0.5, "behind": "subject" } ] }""", (0.5, 0.5), (0.3, 0.5)),
            ("scene, camera", $$"""{ "kind": "image", "image": "{{photo}}", "subject": {{box}}, "seconds": 2, "camera": { "moves": [ { "at": 0, "seconds": 1, "scale": 1.2 } ] }, "elements": [ {{bar}}, "x": 0.5, "y": 0.5, "behind": "subject" } ] }""", (0.5, 0.5), (0.3, 0.5)),
            ("scene, shadow", $$"""{ "kind": "image", "image": "{{photo}}", "subject": { "box": {{box}}, "shadow": 1 }, "seconds": 2, "elements": [ {{bar}}, "x": 0.5, "y": 0.5, "behind": "subject" } ] }""", (0.5, 0.5), (0.3, 0.5)),
            ("element", $$"""{ "kind": "card", "title": "", "seconds": 2, "elements": [ { "type": "image", "id": "p", "image": "{{photo}}", "width": 0.8, "subject": {{box}}, "enter": "none" }, {{bar}}, "x": 0.5, "y": 0.5, "behind": "p" } ] }""", (0.5, 0.5), (0.3, 0.5)),
            ("element, tilted", $$"""{ "kind": "card", "title": "", "seconds": 2, "elements": [ { "type": "image", "id": "p", "image": "{{photo}}", "width": 0.8, "tilt": 15, "subject": {{box}}, "enter": "none" }, {{bar}}, "x": 0.5, "y": 0.5, "behind": "p" } ] }""", (0.5, 0.5), (0.3, 0.5)),
            ("element, full", $$"""{ "kind": "card", "title": "", "seconds": 2, "elements": [ { "type": "image", "id": "p", "image": "{{photo}}", "style": "full", "subject": {{box}}, "enter": "none" }, {{bar}}, "x": 0.5, "y": 0.5, "behind": "p" } ] }""", (0.5, 0.5), (0.3, 0.5)),
            ("in a laptop", $$"""{ "kind": "card", "title": "", "seconds": 2, "elements": [ { "type": "image", "id": "p", "image": "{{photo}}", "frame": "laptop", "width": 0.6, "subject": {{box}}, "enter": "none" }, {{bar}}, "x": 0.5, "y": 0.5, "behind": "p" } ] }""", (0.5, 0.5), (0.36, 0.5)),
        };
        var c = Read(string.Join(",\n", scenes.Select(s => s.Scene)));
        Assert.Empty(c.Unknown);
        Assert.Empty(c.Validate());
        var wrong = new List<string>();
        using var r = Drawer(c);
        using var again = Drawer(c);
        var t = new CompositionTimeline(c);
        for (int i = 0; i < scenes.Length; i++)
        {
            int frame = (int)Math.Round((t.Starts[i] + 1.5) * 15);
            var picture = await r.RenderAsync(frame);
            var (mid, side) = (At(picture, 640, scenes[i].Middle.X, scenes[i].Middle.Y), At(picture, 640, scenes[i].Side.X, scenes[i].Side.Y));
            output.WriteLine($"{scenes[i].Name}: {mid}, {side}");
            if (!(mid.R > 160 && mid.G < 90)) wrong.Add($"{scenes[i].Name}: the ball is not in front: {mid}");
            if (!(side.R > 200 && side.G > 200)) wrong.Add($"{scenes[i].Name}: the bar is not seen beside it: {side}");
            var (described, drawn) = await r.BothAsync(frame);
            if (described is null || drawn is null || !described.AsSpan().SequenceEqual(drawn)) wrong.Add($"{scenes[i].Name}: described and drawn differ ({described is null}, {drawn is null})");
            var other = await again.RenderAsync(frame);
            if (!picture.AsSpan().SequenceEqual(other)) wrong.Add($"{scenes[i].Name}: another drawer draws it another way");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public async Task A_shadow_falls_on_the_text_and_nowhere_else()
    {
        var ball = DrawnPictures.Draw(640, 360, (_, _) => (40, 130, 70), (x, y) => (Math.Sqrt((x - 8) * (x - 8) + (y - 4.5) * (y - 4.5)) - 2, 200, 40, 40), grain: 0);
        string photo = ball.Save(Name("ball.png")).Replace('\\', '/'), box = string.Join(", ", ball.Box().Select(v => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)));
        string Scene(double shadow) => $$"""{ "kind": "card", "title": "", "seconds": 2, "elements": [ { "type": "image", "id": "p", "image": "{{photo}}", "style": "full", "subject": { "box": [{{box}}], "shadow": {{shadow}} }, "enter": "none" }, { "type": "shape", "shape": "rect", "width": 0.9, "height": 0.5, "x": 0.5, "y": 0.75, "fill": "#FFFFFF", "enter": "none", "behind": "p" } ] }""";
        var c = Read(Scene(0) + ", " + Scene(1));
        using var r = Drawer(c);
        var (without, with) = (await r.RenderAsync(15), await r.RenderAsync(45));
        // Just under the ball, on the white: darker with the shadow. Beside it, on the green: the same.
        var (lit, dark) = (At(without, 640, 0.5, 0.735), At(with, 640, 0.5, 0.735));
        Assert.True(lit.R > 240 && dark.R < 190, $"{lit} {dark}");
        Assert.Equal(At(without, 640, 0.64, 0.4), At(with, 640, 0.64, 0.4));
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1080, 1920)]
    [InlineData(1080, 1080)]
    public void A_title_in_a_picture_can_be_read_word_by_word(int width, int height)
    {
        string hiker = DrawnPictures.Hiker(960, 540).Save(Name("hiker.png")).Replace('\\', '/'), mug = DrawnPictures.Mug(800, 450).Save(Name("mug.png")).Replace('\\', '/');
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "canvas": { "width": {{width}}, "height": {{height}}, "fps": 15, "progressBar": false }, "scenes": [
              { "kind": "card", "layout": "behind", "title": "SUMMIT", "subtitle": "Four days, one mountain", "image": "{{hiker}}", "subject": [0.3, 0.18, 0.32, 0.82], "seconds": 3 },
              { "kind": "card", "layout": "behind", "title": "The *long* way up", "image": "{{hiker}}", "subject": [0.3, 0.18, 0.32, 0.82], "seconds": 3 },
              { "kind": "card", "layout": "behind", "title": "Morning coffee", "image": "{{mug}}", "subject": [0.33, 0.28, 0.37, 0.54], "seconds": 3 } ] }
            """);
        Assert.Empty(c.Validate());
        StaTest.Run(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
            for (int i = 0; i < 3; i++)
            {
                var at = r.TitlePlaceOf(i)!.Value;
                output.WriteLine($"{width}x{height}, {c.Scenes[i].Title}: letters {at.Size:0}, from {at.Top / height:0.00}, hidden {at.Hidden:0.00}, of a word {at.Worst:0.00}, {(at.Dark ? "dark" : "white")}, dimmed {at.Dim:0.00}");
                // A part of it is hidden, and no word is hidden by more than a third.
                Assert.InRange(at.Hidden, 0.01, 0.25);
                Assert.True(at.Worst < 0.34, $"{c.Scenes[i].Title}: {at.Worst:0.00} of a word");
                Assert.True(at.Size > 60 * height / 1080.0 * (width < height ? 0.55 : 1));
            }
            // What the check for a phone says of the drawn frames: nothing about these titles.
            var said = LookCheck.Find(t, r).Where(p => p.Kind is "covered" or "contrast").ToList();
            Assert.True(said.Count == 0, string.Join("\n", said.Select(p => p.Text)));
        });
    }

    [Fact]
    public async Task The_check_says_when_a_cut_is_doubtful_and_when_too_much_is_hidden()
    {
        string hidden = DrawnPictures.Hidden().Save(Name("leaves.png")).Replace('\\', '/'), mug = DrawnPictures.Mug(800, 450).Save(Name("mug.png")).Replace('\\', '/');
        var c = Read($$"""
            { "kind": "image", "image": "{{hidden}}", "subject": [0.34, 0.24, 0.32, 0.62], "seconds": 3, "elements": [ { "type": "text", "text": "Leaves", "x": 0.5, "y": 0.15, "behind": "subject" } ] },
            { "kind": "image", "image": "{{mug}}", "subject": [0.33, 0.28, 0.37, 0.54], "seconds": 3, "elements": [ { "type": "text", "text": "Tea", "x": 0.47, "y": 0.55, "behind": "subject" } ] },
            { "kind": "image", "image": "{{mug}}", "subject": [0.33, 0.28, 0.37, 0.54], "seconds": 3, "elements": [ { "type": "text", "text": "A mug of tea", "x": 0.5, "y": 0.34, "size": 2, "behind": "subject" } ] }
            """);
        var found = await Task.Run(() => new VideoStudio(new VideoWriter(new QuietNarrator(null)) { CacheFolder = null }).Checked(c, measure: false));
        Assert.Empty(found.Problems);
        var cuts = Assert.Single(found.Sections, s => s.Name == "Subjects cut out");
        foreach (var n in cuts.Found) output.WriteLine(n.Text);
        Assert.StartsWith("Scene 1: ", Assert.Single(cuts.Found).Text);
        var seen = found.Sections.SelectMany(s => s.Found).Where(n => n.Text.Contains("behind the subject", StringComparison.Ordinal)).ToList();
        foreach (var n in seen) output.WriteLine(n.Text);
        Assert.Contains("\"Tea\" is mostly behind the subject", Assert.Single(seen).Text);
    }

    [Fact]
    public void A_cut_is_made_once_and_found_again_in_its_file()
    {
        // A size no other test has: what they made is not found here.
        string hiker = DrawnPictures.Hiker(976, 549).Save(Name("hiker.png"));
        var subject = new PictureSubject { Box = new[] { 0.3, 0.18, 0.32, 0.82 } };

        CutPicture Cut()
        {
            CutPicture? made = null;
            StaTest.Run(() =>
            {
                using var r = Drawer(Read("""{ "kind": "card", "title": "x" }"""));
                made = r.CutOf(hiker, subject, null);
            });
            return made!;
        }
        byte[] Points(CutPicture p) { var px = new byte[p.Picture.PixelWidth * p.Picture.PixelHeight * 4]; p.Picture.CopyPixels(px, p.Picture.PixelWidth * 4, 0); return px; }
        var first = Cut();
        Assert.Same(first.Picture, Cut().Picture);
        string file = WorkedOut.FileOf(first.Key!)!;
        Assert.True(File.Exists(file));
        var written = File.GetLastWriteTimeUtc(file);
        PictureCuts.Forget();
        var again = Cut();
        Assert.NotSame(first.Picture, again.Picture);
        Assert.Equal((first.At, first.Facts.Share, first.Facts.Loose), (again.At, again.Facts.Share, again.Facts.Loose));
        Assert.Equal(Points(first), Points(again));
        // A file that was damaged is not believed: the cut is made again.
        PictureCuts.Forget();
        File.WriteAllBytes(file, new byte[] { 1, 2, 3 });
        Assert.Equal(Points(first), Points(Cut()));
        Assert.True(new FileInfo(file).Length > 3 && File.GetLastWriteTimeUtc(file) >= written);
    }
}
