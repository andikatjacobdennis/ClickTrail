using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Diagrams laid out for you, with arrows routed round the boxes, drawn by the pen in time with the words, and written as text.</summary>
public sealed class DiagramLayoutTests
{
    // ------------------------------------------------------------------ text

    [Fact]
    public void Lines_of_text_become_boxes_and_arrows()
    {
        var (nodes, edges, problems) = Diagrams.Parse(new[]
        {
            "// a comment", "", "Order -> Payment: pays", "Payment <- Bank", "Code -> Build -> Test: ready", "Dog --|> Animal", "Animal <|-- Cat",
            "Dog ..|> Pet", "Shop *-- Item", "Shop o-- Photo", "Item --* Box", "Photo ..> Album", "Shop \"1\" -> \"*\" Order", "Order: + total: decimal",
            "Order: + Pay(): bool", "interface Pet", "box Pay as \"Payment service\"", "Lonely", "\"Big shop\" -- Shop",
        });
        Assert.Empty(problems);
        DiagramEdge Edge(string from, string to) => Assert.Single(edges, e => e.From == from && e.To == to);
        Assert.Equal((EdgeStyle.Uses, "pays"), (Edge("Order", "Payment").Style, Edge("Order", "Payment").Label));
        Assert.Equal(EdgeStyle.Uses, Edge("Bank", "Payment").Style);                    // written the other way round
        Assert.Null(Edge("Code", "Build").Label);                                       // a chain: the label is the last link's
        Assert.Equal("ready", Edge("Build", "Test").Label);
        Assert.Equal(EdgeStyle.Inherits, Edge("Dog", "Animal").Style);
        Assert.Equal(EdgeStyle.Inherits, Edge("Cat", "Animal").Style);
        Assert.Equal(EdgeStyle.Implements, Edge("Dog", "Pet").Style);
        Assert.Equal(EdgeStyle.Contains, Edge("Shop", "Item").Style);
        Assert.Equal(EdgeStyle.Aggregates, Edge("Shop", "Photo").Style);
        Assert.Equal(EdgeStyle.Contains, Edge("Box", "Item").Style);
        Assert.Equal(EdgeStyle.Depends, Edge("Photo", "Album").Style);
        Assert.Equal(EdgeStyle.Line, Edge("Big shop", "Shop").Style);
        Assert.Equal(("1", "*"), (Edge("Shop", "Order").FromMultiplicity, Edge("Shop", "Order").ToMultiplicity));
        var order = Assert.Single(nodes, n => n.Id == "Order");
        Assert.Equal(new[] { "+ total: decimal" }, order.Attributes);
        Assert.Equal(new[] { "+ Pay(): bool" }, order.Operations);
        Assert.Equal(NodeKind.Class, order.Kind);                                       // class relationships: classes
        Assert.Equal(NodeKind.Interface, nodes.Single(n => n.Id == "Pet").Kind);
        Assert.Equal(("Payment service", NodeKind.Box), (nodes.Single(n => n.Id == "Pay").Title, nodes.Single(n => n.Id == "Pay").Kind));
        Assert.Contains(nodes, n => n.Id == "Lonely");
        Assert.All(nodes, n => Assert.True(Diagrams.Free(n)));
        Assert.Equal("Order", nodes[0].Id);                                             // in the order they are first named

        var (plain, _, _) = Diagrams.Parse(new[] { "Customer -> Order", "Order -> Stock" });
        Assert.All(plain, n => Assert.Equal(NodeKind.Box, n.Kind));                    // a plain flow: plain boxes

        var (_, _, wrong) = Diagrams.Parse(new[] { "Order => Payment", "table Order" });
        Assert.Contains("line 1 of \"text\": \"Order => Payment\" could not be read", wrong[0]);
        Assert.Contains("line 2 of \"text\": \"table\" is not a kind of box it knows", wrong[1]);
    }

