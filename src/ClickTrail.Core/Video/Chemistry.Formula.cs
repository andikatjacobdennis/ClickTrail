using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>Something of a formula that cannot be read, said so that its author can put it right.</summary>
public sealed class ChemistryException : FormatException
{
    public ChemistryException(string message) : base(message) { }
}

/// <summary>A piece of a formula: an element, or a group in brackets, with how many of it there are.</summary>
public sealed record FormulaPiece(ChemicalElement? Element, IReadOnlyList<FormulaPiece>? Group, int Count, char Bracket = '(');

/// <summary>Pieces with a number in front: the salt, then its water ("5H2O").</summary>
public sealed record FormulaUnit(int Number, IReadOnlyList<FormulaPiece> Pieces);

/// <summary>
/// A chemical formula in a short notation: <c>H2O</c>, <c>SO4^2-</c>, <c>Ca(OH)2</c>, <c>CuSO4.5H2O</c>, <c>[Cu(NH3)4]^2+</c>, with
/// a state mark after it (<c>NaCl(aq)</c>). Small figures typed as such (H₂O, SO₄²⁻) are read too, and <c>e^-</c> is an electron.
/// </summary>
public sealed class ChemicalFormula
{
    public IReadOnlyList<FormulaUnit> Units { get; private init; } = Array.Empty<FormulaUnit>();
    public int Charge { get; private init; }
    /// <summary>s, l, g or aq.</summary>
    public string? State { get; private init; }
    /// <summary>An electron on its own, as half equations have them.</summary>
    public bool Electron { get; private init; }

    // ------------------------------------------------------------------------------------------------ reading

    /// <summary>Reads a formula; throws <see cref="ChemistryException"/> saying what is wrong with it.</summary>
    public static ChemicalFormula Parse(string text)
    {
        string t = Ascii(text).Trim();
        if (t.Length == 0) throw new ChemistryException("the formula is empty.");
        if (t.Length > 200) throw new ChemistryException("the formula is longer than 200 letters.");
        string? state = null;
        foreach (var mark in new[] { "s", "l", "g", "aq" })
            if (t.EndsWith($"({mark})", StringComparison.Ordinal)) (state, t) = (mark, t[..^(mark.Length + 2)].TrimEnd());
        int charge = ChargeOf(ref t, text.Trim());
        if (t is "e") return new ChemicalFormula { Charge = charge == 0 ? -1 : charge, Electron = true, State = state };
        var units = new List<FormulaUnit>();
        foreach (var one in t.Split('.'))
        {
            int i = 0;
            string unit = one.Trim();
            int number = units.Count > 0 ? Number(unit, ref i) ?? 1 : 1;
            if (i == unit.Length) throw new ChemistryException($"\"{text}\": {(units.Count == 0 ? "a formula starts with an element" : "a formula goes on after the dot")}.");
            var pieces = Pieces(unit, ref i, '\0', text);
            units.Add(new FormulaUnit(number, pieces));
        }
        return new ChemicalFormula { Units = units, Charge = charge, State = state };
    }

    /// <summary>What is wrong with a formula; null when it can be read.</summary>
    public static string? Problem(string? text)
    {
        try { Parse(text ?? ""); return null; }
        catch (ChemistryException ex) { return ex.Message; }
    }

    public static ChemicalFormula? Try(string? text)
    {
        try { return text is null ? null : Parse(text); }
        catch (ChemistryException) { return null; }
    }

    private const string Low = "₀₁₂₃₄₅₆₇₈₉", High = "⁰¹²³⁴⁵⁶⁷⁸⁹";

    /// <summary>The notation in plain letters: small low figures as figures, small high ones after "^".</summary>
    internal static string Ascii(string text)
    {
        var sb = new StringBuilder();
        bool high = false;
        foreach (char ch in text)
        {
            char? up = High.IndexOf(ch, StringComparison.Ordinal) is >= 0 and var h ? (char)('0' + h) : ch switch { '⁺' => '+', '⁻' => '-', _ => null };
            if (up is { } raised)
            {
                if (!high && !(sb.Length > 0 && sb[^1] == '^')) sb.Append('^');
                sb.Append(raised);
                high = true;
                continue;
            }
            high = false;
            sb.Append(Low.IndexOf(ch, StringComparison.Ordinal) is >= 0 and var l ? (char)('0' + l) : ch switch { '−' or '–' => '-', '·' or '•' or '⋅' or '∙' or '*' => '.', '{' or '}' or '_' => '\0', _ => ch });
        }
        return sb.Replace("\0", "").ToString();
    }

