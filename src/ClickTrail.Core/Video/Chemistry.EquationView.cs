using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A reaction: its two sides and its arrow; balanced step by step, with the atoms on both sides counted.</summary>
internal sealed class EquationView : ChemistryView
{
    public override string Name => "equation";
    public override string Takes => "balance count";
    public override bool In(Chemistry c) => c.Equation is not null;

    private static string Side(int count, ChemicalElement? e) => e is null ? $"a charge of {(count > 0 ? "+" : count < 0 ? "−" : "")}{Math.Abs(count)}" : count.ToString(CultureInfo.InvariantCulture);

    /// <summary>What is not the same on both sides, in words.</summary>
    internal static string Unevenness(ChemicalEquation e) => string.Join("; ", e.Uneven().Select(u => u.Element is { } x
        ? $"{x.Name.ToLowerInvariant()} ({x.Symbol}): {u.Left} before the arrow and {u.Right} after it" : $"charge: {Side(u.Left, null)[12..]} before the arrow and {Side(u.Right, null)[12..]} after it"));

    /// <summary>The numbers in front when it is balanced: its own when they are right already.</summary>
    internal static (IReadOnlyList<int>? Numbers, string? Why) Goal(ChemicalEquation e) => e.Uneven().Count == 0 ? (e.Numbers, null) : e.Balanced();

    public override IEnumerable<string> Problems(Chemistry c)
    {
        if (ChemicalEquation.Problem(c.Equation) is { } wrong) { yield return "\"equation\": " + wrong; yield break; }
        var e = ChemicalEquation.Parse(c.Equation!);
        var (goal, why) = Goal(e);
        if (goal is null)
        {
            yield return $"the equation {e.Shown} cannot be balanced: {why}. ({Unevenness(e)}.) Check its formulae.";
            yield break;
        }
        if (e.Uneven().Count > 0 && !c.Balance)
            yield return $"the equation does not balance: {Unevenness(e)}. Balanced it is {e.Short(goal)}; or show how with \"balance\": true.";
        if (e.Terms.Any(t => t.Formula.State is not null) && e.Terms.Any(t => t.Formula.State is null && !t.Formula.Electron))
            yield return $"some substances have a state and {e.Terms.First(t => t.Formula.State is null && !t.Formula.Electron).Formula.Shown} has none: give each its (s), (l), (g) or (aq), or none.";
        if (e.Terms.Count() > 8) yield return "an equation with more than 8 substances is too long for one picture.";
        if ((c.Balance || c.Count) && e.Elements.Count > 7) yield return "the atoms of more than 7 elements do not fit in one table: take \"balance\" and \"count\" out.";
        if (new[] { e.Over, e.Under }.Any(n => n.Length > 28)) yield return "what is written over an arrow is 28 letters at most.";
        foreach (var more in TooMany(c, StepCount(c, e, goal))) yield return more;
    }

    private static int StepCount(Chemistry c, ChemicalEquation e, IReadOnlyList<int> goal) => c.Balance ? e.Working(goal).Count + 2 : c.Count ? 4 : 3;

    public override string? Describe(Chemistry c)
    {
        var e = ChemicalEquation.Parse(c.Equation!);
        var goal = Goal(e).Numbers!;
        string shown = ChemicalEquation.Parse(e.Short(goal)).Shown;
        string needs = string.Join(" and ", new[] { e.Over, e.Under }.Where(n => n.Length > 0));
        return (c.Balance ? $"The equation is balanced step by step, with the atoms counted on both sides, and becomes {shown}." : $"The equation {shown}.") + (needs.Length > 0 ? $" Over the arrow stands {needs}." : "");
    }

    // ------------------------------------------------------------------------------------------------ the equation in a row