    // ------------------------------------------------------------------ layout

    private static readonly (double W, double H) Size = (100, 50);

    [Fact]
    public void Boxes_go_in_layers_with_few_crossings_and_straight_lines()
    {
        // A above B and C; B and C above D; a box with no links goes in too.
        var (centres, width, height) = DiagramLayout.Layers(Enumerable.Repeat(Size, 5).ToList(), new[] { (0, 1), (0, 2), (1, 3), (2, 3) }, false, 80, 40);
        Assert.True(centres[0].Y < centres[1].Y && centres[1].Y == centres[2].Y && centres[2].Y < centres[3].Y);
        Assert.Equal(centres[0].X, centres[3].X, 3);                                   // a diamond is drawn straight
        Assert.Equal(centres[0].X, (centres[1].X + centres[2].X) / 2, 3);
        Assert.True(Math.Abs(centres[1].X - centres[2].X) >= Size.W + 40 - 1e-6);       // never closer than the gap
        Assert.Equal(50 * 3 + 80 * 2, height, 3);
        Assert.True(width >= 2 * Size.W + 40 - 1e-6);

        // Written so that the lines would cross (A to the second, B to the first): the order is changed so that they don't.
        var (crossed, _, _) = DiagramLayout.Layers(Enumerable.Repeat(Size, 4).ToList(), new[] { (0, 3), (1, 2) }, false, 80, 40);
        Assert.Equal(crossed[0].X < crossed[1].X, crossed[3].X < crossed[2].X);

        // A chain is one straight line, and runs across the frame when asked.
        var (chain, _, _) = DiagramLayout.Layers(Enumerable.Repeat(Size, 3).ToList(), new[] { (0, 1), (1, 2) }, true, 80, 40);
        Assert.True(chain[0].X < chain[1].X && chain[1].X < chain[2].X);
        Assert.Equal(chain[0].Y, chain[2].Y, 3);

        // A loop still lays out, every box in its own place.
        var (loop, _, _) = DiagramLayout.Layers(Enumerable.Repeat(Size, 3).ToList(), new[] { (0, 1), (1, 2), (2, 0) }, false, 80, 40);
        Assert.Equal(3, loop.Distinct().Count());

        Assert.Equal(new[] { 1.5, 1.5, 3 }, DiagramLayout.Increasing(new[] { 2.0, 1, 3 }, new[] { 1.0, 1, 1 }));
    }

    [Fact]
    public void Arrows_go_round_the_boxes_at_right_angles()
    {
        // From the top box to the bottom one, with a box right in the way.
        var boxes = new List<DiagramBox> { new(0, 0, 100, 50), new(-40, 120, 180, 50), new(0, 240, 100, 50) };
        var router = new DiagramRouter(boxes, 12, 40);
        var route = router.Route(0, 2, 2, 0);
        // It starts on the first box's outline and ends on the last one's.
        static bool OnOutline((double X, double Y) p, DiagramBox b) =>
            (Math.Abs(p.X - b.X) < 0.01 || Math.Abs(p.X - b.Right) < 0.01) && p.Y >= b.Y && p.Y <= b.Bottom
            || (Math.Abs(p.Y - b.Y) < 0.01 || Math.Abs(p.Y - b.Bottom) < 0.01) && p.X >= b.X && p.X <= b.Right;
        Assert.True(OnOutline(route[0], boxes[0]), $"it starts at {route[0]}");
        Assert.True(OnOutline(route[^1], boxes[2]), $"it ends at {route[^1]}");
        // With nothing in the way it leaves by the side asked for and arrives by the other.
        var open = new DiagramRouter(new List<DiagramBox> { new(0, 0, 100, 50), new(0, 240, 100, 50) }, 12, 40).Route(0, 1, 2, 0);
        Assert.Equal((50.0, 50.0), open[0]);
        Assert.Equal((50.0, 240.0), open[^1]);
        Assert.Equal(2, open.Count);
        for (int i = 1; i < route.Count; i++)
        {
            var (a, b) = (route[i - 1], route[i]);
            Assert.True(Math.Abs(a.X - b.X) < 0.01 || Math.Abs(a.Y - b.Y) < 0.01, "every run is upright or level");
            // No run passes through the box in the way.
            var blocker = boxes[1];
            bool through = Math.Abs(a.X - b.X) < 0.01
                ? a.X > blocker.X && a.X < blocker.Right && Math.Min(a.Y, b.Y) < blocker.Bottom && Math.Max(a.Y, b.Y) > blocker.Y
                : a.Y > blocker.Y && a.Y < blocker.Bottom && Math.Min(a.X, b.X) < blocker.Right && Math.Max(a.X, b.X) > blocker.X;
            Assert.False(through, $"the run {a} to {b} goes through the box in the way");
        }
        // A second line between the same boxes keeps off the first.
        var again = router.Route(0, 2, 2, 0);
        Assert.NotEqual(route, again);
    }

