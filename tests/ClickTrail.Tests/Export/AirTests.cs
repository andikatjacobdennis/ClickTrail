using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Weather, sparks, embers and a fire: as much of it at every moment, on every way, from a place or from the letters of a word.</summary>
public sealed class AirTests
{
    private readonly ITestOutputHelper _output;
    private const int W = 640, H = 360, Fps = 30;

    public AirTests(ITestOutputHelper output) => _output = output;

    private static List<Particle> Seen(ParticleSettings s, double t, double until = double.PositiveInfinity, Func<double, double>? much = null) =>
        ParticleMotion.At(ParticleMotion.Full(s), t, 16 / 9.0, 1, until, null, much).Where(p => p.Opacity > 0.05 && Math.Abs(p.X) < 8 / 9.0 && Math.Abs(p.Y) < 0.5).ToList();

    [Fact]
    public void Weather_fills_the_frame_evenly_at_every_moment_whatever_its_way_and_speed()
    {
        foreach (string kind in new[] { "rain", "snow" })
            foreach (var (angle, speed, wind) in new (double?, double?, double?)[] { (null, null, null), (45, null, null), (180, null, null), (-90, 0.4, null), (90, 0.02, 0), (null, null, 0.8), (null, 3, -0.5) })
            {
                ParticleSettings S(double amount = 1) => new() { Kind = kind, Angle = angle, Speed = speed, Wind = wind, Amount = amount };
                double usual = Seen(S(), 0).Count;
                Assert.InRange(usual, kind == "rain" ? 250 : 180, kind == "rain" ? 480 : 400);
                foreach (double t in new[] { 0.4, 3, 17.3, 95 })
                {
                    var now = Seen(S(), t);
                    Assert.InRange(now.Count, usual * 0.85, usual * 1.15);
                    // In each quarter of the frame about a quarter of it.
                    foreach (var (left, top) in new[] { (true, true), (true, false), (false, true), (false, false) })
                        Assert.InRange(now.Count(p => p.X < 0 == left && p.Y < 0 == top), usual * 0.15, usual * 0.36);
                }
                Assert.InRange(Seen(S(2), 3).Count, usual * 1.8, usual * 2.2);
                Assert.Empty(Seen(S(0), 3));
            }
    }

    [Fact]
    public void Weather_moves_without_jumps_and_the_near_ones_are_larger_and_faster()
    {
        foreach (string kind in new[] { "rain", "snow" })
        {
            var s = ParticleMotion.Full(new ParticleSettings { Kind = kind, Wind = 0.1 });
            const double step = 1 / 240.0;
            for (double t = 2; t < 2.4; t += step)
            {
                var (before, after) = (ParticleMotion.At(s, t, 16 / 9.0, 1), ParticleMotion.At(s, t + step, 16 / 9.0, 1));
                Assert.Equal(before.Count, after.Count);
                for (int i = 0; i < before.Count; i++)
                {
                    double far = Math.Abs(after[i].X - before[i].X) + Math.Abs(after[i].Y - before[i].Y);
                    if (far > 0.03) Assert.True(before[i].Opacity < 0.12 && after[i].Opacity < 0.12, $"{kind} {i} at {t:0.000}: {far:0.00} with {before[i].Opacity:0.00}");
                }
            }
            var all = ParticleMotion.At(s, 5, 16 / 9.0, 1);
            var (far1, near1) = (all.Where(p => p.Near < 0.2).ToList(), all.Where(p => p.Near > 0.7).ToList());
            Assert.True(far1.Count > near1.Count && near1.Count > 10);
            Assert.True(near1.Average(p => p.Size) > 2 * far1.Average(p => p.Size) && near1.Average(p => p.Dy) > 1.4 * far1.Average(p => p.Dy));
        }
    }

    [Fact]
    public void Weather_can_come_and_go()
    {
        var s = new ParticleSettings { Kind = "snow" };
        double usual = Seen(s, 6).Count;
        // As its "value" goes up there is more of it, and what is there stays where it is.
        Assert.Empty(Seen(s, 6, much: _ => 0));
        var half = Seen(s, 6, much: _ => 0.5);
        Assert.InRange(half.Count, usual * 0.4, usual * 0.65);
        Assert.All(half, p => Assert.Contains(Seen(s, 6), q => q.X == p.X && q.Y == p.Y));
        // No more is let go after a moment: what is on its way still falls out of the frame.
        Assert.InRange(Seen(s, 10, until: 9).Count, usual * 0.6, usual * 0.99);
        Assert.Empty(Seen(s, 40, until: 9));
        // Sparks and embers too: half of them, and the same ones.
        var embers = new ParticleSettings { Kind = "embers", From = "area" };
        double all = Seen(embers, 6).Count;
        Assert.InRange(Seen(embers, 6, much: _ => 0.5).Count, all * 0.3, all * 0.7);
        Assert.Empty(Seen(embers, 6, much: _ => 0));
    }

