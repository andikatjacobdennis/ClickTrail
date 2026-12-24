using System.Globalization;
using System.Numerics;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>One substance of an equation, with the number in front of it.</summary>
/// <param name="Number">The number in front; 1 is not written.</param>
/// <param name="Sign">↑ for a gas given off, ↓ for a solid that forms; empty for neither.</param>
public sealed record EquationTerm(int Number, ChemicalFormula Formula, string Sign = "");

/// <summary>
/// A reaction in the short notation: <c>2H2 + O2 -&gt; 2H2O</c>. The arrow is <c>-&gt;</c>, or <c>&lt;=&gt;</c> for one that goes both
/// ways; what the reaction needs is written in square brackets after it (<c>-&gt;[heat]</c>, <c>-&gt;[Fe][450 °C]</c>: over and under it).
/// </summary>
public sealed record ChemicalEquation(IReadOnlyList<EquationTerm> Left, IReadOnlyList<EquationTerm> Right, bool BothWays = false, string Over = "", string Under = "")
{
    public IEnumerable<EquationTerm> Terms => Left.Concat(Right);

    private static readonly string[] Arrows = { "<=>", "<->", "⇌", "⇄", "↔", "-->", "->", "→", "⟶" };

    /// <summary>True when a text has the arrow of a reaction.</summary>
    public static bool Is(string text) => Arrows.Any(a => text.Contains(a, StringComparison.Ordinal));

    public static ChemicalEquation Parse(string text)
    {
        var arrow = Arrows.Select(a => (Sign: a, At: text.IndexOf(a, StringComparison.Ordinal))).Where(a => a.At >= 0).OrderBy(a => a.At).ThenByDescending(a => a.Sign.Length).FirstOrDefault();
        if (arrow.Sign is null) throw new ChemistryException($"\"{text}\" has no arrow: write 2H2 + O2 -> 2H2O (or <=> for a reaction that goes both ways).");
        string left = text[..arrow.At], right = text[(arrow.At + arrow.Sign.Length)..].TrimStart();
        var notes = new List<string>();
        while (notes.Count < 2 && right.StartsWith('[') && right.IndexOf(']', StringComparison.Ordinal) is > 0 and var end && !(notes.Count == 0 && Try(right) && !Try(right[(end + 1)..])))
        {
            notes.Add(right[1..end].Trim());
            right = right[(end + 1)..].TrimStart();
        }
        if (Is(right)) throw new ChemistryException($"\"{text}\" has more than one arrow: show one reaction at a time.");
        var a = Side(left, text, "before");
        var b = Side(right, text, "after");
        return new ChemicalEquation(a, b, arrow.Sign is "<=>" or "<->" or "⇌" or "⇄" or "↔", notes.ElementAtOrDefault(0) ?? "", notes.ElementAtOrDefault(1) ?? "");

        // "[Cu(NH3)4]^2+ …" after the arrow is a substance, "[heat] …" is not.
        static bool Try(string side) { try { return Side(side, side, "after").Count > 0; } catch (ChemistryException) { return false; } }
    }

    /// <summary>Substances with a plus between them, without an arrow.</summary>
    internal static IReadOnlyList<EquationTerm> Sum(string text) => Side(text, text, "in");

    public static string? Problem(string? text)
    {
        try { Parse(text ?? ""); return null; }
        catch (ChemistryException ex) { return ex.Message; }
    }

    private static List<EquationTerm> Side(string side, string whole, string which)
    {
        var made = new List<EquationTerm>();
        int from = 0;
        for (int i = 0; i <= side.Length; i++)
        {
            if (i < side.Length)
            {
                if (side[i] != '+') continue;
                // A plus that stands right after a formula, with a space, a state or the end after it, is a charge.
                bool tight = i > 0 && !char.IsWhiteSpace(side[i - 1]);
                if (tight && side[i - 1] is '^' or '⁺') continue;
                if (tight && side.LastIndexOf('^', i) is >= 0 and var up && side[(up + 1)..i].All(char.IsAsciiDigit)) continue;
                string next = side[(i + 1)..];
                if (tight && (next.Length == 0 || char.IsWhiteSpace(next[0]) && (next.TrimStart().StartsWith('+') || next.TrimStart().Length == 0) || new[] { "(s)", "(l)", "(g)", "(aq)" }.Any(s => next.StartsWith(s, StringComparison.Ordinal)))) continue;
            }
            string term = side[from..i].Trim();
            from = i + 1;
            if (term.Length == 0) throw new ChemistryException($"\"{whole.Trim()}\": a substance is missing {(made.Count == 0 && i >= side.Length ? which + " the arrow" : "beside a +")}.");
            made.Add(Term(term));
        }
        return made;
    }