    // ------------------------------------------------------------------ timing

    private static List<TimedWord> Words(string text)
    {
        var words = new List<TimedWord>();
        double t = 0;
        foreach (var w in text.Split(' ')) { words.Add(new TimedWord(w, t, t + 0.3)); t += 0.4; }
        return words;
    }

    [Fact]
    public void The_pen_draws_each_box_as_its_name_is_said()
    {
        var scene = new Scene { Kind = SceneKind.Diagram, Diagram = new DiagramOptions { Text = new() { "Customer -> Order: places", "Order -> Payment", "Order -> Stock" } } };
        // "customer" at 0.4 s, "order" at 1.6 s, "stock" at 3.6 s; payment is never said.
        var times = Diagrams.Times(scene, Words("A customer places an order. Then we check the stock and we are done."));
        Assert.True(times.Pen);
        Assert.Equal(0.4, times.Nodes[0], 6);
        Assert.Equal(1.6, times.Nodes[1], 6);
        Assert.Equal(1.6 + Diagrams.BoxSeconds, times.Edges[0], 6);                    // once both its boxes are drawn
        Assert.Equal(1.6 + Diagrams.BoxSeconds + Diagrams.ArrowSeconds, times.Nodes[2], 6);   // not said: after what came before
        Assert.Equal(3.6, times.Nodes[3], 6);
        Assert.True(times.Edges[2] >= times.Nodes[3] + Diagrams.BoxSeconds);
        Assert.Equal(times.Edges.Max() + Diagrams.ArrowSeconds, times.End, 6);

        // Placed by hand and timed by hand, it is drawn as it always was: each box and arrow at its "appear".
        var byHand = new Scene
        {
            Kind = SceneKind.Diagram,
            Nodes = { new DiagramNode { Id = "a", X = 0.3, Y = 0.5, Appear = 1 }, new DiagramNode { Id = "b", X = 0.7, Y = 0.5, Appear = 2, At = new Moment { Word = "second" } } },
            Edges = { new DiagramEdge { From = "a", To = "b", Appear = 3 } },
        };
        var old = Diagrams.Times(byHand, Words("the second one"));
        Assert.False(old.Pen);
        Assert.Equal(new[] { 1.0, 0.4 }, old.Nodes);                                    // a word given wins over "appear"
        Assert.Equal(new[] { 3.0 }, old.Edges);
        Assert.Equal(3.0, old.End, 6);
    }

