using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Effects on what is beneath: every setting can move, a point goes where its element goes (with another element, a clip's
/// thing or the pointer), and what moves by chance is the same on every render.
/// </summary>
public sealed class EffectSettingsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;
    private const int W = 640, H = 360, Fps = 30;

    public EffectSettingsTests(ITestOutputHelper output) => _output = output;
    public void Dispose() => _dir.Dispose();

    /// <summary>The sample picture as a file, so every effect has bright and dark parts, lines and colours to work on.</summary>
    private string Lake()
    {
        string path = Path.Combine(_dir.Path, "lake.png");
        if (System.IO.File.Exists(path)) return path.Replace('\\', '/');
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(ThumbnailMaker.OnSta(() => SamplePicture.Lake(W, H))) } };
        using (var s = System.IO.File.Create(path)) encoder.Save(s);
        return path.Replace('\\', '/');
    }

    private string Scene(string elements, string more = "", double seconds = 2) =>
        $$"""{ "kind": "image", "image": "{{Lake()}}", "seconds": {{seconds}}, "transition": "cut"{{more}}, "elements": [ {{elements}} ] }""".Replace(", \"elements\": [  ]", "", StringComparison.Ordinal);

    private static VideoComposition Video(IEnumerable<string> scenes)
    {
        var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { "width": {{W}}, "height": {{H}}, "fps": {{Fps}}, "progressBar": false, "padding": 0, "shadow": false }, "scenes": [ {{string.Join(",\n", scenes)}} ] }""");
        Assert.Empty(c.Unknown);
        return c;
    }

    [Fact]
    public void A_mirror_that_turns_shows_the_picture_everywhere_and_no_smeared_edge()
    {
        var chance = new Random(5);
        var px = new byte[W * H * 4];
        for (int i = 0; i < px.Length; i++) px[i] = i % 4 == 3 ? (byte)255 : (byte)chance.Next(256);
        foreach (double angle in new[] { 0.0, 30, 45, 90, 200 })
        {
            var made = PixelEffectWork.Apply(px, new PixelEffectWork.Recipe("mirror", 1, W, H, 1, 0, 0, _ => angle));
            int longest = 0;
            for (int y = 0; y < H; y++)
                for (int x = 1, run = 1; x < W; x++)
                {
                    int i = (y * W + x) * 4;
                    run = made[i] == made[i - 4] && made[i + 1] == made[i - 3] ? run + 1 : 1;
                    longest = Math.Max(longest, run);
                }
            Assert.InRange(longest, 1, 6);
        }
    }

    [Fact]
    public void The_high_contrast_copy_leaves_out_what_only_dresses_the_picture()
    {
        var c = Video(new[] { Scene("""{ "type": "adjust", "effect": "film" }, { "type": "adjust", "effect": "grain" }, { "type": "adjust", "effect": "lens" }, { "type": "adjust", "id": "kept", "effect": "glow" }, { "type": "text", "text": "Hello" }""") });
        AccessCopies.HighContrast(c);
        Assert.Equal(new[] { "lens", "glow", null }, c.Scenes[0].Elements!.Select(e => e.Effect));
        Assert.All(PixelEffects.All.Where(e => PixelEffects.Dresses(e.Name)), e => Assert.DoesNotContain(e.Name, new[] { "blur", "lens", "zoom", "dim" }));
    }

    private static CompositionRenderer Drawer(CompositionTimeline t) => new(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };

    private static int Differ(byte[] a, byte[] b, int by = 6)
    {
        int n = 0;
        for (int i = 0; i < a.Length; i += 4) if (Math.Abs(a[i] - b[i]) > by || Math.Abs(a[i + 1] - b[i + 1]) > by || Math.Abs(a[i + 2] - b[i + 2]) > by) n++;
        return n;
    }

    /// <summary>The part of the picture in which two frames differ.</summary>
    private static (int X0, int Y0, int X1, int Y1) Where(byte[] a, byte[] b, int by = 12)
    {
        int x0 = W, y0 = H, x1 = -1, y1 = -1;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int i = (y * W + x) * 4;
                if (Math.Abs(a[i] - b[i]) <= by && Math.Abs(a[i + 1] - b[i + 1]) <= by && Math.Abs(a[i + 2] - b[i + 2]) <= by) continue;
                (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
            }
        return (x0, y0, x1, y1);
    }

    [Fact]
    public async Task Every_setting_of_every_effect_can_move()
    {
        // From its usual value to one far from it.
        static double Far(string effect, EffectSetting s) => s.Name switch
        {
            "x" or "y" => 0.3, "color" => 1, "brown" => 0, "angle" when s.Usual == 0 => 37, "from" => 0.2, "band" => 0.6, "levels" => 12, "soft" => 4, _ => s.Usual * 2.4,
        };
        var cases = PixelEffects.All.SelectMany(e => e.Settings.Where(s => s.Name != "seed").Select(s => (Effect: e.Name, s.Name, To: Far(e.Name, s)))).ToList();
        string Json(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var scenes = new List<string>();
        foreach (var (effect, name, to) in cases)
        {
            scenes.Add(Scene($$"""{ "type": "adjust", "effect": "{{effect}}", "enter": "none", "moves": [ { "at": 0.2, "seconds": 1, "settings": { "{{name}}": {{Json(to)}} } } ] }"""));
            scenes.Add(Scene($$"""{ "type": "adjust", "effect": "{{effect}}", "enter": "none", "settings": { "{{name}}": {{Json(to)}} } }"""));
            scenes.Add(Scene($$"""{ "type": "adjust", "effect": "{{effect}}", "enter": "none" }"""));
        }
        var c = Video(scenes);
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        int Frame(int scene, double at) => (int)Math.Round((t.Starts[scene] + at) * Fps);
        var wrong = new List<string>();
        for (int i = 0; i < cases.Count; i++)
        {
            var (effect, name, _) = cases[i];
            var (described, drawn) = await r.BothAsync(Frame(i * 3, 0.7));
            if (described is null || !described.AsSpan().SequenceEqual(drawn)) wrong.Add($"{effect}.{name}: described and drawn differ on the way");
            // Once there it is as if it had been given so (where it does not run by the video's time or its own past).
            if (!PixelEffectWork.Moves(effect))
            {
                int off = Differ(await r.RenderAsync(Frame(i * 3, 1.6)), await r.RenderAsync(Frame(i * 3 + 1, 1.6)), 1);
                if (off > 0) wrong.Add($"{effect}.{name}: {off} pixels are not as given in the end");
            }
            int seen = Differ(await r.RenderAsync(Frame(i * 3 + 1, 1.6)), await r.RenderAsync(Frame(i * 3 + 2, 1.6)), 3);
            // The two scenes of an effect that moves by the video's time are at different times: give those the same one below.
            if (!PixelEffectWork.Moves(effect) && seen < 60) wrong.Add($"{effect}.{name}: changes nothing ({seen})");
        }
        // For effects that move on their own: the same moments, with and without the setting.
        foreach (var (effect, name, to) in cases.Where(x => PixelEffectWork.Moves(x.Effect)))
        {
            using var with = Drawer(new CompositionTimeline(Video(new[] { Scene($$"""{ "type": "adjust", "effect": "{{effect}}", "enter": "none", "settings": { "{{name}}": {{Json(to)}} } }""") })));
            using var without = Drawer(new CompositionTimeline(Video(new[] { Scene($$"""{ "type": "adjust", "effect": "{{effect}}", "enter": "none" }""") })));
            int seen = 0;
            foreach (int frame in new[] { 6, 21, 33, 47, 58 }) seen += Differ(await with.RenderAsync(frame), await without.RenderAsync(frame), 2);
            _output.WriteLine($"{effect}.{name}: {seen}");
            if (seen < 60) wrong.Add($"{effect}.{name}: changes nothing ({seen})");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void A_moving_setting_starts_where_it_is_and_the_next_movement_takes_over()
    {
        var s = new Scene { Kind = SceneKind.Card, Title = "x", Seconds = 6, Elements = new() { new Element { Type = ElementType.Adjust, Effect = "motion-blur", Enter = new Entrance { Kind = "none" }, Settings = new() { ["size"] = 20 }, Moves = new()
        {
            new ElementMove { At = new Moment { Seconds = 1 }, Seconds = 1, Ease = new Ease { Name = "line" }, Settings = new() { ["size"] = 60, ["angle"] = 90 } },
            new ElementMove { At = new Moment { Seconds = 3 }, Seconds = 1, Ease = new Ease { Name = "line" }, By = true, Back = true, Settings = new() { ["size"] = 40 } },
        } } } };
        var m = Elements.Plan(s, Array.Empty<TimedWord>(), 16 / 9.0)!.Items[0].Motion;
        Assert.Null(m.Named("size", 0.9));      // not begun: as given in the settings
        Assert.Equal(40, m.Named("size", 1.5)!.Value, 6);
        Assert.Equal(45, m.Named("angle", 1.5)!.Value, 6);      // from its usual 0
        Assert.Equal(60, m.Named("size", 2.5)!.Value, 6);
        Assert.Equal(100, m.Named("size", 4)!.Value, 6);
        Assert.Equal(80, m.Named("size", 4.5)!.Value, 6);
        Assert.Equal(60, m.Named("size", 5.5)!.Value, 6);
        Assert.True(m.Changes("SIZE"));
        Assert.False(m.Changes("x"));
    }

    [Fact]
    public void Settings_that_an_effect_does_not_have_are_named()
    {
        string One(Element e, bool pointer = false)
        {
            var s = new Scene { Kind = SceneKind.Image, Image = Lake(), Seconds = 3, Elements = new() { e } };
            if (pointer) s.Overlays.Add(new Overlay { Type = OverlayType.Pointer, X = 10, Y = 10, ToX = 200, ToY = 100, Start = 0.2 });
            return string.Join("|", new VideoComposition { Scenes = { s } }.Validate());
        }
        Assert.Contains("the effect \"blur\" has no setting \"radius\"; it has size", One(new Element { Type = ElementType.Adjust, Effect = "blur", Settings = new() { ["radius"] = 3 } }), StringComparison.Ordinal);
        Assert.Contains("the effect \"sepia\" has no settings", One(new Element { Type = ElementType.Adjust, Effect = "sepia", Settings = new() { ["size"] = 3 } }), StringComparison.Ordinal);
        Assert.Contains("move 1: the effect \"lens\" has no setting \"radius\"", One(new Element { Type = ElementType.Adjust, Effect = "lens", Moves = new() { new ElementMove { Settings = new() { ["radius"] = 3 } } } }), StringComparison.Ordinal);
        Assert.Contains("they are for an \"adjust\"", One(new Element { Type = ElementType.Text, Text = "x", Moves = new() { new ElementMove { Settings = new() { ["size"] = 3 } } } }), StringComparison.Ordinal);
        Assert.Contains("the effect \"shader\" needs \"shader\"", One(new Element { Type = ElementType.Adjust, Effect = "shader" }), StringComparison.Ordinal);
        Assert.Contains("\"shader\" is for an \"adjust\"", One(new Element { Type = ElementType.Adjust, Effect = "sepia", Shader = new OwnShader { File = "own.hlsl" } }), StringComparison.Ordinal);
        Assert.Contains("\"pointer\" goes where the pointer goes, and this scene has none", One(new Element { Type = ElementType.Adjust, Effect = "lens", With = "pointer" }), StringComparison.Ordinal);
        Assert.Contains("cannot be \"behind\"", One(new Element { Type = ElementType.Text, Text = "x", With = "pointer", Behind = true }, pointer: true), StringComparison.Ordinal);
        Assert.Equal("", One(new Element { Type = ElementType.Adjust, Effect = "lens", With = "pointer", Settings = new() { ["scale"] = 2 } }, pointer: true));
        // An element of that name is meant before the pointer.
        var both = new Scene { Kind = SceneKind.Card, Title = "x", Seconds = 3, Elements = new() { new Element { Type = ElementType.Badge, Text = "1", Id = "pointer", X = 0.3 }, new Element { Type = ElementType.Text, Text = "y", With = "pointer" } } };
        Assert.Empty(new VideoComposition { Scenes = { both } }.Validate());
        Assert.NotNull(Elements.Plan(both, Array.Empty<TimedWord>(), 1.7)!.Items[1].Leader);
    }

    [Fact]
    public async Task An_effects_point_is_where_its_element_is_and_goes_with_what_it_follows()
    {
        string Lens(string how) => $$"""{ "type": "adjust", "effect": "lens", "enter": "none", {{how}} }""";
        const string badge = """{ "type": "badge", "id": "b", "text": "1", "enter": "none", "x": 0.2, "y": 0.3, "moves": [ { "at": 0, "seconds": 1, "x": 0.6, "y": 0.7, "ease": "line" } ] }""";
        const string zoom = """, "camera": { "moves": [ { "at": 0, "seconds": 0.1, "scale": 2, "x": 0.5, "y": 0.5 } ] }""";
        var c = Video(new[]
        {
            Scene(Lens("""  "settings": { "x": 0.3, "y": 0.4 } """)), Scene(Lens(""" "x": 0.3, "y": 0.4 """)),
            Scene(badge + ", " + Lens(""" "with": "b" """)), Scene(badge + ", " + Lens(""" "settings": { "x": 0.4, "y": 0.5 } """)),
            Scene(badge + ", " + Lens(""" "with": "b", "x": 0.1 """)), Scene(badge + ", " + Lens(""" "settings": { "x": 0.5, "y": 0.5 } """)),
            Scene(Lens(""" "moves": [ { "at": 0, "seconds": 1, "x": 0.8, "y": 0.6, "ease": "line" } ] """)), Scene(Lens(""" "settings": { "x": 0.65, "y": 0.55 } """)),
            // Through a camera that has come twice as close, the badge at 0.4 stands at 0.3: (0.4 - 0.5) x 2 + 0.5.
            Scene(badge + ", " + Lens(""" "with": "b" """), zoom), Scene(badge + ", " + Lens(""" "settings": { "x": 0.3, "y": 0.5 } """), zoom),
            // A shape: the rush goes toward its middle.
            Scene("""{ "type": "adjust", "effect": "rush", "enter": "none", "x": 0.7, "y": 0.4, "width": 0.3, "height": 0.5 }"""), Scene("""{ "type": "adjust", "effect": "rush", "enter": "none", "x": 0.7, "y": 0.4, "width": 0.3, "height": 0.5, "settings": { "x": 0.7, "y": 0.4 } }"""),
        });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        for (int i = 0; i < c.Scenes.Count; i += 2)
        {
            byte[] one = await r.RenderAsync((int)Math.Round((t.Starts[i] + 0.5) * Fps)), two = await r.RenderAsync((int)Math.Round((t.Starts[i + 1] + 0.5) * Fps));
            Assert.True(Differ(one, two, 2) == 0, $"scene {i}: {Differ(one, two, 2)} pixels differ");
            var (described, drawn) = await r.BothAsync((int)Math.Round((t.Starts[i] + 0.5) * Fps));
            Assert.NotNull(described);
            Assert.Equal(described, drawn);
        }
    }

    [Fact]
    public async Task A_lens_and_a_ring_go_with_the_pointer_and_are_gone_when_it_is()
    {
        const string pointer = """, "overlays": [ { "type": "pointer", "x": 120, "y": 90, "toX": 500, "toY": 250, "start": 0.3, "end": 2.4 } ]""";
        const string ring = """{ "type": "shape", "shape": "circle", "with": "pointer", "enter": "none", "width": 0.12, "height": 0.2, "color": "#FF00FF", "fill": "none" }""";
        var c = Video(new[]
        {
            Scene("", "", 3), Scene("", pointer, 3),
            Scene("""{ "type": "adjust", "effect": "lens", "with": "pointer", "settings": { "size": 0.16, "scale": 1.6 } }""", pointer, 3),
            Scene(ring, pointer, 3),
        });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        async Task<byte[]> At(int scene, double at) => await r.RenderAsync((int)Math.Round((t.Starts[scene] + at) * Fps));
        var places = new List<(double X, double Y)>();
        foreach (double at in new[] { 0.9, 1.4, 1.9 })
        {
            // The pointer's tip is the top left corner of what it changes; the ring's middle is on it, and so is the lens's.
            var bare = await At(1, at);
            var tip = Where(await At(0, at), bare, 40);
            var round = Where(bare, await At(3, at), 40);
            _output.WriteLine($"{at}: tip {tip}, ring {round}");
            Assert.InRange((round.X0 + round.X1) / 2.0 - tip.X0, -3, 6);
            Assert.InRange((round.Y0 + round.Y1) / 2.0 - tip.Y0, -3, 6);
            var glass = Where(bare, await At(2, at), 24);
            Assert.InRange((glass.X0 + glass.X1) / 2.0 - tip.X0, -8, 10);
            places.Add((tip.X0, tip.Y0));
            var (described, drawn) = await r.BothAsync((int)Math.Round((t.Starts[2] + at) * Fps));
            Assert.Equal(described, drawn);
        }
        Assert.True(places[2].X - places[0].X > 100, "the pointer goes somewhere");
        // A pointer that comes late: the lens is there when it is, and not before.
        const string late = """, "overlays": [ { "type": "pointer", "x": 120, "y": 90, "toX": 500, "toY": 250, "start": 2, "end": 3.4 } ]""";
        // (A card between them, so the second pointer does not carry on from the first.)
        var c2 = Video(new[] { Scene("", "", 4), Scene("", late, 4), """{ "kind": "card", "title": "Between", "seconds": 2 }""", Scene("""{ "type": "adjust", "effect": "lens", "with": "pointer", "enter": "none" }""", late, 4) });
        var t2 = new CompositionTimeline(c2);
        using var r2 = Drawer(t2);
        var there = new List<bool>();
        for (double at = 0.1; at < 3.9; at += 0.4)
        {
            async Task<byte[]> Now(int scene) => await r2.RenderAsync((int)Math.Round((t2.Starts[scene] + at) * Fps));
            byte[] pointed = await Now(1);
            there.Add(Differ(await Now(0), pointed, 1) > 0);
            Assert.Equal(there[^1], Differ(pointed, await Now(3), 1) > 0);
        }
        Assert.Contains(false, there);
        Assert.Contains(true, there);
    }

    [Fact]
    public async Task A_light_fades_as_it_leaves_the_picture_and_takes_the_colour_given()
    {
        string One(string effect, double x, string more = "") => Scene($$"""{ "type": "adjust", "effect": "{{effect}}", "enter": "none", "settings": { "x": {{x.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "y": 0.4 }{{more}} }""");
        var c = Video(new[] { Scene("") }.Concat(new[] { "flare", "streaks" }.SelectMany(e => new[] { One(e, 0.97), One(e, 1.03), One(e, 1.3), One(e, 0.5, ", \"color\": \"#FF0000\"") })));
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        async Task<byte[]> At(int scene) => await r.RenderAsync((int)Math.Round((t.Starts[scene] + 1) * Fps));
        var bare = await At(0);
        double Lit(byte[] f, int channel) { double s = 0; for (int i = channel; i < f.Length; i += 4) s += f[i] - bare[i]; return s / (W * H); }
        for (int e = 0; e < 2; e++)
        {
            byte[] inside = await At(1 + e * 4), past = await At(2 + e * 4), gone = await At(3 + e * 4), red = await At(4 + e * 4);
            Assert.True(Lit(inside, 1) > Lit(past, 1) * 1.3 && Lit(past, 1) > 0.05, $"{Lit(inside, 1):0.00} {Lit(past, 1):0.00}");
            Assert.Equal(bare, gone);
            Assert.True(Lit(red, 2) > 0.3 && Lit(red, 1) == 0 && Lit(red, 0) == 0, $"{Lit(red, 2)} {Lit(red, 1)} {Lit(red, 0)}");
        }
    }

    [Fact]
    public async Task A_glitch_bursts_at_once_then_by_its_own_times_and_leaves_the_picture_alone_between()
    {
        for (int seed = 1; seed < 5; seed++)
        {
            Assert.Equal(1, GlitchBursts.At(0, seed));
            // Of each turn a third to two thirds is a burst, and its strength stays as it is through it.
            for (int n = 0; n < 40; n++)
            {
                var turn = Enumerable.Range(0, 200).Select(k => GlitchBursts.At(n + k / 200.0, seed)).ToList();
                Assert.InRange(turn.Count(v => v > 0), 69, 132);
                Assert.InRange(turn[0], 0.35, 1);
                Assert.Equal(turn.Count(v => v > 0), turn.TakeWhile(v => v == turn[0]).Count());
            }
        }
        var c = Video(new[] { Scene("", "", 3), Scene("""{ "type": "adjust", "effect": "glitch", "enter": "none", "exit": "none", "at": 0.5, "until": 2.5, "settings": { "speed": 2 } }""", "", 3) });
        var t1 = new CompositionTimeline(c);
        using var r = Drawer(t1);
        var all = GlitchBursts.In(t1, 1).Select(b => (At: b.At - 0.5, b.Seconds)).ToList();
        Assert.Equal(4, all.Count);
        for (int f = 0; f < 90; f++)
        {
            double at = f / (double)Fps, age = at - 0.5;
            bool on = age is >= 0 and < 1.999 && all.Any(b => age >= b.At - 1e-6 && age <= b.At + b.Seconds - 1e-6);
            int off = Differ(await r.RenderAsync(f), await r.RenderAsync((int)Math.Round(t1.Starts[1] * Fps) + f), 2);
            if (all.Any(b => Math.Abs(age - b.At - b.Seconds) < 0.002)) continue;
            Assert.True(on ? off > 400 : off == 0, $"frame {f}: {off}");
        }
    }

    [Fact]
    public async Task Each_mark_of_old_film_tape_and_television_can_be_taken_away()
    {
        async Task<byte[]> One(string effect, string settings) { var t = new CompositionTimeline(Video(new[] { Scene($$"""{ "type": "adjust", "effect": "{{effect}}", "enter": "none", "settings": { {{settings}} } }""") })); using var d = Drawer(t); return await d.RenderAsync(40); }
        var bare = await One("film", """ "dust": 0, "scratches": 0, "flicker": 0, "wobble": 0, "grain": 0, "glow": 0, "brown": 0 """);
        var none = new CompositionTimeline(Video(new[] { Scene("") }));
        using var plain = Drawer(none);
        var picture = await plain.RenderAsync(40);
        // All of it away: only the edges are darker, as an old lens leaves them.
        for (int y = H / 2 - 40; y < H / 2 + 40; y++)
            for (int x = W / 2 - 60; x < W / 2 + 60; x++) for (int k = 0; k < 3; k++) Assert.InRange(bare[(y * W + x) * 4 + k] - picture[(y * W + x) * 4 + k], -1, 1);
        // The warm light is warm, and only beside what is bright.
        var warm = await One("film", """ "dust": 0, "scratches": 0, "flicker": 0, "wobble": 0, "grain": 0, "glow": 1, "brown": 0 """);
        double red = 0, blue = 0;
        for (int i = 0; i < bare.Length; i += 4) { red += warm[i + 2] - bare[i + 2]; blue += warm[i] - bare[i]; Assert.True(warm[i + 2] >= bare[i + 2]); }
        Assert.True(red > blue * 4 && red > W * H * 0.3, $"{red} {blue}");
        // Tape and television with nothing of their own.
        Assert.True(Differ(await One("tape", """ "bleed": 0, "soft": 0, "noise": 0 """), picture, 14) < W * H / 50);
        var flat = await One("tv", """ "lines": 0, "curve": 0, "glow": 0 """);
        var round = await One("tv", """ "lines": 0, "curve": 1.5, "glow": 0 """);
        static int Black(byte[] f) => Enumerable.Range(0, W * H).Count(i => f[i * 4] + f[i * 4 + 1] + f[i * 4 + 2] < 12);
        Assert.True(Black(round) > Black(flat) + W * H / 60, $"{Black(round)} {Black(flat)}");
    }

    [Fact]
    public async Task An_accent_word_shines_only_when_asked_and_its_letters_stay_as_they_are()
    {
        string Card(string more) => $$"""{ "kind": "card", "title": "One *bright* word", "seconds": 3, "transition": "cut"{{more}} }""";
        string Text(string more) => $$"""{ "kind": "card", "seconds": 3, "transition": "cut", "elements": [ { "type": "text", "text": "One bright word", "size": 1.6{{more}} } ] }""";
        var c = Video(new[] { Card(""), Card(""", "accentGlow": 1"""), Text(""), Text(""", "phrases": [ { "text": "bright", "at": 0.5, "how": "glow" } ]""") });
        c.Brand.Accent = "#F5C23D";
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        async Task<byte[]> At(int scene, double at) => await r.RenderAsync((int)Math.Round((t.Starts[scene] + at) * Fps));
        foreach (int i in new[] { 0, 2 })
        {
            Assert.Equal(0, Differ(await At(i, 0.2), await At(i + 1, 0.2), 1));      // before its words are in: nothing
            byte[] before = await At(i, 2.6), lit = await At(i + 1, 2.6);
            var (x0, y0, x1, y1) = Where(before, lit, 3);
            Assert.True(x1 - x0 > 60 && x1 - x0 < W * 0.6 && y1 - y0 < H * 0.4, $"{x0} {y0} {x1} {y1}");   // round the one word
            // Light is only added (a text with a phrase is drawn word by word, which moves its edges by a part of a pixel).
            if (i == 0) for (int k = 0; k < lit.Length; k += 4) Assert.True(lit[k + 2] >= before[k + 2] - 1, $"{lit[k + 2]} was {before[k + 2]} at {k / 4 % W}, {k / 4 / W}");
            var (described, drawn) = await r.BothAsync((int)Math.Round((t.Starts[i + 1] + 1.2) * Fps));
            Assert.Equal(described, drawn);
        }
        Assert.Contains("\"canvas.accentGlow\" must be 0 to 1.", new VideoComposition { Canvas = new CanvasLayer { AccentGlow = 2 }, Scenes = { new Scene { Kind = SceneKind.Card, Title = "x", Seconds = 2 } } }.Validate());
    }
}
