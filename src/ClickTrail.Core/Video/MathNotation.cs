using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>How a maths symbol spaces itself from its neighbours, as in printed maths.</summary>
public enum MathClass { Ordinary, Operator, Binary, Relation, Open, Close, Punctuation, Inner }

/// <summary>A part of a formula, read from the usual backslash notation.</summary>
public abstract record MathNode;

/// <summary>Parts written one after another.</summary>
public sealed record MathRow(IReadOnlyList<MathNode> Items) : MathNode;

/// <summary>A letter, number, sign or word. Letters of names are italic; numbers, signs and function names upright.</summary>
public sealed record MathSymbol(string Text, MathClass Class, bool Italic = false, bool Function = false) : MathNode;

/// <summary>Words inside a formula (\text{…}), upright in the ordinary font.</summary>
public sealed record MathText(string Text, bool Bold = false) : MathNode;

/// <summary>A part with a power or index or both.</summary>
public sealed record MathScripts(MathNode Base, MathNode? Sup, MathNode? Sub) : MathNode;

/// <summary>A fraction (\frac), or with no bar a binomial (\binom).</summary>
public sealed record MathFraction(MathNode Top, MathNode Bottom, bool Bar = true, string? Open = null, string? Close = null) : MathNode;

/// <summary>A root: square root, or the root named by its index.</summary>
public sealed record MathRoot(MathNode Body, MathNode? Index) : MathNode;

/// <summary>A sum, product, integral or limit, with what goes over and under it.</summary>
public sealed record MathBigOperator(string Symbol, MathNode? Over, MathNode? Under, bool Limits, bool Function = false) : MathNode;

/// <summary>Brackets that grow with what they hold (\left( … \right)); "." for none.</summary>
public sealed record MathFenced(string Open, string Close, MathNode Body) : MathNode;

/// <summary>A matrix or cases: rows of cells, with the brackets around them ("" for none).</summary>
/// <summary>A matrix, cases, or lines lined up at "&amp;" (aligned: right of one column against left of the next).</summary>
public sealed record MathMatrix(IReadOnlyList<IReadOnlyList<MathNode>> Rows, string Open, string Close, bool Cases = false, bool Aligned = false) : MathNode;

/// <summary>A mark over or under a part: hat, bar, vector arrow, dot, tilde, line, brace (with its note).</summary>
public sealed record MathAccent(string Accent, MathNode Body, bool Under = false, MathNode? Note = null) : MathNode;

/// <summary>Space between parts, in ems.</summary>
public sealed record MathSpace(double Ems) : MathNode;

/// <summary>
/// A part given a look or a name: a colour (\color), bold (\mathbf), crossed out (\cancel), boxed (\boxed), or a name
/// (\class{name}{…}) so the video can show it, mark it or move it between lines.
/// </summary>
public sealed record MathStyled(MathNode Body, string? Colour = null, bool Bold = false, bool Cancel = false, bool Boxed = false, string? Name = null) : MathNode;

/// <summary>A formula that could not be read: where and why.</summary>
public sealed class MathNotationException : FormatException
{
    public int Position { get; }
    public MathNotationException(string message, int position) : base(message) => Position = position;
}

/// <summary>
/// Reads formulae written in the usual backslash notation (as in maths papers and many online editors): fractions,
/// powers and indexes, roots, sums, integrals and limits, matrices and cases, brackets that grow, Greek letters, set
/// and logic symbols, arrows, accents, colours and named parts.
/// </summary>
public static class MathNotation
{
    /// <summary>Reads <paramref name="tex"/>; throws <see cref="MathNotationException"/> saying what is wrong and where.</summary>
    public static MathRow Parse(string tex)
    {
        ArgumentNullException.ThrowIfNull(tex);
        if (tex.Length > 4000) throw new MathNotationException("the formula is longer than 4000 characters.", 0);
        var p = new Parser(tex);
        var row = p.Row(Stop.End);
        p.SkipSpace();
        if (!p.AtEnd) throw new MathNotationException(p.Peek == '}' ? "a \"}\" has no \"{\" before it." : $"\"{p.Peek}\" is not expected here.", p.Position);
        return row;
    }

    /// <summary>What is wrong with <paramref name="tex"/> (with the character it was found at), or null when it reads.</summary>
    public static string? Problem(string? tex)
    {
        if (string.IsNullOrWhiteSpace(tex)) return "the formula is empty.";
        try { Parse(tex); return null; }
        catch (MathNotationException ex) { return $"{ex.Message.TrimEnd('.')} (at character {ex.Position + 1})."; }
    }

    /// <summary>Every part name (\class{name}{…}) used in a formula, in order.</summary>
    public static IReadOnlyList<string> Names(MathNode node)
    {
        var names = new List<string>();
        void Walk(MathNode? n)
        {
            switch (n)
            {
                case null: return;
                case MathRow r: foreach (var i in r.Items) Walk(i); break;
                case MathScripts s: Walk(s.Base); Walk(s.Sup); Walk(s.Sub); break;
                case MathFraction f: Walk(f.Top); Walk(f.Bottom); break;
                case MathRoot r: Walk(r.Body); Walk(r.Index); break;
                case MathBigOperator o: Walk(o.Over); Walk(o.Under); break;
                case MathFenced f: Walk(f.Body); break;
                case MathMatrix m: foreach (var row in m.Rows) foreach (var cell in row) Walk(cell); break;
                case MathAccent a: Walk(a.Body); Walk(a.Note); break;
                case MathStyled st:
                    if (st.Name is { } name && !names.Contains(name)) names.Add(name);
                    Walk(st.Body);
                    break;
            }
        }
        Walk(node);
        return names;
    }

