using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What a hand puts on a board: working that stays from scene to scene, notes, dust and sounds, diagrams, arrows and labels.</summary>
public class HandDrawnTests
{
    private const string Chain = """
        { "kind": "math", "title": "A square", "write": "chalk", "board": "chalkboard", "numbered": true, "seconds": 8, "math": [ { "tex": "x^2 + 6x + 5 = 0", "note": "the question" }, { "tex": "x^2 + 6x = -5", "at": 4 } ] },
        { "kind": "math", "sameBoard": true, "numbered": true, "seconds": 7, "math": [ { "tex": "(x + 3)^2 = 4", "note": "nine on both sides" }, { "tex": "x = -1", "at": 4 } ] },
        { "kind": "math", "title": "And back", "sameBoard": true, "seconds": 11, "math": [ { "tex": "1 - 6 + 5 = 0" }, { "tex": "a^2 = b", "at": 7 } ], "wipes": [ { "at": 3.5 } ] }
        """;

    private static VideoComposition Read(string scenes, int w = 640, int h = 360) =>
        VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { "width": {{w}}, "height": {{h}}, "fps": 15, "progressBar": false }, "scenes": [ {{scenes}} ] }""");

    private static CompositionTimeline Timeline(VideoComposition c) => new(c, Pacing.EstimatedNarration(c));

    private static CompositionRenderer Renderer(CompositionTimeline t) => new(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };

    private static int Frame(CompositionTimeline t, int scene, double at) => (int)Math.Round((t.Starts[scene] + at) * 15);

    /// <summary>Draws a moment of a scene, and checks that it is described as it is drawn.</summary>
    private static async Task<string> At(CompositionRenderer r, CompositionTimeline t, int scene, double at)
    {
        var (described, drawn) = await r.BothAsync(Frame(t, scene, at));
        Assert.NotNull(drawn);
        Assert.Equal(described, drawn);
        return Convert.ToHexString(drawn!);
    }

    [Theory]
    [InlineData(640, 360)]
    [InlineData(360, 640)]
    public async Task Working_stays_where_it_was_until_the_duster_clears_the_board(int w, int h)
    {
        var c = Read(Chain, w, h);
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { 0, 1, 2 }, Boards.Shared(c, 1));
        Assert.Equal(("chalk", "chalkboard"), (c.Scenes[2].Write, c.Scenes[2].Board));   // taken from the scene before
        var t = Timeline(c);
        using var r = Renderer(t);
        await At(r, t, 0, 7);
        var first = r.LinesAt(0, kept: false);
        await At(r, t, 1, 6);
        Assert.Equal(first, r.LinesAt(0, kept: true));
        var second = r.LinesAt(1, kept: false);
        await At(r, t, 2, 3);
        Assert.Equal(first, r.LinesAt(0, kept: true));
        Assert.Equal(second, r.LinesAt(1, kept: true));
        var third = r.LinesAt(2, kept: false);

        // Nothing is written on anything else, all of it in one size and on the board.
        var before = first.Concat(second).Append(third[0]).ToList();
        for (int i = 0; i < before.Count; i++)
            for (int k = i + 1; k < before.Count; k++) Assert.False(before[i].IntersectsWith(before[k]), $"lines {i} and {k}");
        Assert.Equal(r.FormulaSize(0), r.FormulaSize(1));
        Assert.Equal(r.FormulaSize(0), r.FormulaSize(2));
        Assert.All(before.Append(third[1]), b => Assert.True(new Rect(w * 0.035, h * 0.045, w * 0.93, h * 0.91).Contains(b)));
        // What is written after the duster begins at the top again.
        Assert.True(third[1].Top < first[1].Top && third[0].Top > first[0].Bottom);

        // While the duster goes over the board, and after it.
        double wiped = t.Lesson(2)!.Wipes[0].At;
        var seen = new HashSet<string>();
        foreach (double at in new[] { wiped - 0.2, wiped + 0.5, wiped + 1, wiped + 1.4, wiped + 2.6 }) seen.Add(await At(r, t, 2, at));
        Assert.True(seen.Count >= 4);
    }

    [Fact]
    public void A_board_goes_on_only_after_a_scene_with_the_same_board()
    {
        List<string> Wrong(string scenes) => Read(scenes).Validate().ToList();
        const string line = "\"math\": [ { \"tex\": \"x = 1\" } ]";
        Assert.Contains(Wrong($$"""{ "kind": "math", "sameBoard": true, {{line}} }"""), p => p.Contains("there is no maths scene before this one"));
        Assert.Contains(Wrong($$"""{ "kind": "math", "write": "chalk", "board": "chalkboard", {{line}} }, { "kind": "math", "sameBoard": true, "write": "pen", "board": "whiteboard", {{line}} }"""), p => p.Contains("sameBoard") && p.Contains("chalkboard"));
        Assert.Contains(Wrong("""{ "kind": "card", "title": "Hello", "sameBoard": true }"""), p => p.Contains("\"sameBoard\" belongs to maths scenes"));
        Assert.Contains(Wrong("""{ "kind": "card", "title": "Hello", "handwriting": true }"""), p => p.Contains("\"handwriting\" belongs to maths scenes"));
        // A scene of another kind between them leaves the board as it was; one with its own board begins anew.
        var c = Read($$"""{ "kind": "math", {{line}} }, { "kind": "card", "title": "Think" }, { "kind": "math", "sameBoard": true, {{line}} }, { "kind": "math", {{line}} }""");
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { 0, 2 }, Boards.Shared(c, 0));
        Assert.Equal(new[] { 3 }, Boards.Shared(c, 3));
    }

    [Fact]
    public void Lines_fill_one_column_after_another()
    {
        var high = Enumerable.Repeat(10.0, 5).ToList();
        var gaps = new[] { 0.0, 2, 2, 2, 2 };
        Assert.Equal(new[] { (0, 5) }, CompositionRenderer.InColumns(high, gaps, new[] { true, false, true, false, false }, 1));
        // Two or three lines first would do as well: what belongs to one scene stays together.
        Assert.Equal(new[] { (0, 2), (2, 5) }, CompositionRenderer.InColumns(high, gaps, new[] { true, false, true, false, false }, 2));
        Assert.Equal(new[] { (0, 3), (3, 5) }, CompositionRenderer.InColumns(high, gaps, new[] { true, false, false, true, false }, 2));
        Assert.Equal(5, CompositionRenderer.InColumns(high, gaps, new[] { true, false, false, false, false }, 5).Count);
    }

    private static List<LookCheck.Problem> Check(VideoComposition c)
    {
        List<LookCheck.Problem> found = new();
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var t = Timeline(c);
                using var r = Renderer(t);
                found = LookCheck.Find(t, r);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return error is null ? found : throw error;
    }

    [Fact]
    public void Small_words_in_handwriting_are_found_as_printed_ones_are()
    {
        string Scene(string write) => $$"""
            { "kind": "diagram", "title": "Many steps", {{write}} "diagram": { "type": "flow", "text": [ {{string.Join(", ", Enumerable.Range(1, 26).Select(i => $"\"Step {i} -> Step {i + 1}\""))}} ] } },
            { "kind": "math", {{write}} "scale": 0.5, "math": [ { "tex": "x = 1", "note": "a small note" } ] }
            """;
        var printed = Check(Read(Scene(""))).Where(p => p.Kind == "small").Select(p => p.Scene).Distinct().ToList();
        Assert.Equal(new[] { 0, 1 }, printed.Order());
        Assert.Equal(printed.Order(), Check(Read(Scene("\"write\": \"chalk\", \"board\": \"chalkboard\","))).Where(p => p.Kind == "small").Select(p => p.Scene).Distinct().Order());
    }

    [Fact]
    public void Working_that_has_become_too_small_is_said()
    {
        string Lines(int many) => "\"math\": [ " + string.Join(", ", Enumerable.Range(1, many).Select(i => $$"""{ "tex": "\\frac{x}{ {{i}} } = 1", "at": {{i * 0.4}} }""")) + " ]";
        var full = Read($$"""{ "kind": "math", {{Lines(24)}} }, { "kind": "math", "sameBoard": true, {{Lines(24)}} }, { "kind": "math", "sameBoard": true, {{Lines(24)}} }""");
        Assert.Contains(Check(full), p => p is { Kind: "small", Scene: 2 } && p.Text.Contains("The working is") && p.Text.Contains("Wipe the board"));
        Assert.DoesNotContain(Check(Read($$"""{ "kind": "math", {{Lines(3)}} }, { "kind": "math", "sameBoard": true, {{Lines(3)}} }""")), p => p.Text.Contains("The working is"));
    }

    [Fact]
    public async Task Notes_are_written_after_their_line_and_before_the_next()
    {
        string Scene(string extra) => $$"""{ "kind": "math", "board": "chalkboard", {{extra}} "math": [ { "tex": "x^2 = 9", "note": "the question" }, { "tex": "x = \\pm 3", "note": "both roots of nine" }, { "tex": "x = 3" } ] }""";
        var c = Read(Scene("\"write\": \"chalk\","));
        var t = Timeline(c);
        var l = t.Lesson(0)!;
        Assert.Equal(new[] { 0, 1 }, l.NoteWriting.Keys.Order());
        foreach (var (k, (start, length)) in l.NoteWriting)
        {
            Assert.True(start >= l.Writing[k].Start + l.Writing[k].Length - 1e-6);
            Assert.True(start + length <= l.Writing[k + 1].Start + 1e-6);
        }
        Assert.Equal(new[] { "chalk", "scratch" }, l.HandSounds.Select(s => s.Sound).Distinct().Order());
        Assert.All(l.HandSounds, s => Assert.InRange(s.At, 0, t.Lengths[0]));
        Assert.Equal(new[] { "marker" }, Timeline(Read(Scene("\"write\": \"pen\","))).Lesson(0)!.HandSounds.Select(s => s.Sound).Distinct());

        // Printed notes when the author wants them, and always beside printed working.
        var printed = Read(Scene("\"write\": \"chalk\", \"handwriting\": false,"));
        Assert.True(Boards.InHand(c.Scenes[0]) && !Boards.InHand(printed.Scenes[0]) && !Boards.InHand(Read(Scene("")).Scenes[0]));
        Assert.Empty(Timeline(printed).Lesson(0)!.NoteWriting);
        Assert.Empty(Timeline(Read(Scene(""))).Lesson(0)!.HandSounds);
        using var r = Renderer(t);
        var tp = Timeline(printed);
        using var rp = Renderer(tp);
        var (note, write) = l.NoteWriting[0];
        var seen = new HashSet<string>();
        foreach (double at in new[] { note - 0.1, note + write * 0.4, note + write * 0.8, note + write + 1.6 }) seen.Add(await At(r, t, 0, at));
        Assert.Equal(4, seen.Count);
        Assert.NotEqual(await At(r, t, 0, t.Lengths[0] - 0.2), await At(rp, tp, 0, tp.Lengths[0] - 0.2));
    }

    [Theory]
    [InlineData("chalk", "chalkboard", 640, 360)]
    [InlineData("pen", "whiteboard", 360, 640)]
    [InlineData("brush", null, 640, 360)]
    [InlineData("crayon", null, 360, 640)]
    public async Task A_diagram_drawn_by_hand_shows_what_the_printed_one_shows(string write, string? board, int w, int h)
    {
        string Scene(string extra) => $$"""
            { "kind": "diagram", "title": "An order", {{extra}} "seconds": 8, "nodes": [ { "id": "a", "title": "Shop", "attributes": ["orders"] }, { "id": "b", "title": "Bank" }, { "id": "n", "title": "Paid once", "kind": "note" } ],
              "edges": [ { "from": "a", "to": "b", "label": "asks" }, { "from": "n", "to": "b" } ] },
            { "kind": "diagram", "title": "A talk", {{extra.Replace("\"diagram\": { \"pen\": true },", "")}} "seconds": 7, "diagram": { "type": "sequence", "text": ["User -> Shop: order", "Shop --> User: receipt", "note over Shop: once"] } }
            """;
        var c = Read(Scene($"\"write\": \"{write}\"," + (board is null ? "" : $" \"board\": \"{board}\",")), w, h);
        var p = Read(Scene("\"diagram\": { \"pen\": true },"), w, h);
        Assert.Empty(c.Validate());
        var t = Timeline(c);
        var tp = Timeline(p);
        Assert.Equal(tp.Lesson(0)!.Diagram!.Nodes, t.Lesson(0)!.Diagram!.Nodes);   // the pen draws it without being asked
        Assert.True(t.Lesson(0)!.Diagram!.Pen);
        using var r = Renderer(t);
        using var rp = Renderer(tp);
        for (int i = 0; i < 2; i++)
        {
            var seen = new HashSet<string>();
            foreach (double share in new[] { 0.1, 0.22, 0.34, 0.5, 0.95 })
            {
                var mine = await At(r, t, i, t.Lengths[i] * share);
                Assert.NotEqual(mine, await At(rp, tp, i, tp.Lengths[i] * share));
                seen.Add(mine);
            }
            Assert.True(seen.Count >= 4);
            if (i > 0) continue;
            var boxes = r.LastDiagram!.Shapes.Select(b => (b.Id, b.Title)).ToList();
            Assert.Equal(new[] { "a", "b", "n" }, boxes.Select(b => b.Id).Order());
            Assert.Equal(rp.LastDiagram!.Shapes.Select(b => (b.Id, Math.Round(b.X))), r.LastDiagram!.Shapes.Select(b => (b.Id, Math.Round(b.X))));
        }
        var heard = t.Lesson(0)!.HandSounds.Select(s => s.Sound).Distinct().Order().ToArray();
        Assert.Equal(write switch { "chalk" => new[] { "chalk", "scratch" }, "pen" => new[] { "marker" }, _ => Array.Empty<string>() }, heard);
        Assert.Empty(tp.Lesson(0)!.HandSounds);
    }

    [Fact]
    public void What_a_hand_cannot_draw_is_said()
    {
        List<string> Wrong(string scene) => Read(scene).Validate().ToList();
        Assert.Contains(Wrong("""{ "kind": "diagram", "write": "type", "nodes": [ { "id": "a", "title": "A" } ] }"""), p => p.Contains("a diagram scene is drawn with \"pen\""));
        Assert.Contains(Wrong("""{ "kind": "diagram", "write": "paint", "nodes": [ { "id": "a", "title": "A" } ] }"""), p => p.Contains("\"paint\" is not known"));
        Assert.Contains(Wrong("""{ "kind": "diagram", "board": "chalkboard", "nodes": [ { "id": "a", "title": "A" } ] }"""), p => p.Contains("what is it drawn with"));
        Assert.Contains(Wrong("""{ "kind": "card", "title": "Hello", "write": "chalk" }"""), p => p.Contains("math, diagram,"));
        Assert.Contains(Wrong("""{ "kind": "card", "title": "Hello", "overlays": [ { "type": "text", "text": "a", "write": "paint" } ] }"""), p => p.Contains("overlay 1: \"write\": \"paint\" is not known"));
        Assert.Contains(Wrong("""{ "kind": "card", "title": "Hello", "overlays": [ { "type": "text", "text": "a" }, { "type": "countdown", "seconds": 3, "write": "pen" } ] }"""), p => p.Contains("overlay 2: \"write\" belongs to an arrow") && p.Contains("not to a countdown"));
        Assert.DoesNotContain(Wrong("""{ "kind": "card", "title": "Hello", "overlays": [ { "type": "text", "text": "a", "write": "pen" } ] }"""), p => p.Contains("write"));
    }

    [Fact]
    public async Task Arrows_boxes_marks_and_labels_are_drawn_over_a_picture()
    {
        var folder = Directory.CreateTempSubdirectory("clicktrail-hand-");
        try
        {
            var path = Path.Combine(folder.FullName, "page.png");
            var pixels = Enumerable.Repeat((byte)0xEE, 640 * 360 * 4).ToArray();
            var picture = new PngBitmapEncoder();
            picture.Frames.Add(BitmapFrame.Create(BitmapSource.Create(640, 360, 96, 96, PixelFormats.Bgr32, null, pixels, 640 * 4)));
            using (var file = File.Create(path)) picture.Save(file);
            string Scene(string write) => $$"""
                { "kind": "image", "image": {{System.Text.Json.JsonSerializer.Serialize(path)}}, "seconds": 9, "overlays": [
                  { "type": "arrow", {{write}} "start": 0.5, "x": 100, "y": 300, "toX": 300, "toY": 160, "color": "#B91C1C" }, { "type": "box", {{write}} "start": 1.8, "x": 300, "y": 60, "width": 200, "height": 90, "color": "#1D4ED8" },
                  { "type": "highlight", {{write}} "start": 3.2, "x": 60, "y": 60, "width": 180, "height": 60, "color": "#FBBF24" }, { "type": "callout", {{write}} "start": 4.2, "x": 200, "y": 250, "text": "Look here" },
                  { "type": "text", {{write}} "start": 6, "text": "Now $x^2$", "place": "bottom" } ] }
                """;
            var plain = Read(Scene(""));
            var tp = Timeline(plain);
            using var rp = Renderer(tp);
            foreach (var tool in ByHand.Tools)
            {
                var c = Read(Scene($"\"write\": \"{tool}\","));
                Assert.Empty(c.Validate());
                var t = Timeline(c);
                using var r = Renderer(t);
                foreach (double at in new[] { 0.9, 2.3, 3.5, 4.7, 5.3, 6.5, 8.5 }) Assert.NotEqual(await At(r, t, 0, at), await At(rp, tp, 0, at));
                var heard = HandOverlays.Sounds(c.Scenes[0], null);
                Assert.Equal(tool is "chalk" or "pen", heard.Count > 0);
                if (heard.Count > 0) Assert.InRange(heard[0].At, 0.5, 0.51);
                Assert.All(heard, s => Assert.Contains(c.Scenes[0].Overlays, o => s.At >= o.Start - 1e-6 && s.At <= o.Start + HandOverlays.Takes(o) + 0.01));
            }
            Assert.Empty(HandOverlays.Sounds(plain.Scenes[0], null));
        }
        finally { folder.Delete(recursive: true); }
    }
}
