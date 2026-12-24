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
/// Elements, effects and scene changes as pictures: each is there, each is known before it is painted (the pieces of an
/// earlier render are found by that), and each comes out the same every time.
/// </summary>
public sealed class ElementPicturesTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private const int W = 640, H = 360, Fps = 15;

    private string Name(string file) => Path.Combine(_dir.Path, file);

    /// <summary>A picture with a scene of its own: sky, a red house and a yellow sun, so what is done to it shows.</summary>
    private string Photo(string file, bool night = false)
    {
        const int w = 480, h = 300;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                bool house = x is > 170 and < 310 && y > 150, window = house && x % 46 is > 12 and < 32 && y % 50 is > 14 and < 38;
                bool sun = (x - 390) * (x - 390) + (y - 60) * (y - 60) < 900;
                var (b, g, r) = window ? (120, 230, 255) : house ? (50, 60, 190) : sun ? (90, 220, 255) : y > 230 ? (60, 140, 70) : (225 - y / 3, 190 - y / 4, 120 + y / 4);
                if (night) (b, g, r) = (b / 2 + 30, g / 3, r / 3);
                (px[o], px[o + 1], px[o + 2], px[o + 3]) = ((byte)b, (byte)g, (byte)r, 255);
            }
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var fs = File.Create(Name(file));
        png.Save(fs);
        return Name(file);
    }

    private async Task<string> Clip(string file)
    {
        const int w = 320, h = 180;
        using (var fs = File.Create(Name(file)))
            await VideoWriter.EncodeMp4Async(fs, w, h, Fps, 30, i =>
            {
                var p = new byte[w * h * 4];
                for (int k = 0; k < p.Length; k += 4) (p[k], p[k + 1], p[k + 2], p[k + 3]) = ((byte)(20 + i * 7), (byte)(k / 4 % w / 2), 60, 255);
                return Task.FromResult(p);
            }, null, null, CancellationToken.None);
        return Name(file);
    }

    private static VideoComposition Scenes(IEnumerable<string> scenes, string canvas = "")
    {
        var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { "width": {{W}}, "height": {{H}}, "fps": {{Fps}}, "progressBar": false{{canvas}} }, "scenes": [ {{string.Join(",\n", scenes)}} ] }""");
        Assert.Empty(c.Unknown);
        return c;
    }

    private static CompositionRenderer Drawer(CompositionTimeline t) => new(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };

    /// <summary>
    /// Draws each scene at a few of its moments: as described and as painted they must be known by the same mark, twice
    /// over, and by its last moment it must have changed the picture (against <paramref name="without"/>).
    /// </summary>
    private async Task Check(IReadOnlyList<(string Name, string Scene)> all, string without, double[] moments)
    {
        var c = Scenes(all.Select(a => a.Scene).Append(without));
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        using var again = Drawer(t);
        int Frame(int scene, double at) => (int)Math.Round((t.Starts[scene] + at) * Fps);
        var plain = await r.RenderAsync(Frame(all.Count, moments[^1]));
        var wrong = new List<string>();
        for (int i = 0; i < all.Count; i++)
        {
            foreach (double at in moments)
            {
                var (described, drawn) = await r.BothAsync(Frame(i, at));
                if (described is null || drawn is null) wrong.Add($"{all[i].Name} at {at}: not known ({(described is null ? "described" : "")} {(drawn is null ? "drawn" : "")})");
                else if (!described.AsSpan().SequenceEqual(drawn)) wrong.Add($"{all[i].Name} at {at}: described and drawn differ");
            }
            var (own, other) = ((await r.BothAsync(Frame(i, moments[^1]))).Described, (await again.BothAsync(Frame(i, moments[^1]))).Described);
            if (own is not null && other is not null && !own.AsSpan().SequenceEqual(other)) wrong.Add($"{all[i].Name}: another drawer knows it by another mark");
            var picture = await r.RenderAsync(Frame(i, moments[^1]));
            int changed = 0;
            for (int k = 0; k < picture.Length; k += 4) if (Math.Abs(picture[k] - plain[k]) + Math.Abs(picture[k + 1] - plain[k + 1]) + Math.Abs(picture[k + 2] - plain[k + 2]) > 12) changed++;
            output.WriteLine($"{all[i].Name}: {changed * 100.0 / (W * H):0.0} % of the picture");
            if (changed < 40) wrong.Add($"{all[i].Name}: nothing of it is seen ({changed} pixels)");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public async Task Every_kind_of_element_is_seen_and_known_before_it_is_painted()
    {
        string photo = Photo("a.png").Replace('\\', '/'), night = Photo("b.png", night: true).Replace('\\', '/'), clip = (await Clip("c.mp4")).Replace('\\', '/');
        var elements = new (string Name, string Json)[]
        {
            ("text", """{ "type": "text", "text": "Hello **there** you" }"""),
            ("text by letters", """{ "type": "text", "text": "Hello there", "enter": "rise letters" }"""),
            ("lit phrases", """{ "type": "text", "text": "One two three", "phrases": [ { "text": "two", "at": 0.3, "how": "underline" }, { "text": "three", "at": 0.6, "how": "box" } ] }"""),
            ("sweep", """{ "type": "text", "text": "Shine", "size": 2, "sweep": true }"""),
            ("bubble", """{ "type": "bubble", "text": "Look here", "toX": 0.8, "toY": 0.8 }"""),
            ("badge", """{ "type": "badge", "text": "1" }"""),
            ("chips", """{ "type": "chips", "items": [ "One", "Two", "Three" ] }"""),
            ("panel", """{ "type": "panel", "text": "Behind frosted glass", "width": 0.5, "height": 0.4 }"""),
            ("icon", """{ "type": "icon", "icon": "warning", "enter": "draw" }"""),
            ("counter", """{ "type": "counter", "value": 1234, "prefix": "₹", "seconds": 0.8 }"""),
            ("timer", """{ "type": "timer", "seconds": 5 }"""),
            ("bar", """{ "type": "meter", "value": 60, "title": "Done" }"""),
            ("ring", """{ "type": "meter", "style": "ring", "value": 60 }"""),
            ("gauge", """{ "type": "meter", "style": "gauge", "value": 60 }"""),
            ("arrow", """{ "type": "shape", "shape": "arrow", "x": 0.2, "y": 0.3, "toX": 0.7, "toY": 0.6 }"""),
            ("own path", """{ "type": "shape", "shape": "path", "points": [[0.2, 0.2], [0.5, 0.7], [0.8, 0.3]], "smooth": true }"""),
            ("star", """{ "type": "shape", "shape": "star", "fill": "#F5C542", "width": 0.2 }"""),
            ("image", $$"""{ "type": "image", "image": "{{night}}" }"""),
            ("in a laptop", $$"""{ "type": "image", "image": "{{night}}", "frame": "laptop" }"""),
            ("in a phone, tilted", $$"""{ "type": "image", "image": "{{night}}", "frame": "phone", "tilt": 25, "lean": 8, "width": 0.2 }"""),
            ("set straight", $$"""{ "type": "image", "image": "{{night}}", "fix": { "straighten": 4 } }"""),
            ("soft circle", $$"""{ "type": "image", "image": "{{night}}", "mask": { "shape": "circle", "soft": 0.3 } }"""),
            ("clip", $$"""{ "type": "image", "clip": "{{clip}}" }"""),
            ("slow clip", $$"""{ "type": "image", "clip": "{{clip}}", "play": { "speed": 0.3 } }"""),
            ("clip backward", $$"""{ "type": "image", "clip": "{{clip}}", "play": { "play": "reverse" } }"""),
            ("cut-away", $$"""{ "type": "image", "clip": "{{clip}}", "style": "full" }"""),
            ("compare", $$"""{ "type": "compare", "image": "{{photo}}", "image2": "{{night}}", "labels": [ "Before", "After" ] }"""),
            ("lower third", """{ "type": "lower-third", "text": "Ada", "title": "Teacher" }"""),
            ("reminder", """{ "type": "reminder" }"""),
            ("sticker", """{ "type": "sticker", "text": "🎉" }"""),
            ("sparkles", """{ "type": "particles", "particles": { "kind": "sparkles", "rate": 30 } }"""),
            ("snow", """{ "type": "particles", "particles": { "kind": "snow", "rate": 60 } }"""),
            ("fog", """{ "type": "particles", "particles": { "kind": "fog" } }"""),
            ("blocks", """{ "type": "bodies", "bodies": { "kind": "blocks", "count": 6 } }"""),
            ("letters", """{ "type": "bodies", "bodies": { "kind": "letters", "text": "FALL" } }"""),
            ("rope", """{ "type": "rope", "x": 0.5, "y": 0.1 }"""),
            ("flag", """{ "type": "flag" }"""),
            ("glow and shadow", """{ "type": "text", "text": "Glow", "glow": 0.8, "shadow": true, "size": 2 }"""),
            ("multiplied", """{ "type": "shape", "shape": "rect", "fill": "#4488CC", "blend": "multiply", "width": 0.4, "height": 0.4 }"""),
            ("repeated", """{ "type": "badge", "text": "x", "repeat": { "count": 5, "in": "ring", "radius": 0.2 } }"""),
            ("with a trail", """{ "type": "badge", "text": "x", "trail": { "copies": 5 }, "moves": [ { "at": 0.2, "seconds": 2, "x": 0.9 } ] }"""),
            ("blurred", """{ "type": "text", "text": "Soft", "size": 2, "blur": 4 }"""),
        };
        string Scene(string element) => $$"""{ "kind": "image", "image": "{{photo}}", "seconds": 1.6, "transition": "cut"{{(element.Length == 0 ? "" : $", \"elements\": [ {element} ]")}} }""";
        await Check(elements.Select(e => (e.Name, Scene(e.Json))).ToList(), Scene(""), new[] { 0.2, 0.7, 1.4 });
    }

    [Fact]
    public async Task Every_effect_changes_what_is_beneath_it_and_is_known_before_it_is_painted()
    {
        string photo = Photo("a.png").Replace('\\', '/');
        string Scene(string more) => $$"""{ "kind": "image", "image": "{{photo}}", "seconds": 1.2, "transition": "cut"{{more}} }""";
        // (A shader file of one's own needs that file: ShaderFileTests looks at it.)
        var effects = PixelEffects.Names.Where(n => n is not ("look" or "shader"))
            .Select(n => (n, Scene($$""", "elements": [ { "type": "adjust", "effect": "{{n}}", "value": 1, "enter": "none" } ]""")))
            .Append(("look", Scene(""", "elements": [ { "type": "adjust", "effect": "look", "look": { "saturation": 0.2, "contrast": 0.4 }, "enter": "none" } ]""")))
            .ToList();
        // (A glitch comes in bursts, three a second: 0.7 is within one.)
        await Check(effects, Scene(""), new[] { 0.2, 0.7 });
    }

    [Fact]
    public async Task Every_way_to_come_in_starts_unseen_and_ends_as_the_thing_itself()
    {
        // Long enough for the typing cursor, which blinks for a moment after the last letter, to be gone.
        string Scene(string enter) => $$"""{ "kind": "card", "seconds": 3, "transition": "cut", "elements": [ { "type": "text", "text": "Coming in", "size": 1.6, "at": 0.4, "enter": {{enter}} } ] }""";
        var ways = Entrance.Kinds.Where(k => k != "none").SelectMany(k => new[] { "whole", "word", "letter" }.Select(by => (Name: $"{k} by {by}", Scene: Scene($$"""{ "kind": "{{k}}", "by": "{{by}}", "seconds": 0.4, "gap": 0.03 }"""))))
            .ToList();
        var c = Scenes(ways.Select(w => w.Scene).Append(Scene("\"none\"")));
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        int Frame(int scene, double at) => (int)Math.Round((t.Starts[scene] + at) * Fps);
        var before = await r.RenderAsync(Frame(ways.Count, 0.2));
        var after = await r.RenderAsync(Frame(ways.Count, 2.7));
        int Off(byte[] a, byte[] b) { int n = 0; for (int k = 0; k < a.Length; k++) if (Math.Abs(a[k] - b[k]) > 14) n++; return n; }
        Assert.True(Off(before, after) > 2000);
        var wrong = new List<string>();
        for (int i = 0; i < ways.Count; i++)
        {
            if (Off(await r.RenderAsync(Frame(i, 0.2)), before) is > 0 and var early) wrong.Add($"{ways[i].Name}: seen before its time ({early})");
            int late = Off(await r.RenderAsync(Frame(i, 2.7)), after);
            output.WriteLine($"{ways[i].Name}: {late} of {after.Length} values differ at the end");
            if (late > 120) wrong.Add($"{ways[i].Name}: does not end as the thing itself ({late})");
            var (described, drawn) = await r.BothAsync(Frame(i, 0.55));
            if (described is null || !described.AsSpan().SequenceEqual(drawn)) wrong.Add($"{ways[i].Name}: described and drawn differ");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public async Task Every_scene_change_goes_from_one_scene_to_the_next()
    {
        // (One by a shader file of the author's own needs that file: ShaderFileTests looks at it.)
        var kinds = Enum.GetValues<TransitionKind>().Where(k => k is not (TransitionKind.Cut or TransitionKind.Shader)).Select(k => (Kind: System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(k.ToString()), Shape: ""))
            .Concat(SceneChanges.Shapes.Select(s => (Kind: "soft-wipe", Shape: s))).ToList();
        string Card(string title, string colour, string more = "") => $$"""{ "kind": "card", "title": "{{title}}", "seconds": 2, "elements": [ { "type": "shape", "shape": "rect", "fill": "{{colour}}", "width": 1, "height": 1, "behind": true, "enter": "none" } ]{{more}} }""";
        var scenes = new List<string>();
        foreach (var (kind, shape) in kinds)
        {
            scenes.Add(Card("From", "#1D4ED8", """, "transition": "cut" """));
            scenes.Add(Card("To", "#B45309", $$""", "transition": "{{kind}}", "transitionSeconds": 0.8{{(shape.Length > 0 ? $", \"transitionShape\": \"{shape}\"" : "")}}"""));
        }
        var c = Scenes(scenes);
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        using var other = Drawer(t);
        // The same mark must always mean the same picture: pieces of an earlier render are found by it.
        var pictures = new Dictionary<string, (string Picture, string Where)>();
        // How much of a picture is of the first scene's blue, and how much of the second's brown.
        (double Blue, double Brown) Mix(byte[] p)
        {
            int blue = 0, brown = 0;
            for (int k = 0; k < p.Length; k += 4) { if (p[k] > p[k + 2] + 60) blue++; else if (p[k + 2] > p[k] + 60) brown++; }
            return (blue / (double)(W * H), brown / (double)(W * H));
        }
        var wrong = new List<string>();
        for (int i = 0; i < kinds.Count; i++)
        {
            string name = kinds[i].Kind + (kinds[i].Shape.Length > 0 ? " " + kinds[i].Shape : "");
            double at = t.Starts[2 * i + 1];
            async Task<(double Blue, double Brown)> See(double seconds) => Mix(await r.RenderAsync((int)Math.Round((at + seconds) * Fps)));
            var (before, after) = (await See(-0.3), await See(1.2));
            if (before.Blue < 0.8) wrong.Add($"{name}: before it, {before.Blue:P0} is the first scene");
            if (after.Brown < 0.8) wrong.Add($"{name}: after it, {after.Brown:P0} is the second scene");
            bool known = true, between = false;
            for (double x = 0; x < 0.8; x += 2.0 / Fps)
            {
                int frame = (int)Math.Round((at + x) * Fps);
                var (mine, theirs) = (await r.DescribeAsync(frame), await other.DescribeAsync(frame));
                known &= mine is not null && theirs is not null && mine.AsSpan().SequenceEqual(theirs);
                var painted = await r.RenderAsync(frame);
                var m = Mix(painted);
                between |= m.Blue < 0.97 && m.Brown < 0.97;
                if (mine is null) continue;
                var picture = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(painted));
                if (pictures.TryGetValue(Convert.ToHexString(mine), out var earlier) && earlier.Picture != picture) wrong.Add($"{name} at {x:0.0}: the mark of {earlier.Where}, and another picture");
                pictures[Convert.ToHexString(mine)] = (picture, $"{name} at {x:0.0}");
            }
            if (!known) wrong.Add($"{name}: two drawers know it by different marks");
            if (!between) wrong.Add($"{name}: it jumps");
            output.WriteLine($"{name}: ok");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public async Task A_circle_stays_on_what_it_tracks_and_a_bubble_points_at_it()
    {
        // A white square that goes from left to right on black.
        const int w = 320, h = 180;
        using (var fs = File.Create(Name("move.mp4")))
            await VideoWriter.EncodeMp4Async(fs, w, h, Fps, 45, i =>
            {
                var p = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int o = (y * w + x) * 4, bx = 60 + i * 4;
                        byte v = Math.Abs(x - bx) < 9 && Math.Abs(y - 90) < 9 ? (byte)250 : (byte)(20 + (x / 32 + y / 30) % 2 * 25);
                        (p[o], p[o + 1], p[o + 2], p[o + 3]) = (v, v, v, 255);
                    }
                return Task.FromResult(p);
            }, null, null, CancellationToken.None);
        var clip = Name("move.mp4").Replace('\\', '/');
        var c = Scenes(new[]
        {
            $$"""
            { "kind": "card", "seconds": 3, "elements": [ { "id": "film", "type": "image", "clip": "{{clip}}", "width": 0.8, "enter": "none", "radius": 0 },
              { "type": "shape", "shape": "circle", "track": { "on": "film", "x": 0.1875, "y": 0.5, "size": 0.09 }, "width": 0.09, "height": 0.16, "color": "#00FF40", "thickness": 6, "enter": "none" } ] }
            """
        });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        foreach (int frame in new[] { 5, 20, 40 })
        {
            var p = await r.RenderAsync(frame);
            double gx = 0, gn = 0, wx = 0, wn = 0;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int o = (y * W + x) * 4;
                    if (p[o + 1] > 170 && p[o + 2] < 90 && p[o] < 130) { gx += x; gn++; }
                    if (p[o] > 190 && p[o + 1] > 190 && p[o + 2] > 190) { wx += x; wn++; }
                }
            Assert.True(gn > 100 && wn > 100, $"frame {frame}: {gn} of the circle, {wn} of the square");
            output.WriteLine($"frame {frame}: circle at {gx / gn:0.0}, square at {wx / wn:0.0}");
            Assert.InRange(gx / gn - wx / wn, -2.5, 2.5);
        }
    }

    [Fact]
    public void The_accent_of_a_logo_is_its_strongest_colour_made_strong_enough_to_read()
    {
        File.WriteAllText(Name("logo.svg"), """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 80"><rect width="200" height="80" fill="#ffffff"/><circle cx="40" cy="40" r="28" fill="#0F9D8A"/><rect x="90" y="30" width="80" height="20" fill="#222222"/></svg>""");
        File.WriteAllText(Name("grey.svg"), """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 80"><rect width="200" height="80" fill="#777777"/></svg>""");
        File.WriteAllText(Name("navy.svg"), """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 80"><rect width="200" height="80" fill="#101A60"/></svg>""");
        var dark = Color.FromRgb(0x1E, 0x29, 0x3B);
        var teal = LogoColour.Find(Name("logo.svg"), dark)!.Value;
        Assert.False(teal.Changed);
        Assert.InRange(teal.Colour.R, 0x0F - 6, 0x0F + 6);
        Assert.InRange(teal.Colour.G, 0x9D - 6, 0x9D + 6);
        Assert.Null(LogoColour.Find(Name("grey.svg"), dark));
        var navy = LogoColour.Find(Name("navy.svg"), dark)!.Value;
        Assert.True(navy.Changed && navy.Contrast >= 3);
        Assert.True(navy.Colour.B > navy.Colour.R && navy.Colour.B > navy.Colour.G);   // still blue
    }

    [Fact]
    public void The_page_of_checks_shows_other_shapes_the_way_things_take_and_each_layer()
    {
        string photo = Photo("a.png").Replace('\\', '/');
        var c = Scenes(new[] { $$"""{ "kind": "image", "image": "{{photo}}", "seconds": 3, "elements": [ { "id": "dot", "type": "badge", "text": "1", "x": 0.2, "moves": [ { "at": 0.5, "seconds": 1, "x": 0.8 } ] }, { "id": "words", "type": "text", "text": "A few words", "y": 0.8 } ] }""", """{ "kind": "card", "title": "End", "seconds": 3 }""" });
        var page = Name("checks.html");
        var said = new VideoStudio(new VideoWriter()).Check(c, measure: false, build: false, page: page);
        Assert.Contains("checks.html", said);
        var html = File.ReadAllText(page);
        Assert.Contains("Wide, square and vertical", html);
        Assert.Contains("Movement", html);
        Assert.Contains("id=\"layers\"", html);
        Assert.Contains("dot", html);
        Assert.True(html.Split("data:image/").Length > 5);
    }
}