    /// <summary>The figures of an equation: each substance with its number, the plus signs and the arrow.</summary>
    internal sealed class Row
    {
        public List<Figure> Terms { get; } = new();
        /// <summary>Everything of one side, and of the arrow, to be shown together.</summary>
        public List<Figure> Left { get; } = new();
        public List<Figure> Arrow { get; } = new();
        public List<Figure> Right { get; } = new();
        public double Bottom { get; set; }
        public double Size { get; set; }
    }

    internal static string TermText(EquationTerm t, int number) => (number > 1 ? $"*{number}*" : "") + t.Formula.Marked;

    /// <summary>What stands after a formula, smaller: its state, and the arrow of a gas or a solid.</summary>
    private static string After(EquationTerm t) => (t.Formula.State is { } s ? $"({s})" : "") + (t.Sign.Length > 0 ? " " + t.Sign : "");

    /// <summary>Sets an equation in one or two lines (or more), as large as fits, its middle at the top given.</summary>
    /// <param name="widest">The largest number each substance gets in front: its place is kept from the start.</param>
    internal static Row Set(FigureSheet sheet, ChemicalEquation e, IReadOnlyList<int> first, IReadOnlyList<int> widest, double top, double room, double largest, double smallest = 38)
    {
        var made = new Row();
        var terms = e.Terms.ToList();
        string over = Note(e.Over), under = Note(e.Under);
        static string Note(string text) => text.Length == 0 ? "" : Marked(text);
        double Wide(int i, double size) => ChemText.Width(TermText(terms[i], widest[i]), size) + size * 0.12 + (After(terms[i]).Length > 0 ? ChemText.Width(After(terms[i]), size * 0.6, strong: false) + size * 0.1 : 0);
        double ArrowWide(double size) => Math.Max(size * 1.9, Math.Max(ChemText.Width(over, size * 0.46), ChemText.Width(under, size * 0.46)) + size * 0.9);
        // The tokens in order: a substance (0 and up), a plus (-1), the arrow (-2).
        var tokens = new List<int>();
        for (int i = 0; i < terms.Count; i++)
        {
            if (i == e.Left.Count) tokens.Add(-2);
            else if (i > 0) tokens.Add(-1);
            tokens.Add(i);
        }
        double Of(int token, double size) => token >= 0 ? Wide(token, size) : token == -1 ? size * 0.7 : ArrowWide(size);
        double Line(IEnumerable<int> line, double size) => line.Sum(t => Of(t, size)) + size * 0.34 * (line.Count() - 1);
        List<List<int>> lines = new() { tokens };
        double size = largest;
        for (; ; size -= 2)
        {
            int arrow = tokens.IndexOf(-2);
            if (Line(tokens, size) <= room) { lines = new() { tokens }; break; }
            var two = new List<List<int>> { tokens.Take(arrow).ToList(), tokens.Skip(arrow).ToList() };
            if (size <= largest * 0.74 && two.All(l => Line(l, size) <= room)) { lines = two; break; }
            if (size > smallest) continue;
            // Long ones: broken before a plus wherever a line is full.
            lines = new() { new() };
            foreach (int t in tokens)
            {
                if (lines[^1].Count > 0 && t < 0 && Line(lines[^1].Append(t).Concat(tokens.Skip(tokens.IndexOf(t) + 1).Take(1)), size) > room || t == -2 && lines[^1].Count > 0) lines.Add(new());
                lines[^1].Add(t);
            }
            break;
        }
        double step = size * (over.Length + under.Length > 0 ? 1.95 : 1.6), y = top;
        foreach (var line in lines)
        {
            double x = sheet.Width / 2 - Line(line, size) / 2;
            foreach (int t in line)
            {
                double w = Of(t, size);

                if (t == -2)
                {
                    double half = w / 2, h = size * 0.5, m = h / 2, tip = size * 0.2;
                    string data = e.BothWays
                        ? FormattableString.Invariant($"M0,{m - size * 0.09:0.#} L{w:0.#},{m - size * 0.09:0.#} L{w - tip:0.#},{m - size * 0.09 - tip * 0.8:0.#} M{w:0.#},{m + size * 0.09:0.#} L0,{m + size * 0.09:0.#} L{tip:0.#},{m + size * 0.09 + tip * 0.8:0.#}")
                        : FormattableString.Invariant($"M0,{m:0.#} L{w:0.#},{m:0.#} M{w - tip:0.#},{m - tip * 0.75:0.#} L{w:0.#},{m:0.#} L{w - tip:0.#},{m + tip * 0.75:0.#}");
                    made.Arrow.Add(sheet.Path(x + half, y + size * 0.06, w, h, data, w, h, "ink", "none", Math.Max(3, size * 0.06)));
                    if (over.Length > 0) made.Arrow.Add(Words(sheet, x + half, y - size * 0.46, w, over, size * 0.46, "ink", font: "regular"));
                    if (under.Length > 0) made.Arrow.Add(Words(sheet, x + half, y + size * 0.6, w, under, size * 0.46, "ink", font: "regular"));
                }
                else if (t == -1) made.Left.Add(sheet.Label(x + w / 2, y, w, "+", size, "soft"));
                else
                {
                    string after = After(terms[t]);
                    double tail = after.Length > 0 ? ChemText.Width(after, size * 0.6, strong: false) + size * 0.1 : 0;
                    var term = Words(sheet, x + w - tail, y, w - tail + size * 0.2, TermText(terms[t], first[t]), size, "ink", "right");
                    made.Terms.Add(term);
                    (t >= e.Left.Count ? made.Right : made.Left).Add(term);
                    // On the same line as the letters before it.
                    if (after.Length > 0) (t >= e.Left.Count ? made.Right : made.Left).Add(sheet.Label(x + w - tail + size * 0.08, y + size * 0.4 * 0.414, tail + 10, after, size * 0.6, "soft", "left"));
                }
                x += w + size * 0.34;
            }
            y += step;
        }
        // Plus signs go with their side: those before the arrow are the left one's.
        int seen = 0;
        foreach (var sign in made.Left.Where(f => f.Text == "+").OrderBy(f => f.Y).ThenBy(f => f.X).ToList())
        {
            if (seen++ < e.Left.Count - 1) continue;
            made.Left.Remove(sign);
            made.Right.Add(sign);
        }
        (made.Bottom, made.Size) = (y - step + size * 0.7 + (under.Length > 0 ? size * 0.3 : 0), size);
        return made;
    }

