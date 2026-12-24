using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// Formulae in ordinary words, between dollar signs: "The area is $\pi r^2$." On the screen each is laid out as maths and
/// stands in the line; in files (transcripts, handouts) it is written with signs, or in words. Money stays as it is
/// ("$5 and $6"), and so does what stands between backticks.
/// </summary>
public static partial class MathInText
{
    /// <summary>
    /// What is a formula: something between two dollar signs, close to both, that has a sign only maths has (^ _ \ = + &lt; …), or
    /// is one letter with what goes with it (x, 2x, x', f(x), n!), or a number.
    /// </summary>
    [GeneratedRegex(@"(?<code>`[^`\n]*`)|(?<![\\$\w])\$(?=\S)(?<tex>[^$\n]*?[\\^_=+<>/*−-][^$\n]*?|\d*[A-Za-z]'*(?:\([^()$\n]{1,12}\))?!?|\d+(?:[.,]\d+)?)(?<=\S)\$(?![\w$])", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    private static partial Regex Formula();

    /// <summary>The words the author gives a formula, inside it: \say{x times itself}.</summary>
    [GeneratedRegex(@"\s*\\say\s*\{(?<words>[^{}]*)\}\s*", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    private static partial Regex Own();

    /// <summary>A formula in a text: where it stands with its dollar signs, how it is written, and the words the author gives it.</summary>
    public readonly record struct Place(int Start, int Length, string Tex, string? Said);

    /// <summary>The formulae in a text.</summary>
    public static IReadOnlyList<Place> Find(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('$', StringComparison.Ordinal)) return Array.Empty<Place>();
        return ClickTrail.Core.Text.PatternTime.Twice<IReadOnlyList<Place>>(() => Places(text), Array.Empty<Place>);
    }

    private static List<Place> Places(string text)
    {
        var found = new List<Place>();
        foreach (Match m in Formula().Matches(text))
        {
            if (m.Groups["code"].Success) continue;
            string tex = m.Groups["tex"].Value;
            string? said = null;
            if (Own().Match(tex) is { Success: true } own) (said, tex) = (own.Groups["words"].Value.Trim(), Own().Replace(tex, " ").Trim());
            found.Add(new(m.Index, m.Length, tex, said is { Length: > 0 } ? said : null));
        }
        return found;
    }

    private static string Each(string? text, Func<Place, string> with)
    {
        var found = Find(text);
        if (found.Count == 0) return text ?? "";
        var made = new StringBuilder();
        int at = 0;
        foreach (var f in found)
        {
            made.Append(text, at, f.Start - at).Append(with(f));
            at = f.Start + f.Length;
        }
        return made.Append(text, at, text!.Length - at).ToString();
    }

    /// <summary>The text for a file: each formula with signs on one line ("πr²", "√(x + 1)"), or in words when it needs more.</summary>
    [return: NotNullIfNotNull(nameof(text))]
    public static string? Shown(string? text) => text is null ? null : Each(text, f => SpokenMath.Shown(f.Tex) ?? f.Said ?? SpokenMath.Say(f.Tex));

    /// <summary>
    /// The text for Markdown, whose readers lay formulae out themselves: as they are written, without the author's words for the voice, and with
    /// nothing in them that could be taken for a tag.
    /// </summary>
    public static string ForMarkdown(string text) => Each(text, f => "$" + Compared().Replace(f.Tex, m => m.Groups[1].Value == "<" ? " \\lt " : " \\gt ").Trim() + "$");

    [GeneratedRegex(@"\s*([<>])\s*", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    private static partial Regex Compared();

    /// <summary>The text as it is said: each formula in words.</summary>
    [return: NotNullIfNotNull(nameof(text))]
    public static string? Said(string? text) => text is null ? null : Each(text, f => f.Said ?? SpokenMath.Say(f.Tex));

    /// <summary>The text with its formulae left out, for checks of its words.</summary>
    public static string Without(string? text) => Each(text, _ => " ");

    /// <summary>What is wrong with the formulae of a text.</summary>
    public static IEnumerable<string> Problems(string? text)
    {
        foreach (var f in Find(text))
            if (MathNotation.Problem(f.Tex) is { } wrong) yield return $"the formula {text!.Substring(f.Start, f.Length)} cannot be read: {wrong} (between backticks it is shown as you wrote it)";
    }

    // ------------------------------------------------------------------ places kept in a text while it is laid out

    // A formula's place is kept by as many signs as it was written with, so every count of letters stays right: one that says
    // which formula it is, a second for more of them, and signs that are blank and are no space.
    private const char First = '\uE100', Second = '\uF100', Blank = '\u2800';
    private const int Most = 0x1000 - 0x100;
    private static readonly List<(string Tex, int Length)> Kept = new();
    private static readonly Dictionary<(string, int), int> Known = new();

    /// <summary>The text with each formula's place held: as long as before, with no space in a formula, for laying it out.</summary>
    [return: NotNullIfNotNull(nameof(text))]
    public static string? Held(string? text)
    {
        var found = Find(text);
        if (found.Count == 0) return text;
        var made = text!.ToCharArray();
        foreach (var f in found) if (MathNotation.Problem(f.Tex) is null) Hold(made, f.Start, f.Length, f.Tex);
        return new string(made);
    }

    /// <summary>A stretch of a text (three letters and more) held for a formula.</summary>
    public static string Hold(string text, int start, int length, string tex)
    {
        var made = text.ToCharArray();
        Hold(made, start, length, tex);
        return new string(made);
    }

    private static void Hold(char[] text, int start, int length, string tex)
    {
        if (length < 3) return;
        int id;
        lock (Kept)
            if (!Known.TryGetValue((tex, length), out id))
            {
                if (Kept.Count >= Most * 0x700) return;
                Known[(tex, length)] = id = Kept.Count;
                Kept.Add((tex, length));
            }
        (text[start], text[start + 1]) = ((char)(First + id % Most), (char)(Second + id / Most));
        Array.Fill(text, Blank, start + 2, length - 2);
    }

    private static bool Starts(char ch) => ch is >= First and < '\uF000';

    /// <summary>Whether a text holds places of formulae.</summary>
    public static bool Holds(string text) => text.AsSpan().IndexOfAnyInRange(First, '\uEFFF') >= 0;

    /// <summary>The formula whose place starts at <paramref name="i"/>, how many of its signs are there, and how many it has; null when none starts there.</summary>
    public static (string Tex, int Length, int Whole)? At(string text, int i)
    {
        if (i < 0 || i + 1 >= text.Length || !Starts(text[i]) || text[i + 1] is < Second or >= '\uF800') return null;
        int id = text[i] - First + (text[i + 1] - Second) * Most, end = i + 2;
        (string Tex, int Length) kept;
        lock (Kept) { if (id >= Kept.Count) return null; kept = Kept[id]; }
        while (end < text.Length && end - i < kept.Length && text[end] == Blank) end++;
        return (kept.Tex, end - i, kept.Length);
    }

    /// <summary>The text with blank signs where places are held, for what sets the letters.</summary>
    public static string Blanked(string text) => string.Create(text.Length, text, static (made, from) =>
    {
        for (int i = 0; i < made.Length; i++) made[i] = from[i] is >= First and < '\uF800' ? Blank : from[i];
    });

    /// <summary>
    /// A stretch of a text that comes in by itself (a letter, a word): with a formula's first sign comes the whole formula, and
    /// with the others nothing.
    /// </summary>
    public static (int Start, int Length) Whole(string text, int start, int length)
    {
        while (length > 0 && start < text.Length && text[start] is Blank or >= Second and < '\uF800') { start++; length--; }
        int last = start + length - 1;
        while (last > start && !Starts(text[last]) && text[last] is Blank or >= Second and < '\uF800') last--;
        return length > 0 && last < text.Length && At(text, last) is { } f ? (start, last - start + f.Length) : (start, Math.Max(0, length));
    }

    // ------------------------------------------------------------------ the check before rendering

    /// <summary>The words viewers read in a scene that may hold formulae, each with what it is.</summary>
    private static IEnumerable<(string What, string? Text)> Texts(Scene s)
    {
        yield return ("the title", s.Title);
        yield return ("the subtitle", s.Subtitle);
        yield return ("the caption", s.Caption);
        yield return ("the rule", s.Rule);
        foreach (var p in s.Points) yield return ("a point", p.Text);
        foreach (var o in s.Overlays) yield return ("an overlay", o.Text);
        foreach (var step in s.Steps) yield return ("a step's note", step.Note);
        foreach (var n in s.Nodes) { yield return ("a box", n.Title); foreach (var line in n.Lines) yield return ("a box", line); }
        foreach (var e in s.Edges) yield return ("an arrow's label", e.Label);
        foreach (var words in Elements.Words(s)) yield return ("an element", words);
    }

    internal static IEnumerable<string> Problems(Scene s) =>
        Texts(s).SelectMany(t => Problems(t.Text).Select(p => $"in {t.What}, {p}")).Concat(SceneFamilies.Of(s.Kind) is { } family ? family.Words(s).SelectMany(Problems) : Enumerable.Empty<string>()).Distinct();
}