    private static int? Number(string t, ref int i)
    {
        int from = i;
        while (i < t.Length && char.IsAsciiDigit(t[i])) i++;
        if (i == from) return null;
        if (i - from > 4 || t[from] == '0') throw new ChemistryException($"\"{t}\": {t[from..i]} is not a number of atoms.");
        return int.Parse(t[from..i], CultureInfo.InvariantCulture);
    }

    /// <summary>Takes the charge off the end: "^2-", "^-", or a sign alone after the letters ("Na+", "NO3-").</summary>
    private static int ChargeOf(ref string t, string whole)
    {
        int at = t.LastIndexOf('^');
        if (at >= 0)
        {
            string c = t[(at + 1)..].Trim(), rest = t[..at];
            if (c.Length == 0) throw new ChemistryException($"\"{whole}\": a charge goes after \"^\", as in SO4^2-.");
            if (c[0] is '+' or '-' && c.Length > 1 && c[1..].All(char.IsAsciiDigit))
                throw new ChemistryException($"\"{whole}\": the number of a charge goes before its sign: write {rest}^{(c[1..] == "1" ? "" : c[1..])}{c[0]}.");
            if (c.All(char.IsAsciiDigit)) throw new ChemistryException($"\"{whole}\": a charge needs its sign: {rest}^{c}+ or {rest}^{c}-. (How many atoms there are is written without \"^\": {rest}{c}.)");
            bool signs = c.All(x => x == c[0]) && c[0] is '+' or '-';
            if (!signs && !(c[^1] is '+' or '-' && c[..^1].All(char.IsAsciiDigit))) throw new ChemistryException($"\"{whole}\": \"{c}\" is not a charge: write it as in SO4^2-, Na^+ or Fe^3+.");
            int size = signs ? c.Length : int.Parse(c[..^1], CultureInfo.InvariantCulture);
            if (size is < 1 or > 9) throw new ChemistryException($"\"{whole}\": a charge is 1 to 9.");
            t = rest.TrimEnd();
            return c[^1] == '+' ? size : -size;
        }
        if (t.Length < 2 || t[^1] is not ('+' or '-')) return 0;
        char sign = t[^1];
        string body = t[..^1];
        if (char.IsAsciiDigit(body[^1]))
        {
            // "Fe3+" could be three atoms with one charge, or one with three: only what is clear is read.
            int figures = body.Reverse().TakeWhile(char.IsAsciiDigit).Count();
            string letters = body[..^figures], n = body[^figures..];
            bool one = letters.Count(char.IsUpper) <= 1 && !letters.Contains(')', StringComparison.Ordinal) && !letters.Contains(']', StringComparison.Ordinal);
            if (one || figures > 1 || letters.EndsWith(']')) throw new ChemistryException($"\"{whole}\": write a charge after \"^\": {(figures > 1 ? letters + n[..^1] + "^" + n[^1] : letters + "^" + n)}{sign}.");
        }
        t = body;
        return sign == '+' ? 1 : -1;
    }

