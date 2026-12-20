using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>
/// Tables that fill cell by cell (dynamic programming), call trees that grow as calls are made and pass their answers
/// back up, sets with regions lit, and maps of keys and values: their checks, their start, their steps and the
/// problems ClickTrail can solve by itself with every step shown.
/// </summary>
public static partial class Structures
{
    public const int MostRows = 12, MostColumns = 14, MostCalls = 40, MostPairs = 12, LongestCall = 16;
    /// <summary>Seconds for each cell filled or call made when a table or call tree solves by itself.</summary>
    public const double SolveSeconds = 0.7;

    /// <summary>A table's row and column labels: given, or made from what it solves.</summary>
    public static (List<string> Rows, List<string> Columns) TableShape(Structure s)
    {
        string Number(int i) => i.ToString(CultureInfo.InvariantCulture);
        if (s.Solve is SolveKind.Lcs or SolveKind.Edit && s.Texts is { Count: 2 } t)
            return (new[] { "" }.Concat(t[0].Select(c => c.ToString())).ToList(), new[] { "" }.Concat(t[1].Select(c => c.ToString())).ToList());
        if (s.Solve is SolveKind.Fibonacci && s.N is { } n && n >= 0)
            return (new List<string> { "F(n)" }, Enumerable.Range(0, n + 1).Select(Number).ToList());
        if (s.Solve is SolveKind.Factorial && s.N is { } m && m >= 0)
            return (new List<string> { "n!" }, Enumerable.Range(0, m + 1).Select(Number).ToList());
        int rows = Math.Max(s.Rows?.Count ?? 0, s.Cells?.Count ?? 0);
        int columns = Math.Max(s.Columns?.Count ?? 0, s.Cells is { Count: > 0 } cells ? cells.Max(r => r.Count) : 0);
        var rowLabels = (s.Rows ?? new()).Concat(Enumerable.Repeat("", Math.Max(0, rows - (s.Rows?.Count ?? 0)))).ToList();
        var columnLabels = (s.Columns ?? new()).Concat(Enumerable.Repeat("", Math.Max(0, columns - (s.Columns?.Count ?? 0)))).ToList();
        return (rowLabels, columnLabels);
    }

    /// <summary>How many calls a call tree that solves by itself makes.</summary>
    private static int CallsMade(SolveKind solve, int n, bool memo)
    {
        if (solve == SolveKind.Factorial) return Math.Max(1, n);
        if (memo) return n <= 1 ? 1 : 2 * n - 1;
        long a = 1, b = 1;   // calls(k) = 1 + calls(k - 1) + calls(k - 2), calls(0) = calls(1) = 1
        for (int k = 2; k <= n; k++) (a, b) = (b, 1 + a + b);
        return (int)Math.Min(int.MaxValue, b);
    }

