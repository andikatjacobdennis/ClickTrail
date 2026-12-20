using System.Diagnostics;
using System.Globalization;
using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The layout of graphs without layers (<see cref="Structures.GraphLayout"/>), measured on 35 graphs of the shapes lessons
/// use: random connected graphs, trees, rings with and without chords, grids, wheels, the two smallest graphs that
/// cannot be drawn without a crossing (K5 and K3,3), a graph in parts and a weighted lesson graph. Each is measured in
/// the space it is drawn in, 1.6 across and 1 high. The old layout (spring layouts from three starts) gave 39 crossings,
/// 9 edges passing close to a node, 15 pairs of edges at less than 20° and a nearest pair of nodes 0.180 apart.
/// </summary>
public sealed class GraphLayoutTests
{
    private readonly ITestOutputHelper _output;

    public GraphLayoutTests(ITestOutputHelper output) => _output = output;

    private static GraphEdge Edge(string text) => GraphEdgeConverter.TryParse(text, out var e) ? e : throw new ArgumentException(text);

    private static Structure Graph(int n, IEnumerable<(int, int)> links) => new()
    {
        Type = StructureKind.Graph, Items = Enumerable.Range(0, n).Select(i => ((char)('A' + i)).ToString()).ToList(),
        Edges = links.Distinct().Select(l => Edge($"{(char)('A' + l.Item1)}-{(char)('A' + l.Item2)}")).ToList(),
    };

