using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Graphs: their edges and checks, walks worked out by themselves, steps by hand, the layout and the drawing.</summary>
public sealed class StructureGraphTests
{
    private static StructurePlan Plan(Structure st) => Structures.Plan(st, Array.Empty<TimedWord>(), Array.Empty<double>());

    private static string One(Structure st) => string.Join("\n", Structures.Problems(st, "Scene 1"));

    private static Structure Seven(SolveKind? solve = null) => new()
    {
        Type = StructureKind.Graph, Items = { "A", "B", "C", "D", "E", "F", "G" }, Solve = solve,
        Edges = new[] { "A-B", "A-C", "B-D", "C-D", "C-E", "D-F", "E-F", "F-G" }.Select(Edge).ToList(),
    };

    private static Structure Weighted(SolveKind solve) => new()
    {
        Type = StructureKind.Graph, Items = { "A", "B", "C", "D", "E", "F" }, Solve = solve,
        Edges = new[] { "A-B 4", "A-C 2", "B-C 1", "B-D 5", "C-D 8", "C-E 10", "D-E 2", "D-F 6", "E-F 3" }.Select(Edge).ToList(),
    };

    private static GraphEdge Edge(string text) => GraphEdgeConverter.TryParse(text, out var e) ? e : throw new ArgumentException(text);

    private static string Labels(StructureState s, Structure st) => string.Join(" ", st.Items.Select((v, i) => $"{v}{s.Labels.GetValueOrDefault(i, "-")}"));

    private static string Waiting(StructureState s) => string.Join(", ", s.Waiting.Select(x => x.Value));

    private static string Edges(IEnumerable<int> edges, Structure st) => string.Join(" ", edges.Order().Select(k => st.Edges![k].From + st.Edges[k].To));

    // ------------------------------------------------------------------ edges