    private static void TableProblems(Structure s, string at, List<string> problems)
    {
        bool table = s.Type == StructureKind.Table, calls = s.Type == StructureKind.Calls, sets = s.Type == StructureKind.Sets, map = s.Type == StructureKind.Map;
        string Kind() => s.Type switch { StructureKind.Table => "table", StructureKind.Calls => "call tree", StructureKind.Sets => "set diagram", _ => "map" };
        if ((table || calls || sets || map) && s.Items.Count > 0)
            problems.Add($"{at}: a {Kind()} takes no \"items\": " + s.Type switch
            {
                StructureKind.Table => "give \"rows\", \"columns\" and \"cells\", or \"solve\".",
                StructureKind.Calls => "its calls come with its steps, or with \"solve\".",
                StructureKind.Sets => "give \"sets\", each with its name and items.",
                _ => "give \"pairs\", each with its key and value.",
            });
        if (s.Solve is { } solve && s.Type != StructureKind.Graph && !IsGraphSolve(solve))
        {
            if (!table && !calls) problems.Add($"{at}: \"solve\" is for tables, call trees and graphs.");
            else if (s.Steps.Count > 0) problems.Add($"{at}: a {Kind()} that solves by itself takes no \"steps\".");
            else if (solve is SolveKind.Lcs or SolveKind.Edit)
            {
                if (calls) problems.Add($"{at}: \"{solve.ToString().ToLowerInvariant()}\" is solved in a table.");
                else if (s.Texts is not { Count: 2 } texts || texts.Any(x => x.Length == 0))
                    problems.Add($"{at}: \"{solve.ToString().ToLowerInvariant()}\" needs \"texts\": the two words to compare.");
                else if (texts[0].Length > MostRows - 1 || texts[1].Length > MostColumns - 1)
                    problems.Add($"{at}: the first word has up to {MostRows - 1} letters and the second up to {MostColumns - 1}, so that the table fits.");
            }
            else if (s.N is not { } n || n < 1)
                problems.Add($"{at}: \"{solve.ToString().ToLowerInvariant()}\" needs \"n\": the number to work out (1 or more).");
            else if (table && n > (solve == SolveKind.Fibonacci ? MostColumns - 1 : 12))
                problems.Add($"{at}: a table works out \"{solve.ToString().ToLowerInvariant()}\" up to n = {(solve == SolveKind.Fibonacci ? MostColumns - 1 : 12)}.");
            else if (calls && solve == SolveKind.Factorial && n > 12)
                problems.Add($"{at}: a call tree works out \"factorial\" up to n = 12.");
            else if (calls && CallsMade(solve, n, s.Memo) is var made && made > MostCalls)
                problems.Add($"{at}: fib({n}) makes {made} calls, too many to draw (up to {MostCalls}): use a smaller \"n\", or set \"memo\": true.");
        }
        if (s.SolveAt is not null && s.Solve is null) problems.Add($"{at}: \"solveAt\" needs \"solve\".");
        if (s.Texts is not null && s.Solve is not (SolveKind.Lcs or SolveKind.Edit)) problems.Add($"{at}: \"texts\" is for \"solve\": \"lcs\" or \"edit\".");
        if (s.N is not null && s.Solve is not (SolveKind.Fibonacci or SolveKind.Factorial)) problems.Add($"{at}: \"n\" is for \"solve\": \"fibonacci\" or \"factorial\".");
        if (s.Memo && !(calls && s.Solve == SolveKind.Fibonacci)) problems.Add($"{at}: \"memo\" is for a call tree that solves \"fibonacci\".");

        if (table)
        {
            var (rows, columns) = TableShape(s);
            if (s.Solve is null && (rows.Count == 0 || columns.Count == 0))
                problems.Add($"{at}: a table needs \"rows\" and \"columns\" (their labels), or \"cells\", or \"solve\".");
            if (rows.Count > MostRows || columns.Count > MostColumns)
                problems.Add($"{at}: a table has up to {MostRows} rows and {MostColumns} columns, so that its cells can be read.");
            foreach (var v in (s.Cells ?? new()).SelectMany(r => r).Concat(rows).Concat(columns).Where(v => v is { Length: > LongestValue }).Take(1))
                problems.Add($"{at}: \"{v}\" is too long for a cell (up to {LongestValue} characters).");
        }
        else if (s.Rows is not null || s.Columns is not null || s.Cells is not null)
            problems.Add($"{at}: \"rows\", \"columns\" and \"cells\" are for tables.");

        if (sets)
        {
            var list = s.Sets ?? new();
            if (list.Count is < 2 or > 3) problems.Add($"{at}: a set diagram shows two or three \"sets\".");
            if (list.Any(x => x.Name.Trim().Length == 0 || x.Name.Length > LongestValue || !x.Name.All(ch => char.IsLetterOrDigit(ch) || ch == '_')))
                problems.Add($"{at}: each set has a name of letters and digits, up to {LongestValue} characters.");
            if (list.GroupBy(x => x.Name).Any(g => g.Count() > 1)) problems.Add($"{at}: each set has its own name.");
            var all = list.SelectMany(x => x.Items).Distinct(StringComparer.Ordinal).ToList();
            if (all.Count > MostItems) problems.Add($"{at}: the sets hold up to {MostItems} items between them.");
            foreach (var v in all.Where(v => v.Length > LongestValue).Take(1)) problems.Add($"{at}: \"{v}\" is too long (up to {LongestValue} characters).");
        }
        else if (s.Sets is not null) problems.Add($"{at}: \"sets\" is for set diagrams (\"type\": \"sets\").");

        if (map)
        {
            var pairs = s.Pairs ?? new();
            if (pairs.Count > MostPairs) problems.Add($"{at}: a map shows up to {MostPairs} pairs.");
            foreach (var twice in pairs.GroupBy(x => x.Key, StringComparer.Ordinal).Where(g => g.Count() > 1).Take(1))
                problems.Add($"{at}: the key \"{twice.Key}\" is in the map twice: each key is there once.");
            foreach (var v in pairs.SelectMany(x => new[] { x.Key, x.Value }).Where(v => v.Length > LongestValue).Take(1))
                problems.Add($"{at}: \"{v}\" is too long (up to {LongestValue} characters).");
        }
        else if (s.Pairs is not null) problems.Add($"{at}: \"pairs\" is for maps.");
    }

