using System.Windows;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Labels over lesson scenes (a countdown in a corner, a key term at the top left) keep clear of the window they sit
/// over, and a memory diagram is drawn as large as the frame allows with its arrows clear of the other values.
/// </summary>
public sealed class LabelRoomTests
{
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

    private const string TipCode =
        "Console.OutputEncoding = System.Text.Encoding.UTF8;\n\ndecimal bill = 400;\ndecimal tipPercent = 10;\n\n" +
        "decimal tip = bill * tipPercent / 100;\ndecimal total = bill + tip;\n\n" +
        "Console.WriteLine($\"Bill:  ₹{bill}\");\nConsole.WriteLine($\"Tip:   ₹{tip}\");\nConsole.WriteLine($\"Total: ₹{total}\");";

    private static Scene CodeScene(string narration) => new()
    {
        Kind = SceneKind.Code, Title = "Program.cs - TipCalculator", Language = "csharp", Code = TipCode,
        Chapter = "The tip calculator", Narration = narration,
    };

    private static VideoComposition Video(params Scene[] scenes) => new()
    {
        Title = "Labels",
        Canvas = { Resolution = "Full HD", Fps = 15, ProgressBar = false, Signpost = true, Captions = false, Padding = 0.06 },
        Scenes = scenes.ToList(),
    };

    private static CompositionRenderer Renderer(VideoComposition c) =>
        new(new CompositionTimeline(c, c.Scenes.Select((_, i) => i).ToDictionary(i => i, _ => 8.0)), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());

    [Fact]
    public void A_countdown_in_a_corner_keeps_clear_of_the_code_window()
    {
        var quiz = CodeScene("Guess what the three lines print.");
        quiz.Overlays.Add(new Overlay { Type = OverlayType.Countdown, Seconds = 5, Place = TextPlace.TopRight, Text = "Guess the three lines" });
        var bottom = CodeScene("Guess again.");
        bottom.Overlays.Add(new Overlay { Type = OverlayType.Countdown, Seconds = 5, Place = TextPlace.BottomRight });
        var other = CodeScene("No label here.");
        other.Title = "Other.cs";   // another window: one of the same file would keep the same room
        var c = Video(quiz, bottom, other);
        var (top, low, plain) = Sta(() =>
        {
            using var r = Renderer(c);
            return (r.RoomsOf(0), r.RoomsOf(1), r.RoomsOf(2));
        });
        foreach (var rooms in new[] { top, low })
        {
            var ring = Assert.Single(rooms.Countdowns);
            // The window and its title bar (with its buttons) are never under the ring or its words.
            Assert.False(rooms.Held.IntersectsWith(ring), $"window {rooms.Held} under the countdown {ring}");
            // The ring and its words stay in the frame, in their own narrow column at the right.
            Assert.True(ring.Left >= 0 && ring.Right <= 1920 && ring.Top >= 0 && ring.Bottom <= 1080, ring.ToString());
            Assert.True(ring.Width < 320, $"{ring.Width:0} wide");
            // The code is still drawn large: the window keeps most of the room.
            Assert.True(rooms.Held.Width > 1300, $"window only {rooms.Held.Width:0} wide");
        }
        // A scene with no label keeps the whole room.
        Assert.Empty(plain.Countdowns);
        Assert.True(plain.Area.Width > top.Area.Width);
    }

    [Fact]
    public void A_key_term_label_keeps_clear_of_the_window_title_and_the_code()
    {
        var said = CodeScene("Here decimal keeps the money exact.");
        var other = CodeScene("Nothing to explain here.");
        other.Title = "Other.cs";
        var c = Video(said, other);
        c.Terms = new() { new KeyTerm { Term = "decimal", Meaning = "a number type that keeps money exact" } };
        var (withTerm, without) = Sta(() =>
        {
            using var r = Renderer(c);
            return (r.RoomsOf(0), r.RoomsOf(1));
        });
        Assert.False(withTerm.Terms.IsEmpty);
        Assert.False(withTerm.Held.IntersectsWith(withTerm.Terms), $"window {withTerm.Held} under the label {withTerm.Terms}");
        // The label sits where it always did, at the top left under the chapter sign.
        Assert.InRange(withTerm.Terms.Top, 80, 100);
        // Only the scene that says the term gives up room for it.
        Assert.True(without.Terms.IsEmpty);
        Assert.True(without.Area.Height > withTerm.Area.Height);
        Assert.True(withTerm.Held.Height > 700, $"window only {withTerm.Held.Height:0} high");
    }

