using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace ClickTrail.Core.Text;

/// <summary>
/// The words of ClickTrail's own windows in the language that somebody chose. The program is written in English, and a translation is looked
/// up by the English text: what has no translation stays English. What ClickTrail writes into guides and videos has a language of its own
/// (<see cref="GuideWords"/>), and so do the command line and the pages for AI assistants, which are English.
/// </summary>
/// <remarks>The language is chosen once, before the first window is made. Texts that are kept in a table for the whole program are kept in
/// English and translated when they are shown.</remarks>
public static class AppWords
{
    private static LanguageWords _used = LanguageWords.English;
    // Only in tests: a language for one test and the work it starts, while others run in English beside it.
    private static readonly AsyncLocal<LanguageWords?> _tried = new();
    private static volatile bool _isTried;

    /// <summary>All words of the chosen language.</summary>
    public static LanguageWords Words => _isTried ? _tried.Value ?? _used : _used;

    /// <summary>The language of the windows, for example "de".</summary>
    public static string Language => Words.Language;

    /// <summary>A text of a window in the chosen language.</summary>
    public static string T(string text) => Words.Find(text, null) ?? text;

    /// <summary>A text with numbers or names in it. They stand as {0}, {1} in the text that is looked up, so a translation can put them in another order.</summary>
    public static string T(AppText text)
    {
        string key = text.Key;
        return Fill(Words.Find(key, text.Number) ?? key, text.Values);
    }

    /// <summary>
    /// A text for one thing, and one for any other number of them. The number stands beside the texts, because it need not be the first in them.
    /// A language with more forms than two gives them in the translation of the second text.
    /// </summary>
    public static string T(int number, string one, string many) => number == 1 ? T(one) : Words.Find(many, number) ?? many;
    public static string T(int number, string one, AppText many) => number == 1 ? T(one) : Of(many, number);
    public static string T(int number, AppText one, AppText many) => Of(number == 1 ? one : many, number);

    private static string Of(AppText text, int number)
    {
        string key = text.Key;
        return Fill(Words.Find(key, number) ?? key, text.Values);
    }

    /// <summary>The same with numbers written in a certain way.</summary>
    public static string T(IFormatProvider how, [InterpolatedStringHandlerArgument(nameof(how))] AppText text) => T(text);

    /// <summary>The text as it is. Marks a text that is kept in English and translated when it is shown, so that it is in the list of texts.</summary>
    public static string N(string text) => text;

    /// <summary>Takes a language; null or empty for that of the system. English when there is no translation.</summary>
    public static void Use(string? language) => _used = Choose(language);

    /// <summary>The words that a choice leads to: those of the system's language for null, and English where there are none.</summary>
    public static (string Code, string Name) Found(string? language) => Choose(language) is var t ? (t.Language, t.Name) : default;

    /// <summary>For tests: a language for this thread and what it starts; null for English again.</summary>
    internal static void Try(string? language) => (_tried.Value, _isTried) = (language is null ? null : Choose(language), true);

    /// <summary>For tests: words that are made as they are asked for.</summary>
    internal static void Try(Func<string, string?> words) => (_tried.Value, _isTried) = (new LanguageWords("qps", "Made up", null, words), true);

    /// <summary>Every language there are words for, with its name in itself. English comes first.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages()
    {
        var found = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in WordFile.Shipped) found[code] = WordFile.NameOf(code);
        foreach (var file in WordFile.Own()) if (WordFile.TryRead(file) is { } own) found[own.Language] = own.Name;
        found.Remove("en");
        return [("en", "English"), .. found.OrderBy(l => l.Value, StringComparer.CurrentCultureIgnoreCase).Select(l => (l.Key, l.Value))];
    }

    private static LanguageWords Choose(string? language) => LanguageWords.Choose(string.IsNullOrWhiteSpace(language) ? CultureInfo.CurrentUICulture.Name : language.Trim());

    /// <summary>Puts the numbers and names into a text. A place that a translation has lost is left out, and never stops the program.</summary>
    internal static string Fill(string words, IReadOnlyList<string> values)
    {
        if (!words.Contains('{', StringComparison.Ordinal) && !words.Contains('}', StringComparison.Ordinal)) return words;
        var made = new StringBuilder(words.Length + 16);
        for (int i = 0; i < words.Length; i++)
        {
            char c = words[i];
            if (c is '{' or '}' && i + 1 < words.Length && words[i + 1] == c) { made.Append(c); i++; }
            else if (c == '{' && Place(words, i) is { } place && place.Number < values.Count) { made.Append(values[place.Number]); i = place.End; }
            else made.Append(c);
        }
        return made.ToString();
    }

    /// <summary>The place for a number or name that begins here: "{0}".</summary>
    internal static (int Number, int End)? Place(string words, int at)
    {
        int end = at + 1;
        while (end < words.Length && char.IsAsciiDigit(words[end])) end++;
        return end > at + 1 && end < words.Length && words[end] == '}' && end - at < 4 ? (int.Parse(words.AsSpan(at + 1, end - at - 1), CultureInfo.InvariantCulture), end) : null;
    }
}

/// <summary>A text with numbers and names in it, on its way to be translated. Made by the compiler from <c>$"…"</c>.</summary>
[InterpolatedStringHandler]
public ref struct AppText
{
    private readonly StringBuilder _key;
    private readonly List<string> _values;
    private readonly IFormatProvider? _how;

    public AppText(int literalLength, int formattedCount, IFormatProvider? how = null) =>
        (_key, _values, _how) = (new StringBuilder(literalLength + formattedCount * 3), new List<string>(formattedCount), how);

    internal readonly string Key => _key.ToString();
    internal readonly IReadOnlyList<string> Values => _values;
    /// <summary>The first number: it says which of a language's plural forms is right.</summary>
    internal double? Number { get; private set; }

    public readonly void AppendLiteral(string value) => _key.Append(value.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal));

    public void AppendFormatted<TValue>(TValue value, int alignment = 0, string? format = null)
    {
        string text = value is IFormattable f ? f.ToString(format, _how ?? CultureInfo.CurrentCulture) : value?.ToString() ?? "";
        if (Math.Abs(alignment) > text.Length) text = alignment > 0 ? text.PadLeft(alignment) : text.PadRight(-alignment);
        _key.Append('{').Append(_values.Count.ToString(CultureInfo.InvariantCulture)).Append('}');
        _values.Add(text);
        Number ??= value switch { int n => n, long n => n, double n => n, float n => n, uint n => n, ulong n => n, short n => n, byte n => n, decimal n => (double)n, _ => null };
    }

    public void AppendFormatted<TValue>(TValue value, string? format) => AppendFormatted(value, 0, format);
}