    // ------------------------------------------------------------------------------------------------ the picture

    public override ScenePlan Plan(Chemistry c, PlanInput input)
    {
        var e = ChemicalEquation.Parse(c.Equation!);
        var goal = Goal(e).Numbers!;
        var sheet = input.Tall ? new FigureSheet(900, 1100) : new FigureSheet();
        bool table = c.Balance || c.Count;
        var ones = goal.Select(_ => 1).ToList();
        double room = sheet.Width - (input.Tall ? 50 : 110);
        var row = Set(sheet, e, c.Balance ? ones : goal, goal, table ? input.Tall ? 170 : 150 : sheet.Height * 0.4, room, input.Tall ? 72 : 92);
        if (!c.Balance)
        {
            var at = Times(c, input, table ? 4 : 3);
            foreach (var f in row.Left) f.Show(at[0]);
            foreach (var f in row.Arrow) f.Show(at[1], f.Kind == FigureKind.Path ? "draw" : "fade", 0.6);
            foreach (var f in row.Right) f.Show(at[2]);
            for (int k = 0; k < 3; k++)
                if (Note(c, k) is { } note)
                {
                    var words = sheet.Label(sheet.Width / 2, row.Bottom + (table ? 20 : 90), sheet.Width - 120, note, 30, "soft", lines: 2);
                    words.Show(at[k]);
                    if (k + 1 < at.Length) words.Hide(at[k + 1]);
                }
            if (table) Counts(sheet, e, row.Bottom + (input.Tall ? 90 : 60), input.Tall).Show(at[3], e, goal, null, Note(c, 3) ?? "The same number of each atom on both sides.");
            return new FigurePlan(sheet) { Steps = at, End = at[^1] + 0.8 };
        }
        var working = e.Working(goal);
        var times = Times(c, input, working.Count + 2, 1.0);
        var counts = Counts(sheet, e, row.Bottom + (input.Tall ? 90 : 60), input.Tall);
        counts.Show(times[0], e, ones, working.Count > 0 ? times[1] : null, Note(c, 0) ?? "Count the atoms on both sides.");
        var now = ones.ToArray();
        var terms = e.Terms.ToList();
        for (int k = 0; k < working.Count; k++)
        {
            var (term, number, evens) = working[k];
            now[term] = number;
            double t = times[k + 1];
            row.Terms[term].Say(t, TermText(terms[term], number)).Pulse(t, 1.12);
            string also = evens is null ? "" : $": now {ChemicalEquation.Count(e.Left, now.Take(e.Left.Count).ToList(), evens)} {evens.Symbol} on both sides";
            counts.Change(t + 0.35, e, now, evens, k + 2 < times.Length ? times[k + 2] : null, Note(c, k + 1) is { } note ? Plain(note) : $"*{number}* in front of {terms[term].Formula.Marked}{also}.");
        }
        counts.Last(times[^1], Note(c, working.Count + 1) is { } last ? Plain(last) : e.Charged ? "Balanced: the atoms and the charges are the same on both sides." : "Balanced: the same number of each atom on both sides.");
        return new FigurePlan(sheet) { Steps = times, End = times[^1] + 0.8 };
    }