    /// <summary>A table's cells, a set diagram's items or a map's pairs, before the scene starts.</summary>
    private static void StartOther(Structure s, Work w)
    {
        // A table's cells are numbered row by row from 0, which is also where each is in the items.
        w.Items.Clear();
        w.NextId = 0;
        if (s.Type == StructureKind.Table)
        {
            var (rows, columns) = TableShape(s);
            var cells = new string[rows.Count, columns.Count];
            for (int r = 0; r < rows.Count; r++)
                for (int c = 0; c < columns.Count; c++)
                    cells[r, c] = s.Cells is { } given && r < given.Count && c < given[r].Count ? given[r][c] ?? "" : "";
            string N(long v) => v.ToString(CultureInfo.InvariantCulture);
            switch (s.Solve)
            {
                case SolveKind.Lcs:
                    for (int r = 0; r < rows.Count; r++) cells[r, 0] = "0";
                    for (int c = 0; c < columns.Count; c++) cells[0, c] = "0";
                    break;
                case SolveKind.Edit:
                    for (int r = 0; r < rows.Count; r++) cells[r, 0] = N(r);
                    for (int c = 0; c < columns.Count; c++) cells[0, c] = N(c);
                    break;
                case SolveKind.Fibonacci when columns.Count > 1:
                    cells[0, 0] = "0";
                    cells[0, 1] = "1";
                    break;
                case SolveKind.Factorial when columns.Count > 0:
                    cells[0, 0] = "1";
                    break;
            }
            for (int r = 0; r < rows.Count; r++)
                for (int c = 0; c < columns.Count; c++)
                    w.Items.Add(new StructureItem(w.NextId++, cells[r, c]));
        }
        else if (s.Type == StructureKind.Sets)
            foreach (var v in (s.Sets ?? new()).SelectMany(x => x.Items).Distinct(StringComparer.Ordinal))
                w.Items.Add(new StructureItem(w.NextId++, v));
        else if (s.Type == StructureKind.Map)
            foreach (var pair in (s.Pairs ?? new()).GroupBy(x => x.Key, StringComparer.Ordinal).Select(g => g.First()))
            {
                var item = new StructureItem(w.NextId++, pair.Value);
                w.Items.Add(item);
                w.Keys[item.Id] = pair.Key;
            }
    }

    // ------------------------------------------------------------------ solving

