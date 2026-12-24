using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Drawings made by hand in a finished frame: the right one at the right time, where it was drawn, with lines that are whole.</summary>
public sealed class DrawnFilmPicturesTests
{
    private const int W = 640, H = 480;

    private static (int R, int G, int B) At(byte[] picture, double x, double y, int width = W, int height = H)
    {
        int i = (Math.Clamp((int)(y * height), 0, height - 1) * width + Math.Clamp((int)(x * width), 0, width - 1)) * 4;
        return (picture[i + 2], picture[i + 1], picture[i]);
    }

    private static string Name((int R, int G, int B) c) => c switch
    {
        { R: > 200, G: < 60, B: < 60 } => "red", { R: < 60, G: > 200, B: < 60 } => "green", { R: < 60, G: < 60, B: > 200 } => "blue", { R: > 200, G: > 200, B: > 200 } => "white", { R: < 60, G: < 60, B: < 60 } => "black", _ => c.ToString(),
    };

    private static VideoComposition Video(string drawing, string more = "", int fps = 30, string canvas = "\"resolution\": \"VGA\"") => VideoComposition.FromJson($$"""
        { "canvas": { {{canvas}}, "fps": {{fps}}, "background": "#000000", "background2": "#000000" }, "scenes": [ { "kind": "card", "title": " ", "seconds": 1, "transition": "cut",
          "elements": [ { "type": "drawing", "drawing": {{drawing}}{{more}} } ] } ] }
        """);

    /// <summary>A paper of the frame's shape filled with one colour after the other.</summary>
    private static string Colours(int hold, params string[] colours) => $$"""{ "width": 1600, "height": 1200, "hold": {{hold}}, "frames": [ """
        + string.Join(", ", colours.Select(c => $$"""{ "strokes": [ { "line": "0 0, 1600 0, 1600 1200, 0 1200", "straight": true, "closed": true, "color": "none", "fill": "{{c}}" } ] }""")) + " ] }";

