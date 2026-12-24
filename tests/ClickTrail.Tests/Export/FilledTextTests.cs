using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Letters filled with a picture or a clip: which part of it is seen in them, that it moves on, and that the words can be read.</summary>
public sealed class FilledTextTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private const int W = 640, H = 360;
    private string Name(string file) => Path.Combine(_dir.Path, file).Replace('\\', '/');

    /// <summary>A picture whose colour is worked out for each place, from 0 to 1 across and down.</summary>
    private string Picture(string file, Func<double, double, (int R, int G, int B)> colour, int w = 320, int h = 180)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (r, g, b) = colour((x + 0.5) / w, (y + 0.5) / h);
                int o = (y * w + x) * 4;
                (px[o], px[o + 1], px[o + 2], px[o + 3]) = ((byte)b, (byte)g, (byte)r, 255);
            }
        return new DrawnPictures.Drawn(px, Array.Empty<float>(), w, h).Save(Name(file)).Replace('\\', '/');
    }

    private static readonly (int R, int G, int B) Red = (240, 90, 80), Green = (90, 220, 110), Blue = (110, 160, 255), Yellow = (250, 210, 80);

    private static VideoComposition Read(string scene, string canvas = "") => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "canvas": { "width": 640, "height": 360, "fps": 15, "progressBar": false, "background": "#101828", "background2": "#101828"{{canvas}} }, "scenes": [ {{scene}} ] }
        """);

    private static CompositionRenderer Drawer(VideoComposition c) => new(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };

    /// <summary>How many points of a part of the frame are of a colour, by what they are nearest to.</summary>
    private static int Count(byte[] frame, (int R, int G, int B) colour, double left = 0, double right = 1, double top = 0, double bottom = 1)
    {
        int n = 0;
        for (int y = (int)(top * H); y < (int)(bottom * H); y++)
            for (int x = (int)(left * W); x < (int)(right * W); x++)
            {
                int i = (y * W + x) * 4;
                if (Math.Abs(frame[i + 2] - colour.R) < 26 && Math.Abs(frame[i + 1] - colour.G) < 26 && Math.Abs(frame[i] - colour.B) < 26) n++;
            }
        return n;
    }

    // ------------------------------------------------------------------ which part of the picture is seen

    [Fact]
    public async Task A_title_shows_the_picture_as_through_a_window()
    {
        string halves = Picture("halves.png", (x, _) => x < 0.5 ? Red : Green), rows = Picture("rows.png", (_, y) => y < 0.5 ? Blue : Yellow, 200, 400);
        using var one = Drawer(Read($$"""{ "kind": "card", "layout": "centered", "title": "HOME", "titleFill": "{{halves}}", "seconds": 4 }"""));
        var frame = await one.RenderAsync(40);
        Assert.True(Count(frame, Red, 0, 0.49) > 3000 && Count(frame, Green, 0.51, 1) > 3000, "each half of the words shows its half of the picture");
        Assert.Equal((0, 0), (Count(frame, Red, 0.51, 1), Count(frame, Green, 0, 0.49)));

        // A picture higher than the words: its upper part, its lower part, or both halves from its middle.
        foreach (var (y, upper, lower) in new[] { (0.0, true, false), (1.0, false, true), (0.5, true, true) })
        {
            using var tall = Drawer(Read($$"""{ "kind": "card", "layout": "centered", "title": "HOME", "titleFill": { "image": "{{rows}}", "y": {{y.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }, "seconds": 4 }"""));
            var drawn = await tall.RenderAsync(40);
            Assert.Equal((upper, lower), (Count(drawn, Blue) > 1500, Count(drawn, Yellow) > 1500));
        }

        // Twice as large, only one of its halves is left at a side.
        using var near = Drawer(Read($$"""{ "kind": "card", "layout": "centered", "title": "HOME", "titleFill": { "image": "{{halves}}", "zoom": 2, "x": 0 }, "seconds": 4 }"""));
        var large = await near.RenderAsync(40);
        Assert.True(Count(large, Red) > 6000);
        Assert.Equal(0, Count(large, Green));

        // Moving, the border goes over the words, to the right for a number above 0.
        using var moving = Drawer(Read($$"""{ "kind": "card", "layout": "centered", "title": "HOME", "titleFill": { "image": "{{halves}}", "drift": 0.4 }, "seconds": 4 }"""));
        double Border(byte[] f) => Count(f, Red) / (double)(Count(f, Red) + Count(f, Green));
        double early = Border(await moving.RenderAsync(12)), late = Border(await moving.RenderAsync(50));
        output.WriteLine($"Red part of the words: {early:0.00}, later {late:0.00}");
        Assert.True(late > early + 0.12);
    }

    [Fact]
    public async Task A_clip_plays_on_in_the_letters()
    {
        // Two seconds: red, then green, with a dark start of every second.
        string clip = (await DrawnFilms.SaveAsync(Name("two.mp4"), 320, 180, 15, 30, i => Plain(320, 180, i < 15 ? Red : Green))).Replace('\\', '/');
        var c = Read($$"""
            { "kind": "card", "layout": "left", "title": "On and on", "titleFill": "{{clip}}", "seconds": 5, "elements": [
              { "type": "text", "text": "words", "x": 0.8, "y": 0.85, "size": 2, "textFill": { "clip": "{{clip}}", "play": { "from": 1, "to": 2, "play": "hold" } }, "enter": "none" } ] }
            """);
        Assert.Empty(c.Validate());
        using var r = Drawer(c);
        foreach (var (at, first) in new[] { (0.8, true), (1.5, false), (2.5, true), (3.5, false), (4.4, true) })
        {
            var frame = await r.RenderAsync((int)(at * 15));
            Assert.Equal((first, !first), (Count(frame, Red, 0, 1, 0, 0.72) > 1500, Count(frame, Green, 0, 1, 0, 0.72) > 1500));
            Assert.True(Count(frame, Green, 0.6, 1, 0.72) > 150, "held on its first second");   // from 1 on it is green
            var (described, drawn) = await r.BothAsync((int)(at * 15));
            Assert.Equal(described, drawn);
        }
    }

    private static byte[] Plain(int w, int h, (int R, int G, int B) c)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)c.B, (byte)c.G, (byte)c.R, 255);
        return px;
    }

    [Theory]
    [InlineData("pop", "letter")]
    [InlineData("rise", "word")]
    [InlineData("type", "letter")]
    public async Task Letters_that_come_one_by_one_keep_their_part_of_the_picture(string kind, string by)
    {
        string halves = Picture($"by-{kind}.png", (x, y) => ((int)(60 + 190 * x), (int)(120 + 130 * y), 200));
        string Scene(string enter) => $$"""{ "kind": "card", "title": "", "seconds": 5, "elements": [ { "type": "text", "text": "two words", "x": 0.5, "y": 0.5, "size": 3, "textFill": "{{halves}}", "enter": {{enter}} } ] }""";
        using var whole = Drawer(Read(Scene("\"none\"")));
        using var parts = Drawer(Read(Scene($$"""{ "kind": "{{kind}}", "by": "{{by}}" }""")));
        var (a, b) = (await whole.RenderAsync(60), await parts.RenderAsync(60));
        int off = 0, most = 0;
        for (int i = 0; i < a.Length; i++) { int d = Math.Abs(a[i] - b[i]); most = Math.Max(most, d); if (d > 24) off++; }
        output.WriteLine($"{kind} by {by}: {off} values differ by more than 24, at most {most}");
        Assert.True(off < 60 || kind == "type" && off < 2500);   // typed: its cursor may still blink
        Assert.True(Count(a, (60, 180, 200), 0, 0.5) + Count(a, (240, 180, 200), 0.5, 1) > 50);
        var (described, drawn) = await parts.BothAsync(9);
        Assert.Equal(described, drawn);
    }

    [Theory]
    [InlineData("centered", "rise")]
    [InlineData("centered", "typewriter")]
    [InlineData("left", "words")]
    [InlineData("left", "wipe")]
    [InlineData("picture", "zoom")]
    [InlineData("chapter", "rise")]
    [InlineData("end-screen", "rise")]
    [InlineData("end-screen", "words")]
    [InlineData("behind", "rise")]
    [InlineData("behind", "words")]
    [InlineData("behind", "typewriter")]
    public async Task Every_card_shows_it_and_marked_words_keep_the_accent(string layout, string animation)
    {
        string fill = Picture("fill.png", (_, _) => Blue), sky = Picture("sky.png", (x, y) => x > 0.4 && x < 0.6 && y > 0.5 ? (200, 60, 40) : (40, 60, 80));
        var c = Read($$"""
            { "kind": "card", "layout": "{{layout}}", "animation": "{{animation}}", "title": "Seven *new* words", "titleFill": "{{fill}}", "image": {{(layout is "picture" or "behind" ? $"\"{sky}\"" : "null")}},
              "subject": {{(layout == "behind" ? "[0.35, 0.45, 0.3, 0.55]" : "null")}}, "seconds": 5 }
            """);
        Assert.Empty(c.Validate());
        using var r = Drawer(c);
        var frame = await r.RenderAsync(60);
        // In a picture the letters are made lighter still.
        int blue = layout == "behind" ? Enumerable.Range(0, W * H).Count(i => frame[i * 4] > 215 && frame[i * 4] - frame[i * 4 + 2] > 50) : Count(frame, Blue);
        output.WriteLine($"{layout}, {animation}: {blue} points of the picture's colour");
        Assert.True(blue > (layout is "centered" or "left" or "behind" ? 2500 : 350));
        Assert.True(Count(frame, (245, 194, 61)) > 60, "the marked word");
        foreach (int at in new[] { 4, 60 })
        {
            var (described, drawn) = await r.BothAsync(at);
            Assert.Equal(described, drawn);
        }
    }

    [Fact]
    public async Task All_titles_can_have_it_and_a_formula_in_one_too()
    {
        string fill = Picture("all.png", (_, _) => Blue);
        var c = Read("""{ "kind": "card", "title": "One" , "seconds": 3 }, { "kind": "card", "layout": "split", "title": "Two", "seconds": 3 }, { "kind": "card", "title": "Three", "titleColors": ["#F05A50", "#F05A50"], "seconds": 3 }, { "kind": "card", "title": "So $x^2 + 1$", "seconds": 3 }""", $", \"titleFill\": \"{fill}\"");
        Assert.Empty(c.Validate());
        using var r = Drawer(c);
        var t = new CompositionTimeline(c);
        async Task<byte[]> Of(int scene) => await r.RenderAsync((int)((t.Starts[scene] + 2) * 15));
        Assert.True(Count(await Of(0), Blue) > 2500);
        Assert.Equal(0, Count(await Of(1), Blue));       // on the accent panel letters are plain
        var red = await Of(2);
        Assert.True(Count(red, Red) > 150 && Count(red, Blue) == 0);   // its own two colours
        // The formula is the right half of the title: drawn in the same picture, not left out.
        var maths = await Of(3);
        output.WriteLine($"Formula: {Count(maths, Blue, 0, 0.35)} points left of it, {Count(maths, Blue, 0.35, 1)} in it");
        Assert.True(Count(maths, Blue, 0, 0.35) > 400 && Count(maths, Blue, 0.35, 1) > 800);
    }

    // ------------------------------------------------------------------ that it can be read

    [Fact]
    public void What_is_too_near_the_ground_is_lifted_just_enough_and_the_rest_stays()
    {
        var random = new Random(7);
        double worst = 99;
        foreach (var ground in new (byte R, byte G, byte B)[] { (0, 0, 0), (16, 24, 40), (60, 60, 60), (104, 104, 104), (128, 128, 128), (0x25, 0x63, 0xEB), (190, 190, 190), (244, 241, 234), (255, 255, 255) })
        {
            double under = PictureInk.Light(ground.R, ground.G, ground.B);
            var (up, limit) = PictureInk.On(under, 3.3);
            var px = new byte[4000];
            for (int i = 0; i < px.Length; i++) px[i] = i % 4 == 3 ? (byte)255 : (byte)random.Next(256);
            var before = (byte[])px.Clone();
            PictureInk.Keep(px, up, limit, 255, 255, 255);
            for (int i = 0; i < px.Length; i += 4)
            {
                double was = PictureInk.Light(before[i + 2], before[i + 1], before[i]), now = PictureInk.Light(px[i + 2], px[i + 1], px[i]);
                worst = Math.Min(worst, (Math.Max(now, under) + 0.05) / (Math.Min(now, under) + 0.05));
                Assert.True(up ? now >= was - 0.01 : now <= was + 0.01);
                if (up ? was >= 1.5 * limit + 0.001 && 1.5 * limit <= 1 : was <= limit / 2) Assert.Equal(before.Skip(i).Take(3), px.Skip(i).Take(3));
            }
            // What was lighter stays lighter: shapes in the picture are kept.
            var greys = new byte[256 * 4];
            for (int v = 0; v < 256; v++) (greys[v * 4], greys[v * 4 + 1], greys[v * 4 + 2], greys[v * 4 + 3]) = ((byte)v, (byte)v, (byte)v, 255);
            PictureInk.Keep(greys, up, limit, 255, 255, 255);
            for (int v = 1; v < 256; v++) Assert.True(greys[v * 4] >= greys[v * 4 - 4]);
        }
        output.WriteLine($"The least contrast of any colour with any ground: {worst:0.00} : 1");
        Assert.True(worst >= 3.0);
    }

    [Theory]
    [InlineData("#101828", "readable")]
    [InlineData("#F4F1EA", "readable")]
    [InlineData("#101828", "as it is")]
    [InlineData("#F4F1EA", "as it is")]
    public async Task The_check_says_when_the_words_are_lost_in_their_ground(string background, string how)
    {
        // A picture as dark, or as light, as the ground in most of it.
        string same = Picture("same.png", (x, _) => background == "#101828" ? x < 0.7 ? (24, 34, 50) : (220, 220, 220) : x < 0.7 ? (225, 222, 214) : (30, 40, 60));
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "canvas": { "resolution": "HD", "fps": 15, "background": "{{background}}" }, "scenes": [
              { "kind": "card", "title": "Can you read this", "titleFill": { "image": "{{same}}", "readable": {{(how == "readable" ? "true" : "false")}} }, "seconds": 4 } ] }
            """);
        Assert.Empty(c.Validate());
        var found = await Task.Run(() => { using var r = Drawer(c); return LookCheck.Find(new CompositionTimeline(c), r); });
        output.WriteLine(string.Join("\n", found.Select(f => f.Text)));
        Assert.Equal(how == "readable", !found.Any(f => f.Kind == "contrast"));
        if (how != "readable") Assert.Contains(found, f => f.Text.Contains("\"readable\"", StringComparison.Ordinal) && f.Text.Contains(background == "#101828" ? "as dark as" : "as light as", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_word_wider_than_its_room_is_made_smaller_not_cut()
    {
        using var r = Drawer(Read("""{ "kind": "card", "title": "", "seconds": 3, "elements": [ { "type": "text", "text": "UNBREAKABLE", "x": 0.5, "y": 0.5, "size": 6, "width": 0.6, "color": "#FFFFFF", "enter": { "kind": "pop", "by": "letter" } } ] }"""));
        var frame = await r.RenderAsync(40);
        int left = W, right = 0, columns = 0;
        for (int x = 0; x < W; x++)
        {
            bool any = false;
            for (int y = 0; y < H; y++) any |= frame[(y * W + x) * 4] > 200;
            if (any) (left, right, columns) = (Math.Min(left, x), x, columns + 1);
        }
        Assert.InRange(right - left, W * 0.55, W * 0.61);   // all eleven letters beside each other, as wide as the room
        Assert.InRange(columns, W * 0.45, W * 0.6);
    }

    // ------------------------------------------------------------------ how it is written

    [Fact]
    public void A_file_name_is_enough_and_the_rest_is_said_when_wanted()
    {
        var c = VideoComposition.FromText("""
            { "schema": "clicktrail.video.v1", "canvas": { "titleFill": "sea.mp4" }, "scenes": [
              { "kind": "card", "title": "A", "titleFill": "sea.jpg", "seconds": 3, "elements": [ { "type": "text", "text": "B", "textFill": { "clip": "sea.mp4", "play": { "speed": 0.5 }, "zoom": 1.5 } } ] },
              { "kind": "card", "title": "B", "titleFill": { "image": "sea.jpg", "drift": -0.2, "readable": false, "fix": { "sharpen": 0.2 } }, "seconds": 3 } ] }
            """);
        Assert.Empty(c.Unknown);
        Assert.Empty(c.Validate());
        Assert.Equal(("sea.mp4", "loop"), (c.Canvas.TitleFill!.Clip, c.Canvas.TitleFill.Playing.Play));
        Assert.Equal("sea.jpg", c.Scenes[0].TitleFill!.Image);
        var words = c.Scenes[0].Elements![0].TextFill!;
        Assert.Equal((0.5, "loop", 1.5), (words.Playing.Speed, words.Playing.Play, words.Zoom));
        // Written as short as it was, and read again as the same.
        string json = c.ToJson();
        Assert.Contains("\"titleFill\": \"sea.jpg\"", json, StringComparison.Ordinal);
        Assert.Equal(json, VideoComposition.FromJson(json).ToJson());
        Assert.Equal((-0.2, false, 0.2), VideoComposition.FromJson(json).Scenes[1].TitleFill is { } f ? (f.Drift, f.Readable, f.Fix!.Sharpen) : default);
        // Its files are named, and pointed to anew.
        var files = CompositionFiles.Of(c);
        Assert.Equal(new[] { "sea.mp4", "sea.jpg", "sea.mp4", "sea.jpg" }, files.Where(x => x.What.EndsWith("in the letters", StringComparison.Ordinal)).Select(x => x.Path));
        foreach (var file in files) file.Set("x/" + file.Path);
        Assert.Equal(("x/sea.mp4", "x/sea.jpg", "x/sea.mp4"), (c.Canvas.TitleFill.Clip, c.Scenes[0].TitleFill!.Image, words.Clip));
    }

    [Theory]
    [InlineData("""{ "kind": "card", "title": "A", "titleFill": "a.jpg", "titleColors": ["#FF0000", "#00FF00"] }""", "\"titleFill\" or \"titleColors\"")]
    [InlineData("""{ "kind": "card", "layout": "split", "title": "A", "titleFill": "a.jpg" }""", "use \"centered\" or \"left\"")]
    [InlineData("""{ "kind": "code", "title": "A", "code": "x", "titleFill": "a.jpg" }""", "\"textFill\"")]
    [InlineData("""{ "kind": "card", "title": "A", "titleFill": { "zoom": 2 } }""", "\"titleFill\": \"sea.jpg\"")]
    [InlineData("""{ "kind": "card", "title": "A", "titleFill": { "image": "a.jpg", "clip": "a.mp4" } }""", "not both")]
    [InlineData("""{ "kind": "card", "title": "A", "titleFill": { "image": "a.jpg", "play": { "speed": 2 } } }""", "\"drift\": 0.2")]
    [InlineData("""{ "kind": "card", "title": "A", "titleFill": { "clip": "a.mp4", "drift": 0.2 } }""", "a clip moves by itself")]
    [InlineData("""{ "kind": "card", "title": "A", "titleFill": { "image": "a.jpg", "zoom": 0.5 } }""", "must be 1")]
    [InlineData("""{ "kind": "card", "title": "A", "titleFill": { "image": "a.jpg", "x": 3 } }""", "0 (left, top) to 1")]
    [InlineData("""{ "kind": "card", "title": "A", "titleFill": { "clip": "a.mp4", "play": { "volume": 0.5 } } }""", "\"sounds\"")]
    [InlineData("""{ "kind": "card", "title": "A", "elements": [ { "type": "badge", "text": "B", "textFill": "a.jpg" } ] }""", "\"text\" element")]
    [InlineData("""{ "kind": "card", "title": "A", "elements": [ { "type": "text", "text": "B", "color2": "#FF0000", "textFill": "a.jpg" } ] }""", "\"color2\"")]
    public void What_is_wrong_is_said_with_what_to_write(string scene, string said) =>
        Assert.Contains(Read(scene).Validate(), p => p.StartsWith("Scene 1", StringComparison.Ordinal) && p.Contains(said, StringComparison.Ordinal));

    [Fact]
    public void Names_that_are_not_known_are_said_at_once()
    {
        var wrong = Assert.ThrowsAny<Exception>(() => VideoComposition.FromText("""{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "A", "titleFill": { "clip": "a.mp4", "size": 2 } } ] }"""));
        Assert.Contains("\"size\" is not known", wrong.Message + wrong.InnerException?.Message, StringComparison.Ordinal);
        Assert.Contains("\"zoom\"", wrong.Message + wrong.InnerException?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void In_high_contrast_all_letters_are_whole_and_plain()
    {
        var c = VideoComposition.FromText("""
            { "schema": "clicktrail.video.v1", "canvas": { "titleFill": "sea.mp4" }, "scenes": [
              { "kind": "card", "layout": "behind", "title": "A", "image": "a.jpg", "subject": [0.2, 0.2, 0.5, 0.5], "titleFill": "sea.jpg", "seconds": 3 },
              { "kind": "image", "image": "a.jpg", "subject": [0.2, 0.2, 0.5, 0.5], "seconds": 3, "elements": [ { "type": "text", "text": "B", "behind": "subject", "textFill": "sea.jpg" } ] } ] }
            """);
        Assert.Empty(c.Validate());
        AccessCopies.HighContrast(c);
        Assert.Empty(c.Validate());
        Assert.Null(c.Canvas.TitleFill);
        Assert.True(c.Scenes.All(s => s.TitleFill is null) && c.Scenes[1].Elements![0] is { TextFill: null, Behind.Of: null });
        Assert.Equal(CardLayout.Picture, c.Scenes[0].Layout);
    }

    [Fact]
    public async Task A_file_that_is_not_there_leaves_plain_letters_and_is_said()
    {
        var c = Read($$"""{ "kind": "card", "title": "HOME", "titleFill": "{{Name("nowhere/sea.jpg")}}", "seconds": 3, "elements": [ { "type": "text", "text": "words", "y": 0.8, "textFill": "{{Name("nowhere/sea.mp4")}}" } ] }""");
        using var r = Drawer(c);
        Assert.True(Count(await r.RenderAsync(30), (255, 255, 255)) > 2000);
        var found = new VideoStudio(new VideoWriter(new QuietNarrator(null)) { CacheFolder = null }).Checked(c, measure: false);
        string all = string.Join("\n", found.Sections.SelectMany(s => s.Found).Select(n => n.Text).Concat(found.Problems));
        Assert.Contains("sea.jpg", all, StringComparison.Ordinal);
        Assert.Contains("sea.mp4", all, StringComparison.Ordinal);
    }
}
