using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClickTrail.Core.Storage;

namespace ClickTrail.Core.Text;

/// <summary>
/// The words of ClickTrail's windows in one language, in one file: each English text with its translation. Some languages come with the program.
/// A person can write another one, or change words of these, in a file of the folder "Languages".
/// </summary>
public sealed record WordFile(string Language, string Name, IReadOnlyDictionary<string, WordForms> Words)
{
    public const string Schema = "clicktrail.words.v1";
    private const string Resource = "words.";
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Every text of the windows, by the place where it is met first.</summary>
    public static IReadOnlyList<(string Place, IReadOnlyList<string> Texts)> Places => _places.Value;
    private static readonly Lazy<IReadOnlyList<(string, IReadOnlyList<string>)>> _places = new(() =>
    {
        using var json = JsonDocument.Parse(Stream("en") ?? throw new InvalidDataException("The list of texts is missing."));
        return json.RootElement.GetProperty("places").EnumerateObject().Select(p => (p.Name, (IReadOnlyList<string>)p.Value.EnumerateArray().Select(t => t.GetString()!).ToList())).ToList();
    });

    /// <summary>Every text of the windows.</summary>
    public static IReadOnlySet<string> Texts => _texts.Value;
    private static readonly Lazy<IReadOnlySet<string>> _texts = new(() => Places.SelectMany(p => p.Texts).ToHashSet(StringComparer.Ordinal));

