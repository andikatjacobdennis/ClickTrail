using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>An edge of a graph: written "A-B", "A-B 4" (with its weight) or { "from": "A", "to": "B", "weight": 4 }.</summary>
[JsonConverter(typeof(GraphEdgeConverter))]
public sealed class GraphEdge
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    /// <summary>The edge's weight (a distance or a cost) as written; null for none.</summary>
    public string? Weight { get; set; }

    public override string ToString() => Weight is null ? $"{From}-{To}" : $"{From}-{To} {Weight}";
}

/// <summary>Reads an edge written as text ("A-B 4", "A->B", "A - B: 4") or as an object.</summary>
public sealed partial class GraphEdgeConverter : JsonConverter<GraphEdge>
{
    [GeneratedRegex(@"^\s*([A-Za-z0-9_]+)\s*(?:->|→|-|–)\s*([A-Za-z0-9_]+)\s*(?:(?::\s*|\s+)(-?\d+(?:\.\d+)?))?\s*$")]
    private static partial Regex Written();

    /// <summary>An edge read from its text, when it can be.</summary>
    public static bool TryParse(string? text, out GraphEdge edge)
    {
        edge = new GraphEdge();
        if (text is null || Written().Match(text) is not { Success: true } m) return false;
        edge.From = m.Groups[1].Value;
        edge.To = m.Groups[2].Value;
        edge.Weight = m.Groups[3].Success ? m.Groups[3].Value : null;
        return true;
    }

    public override GraphEdge? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            string text = reader.GetString() ?? "";
            if (TryParse(text, out var edge)) return edge;
            throw new JsonException($"The edge \"{text}\" could not be read: write it \"A-B\", or \"A-B 4\" with its weight.");
        }
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("An edge is written \"A-B\", \"A-B 4\" or { \"from\": \"A\", \"to\": \"B\", \"weight\": 4 }.");
        var one = new TextConverter();
        var e = new GraphEdge();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = (reader.GetString() ?? "").ToLowerInvariant();
            reader.Read();
            if (name is not ("from" or "to" or "weight")) { reader.Skip(); continue; }
            string? value = one.Read(ref reader, typeof(string), options);
            if (name == "from") e.From = value ?? "";
            else if (name == "to") e.To = value ?? "";
            else e.Weight = value;
        }
        return e;
    }

    public override void Write(Utf8JsonWriter writer, GraphEdge value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

/// <summary>Names and their values, each value written as text or a number ({ "B": 4, "C": "∞" }).</summary>
public sealed class TextMapConverter : JsonConverter<Dictionary<string, string>>
{
    private static readonly TextConverter One = new();

    public override Dictionary<string, string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Labels are written { \"B\": 4, \"C\": \"∞\" }.");
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString() ?? "";
            reader.Read();
            map[name] = One.Read(ref reader, typeof(string), options) ?? "";
        }
        return map;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, string> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (k, v) in value) writer.WriteString(k, v);
        writer.WriteEndObject();
    }
}

/// <summary>
/// Graphs: nodes and edges, directed or not, with weights; laid out evenly or placed; walked step by step by hand, or by
/// themselves (breadth-first, depth-first, shortest paths, a spanning tree) with the queue, stack or list beside them.
/// </summary>
public static partial class Structures
{
    public const int MostNodes = 12, MostEdges = 24, LongestNode = 6, MostWaiting = 12;
    /// <summary>Seconds for each step of a graph that solves by itself: each comes with working to read.</summary>
    public const double GraphSeconds = 1.4;

    /// <summary>Whether a problem is solved on a graph.</summary>
    public static bool IsGraphSolve(SolveKind k) => k is SolveKind.Bfs or SolveKind.Dfs or SolveKind.Dijkstra or SolveKind.Prim;

    /// <summary>A graph's edges by the places of their nodes in the items (-1 for a name that is not a node), with their weights.</summary>
    public static IReadOnlyList<(int From, int To, string? Weight)> GraphEdges(Structure s) =>
        (s.Edges ?? new()).Select(e => (s.Items.IndexOf(e.From), s.Items.IndexOf(e.To), e.Weight)).ToList();

    private static double WeightOf(string? weight) => weight is not null && Number(weight, out double w) ? w : 1;

