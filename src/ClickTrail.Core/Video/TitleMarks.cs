using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>
/// Marks in a card's title (and the video's title, which the opening card shows): <c>*words*</c> are the accent, drawn
/// in a slanted serif in the accent colour, and <c>==words==</c> get a highlighter stroke that wipes in behind them.
/// A subtitle, already in the accent colour, is drawn with its marks left out. A mark opens before a word (or, a star,
/// between two letters of one: <c>Click*Trail*</c>) and closes after one, so "3 * 4", "2*3*4" and "a == b" are left as
/// they are; <c>\*</c> and <c>\=</c> are a plain star and equals sign.
/// Anything that leaves the picture (chapters, captions, files) uses <see cref="Plain"/>.
/// </summary>
public static class TitleMarks
{
    /// <summary>A marked stretch of the plain text.</summary>
    public readonly record struct Span(int Start, int Length, bool Highlight);

    /// <summary>The title without its marks, and where each mark was in it.</summary>
    public static (string Text, IReadOnlyList<Span> Spans) Parse(string? title)
    {
        if (string.IsNullOrEmpty(title) || (title.IndexOf('*') < 0 && !title.Contains("==", StringComparison.Ordinal) && title.IndexOf('\\') < 0))
            return (title ?? "", Array.Empty<Span>());
        var text = new StringBuilder(title.Length);
        var spans = new List<Span>();
        int? accentFrom = null, markFrom = null;
        for (int i = 0; i < title.Length; i++)
        {
            char c = title[i];
            if (c == '\\' && i + 1 < title.Length && title[i + 1] is '*' or '=' or '\\')
            {
                text.Append(title[++i]);
                continue;
            }
            bool pair = c == '=' && i + 1 < title.Length && title[i + 1] == '=';
            if (c == '*' || pair)
            {
                int width = pair ? 2 : 1;
                ref int? from = ref pair ? ref markFrom : ref accentFrom;
                char before = i > 0 ? title[i - 1] : ' ', after = i + width < title.Length ? title[i + width] : ' ';
                // A star between two letters opens a mark inside a word ("Click*Trail*"); between digits it is a sum.
                bool inWord = !pair && char.IsLetter(before) && char.IsLetter(after);
                if (from is null && !char.IsWhiteSpace(after) && (char.IsWhiteSpace(before) || char.IsPunctuation(before) || i == 0 || inWord)
                    && Closes(title, i + width, pair))
                {
                    from = text.Length;
                    i += width - 1;
                    continue;
                }
                if (from is int start && !char.IsWhiteSpace(before) && text.Length > start)
                {
                    spans.Add(new Span(start, text.Length - start, pair));
                    from = null;
                    i += width - 1;
                    continue;
                }
            }
            text.Append(c);
        }
        return (text.ToString(), spans.OrderBy(s => s.Start).ToList());
    }

    /// <summary>The title as it reads in a file: without marks, its formulae written with signs.</summary>
    public static string Plain(string? title) => Parse(MathInText.Shown(title)).Text;

    /// <summary>Whether a mark opened at <paramref name="at"/> is closed later in the title.</summary>
    private static bool Closes(string title, int at, bool pair)
    {
        for (int j = at + 1; j < title.Length; j++)
        {
            if (title[j - 1] == '\\') continue;
            if (pair ? title[j] == '=' && j + 1 < title.Length && title[j + 1] == '=' : title[j] == '*')
                if (!char.IsWhiteSpace(title[j - 1])) return true;
        }
        return false;
    }
}