    [Fact]
    public void Scenes_showing_the_same_window_keep_it_still_from_one_to_the_next()
    {
        // Three scenes of one file with different lines marked; only the middle one says the term. The window must
        // not jump down for it and back up after it.
        var c = Video(CodeScene("First the bill."), CodeScene("Here decimal keeps the money exact."), CodeScene("Then the tip."),
            new Scene { Kind = SceneKind.Code, Title = "Other.cs", Language = "csharp", Code = TipCode, Chapter = "The tip calculator", Narration = "Another file." });
        c.Scenes[0].HighlightLines = new() { 3 };
        c.Scenes[2].HighlightLines = new() { 6 };
        c.Terms = new() { new KeyTerm { Term = "decimal", Meaning = "a number type that keeps money exact" } };
        var rooms = Sta(() =>
        {
            using var r = Renderer(c);
            return Enumerable.Range(0, 4).Select(r.RoomsOf).ToList();
        });
        Assert.Equal(rooms[1].Held, rooms[0].Held);
        Assert.Equal(rooms[1].Held, rooms[2].Held);
        Assert.False(rooms[0].Held.IntersectsWith(rooms[1].Terms));
        // Another window is not held back by it.
        Assert.True(rooms[3].Held.Height > rooms[1].Held.Height);
    }

    private static Scene MemoryScene() => new()
    {
        Kind = SceneKind.Memory, Title = "Inside the program", Language = "csharp", Narration = "Memory.",
        Code = "decimal bill = 250;\ndecimal tip = bill * 15 / 100;\ndecimal total = bill + tip;\nstring text = $\"Total: ₹{total}\";\nConsole.WriteLine(text);",
        Steps =
        {
            new SceneStep
            {
                CodeLine = 4, Note = "text holds an arrow to the string",
                Stack = new()
                {
                    new MemoryFrame
                    {
                        Name = "Main",
                        Variables =
                        {
                            new MemoryCell { Name = "bill", Type = "decimal", Value = "250" },
                            new MemoryCell { Name = "tip", Type = "decimal", Value = "37.5" },
                            new MemoryCell { Name = "total", Type = "decimal", Value = "287.5" },
                            new MemoryCell { Name = "text", Type = "string", Ref = "s1" },
                        },
                    },
                },
                Heap = new() { new HeapObject { Id = "s1", Type = "string", Value = "Total: ₹287.5" } },
            },
        },
    };

    [Fact]
    public void A_memory_diagram_grows_to_fill_the_frame()
    {
        var c = Video(MemoryScene());
        var rooms = Sta(() =>
        {
            using var r = Renderer(c);
            return r.RoomsOf(0);
        });
        // Five lines of code, four variables and one object used to take a band of the frame (y 370 to 730, text 24
        // high); now they are drawn half as large again and more, and fill most of the room.
        Assert.True(rooms.Scale > 1.3, $"scale {rooms.Scale:0.00}");
        Assert.True(rooms.Held.Height > rooms.Area.Height * 0.7, $"{rooms.Held.Height:0} of {rooms.Area.Height:0}");
        var room = rooms.Area;
        room.Inflate(1, 1);   // to the pixel: sums of parts may differ in the last digit
        Assert.True(room.Contains(rooms.Held), $"{rooms.Held} outside {rooms.Area}");
    }

    [Fact]
    public void A_reference_arrow_leaves_by_its_frames_side_and_runs_over_no_other_value()
    {
        // A frame of four rows under its name, the reference in the last row; the object to the right and higher up.
        double rowH = 48;
        var frame = new Rect(100, 100, 400, rowH * 5);
        var valueBoxes = Enumerable.Range(1, 4).Select(i => new Rect(290, 100 + rowH * i + 6, 190, rowH - 12)).ToList();
        var to = new Rect(600, 100, 320, rowH * 2);
        var (dot, exit, c1, c2, end) = CompositionRenderer.ReferenceRoute(valueBoxes[3], frame, to, rowH, 50);
        Assert.Equal(frame.Right, exit.X);
        Assert.Equal(dot.Y, exit.Y);   // level with its own row
        Assert.Equal(to.X, end.X);     // into the object's side
        Assert.InRange(end.Y, to.Top, to.Bottom);
        foreach (var p in Curve(exit, c1, c2, end))
        {
            Assert.InRange(p.X, frame.Right - 0.01, to.X + 0.01);   // bends only in the gap between them
            foreach (var other in valueBoxes.Take(3)) Assert.False(other.Contains(p), $"{p} inside {other}");
        }

        // One object to another below it in the same column: out by the right side and back in.
        var below = new Rect(600, 300, 320, rowH * 2);
        var field = new Rect(780, 100 + rowH + 6, 120, rowH - 12);
        (dot, exit, c1, c2, end) = CompositionRenderer.ReferenceRoute(field, to, below, rowH, 50);
        Assert.Equal(to.Right, exit.X);
        Assert.Equal(below.Right, end.X);
        Assert.All(Curve(exit, c1, c2, end), p => Assert.True(p.X >= to.Right - 0.01, $"{p} crosses back over the objects"));
    }

    private static IEnumerable<Point> Curve(Point a, Point b, Point c, Point d)
    {
        for (int i = 0; i <= 48; i++)
        {
            double t = i / 48.0, u = 1 - t;
            yield return new Point(u * u * u * a.X + 3 * u * u * t * b.X + 3 * u * t * t * c.X + t * t * t * d.X,
                u * u * u * a.Y + 3 * u * u * t * b.Y + 3 * u * t * t * c.Y + t * t * t * d.Y);
        }
    }
}
