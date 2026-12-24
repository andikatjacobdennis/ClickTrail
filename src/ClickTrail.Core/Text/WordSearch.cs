using System.Globalization;

namespace ClickTrail.Core.Text;

/// <summary>Finds words as people type them into a search box: capitals and accents make no difference, so "etape" finds "Étape".</summary>
public static class WordSearch
{
    private const CompareOptions Loosely = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    /// <summary>The words of what was typed.</summary>
    public static IReadOnlyList<string> Words(string? typed) => (typed ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Whether a text has a word, or a part of one, in it.</summary>
    public static bool Has(string? text, string word) => text is not null && CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, Loosely) >= 0;

    /// <summary>Whether every word is in one of the texts. Nothing typed finds everything.</summary>
    public static bool Has(IReadOnlyList<string> words, params ReadOnlySpan<string?> texts)
    {
        foreach (var word in words)
        {
            bool there = false;
            foreach (var text in texts) if (there = Has(text, word)) break;
            if (!there) return false;
        }
        return true;
    }
}
