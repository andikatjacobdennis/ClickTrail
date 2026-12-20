using System.Windows;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Database tables with crow's feet, architecture pictures, and data on the move along the arrows.</summary>
public sealed class DiagramDataTests
{
    private static readonly string[] Shop =
    {
        "Customer: id int PK", "Customer: name text", "Customer: email text UK", "Order: id int PK", "Order: customer_id int FK",
        "Customer ||--o{ Order: places", "Order ||--|{ Line: has", "Product |o..o{ Line", "table Product as \"Products\"",
    };

    [Fact]
    public void Tables_have_columns_and_keys_and_relationships_have_crows_feet()
    {
        var (nodes, edges, problems) = Diagrams.Parse(Shop, DiagramType.Er);
        Assert.Empty(problems);
        Assert.All(nodes, n => Assert.Equal(NodeKind.Table, n.Kind));
        Assert.Equal(new[] { "Customer", "Order", "Line", "Product" }, nodes.Select(n => n.Id));
        Assert.Equal("Products", nodes[3].Title);
        Assert.Equal(new[] { "id int PK", "name text", "email text UK" }, nodes[0].Lines);
        DiagramEdge Edge(string from, string to) => Assert.Single(edges, e => e.From == from && e.To == to);
        Assert.Equal(("1", "0..*", "places", EdgeStyle.Line), (Edge("Customer", "Order").FromMultiplicity, Edge("Customer", "Order").ToMultiplicity, Edge("Customer", "Order").Label, Edge("Customer", "Order").Style));
        Assert.Equal(("1", "1..*"), (Edge("Order", "Line").FromMultiplicity, Edge("Order", "Line").ToMultiplicity));
        Assert.Equal(("0..1", "0..*", EdgeStyle.Depends), (Edge("Product", "Line").FromMultiplicity, Edge("Product", "Line").ToMultiplicity, Edge("Product", "Line").Style));
        // A column: its name, its type, and its key.
        Assert.Equal(("email", "text", "UK"), Diagrams.Column("email text UK"));
        Assert.Equal(("placed", "date", (string?)null), Diagrams.Column("placed date"));
        Assert.Equal(("price", "decimal(10, 2)", "PK"), Diagrams.Column("price decimal(10, 2) pk"));
        Assert.Contains(Diagrams.Parse(new[] { "Customer -> Order" }, DiagramType.Er).Problems, p => p.Contains("\"Customer -> Order\" could not be read. Write \"Customer: id int PK\""));
    }

    [Fact]
    public void Boxes_can_carry_a_picture()
    {
        var (nodes, _, problems) = Diagrams.Parse(new[] { "database Db as \"Orders DB\"", "queue Jobs", "Api -> Db", "Api -> Jobs" });
        Assert.Empty(problems);
        Assert.Equal((NodeKind.Box, "database", "Orders DB"), (nodes[0].Kind, nodes[0].Icon, nodes[0].Title));
        Assert.Equal("queue", nodes[1].Icon);
        Assert.Null(nodes[2].Icon);
        Assert.Contains(Diagrams.Parse(new[] { "spaceship X" }).Problems, p => p.Contains("or a picture: user, browser"));
        var scene = new Scene { Kind = SceneKind.Diagram, Seconds = 3, Nodes = { new DiagramNode { Id = "a", Icon = "rocket" } } };
        Assert.Contains(new VideoComposition { Title = "x", Scenes = { scene } }.Validate(), p => p.Contains("node \"a\" has the picture \"rocket\", which it does not know"));
    }

