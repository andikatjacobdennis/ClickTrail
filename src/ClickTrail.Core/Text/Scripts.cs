using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Text;

/// <summary>What the writing systems of the world need: which run from right to left, and which have letters that change with their neighbours.</summary>
public static class Scripts
{
    /// <summary>Whether a text begins in a script that runs from right to left: its first letter decides.</summary>
    public static bool RunsRightToLeft(string? text) => Direction(text) < 0;

    /// <summary>The direction of a text's first letter: 1 to the right, -1 to the left, 0 when it has no letters.</summary>
    public static int Direction(string? text)
    {
        foreach (var r in (text ?? "").EnumerateRunes())
        {
            if (IsRightToLeft(r.Value)) return -1;
            if (Rune.IsLetter(r)) return 1;
        }
        return 0;
    }

    /// <summary>
    /// A sentence with a full stop at its end, the one its script has: "।" after Hindi, "。" after Chinese. A text that ends with a mark of its own, also
    /// inside brackets or quotation marks, stays as it is, and so do scripts that have none.
    /// </summary>
    public static string Sentence(string text)
    {
        var said = text.TrimEnd();
        if (said.Length == 0) return text;
        for (int at = said.Length - 1; at >= 0; at--)
        {
            if (".…!?。！？।॥؟۔།༎။៕።".Contains(said[at])) return text;
            if (said[at] is not (')' or '»' or '”' or '’' or '"' or '\'' or '\u202C')) break;
        }
        for (int at = said.Length - 1; at >= 0; at--)
        {
            if (!char.IsLetter(said[at]) && !char.IsLetterOrDigit(said[at]) && CharUnicodeInfo.GetUnicodeCategory(said[at]) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)) continue;
            return (int)said[at] switch
            {
                >= 0x0900 and < 0x0A80 or >= 0x0B00 and < 0x0B80 => text + "।",   // Hindi and its relatives, Bengali, Punjabi, Odia
                >= 0x0E00 and < 0x0F00 => text,                                    // Thai and Lao end a sentence with a space
                >= 0x0F00 and < 0x1000 => text + "།",
                >= 0x1000 and < 0x10A0 => text + "။",
                >= 0x1200 and < 0x1380 => text + "።",
                >= 0x1780 and < 0x1800 => text + "។",
                >= 0x3040 and < 0xA000 => text + "。",                              // Chinese and Japanese
                _ => text + ".",
            };
        }
        return text + ".";
    }

    /// <summary>How a text runs, when that is not the way of the page around it: "rtl", "ltr" or nothing.</summary>
    public static string? Other(string? text, bool rightToLeft) => Direction(text) is var to && to != 0 && to < 0 != rightToLeft ? to < 0 ? "rtl" : "ltr" : null;

    /// <summary>
    /// A text that runs to the right, kept together for a place in a sentence that runs to the left: without these signs, which nobody sees,
    /// its brackets and full stops would end up on the wrong side.
    /// </summary>
    public static string Within(string text) => Direction(text) > 0 && text.IndexOfAny(['\n', '\u202A', '\u202C']) < 0 ? '\u202A' + text + '\u202C' : text;

    /// <summary>
    /// Whether drawing one glyph after the other would be wrong: letters that join or change place, marks above and under them, and everything
    /// that runs from right to left.
    /// </summary>
    public static bool NeedShaping(string? text)
    {
        foreach (var r in (text ?? "").EnumerateRunes())
        {
            if (r.Value < 0x300) continue;
            if (IsRightToLeft(r.Value) || Changes(r.Value)) return true;
            if (Rune.GetUnicodeCategory(r) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) return true;
        }
        return false;
    }

    /// <summary>Hebrew, Arabic and their relatives.</summary>
    public static bool IsRightToLeft(int codePoint) => codePoint is >= 0x590 and < 0x900 or >= 0xFB1D and < 0xFE00 or >= 0xFE70 and < 0xFEFF or 0x200F or >= 0x10800 and < 0x11000 or >= 0x1E800 and < 0x1F000;

    /// <summary>Scripts from left to right whose letters join, change or trade places: those of India and its neighbours, Tibetan, Burmese, Khmer, Mongolian and more.</summary>
    public static bool Changes(int codePoint) => codePoint is >= 0x900 and < 0x10A0 or >= 0x1100 and < 0x1200 or >= 0x1700 and < 0x18B0 or >= 0x1900 and < 0x1CD0 or >= 0xA800 and < 0xAC00
        or >= 0x11000 and < 0x12000 or 0x200D;
}