    private static CountTable Counts(FigureSheet sheet, ChemicalEquation e, double top, bool tall) => new(sheet, e, top, tall);

    /// <summary>The atoms of both sides in a small table: a column for each element, with a tick where they are the same.</summary>
    private sealed class CountTable
    {
        private readonly FigureSheet _sheet;
        private readonly List<ChemicalElement?> _columns;
        private readonly List<Figure> _still = new(), _left = new(), _right = new(), _ticks = new(), _crosses = new(), _marks = new();
        private readonly List<(double At, Figure Words)> _said = new();
        private readonly double _wordsY;
        private int[] _l = Array.Empty<int>(), _r = Array.Empty<int>();

        public CountTable(FigureSheet sheet, ChemicalEquation e, double top, bool tall)
        {
            _sheet = sheet;
            _columns = e.Elements.Select(x => (ChemicalElement?)x).ToList();
            if (e.Charged) _columns.Add(null);
            double first = tall ? 180 : 230, one = Math.Min(tall ? 140 : 170, (sheet.Width - 60 - first) / _columns.Count), high = Math.Min(94, (sheet.Height - top - 90) / 4);
            double w = first + one * _columns.Count, x0 = sheet.Width / 2 - w / 2;
            double Y(int row) => top + high * (row + 0.5);
            var head = sheet.Area(x0, top, w, high, "", "head", "none");
            head.Corner = 10;
            _still.Add(head);
            _still.Add(sheet.Line(x0, top + high * 2, x0 + w, top + high * 2));
            _still.Add(sheet.Line(x0, top + high * 3, x0 + w, top + high * 3));
            _still.Add(sheet.Label(x0 + 16, Y(1), first - 10, "Reactants", tall ? 27 : 30, "soft", "left"));
            _still.Add(sheet.Label(x0 + 16, Y(2), first - 10, "Products", tall ? 27 : 30, "soft", "left"));
            for (int k = 0; k < _columns.Count; k++)
            {
                double x = x0 + first + one * (k + 0.5);
                var mark = sheet.Box(x, top + high * 2, one - 10, high * 4 - 8, "", "none", "accent");
                (mark.Thick, mark.Corner) = (3, 10);
                _marks.Add(mark);
                _still.Add(sheet.Label(x, Y(0), one, _columns[k]?.Symbol ?? "charge", _columns[k] is null ? 27 : 38, "ink", font: "semibold"));
                _left.Add(sheet.Label(x, Y(1), one, "", 40, "ink", font: "semibold"));
                _right.Add(sheet.Label(x, Y(2), one, "", 40, "ink", font: "semibold"));
                _ticks.Add(sheet.Icon(x, Y(3), high * 0.5, "tick", "good"));
                _crosses.Add(sheet.Icon(x, Y(3), high * 0.42, "cross", "bad"));
            }
            _wordsY = top + high * 4 + (tall ? 44 : 30);
        }