    private static string Amount(double d) => double.IsPositiveInfinity(d) ? "∞" : d.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Each node's edges, to the node at their other end, in the order of that node's name.</summary>
    private static List<(int Edge, int Other, double Weight)>[] Neighbours(Structure s)
    {
        var edges = GraphEdges(s);
        var next = Enumerable.Range(0, s.Items.Count).Select(_ => new List<(int, int, double)>()).ToArray();
        for (int k = 0; k < edges.Count; k++)
        {
            var (a, b, weight) = edges[k];
            if (a < 0 || b < 0 || a == b) continue;
            next[a].Add((k, b, WeightOf(weight)));
            if (!s.Directed) next[b].Add((k, a, WeightOf(weight)));
        }
        foreach (var list in next) list.Sort((x, y) => Order(s.Items[x.Item2], s.Items[y.Item2]) is var c && c != 0 ? c : x.Item1.CompareTo(y.Item1));
        return next;
    }

    /// <summary>The edge an edge's text names ("A-B"; either way round when edges go both ways), or -1.</summary>
    private static int EdgeNamed(Structure s, string text)
    {
        if (!GraphEdgeConverter.TryParse(text, out var written)) return -1;
        int a = s.Items.IndexOf(written.From), b = s.Items.IndexOf(written.To);
        var edges = GraphEdges(s);
        for (int k = 0; k < edges.Count; k++)
            if ((edges[k].From == a && edges[k].To == b) || (!s.Directed && edges[k].From == b && edges[k].To == a)) return k;
        return -1;
    }

    private static void GraphProblems(Structure s, string at, List<string> problems)
    {
        if (s.Type != StructureKind.Graph)
        {
            if (s.Edges is not null || s.Directed || s.Positions is not null) problems.Add($"{at}: \"edges\", \"directed\" and \"positions\" are for graphs (\"type\": \"graph\").");
            if (s.From is not null || s.To is not null) problems.Add($"{at}: \"from\" and \"to\" are for a graph that solves by itself.");
            if (s.Solve is { } k && IsGraphSolve(k)) problems.Add($"{at}: \"{k.ToString().ToLowerInvariant()}\" is for graphs (\"type\": \"graph\").");
            return;
        }
        var names = s.Items;
        if (names.Count < 2) problems.Add($"{at}: a graph needs two nodes or more in \"items\".");
        if (names.Count > MostNodes) problems.Add($"{at}: a graph shows up to {MostNodes} nodes, so that they can be read.");
        foreach (var v in names.Where(v => v.Length is 0 or > LongestNode || !v.All(ch => char.IsLetterOrDigit(ch) || ch == '_')).Take(1))
            problems.Add($"{at}: \"{v}\" is not a node's name: use letters and digits, up to {LongestNode} characters.");
        foreach (var twice in names.GroupBy(v => v, StringComparer.Ordinal).Where(g => g.Count() > 1).Take(1))
            problems.Add($"{at}: the node \"{twice.Key}\" is in \"items\" twice.");

        var edges = s.Edges ?? new();
        if (edges.Count == 0) problems.Add($"{at}: a graph needs \"edges\", such as \"A-B\" or \"A-B 4\" with a weight.");
        if (edges.Count > MostEdges) problems.Add($"{at}: a graph shows up to {MostEdges} edges.");
        var pairs = new HashSet<(string, string)>();
        foreach (var e in edges)
        {
            foreach (var end in new[] { e.From, e.To }.Where(x => !names.Contains(x)).Take(1))
                problems.Add($"{at}: the edge \"{e}\" names \"{end}\", which is not a node: the nodes are the items.");
            if (e.From == e.To) problems.Add($"{at}: the edge \"{e}\" joins a node to itself.");
            var key = s.Directed || string.CompareOrdinal(e.From, e.To) < 0 ? (e.From, e.To) : (e.To, e.From);
            if (!pairs.Add(key)) problems.Add($"{at}: the edge \"{e.From}-{e.To}\" is there twice.");
            if (e.Weight is { } w && (w.Length > LongestNode || !Number(w, out _))) problems.Add($"{at}: the weight of \"{e}\" is a number of up to {LongestNode} characters.");
        }
        int weighed = edges.Count(e => e.Weight is not null);
        if (weighed > 0 && weighed < edges.Count) problems.Add($"{at}: give every edge a weight (\"A-B 4\"), or none.");

        if (s.Positions is { } places)
        {
            if (names.Any(v => !places.ContainsKey(v)) || places.Keys.Any(k => !names.Contains(k)))
                problems.Add($"{at}: \"positions\" places every node, by its name, or none.");
            if (places.Values.Any(p => p is not { Count: 2 } || p.Any(x => !(x >= 0 && x <= 1))))
                problems.Add($"{at}: each position is [x, y], each from 0 to 1 (0, 0 is the top left).");
        }

        if (s.Solve is { } solve)
        {
            string name = solve.ToString().ToLowerInvariant();
            if (!IsGraphSolve(solve)) problems.Add($"{at}: a graph solves \"bfs\", \"dfs\", \"dijkstra\" or \"prim\"; \"{name}\" is for tables and call trees.");
            else if (s.Steps.Count > 0) problems.Add($"{at}: a graph that solves by itself takes no \"steps\".");
            else
            {
                if (solve is SolveKind.Dijkstra or SolveKind.Prim && (weighed < edges.Count || edges.Count == 0))
                    problems.Add($"{at}: \"{name}\" needs a weight on every edge, such as \"A-B 4\".");
                if (solve == SolveKind.Dijkstra && edges.Any(e => e.Weight is { } w && Number(w, out double x) && x < 0))
                    problems.Add($"{at}: \"dijkstra\" needs weights of 0 or more.");
                if (solve == SolveKind.Prim && s.Directed)
                    problems.Add($"{at}: \"prim\" builds a spanning tree of a graph whose edges go both ways: leave out \"directed\".");
                if (s.To is not null && solve is not (SolveKind.Bfs or SolveKind.Dijkstra))
                    problems.Add($"{at}: \"to\" is for \"bfs\" and \"dijkstra\": the node to find the way to.");
            }
            foreach (var (field, node) in new[] { ("from", s.From), ("to", s.To) })
                if (node is not null && !names.Contains(node)) problems.Add($"{at}: \"{field}\" names \"{node}\", which is not a node.");
            if (s.From is not null && s.From == s.To) problems.Add($"{at}: \"from\" and \"to\" name the same node.");
        }
        else if (s.From is not null || s.To is not null) problems.Add($"{at}: \"from\" and \"to\" are for a graph that solves by itself.");
    }

