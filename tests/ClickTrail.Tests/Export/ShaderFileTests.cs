using System.IO;
using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests;

/// <summary>Shader files of the author's own: read, checked, stopped when they do not end, and drawn point by point as they say.</summary>
public sealed class ShaderFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ClickTrail.Tests", "shaders-" + Guid.NewGuid().ToString("N"));
    public ShaderFileTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private string Save(string name, string text) { var path = Path.Combine(_folder, name); File.WriteAllText(path, text); return path; }

    private static OwnShaders.FlatNow Now(double time = 0, double share = 0, double much = 1) => new(time, 1, share, (1, 1, 1), (0, 0, 0), (0.2, 0.4, 0.8), (0.6, 0.5, 0.4), _ => (0.5, 0.5, 0.5)) { Much = much };
    private static SolidOwn Own(string text, string name = "own.hlsl", params ShaderNow[] values)
    {
        var file = ShaderFile.Of(text, name);
        Assert.Empty(file.Wrong);
        return new SolidOwn(file, file.Values.Select((v, k) => k < values.Length ? values[k] : new ShaderNow(v.Usual)).ToList(), Array.Empty<SolidPicture>());
    }

    private const int W = 40, H = 20;
    private static byte[] Sheet(byte r, byte g, byte b) { var p = new byte[W * H * 4]; for (int k = 0; k < p.Length; k += 4) (p[k], p[k + 1], p[k + 2], p[k + 3]) = (b, g, r, (byte)255); return p; }
    private static (int R, int G, int B, int A) At(byte[] p, int x, int y) { int o = (y * W + x) * 4; return (p[o + 2], p[o + 1], p[o], p[o + 3]); }
    private static byte[] Effect(string text, byte[]? on = null, double time = 0, double much = 1, params ShaderNow[] values)
    {
        var own = Own(text, values: values);
        Assert.Null(OwnShaders.Trial(own.Shader, ShaderUse.Effect));
        return OwnShaders.Effect(on ?? Sheet(200, 100, 50), W, H, own, Now(time, 1, much));
    }

    [Fact]
    public void An_effect_works_out_each_point()
    {
        var p = Effect("float4 Effect(float2 at) { return float4(at, 0.25, 1); }");
        foreach (var (x, y) in new[] { (0, 0), (39, 0), (0, 19), (20, 10), (33, 4) })
        {
            var c = At(p, x, y);
            Assert.InRange(c.R, (x + 0.5) / W * 255 - 1, (x + 0.5) / W * 255 + 1);
            Assert.InRange(c.G, (y + 0.5) / H * 255 - 1, (y + 0.5) / H * 255 + 1);
            Assert.InRange(c.B, 63, 65);
            Assert.Equal(255, c.A);
        }
        // What is under it comes back as it was, point for point.
        var under = new byte[W * H * 4];
        for (int k = 0; k < under.Length; k++) under[k] = k % 4 == 3 ? (byte)255 : (byte)(k * 37 % 256);
        Assert.Equal(under, Effect("float4 Effect(float2 at) { return Picture(at); }", under));
        // Half of it is half of the way there.
        var half = At(Effect("float3 Effect(float2 at) { return float3(1, 1, 1); }", much: 0.5), 5, 5);
        Assert.InRange(half.R, 226, 229);
        Assert.InRange(half.B, 151, 154);
        // The time and the size are given; a number that is none becomes nothing.
        Assert.InRange(At(Effect("float4 Effect(float2 at) { return float4(Time, Size.x / 100, Size.y / 100, 1); }", time: 0.5), 3, 3).R, 126, 129);
        Assert.Equal((0, 255, 0, 255), At(Effect("float4 Effect(float2 at) { float none = at.x - at.x; return float4(none / none, 1, 0, 1); }"), 7, 7));
    }

    [Fact]
    public void A_change_goes_from_the_one_to_the_other()
    {
        var own = Own("float4 Change(float2 at) { return lerp(Before(at), After(at), Share); }");
        Assert.Null(OwnShaders.Trial(own.Shader, ShaderUse.Change));
        foreach (double share in new[] { 0, 0.25, 0.5, 1 })
        {
            var c = At(OwnShaders.Change(Sheet(200, 0, 0), Sheet(0, 0, 100), W, H, own, Now(share: share)), 9, 9);
            Assert.InRange(c.R, 200 * (1 - share) - 1.01, 200 * (1 - share) + 1.01);
            Assert.InRange(c.B, 100 * share - 1.01, 100 * share + 1.01);
        }
        // An upper left corner is an upper left corner.
        var corner = Own("float4 Change(float2 at) { return at.x < 0.5 && at.y < 0.5 ? After(at) : Before(at); }");
        var p = OwnShaders.Change(Sheet(200, 0, 0), Sheet(0, 0, 100), W, H, corner, Now(share: 0.5));
        Assert.Equal((0, 0, 100, 255), At(p, 3, 3));
        Assert.Equal((200, 0, 0, 255), At(p, 30, 3));
        Assert.Equal((200, 0, 0, 255), At(p, 3, 15));
    }

    [Fact]
    public void Values_are_read_from_the_file_and_set_from_outside()
    {
        const string text = "float Speed = 0.5; // 0 to 2: how fast\nfloat3 Second = float3(1, 0.5, 0);   // colour of the edge\nint Rounds = 3;\nbool Dark = false;\nstatic const float Mine = 0.2;\n\nfloat4 Effect(float2 at) { return float4(Dark ? 0 : Speed, Second.g, Rounds * 0.1, 1); }\n";
        var file = ShaderFile.Of(text, "own.hlsl");
        Assert.Equal(new[] { "Speed", "Second", "Rounds", "Dark" }, file.Values.Select(v => v.Name));
        Assert.Equal((0.0, 2.0), (file.Value("Speed")!.Low, file.Value("speed")!.High));
        Assert.True(file.Value("Second")!.Colour);
        Assert.False(file.Moves);
        Assert.True(ShaderFile.Of("float4 Effect(float2 at) { return sin(Time); }", "a").Moves);
        // As written in the file, then as set.
        var c = At(Effect(text), 2, 2);
        Assert.InRange(c.R, 126, 129);
        Assert.InRange(c.B, 75, 78);
        c = At(Effect(text, values: new[] { new ShaderNow(new[] { 1.0 }), new ShaderNow(new[] { 0.0, 1, 0 }), new ShaderNow(new[] { 7.0 }), new ShaderNow(new[] { 0.0 }) }), 2, 2);
        Assert.Equal(255, c.R);
        Assert.Equal(255, c.G);
        Assert.InRange(c.B, 177, 180);
        Assert.Equal(0, At(Effect(text, values: new[] { new ShaderNow(new[] { 1.0 }), new ShaderNow(new[] { 0.0, 1, 0 }), new ShaderNow(new[] { 7.0 }), new ShaderNow(new[] { 1.0 }) }), 2, 2).R);
        // What cannot be, with what to write instead.
        SolidPlace N(params double[] n) => new() { Numbers = n.ToList() };
        Assert.Contains("goes from 0 to 2; 3 is outside", file.Problem("Speed", N(3)), StringComparison.Ordinal);
        Assert.Contains("did you mean \"Speed\"", file.Problem("Sped", N(1)), StringComparison.Ordinal);
        Assert.Contains("has 3 numbers; 2 are given", file.Problem("Second", N(1, 2)), StringComparison.Ordinal);
        Assert.Contains("is a number, not \"red\"", file.Problem("Speed", new SolidPlace { Words = "red" }), StringComparison.Ordinal);
        Assert.Null(file.Problem("Second", new SolidPlace { Words = "#FFAA00" }));
        Assert.Null(file.Problem("Second.g", N(0.5)));
        Assert.Contains("has no \"Speed.g\"", file.Problem("Speed.g", N(0.5)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("float4 Effect(float2 at)\n{\n    float x = 0;\n    while (x < 1) x *= 0.5;\n    return x;\n}", 4)]
    [InlineData("float4 Effect(float2 at)\n{\n    float x = at.x;\n    for (int k = 0; k >= 0; k++)\n    {\n        x = frac(x * 1.7 + 0.1);\n        if (x > 2) break;\n    }\n    return x;\n}", 4)]
    [InlineData("float Deep(float x)\n{\n    do { x = x * 0.5 + 0.25; }\n    while (x < 2);\n    return x;\n}\nfloat4 Effect(float2 at) { return Deep(at.x); }", 4)]
    public void A_loop_that_never_ends_is_stopped_and_named(string text, int line)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        var file = ShaderFile.Of(text, "round.hlsl");
        Assert.Empty(file.Wrong);
        var wrong = OwnShaders.Trial(file, ShaderUse.Effect);
        Assert.Contains($"\"round.hlsl\", line {line}: this loop does not end", wrong, StringComparison.Ordinal);
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds < 60);
        // It is not drawn either: the picture stays as it was.
        var under = Sheet(200, 100, 50);
        Assert.Same(under, OwnShaders.Effect(under, W, H, new SolidOwn(file, Array.Empty<ShaderNow>(), Array.Empty<SolidPicture>()), Now()));
    }

    [Theory]
    [InlineData("float4 Effect(float2 at)\n{\n    float3 c = Picture(at).rgb\n    return float4(c, 1);\n}", 4, "a ; or a bracket is missing")]
    [InlineData("float4 Effect(float2 at)\n{\n    float3 c = Pictur(at).rgb;\n    return float4(c, 1);\n}", 3, "did you mean Picture")]
    [InlineData("float4 Effect(float2 at)\n{\n    return mix(Picture(at), 1, 0.5);\n}", 3, "it is called lerp")]

    [InlineData("// one\n// two\nfloat4 Effect(float2 at) { return float4(1, 1, 1); }", 3, "too many or too few numbers")]
    [InlineData("float4 Effect(float2 at)\n{\n    return Picture(at).rgbx;\n}", 3, "there is no part")]
    [InlineData("float Twice(float x) { return x * 2; }\nfloat4 Effect(float2 at) { return Twice(1, 2); }", 2, "wrong number or kind of values")]
    public void What_cannot_be_built_is_said_with_its_line(string text, int line, string says)
    {
        var file = ShaderFile.Of(text, "mine.hlsl");
        Assert.Empty(file.Wrong);
        var wrong = OwnShaders.Trial(file, ShaderUse.Effect);
        Assert.NotNull(wrong);
        Assert.StartsWith($"\"mine.hlsl\", line {line}: ", wrong, StringComparison.Ordinal);
        Assert.Contains(says, wrong, StringComparison.Ordinal);
    }

    [Fact]
    public void Files_that_cannot_be_used_are_refused_when_they_are_read()
    {
        string Wrong(string text) => string.Join(" ", ShaderFile.Of(text, "x.hlsl").Wrong);
        Assert.Contains("line 1", Wrong("#include \"other.hlsl\"\nfloat4 Effect(float2 at) { return 1; }"), StringComparison.Ordinal);
        Assert.Contains("line 2", Wrong("float4 Effect(float2 at) { return 1; }\nTexture2D Mine : register(t0);"), StringComparison.Ordinal);
        Assert.Contains("Surface", Wrong("float4 main(float2 at) { return 1; }"), StringComparison.Ordinal);
        Assert.Contains("brackets", Wrong("float4 Effect(float2 at) { return 1; } }"), StringComparison.Ordinal);
        Assert.NotEqual("", Wrong("float Time = 1;\nfloat4 Effect(float2 at) { return Time; }"));
        // The wrong function for a place is told with the right one.
        var file = Save("surface.hlsl", "float4 Surface(float2 at) { return 1; }");
        Assert.Contains("an effect needs float4 Effect(float2 at)", string.Join(" ", ShaderFile.Problems(ShaderUse.Effect, new OwnShader { File = file })), StringComparison.Ordinal);
        Assert.Contains("was not found", string.Join(" ", ShaderFile.Problems(ShaderUse.Effect, new OwnShader { File = Path.Combine(_folder, "none.hlsl") })), StringComparison.Ordinal);
    }

    [Fact]
    public void A_slow_one_is_told_and_one_that_is_far_too_slow_is_not_used()
    {
        // Rounds that end, but with far too much in each of them for a picture of moving video.
        string Heavy(int rounds) => "float4 Effect(float2 at)\n{\n    float n = at.x;\n    for (int k = 0; k < " + rounds + "; k++)\n    {\n        n = Noise(float3(n * 7, at.y, k)) + 0.1 * Noise(float3(at.x, n * 9, k)) + 0.1 * Noise(float3(k, at.y, n * 5));\n    }\n    return n;\n}";
        var small = ShaderFile.Of(Heavy(1), "light.hlsl");
        Assert.Null(OwnShaders.Trial(small, ShaderUse.Effect));
        var most = ShaderFile.Of(Heavy(19000), "heavy.hlsl");
        var said = OwnShaders.Trial(most, ShaderUse.Effect);
        Assert.Contains("seconds for one picture of full HD", said, StringComparison.Ordinal);
        Assert.True(OwnShaders.Takes(most, ShaderUse.Effect) > OwnShaders.Takes(small, ShaderUse.Effect) * 20);
    }

    /// <summary>A made-up computer: what a row takes, and how long each drawing waits for its turn first.</summary>
    private sealed class Drawing(double row, Func<int, double> wait)
    {
        public double Spent, Longest;
        public int Times;
        public double Draw(int rows)
        {
            double took = wait(Times++) + rows * row;
            (Spent, Longest) = (Spent + took, Math.Max(Longest, took));
            return took;
        }
    }

    [Theory]
    [InlineData(4320)]      // over a whole picture
    [InlineData(21600)]     // a surface, which is worked out several times
    public void How_long_it_takes_is_right_on_a_busy_computer_too(double whole)
    {
        // Nothing else to do: as long as its rows take, whatever they take.
        foreach (double longest in new[] { 1.0, 3 })
            foreach (double picture in new[] { 0.001, 0.05, 1, 3, 17, 70, 400, 3000 })
            {
                var quiet = new Drawing(picture / whole, _ => 0.0005);
                Assert.Equal(picture, OwnShaders.Whole(quiet.Draw, 270, whole, longest), picture * 0.01);
                Assert.InRange(quiet.Spent, 0, 10);
                // A few rows were enough to know that more of them take too long.
                Assert.InRange(quiet.Longest, 0, Math.Max(longest, 2 * picture / whole) + 0.001);
            }
        // Every drawing waits for its turn, now shorter and now longer, and one in ten is held up for longer: so it was measured
        // with three times as many threads as there are processors. A picture of a hundredth of a second was said to take minutes.
        var chance = new Random(7);
        double Busy(int _) => 0.08 + chance.NextDouble() * 0.1 + (chance.Next(10) == 0 ? 0.3 + chance.NextDouble() * 1.7 : 0);
        var found = new List<double>();
        for (int k = 0; k < 2000; k++) found.Add(OwnShaders.Whole(new Drawing(0.01 / whole, Busy).Draw, 270, whole, 3));
        // Called too slow only when it is held up again and again: that is one in hundreds, and it is measured again later.
        Assert.InRange(found.Count(t => t > OwnShaders.MostDrawing * 4), 0, 10);
        Assert.InRange(found.Order().ElementAt(1900), 0, OwnShaders.MostDrawing);
        // What is far too slow is found then too, every time.
        found.Clear();
        for (int k = 0; k < 2000; k++)
        {
            var slow = new Drawing(200.0 / 4320, Busy);
            found.Add(OwnShaders.Whole(slow.Draw, 270, whole, 3) / (whole / 4320));
            Assert.InRange(slow.Spent, 0, 25);
        }
        Assert.True(found.Min() > 100);
        Assert.Equal(200, found.Order().ElementAt(1000), 20.0);
        // Something that takes seconds for a single row is never asked for many of them.
        var endless = new Drawing(3, _ => 0);
        Assert.True(OwnShaders.Whole(endless.Draw, 270, whole, 3) > 1000);
        Assert.Equal((3, 6.0), (endless.Times, endless.Longest));
    }

    [Fact]
    public void One_that_was_too_slow_in_a_busy_moment_is_measured_again()
    {
        double time = 100;
        int first = 0, again = 0;
        var says = new Queue<double>(new[] { 20, 40, 0.004, 9 });
        var busy = new OwnShaders.Finding(() => { first++; return new("too slow", 30, true); }, () => { again++; double t = says.Dequeue(); return new(t > 16 ? "too slow" : null, t, t > 16); }, () => time);
        Assert.Equal(("too slow", 30.0), (busy.Now().Wrong, busy.Now().Takes));
        Assert.Equal((1, 0), (first, again));
        // Drawing with it measures nothing.
        time += 1000;
        Assert.Equal(30, busy.Known.Takes);
        Assert.Equal((1, 0), (first, again));
        // Asked later: once more, and the least counts.
        Assert.Equal(20, busy.Now().Takes);
        Assert.Equal(20, busy.Now().Takes);
        Assert.Equal((1, 1), (first, again));
        time += OwnShaders.Finding.Rest;            // a longer rest each time
        Assert.Equal(20, busy.Now().Takes);
        Assert.Equal(1, again);
        time += OwnShaders.Finding.Rest;
        Assert.Equal(20, busy.Now().Takes);
        Assert.Equal(2, again);
        // The busy moment is over: nothing is wrong with it, and it is not looked at any more.
        time += OwnShaders.Finding.LongestRest;
        Assert.Equal((null, 0.004), (busy.Now().Wrong, busy.Known.Takes));
        time += 10000;
        Assert.Null(busy.Now().Wrong);
        Assert.Equal((1, 3), (first, again));
        // One that is too slow says the same twice, and is left alone then.
        int asked = 0;
        var slow = new OwnShaders.Finding(() => new("too slow", 300, true), () => { asked++; return new("too slow", 310, true); }, () => time);
        for (int k = 0; k < 10; k++, time += OwnShaders.Finding.LongestRest) Assert.Equal(("too slow", 300.0), (slow.Now().Wrong, slow.Now().Takes));
        Assert.Equal(1, asked);
        // One that cannot be built stays as it is.
        var broken = new OwnShaders.Finding(() => new("line 3: a bracket is missing"), () => throw new InvalidOperationException("It is not measured."), () => time);
        Assert.NotNull(broken.Now().Wrong);
        time += 10000;
        Assert.NotNull(broken.Now().Wrong);
    }

    [Fact]
    public void The_file_of_the_guide_works_for_all_three()
    {
        var page = GuideTopics.Read("shaders");
        var text = Regex.Match(page, "```hlsl\\s*(.*?)```", RegexOptions.Singleline).Groups[1].Value;
        var file = ShaderFile.Of(text, "guide.hlsl");
        Assert.Empty(file.Wrong);
        Assert.Equal(3, file.Uses.Count);
        foreach (var use in Enum.GetValues<ShaderUse>()) Assert.Null(OwnShaders.Trial(file, use));
        Assert.Equal(ShaderFile.Sample.ReplaceLineEndings("\n").TrimEnd(), text.ReplaceLineEndings("\n").TrimEnd());
        // A change begins with the scene before and ends with the one after it.
        var own = new SolidOwn(file, file.Values.Select(v => new ShaderNow(v.Usual)).ToList(), Array.Empty<SolidPicture>());
        var (a, b) = (Sheet(200, 0, 0), Sheet(0, 0, 100));
        Assert.Equal(a, OwnShaders.Change(a, b, W, H, own, Now(share: 0)));
        Assert.Equal(b, OwnShaders.Change(a, b, W, H, own, Now(share: 1)));
        // Everything it is given is named in the page.
        foreach (var name in ShaderFile.Given) Assert.Contains(name, page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_a_video_it_is_known_before_it_is_painted_and_moves_as_it_is_told()
    {
        Save("grey.hlsl", "float Strong = 1; // 0 to 1: how much\nfloat3 Tint = float3(1, 1, 1); // colour\nfloat4 Effect(float2 at) { float4 c = Picture(at); return float4(lerp(c.rgb, dot(c.rgb, 0.333) * Tint, Strong), 1); }");
        Save("half.hlsl", "float4 Change(float2 at) { return at.x < Share ? After(at) : Before(at); }");
        string json = $$"""
            { "schema": "clicktrail.video.v1", "canvas": { "width": 640, "height": 360, "fps": 15, "progressBar": false }, "scenes": [
              { "kind": "card", "title": "One", "seconds": 3, "elements": [ { "type": "shape", "shape": "rect", "fill": "#C02020", "width": 1, "height": 1, "behind": true, "enter": "none" },
                { "type": "adjust", "effect": "shader", "shader": "grey.hlsl", "enter": "none", "settings": { "Strong": 0, "Tint.b": 0.5 }, "moves": [ { "at": 1, "seconds": 0.5, "settings": { "Strong": 1 } } ] } ] },
              { "kind": "card", "title": "Two", "seconds": 3, "transition": "shader", "transitionShader": "half.hlsl", "transitionSeconds": 1, "elements": [ { "type": "shape", "shape": "rect", "fill": "#2020C0", "width": 1, "height": 1, "behind": true, "enter": "none" } ] } ] }
            """;
        var path = Save("video.json", json);
        var c = VideoComposition.FromFile(path);
        Assert.Empty(c.Unknown);
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { NamedFileKind.Shader, NamedFileKind.Shader }, CompositionFiles.Of(c).Select(f => f.Kind));
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        (int R, int G, int B) Side(byte[] p, bool right) { int o = (40 * 640 + (right ? 600 : 40)) * 4; return (p[o + 2], p[o + 1], p[o]); }
        Task<byte[]> See(double at) => r.RenderAsync((int)Math.Round(at * 15));
        var early = Side(await See(0.5), false);
        Assert.True(early.R > 180 && early.G < 45, $"before it moves: {early}");
        var late = Side(await See(2.2), false);
        Assert.True(Math.Abs(late.R - late.G) <= 1 && late.B < late.R * 0.6, $"grey with half of the blue: {late}");
        // Half way through the change (it begins and ends gently) the left half is the new scene.
        double start = t.Starts[1];
        var middle = await See(start + 0.5);
        Assert.True(Side(middle, false).B > 180 && Side(middle, true).B < 160, $"{Side(middle, false)} {Side(middle, true)}");
        // Described and painted are known by the same mark; another text in the file is another picture.
        var marks = new List<string>();
        foreach (double at in new[] { 0.5, 1.2, 2.2, start + 0.3, start + 0.6 }) marks.Add(Convert.ToHexString((await r.DescribeAsync((int)Math.Round(at * 15))) ?? Array.Empty<byte>()));
        Assert.Equal(marks.Count, marks.Distinct().Count());
        Save("half.hlsl", "float4 Change(float2 at) { return at.x > 1 - Share ? After(at) : Before(at); }");
        using var again = new CompositionRenderer(new CompositionTimeline(VideoComposition.FromFile(path)), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        Assert.Equal(marks[2], Convert.ToHexString((await again.DescribeAsync(33)) ?? Array.Empty<byte>()));
        Assert.NotEqual(marks[3], Convert.ToHexString((await again.DescribeAsync((int)Math.Round((start + 0.3) * 15))) ?? Array.Empty<byte>()));
    }

    [Fact]
    public void The_shaders_of_a_video_go_with_it_and_a_report_does_not_tell_them()
    {
        Save("secret-idea.hlsl", "// my secret idea\nfloat4 Effect(float2 at) { return Picture(at); }");
        var path = Save("video.json", """{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "One", "seconds": 3, "elements": [ { "type": "adjust", "effect": "shader", "shader": "secret-idea.hlsl" } ] } ] }""");
        var to = Path.Combine(_folder, "collected");
        var missing = new List<NamedFile>();
        CompositionFiles.Collect(VideoComposition.FromFile(path), to, "video.json", missing);
        Assert.Empty(missing);
        Assert.Single(Directory.GetFiles(to, "secret-idea.hlsl", SearchOption.AllDirectories));
        Assert.Empty(VideoComposition.FromFile(Directory.GetFiles(to, "*.json").Single()).Validate());
        var masked = VideoMask.Of(File.ReadAllText(path));
        Assert.DoesNotContain("secret", masked.Json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".hlsl", masked.Json, StringComparison.Ordinal);
    }
}
