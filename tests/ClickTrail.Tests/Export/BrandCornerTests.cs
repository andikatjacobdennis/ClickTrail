using System.Windows;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>The chapter's sign keeps its place at the top left: whatever else comes there stands under it.</summary>
public sealed class BrandCornerTests
{
    private const int Fps = 10;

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

    [Theory]
    [InlineData("a tag")]
    [InlineData("a key term")]
    [InlineData("a score")]
    public async Task What_comes_at_the_top_left_stands_under_the_chapters_sign(string what)
    {
        var sign = Of(what);
        var c = VideoFor(sign, false);
        var chapter = await Added(c, 1 + sign.When, x => x.Canvas.Signpost = true);
        c.Canvas.Signpost = true;
        var now = await Where(c, sign);
        Assert.False(now.IsEmpty || chapter.IsEmpty);
        Assert.True(now.Top >= chapter.Bottom, $"{now}, the chapter's sign {chapter}");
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
}