    private static List<(string Name, Structure Graph)> Graphs()
    {
        var list = new List<(string, Structure)>();
        ulong state = 77;
        int R(int below) { state = state * 6364136223846793005UL + 1442695040888963407UL; return (int)((state >> 33) % (ulong)below); }
        for (int k = 0; k < 16; k++)
        {
            int n = 5 + R(8);
            var links = new HashSet<(int, int)>();
            for (int i = 1; i < n; i++) { int j = R(i); links.Add((j, i)); }
            int extra = R(Math.Min(24, 2 * n) - (n - 1) + 1);
            for (int t = 0; t < 50 && extra > 0; t++) { int a = R(n), b = R(n); if (a == b) continue; var e = (Math.Min(a, b), Math.Max(a, b)); if (links.Add(e)) extra--; }
            list.Add(($"random {k}", Graph(n, links)));
        }
        for (int n = 6; n <= 12; n += 2)
        {
            var links = new List<(int, int)>();
            for (int i = 1; i < n; i++) links.Add(((i - 1) / 2, i));
            list.Add(($"tree {n}", Graph(n, links)));
        }
        foreach (int n in new[] { 5, 8, 11 })
            foreach (int chords in new[] { 0, 2 })
            {
                var links = Enumerable.Range(0, n).Select(i => (Math.Min(i, (i + 1) % n), Math.Max(i, (i + 1) % n))).ToList();
                if (chords > 0) { links.Add((0, n / 2)); links.Add((1, n / 2 + 2)); }
                list.Add(($"ring {n}+{chords}", Graph(n, links)));
            }
        foreach (var (rows, cols) in new[] { (3, 3), (3, 4), (2, 5) })
        {
            var links = new List<(int, int)>();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int v = r * cols + c;
                    if (c + 1 < cols) links.Add((v, v + 1));
                    if (r + 1 < rows) links.Add((v, v + cols));
                }
            list.Add(($"grid {rows}x{cols}", Graph(rows * cols, links)));
        }
        foreach (int n in new[] { 6, 9 })
        {
            var links = new List<(int, int)>();
            for (int i = 1; i < n; i++) { links.Add((0, i)); links.Add((Math.Min(i, i % (n - 1) + 1), Math.Max(i, i % (n - 1) + 1))); }
            list.Add(($"wheel {n}", Graph(n, links)));
        }
        list.Add(("K5", Graph(5, from a in Enumerable.Range(0, 5) from b in Enumerable.Range(0, 5) where a < b select (a, b))));
        list.Add(("K3,3", Graph(6, from a in Enumerable.Range(0, 3) from b in Enumerable.Range(3, 3) select (a, b))));
        list.Add(("three parts", Graph(8, new[] { (0, 1), (1, 2), (0, 2), (3, 4), (4, 5), (5, 6), (3, 6) })));
        list.Add(("lesson six", new Structure
        {
            Type = StructureKind.Graph, Items = { "A", "B", "C", "D", "E", "F" },
            Edges = new[] { "A-B 4", "A-C 2", "B-C 1", "B-D 5", "C-D 8", "C-E 10", "D-E 2", "D-F 6", "E-F 3" }.Select(Edge).ToList(),
        }));
        return list;
    }

    private static (int Crossings, int Near, double Nearest, double Spread, int Narrow) Measure(IReadOnlyList<(double X, double Y)> q, Structure s)
    {
        var p = q.Select(v => (X: v.X * 1.6, Y: v.Y)).ToArray();
        var links = Structures.GraphEdges(s).Select(e => (e.From, e.To)).ToList();
        static double Side((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        int crossings = 0;
        for (int i = 0; i < links.Count; i++)
            for (int j = i + 1; j < links.Count; j++)
            {
                var (a, b) = links[i]; var (c, d) = links[j];
                if (a == c || a == d || b == c || b == d) continue;
                if (Side(p[a], p[b], p[c]) * Side(p[a], p[b], p[d]) < 0 && Side(p[c], p[d], p[a]) * Side(p[c], p[d], p[b]) < 0) crossings++;
            }
        int near = 0;
        for (int i = 0; i < p.Length; i++)
            foreach (var (a, b) in links)
            {
                if (i == a || i == b) continue;
                double ex = p[b].X - p[a].X, ey = p[b].Y - p[a].Y, l2 = ex * ex + ey * ey;
                double t = Math.Clamp(((p[i].X - p[a].X) * ex + (p[i].Y - p[a].Y) * ey) / l2, 0, 1);
                double dx = p[a].X + t * ex - p[i].X, dy = p[a].Y + t * ey - p[i].Y;
                if (dx * dx + dy * dy < 0.1 * 0.1) near++;
            }
        double nearest = double.MaxValue;
        for (int i = 0; i < p.Length; i++)
            for (int j = i + 1; j < p.Length; j++)
                nearest = Math.Min(nearest, Math.Sqrt((p[i].X - p[j].X) * (p[i].X - p[j].X) + (p[i].Y - p[j].Y) * (p[i].Y - p[j].Y)));
        var lengths = links.Select(l => Math.Sqrt((p[l.From].X - p[l.To].X) * (p[l.From].X - p[l.To].X) + (p[l.From].Y - p[l.To].Y) * (p[l.From].Y - p[l.To].Y))).ToList();
        double spread = lengths.Count == 0 ? 1 : lengths.Max() / Math.Max(1e-9, lengths.Min());
        var nb = Enumerable.Range(0, p.Length).Select(_ => new List<int>()).ToArray();
        foreach (var (a, b) in links) { nb[a].Add(b); nb[b].Add(a); }
        int narrow = 0;
        for (int v = 0; v < p.Length; v++)
            for (int i = 0; i < nb[v].Count; i++)
                for (int j = i + 1; j < nb[v].Count; j++)
                {
                    double ax = p[nb[v][i]].X - p[v].X, ay = p[nb[v][i]].Y - p[v].Y, bx = p[nb[v][j]].X - p[v].X, by = p[nb[v][j]].Y - p[v].Y;
                    if (Math.Abs(Math.Atan2(ax * by - ay * bx, ax * bx + ay * by)) < Math.PI / 9) narrow++;
                }
        return (crossings, near, nearest, spread, narrow);
    }


    [Fact]
    public void Graphs_are_drawn_with_few_crossings_edges_clear_of_nodes_and_nodes_apart()
    {
        int crossings = 0, near = 0, narrow = 0;
        double slowest = 0;
        var rows = new List<string>();
        foreach (var (name, g) in Graphs())
        {
            var p = Structures.GraphLayout(g);
            // Timed on the second call, once the code is compiled.
            var clock = Stopwatch.StartNew();
            Assert.Equal(p, Structures.GraphLayout(g));
            slowest = Math.Max(slowest, clock.Elapsed.TotalMilliseconds);
            var m = Measure(p, g);
            crossings += m.Crossings; near += m.Near; narrow += m.Narrow;
            rows.Add(string.Create(CultureInfo.InvariantCulture, $"{name}\t{g.Items.Count}\t{g.Edges!.Count}\t{m.Crossings}\t{m.Near}\t{m.Narrow}\t{m.Nearest:0.000}\t{m.Spread:0.00}"));
            Assert.True(m.Nearest >= 0.2, $"{name}: two nodes {m.Nearest:0.000} apart");
            // Graphs that can be drawn without a crossing, simply, are.
            if (name.StartsWith("tree") || name.StartsWith("grid") || name.StartsWith("wheel") || name.EndsWith("+0") || name == "three parts")
                Assert.True(m.Crossings == 0, $"{name}: {m.Crossings} crossings");
            // The two smallest graphs that need a crossing get just one.
            if (name is "K5" or "K3,3") Assert.True(m.Crossings == 1, $"{name}: {m.Crossings} crossings");
        }
        _output.WriteLine($"crossings {crossings}, near passes {near}, narrow angles {narrow}, slowest {slowest:0} ms");
        foreach (var row in rows) _output.WriteLine(row);
        if (Environment.GetEnvironmentVariable("CT_GRAPH_BENCH") is { Length: > 0 } path) File.WriteAllLines(path, rows);
        Assert.True(crossings <= 15, $"{crossings} crossings");
        Assert.True(near <= 2, $"{near} near passes");
        Assert.True(narrow <= 5, $"{narrow} narrow angles");
    }

    [Fact]
    public void Classical_scaling_places_a_path_at_its_lengths_and_stress_falls_to_a_least()
    {
        // A path can be drawn with every straight distance equal to its path length, and classical scaling finds it.
        for (int n = 2; n <= 12; n++)
        {
            var links = Enumerable.Range(1, n - 1).Select(i => (i - 1, i)).ToList();
            var d = Structures.Hops(n, links);
            var p = Structures.Classical(n, d);
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    double length = Math.Sqrt((p[i].X - p[j].X) * (p[i].X - p[j].X) + (p[i].Y - p[j].Y) * (p[i].Y - p[j].Y));
                    Assert.True(Math.Abs(length - d[i, j]) < 1e-6, $"path of {n}: {i}-{j} drawn {length:0.000000} for {d[i, j]}");
                }
        }
        // From any start, stress majorization ends with no more stress than it began with.
        ulong state = 5;
        double Next() { state = state * 6364136223846793005UL + 1442695040888963407UL; return (state >> 11) / (double)(1UL << 53); }
        static double Stress((double X, double Y)[] p, double[,] d)
        {
            double sum = 0;
            for (int i = 0; i < p.Length; i++)
                for (int j = i + 1; j < p.Length; j++)
                {
                    double gap = Math.Sqrt((p[i].X - p[j].X) * (p[i].X - p[j].X) + (p[i].Y - p[j].Y) * (p[i].Y - p[j].Y)) - d[i, j];
                    sum += gap * gap / (d[i, j] * d[i, j]);
                }
            return sum;
        }
        int fell = 0;
        foreach (var (name, g) in Graphs())
        {
            var links = Structures.GraphEdges(g).Select(e => (e.From, e.To)).ToList();
            int n = g.Items.Count;
            var d = Structures.Hops(n, links);
            var start = Enumerable.Range(0, n).Select(_ => (Next() * 6 - 3, Next() * 6 - 3)).ToArray();
            var end = Structures.Stressed(n, d, start);
            double before = Stress(start, d), after = Stress(end, d);
            Assert.True(after <= before + 1e-9, $"{name}: stress {before:0.000} became {after:0.000}");
            if (after < before * 0.5) fell++;
            // It ends at a least: moving any one node a little, any way, gives no less stress.
            for (int i = 0; i < n; i++)
                for (int k = 0; k < 8; k++)
                {
                    var moved = end.ToArray();
                    moved[i] = (moved[i].X + 1e-3 * Math.Cos(k * Math.PI / 4), moved[i].Y + 1e-3 * Math.Sin(k * Math.PI / 4));
                    Assert.True(Stress(moved, d) >= after - 1e-5 * after - 1e-9, $"{name}: node {i} moved {k} lowers the stress from {after:0.000000}");
                }
        }
        Assert.True(fell > 20, $"stress fell by half from only {fell} starts");
    }

    /// <summary>Tags that touch another tag or a node, and edges that pass under a tag, with each tag at its share.</summary>
    private static (int Tags, int Nodes, int Under) Clashes(IReadOnlyList<EdgeCurve?> curves, IReadOnlyList<(double W, double H)?> tags,
        IReadOnlyList<(double X, double Y)> nodes, double radius, double[] place)
    {
        var boxes = Enumerable.Range(0, curves.Count).Select(k =>
        {
            if (curves[k] is not { } c || tags[k] is not { } t) return ((double L, double T, double R, double B)?)null;
            var (x, y) = c.At(place[k]);
            return (x - t.W / 2, y - t.H / 2, x + t.W / 2, y + t.H / 2);
        }).ToArray();
        int touching = 0, onNodes = 0, under = 0;
        for (int k = 0; k < boxes.Length; k++)
        {
            if (boxes[k] is not { } b) continue;
            for (int j = k + 1; j < boxes.Length; j++)
                if (boxes[j] is { } o && b.L < o.R && o.L < b.R && b.T < o.B && o.T < b.B) touching++;
            foreach (var (x, y) in nodes)
            {
                double nx = Math.Clamp(x, b.L, b.R) - x, ny = Math.Clamp(y, b.T, b.B) - y;
                if (nx * nx + ny * ny < radius * radius) onNodes++;
            }
            for (int j = 0; j < curves.Count; j++)
            {
                if (j == k || curves[j] is not { } c) continue;
                // Sampled finely: a point of another edge inside the tag.
                for (int i = 0; i <= 200; i++)
                {
                    var (x, y) = c.At(i / 200.0);
                    if (x > b.L && x < b.R && y > b.T && y < b.B) { under++; break; }
                }
            }
        }
        return (touching, onNodes, under);
    }

    [Fact]
    public void Weight_tags_move_along_their_edges_off_crossings_nodes_and_each_other()
    {
        const double Radius = 40;
        var square = Graph(4, new[] { (0, 1), (1, 2), (2, 3), (0, 3), (0, 2), (1, 3) });
        square.Positions = new() { ["A"] = new() { 0, 0 }, ["B"] = new() { 1, 0 }, ["C"] = new() { 1, 1 }, ["D"] = new() { 0, 1 } };
        int[] middle = new int[3], placed = new int[3];
        foreach (var (name, g) in Graphs().Append(("square with diagonals", square)))
        {
            var layout = Structures.GraphLayout(g);
            var at = layout.Select(q => (X: 120 + q.X * 1500, Y: 140 + q.Y * 760)).ToList();
            var edges = Structures.GraphEdges(g);
            var curves = edges.Select(e =>
            {
                var (a, b) = (at[e.From], at[e.To]);
                double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt(dx * dx + dy * dy);
                var (s, end) = ((a.X + dx / length * Radius, a.Y + dy / length * Radius), (b.X - dx / length * Radius, b.Y - dy / length * Radius));
                return (EdgeCurve?)new EdgeCurve(s.Item1, s.Item2, (s.Item1 + end.Item1) / 2, (s.Item2 + end.Item2) / 2, end.Item1, end.Item2);
            }).ToList();
            // Weights of one or two figures, in tags as the renderer draws them.
            var tags = edges.Select((_, k) => ((double W, double H)?)(18 + 13 * (k % 3 == 0 ? 1 : 2), 30)).ToList();
            var before = Clashes(curves, tags, at, Radius, Enumerable.Repeat(0.5, edges.Count).ToArray());
            var places = Structures.TagPlaces(curves, tags, at, Radius);
            var after = Clashes(curves, tags, at, Radius, places);
            Assert.All(places, u => Assert.InRange(u, 0.3, 0.7));
            Assert.Equal(places, Structures.TagPlaces(curves, tags, at, Radius));
            Assert.True(after.Tags == 0, $"{name}: {after.Tags} tags on each other");
            Assert.True(after.Nodes == 0, $"{name}: {after.Nodes} tags on nodes");
            Assert.True(after.Under <= before.Under, $"{name}: {before.Under} edges under tags became {after.Under}");
            if (name == "square with diagonals") Assert.True(before.Tags > 0, "the two diagonals' tags meet in the middle");
            middle[0] += before.Tags; middle[1] += before.Nodes; middle[2] += before.Under;
            placed[0] += after.Tags; placed[1] += after.Nodes; placed[2] += after.Under;
        }
        _output.WriteLine($"at the middle: {middle[0]} tags on tags, {middle[1]} on nodes, {middle[2]} edges under tags; " +
                          $"placed: {placed[0]}, {placed[1]}, {placed[2]}");
        Assert.True(placed[2] < middle[2], $"edges under tags: {middle[2]} at the middle, {placed[2]} placed");
    }
}