    [Fact]
    public void Data_runs_along_the_arrows_after_the_diagram_is_drawn()
    {
        var scene = new Scene
        {
            Kind = SceneKind.Diagram, Seconds = 20,
            Diagram = new DiagramOptions
            {
                Text = new() { "Browser -> Api", "Api -> Db" },
                Moves = new() { "Browser -> Api: GET", "Api -> Db", "Db -> Api: rows", "Api -> Browser: done" },
            },
        };
        var times = Diagrams.Times(scene, Array.Empty<TimedWord>());
        var drawn = times.Nodes.Select(t => t + Diagrams.BoxSeconds).Concat(times.Edges.Select(t => t + Diagrams.ArrowSeconds)).Max();
        Assert.Equal(4, times.Moves.Count);
        Assert.Equal(drawn + 0.3, times.Moves[0].At, 6);                                   // once the diagram is drawn
        for (int i = 1; i < 4; i++) Assert.Equal(times.Moves[i - 1].At + Diagrams.MoveSeconds + Diagrams.MoveGap, times.Moves[i].At, 6);
        Assert.Equal(new[] { false, false, true, true }, times.Moves.Select(m => m.Backward));   // the replies run against the arrows
        Assert.Equal(new[] { 0, 1, 1, 0 }, times.Moves.Select(m => m.Edge));
        Assert.Equal(new[] { 1, 2, 1, 0 }, times.Moves.Select(m => m.To));
        Assert.Equal(times.Moves[^1].At + Diagrams.MoveSeconds, times.End, 6);           // the scene lasts until the last one lands

        // A move whose words are said later waits for them.
        var words = "first we draw it all and only much later the rows come back".Split(' ').Select((w, i) => new TimedWord(w, 10 + i * 0.4, 10.3 + i * 0.4)).ToList();
        var said = Diagrams.Times(scene, words).Moves;
        Assert.Equal(words.First(w => w.Text == "rows").Start, said[2].At, 6);

        var bad = new Scene { Kind = SceneKind.Diagram, Seconds = 3, Diagram = new DiagramOptions { Text = new() { "A -> B", "C" }, Moves = new() { "A -> C", "A => B" } } };
        var problems = new VideoComposition { Title = "x", Scenes = { bad } }.Validate().ToList();
        Assert.Contains(problems, p => p.Contains("move 1 (\"A -> C\"): there is no arrow between \"A\" and \"C\""));
        Assert.Contains(problems, p => p.Contains("move 2 (\"A => B\") could not be read"));
    }

    [Fact]
    public void Tables_and_moving_data_are_drawn()
    {
        var tables = new Scene { Kind = SceneKind.Diagram, Seconds = 12, Diagram = new DiagramOptions { Type = DiagramType.Er, Direction = DiagramDirection.Right, Text = Shop.ToList() } };
        var shown = DiagramLayoutTests.Drawn(tables, 11);
        Rect Where(string v) => shown.First(x => x.Text == v).Box;
        Assert.True(Where("Customer").Bottom < Where("customer_id").Top || Where("Customer").Right < Where("customer_id").Left);
        Assert.True(Where("Customer").Right < Where("Order").Left, "the tables across the frame, as asked");
        foreach (var t in new[] { "PK", "FK", "UK", "email", "text", "places", "has", "Products" }) Where(t);

        var moving = new Scene
        {
            Kind = SceneKind.Diagram, Seconds = 20,
            Diagram = new DiagramOptions { Text = new() { "browser Browser", "Browser -> Api" }, Moves = new() { "Browser -> Api: GET /orders" } },
        };
        var times = Diagrams.Times(moving, Array.Empty<TimedWord>());
        double during = times.Moves[0].At + Diagrams.MoveSeconds / 2;
        var mid = DiagramLayoutTests.Drawn(moving, during);
        var tag = mid.First(x => x.Text == "GET /orders").Box;
        Rect Box(string v) => mid.First(x => x.Text == v).Box;
        double Middle(Rect r) => r.Y + r.Height / 2;
        Assert.InRange(Middle(tag), Middle(Box("Browser")), Middle(Box("Api")));                // the words travel between the two boxes
        Assert.DoesNotContain(DiagramLayoutTests.Drawn(moving, times.Moves[0].At + Diagrams.MoveSeconds + 0.5), x => x.Text == "GET /orders");
    }
}
