using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// Formulae and reactions as chemists say them: H2O is "H two O", Ca(OH)2 "C A, O H twice", SO4^2- "sulfate two minus", and an
/// arrow "gives". What is shown is not changed by it, and "voice.pronounce" comes before it.
/// </summary>
public static class SpokenChemistry
{
    private static readonly string[] Ones =
    {
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    };
    private static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };

    internal static string Number(int n) => n < 0 ? "minus " + Number(-n) : n < 20 ? Ones[n] : n < 100 ? Tens[n / 10] + (n % 10 == 0 ? "" : "-" + Ones[n % 10]) : n.ToString(CultureInfo.InvariantCulture);

    /// <summary>Ions whose last number would run into the number of their charge ("S O four two minus") go by their names.</summary>
    private static readonly Dictionary<string, string> Ions = new(StringComparer.Ordinal)
    {
        ["SO4^2-"] = "sulfate", ["SO3^2-"] = "sulfite", ["CO3^2-"] = "carbonate", ["PO4^3-"] = "phosphate", ["PO3^3-"] = "phosphite", ["CrO4^2-"] = "chromate", ["Cr2O7^2-"] = "dichromate",
        ["S2O3^2-"] = "thiosulfate", ["S2O8^2-"] = "peroxodisulfate", ["S4O6^2-"] = "tetrathionate", ["C2O4^2-"] = "oxalate", ["SiO3^2-"] = "silicate", ["MnO4^2-"] = "manganate", ["HPO4^2-"] = "hydrogen phosphate",
        ["O2^2-"] = "peroxide", ["BO3^3-"] = "borate", ["AsO4^3-"] = "arsenate", ["SeO4^2-"] = "selenate",
    };

    private static string Letters(ChemicalElement e) => string.Join(' ', e.Symbol.ToUpperInvariant().ToCharArray());

    /// <summary>A formula in words.</summary>
    public static string Say(ChemicalFormula f) => Body(f, 1) + StateOf(f);

    private static string StateOf(ChemicalFormula f) => f.State switch { "s" => " solid", "l" => " liquid", "g" => " gas", "aq" => " aqueous", _ => "" };

    private static string Body(ChemicalFormula f, int number)
    {
        if (f.Electron) return f.Charge == -1 ? number == 1 ? "one electron" : Number(number) + " electrons" : "E " + Charge(f.Charge);
        string front = number == 1 ? "" : Number(number) + " ";
        string plain = f.State is null ? f.Short : f.Short[..^(f.State.Length + 2)];
        if (Ions.TryGetValue(plain, out var name)) return front + name + " " + Charge(f.Charge);
        var said = new StringBuilder(front);
        for (int k = 0; k < f.Units.Count; k++)
        {
            if (k > 0) said.Append(" dot ").Append(f.Units[k].Number > 1 ? Number(f.Units[k].Number) + " " : "");
            said.Append(Pieces(f.Units[k].Pieces));
        }
        if (f.Charge != 0) said.Append(EndsWithNumber(said) && Math.Abs(f.Charge) > 1 ? ", " : " ").Append(Charge(f.Charge));
        return said.ToString();
    }

    private static string Charge(int charge) => (Math.Abs(charge) == 1 ? "" : Number(Math.Abs(charge)) + " ") + (charge > 0 ? "plus" : "minus");

    private static bool EndsWithNumber(StringBuilder said) => said.Length > 0 && char.IsAsciiLetterLower(said[^1]);

    private static string Pieces(IReadOnlyList<FormulaPiece> pieces)
    {
        var said = new StringBuilder();
        bool group = false;
        foreach (var p in pieces)
        {
            if (p.Element is { } e) said.Append(said.Length == 0 ? "" : group ? ", " : " ").Append(Letters(e)).Append(p.Count > 1 ? " " + Number(p.Count) : "");
            else
            {
                var inside = new StringBuilder(Pieces(p.Group!));
                said.Append(said.Length == 0 ? "" : p.Count > 1 || group ? ", " : " ").Append(inside);
                if (p.Count > 1) said.Append(EndsWithNumber(inside) && p.Count > 2 ? ", " : " ").Append(p.Count == 2 ? "twice" : Number(p.Count) + " times");
            }
            group = p.Element is null && p.Count > 1;
        }
        return said.ToString();
    }

    private static string Term(EquationTerm t) => Body(t.Formula, t.Number) + StateOf(t.Formula) + (t.Sign == "↑" ? ", given off as a gas" : t.Sign == "↓" ? ", as a solid" : "");

    /// <summary>A reaction in words: "two H two plus O two gives two H two O".</summary>
    public static string Say(ChemicalEquation e)
    {
        static string Side(IReadOnlyList<EquationTerm> side) => string.Concat(side.Select((t, i) => (i == 0 ? "" : side[i - 1].Formula.Charge != 0 && !side[i - 1].Formula.Electron ? ", plus " : " plus ") + Term(t)));
        string Needs()
        {
            var said = new[] { e.Over, e.Under }.Where(n => n.Length > 0).Select(n => ChemicalFormula.Try(n) is { } f ? "with " + Say(f) : (char.IsAsciiDigit(n[0]) ? "at " : "with ") + n.Replace("°C", "degrees", StringComparison.Ordinal)).ToList();
            return said.Count == 0 ? "" : ", " + string.Join(" and ", said) + ",";
        }
        return $"{Side(e.Left)}{(e.Left[^1].Formula.Charge != 0 ? "," : "")} {(e.BothWays ? "is in equilibrium" + (e.Over.Length + e.Under.Length > 0 ? Needs() : "") + " with" : "gives" + Needs())} {Side(e.Right)}";
    }

    // ------------------------------------------------------------------------------------------------ in the words of a video

    /// <summary>Elements that go about as molecules of two or more of their atoms.</summary>
    private static readonly HashSet<string> Molecules = new(StringComparer.Ordinal) { "H2", "N2", "O2", "F2", "Cl2", "Br2", "I2", "O3", "P4", "S8", "C60" };
    /// <summary>Compounds that look like words in capitals.</summary>
    private static readonly HashSet<string> Capitals = new(StringComparer.Ordinal) { "CO", "NO", "HF", "HI", "KI", "KF", "KH", "KOH", "HCN", "KCN", "CN", "OH", "SO", "COOH", "CHO", "BN", "HCO" };
    /// <summary>Symbols that are not words.</summary>
    private static readonly HashSet<string> Symbols = new(StringComparer.Ordinal)
    {
        "Na", "Mg", "Al", "Si", "Cl", "Ca", "Fe", "Cu", "Zn", "Br", "Ag", "Pb", "Hg", "Cr", "Mn", "Ni", "Li", "Ba", "Sn", "Au", "Pt", "Kr", "Xe", "Ne", "Ar", "Ti", "Ga", "Ge", "Se", "Rb", "Sr",
    };

    /// <summary>
    /// What a piece of text between backticks is said as when it is a formula or a reaction; null when it is neither, so
    /// that code stays code: an element with a number alone ("P₁") is only one when that molecule exists.
    /// </summary>
    internal static string? OfShown(string code)
    {
        code = code.Trim();
        if (code.Length is 0 or > 200) return null;
        try
        {
            if (ChemicalEquation.Is(code))
            {
                var e = ChemicalEquation.Parse(code);
                return e.Terms.Any(t => t.Formula.Charge != 0 || t.Formula.Atoms.Count > 1 || Molecules.Contains(t.Formula.Short)) ? Say(e) : null;
            }
            if (!char.IsAsciiLetterOrDigit(code[0]) && code[0] is not ('(' or '[')) return null;
            if (Symbols.Contains(code) || Capitals.Contains(code)) return Say(ChemicalFormula.Parse(code));
            bool small = code.Any(c => "₀₁₂₃₄₅₆₇₈₉⁺⁻".Contains(c, StringComparison.Ordinal)) || code.Contains('^', StringComparison.Ordinal);
            var term = ChemicalEquation.Term(code);
            var f = term.Formula;
            if (f.Electron) return small || code == "e-" ? Term(term) : null;
            if (f.Charge != 0) return Term(term);
            if (f.Atoms.Count == 1) return Molecules.Contains(f.State is null ? f.Short : f.Short[..^(f.State.Length + 2)]) ? Term(term) : null;
            bool figures = code.Any(c => char.IsAsciiDigit(c)) || small, mixed = code.Any(char.IsAsciiLetterLower);
            if (!small && Regex.IsMatch(code, @"\d{3}", RegexOptions.CultureInvariant)) return null;
            return figures || mixed && code != "NaN" ? Term(term) : null;
        }
        catch (ChemistryException) { return null; }
    }

    /// <summary>
    /// In a video with chemistry, the formulae in the narration are put between backticks, so that the voice says them as
    /// they are said; captions stay as they were written.
    /// </summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(narration))]
    internal static string? InNarration(string? narration, IReadOnlySet<string> shown)
    {
        if (narration is null) return null;
        var pieces = narration.Split('`');
        // Every second piece is between backticks already.
        for (int k = 0; k < pieces.Length; k += 2) pieces[k] = Wrapped(pieces[k], shown);
        return string.Join('`', pieces);
    }

    /// <summary>The formulae the scenes of a video show; null when none of them is about chemistry.</summary>
    internal static IReadOnlySet<string>? ShownIn(VideoComposition c)
    {
        var parts = c.Scenes.Select(s => s?.Chemistry).Where(p => p is not null).ToList();
        return parts.Count == 0 ? null : new HashSet<string>(parts.SelectMany(p => p!.Species()), StringComparer.Ordinal);
    }

    private static string Wrapped(string text, IReadOnlySet<string> shown)
    {
        var words = Regex.Matches(text, @"\S+", RegexOptions.CultureInvariant).Select(m =>
        {
            var (from, to) = Core(m.Value);
            string core = m.Value[from..to];
            bool arrow = core is "->" or "→" or "<=>" or "⇌", plus = core == "+";
            return (From: m.Index + from, To: m.Index + to, Core: core, Arrow: arrow, Plus: plus, Is: !arrow && !plus && core.Length > 0 && IsFormula(core, shown), Ends: to < m.Length);
        }).ToList();
        var spans = new List<(int From, int To)>();
        // A whole reaction is one.
        for (int k = 0; k < words.Count; k++)
        {
            if (!words[k].Arrow) continue;
            bool Loose(int i) => i >= 0 && i < words.Count && (words[i].Is || ChemicalFormula.Problem(words[i].Core.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')) is null);
            int left = k - 1, right = k + 1;
            if (!Loose(left) || !Loose(right)) continue;
            while (left >= 2 && words[left - 1].Plus && Loose(left - 2)) left -= 2;
            while (right + 2 < words.Count && !words[right].Ends && words[right + 1].Plus && Loose(right + 2)) right += 2;
            if (OfShown(text[words[left].From..words[right].To]) is not null) spans.Add((words[left].From, words[right].To));
        }
        foreach (var w in words) if (w.Is && !spans.Any(s => w.From < s.To && w.To > s.From)) spans.Add((w.From, w.To));
        var sb = new StringBuilder(text);
        foreach (var (from, to) in spans.OrderByDescending(s => s.From)) sb.Insert(to, '`').Insert(from, '`');
        return sb.ToString();
    }

    private static bool IsFormula(string word, IReadOnlySet<string> shown) => Capitals.Contains(word) ? shown.Contains(word) : OfShown(word) is not null;

    /// <summary>A word without the punctuation around it; brackets are left when they belong to it.</summary>
    private static (int From, int To) Core(string word)
    {
        int from = 0, to = word.Length;
        while (from < to && word[from] is '"' or '\'' or '“' or '‘' or '«') from++;
        while (to > from && word[to - 1] is '.' or ',' or ';' or ':' or '!' or '?' or '"' or '\'' or '”' or '’' or '…' or '»') to--;
        int Opened(char open, char close) => word[from..to].Count(c => c == open) - word[from..to].Count(c => c == close);
        if (to - from > 1 && word[from] == '(' && (Opened('(', ')') > 0 || word[to - 1] == ')' && ChemicalFormula.Problem(word[(from + 1)..(to - 1)]) is null && !word[(from + 1)..(to - 1)].Contains(')', StringComparison.Ordinal))) from++;
        while (to > from && word[to - 1] == ')' && Opened('(', ')') < 0) to--;
        while (to > from && word[to - 1] is '.' or ',' or ';' or ':') to--;
        return (from, to);
    }

    // ------------------------------------------------------------------------------------------------ in the maths notation

    /// <summary>Formulae in the maths notation (<c>\ce{…}</c>) as words, or as a caption shows them.</summary>
    internal static string InTex(string tex, bool shown)
    {
        if (!tex.Contains("\\ce", StringComparison.Ordinal)) return tex;
        return Regex.Replace(tex, @"\\ce\s*\{((?:[^{}]|\{[^{}]*\})*)\}", m =>
        {
            try
            {
                string inside = m.Groups[1].Value;
                if (ChemicalEquation.Is(inside)) { var e = ChemicalEquation.Parse(inside); return $"\\text{{{(shown ? e.Shown : Say(e))}}}"; }
                var side = ChemicalEquation.Sum(inside);
                return $"\\text{{{(shown ? string.Join(" + ", side.Select(t => (t.Number > 1 ? t.Number.ToString(CultureInfo.InvariantCulture) : "") + t.Formula.Shown + t.Sign)) : string.Join(" plus ", side.Select(Term)))}}}";
            }
            catch (ChemistryException) { return m.Value; }
        }, RegexOptions.CultureInvariant);
    }

    /// <summary>A formula or a reaction in the maths notation.</summary>
    internal static string TexOf(string text)
    {
        if (ChemicalEquation.Is(text)) return ChemicalEquation.Parse(text).Tex;
        return string.Join(" + ", ChemicalEquation.Sum(text).Select(t => (t.Number > 1 ? t.Number.ToString(CultureInfo.InvariantCulture) : "") + t.Formula.Tex + (t.Sign == "↑" ? "\\uparrow" : t.Sign == "↓" ? "\\downarrow" : "")));
    }
}