    /// <summary>One substance with its number and its sign: "2H2O(l)", "CO2 ↑".</summary>
    internal static EquationTerm Term(string term)
    {
        string t = term, sign = "";
        foreach (var (mark, arrow) in new[] { ("↑", "↑"), ("↓", "↓"), (" ^", "↑"), (" v", "↓") })
            if (t.EndsWith(mark, StringComparison.Ordinal)) (t, sign) = (t[..^mark.Length].TrimEnd(), arrow);
        int figures = t.TakeWhile(char.IsAsciiDigit).Count(), number = 1;
        if (figures > 0)
        {
            if (figures > 4 || !int.TryParse(t[..figures], NumberStyles.None, CultureInfo.InvariantCulture, out number) || number == 0) throw new ChemistryException($"\"{term}\": {t[..figures]} is not a number that can stand in front.");
            t = t[figures..].TrimStart();
            if (t.Length == 0) throw new ChemistryException($"\"{term}\" is a number with no substance after it; a charge goes after ^, its number first: Fe^3+.");
        }
        return new EquationTerm(number, ChemicalFormula.Parse(t), sign);
    }

    // ------------------------------------------------------------------------------------------------ counting and balancing

    /// <summary>The elements of the reaction, in the order they are met.</summary>
    public IReadOnlyList<ChemicalElement> Elements => Terms.SelectMany(t => t.Formula.Atoms.Select(a => a.Element)).Distinct().ToList();

    /// <summary>Whether anything in it has a charge: the charges have to be the same on both sides too.</summary>
    public bool Charged => Terms.Any(t => t.Formula.Charge != 0);

    /// <summary>How many atoms of an element (null: how much charge) a side has with these numbers in front.</summary>
    public static int Count(IReadOnlyList<EquationTerm> side, IReadOnlyList<int> numbers, ChemicalElement? element) =>
        side.Select((t, i) => numbers[i] * (element is null ? t.Formula.Charge : t.Formula.Atoms.Where(a => a.Element == element).Sum(a => a.Count))).Sum();

    public IReadOnlyList<int> Numbers => Terms.Select(t => t.Number).ToList();

    /// <summary>What is not the same on both sides with these numbers in front; empty when it is balanced.</summary>
    public IReadOnlyList<(ChemicalElement? Element, int Left, int Right)> Uneven(IReadOnlyList<int>? numbers = null)
    {
        numbers ??= Numbers;
        var (l, r) = (numbers.Take(Left.Count).ToList(), numbers.Skip(Left.Count).ToList());
        return Elements.Select(e => (ChemicalElement?)e).Concat(Charged ? new ChemicalElement?[] { null } : Array.Empty<ChemicalElement?>())
            .Select(e => (e, Count(Left, l, e), Count(Right, r, e))).Where(x => x.Item2 != x.Item3).ToList();
    }

    /// <summary>The smallest whole numbers that balance it; or why there are none.</summary>
    public (IReadOnlyList<int>? Numbers, string? Why) Balanced()
    {
        var terms = Terms.ToList();
        foreach (var e in Elements)
        {
            bool l = Left.Any(t => t.Formula.Atoms.Any(a => a.Element == e)), r = Right.Any(t => t.Formula.Atoms.Any(a => a.Element == e));
            if (!l || !r) return (null, $"{e.Name.ToLowerInvariant()} ({e.Symbol}) is only {(l ? "before" : "after")} the arrow");
        }
        // One row for each element (and the charge), one column for each substance; what is after the arrow counts below 0.
        var rows = Elements.Select(e => (ChemicalElement?)e).Append(null).Select(e =>
            terms.Select((t, i) => new Exact((i < Left.Count ? 1 : -1) * (e is null ? t.Formula.Charge : t.Formula.Atoms.Where(a => a.Element == e).Sum(a => a.Count)), 1)).ToArray()).ToList();
        int n = terms.Count, rank = 0;
        var lead = new List<int>();
        for (int c = 0; c < n && rank < rows.Count; c++)
        {
            int at = rows.FindIndex(rank, r => !r[c].IsZero);
            if (at < 0) continue;
            (rows[rank], rows[at]) = (rows[at], rows[rank]);
            var by = rows[rank][c];
            rows[rank] = rows[rank].Select(v => v / by).ToArray();
            for (int r = 0; r < rows.Count; r++)
                if (r != rank && !rows[r][c].IsZero) { var f = rows[r][c]; rows[r] = rows[r].Zip(rows[rank], (a, b) => a - f * b).ToArray(); }
            lead.Add(c);
            rank++;
        }
        if (n - rank == 0) return (null, "no numbers in front make the atoms the same on both sides");
        if (n - rank > 1) return (null, "more than one set of numbers balances it: write the numbers in front yourself");
        int free = Enumerable.Range(0, n).First(c => !lead.Contains(c));
        var x = new Exact[n];
        x[free] = new Exact(1, 1);
        for (int r = 0; r < rank; r++) x[lead[r]] = new Exact(0, 1) - rows[r][free];
        if (x.Any(v => v.Top.Sign <= 0)) return (null, "no numbers in front make the atoms the same on both sides");
        var whole = x.Aggregate(BigInteger.One, (m, v) => m * v.Bottom / BigInteger.GreatestCommonDivisor(m, v.Bottom));
        var made = x.Select(v => v.Top * (whole / v.Bottom)).ToList();
        var common = made.Aggregate(BigInteger.GreatestCommonDivisor);
        return made.Any(v => v / common > 9999) ? (null, "the numbers in front would be larger than 9999") : (made.Select(v => (int)(v / common)).ToList(), null);
    }

