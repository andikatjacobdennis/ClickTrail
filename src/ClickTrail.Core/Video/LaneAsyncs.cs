using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A call that something else works on while the code goes on or waits: when it starts and when it is done.</summary>
internal sealed record AsyncCall(string Name, int Line, double From, double To);

/// <summary>What the code does: which line it is at from when, the calls it starts, and where it waits.</summary>
internal sealed record AsyncRun(IReadOnlyList<AsyncCall> Calls, IReadOnlyList<(double At, int Line)> Lines, IReadOnlyList<(int Line, double From, double To)> Waits, IReadOnlyList<(int Line, string Name, double From, double To)> Work, double Total);

/// <summary>
/// Reads code that runs from top to bottom and waits with "await": which calls it starts, for which it waits, and how long
/// all of it takes. A call without "await" is started and goes on by itself; "await" of a name, or of several calls at
/// once, waits for all of them (for the first one when the code asks for any).
/// </summary>
internal static partial class LaneAsyncs
{
    [GeneratedRegex(@"\bawait\b")]
    private static partial Regex Await();
    [GeneratedRegex(@"^\s*(?:(?:var|let|const|final|auto|val)\s+|[\w<>\[\]?,.]+\s+)?(?<name>\w+)\s*(?::\s*[\w<>\[\]?,. ]+)?=(?![=>])")]
    private static partial Regex Assigned();
    [GeneratedRegex(@"\b(?<name>\w+)\.(?:Add|add|push|append)\s*\(")]
    private static partial Regex Added();
    [GeneratedRegex(@"\b(?:WhenAny|race|any|FIRST_COMPLETED)\b")]
    private static partial Regex First();
    [GeneratedRegex(@"^\s*(?:await\s+)?(?:for|foreach|while|do|if|else|switch|match|try|catch)\b")]
    private static partial Regex Branches();
    [GeneratedRegex(@"//.*$|#.*$")]
    private static partial Regex Comment();
    [GeneratedRegex(@"\b(?:create_task|ensure_future|start_soon|spawn)\b")]
    private static partial Regex Spawns();
    [GeneratedRegex(@"\b(?:try_)?join!\s*\(")]
    private static partial Regex Joined();

    /// <summary>A call the code has written down: started already, or (in some languages) only when it is waited for.</summary>
    private sealed class Held { public int Call = -1; public string Name = ""; public int Line; }

    private static bool Declares(string line, string name) => Regex.IsMatch(line, @"\b(?:async|def|function|fn|func)\b.*\b" + Regex.Escape(name) + @"\s*\(") && !Await().IsMatch(line);

