using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>A name and a logo keep their corner of the frame: whatever else comes there stands beside, under or above them.</summary>
public sealed class BrandCornerTests : IDisposable
{
    private const int Fps = 10;
    private const string Name = "Programming lessons";
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static Scene Code(Action<Scene>? more = null) => With(new Scene { Kind = SceneKind.Code, Title = "A.cs", Language = "csharp", Code = "class A\n{\n}", Seconds = 1 }, more);
    /// <summary>A scene that shows nothing by itself, so that what is added is all there is to measure.</summary>
    private static Scene Empty(Action<Scene>? more = null) => With(new Scene { Kind = SceneKind.Card, Seconds = 6 }, more);
    private static Scene With(Scene s, Action<Scene>? more) { more?.Invoke(s); return s; }

    private static VideoComposition Video(int width, int height, params Scene[] scenes) => new()
    {
        Canvas = new CanvasLayer { Width = width, Height = height, Fps = Fps, ProgressBar = false },
        Scenes = scenes.ToList(),
    };

    private readonly Dictionary<string, byte[]> _drawn = new();

    /// <summary>A moment of a video. The same one is drawn once: most checks here share their pictures.</summary>
    private async Task<byte[]> Draw(VideoComposition c, double time)
    {
        string key = $"{time} {string.Join("|", c.Scenes.Select(s => s.Label))} {c.ToJson()}";
        if (_drawn.TryGetValue(key, out var known)) return known;
        var spoken = c.Scenes.Select((s, i) => (s.Narration, i)).Where(x => x.Narration is { Length: > 0 }).ToDictionary(x => x.i, _ => 5.0);
        using var r = new CompositionRenderer(new CompositionTimeline(c, spoken), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        return _drawn[key] = (byte[])(await r.RenderAsync((int)Math.Round(time * Fps))).Clone();
    }

    /// <summary>The smallest box round the dots for which this holds.</summary>
    private static Rect Box(int width, int dots, Func<int, bool> holds)
    {
        var box = Rect.Empty;
        for (int i = 0; i < dots; i++) if (holds(i)) box.Union(new Rect(i % width, i / width, 1, 1));
        return box;
    }

    /// <summary>Where a picture changes when something is added to the video.</summary>
    /// <param name="from">Only from this row on.</param>
    /// <param name="over">How much a dot must change to count.</param>
    private async Task<Rect> Added(VideoComposition c, double time, Action<VideoComposition> by, int from = 0, int over = 12)
    {
        var more = DeliveryPresets.Copy(c);
        by(more);
        var (with, without) = (await Draw(more, time), await Draw(c, time));
        int width = c.Canvas.Width!.Value;
        return Box(width, with.Length / 4, i => i >= from * width && Enumerable.Range(4 * i, 3).Any(k => Math.Abs(with[k] - without[k]) > over));
    }

    private string Logo(int w = 160, int h = 80)
    {
        string path = Path.Combine(_dir.Path, $"logo {w}x{h}.png");
        if (File.Exists(path)) return path;
        var dots = new byte[w * h * 4];
        for (int i = 0; i < dots.Length; i += 4) (dots[i], dots[i + 1], dots[i + 2], dots[i + 3]) = (60, 20, 220, 255);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, dots, w * 4)));
        using var file = File.Create(path);
        enc.Save(file);
        return path;
    }

    /// <summary>The name, the logo or both in a corner, and where each of them is in this video when nothing else is there.</summary>
    private async Task<(BrandLayer Brand, List<Rect> Places)> In(Corner corner, string what, VideoComposition c, double time)
    {
        var logo = new BrandLayer { Logo = Logo(), LogoCorner = corner };
        var name = new BrandLayer { Watermark = Name, WatermarkCorner = corner };
        if (what != "both") return what == "logo" ? (logo, new() { await Added(c, time, x => x.Brand = logo) }) : (name, new() { await Added(c, time, x => x.Brand = name) });
        var both = new BrandLayer { Logo = Logo(), LogoCorner = corner, Watermark = Name, WatermarkCorner = corner };
        var first = DeliveryPresets.Copy(c);
        first.Brand = logo;
        return (both, new() { await Added(c, time, x => x.Brand = logo), await Added(first, time, x => x.Brand = both) });
    }

    /// <summary>A sign that comes into a corner: what puts it there, when it is looked at (seconds of the middle scene), and that scene when it is not an empty one.</summary>
    private sealed record Sign(Corner At, Action<VideoComposition> Put, double When = 2.5, Scene? Scene = null, bool White = false, int Over = 12);

    private static Sign Of(string what)
    {
        static Overlay Keys(TextPlace place) => new() { Type = OverlayType.Keys, Start = 0.5, Text = "Ctrl+Shift+P", Place = place };
        static Overlay Countdown(TextPlace place) => new() { Type = OverlayType.Countdown, Start = 0.5, Seconds = 4, Text = "Think", Place = place };
        static Scene Play() => new()
        {
            Kind = SceneKind.Game, Seconds = 6,
            Game = new Game { Map = Enumerable.Repeat(new string(' ', 40), 8).Concat(Enumerable.Repeat(new string('#', 40), 2)).ToList(), Sprites = { ["hero"] = new GameSprite { Sheet = "sample:runner", At = new() { 20, 7 } } } },
        };
        return what switch
        {
            "keys at the top" => new(Corner.TopRight, x => x.Scenes[1].Overlays.Add(Keys(TextPlace.TopRight))),
            // A ring has a soft glow round it, which is not looked at.
            "a countdown at the top" => new(Corner.TopRight, x => x.Scenes[1].Overlays.Add(Countdown(TextPlace.TopRight)), Over: 24),
            // The whole picture gets a little darker: its white bars are looked for.
            "a pause" => new(Corner.TopRight, x => x.Scenes[1].Freezes.Add(new FreezeFrame { At = 0.5, Seconds = 4 }), White: true),
            "a badge of the speed" => new(Corner.TopRight, x => x.Scenes[1].SpeedUps.Add(new SpeedUp { Start = 0.2, End = 5.8, Rate = 2 }), 1.5),
            "hearts" => new(Corner.TopRight, x => x.Scenes[1].Game!.Health = 3, Scene: Play()),
            "keys at the bottom" => new(Corner.BottomRight, x => x.Scenes[1].Overlays.Add(Keys(TextPlace.BottomRight))),
            "a countdown at the bottom" => new(Corner.BottomRight, x => x.Scenes[1].Overlays.Add(Countdown(TextPlace.BottomRight)), Over: 24),
            "the countdown of a question" => new(Corner.BottomRight, x => x.Scenes[1].Countdown = 5, Over: 24),
            "a tag" => new(Corner.TopLeft, x => x.Scenes[1].Label = "Coming up"),
            "a key term" => new(Corner.TopLeft, x => x.Terms = new() { new KeyTerm { Term = "order", Meaning = "What a customer buys at one time" } }, 2, Empty(s => s.Narration = "An order has a total.")),
            "a score" => new(Corner.TopLeft, x => x.Scenes[1].Game!.Score = true, Scene: Play()),
            "the chapter's sign" => new(Corner.TopLeft, x => x.Canvas.Signpost = true),
            "the ring" => new(Corner.TopLeft, x => (x.Canvas.ProgressBar, x.Canvas.Progress) = (true, ProgressStyle.Ring)),
            _ => throw new ArgumentException(what),
        };
    }

    private static VideoComposition VideoFor(Sign sign, bool upright)
    {
        var c = Video(upright ? 360 : 640, upright ? 640 : 360, Code(), sign.Scene ?? Empty(), Code());
        (c.Scenes[0].Chapter, c.Scenes[1].Chapter, c.Scenes[2].Chapter) = ("Start", "First steps", "End");
        return c;
    }

    private async Task<Rect> Where(VideoComposition c, Sign sign)
    {
        double time = 1 + sign.When;
        if (!sign.White) return await Added(c, time, sign.Put, over: sign.Over);
        var more = DeliveryPresets.Copy(c);
        sign.Put(more);
        var drawn = await Draw(more, time);
        int width = c.Canvas.Width!.Value;
        return Box(width, drawn.Length / 4, i => i / width < c.Canvas.Height!.Value / 2 && drawn[4 * i] > 225 && drawn[4 * i + 1] > 225 && drawn[4 * i + 2] > 225);
    }

    /// <summary>Two boxes lie on each other by more than the soft edge of one of them.</summary>
    private static bool On(Rect a, Rect b) => a.Left < b.Right - 1 && b.Left < a.Right - 1 && a.Top < b.Bottom - 1 && b.Top < a.Bottom - 1;

    [Theory]
    [InlineData("keys at the top", false)]
    [InlineData("keys at the top", true)]
    [InlineData("a countdown at the top", false)]
    [InlineData("a countdown at the top", true)]
    [InlineData("a pause", false)]
    [InlineData("a badge of the speed", false)]
    [InlineData("hearts", false)]
    [InlineData("keys at the bottom", false)]
    [InlineData("a countdown at the bottom", false)]
    [InlineData("the countdown of a question", false)]
    [InlineData("a tag", false)]
    [InlineData("a tag", true)]
    [InlineData("a key term", false)]
    [InlineData("a key term", true)]
    [InlineData("a score", false)]
    [InlineData("the chapter's sign", false)]
    [InlineData("the chapter's sign", true)]
    [InlineData("the ring", false)]
    public async Task A_sign_keeps_clear_of_a_name_and_a_logo_in_its_corner(string what, bool upright)
    {
        var sign = Of(what);
        var c = VideoFor(sign, upright);
        bool top = sign.At != Corner.BottomRight, beside = what is "the chapter's sign" or "the ring";
        var usual = await Where(c, sign);
        Assert.False(usual.IsEmpty);
        foreach (string brand in new[] { "logo", "name", "both" })
        {
            var (shown, places) = await In(sign.At, brand, c, 1 + sign.When);
            var with = DeliveryPresets.Copy(c);
            with.Brand = shown;
            var now = await Where(with, sign);
            string told = $"{what}, {brand}: {now}, usually {usual}, the {brand} {string.Join(" and ", places)}";
            Assert.False(now.IsEmpty || places.Any(p => p.IsEmpty), told);
            Assert.All(places, p => Assert.False(On(now, p), told));
            Assert.True(now.Left >= 0 && now.Top >= 1 && now.Right <= c.Canvas.Width && now.Bottom <= c.Canvas.Height - 1, told);
            // It looks as it always does; a soft edge shows a little more or less on the ground there.
            Assert.True(Math.Abs(now.Width - usual.Width) <= 4 && Math.Abs(now.Height - usual.Height) <= 6, told);
            if (!places.Any(p => On(usual, p)))
            {
                // It was never on it: a name at the bottom right ends under keys and countdowns, and the signs of an upright video end before its edge.
                Assert.True(brand == "name" && !top || upright, told);
                Assert.Equal(usual, now);
            }
            else if (beside) Assert.True(now.Left >= places[0].Right && Math.Abs(now.Top - usual.Top) <= 1, told);
            else Assert.True(Math.Abs(now.Left - usual.Left) <= 2 && places.All(p => top ? now.Top >= p.Bottom : now.Bottom <= p.Top), told);
        }
        // With the name and the logo in another corner it is where it always is.
        var away = DeliveryPresets.Copy(c);
        away.Brand = (await In(sign.At == Corner.TopLeft ? Corner.BottomRight : upright ? Corner.TopLeft : Corner.BottomLeft, upright ? "logo" : "both", c, 1 + sign.When)).Brand;
        Assert.Equal(usual, await Where(away, sign));
    }

    [Theory]
    [InlineData("a tag")]
    [InlineData("a key term")]
    [InlineData("a score")]
    public async Task What_comes_at_the_top_left_stands_under_the_chapters_sign_and_a_logo_beside_it(string what)
    {
        var sign = Of(what);
        foreach (bool logo in new[] { false, true })
        {
            var c = VideoFor(sign, false);
            if (logo) c.Brand = new BrandLayer { Logo = Logo(), LogoCorner = Corner.TopLeft };
            var chapter = await Added(c, 1 + sign.When, x => x.Canvas.Signpost = true);
            c.Canvas.Signpost = true;
            var now = await Where(c, sign);
            Assert.False(now.IsEmpty || chapter.IsEmpty);
            Assert.True(now.Top >= chapter.Bottom && (!logo || now.Top >= 32), $"{now}, the chapter's sign {chapter}");
        }
    }

    [Fact]
    public async Task A_clip_of_a_teaser_shows_its_tag_under_the_chapters_sign()
    {
        var c = Video(640, 360, Code(s => (s.Chapter, s.Seconds) = ("First steps", 6)), Code(s => (s.Chapter, s.Title, s.Seconds) = ("More", "B.cs", 6)));
        c.Canvas.Signpost = true;
        var teaser = Teaser.Cut(c);
        string tag = Assert.Single(teaser.Scenes.Select(s => s.Label).OfType<string>(), x => x == "First steps");
        teaser.Canvas.Signpost = false;
        var without = DeliveryPresets.Copy(teaser);
        foreach (var s in without.Scenes) s.Label = null;
        Action<VideoComposition> tagged = x => x.Scenes[1].Label = tag;
        var sign = await Added(without, 3.5, x => x.Canvas.Signpost = true);
        without.Canvas.Signpost = true;
        var now = await Added(without, 3.5, tagged);
        Assert.False(now.IsEmpty || sign.IsEmpty);
        Assert.True(now.Top >= sign.Bottom, $"the tag {now}, the chapter's sign {sign}");
    }

    [Fact]
    public async Task A_tag_is_not_shown_under_a_sign_with_the_same_words()
    {
        // As in an opening made of a later scene: both its chapter and its tag are "Coming up".
        var c = Video(640, 360, Code(), Empty(), Code());
        (c.Scenes[0].Chapter, c.Scenes[1].Chapter, c.Scenes[2].Chapter) = ("Start", "Coming up", "End");
        Assert.False((await Added(c, 3.5, x => x.Scenes[1].Label = "Coming up")).IsEmpty);   // no sign: the tag says it
        c.Canvas.Signpost = true;
        Assert.True((await Added(c, 3.5, x => x.Scenes[1].Label = "Coming up")).IsEmpty);
        Assert.False((await Added(c, 3.5, x => x.Scenes[1].Label = "In four minutes")).IsEmpty);
    }

    [Fact]
    public async Task A_clip_with_a_close_up_of_code_keeps_its_tag()
    {
        var c = Video(640, 360, Code(), Code(s => { s.Seconds = 6; s.Focus.Add(new LineFocus { Lines = "1", At = new Moment { Seconds = 3 } }); }), Code());
        (c.Scenes[0].Chapter, c.Scenes[1].Chapter, c.Scenes[2].Chapter) = ("Start", "Coming up", "End");
        c.Canvas.Signpost = true;
        foreach (bool near in new[] { false, true })
        {
            double time = near ? 6 : 3;
            // The chapter's sign makes way for the close-up: there only the tag says what the clip is.
            Assert.Equal(near, (await Added(c, time, x => x.Scenes[1].Chapter = "Another chapter")).IsEmpty);
            Assert.False((await Added(c, time, x => x.Scenes[1].Label = "Coming up")).IsEmpty, $"no tag at {time} s");
        }
    }

    [Theory]
    [InlineData(Corner.TopRight)]
    [InlineData(Corner.TopLeft)]
    [InlineData(Corner.BottomRight)]
    [InlineData(Corner.BottomLeft)]
    public async Task Captions_keep_clear_of_a_logo(Corner corner)
    {
        bool top = corner is Corner.TopLeft or Corner.TopRight;
        const string words = "An order has a total, and the customer pays this total when the order is complete and everything has been sent to the right address.";
        foreach (var (width, height, wide) in new[] { (360, 360, 160), (360, 640, 160), (640, 360, 480) })
            foreach (string look in new[] { "lines", "words", "easy" })
            {
                if (width < height && top) continue;   // they are narrow enough there
                var c = Video(width, height, Empty(s => s.Narration = words));
                c.Canvas.CaptionPlace = top ? CaptionPlace.Top : CaptionPlace.Bottom;
                var logo = new BrandLayer { Logo = Logo(wide), LogoCorner = corner };
                var place = await Added(c, 2, x => x.Brand = logo);
                Action<VideoComposition> captions = x => (x.Canvas.Captions, x.Canvas.CaptionWords, x.Canvas.EasyCaptions) = (true, look == "words", look == "easy");
                var usual = await Added(c, 2, captions);
                c.Brand = logo;
                var now = await Added(c, 2, captions);
                string told = $"{look}, {width}x{height}: {now}, usually {usual}, the logo {place}";
                Assert.False(now.IsEmpty || usual.IsEmpty || place.IsEmpty, told);
                Assert.False(On(now, place), told);
                Assert.True(now.Left >= 1 && now.Right <= width - 1 && now.Top >= 1 && now.Bottom <= height - 1, told);
                // A name at the other side: between the two.
                c.Brand = new BrandLayer { Logo = Logo(wide), LogoCorner = corner, Watermark = "A name", WatermarkCorner = corner switch { Corner.TopRight => Corner.TopLeft, Corner.TopLeft => Corner.TopRight, Corner.BottomRight => Corner.BottomLeft, _ => Corner.BottomRight } };
                var bare = DeliveryPresets.Copy(c);
                bare.Brand = new BrandLayer();
                var name = await Added(bare, 2, x => x.Brand = new BrandLayer { Watermark = "A name", WatermarkCorner = c.Brand.WatermarkCorner });
                now = await Added(c, 2, captions);
                Assert.False(On(now, place) || On(now, name), $"{look}, {width}x{height}: {now}, the logo {place}, the name {name}");
            }
    }

    [Theory]
    [InlineData(CaptionStyle.Bar, Corner.BottomLeft)]
    [InlineData(CaptionStyle.Bar, Corner.BottomRight)]
    [InlineData(CaptionStyle.Pill, Corner.BottomLeft)]
    [InlineData(CaptionStyle.Pill, Corner.BottomRight)]
    [InlineData(CaptionStyle.Minimal, Corner.BottomLeft)]
    [InlineData(CaptionStyle.Minimal, Corner.BottomRight)]
    public async Task The_line_under_a_scene_keeps_clear_of_a_logo(CaptionStyle style, Corner corner)
    {
        foreach (var (width, height) in new[] { (640, 360), (360, 360), (360, 640) })
            foreach (string line in new[] { "The total is a number", "The total is a number, and the customer pays it when everything in the order is on its way to the right address" })
            {
                var c = Video(width, height, Code(s => (s.Code, s.Seconds) = (" ", 6)));
                c.Canvas.CaptionStyle = style;
                var logo = new BrandLayer { Logo = Logo(), LogoCorner = corner };
                // Under the place of the code, which makes room for the line.
                int under = (int)(height * (width < height ? 0.66 : 0.7));
                var place = await Added(c, 3, x => x.Brand = logo, under);
                Action<VideoComposition> put = x => x.Scenes[0].Caption = line;
                var usual = await Added(c, 3, put, under);
                c.Brand = logo;
                var now = await Added(c, 3, put, under);
                string told = $"{style}, {width}x{height}: {now}, usually {usual}, the logo {place}";
                Assert.False(now.IsEmpty || usual.IsEmpty || place.IsEmpty, told);
                Assert.False(On(now, place), told);
                Assert.True(now.Left >= 1 && now.Right <= width - 1, told);
                // One that ends before the logo is as it always is; one that ends close to it is a little narrower.
                if (!On(usual, place)) Assert.True(now.Top == usual.Top && now.Left == usual.Left && usual.Right - now.Right is >= 0 and <= 8, told);
                if (style == CaptionStyle.Pill) Assert.True(Math.Abs(now.Left + now.Right - width) <= 3, told);   // still in the middle
                if (line.Length < 50) continue;
                // With captions both the line and the code are higher than a logo.
                c.Canvas.Captions = true;
                var high = await Added(c, 3, put, (int)(height * 0.5));
                c.Brand = new BrandLayer();
                Assert.Equal(await Added(c, 3, put, (int)(height * 0.5)), high);
            }
    }

    [Fact]
    public async Task The_source_of_a_scene_begins_beside_a_logo()
    {
        foreach (var corner in new[] { Corner.BottomLeft, Corner.BottomRight })
        {
            var c = Video(640, 360, Code(s => (s.Code, s.Seconds) = (" ", 6)));
            var logo = new BrandLayer { Logo = Logo(), LogoCorner = corner };
            Action<VideoComposition> put = x => x.Scenes[0].Source = "Example from the handbook, page 12";
            var (place, usual) = (await Added(c, 3, x => x.Brand = logo, 250), await Added(c, 3, put, 250));
            c.Brand = logo;
            var now = await Added(c, 3, put, 250);
            string told = $"{corner}: {now}, usually {usual}, the logo {place}";
            Assert.False(now.IsEmpty || place.IsEmpty || On(now, place), told);
            if (corner == Corner.BottomRight) Assert.Equal(usual, now);
            else Assert.True(now.Left >= place.Right && Math.Abs(now.Top - usual.Top) <= 1 && Math.Abs(now.Width - usual.Width) <= 2, told);
        }
    }

    [Fact]
    public async Task A_logo_across_most_of_the_frame_breaks_nothing()
    {
        string wide = Logo(1600, 40);
        foreach (var corner in Enum.GetValues<Corner>())
            foreach (var style in Enum.GetValues<CaptionStyle>())
            {
                var c = Video(360, 640, Code(s => (s.Chapter, s.Caption, s.Seconds, s.Source) = ("First steps", "The total is a number", 4, "The handbook")));
                (c.Canvas.Signpost, c.Canvas.CaptionStyle) = (true, style);
                c.Brand = new BrandLayer { Logo = wide, LogoCorner = corner, Watermark = Name, WatermarkCorner = corner };
                Assert.Equal(360 * 640 * 4, (await Draw(c, 2)).Length);
                (c.Canvas.Captions, c.Scenes[0].Narration) = (true, "An order has a total.");
                Assert.Equal(360 * 640 * 4, (await Draw(c, 2)).Length);
            }
    }
}
