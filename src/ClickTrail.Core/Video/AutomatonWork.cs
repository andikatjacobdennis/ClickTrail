using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A way from one state to another, and the symbols it is taken for; none: it is taken without reading anything.</summary>
internal sealed record AutoMove(int From, int To, IReadOnlyList<string> On);

/// <summary>One symbol that is read: the states before it, the ways taken, the states after it (none: there was no way).</summary>
internal sealed record AutoStep(string Symbol, IReadOnlyList<int> Before, IReadOnlyList<int> Taken, IReadOnlyList<int> After);

/// <summary>An input that is read: where it starts, each symbol, and whether it is accepted and why.</summary>
internal sealed record AutoRun(IReadOnlyList<string> Input, IReadOnlyList<int> First, IReadOnlyList<int> Free, IReadOnlyList<AutoStep> Steps, bool Accepted, string Why)
{
    /// <summary>The states at the end of what was read.</summary>
    public IReadOnlyList<int> Last => Steps.Count > 0 ? Steps[^1].After : First;
}

/// <summary>A machine of states, read from its lines, and what it does with an input: worked out, never asked of its author.</summary>
internal sealed partial class AutomatonWork
{
    private readonly List<string> _states = new();
    public IReadOnlyList<string> States => _states;
    public List<AutoMove> Moves { get; } = new();
    public int Start { get; }
    public HashSet<int> Accept { get; } = new();
    public List<string> Problems { get; } = new();
    public List<IReadOnlyList<string>> Inputs { get; } = new();
    /// <summary>Its symbols are words ("coin", "push"), not single letters.</summary>
    public bool Words { get; }

    [GeneratedRegex(@"^\s*(?<from>[^\-–→>]+?)\s*(?:[\-–]\s*(?<on>.*?)\s*[\-–]+>|[\-–]+>|→)\s*(?<to>[^→>]+?)\s*$")]
    private static partial Regex Way();
    /// <summary>The symbols behind the state: "odd on 1, 0", "odd: 1".</summary>
    [GeneratedRegex(@"^(?<to>.+?)\s*(?::|\bon\b|\bwith\b)\s*(?<on>.+)$")]
    private static partial Regex Behind();
    /// <summary>Long runs of blanks would keep the two above busy.</summary>
    [GeneratedRegex(@"\s{3,}")]
    private static partial Regex Blanks();