    [Fact]
    public void Edges_are_read_as_text_or_as_objects()
    {
        const string json = """
            { "type": "graph", "items": ["A", "B", "C"], "directed": true,
              "edges": ["A->B 4", "B - C: 2.5", { "from": "C", "to": "A", "weight": 1 }],
              "steps": [ { "labels": { "B": 4, "C": "∞" } } ] }
            """;
        var st = JsonSerializer.Deserialize<Structure>(json, VideoComposition.Json)!;
        Assert.Equal(new[] { "A-B 4", "B-C 2.5", "C-A 1" }, st.Edges!.Select(e => e.ToString()));
        Assert.Empty(One(st));
        Assert.Equal("A- B4 C∞", Labels(Plan(st).Moves[0].After, st));
        var again = JsonSerializer.Deserialize<Structure>(JsonSerializer.Serialize(st, VideoComposition.Json), VideoComposition.Json)!;
        Assert.Equal(st.Edges!.Select(e => e.ToString()), again.Edges!.Select(e => e.ToString()));
        Assert.Equal("∞", again.Steps[0].Labels!["C"]);
        var bad = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Structure>("""{ "type": "graph", "edges": ["A B"] }""", VideoComposition.Json));
        Assert.Contains("write it \"A-B\", or \"A-B 4\" with its weight", bad.Message);
    }

    // ------------------------------------------------------------------ walks that run by themselves

    [Fact]
    public void Breadth_first_search_visits_level_by_level_with_its_queue()
    {
        var st = Seven(SolveKind.Bfs);
        st.To = "G";
        Assert.Empty(One(st));
        var moves = Plan(st).Moves;
        Assert.Equal("start at A: it goes in the queue", moves[0].After.Detail);
        Assert.Equal("A", Waiting(moves[0].After));
        Assert.Equal(new[] { "A", "B", "C", "D", "E", "F", "G" }, moves.Where(m => m.Action == StructureAction.Visit).Select(m => st.Items[m.After.Head]));
        Assert.Equal(10, moves.Count(m => m.Action == StructureAction.Look));
        var found = moves.First(m => m.After.Detail == "C is new: it joins the back of the queue, 1 edge from A").After;
        Assert.Equal("B, C", Waiting(found));
        Assert.Contains(moves, m => m.After.Detail == "D is seen already: leave it");
        var end = moves[^1].After;
        Assert.Equal("the fewest edges from A to G: A → B → D → F → G, 4 edges", end.Detail);
        Assert.Equal("A0 B1 C1 D2 E2 F3 G4", Labels(end, st));
        Assert.Equal("AB AC BD CE DF FG", Edges(end.Taken, st));
        Assert.Equal("AB BD DF FG", Edges(end.Route, st));
        Assert.Equal(Structures.GraphSeconds, moves[1].Seconds, 6);
        Assert.True(moves[^1].Seconds >= 2.4, "the answer stays long enough to read");
    }

    [Fact]
    public void Depth_first_search_goes_deep_then_comes_back_with_its_stack()
    {
        var st = Seven(SolveKind.Dfs);
        var moves = Plan(st).Moves;
        Assert.Equal("visited in order: A, B, D, C, E, F, G", moves[^1].After.Detail);
        Assert.Empty(moves[^1].After.Waiting);
        var deepest = moves.First(m => m.After.Detail == "G is not visited yet: go to it").After;
        Assert.Equal("A, B, D, C, E, F, G", Waiting(deepest));
        var back = moves.First(m => m.After.Detail == "G has nothing new left: back to F").After;
        Assert.Equal("A, B, D, C, E, F", Waiting(back));
        Assert.Equal("F", st.Items[back.Head]);
        Assert.Contains(moves, m => m.After.Detail == "A is visited already");
        Assert.Equal("AB BD CD CE EF FG", Edges(moves[^1].After.Taken, st));

        var lonely = Seven(SolveKind.Dfs);
        lonely.Items.Add("H");
        Assert.EndsWith("; H cannot be reached", Plan(lonely).Moves[^1].After.Detail);
    }

    [Fact]
    public void Shortest_paths_update_their_distances_and_draw_the_way_found()
    {
        var st = Weighted(SolveKind.Dijkstra);
        st.To = "F";
        Assert.Empty(One(st));
        var plan = Plan(st);
        Assert.Equal("A0 B∞ C∞ D∞ E∞ F∞", Labels(plan.First, st));
        var moves = plan.Moves;
        Assert.Equal("A is 0 from itself; every other node starts at ∞", moves[0].After.Detail);
        Assert.Contains(moves, m => m.After.Detail == "through C: 2 + 1 = 3, less than 4: B is now 3 away");
        Assert.Contains(moves, m => m.After.Detail == "through C: 2 + 8 = 10, less than ∞: D is now 10 away");
        Assert.Equal(new[] { "A", "C", "B", "D", "E", "F" }, moves.Where(m => m.Action == StructureAction.Visit).Select(m => st.Items[m.After.Head]));
        var e = moves.First(m => m.After.Detail == "through D: 8 + 2 = 10, less than 12: E is now 10 away");
        Assert.Contains(st.Edges!.FindIndex(x => x.From == "C" && x.To == "E"), e.Before.Taken);
        Assert.DoesNotContain(st.Edges.FindIndex(x => x.From == "C" && x.To == "E"), e.After.Taken);   // a shorter way in replaces the old one
        Assert.Equal("E  10, F  14", Waiting(moves.First(m => m.After.Detail == "through D: 8 + 6 = 14, less than ∞: F is now 14 away").After));
        var end = moves[^1].After;
        Assert.Equal("the shortest way from A to F: A → C → B → D → E → F, 13 in all", end.Detail);
        Assert.Equal("A0 B3 C2 D8 E10 F13", Labels(end, st));
        Assert.Equal("AC BC BD DE EF", Edges(end.Route, st));
        Assert.Equal(17, moves.Count);

        // Edges one way only: two between A and B, each its own way.
        var roads = new Structure
        {
            Type = StructureKind.Graph, Directed = true, Items = { "S", "A", "B", "T" }, Solve = SolveKind.Dijkstra, To = "T",
            Edges = new[] { "S-A 3", "S-B 1", "B-A 1", "A-B 4", "A-T 2", "B-T 6" }.Select(Edge).ToList(),
        };
        Assert.Empty(One(roads));
        Assert.Equal("the shortest way from S to T: S → B → A → T, 4 in all", Plan(roads).Moves[^1].After.Detail);
        var all = Weighted(SolveKind.Dijkstra);
        Assert.Equal("the shortest distances from A: B 3, C 2, D 8, E 10, F 13", Plan(all).Moves[^1].After.Detail);
    }

    [Fact]
    public void A_spanning_tree_grows_by_the_cheapest_edge_out()
    {
        var st = Weighted(SolveKind.Prim);
        var moves = Plan(st).Moves;
        Assert.Equal("start the tree at A: its edges join the list", moves[0].After.Detail);
        Assert.Equal("A–C  2, A–B  4", Waiting(moves[0].After));
        Assert.Equal(new[]
        {
            "the cheapest edge out of the tree is A–C (2): add it, and C",
            "the cheapest edge out of the tree is B–C (1): add it, and B",
            "the cheapest edge out of the tree is B–D (5): add it, and D",
            "the cheapest edge out of the tree is D–E (2): add it, and E",
            "the cheapest edge out of the tree is E–F (3): add it, and F",
        }, moves.Skip(1).Take(5).Select(m => m.After.Detail));
        Assert.Equal("B–D  5, C–D  8, C–E  10", Waiting(moves[2].After));   // A–B left the list: both its ends are in the tree
        Assert.Equal("the spanning tree: 5 edges, 13 in all", moves[^1].After.Detail);
        Assert.Equal("AC BC BD DE EF", Edges(moves[^1].After.Taken, st));
    }

    // ------------------------------------------------------------------ checks

    [Fact]
    public void A_graph_is_checked()
    {
        Structure G(params string[] edges) => new() { Type = StructureKind.Graph, Items = { "A", "B", "C" }, Edges = edges.Select(Edge).ToList() };
        Assert.Contains("the edge \"A-X\" names \"X\", which is not a node", One(G("A-X")));
        Assert.Contains("the edge \"A-A\" joins a node to itself", One(G("A-A")));
        Assert.Contains("the edge \"B-A\" is there twice", One(G("A-B", "B-A")));
        var both = G("A-B", "B-A");
        both.Directed = true;
        Assert.Empty(One(both));
        Assert.Contains("give every edge a weight (\"A-B 4\"), or none", One(G("A-B 2", "B-C")));
        Assert.Contains("a graph needs \"edges\"", One(G()));
        Assert.Contains("a graph needs two nodes or more", One(new Structure { Type = StructureKind.Graph, Items = { "A" }, Edges = new() }));
        Assert.Contains("\"Toronto\" is not a node's name", One(new Structure { Type = StructureKind.Graph, Items = { "Toronto", "B" }, Edges = new() { Edge("B-B") } }));

        Structure Solving(SolveKind k, params string[] edges) { var g = G(edges); g.Solve = k; return g; }
        Assert.Contains("\"dijkstra\" needs a weight on every edge", One(Solving(SolveKind.Dijkstra, "A-B", "B-C")));
        Assert.Contains("\"dijkstra\" needs weights of 0 or more", One(Solving(SolveKind.Dijkstra, "A-B -2", "B-C 1")));
        var prim = Solving(SolveKind.Prim, "A-B 1", "B-C 1");
        prim.Directed = true;
        Assert.Contains("leave out \"directed\"", One(prim));
        var dfs = Solving(SolveKind.Dfs, "A-B");
        dfs.To = "B";
        Assert.Contains("\"to\" is for \"bfs\" and \"dijkstra\"", One(dfs));
        var from = Solving(SolveKind.Bfs, "A-B");
        from.From = "Z";
        Assert.Contains("\"from\" names \"Z\", which is not a node", One(from));
        Assert.Contains("a graph solves \"bfs\", \"dfs\", \"dijkstra\" or \"prim\"", One(Solving(SolveKind.Lcs, "A-B")));
        var stepped = Solving(SolveKind.Bfs, "A-B");
        stepped.Steps.Add(new StructureStep { Visit = "A" });
        Assert.Contains("a graph that solves by itself takes no \"steps\"", One(stepped));
        var placed = G("A-B");
        placed.Positions = new() { ["A"] = new() { 0, 0 } };
        Assert.Contains("\"positions\" places every node, by its name, or none", One(placed));

        Assert.Contains("\"bfs\" is for graphs", One(new Structure { Type = StructureKind.Table, Solve = SolveKind.Bfs }));
        Assert.Contains("\"edges\", \"directed\" and \"positions\" are for graphs", One(new Structure { Items = { "1" }, Edges = new() { Edge("A-B") } }));
        Assert.Contains("are for graphs", One(new Structure { Items = { "1" }, Steps = { new StructureStep { Visit = "A" } } }));
    }

    [Fact]
    public void Steps_by_hand_light_take_label_and_keep_a_list()
    {
        Structure Square(params StructureStep[] steps)
        {
            var g = new Structure { Type = StructureKind.Graph, Items = { "P", "Q", "R", "S" }, Edges = new[] { "P-Q", "P-R", "Q-S", "R-S" }.Select(Edge).ToList() };
            g.Steps.AddRange(steps);
            return g;
        }
        var st = Square(new StructureStep { Push = "P" }, new StructureStep { Pop = true, Visit = "P" }, new StructureStep { Look = "Q-P", Push = "Q" },
            new StructureStep { Take = "P-Q", Labels = new() { ["Q"] = "1" } }, new StructureStep { Path = new() { "P", "Q", "S" } }, new StructureStep { Labels = new() { ["Q"] = "" } });
        Assert.Empty(One(st));
        var moves = Plan(st).Moves;
        Assert.Equal(new[] { StructureAction.Push, StructureAction.Visit, StructureAction.Look, StructureAction.Show, StructureAction.Show, StructureAction.Show }, moves.Select(m => m.Action));
        Assert.Equal("", Waiting(moves[1].After));
        Assert.Equal("Q", Waiting(moves[2].After));
        Assert.Equal("PQ", Edges(moves[2].After.Tried, st));
        Assert.Empty(moves[3].After.Tried);
        Assert.Equal("PQ", Edges(moves[4].After.Taken, st));
        Assert.Equal("PQ QS", Edges(moves[4].After.Route, st));
        Assert.Equal("P- Q- R- S-", Labels(moves[5].After, st));
        Assert.Contains(0, moves[^1].After.Done);

        Assert.Contains("\"look\" names the edge P-S, but there is no such edge", One(Square(new StructureStep { Look = "P-S" })));
        Assert.Contains("\"path\" goes from P to S, but no edge joins them", One(Square(new StructureStep { Path = new() { "P", "S" } })));
        Assert.Contains("\"pop\" with nothing on the stack", One(Square(new StructureStep { Pop = true })));
        Assert.Contains("a stack (\"push\", \"pop\") or a queue (\"enqueue\", \"dequeue\"), not both", One(Square(new StructureStep { Push = "P" }, new StructureStep { Enqueue = "Q" })));
        Assert.Contains("\"swap\" is not for a graph", One(Square(new StructureStep { Swap = new() { 0, 1 } })));
        Assert.Contains("\"visit\" names \"Z\", but the nodes are P, Q, R, S", One(Square(new StructureStep { Visit = "Z" })));
        Assert.Contains("it does nothing", One(Square(new StructureStep())));
        var oneWay = Square(new StructureStep { Look = "Q-P" });
        oneWay.Directed = true;
        Assert.Contains("\"look\" names the edge Q-P, but there is no such edge", One(oneWay));
    }

    [Fact]
    public void A_long_walk_is_noted()
    {
        var names = Enumerable.Range(0, 8).Select(i => ((char)('A' + i)).ToString()).ToList();
        var pairs = names.SelectMany((a, i) => names.Skip(i + 1).Select(b => $"{a}-{b}")).Take(Structures.MostEdges).ToList();
        var big = new Structure { Type = StructureKind.Graph, Items = names, Edges = pairs.Select(Edge).ToList(), Solve = SolveKind.Bfs };
        Assert.Empty(One(big));
        var video = new VideoComposition { Title = "x", Scenes = { new Scene { Kind = SceneKind.Structure, Seconds = 2, Structure = big } } };
        Assert.Contains(ContentChecks.StructureNotes(video), n => n.Text.Contains("solving \"bfs\" takes") && n.Text.Contains("Use fewer nodes and edges"));
    }

    // ------------------------------------------------------------------ layout

    private static int Crossings(IReadOnlyList<(double X, double Y)> p, Structure st)
    {
        static double Side((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        var links = Structures.GraphEdges(st);
        int count = 0;
        for (int i = 0; i < links.Count; i++)
            for (int j = i + 1; j < links.Count; j++)
            {
                var (a, b, _) = links[i];
                var (c, d, _) = links[j];
                if (a == c || a == d || b == c || b == d) continue;
                if (Side(p[a], p[b], p[c]) * Side(p[a], p[b], p[d]) < 0 && Side(p[c], p[d], p[a]) * Side(p[c], p[d], p[b]) < 0) count++;
            }
        return count;
    }

    [Fact]
    public void Graphs_are_laid_out_evenly_with_the_start_on_the_left()
    {
        foreach (var st in new[] { Seven(), Weighted(SolveKind.Prim) })
        {
            var p = Structures.GraphLayout(st);
            Assert.Equal(p, Structures.GraphLayout(st));                                       // the same every time
            Assert.All(p, q => Assert.InRange(q.X, 0, 1));
            Assert.All(p, q => Assert.InRange(q.Y, 0, 1));
            Assert.Equal(0, Crossings(p, st));
            Assert.True(p[0].X <= p.Average(q => q.X), "the start is on the left");
            for (int i = 0; i < p.Count; i++)
                for (int j = i + 1; j < p.Count; j++)
                    Assert.True(Math.Abs(p[i].X - p[j].X) + Math.Abs(p[i].Y - p[j].Y) > 0.12, $"{st.Items[i]} and {st.Items[j]} keep apart");
        }
        var from = Seven();
        from.Solve = SolveKind.Bfs;
        from.From = "G";
        var g = Structures.GraphLayout(from);
        Assert.True(g[6].X <= g.Average(q => q.X), "the start of the walk is on the left");
        var placed = Seven();
        placed.Positions = placed.Items.Select((v, i) => (v, i)).ToDictionary(x => x.v, x => new List<double> { x.i / 6.0, 0.5 });
        Assert.Equal(Enumerable.Range(0, 7).Select(i => (i / 6.0, 0.5)), Structures.GraphLayout(placed));
    }

    // ------------------------------------------------------------------ drawing

    private static List<(string Text, Rect Box)> Drawn(Structure st, Func<CompositionTimeline, double> at)
    {
        var c = new VideoComposition
        {
            Title = "Graphs",
            Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes = { new Scene { Kind = SceneKind.Structure, Seconds = 2, Structure = st } },
        };
        Assert.Empty(c.Validate());
        var found = new List<(string, Rect)>();
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            r.Render(at(t));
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
    public void Nodes_weights_labels_and_the_list_are_drawn_where_they_belong()
    {
        var st = new Structure
        {
            Type = StructureKind.Graph, Items = { "P", "Q", "S" }, Edges = new[] { "P-Q 7", "Q-S 2" }.Select(Edge).ToList(), Solve = SolveKind.Dijkstra,
            Positions = new() { ["P"] = new() { 0, 0.5 }, ["Q"] = new() { 0.5, 0.5 }, ["S"] = new() { 1, 0.5 } },
        };
        var shown = Drawn(st, t => t.Lengths[0] - 0.05);
        Rect At(string v) => shown.First(x => x.Text == v).Box;
        Assert.True(At("P").X < At("7").X && At("7").X < At("Q").X && At("Q").X < At("2").X && At("2").X < At("S").X, "nodes in place, each weight between its nodes");
        Assert.True(Math.Abs(At("P").Bottom - At("S").Bottom) < 3, "placed on one line");
        var nine = shown.Where(x => x.Text == "9").Select(x => x.Box).Single();                // S's distance, at its top right
        Assert.True(nine.X > At("S").X && nine.Bottom < At("S").Y);
        Assert.Contains(shown, x => x.Text == "nearest first");
        Assert.Contains(shown, x => x.Text == "the shortest distances from P: Q 7, S 9");
    }
}