    [Fact]
    public void A_diagram_is_checked()
    {
        IEnumerable<string> Problems(Scene s) => new VideoComposition { Title = "x", Scenes = { s } }.Validate();
        Assert.Contains(Problems(new Scene { Kind = SceneKind.Diagram, Seconds = 3 }), p => p.Contains("needs \"nodes\", or its lines in \"diagram\""));
        Assert.Contains(Problems(new Scene { Kind = SceneKind.Diagram, Seconds = 3, Diagram = new DiagramOptions { Text = new() { "A => B" } } }),
            p => p.Contains("line 1 of \"text\": \"A => B\" could not be read"));
        Assert.Contains(Problems(new Scene { Kind = SceneKind.Card, Title = "x", Seconds = 3, Diagram = new DiagramOptions() }), p => p.Contains("\"diagram\" belongs to diagram scenes"));
        Assert.Contains(Problems(new Scene
        {
            Kind = SceneKind.Diagram, Seconds = 3, Nodes = { new DiagramNode { Id = "a" } }, Diagram = new DiagramOptions { Text = new() { "a -> b" } },
            Edges = { new DiagramEdge { From = "a", To = "nowhere" } },
        }), p => p.Contains("the arrow from \"a\" to \"nowhere\" names a node that does not exist"));
        var many = new DiagramOptions { Text = Enumerable.Range(0, Diagrams.MostBoxes + 1).Select(i => $"Box{i}").ToList() };
        Assert.Contains(Problems(new Scene { Kind = SceneKind.Diagram, Seconds = 3, Diagram = many }), p => p.Contains("a diagram shows up to 30 boxes"));
        // Text and given boxes together: the given box wins and the arrow finds it.
        Assert.Empty(Problems(new Scene { Kind = SceneKind.Diagram, Seconds = 3, Nodes = { new DiagramNode { Id = "a", Title = "Alpha" } }, Diagram = new DiagramOptions { Text = new() { "a -> b" } } }));
    }

    // ------------------------------------------------------------------ drawing

    internal static List<(string Text, Rect Box)> Drawn(Scene scene, double at)
    {
        var c = new VideoComposition { Title = "Diagrams", Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false }, Scenes = { scene } };
        Assert.Empty(c.Validate());
        var found = new List<(string, Rect)>();
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            r.Render(at);
            void Walk(Drawing drawing, Matrix m)
            {
                switch (drawing)
                {
                    case DrawingGroup g:
                        var inner = g.Transform is { } x ? x.Value * m : m;
                        foreach (var child in g.Children) Walk(child, inner);
                        break;
                    case GlyphRunDrawing text when text.GlyphRun?.Characters is { } chars:
                        var box = text.Bounds;
                        box.Transform(m);
                        found.Add((new string(chars.ToArray()).Trim(), box));
                        break;
                }
            }
            Walk(r.LastDrawing!, Matrix.Identity);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return found;
    }

    [Fact]
    public void A_diagram_from_text_is_laid_out_and_drawn_in_layers()
    {
        var scene = new Scene
        {
            Kind = SceneKind.Diagram, Seconds = 12,
            Diagram = new DiagramOptions { Text = new() { "Customer -> Order: places", "Order -> Payment: pays", "Order -> Stock: reserves", "Payment -> Bank" } },
        };
        var shown = Drawn(scene, 11);
        Rect Where(string v) => shown.First(x => x.Text == v).Box;
        Assert.True(Where("Customer").Bottom < Where("Order").Top, "the customer is above the order");
        Assert.True(Where("Order").Bottom < Where("Payment").Top && Where("Order").Bottom < Where("Stock").Top);
        Assert.True(Where("Payment").Bottom < Where("Bank").Top);
        Assert.True(Math.Abs(Where("Payment").Top - Where("Stock").Top) < 3, "the two are in one layer");
        // The labels are drawn, and none lies over another.
        var labels = new[] { "places", "pays", "reserves" }.Select(Where).ToList();
        for (int i = 0; i < labels.Count; i++)
            for (int j = i + 1; j < labels.Count; j++)
                Assert.False(labels[i].IntersectsWith(labels[j]), "two labels overlap");
        // Early on, only the boxes whose turn has come are there.
        var early = Drawn(scene, 0.5);
        Assert.DoesNotContain(early, x => x.Text == "Bank");
    }
}
