using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Layers scenes: a stack that lifts apart, points out each layer in turn and comes back together.</summary>
public sealed class LayerTests
{
    private static readonly TimedWord[] None = Array.Empty<TimedWord>();

    private static LayerStack Phone(params StackLayer[] extra) => new()
    {
        Shape = new() { 1, 2 },
        Items = new[] { "Glass", "Screen", "Battery" }.Select(n => new StackLayer { Name = n }).Concat(extra).ToList(),
    };

    private static List<TimedWord> Said(string text)
    {
        var list = new List<TimedWord>();
        double start = 0.5;
        foreach (var w in text.Split(' ')) { list.Add(new TimedWord(w, start, start + 0.3)); start += 0.4; }
        return list;
    }

    [Fact]
    public void It_lifts_apart_then_points_out_each_layer_in_turn()
    {
        var t = Layered.Plan(Phone(), None);
        Assert.Equal(0.8, t.Apart, 6);
        Assert.Equal(0, t.Open(0.5), 6);
        Assert.Equal(1, t.Open(t.Apart + LayerTimes.LiftSeconds), 6);
        Assert.Equal(3, t.Shown.Count);
        // The first is pointed out once the stack is apart, the rest at least a second apart, in order.
        Assert.True(t.Shown[0] >= t.Apart + LayerTimes.LiftSeconds);
        for (int k = 1; k < 3; k++) Assert.True(t.Shown[k] >= t.Shown[k - 1] + 1.0 - 1e-9, $"layer {k + 1}");
        Assert.Equal((1, 1.0), (t.Lit(t.Shown[1] + 0.5).Layer, t.Lit(t.Shown[1] + 0.5).Amount));
        // After the last, none is lit, so the whole stack is seen with all its names, which stay.
        Assert.Equal(-1, t.Lit(t.Shown[2] + LayerTimes.ShowSeconds + 2).Layer);
        Assert.Equal(1, t.Named(0, t.End), 6);
        Assert.Equal(0, t.Named(2, t.Shown[2] - 0.01), 6);
        Assert.True(t.End >= t.Shown[2] + LayerTimes.ShowSeconds);
    }

    [Fact]
    public void Each_layer_can_be_pointed_out_as_its_word_is_said_and_the_stack_closes()
    {
        var words = Said("under the glass sits the screen and then the battery that powers it all and now it closes again");
        var stack = Phone();
        stack.Items[0].At = new Moment { Word = "glass" };
        stack.Items[1].At = new Moment { Word = "screen" };
        stack.Items[2].At = new Moment { Word = "battery" };
        stack.Apart = new Moment { Seconds = 0 };
        stack.Together = new Moment { Word = "closes" };
        var t = Layered.Plan(stack, words);
        Assert.Equal(LessonSchedule.WordTime(words, "glass")!.Value, t.Shown[0], 6);
        Assert.Equal(LessonSchedule.WordTime(words, "screen")!.Value, t.Shown[1], 6);
        Assert.Equal(LessonSchedule.WordTime(words, "battery")!.Value, t.Shown[2], 6);
        double close = LessonSchedule.WordTime(words, "closes")!.Value;
        Assert.Equal(close, t.Together!.Value, 6);
        Assert.Equal(0, t.Open(close + LayerTimes.LiftSeconds), 6);
        Assert.Equal(0, t.Named(0, close + 0.5), 6);           // the names go as it closes
        Assert.True(t.End >= close + LayerTimes.LiftSeconds);

        // Two layers given the same word are kept a second apart.
        stack.Items[1].At = new Moment { Word = "glass" };
        var again = Layered.Plan(stack, words);
        Assert.Equal(again.Shown[0] + 1.0, again.Shown[1], 6);
    }