    public AutomatonWork(Automaton a)
    {
        bool given = a.States.Count > 0;
        foreach (var name in a.States) if (!string.IsNullOrWhiteSpace(name) && Find(name) < 0) _states.Add(name.Trim());
        if (!given && a.Start is { } first && !string.IsNullOrWhiteSpace(first)) _states.Add(first.Trim());
        int State(string name, string where)
        {
            int k = Find(name);
            if (k >= 0) return k;
            if (given)
            {
                Problems.Add($"{where}: there is no state \"{name.Trim()}\"{(UnknownNames.Nearest(name.Trim(), _states) is { } near ? $" (did you mean \"{near}\"?)" : "")}. The states are {LanesFamily.Listed(_states)}.");
                return -1;
            }
            _states.Add(name.Trim());
            return _states.Count - 1;
        }
        for (int k = 0; k < a.Moves.Count; k++)
        {
            string line = Blanks().Replace(a.Moves[k] ?? "", " ");
            if (Way().Match(line) is not { Success: true } m) { Problems.Add($"move {k + 1}, \"{line}\", cannot be read: write \"even -1-> odd\" (from even to odd when 1 is read)."); continue; }
            string on = m.Groups["on"].Value, goal = m.Groups["to"].Value;
            if (on.Trim().Length == 0 && Behind().Match(goal) is { Success: true } b) (goal, on) = (b.Groups["to"].Value, b.Groups["on"].Value);
            int from = State(m.Groups["from"].Value, $"move {k + 1}"), to = State(goal, $"move {k + 1}");
            if (from < 0 || to < 0) continue;
            var symbols = on.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0 && s is not ("ε" or "empty" or "nothing")).Distinct(StringComparer.Ordinal).ToList();
            Moves.Add(new AutoMove(from, to, symbols));
        }
        Start = a.Start is { } start && !string.IsNullOrWhiteSpace(start) ? State(start, "\"start\"") : 0;
        foreach (var name in a.Accept)
            if (!string.IsNullOrWhiteSpace(name))
            {
                int k = Find(name);
                if (k >= 0) Accept.Add(k);
                else Problems.Add($"\"accept\": there is no state \"{name.Trim()}\"{(UnknownNames.Nearest(name.Trim(), _states) is { } near ? $" (did you mean \"{near}\"?)" : "")}.");
            }
        Words = Moves.SelectMany(m => m.On).Any(s => s.Length > 1 && !IsRange(s) && !IsAny(s));
        foreach (var line in a.Input ?? new())
            Inputs.Add(Words ? (line ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries) : (line ?? "").Where(c => c != ' ').Select(c => c.ToString()).ToList());
    }

    private int Find(string name) => _states.FindIndex(s => NetworkFamily.Same(s, name));

    /// <summary>A symbol as it is shown on a way.</summary>
    public static string Shown(string on) => IsAny(on) ? "other" : IsRange(on) ? $"{on[0]}–{on[2]}" : on;

    private static bool IsRange(string s) => s.Length == 3 && s[1] is '-' or '–' && s.Length == 3 && s[0] <= s[2];
    private static bool IsAny(string s) => s is "*" or "any" or "other" or "else";

    /// <summary>The ways out of a state for a symbol; "any other" is taken only when nothing else fits.</summary>
    private IEnumerable<int> Out(int state, string symbol)
    {
        bool Named(string on) => on == symbol || IsRange(on) && symbol.Length == 1 && symbol[0] >= on[0] && symbol[0] <= on[2];
        var named = Enumerable.Range(0, Moves.Count).Where(k => Moves[k].From == state && Moves[k].On.Any(Named)).ToList();
        return named.Count > 0 ? named : Enumerable.Range(0, Moves.Count).Where(k => Moves[k].From == state && Moves[k].On.Any(IsAny));
    }

    /// <summary>It never has a choice: one way for each symbol, and none that is free.</summary>
    public bool Single => Moves.All(m => m.On.Count > 0) && Enumerable.Range(0, _states.Count).All(s =>
        Moves.Where(m => m.From == s).SelectMany(m => m.On).Where(o => !IsAny(o)).SelectMany(o => IsRange(o) ? Enumerable.Range(o[0], o[2] - o[0] + 1).Select(c => ((char)c).ToString()) : new[] { o }).GroupBy(o => o).All(g => g.Count() == 1)
        && Moves.Count(m => m.From == s && m.On.Any(IsAny)) <= 1);

    /// <summary>The states that can be reached without reading anything, with the ways to them.</summary>
    private (List<int> States, List<int> Taken) Freely(IEnumerable<int> from)
    {
        var there = from.Distinct().ToList();
        var taken = new List<int>();
        for (int i = 0; i < there.Count; i++)
            for (int k = 0; k < Moves.Count; k++)
                if (Moves[k].From == there[i] && Moves[k].On.Count == 0)
                {
                    if (!taken.Contains(k)) taken.Add(k);
                    if (!there.Contains(Moves[k].To)) there.Add(Moves[k].To);
                }
        there.Sort();
        return (there, taken);
    }

    /// <summary>Reads an input from the start, symbol by symbol. Where there is no way for a symbol it stops: refused.</summary>
    public AutoRun Run(IReadOnlyList<string> input)
    {
        var (now, free) = Freely(new[] { Start });
        var first = now;
        var steps = new List<AutoStep>();
        foreach (var symbol in input)
        {
            var taken = now.SelectMany(s => Out(s, symbol)).Distinct().ToList();
            var (after, more) = Freely(taken.Select(k => Moves[k].To));
            steps.Add(new AutoStep(symbol, now, taken.Concat(more).ToList(), after));
            if (after.Count == 0) return new AutoRun(input, first, free, steps, false, $"there is no way for \"{symbol}\" from {Named(now)}");
            now = after;
        }
        var good = now.Where(Accept.Contains).ToList();
        return new AutoRun(input, first, free, steps, good.Count > 0, good.Count > 0 ? $"{Named(good)} is an accepting state" : now.Count == 1 ? $"{Named(now)} is not an accepting state" : now.Count == 2 ? $"neither {_states[now[0]]} nor {_states[now[1]]} is an accepting state" : $"none of {LanesFamily.Listed(now.Select(k => _states[k]).ToList())} is an accepting state");
    }

    public string Named(IReadOnlyList<int> states) => states.Count switch { 0 => "", 1 => _states[states[0]], _ => string.Join(", ", states.SkipLast(1).Select(k => _states[k])) + " or " + _states[states[^1]] };

    /// <summary>The states that no input can ever reach.</summary>
    public IReadOnlyList<string> Lost()
    {
        var seen = new HashSet<int> { Start };
        for (bool more = true; more;) { more = false; foreach (var m in Moves) if (seen.Contains(m.From) && seen.Add(m.To)) more = true; }
        return Enumerable.Range(0, _states.Count).Where(k => !seen.Contains(k)).Select(k => _states[k]).ToList();
    }

    // ------------------------------------------------------------------ where the states stand

    /// <summary>
    /// A place for each state on a grid of columns and rows: the start first, the others in the order they are reached, as few
    /// ways as possible crossing each other or running over a state. Always the same for the same machine.
    /// </summary>
    public (int Column, int Row)[] Places(int columns, int rows)
    {
        int n = _states.Count;
        var ways = Moves.Where(m => m.From != m.To).Select(m => (A: Math.Min(m.From, m.To), B: Math.Max(m.From, m.To))).Distinct().ToList();
        var forward = Moves.Where(m => m.From != m.To).Select(m => (m.From, m.To)).Distinct().ToList();
        // How many ways each state is from the start.
        var depth = Enumerable.Repeat(-1, n).ToArray();
        var queue = new Queue<int>();
        depth[Start] = 0;
        queue.Enqueue(Start);
        while (queue.Count > 0)
        {
            int s = queue.Dequeue();
            foreach (var (f, t) in forward) if (f == s && depth[t] < 0) { depth[t] = depth[s] + 1; queue.Enqueue(t); }
        }
        int deepest = Math.Max(1, depth.Max());
        for (int k = 0; k < n; k++) if (depth[k] < 0) depth[k] = deepest;
        while (columns * rows < n) rows++;

        double Cost((int C, int R)[] p)
        {
            double cost = 0;
            for (int i = 0; i < ways.Count; i++)
            {
                var (a, b) = (p[ways[i].A], p[ways[i].B]);
                double far = Math.Sqrt((a.C - b.C) * (a.C - b.C) + (a.R - b.R) * (a.R - b.R) * 0.7);
                cost += 6 * far * far;
                for (int j = i + 1; j < ways.Count; j++)
                    if (ways[j].A != ways[i].A && ways[j].B != ways[i].B && ways[j].A != ways[i].B && ways[j].B != ways[i].A && Cross(a, b, p[ways[j].A], p[ways[j].B])) cost += 60;
                for (int k = 0; k < n; k++) if (k != ways[i].A && k != ways[i].B && Over(p[k], a, b)) cost += 45;
            }
            // Read from the start on: a way that is new goes forward.
            foreach (var (f, t) in forward) if (depth[t] > depth[f] && p[t].C <= p[f].C) cost += p[t].C < p[f].C ? 26 : 9;
            for (int k = 0; k < n; k++) { if (p[k].C < p[Start].C) cost += 60; cost += Math.Abs(p[k].R - (rows - 1) / 2.0) * 1.4; }
            cost += Math.Abs(p[Start].R - (rows - 1) / 2.0) * 3;
            return cost;
        }

        (int, int)[]? best = null;
        double least = double.PositiveInfinity;
        for (int seed = 0; seed < 14; seed++)
        {
            // By depth first, each round with the rows in another order.
            var free = Enumerable.Range(0, columns).SelectMany(c => Enumerable.Range(0, rows).Select(r => (C: c, R: r))).ToList();
            var p = new (int C, int R)[n];
            foreach (int k in Enumerable.Range(0, n).OrderBy(k => depth[k]).ThenBy(k => ByHand.Noise(seed, k)))
            {
                var spot = free.OrderBy(f => Math.Abs(f.C - Math.Min(columns - 1, depth[k])) * 4 + Math.Abs(f.R - (rows - 1) / 2.0) + ByHand.Noise(seed + 77, f.C * 31 + f.R) * 0.4).First();
                p[k] = spot;
                free.Remove(spot);
            }
            double now = Cost(p);
            for (bool better = true; better;)
            {
                better = false;
                for (int k = 0; k < n; k++)
                    for (int c = 0; c < columns; c++)
                        for (int r = 0; r < rows; r++)
                        {
                            if (p[k] == (c, r)) continue;
                            int other = Array.IndexOf(p, (c, r));
                            var was = p[k];
                            p[k] = (c, r);
                            if (other >= 0) p[other] = was;
                            double then = Cost(p);
                            if (then < now - 1e-9) { now = then; better = true; continue; }
                            p[k] = was;
                            if (other >= 0) p[other] = (c, r);
                        }
            }
            if (now < least - 1e-9) (least, best) = (now, ((int, int)[])p.Clone());
        }
        return best!;
    }

    private static bool Cross((int C, int R) a, (int C, int R) b, (int C, int R) c, (int C, int R) d)
    {
        static int Side((int C, int R) a, (int C, int R) b, (int C, int R) p) => Math.Sign((b.C - a.C) * (p.R - a.R) - (b.R - a.R) * (p.C - a.C));
        return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
    }

    /// <summary>Whether a state stands (nearly) on the straight way between two others.</summary>
    internal static bool Over((double C, double R) p, (double C, double R) a, (double C, double R) b)
    {
        double dx = b.C - a.C, dy = b.R - a.R, whole = dx * dx + dy * dy, k = ((p.C - a.C) * dx + (p.R - a.R) * dy) / whole;
        if (k is <= 0.02 or >= 0.98) return false;
        double ox = a.C + dx * k - p.C, oy = a.R + dy * k - p.R;
        return ox * ox + oy * oy < 0.11;
    }
}