    /// <summary>A fraction worked with exactly.</summary>
    private readonly struct Exact
    {
        public BigInteger Top { get; }
        public BigInteger Bottom { get; }
        public Exact(BigInteger top, BigInteger bottom)
        {
            var g = BigInteger.GreatestCommonDivisor(top, bottom);
            if (g.IsZero) g = 1;
            if (bottom.Sign < 0) g = -g;
            (Top, Bottom) = (top / g, bottom / g);
        }
        public bool IsZero => Top.IsZero;
        public static Exact operator -(Exact a, Exact b) => new(a.Top * b.Bottom - b.Top * a.Bottom, a.Bottom * b.Bottom);
        public static Exact operator *(Exact a, Exact b) => new(a.Top * b.Top, a.Bottom * b.Bottom);
        public static Exact operator /(Exact a, Exact b) => new(a.Top * b.Bottom, a.Bottom * b.Top);
    }

    /// <summary>
    /// The order a teacher puts the numbers in: whenever one number makes an element come out even, that one, elements that
    /// are in few substances first and hydrogen and oxygen last; when none does, the substance with the most atoms.
    /// </summary>
    /// <returns>Which substance (from 0), its number, and the element that comes out even with it (null: none yet).</returns>
    public IReadOnlyList<(int Term, int Number, ChemicalElement? Evens)> Working(IReadOnlyList<int> goal)
    {
        var terms = Terms.ToList();
        var now = terms.Select(_ => 1).ToArray();
        var made = new List<(int, int, ChemicalElement?)>();
        while (Enumerable.Range(0, now.Length).Any(i => now[i] != goal[i]))
        {
            (int Term, ChemicalElement? Element, double Rank)? best = null;
            for (int i = 0; i < now.Length; i++)
            {
                if (now[i] == goal[i]) continue;
                var next = (int[])now.Clone();
                next[i] = goal[i];
                var before = Uneven(now).Select(u => u.Element).ToList();
                var after = Uneven(next).Select(u => u.Element).ToList();
                foreach (var e in before.Where(e => e is not null && !after.Contains(e)))
                {
                    double rank = terms.Count(t => t.Formula.Atoms.Any(a => a.Element == e)) + (e!.Symbol == "O" ? 20 : e.Symbol == "H" ? 10 : 0) + i * 0.01;
                    if (best is not { } b || b.Element is null || rank < b.Rank) best = (i, e, rank);
                }
                double plain = 100 - terms[i].Formula.Atoms.Sum(a => a.Count) + i * 0.01;
                if (best is null || best.Value.Element is null && plain < best.Value.Rank) best = (i, null, plain);
            }
            now[best!.Value.Term] = goal[best.Value.Term];
            made.Add((best.Value.Term, goal[best.Value.Term], best.Value.Element));
        }
        return made;
    }

    // ------------------------------------------------------------------------------------------------ writing

    private string Write(Func<EquationTerm, string> one, string arrow, IReadOnlyList<int>? numbers = null)
    {
        numbers ??= Numbers;
        string Side(IReadOnlyList<EquationTerm> side, int from) => string.Join(" + ", side.Select((t, i) => (numbers[from + i] == 1 ? "" : numbers[from + i].ToString(CultureInfo.InvariantCulture)) + one(t)));
        return $"{Side(Left, 0)} {arrow} {Side(Right, Left.Count)}";
    }

    /// <summary>In the short notation, with other numbers in front when they are given.</summary>
    public string Short(IReadOnlyList<int>? numbers = null) =>
        Write(t => t.Formula.Short + (t.Sign.Length > 0 ? " " + t.Sign : ""), (BothWays ? "<=>" : "->") + (Over.Length > 0 || Under.Length > 0 ? $"[{Over}]" : "") + (Under.Length > 0 ? $"[{Under}]" : ""), numbers);

    /// <summary>On one line, as a caption shows it.</summary>
    public string Shown => Write(t => t.Formula.Shown + t.Sign, BothWays ? "⇌" : "→");

    public string Tex
    {
        get
        {
            string arrow = BothWays ? "\\rightleftharpoons" : "\\longrightarrow";
            static string Note(string text) => ChemicalFormula.Try(text) is { } f ? f.Tex : $"\\text{{{text.Replace("\\", "", StringComparison.Ordinal).Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal)}}}";
            if (Over.Length > 0) arrow = $"\\overset{{{Note(Over)}}}{{{arrow}}}";
            if (Under.Length > 0) arrow = $"\\underset{{{Note(Under)}}}{{{arrow}}}";
            return Write(t => t.Formula.Tex + (t.Sign == "↑" ? "\\uparrow" : t.Sign == "↓" ? "\\downarrow" : ""), arrow);
        }
    }
}
