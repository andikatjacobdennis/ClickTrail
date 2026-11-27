using System.Text;
using StepsRecorder.Core.Text;

namespace StepsRecorder.Export;

/// <summary>
/// Escaping for CommonMark/GFM. Captured text is untrusted: it is first normalised with <see cref="UntrustedText"/>,
/// then every character that can open inline markup, raw HTML, entities, links, tables, strikethrough or math is
/// backslash-escaped. Block-level markers are escaped at the start of lines. No raw HTML is ever produced.
/// </summary>
public static class MarkdownText
{
    // Always escaped: backslash escapes are valid for all ASCII punctuation in CommonMark.
    private const string InlineSpecials = "\\`*_[]<>#|~&$!{}";

    /// <summary>Escapes a single-line value (newlines become spaces).</summary>
    public static string Inline(string? value)
    {
        var s = UntrustedText.SingleLine(value, 2000);
        if (s is null) return "";
        return EscapeLine(s, atLineStart: false);
    }

    /// <summary>Escapes multi-line text, returning one escaped string per line.</summary>
    public static IReadOnlyList<string> Lines(string? value)
    {
        var s = UntrustedText.Multiline(value, UntrustedText.MaxCommentLength);
        if (s.Length == 0) return Array.Empty<string>();
        return s.Split('\n').Select(l => EscapeLine(l, atLineStart: true)).ToList();
    }

    private static string EscapeLine(string s, bool atLineStart)
    {
        var sb = new StringBuilder(s.Length + 8);
        int firstNonSpace = -1;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != ' ') { firstNonSpace = i; break; }
        }

        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            bool escape = InlineSpecials.IndexOf(c) >= 0;
            if (!escape && atLineStart && i == firstNonSpace)
            {
                // List items, setext underlines and thematic breaks.
                escape = c is '-' or '+' or '=';
            }
            if (!escape && atLineStart && c is '.' or ')' && i > 0 && IsLeadingNumber(s, firstNonSpace, i))
            {
                escape = true; // ordered list marker "1." or "1)"
            }
            if (escape) sb.Append('\\');
            sb.Append(c);
        }
        // Four leading spaces would start an indented code block.
        var result = sb.ToString();
        if (atLineStart && firstNonSpace >= 4) result = result.TrimStart(' ');
        return result;
    }

    private static bool IsLeadingNumber(string s, int start, int end)
    {
        if (start < 0 || end - start is < 1 or > 9) return false;
        for (int i = start; i < end; i++)
            if (!char.IsAsciiDigit(s[i])) return false;
        return true;
    }
}
