using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// Formulas in words and in captions: <c>a^2 + b^2</c> is said "a squared plus b squared" and shown in a caption as
/// "a² + b²"; <c>\frac{1}{2}</c> is "one half" and "1/2". In a narration a formula is written between dollar signs.
/// </summary>
public static partial class SpokenMath
{
    // ------------------------------------------------------------------------------------------------ in words

    /// <summary>A formula as a teacher says it; the formula itself when it cannot be read.</summary>
    public static string Say(string tex)
    {
        try { return Tidy(Of(MathNotation.Parse(SpokenChemistry.InTex(tex, shown: false)))); }
        catch (MathNotationException) { return tex; }
    }

    private static readonly Dictionary<string, string> Signs = new(StringComparer.Ordinal)
    {
        ["+"] = "plus", ["-"] = "minus", ["−"] = "minus", ["±"] = "plus or minus", ["∓"] = "minus or plus", ["×"] = "times", ["⋅"] = "times", ["·"] = "times", ["∗"] = "times", ["*"] = "times",
        ["÷"] = "divided by", ["/"] = "over", ["∘"] = "after", ["⊕"] = "x or", ["∪"] = "union", ["∩"] = "intersected with", ["∖"] = "without", ["∧"] = "and", ["∨"] = "or", ["⊻"] = "x or",
        ["="] = "equals", ["≠"] = "is not equal to", ["<"] = "is less than", [">"] = "is greater than", ["≤"] = "is less than or equal to", ["≥"] = "is greater than or equal to",
        ["≈"] = "is about", ["≡"] = "is the same as", ["∼"] = "is like", ["≃"] = "is about", ["≅"] = "is the same shape as", ["∝"] = "goes up with", ["∈"] = "is in", ["∉"] = "is not in", ["∋"] = "has",
        ["⊂"] = "is part of", ["⊆"] = "is part of or equal to", ["⊃"] = "contains", ["⊇"] = "contains or equals", ["→"] = "goes to", ["⟶"] = "goes to", ["←"] = "comes from", ["↔"] = "goes both ways with",
        ["⇒"] = "means that", ["⟹"] = "means that", ["⇔"] = "is true exactly when", ["⟺"] = "is true exactly when", ["↦"] = "becomes", ["∣"] = "divides", ["∥"] = "is parallel to", ["⊥"] = "is at right angles to",
        ["≪"] = "is much less than", ["≫"] = "is much greater than", ["≔"] = "is set to", ["∴"] = "therefore", ["∵"] = "because", ["√"] = "root", [":"] = "to",
        ["∞"] = "infinity", ["∂"] = "partial", ["∇"] = "del", ["∀"] = "for every", ["∃"] = "there is a", ["∄"] = "there is no", ["∅"] = "the empty set", ["¬"] = "not", ["∠"] = "angle", ["△"] = "triangle",
        ["ℏ"] = "h bar", ["ℓ"] = "l", ["′"] = "prime", ["′′"] = "double prime", ["′′′"] = "triple prime", ["°"] = "degrees", ["…"] = "and so on", ["⋯"] = "and so on", ["⋮"] = "and so on", ["%"] = "percent", ["!"] = "factorial", ["$"] = "dollars",
        ["ℝ"] = "the real numbers", ["ℕ"] = "the counting numbers", ["ℤ"] = "the whole numbers", ["ℚ"] = "the fractions", ["ℂ"] = "the complex numbers",
    };

    private static readonly Dictionary<string, string> FunctionNames = new(StringComparer.Ordinal)
    {
        ["sin"] = "sine", ["cos"] = "cosine", ["tan"] = "tangent", ["cot"] = "cotangent", ["sec"] = "secant", ["csc"] = "cosecant", ["arcsin"] = "arc sine", ["arccos"] = "arc cosine", ["arctan"] = "arc tangent",
        ["ln"] = "natural log", ["lg"] = "log", ["exp"] = "e to the", ["max"] = "the largest", ["min"] = "the smallest", ["gcd"] = "the greatest common divisor of", ["det"] = "the determinant of",
        ["lim"] = "the limit", ["mod"] = "mod", ["bmod"] = "mod", ["Pr"] = "the chance of", ["deg"] = "the degree of", ["dim"] = "the size of",
    };

    private static readonly Dictionary<string, string> GreekNames = MathNotation.Greek.GroupBy(g => g.Value).ToDictionary(g => g.Key, g => (char.IsUpper(g.First().Key[0]) ? "capital " : "") + g.First().Key.Replace("var", "", StringComparison.Ordinal).ToLowerInvariant());

