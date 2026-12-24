using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Text;

/// <summary>
/// Normalises text captured from other applications (window titles, UI Automation names) and user comments.
/// Removes control characters, bidirectional overrides and zero-width characters that could spoof how text
/// is displayed, collapses whitespace and bounds the length. It does not escape for any output format;
/// exporters escape separately.
/// </summary>
public static class UntrustedText
{
    public const int DefaultMaxLength = 200;
    public const int MaxCommentLength = 4000;

    public static string? SingleLine(string? value, int maxLength = DefaultMaxLength) => OneLine(value, maxLength, fixedSpaces: false);

    /// <summary>One line of a guide's own words, such as the sentence of a step. Its fixed spaces stay: French has them inside its quotation marks and before some signs.</summary>
    public static string? Sentence(string? value, int maxLength = DefaultMaxLength) => OneLine(value, maxLength, fixedSpaces: true);

    private static string? OneLine(string? value, int maxLength, bool fixedSpaces)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var sb = new StringBuilder(Math.Min(value.Length, maxLength + 8));
        bool lastSpace = false;
        for (int i = 0; i < value.Length; i++)
        {
            char ch = value[i];
            if (IsInvisibleFormatting(ch) && !Joins(value, i)) continue;
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                bool stays = fixedSpaces && ch is (char)0x00A0 or (char)0x202F;
                if (!lastSpace && sb.Length > 0) sb.Append(stays ? ch : ' ');
                else if (stays && sb.Length > 0) sb[^1] = ch;
                lastSpace = true;
                continue;
            }
            sb.Append(ch);
            lastSpace = false;
        }
        var s = sb.ToString().Trim();
        if (s.Length == 0) return null;
        return Truncate(s, maxLength);
    }

    /// <summary>Keeps line breaks (normalised to \n) but removes other control and formatting characters.</summary>
    public static string Multiline(string? value, int maxLength = MaxCommentLength)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var normalized = value.Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new StringBuilder(normalized.Length);
        for (int i = 0; i < normalized.Length; i++)
        {
            char ch = normalized[i];
            if (ch == '\n') { sb.Append('\n'); continue; }
            if (ch == '\t') { sb.Append("    "); continue; }
            if (IsInvisibleFormatting(ch) && !Joins(normalized, i) || char.IsControl(ch)) continue;
            if (ch is (char)0x2028 or (char)0x2029) { sb.Append('\n'); continue; }
            sb.Append(ch);
        }
        var lines = sb.ToString().Split('\n').Select(l => l.TrimEnd());
        var s = string.Join("\n", lines).Trim('\n');
        return Truncate(s, maxLength);
    }

    /// <summary>
    /// Whether an invisible joiner belongs to the text: words of Persian, Hindi and other scripts have one between two
    /// letters, and some emoji are several joined ones. Between any other letters it could only deceive.
    /// </summary>
    private static bool Joins(string text, int at)
    {
        if (text[at] is not ((char)0x200C or (char)0x200D) || at == 0 || at == text.Length - 1) return false;
        char before = text[at - 1], after = text[at + 1];
        if (Joining(before) && Joining(after)) return true;
        return text[at] == (char)0x200D && (after is >= (char)0xD83C and <= (char)0xD83E || Sign(after))
            && (char.IsLowSurrogate(before) && at > 1 && text[at - 2] is >= (char)0xD83C and <= (char)0xD83E || before == (char)0xFE0F || Sign(before));

        // Arabic and the scripts beside it, those of India, Burmese and Khmer.
        static bool Joining(char c) => c is >= (char)0x0620 and <= (char)0x0DFF or >= (char)0x1000 and <= (char)0x109F or >= (char)0x1780 and <= (char)0x17FF or >= (char)0xFB50 and <= (char)0xFEFC;
        static bool Sign(char c) => c is >= (char)0x2190 and <= (char)0x2BFF;
    }

    private static bool IsInvisibleFormatting(char ch) =>
        ch is >= (char)0x202A and <= (char)0x202E      // LRE, RLE, PDF, LRO, RLO
            or >= (char)0x2066 and <= (char)0x2069     // LRI, RLI, FSI, PDI
            or (char)0x200E or (char)0x200F            // LRM, RLM
            or >= (char)0x200B and <= (char)0x200D     // zero-width space and joiners
            or (char)0xFEFF or (char)0x061C or (char)0x00AD; // BOM, Arabic letter mark, soft hyphen

    private static string Truncate(string s, int maxLength)
    {
        if (s.Length <= maxLength) return s;
        // Do not split surrogate pairs or combining sequences.
        var info = new StringInfo(s);
        var sb = new StringBuilder(maxLength + 1);
        for (int i = 0; i < info.LengthInTextElements; i++)
        {
            var el = info.SubstringByTextElements(i, 1);
            if (sb.Length + el.Length > maxLength - 1) break;
            sb.Append(el);
        }
        return sb.ToString().TrimEnd() + "…";
    }
}