    [Fact]
    public void Particles_start_where_the_outline_says_at_the_moment_they_set_off()
    {
        var s = ParticleMotion.Full(new ParticleSettings { Kind = "sparks", Of = "x", Speed = 0, Pull = 0, Rate = 200, Life = 1 });
        // A place that moves to the right by one height in a second, and is not there before half a second.
        var now = ParticleMotion.At(s, 2, 1, 1, start: (share, born) => born < 0.5 ? null : (born, share));
        Assert.InRange(now.Count, 150, 260);
        Assert.All(now, p => Assert.InRange(p.X, 2 - 1.3, 2));
        Assert.All(now, p => Assert.InRange(p.Y, 0, 1));
        Assert.True(now.Max(p => p.X) - now.Min(p => p.X) > 0.8);
        Assert.All(ParticleMotion.At(s, 0.9, 1, 1, start: (share, born) => born < 0.5 ? null : (born, share)), p => Assert.InRange(p.X, 0.5, 0.9));
    }

    private static VideoComposition Video(params string[] scenes)
    {
        var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { "width": {{W}}, "height": {{H}}, "fps": {{Fps}}, "progressBar": false }, "scenes": [ {{string.Join(",\n", scenes)}} ] }""");
        Assert.Empty(c.Unknown);
        return c;
    }

    private static CompositionRenderer Drawer(CompositionTimeline t) => new(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };

    /// <summary>How many pixels are warmer than they were, and the box they are in.</summary>
    private static (int Count, int X0, int Y0, int X1, int Y1) Warmer(byte[] was, byte[] now)
    {
        int n = 0, x0 = W, y0 = H, x1 = -1, y1 = -1;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int i = (y * W + x) * 4;
                if (now[i + 2] - was[i + 2] < 25) continue;
                n++;
                (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
            }
        return (n, x0, y0, x1, y1);
    }

    [Fact]
    public async Task Sparks_fly_off_the_letters_of_a_word_and_of_a_title_and_stay_behind_when_it_moves()
    {
        const string sparks = """{ "type": "particles", "enter": "none", "particles": { "kind": "sparks", "of": "OF", "amount": 3, "speed": 0.05, "pull": 0, "life": 0.5 } }""";
        const string word = """{ "type": "text", "id": "w", "text": "HOT", "size": 2.5, "x": 0.3, "y": 0.3, "enter": "none" }""", gone = """{ "type": "text", "id": "w", "text": "HOT", "size": 2.5, "x": 0.15, "y": 0.3, "enter": "none", "moves": [ { "at": 0.95, "seconds": 0.1, "x": 0.8, "ease": "linear" } ] }""";
        string Card(string elements, string more = "") => $$"""{ "kind": "card", "transition": "cut"{{more}}, "seconds": 2, "elements": [ {{elements}} ] }""";
        string Of(string id) => sparks.Replace("OF", id, StringComparison.Ordinal);
        var c = Video(Card(word), Card(word + ", " + Of("w")), Card(gone), Card(gone + ", " + Of("w")),
            """{ "kind": "card", "title": "Hot", "transition": "cut", "seconds": 2 }""", Card(Of("title"), ", \"title\": \"Hot\""), Card(Of("title").Replace("\"enter\"", "\"behind\": true, \"enter\"", StringComparison.Ordinal), ", \"title\": \"Hot\""));
        Assert.DoesNotContain(c.Validate(), p => p.Contains("particles", StringComparison.Ordinal));
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        int Frame(int scene, double at) => (int)Math.Round((t.Starts[scene] + at) * Fps);
        var word1 = Warmer(await r.RenderAsync(Frame(0, 0.8)), await r.RenderAsync(Frame(1, 0.8)));
        _output.WriteLine($"word {word1}");
        // Round the word, and not round the middle of the frame.
        Assert.True(word1.Count > 150);
        Assert.InRange((word1.X0 + word1.X1) / 2.0 / W, 0.26, 0.34);
        Assert.InRange((word1.Y0 + word1.Y1) / 2.0 / H, 0.24, 0.36);
        // The word goes to the right in a tenth of a second: just after, sparks are still where it was, and new ones are where it is.
        var moved = Warmer(await r.RenderAsync(Frame(2, 1.2)), await r.RenderAsync(Frame(3, 1.2)));
        _output.WriteLine($"moved {moved}");
        Assert.True(moved.X0 < W * 0.25 && moved.X1 > W * 0.75, $"{moved}");
        // A card's title, with the sparks in front of it and behind it.
        foreach (int scene in new[] { 5, 6 })
        {
            var title = Warmer(await r.RenderAsync(Frame(4, 0.8)), await r.RenderAsync(Frame(scene, 0.8)));
            _output.WriteLine($"title {title}");
            Assert.True(title.Count > 60);
            Assert.InRange((title.X0 + title.X1) / 2.0 / W, 0.46, 0.54);
            Assert.InRange((title.Y0 + title.Y1) / 2.0 / H, 0.4, 0.56);
        }
        for (int scene = 1; scene < 7; scene += 2)
        {
            var (described, drawn) = await r.BothAsync(Frame(scene, 0.8));
            Assert.NotNull(described);
            Assert.Equal(described, drawn);
        }
    }

    [Fact]
    public async Task Every_kind_is_the_same_on_every_render_described_and_drawn()
    {
        var c = Video(ParticleSettings.Kinds.Select(k => $$"""{ "kind": "card", "title": "Air", "transition": "cut", "seconds": 2, "elements": [ { "type": "particles", "enter": "none", "particles": { "kind": "{{k}}" } } ] }""").ToArray());
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = Drawer(t);
        using var other = Drawer(t);
        for (int i = 0; i < ParticleSettings.Kinds.Count; i++)
        {
            int one = (int)Math.Round((t.Starts[i] + 0.5) * Fps), two = one + 12;
            var (described, drawn) = await r.BothAsync(two);
            Assert.True(described is not null && described.AsSpan().SequenceEqual(drawn), ParticleSettings.Kinds[i]);
            // Drawn after another moment or first of all: the same picture.
            byte[] early = await r.RenderAsync(one), a = await r.RenderAsync(two), b = await other.RenderAsync(two);
            Assert.True(a.AsSpan().SequenceEqual(b), ParticleSettings.Kinds[i]);
            Assert.False(a.AsSpan().SequenceEqual(early), ParticleSettings.Kinds[i]);
        }
    }

    [Fact]
    public void Flames_stand_on_their_foot_grow_with_their_strength_and_lean_with_the_wind()
    {
        var inks = new[] { (255.0, 244.0, 207.0), (255.0, 203.0, 82.0), (255.0, 126.0, 31.0), (181.0, 39.0, 10.0) };
        const int w = 120, h = 200;
        (double Rows, double Lean, double Clear) Look(double tall, double lean)
        {
            double rows = 0, top = 0, foot = 0, n = 0, m = 0, clear = 0;
            for (int k = 0; k < 12; k++)
            {
                var px = PixelEffectWork.Flames(w, h, 7 + k * 0.31, tall, lean, 1, inks);
                Assert.Equal(px, PixelEffectWork.Flames(w, h, 7 + k * 0.31, tall, lean, 1, inks));
                int first = h;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = (y * w + x) * 4;
                        Assert.True(px[i] <= px[i + 3] && px[i + 1] <= px[i + 3] && px[i + 2] <= px[i + 3]);        // ready to lay over a scene
                        if (px[i + 3] < 60) { clear++; continue; }
                        first = Math.Min(first, y);
                        double at = (x + 0.5) / w * 2 - 1;
                        if (y > h * 0.8) { foot += at; n++; } else if (y < h * 0.55) { top += at; m++; }
                    }
                rows += h - first;
            }
            return (rows / 12, m > 0 ? top / m - foot / n : 0, clear / (12.0 * w * h));
        }
        var (usual, low, windy) = (Look(1, 0), Look(0.5, 0), Look(1, 0.6));
        _output.WriteLine($"usual {usual}, low {low}, windy {windy}");
        Assert.InRange(usual.Rows, h * 0.6, h);
        Assert.InRange(usual.Clear, 0.35, 0.8);
        Assert.True(low.Rows < usual.Rows * 0.75);
        Assert.InRange(usual.Lean, -0.15, 0.15);
        Assert.True(windy.Lean > 0.15);
    }

    [Fact]
    public void On_a_light_page_the_usual_colours_can_be_seen_and_your_own_stay()
    {
        foreach (string kind in ParticleSettings.Kinds)
        {
            var (dark, light) = (ParticleMotion.Full(new ParticleSettings { Kind = kind }), ParticleMotion.Full(new ParticleSettings { Kind = kind }, light: true));
            Assert.Equal((dark.Rate, dark.Burst, dark.Life, dark.Size, dark.Speed, dark.Angle), (light.Rate, light.Burst, light.Life, light.Size, light.Speed, light.Angle));
            Assert.Equal(new[] { "#123456" }, ParticleMotion.Full(new ParticleSettings { Kind = kind, Colors = new() { "#123456" } }, light: true).Colors);
            if (kind is "snow" or "rain" or "dust") Assert.True(FigureInks.Contrast(light.Colors![0], "#F5F3EE") > 1.9 && FigureInks.Contrast(dark.Colors![0], "#F5F3EE") < 1.5, kind);
        }
    }

    [Fact]
    public async Task Snow_is_seen_on_a_light_page_and_white_over_a_picture()
    {
        string lake = Path.Combine(Path.GetTempPath(), $"clicktrail-air-{Guid.NewGuid():N}.png");
        try
        {
            File.WriteAllBytes(lake, ThumbnailMaker.OnSta(() =>
            {
                var visual = new System.Windows.Media.DrawingVisual();
                using (var dc = visual.RenderOpen()) dc.DrawRectangle(System.Windows.Media.Brushes.DarkSlateBlue, null, new System.Windows.Rect(0, 0, W, H));
                return ThumbnailMaker.Png(visual, W, H);
            }));
            string snow = """{ "type": "particles", "enter": "none", "particles": { "kind": "snow", "amount": 3 } }""", behind = $$"""{ "type": "image", "image": "{{lake.Replace('\\', '/')}}", "width": 1, "height": 1, "enter": "none" }""";
            var c = VideoComposition.FromJson($$"""
                { "schema": "clicktrail.video.v1", "canvas": { "width": {{W}}, "height": {{H}}, "fps": {{Fps}}, "progressBar": false, "background": "#F5F3EE", "background2": null }, "scenes": [
                  { "kind": "card", "seconds": 2, "transition": "cut" }, { "kind": "card", "seconds": 2, "transition": "cut", "elements": [ {{snow}} ] },
                  { "kind": "card", "seconds": 2, "transition": "cut", "elements": [ {{behind}} ] }, { "kind": "card", "seconds": 2, "transition": "cut", "elements": [ {{behind}}, {{snow}} ] } ] }
                """);
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
            async Task<(int Darker, int Lighter)> Changed(int without, int with)
            {
                byte[] a = await r.RenderAsync((int)((t.Starts[without] + 1) * Fps)), b = await r.RenderAsync((int)((t.Starts[with] + 1) * Fps));
                int darker = 0, lighter = 0;
                for (int i = 0; i < a.Length; i += 4) { int d = b[i + 1] - a[i + 1]; if (d < -20) darker++; else if (d > 20) lighter++; }
                return (darker, lighter);
            }
            var (page, picture) = (await Changed(0, 1), await Changed(2, 3));
            _output.WriteLine($"page {page}, picture {picture}");
            Assert.True(page.Darker > 800 && page.Lighter == 0);
            Assert.True(picture.Lighter > 800 && picture.Darker == 0);
        }
        finally { File.Delete(lake); }
    }

    [Fact]
    public void Fog_and_dust_are_as_thick_in_an_upright_frame()
    {
        foreach (string kind in new[] { "fog", "dust" })
        {
            var s = ParticleMotion.Full(new ParticleSettings { Kind = kind, Amount = 8 });
            // How much of the frame is covered, counted once for each that covers it.
            double Thick(double wide)
            {
                double all = 0;
                for (int k = 0; k < 40; k++) all += ParticleMotion.At(s, 20 + k * 3.7, wide * 1.1, 1).Where(p => Math.Abs(p.X) < wide / 2 && Math.Abs(p.Y) < 0.5).Sum(p => p.Opacity) / wide;
                return all / 40;
            }
            var (across, upright) = (Thick(16 / 9.0), Thick(9 / 16.0));
            _output.WriteLine($"{kind}: {across:0.0} across, {upright:0.0} upright");
            Assert.InRange(upright / across, 0.7, 1.7);
        }
    }

    [Theory]
    [InlineData("""{ "kind": "snow", "amount": 11 }""", "amount")]
    [InlineData("""{ "kind": "snow", "speed": -1 }""", "speed")]
    [InlineData("""{ "kind": "sparks", "of": "nobody" }""", "there is no \"nobody\" here")]
    [InlineData("""{ "kind": "sparks", "of": "title", "from": "point" }""", "not from both")]
    [InlineData("""{ "kind": "sparks", "of": "p" }""", "letters or an outline")]
    [InlineData("""{ "kind": "fire", "of": "title" }""", "embers")]
    [InlineData("""{ "kind": "snow", "from": "sky" }""", "air")]
    public void What_cannot_be_is_said_plainly(string particles, string says) =>
        Assert.Contains(Video($$"""{ "kind": "card", "title": "A", "seconds": 2, "elements": [ { "type": "particles", "id": "p", "particles": {{particles}} } ] }""").Validate(), p => p.Contains(says, StringComparison.Ordinal));
}