    private static string Of(MathNode? node) => node switch
    {
        null or MathSpace => "",
        MathRow r => Row(r.Items),
        MathSymbol s => Symbol(s),
        MathText t => t.Text.Trim(),
        MathStyled st => Of(st.Body),
        MathScripts s => Scripts(s),
        MathFraction f => Fraction(f),
        MathRoot r => (Tidy(Of(r.Index)) switch { "" or "2" => "the square root of ", "3" => "the cube root of ", var n => $"the {n}th root of " }) + Of(r.Body),
        MathBigOperator o => Big(o),
        MathFenced f => Fenced(f),
        MathMatrix m => Matrix(m),
        MathAccent a => a.Accent switch { "vec" or "leftvec" => "vector " + Of(a.Body), "bar" => Of(a.Body) + " bar", "hat" => Of(a.Body) + " hat", "dot" => Of(a.Body) + " dot", "ddot" => Of(a.Body) + " double dot", "tilde" => Of(a.Body) + " tilde", _ => Of(a.Body) },
        _ => "",
    };

    private static string Symbol(MathSymbol s) =>
        OwnWord(s.Text) is { } own ? own
        : s.Function && FunctionNames.TryGetValue(s.Text, out var function) ? function
        // A change in something is "delta x"; other capitals are said to be ones.
        : s.Text is "Δ" ? "delta"
        : Signs.TryGetValue(s.Text, out var sign) ? sign
        : GreekNames.TryGetValue(s.Text, out var greek) ? greek
        : s.Text;

    /// <summary>A letter that usually names a function: f(x) is "f of x", while a(x + 1) is "a times x plus 1".</summary>
    private static bool Names(MathNode? n) => n is MathSymbol { Text: "f" or "g" or "h" or "F" or "G" or "H" or "P" or "E" or "T" or "O" or "Θ" or "Ω" } or MathSymbol { Function: true }
        || n is MathScripts { Base: var b } && Names(b)
        || n is MathRow { Items: [var name, MathSymbol { Text: ['′', ..] }] } && Names(name);   // f′(x) is "f prime of x"

    /// <summary>Items one after another. A bracket after a letter or a number multiplies it, or is what a function is of.</summary>
    private static string Row(IReadOnlyList<MathNode> items)
    {
        // Loose brackets ("(", x, ")") become one group, as \left( … \right) already is.
        var list = Grouped(items.Where(i => i is not MathSpace).ToList());
        var sb = new StringBuilder();
        for (int i = 0; i < list.Count; i++)
        {
            var n = list[i];
            var before = i > 0 ? list[i - 1] : null;
            bool joins = before is not null && !IsSign(before) && !IsSign(n);
            if (n is MathFenced { Open: "(" } && joins) sb.Append(Names(before) ? " of" : before is MathBigOperator ? "" : " times");
            else if (joins && before is MathFenced && n is not MathSymbol { Text: "!" or "%" or "°" or "′" }) sb.Append(" times");
            // "sine of x", but "n log n", as people say it.
            else if (joins && before is MathSymbol { Function: true, Text: "sin" or "cos" or "tan" or "max" or "min" } && n is MathSymbol or MathScripts or MathFraction) sb.Append(" of");
            sb.Append(' ').Append(Of(n));
        }
        return sb.ToString();
    }

    private static bool IsSign(MathNode n) => n is MathSymbol { Class: MathClass.Binary or MathClass.Relation or MathClass.Punctuation or MathClass.Inner } or MathSymbol { Text: "∀" or "∃" or "∄" or "¬" or "∂" or "∇" or "∠" };

