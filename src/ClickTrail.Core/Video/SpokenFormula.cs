using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public static partial class SpokenMath
{
    // ------------------------------------------------------------------ in the author's own words

    /// <summary>The author's words for signs ("≤": "at most") while a formula is being said, on this thread.</summary>
    [ThreadStatic] private static IReadOnlyDictionary<string, string>? _own;

    private static string? OwnWord(string sign) => _own is { } own && own.TryGetValue(sign, out var said) ? said : null;

    [GeneratedRegex("`([^`]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex Quoted();

    private static string Bare(string shown) => string.Concat(shown.Where(ch => !char.IsWhiteSpace(ch)));

    /// <summary>
    /// What "voice.pronounce" says about formulae: whole ones ("a² + b²", or "$a^2 + b^2$") and signs ("≤", or "\\le"). Words and
    /// letters are left to be replaced in the words made.
    /// </summary>
    private static (Dictionary<string, string> Whole, Dictionary<string, string> Signs) Own(IReadOnlyDictionary<string, string> pronounce)
    {
        var whole = new Dictionary<string, string>(StringComparer.Ordinal);
        var signs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, said) in pronounce)
        {
            string name = key.Trim();
            string? tex = MathInText.Find(name) is [{ } one] && one.Length == name.Length ? one.Tex : name.StartsWith('\\') ? name : null;
            if (tex is not null)
            {
                try { if (MathNotation.Parse(tex).Items is [MathSymbol symbol]) { signs[symbol.Text] = said; continue; } }
                catch (MathNotationException) { continue; }
                if (Shown(tex) is { } shown) whole[Bare(shown)] = said;
            }
            else if (name.Length == 1 && !char.IsAsciiLetterOrDigit(name[0])) signs[name == "-" ? "−" : name] = said;
            else if (Is(name)) whole[Bare(name)] = said;
        }
        return (whole, signs);
    }

    /// <summary>A formula as it is said, with the author's own words where there are some.</summary>
    public static string Say(string tex, IReadOnlyDictionary<string, string>? pronounce)
    {
        if (pronounce is not { Count: > 0 }) return Say(tex);
        var (whole, signs) = Own(pronounce);
        if (whole.Count > 0 && Shown(tex) is { } shown && whole.TryGetValue(Bare(shown), out var said)) return said;
        var before = _own;
        _own = signs;
        try { return Say(tex); }
        finally { _own = before; }
    }

    /// <summary>A text for the voice with the formulae between backticks ("`a² + b²`") in words, the author's own first.</summary>
    internal static string InSpeech(string text, IReadOnlyDictionary<string, string>? pronounce)
    {
        if (!text.Contains('`')) return text;
        var own = pronounce is { Count: > 0 } ? Own(pronounce) : default;
        return Quoted().Replace(text, m =>
        {
            string shown = m.Groups[1].Value;
            if (own.Whole is not null && own.Whole.TryGetValue(Bare(shown), out var said)) return said;
            // "H₂O" is for the chemists (see SpokenChemistry), not "H sub 2 O".
            return Is(shown) && SpokenChemistry.OfShown(shown) is null ? Say(OfShown(shown), pronounce) : m.Value;
        });
    }

    /// <summary>"d y" over "d x" is said "d y by d x", as teachers say it; null for any other fraction.</summary>
    private static string? Rate(MathFraction f)
    {
        static (string Sign, int Power)? Small(MathNode n) => n switch
        {
            MathRow { Items: [var first, ..] } => Small(first),
            MathSymbol { Text: "d" or "∂" } s => (s.Text, 1),
            MathScripts { Base: MathSymbol { Text: "d" or "∂" } s, Sub: null } => (s.Text, 2),
            _ => null,
        };
        return f.Bar && Small(f.Top) is { } a && Small(f.Bottom) is { } b && a.Sign == b.Sign && f.Bottom is MathRow { Items.Count: > 1 } ? $"{Tidy(Of(f.Top))} by {Tidy(Of(f.Bottom))}" : null;
    }

    /// <summary>Powers that are no powers: a matrix turned over (Aᵀ), an inverse (f⁻¹), a complement (Aᶜ).</summary>
    private static string? Turned(MathScripts s, string power) => s.Base switch
    {
        MathSymbol { Text.Length: 1 } a when char.IsUpper(a.Text[0]) && power is "T" or "transposed" => " transposed",
        MathSymbol { Text.Length: 1 } a when (char.IsUpper(a.Text[0]) || Names(s.Base)) && power is "minus 1" => " inverse",
        MathSymbol { Function: true } when power is "minus 1" => " inverse",
        MathScripts inner => Turned(inner, power),
        _ => null,
    };
}