    private static CompositionRenderer Renderer(VideoComposition c)
    {
        Assert.Empty(c.Validate());
        return new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>());
    }

    [Theory]
    [InlineData(30, 2, "red red green green blue blue blue")]
    [InlineData(30, 3, "red red red green green green blue blue")]
    [InlineData(60, 2, "red red red red green green green green blue")]
    [InlineData(24, 1, "red green blue blue")]
    public async Task Every_drawing_is_seen_for_as_many_pictures_as_it_is_held(int fps, int hold, string expected)
    {
        using var r = Renderer(Video(Colours(hold, "#FF0000", "#00FF00", "#0000FF"), fps: fps));
        var seen = new List<string>();
        for (int k = 0; k < expected.Split(' ').Length; k++)
        {
            var (described, drawn) = await r.BothAsync(k);
            Assert.NotNull(described);
            Assert.True(described.AsSpan().SequenceEqual(drawn), $"picture {k}: described and painted differ");
            seen.Add(Name(At(await r.RenderAsync(k), 0.5, 0.5)));
        }
        Assert.Equal(expected, string.Join(' ', seen));
    }

    [Fact]
    public async Task What_is_drawn_stands_where_it_was_drawn_and_is_cut_at_the_edge_of_the_paper()
    {
        const string square = """{ "width": 1600, "height": 1200, "frames": [ { "strokes": [ { "line": "400 300, 800 300, 800 600, 400 600", "straight": true, "closed": true, "color": "#FF0000", "width": 20, "fill": "#0000FF" }, { "line": "1500 1100, 1900 1100", "color": "#00FF00", "width": 60 } ] } ] }""";
        using (var r = Renderer(Video(square)))
        {
            var p = await r.RenderAsync(0);
            Assert.Equal(("red", "blue", "red", "black", "black"), (Name(At(p, 0.25, 0.4)), Name(At(p, 0.4, 0.4)), Name(At(p, 0.4, 0.5)), Name(At(p, 0.23, 0.4)), Name(At(p, 0.52, 0.52))));
            Assert.Equal("green", Name(At(p, 0.999, 1100 / 1200.0)));
        }
        // Half as large, in a corner: the line that leaves the paper ends there.
        using (var r = Renderer(Video(square, """, "x": 0.25, "y": 0.25, "width": 0.5""")))
        {
            var p = await r.RenderAsync(0);
            Assert.Equal(("blue", "green", "black"), (Name(At(p, 0.2, 0.2)), Name(At(p, 0.495, 0.5 * 1100 / 1200)), Name(At(p, 0.51, 0.5 * 1100 / 1200))));
        }
        // On an upright frame the whole paper is seen, in the middle.
        using (var r = Renderer(Video(square, canvas: "\"width\": 360, \"height\": 640")))
        {
            var p = await r.RenderAsync(0);
            double Y(double y) => (320 - 135 + y / 1200 * 270) / 640;
            Assert.Equal(("blue", "red", "black"), (Name(At(p, 0.4, Y(480), 360, 640)), Name(At(p, 0.4, Y(600), 360, 640)), Name(At(p, 0.4, Y(660), 360, 640))));
        }
    }

    [Fact]
    public async Task A_line_is_as_wide_as_the_pen_was_pressed_and_has_no_gaps()
    {
        // From thin to wide and back, round a bend and over itself.
        const string film = """
            { "width": 1600, "height": 1200, "frames": [ { "strokes": [ { "line": "100 600 0.5, 800 600 3, 1500 600 0.5", "straight": true, "width": 40, "color": "#FFFFFF" } ] },
              { "strokes": [ { "line": "200 200 1, 600 900 2, 900 300 1.5, 500 300 3, 1200 900 1", "width": 30, "color": "#FFFFFF" } ] }, { "strokes": [ { "line": "800 600", "width": 80, "color": "#FFFFFF" }, { "line": "200 600 2", "width": 40, "color": "#FFFFFF" } ] } ] }
            """;
        using var r = Renderer(Video(film));
        var wedge = await r.RenderAsync(0);
        int Wide(byte[] p, double x) => Enumerable.Range(0, H).Count(y => At(p, x, (y + 0.5) / H) is { R: > 127, B: > 127 });     // not the card's own accent line
        // On the paper 20, 70 and 120 wide: on the screen two fifths of it.
        Assert.InRange(Wide(wedge, 100 / 1600.0), 7, 9);
        Assert.InRange(Wide(wedge, 450 / 1600.0), 26, 30);
        Assert.InRange(Wide(wedge, 800 / 1600.0), 46, 50);
        var bend = await r.RenderAsync(2);
        var way = DrawnLines.Read("200 200 1, 600 900 2, 900 300 1.5, 500 300 3, 1200 900 1", false, false, out _)![0].Points;
        Assert.All(way, q => Assert.True(At(bend, q.X / 1600, q.Y / 1200).R > 200, $"a hole at {q.X:0} {q.Y:0}"));
        // One touch of the pen is a round dot, twice as large when pressed twice as hard.
        var dots = await r.RenderAsync(4);
        Assert.Equal((32, 32), (Wide(dots, 0.5), Wide(dots, 200 / 1600.0)));
    }

    [Fact]
    public async Task A_drawing_can_be_drawn_line_by_line_before_it_moves()
    {
        const string film = """
            { "width": 1600, "height": 1200, "hold": 3, "frames": [ { "strokes": [ { "line": "100 200, 1500 200", "color": "#FF0000", "width": 60 }, { "line": "100 1000, 1500 1000", "color": "#00FF00", "width": 60 } ] }, { "strokes": [ { "line": "100 600, 1500 600", "color": "#0000FF", "width": 60 } ] } ] }
            """;
        using var r = Renderer(Video(film, """, "enter": { "kind": "draw", "seconds": 1, "ease": "line" }"""));
        async Task<string> Seen(int k)
        {
            var p = await r.RenderAsync(k);
            return string.Join(' ', new[] { (0.1, 200), (0.8, 200), (0.1, 1000), (0.8, 1000), (0.5, 600) }.Select(a => Name(At(p, a.Item1, a.Item2 / 1200.0))));
        }
        Assert.Equal("black black black black black", await Seen(0));
        Assert.Equal("red black black black black", await Seen(5));
        Assert.Equal("red red green black black", await Seen(19));
        Assert.Equal("red red green green black", await Seen(31));
        Assert.Equal("black black black black blue", await Seen(33));
        foreach (int k in new[] { 5, 19, 33 })
        {
            var (described, drawn) = await r.BothAsync(k);
            Assert.True(described.AsSpan().SequenceEqual(drawn), $"picture {k}");
        }
    }

    [Fact]
    public async Task Lines_without_a_colour_have_that_of_the_text_or_of_the_element()
    {
        const string film = """{ "width": 1600, "height": 1200, "frames": [ { "strokes": [ { "line": "100 600, 1500 600", "width": 80 } ] } ] }""";
        async Task<string> Seen(string canvas, string more)
        {
            using var r = Renderer(Video(film, more, canvas: canvas));
            return Name(At(await r.RenderAsync(0), 0.5, 0.5));
        }
        Assert.Equal("white", await Seen("\"resolution\": \"VGA\"", ""));
        Assert.Equal("green", await Seen("\"resolution\": \"VGA\"", """, "color": "#00FF00" """));
        var light = VideoComposition.FromJson($$"""{ "canvas": { "resolution": "VGA", "background": "#FFFFFF" }, "scenes": [ { "kind": "card", "title": " ", "transition": "cut", "elements": [ { "type": "drawing", "drawing": {{film}} } ] } ] }""");
        using var paper = Renderer(light);
        Assert.True(At(await paper.RenderAsync(0), 0.5, 0.5) is { R: < 90, G: < 90, B: < 90 });
    }
}
