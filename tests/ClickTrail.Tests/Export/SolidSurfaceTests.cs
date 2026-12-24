using System.IO;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests;

/// <summary>Surfaces of 3D shapes: pictures, patterns, bumps, light from all round, the looks, and shader files; measured on the points of small pictures.</summary>
public sealed class SolidSurfaceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ClickTrail.Tests", "surfaces-" + Guid.NewGuid().ToString("N"));
    public SolidSurfaceTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private static readonly FigureInks White = new("#FFFFFF", "#2563EB", true), Dark = new("#0F172A", "#60A5FA", false);

    /// <summary>A square of 2 by 2 that is looked at straight from the front, and fills the middle of the picture.</summary>
    private static SolidFrame Front(SolidDress? dress, string colour = "#FFFFFF", SolidMaterial? material = null, SolidLook look = SolidLook.Drawing, SolidMesh? mesh = null, double glow = 0, SolidSurround? around = null, double lamp = 1, V3? from = null) => new()
    {
        Look = look, Camera = new SolidCameraNow(new(0, -8, 0), V3.Zero, 26, 8, 0), Lamps = new[] { new SolidLamp(from ?? new(-3, -9, 4), V3.Zero, ("#FFFFFF", "#FFFFFF", 1), lamp) }, Room = (V3.Zero, 2), Glow = glow, Around = around,
        Parts = new[] { new SolidPart(mesh ?? SolidMapping.Of(SolidShapes.Box(2, 2, 2), SolidForm.Box, 1, (1, 1), null, 0), Placing.Same) { Color = (colour, colour, 1), Material = material ?? SolidMaterial.Plain, Dress = dress } },
    };

    private const int W = 240, H = 240;
    private static byte[] Draw(SolidFrame f, FigureInks? inks = null, bool software = true, double unit = 0.2) { var p = SolidPainter.Picture(f, W, H, inks ?? White, unit, null, software); Assert.True(p is not null, Why()); return p!; }
    private static string Why() => string.Join(" | ", (string?[])typeof(SolidPainter).GetField("Failed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!);
    /// <summary>The colour round a place of the front side: across and up from 0 to 1.</summary>
    private static (double R, double G, double B, double A) At(byte[] p, double u, double v, int wide = 2)
    {
        var (x, y, _) = new SolidCameraNow(new(0, -8, 0), V3.Zero, 26, 8, 0).See(new V3(u * 2 - 1, -1, v * 2 - 1), 1);
        double r = 0, g = 0, b = 0, a = 0;
        int n = 0;
        for (int j = -wide; j <= wide; j++) for (int i = -wide; i <= wide; i++) { int o = (((int)(y * H) + j) * W + (int)(x * W) + i) * 4; b += p[o]; g += p[o + 1]; r += p[o + 2]; a += p[o + 3]; n++; }
        return (r / n, g / n, b / n, a / n);
    }

    [Fact]
    public void Every_shader_for_surfaces_is_built()
    {
        foreach (string name in SolidShaders.Dressing) Assert.NotEmpty(SolidShaders.Of(name));
        Assert.NotEmpty(OwnShaders.Given);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_picture_lies_upright_on_a_side(bool software)
    {
        // Red upper left, green upper right, blue lower left, yellow lower right.
        string file = ModelSamples.Picture(_folder, "four.png", 128, 128, (x, y) => y < 0.5 ? x < 0.5 ? (0.9, 0.1, 0.1) : (0.1, 0.8, 0.1) : x < 0.5 ? (0.1, 0.1, 0.9) : (0.9, 0.9, 0.1));
        var p = Draw(Front(new SolidDress { Picture = SolidPicture.FromFile(file) }), software: software);
        var (a, b, c, d) = (At(p, 0.25, 0.75), At(p, 0.75, 0.75), At(p, 0.25, 0.25), At(p, 0.75, 0.25));
        Assert.True(a.R > a.G * 2 && a.R > a.B * 2, $"upper left {a}");
        Assert.True(b.G > b.R * 1.8 && b.G > b.B * 1.8, $"upper right {b}");
        Assert.True(c.B > c.R * 2 && c.B > c.G * 2, $"lower left {c}");
        Assert.True(d.R > d.B * 1.8 && d.G > d.B * 1.8, $"lower right {d}");
    }

    private static double Grey((double R, double G, double B, double A) c) => c.R * 0.3 + c.G * 0.59 + c.B * 0.11;
    private string Checks(string name, int squares) => ModelSamples.Picture(_folder, name, 512, 512, (x, y) => ((int)(x * squares) + (int)(y * squares)) % 2 == 0 ? (1, 1, 1) : (0, 0, 0));

    [Fact]
    public void Pictures_are_sharp_when_near_and_calm_when_far()
    {
        // Squares much smaller than a point of the picture come together in one even grey: they do not glitter.
        var fine = Draw(Front(new SolidDress { Picture = SolidPicture.FromFile(Checks("fine.png", 256)) }));
        List<double> Greys(byte[] p) => Enumerable.Range(0, 60).Select(k => Grey(At(p, 0.2 + k * 0.01, 0.31 + k * 0.007, 0))).ToList();
        var greys = Greys(fine);
        // Even a surface of one colour has the grain of its light: the squares add nothing to it.
        double Jump(List<double> g) => g.Zip(g.Skip(1), (a, b) => Math.Abs(a - b)).Max();
        double jump = Jump(greys), plain = Jump(Greys(Draw(Front(new SolidDress { Picture = SolidPicture.FromFile(ModelSamples.Picture(_folder, "half.png", 16, 16, (_, _) => (0.735, 0.735, 0.735))) }))));
        // Tests take few looks at each point; without smaller copies of the picture it would go from 0 to 255.
        Assert.True(jump < plain + 40, $"from one point to the next it changes by {jump:0}, one colour by {plain:0} (of {greys.Min():0} to {greys.Max():0})");
        Assert.InRange(greys.Average(), 90, 215);
        // Large ones have edges of two or three points.
        var large = Draw(Front(new SolidDress { Picture = SolidPicture.FromFile(Checks("large.png", 4)) }));
        var (left, _, _) = new SolidCameraNow(new(0, -8, 0), V3.Zero, 26, 8, 0).See(new V3(-1, -1, -0.25), 1);
        var (right, y, _) = new SolidCameraNow(new(0, -8, 0), V3.Zero, 26, 8, 0).See(new V3(1, -1, -0.25), 1);
        var row = Enumerable.Range((int)(left * W) + 3, (int)((right - left) * W) - 6).Select(x => (double)large[((int)(y * H) * W + x) * 4 + 1]).ToList();
        double low = row.Min(), high = row.Max();
        int between = row.Count(v => v > low + (high - low) * 0.15 && v < high - (high - low) * 0.15);
        Assert.True(high - low > 120 && between <= 9, $"{between} points between dark and light in three edges");
        // Four times across is four times as many.
        var tiled = Draw(Front(new SolidDress { Picture = SolidPicture.FromFile(Checks("two.png", 2)) }, mesh: SolidMapping.Of(SolidShapes.Box(2, 2, 2), SolidForm.Box, 1, (4, 4), null, 0)));
        int turns = 0;
        bool? was = null;
        for (int k = 0; k < 160; k++) { bool on = Grey(At(tiled, 0.02 + k * 0.006, 0.06, 0)) > 110; if (was is { } w && w != on) turns++; was = on; }
        Assert.Equal(7, turns);
    }

    [Fact]
    public void Heights_and_ways_of_a_picture_are_seen_in_the_light()
    {
        // The lamp stands at the left, above: what leans to it is lighter, what leans away is darker.
        V3 side = new(-9, -7, 6);
        double Seen(SolidDress d) => Grey(At(Draw(Front(d with { Strength = 1 }, "#A0A0A0", from: side)), 0.5, 0.5, 12));
        SolidDress Way(string name, double r, double g) => new() { Normal = SolidPicture.FromFile(ModelSamples.Picture(_folder, name, 16, 16, (_, _) => (r, g, 0.93))) };
        double flat = Seen(new SolidDress { Picture = SolidPicture.FromFile(ModelSamples.Picture(_folder, "white.png", 16, 16, (_, _) => (1, 1, 1))) });
        Assert.True(Seen(Way("left.png", 0.25, 0.5)) > flat + 6, "a way to the left is lighter");
        Assert.True(Seen(Way("right.png", 0.75, 0.5)) < flat - 6, "a way to the right is darker");
        Assert.True(Seen(Way("up.png", 0.5, 0.75)) > flat + 3, "a way up is lighter");
        Assert.True(Seen(Way("down.png", 0.5, 0.25)) < flat - 3, "a way down is darker");
        SolidDress Ramp(string name, Func<double, double, double> high) => new() { Bump = SolidPicture.FromFile(ModelSamples.Picture(_folder, name, 256, 256, (x, y) => { double v = high(x, y); return (v, v, v); })) };
        double Bumped(SolidDress d) => Grey(At(Draw(Front(d with { Strength = 3 }, "#A0A0A0", from: side)), 0.5, 0.5, 12));
        Assert.True(Bumped(Ramp("rises.png", (x, _) => x)) > Bumped(Ramp("falls.png", (x, _) => 1 - x)) + 4, "what rises to the right leans to the left");
        Assert.True(Bumped(Ramp("high.png", (_, y) => y)) > Bumped(Ramp("deep.png", (_, y) => 1 - y)) + 4, "what rises downwards leans up");
    }

    [Fact]
    public void Patterns_are_where_they_should_be()
    {
        byte[] Of(string name, double size) => Draw(Front(new SolidDress { Pattern = SolidPatterns.Named(name)!.Number, ColorA = "#FFFFFF", ColorB = "#000000", Size = size, Strength = 0 }, mesh: SolidMapping.Of(SolidShapes.Box(2, 2, 2), SolidForm.Box, 1, (1, 1), size, 0)));
        // Checks of one unit on a side of two: a light and a dark one, and the other way round above.
        var p = Of("checks", 1);
        bool[] light = new[] { (0.25, 0.25), (0.75, 0.25), (0.25, 0.75), (0.75, 0.75) }.Select(a => Grey(At(p, a.Item1, a.Item2)) > 110).ToArray();
        Assert.True(light[0] == light[3] && light[1] == light[2] && light[0] != light[1], string.Join(",", light));
        // Stripes change across and stay the same along.
        var s = Of("stripes", 0.5);
        var across = Enumerable.Range(0, 40).Select(k => Grey(At(s, 0.03 + k * 0.024, 0.5, 0)) > 110).ToList();
        var along = Enumerable.Range(0, 40).Select(k => Grey(At(s, 0.5, 0.03 + k * 0.024, 0)) > 110).ToList();
        Assert.True(across.Distinct().Count() == 2 != (along.Distinct().Count() == 2), "stripes run one way");
        // All of them show both colours, and are the same each time; another seed is another noise.
        foreach (var known in SolidPatterns.Names)
        {
            var one = Of(known, 0.6);
            var greys = Enumerable.Range(0, 400).Select(k => Grey(At(one, 0.05 + k % 20 * 0.045, 0.05 + k / 20 * 0.045, 0))).ToList();
            Assert.True(greys.Max() - greys.Min() > 60, $"{known}: from {greys.Min():0} to {greys.Max():0}");
            Assert.Equal(one, Of(known, 0.6));
        }
        SolidDress Noise(int seed) => new() { Pattern = 3, ColorA = "#FFFFFF", ColorB = "#000000", Size = 0.6, Seed = seed };
        Assert.NotEqual(Draw(Front(Noise(1))), Draw(Front(Noise(2))));
    }

    [Fact]
    public void A_picture_of_a_room_is_read_and_lights_from_its_sides()
    {
        foreach (bool packed in new[] { true, false })
        {
            var room = SolidSurroundings.Of(new SolidAround { File = ModelSamples.Room(_folder, $"room{packed}.hdr", packed, 512, 256) }, out var wrong);
            Assert.Null(wrong);
            Assert.Equal((512, 256), (room!.Width, room.Height));
            for (int y = 4; y < 256; y += 27)
                for (int x = 3; x < 512; x += 41)
                {
                    var (r, g, b) = ModelSamples.RoomAt((x + 0.5) / 512, (y + 0.5) / 256);
                    int o = (y * 512 + x) * 3;
                    double most = Math.Max(r, Math.Max(g, b)) / 40 + 0.01;
                    Assert.InRange(room.Light[o], r - most, r + most);
                    Assert.InRange(room.Light[o + 1], g - most, g + most);
                    Assert.InRange(room.Light[o + 2], b - most, b + most);
                }
        }
        // An ordinary picture: red at the left, blue at the right. A white ball is lit red from the left, and a mirror shows red there.
        var wide = ModelSamples.Picture(_folder, "wide.png", 128, 64, (x, _) => x < 0.5 ? (0.9, 0.05, 0.05) : (0.05, 0.05, 0.9));
        var room2 = SolidSurroundings.Of(new SolidAround { File = wide }, out var why);
        Assert.Null(why);
        foreach (var material in new[] { SolidMaterial.Plain, SolidMaterial.Named("metal")! with { Rough = 0.05 } })
        {
            // (Not so much light that it turns white.)
            var p = Draw(Front(null, "#FFFFFF", material, SolidLook.Realistic, SolidShapes.Ball(), around: new SolidSurround(room2!, 0, 0.3), lamp: 0.0001));
            var (left, right) = (At(p, 0.2, 0.5), At(p, 0.8, 0.5));
            // Light spreads on a dull ball; a mirror shows the sides as they are.
            double more = material == SolidMaterial.Plain ? 1.12 : 1.3;
            Assert.True(left.R > left.B * more, $"{material.Name}: at the left {left}");
            Assert.True(right.B > right.R * more, $"{material.Name}: at the right {right}");
            // Turned half round, the sides are changed.
            var back = Draw(Front(null, "#FFFFFF", material, SolidLook.Realistic, SolidShapes.Ball(), around: new SolidSurround(room2!, 180, 0.3), lamp: 0.0001));
            Assert.True(At(back, 0.2, 0.5).B > At(back, 0.2, 0.5).R * more, $"{material.Name}, turned: {At(back, 0.2, 0.5)}");
        }
        foreach (var name in SolidSurroundings.Names)
        {
            var made = SolidSurroundings.Of(new SolidAround { Room = name }, out _)!;
            Assert.All(made.Light, v => Assert.True(float.IsFinite(v) && v >= 0));
            Assert.True(made.Brightest.Way.Z > 0, $"{name}: its light comes from above");
        }
    }

    [Fact]
    public void Wrong_files_of_surroundings_are_told()
    {
        string Wrong(string name, byte[] bytes) { var path = Path.Combine(_folder, name); File.WriteAllBytes(path, bytes); Assert.Null(SolidSurroundings.Of(new SolidAround { File = path }, out var why)); return why!; }
        Assert.Contains("\"cut.hdr\"", Wrong("cut.hdr", File.ReadAllBytes(ModelSamples.Room(_folder, "whole.hdr", true, 128, 64))[..200]), StringComparison.Ordinal);
        Assert.Contains("\"text.hdr\"", Wrong("text.hdr", "hello"u8.ToArray()), StringComparison.Ordinal);
        Assert.Contains("\"text.png\"", Wrong("text.png", "hello"u8.ToArray()), StringComparison.Ordinal);
        Assert.Null(SolidSurroundings.Of(new SolidAround { Room = "windw" }, out var near));
        Assert.Contains("did you mean \"window\"", near, StringComparison.Ordinal);
        Assert.Null(SolidSurroundings.Of(new SolidAround { File = Path.Combine(_folder, "none.hdr") }, out var none));
        Assert.Contains("not found", none, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cartoon_has_few_shades_and_dark_lines()
    {
        foreach (var inks in new[] { White, Dark })
        {
            var p = Draw(Front(null, "#2563EB", look: SolidLook.Cartoon, mesh: SolidShapes.Ball()), inks);
            var shades = new Dictionary<int, int>();
            int all = 0;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int o = (y * W + x) * 4;
                    if (p[o + 3] < 250 || Math.Pow((x - W / 2.0) / 52, 2) + Math.Pow((y - H / 2.0) / 52, 2) > 1) continue;
                    int grey = (int)(p[o] * 0.11 + p[o + 1] * 0.59 + p[o + 2] * 0.3) / 6;
                    shades[grey] = shades.GetValueOrDefault(grey) + 1;
                    all++;
                }
            double most = shades.Values.OrderByDescending(v => v).Take(4).Sum() / (double)all;
            Assert.True(all > 4000 && most > 0.75, $"{most:P0} of {all} points are in the four most used shades");
        }
        // The line round it is dark on dark paper too.
        var d = Draw(Front(null, "#F5C23D", look: SolidLook.Cartoon), Dark, unit: 1);
        var (ex, ey, _) = new SolidCameraNow(new(0, -8, 0), V3.Zero, 26, 8, 0).See(new V3(-1, -1, 0), 1);
        double darkest = Enumerable.Range((int)(ex * W) - 4, 9).Select(x => { int o = ((int)(ey * H) * W + x) * 4; return p2(d, o); }).Min();
        static double p2(byte[] p, int o) => p[o + 3] < 200 ? 999 : p[o] * 0.11 + p[o + 1] * 0.59 + p[o + 2] * 0.3;
        Assert.True(darkest < 70, $"the line is {darkest:0}");
    }

    [Fact]
    public void Light_of_its_own_keeps_its_colour_and_reaches_past_the_edge()
    {
        foreach (var inks in new[] { White, Dark })
        {
            SolidFrame Of(double glow) => Front(glow > 0 ? new SolidDress { Glow = "own", GlowStrength = glow } : null, "#38BDF8", mesh: SolidShapes.Ball(), glow: glow > 0 ? 1 : 0);
            var (lit, plain) = (Draw(Of(1.6), inks), Draw(Of(0), inks));
            var c = At(lit, 0.5, 0.5);
            Assert.True(c.B > c.G + 12 && c.G > c.R + 40, $"its colour stays: {c}");
            Assert.True(Grey(At(lit, 0.75, 0.3)) > Grey(At(plain, 0.75, 0.3)) + 10, "it is brighter than the same without light");
            // Beside it there is light that gets less with the way, and none without it.
            double Beside(byte[] p, double by) => At(p, 1 + by, 0.5).A;
            Assert.True(Beside(lit, 0.06) > Beside(lit, 0.25) && Beside(lit, 0.06) > 20, $"{Beside(lit, 0.06):0}, {Beside(lit, 0.25):0}");
            Assert.True(Beside(plain, 0.06) < 4, $"{Beside(plain, 0.06):0}");
        }
    }

    [Fact]
    public void Frosted_glass_softens_what_is_behind_it()
    {
        // Stripes behind a pane: through clear glass they are seen, through frosted glass only guessed.
        double Contrast(string material)
        {
            var glass = SolidMaterial.Named(material)!;
            var f = new SolidFrame
            {
                Look = SolidLook.Drawing, Camera = new SolidCameraNow(new(0, -8, 0), V3.Zero, 26, 8, 0), Lamps = new[] { new SolidLamp(new(-3, -9, 4), V3.Zero, ("#FFFFFF", "#FFFFFF", 1)) }, Room = (V3.Zero, 2),
                Parts = new[]
                {
                    new SolidPart(SolidMapping.Of(SolidShapes.Box(3, 0.4, 3), SolidForm.Box, 1, (1, 1), 0.5, 0), Placing.Same with { At = new V3(0, 1.2, 0) }) { Color = ("#FFFFFF", "#FFFFFF", 1), Lines = 0, Dress = new SolidDress { Pattern = SolidPatterns.Named("stripes")!.Number, ColorA = "#FFFFFF", ColorB = "#101010", Size = 0.5, Strength = 0 } },
                    new SolidPart(SolidShapes.Box(2.4, 0.2, 2.4), Placing.Same) { Color = ("#DCECF3", "#DCECF3", 1), Material = glass, Lines = 0 },
                },
            };
            var p = Draw(f);
            var row = Enumerable.Range(0, 70).Select(k => Grey(At(p, 0.15 + k * 0.01, 0.5, 0))).ToList();
            return row.Max() - row.Min();
        }
        double clear = Contrast("glass"), frosted = Contrast("frosted");
        Assert.True(clear > 80 && frosted < clear * 0.55, $"clear {clear:0}, frosted {frosted:0}");
    }

    [Fact]
    public void Without_graphics_it_is_drawn_plainly_in_its_colours()
    {
        // No pictures on shapes there, but their colour; what is not built yet is not there, and a hologram is seen through.
        byte[] Plain(SolidFrame f) => SolidPlain.Picture(f, W, H, White, 0.2);
        var red = SolidPicture.FromFile(ModelSamples.Picture(_folder, "red.png", 16, 16, (_, _) => (0.9, 0.1, 0.1)));
        var on = At(Plain(Front(new SolidDress { Picture = red }, "#FFFFFF")), 0.5, 0.5);
        Assert.True(on.R > on.G * 2 && on.R > on.B * 2 && on.A > 250, $"{on}");
        var wood = At(Plain(Front(new SolidDress { Pattern = SolidPatterns.Named("wood")!.Number, ColorA = "#D8A668", ColorB = "#9A6233" }, "#FFFFFF")), 0.5, 0.5);
        Assert.True(wood.R > wood.B + 25, $"{wood}");
        var half = Plain(Front(new SolidDress { Scan = new SolidScan(0, 0.06, 1) }, "#808080"));
        Assert.True(At(half, 0.5, 0.25).A > 250 && At(half, 0.5, 0.75).A < 20, $"{At(half, 0.5, 0.25)} {At(half, 0.5, 0.75)}");
        Assert.InRange(At(Plain(Front(null, "#808080", SolidMaterial.Named("hologram"))), 0.5, 0.5).A, 40, 215);
        var own = ShaderFile.Of("float4 Surface(float2 at) { return 1; }", "own.hlsl");
        Assert.NotNull(Plain(Front(new SolidDress { Own = new SolidOwn(own, Array.Empty<ShaderNow>(), Array.Empty<SolidPicture>()) })));
        Assert.Contains("left out", OwnShaders.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hologram_is_seen_through_and_throws_no_shadow()
    {
        SolidFrame Of(string material) => new()
        {
            Look = SolidLook.Drawing, Camera = new SolidCameraNow(new(0, -8, 3), V3.Zero, 26, 8, 0), Lamps = new[] { new SolidLamp(new(-3, -5, 9), V3.Zero, ("#FFFFFF", "#FFFFFF", 1)) }, Room = (V3.Zero, 2), Ground = new SolidGround(-1, V3.Zero, 4),
            Parts = new[] { new SolidPart(SolidShapes.Box(1.4, 1.4, 1.4), Placing.Same with { At = new V3(0, 0, -0.3) }) { Color = ("#38BDF8", "#38BDF8", 1), Material = SolidMaterial.Named(material)!, Lines = 0 } },
        };
        double Dark(byte[] p) { var (x, y, _) = Of("plain").Camera.See(new V3(1.25, 0.35, -1), 1); return p[((int)(y * H) * W + (int)(x * W)) * 4 + 3]; }
        var (solid, ghost) = (Draw(Of("plain")), Draw(Of("hologram")));
        Assert.True(Dark(solid) > 40 && Dark(ghost) < 12, $"shadow of a solid one {Dark(solid):0}, of a hologram {Dark(ghost):0}");
        double middle = Enumerable.Range(-6, 13).Average(k => (double)ghost[((H / 2 + k) * W + W / 2) * 4 + 3]);
        Assert.InRange(middle, 60, 235);
        int o = (H / 2 * W + W / 2) * 4;
        Assert.True(ghost[o] > ghost[o + 2] + 20, "it has its colour");
    }

    [Fact]
    public void What_is_being_built_is_there_only_as_far_as_the_line_has_got()
    {
        foreach (var inks in new[] { White, Dark })
        {
            byte[] Of(double level) => Draw(Front(new SolidDress { Scan = new SolidScan(level, 0.06, 1) }, "#808080", glow: 0.6), inks);
            var half = Of(0);
            Assert.True(At(half, 0.5, 0.2).A > 250, "what is under the line is there");
            Assert.True(At(half, 0.5, 0.85).A < 60, $"what is above it is not: {At(half, 0.5, 0.85)}");
            var (line, under) = (At(half, 0.3, 0.485, 0), At(half, 0.3, 0.15, 0));
            Assert.True(Math.Abs(Grey(line) - Grey(under)) > 12 || line.B > line.R + 25, $"the line is bright: {line} against {under}");
        }
    }

    [Fact]
    public void Waves_run_on_with_the_time_and_still_water_does_not()
    {
        var water = SolidMaterial.Named("water")!;
        byte[] At_(double ripples, double time) => Draw(Front(new SolidDress { Ripples = ripples, Time = time }, "#7DD3FC", water, mesh: SolidShapes.Ball()));
        Assert.NotEqual(At_(1, 0), At_(1, 0.5));
        Assert.Equal(At_(0, 0), At_(0, 0.5));
        Assert.Equal(At_(1, 0.5), At_(1, 0.5));
    }

    [Fact]
    public void A_shader_of_ones_own_colours_the_surface()
    {
        SolidDress Of(string text, double time = 0, params ShaderNow[] values)
        {
            var file = ShaderFile.Of(text, "own.hlsl");
            Assert.Empty(file.Wrong);
            // (How long it takes says nothing here: many other tests run at the same time.)
            Assert.True(OwnShaders.Ready(file, ShaderUse.Surface), OwnShaders.Trial(file, ShaderUse.Surface));
            return new SolidDress { Time = time, Own = new SolidOwn(file, file.Values.Select((v, k) => k < values.Length ? values[k] : new ShaderNow(v.Usual)).ToList(), Array.Empty<SolidPicture>()) };
        }
        // Red goes to the right, green down, as a picture would lie on it.
        var p = Draw(Front(Of("float4 Surface(float2 at) { return float4(at, 0, 1); }")));
        Assert.True(At(p, 0.85, 0.85).R > At(p, 0.15, 0.85).R + 60, "red to the right");
        Assert.True(At(p, 0.15, 0.15).G > At(p, 0.15, 0.85).G + 60, "green downwards");
        // Its place is that on the shape: z up.
        var high = Draw(Front(Of("float4 Surface(float2 at) { return float4(Place.z > 0 ? 1 : 0, 0, Place.x > 0 ? 1 : 0, 1); }")));
        Assert.True(At(high, 0.25, 0.75).R > 200 && At(high, 0.25, 0.25).R < 100 && At(high, 0.75, 0.25).B > 200 && At(high, 0.25, 0.25).B < 100, $"{At(high, 0.25, 0.75)} {At(high, 0.25, 0.25)} {At(high, 0.75, 0.25)}");
        // Its colour is the shape's, its values and the time are as given, and a hole is a hole.
        var same = At(Draw(Front(Of("float4 Surface(float2 at) { return float4(Color, 1); }"), "#2563EB")), 0.5, 0.5);
        var bare = At(Draw(Front(null, "#2563EB")), 0.5, 0.5);
        Assert.True(Math.Abs(same.R - bare.R) < 5 && Math.Abs(same.G - bare.G) < 5 && Math.Abs(same.B - bare.B) < 5, $"{same} and {bare}");
        const string Blend = "float Share_ = 0;\nfloat4 Surface(float2 at) { return float4(lerp(float3(1, 0, 0), float3(0, 0, 1), saturate(Share_ + Time)), 1); }";
        Assert.True(At(Draw(Front(Of(Blend.Replace("Share_", "Much", StringComparison.Ordinal)))), 0.5, 0.5).R > 120, "as in the file");
        Assert.True(At(Draw(Front(Of(Blend.Replace("Share_", "Much", StringComparison.Ordinal), 0, new ShaderNow(new[] { 1.0 })))), 0.5, 0.5).B > 120, "as set");
        Assert.True(At(Draw(Front(Of(Blend.Replace("Share_", "Much", StringComparison.Ordinal), 1))), 0.5, 0.5).B > 120, "by the time");
        var hole = At(Draw(Front(Of("float4 Surface(float2 at) { return float4(1, 1, 1, Place.x < 0 ? 0 : 1); }"))), 0.25, 0.5);
        Assert.True(hole.A < 40, $"a hole: {hole}");
        // Light it gives itself.
        var shines = At(Draw(Front(Of("float4 Surface(float2 at) { Glow = float3(0, 1, 0); return float4(0, 0, 0, 1); }"), glow: 1)), 0.5, 0.5);
        Assert.True(shines.G > 150 && shines.R < 120, $"green light: {shines}");
        // A file with all three functions works on a surface too.
        Assert.NotNull(Draw(Front(Of(ShaderFile.Sample))));
        // One that cannot be built leaves the shape as it is, and the graphics go on.
        var wrong = ShaderFile.Of("float4 Surface(float2 at) { return Colour; }", "wrong.hlsl");
        var left = At(Draw(Front(new SolidDress { Own = new SolidOwn(wrong, Array.Empty<ShaderNow>(), Array.Empty<SolidPicture>()) }, "#2563EB")), 0.5, 0.5);
        Assert.True(Math.Abs(left.R - bare.R) < 5 && Math.Abs(left.B - bare.B) < 5, $"{left} and {bare}");
    }
}
