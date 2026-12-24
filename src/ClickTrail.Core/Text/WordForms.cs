namespace ClickTrail.Core.Text;

/// <summary>
/// A translation: one text, or one for each form that the language has for numbers. English and German have two (1 step, 2 steps), Polish has
/// three, Arabic six, Japanese one. The names of the forms are the usual ones of the translators' world.
/// </summary>
public sealed class WordForms
{
    public static IReadOnlyList<string> Names { get; } = ["zero", "one", "two", "few", "many", "other"];
    private const int Zero = 0, One = 1, Two = 2, Few = 3, Many = 4, Other = 5;

    private readonly string?[] _forms = new string?[6];

    public WordForms(string text) => _forms[Other] = text;

    public WordForms(IEnumerable<(string Name, string Text)> forms)
    {
        foreach (var (name, text) in forms)
            if (Names.ToList().IndexOf(name) is >= 0 and var i) _forms[i] = text;
            else throw new InvalidDataException($"\"{name}\" is no form for numbers. Use {string.Join(", ", Names)}.");
    }

    public bool IsEmpty => _forms.All(string.IsNullOrWhiteSpace);
    public bool IsOne => _forms.Take(Other).All(f => f is null);
    public IEnumerable<(string Name, string Text)> All => Names.Select((n, i) => (n, _forms[i])).Where(f => f.Item2 is not null)!;

    public string? For(string language, double? number)
    {
        var form = number is { } n ? _forms[FormOf(language, n)] ?? _forms[Other] : _forms[Other];
        form ??= _forms.LastOrDefault(f => f is not null);
        return string.IsNullOrWhiteSpace(form) ? null : form;
    }

    /// <summary>The forms that a language uses for whole numbers.</summary>
    public static IReadOnlyList<string> Of(string language) =>
        Enumerable.Range(0, 200).Append(1000).Append(1_000_000).Select(n => FormOf(language, n)).Distinct().Order().Select(i => Names[i]).ToList();

    /// <summary>Which form a number takes, by the rules of the Unicode Common Locale Data Repository.</summary>
    internal static int FormOf(string language, double number)
    {
        double n = Math.Abs(number);
        bool whole = n == Math.Floor(n) && n < 1e15;
        long i = (long)Math.Min(n, 1e15), ten = i % 10, hundred = i % 100;
        switch (language.Split('-')[0].ToLowerInvariant())
        {
            case "ja" or "zh" or "ko" or "vi" or "th" or "id" or "ms" or "lo" or "my" or "km": return Other;
            case "fr" or "hy": return i is 0 or 1 ? One : Other;
            case "pt": return i is 0 or 1 ? One : Other;
            case "hi" or "bn" or "gu" or "kn" or "fa" or "am" or "zu" or "as": return i == 0 || n == 1 ? One : Other;
            case "ru" or "uk" or "be":
                return !whole ? Other : ten == 1 && hundred != 11 ? One : ten is >= 2 and <= 4 && hundred is not (>= 12 and <= 14) ? Few : Many;
            case "hr" or "sr" or "bs":
                return !whole ? Other : ten == 1 && hundred != 11 ? One : ten is >= 2 and <= 4 && hundred is not (>= 12 and <= 14) ? Few : Other;
            case "pl":
                return !whole ? Other : i == 1 ? One : ten is >= 2 and <= 4 && hundred is not (>= 12 and <= 14) ? Few : Many;
            case "cs" or "sk": return !whole ? Many : i == 1 ? One : i is >= 2 and <= 4 ? Few : Other;
            case "sl": return !whole ? Few : hundred == 1 ? One : hundred == 2 ? Two : hundred is 3 or 4 ? Few : Other;
            case "lt": return !whole ? Many : ten == 1 && hundred is not (>= 11 and <= 19) ? One : ten >= 2 && hundred is not (>= 11 and <= 19) ? Few : Other;
            case "lv": return !whole ? Other : ten == 0 || hundred is >= 11 and <= 19 ? Zero : ten == 1 ? One : Other;
            case "ro": return i == 1 && whole ? One : !whole || i == 0 || hundred is >= 1 and <= 19 ? Few : Other;
            case "ar": return !whole ? Other : i switch { 0 => Zero, 1 => One, 2 => Two, _ => hundred is >= 3 and <= 10 ? Few : hundred >= 11 ? Many : Other };
            case "he": return !whole ? Other : i == 1 ? One : i == 2 ? Two : Other;
            default: return n == 1 ? One : Other;
        }
    }
}