    private static List<MathNode> Grouped(List<MathNode> items)
    {
        var made = new List<MathNode>();
        for (int i = 0; i < items.Count; i++)
        {
            // Two bars of the same kind hold what is between them: |x| and ‖v‖.
            if (items[i] is MathSymbol { Text: "|" or "‖" } bar && items.FindIndex(i + 1, n => n is MathSymbol b && b.Text == bar.Text) is > 0 and var other && other > i + 1)
            {
                made.Add(new MathFenced(bar.Text, bar.Text, new MathRow(items.GetRange(i + 1, other - i - 1))));
                i = other;
                continue;
            }
            if (items[i] is MathSymbol { Class: MathClass.Open } open)
            {
                int depth = 0, end = -1;
                for (int k = i; k < items.Count && end < 0; k++)
                {
                    if (items[k] is MathSymbol { Class: MathClass.Open }) depth++;
                    // A power on the closing bracket belongs to the whole group.
                    else if (items[k] is MathSymbol { Class: MathClass.Close } or MathScripts { Base: MathSymbol { Class: MathClass.Close } } && --depth == 0) end = k;
                }
                if (end > i)
                {
                    var inside = new MathRow(items.GetRange(i + 1, end - i - 1));
                    if (items[end] is MathScripts powered) made.Add(new MathScripts(new MathFenced(open.Text, ((MathSymbol)powered.Base).Text, inside), powered.Sup, powered.Sub));
                    else made.Add(new MathFenced(open.Text, ((MathSymbol)items[end]).Text, inside));
                    i = end;
                    continue;
                }
            }
            made.Add(items[i]);
        }
        return made;
    }

    /// <summary>More than one thing: said with "the quantity" in front, so where it ends is clear.</summary>
    private static bool Compound(MathNode? n) => n switch
    {
        MathRow r => r.Items.Count(i => i is not MathSpace) > 1,
        MathStyled s => Compound(s.Body),
        MathFraction => true,
        _ => false,
    };

    private static string Scripts(MathScripts s)
    {
        string words = s.Base is MathFenced { Open: "(" } f && Compound(f.Body) ? Of(s.Base) + "," : Of(s.Base);
        if (s.Sub is not null) words += Of(s.Base) is "log" ? " base " + Of(s.Sub) : " sub " + Of(s.Sub);
        if (s.Sup is null) return words;
        string power = Tidy(Of(s.Sup));
        if (Turned(s, power) is { } turned) return words + turned;
        return words + power switch
        {
            "2" => " squared", "3" => " cubed", "prime" => " prime", "prime prime" => " double prime", "after" or "degrees" => " degrees", "times" => " star",
            _ => " to the power " + power,
        };
    }

