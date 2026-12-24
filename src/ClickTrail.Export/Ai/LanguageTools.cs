using System.Text;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;

namespace ClickTrail.Export.Ai;

/// <summary>
/// The languages of ClickTrail's windows from the command line (<c>ClickTrail language …</c>): which there are, all their texts in one file to
/// translate or to change, and what is wrong in such a file.
/// </summary>
public sealed class LanguageTools
{
    public const string Help = """
          ClickTrail language list
              The languages of ClickTrail's windows, and how many of their texts are translated.
          ClickTrail language words <language> --out <words.json> [--overwrite]
              Every text of the windows in one file, to put into a language (for example nl) or to change. What is
              translated already is filled in.
          ClickTrail language check <words.json>
              What is still open in such a file, and what would look wrong in the windows.
          ClickTrail language add <words.json> [--overwrite]
              Checks the file and keeps it for ClickTrail. The language can then be chosen in Settings, General.
        """;

    private const int Usage = 1, Failed = 2;
    private const string English = "ClickTrail is written in English, so it has no file of words for it.";

    /// <summary>The folder of the languages a person has added.</summary>
    public string Folder { get; init; } = WordFile.Folder;

    public (string Text, int Code) Run(string[] args)
    {
        try { return Do(args); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return (ex.Message, Failed); }
    }

    private (string Text, int Code) Do(string[] args)
    {
        var named = new List<string>();
        string? output = null;
        bool overwrite = false;
        for (int i = 1; i < args.Length; i++)
            switch (args[i].ToLowerInvariant())
            {
                case "--out" or "-o" when i + 1 < args.Length: output = args[++i]; break;
                case "--overwrite": overwrite = true; break;
                default:
                    if (args[i].StartsWith('-')) return ("Unknown option, or one without its value: " + args[i] + "\n\n" + Help, Usage);
                    named.Add(args[i]);
                    break;
            }
        return (args.Length > 0 ? args[0].ToLowerInvariant() : "") switch
        {
            "list" => (List(), 0),
            "words" when named.Count == 1 && output is not null => Words(named[0], output, overwrite),
            "check" when named.Count == 1 => Check(named[0]),
            "add" when named.Count == 1 => Add(named[0], overwrite),
            _ => (Help, Usage),
        };
    }

    private string List()
    {
        var said = new StringBuilder("en      English: the language ClickTrail is written in, ").Append(WordFile.Texts.Count).Append(" texts\n");
        var own = WordFile.Own(Folder).Select(f => (File: f, Words: WordFile.TryRead(f))).ToList();
        foreach (var code in WordFile.Shipped) Line(WordFile.Of(code)!, "comes with ClickTrail" + (own.Any(o => Is(o.Words, code)) ? ", with changes of your own" : ""));
        foreach (var (file, words) in own)
            if (words is null) said.Append(Path.GetFileName(file)).Append(" cannot be read as a file of words.\n");
            else if (!WordFile.Shipped.Any(c => Is(words, c))) Line(words, "yours");
        return said.Append("Your own are kept in ").Append(Folder).ToString();

        static bool Is(WordFile? words, string code) => words is not null && words.Language.Equals(code, StringComparison.OrdinalIgnoreCase);
        void Line(WordFile words, string whose) => said.Append(words.Language.PadRight(7)).Append(' ').Append(words.Name).Append(": ").Append(Done(words)).Append(", ").Append(whose).Append('\n');
    }

    private static string Done(WordFile words) => $"{words.Count} of {WordFile.Texts.Count} texts";

    private (string, int) Words(string language, string output, bool overwrite)
    {
        if (Core.Video.LanguageCodes.Culture(language) is not { } culture) return ($"\"{language}\" is no code of a language. Write for example nl, or pt-BR.", Failed);
        if (culture.TwoLetterISOLanguageName == "en") return (English, Failed);
        if (!output.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return ("--out needs a file that ends in .json.", Usage);
        if (File.Exists(output) && !overwrite) return ($"{output} already exists. Add --overwrite to replace it.", Failed);
        // What the person wrote stands before what comes with ClickTrail, as in the windows.
        var (shipped, own) = (WordFile.Of(culture.Name), WordFile.Own(culture.Name, Folder) is { } file ? WordFile.TryRead(file) : null);
        var words = new WordFile(culture.Name, (own ?? shipped)?.Name ?? WordFile.NameOf(culture.Name), new[] { shipped, own }.OfType<WordFile>().SelectMany(w => w.Words).GroupBy(w => w.Key).ToDictionary(g => g.Key, g => g.Last(w => !w.Value.IsEmpty || g.All(x => x.Value.IsEmpty)).Value, StringComparer.Ordinal));
        ResilientIO.WriteAtomic(Path.GetFullPath(output), s => s.Write(Encoding.UTF8.GetBytes(words.Write())));
        return ($"""
            {output}: {Done(words)} are translated.
            Write each translation between the empty quotation marks after its text. Keep numbers in braces such as {"{0}"}, one _ before the
            letter for the Alt key, three dots at the end, and \n for a new line. A text that you leave empty stays English.
            Then: ClickTrail language check {output}
            And:  ClickTrail language add {output}
            """, 0);
    }

    private static (string, int) Check(string path)
    {
        var words = WordFile.Read(path);
        var problems = words.Problems();
        var said = new StringBuilder();
        foreach (var p in problems) said.Append("  ").Append(p).Append('\n');
        // The first of what is still open, by the place where it is met.
        int open = WordFile.Texts.Count - words.Count;
        foreach (var (place, texts) in WordFile.Places)
            if (texts.Count(t => !words.Words.TryGetValue(t, out var w) || w.IsEmpty) is > 0 and var some) said.Append("  open: ").Append(some).Append(" of ").Append(texts.Count).Append(" in \"").Append(place).Append("\"\n");
        return (said.Append($"{words.Name} ({words.Language}): {Done(words)} are translated, {(open == 0 ? "nothing is open" : open + " are open")}, {(problems.Count == 0 ? "nothing looks wrong" : problems.Count + " to look at")}.").ToString(),
            problems.Count == 0 ? 0 : Failed);
    }

    private (string, int) Add(string path, bool overwrite)
    {
        var words = WordFile.Read(path);
        if (Core.Video.LanguageCodes.Same(words.Language, "en")) return (English, Failed);
        if (words.Count == 0) return ("Nothing is translated in this file yet.", Failed);
        var (told, _) = Check(path);
        string kept = Path.Combine(Folder, words.Language + ".json");
        bool same = string.Equals(Path.GetFullPath(path), Path.GetFullPath(kept), StringComparison.OrdinalIgnoreCase);
        if (!same && WordFile.Own(words.Language, Folder) is { } old && !overwrite) return ($"{old} is there already. Add --overwrite to replace it.", Failed);
        Directory.CreateDirectory(Folder);
        if (!same) ResilientIO.CopyAtomic(path, kept);
        return ($"{told}\nKept as {kept}. Choose the language in Settings, General: ClickTrail uses it from its next start.", 0);
    }
}