    [Fact]
    public void Layers_are_checked()
    {
        Assert.Contains(Layered.Problems(new LayerStack()), p => p.Contains("needs \"items\""));
        var stack = Phone(
            new StackLayer { Name = "Case", Look = "wood" },
            new StackLayer { Name = "Board", Colour = "green-ish" },
            new StackLayer { Name = "Frame", Thickness = 0.5 },
            new StackLayer { Name = "Chips", Blocks = new() { new() { 0.8, 0.1, 0.4, 0.2 } } },
            new StackLayer());
        stack.Side = "middle";
        stack.Shape = new() { 1 };
        var problems = Layered.Problems(stack).ToList();
        Assert.Contains(problems, p => p.Contains("layer 4 (\"Case\"): \"look\" is one of plain, glass, screen, board"));
        Assert.Contains(problems, p => p.Contains("\"green-ish\" is not a colour"));
        Assert.Contains(problems, p => p.Contains("\"thickness\" is a share of the stack's width, 0.01 to 0.3"));
        Assert.Contains(problems, p => p.Contains("layer 7 (\"Chips\"): block 1 is [x, y, width, depth]"));
        Assert.Contains(problems, p => p.Contains("layer 8 needs a \"name\""));
        Assert.Contains(problems, p => p.Contains("\"side\" is \"left\" or \"right\""));
        Assert.Contains(problems, p => p.Contains("\"shape\" is [width, depth]"));
        Assert.Empty(Layered.Problems(Phone()));
        var many = new LayerStack { Items = Enumerable.Range(1, 10).Select(i => new StackLayer { Name = "L" + i }).ToList() };
        Assert.Contains(Layered.Problems(many), p => p.Contains("too many to name clearly"));
    }

    private const string Json = """
        { "title": "Layers", "canvas": { "resolution": "HD", "fps": 15, "progressBar": false, "captions": false, "background": "#F3EFE7", "background2": "#E4DED2" },
          "scenes": [ { "kind": "layers", "title": "Under the glass", "seconds": 8, "layers": {
            "shape": [1, 2],
            "items": [
              { "name": "Glass", "note": "Keeps out dust", "look": "glass", "thickness": 0.02 },
              { "name": "Logic board", "look": "board", "blocks": [[0.1, 0.1, 0.4, 0.2, 0.1]] },
              { "name": "Battery", "note": "Stores the power", "colour": "#F2A93B" } ] } } ] }
        """;

    [Fact]
    public void A_layers_scene_is_written_in_the_composition_checked_and_drawn()
    {
        var c = VideoComposition.FromJson(Json);
        Assert.Empty(c.Validate());
        var again = VideoComposition.FromJson(c.ToJson());
        Assert.Equal(3, again.Scenes[0].Layers!.Items.Count);
        Assert.Equal("board", again.Scenes[0].Layers!.Items[1].Look);

        // Belongs to its own kind, and that kind needs it.
        var wrong = VideoComposition.FromJson(Json.Replace("\"kind\": \"layers\"", "\"kind\": \"card\""));
        Assert.Contains(wrong.Validate(), p => p.Contains("\"layers\" belongs to layers scenes"));
        var empty = VideoComposition.FromJson(Json);
        empty.Scenes[0].Layers = null;
        Assert.Contains(empty.Validate(), p => p.Contains("a layers scene needs \"layers\""));

        var texts = new List<string>();
        int shapes = 0;
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            var times = t.Lesson(0)?.Layers;
            Assert.NotNull(times);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            // Once every layer has been pointed out, all the names and numbers are there.
            r.Render(t.Starts[0] + times!.Shown[^1] + LayerTimes.ShowSeconds + 0.3);
            void Walk(Drawing d)
            {
                if (d is DrawingGroup g) foreach (var child in g.Children) Walk(child);
                else if (d is GeometryDrawing) shapes++;
                else if (d is GlyphRunDrawing { GlyphRun.Characters: { } chars }) texts.Add(new string(chars.ToArray()));
            }
            Walk(r.LastDrawing!);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        foreach (var name in new[] { "Glass", "Logic board", "Battery", "Keeps out dust", "Stores the power", "1", "2", "3" })
            Assert.Contains(texts, x => x.Trim() == name);
        Assert.True(shapes > 60, $"three slabs with their sides, a chip, the lines of the board and the marks ({shapes} shapes)");
    }

    [Fact]
    public void Layer_names_are_read_by_the_spelling_check()
    {
        var c = VideoComposition.FromJson(Json);
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Where it is kept", Seconds = 3 });
        c.Scenes[0].Layers!.Items[2].Name = "Data-base";
        c.Scenes[1].Subtitle = "The database";
        Assert.Contains(ContentChecks.Spellings(c), n => n.Text.Contains("\"Data-base\" (scene 1)") && n.Text.Contains("\"database\" (scene 2)"));
    }
}
