using System.Text.RegularExpressions;
using System.Windows.Media;

namespace ClickTrail.Windows;

/// <summary>
/// Colours for the files that systems are built from. In the indented notation (settings, pipelines) the names stand out, not
/// every word with a capital; in an image's build file the word each line starts with.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>Marks the notation; its words are coloured by where they stand.</summary>
    private static readonly HashSet<string> IndentedWords = new(StringComparer.Ordinal) { "true", "false", "null" };
    private static readonly HashSet<string> ImageFileWords = new(StringComparer.Ordinal)
    {
        "FROM", "RUN", "COPY", "ADD", "ENV", "EXPOSE", "CMD", "ENTRYPOINT", "WORKDIR", "USER", "LABEL", "ARG", "VOLUME", "HEALTHCHECK", "SHELL", "STOPSIGNAL", "ONBUILD", "AS",
    };

    /// <summary>The coloured pieces of a line in one of these notations; null for every other language.</summary>
    private static IEnumerable<(string Text, Color Colour)>? SystemTokens(HashSet<string>? keywords, string line) =>
        ReferenceEquals(keywords, IndentedWords) ? IndentedTokens(line) : ReferenceEquals(keywords, ImageFileWords) ? ImageFileTokens(line) : null;

    [GeneratedRegex(@"(?<comment>^\s*\#.*$)|(?<word>(?:(?<=^\s*)[A-Z]+|(?<=^\s*FROM\s.*\s)AS)(?=\s|$))|(?<string>""(?:[^""\\]|\\.)*""?)|(?<place>\$\{[^}]*\}|\$\w+)|(?<option>(?<=\s)--[\w-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex ImageFilePart();

    private static IEnumerable<(string Text, Color Colour)> ImageFileTokens(string line)
    {
        int plain = 0;
        foreach (Match m in ImageFilePart().Matches(line))
        {
            if (m.Groups["word"].Success && !ImageFileWords.Contains(m.Value)) continue;
            if (m.Index > plain) yield return (line[plain..m.Index], CodeText);
            yield return (m.Value, m.Groups["comment"].Success ? CodeComment : m.Groups["word"].Success ? CodeKeyword : m.Groups["string"].Success ? CodeString : m.Groups["place"].Success ? CodeMethod : CodeType);
            plain = m.Index + m.Length;
        }
        if (plain < line.Length) yield return (line[plain..], CodeText);
    }

    [GeneratedRegex(@"^(?<lead>\s*(?:-\s+)*)(?<key>""[^""]*""|'[^']*'|<<|[^\s""'#\[\]{}|>&*!%@`][^:#]*?)(?=\s*:(?:\s|$))", RegexOptions.CultureInvariant)]
    private static partial Regex IndentedKey();

    [GeneratedRegex(@"(?<comment>(?<![^\s])\#.*$)|(?<string>(?<!\w)""(?:[^""\\]|\\.)*""?|(?<!\w)'(?:[^']|'')*'?)|(?<place>\$\{\{.*?\}\}|\$\([^)]*\)|(?<![^\s\[,])[&*][\w-]+)|(?<number>(?<![\w.\-/:])\d+(?:\.\d+)?(?![\w.\-/:]))|(?<word>(?<![\w.\-/])(?:true|false|null)(?![\w.\-/]))|(?<other>.)", RegexOptions.CultureInvariant)]
    private static partial Regex IndentedValue();

    private static IEnumerable<(string Text, Color Colour)> IndentedTokens(string line)
    {
        int from = 0;
        if (IndentedKey().Match(line) is { Success: true } key)
        {
            if (key.Groups["lead"].Length > 0) yield return (key.Groups["lead"].Value, CodeText);
            yield return (key.Groups["key"].Value, CodeKeyword);
            from = key.Length;
        }
        // Letters of one colour are kept together: they are drawn as one word.
        int plain = from;
        foreach (Match m in IndentedValue().Matches(line, from))
        {
            if (m.Groups["other"].Success) continue;
            if (m.Index > plain) yield return (line[plain..m.Index], CodeText);
            yield return (m.Value, m.Groups["comment"].Success ? CodeComment : m.Groups["string"].Success ? CodeString : m.Groups["number"].Success ? CodeNumber : m.Groups["place"].Success ? CodeMethod : CodeType);
            plain = m.Index + m.Length;
        }
        if (plain < line.Length) yield return (line[plain..], CodeText);
    }
}