    private static readonly string[] Parts = { "", "", "half", "third", "quarter", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth" };
    private static readonly string[] Counts = { "", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };

    private static string Fraction(MathFraction f)
    {
        if (Rate(f) is { } rate) return rate;
        string top = Tidy(Of(f.Top)), bottom = Tidy(Of(f.Bottom));
        if (!f.Bar && f.Open is "(") return $"{top} choose {bottom}";
        // Where the lower part ends must be heard: "1 over the quantity x plus 1".
        if (Sums(f.Bottom)) bottom = "the quantity " + bottom;
        if (int.TryParse(top, out int a) && int.TryParse(bottom, out int b) && a is > 0 and < 10 && b is > 1 and <= 10)
            return Counts[a] + " " + (b == 2 && a > 1 ? "halves" : Parts[b] + (a > 1 ? "s" : ""));
        return Compound(f.Top) ? $"{top}, all over {bottom}" : $"{top} over {bottom}";
    }

    private static string Big(MathBigOperator o)
    {
        string under = Tidy(Of(o.Under)), over = Tidy(Of(o.Over));
        if (o.Symbol is "lim") return "the limit" + (under.Length > 0 ? " as " + under : "") + " of";
        if (o.Function) return (FunctionNames.GetValueOrDefault(o.Symbol) ?? o.Symbol) + (under.Length > 0 ? " over " + under : "") + (o.Symbol is "max" or "min" ? " of" : "");
        string name = o.Symbol switch { "∑" => "the sum", "∏" => "the product", "∫" => "the integral", "∬" => "the double integral", "∭" => "the triple integral", "∮" => "the integral round", "⋃" => "the union", "⋂" => "the intersection", _ => "the whole" };
        if (under.Length > 0) name += (over.Length > 0 || o.Symbol is "∫" ? " from " : " over ") + under;
        if (over.Length > 0) name += " to " + over;
        return name + " of";
    }

    /// <summary>A sum or a comparison in brackets: where it ends must be heard ("the quantity x plus 1"); a product alone is clear.</summary>
    private static bool Sums(MathNode? n) => n switch
    {
        MathRow r => r.Items.Any(i => i is MathSymbol { Class: MathClass.Binary or MathClass.Relation }),
        MathStyled s => Sums(s.Body),
        _ => false,
    };

    private static string Fenced(MathFenced f)
    {
        string inside = Of(f.Body);
        return (f.Open, f.Close) switch
        {
            ("|", _) => "the absolute value of " + inside, ("‖", _) => "the length of " + inside, ("⌊", _) => inside + " rounded down", ("⌈", _) => inside + " rounded up",
            ("{", "}") => "the set of " + inside.Replace(" given ", " such that ", StringComparison.Ordinal), ("(", _) when Sums(f.Body) && !(f.Body is MathRow r && r.Items.Any(i => i is MathSymbol { Class: MathClass.Punctuation })) => "the quantity " + inside, _ => inside,
        };
    }

    private static string Matrix(MathMatrix m)
    {
        var rows = m.Rows.Select(r => string.Join(", ", r.Select(c => Tidy(Of(c))).Where(c => c.Length > 0))).Where(r => r.Length > 0).ToList();
        if (m.Aligned) return string.Join("; ", rows.Select(r => r.Replace(",", "", StringComparison.Ordinal)));
        if (m.Cases) return string.Join("; or ", rows);
        return $"a matrix with {rows.Count} rows: " + string.Join("; ", rows);
    }

    private static string Tidy(string text) => Regex.Replace(Regex.Replace(text, @"\s+", " ", RegexOptions.CultureInvariant), @"\s+([,;.])", "$1", RegexOptions.CultureInvariant).Trim();

    // ------------------------------------------------------------------------------------------------ in captions

    private const string Up = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼⁽⁾ⁿⁱᵃᵇᶜᵈᵉᶠᵍʰʲᵏˡᵐᵒᵖʳˢᵗᵘᵛʷˣʸᶻᵀ", UpPlain = "0123456789+-=()niabcdefghjklmoprstuvwxyzT";
    private const string Down = "₀₁₂₃₄₅₆₇₈₉₊₋₌₍₎ₐₑₕᵢⱼₖₗₘₙₒₚᵣₛₜᵤᵥₓ", DownPlain = "0123456789+-=()aehijklmnoprstuvx";

    private static string? Raised(string text, string from, string to)
    {
        var sb = new StringBuilder();
        foreach (char ch in text.Replace('−', '-').Replace(" ", "", StringComparison.Ordinal))
        {
            int i = from.IndexOf(ch, StringComparison.Ordinal);
            if (i < 0) return null;
            sb.Append(to[i]);
        }
        return sb.ToString();
    }

    /// <summary>A formula on one line, as a caption shows it: "a² + b² = c²", "x₁", "√(x + 1)", "1/2"; null when it needs more than a line (a matrix, say).</summary>
    public static string? Shown(string tex)
    {
        MathNode node;
        try { node = MathNotation.Parse(SpokenChemistry.InTex(tex, shown: true)); }
        catch (MathNotationException) { return null; }
        if (Any(node, n => n is MathMatrix)) return null;
        // "a^2" and "x_1" with small raised and lowered figures, where they exist.
        string text = MathNotation.Plain(node);
        text = PowerOf().Replace(text, m => Raised(m.Groups["a"].Success ? m.Groups["a"].Value : m.Groups["b"].Value, UpPlain, Up) ?? m.Value);
        text = IndexOf().Replace(text, m => Raised(m.Groups["a"].Success ? m.Groups["a"].Value : m.Groups["b"].Value, DownPlain, Down) ?? m.Value);
        // "(1)/(2)" is written 1/2.
        return Small.Replace(text, "$1").Replace('⋅', '·');
    }

    [GeneratedRegex(@"\^(?:\((?<a>[^()]+)\)|(?<b>[A-Za-z0-9+\-−]))", RegexOptions.CultureInvariant)]
    private static partial Regex PowerOf();
    [GeneratedRegex(@"_(?:\((?<a>[^()]+)\)|(?<b>[A-Za-z0-9]))", RegexOptions.CultureInvariant)]
    private static partial Regex IndexOf();
    private static readonly Regex Small = new(@"(?<=^|[\s(=/])\((\w+)\)(?=[/\s)]|$)", RegexOptions.CultureInvariant);

    private static bool Any(MathNode? n, Func<MathNode, bool> test) => n is not null && (test(n) || n switch
    {
        MathRow r => r.Items.Any(i => Any(i, test)),
        MathScripts s => Any(s.Base, test) || Any(s.Sup, test) || Any(s.Sub, test),
        MathFraction f => Any(f.Top, test) || Any(f.Bottom, test),
        MathRoot r => Any(r.Body, test) || Any(r.Index, test),
        MathBigOperator o => Any(o.Over, test) || Any(o.Under, test),
        MathFenced f => Any(f.Body, test),
        MathAccent a => Any(a.Body, test),
        MathStyled s => Any(s.Body, test),
        _ => false,
    });

    /// <summary>Signs only maths has: a piece of "code" with one is said as a formula.</summary>
    private const string OnlyMaths = "√∑∏∫∞≤≥≠≈≡±×÷·∈∉∪∩⊂⊆→⇒∂∇∀∃πθαβγδελμσφωΔΣΩ½";

    /// <summary>Whether a text has signs only maths has.</summary>
    public static bool Is(string text) => text.Any(ch => Up.Contains(ch, StringComparison.Ordinal) || Down.Contains(ch, StringComparison.Ordinal) || OnlyMaths.Contains(ch, StringComparison.Ordinal));

    /// <summary>A formula as a caption shows it, in words.</summary>
    internal static string SayShown(string shown) => Say(OfShown(shown));

    /// <summary>The notation of a formula written as a caption shows it: "a²" is a^{2}.</summary>
    public static string OfShown(string shown)
    {
        var tex = new StringBuilder();
        for (int i = 0; i < shown.Length;)
        {
            int start = i;
            while (i < shown.Length && Up.Contains(shown[i], StringComparison.Ordinal)) i++;
            if (i > start) { tex.Append("^{").Append(string.Concat(shown[start..i].Select(ch => UpPlain[Up.IndexOf(ch, StringComparison.Ordinal)]))).Append('}'); continue; }
            while (i < shown.Length && Down.Contains(shown[i], StringComparison.Ordinal)) i++;
            if (i > start) { tex.Append("_{").Append(string.Concat(shown[start..i].Select(ch => DownPlain[Down.IndexOf(ch, StringComparison.Ordinal)]))).Append('}'); continue; }
            if (shown[i] == '√')
            {
                int end = i + 1;
                if (end < shown.Length && shown[end] == '(')
                {
                    int depth = 0;
                    for (; end < shown.Length; end++) if (shown[end] == '(') depth++; else if (shown[end] == ')' && --depth == 0) break;
                    tex.Append("\\sqrt{").Append(shown[(i + 2)..Math.Min(end, shown.Length)]).Append('}');
                    i = Math.Min(end + 1, shown.Length);
                }
                else
                {
                    while (end < shown.Length && char.IsLetterOrDigit(shown[end])) end++;
                    tex.Append("\\sqrt{").Append(shown[(i + 1)..end]).Append('}');
                    i = end;
                }
                continue;
            }
            string? big = shown[i] switch { '∑' => "\\sum", '∏' => "\\prod", '∫' => "\\int", '½' => "\\frac{1}{2}", _ => null };
            if (big is not null) tex.Append(big); else tex.Append(shown[i]);
            i++;
        }
        // A fraction of two numbers is said as one ("one half").
        return Over.Replace(tex.ToString(), "\\frac{$1}{$2}");
    }

    private static readonly Regex Over = new(@"(?<![\w/])(\d+)/(\d+)(?![\w/])", RegexOptions.CultureInvariant);

    // ------------------------------------------------------------------------------------------------ in a narration


    /// <summary>
    /// A narration whose formulas between dollar signs are written as a caption shows them, between the marks of code:
    /// the voice says them in words, and the captions read right.
    /// </summary>
    /// <param name="own">Where the words an author gives a formula (\say{…}) are kept: what the voice is told to say for it.</param>
    internal static string? InNarration(string? narration, VoiceLayer? own = null)
    {
        var found = MathInText.Find(narration);
        foreach (var f in found.Reverse())
        {
            if (Shown(f.Tex) is not { Length: > 0 } shown) continue;
            narration = narration![..f.Start] + "`" + shown + "`" + narration[(f.Start + f.Length)..];
            if (f.Said is { } said && own is not null) (own.Pronounce ??= new()).TryAdd(shown, said);
        }
        return narration;
    }

    /// <summary>A formula in a narration that cannot be shown on one line, or cannot be read.</summary>
    internal static IEnumerable<string> Problems(string? narration)
    {
        string Written(MathInText.Place f) => narration!.Substring(f.Start, f.Length);
        foreach (var f in MathInText.Find(narration))
            if (Shown(f.Tex) is null)
                yield return MathNotation.Problem(f.Tex) is { } wrong ? $"the formula {Written(f)} in the narration cannot be read: {wrong}" : $"the formula {Written(f)} in the narration needs more than one line: show it on a maths scene and say it in words.";
    }
}
