using System.Windows;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>State machines, flows in swim lanes and use cases: written as lines, laid out, routed, walked through and drawn.</summary>
public sealed class DiagramKindsTests
{
    private static Scene Of(DiagramType type, params string[] lines) =>
        new() { Kind = SceneKind.Diagram, Seconds = 20, Diagram = new DiagramOptions { Type = type, Text = lines.ToList() } };

    private static List<TimedWord> Words(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((w, i) => new TimedWord(w, i * 0.4, i * 0.4 + 0.3)).ToList();

    // ------------------------------------------------------------------ reading the lines

    [Fact]
    public void A_state_machine_has_a_start_an_end_states_and_events()
    {
        var (nodes, edges, problems) = Diagrams.Parse(new[] { "[*] -> Idle", "Idle -> Playing: play", "Playing -> Idle: stop", "Playing -> [*]", "Idle: entry / beep" }, DiagramType.State);
        Assert.Empty(problems);
        Assert.Equal(new[] { NodeKind.Start, NodeKind.State, NodeKind.State, NodeKind.End }, nodes.Select(n => n.Kind));
        Assert.Equal(new[] { "", "Idle", "Playing", "" }, nodes.Select(n => n.Title));   // the dot and the ring are not named
        Assert.Equal(new[] { "entry / beep" }, nodes[1].Lines);
        Assert.Equal("play", Assert.Single(edges, e => e.From == "Idle" && e.To == "Playing").Label);
        Assert.Single(edges, e => e.From == nodes[0].Id && e.To == "Idle");
        Assert.Single(edges, e => e.From == "Playing" && e.To == nodes[3].Id);
    }

    [Fact]
    public void A_flow_has_steps_with_spaces_decisions_bars_and_lanes()
    {
        var (nodes, edges, problems) = Diagrams.Parse(new[]
        {
            "lane Customer", "start -> Place order", "lane Shop", "Place order -> Check stock -> In stock?", "In stock? -> fork F: yes", "In stock? -> Say sorry: no",
            "fork F -> Pack", "fork F -> Take payment", "join J", "Pack -> join J", "Take payment -> join J", "join J -> end", "Say sorry -> end",
            "lane Customer: Say sorry", "\"start\" -> Wait",
        }, DiagramType.Flow);
        Assert.Empty(problems);
        DiagramNode Node(string id) => Assert.Single(nodes, n => n.Id == id);
        Assert.Equal(NodeKind.Start, nodes[0].Kind);
        Assert.Equal(NodeKind.Box, Node("Place order").Kind);
        Assert.Equal(NodeKind.Decision, Node("In stock?").Kind);
        Assert.Equal((NodeKind.Bar, ""), (Node("fork F").Kind, Node("fork F").Title));   // named inside a line
        Assert.Equal(NodeKind.Bar, Node("join J").Kind);                                  // declared on its own
        Assert.Single(nodes, n => n.Kind == NodeKind.End);                               // both ways end in one ring
        Assert.Equal(NodeKind.Box, Node("start").Kind);                                   // in quotes it is a step called start
        Assert.Equal(("yes", "no"), (Assert.Single(edges, e => e.To == "fork F").Label, Assert.Single(edges, e => e.To == "Say sorry").Label));
        // Each step in the lane it was first named under; "lane Customer: Say sorry" moves one.
        Assert.Equal("Customer", nodes[0].Lane);
        Assert.Equal("Customer", Node("Place order").Lane);
        Assert.Equal("Shop", Node("Check stock").Lane);
        Assert.Equal("Customer", Node("Say sorry").Lane);
    }

    [Fact]
    public void Use_cases_have_actors_ovals_and_include_and_extend()
    {
        var scene = Of(DiagramType.UseCase, "system \"Web shop\"", "actor Customer", "actor Bank", "Customer -- (Place order)", "Customer -> Pay",
            "Pay ..> Check card: include", "Gift wrap ..> Place order: extend", "Check card -- Bank");
        var (nodes, edges, problems) = Diagrams.Expand(scene);
        Assert.Empty(problems);
        Assert.Equal(NodeKind.Actor, Assert.Single(nodes, n => n.Id == "Customer").Kind);
        Assert.Equal(NodeKind.UseCase, Assert.Single(nodes, n => n.Id == "Place order").Kind);   // the brackets are not part of the name
        Assert.All(edges.Where(e => e.From == "Customer" || e.To == "Bank"), e => Assert.Equal(EdgeStyle.Line, e.Style));
        Assert.Equal((EdgeStyle.Depends, "«include»"), (edges.Single(e => e.From == "Pay").Style, edges.Single(e => e.From == "Pay").Label));
        Assert.Equal("«extend»", edges.Single(e => e.From == "Gift wrap").Label);
        Assert.Equal("Web shop", Diagrams.SystemOf(scene));
        scene.Diagram!.System = "Shop";
        Assert.Equal("Shop", Diagrams.SystemOf(scene));
    }

    [Fact]
    public void These_diagrams_are_checked()
    {
        static IReadOnlyList<string> Read(DiagramType type, params string[] lines) => Diagrams.Parse(lines, type).Problems;
        Assert.Contains(Read(DiagramType.State, "lane Shop"), p => p.Contains("swim lanes belong to flow diagrams"));
        Assert.Contains(Read(DiagramType.Flow, "system Shop"), p => p.Contains("\"system\" belongs to use case diagrams"));
        Assert.Contains(Read(DiagramType.State, "Idle => Busy"), p => p.Contains("line 1 of \"text\": \"Idle => Busy\" could not be read. Write \"[*] -> Idle\""));
        Assert.Contains(Read(DiagramType.Flow, "a ~> b"), p => p.Contains("Write \"start -> Read order\""));
        Assert.Contains(Read(DiagramType.UseCase, "a ~> b"), p => p.Contains("Write \"actor Customer\""));
        // Read from a video file as written, in any case.
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "title": "x",
              "scenes": [ { "kind": "diagram", "seconds": 4, "diagram": { "type": "usecase", "text": ["actor A", "A -- Do it"] } } ] }
            """);
        Assert.Equal(DiagramType.UseCase, c.Scenes[0].Diagram!.Type);
        Assert.Empty(c.Validate());
    }

    // ------------------------------------------------------------------ layout and routing

    [Fact]
    public void Swim_lanes_keep_each_box_in_its_column()
    {
        var sizes = Enumerable.Repeat((W: 120.0, H: 60.0), 6).ToList();
        // A chain that goes back and forth between two lanes.
        var links = new[] { (0, 1), (1, 2), (2, 3), (3, 4), (4, 5) };
        var lanes = new[] { 0, 1, 1, 0, 1, 0 };
        var (centres, width, _, bounds) = DiagramLayout.Layers(sizes, links, false, 60, 40, lanes, new[] { 300.0, 100.0 });
        Assert.Equal(2, bounds.Count);
        Assert.Equal(0, bounds[0].From, 6);
        Assert.Equal(bounds[0].To, bounds[1].From, 6);                                    // side by side
        Assert.Equal(width, bounds[1].To, 6);
        Assert.True(bounds[0].To - bounds[0].From >= 300 - 1e-6, "a lane is as wide as its name asks");
        for (int i = 0; i < sizes.Count; i++)
        {
            var (from, to) = bounds[lanes[i]];
            Assert.InRange(centres[i].X - 60, from - 1e-6, to + 1e-6);
            Assert.InRange(centres[i].X + 60, from - 1e-6, to + 1e-6);
        }
        Assert.True(centres.Zip(centres.Skip(1)).All(p => p.Second.Y > p.First.Y), "each step below the one before");
    }

    [Fact]
    public void Lines_between_boxes_in_a_column_run_straight()
    {
        // A wide box over a narrow one, centred on one line: the way down and the way back up are both straight.
        var boxes = new List<DiagramBox> { new(0, 0, 300, 80), new(75, 240, 150, 80) };
        var router = new DiagramRouter(boxes, 12, 50);
        var down = router.Route(0, 1, 2, 0, 0);
        var up = router.Route(1, 0, 0, 2, 1);
        Assert.Equal(2, down.Count);
        Assert.Equal(2, up.Count);
        Assert.Equal(down[0].X, down[1].X, 6);
        Assert.Equal(up[0].X, up[1].X, 6);
        Assert.NotEqual(down[0].X, up[0].X);                                               // side by side, not on top of each other
    }

    // ------------------------------------------------------------------ timing

    [Fact]
    public void Saying_a_state_again_makes_it_the_current_one()
    {
        var scene = Of(DiagramType.State, "[*] -> Idle", "Idle -> Playing: play", "Playing -> Idle: stop");
        var words = Words("It waits in Idle until we press play and it is Playing . Later on from Idle we go to Playing again and back to Idle");
        var times = Diagrams.Times(scene, words);
        // Drawn when first said; lit each time it is said after that: words 16, 20 and 25.
        Assert.Equal(new[] { 16 * 0.4, 20 * 0.4, 25 * 0.4 }, times.Walk.Select(w => Math.Round(w.At, 6)));
        var lit = times.Walk.Select(w => (Word: words.First(x => Math.Abs(x.Start - w.At) < 1e-9).Text, w.Node)).ToList();
        Assert.Equal(new[] { ("Idle", 1), ("Playing", 2), ("Idle", 1) }, lit);
        Assert.True(times.Walk.Zip(times.Walk.Skip(1)).All(p => p.Second.At > p.First.At), "in time order");
        // Boxes and arrows diagrams are not walked.
        Assert.Empty(Diagrams.Times(Of(DiagramType.Boxes, "Idle -> Playing"), words).Walk);
    }

    // ------------------------------------------------------------------ drawing

    [Fact]
    public void A_flow_is_drawn_in_its_lanes()
    {
        var scene = Of(DiagramType.Flow, "lane Customer", "start -> Place order", "lane Shop", "Place order -> Check stock -> Paid?", "Paid? -> Ship: yes", "Paid? -> Ask again: no", "Ship -> end");
        var shown = DiagramLayoutTests.Drawn(scene, 19);
        Rect Where(string v) => shown.First(x => x.Text == v).Box;
        Assert.True(Where("Customer").Right < Where("Shop").Left, "the lanes side by side, their names at the top");
        Assert.True(Where("Customer").Bottom < Where("Place order").Top && Where("Shop").Bottom < Where("Check stock").Top);
        Assert.True(Where("Place order").Right < Where("Check stock").Left, "each step in its lane");
        Assert.True(Where("Check stock").Bottom < Where("Paid?").Top && Where("Paid?").Bottom < Where("Ship").Top);
        Where("[yes]");                                                                 // guards, in brackets
        Where("[no]");
    }

    [Fact]
    public void Use_cases_are_drawn_in_their_system_with_the_actors_outside()
    {
        var scene = Of(DiagramType.UseCase, "system Shop", "actor Customer", "actor Bank", "Customer -- Browse", "Customer -- Pay", "Pay ..> Check card: include", "Check card -- Bank");
        var shown = DiagramLayoutTests.Drawn(scene, 19);
        Rect Where(string v) => shown.First(x => x.Text == v).Box;
        Assert.True(Where("Shop").Bottom < Where("Browse").Top, "the system's name above its use cases");
        Assert.True(Where("Customer").Right < Where("Browse").Left && Where("Customer").Right < Where("Pay").Left, "who starts them on the left");
        Assert.True(Where("Bank").Left > Where("Check card").Right, "who answers on the right");
        Assert.True(Where("Pay").Right < Where("Check card").Left, "an included use case to the right of its own");
        Where("«include»");
    }
}