    /// <summary>
    /// How many marks a formula is drawn with (a letter run, a sign, a bar, a bracket, a root sign, an accent…), in the
    /// order they are written: a typed or handwritten line writes one mark at a time, and a key sounds with each.
    /// </summary>
    public static int Marks(MathNode node) => node switch
    {
        MathRow r => r.Items.Sum(Marks),
        MathSymbol s => string.IsNullOrWhiteSpace(s.Text) ? 0 : 1,
        MathText t => string.IsNullOrWhiteSpace(t.Text) ? 0 : 1,
        MathSpace => 0,
        MathScripts s => Marks(s.Base) + (s.Sup is null ? 0 : Marks(s.Sup)) + (s.Sub is null ? 0 : Marks(s.Sub)),
        MathFraction f => Marks(f.Top) + Marks(f.Bottom) + (f.Bar ? 1 : 0) + (f.Open is null or "." ? 0 : 1) + (f.Close is null or "." ? 0 : 1),
        MathRoot r => 1 + Marks(r.Body) + (r.Index is null ? 0 : Marks(r.Index)),
        MathBigOperator o => 1 + (o.Over is null ? 0 : Marks(o.Over)) + (o.Under is null ? 0 : Marks(o.Under)),
        MathFenced f => Marks(f.Body) + (f.Open == "." ? 0 : 1) + (f.Close == "." ? 0 : 1),
        MathMatrix m => m.Rows.Sum(r => r.Sum(Marks)) + (m.Open.Length > 0 ? 1 : 0) + (m.Close.Length > 0 ? 1 : 0),
        MathAccent a => Marks(a.Body) + (a.Note is null ? 0 : Marks(a.Note)) + (a.Accent == "note" ? 0 : 1),
        MathStyled st => Marks(st.Body) + (st.Cancel ? 1 : 0) + (st.Boxed ? 1 : 0),
        _ => 0,
    };