        private static string Text(int count, ChemicalElement? e) => e is null && count != 0 ? (count > 0 ? "+" : "−") + Math.Abs(count) : count.ToString(CultureInfo.InvariantCulture);

        private (int[] L, int[] R) Of(ChemicalEquation e, IReadOnlyList<int> numbers)
        {
            var (l, r) = (numbers.Take(e.Left.Count).ToList(), numbers.Skip(e.Left.Count).ToList());
            return (_columns.Select(x => ChemicalEquation.Count(e.Left, l, x)).ToArray(), _columns.Select(x => ChemicalEquation.Count(e.Right, r, x)).ToArray());
        }

        public void Show(double t, ChemicalEquation e, IReadOnlyList<int> numbers, double? until, string words)
        {
            foreach (var f in _still) f.Show(t);
            (_l, _r) = Of(e, numbers);
            for (int k = 0; k < _columns.Count; k++)
            {
                _left[k].Text = Text(_l[k], _columns[k]);
                _right[k].Text = Text(_r[k], _columns[k]);
                _left[k].Show(t + 0.15);
                _right[k].Show(t + 0.3);
                bool same = _l[k] == _r[k];
                _ticks[k].Show(same ? t + 0.5 : 0, same ? "pop" : "none");
                _crosses[k].Show(same ? 0 : t + 0.5, same ? "none" : "fade");
                if (same) _crosses[k].Opacity = 0; else _ticks[k].Opacity = 0;
                _marks[k].Opacity = 0;
            }
            Say(t, words);
        }

        public void Change(double t, ChemicalEquation e, IReadOnlyList<int> numbers, ChemicalElement? evens, double? until, string words)
        {
            var (l, r) = Of(e, numbers);
            for (int k = 0; k < _columns.Count; k++)
            {
                if (l[k] != _l[k]) _left[k].Say(t, Text(l[k], _columns[k])).Pulse(t, 1.25);
                if (r[k] != _r[k]) _right[k].Say(t, Text(r[k], _columns[k])).Pulse(t, 1.25);
                bool was = _l[k] == _r[k], same = l[k] == r[k];
                if (was != same)
                {
                    _ticks[k].Fade(t + 0.3, same ? 1 : 0, 0.25);
                    _crosses[k].Fade(t + 0.3, same ? 0 : 1, 0.25);
                }
                if (evens is not null && _columns[k] == evens)
                {
                    _marks[k].Fade(t - 0.3, 1, 0.3);
                    if (until is { } end) _marks[k].Fade(end - 0.1, 0, 0.3);
                }
            }
            (_l, _r) = (l, r);
            Say(t - 0.35, words);
        }

        public void Last(double t, string words)
        {
            Say(t, words);
            for (int k = 0; k < _columns.Count; k++) _ticks[k].Pulse(t + 0.1 * k, 1.25);
        }

        private void Say(double t, string words)
        {
            if (_said.Count > 0) _said[^1].Words.Hide(t, 0.2);
            var made = Words(_sheet, _sheet.Width / 2, _wordsY, _sheet.Width - 60, words, 30, "ink", font: "regular", lines: _sheet.Width < 1000 ? 2 : 1);
            made.Show(t + 0.1);
            _said.Add((t, made));
        }
    }
}