    /// <summary>The steps of a table or call tree that solves by itself, each with its working.</summary>
    private static List<StructureStep> Solved(Structure s)
    {
        var steps = new List<StructureStep>();
        string N(long v) => v.ToString(CultureInfo.InvariantCulture);
        if (s.Type == StructureKind.Calls)
        {
            int n = s.N ?? 1;
            var known = new Dictionary<int, long>();
            int made = 0;
            long Fib(int k, string? caller)
            {
                string me = $"fib({k})";
                made++;
                steps.Add(new StructureStep { Call = me, Detail = caller is null ? $"call {me}" : $"{caller} calls {me}" });
                if (s.Memo && known.TryGetValue(k, out long remembered))
                {
                    steps.Add(new StructureStep { Return = N(remembered), FromMemory = true, Detail = $"{me} was worked out before: {remembered}" });
                    return remembered;
                }
                long result;
                if (k < 2)
                {
                    result = k;
                    steps.Add(new StructureStep { Return = N(result), Detail = $"{me} is {k}: it makes no more calls" });
                }
                else
                {
                    long a = Fib(k - 1, me), b = Fib(k - 2, me);
                    result = a + b;
                    steps.Add(new StructureStep { Return = N(result), Detail = $"{me} = fib({k - 1}) + fib({k - 2}) = {a} + {b} = {result}" });
                }
                known[k] = result;
                return result;
            }
            long Fact(int k, string? caller)
            {
                string me = $"fact({k})";
                made++;
                steps.Add(new StructureStep { Call = me, Detail = caller is null ? $"call {me}" : $"{caller} calls {me}" });
                if (k <= 1)
                {
                    steps.Add(new StructureStep { Return = "1", Detail = $"{me} is 1: it makes no more calls" });
                    return 1;
                }
                long below = Fact(k - 1, me), result = k * below;
                steps.Add(new StructureStep { Return = N(result), Detail = $"{me} = {k} × fact({k - 1}) = {k} × {below} = {result}" });
                return result;
            }
            long answer = s.Solve == SolveKind.Factorial ? Fact(n, null) : Fib(n, null);
            string name = s.Solve == SolveKind.Factorial ? $"fact({n})" : $"fib({n})";
            steps.Add(new StructureStep { Detail = $"{name} = {answer}, after {made} call{(made == 1 ? "" : "s")}" });
            return steps;
        }

        // Tables.
        var (rows, columns) = TableShape(s);
        int width = columns.Count;
        int Place(int r, int c) => r * width + c;
        StructureStep Fill(int r, int c, long v, string detail, params (int R, int C)[] from) => new()
        {
            Fill = new TableFill { Row = r, Column = c, Value = N(v), From = from.Select(x => new List<int> { x.R, x.C }).ToList() },
            Detail = detail,
        };
        switch (s.Solve)
        {
            case SolveKind.Lcs or SolveKind.Edit:
            {
                string a = s.Texts![0], b = s.Texts[1];
                bool lcs = s.Solve == SolveKind.Lcs;
                var t = new long[a.Length + 1, b.Length + 1];
                for (int i = 0; i <= a.Length; i++) t[i, 0] = lcs ? 0 : i;
                for (int j = 0; j <= b.Length; j++) t[0, j] = lcs ? 0 : j;
                for (int i = 1; i <= a.Length; i++)
                    for (int j = 1; j <= b.Length; j++)
                    {
                        char x = a[i - 1], y = b[j - 1];
                        long diagonal = t[i - 1, j - 1], up = t[i - 1, j], left = t[i, j - 1];
                        if (x == y)
                        {
                            t[i, j] = lcs ? diagonal + 1 : diagonal;
                            steps.Add(Fill(i, j, t[i, j], lcs
                                ? $"{x} and {y} match: 1 + the cell up and to the left = {t[i, j]}"
                                : $"{x} and {y} match: the same as the cell up and to the left = {t[i, j]}", (i - 1, j - 1)));
                        }
                        else if (lcs)
                        {
                            t[i, j] = Math.Max(up, left);
                            steps.Add(Fill(i, j, t[i, j], $"{x} and {y} differ: the larger of the cell above ({up}) and the cell to the left ({left}) = {t[i, j]}", (i - 1, j), (i, j - 1)));
                        }
                        else
                        {
                            t[i, j] = 1 + Math.Min(diagonal, Math.Min(up, left));
                            steps.Add(Fill(i, j, t[i, j], $"{x} and {y} differ: 1 + the smallest of the three cells before ({diagonal}, {up}, {left}) = {t[i, j]}",
                                (i - 1, j - 1), (i - 1, j), (i, j - 1)));
                        }
                    }
                // The way back from the last cell, lit, with the answer.
                var path = new List<int>();
                var letters = new StringBuilder();
                int p = a.Length, q = b.Length;
                while (lcs ? p > 0 && q > 0 : p > 0 || q > 0)
                {
                    path.Add(Place(p, q));
                    if (p > 0 && q > 0 && a[p - 1] == b[q - 1]) { letters.Insert(0, a[p - 1]); p--; q--; }
                    else if (lcs) { if (t[p - 1, q] >= t[p, q - 1]) p--; else q--; }
                    // Edit distance: back along the change that gave this cell its value.
                    else if (p > 0 && q > 0 && t[p, q] == t[p - 1, q - 1] + 1) { p--; q--; }
                    else if (p > 0 && t[p, q] == t[p - 1, q] + 1) p--;
                    else q--;
                }
                if (!lcs) path.Add(Place(0, 0));
                steps.Add(new StructureStep
                {
                    Mark = path,
                    Detail = lcs ? $"the longest common subsequence is \"{letters}\": {letters.Length} letter{(letters.Length == 1 ? "" : "s")}"
                        : $"\"{a}\" becomes \"{b}\" in {t[a.Length, b.Length]} change{(t[a.Length, b.Length] == 1 ? "" : "s")}",
                });
                break;
            }
            case SolveKind.Fibonacci:
            {
                int n = s.N ?? 1;
                var f = new long[n + 1];
                if (n >= 1) f[1] = 1;
                for (int i = 2; i <= n; i++)
                {
                    f[i] = f[i - 1] + f[i - 2];
                    steps.Add(Fill(0, i, f[i], $"F({i}) = F({i - 1}) + F({i - 2}) = {f[i - 1]} + {f[i - 2]} = {f[i]}", (0, i - 1), (0, i - 2)));
                }
                steps.Add(new StructureStep { Mark = new() { Place(0, n) }, Detail = $"F({n}) = {f[n]}" });
                break;
            }
            case SolveKind.Factorial:
            {
                int n = s.N ?? 1;
                long f = 1;
                for (int i = 1; i <= n; i++)
                {
                    long before = f;
                    f *= i;
                    steps.Add(Fill(0, i, f, $"{i}! = {i} × {i - 1}! = {i} × {before} = {f}", (0, i - 1)));
                }
                steps.Add(new StructureStep { Mark = new() { Place(0, n) }, Detail = $"{n}! = {f}" });
                break;
            }
        }
        return steps;
    }