    /// <param name="language">In Python and Rust a call only starts when it is waited for, unless it is handed over to run by itself.</param>
    public static (AsyncRun Run, IReadOnlyList<string> Problems) Follow(IReadOnlyList<string> code, IReadOnlyDictionary<string, double> takes, IReadOnlyDictionary<string, double> work, string? language = null)
    {
        bool lazy = language?.Trim().ToLowerInvariant() is "python" or "py" or "rust" or "rs";
        var problems = new List<string>();
        var calls = new List<AsyncCall>();
        var lines = new List<(double, int)>();
        var waits = new List<(int, double, double)>();
        var works = new List<(int, string, double, double)>();
        var held = new Dictionary<string, List<Held>>();
        double now = 0;

        // Every call in a piece of code, with the calls inside its brackets before it.
        IEnumerable<int> Start(string text, int line)
        {
            var found = takes.Keys.SelectMany(n => Regex.Matches(text, @"\b" + Regex.Escape(n) + @"\s*\(").Select(m => (m.Index, Name: n))).OrderBy(x => x.Index).ToList();
            foreach (var (_, name) in found)
            {
                calls.Add(new AsyncCall(name, line, now, now + takes[name]));
                yield return calls.Count - 1;
            }
        }

        void Wait(string operand, int line)
        {
            var on = Start(operand, line).ToList();
            foreach (var (name, list) in held)
                if (Regex.IsMatch(operand, @"(?<![\w.])" + Regex.Escape(name) + @"\b(?!\s*\()"))
                    foreach (var one in list)
                    {
                        if (one.Call < 0) { calls.Add(new AsyncCall(one.Name, line, now, now + takes[one.Name])); one.Call = calls.Count - 1; }
                        on.Add(one.Call);
                    }
            if (on.Count == 0) return;
            double until = First().IsMatch(operand) ? on.Min(i => calls[i].To) : on.Max(i => calls[i].To);
            if (until <= now + 1e-9) return;
            waits.Add((line, now, until));
            now = until;
        }

        for (int i = 0; i < code.Count; i++)
        {
            string text = Comment().Replace(code[i], "");
            if (string.IsNullOrWhiteSpace(text) || text.Trim() is "{" or "}" or "};" or "});" || takes.Keys.Concat(work.Keys).Any(n => Declares(text, n))) continue;
            if (Branches().IsMatch(text)) { problems.Add($"line {i + 1}: only code that runs from top to bottom can be followed, without loops and choices. Write the calls out one by one."); continue; }
            if (Regex.IsMatch(text, @"\b(?:async|def|function|fn)\b")) continue;
            lines.Add((now, i));
            if (lazy && Joined().Match(text) is { Success: true } joined && !Await().IsMatch(text)) { Wait(text[joined.Index..], i); continue; }
            if (Await().IsMatch(text))
            {
                // Each "await" with what stands behind it; one inside the brackets of another comes first.
                var pieces = new List<string>();
                int at = 0;
                var starts = Await().Matches(text).Select(m => m.Index).ToList();
                foreach (int start in starts)
                {
                    int depth = 0, end = start + 5;
                    for (; end < text.Length; end++)
                    {
                        if (text[end] is '(' or '[' or '{') depth++;
                        else if (text[end] is ')' or ']' or '}') { if (--depth < 0) break; }
                        else if (text[end] is ',' or ';' && depth == 0) break;
                    }
                    pieces.Add(text[(start + 5)..end]);
                    at = end;
                }
                bool postfix = pieces.All(p => p.Trim() is "" or "?");
                if (postfix) Wait(text[..starts[0]], i);
                else
                {
                    var order = Enumerable.Range(0, pieces.Count).OrderBy(p => pieces.Count(q => q != pieces[p] && pieces[p].Contains(q, StringComparison.Ordinal)) > 0 ? 1 : 0).ToList();
                    foreach (int p in order)
                    {
                        // What an inner one has started already is not started again.
                        string piece = pieces[p];
                        foreach (string inner in pieces.Where((q, k) => k != p && piece.Contains(q, StringComparison.Ordinal))) piece = piece.Replace("await" + inner, " ");
                        Wait(piece, i);
                    }
                }
                foreach (var name in work.Keys.Where(n => Regex.IsMatch(text, @"\b" + Regex.Escape(n) + @"\s*\("))) Works(name, i);
                continue;
            }
            var started = lazy && !Spawns().IsMatch(text)
                ? takes.Keys.SelectMany(n => Regex.Matches(text, @"\b" + Regex.Escape(n) + @"\s*\(").Select(m => (m.Index, Name: n))).OrderBy(x => x.Index).Select(x => new Held { Name = x.Name, Line = i }).ToList()
                : Start(text, i).Select(c => new Held { Call = c, Name = calls[c].Name, Line = i }).ToList();
            if (started.Count > 0)
            {
                string? into = Added().Match(text) is { Success: true } added ? added.Groups["name"].Value : Assigned().Match(text) is { Success: true } assigned ? assigned.Groups["name"].Value : null;
                if (into is not null) { if (Added().IsMatch(text) && held.TryGetValue(into, out var more)) more.AddRange(started); else held[into] = started; }
            }
            foreach (var name in work.Keys.Where(n => Regex.IsMatch(text, @"\b" + Regex.Escape(n) + @"\s*\("))) Works(name, i);
        }
        foreach (var name in takes.Keys.Where(n => calls.All(c => c.Name != n))) problems.Add($"\"{name}\" is in \"takes\", but the code never calls it.");
        return (new AsyncRun(calls, lines, waits, works, Math.Max(now, calls.Select(c => c.To).DefaultIfEmpty(0).Max())), problems);

        void Works(string name, int line) { works.Add((line, name, now, now + work[name])); now += work[name]; }
    }
}