    /// <summary>A graph before the scene starts: for shortest paths, the start at 0 and every other node at ∞.</summary>
    private static void StartGraph(Structure s, Work w)
    {
        if (s.Solve != SolveKind.Dijkstra) return;
        int start = Math.Max(0, s.From is null ? 0 : s.Items.IndexOf(s.From));
        for (int i = 0; i < w.Items.Count; i++) w.Labels[w.Items[i].Id] = i == start ? "0" : "∞";
    }

    // ------------------------------------------------------------------ solving

    /// <summary>The steps of a graph that solves by itself, each with its working.</summary>
    private static List<StructureStep> GraphSolved(Structure s)
    {
        var steps = new List<StructureStep>();
        int n = s.Items.Count;
        if (n == 0) return steps;
        var edges = GraphEdges(s);
        var next = Neighbours(s);
        int start = Math.Max(0, s.From is null ? 0 : s.Items.IndexOf(s.From));
        int goal = s.To is null ? -1 : s.Items.IndexOf(s.To);
        string Name(int i) => s.Items[i];
        string Written(int e) => $"{Name(edges[e].From)}-{Name(edges[e].To)}";
        string Shown(int e) => $"{Name(edges[e].From)}{(s.Directed ? "→" : "–")}{Name(edges[e].To)}";
        string Count(int k, string one) => k == 1 ? $"1 {one}" : $"{k.ToString(CultureInfo.InvariantCulture)} {one}s";
        string Names(IEnumerable<int> nodes) => string.Join(", ", nodes.Select(Name));
        List<(string, string)> Nodes(IEnumerable<int> nodes) => nodes.Select(i => (Name(i), Name(i))).ToList();
        // The way to a node, following each node's way in back to the start.
        List<int> Way(int[] from, int to)
        {
            var way = new List<int>();
            for (int at = to; at >= 0 && way.Count <= n; at = from[at]) way.Insert(0, at);
            return way;
        }

        switch (s.Solve)
        {
            case SolveKind.Bfs:
            {
                var seen = new bool[n];
                var level = new int[n];
                var cameFrom = Enumerable.Repeat(-1, n).ToArray();
                var inEdge = Enumerable.Repeat(-1, n).ToArray();
                var queue = new List<int> { start };
                var order = new List<int>();
                seen[start] = true;
                steps.Add(new StructureStep { Labels = new() { [Name(start)] = "0" }, Waiting = Nodes(queue), Detail = $"start at {Name(start)}: it goes in the queue" });
                while (queue.Count > 0)
                {
                    int u = queue[0];
                    queue.RemoveAt(0);
                    order.Add(u);
                    steps.Add(new StructureStep { Visit = Name(u), Waiting = Nodes(queue), Detail = $"take {Name(u)} from the front of the queue: visit it" });
                    foreach (var (e, v, _) in next[u])
                    {
                        if (e == inEdge[u]) continue;   // the edge it was found by
                        if (seen[v])
                        {
                            steps.Add(new StructureStep { Look = Written(e), Detail = $"{Name(v)} is seen already: leave it" });
                            continue;
                        }
                        seen[v] = true;
                        level[v] = level[u] + 1;
                        cameFrom[v] = u;
                        inEdge[v] = e;
                        queue.Add(v);
                        steps.Add(new StructureStep
                        {
                            Look = Written(e), Take = Written(e), Labels = new() { [Name(v)] = level[v].ToString(CultureInfo.InvariantCulture) }, Waiting = Nodes(queue),
                            Detail = $"{Name(v)} is new: it joins the back of the queue, {Count(level[v], "edge")} from {Name(start)}",
                        });
                    }
                }
                var missed = Enumerable.Range(0, n).Where(i => !seen[i]).ToList();
                if (goal >= 0 && seen[goal])
                {
                    var way = Way(cameFrom, goal);
                    steps.Add(new StructureStep { Path = way.Select(Name).ToList(), Detail = $"the fewest edges from {Name(start)} to {Name(goal)}: {string.Join(" → ", way.Select(Name))}, {Count(way.Count - 1, "edge")}" });
                }
                else if (goal >= 0) steps.Add(new StructureStep { Detail = $"{Name(goal)} cannot be reached from {Name(start)}" });
                else steps.Add(new StructureStep { Detail = $"visited in order: {Names(order)}" + (missed.Count > 0 ? $"; {Names(missed)} cannot be reached" : "") });
                break;
            }
            case SolveKind.Dfs:
            {
                var visited = new bool[n];
                var path = new List<int>();
                var order = new List<int>();
                void Go(int u, int cameBy)
                {
                    visited[u] = true;
                    path.Add(u);
                    order.Add(u);
                    foreach (var (e, v, _) in next[u])
                    {
                        if (e == cameBy) continue;
                        if (visited[v])
                        {
                            steps.Add(new StructureStep { Look = Written(e), Detail = $"{Name(v)} is visited already" });
                            continue;
                        }
                        steps.Add(new StructureStep { Look = Written(e), Take = Written(e), Visit = Name(v), Waiting = Nodes(path.Append(v)), Detail = $"{Name(v)} is not visited yet: go to it" });
                        Go(v, e);
                        steps.Add(new StructureStep { Visit = Name(u), Waiting = Nodes(path), Detail = $"{Name(v)} has nothing new left: back to {Name(u)}" });
                    }
                    path.RemoveAt(path.Count - 1);
                }
                steps.Add(new StructureStep { Visit = Name(start), Waiting = Nodes(new[] { start }), Detail = $"start at {Name(start)}: visit it" });
                Go(start, -1);
                var missed = Enumerable.Range(0, n).Where(i => !visited[i]).ToList();
                steps.Add(new StructureStep { Waiting = new(), Detail = $"visited in order: {Names(order)}" + (missed.Count > 0 ? $"; {Names(missed)} cannot be reached" : "") });
                break;
            }
            case SolveKind.Dijkstra:
            {
                var distance = Enumerable.Repeat(double.PositiveInfinity, n).ToArray();
                var done = new bool[n];
                var cameFrom = Enumerable.Repeat(-1, n).ToArray();
                var inEdge = Enumerable.Repeat(-1, n).ToArray();
                distance[start] = 0;
                // The nodes not yet visited that can be reached so far, nearest first.
                List<(string, string)> Nearest() => Enumerable.Range(0, n).Where(i => !done[i] && !double.IsPositiveInfinity(distance[i]))
                    .OrderBy(i => distance[i]).ThenBy(i => i).Select(i => (Name(i), $"{Name(i)}  {Amount(distance[i])}")).ToList();
                steps.Add(new StructureStep { Waiting = Nearest(), Detail = $"{Name(start)} is 0 from itself; every other node starts at ∞" });
                while (true)
                {
                    int u = -1;
                    for (int i = 0; i < n; i++)
                        if (!done[i] && !double.IsPositiveInfinity(distance[i]) && (u < 0 || distance[i] < distance[u])) u = i;
                    if (u < 0) break;
                    done[u] = true;
                    steps.Add(new StructureStep { Visit = Name(u), Waiting = Nearest(), Detail = $"{Name(u)} is the nearest not yet visited ({Amount(distance[u])}): visit it" });
                    foreach (var (e, v, weight) in next[u])
                    {
                        if (done[v]) continue;
                        double through = distance[u] + weight;
                        string sum = $"through {Name(u)}: {Amount(distance[u])} + {Amount(weight)} = {Amount(through)}";
                        if (through < distance[v])
                        {
                            string was = Amount(distance[v]);
                            int dropped = inEdge[v];
                            distance[v] = through;
                            cameFrom[v] = u;
                            inEdge[v] = e;
                            steps.Add(new StructureStep
                            {
                                Look = Written(e), Take = Written(e), Drop = dropped >= 0 ? Written(dropped) : null,
                                Labels = new() { [Name(v)] = Amount(through) }, Waiting = Nearest(),
                                Detail = $"{sum}, less than {was}: {Name(v)} is now {Amount(through)} away",
                            });
                        }
                        else steps.Add(new StructureStep { Look = Written(e), Detail = $"{sum}, not less than {Amount(distance[v])}: {Name(v)} stays at {Amount(distance[v])}" });
                    }
                }
                if (goal >= 0 && done[goal])
                {
                    var way = Way(cameFrom, goal);
                    steps.Add(new StructureStep { Path = way.Select(Name).ToList(), Detail = $"the shortest way from {Name(start)} to {Name(goal)}: {string.Join(" → ", way.Select(Name))}, {Amount(distance[goal])} in all" });
                }
                else if (goal >= 0) steps.Add(new StructureStep { Detail = $"{Name(goal)} cannot be reached from {Name(start)}" });
                else steps.Add(new StructureStep
                {
                    Detail = $"the shortest distances from {Name(start)}: " + string.Join(", ", Enumerable.Range(0, n).Where(i => i != start).Select(i => $"{Name(i)} {Amount(distance[i])}")),
                });
                break;
            }
            case SolveKind.Prim:
            {
                var inTree = new bool[n];
                inTree[start] = true;
                double total = 0;
                int taken = 0;
                // The edges from the tree to a node not in it yet, cheapest first.
                List<int> Out() => Enumerable.Range(0, edges.Count)
                    .Where(e => edges[e].From >= 0 && edges[e].To >= 0 && inTree[edges[e].From] != inTree[edges[e].To])
                    .OrderBy(e => WeightOf(edges[e].Weight)).ThenBy(e => e).ToList();
                List<(string, string)> Listed() => Out().Select(e => ($"edge {e}", $"{Shown(e)}  {Amount(WeightOf(edges[e].Weight))}")).ToList();
                steps.Add(new StructureStep { Visit = Name(start), Waiting = Listed(), Detail = $"start the tree at {Name(start)}: its edges join the list" });
                while (Out() is { Count: > 0 } cut)
                {
                    int e = cut[0];
                    int v = inTree[edges[e].From] ? edges[e].To : edges[e].From;
                    double weight = WeightOf(edges[e].Weight);
                    inTree[v] = true;
                    total += weight;
                    taken++;
                    steps.Add(new StructureStep
                    {
                        Look = Written(e), Take = Written(e), Visit = Name(v), Waiting = Listed(),
                        Detail = $"the cheapest edge out of the tree is {Shown(e)} ({Amount(weight)}): add it, and {Name(v)}",
                    });
                }
                var missed = Enumerable.Range(0, n).Where(i => !inTree[i]).ToList();
                steps.Add(new StructureStep
                {
                    Detail = missed.Count == 0 ? $"the spanning tree: {Count(taken, "edge")}, {Amount(total)} in all"
                        : $"the tree reaches {n - missed.Count} of {n} nodes, {Amount(total)} in all; {Names(missed)} cannot be reached",
                });
                break;
            }
        }
        return steps;
    }

