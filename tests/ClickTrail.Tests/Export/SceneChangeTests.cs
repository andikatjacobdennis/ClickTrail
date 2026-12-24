using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>The changes of scene that bend or break up the picture: a dissolve, a page that turns and a ripple; and the sounds that go with them and with a glitch.</summary>
public sealed class SceneChangeTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;
    private const int W = 640, H = 360, Fps = 30;

    public SceneChangeTests(ITestOutputHelper output) => _output = output;
    public void Dispose() => _dir.Dispose();

    private static byte[] Pixels(Func<int, int, (byte R, byte G, byte B)> at)
    {
        var px = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++) { var (r, g, b) = at(x, y); int i = (y * W + x) * 4; (px[i], px[i + 1], px[i + 2], px[i + 3]) = (b, g, r, 255); }
        return px;
    }

    private static byte Red(byte[] px, int x, int y) => px[(y * W + x) * 4 + 2];
    private static byte Green(byte[] px, int x, int y) => px[(y * W + x) * 4 + 1];

    [Fact]
    public void A_dissolve_changes_as_much_in_each_part_of_its_time_and_everywhere()
    {
        foreach (var (w, h) in new[] { (320, 180), (180, 320) })
        {
            var field = SceneChanges.Field("noise", (1, 0), w, h);
            Assert.Equal(field, SceneChanges.Field("noise", (1, 0), w, h));
            for (double q = 0.1; q < 0.95; q += 0.1) Assert.InRange(field.Count(v => v < q) / (double)field.Length, q - 0.01, q + 0.01);
            // At half time each ninth of the frame has some of both scenes.
            for (int part = 0; part < 9; part++)
            {
                int n = 0, all = 0;
                for (int y = h * (part / 3) / 3; y < h * (part / 3 + 1) / 3; y++) for (int x = w * (part % 3) / 3; x < w * (part % 3 + 1) / 3; x++, all++) if (field[y * w + x] < 0.5) n++;
                Assert.InRange(n / (double)all, 0.08, 0.92);
            }
            // Neighbours change together: patches, not single dots.
            double step = 0;
            for (int k = 1; k < field.Length; k++) if (k % w != 0) step += Math.Abs(field[k] - field[k - 1]);
            Assert.True(step / field.Length < 0.06, $"{step / field.Length}");
            // From a side: that side is well ahead.
            var sided = SceneChanges.Field("noise-from", SceneChanges.Way("right", TransitionKind.Dissolve), w, h);
            double Mean(int from, int to) { double s = 0; for (int y = 0; y < h; y++) for (int x = from; x < to; x++) s += sided[y * w + x]; return s / (h * (to - from)); }
            Assert.True(Mean(0, w / 4) - Mean(w * 3 / 4, w) > 0.45);
        }
    }

    [Fact]
    public void A_page_turns_as_a_sheet_of_paper_does()
    {
        // A grey page with a bright green line 40 pixels from the edge that lifts (the right one), on a red scene.
        const int line = 40;
        var a = Pixels((x, _) => Math.Abs(W - 0.5 - x - line) < 5 ? ((byte)100, (byte)255, (byte)100) : ((byte)100, (byte)100, (byte)100));
        var b = Pixels((_, _) => (200, 0, 0));
        Assert.Equal(a, PixelEffectWork.Turned(a, b, W, H, -1, 0, 0, 0));
        Assert.Equal(b, PixelEffectWork.Turned(a, b, W, H, -1, 0, 0, 1));
        Assert.Equal(a, PixelEffectWork.Turned(a, b, W, H, -1, 0, 16, 0));
        Assert.Equal(b, PixelEffectWork.Turned(a, b, W, H, -1, 0, 16, 1));
        // Half way: the fold is where it is worked out to be by hand, the page before it is as it was, and the line is seen
        // through the back of the page as far along the paper as it is in the picture.
        double round = Math.Min(W * 0.085, Math.Sqrt(W * H) * 0.1), fold = (W + round * 1.7) / 2;
        var half = PixelEffectWork.Turned(a, b, W, H, -1, 0, 0, 0.5);
        double end = W - (2 * fold - Math.PI * round), seen = W - (2 * fold - Math.PI * round - line);
        _output.WriteLine($"round {round:0.0}, fold at {W - fold:0.0}, the page's edge at {end:0.0}, its line at {seen:0.0}");
        for (int x = 0; x < end - round * 3; x++) Assert.Equal((100, 100), (Red(half, x, 180), Green(half, x, 180)));
        int best = Enumerable.Range((int)end + 2, (int)(W - fold - end) - 4).MaxBy(x => Green(half, x, 180) - Red(half, x, 180));
        Assert.InRange(best, seen - 5.5, seen + 5.5);
        Assert.True(Green(half, best, 180) - Red(half, best, 180) > 20);
        // The far side is the new scene, darker near the page and as it is far from it.
        int beside = (int)(W - fold + round) + 3;
        Assert.InRange(Red(half, beside, 180), 90, 150);
        Assert.InRange(Red(half, W - 1, 180), 196, 200);
        // From another side it is the same turned about: from the left, the picture seen in a mirror.
        byte[] Mirrored(byte[] p) => Pixels((x, y) => { int i = (y * W + W - 1 - x) * 4; return (p[i + 2], p[i + 1], p[i]); });
        var left = Mirrored(PixelEffectWork.Turned(Mirrored(a), Mirrored(b), W, H, 1, 0, -16, 0.4));
        var right = PixelEffectWork.Turned(a, b, W, H, -1, 0, 16, 0.4);
        Assert.True(left.Zip(right, (p, q) => Math.Abs(p - q)).Max() <= 3);
    }

    [Fact]
    public void A_page_never_jumps_whatever_its_size_and_side()
    {
        var a = Pixels((x, y) => ((byte)(x * 255 / W), (byte)(y * 255 / H), 60));
        var b = Pixels((x, y) => (30, (byte)(x * 255 / W), 160));
        double Off(byte[] p, byte[] q) { long s = 0; for (int i = 0; i < p.Length; i++) s += Math.Abs(p[i] - q[i]); return s / (double)p.Length; }
        foreach (var (x, y, lean) in new[] { (-1.0, 0.0, 16.0), (1, 0, -16), (0, 1, 12), (0, -1, -12), (-0.7071, -0.7071, 0), (0.7071, 0.7071, 0) })
        {
            byte[] before = a;
            double most = 0;
            for (int f = 1; f <= 30; f++)
            {
                var now = PixelEffectWork.Turned(a, b, W, H, x, y, lean, f / 30.0);
                most = Math.Max(most, Off(before, now));
                before = now;
            }
            _output.WriteLine($"{x:0.0} {y:0.0}: at most {most:0.0} a frame, {Off(a, b):0.0} in all");
            Assert.True(most < Off(a, b) * 0.2, $"{x} {y}: {most}");
        }
    }

    [Fact]
    public void A_ripple_starts_and_ends_with_the_scenes_as_they_are()
    {
        var a = Pixels((x, y) => ((byte)(x * 255 / W), 0, 60));
        var b = Pixels((x, y) => (0, (byte)(y * 255 / H), 160));
        foreach (var (x, y) in new[] { (320.0, 180.0), (20, 340), (W, 0) })
        {
            Assert.Equal(a, PixelEffectWork.Rippled(a, b, W, H, x, y, 0));
            Assert.Equal(b, PixelEffectWork.Rippled(a, b, W, H, x, y, 1));
        }
    }

    private string Lake()
    {
        string path = Path.Combine(_dir.Path, "lake.png");
        if (!File.Exists(path))
        {
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(ThumbnailMaker.OnSta(() => SamplePicture.Lake(1280, 720))) } };
            using var s = File.Create(path);
            encoder.Save(s);
        }
        return path.Replace('\\', '/');
    }

    private static VideoComposition Video(string scenes, string more = "")
    {
        var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { "width": {{W}}, "height": {{H}}, "fps": {{Fps}}, "progressBar": false, "padding": 0, "shadow": false }{{more}}, "scenes": [ {{scenes}} ] }""");
        Assert.Empty(c.Unknown);
        return c;
    }

    [Fact]
    public async Task A_ripple_goes_out_from_the_last_click_and_from_a_place_that_is_given()
    {
        // The picture is 1280 pixels wide and fills the frame's height: a click at 320, 180 of it is a quarter in from each side.
        string clicked = $$"""{ "kind": "image", "image": "{{Lake()}}", "seconds": 4, "transition": "cut", "overlays": [ { "type": "pointer", "x": 900, "y": 500, "click": "left", "start": 0.3, "end": 1.4 }, { "type": "pointer", "x": 320, "y": 180, "click": "left", "start": 1.6, "end": 2.8 } ] }""";
        const string next = """{ "kind": "card", "title": "Next", "seconds": 3, "transition": "ripple" """;
        string plain = clicked[..clicked.IndexOf(", \"overlays\"", StringComparison.Ordinal)] + " }";
        var c = Video(string.Join(",\n", clicked, next + "}", plain, next + "}", plain, next + """, "transitionAt": [0.9, 0.2] }""", clicked.Replace("\"seconds\": 4", "\"seconds\": 4, \"camera\": { \"moves\": [ { \"at\": 2.9, \"seconds\": 0.6, \"scale\": 1.6, \"x\": 0.3, \"y\": 0.3 } ] }"), next + "}"));
        Assert.DoesNotContain(c.Validate(), p => !p.Contains("narration", StringComparison.Ordinal));
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        using var other = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        async Task<(double X, double Y)> Middle(int scene)
        {
            // Early on: the middle of what is no longer as it was.
            int first = (int)Math.Round(t.Starts[scene] * Fps);
            byte[] was = await r.RenderAsync(first - 1), now = await r.RenderAsync(first + 5);
            // Known by the same mark to one that has drawn it and to one that has not.
            var (mine, theirs) = (await r.DescribeAsync(first + 5), await other.DescribeAsync(first + 5));
            Assert.NotNull(mine);
            Assert.Equal(mine, theirs);
            int x0 = W, y0 = H, x1 = 0, y1 = 0;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    if (Enumerable.Range(0, 3).Max(k => Math.Abs(was[(y * W + x) * 4 + k] - now[(y * W + x) * 4 + k])) > 24) (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
            _output.WriteLine($"scene {scene}: {x0}-{x1}, {y0}-{y1}");
            return ((x0 + x1) / 2.0 / W, (y0 + y1) / 2.0 / H);
        }
        static void At((double X, double Y) seen, double x, double y) { Assert.InRange(seen.X, x - 0.03, x + 0.03); Assert.InRange(seen.Y, y - 0.05, y + 0.05); }
        var one = await Middle(1);
        // Where the picture lies in the frame is known from the frame before: the sample fills it but for an even edge.
        Assert.InRange(one.X, 0.24, 0.33);
        Assert.InRange(one.Y, 0.24, 0.35);
        At(await Middle(3), 0.5, 0.5);
        var near = await Middle(5);
        Assert.InRange(near.X, 0.84, 0.95);
        // With a camera of its own the scene is seen closer, and the place with it.
        var closer = await Middle(7);
        Assert.InRange(closer.X, 0.4, 0.56);
        Assert.NotEqual(one, closer);
    }

    [Theory]
    [InlineData("\"transition\": \"ripple\", \"transitionAt\": [0.5]", "two shares of the frame")]
    [InlineData("\"transition\": \"ripple\", \"transitionAt\": [1.5, 0.5]", "two shares of the frame")]
    [InlineData("\"transition\": \"page\", \"transitionAt\": [0.5, 0.5]", "ripple")]
    [InlineData("\"transition\": \"page\", \"transitionFrom\": \"behind\"", "transitionFrom")]
    public void A_change_of_scene_that_cannot_be_is_said_plainly(string more, string says) =>
        Assert.Contains(Video($$"""{ "kind": "card", "title": "A", "seconds": 2 }, { "kind": "card", "title": "B", "seconds": 2, {{more}} }""").Validate(), p => p.Contains(says, StringComparison.Ordinal));

    [Fact]
    public void Some_changes_take_longer_unless_a_time_is_given()
    {
        var t = new CompositionTimeline(Video("""{ "kind": "card", "title": "A", "seconds": 2 }, { "kind": "card", "title": "B", "seconds": 2, "transition": "page" }, { "kind": "card", "title": "C", "seconds": 2, "transition": "page", "transitionSeconds": 0.6 }, { "kind": "card", "title": "D", "seconds": 2, "transition": "slide" }"""));
        Assert.Equal((1, 0.6, 0.5), (t.TransitionLength(1), t.TransitionLength(2), t.TransitionLength(3)));
    }

    private static short[] Heard(string scenes, bool effects) =>
        CompositionSound.MixAll(new CompositionTimeline(Video(scenes, $$""", "voice": { "effects": {{(effects ? "true" : "false")}}, "loudness": false, "panEffects": false }""")), new Dictionary<int, PcmAudio>(), null).Mix.ToArray();

    private static double Loud(short[] mix, double from, double to)
    {
        int rate = SoundTrack.SampleRate, a = (int)(from * rate), b = Math.Min(mix.Length, (int)(to * rate));
        double s = 0;
        for (int i = a; i < b; i++) s += (double)mix[i] * mix[i];
        return Math.Sqrt(s / Math.Max(1, b - a));
    }

    [Fact]
    public void A_page_is_heard_as_it_turns_and_a_dissolve_is_not()
    {
        string Two(string kind) => $$"""{ "kind": "card", "title": "A", "seconds": 2 }, { "kind": "card", "title": "B", "seconds": 3, "transition": "{{kind}}" }""";
        foreach (string kind in new[] { "page", "ripple" })
        {
            var on = Heard(Two(kind), true);
            Assert.True(Loud(on, 2, 3) > 100, $"{kind}: {Loud(on, 2, 3)}");
            Assert.Equal(0, Loud(on, 0, 1.9));
            Assert.Equal(0, Loud(on, 3.6, 5));
            Assert.Equal(0, Loud(Heard(Two(kind), false), 0, 5));
        }
        Assert.Equal(0, Loud(Heard(Two("dissolve"), true), 0, 5));
    }

    [Fact]
    public void A_glitch_is_heard_while_each_burst_is_seen_and_only_with_effect_sounds()
    {
        const string scene = """{ "kind": "card", "title": "A", "seconds": 5, "elements": [ { "type": "adjust", "effect": "glitch", "enter": "none", "exit": "none", "at": 1, "until": 4, "settings": { "speed": 1.5, "seed": 3 } } ] }""";
        var t = new CompositionTimeline(Video(scene));
        var bursts = GlitchBursts.In(t, 0).ToList();
        Assert.Equal(5, bursts.Count);
        Assert.Equal((1.0, 1.0), (bursts[0].At, bursts[0].Strength));
        // The times are those of the picture: within a burst it is broken, between them it is not.
        var p = t.Elements(0)!.Items.Single(x => x.Element.Effect == "glitch");
        for (double at = 1.0; at < 3.99; at += 0.0043)
            if (bursts.All(b => Math.Abs(at - b.At) > 0.004 && Math.Abs(at - b.At - b.Seconds) > 0.004))
                Assert.Equal(bursts.Any(b => at >= b.At && at <= b.At + b.Seconds), GlitchBursts.At(GlitchBursts.RunOf(p, "glitch", at - 1), 3) > 0);
        var mix = Heard(scene, true);
        foreach (var b in bursts) Assert.True(Loud(mix, b.At, b.At + b.Seconds) > 150 * b.Strength, $"{b.At:0.00}: {Loud(mix, b.At, b.At + b.Seconds):0}");
        for (int i = 1; i < bursts.Count; i++) Assert.Equal(0, Loud(mix, bursts[i - 1].At + bursts[i - 1].Seconds + 0.01, bursts[i].At - 0.01));
        Assert.Equal(0, Loud(Heard(scene, false), 0, 5));
        // Faster and faster: the bursts come closer together, and their picture still goes by the same times.
        var faster = new CompositionTimeline(Video(scene.Replace("\"settings\": { \"speed\": 1.5, \"seed\": 3 }", "\"settings\": { \"speed\": 1, \"seed\": 3 }, \"moves\": [ { \"at\": 1, \"seconds\": 3, \"ease\": \"linear\", \"settings\": { \"speed\": 6 } } ]", StringComparison.Ordinal)));
        var more = GlitchBursts.In(faster, 0).ToList();
        Assert.InRange(more.Count, 10, 12);
        Assert.True(more[^1].At - more[^2].At < (more[1].At - more[0].At) * 0.4);
        var q = faster.Elements(0)!.Items.Single(x => x.Element.Effect == "glitch");
        foreach (var b in more.SkipLast(1)) Assert.True(GlitchBursts.At(GlitchBursts.RunOf(q, "glitch", b.At + b.Seconds / 2 - 1), 3) > 0);
        // Nothing is heard while none of it is on.
        Assert.Empty(GlitchBursts.In(new CompositionTimeline(Video(scene.Replace("\"at\": 1,", "\"at\": 1, \"value\": 0,", StringComparison.Ordinal))), 0));
    }
}
