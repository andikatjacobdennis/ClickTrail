using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;

namespace ClickTrail.Core.Text;

/// <summary>
/// ClickTrail's own texts in one language: those that come with the program, and over them those of a file in the folder of the person. A text is
/// looked up by its English words, and what has no translation stays English.
/// </summary>
public sealed class LanguageWords
{
    public static LanguageWords English { get; } = new("en", "English", null, null);
    private static readonly ConcurrentDictionary<string, LanguageWords> _read = new(StringComparer.OrdinalIgnoreCase);

    private readonly FrozenDictionary<string, WordForms>? _words;
    private readonly Func<string, string?>? _made;

    internal LanguageWords(string language, string name, FrozenDictionary<string, WordForms>? words, Func<string, string?>? made) =>
        (Language, Name, _words, _made) = (language, name, words, made);

    /// <summary>The code of the language, for example "de".</summary>
    public string Language { get; }
    /// <summary>The name of the language in itself.</summary>
    public string Name { get; }
    public bool IsEnglish => _words is null && _made is null;

    /// <summary>
    /// The words for what is written in a language; English for null, and where there are none. They are read once: a file that is changed
    /// counts from the next start, as it does for the windows.
    /// </summary>
    public static LanguageWords Of(string? language) => string.IsNullOrWhiteSpace(language) ? English : _read.GetOrAdd(language.Trim(), Choose);

    /// <summary>For tests, which write such files.</summary>
    internal static void Forget() => _read.Clear();

    public string T(string text) => Find(text, null) ?? text;

    /// <summary>A text with numbers or names in it. They stand as {0}, {1} in the text that is looked up, so a translation can put them in another order.</summary>
    public string T(AppText text)
    {
        string key = text.Key;
        return AppWords.Fill(Find(key, text.Number) ?? key, text.Values);
    }

    /// <summary>The translation of a text; null when there is none.</summary>
    /// <param name="number">The number in it, which says what form the words take.</param>
    public string? Find(string text, double? number = null) =>
        _made is not null ? _made(text) : _words is not null && _words.TryGetValue(text, out var forms) ? forms.For(Language, number) : null;

    /// <summary>The words that a language leads to: its own, or those of the same language spoken elsewhere, or English.</summary>
    internal static LanguageWords Choose(string asked)
    {
        // "es-MX" takes the words of "es-MX", or else those of "es". "pt-BR" is also a good choice for "pt".
        for (var code = asked; ; code = code[..code.LastIndexOf('-')])
        {
            if (code.Equals("en", StringComparison.OrdinalIgnoreCase)) return English;
            if (Read(code) is { } found) return found;
            if (!code.Contains('-', StringComparison.Ordinal)) break;
        }
        // The same language as it is spoken elsewhere is better than English, when it is written in the same letters.
        var near = WordFile.Shipped.Concat(WordFile.Own().Select(f => Path.GetFileNameWithoutExtension(f)!)).FirstOrDefault(c => Video.LanguageCodes.Same(c, asked) && Letters(c) == Letters(asked));
        return near is not null && Read(near) is { } other ? other : English;

        // "zh-Hant" and "zh-TW" are written in other letters than "zh-Hans".
        static string Letters(string code)
        {
            for (var c = Video.LanguageCodes.Culture(code); c is { Name.Length: > 0 }; c = c.Parent)
                if (c.Name.Split('-').FirstOrDefault(p => p.Length == 4) is { } script) return script;
            return "";
        }
    }

    private static LanguageWords? Read(string code)
    {
        WordFile? shipped = WordFile.Of(code), own = WordFile.Own(code, null) is { } path ? WordFile.TryRead(path) : null;
        if (shipped is null && own is null) return null;
        var words = new Dictionary<string, WordForms>(StringComparer.Ordinal);
        foreach (var file in new[] { shipped, own })
            if (file is not null) foreach (var (text, forms) in file.Words) if (!forms.IsEmpty) words[text] = forms;
        return new LanguageWords((own ?? shipped)!.Language, (own ?? shipped)!.Name, words.ToFrozenDictionary(StringComparer.Ordinal), null);
    }
}