    // ------------------------------------------------------------------ sets

    /// <summary>
    /// The regions an expression lights, one bit for each region (a region is the sets an item is in, as bits), and the
    /// expression as it is shown (∪, ∩, ∖, △). Names are joined by | (union), &amp; (both), - (but not) and ^ (one but
    /// not both), worked out from left to right; brackets group.
    /// </summary>
    public static bool TryRegions(IReadOnlyList<string> names, string expression, out int regions, out string shown, out string? problem)
    {
        regions = 0;
        shown = "";
        problem = null;
        var tokens = new List<string>();
        for (int i = 0; i < expression.Length;)
        {
            char ch = expression[i];
            if (char.IsWhiteSpace(ch)) { i++; continue; }
            string? op = ch switch
            {
                '|' or '∪' => "|",
                '&' or '∩' => "&",
                '-' or '−' or '∖' or '\\' => "-",
                '^' or '△' or '∆' => "^",
                '(' or ')' => ch.ToString(),
                _ => null,
            };
            if (op is not null) { tokens.Add(op); i++; continue; }
            int start = i;
            while (i < expression.Length && (char.IsLetterOrDigit(expression[i]) || expression[i] == '_')) i++;
            if (i == start) { problem = $"\"light\" has \"{ch}\", which is not a set's name or | & - ^."; return false; }
            string name = expression[start..i];
            if (!names.Contains(name)) { problem = $"\"light\" names \"{name}\", but the sets are {string.Join(" and ", names)}."; return false; }
            tokens.Add(name);
        }
        int at = 0;
        var text = new StringBuilder();
        Func<int, bool>? Term()
        {
            if (at >= tokens.Count) return null;
            string t = tokens[at++];
            if (t == "(")
            {
                text.Append('(');
                var inner = Expr();
                if (inner is null || at >= tokens.Count || tokens[at] != ")") return null;
                at++;
                text.Append(')');
                return inner;
            }
            int k = names.ToList().IndexOf(t);
            if (k < 0) return null;
            text.Append(t);
            return r => (r & (1 << k)) != 0;
        }
        Func<int, bool>? Expr()
        {
            var left = Term();
            while (left is not null && at < tokens.Count && tokens[at] is "|" or "&" or "-" or "^")
            {
                string op = tokens[at++];
                text.Append(op switch { "|" => " ∪ ", "&" => " ∩ ", "-" => " ∖ ", _ => " △ " });
                var right = Term();
                if (right is null) return null;
                var l = left;
                left = op switch
                {
                    "|" => r => l(r) || right(r),
                    "&" => r => l(r) && right(r),
                    "-" => r => l(r) && !right(r),
                    _ => r => l(r) != right(r),
                };
            }
            return left;
        }
        var whole = Expr();
        if (whole is null || at != tokens.Count)
        {
            problem = "\"light\" could not be read: write set names joined by | (union), & (both), - (but not) or ^ (one but not both), as in \"A & B\".";
            return false;
        }
        for (int r = 1; r < 1 << names.Count; r++) if (whole(r)) regions |= 1 << r;
        shown = text.ToString();
        return true;
    }

    /// <summary>The region an item is in: one bit for each set that holds it.</summary>
    public static int RegionOf(Structure s, string item)
    {
        int region = 0;
        var sets = s.Sets ?? new();
        for (int k = 0; k < sets.Count; k++) if (sets[k].Items.Contains(item)) region |= 1 << k;
        return region;
    }

