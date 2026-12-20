using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>Database tables and how they relate (crow's feet), architecture icons, and data on the move along the arrows.</summary>
public static partial class Diagrams
{
    /// <summary>How long a dot of data takes along its arrow, and the pause before the next.</summary>
    public const double MoveSeconds = 0.9, MoveGap = 0.2;

    /// <summary>The line pictures a box can carry above its name (architecture diagrams).</summary>
    public static readonly IReadOnlyList<string> Icons = new[]
    {
        "user", "browser", "phone", "server", "service", "function", "database", "queue", "cache", "storage", "cloud", "balancer", "gateway",
    };

    /// <summary>
    /// One relationship between tables: "Customer ||--o{ Order: places". At each end: || exactly one, |o (or o|) zero or
    /// one, }o (or o{) zero or many, }| (or |{) one or many; -- for a line, .. for a dashed one.
    /// </summary>
    [GeneratedRegex(@"^(?<a>" + Name + @")\s*(?<l>\|\||\|o|\}o|\}\|)(?<mid>--|\.\.)(?<r>\|\||o\||o\{|\|\{)\s*(?<b>" + Name + @")\s*(?::\s*(?<label>.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Relation();

    [GeneratedRegex(@"^table\s+(?<a>" + Name + @")(?:\s+as\s+(?<title>.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex TableLine();

    [GeneratedRegex(@"^(?<a>" + Words + @")\s*->\s*(?<b>" + Words + @")\s*(?::\s*(?<label>.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex MoveLine();

    /// <summary>What a crow's-foot end means, as a multiplicity: 1, 0..1, 0..* or 1..*.</summary>
    private static string Ends(string mark) => mark switch
    {
        "||" => "1",
        "|o" or "o|" => "0..1",
        "}o" or "o{" => "0..*",
        _ => "1..*",
    };

    /// <summary>
    /// Reads tables and relationships: "Customer: id int PK" (a column: its name, its type, and PK or FK for a key),
    /// "Customer ||--o{ Order: places" (a relationship and its crow's feet), "table Customer" or "Customer" alone.
    /// </summary>
    private static (List<DiagramNode> Nodes, List<DiagramEdge> Edges, List<string> Problems) ParseEr(IReadOnlyList<string> lines)
    {
        var nodes = new List<DiagramNode>();
        var byId = new Dictionary<string, DiagramNode>(StringComparer.Ordinal);
        var edges = new List<DiagramEdge>();
        var problems = new List<string>();
        var zonePaths = new Dictionary<string, string>(StringComparer.Ordinal);
        DiagramNode Table(string name)
        {
            var id = Unquote(name);
            if (!byId.TryGetValue(id, out var n))
            {
                n = new DiagramNode { Id = id, Title = id, Kind = NodeKind.Table, X = null, Y = null };
                byId[id] = n;
                nodes.Add(n);
            }
            return n;
        }
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (ReadZone(line, li, Table, zonePaths, problems)) continue;
            if (Relation().Match(line) is { Success: true } r)
            {
                var a = Table(r.Groups["a"].Value);
                var b = Table(r.Groups["b"].Value);
                var label = r.Groups["label"].Value.Trim();
                edges.Add(new DiagramEdge
                {
                    From = a.Id, To = b.Id, Style = r.Groups["mid"].Value == ".." ? EdgeStyle.Depends : EdgeStyle.Line,
                    FromMultiplicity = Ends(r.Groups["l"].Value), ToMultiplicity = Ends(r.Groups["r"].Value), Label = label.Length > 0 ? label : null,
                });
                continue;
            }
            if (TableLine().Match(line) is { Success: true } t)
            {
                var n = Table(t.Groups["a"].Value);
                if (t.Groups["title"].Success) n.Title = Unquote(t.Groups["title"].Value.Trim());
                continue;
            }
            if (Member().Match(line) is { Success: true } m)
            {
                Table(m.Groups["a"].Value).Lines.Add(m.Groups["text"].Value.Trim());
                continue;
            }
            if (Lone().IsMatch(line))
            {
                Table(line);
                continue;
            }
            problems.Add($"line {li + 1} of \"text\": \"{line}\" could not be read. Write \"Customer: id int PK\", \"Customer ||--o{{ Order: places\" (|| one, |o none or one, o{{ none or many, |{{ one or many) or \"table Customer\".");
        }
        return (nodes, edges, problems);
    }

    /// <summary>A table's column, from "id int PK": its name, its type, and whether it is a key (PK or FK).</summary>
    public static (string Name, string Type, string? Key) Column(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        string? key = null;
        if (parts.Count > 1 && parts[^1].ToUpperInvariant() is "PK" or "FK" or "UK")
        {
            key = parts[^1].ToUpperInvariant();
            parts.RemoveAt(parts.Count - 1);
        }
        return parts.Count == 0 ? ("", "", key) : (parts[0], string.Join(' ', parts.Skip(1)), key);
    }

    /// <summary>
    /// Data on the move: each dot along the arrow between its two boxes (or against it, for a reply), once the diagram is
    /// drawn, one after another, or when its words are said if that is later. Problems name moves it cannot follow.
    /// </summary>
    public static (List<DiagramMove> Moves, List<string> Problems) Moves(Scene s, IReadOnlyList<DiagramNode> nodes, IReadOnlyList<DiagramEdge> edges, double drawn, IReadOnlyList<TimedWord> words)
    {
        var moves = new List<DiagramMove>();
        var problems = new List<string>();
        if (s.Diagram?.Moves is not { Count: > 0 } lines) return (moves, problems);
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < nodes.Count; i++) at.TryAdd(nodes[i].Id, i);
        double next = drawn + 0.3;
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li].Trim();
            if (line.Length == 0) continue;
            if (MoveLine().Match(line) is not { Success: true } m)
            {
                problems.Add($"move {li + 1} (\"{line}\") could not be read. Write \"Browser -> Api: GET /orders\".");
                continue;
            }
            string a = Unquote(m.Groups["a"].Value.Trim()), b = Unquote(m.Groups["b"].Value.Trim());
            int forward = edges.ToList().FindIndex(e => e.From == a && e.To == b);
            int backward = forward >= 0 ? -1 : edges.ToList().FindIndex(e => e.From == b && e.To == a);
            if (!at.ContainsKey(a) || !at.ContainsKey(b) || (forward < 0 && backward < 0))
            {
                problems.Add($"move {li + 1} (\"{line}\"): there is no arrow between \"{a}\" and \"{b}\" for it to run along.");
                continue;
            }
            var label = m.Groups["label"].Value.Trim();
            double start = next;
            if (label.Length > 0 && LessonSchedule.WordTime(words, label) is { } said) start = Math.Max(start, said);
            moves.Add(new DiagramMove(start, forward >= 0 ? forward : backward, forward < 0, at[b], label.Length > 0 ? label : null));
            next = start + MoveSeconds + MoveGap;
        }
        return (moves, problems);
    }
}