    /// <summary>The languages that come with the program, without English.</summary>
    public static IReadOnlyList<string> Shipped { get; } = typeof(WordFile).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(Resource, StringComparison.Ordinal)).Select(n => n[Resource.Length..^".json".Length]).Where(c => c != "en").Order(StringComparer.Ordinal).ToList();

    private static Stream? Stream(string code) => typeof(WordFile).Assembly.GetManifestResourceStream(Resource + code + ".json");

    /// <summary>The words that come with the program; null when there are none in that language.</summary>
    public static WordFile? Of(string code)
    {
        if (Shipped.FirstOrDefault(c => c.Equals(code, StringComparison.OrdinalIgnoreCase)) is not { } known) return null;
        using var words = new StreamReader(Stream(known)!, Encoding.UTF8);
        return Parse(words.ReadToEnd());
    }

    /// <summary>The folder for words that a person wrote or changed.</summary>
    public static string Folder { get => _folder ?? Path.Combine(AppPaths.Collected, "Languages"); internal set => _folder = value; }
    private static string? _folder;

    /// <summary>The files in the folder of the person.</summary>
    public static IEnumerable<string> Own(string? folder = null)
    {
        folder ??= Folder;
        try { return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    public static string? Own(string code, string? folder) => Own(folder).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>The name of a language in itself, with its country when the code has one: "Português (Brasil)".</summary>
    public static string NameOf(string code) => code.Contains('-', StringComparison.Ordinal) && Video.LanguageCodes.Culture(code) is { NativeName: { Length: > 0 } name } culture
        ? char.ToUpper(name[0], culture) + name[1..] : Video.LanguageCodes.NativeName(code);

    /// <summary>A file that cannot be read is as if it were not there: the program starts in English.</summary>
    public static WordFile? TryRead(string path)
    {
        try { return Read(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    public static WordFile Read(string path)
    {
        if (new FileInfo(path).Length > 20_000_000) throw new InvalidDataException("The file is too large to be a file of words.");
        return Parse(File.ReadAllText(path));
    }

    public static WordFile Parse(string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("words", out var words) || words.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("This is no file of words: it has no \"words\".");
            if (root.TryGetProperty("schema", out var schema) && schema.GetString() != Schema) throw new InvalidDataException($"This is no file of words: its \"schema\" is not \"{Schema}\".");
            string? language = root.TryGetProperty("language", out var code) ? code.GetString() : null;
            if (Video.LanguageCodes.Culture(language) is null) throw new InvalidDataException("The file does not say its \"language\", for example \"nl\".");
            var name = root.TryGetProperty("name", out var given) ? given.GetString() : null;
            var found = new Dictionary<string, WordForms>(StringComparer.Ordinal);
            foreach (var word in words.EnumerateObject())
                found[word.Name] = word.Value.ValueKind switch
                {
                    JsonValueKind.String => new WordForms(word.Value.GetString()!),
                    JsonValueKind.Object => new WordForms(word.Value.EnumerateObject().Select(f => (f.Name, f.Value.GetString() ?? "")).ToList()),
                    _ => throw new InvalidDataException($"The translation of \"{word.Name}\" is not a text."),
                };
            return new WordFile(language!.Trim(), string.IsNullOrWhiteSpace(name) ? NameOf(language!) : name.Trim(), found);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { throw new InvalidDataException("The file of words cannot be read: " + ex.Message, ex); }
    }

    /// <summary>How many of the texts have a translation.</summary>
    public int Count => Texts.Count(t => Words.TryGetValue(t, out var forms) && !forms.IsEmpty);

    /// <summary>
    /// The file as one writes it by hand: all texts by the place where they are met, each with its translation, or with an empty one that waits for it.
    /// Translations of texts that ClickTrail no longer has are left out.
    /// </summary>
    public string Write()
    {
        var made = new StringBuilder("{\n").Append("  \"schema\": ").Append(Text(Schema)).Append(",\n  \"language\": ").Append(Text(Language)).Append(",\n  \"name\": ").Append(Text(Name)).Append(",\n  \"words\": {\n");
        int places = Places.Count;
        foreach (var (place, texts) in Places)
        {
            made.Append(places == Places.Count ? "" : "\n").Append("    // ").Append(place).Append('\n');
            places--;
            for (int i = 0; i < texts.Count; i++)
            {
                made.Append("    ").Append(Text(texts[i])).Append(": ");
                var forms = Words.GetValueOrDefault(texts[i]);
                if (forms is null || forms.IsOne) made.Append(Text(forms?.For("en", null) ?? ""));
                else made.Append("{ ").Append(string.Join(", ", forms.All.Select(f => Text(f.Name) + ": " + Text(f.Text)))).Append(" }");
                made.Append(places == 0 && i == texts.Count - 1 ? "\n" : ",\n");
            }
        }
        return made.Append("  }\n}\n").ToString();

        static string Text(string words) => JsonSerializer.Serialize(words, Plain);
    }

    /// <summary>What a translation would do wrong on the screen: a number that is lost, a letter for the Alt key that is missing.</summary>
    public IReadOnlyList<string> Problems()
    {
        var found = new List<string>();
        var forms = WordForms.Of(Language);
        foreach (var (text, words) in Words)
        {
            if (words.IsEmpty) continue;
            if (!Texts.Contains(text)) { found.Add($"\"{Short(text)}\" is not a text of this ClickTrail."); continue; }
            foreach (var (form, translation) in words.All)
            {
                if (!words.IsOne && form != "other" && !forms.Contains(form)) found.Add($"\"{Short(text)}\": this language has no form \"{form}\". It has {string.Join(", ", forms)}.");
                var lost = Numbers(text).Except(Numbers(translation)).ToList();
                // "One step" may do without its number.
                if (lost.Count > 0 && !(lost.Count == 1 && form is "zero" or "one" or "two")) found.Add($"\"{Short(text)}\": the translation has lost {string.Join(", ", lost)}.");
                if (Numbers(translation).Except(Numbers(text)).ToList() is { Count: > 0 } more) found.Add($"\"{Short(text)}\": the translation has {string.Join(", ", more)}, which the English text does not have.");
                if (Marks(text) != Marks(translation)) found.Add(Marks(text) > 0 ? $"\"{Short(text)}\": the translation needs one letter with _ before it, for the Alt key." : $"\"{Short(text)}\": the translation has a _ that the English text does not have.");
                if (text.EndsWith("...", StringComparison.Ordinal) != translation.EndsWith("...", StringComparison.Ordinal)) found.Add($"\"{Short(text)}\": three dots at the end belong in both texts or in none.");
                if (IsList(text) && translation.Count(c => c == ',') != text.Count(c => c == ',')) found.Add($"\"{Short(text)}\": the translation needs as many names, with commas between them and in the same order.");
                if (Edges(text) != Edges(translation)) found.Add($"\"{Short(text)}\": the translation must begin and end with the same spaces and line breaks as the English text.");
            }
            if (!words.IsOne && forms.Where(f => words.All.All(w => w.Name != f)).ToList() is { Count: > 0 } none) found.Add($"\"{Short(text)}\": the translation needs a text for {string.Join(", ", none.Select(f => $"\"{f}\""))} too.");
        }
        return found;

        static string Short(string text) => text.Length > 60 ? text[..60] + "..." : text;
    }

    /// <summary>The spaces and line breaks at both ends: some texts are put together with others.</summary>
    private static (string, string) Edges(string text)
    {
        string inner = text.Trim();
        int at = inner.Length == 0 ? 0 : text.IndexOf(inner, StringComparison.Ordinal);
        return (text[..at].Replace("\r", "", StringComparison.Ordinal), text[(at + inner.Length)..].Replace("\r", "", StringComparison.Ordinal));
    }

    /// <summary>Names of keys, one after the other: "Ctrl, Alt, Shift...".</summary>
    private static bool IsList(string text) => text.Split(", ") is { Length: > 9 } names && names.All(n => n.Split(' ').Length <= 2);

    private static HashSet<string> Numbers(string text) => Regex.Matches(text, @"(?<!\{)\{\d+\}(?!\})").Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
    /// <summary>How many letters are marked for the Alt key. ("__" is a line, and a line inside a file's name is no mark.)</summary>
    internal static int Marks(string text) => MarkedLetter.Count(text);
    /// <summary>Where the mark for the Alt key stands; below 0 when there is none.</summary>
    internal static int Mark(string text) => MarkedLetter.Match(text) is { Success: true } m ? m.Index : -1;
    private static readonly Regex MarkedLetter = new(@"(?<![_\p{L}\p{N}.])_(?=[\p{L}\p{N}])|(?<=\p{L})(?<!_)_(?=\p{L})", RegexOptions.CultureInvariant);
}