    // ------------------------------------------------------------------ one step

    private static void OtherStep(Structure s, Work w, StructureStep step, StructureState before,
        List<(StructureAction, StructureState, StructureState, IReadOnlyList<int>)> moves, Action<string> problem)
    {
        var last = before;
        void Emit(StructureAction a, params int[] ids)
        {
            var now = w.Snap();
            moves.Add((a, last, now, ids));
            last = now;
        }
        var named = new List<string>();
        void Name(bool set, string name) { if (set) named.Add(name); }
        Name(step.Compare is not null, "compare"); Name(step.Swap is not null, "swap"); Name(step.Pointers is not null, "pointers");
        Name(step.Done is not null, "done"); Name(step.Set is not null, "set");
        Name(step.Push is not null, "push"); Name(step.Pop, "pop"); Name(step.Enqueue is not null, "enqueue"); Name(step.Dequeue, "dequeue");
        Name(step.Insert is not null, "insert"); Name(step.Delete is not null, "delete"); Name(step.Reverse, "reverse");
        Name(step.Add is not null, "add"); Name(step.Find is not null, "find"); Name(step.Remove is not null, "remove");
        Name(step.Build, "build"); Name(step.RotateLeft is not null, "rotateLeft"); Name(step.RotateRight is not null, "rotateRight");
        Name(step.Fill is not null, "fill"); Name(step.Call is not null, "call"); Name(step.Return is not null, "return");
        Name(step.Light is not null, "light"); Name(step.Put is not null, "put"); Name(step.Get is not null, "get");
        var (kind, allowed) = s.Type switch
        {
            StructureKind.Table => ("table", new[] { "fill" }),
            StructureKind.Calls => ("call tree", new[] { "call", "return" }),
            StructureKind.Sets => ("set diagram", new[] { "light" }),
            _ => ("map", new[] { "put", "get", "remove" }),
        };
        foreach (var n in named.Where(n => !allowed.Contains(n)).Take(1))
            problem($"\"{n}\" is not for a {kind}: its steps are {string.Join(", ", allowed.Select(a => $"\"{a}\""))} and \"note\".");
        int changes = named.Count(allowed.Contains);
        if (changes > 1) problem($"one change at a time: {string.Join(", ", allowed.Select(a => $"\"{a}\""))}.");
        if (named.Count == 0 && step.Note is null && step.Detail is null && step.Mark is null)
            problem($"it does nothing: give it {string.Join(", ", allowed.Select(a => $"\"{a}\""))} or a note.");

        // Sets keep their lit regions until something else is lit.
        if (s.Type == StructureKind.Sets)
            foreach (var item in w.Items) if ((w.Regions & (1 << RegionOf(s, item.Value))) != 0) w.Lit.Add(item.Id);
        if (changes != 1)
        {
            // Cells marked (a table's answer), or only a note.
            var marked = new List<int>();
            foreach (int i in step.Mark ?? new())
                if (i >= 0 && i < w.Items.Count) { w.Lit.Add(w.Items[i].Id); marked.Add(w.Items[i].Id); }
                else problem($"\"mark\" names place {i}, but there are places 0 to {w.Items.Count - 1}.");
            Emit(StructureAction.Show, marked.ToArray());
            return;
        }

        switch (s.Type)
        {
            case StructureKind.Table:
            {
                var fill = step.Fill!;
                var (rows, columns) = TableShape(s);
                bool Inside(int r, int c) => r >= 0 && r < rows.Count && c >= 0 && c < columns.Count;
                if (!Inside(fill.Row, fill.Column)) { problem($"\"fill\" names row {fill.Row}, column {fill.Column}, but the table has rows 0 to {rows.Count - 1} and columns 0 to {columns.Count - 1}."); break; }
                if (fill.Value.Length > LongestValue) { problem($"\"{fill.Value}\" is too long for a cell (up to {LongestValue} characters)."); break; }
                var from = new List<int>();
                foreach (var cell in fill.From ?? new())
                {
                    if (cell.Count != 2 || !Inside(cell[0], cell[1])) { problem($"\"from\" names a cell as [row, column], inside the table."); continue; }
                    from.Add(cell[0] * columns.Count + cell[1]);
                }
                int id = fill.Row * columns.Count + fill.Column;
                w.Items[id] = w.Items[id] with { Value = fill.Value };
                Emit(StructureAction.Fill, new[] { id }.Concat(from).ToArray());
                break;
            }
            case StructureKind.Calls when step.Call is { } call:
            {
                if (call.Length > LongestCall) { problem($"\"{call}\" is too long (up to {LongestCall} characters)."); break; }
                if (w.Items.Count >= MostCalls) { problem($"more than {MostCalls} calls: too many to draw."); break; }
                if (w.Items.Count > 0 && w.Head < 0) { problem("the first call has returned already: a new call has no caller."); break; }
                var item = new StructureItem(w.NextId++, call);
                string? caller = w.Head >= 0 ? w.Items.First(x => x.Id == w.Head).Value : null;
                w.Items.Add(item);
                w.Callers[item.Id] = w.Head;
                w.Head = item.Id;
                w.Detail ??= caller is null ? $"call {call}" : $"{caller} calls {call}";
                Emit(StructureAction.Call, item.Id);
                break;
            }
            case StructureKind.Calls:
            {
                string value = step.Return!;
                if (w.Head < 0) { problem("\"return\" with no call under way."); break; }
                if (value.Length > LongestValue) { problem($"\"{value}\" is too long (up to {LongestValue} characters)."); break; }
                int id = w.Head;
                w.Results[id] = value;
                w.Done.Add(id);
                if (step.FromMemory) w.Remembered.Add(id);
                w.Head = w.Callers.GetValueOrDefault(id, -1);
                w.Detail ??= $"{w.Items.First(x => x.Id == id).Value} returns {value}";
                Emit(StructureAction.Return, id);
                break;
            }
            case StructureKind.Sets:
            {
                var names = (s.Sets ?? new()).Select(x => x.Name).ToList();
                if (!TryRegions(names, step.Light!, out int regions, out string shown, out string? error)) { problem(error!); break; }
                w.Regions = regions;
                w.Lit.Clear();
                var lit = w.Items.Where(x => (regions & (1 << RegionOf(s, x.Value))) != 0).ToList();
                foreach (var item in lit) w.Lit.Add(item.Id);
                w.Detail = $"{shown} = {{ {string.Join(", ", lit.Select(x => x.Value))} }}".Replace("{  }", "{ }");
                Emit(StructureAction.Show, lit.Select(x => x.Id).ToArray());
                break;
            }
            default:
            {
                string name = s.Name is { Length: > 0 } given ? given : "map";
                if (step.Put is { } put)
                {
                    if (put.Key.Length > LongestValue || put.Value.Length > LongestValue) { problem($"a key or value is up to {LongestValue} characters."); break; }
                    var there = w.Items.FirstOrDefault(x => w.Keys.GetValueOrDefault(x.Id) == put.Key);
                    if (there is not null)
                    {
                        int at = w.Items.IndexOf(there);
                        w.Items[at] = there with { Value = put.Value };
                        w.Detail = $"{name}[{Shown(put.Key)}] changes from {Shown(there.Value)} to {Shown(put.Value)}";
                        Emit(StructureAction.Set, there.Id);
                    }
                    else
                    {
                        if (w.Items.Count >= MostPairs) { problem($"more than {MostPairs} pairs."); break; }
                        var item = new StructureItem(w.NextId++, put.Value);
                        w.Items.Add(item);
                        w.Keys[item.Id] = put.Key;
                        w.Detail = $"{name}[{Shown(put.Key)}] = {Shown(put.Value)}: a new pair";
                        Emit(StructureAction.Insert, item.Id);
                    }
                }
                else
                {
                    string key = step.Get ?? step.Remove!;
                    var found = w.Items.FirstOrDefault(x => w.Keys.GetValueOrDefault(x.Id) == key);
                    if (step.Remove is not null)
                    {
                        if (found is null) { problem($"the key \"{key}\" is not in the map, so it cannot be taken out."); break; }
                        w.Items.Remove(found);
                        w.Keys.Remove(found.Id);
                        w.Detail = $"{Shown(key)} and its value are taken out";
                        Emit(StructureAction.Delete, found.Id);
                    }
                    else if (found is null)
                    {
                        w.Detail = $"{Shown(key)} is not a key in {name}";
                        Emit(StructureAction.Show);
                    }
                    else
                    {
                        w.Lit.Add(found.Id);
                        w.Detail = $"{name}[{Shown(key)}] is {Shown(found.Value)}";
                        Emit(StructureAction.Show, found.Id);
                    }
                }
                break;
            }
        }
    }
}