    private static List<FormulaPiece> Pieces(string t, ref int i, char close, string whole)
    {
        var made = new List<FormulaPiece>();
        while (i < t.Length)
        {
            char ch = t[i];
            if (ch == close && close != '\0') { i++; break; }
            if (ch is '(' or '[')
            {
                int open = i++;
                var inside = Pieces(t, ref i, ch == '(' ? ')' : ']', whole);
                if (i > t.Length || t[i - 1] != (ch == '(' ? ')' : ']')) throw new ChemistryException($"\"{whole}\": the bracket \"{ch}\" is not closed.");
                if (inside.Count == 0) throw new ChemistryException($"\"{whole}\": there is nothing in the brackets \"{t[open..i]}\".");
                made.Add(new FormulaPiece(null, inside, Number(t, ref i) ?? 1, ch));
                continue;
            }
            if (ch is ')' or ']') throw new ChemistryException($"\"{whole}\": the bracket \"{ch}\" was not opened.");
            if (char.IsAsciiDigit(ch)) throw new ChemistryException($"\"{whole}\": the number {new string(t[i..].TakeWhile(char.IsAsciiDigit).ToArray())} has nothing before it to count.");
            if (!char.IsAsciiLetterUpper(ch))
            {
                if (PeriodicTable.Find(char.ToUpperInvariant(ch) + (i + 1 < t.Length && char.IsAsciiLetterLower(t[i + 1]) ? t[i + 1].ToString() : "")) is { } meant) throw new ChemistryException($"\"{whole}\": an element starts with a capital letter: write {meant.Symbol}.");
                if (ch is '+' or '-' or '−')
                {
                    string after = t[(i + 1)..], before = t[..i];
                    throw new ChemistryException(before.Length > 0 && after.All(char.IsAsciiDigit)
                        ? $"\"{whole}\": a charge goes after ^, its number first: write {before}^{(after == "1" ? "" : after)}{(ch == '+' ? '+' : '-')}."
                        : $"\"{whole}\": \"{ch}\" stands in a formula only as a charge, after ^ (Fe^3+); between two substances of an equation it has a space on both sides.");
                }
                throw new ChemistryException($"\"{whole}\": \"{ch}\" does not belong in a formula.");
            }
            string two = i + 1 < t.Length && char.IsAsciiLetterLower(t[i + 1]) ? t.Substring(i, 2) : "";
            var element = two.Length > 0 ? PeriodicTable.Of(two) : PeriodicTable.Of(ch.ToString());
            if (element is null)
            {
                string name = two.Length > 0 ? two : ch.ToString();
                // "FE" and "CL": the second letter of a symbol is small.
                string? small = two.Length > 0 ? null : (i > 0 && PeriodicTable.Of(t[i - 1] + char.ToLowerInvariant(ch).ToString()) is { } a ? a.Symbol : i + 1 < t.Length && PeriodicTable.Of(ch + char.ToLowerInvariant(t[i + 1]).ToString()) is { } b ? b.Symbol : null);
                throw new ChemistryException($"\"{whole}\": there is no element {name}{(small is null ? "" : $" (did you mean {small}?)")}.");
            }
            i += element.Symbol.Length;
            made.Add(new FormulaPiece(element, null, Number(t, ref i) ?? 1));
        }
        return made;
    }

    // ------------------------------------------------------------------------------------------------ counting

    /// <summary>How many atoms of each element it has, in the order they are written.</summary>
    public IReadOnlyList<(ChemicalElement Element, int Count)> Atoms
    {
        get
        {
            var made = new List<(ChemicalElement Element, int Count)>();
            void Add(IEnumerable<FormulaPiece> pieces, int times)
            {
                foreach (var p in pieces)
                    if (p.Element is not { } e) Add(p.Group!, times * p.Count);
                    else if (made.FindIndex(m => m.Element == e) is >= 0 and var k) made[k] = (e, made[k].Count + times * p.Count);
                    else made.Add((e, times * p.Count));
            }
            foreach (var u in Units) Add(u.Pieces, u.Number);
            return made;
        }
    }

    /// <summary>Its mass in grams for each mole, from the standard masses; a mass of an element can be rounded first, as data sheets do.</summary>
    public decimal Mass(int? places = null) => Atoms.Sum(a => a.Count * (places is { } p ? Math.Round(a.Element.Weight, p, MidpointRounding.AwayFromZero) : a.Element.Weight));

    // ------------------------------------------------------------------------------------------------ writing

    /// <summary>Written out with its small figures between marks: H~2~O, SO~4~^2−^ (the marks figures' words have).</summary>
    public string Marked => Write(n => $"~{n}~", c => $"^{c}^");

    /// <summary>On one line, as a caption shows it: H₂O, SO₄²⁻, CuSO₄·5H₂O.</summary>
    public string Shown => Write(n => string.Concat(n.Select(c => Low[c - '0'])), c => string.Concat(c.Select(x => x == '+' ? '⁺' : x == '−' ? '⁻' : High[x - '0']))) + (State is null ? "" : $"({State})");

    /// <summary>In the short notation itself.</summary>
    public string Short => Write(n => n, c => "^" + c.Replace('−', '-')).Replace('·', '.') + (State is null ? "" : $"({State})");

    /// <summary>In the notation of formulae (for maths scenes).</summary>
    public string Tex => Write(n => $"_{{{n}}}", c => $"^{{{c}}}", s => $"\\mathrm{{{s}}}") + (State is null ? "" : $"\\text{{({State})}}");

