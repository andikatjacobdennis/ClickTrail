namespace ClickTrail.Core.Video;

/// <summary>Diagram parts that the UML rules add on their own.</summary>
public static partial class Diagrams
{
    /// <summary>The start of the id of a merge added in front of an action.</summary>
    public const string MergePrefix = "\u0001merge ";

    /// <summary>Whether a box is a merge added in front of an action (a small diamond with no name).</summary>
    public static bool IsMerge(DiagramNode n) => n.Id.StartsWith(MergePrefix, StringComparison.Ordinal);

    /// <summary>
    /// In an activity (a flow), two or more lines into one action would mean it waits for all of them (UML reads that
    /// as a join), so they meet first in a merge: a small diamond in front of the action, in its lane. The lines keep
    /// their index and their time; the merge and its line on to the action are added at the end, drawn with the first
    /// line into the merge, so that the rest of the diagram is drawn as before.
    /// </summary>
    /// <param name="edgeTimes">When each line is drawn, if known; otherwise each line's own "appear".</param>
    /// <param name="pen">Whether the pen draws the diagram (then the line on starts once the first line in is drawn).</param>
    public static (List<DiagramNode> Nodes, List<DiagramEdge> Edges) WithMerges(Scene s, List<DiagramNode> nodes, List<DiagramEdge> edges,
        IReadOnlyList<double>? edgeTimes, bool pen)
    {
        if (s.Diagram?.Type != DiagramType.Flow) return (nodes, edges);
        var byId = new Dictionary<string, DiagramNode>(StringComparer.Ordinal);
        foreach (var n in nodes) byId.TryAdd(n.Id, n);
        var into = Enumerable.Range(0, edges.Count)
            .Where(k => edges[k].From != edges[k].To && byId.ContainsKey(edges[k].From) && byId.TryGetValue(edges[k].To, out var t) && t.Kind == NodeKind.Box)
            .GroupBy(k => edges[k].To, StringComparer.Ordinal)
            .Where(g => g.Count() >= 2)
            .ToList();
        if (into.Count == 0) return (nodes, edges);
        var outNodes = new List<DiagramNode>(nodes);
        var outEdges = new List<DiagramEdge>(edges);
        double TimeOf(int k) => edgeTimes is { } t && k < t.Count ? t[k] : edges[k].Appear;
        foreach (var g in into)
        {
            var action = byId[g.Key];
            var merge = new DiagramNode
            {
                Id = MergePrefix + action.Id, Title = "", Kind = NodeKind.Decision, Lane = action.Lane, Zone = action.Zone,
                Appear = g.Min(TimeOf),
            };
            outNodes.Add(merge);
            foreach (int k in g)
            {
                var e = edges[k];
                outEdges[k] = new DiagramEdge
                {
                    From = e.From, To = merge.Id, Style = e.Style, Label = e.Label, FromMultiplicity = e.FromMultiplicity,
                    Appear = e.Appear, At = e.At,
                };
            }
            outEdges.Add(new DiagramEdge { From = merge.Id, To = action.Id, Appear = merge.Appear + (pen ? ArrowSeconds : 0) });
        }
        return (outNodes, outEdges);
    }
}