    // ------------------------------------------------------------------ one step

    private static void GraphStep(Structure s, Work w, StructureStep step, StructureState before,
        List<(StructureAction, StructureState, StructureState, IReadOnlyList<int>)> moves, Action<string> problem)
    {
        var named = new List<string>();
        void Name(bool set, string name) { if (set) named.Add(name); }
        Name(step.Compare is not null, "compare"); Name(step.Swap is not null, "swap"); Name(step.Pointers is not null, "pointers");
        Name(step.Done is not null, "done"); Name(step.Set is not null, "set"); Name(step.Insert is not null, "insert");
        Name(step.Delete is not null, "delete"); Name(step.Reverse, "reverse"); Name(step.Add is not null, "add");
        Name(step.Find is not null, "find"); Name(step.Remove is not null, "remove"); Name(step.Build, "build");
        Name(step.RotateLeft is not null, "rotateLeft"); Name(step.RotateRight is not null, "rotateRight"); Name(step.Fill is not null, "fill");
        Name(step.Call is not null, "call"); Name(step.Return is not null, "return"); Name(step.Light is not null, "light");
        Name(step.Put is not null, "put"); Name(step.Get is not null, "get");
        foreach (var n in named.Take(1))
            problem($"\"{n}\" is not for a graph: its steps are \"visit\", \"look\", \"take\", \"labels\", \"path\", \"push\", \"pop\", \"enqueue\", \"dequeue\" and \"note\".");

        var edges = GraphEdges(s);
        string Nodes() => string.Join(", ", s.Items);
        int Node(string name, string field)
        {
            int i = s.Items.IndexOf(name);
            if (i < 0) problem($"\"{field}\" names \"{name}\", but the nodes are {Nodes()}.");
            return i;
        }
        int Edge(string text, string field)
        {
            if (!GraphEdgeConverter.TryParse(text, out _)) { problem($"\"{field}\" is an edge, written \"A-B\": \"{text}\" could not be read."); return -1; }
            int e = EdgeNamed(s, text);
            if (e < 0) problem($"\"{field}\" names the edge {text}, but there is no such edge.");
            return e;
        }

        w.Tried.Clear();
        var ids = new List<int>();
        if (step.Visit is { } visit && Node(visit, "visit") is var v && v >= 0)
        {
            w.Head = v;
            w.Done.Add(v);
            ids.Add(v);
        }
        if (step.Look is { } look && Edge(look, "look") is var looked && looked >= 0)
        {
            w.Tried.Add(looked);
            ids.Add(edges[looked].From);
            ids.Add(edges[looked].To);
        }
        if (step.Take is { } take && Edge(take, "take") is var taken && taken >= 0) w.Taken.Add(taken);
        if (step.Drop is { } drop && EdgeNamed(s, drop) is var dropped && dropped >= 0) w.Taken.Remove(dropped);
        foreach (var (node, label) in step.Labels ?? new())
        {
            int i = Node(node, "labels");
            if (i < 0) continue;
            if (label.Length > LongestNode) { problem($"the label \"{label}\" is too long (up to {LongestNode} characters)."); continue; }
            if (label.Length == 0) w.Labels.Remove(i);
            else w.Labels[i] = label;
        }
        if (step.Path is { } path)
        {
            if (path.Count < 2) problem("\"path\" names two nodes or more, in order.");
            var route = new HashSet<int>();
            for (int k = 0; k + 1 < path.Count; k++)
            {
                int a = Node(path[k], "path"), b = Node(path[k + 1], "path");
                if (a < 0 || b < 0) break;
                int e = EdgeNamed(s, $"{path[k]}-{path[k + 1]}");
                if (e < 0) { problem($"\"path\" goes from {path[k]} to {path[k + 1]}, but no edge joins them{(s.Directed ? " that way" : "")}."); break; }
                route.Add(e);
            }
            w.Route = route;
        }

        // The list beside the graph: a stack or a queue, kept as it was put in.
        int changes = new[] { step.Push is not null, step.Pop, step.Enqueue is not null, step.Dequeue }.Count(x => x);
        if (changes > 1) problem("one change to the list beside the graph at a time: \"push\", \"pop\", \"enqueue\" or \"dequeue\".");
        bool stack = step.Push is not null || step.Pop, queue = step.Enqueue is not null || step.Dequeue;
        if (stack && w.WaitingKind == 2 || queue && w.WaitingKind == 1)
            problem("the list beside a graph is a stack (\"push\", \"pop\") or a queue (\"enqueue\", \"dequeue\"), not both.");
        if (stack) w.WaitingKind = 1;
        if (queue) w.WaitingKind = 2;
        if ((step.Push ?? step.Enqueue) is { } joining)
        {
            if (joining.Length > LongestValue) problem($"\"{joining}\" is too long (up to {LongestValue} characters).");
            else if (w.Waiting.Count >= MostWaiting) problem($"the list beside the graph holds up to {MostWaiting} entries.");
            else w.Waiting.Add(new StructureItem(w.NextId++, joining));
        }
        if (step.Pop || step.Dequeue)
        {
            if (w.Waiting.Count == 0) problem(step.Pop ? "\"pop\" with nothing on the stack." : "\"dequeue\" with nothing in the queue.");
            else w.Waiting.RemoveAt(step.Pop ? w.Waiting.Count - 1 : 0);
        }
        if (step.Waiting is { } list)
            w.Waiting = list.Select(x =>
            {
                if (!w.WaitingIds.TryGetValue(x.Key, out int id)) w.WaitingIds[x.Key] = id = w.NextId++;
                return new StructureItem(id, x.Text);
            }).ToList();

        foreach (int i in step.Mark ?? new())
            if (i >= 0 && i < w.Items.Count) w.Lit.Add(w.Items[i].Id);
            else problem($"\"mark\" names place {i}, but the nodes are at places 0 to {w.Items.Count - 1}.");

        bool any = step.Visit is not null || step.Look is not null || step.Take is not null || step.Labels is not null || step.Path is not null || changes > 0
            || step.Mark is not null || step.Note is not null || step.Detail is not null || step.Waiting is not null;
        if (!any && named.Count == 0)
            problem("it does nothing: give it \"visit\", \"look\", \"take\", \"labels\", \"path\", a change to the list beside it, or a note.");

        var action = step.Visit is not null ? StructureAction.Visit
            : step.Look is not null ? StructureAction.Look
            : step.Push is not null ? StructureAction.Push
            : step.Pop ? StructureAction.Pop
            : step.Enqueue is not null ? StructureAction.Enqueue
            : step.Dequeue ? StructureAction.Dequeue
            : StructureAction.Show;
        moves.Add((action, before, w.Snap(), ids));
    }

