using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Found while making lessons: the chapter sign under a code close-up, a past point's number, card words under key-term
/// labels, the phone check during close-ups, the room shared by scenes of one window, and heap places' heights.
/// </summary>
public sealed class LessonLayoutTests
{
    private readonly ITestOutputHelper _output;

    public LessonLayoutTests(ITestOutputHelper output) => _output = output;

    private static T Sta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        return result;
    }

    private static VideoComposition Video(params Scene[] scenes) => new()
    {
        Title = "Layout",
        Canvas = { Resolution = "Full HD", Fps = 15, ProgressBar = false, Captions = false },
        Scenes = scenes.ToList(),
    };

    private static CompositionTimeline Timeline(VideoComposition c) =>
        new(c, c.Scenes.Select((_, i) => i).ToDictionary(i => i, _ => 6.0));

    private static CompositionRenderer Renderer(CompositionTimeline t) =>
        new(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };

    private static string Lines(int count) => string.Join("\n", Enumerable.Range(1, count).Select(i => $"int value{i} = {i};"));

    /// <summary>Every piece of text in a drawing, with where it is on the frame and its colour.</summary>
    private static List<(string Text, Rect Box, Color? Ink)> Texts(Drawing d)
    {
        var found = new List<(string, Rect, Color?)>();
        void Walk(Drawing drawing, Matrix m)
        {
            switch (drawing)
            {
                case DrawingGroup g:
                    var inner = g.Transform is { } t ? t.Value * m : m;
                    foreach (var child in g.Children) Walk(child, inner);
                    break;
                case GlyphRunDrawing text when text.GlyphRun?.Characters is { } chars:
                    var box = text.Bounds;
                    box.Transform(m);
                    found.Add((new string(chars.ToArray()).Trim(), box, (text.ForegroundBrush as SolidColorBrush)?.Color));
                    break;
            }
        }
        Walk(d, Matrix.Identity);
        return found;
    }

    [Fact]
    public void The_chapter_sign_makes_way_for_a_code_close_up() => Sta(() =>
    {
        var scene = new Scene
        {
            Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Code = Lines(12), Chapter = "Test it with a weak reference",
            Narration = "Here is the whole program. Now look at the fourth line closely.",
            Focus = { new LineFocus { Lines = "4" } },
        };
        var c = Video(scene);
        c.Canvas.Signpost = true;
        var t = Timeline(c);
        using var r = Renderer(t);
        var focus = t.Lesson(0)!.Focus[0];
        r.Render(Math.Max(0.6, focus.Start - 0.6));
        Assert.Equal(1, r.LastCodeScale);
        Assert.Contains(Texts(r.LastDrawing!), x => x.Text.StartsWith("Test it", StringComparison.Ordinal));
        // Pushed in: the code fills the corners and the sign is gone until the close-up ends.
        r.Render(focus.Start + 1.0);
        Assert.True(r.LastCodeScale > 1.5, $"{r.LastCodeScale}");
        Assert.DoesNotContain(Texts(r.LastDrawing!), x => x.Text.StartsWith("Test it", StringComparison.Ordinal));
        return 0;
    });

    [Fact]
    public void A_past_point_shows_its_number_in_the_text_colour() => Sta(() =>
    {
        var card = new Scene
        {
            Kind = SceneKind.Card, Layout = CardLayout.Picture, Title = "The plan", Narration = "One. Two. Three.",
            Points = { new CardPoint { Text = "First" }, new CardPoint { Text = "Second" }, new CardPoint { Text = "Third" } },
        };
        var c = Video(card);
        c.Brand.Accent = "#6E7FF3";
        var t = Timeline(c);
        using var r = Renderer(t);
        r.Render(t.PointStart(0, 2) + 0.7);
        var texts = Texts(r.LastDrawing!);
        // The newest point's number is dark on its filled disc; the numbers of the points gone by are light, on a ring,
        // as their words are: a dark number on a dimmed disc was too faint to read.
        static bool Light(Color? c) => c is { } x && x.R > 200 && x.G > 200 && x.B > 200;
        Assert.False(Light(texts.Single(x => x.Text == "3").Ink));
        Assert.True(Light(texts.Single(x => x.Text == "1").Ink));
        Assert.True(Light(texts.Single(x => x.Text == "2").Ink));
        return 0;
    });

    [Fact]
    public void Card_words_keep_clear_of_the_key_term_labels_over_them() => Sta(() =>
    {
        var card = new Scene
        {
            Kind = SceneKind.Card, Layout = CardLayout.Picture, Title = "Strings on the heap", Subtitle = "Lesson HEAP-050",
            Narration = "Strings are immutable, and interning shares them. Here is the plan.",
            Points = Enumerable.Range(1, 6).Select(i => new CardPoint { Text = $"Point number {i}" }).ToList(),
        };
        var c = Video(card);
        c.Terms = new()
        {
            new KeyTerm { Term = "immutable", Meaning = "cannot be changed after it is made" },
            new KeyTerm { Term = "interning", Meaning = "keeping one shared string object for each interned text" },
        };
        var t = Timeline(c);
        using var r = Renderer(t);
        double second = t.TermTimes().Where(x => x.At is not null).Max(x => x.At!.Value);
        r.Render(second + 0.6);
        var texts = Texts(r.LastDrawing!);
        foreach (var x in texts) _output.WriteLine($"{x.Text} {x.Box}");
        var labels = texts.Where(x => x.Text is "immutable" or "interning").ToList();
        Assert.Equal(2, labels.Count);
        var eyebrow = texts.Single(x => x.Text.StartsWith("LESSON", StringComparison.Ordinal)).Box;
        double lowest = texts.Where(x => x.Text.StartsWith("keeping", StringComparison.Ordinal)).Max(x => x.Box.Bottom);
        // The labels reach down into where the card's words would start, and the words begin below them.
        Assert.True(lowest > 210, $"{lowest}");
        Assert.True(eyebrow.Top > lowest, $"{eyebrow.Top} under {lowest}");
        return 0;
    });

    [Fact]
    public void The_phone_check_says_how_large_close_ups_make_the_code()
    {
        var scene = new Scene
        {
            Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Code = Lines(34),
            Narration = "Here is the whole program. Now look at the third line. Then look at line twenty.",
            Focus = { new LineFocus { Lines = "3" }, new LineFocus { Lines = "20" } },
        };
        var found = Sta(() =>
        {
            var t = Timeline(Video(scene));
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            return LookCheck.Find(t, r);
        });
        foreach (var p in found) _output.WriteLine($"{p.Kind}: {p.Text}");
        var small = Assert.Single(found, p => p.Kind == "small" && p.Text.StartsWith("Most of the text", StringComparison.Ordinal));
        Assert.Contains("while the whole code shows; the close-ups bring the marked lines to", small.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_window_keeps_its_place_across_scenes_only_when_that_costs_little() => Sta(() =>
    {
        Scene Part(string narration) => new()
        {
            Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Narration = narration, Transition = TransitionKind.Cut,
            Code = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"int value{i} = {i};   // a comment that makes this line so long that the window fills the width of the frame as well as its height, end")),
        };
        var c = Video(Part("Here is the whole program."), Part("Every value lives on the heap here."));
        c.Scenes[1].Countdown = 5;   // a ring there for the whole scene
        var t = Timeline(c);
        using var r = Renderer(t);
        // The ring in the second scene would make the first scene's code clearly smaller: each takes its own room.
        var first = r.LongestLine(0)!.Value.Size;
        var second = r.LongestLine(1)!.Value.Size;
        _output.WriteLine($"{first} {second} {r.RoomsOf(0)} {r.RoomsOf(1)} {string.Join(",", t.TermTimes().Select(x => x.At))}");
        Assert.True(first > second * 1.06, $"{first} {second}");
        // The window glides from one to the other as the second scene starts.
        double Size(double time)
        {
            var pixels = r.Render(time);
            var (_, texts) = LookCheck.Read(r.LastDrawing!, pixels, r.Width, r.Height);
            return texts.Where(x => x.Text.StartsWith("int value", StringComparison.Ordinal)).Max(x => x.Em);
        }
        double start = t.Starts[1];
        double before = Size(start + 0.02), during = Size(start + 0.3), after = Size(start + 1.0);
        _output.WriteLine($"{before} {during} {after}");
        Assert.True(before > during + 0.3 && during > after + 0.3, $"{before} {during} {after}");
        return 0;
    });

    [Fact]
    public void A_window_makes_room_for_a_label_only_while_it_shows_when_that_would_cost_much() => Sta(() =>
    {
        var scene = new Scene
        {
            Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp",
            Narration = "Look at it again. The heap is where every value lives, line after line, with nothing new to add here.",
            Code = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"int value{i} = {i};   // a comment that makes this line so long that the window fills the width of the frame as well as its height, end")),
        };
        var c = Video(scene);
        c.Terms = new() { new KeyTerm { Term = "heap", Meaning = "the memory where objects live" } };
        var t = Timeline(c);
        using var r = Renderer(t);
        double Size(double time)
        {
            var pixels = r.Render(time);
            var (_, texts) = LookCheck.Read(r.LastDrawing!, pixels, r.Width, r.Height);
            return texts.Where(x => x.Text.StartsWith("int value", StringComparison.Ordinal)).Max(x => x.Em);
        }
        double at = t.TermTimes().Single().At!.Value, shows = KeyTerms.Seconds(c.Terms[0]);
        Assert.True(at + shows + 0.8 < t.Lengths[0], $"the label goes at {at + shows:0.0} s, the scene ends at {t.Lengths[0]:0.0} s");
        double before = Size(at - 1.0), during = Size(at + 1.0), after = Size(at + shows + 0.8);
        _output.WriteLine($"{before} {during} {after} at {at:0.00}");
        // Large for most of the scene; smaller only while the label is there, gliding in before it comes and back after.
        Assert.True(during < before * 0.94, $"{before} {during}");
        Assert.Equal(before, after, 2);
        Assert.Equal(before, r.LongestLine(0)!.Value.Size, 1);
        // While it shows, the window is clear of it.
        var rooms = r.RoomsOf(0);
        Assert.False(rooms.Held.IntersectsWith(rooms.Terms), $"window {rooms.Held} under the label {rooms.Terms}");
        return 0;
    });

    [Fact]
    public void Each_band_of_heap_places_is_as_tall_as_its_own_objects() => Sta(() =>
    {
        HeapObject Small(string id) => new() { Id = id, Type = "Bill", Fields = { new MemoryCell { Name = "Amount", Type = "int", Value = "400" } } };
        var array = new HeapObject
        {
            Id = "a1", Type = "Bill[] (room for 6)",
            Fields = Enumerable.Range(0, 6).Select(i => new MemoryCell { Name = $"[{i}]", Type = "Bill", Value = "null" }).ToList(),
        };
        var scene = new Scene
        {
            Kind = SceneKind.Memory, Title = "Bills", Narration = "An array and three bills.",
            Steps = { new SceneStep { Stack = new() { new MemoryFrame { Name = "Main" } }, Heap = new() { array, Small("b1"), Small("b2"), Small("b3") } } },
        };
        var t = Timeline(Video(scene));
        using var r = Renderer(t);
        // Every place as tall as the array (7 rows each) would have shrunk the drawing to about 0.6 of its size.
        double k = r.RoomsOf(0).Scale;
        Assert.True(k > 0.95, $"{k}");
        return 0;
    });
}
