using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>Boxes, labels and words that lie over each other are said before rendering.</summary>
public class OverlapTests
{
    private readonly ITestOutputHelper _output;

    public OverlapTests(ITestOutputHelper output) => _output = output;

    private List<LookCheck.Problem> Check(VideoComposition c)
    {
        List<LookCheck.Problem> found = new();
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var t = new CompositionTimeline(c, Pacing.EstimatedNarration(c));
                using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
                found = LookCheck.Find(t, r);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        foreach (var p in found.Where(p => p.Kind == "overlap")) _output.WriteLine($"{p.Scene + 1} {p.Time:0.0} {p.Text}");
        return found;
    }

    private static VideoComposition Video(params string[] scenes) =>
        VideoComposition.FromJson("{ \"canvas\": { \"resolution\": \"HD\", \"fps\": 15 }, \"scenes\": [ " + string.Join(", ", scenes) + " ] }");

    // ------------------------------------------------------------------ worked out from places

    private static RecordedShape Box(string id, double x, double y, ShapeOutline outline = ShapeOutline.Rectangle) => new(id, NodeKind.Class, outline, "Box " + id, x, y, 100, 60);
    private static RecordedLabel Label(string text, double x, double y) => new(text, LabelRole.Name, null, 0, null, x, y, 80, 20);
    private static RecordedLine Line(string from, string to, params (double, double)[] points) => new(0, from, to, EdgeStyle.Uses, false, points);

    private static DiagramRecord Drawn(IEnumerable<RecordedShape> shapes, IEnumerable<RecordedLabel>? labels = null, IEnumerable<RecordedLine>? lines = null)
    {
        var d = new DiagramRecord();
        d.Shapes.AddRange(shapes);
        d.Labels.AddRange(labels ?? Array.Empty<RecordedLabel>());
        d.Lines.AddRange(lines ?? Array.Empty<RecordedLine>());
        return d;
    }

    [Fact]
    public void Boxes_on_each_other_are_named_with_what_to_do()
    {
        Assert.Empty(Overlaps.Of(Drawn(new[] { Box("A", 0, 0), Box("B", 120, 0), Box("C", 0, 61) })));
        Assert.Empty(Overlaps.Of(Drawn(new[] { Box("A", 0, 0), Box("B", 98, 0) })));   // they touch: no more than a line's width
        Assert.Equal(new[] { "\"Box A\" and \"Box B\" lie over each other: show fewer boxes at once, or make two diagrams of it." }, Overlaps.Of(Drawn(new[] { Box("A", 0, 0), Box("B", 80, 20) })));
        Assert.Equal(new[] { "\"Box A\" and \"Box B\" lie over each other: give one of them another \"x\" or \"y\", or leave them out and it is placed for you." },
            Overlaps.Of(Drawn(new[] { Box("A", 0, 0), Box("B", 0, 0) }), new[] { "B" }));
    }

    [Fact]
    public void Labels_on_boxes_and_on_labels_are_named()
    {
        var boxes = new[] { Box("A", 0, 0), Box("B", 300, 0) };
        Assert.Empty(Overlaps.Of(Drawn(boxes, new[] { Label("uses", 160, 20), Label("reads", 160, 45) })));
        Assert.Equal(new[] { "The labels \"uses\" and \"reads\" lie over each other: make them shorter, or leave one out." }, Overlaps.Of(Drawn(boxes, new[] { Label("uses", 160, 20), Label("reads", 180, 28) })));
        Assert.Equal(new[] { "The label \"uses\" lies over \"Box B\": make it shorter, or leave it out." }, Overlaps.Of(Drawn(boxes, new[] { Label("uses", 260, 20) })));
    }

    [Fact]
    public void A_line_through_a_box_that_is_not_its_end_is_named()
    {
        var boxes = new[] { Box("A", 0, 0), Box("B", 200, 0), Box("C", 400, 0) };
        Assert.Empty(Overlaps.Of(Drawn(boxes, lines: new[] { Line("A", "B", (100, 30), (200, 30)), Line("A", "C", (50, 60), (50, 90), (450, 90), (450, 60)) })));
        Assert.Equal(new[] { "The line from \"Box A\" to \"Box C\" runs through \"Box B\": show fewer boxes at once, or make two diagrams of it." },
            Overlaps.Of(Drawn(boxes, lines: new[] { Line("A", "C", (100, 30), (400, 30)) })));
        // Past the empty corner of a diamond.
        var diamond = new[] { Box("A", 0, 0), Box("B", 200, 0, ShapeOutline.Diamond), Box("C", 400, 100) };
        Assert.Empty(Overlaps.Of(Drawn(diamond, lines: new[] { Line("A", "C", (190, 45), (225, 62), (400, 120)) })));
    }

    // ------------------------------------------------------------------ in drawn frames

    private const string Overlapping = """
        { "kind": "diagram", "title": "Shop", "seconds": 4, "nodes": [ { "id": "a", "title": "Order", "x": 0.3, "y": 0.4 }, { "id": "b", "title": "Customer", "x": 0.33, "y": 0.42 }, { "id": "c", "title": "Price", "x": 0.8, "y": 0.4 } ], "edges": [ { "from": "a", "to": "c" } ] }
        """;

    [Fact]
    public void A_diagram_with_boxes_on_each_other_is_found_by_the_check()
    {
        var found = Check(Video(Overlapping, """{ "kind": "diagram", "title": "Shop", "seconds": 4, "nodes": [ { "id": "a", "title": "Order" }, { "id": "b", "title": "Customer" }, { "id": "c", "title": "Price" } ], "edges": [ { "from": "a", "to": "b", "label": "placed by" }, { "from": "a", "to": "c", "label": "has" } ] }"""));
        Assert.Contains(found, p => p.Scene == 0 && p.Kind == "overlap" && p.Text.StartsWith("\"Order\" and \"Customer\" lie over each other: give one of them"));
        Assert.DoesNotContain(found, p => p.Scene == 1 && p.Kind == "overlap");
    }

    [Fact]
    public void Words_partly_on_words_are_found_and_words_that_change_are_not()
    {
        string Two(double y) => $$"""{ "kind": "card", "title": " ", "seconds": 4, "elements": [ { "type": "text", "text": "The first line of words", "x": 0.5, "y": 0.5 }, { "type": "text", "text": "Another line of words", "x": 0.66, "y": {{y.ToString(System.Globalization.CultureInfo.InvariantCulture)}} } ] }""";
        var found = Check(Video(Two(0.522), Two(0.62)));
        Assert.Contains(found, p => p.Scene == 0 && p.Kind is "overlap" or "covered");
        Assert.DoesNotContain(found, p => p.Scene == 1 && p.Kind is "overlap" or "covered");
    }

    /// <summary>No kind of scene says it of its own example.</summary>
    [Fact]
    public void Scenes_laid_out_by_themselves_have_nothing_on_each_other()
    {
        var scenes = SceneFamilies.All.Select(f => $"{{ \"kind\": \"{f.Name}\", \"title\": \"{f.Name}\", \"{f.Name}\": {f.Example} }}").ToArray();
        var c = VideoComposition.FromJson("{ \"canvas\": { \"resolution\": \"HD\", \"fps\": 15 }, \"scenes\": [ " + string.Join(", ", scenes) + " ] }");
        var found = Check(c).Where(p => p.Kind == "overlap").Select(p => $"{c.Scenes[p.Scene].Kind}: {p.Text}").ToList();
        Assert.True(found.Count == 0, string.Join("\n", found));
    }
}