    // ------------------------------------------------------------------ layout

    /// <summary>
    /// Where each node goes, as shares of the space from 0 to 1: as placed, or laid out evenly, edges kept apart. Spring
    /// layouts and layouts of least stress (<see cref="Stressed"/>) are made from several starts; each is tried as it is
    /// and with nodes moved to take crossings away (<see cref="Untangled"/>). The one drawn at the least cost wins: 10
    /// for a crossing, 15 for an edge passing close to a node, 5 for two edges at a node less than 20° apart, less the
    /// distance between the nearest two nodes. The start of a walk is put on the left.
    /// </summary>
    public static IReadOnlyList<(double X, double Y)> GraphLayout(Structure s)
    {
        int n = s.Items.Count;
        if (n == 0) return Array.Empty<(double, double)>();
        if (s.Positions is { } given && s.Items.All(v => given.TryGetValue(v, out var p) && p.Count == 2))
            return s.Items.Select(v => (Math.Clamp(given[v][0], 0, 1), Math.Clamp(given[v][1], 0, 1))).ToList();
        if (n == 1) return new[] { (0.5, 0.5) };
        var links = GraphEdges(s).Where(l => l.From >= 0 && l.To >= 0 && l.From != l.To).Select(l => (l.From, l.To)).Distinct().ToList();
        int start = Math.Max(0, s.From is null ? 0 : s.Items.IndexOf(s.From));

        // Starting orders around an ellipse: as listed, breadth-first and depth-first from the start.
        var next = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        foreach (var (a, b) in links) { next[a].Add(b); next[b].Add(a); }
        foreach (var list in next) list.Sort();
        List<int> Walk(bool wide)
        {
            var order = new List<int>();
            var seen = new bool[n];
            foreach (int first in Enumerable.Range(0, n).Prepend(start))
            {
                if (seen[first]) continue;
                var line = new LinkedList<int>();
                line.AddLast(first);
                seen[first] = true;
                while (line.Count > 0)
                {
                    int u = wide ? line.First!.Value : line.Last!.Value;
                    if (wide) line.RemoveFirst(); else line.RemoveLast();
                    order.Add(u);
                    foreach (int v in wide ? next[u] : Enumerable.Reverse(next[u]))
                        if (!seen[v]) { seen[v] = true; line.AddLast(v); }
                }
            }
            return order;
        }
        var orders = new List<List<int>> { Enumerable.Range(0, n).ToList(), Walk(true), Walk(false) };

        // Each order starts a spring layout and, around the same ring, a layout of least stress; classical scaling starts
        // one more. Each is scored as it will be drawn, stretched to fill the space.
        var hops = Hops(n, links);
        var candidates = orders.Select(order => Spring(n, links, order)).ToList();
        foreach (var order in orders)
        {
            var ring = new (double X, double Y)[n];
            for (int j = 0; j < order.Count; j++) ring[order[j]] = (Math.Cos(Math.PI + 2 * Math.PI * j / order.Count), Math.Sin(Math.PI + 2 * Math.PI * j / order.Count));
            candidates.Add(Upright(Stressed(n, hops, ring)));
        }
        candidates.Add(Upright(Stressed(n, hops, Classical(n, hops))));
        (double X, double Y)[]? best = null;
        double bestScore = double.MaxValue;
        // Each is scored as drawn, and again after nodes are moved to take crossings away.
        foreach (var drawn in candidates.Select(Fitted))
            foreach (var p in new[] { drawn, Fitted(Untangled(drawn, links, hops)) })
            {
                double score = Crossings(p, links) * 10 + NearMisses(p, links) * 15 + Narrow(p, links) * NarrowCost - Spread(p);
                if (score < bestScore - 1e-9) { bestScore = score; best = p; }
            }
        var at = best!;
        // The start on the left, so that a walk reads from left to right.
        double middle = at.Average(q => q.X);
        if (at[start].X > middle + 1e-9) for (int i = 0; i < n; i++) at[i].X = -at[i].X;
        double minX = at.Min(q => q.X), maxX = at.Max(q => q.X), minY = at.Min(q => q.Y), maxY = at.Max(q => q.Y);
        double Share(double v, double lo, double hi) => hi - lo < 1e-6 ? 0.5 : (v - lo) / (hi - lo);
        return at.Select(q => (Share(q.X, minX, maxX), Share(q.Y, minY, maxY))).ToList();
    }

