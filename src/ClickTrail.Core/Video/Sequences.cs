using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// What a diagram scene draws: boxes and arrows, a sequence diagram (participants and their messages in order), a state
/// machine, a flow (an activity diagram or a flowchart), use cases, or the tables of a database and how they relate
/// (an entity-relationship diagram).
/// </summary>
public enum DiagramType { Boxes, Sequence, State, Flow, UseCase, Er }

/// <summary>Someone or something taking part in a sequence diagram: a box, or a stick figure for an actor.</summary>
public sealed record SequenceParticipant(string Id, string Title, bool Actor);

/// <summary>
/// A row of a sequence diagram: a call (solid line, filled head), a reply (dashed, open head), a message sent without
/// waiting (solid, open head), a note, or a frame's start, its "else" and its end.
/// </summary>
public enum SequenceRowKind { Call, Reply, Async, Note, Open, Else, Close }

/// <summary>
/// One row. Messages go from <see cref="From"/> to <see cref="To"/> (the same for a message to itself); a note spans
/// participants From to To, over them (<see cref="Side"/> 0), on the left (-1) or on the right (1); frames carry their
/// kind and guard in <see cref="Text"/>.
/// </summary>
public sealed record SequenceRow(SequenceRowKind Kind, int From, int To, string Text, int Side = 0, string? Frame = null);

/// <summary>A frame round rows First to Last: loop, alt (with its else rows), opt or par; nested frames are deeper.</summary>
public sealed record SequenceFrame(string Kind, string Guard, int First, int Last, IReadOnlyList<int> Elses, int Depth);

/// <summary>A participant busy from row First to row Last (a bar on its lifeline); one inside another is deeper.</summary>
public sealed record SequenceActivation(int Participant, int First, int Last, int Depth);

/// <summary>A sequence diagram read from its lines.</summary>
public sealed record SequencePlan(IReadOnlyList<SequenceParticipant> Participants, IReadOnlyList<SequenceRow> Rows,
    IReadOnlyList<SequenceFrame> Frames, IReadOnlyList<SequenceActivation> Activations, IReadOnlyList<string> Problems)
{
    /// <summary>Whether a row is drawn as a step of its own: a message or a note.</summary>
    public static bool Event(SequenceRow r) => r.Kind is SequenceRowKind.Call or SequenceRowKind.Reply or SequenceRowKind.Async or SequenceRowKind.Note;
}

/// <summary>Sequence diagrams written as lines ("User -> Shop: order", "Shop --> User: receipt", "loop each item", "end").</summary>
public static partial class Sequences
{
    public const int MostParticipants = 8, MostRows = 32;
    /// <summary>The time between rows when the narration has no sentence for them.</summary>
    public const double RowSeconds = 1.2;
    /// <summary>How long a message takes to draw across, and the participants to come in.</summary>
    public const double MessageSeconds = 0.6, ParticipantSeconds = 0.6;

    private const string Name = @"(?:""[^""]+""|[\p{L}_][\p{L}\p{N}_.]*)";

