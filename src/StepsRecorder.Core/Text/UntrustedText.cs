using System.Globalization;
using System.Text;

namespace StepsRecorder.Core.Text;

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

    public static string? SingleLine(string? value, int maxLength = DefaultMaxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var sb = new StringBuilder(Math.Min(value.Length, maxLength + 8));
        bool lastSpace = false;
        foreach (var ch in value)
        {
            if (IsInvisibleFormatting(ch)) continue;
            bool space = char.IsWhiteSpace(ch) || char.IsControl(ch);
            if (space)
            {
                if (!lastSpace && sb.Length > 0) sb.Append(' ');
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
        foreach (var ch in normalized)
        {
            if (ch == '\n') { sb.Append('\n'); continue; }
            if (ch == '\t') { sb.Append("    "); continue; }
            if (IsInvisibleFormatting(ch) || char.IsControl(ch)) continue;
            if (ch is (char)0x2028 or (char)0x2029) { sb.Append('\n'); continue; }
            sb.Append(ch);
        }
        var lines = sb.ToString().Split('\n').Select(l => l.TrimEnd());
        var s = string.Join("\n", lines).Trim('\n');
        return Truncate(s, maxLength);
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
