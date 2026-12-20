using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>State machines, flows (activity diagrams and flowcharts, in swim lanes) and use cases, written as lines.</summary>
public static partial class Diagrams
{
    /// <summary>
    /// A name in these diagrams: in quotes, or words with single spaces between them ("Read order", "Paid?", "Pay
    /// (card)"); a word holds no arrow marks (- &lt; &gt; . * |), colons or quotes. [*] is the start (on the left of an
    /// arrow) or the end (on the right).
    /// </summary>
    private const string Words = @"(?:""[^""]+""|\(\s*[^()""]+?\s*\)|[^\s:<>\-*|.""]+(?: [^\s:<>\-*|.""]+)*)";

    [GeneratedRegex(@"^(?<a>" + Words + @")", RegexOptions.CultureInvariant)]
    private static partial Regex FirstWords();

    [GeneratedRegex(@"\G\s*(?<arrow>-->|->|<--|<-|\.\.>|<\.\.|--)\s*(?<b>" + Words + @")", RegexOptions.CultureInvariant)]
    private static partial Regex WordsStep();

    [GeneratedRegex(@"^(?<a>" + Words + @")\s*:\s*(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex WordsMember();

    [GeneratedRegex(@"^(?<kind>[a-z]+)\s+(?<a>" + Words + @")(?:\s+as\s+(?<title>.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex WordsDeclare();

    [GeneratedRegex(@"^" + Words + @"$", RegexOptions.CultureInvariant)]
    private static partial Regex WordsLone();

    [GeneratedRegex(@"^lane\s+(?<a>""[^""]+""|[^:]+?)\s*(?::\s*(?<list>.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex LaneLine();

    [GeneratedRegex(@"^system\s+(?<a>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex SystemLine();

    [GeneratedRegex(@"^\[\*\]", RegexOptions.CultureInvariant)]
    private static partial Regex StartMark();

    [GeneratedRegex(@"\[\*\]", RegexOptions.CultureInvariant)]
    private static partial Regex EndMark();

    private static readonly Dictionary<string, NodeKind> StepKinds = new(StringComparer.Ordinal)
    {
        ["state"] = NodeKind.State, ["action"] = NodeKind.Box, ["box"] = NodeKind.Box, ["decision"] = NodeKind.Decision,
        ["fork"] = NodeKind.Bar, ["join"] = NodeKind.Bar, ["actor"] = NodeKind.Actor, ["usecase"] = NodeKind.UseCase,
        ["note"] = NodeKind.Note,
    };

    private const string StartId = "[start]", EndId = "[end]";

    /// <summary>
    /// Reads a state machine, a flow or use cases: "[*] -> Idle" (the start), "Idle -> Running: start" (a transition
    /// with its event), "Running -> [*]" (the end), "Idle: entry / beep" (what a state does); in a flow "start" and "end"
    /// work too, a name ending in "?" is a decision ("Paid? -> Ship: yes"), "fork F" and "join J" are bars, and "lane
    /// Customer" puts the boxes named after it in that lane ("lane Shop: Pack, Ship" names them); in use cases "actor
    /// Customer" is a stick figure, other names are use cases, "system Shop" is the box round them, and "A ..> B:
    /// include" or "extend" reads as «include» and «extend».
    /// </summary>
    private static (List<DiagramNode> Nodes, List<DiagramEdge> Edges, List<string> Problems) ParseSteps(IReadOnlyList<string> lines, DiagramType type)
    {
        var nodes = new List<DiagramNode>();
        var byId = new Dictionary<string, DiagramNode>(StringComparer.Ordinal);
        var declared = new HashSet<string>(StringComparer.Ordinal);
        var edges = new List<DiagramEdge>();
        var problems = new List<string>();
        string? lane = null;
        bool flow = type == DiagramType.Flow;
        DiagramNode Box(string name)
        {
            var raw = name.Trim();
            string id = Unquote(raw) switch
            {
                "[start]" => StartId,
                "[end]" => EndId,
                "start" when flow && raw[0] != '"' => StartId,
                "end" or "stop" when flow && raw[0] != '"' => EndId,
                var plain => plain,
            };
            // "(Place order)" is a use case called "Place order".
            if (id.Length > 2 && id[0] == '(' && id[^1] == ')') id = id[1..^1].Trim();
            if (!byId.TryGetValue(id, out var n))
            {
                n = new DiagramNode { Id = id, Title = id is StartId or EndId ? "" : id, X = null, Y = null, Lane = lane };
                byId[id] = n;
                nodes.Add(n);
                // "fork F" and "join J" are bars wherever they are first named.
                if (type != DiagramType.UseCase && raw[0] != '"' && (id.StartsWith("fork ", StringComparison.Ordinal) || id.StartsWith("join ", StringComparison.Ordinal)))
                {
                    n.Kind = NodeKind.Bar;
                    n.Title = "";
                    declared.Add(id);
                }
            }
            return n;
        }
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            string where = $"line {li + 1} of \"text\"";
            // [*] on the left of an arrow is the start, anywhere else the end.
            line = EndMark().Replace(StartMark().Replace(line, "[start]"), "[end]");
            line = line.Replace("[start]", "\"[start]\"").Replace("[end]", "\"[end]\"");

            if (ZoneLine().IsMatch(line))
            {
                problems.Add($"{where}: zones and packages belong to box and table diagrams{(type == DiagramType.Flow ? "; a flow has swim lanes (\"lane Shop: …\")" : "")}.");
                continue;
            }
            if (LaneLine().Match(line) is { Success: true } laneLine)
            {
                if (!flow)
                {
                    problems.Add($"{where}: swim lanes belong to flow diagrams (\"type\": \"flow\").");
                    continue;
                }
                var name = Unquote(laneLine.Groups["a"].Value.Trim());
                if (laneLine.Groups["list"].Success)
                    foreach (var member in laneLine.Groups["list"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        Box(member).Lane = name;
                else lane = name;
                continue;
            }
            if (SystemLine().IsMatch(line) && !WordsStepsOf(line).HasValue)
            {
                if (type != DiagramType.UseCase) problems.Add($"{where}: \"system\" belongs to use case diagrams (\"type\": \"useCase\").");
                continue;
            }
            if (WordsStepsOf(line) is { } chain)
            {
                var a = Box(chain.First);
                for (int si = 0; si < chain.Steps.Count; si++)
                {
                    var step = chain.Steps[si];
                    var (style, back) = step.Groups["arrow"].Value switch
                    {
                        "->" or "-->" => (EdgeStyle.Uses, false),
                        "<-" or "<--" => (EdgeStyle.Uses, true),
                        "..>" => (EdgeStyle.Depends, false),
                        "<.." => (EdgeStyle.Depends, true),
                        _ => (EdgeStyle.Line, false),
                    };
                    var b = Box(step.Groups["b"].Value);
                    string label = si == chain.Steps.Count - 1 ? chain.Label : "";
                    if (label is "include" or "extend") label = $"«{label}»";
                    edges.Add(new DiagramEdge { From = back ? b.Id : a.Id, To = back ? a.Id : b.Id, Style = style, Label = label.Length > 0 ? label : null });
                    a = b;
                }
                continue;
            }
            if (WordsDeclare().Match(line) is { Success: true } d && StepKinds.TryGetValue(d.Groups["kind"].Value, out var kind))
            {
                var n = Box(d.Groups["a"].Value);
                n.Kind = kind;
                if (d.Groups["title"].Success) n.Title = Unquote(d.Groups["title"].Value.Trim());
                if (kind == NodeKind.Bar && !d.Groups["title"].Success) n.Title = "";
                declared.Add(n.Id);
                continue;
            }
            if (WordsMember().Match(line) is { Success: true } m)
            {
                Box(m.Groups["a"].Value).Lines.Add(m.Groups["text"].Value.Trim());
                continue;
            }
            if (WordsLone().IsMatch(line))
            {
                Box(line);
                continue;
            }
            problems.Add(type switch
            {
                DiagramType.State => $"{where}: \"{line}\" could not be read. Write \"[*] -> Idle\", \"Idle -> Running: start\", \"Running -> [*]\" or \"Idle: entry / beep\".",
                DiagramType.Flow => $"{where}: \"{line}\" could not be read. Write \"start -> Read order\", \"Paid? -> Ship: yes\", \"Ship -> end\", \"fork F\" or \"lane Customer\".",
                _ => $"{where}: \"{line}\" could not be read. Write \"actor Customer\", \"Customer -> Place order\", \"Place order ..> Pay: include\" or \"system Shop\".",
            });
        }
        // What each box is, unless declared: the start and the end, decisions (a question), states, steps and use cases.
        foreach (var n in nodes.Where(n => !declared.Contains(n.Id)))
        {
            n.Kind = n.Id switch
            {
                StartId => NodeKind.Start,
                EndId => NodeKind.End,
                _ => type switch
                {
                    DiagramType.State => NodeKind.State,
                    DiagramType.Flow => n.Title.EndsWith('?') ? NodeKind.Decision : NodeKind.Box,
                    _ => NodeKind.UseCase,
                },
            };
        }
        // Use cases: the line between an actor and a use case is a plain association.
        if (type == DiagramType.UseCase)
            foreach (var e in edges)
                if (e.Style == EdgeStyle.Uses && (byId[e.From].Kind == NodeKind.Actor || byId[e.To].Kind == NodeKind.Actor)) e.Style = EdgeStyle.Line;
        return (nodes, edges, problems);
    }

    /// <summary>A line of steps, "A -> B -> C: label": its first name, each step, and the label of the last one.</summary>
    private static (string First, List<Match> Steps, string Label)? WordsStepsOf(string line)
    {
        var first = FirstWords().Match(line);
        if (!first.Success) return null;
        int at = first.Length;
        var steps = new List<Match>();
        for (var m = WordsStep().Match(line, at); m.Success && m.Index == at; m = WordsStep().Match(line, at))
        {
            steps.Add(m);
            at += m.Length;
        }
        if (steps.Count == 0 || LinkEnd().Match(line, at) is not { Success: true } end || end.Index != at) return null;
        return (first.Groups["a"].Value, steps, end.Groups["label"].Value.Trim());
    }
}