    private string Write(Func<string, string> low, Func<string, string> high, Func<string, string>? symbol = null)
    {
        var sb = new StringBuilder();
        void Add(IEnumerable<FormulaPiece> pieces)
        {
            foreach (var p in pieces)
            {
                if (p.Element is { } e) sb.Append(symbol?.Invoke(e.Symbol) ?? e.Symbol);
                else
                {
                    sb.Append(p.Bracket);
                    Add(p.Group!);
                    sb.Append(p.Bracket == '(' ? ')' : ']');
                }
                if (p.Count > 1) sb.Append(low(p.Count.ToString(CultureInfo.InvariantCulture)));
            }
        }
        for (int k = 0; k < Units.Count; k++)
        {
            if (k > 0) sb.Append('·');
            if (Units[k].Number > 1) sb.Append(Units[k].Number.ToString(CultureInfo.InvariantCulture));
            Add(Units[k].Pieces);
        }
        if (Electron) sb.Append(symbol?.Invoke("e") ?? "e");
        if (Charge != 0) sb.Append(high((Math.Abs(Charge) == 1 ? "" : Math.Abs(Charge).ToString(CultureInfo.InvariantCulture)) + (Charge > 0 ? "+" : "−")));
        return sb.ToString();
    }
}

/// <summary>How wide words in the video's usual fonts are, for setting formulae close together.</summary>
internal static class ChemText
{
    /// <summary>A text with its long lines folded; what is folded starts where its line starts.</summary>
    public static string Folded(string text, int wide = 150) => string.Join("\n", text.ReplaceLineEndings("\n").Split('\n').SelectMany(line =>
    {
        string start = line[..(line.Length - line.TrimStart().Length)];
        var made = new List<string> { "" };
        foreach (string word in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (made[^1].Length > 0 && made[^1].Length + 1 + word.Length > wide) made.Add(start + word);
            else made[^1] += made[^1].Length == 0 ? start + word : " " + word;
        return made;
    }));

    private const string Letters = " ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789()[]{}+-−=·.,:;/×÷→⇌↑↓⁺⁻°%‒–";
    private static readonly int[] Usual =
    {
        274, 645, 573, 619, 701, 506, 488, 686, 710, 266, 357, 580, 471, 898, 748, 754, 560, 754, 598, 531, 524, 687, 621, 934, 590, 553, 570, 509, 588, 462, 589, 523, 313, 589, 566, 242, 242, 497, 242, 861, 566, 586, 588, 589, 348, 424, 339, 566, 479, 723, 459, 484, 452,
        539, 539, 539, 539, 539, 539, 539, 539, 539, 539, 302, 302, 302, 302, 302, 302, 684, 400, 684, 684, 217, 217, 217, 217, 217, 390, 684, 684, 863, 900, 472, 472, 366, 366, 377, 818, 539, 500,
    };
    private static readonly int[] Strong =
    {
        275, 671, 604, 621, 717, 518, 502, 697, 735, 292, 396, 611, 489, 924, 767, 756, 584, 756, 623, 544, 552, 703, 642, 966, 619, 577, 587, 522, 603, 470, 603, 531, 345, 603, 582, 261, 261, 525, 261, 886, 583, 597, 603, 603, 370, 431, 361, 583, 507, 756, 501, 508, 464,
        555, 402, 555, 555, 576, 555, 558, 536, 555, 558, 332, 332, 332, 332, 332, 332, 694, 402, 694, 694, 241, 241, 241, 241, 241, 414, 694, 694, 863, 900, 472, 472, 383, 383, 378, 840, 555, 500,
    };

    /// <summary>How wide words are; what stands between "~" or "^" is small.</summary>
    public static double Width(string marked, double size, bool strong = true)
    {
        double wide = 0;
        bool small = false;
        foreach (char ch in marked)
        {
            if (ch is '*' or '\\' or '`') continue;
            if (ch is '~' or '^') { small = !small; continue; }
            int k = Letters.IndexOf(ch, StringComparison.Ordinal);
            wide += (k < 0 ? 560 : (strong ? Strong : Usual)[k]) / 1000.0 * size * (small ? 0.68 : 1);
        }
        return wide;
    }

    /// <summary>Marked words as plain text, with small figures as signs of their own: "O~2~" as "O₂", "dm^3^" as "dm³".</summary>
    public static string Bare(string marked)
    {
        var made = new System.Text.StringBuilder();
        char small = ' ';
        foreach (char ch in marked)
        {
            if (ch is '*' or '`' or '\\') continue;
            if (ch is '~' or '^') { small = small == ch ? ' ' : ch; continue; }
            int at = small == ' ' ? -1 : "0123456789+−".IndexOf(ch, StringComparison.Ordinal);
            made.Append(at < 0 ? ch : (small == '~' ? "₀₁₂₃₄₅₆₇₈₉₊₋" : "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻")[at]);
        }
        return made.ToString();
    }

    /// <summary>"1" of something, "2" of it: the word with an s from two on.</summary>
    public static string Count(int n, string word) => $"{n.ToString(CultureInfo.InvariantCulture)} {word}{(n == 1 ? "" : "s")}";
}