    [GeneratedRegex(@"^(?<kind>participant|actor)\s+(?<a>" + Name + @")(?:\s+as\s+(?<title>.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Declare();

    [GeneratedRegex(@"^(?<a>" + Name + @")\s*(?<arrow>->>|-->|->)\s*(?<b>" + Name + @")\s*(?::\s*(?<text>.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Message();

    [GeneratedRegex(@"^note\s+(?<side>over|left of|right of)\s+(?<a>" + Name + @")(?:\s*,\s*(?<b>" + Name + @"))?\s*:\s*(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Note();

    [GeneratedRegex(@"^(?<kind>loop|alt|opt|par)\b\s*(?<guard>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Open();

    [GeneratedRegex(@"^else\b\s*(?<guard>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Else();

    [GeneratedRegex(@"^(?<what>activate|deactivate)\s+(?<a>" + Name + @")$", RegexOptions.CultureInvariant)]
    private static partial Regex Activate();

    private static string Unquote(string name) => name.Length > 1 && name[0] == '"' ? name[1..^1].Trim() : name;

    /// <summary>
    /// Reads a sequence diagram: "participant Shop", "actor User" (in the order to draw them; others come in as they are
    /// first named), "User -> Shop: order(item)" (a call), "Shop --> User: receipt" (a reply), "Shop ->> Mail: send"
    /// (not waiting), "Shop -> Shop: save()" (to itself), "note over Shop: text" (or "over A, B", "left of", "right of"),
    /// "loop each item" / "alt paid" / "else not paid" / "opt gift" / "par" … "end", and "activate Shop" or "deactivate
    /// Shop". A participant is busy (a bar on its lifeline) from a call to it until it replies.
    /// </summary>
    public static SequencePlan Parse(IReadOnlyList<string> lines)
    {
        var people = new List<SequenceParticipant>();
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        var rows = new List<SequenceRow>();
        var frames = new List<SequenceFrame>();
        var activations = new List<SequenceActivation>();
        var problems = new List<string>();
        var open = new Stack<(string Kind, string Guard, int First, List<int> Elses, int Line, Dictionary<int, int> Busy)>();
        var busy = new Dictionary<int, Stack<int>>();
        int Person(string name, bool actor = false)
        {
            var id = Unquote(name);
            if (!at.TryGetValue(id, out int i))
            {
                at[id] = i = people.Count;
                people.Add(new SequenceParticipant(id, id, actor));
            }
            return i;
        }
        void Start(int p, int row)
        {
            if (!busy.TryGetValue(p, out var stack)) busy[p] = stack = new Stack<int>();
            stack.Push(row);
        }
        void Stop(int p, int row)
        {
            if (busy.TryGetValue(p, out var stack) && stack.Count > 0)
            {
                int first = stack.Pop();
                activations.Add(new SequenceActivation(p, first, Math.Max(first, row), stack.Count));
            }
        }
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            string where = $"line {li + 1} of \"text\"";
            if (Declare().Match(line) is { Success: true } d)
            {
                int p = Person(d.Groups["a"].Value, d.Groups["kind"].Value == "actor");
                people[p] = people[p] with
                {
                    Actor = d.Groups["kind"].Value == "actor",
                    Title = d.Groups["title"].Success ? Unquote(d.Groups["title"].Value.Trim()) : people[p].Title,
                };
                continue;
            }
            if (Note().Match(line) is { Success: true } n)
            {
                int a = Person(n.Groups["a"].Value), b = n.Groups["b"].Success ? Person(n.Groups["b"].Value) : a;
                int side = n.Groups["side"].Value switch { "left of" => -1, "right of" => 1, _ => 0 };
                rows.Add(new SequenceRow(SequenceRowKind.Note, Math.Min(a, b), Math.Max(a, b), n.Groups["text"].Value.Trim(), side));
                continue;
            }
            if (Message().Match(line) is { Success: true } m)
            {
                int a = Person(m.Groups["a"].Value), b = Person(m.Groups["b"].Value);
                var kind = m.Groups["arrow"].Value switch { "-->" => SequenceRowKind.Reply, "->>" => SequenceRowKind.Async, _ => SequenceRowKind.Call };
                int row = rows.Count;
                rows.Add(new SequenceRow(kind, a, b, m.Groups["text"].Value.Trim()));
                // A call keeps the one called busy until it replies; a call to itself, for that row only.
                if (kind == SequenceRowKind.Call && a != b) Start(b, row);
                else if (kind == SequenceRowKind.Call)
                {
                    activations.Add(new SequenceActivation(a, row, row, busy.TryGetValue(a, out var mine) ? mine.Count : 0));
                }
                else if (kind == SequenceRowKind.Reply && a != b) Stop(a, row);
                continue;
            }
            if (Open().Match(line) is { Success: true } o)
            {
                // How busy each one was when the frame opened: each "else" branch starts from there again.
                var was = busy.Where(b => b.Value.Count > 0).ToDictionary(b => b.Key, b => b.Value.Count);
                open.Push((o.Groups["kind"].Value, o.Groups["guard"].Value.Trim(), rows.Count, new List<int>(), li + 1, was));
                rows.Add(new SequenceRow(SequenceRowKind.Open, 0, 0, o.Groups["guard"].Value.Trim(), Frame: o.Groups["kind"].Value));
                continue;
            }
            if (Else().Match(line) is { Success: true } e)
            {
                if (open.Count == 0 || open.Peek().Kind is not ("alt" or "par"))
                {
                    problems.Add($"{where}: \"else\" belongs inside an \"alt\" (or \"par\") frame.");
                    continue;
                }
                open.Peek().Elses.Add(rows.Count);
                rows.Add(new SequenceRow(SequenceRowKind.Else, 0, 0, e.Groups["guard"].Value.Trim()));
                // Whoever finished in the branch before is busy again in this one.
                foreach (var (p, count) in open.Peek().Busy)
                    while (!busy.TryGetValue(p, out var now) || now.Count < count) Start(p, rows.Count - 1);
                continue;
            }
            if (line == "end")
            {
                if (open.Count == 0)
                {
                    problems.Add($"{where}: \"end\" has no frame to close (\"loop\", \"alt\", \"opt\" or \"par\").");
                    continue;
                }
                var f = open.Pop();
                rows.Add(new SequenceRow(SequenceRowKind.Close, 0, 0, ""));
                frames.Add(new SequenceFrame(f.Kind, f.Guard, f.First, rows.Count - 1, f.Elses, open.Count));
                continue;
            }
            if (Activate().Match(line) is { Success: true } act)
            {
                int p = Person(act.Groups["a"].Value);
                if (act.Groups["what"].Value == "activate") Start(p, rows.Count);
                else Stop(p, Math.Max(0, rows.Count - 1));
                continue;
            }
            problems.Add($"{where}: \"{line}\" could not be read. Write \"A -> B: message\", \"B --> A: reply\", \"note over A: text\", \"loop …\" … \"end\", or \"participant A\".");
        }
        while (open.Count > 0)
        {
            var f = open.Pop();
            problems.Add($"line {f.Line} of \"text\": the \"{f.Kind}\" frame has no \"end\".");
            frames.Add(new SequenceFrame(f.Kind, f.Guard, f.First, Math.Max(f.First, rows.Count - 1), f.Elses, open.Count));
        }
        // Whoever is still busy stays busy to the last row.
        foreach (var (p, stack) in busy) while (stack.Count > 0) Stop(p, Math.Max(0, rows.Count - 1));
        if (people.Count > MostParticipants) problems.Add($"a sequence diagram shows up to {MostParticipants} participants, so that each can be read; it has {people.Count}.");
        if (rows.Count > MostRows) problems.Add($"a sequence diagram shows up to {MostRows} rows (messages, notes and frame lines); it has {rows.Count}. Split it over two scenes.");
        if (rows.Count == 0 && problems.Count == 0) problems.Add("a sequence diagram needs messages in \"text\" (\"User -> Shop: order\").");
        return new SequencePlan(people, rows, frames, activations, problems);
    }

    /// <summary>
    /// When each row is drawn: message or note N comes with sentence N + 1 (the first sentence introduces the
    /// participants), or after the one before; a frame's line comes just before what follows it.
    /// </summary>
    public static IReadOnlyList<double> Times(SequencePlan plan, IReadOnlyList<double> sentences)
    {
        var times = new double[plan.Rows.Count];
        double first = ParticipantAt(plan.Participants.Count - 1) + ParticipantSeconds + 0.3;
        double previous = first - RowSeconds * 0.5;
        int k = 0;
        for (int i = 0; i < plan.Rows.Count; i++)
        {
            if (!SequencePlan.Event(plan.Rows[i])) continue;
            double t = k + 1 < sentences.Count ? Math.Max(sentences[k + 1], previous + 0.3) : previous + RowSeconds;
            times[i] = previous = Math.Max(t, first);
            k++;
        }
        // Frame lines: just before the next message, or just after the last one.
        for (int i = plan.Rows.Count - 1; i >= 0; i--)
        {
            if (SequencePlan.Event(plan.Rows[i])) continue;
            int next = Enumerable.Range(i + 1, plan.Rows.Count - i - 1).FirstOrDefault(j => SequencePlan.Event(plan.Rows[j]), -1);
            double before = Enumerable.Range(0, i).Where(j => SequencePlan.Event(plan.Rows[j])).Select(j => times[j]).DefaultIfEmpty(first).Max();
            times[i] = next >= 0 ? Math.Max(first, times[next] - 0.3) : before + 0.4;
        }
        return times;
    }

    /// <summary>When participant <paramref name="p"/> comes in.</summary>
    public static double ParticipantAt(int p) => 0.3 + p * 0.45;
}