    /// <summary>The formula as plain text, for captions, spoken checks and the file's description ("a² + b² = c²").</summary>
    public static string Plain(MathNode node)
    {
        var sb = new StringBuilder();
        void Walk(MathNode? n)
        {
            switch (n)
            {
                case null: return;
                case MathRow r:
                    // A sign with nothing before it (a minus at the start, after "=" or "(") belongs to what follows it.
                    MathClass? before = null;
                    bool afterName = false;
                    foreach (var i in r.Items)
                    {
                        // A function's name stands apart from the letters around it ("n log n").
                        bool name = i is MathSymbol { Function: true } or MathScripts { Base: MathSymbol { Function: true } };
                        if (name && sb.Length > 0 && char.IsLetterOrDigit(sb[^1])) sb.Append(' ');
                        int start = sb.Length;
                        if (i is MathSymbol { Class: MathClass.Binary } sign && before is null or MathClass.Binary or MathClass.Relation or MathClass.Open or MathClass.Punctuation)
                            sb.Append(sign.Text);
                        else Walk(i);
                        if (afterName && !name && sb.Length > start && char.IsLetterOrDigit(sb[start])) sb.Insert(start, ' ');
                        afterName = name;
                        if (i is not MathSpace) before = i is MathSymbol sym ? sym.Class : MathClass.Ordinary;
                    }
                    break;
                case MathSymbol s:
                    if (s.Class is MathClass.Binary or MathClass.Relation) sb.Append(' ').Append(s.Text).Append(' ');
                    else sb.Append(s.Text);
                    break;
                case MathText t: sb.Append(t.Text); break;
                case MathScripts s:
                    Walk(s.Base);
                    if (s.Sub is not null) { sb.Append('_'); Group(s.Sub); }
                    if (s.Sup is not null) { sb.Append('^'); Group(s.Sup); }
                    break;
                case MathFraction f: Group(f.Top, always: true); sb.Append('/'); Group(f.Bottom, always: true); break;
                case MathRoot r: sb.Append(r.Index is null ? "√" : "root"); Group(r.Body); break;
                case MathBigOperator o:
                    sb.Append(o.Symbol);
                    if (o.Under is not null) { sb.Append('_'); Group(o.Under); }
                    if (o.Over is not null) { sb.Append('^'); Group(o.Over); }
                    sb.Append(' ');
                    break;
                case MathFenced f: sb.Append(f.Open == "." ? "" : f.Open); Walk(f.Body); sb.Append(f.Close == "." ? "" : f.Close); break;
                case MathMatrix m:
                    sb.Append(m.Open.Length > 0 ? m.Open : "[");
                    sb.Append(string.Join("; ", m.Rows.Select(row => string.Join(", ", row.Select(Plain)))));
                    sb.Append(m.Close.Length > 0 ? m.Close : "]");
                    break;
                case MathAccent a: Walk(a.Body); break;
                case MathStyled st: Walk(st.Body); break;
                case MathSpace: sb.Append(' '); break;
            }
        }
        // A part of more than one letter in brackets, so "1/(2a)" is not read as "1/2 × a"; a power of letters or digits
        // ("x^10") needs none.
        void Group(MathNode n, bool always = false)
        {
            var inner = Plain(n);
            if (inner.Length == 1 || !always && inner.All(char.IsLetterOrDigit)) sb.Append(inner);
            else sb.Append('(').Append(inner).Append(')');
        }
        Walk(node);
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), " {2,}", " ").Trim();
    }

    // ------------------------------------------------------------------------------------------------ symbol tables

    /// <summary>Greek letters: small ones italic, capitals upright, as printed maths has them.</summary>
    internal static readonly Dictionary<string, string> Greek = new(StringComparer.Ordinal)
    {
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ", ["epsilon"] = "ϵ", ["varepsilon"] = "ε", ["zeta"] = "ζ",
        ["eta"] = "η", ["theta"] = "θ", ["vartheta"] = "ϑ", ["iota"] = "ι", ["kappa"] = "κ", ["lambda"] = "λ", ["mu"] = "μ",
        ["nu"] = "ν", ["xi"] = "ξ", ["pi"] = "π", ["varpi"] = "ϖ", ["rho"] = "ρ", ["varrho"] = "ϱ", ["sigma"] = "σ",
        ["varsigma"] = "ς", ["tau"] = "τ", ["upsilon"] = "υ", ["phi"] = "ϕ", ["varphi"] = "φ", ["chi"] = "χ", ["psi"] = "ψ",
        ["omega"] = "ω",
        ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ", ["Lambda"] = "Λ", ["Xi"] = "Ξ", ["Pi"] = "Π", ["Sigma"] = "Σ",
        ["Upsilon"] = "Υ", ["Phi"] = "Φ", ["Psi"] = "Ψ", ["Omega"] = "Ω",
    };

    internal static readonly Dictionary<string, (string Text, MathClass Class)> Symbols = new(StringComparer.Ordinal)
    {
        // Signs between two parts.
        ["pm"] = ("±", MathClass.Binary), ["mp"] = ("∓", MathClass.Binary), ["times"] = ("×", MathClass.Binary), ["div"] = ("÷", MathClass.Binary),
        ["cdot"] = ("⋅", MathClass.Binary), ["ast"] = ("∗", MathClass.Binary), ["star"] = ("⋆", MathClass.Binary), ["circ"] = ("∘", MathClass.Binary),
        ["bullet"] = ("∙", MathClass.Binary), ["oplus"] = ("⊕", MathClass.Binary), ["ominus"] = ("⊖", MathClass.Binary), ["otimes"] = ("⊗", MathClass.Binary),
        ["odot"] = ("⊙", MathClass.Binary), ["cup"] = ("∪", MathClass.Binary), ["cap"] = ("∩", MathClass.Binary), ["setminus"] = ("∖", MathClass.Binary),
        ["land"] = ("∧", MathClass.Binary), ["lor"] = ("∨", MathClass.Binary), ["wedge"] = ("∧", MathClass.Binary), ["vee"] = ("∨", MathClass.Binary),
        ["oslash"] = ("⊘", MathClass.Binary), ["sqcup"] = ("⊔", MathClass.Binary), ["sqcap"] = ("⊓", MathClass.Binary), ["xor"] = ("⊻", MathClass.Binary),
        // Relations.
        ["le"] = ("≤", MathClass.Relation), ["leq"] = ("≤", MathClass.Relation), ["ge"] = ("≥", MathClass.Relation), ["geq"] = ("≥", MathClass.Relation),
        ["ne"] = ("≠", MathClass.Relation), ["neq"] = ("≠", MathClass.Relation), ["approx"] = ("≈", MathClass.Relation), ["equiv"] = ("≡", MathClass.Relation),
        ["sim"] = ("∼", MathClass.Relation), ["simeq"] = ("≃", MathClass.Relation), ["cong"] = ("≅", MathClass.Relation), ["propto"] = ("∝", MathClass.Relation),
        ["in"] = ("∈", MathClass.Relation), ["notin"] = ("∉", MathClass.Relation), ["ni"] = ("∋", MathClass.Relation),
        ["subset"] = ("⊂", MathClass.Relation), ["subseteq"] = ("⊆", MathClass.Relation), ["supset"] = ("⊃", MathClass.Relation),
        ["supseteq"] = ("⊇", MathClass.Relation), ["nsubseteq"] = ("⊈", MathClass.Relation), ["subsetneq"] = ("⊊", MathClass.Relation),
        ["to"] = ("→", MathClass.Relation), ["rightarrow"] = ("→", MathClass.Relation), ["leftarrow"] = ("←", MathClass.Relation), ["gets"] = ("←", MathClass.Relation),
        ["leftrightarrow"] = ("↔", MathClass.Relation), ["Rightarrow"] = ("⇒", MathClass.Relation), ["Leftarrow"] = ("⇐", MathClass.Relation),
        ["Leftrightarrow"] = ("⇔", MathClass.Relation), ["implies"] = ("⟹", MathClass.Relation), ["impliedby"] = ("⟸", MathClass.Relation),
        ["iff"] = ("⟺", MathClass.Relation), ["mapsto"] = ("↦", MathClass.Relation), ["longrightarrow"] = ("⟶", MathClass.Relation),
        ["rightleftharpoons"] = ("⇌", MathClass.Relation), ["longleftarrow"] = ("⟵", MathClass.Relation), ["uparrow"] = ("↑", MathClass.Relation), ["downarrow"] = ("↓", MathClass.Relation),
        ["mid"] = ("∣", MathClass.Relation), ["nmid"] = ("∤", MathClass.Relation), ["parallel"] = ("∥", MathClass.Relation), ["perp"] = ("⊥", MathClass.Relation),
        ["ll"] = ("≪", MathClass.Relation), ["gg"] = ("≫", MathClass.Relation), ["prec"] = ("≺", MathClass.Relation), ["succ"] = ("≻", MathClass.Relation),
        ["vdash"] = ("⊢", MathClass.Relation), ["models"] = ("⊨", MathClass.Relation), ["coloneqq"] = ("≔", MathClass.Relation),
        ["triangleq"] = ("≜", MathClass.Relation), ["doteq"] = ("≐", MathClass.Relation), ["asymp"] = ("≍", MathClass.Relation),
        // Ordinary symbols.
        ["infty"] = ("∞", MathClass.Ordinary), ["partial"] = ("∂", MathClass.Ordinary), ["nabla"] = ("∇", MathClass.Ordinary),
        ["forall"] = ("∀", MathClass.Ordinary), ["exists"] = ("∃", MathClass.Ordinary), ["nexists"] = ("∄", MathClass.Ordinary),
        ["emptyset"] = ("∅", MathClass.Ordinary), ["varnothing"] = ("∅", MathClass.Ordinary), ["neg"] = ("¬", MathClass.Ordinary),
        ["lnot"] = ("¬", MathClass.Ordinary), ["angle"] = ("∠", MathClass.Ordinary), ["triangle"] = ("△", MathClass.Ordinary),
        ["square"] = ("□", MathClass.Ordinary), ["hbar"] = ("ℏ", MathClass.Ordinary), ["ell"] = ("ℓ", MathClass.Ordinary),
        ["Re"] = ("ℜ", MathClass.Ordinary), ["Im"] = ("ℑ", MathClass.Ordinary), ["aleph"] = ("ℵ", MathClass.Ordinary),
        ["top"] = ("⊤", MathClass.Ordinary), ["bot"] = ("⊥", MathClass.Ordinary), ["prime"] = ("′", MathClass.Ordinary),
        ["degree"] = ("°", MathClass.Ordinary), ["surd"] = ("√", MathClass.Ordinary), ["checkmark"] = ("✓", MathClass.Ordinary), ["therefore"] = ("∴", MathClass.Relation),
        ["because"] = ("∵", MathClass.Relation), ["dagger"] = ("†", MathClass.Ordinary), ["S"] = ("§", MathClass.Ordinary),
        ["ldots"] = ("…", MathClass.Inner), ["dots"] = ("…", MathClass.Inner), ["cdots"] = ("⋯", MathClass.Inner),
        ["vdots"] = ("⋮", MathClass.Ordinary), ["ddots"] = ("⋱", MathClass.Inner), ["colon"] = (":", MathClass.Punctuation),
        ["langle"] = ("⟨", MathClass.Open), ["rangle"] = ("⟩", MathClass.Close), ["lfloor"] = ("⌊", MathClass.Open),
        ["rfloor"] = ("⌋", MathClass.Close), ["lceil"] = ("⌈", MathClass.Open), ["rceil"] = ("⌉", MathClass.Close),
        ["lbrace"] = ("{", MathClass.Open), ["rbrace"] = ("}", MathClass.Close), ["vert"] = ("|", MathClass.Ordinary),
        ["Vert"] = ("‖", MathClass.Ordinary), ["backslash"] = ("\\", MathClass.Ordinary), ["%"] = ("%", MathClass.Ordinary),
        ["$"] = ("$", MathClass.Ordinary), ["#"] = ("#", MathClass.Ordinary), ["&"] = ("&", MathClass.Ordinary), ["_"] = ("_", MathClass.Ordinary),
        ["{"] = ("{", MathClass.Open), ["}"] = ("}", MathClass.Close), ["|"] = ("‖", MathClass.Ordinary),
    };

    /// <summary>Big operators: drawn larger, with their limits over and under them in a formula on its own line.</summary>
    internal static readonly Dictionary<string, (string Text, bool Limits)> BigOperators = new(StringComparer.Ordinal)
    {
        ["sum"] = ("∑", true), ["prod"] = ("∏", true), ["coprod"] = ("∐", true), ["bigcup"] = ("⋃", true), ["bigcap"] = ("⋂", true),
        ["bigoplus"] = ("⨁", true), ["bigotimes"] = ("⨂", true), ["bigvee"] = ("⋁", true), ["bigwedge"] = ("⋀", true),
        ["int"] = ("∫", false), ["iint"] = ("∬", false), ["iiint"] = ("∭", false), ["oint"] = ("∮", false),
    };

    /// <summary>Function names, upright; those true take their limits under them (lim, max, min…).</summary>
    internal static readonly Dictionary<string, bool> Functions = new(StringComparer.Ordinal)
    {
        ["sin"] = false, ["cos"] = false, ["tan"] = false, ["cot"] = false, ["sec"] = false, ["csc"] = false,
        ["arcsin"] = false, ["arccos"] = false, ["arctan"] = false, ["sinh"] = false, ["cosh"] = false, ["tanh"] = false,
        ["log"] = false, ["ln"] = false, ["lg"] = false, ["exp"] = false, ["deg"] = false, ["dim"] = false, ["ker"] = false,
        ["arg"] = false, ["hom"] = false, ["mod"] = false, ["bmod"] = false,
        ["lim"] = true, ["liminf"] = true, ["limsup"] = true, ["max"] = true, ["min"] = true, ["sup"] = true, ["inf"] = true,
        ["det"] = true, ["gcd"] = true, ["Pr"] = true, ["argmax"] = true, ["argmin"] = true,
    };

    internal static readonly Dictionary<string, string> Accents = new(StringComparer.Ordinal)
    {
        ["hat"] = "hat", ["widehat"] = "hat", ["bar"] = "bar", ["overline"] = "bar", ["vec"] = "vec", ["overrightarrow"] = "vec",
        ["dot"] = "dot", ["ddot"] = "ddot", ["tilde"] = "tilde", ["widetilde"] = "tilde", ["underline"] = "underline",
        ["overbrace"] = "overbrace", ["underbrace"] = "underbrace", ["overleftarrow"] = "leftvec",
    };

    private static readonly Dictionary<string, double> Spaces = new(StringComparer.Ordinal)
    {
        [","] = 3 / 18.0, [":"] = 4 / 18.0, [">"] = 4 / 18.0, [";"] = 5 / 18.0, ["!"] = -3 / 18.0, [" "] = 0.25,
        ["quad"] = 1, ["qquad"] = 2, ["thinspace"] = 3 / 18.0, ["medspace"] = 4 / 18.0, ["thickspace"] = 5 / 18.0,
    };

    private static readonly Dictionary<string, (string Open, string Close)> Matrices = new(StringComparer.Ordinal)
    {
        ["matrix"] = ("", ""), ["pmatrix"] = ("(", ")"), ["bmatrix"] = ("[", "]"), ["Bmatrix"] = ("{", "}"),
        ["vmatrix"] = ("|", "|"), ["Vmatrix"] = ("‖", "‖"), ["cases"] = ("{", ""), ["array"] = ("", ""),
        ["aligned"] = ("", ""), ["gathered"] = ("", ""), ["smallmatrix"] = ("", ""),
    };

    /// <summary>The bracket a \left or \right names ("(", "\{", "\langle", "." for none…), or null if it is not one.</summary>
    private static string? Delimiter(string token) => token switch
    {
        "(" or ")" or "[" or "]" or "|" or "/" or "." => token,
        "\\{" or "\\lbrace" => "{", "\\}" or "\\rbrace" => "}",
        "\\langle" => "⟨", "\\rangle" => "⟩", "\\lfloor" => "⌊", "\\rfloor" => "⌋", "\\lceil" => "⌈", "\\rceil" => "⌉",
        "\\|" or "\\Vert" => "‖", "\\vert" => "|", "<" => "⟨", ">" => "⟩",
        _ => null,
    };

    /// <summary>Letters in another alphabet: ℝ (\mathbb), 𝓛 (\mathcal), 𝔉 (\mathfrak).</summary>
    private static string Alphabet(string style, string text)
    {
        var sb = new StringBuilder();
        foreach (char ch in text)
        {
            string? special = (style, ch) switch
            {
                ("mathbb", 'C') => "ℂ", ("mathbb", 'H') => "ℍ", ("mathbb", 'N') => "ℕ", ("mathbb", 'P') => "ℙ", ("mathbb", 'Q') => "ℚ",
                ("mathbb", 'R') => "ℝ", ("mathbb", 'Z') => "ℤ", ("mathcal", 'B') => "ℬ", ("mathcal", 'E') => "ℰ", ("mathcal", 'F') => "ℱ",
                ("mathcal", 'H') => "ℋ", ("mathcal", 'I') => "ℐ", ("mathcal", 'L') => "ℒ", ("mathcal", 'M') => "ℳ", ("mathcal", 'R') => "ℛ",
                ("mathfrak", 'C') => "ℭ", ("mathfrak", 'H') => "ℌ", ("mathfrak", 'I') => "ℑ", ("mathfrak", 'R') => "ℜ", ("mathfrak", 'Z') => "ℨ",
                _ => null,
            };
            if (special is not null) { sb.Append(special); continue; }
            int start = style switch { "mathbb" => 0x1D538, "mathcal" => 0x1D49C, "mathfrak" => 0x1D504, _ => 0 };
            if (start > 0 && ch is >= 'A' and <= 'Z') sb.Append(char.ConvertFromUtf32(start + ch - 'A'));
            else if (style == "mathbb" && ch is >= '0' and <= '9') sb.Append(char.ConvertFromUtf32(0x1D7D8 + ch - '0'));
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------------------------------------ parser

    private enum Stop { End, Brace, Bracket, Right, Cell }

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;
        private int _depth;
        public Parser(string s) => _s = s;
        public int Position => _i;
        public bool AtEnd => _i >= _s.Length;
        public char Peek => _s[_i];

        public void SkipSpace() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }

        private MathNotationException Error(string message, int? at = null) => new(message, at ?? _i);

        /// <summary>The next command's name after a backslash ("frac", or one sign such as "," or "{"), moving past it.</summary>
        private string Command()
        {
            int start = _i;
            _i++; // the backslash
            if (_i >= _s.Length) throw Error("a \"\\\" ends the formula.", start);
            if (char.IsAsciiLetter(_s[_i]))
            {
                int from = _i;
                while (_i < _s.Length && char.IsAsciiLetter(_s[_i])) _i++;
                return _s[from.._i];
            }
            return _s[_i++].ToString();
        }

        /// <summary>The next token as written ("\frac", "(", "x"), without moving.</summary>
        private string PeekToken()
        {
            SkipSpace();
            if (AtEnd) return "";
            if (_s[_i] != '\\') return _s[_i].ToString();
            int j = _i + 1;
            if (j >= _s.Length) return "\\";
            if (!char.IsAsciiLetter(_s[j])) return _s.Substring(_i, 2);
            while (j < _s.Length && char.IsAsciiLetter(_s[j])) j++;
            return _s[_i..j];
        }

        private string TakeToken()
        {
            var t = PeekToken();
            _i += t.Length;
            return t;
        }

        public MathRow Row(Stop stop)
        {
            if (++_depth > 60) throw Error("the formula is nested too deeply.");
            var items = new List<MathNode>();
            while (true)
            {
                SkipSpace();
                if (AtEnd)
                {
                    if (stop == Stop.Brace) throw Error("a \"{\" is not closed with \"}\".");
                    if (stop == Stop.Bracket) throw Error("a \"[\" is not closed with \"]\".");
                    if (stop == Stop.Right) throw Error("a \\left has no \\right.");
                    break;
                }
                char c = _s[_i];
                if (c == '}') { if (stop is Stop.Brace or Stop.Cell) break; throw Error("a \"}\" has no \"{\" before it."); }
                if (c == ']' && stop == Stop.Bracket) break;
                if (c == '&') { if (stop == Stop.Cell) break; throw Error("\"&\" separates cells: use it inside \\begin{…}…\\end{…}."); }
                if (c == '\\')
                {
                    var t = PeekToken();
                    if (t == "\\right") { if (stop == Stop.Right) break; throw Error("a \\right has no \\left before it."); }
                    if (t == "\\\\" || t == "\\cr")
                    {
                        if (stop == Stop.Cell) break;
                        if (stop == Stop.End) { _i += t.Length; continue; } // a line break on its own line: nothing to do
                        throw Error("\"\\\\\" starts a new row: use it inside \\begin{…}…\\end{…}.");
                    }
                    if (t == "\\end") { if (stop == Stop.Cell) break; throw Error("an \\end has no \\begin before it."); }
                }
                if (c is '^' or '_')
                {
                    // A power or index with nothing before it: on an empty base, as in {}^{14}C.
                    items.Add(new MathRow(Array.Empty<MathNode>()));
                    items[^1] = Scripts(items[^1]);
                    continue;
                }
                var atom = Atom();
                if (atom is null) continue;
                items.Add(Scripts(atom));
            }
            _depth--;
            return new MathRow(items);
        }

        /// <summary>The powers, indexes and primes after <paramref name="b"/>.</summary>
        private MathNode Scripts(MathNode b)
        {
            MathNode? sup = null, sub = null;
            var primes = new StringBuilder();
            while (true)
            {
                SkipSpace();
                if (AtEnd) break;
                char c = _s[_i];
                if (c == '\'') { _i++; primes.Append('′'); continue; }
                if (c is not ('^' or '_')) break;
                int at = _i++;
                var arg = Argument(c == '^' ? "a power (^)" : "an index (_)");
                if (c == '^') { if (sup is not null) throw Error("two powers (^) in a row: put them in braces, x^{a^b}.", at); sup = arg; }
                else { if (sub is not null) throw Error("two indexes (_) in a row: put them in braces, x_{a_b}.", at); sub = arg; }
            }
            // Primes are written beside the letter at its own size (the maths font raises them itself): f'(x), f''^2.
            if (primes.Length > 0) b = new MathRow(new[] { b, new MathSymbol(primes.ToString(), MathClass.Ordinary) });
            if (sup is null && sub is null) return b;
            if (b is MathBigOperator op) return op with { Over = sup ?? op.Over, Under = sub ?? op.Under };
            if (b is MathSymbol { Function: true } f && Functions.TryGetValue(f.Text, out var limits) && limits)
                return new MathBigOperator(f.Text, sup, sub, Limits: true, Function: true);
            return new MathScripts(b, sup, sub);
        }

        /// <summary>One argument: a group in braces, or a single symbol or command.</summary>
        private MathNode Argument(string what)
        {
            SkipSpace();
            if (AtEnd || _s[_i] == '}') throw Error($"{what} needs something after it.");
            if (_s[_i] == '{')
            {
                _i++;
                var row = Row(Stop.Brace);
                _i++; // }
                return row.Items.Count == 1 ? row.Items[0] : row;
            }
            if (_s[_i] is '^' or '_' or '&') throw Error($"{what} needs something after it.");
            return Atom() ?? throw Error($"{what} needs something after it.");
        }

        /// <summary>Words in braces, as written (for \text, \color and names).</summary>
        private string Words(string what)
        {
            SkipSpace();
            if (AtEnd || _s[_i] != '{') throw Error($"{what} needs its words in braces: {{…}}.");
            int start = ++_i, depth = 1;
            var sb = new StringBuilder();
            while (_i < _s.Length)
            {
                char c = _s[_i];
                if (c == '\\' && _i + 1 < _s.Length && _s[_i + 1] is '{' or '}' or '\\' or '%' or '$' or '&' or '#' or '_')
                {
                    sb.Append(_s[_i + 1]);
                    _i += 2;
                    continue;
                }
                if (c == '{') depth++;
                if (c == '}' && --depth == 0) { _i++; return sb.ToString(); }
                sb.Append(c);
                _i++;
            }
            throw Error("a \"{\" is not closed with \"}\".", start - 1);
        }

        private MathNode? Atom()
        {
            SkipSpace();
            int start = _i;
            char c = _s[_i];
            if (c == '{')
            {
                _i++;
                var row = Row(Stop.Brace);
                _i++;
                return row;
            }
            if (char.IsAsciiDigit(c) || c == '.' && _i + 1 < _s.Length && char.IsAsciiDigit(_s[_i + 1]))
            {
                // A number: digits with one decimal point inside ("3.14"); a full stop after it stays a full stop.
                int from = _i;
                while (_i < _s.Length && char.IsAsciiDigit(_s[_i])) _i++;
                if (_i + 1 < _s.Length && _s[_i] == '.' && char.IsAsciiDigit(_s[_i + 1]))
                {
                    _i++;
                    while (_i < _s.Length && char.IsAsciiDigit(_s[_i])) _i++;
                }
                return new MathSymbol(_s[from.._i], MathClass.Ordinary);
            }
            if (char.IsLetter(c))
            {
                _i++;
                if (char.IsHighSurrogate(c) && _i < _s.Length) _i++;
                return new MathSymbol(_s[start.._i], MathClass.Ordinary, Italic: char.IsAsciiLetter(c) || IsGreekSmall(c));
            }
            if (c != '\\')
            {
                _i++;
                if (char.IsHighSurrogate(c) && _i < _s.Length) _i++;
                string text = _s[start.._i];
                return text switch
                {
                    "+" => new MathSymbol("+", MathClass.Binary),
                    "-" => new MathSymbol("−", MathClass.Binary),
                    "*" => new MathSymbol("∗", MathClass.Binary),
                    "=" or "<" or ">" or ":" => new MathSymbol(text, MathClass.Relation),
                    "(" or "[" => new MathSymbol(text, MathClass.Open),
                    ")" or "]" => new MathSymbol(text, MathClass.Close),
                    "," or ";" => new MathSymbol(text, MathClass.Punctuation),
                    "!" or "?" or "." or "/" or "|" or "@" or "\"" => new MathSymbol(text, MathClass.Ordinary),
                    "~" => new MathSpace(0.25),
                    "$" => null,
                    "#" or "%" => throw Error($"\"{text}\" has a meaning of its own here: write \\{text}."),
                    _ => new MathSymbol(text, ClassOf(text)),
                };
            }

            var name = Command();
            if (Spaces.TryGetValue(name, out var ems)) return new MathSpace(ems);
            if (Greek.TryGetValue(name, out var greek)) return new MathSymbol(greek, MathClass.Ordinary, Italic: char.IsLower(name[0]));
            if (Symbols.TryGetValue(name, out var sym)) return new MathSymbol(sym.Text, sym.Class);
            if (BigOperators.TryGetValue(name, out var big)) return Limits(new MathBigOperator(big.Text, null, null, big.Limits));
            if (Functions.ContainsKey(name)) return name is "bmod" or "mod"
                ? new MathSymbol("mod", MathClass.Binary, Function: true)
                : new MathSymbol(name, MathClass.Operator, Function: true);
            if (Accents.TryGetValue(name, out var accent))
            {
                var body = Argument("\\" + name);
                return new MathAccent(accent, body, Under: accent is "underline" or "underbrace");
            }
            switch (name)
            {
                case "frac" or "dfrac" or "tfrac" or "cfrac":
                    return new MathFraction(Argument("\\" + name + " (the top)"), Argument("\\" + name + " (the bottom)"));
                case "binom" or "dbinom" or "tbinom":
                    return new MathFraction(Argument("\\binom (the top)"), Argument("\\binom (the bottom)"), Bar: false, Open: "(", Close: ")");
                case "sqrt":
                {
                    SkipSpace();
                    MathNode? index = null;
                    if (!AtEnd && _s[_i] == '[')
                    {
                        _i++;
                        var row = Row(Stop.Bracket);
                        _i++;
                        index = row;
                    }
                    return new MathRoot(Argument("\\sqrt"), index);
                }
                case "text" or "textrm" or "mbox" or "textnormal" or "textit":
                    return new MathText(Words("\\" + name));
                case "ce":
                {
                    int written = _i;
                    try { return Parse(SpokenChemistry.TexOf(Words("\\ce"))); }
                    catch (ChemistryException ex) { throw Error("\\ce: " + ex.Message, written); }
                }
                case "textbf":
                    return new MathText(Words("\\textbf"), Bold: true);
                case "operatorname":
                    return new MathSymbol(Words("\\operatorname"), MathClass.Operator, Function: true);
                case "mathrm" or "mathsf" or "mathtt" or "rm":
                {
                    var arg = Argument("\\" + name);
                    return Upright(arg);
                }
                case "mathit":
                    return Argument("\\mathit");
                case "mathbf" or "boldsymbol" or "bm" or "bf":
                    return new MathStyled(Argument("\\" + name), Bold: true);
                case "mathbb" or "mathcal" or "mathfrak" or "mathscr":
                {
                    var letters = Words("\\" + name);
                    return new MathSymbol(Alphabet(name == "mathscr" ? "mathcal" : name, letters), MathClass.Ordinary);
                }
                case "color" or "textcolor":
                {
                    var colour = Words("\\" + name).Trim();
                    if (colour.Length == 0) throw Error($"\\{name} needs a colour: \\{name}{{red}}{{…}} or \\{name}{{#2563EB}}{{…}}.", start);
                    // \color{c} with no group after it colours the rest of the group, as in print.
                    SkipSpace();
                    if (name == "color" && (AtEnd || _s[_i] != '{'))
                        return new MathStyled(Row(RestStop()), Colour: colour);
                    return new MathStyled(Argument("\\" + name), Colour: colour);
                }
                case "class" or "cssId" or "part":
                {
                    var part = Words("\\" + name).Trim();
                    if (part.Length == 0 || part.Length > 40 || !part.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_'))
                        throw Error($"\\{name}{{…}} needs a name of letters, digits, \"-\" or \"_\" (up to 40).", start);
                    return new MathStyled(Argument("\\" + name), Name: part);
                }
                case "cancel" or "bcancel" or "xcancel" or "sout":
                    return new MathStyled(Argument("\\" + name), Cancel: true);
                case "boxed" or "fbox":
                    return new MathStyled(Argument("\\" + name), Boxed: true);
                case "left":
                {
                    var open = Delimiter(TakeToken()) ?? throw Error("\\left needs a bracket after it: ( [ \\{ | \\langle or \".\" for none.", start);
                    var body = Row(Stop.Right);
                    TakeToken(); // \right
                    var close = Delimiter(TakeToken()) ?? throw Error("\\right needs a bracket after it: ) ] \\} | \\rangle or \".\" for none.");
                    return new MathFenced(open, close, body);
                }
                case "big" or "Big" or "bigg" or "Bigg" or "bigl" or "bigr" or "Bigl" or "Bigr" or "biggl" or "biggr" or "Biggl" or "Biggr":
                {
                    var d = Delimiter(TakeToken()) ?? throw Error($"\\{name} needs a bracket after it.", start);
                    return new MathSymbol(d, name.EndsWith('l') ? MathClass.Open : name.EndsWith('r') ? MathClass.Close : ClassOf(d));
                }
                case "begin":
                {
                    var env = Words("\\begin").Trim();
                    if (!Matrices.TryGetValue(env, out var brackets))
                        throw Error($"\"{env}\" is not a layout ClickTrail draws: use matrix, pmatrix, bmatrix, vmatrix, cases or aligned.", start);
                    if (env == "array") { SkipSpace(); if (!AtEnd && _s[_i] == '{') Words("\\begin{array}"); }
                    var rows = new List<IReadOnlyList<MathNode>>();
                    var cells = new List<MathNode>();
                    while (true)
                    {
                        var cell = Row(Stop.Cell);
                        cells.Add(cell);
                        SkipSpace();
                        if (AtEnd) throw Error($"\\begin{{{env}}} has no \\end{{{env}}}.", start);
                        if (_s[_i] == '&') { _i++; continue; }
                        if (_s[_i] == '}') throw Error("a \"}\" has no \"{\" before it.");
                        var t = TakeToken();
                        if (t is "\\\\" or "\\cr")
                        {
                            rows.Add(cells);
                            cells = new List<MathNode>();
                            continue;
                        }
                        // \end
                        var closing = Words("\\end").Trim();
                        if (closing != env) throw Error($"\\begin{{{env}}} is closed with \\end{{{closing}}}.");
                        if (cells.Count > 1 || cells[0] is MathRow { Items.Count: > 0 }) rows.Add(cells);
                        break;
                    }
                    if (rows.Count == 0) throw Error($"\\begin{{{env}}} is empty.", start);
                    if (rows.Count > 30 || rows.Max(r => r.Count) > 20) throw Error($"\\begin{{{env}}} has more than 30 rows or 20 columns.", start);
                    return new MathMatrix(rows, brackets.Open, brackets.Close, Cases: env == "cases", Aligned: env == "aligned");
                }
                case "limits" or "nolimits" or "displaystyle" or "textstyle" or "scriptstyle" or "nonumber" or "notag" or "label" when name != "label":
                    return null;
                case "label":
                    Words("\\label");
                    return null;
                case "not":
                {
                    var next = Atom();
                    if (next is MathSymbol { Text: "=" }) return new MathSymbol("≠", MathClass.Relation);
                    if (next is MathSymbol ns) return new MathSymbol(ns.Text + "\u0338", ns.Class);
                    throw Error("\\not needs a sign after it, as in \\not= or \\not\\in.", start);
                }
                case "overset" or "stackrel" or "underset":
                {
                    var note = Argument("\\" + name + " (the small part)");
                    var body = Argument("\\" + name + " (the main part)");
                    return new MathAccent("note", body, Under: name == "underset", Note: note);
                }
                case "pmod":
                {
                    var arg = Argument("\\pmod");
                    return new MathRow(new MathNode[] { new MathSpace(1), new MathSymbol("(", MathClass.Open), new MathSymbol("mod", MathClass.Operator, Function: true), new MathSpace(1 / 3.0), arg, new MathSymbol(")", MathClass.Close) });
                }
                case "phantom" or "hphantom" or "vphantom":
                    Argument("\\" + name);
                    return new MathSpace(0.5);
            }
            throw Error($"\\{name} is not a command ClickTrail knows.", start);
        }

        /// <summary>Where the rest of a group ends, for \color with no group of its own.</summary>
        private Stop RestStop()
        {
            // Find the bracket that closes this group by counting from here.
            int depth = 0;
            for (int j = _i; j < _s.Length; j++)
            {
                if (_s[j] == '{') depth++;
                else if (_s[j] == '}') { if (depth == 0) return Stop.Brace; depth--; }
            }
            return Stop.End;
        }

        private MathNode Limits(MathBigOperator op)
        {
            SkipSpace();
            var t = PeekToken();
            if (t == "\\limits") { TakeToken(); return op with { Limits = true }; }
            if (t == "\\nolimits") { TakeToken(); return op with { Limits = false }; }
            return op;
        }
    }

    private static bool IsGreekSmall(char c) => c is >= 'α' and <= 'ω';

    private static MathClass ClassOf(string text) => text switch
    {
        "≤" or "≥" or "≠" or "≈" or "≡" or "∈" or "∉" or "⊂" or "⊆" or "→" or "←" or "⇒" or "⇔" or "↔" or "∼" or "≅" or "∝" => MathClass.Relation,
        "±" or "×" or "÷" or "⋅" or "∪" or "∩" or "∧" or "∨" or "∘" => MathClass.Binary,
        "⟨" or "⌊" or "⌈" or "{" => MathClass.Open,
        "⟩" or "⌋" or "⌉" or "}" => MathClass.Close,
        _ => MathClass.Ordinary,
    };

    /// <summary>The same part with its letters upright (\mathrm).</summary>
    private static MathNode Upright(MathNode n) => n switch
    {
        MathSymbol s => s with { Italic = false },
        MathRow r => new MathRow(r.Items.Select(Upright).ToList()),
        MathScripts s => s with { Base = Upright(s.Base) },
        MathStyled st => st with { Body = Upright(st.Body) },
        _ => n,
    };

    /// <summary>Numbers written the viewer's way: digit groups and the decimal mark of <paramref name="culture"/> ("1,234.5", "1.234,5", "12,34,567").</summary>
    public static string Number(string digits, CultureInfo culture)
    {
        if (!decimal.TryParse(digits, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)) return digits;
        int places = digits.Contains('.') ? digits.Length - digits.IndexOf('.') - 1 : 0;
        // Short numbers (years, small counts) stay as written: grouping starts at five digits, as style guides advise.
        if (Math.Abs(value) < 10000 && places == 0) return digits;
        return value.ToString("N" + places.ToString(CultureInfo.InvariantCulture), culture);
    }
}