    /// <summary>A spring layout in a space 1.6 wide and 1 high: nodes push each other apart, edges pull their ends together.</summary>
    private static (double X, double Y)[] Spring(int n, List<(int A, int B)> links, List<int> order)
    {
        const double W = 1.6, H = 1.0;
        double k = 0.8 * Math.Sqrt(W * H / n);
        var p = new (double X, double Y)[n];
        for (int j = 0; j < order.Count; j++)
        {
            double angle = Math.PI + 2 * Math.PI * j / order.Count;
            p[order[j]] = (0.7 * Math.Cos(angle), 0.42 * Math.Sin(angle));
        }
        var move = new (double X, double Y)[n];
        const int Rounds = 320;
        for (int round = 0; round < Rounds; round++)
        {
            double heat = 0.1 * (1 - (double)round / Rounds) + 0.002;
            Array.Clear(move);
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    double dx = p[i].X - p[j].X, dy = p[i].Y - p[j].Y, d = Math.Max(0.01, Math.Sqrt(dx * dx + dy * dy)), f = k * k / d / d;
                    move[i].X += dx * f; move[i].Y += dy * f;
                    move[j].X -= dx * f; move[j].Y -= dy * f;
                }
            foreach (var (a, b) in links)
            {
                double dx = p[a].X - p[b].X, dy = p[a].Y - p[b].Y, d = Math.Max(0.01, Math.Sqrt(dx * dx + dy * dy)), f = d / k;
                move[a].X -= dx * f; move[a].Y -= dy * f;
                move[b].X += dx * f; move[b].Y += dy * f;
            }
            for (int i = 0; i < n; i++)
            {
                double length = Math.Sqrt(move[i].X * move[i].X + move[i].Y * move[i].Y);
                if (length < 1e-12) continue;
                double step = Math.Min(length, heat) / length;
                p[i].X = Math.Clamp(p[i].X + move[i].X * step, -W / 2, W / 2);
                p[i].Y = Math.Clamp(p[i].Y + move[i].Y * step, -H / 2, H / 2);
            }
        }
        return p;
    }

    /// <summary>How many pairs of edges cross (edges that share a node do not count).</summary>
    private static int Crossings((double X, double Y)[] p, List<(int A, int B)> links)
    {
        static double Side((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        int count = 0;
        for (int i = 0; i < links.Count; i++)
            for (int j = i + 1; j < links.Count; j++)
            {
                var (a, b) = links[i];
                var (c, d) = links[j];
                if (a == c || a == d || b == c || b == d) continue;
                if (Side(p[a], p[b], p[c]) * Side(p[a], p[b], p[d]) < 0 && Side(p[c], p[d], p[a]) * Side(p[c], p[d], p[b]) < 0) count++;
            }
        return count;
    }

    /// <summary>How many nodes lie close to an edge they are not on, so that the edge seems to pass through them.</summary>
    private static int NearMisses((double X, double Y)[] p, List<(int A, int B)> links)
    {
        int count = 0;
        for (int i = 0; i < p.Length; i++)
            foreach (var (a, b) in links)
            {
                if (i == a || i == b) continue;
                double ex = p[b].X - p[a].X, ey = p[b].Y - p[a].Y, length = ex * ex + ey * ey;
                if (length < 1e-12) continue;
                double t = Math.Clamp(((p[i].X - p[a].X) * ex + (p[i].Y - p[a].Y) * ey) / length, 0, 1);
                double dx = p[a].X + t * ex - p[i].X, dy = p[a].Y + t * ey - p[i].Y;
                if (dx * dx + dy * dy < Close * Close) count++;
            }
        return count;
    }

    /// <summary>The nearest two nodes come.</summary>
    private static double Spread((double X, double Y)[] p)
    {
        double least = double.MaxValue;
        for (int i = 0; i < p.Length; i++)
            for (int j = i + 1; j < p.Length; j++)
                least = Math.Min(least, Math.Sqrt((p[i].X - p[j].X) * (p[i].X - p[j].X) + (p[i].Y - p[j].Y) * (p[i].Y - p[j].Y)));
        return least == double.MaxValue ? 0 : least;
    }
}
