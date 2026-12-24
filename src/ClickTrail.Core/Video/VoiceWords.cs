using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// The words a computer voice may say wrong (short forms, names from code, file names, words with digits), listed
/// before the video is made, each with the setting that says how it is spoken.
/// </summary>
public static partial class VoiceWords
{
    /// <summary>Short forms and names people say in their own way, with that way.</summary>
    private static readonly Dictionary<string, string> Said = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SQL"] = "sequel", ["JSON"] = "jay son", ["YAML"] = "yammel", ["GUID"] = "goo id", ["GUI"] = "gooey", ["LINQ"] = "link", ["ASCII"] = "ask ee", ["regex"] = "rej ex",
        ["enum"] = "ee num", ["async"] = "ay sink", ["char"] = "car", ["mutex"] = "mew tex", ["tuple"] = "tupple", ["nginx"] = "engine x", ["kubectl"] = "cube control",
        ["MySQL"] = "my sequel", ["PostgreSQL"] = "post gress", ["SQLite"] = "sequel light", ["NoSQL"] = "no sequel", ["OAuth"] = "oh auth", ["CRUD"] = "crud", ["REST"] = "rest", ["DI"] = "D I",
        ["UTF-8"] = "U T F eight", ["x64"] = "x sixty four", ["x86"] = "x eighty six", ["i18n"] = "internationalization", ["cron"] = "cron", ["daemon"] = "dee mon", ["cache"] = "cash",
        ["localhost"] = "local host", ["stderr"] = "standard error", ["stdout"] = "standard out", ["stdin"] = "standard in", ["bool"] = "bool", ["int"] = "int", ["vs."] = "versus", ["etc."] = "et cetera",
    };

    /// <summary>Short forms every voice reads right, letter by letter or as the word they are.</summary>
    private static readonly HashSet<string> Fine = new(StringComparer.Ordinal)
    {
        "OK", "TV", "PC", "USA", "UK", "EU", "ID", "PDF", "HTML", "CSS", "URL", "API", "CPU", "GPU", "USB", "AI", "UI", "FAQ", "DNA", "RNA", "GPS", "CEO", "VIP", "DIY", "HTTP", "HTTPS", "XML", "I", "A", "II", "III", "AM", "PM",
        "RAM", "LED", "IP", "DVD", "CD", "HD", "ATM", "PIN", "SMS", "IT", "HR", "QR", "KB", "MB", "GB", "TB",
    };

    [GeneratedRegex(@"[\p{L}\p{Nd}_][\p{L}\p{Nd}_.#+\-/]*[\p{L}\p{Nd}_#+]|\p{L}", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    public sealed record Doubt(string Word, string Why, string? Say, IReadOnlyList<int> Scenes);

    /// <summary>The words to listen to, in the order they are said, each once.</summary>
    public static IReadOnlyList<Doubt> Find(VideoComposition c)
    {
        var known = c.Voice.Pronounce?.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>();
        var found = new List<(string Word, string Why, string? Say, List<int> Scenes)>();
        if (c.Language is { } l && !LanguageCodes.Same(l, "en")) return Array.Empty<Doubt>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(c.Scenes[i].Narration) || c.RecordingParts(i).Count > 0 || Footages.Speaks(c, i)) continue;
            // Code between backticks is read by its own rules.
            var text = c.Voice.ReadCode ? Regex.Replace(c.Scenes[i].Narration!, "`[^`]*`", " ", RegexOptions.CultureInvariant) : c.Scenes[i].Narration!;
            foreach (Match m in Word().Matches(VoiceMarks.Words(text)))
            {
                string word = m.Value.TrimEnd('.', '-', '/');
                if (word.Length == 0 || known.Contains(word) || Fine.Contains(word)) continue;
                if (Why(word) is not { } why) continue;
                if (found.FirstOrDefault(f => f.Word.Equals(word, StringComparison.OrdinalIgnoreCase)) is { Word: not null } old) { if (!old.Scenes.Contains(i)) old.Scenes.Add(i); }
                else found.Add((word, why, Said.GetValueOrDefault(word) ?? Guess(word), new List<int> { i }));
            }
        }
        return found.Select(f => new Doubt(f.Word, f.Why, f.Say, f.Scenes)).ToList();
    }

    private static string? Why(string word)
    {
        if (word is "C#" or "F#" or "C++") return null;   // read right already
        if (Said.TryGetValue(word, out var say)) return say.Equals(word, StringComparison.OrdinalIgnoreCase) ? null : "is often said in its own way";
        int letters = word.Count(char.IsLetter), upper = word.Count(char.IsUpper);
        if (letters == 0) return null;
        if (word.Contains('_', StringComparison.Ordinal)) return "has an underscore";
        if (Regex.IsMatch(word, @"^[\p{L}\p{Nd}\-]+(\.[\p{L}\p{Nd}\-]+)*\.[\p{Ll}]{1,8}$", RegexOptions.CultureInvariant) && word.Contains('.', StringComparison.Ordinal)) return "is a file or a name with dots";
        if (letters >= 2 && upper == letters && !word.Any(char.IsDigit) && word.Length <= 6 && !word.Contains('-', StringComparison.Ordinal)) return "is a short form: letters, or a word?";
        if (word.Any(char.IsDigit) && Regex.IsMatch(word, @"^\p{L}+\d|^\d+\p{L}{2,}", RegexOptions.CultureInvariant) && !Regex.IsMatch(word, @"^\d+(st|nd|rd|th|s|x)$", RegexOptions.CultureInvariant)) return "mixes letters and digits";
        if (Regex.IsMatch(word, @"\p{Ll}\p{Lu}", RegexOptions.CultureInvariant)) return "is a name from code";
        return null;
    }

    private static string? Guess(string word)
    {
        if (SpokenChemistry.OfShown(word) is { } formula) return formula;
        if (word.Contains('_', StringComparison.Ordinal) || Regex.IsMatch(word, @"\p{Ll}\p{Lu}", RegexOptions.CultureInvariant)) return SpokenCode.Name(word.Replace(".", " dot ", StringComparison.Ordinal)).ToLowerInvariant();
        if (word.Contains('.', StringComparison.Ordinal)) return string.Join(" dot ", word.Split('.').Select(SpokenCode.Name)).ToLowerInvariant();
        if (word.All(ch => char.IsUpper(ch))) return string.Join(' ', word.ToCharArray());
        return null;
    }

    /// <summary>The same as lines for the check, with what to write where a way of saying it is known.</summary>
    public static IReadOnlyList<ContentNote> Notes(VideoComposition c) => Find(c).Take(40).Select(d =>
    {
        string where = d.Scenes.Count == 1 ? $"Scene {d.Scenes[0] + 1}" : $"Scenes {string.Join(", ", d.Scenes.Take(6).Select(s => s + 1))}{(d.Scenes.Count > 6 ? "…" : "")}";
        string fix = d.Say is { } say ? $"for \"{say}\", add \"{d.Word}\": \"{say}\" to \"voice.pronounce\"" : $"if it sounds wrong, add \"{d.Word}\" to \"voice.pronounce\" with how it is said";
        return new ContentNote(d.Scenes[0], "voice-word", $"{where}: \"{d.Word}\" {d.Why}; {fix}.");
    }).ToList();
}
